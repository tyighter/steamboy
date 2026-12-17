using System.Text.Json;
using System.Windows;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private bool automaticCoverOverlays;
    private bool cartridgeMediaEnabled = true;
    private bool coverShelvesNeedRefresh;
    private string CoverOverlayPreference => Path.Combine(settings.BaseDirectory, "automatic-cover-overlays.json");
    private string CartridgeMediaPreference => Path.Combine(settings.BaseDirectory, "cartridge-disc-visuals.json");

    private void LoadCoverOverlayPreference()
    {
        automaticCoverOverlays = ReadArtworkPreference(CoverOverlayPreference, false);
        cartridgeMediaEnabled = ReadArtworkPreference(CartridgeMediaPreference, true);
    }

    private bool ReadArtworkPreference(string path, bool fallback)
    {
        try
        {
            if (File.Exists(path)) return JsonSerializer.Deserialize<bool>(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { log.Write($"Could not read {Path.GetFileName(path)}: {ex.Message}"); }
        return fallback;
    }

    private bool SaveArtworkPreference<T>(string path, T value)
    {
        try
        {
            Directory.CreateDirectory(settings.BaseDirectory);
            File.WriteAllText(path + ".pending", JsonSerializer.Serialize(value));
            File.Move(path + ".pending", path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Write($"Could not save {Path.GetFileName(path)}: {ex.Message}");
            SettingsError.Text = "The artwork setting could not be saved.";
            return false;
        }
    }

    private async Task ToggleCoverOverlays()
    {
        var enabled = !automaticCoverOverlays;
        if (SaveArtworkPreference(CoverOverlayPreference, enabled))
        {
            automaticCoverOverlays = enabled;
            if (theme is { } assets) assets.CoverOverlaysEnabled = enabled;
            CancelCollectionPreparation();
            await RefreshEditedArtwork();
        }
        CoverOverlaysButton.IsChecked = automaticCoverOverlays;
    }

    private async void ToggleCoverOverlaysClicked(object sender, RoutedEventArgs e) => await ToggleCoverOverlays();

    private void ToggleCartridgeMedia()
    {
        var enabled = !cartridgeMediaEnabled;
        if (SaveArtworkPreference(CartridgeMediaPreference, enabled))
        {
            cartridgeMediaEnabled = enabled;
            if (theme is { } assets)
            {
                assets.CartridgeMediaEnabled = enabled;
                assets.CoverRevision++;
            }
            nextRecentFeatured = null;
            if (!enabled) ClearLaunchVisuals();
            if (ThemeIndex == 0 && theme is not null) ResetRecent(recent.ElementAtOrDefault(recentIndex)?.Key);
            Render(false);
        }
        CartridgeMediaCheck.IsChecked = cartridgeMediaEnabled;
    }

    private void ToggleCartridgeMediaClicked(object sender, RoutedEventArgs e) => ToggleCartridgeMedia();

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

    private bool recentCoversDirty;
    private void ResetCoverShelves()
    {
        if (coverShelvesNeedRefresh)
            ContinueArtworkWatch("rebuilding the library view after an artwork refresh");
        coverShelvesNeedRefresh = false;
        if (ThemeIndex != 0) return;
        CancelCollectionPreparation();
        if (shelf == Shelf.Recent) SetRecentCovers(refresh: true);
        else recentCoversDirty = true;
        if (openCollection is not null && ReferenceEquals(memberRowAssets, theme) && !collectionOpening)
            MembersRow.RefreshCovers();
        else
        {
            memberRowAssets = null;
            ResetMembers(false);
        }
    }
}
