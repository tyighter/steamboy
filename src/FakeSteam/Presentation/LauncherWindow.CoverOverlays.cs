using System.Text.Json;
using System.Windows;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private bool automaticCoverOverlays;
    private bool coverShelvesNeedRefresh;
    private string CoverOverlayPreference => Path.Combine(settings.BaseDirectory, "automatic-cover-overlays.json");

    private void LoadCoverOverlayPreference()
    {
        try
        {
            if (File.Exists(CoverOverlayPreference))
                automaticCoverOverlays = JsonSerializer.Deserialize<bool>(File.ReadAllText(CoverOverlayPreference));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { log.Write($"Could not load automatic cover overlays preference: {ex.Message}"); }
    }

    private void ToggleCoverOverlays()
    {
        var enabled = !automaticCoverOverlays;
        try
        {
            Directory.CreateDirectory(settings.BaseDirectory);
            File.WriteAllText(CoverOverlayPreference + ".pending", JsonSerializer.Serialize(enabled));
            File.Move(CoverOverlayPreference + ".pending", CoverOverlayPreference, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Write($"Could not save automatic cover overlays preference: {ex.Message}");
            Status.Text = "Cover overlay setting could not be saved.";
            return;
        }
        automaticCoverOverlays = enabled;
        if (theme is { } assets) assets.CoverOverlaysEnabled = enabled;
        RefreshCoverArtwork();
    }

    private void ToggleCoverOverlaysClicked(object sender, RoutedEventArgs e) => ToggleCoverOverlays();

    private void RefreshCoverArtwork()
    {
        if (theme is { } assets)
        {
            assets.CoverRevision++;
            ResetCoverShelves();
            if (detailsOpen && detailGame is { } game)
            {
                DetailsTitle.Text = MatchedTitle(game);
                DetailPoster.Source = assets.BoxImage(assets.CoverArt(game), 450);
                DetailLogo.Source = assets.BoxImage(assets.SteamArt(game, SteamArtworkSlot.Logo), 900);
                DetailBackdrop.Source = assets.BoxImage(assets.SteamArt(game, SteamArtworkSlot.Hero), 1800);
            }
        }
        if (!detailsOpen) Render(false);
    }

    private void ResetCoverShelves()
    {
        if (coverShelvesNeedRefresh)
            ContinueArtworkWatch("rebuilding the library view after an artwork refresh");
        coverShelvesNeedRefresh = false;
        if (ThemeIndex != 0) return;
        ResetRecent(recent.ElementAtOrDefault(recentIndex)?.Key);
        memberRowAssets = null;
        ResetMembers(false);
    }
}
