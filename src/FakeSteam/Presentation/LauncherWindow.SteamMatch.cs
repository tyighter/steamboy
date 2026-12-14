using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Media.Imaging;
using FakeSteam.Steam;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private static readonly SteamArtworkSlot[] steamArtworkSlots =
        [SteamArtworkSlot.Poster, SteamArtworkSlot.Wide, SteamArtworkSlot.Hero, SteamArtworkSlot.Logo, SteamArtworkSlot.Icon];
    private readonly SemaphoreSlim steamArtworkWrites = new(1);
    private readonly ConcurrentDictionary<string, uint> activeArtworkMatches = new();
    private readonly ConcurrentDictionary<(string Game, SteamArtworkSlot Slot), int> manualArtworkRevisions = new();
    private readonly ConcurrentDictionary<(string Game, uint Match, SteamArtworkSlot Slot), Lazy<Task<bool>>> artworkJobs = new();
    private readonly ConcurrentDictionary<string, Lazy<Task<uint?>>> artworkSearches = new(StringComparer.OrdinalIgnoreCase);

    private Task ApplyMatchToSteam(Game game, LaunchBoxMedia.Entry? entry, CancellationToken token)
    {
        _ = StartMatchedArtwork(game, entry, token);
        return Task.CompletedTask;
    }

    private Task StartMatchedArtwork(Game game, LaunchBoxMedia.Entry? entry, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        entry ??= new LaunchBoxMedia.Entry(0, new GameMetadata("", null, null, null, null, null), [], game.Name);
        activeArtworkMatches[game.Key] = entry.DatabaseId;
        var revisions = steamArtworkSlots.ToDictionary(slot => slot, slot => manualArtworkRevisions.GetValueOrDefault((game.Key, slot)));
        return Task.Run(() => Task.WhenAll(
            entry.Spines is { Length: > 0 } ? FetchMatchedSpine(game, entry, closing.Token) : Task.CompletedTask,
            SyncMatchedGame(game, entry, revisions)), closing.Token);
    }

    private async Task SyncMatchedGame(Game game, LaunchBoxMedia.Entry entry, Dictionary<SteamArtworkSlot, int> revisions)
    {
        var token = closing.Token;
        try
        {
            if (game.IsShortcut && SteamArtworkAccount(game) is { } account && entry.Title is { Length: > 0 } title && title != game.Name)
            {
                await steamArtworkWrites.WaitAsync(token);
                try
                {
                    if (IsCurrentArtworkMatch(game, entry.DatabaseId) && !SteamShortcutCommands.Succeeded(await SteamUiBridge.Evaluate(
                        SteamShortcutCommands.Rename(account, game.ArtworkId, title), token)))
                        log.Write($"Steam could not rename matched shortcut {game.Key}.");
                }
                finally { steamArtworkWrites.Release(); }
            }
            var results = await Task.WhenAll(steamArtworkSlots.Select(slot => SyncMatchedSlot(game, entry, slot, revisions[slot])));
            if (!closing.IsCancellationRequested && IsCurrentArtworkMatch(game, entry.DatabaseId))
                await Dispatcher.InvokeAsync(() =>
                {
                    if (detailsOpen && detailGame?.Key == game.Key && DetailStatus.Text == "Match saved. Syncing artwork to Steam…")
                        DetailStatus.Text = results.All(saved => saved) ? "Match and available artwork saved in Steam."
                            : "Match saved. Some artwork could not sync to Steam.";
                });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private bool IsCurrentArtworkMatch(Game game, uint databaseId) =>
        !activeArtworkMatches.TryGetValue(game.Key, out var match) || match == 0 || match == databaseId;

    private Task<bool> SyncMatchedSlot(Game game, LaunchBoxMedia.Entry entry, SteamArtworkSlot slot, int? priorManualRevision = null)
    {
        var key = (game.Key, entry.DatabaseId, slot);
        return artworkJobs.GetOrAdd(key, _ => new Lazy<Task<bool>>(() => Run())).Value;

        async Task<bool> Run()
        {
            var token = closing.Token;
            var manualRevision = priorManualRevision ?? manualArtworkRevisions.GetValueOrDefault((game.Key, slot));
            bool Current() => CanApplyMatchedArtwork(game, entry.DatabaseId, slot, manualRevision);
            try
            {
                if (!Current()) return true;
                await matchedArtDownloads.WaitAsync(token);
                string? file;
                try
                {
                    file = SavedMatchedArtwork(game, entry, slot);
                    if (file is null || !File.Exists(file))
                    {
                        var bytes = await FindAutomaticArtwork(game, entry, slot, token);
                        if (bytes is null) return true;
                        file = await CacheMatchedArtwork(game, entry, slot, bytes, token);
                        if (!Current()) return true;
                    }
                    matchedArt[key] = file;
                    _ = Dispatcher.InvokeAsync(QueueMatchedArtworkRefresh);
                }
                finally { matchedArtDownloads.Release(); }

                await WriteSteamArtwork(game, slot, file, token, Current);
                return true;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return false; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or NotSupportedException or FormatException or System.Runtime.InteropServices.ExternalException)
            {
                log.Write($"Steam artwork sync ({game.Key}, {slot}): {ex.Message}");
                return false;
            }
            finally { artworkJobs.TryRemove(key, out _); }
        }
    }

    private bool CanApplyMatchedArtwork(Game game, uint match, SteamArtworkSlot slot, int manualRevision) =>
        IsCurrentArtworkMatch(game, match) && manualArtworkRevisions.GetValueOrDefault((game.Key, slot)) == manualRevision &&
        (SteamArtworkAccount(game) is not { } account || SteamPosters.FindPickedForAccount(SteamPosters.LocalRoot(settings),
            account.ToString(CultureInfo.InvariantCulture), game, slot) is null);

    private async Task<byte[]?> FindAutomaticArtwork(Game game, LaunchBoxMedia.Entry entry, SteamArtworkSlot slot, CancellationToken token)
    {
        if (await FindFirstSteamGridArtwork(game, entry.Title ?? game.Name, slot, token) is { } artwork) return artwork;

        using var fallback = CancellationTokenSource.CreateLinkedTokenSource(token);
        fallback.CancelAfter(TimeSpan.FromSeconds(14));
        try
        {
            SteamArtworkSlot[] sources = slot == SteamArtworkSlot.Wide
                ? [SteamArtworkSlot.Wide, SteamArtworkSlot.Hero, SteamArtworkSlot.Poster] : [slot];
            foreach (var source in sources)
            foreach (var url in entry.Artwork?.GetValueOrDefault(source) ?? [])
            {
                if (await gameMedia.ResolveScreenshot(url, fallback.Token) is not { } path ||
                    ThemeAssets.Image(path, 0, maxDimension: slot == SteamArtworkSlot.Icon ? 256 : 1800) is not { } image) continue;
                if (source == slot && !SteamGridDb.IsCoverAspect(slot, image.PixelWidth, image.PixelHeight)) continue;
                return EncodeArtwork(source == slot ? image : CropHorizontal(image));
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
        return null;
    }

    private async Task<byte[]?> FindFirstSteamGridArtwork(Game game, string title, SteamArtworkSlot slot, CancellationToken token)
    {
        using var gridTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        gridTimeout.CancelAfter(TimeSpan.FromSeconds(13));
        try
        {
            if (SteamGridDb.ReadKey(settings) is { Length: > 0 } key)
            {
                var grid = new SteamGridDb(key);
                var gridToken = gridTimeout.Token;
                var id = game.IsShortcut ? await FindSteamGridGame(grid, title, gridToken) : game.ArtworkId;
                if (id is { } gameId)
                {
                    var (covers, _) = await grid.Covers(gameId, !game.IsShortcut, slot, 0, gridToken);
                    foreach (var cover in covers)
                    {
                        try { return EncodeArtwork((await grid.DownloadCover(cover, slot, gridToken)).Preview); }
                        catch (Exception ex) when (!gridToken.IsCancellationRequested && ex is IOException or HttpRequestException or
                            NotSupportedException or FormatException or ArgumentException or System.Runtime.InteropServices.ExternalException) { }
                    }
                }
            }
        }
        catch (Exception ex) when (!token.IsCancellationRequested && (ex is IOException or UnauthorizedAccessException or
            HttpRequestException or JsonException or CryptographicException or OperationCanceledException or NotSupportedException or FormatException or ArgumentException))
        {
            var reason = ex is HttpRequestException http ? SteamGridDb.RequestFailure(http) : ex.GetType().Name;
            log.Write($"SteamGridDB artwork unavailable for {game.Key} ({slot}): {reason}");
        }

        return null;
    }

    private async Task<uint?> FindSteamGridGame(SteamGridDb grid, string title, CancellationToken token)
    {
        var normalized = LaunchBoxMedia.ShortcutTitleKey(title);
        var search = artworkSearches.GetOrAdd(title, _ => new Lazy<Task<uint?>>(async () =>
        {
            var results = await grid.Search(title, closing.Token);
            var match = results.FirstOrDefault(result => result is { Id: > 0, Name.Length: > 0 } &&
                LaunchBoxMedia.ShortcutTitleKey(result.Name) == normalized);
            return match is null ? null : (uint)match.Id;
        }));
        try { return await search.Value.WaitAsync(token); }
        catch { artworkSearches.TryRemove(new KeyValuePair<string, Lazy<Task<uint?>>>(title, search)); throw; }
    }

    private async Task SaveSteamArtwork(Game game, SteamArtworkSlot slot, byte[] bytes, string format, CancellationToken token)
    {
        var file = await Task.Run(async () =>
        {
            if ((slot is SteamArtworkSlot.Poster or SteamArtworkSlot.Wide or SteamArtworkSlot.Hero) && AnimatedArtwork.IsWebP(bytes))
            {
                using var input = new MemoryStream(bytes, writable: false);
                var (width, height) = AnimatedArtwork.Dimensions(input);
                if (!SteamGridDb.IsCoverAspect(slot, width, height)) throw new IOException("The WebP image does not fit this artwork slot.");
                format = "webp";
            }
            else
            {
                using var input = new MemoryStream(bytes, writable: false);
                var decoder = BitmapDecoder.Create(input, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                if (slot == SteamArtworkSlot.Icon || decoder is not (PngBitmapDecoder or JpegBitmapDecoder))
                {
                    bytes = EncodeArtwork(decoder.Frames.OrderByDescending(frame => frame.PixelWidth).First());
                    format = "png";
                }
                else format = decoder is JpegBitmapDecoder ? "jpg" : "png";
            }
            var saved = await CacheSteamArtwork(bytes, format, token);
            await WriteSteamArtwork(game, slot, saved, token, manual: true, refresh: false);
            log.Write($"Verified artwork saved to Steam ({game.Key}, {slot}).");
            return saved;
        }, token);
        if (theme is { } artwork)
        {
            artwork.RememberSteamArtwork(game, slot, file);
            if (slot == SteamArtworkSlot.Wide) artwork.ClearStandaloneMediaImage(game);
        }
    }

    private async Task<bool> WriteSteamArtwork(Game game, SteamArtworkSlot slot, string path, CancellationToken token,
        Func<bool>? stillCurrent = null, bool manual = false, bool refresh = true, string? replace = null)
    {
        var userDirectory = game.UserDirectory ?? library.UserDirectory;
        if (!uint.TryParse(Path.GetFileName(userDirectory), out var account))
            throw new IOException("Steam’s active artwork account could not be identified.");
        await steamArtworkWrites.WaitAsync(token);
        try
        {
            if (stillCurrent?.Invoke() == false) return false;
            var commandToken = token;
            string? backup = null;
            string command;
            var nativeIcon = !game.IsShortcut && slot == SteamArtworkSlot.Icon;
            var shortcutIcon = game.IsShortcut && slot == SteamArtworkSlot.Icon;
            if (shortcutIcon)
                command = SteamShortcutCommands.Icon(account, game.ArtworkId, path);
            else
            {
                var artworkBytes = await File.ReadAllBytesAsync(path, token);
                var data = Convert.ToBase64String(artworkBytes);
                var format = SteamArtworkFormat(path)!;
                if (replace is null || nativeIcon)
                    command = SteamManagementCommands.Artwork(game.ArtworkId, data, format, SteamArtworkType(slot), account);
                else
                {
                    var previous = SteamArtworkFormat(replace) is { } previousFormat
                        ? (await File.ReadAllBytesAsync(replace, token), previousFormat)
                        : (EncodeArtwork(ThemeAssets.Image(replace, 0, maxDimension: 1800)
                            ?? throw new IOException("The previous Steam image could not be backed up.")), "png");
                    backup = await CacheSteamArtwork(previous.Item1, previous.Item2, token);
                    token.ThrowIfCancellationRequested();
                    command = SteamManagementCommands.ReplaceArtwork(account, game.ArtworkId, data, format,
                        SteamArtworkType(slot), Convert.ToBase64String(previous.Item1), previous.Item2);
                    // Finish an in-flight replacement before stopping the batch.
                    commandToken = closing.Token;
                }
            }
            var result = await SteamUiBridge.Evaluate(command, commandToken, 15000);
            if (nativeIcon)
            {
                if (!SteamShortcutCommands.Succeeded(result) &&
                    !SteamShortcutCommands.Succeeded(await SteamUiBridge.Evaluate(
                        SteamManagementCommands.CanWriteArtwork(account), token)))
                    throw new IOException("Steam’s active artwork account could not be verified.");
                await SaveNativeSteamIcon(userDirectory!, game, path, token);
            }
            else if (!SteamShortcutCommands.Succeeded(result))
            {
                if (backup is not null) log.Write($"Previous Steam artwork for {game.Key} ({slot}) was backed up at {backup}.");
                token.ThrowIfCancellationRequested();
                throw new IOException($"Steam could not save the {slot.ToString().ToLowerInvariant()} image. Keep Steam open and try again.");
            }
            if (manual)
            {
                if (slot != SteamArtworkSlot.Icon && !await WaitForSteamArtwork(userDirectory!, game, slot, path, token))
                    throw new IOException($"Steam did not write the selected {slot.ToString().ToLowerInvariant()} image to its library.");
                var root = SteamPosters.LocalRoot(settings);
                var accountId = account.ToString(CultureInfo.InvariantCulture);
                try { await RememberPickedArtwork(root, accountId, game, slot, path, token); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    log.Write($"Could not save SteamBoy's artwork selection for {game.Key} ({slot}): {ex}");
                    throw new IOException("Steam saved the artwork, but SteamBoy could not save its local selection.", ex);
                }
                manualArtworkRevisions.AddOrUpdate((game.Key, slot), 1, (_, revision) => revision + 1);
            }
            if (refresh) _ = Dispatcher.InvokeAsync(() =>
            {
                if (!closing.IsCancellationRequested && stillCurrent?.Invoke() != false)
                {
                    theme?.RememberSteamArtwork(game, slot, path);
                    DesktopLibrary.RefreshGameArtwork(game, slot);
                    QueueMatchedArtworkRefresh();
                }
            });
            return true;
        }
        finally { steamArtworkWrites.Release(); }
    }

    private static async Task SaveNativeSteamIcon(string userDirectory, Game game, string path, CancellationToken token)
    {
        var grid = Path.Combine(userDirectory, "config", "grid");
        Directory.CreateDirectory(grid);
        var destination = Path.Combine(grid, FormattableString.Invariant($"{game.ArtworkId}_icon.png"));
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".pending";
        try
        {
            var bytes = await File.ReadAllBytesAsync(path, token);
            await File.WriteAllBytesAsync(temporary, bytes, token);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, destination, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    private static async Task<bool> WaitForSteamArtwork(string userDirectory, Game game, SteamArtworkSlot slot,
        string source, CancellationToken token)
    {
        var paths = SteamPosters.CurrentGridPaths(userDirectory, game, slot).ToArray();
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        do
        {
            token.ThrowIfCancellationRequested();
            foreach (var path in paths)
            {
                try { if (File.Exists(path) && SameArtwork(source, path)) return true; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            await Task.Delay(100, token).ConfigureAwait(false);
        } while (System.Diagnostics.Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(2));
        return false;
    }

    private static string? SteamArtworkFormat(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".png" or ".webp" => "png", ".jpg" or ".jpeg" => "jpg", _ => null
    };

    private uint? SteamArtworkAccount(Game game) =>
        uint.TryParse(Path.GetFileName(game.UserDirectory ?? library.UserDirectory), out var account) ? account : null;

    private static int SteamArtworkType(SteamArtworkSlot slot) => slot switch
    {
        SteamArtworkSlot.Poster => 0, SteamArtworkSlot.Hero => 1, SteamArtworkSlot.Logo => 2,
        SteamArtworkSlot.Wide => 3, SteamArtworkSlot.Icon => 4,
        _ => throw new ArgumentOutOfRangeException(nameof(slot))
    };

    private string? SavedMatchedArtwork(Game game, LaunchBoxMedia.Entry entry, SteamArtworkSlot slot)
    {
        if (matchedArt.TryGetValue((game.Key, entry.DatabaseId, slot), out var saved) && File.Exists(saved)) return saved;
        return SteamArtworkAccount(game) is { } account
            ? SteamPosters.FindCachedMatch(SteamPosters.LocalRoot(settings), account.ToString(CultureInfo.InvariantCulture), game, entry.DatabaseId, slot)
            : null;
    }

    private async Task<string> CacheMatchedArtwork(Game game, LaunchBoxMedia.Entry entry, SteamArtworkSlot slot, byte[] bytes, CancellationToken token)
    {
        var file = await CacheSteamArtwork(bytes, "png", token);
        if (SteamArtworkAccount(game) is { } account)
        {
            var reference = SteamPosters.MatchReference(SteamPosters.LocalRoot(settings), account.ToString(CultureInfo.InvariantCulture), game, entry.DatabaseId, slot);
            await WriteLocalArtwork(JsonSerializer.SerializeToUtf8Bytes(Path.GetFileName(file)), reference, token);
        }
        return file;
    }

    private async Task<string> CacheSteamArtwork(byte[] bytes, string format, CancellationToken token)
    {
        var directory = Path.Combine(SteamPosters.LocalRoot(settings), "acquired");
        var extension = format is "jpg" or "webp" ? format : "png";
        var path = Path.Combine(directory, Convert.ToHexString(SHA256.HashData(bytes)) + "." + extension);
        if (!File.Exists(path)) await WriteLocalArtwork(bytes, path, token);
        return path;
    }

    private static Task RememberPickedArtwork(string root, string account, Game game, SteamArtworkSlot slot,
        string acquired, CancellationToken token) =>
        WriteLocalArtwork(JsonSerializer.SerializeToUtf8Bytes(Path.GetFileName(acquired)),
            SteamPosters.PickedStem(root, account, game, slot) + ".json", token);

    private static async Task WriteLocalArtwork(byte[] bytes, string path, CancellationToken token, bool overwrite = true)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".pending";
        try
        {
            await File.WriteAllBytesAsync(temp, bytes, token);
            File.Move(temp, path, overwrite);
        }
        finally { File.Delete(temp); }
    }

    private static BitmapSource CropHorizontal(BitmapSource image)
    {
        const double ratio = 920d / 430;
        var width = Math.Max(1, Math.Min(image.PixelWidth, (int)(image.PixelHeight * ratio)));
        var height = Math.Max(1, Math.Min(image.PixelHeight, (int)(width / ratio)));
        return new CroppedBitmap(image, new Int32Rect((image.PixelWidth - width) / 2, (image.PixelHeight - height) / 2, width, height));
    }

    private static byte[] EncodeArtwork(BitmapSource image)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var output = new MemoryStream();
        encoder.Save(output);
        return output.ToArray();
    }
}
