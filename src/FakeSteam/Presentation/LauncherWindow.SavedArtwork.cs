using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Threading;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private async Task RefreshSavedArtwork(Game game, SteamArtworkSlot slot)
    {
        if (theme is not { } assets || closing.IsCancellationRequested) return;
        DesktopLibrary.RefreshGameArtwork(game, slot);
        if (slot == SteamArtworkSlot.Icon) return;
        if (slot == SteamArtworkSlot.Wide)
        {
            await RefreshEditedArtwork();
            return;
        }
        assets.CoverRevision++;
        coverShelvesNeedRefresh = true;
        if (!detailsOpen || detailGame?.Key != game.Key)
        {
            QueueMatchedArtworkRefresh();
            return;
        }
        var (target, width) = slot switch
        {
            SteamArtworkSlot.Poster => (DetailPoster, 450),
            SteamArtworkSlot.Logo => (DetailLogo, 900),
            SteamArtworkSlot.Hero => (DetailBackdrop, 1800),
            _ => ((Image?)null, 0)
        };
        if (target is null) return;

        var token = closing.Token;
        var revision = manualArtworkRevisions.GetValueOrDefault((game.Key, slot));
        bool IsCurrent() => ReferenceEquals(theme, assets) && detailsOpen && detailGame?.Key == game.Key &&
            manualArtworkRevisions.GetValueOrDefault((game.Key, slot)) == revision;
        void ReportPreviewFailure(string reason)
        {
            log.Write($"Artwork saved but preview refresh failed ({game.Key}, {slot}): {reason}");
            if (!token.IsCancellationRequested && IsCurrent())
                DetailStatus.Text = "Image saved in Steam. The live preview couldn’t refresh.";
        }

        try
        {
            var image = await Task.Run(async () =>
            {
                await artworkWorker.WaitAsync(token).ConfigureAwait(false);
                try
                {
                    var path = slot == SteamArtworkSlot.Poster ? assets.CoverArt(game) : assets.SteamArt(game, slot);
                    return assets.BoxImage(path, width);
                }
                finally { artworkWorker.Release(); }
            }, token);

            await Dispatcher.InvokeAsync(() =>
            {
                if (!IsCurrent()) return;
                if (image is null)
                {
                    ReportPreviewFailure("The preview image could not be decoded.");
                    return;
                }
                if (!ReferenceEquals(target.Source, image)) target.Source = image;
                log.Write($"Artwork preview applied ({game.Key}, {slot}).");
            }, DispatcherPriority.ContextIdle, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or
            InvalidOperationException or NotSupportedException or FormatException or COMException)
        { ReportPreviewFailure(ex.ToString()); }
    }
}
