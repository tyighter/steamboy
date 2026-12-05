using System.Collections.Concurrent;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FakeSteam.Steam;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private readonly ConcurrentDictionary<(string Game, uint Match, SteamArtworkSlot Slot), string> matchedArt = new();
    private readonly ConcurrentDictionary<(string Game, uint Match, SteamArtworkSlot Slot), DateTime> matchedArtRequests = new();
    private readonly SemaphoreSlim matchedArtDownloads = new(4);
    private bool matchedArtRefreshQueued;
    private bool matchedArtRefreshPending;

    private string MatchedSpinePath(Game game, uint match) => Path.Combine(settings.BaseDirectory, "matched-spines",
        FormattableString.Invariant($"{(game.IsShortcut ? "shortcut" : "steam")}-{game.LaunchId}-{match}.png"));

    private string? FindMatchedSpine(Game game)
    {
        var catalog = gameMedia.LaunchBox;
        var match = catalog.SavedMatchId(game) ?? catalog.Get(game)?.DatabaseId;
        if (match is not { } id || !IsCurrentArtworkMatch(game, id)) return null;
        var path = MatchedSpinePath(game, id);
        return File.Exists(path) ? path : null;
    }

    private async Task FetchMatchedSpine(Game game, LaunchBoxMedia.Entry entry, CancellationToken token)
    {
        try
        {
            await matchedArtDownloads.WaitAsync(token).ConfigureAwait(false);
            try
            {
                if (!IsCurrentArtworkMatch(game, entry.DatabaseId)) return;
                var destination = MatchedSpinePath(game, entry.DatabaseId);
                if (!File.Exists(destination))
                {
                    using var request = CancellationTokenSource.CreateLinkedTokenSource(token);
                    request.CancelAfter(TimeSpan.FromSeconds(30));
                    foreach (var spine in LaunchBoxMedia.PreferredSpines(entry.Spines ?? []))
                    {
                        var file = await gameMedia.ResolveScreenshot(spine.Url, request.Token).ConfigureAwait(false);
                        if (ThemeAssets.Image(file, 0, maxDimension: 2048) is not { } image) continue;
                        if (!IsCurrentArtworkMatch(game, entry.DatabaseId)) return;
                        var artwork = image.PixelWidth > image.PixelHeight
                            ? new TransformedBitmap(image, new RotateTransform(90)) : image;
                        await WriteLocalArtwork(EncodeArtwork(artwork), destination, request.Token).ConfigureAwait(false);
                        break;
                    }
                }
                if (File.Exists(destination) && IsCurrentArtworkMatch(game, entry.DatabaseId))
                    _ = Dispatcher.InvokeAsync(QueueMatchedArtworkRefresh);
            }
            finally { matchedArtDownloads.Release(); }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or
            InvalidOperationException or NotSupportedException or FormatException or System.Runtime.InteropServices.ExternalException)
        {
            log.Write($"Matched spine ({game.Key}): {ex.Message}");
        }
    }

    private string MatchedTitle(Game game) =>
        (game.IsShortcut || gameMedia.LaunchBox.HasManualMatch(game)) &&
        string.IsNullOrWhiteSpace(settings.Games.GetValueOrDefault(game.Key)?.Title) && gameMedia.LaunchBox.Get(game)?.Title is { Length: > 0 } title
            ? title : game.Name;

    private string? FindMatchedArtwork(Game game, SteamArtworkSlot slot) => FindMatchedArtwork(game, slot, requestMissing: true);

    private string? FindMatchedArtwork(Game game, SteamArtworkSlot slot, bool requestMissing)
    {
        if (gameMedia.LaunchBox.Get(game) is not { } entry || !IsCurrentArtworkMatch(game, entry.DatabaseId)) return null;
        var key = (game.Key, entry.DatabaseId, slot);
        if (requestMissing)
        {
            var now = DateTime.UtcNow;
            var retry = matchedArtRequests.GetValueOrDefault(key);
            if (retry <= now && (retry == default ? matchedArtRequests.TryAdd(key, now.AddMinutes(15))
                : matchedArtRequests.TryUpdate(key, now.AddMinutes(15), retry)))
                _ = Task.Run(() => SyncMatchedSlot(game, entry, slot), closing.Token);
        }
        return matchedArt.GetValueOrDefault(key);
    }

    private async void QueueMatchedArtworkRefresh()
    {
        if (closing.IsCancellationRequested) return;
        matchedArtRefreshPending = true;
        if (matchedArtRefreshQueued) return;
        matchedArtRefreshQueued = true;
        try
        {
            while (matchedArtRefreshPending)
            {
                await Task.Delay(350, closing.Token);
                while (libraryRefreshing || busy || managementWorking || artworkActivities.Count > 0)
                    await Task.Delay(200, closing.Token);
                matchedArtRefreshPending = false;
                await RefreshEditedArtwork();
            }
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
        finally { matchedArtRefreshQueued = false; }
    }

    private async Task RefreshEditedArtwork()
    {
        if (theme is not { } assets || closing.IsCancellationRequested) return;
        var token = closing.Token;
        var groups = library.Collections;
        var standard = ThemeIndex == 0;
        var boxes = standardBoxes;
        var detail = detailsOpen ? detailGame : null;
        var collection = openCollection;
        var visible = detail is not null || !standard ? [] : recent.Skip(Math.Max(0, recentIndex - 5)).Take(11)
            .Select(game => (Game: game, Collection: (SteamCollection?)null))
            .Concat(collection?.Games.Skip(Math.Max(0, memberIndex - 5)).Take(11).Select(game => (Game: game, Collection: (SteamCollection?)collection)) ?? [])
            .Select(item => (item.Game, Title: MatchedTitle(item.Game), item.Collection)).ToArray();
        artworkPrediction?.Cancel();
        if (detail is not null) CancelCollectionPreparation();
        try
        {
            var detailArt = await Task.Run(async () =>
            {
                await artworkWorker.WaitAsync(token).ConfigureAwait(false);
                try
                {
                    using var timing = performance.Measure("Prepare edited artwork");
                    if (detail is not null)
                    {
                        return (Poster: assets.BoxImage(assets.CoverArt(detail), 450),
                            Logo: assets.BoxImage(assets.SteamArt(detail, SteamArtworkSlot.Logo), 900),
                            Backdrop: assets.BoxImage(assets.SteamArt(detail, SteamArtworkSlot.Hero), 1800),
                            Title: MatchedTitle(detail));
                    }
                    if (standard)
                        foreach (var (game, title, context) in visible)
                        {
                            token.ThrowIfCancellationRequested();
                            PrepareGameArtwork(game, assets, groups, boxes, title, context);
                        }
                    return default;
                }
                finally { artworkWorker.Release(); }
            }, token);
            if (ReferenceEquals(theme, assets) && !token.IsCancellationRequested && !libraryRefreshing && !busy)
            {
                using var timing = performance.Measure("Apply edited artwork");
                if (detail is not null && detailsOpen)
                {
                    assets.CoverRevision++;
                    coverShelvesNeedRefresh = true;
                    if (detailGame?.Key == detail.Key)
                    {
                        DetailsTitle.Text = detailArt.Title;
                        DetailPoster.Source = detailArt.Poster;
                        DetailLogo.Source = detailArt.Logo;
                        DetailBackdrop.Source = detailArt.Backdrop;
                        SetDetailPosterCorners();
                        UpdateDetailCase();
                    }
                    return;
                }
                RefreshBackgroundCoverArtwork();
            }
            else if (ReferenceEquals(theme, assets) && !token.IsCancellationRequested)
                QueueMatchedArtworkRefresh();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or
            ArgumentException or NotSupportedException or FormatException or System.Runtime.InteropServices.COMException)
        { log.Write($"Could not refresh edited artwork: {ex}"); }
    }
}
