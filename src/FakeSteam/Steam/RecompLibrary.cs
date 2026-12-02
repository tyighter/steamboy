using System.Text.Json;
using System.Runtime.InteropServices;
using FakeSteam.Presentation;

namespace FakeSteam.Steam;

internal sealed record RecompGame(string Id, string Name, ShortcutConsole Console, string? Executable,
    string Arguments, bool SetupComplete, Uri? Cover, string? InstallDirectory, string? RecordedExecutable,
    bool HasGameTitle, string? UpdateTag = null, string? ProjectName = null)
{
    internal bool Ready => SetupComplete && Executable is not null;
    internal string Status => !SetupComplete ? "Needs setup" : Executable is null ? "Game executable unavailable" : "Ready to install";
    internal string? PageLink => Id.Length is > 0 and <= 80 && Id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')
        ? $"recomplauncher://game/{Id}" : null;
    internal string? PickerDirectory => Directory.Exists(InstallDirectory) ? InstallDirectory
        : RecordedExecutable is { } executable && Directory.Exists(Path.GetDirectoryName(executable))
            ? Path.GetDirectoryName(executable) : null;
}

internal static class RecompLibrary
{
    private sealed record LibraryLaunch(Game Game, string TitleKey, string? Target, string[] Arguments);

    internal static IReadOnlyDictionary<string, Game[]> Match(IReadOnlyList<RecompGame> installs, IReadOnlyList<Game> games) =>
        MatchLinked(installs, games, new Dictionary<string, RecompProjectLink>());

    internal static IReadOnlyDictionary<string, Game[]> MatchLinked(IReadOnlyList<RecompGame> installs, IReadOnlyList<Game> games,
        IReadOnlyDictionary<string, RecompProjectLink> links)
    {
        var shortcuts = games.Where(game => game.IsShortcut).ToArray();
        var launches = shortcuts.Where(game => !links.ContainsKey(game.Key)).Select(TraceShortcut).ToArray();
        var folders = installs.Select(game => game.InstallDirectory).OfType<string>().ToArray();
        var executableOwners = installs.Select(game => game.RecordedExecutable).OfType<string>()
            .GroupBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);
        var scopes = launches.Where(launch => launch.Target is not null).ToDictionary(launch => launch.Game.Key, launch =>
        {
            var containing = folders.Where(folder => Contains(folder, launch.Target!))
                .OrderByDescending(folder => folder.Length).Take(2).ToArray();
            return containing.Length == 0 || containing.Length == 2 && SamePath(containing[0], containing[1])
                ? null : containing[0];
        });
        return installs.ToDictionary(install => install.Id, MatchInstall, StringComparer.OrdinalIgnoreCase);

        Game[] MatchInstall(RecompGame install)
        {
            var linked = shortcuts.Where(game => links.GetValueOrDefault(game.Key)?.ProjectId.Equals(install.Id,
                StringComparison.OrdinalIgnoreCase) == true);
            return linked.Concat(InferInstall(install)).DistinctBy(game => game.Key).ToArray();
        }

