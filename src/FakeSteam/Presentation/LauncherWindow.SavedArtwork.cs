using System.Windows.Controls;
using System.Windows.Threading;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private async Task RefreshSavedArtwork(Game game, SteamArtworkSlot slot)
    {
        if (theme is not { } assets || closing.IsCancellationRequested) return;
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
        var image = await Task.Run(() => assets.BoxImage(slot == SteamArtworkSlot.Poster
            ? assets.CoverArt(game) : assets.SteamArt(game, slot), width), token);
        await Dispatcher.InvokeAsync(() =>
        {
            if (ReferenceEquals(theme, assets) && detailsOpen && detailGame?.Key == game.Key &&
                manualArtworkRevisions.GetValueOrDefault((game.Key, slot)) == revision &&
                !ReferenceEquals(target.Source, image))
                target.Source = image;
        }, DispatcherPriority.Background, token);
        log.Write($"Artwork preview applied ({game.Key}, {slot}).");
    }
}
