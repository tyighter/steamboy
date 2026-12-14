using FakeSteam.Presentation;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace FakeSteam.Steam;

internal sealed record ShortcutImportResult(int Added, int Filed, int Failed, string? Error = null, int Renamed = 0, int Synced = 0,
    Game? RecompShortcut = null)
{
    internal string Message => Error ?? $"Added {Added} to Steam. Renamed {Renamed} from shortcut filenames. Synced {Synced} Windows shortcuts from Steam. Updated {Filed} collection memberships. {Failed} could not be imported or filed.";
}

internal sealed class ShortcutImporter(SteamClient steam, Settings settings, LauncherLog log, LaunchBoxMedia launchBox, Func<Game, LaunchBoxMedia.Entry?, CancellationToken, Task> applyMatch, LibraryVisibility? visibility = null)
{
    private readonly SemaphoreSlim gate = new(1);
    private readonly object pendingLock = new();
    private sealed record Pending(Game Game, bool New, string? Name, IReadOnlyDictionary<string, string> Collections, bool TargetChanged);
    private readonly Dictionary<string, Pending> pending = new(StringComparer.Ordinal);
    private Dictionary<string, uint>? imported;
    private string HistoryFile => Path.Combine(settings.BaseDirectory, "shortcut-import-history.json");
    private readonly Dictionary<string, Game> incomplete = new(StringComparer.OrdinalIgnoreCase);

    internal async Task<ShortcutImportResult> Scan(string root, bool startup, CancellationToken token)
    {
        return await Import(() => ShortcutFolders.Find(root).ToArray(), startup, token);
    }

    internal Task<ShortcutImportResult> Add(string file, ShortcutConsole console, CancellationToken token, string? shortcutRoot = null) =>
        Import(() => [(file, console)], false, token, shortcutRoot: shortcutRoot);

    internal Task<ShortcutImportResult> AddRecomp(string file, ShortcutConsole console, string title, CancellationToken token,
        string? shortcutRoot = null, bool variant = false, string? variantArguments = null) =>
        Import(() => [(file, console)], false, token, title, shortcutRoot, recompVariant: variant, variantArguments: variantArguments);

    internal Task<ShortcutImportResult> AddEpic(EpicGame selected, string root, CancellationToken token) =>
        Import(() =>
        {
            var current = EpicLibrary.Read(EpicLibrary.ManifestDirectory, log).FirstOrDefault(game => game.Id == selected.Id)
                ?? throw new IOException("Epic no longer lists this game as installed.");
            var launcher = EpicLibrary.FindLauncher() ?? throw new IOException("Could not find Epic Games Launcher.");
            var console = ShortcutConsole.All.First(item => item.Key == EpicLibrary.Key);
            var source = new ShortcutSource("", current.Name, launcher, Path.GetDirectoryName(launcher)!, "-" + current.LaunchUri);
            return [(ShortcutFolders.SaveImportLink(root, console, source), console)];
        }, false, token, epicImport: true);