        Game[] InferInstall(RecompGame install)
        {
            var titles = install.Name.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(LaunchBoxMedia.ShortcutTitleKey).Distinct().ToArray();
            var arguments = ShortcutArguments.WithoutDefaults(install.Arguments).ToArray();
            var candidates = launches.Select(launch =>
            {
                var title = titles.Contains(launch.TitleKey, StringComparer.Ordinal) && launch.TitleKey.Length > 0;
                var executable = SamePath(launch.Target, install.RecordedExecutable);
                var folder = SamePath(scopes.GetValueOrDefault(launch.Game.Key), install.InstallDirectory);
                var rank = executable ? (arguments.SequenceEqual(launch.Arguments) ? 5 : 4) : folder ? 3 : title ? 1 : 0;
                return (Launch: launch, Rank: rank, Title: title);
            }).Where(candidate => candidate.Rank > 0)
                .OrderByDescending(candidate => candidate.Rank).ThenByDescending(candidate => candidate.Title).ToArray();

            // Some catalogs list only one title for a launcher that also accepts per-game arguments.
            var sharedLauncher = install.RecordedExecutable is { } target && executableOwners[target] == 1
                ? candidates.Where(candidate => candidate.Rank >= 4).Select(candidate => candidate.Launch).ToArray() : [];
            var hasVariants = sharedLauncher.Length > 1 && sharedLauncher.Skip(1).Any(launch =>
                launch.TitleKey != sharedLauncher[0].TitleKey && !launch.Arguments.SequenceEqual(sharedLauncher[0].Arguments));
            if (titles.Length > 1 || hasVariants)
            {
                var members = (titles.Length > 1 ? titles : []).Select(title =>
                        candidates.FirstOrDefault(candidate => candidate.Launch.TitleKey == title).Launch?.Game)
                    .OfType<Game>()
                    .Concat(hasVariants ? sharedLauncher.Select(launch => launch.Game) : [])
                    .DistinctBy(game => game.Key).ToArray();
                if (members.Length > 0) return members;
            }
            if (candidates.Length == 0) return [];
            var first = candidates[0];
            var best = first.Launch;
            var peers = candidates.Where(candidate => candidate.Rank == first.Rank && candidate.Title == first.Title);
            if (peers.Any(candidate => candidate.Launch.TitleKey != best.TitleKey)) return [];
            return [best.Game];
        }
    }

    private static LibraryLaunch TraceShortcut(Game game)
    {
        var title = LaunchBoxMedia.ShortcutTitleKey(game.Name);
        if (!game.IsShortcut) return new(game, title, null, []);
        var command = ShortcutArguments.ExecutableTokens(game.Executable);
        var working = AbsolutePath(game.StartDirectory);
        var target = AbsolutePath(command.FirstOrDefault(), working);
        var arguments = command.Skip(1).Concat(ShortcutArguments.Tokens(game.LaunchOptions ?? "")).ToArray();
        if (target is not null && Path.GetExtension(target).Equals(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var link = ShortcutSource.Read(target);
                working = AbsolutePath(link.WorkingDirectory) ?? working;
                target = AbsolutePath(link.Target, working);
                arguments = ShortcutArguments.Tokens(link.Arguments).Concat(arguments).ToArray();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException or ArgumentException
                or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
            {
                target = null;
            }
        }
        if (Path.GetFileName(target ?? command.FirstOrDefault())?.ToLowerInvariant() is "cmd.exe" or "powershell.exe" or "pwsh.exe" or "wscript.exe" or "cscript.exe")
            target = arguments.Where(argument => Path.GetExtension(argument).ToLowerInvariant() is ".exe" or ".cmd" or ".bat" or ".ps1" or ".vbs")
                .Select(argument => AbsolutePath(argument, working)).FirstOrDefault(path => path is not null) ?? working;
        return new(game, title, target, ShortcutArguments.WithoutDefaults(arguments).ToArray());
    }

    internal static bool HasLaunchTarget(Game game) =>
        File.Exists(RecompProjectLinks.DirectTarget(game)) || File.Exists(TraceShortcut(game).Target);

    internal static string? ResolvedLaunchTarget(Game game) =>
        RecompProjectLinks.DirectTarget(game) ?? TraceShortcut(game).Target;

    internal static bool SamePath(string? left, string? right) =>
        left is not null && right is not null && left.Equals(right, StringComparison.OrdinalIgnoreCase);

    private static bool Contains(string folder, string target)
    {
        var relative = Path.GetRelativePath(folder, target);
        return !Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith("..\\", StringComparison.Ordinal);
    }

    private static string? AbsolutePath(string? value, string? folder = null)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        try
        {
            var path = Environment.ExpandEnvironmentVariables(value.Trim().Trim('"'));
            if (!Path.IsPathFullyQualified(path) && folder is null) return null;
            return Path.TrimEndingDirectorySeparator(folder is null ? Path.GetFullPath(path) : Path.GetFullPath(path, folder));
        }
        catch (ArgumentException) { return null; }
    }

    internal static string DataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "com.recomplauncher.app");

    internal static RecompGame[] Read(string directory) => ReadCore(directory, includeUpdates: false);
    internal static RecompGame[] ReadWithUpdates(string directory) => ReadCore(directory, includeUpdates: true);
    internal static RecompGame? FindForDetails(string directory, Game selected, IReadOnlyList<Game> games)
    {
        var installs = ReadCore(directory, includeUpdates: true);
        return FindLinkedProject(installs, selected, games, new Dictionary<string, RecompProjectLink>());
    }

    internal static RecompGame? FindLinkedProject(RecompGame[] installs, Game selected, IReadOnlyList<Game> games,
        IReadOnlyDictionary<string, RecompProjectLink> links)
    {
        var matches = MatchLinked(installs, games, links);
        var launch = ResolvedLaunchTarget(selected);
        return installs.Where(install => install.PageLink is not null && matches[install.Id].Any(game => game.Key == selected.Key))
            .OrderByDescending(install => SamePath(install.RecordedExecutable, launch))
            .FirstOrDefault();
    }

    private static RecompGame[] ReadCore(string directory, bool includeUpdates)
    {
        var libraryPath = Path.Combine(directory, "library.json");
        if (!File.Exists(libraryPath)) return [];
        using var library = JsonDocument.Parse(File.ReadAllText(libraryPath));
        var installed = Property(library.RootElement, "installed");
        if (installed.ValueKind != JsonValueKind.Object) return [];

        var catalogPath = Path.Combine(directory, "cache", "pc-catalog.json");
        using var catalog = File.Exists(catalogPath) ? JsonDocument.Parse(File.ReadAllText(catalogPath)) : null;
        var apps = Property(catalog?.RootElement ?? default, "apps");
        var byId = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        var byRepo = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        if (apps.ValueKind == JsonValueKind.Array)
            foreach (var app in apps.EnumerateArray())
            {
                if (Value(app, "id") is { } id) byId.TryAdd(id, app);
                if (Value(app, "repo") is { } repo) byRepo.TryAdd(repo, app);
            }

        var games = new List<RecompGame>();
        foreach (var entry in installed.EnumerateObject())
        {
            var item = entry.Value;
            if (item.ValueKind != JsonValueKind.Object) continue;
            var app = byId.GetValueOrDefault(entry.Name);
            if (app.ValueKind == JsonValueKind.Undefined && Value(item, "repo") is { } repo)
                app = byRepo.GetValueOrDefault(repo);
            var gameTitle = Value(item, "game") ?? Value(app, "game");
            var name = gameTitle ?? Value(item, "name") ?? entry.Name;
            var origin = Value(item, "origin") ?? Value(app, "origin") ?? "";
            var key = origin.ToLowerInvariant() switch
            {
                "gc" => "gamecube", "x360" => "xbox360", "xone" => "xboxone", "xseries" => "xboxseries",
                "pc" => "nonsteam", "dc" => "dreamcast", "gg" => "gamegear", "vita" => "psvita",
                _ => ConsoleCollections.Key(origin)
            };
            var console = ShortcutConsole.All.FirstOrDefault(candidate => candidate.Key == key) ??
                ShortcutConsole.All.First(candidate => candidate.Key == "nonsteam");
            var setupTag = Value(item, "set_up");
            var boot = Property(app, "boot");
            var managedSetup = setupTag is not null || Value(item, "setup") is not null ||
                Value(boot, "kind") == "installer";
            var pendingInstaller = Value(item, "installer_setup") is not null ||
                Property(item, "installer_setup").ValueKind == JsonValueKind.True;
            var complete = Property(item, "build_cut").ValueKind != JsonValueKind.True && !pendingInstaller && (setupTag is not null
                    ? setupTag == Value(item, "tag")
                    : !managedSetup || Property(item, "setup_done").ValueKind == JsonValueKind.True);
            var folder = AbsolutePath(Value(item, "path"));
            var target = AbsolutePath(Value(item, "exe"), folder);
            folder ??= target is null ? null : Path.GetDirectoryName(target);
            if (SamePath(folder, folder is null ? null : Path.GetPathRoot(folder))) folder = null;
            var setup = Value(item, "setup");
            var executable = target is not null && Path.GetExtension(target).Equals(".exe", StringComparison.OrdinalIgnoreCase) &&
                File.Exists(target) && !Path.GetFileName(target).Equals(Path.GetFileName(setup), StringComparison.OrdinalIgnoreCase)
                ? target : null;
            var cover = FindCover(directory, item, app);
            var update = includeUpdates ? FindUpdate(directory, item, app) : null;
            games.Add(new(entry.Name, name, console, executable, Value(item, "args") ?? "", complete, cover, folder, target,
                gameTitle is not null, update, Value(item, "name") ?? Value(app, "name") ?? name));
        }
        return games.OrderByDescending(game => game.Ready).ThenBy(game => game.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    private static string? FindUpdate(string directory, JsonElement installed, JsonElement app)
    {
        if (Property(installed, "pinned").ValueKind == JsonValueKind.True ||
            Property(installed, "local").ValueKind == JsonValueKind.True ||
            Value(installed, "tag") is not { } current || Value(app, "tag") is not { } offered ||
            TagKey(current).Equals(TagKey(offered), StringComparison.OrdinalIgnoreCase))
            return null;

        var systems = Property(app, "systems");
        if (systems.ValueKind == JsonValueKind.Array && systems.GetArrayLength() > 0 &&
            !systems.EnumerateArray().Any(system => system.ValueKind == JsonValueKind.String && system.GetString() == "windows"))
            return null;

        if (Version.TryParse(TagKey(current), out var installedVersion) &&
            Version.TryParse(TagKey(offered), out var offeredVersion))
            return VersionKey(offeredVersion) > VersionKey(installedVersion) ? offered : null;

        var repo = Value(app, "repo") ?? Value(installed, "repo");
        var file = repo?.Replace(':', '_').Replace("/", "__", StringComparison.Ordinal);
        if (file is null || file.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
        try
        {
            var path = Path.Combine(directory, "cache", "releases", file + ".json");
            if (!File.Exists(path)) return null;
            using var releases = JsonDocument.Parse(File.ReadAllText(path));
            if (releases.RootElement.ValueKind != JsonValueKind.Array) return null;
            var tags = releases.RootElement.EnumerateArray()
                .Where(release => Property(release, "draft").ValueKind != JsonValueKind.True)
                .Select(release => Value(release, "tag_name")).OfType<string>().Select(TagKey).ToArray();
            var offeredIndex = Array.FindIndex(tags, tag => tag.Equals(TagKey(offered), StringComparison.OrdinalIgnoreCase));
            var installedIndex = Array.FindIndex(tags, tag => tag.Equals(TagKey(current), StringComparison.OrdinalIgnoreCase));
            return offeredIndex >= 0 && offeredIndex < installedIndex ? offered : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }

        static string TagKey(string tag) => tag.TrimStart('v', 'V');
        static Version VersionKey(Version version) =>
            new(version.Major, version.Minor, Math.Max(0, version.Build), Math.Max(0, version.Revision));
    }

    private static Uri? FindCover(string directory, JsonElement item, JsonElement app)
    {
        if (Value(item, "cover_file") is { } file)
        {
            var path = Path.IsPathFullyQualified(file) ? file : Path.Combine(directory, "covers", file);
            if (File.Exists(path)) return new Uri(Path.GetFullPath(path));
        }
        return Uri.TryCreate(Value(item, "cover") ?? Value(app, "cover"), UriKind.Absolute, out var uri) &&
            uri.Scheme == Uri.UriSchemeHttps ? uri : null;
    }

    private static JsonElement Property(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var value) ? value : default;

    private static string? Value(JsonElement item, string name) =>
        Property(item, name) is { ValueKind: JsonValueKind.String } value &&
        value.GetString() is { } text && !string.IsNullOrWhiteSpace(text) ? text.Trim() : null;
}
