using System.Globalization;
using System.Text.Json;
using System.Windows;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private bool pcCoverOverlays = true, mergePcCollections;
    private int spineWidthPixels;
    private string PcOverlayPath => Path.Combine(settings.BaseDirectory, "pc-cover-overlays.json");
    private string PcCollectionsPath => Path.Combine(settings.BaseDirectory, "merge-pc-collections.json");
    private string SpineWidthPath => Path.Combine(settings.BaseDirectory, "spine-width-pixels.json");

    private void LoadPcArtworkSettings()
    {
        pcCoverOverlays = ReadArtworkPreference(PcOverlayPath, true);
        mergePcCollections = ReadArtworkPreference(PcCollectionsPath, false);
        try
        {
            if (File.Exists(SpineWidthPath)) spineWidthPixels = Math.Clamp(JsonSerializer.Deserialize<int>(File.ReadAllText(SpineWidthPath)), 0, 600);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { log.Write($"Could not read the universal spine width: {ex.Message}"); }
    }

    private async Task TogglePcOverlays()
    {
        if (SaveArtworkPreference(PcOverlayPath, !pcCoverOverlays))
        {
            pcCoverOverlays = !pcCoverOverlays;
            if (theme is { } assets) assets.PcCoverOverlaysEnabled = pcCoverOverlays;
            CancelCollectionPreparation();
            await RefreshEditedArtwork();
        }
        PcCoverOverlaysCheck.IsChecked = pcCoverOverlays;
    }

    private void TogglePcCollections()
    {
        if (SaveArtworkPreference(PcCollectionsPath, !mergePcCollections))
        {
            CancelCollectionPreparation();
            UpdateCollectionSnapshot(library.Collections, mergePc: !mergePcCollections);
            RefreshCollectionArtwork();
        }
        MergePcCollectionsCheck.IsChecked = mergePcCollections;
    }

    private async Task<string?> SaveSpineWidth(string text)
    {
        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var pixels) || pixels is < 0 or > 600)
            return "Enter a whole number from 0 to 600 px. Use 0 to turn the override off.";
        if (pixels != spineWidthPixels)
        {
            if (!SaveArtworkPreference(SpineWidthPath, pixels)) return "The spine width could not be saved.";
            spineWidthPixels = pixels;
            if (theme is { } assets) assets.SpineWidthPixels = pixels;
            CancelCollectionPreparation();
            await RefreshEditedArtwork();
        }
        SpineWidthField.Text = spineWidthPixels.ToString(CultureInfo.InvariantCulture);
        return null;
    }

    private void EditSpineWidth()
    {
        var sheet = new ControllerSheet(this, "Universal spine width (px)", ThemeIndex, search: true);
        sheet.Query.Text = spineWidthPixels.ToString(CultureInfo.InvariantCulture);
        sheet.Query.MaxLength = 3;
        sheet.SetRows(["Save width"]);
        sheet.Status.Text = "Use 0 to turn the override off.";
        sheet.Chosen += async _ =>
        {
            if (sheet.Working) return;
            sheet.Working = true;
            try
            {
                if (await SaveSpineWidth(sheet.Query.Text) is { } error) sheet.Status.Text = error;
                else sheet.Close();
            }
            finally { sheet.Working = false; }
        };
        sheet.ShowDialog();
        pad.Reset();
    }

    private async void PcCoverOverlaysClicked(object sender, RoutedEventArgs e) => await TogglePcOverlays();
    private void MergePcCollectionsClicked(object sender, RoutedEventArgs e) => TogglePcCollections();
}