    private async Task<ShortcutImportResult> Import(
        Func<(string File, ShortcutConsole Console)[]> list, bool startup, CancellationToken token,
        string? recompTitle = null, string? shortcutRoot = null, bool epicImport = false, bool recompVariant = false,
        string? variantArguments = null)
    {
        await gate.WaitAsync(token);
        try
        {
            var files = await Task.Run(list, token);
            if (files.Length == 0) return new(0, 0, 0);
            SteamLibrary snapshot = await Task.Run(steam.Scan, token);
            if (snapshot.UserDirectory is not { } user || !uint.TryParse(Path.GetFileName(user), out var account))
                return new(0, 0, files.Length, "SteamBoy could not identify the Steam account. Sign in to Steam and scan again.");

            var startingSteam = steam.StartForShortcutImport(snapshot.Root);
            var tries = startup || startingSteam || epicImport ? 10 : 1;
            for (var attempt = 0; ; attempt++)
            {
                if (SteamShortcutCommands.Succeeded(await SteamUiBridge.Evaluate(SteamShortcutCommands.Ready(account), token, 1500))) break;
                token.ThrowIfCancellationRequested();
                if (attempt == tries - 1)
                    return new(0, 0, files.Length, "Steam’s library tools are unavailable for this account. Open Steam and scan again.");
                await Task.Delay(750, token);
            }

            // Read the original Steam names and include hidden games for duplicate checks.
            var disk = await Task.Run(() => SteamClient.ReadShortcutEntries(user).ToArray(), token);
            var games = Apply(snapshot with { Games = disk }, reconcile: false).Games.ToList();
            imported ??= ReadImported();
            var historyChanged = false;
            var roles = new CollectionRoles(settings);
            var consolePreferences = ConsolePreferences.Load(settings, user);
            var epicGames = files.Any(item => item.Console.Key == EpicLibrary.Key)
                ? EpicLibrary.Read(EpicLibrary.ManifestDirectory, log) : [];
            var added = 0;
            var filed = 0;
            var renamed = 0;
            var synced = 0;
            var failures = new List<string>();
            Game? recompShortcut = null;
            var catalog = new Lazy<Task<LaunchBoxMedia.MatchCandidate[]>>(ReadMatchCatalog);
            async Task<LaunchBoxMedia.MatchCandidate[]> ReadMatchCatalog()
            {
                try { return await launchBox.Candidates(token); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Xml.XmlException)
                {
                    log.Write($"Shortcut title matching could not read the LaunchBox catalog: {ex.Message}");
                    return [];
                }
            }
            foreach (var (file, console) in files)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var source = await Task.Run(() => ShortcutSource.Read(file), token);
                    if (recompTitle is not null) source = source with { Name = recompTitle };
                    if (variantArguments is not null) source = source with { Arguments = variantArguments };
                    if (visibility?.IsHidden(new Game("", source.Name, 0, 0, true,
                            Executable: string.Concat('"', source.Target, '"'), StartDirectory: source.WorkingDirectory, LaunchOptions: source.Arguments)) == true) continue;
                    if (recompVariant && games.FirstOrDefault(game => source.MatchesExecutable(game) && source.MatchesArguments(game)) is { } duplicate &&
                        !incomplete.Values.Any(game => game.ArtworkId == duplicate.ArtworkId))
                        throw new IOException($"These launch arguments are already used by {duplicate.Name}. Choose a distinct shortcut or game selector.");
                    var isEpic = console.Key == EpicLibrary.Key;
                    var epic = isEpic ? epicGames.FirstOrDefault(item => item.Matches(new Game(
                        "", source.Name, 0, 0, true, Executable: source.Target, LaunchOptions: source.Arguments))) : null;
                    if (isEpic && epic is null && EpicGame.LaunchAppIds([], source.Arguments).Any())
                        throw new IOException("Epic no longer lists this shortcut's game as installed.");
                    if (epic is not null) source = source with { Name = epic.Name };
                    var matchPlatform = isEpic ? "windows" : console.Key;
                    if (shortcutRoot is not null)
                        source = source with { File = await Task.Run(() => ShortcutFolders.SaveImportLink(shortcutRoot, console, source), token) };
                    var sourceKey = account.ToString(System.Globalization.CultureInfo.InvariantCulture) + "|" + source.File;
                    var consoleName = consolePreferences.Name(console);
                    var collections = snapshot.Collections.Where(collection => consolePreferences.Platform(collection, roles) == console.Key)
                        .OrderByDescending(collection => collection.Name.Equals(consoleName, StringComparison.OrdinalIgnoreCase)).ToArray();
                    var targetMatches = games.Where(source.MatchesTarget).ToArray();
                    var titleMatches = targetMatches.Where(source.MatchesName).ToArray();
                    var savedId = imported.GetValueOrDefault(sourceKey);
                    var sameArguments = targetMatches.Where(source.MatchesArguments).ToArray();
                    // Matching the executable, working directory and effective arguments identifies
                    // the same launch even when the shortcut and Steam use different titles.
                    var existingLaunch = sameArguments
                        .OrderByDescending(candidate => ulong.TryParse(candidate.LastPlayed, out var played) ? played : 0)
                        .FirstOrDefault();
                    var game = incomplete.GetValueOrDefault(sourceKey)
                        ?? (epic is null ? null : games.Where(epic.Matches)
                            .OrderByDescending(candidate => collections.Any(collection => collection.Games.Any(member => member.Key == candidate.Key)))
                            .ThenByDescending(source.MatchesTarget).FirstOrDefault())
                        ?? existingLaunch
                        ?? (epic is not null || recompVariant ? null : titleMatches.FirstOrDefault(candidate => collections.Any(collection =>
                                collection.Games.Any(member => member.ArtworkId == candidate.ArtworkId)))
                            ?? (titleMatches.Length == 1 ? titleMatches[0] : null)
                            ?? games.FirstOrDefault(candidate => candidate.ArtworkId == savedId && source.MatchesName(candidate)));
                    if (game is null && !isEpic && !recompVariant)
                    {
                        var inCollection = games.Where(candidate => source.MatchesName(candidate) &&
                            collections.Any(collection => collection.Games.Any(member => member.ArtworkId == candidate.ArtworkId)))
                            .Take(2).ToArray();
                        if (inCollection.Length == 1) game = inCollection[0];
                    }
                    if (game is not null && visibility?.IsHidden(game) == true) continue;
                    LaunchBoxMedia.MatchCandidate? catalogMatch = null;
                    if (game is null)
                    {
                        var candidates = await catalog.Value;
                        catalogMatch = LaunchBoxMedia.ResolveShortcutTitle(candidates, source.Name, matchPlatform);
                        if (catalogMatch is not null && !isEpic)
                        {
                            var equivalents = games.Where(candidate => source.MatchesExecutable(candidate) && source.MatchesArguments(candidate) &&
                                LaunchBoxMedia.ResolveShortcutTitle(candidates, candidate.Name, console.Key)?.Id ==
                                catalogMatch.Id).Take(2).ToArray();
                            if (equivalents.Length == 1) game = equivalents[0];
                        }
                    }
                    if (recompTitle is null && !isEpic && game is not null && !incomplete.ContainsKey(sourceKey))
                    {
                        var existing = game;
                        try
                        {
                            if (await Task.Run(() => source.SyncFromSteam(existing), token)) synced++;
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException or ArgumentException)
                        {
                            log.Write($"Could not update Windows shortcut ({file}): {ex.Message}");
                            failures.Add($"{Path.GetFileName(file)}: {ex.Message}");
                        }
                    }
                    var options = source.Arguments;
                    var isNew = game is null || incomplete.ContainsKey(sourceKey);
                    if (game is null)
                    {
                        var newSource = source;
                        if (titleMatches.Length != 0)
                        {
                            var suffix = $" ({console.Name})";
                            var name = source.Name + suffix;
                            for (var number = 2; targetMatches.Any(candidate => candidate.Name.Equals(name, StringComparison.OrdinalIgnoreCase)); number++)
                                name = source.Name + suffix + " " + number;
                            newSource = source with { Name = name };
                        }
                        var result = await SteamUiBridge.Evaluate(SteamShortcutCommands.Add(account, newSource, options), token, 12000);
                        if (result is not { } response || !response.TryGetProperty("id", out var idValue) || !idValue.TryGetUInt32(out var id))
                            throw new IOException("Steam did not confirm the new shortcut.");
                        var launchId = SteamClient.ShortcutGameId(id);
                        game = new($"shortcut:{launchId}", newSource.Name, launchId, id, true,
                            Executable: source.Target, StartDirectory: source.WorkingDirectory, LaunchOptions: options, UserDirectory: user);
                        if (epic is not null) game = epic.Mark(game);
                        if (!SteamShortcutCommands.Succeeded(result)) incomplete[sourceKey] = game;
                        else { games.Add(game); Remember(game, true); added++; }
                    }

                    if (incomplete.ContainsKey(sourceKey))
                    {
                        var result = await SteamUiBridge.Evaluate(SteamShortcutCommands.Configure(account, game.ArtworkId, source, options), token);
                        if (!SteamShortcutCommands.Succeeded(result)) throw new IOException("Steam could not finish setting up the shortcut.");
                        incomplete.Remove(sourceKey);
                        games.Add(game);
                        Remember(game, true);
                        added++;
                    }

                    if (!source.MatchesName(game) && source.UsesExecutableName(game))
                    {
                        if (!SteamShortcutCommands.Succeeded(await SteamUiBridge.Evaluate(
                            SteamShortcutCommands.Rename(account, game.ArtworkId, source.Name), token)))
                            throw new IOException("Steam could not update the shortcut title.");
                        game = game with { Name = source.Name };
                        var previousIndex = games.FindIndex(candidate => candidate.ArtworkId == game.ArtworkId);
                        if (previousIndex >= 0) games[previousIndex] = game;
                        Remember(game, false, name: source.Name);
                        renamed++;
                    }
                    if (epic is not null) game = epic.Mark(game);
                    if (recompTitle is not null) recompShortcut = game;

                    if (savedId != game.ArtworkId)
                    {
                        imported[sourceKey] = game.ArtworkId;
                        historyChanged = true;
                    }
                    var newlyFiledEpic = isEpic && !collections.Any(collection => collection.Games.Any(member => member.Key == game.Key));
                    if (!launchBox.HasManualMatch(game) && (isNew || newlyFiledEpic || recompTitle is not null || shortcutRoot is not null))
                    {
                        LaunchBoxMedia.Entry? entry = null;
                        try
                        {
                            var databaseId = settings.Games.GetValueOrDefault(game.Key)?.LaunchBoxId;
                            if (databaseId is null)
                            {
                                catalogMatch ??= LaunchBoxMedia.ResolveShortcutTitle(await catalog.Value, source.Name, matchPlatform);
                                databaseId = catalogMatch?.Id;
                            }
                            if (databaseId is { } id && await launchBox.PreviewMatch(id, token) is { } match)
                            {
                                await launchBox.SaveImportedMatch(game, match, token);
                                entry = launchBox.Get(game);
                            }
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Xml.XmlException)
                        {
                            log.Write($"LaunchBox Steam sync ({game.Key}): {ex.Message}");
                        }
                        if (isNew || newlyFiledEpic || recompTitle is not null && entry is not null) await applyMatch(game, entry, token);
                    }
                    var names = ShortcutConsole.Aliases(console).Append(consoleName)
                        .Concat(collections.Select(collection => collection.Name)).ToArray();
                    var membership = await SteamUiBridge.Evaluate(
                        SteamShortcutCommands.Collection(account, game.ArtworkId, console with { Name = consoleName }, names, collections.FirstOrDefault()?.Id), token, 10000);
                    if (!SteamShortcutCommands.Succeeded(membership) || membership is not { } saved)
                        throw new IOException("Steam could not save the console collection.");

                    var changed = saved.GetProperty("changed").GetBoolean();
                    if (changed) filed++;
                    var collectionId = saved.GetProperty("id").GetString()!;
                    var collectionName = saved.GetProperty("name").GetString()!;
                    if (changed || !snapshot.Collections.Any(item => item.Id == collectionId && item.Games.Any(member => member.Key == game.Key)))
                        Remember(game, false, collectionId, collectionName);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException or ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
                {
                    log.Write($"Shortcut import ({file}): {ex.Message}");
                    failures.Add($"{Path.GetFileName(file)}: {ex.Message}");
                }
            }
            if (historyChanged) SaveImported(imported);
            var resultSummary = new ShortcutImportResult(added, filed, failures.Count, Renamed: renamed, Synced: synced, RecompShortcut: recompShortcut);
            return resultSummary with { Error = failures.Count == 0 ? null : resultSummary.Message + "\n" + string.Join("\n", failures) };
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or System.ComponentModel.Win32Exception)
        {
            log.Write($"Shortcut folder scan failed: {ex.Message}");
            return new(0, 0, 1, "Could not scan the shortcut folder. " + ex.Message);
        }
        finally { gate.Release(); }
    }

    private Dictionary<string, uint> ReadImported()
    {
        try
        {
            if (File.Exists(HistoryFile))
                return new(JsonSerializer.Deserialize<Dictionary<string, uint>>(File.ReadAllText(HistoryFile)) ?? [],
                    StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            log.Write($"Shortcut import history could not load: {ex.Message}");
        }
        return new(StringComparer.OrdinalIgnoreCase);
    }

    private void SaveImported(Dictionary<string, uint> history)
    {
        try
        {
            Directory.CreateDirectory(settings.BaseDirectory);
            File.WriteAllText(HistoryFile + ".pending", JsonSerializer.Serialize(history));
            File.Move(HistoryFile + ".pending", HistoryFile, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Write($"Shortcut import history could not save: {ex.Message}");
        }
    }

    internal async Task<bool> SetLaunchOptions(Game game, string value, CancellationToken token)
    {
        await gate.WaitAsync(token);
        try
        {
            if (game.UserDirectory is not { } user || !uint.TryParse(Path.GetFileName(user), out var account)) return false;
            if (!SteamShortcutCommands.Succeeded(await SteamUiBridge.Evaluate(
                SteamShortcutCommands.LaunchOptions(account, game.ArtworkId, value), token))) return false;
            Remember(game with { LaunchOptions = value, UserDirectory = user }, false);
            return true;
        }
        finally { gate.Release(); }
    }

    internal async Task<bool> SetLaunchProperties(Game game, Game updated, CancellationToken token)
    {
        await gate.WaitAsync(token);
        try
        {
            if (game.UserDirectory is not { } user || !uint.TryParse(Path.GetFileName(user), out var account)) return false;
            if (!SteamShortcutCommands.Succeeded(await SteamUiBridge.Evaluate(
                SteamShortcutCommands.EditLaunchProperties(account, game, updated), token))) return false;
            Remember(updated, false, targetChanged: true);
            return true;
        }
        finally { gate.Release(); }
    }

    internal async Task<Game?> RepairRecompTarget(Game game, string oldTarget, string replacement, CancellationToken token)
    {
        await gate.WaitAsync(token);
        try
        {
            if (game.UserDirectory is not { } user || !uint.TryParse(Path.GetFileName(user), out var account) ||
                !Path.GetExtension(replacement).Equals(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(replacement))
                return null;
            var snapshot = await Task.Run(steam.Scan, token);
            if (snapshot.UserDirectory != user) return null;
            var current = Apply(snapshot, reconcile: false).Games.FirstOrDefault(item => item.Key == game.Key);
            if (current?.Executable is not { } oldCommand ||
                !RecompLibrary.SamePath(RecompProjectLinks.DirectTarget(current), oldTarget) || File.Exists(oldTarget))
                return null;
            var updated = RecompProjectLinks.Retarget(current, oldTarget, replacement);
            if (!SteamShortcutCommands.Succeeded(await SteamUiBridge.Evaluate(
                SteamShortcutCommands.RepairTarget(account, current.ArtworkId, updated.Executable!, updated.StartDirectory!,
                    oldCommand, current.StartDirectory ?? ""), token)))
                return null;
            Remember(updated, false, targetChanged: true);
            imported ??= ReadImported();
            var prefix = account.ToString(System.Globalization.CultureInfo.InvariantCulture) + "|";
            foreach (var source in imported.Where(item => item.Value == current.ArtworkId && item.Key.StartsWith(prefix, StringComparison.Ordinal)))
            {
                var path = source.Key[prefix.Length..];
                if (!Path.GetExtension(path).Equals(".lnk", StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) continue;
                try
                {
                    await Task.Run(() =>
                    {
                        var link = ShortcutSource.ReadForRepair(path);
                        if (RecompLibrary.SamePath(link.Target, oldTarget))
                            ShortcutSource.SaveLink(path, replacement,
                                RecompProjectLinks.RetargetDirectory(link.WorkingDirectory, oldTarget, replacement), link.Arguments);
                    });
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException or ArgumentException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
                {
                    log.Write($"Could not repair Windows shortcut ({path}): {ex.Message}");
                }
            }
            return updated;
        }
        finally { gate.Release(); }
    }

    private void Remember(Game game, bool added, string? collectionId = null, string? collectionName = null, string? name = null,
        bool targetChanged = false)
    {
        lock (pendingLock)
        {
            var key = game.UserDirectory + "|" + game.Key;
            var previous = pending.GetValueOrDefault(key);
            var collections = previous?.Collections.ToDictionary() ?? new Dictionary<string, string>();
            if (collectionId is not null) collections[collectionId] = collectionName!;
            var keepTarget = !targetChanged && previous?.TargetChanged == true;
            if (keepTarget) game = game with { Executable = previous!.Game.Executable, StartDirectory = previous.Game.StartDirectory };
            pending[key] = new(game, added || previous?.New == true, name ?? previous?.Name, collections,
                targetChanged || keepTarget);
        }
    }

    internal SteamLibrary Apply(SteamLibrary snapshot, bool reconcile = true)
    {
        lock (pendingLock)
        {
            if (pending.Count == 0) return snapshot;
            var games = snapshot.Games.ToDictionary(game => game.Key, StringComparer.Ordinal);
            var collections = snapshot.Collections.ToDictionary(collection => collection.Id, StringComparer.Ordinal);
            foreach (var (key, entry) in pending.ToArray())
            {
                if (entry.Game.UserDirectory != snapshot.UserDirectory) continue;
                var game = games.GetValueOrDefault(entry.Game.Key);
                var saved = game is not null && (game.LaunchOptions ?? "") == (entry.Game.LaunchOptions ?? "") &&
                    (entry.Name is null || game.Name == entry.Name) && (!entry.TargetChanged ||
                        RecompLibrary.SamePath(RecompProjectLinks.DirectTarget(game), RecompProjectLinks.DirectTarget(entry.Game)) &&
                        string.Equals(game.StartDirectory?.Trim('"'), entry.Game.StartDirectory?.Trim('"'), StringComparison.OrdinalIgnoreCase));
                if (game is not null) game = game with { LaunchOptions = entry.Game.LaunchOptions, Name = settings.Games.GetValueOrDefault(game.Key)?.Title ?? entry.Name ?? game.Name };
                if (game is not null && entry.TargetChanged)
                    game = game with { Executable = entry.Game.Executable, StartDirectory = entry.Game.StartDirectory };
                else if (entry.New && (!reconcile || !settings.Games.TryGetValue(entry.Game.Key, out var edit) || !edit.Hidden))
                    game = entry.Game;
                if (game is null) continue;
                games[game.Key] = game;

                foreach (var (id, name) in entry.Collections)
                {
                    var collection = collections.GetValueOrDefault(id) ?? new SteamCollection(id, name, []);
                    if (!collection.Games.Any(member => member.Key == game.Key))
                        collections[id] = collection with { Games = collection.Games.Append(game).OrderBy(member => member.Name, StringComparer.CurrentCultureIgnoreCase).ToArray() };
                }
                if (reconcile && saved && entry.Collections.Keys.All(id => snapshot.Collections.Any(collection =>
                    collection.Id == id && collection.Games.Any(member => member.Key == game.Key))))
                    pending.Remove(key);
            }

            Game Update(Game game) => games.GetValueOrDefault(game.Key) ?? game;
            return snapshot with
            {
                Games = games.Values.ToArray(),
                Recent = snapshot.Recent.Select(Update).ToArray(),
                Collections = collections.Values.Select(collection => collection with { Games = collection.Games.Select(Update).ToArray() })
                    .OrderBy(collection => !collection.IsInstalledSteam && !ConsoleCollections.IsConsole(collection.Name))
                    .ThenBy(collection => collection.Name, StringComparer.CurrentCultureIgnoreCase).ToArray()
            };
        }
    }
}

