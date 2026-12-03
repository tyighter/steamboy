using System.Windows;
using System.Windows.Media;
using FakeSteam.Steam;
using FakeSteam.Windows;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private bool horizonEnabled, horizonWired, horizonAllGames;
    private int horizonSection, horizonIndex;
    private readonly int[] horizonSectionPositions = new int[3];
    private string? horizonFolderId;

    private bool HorizonHome => horizonEnabled && !detailsOpen;
    private bool HorizonInFolder => horizonAllGames || horizonFolderId is not null;
    private SteamCollection? ReadyToPlay => library.Collections.FirstOrDefault(collection =>
        string.Equals(collection.Name.Trim(), "Ready to Play", StringComparison.OrdinalIgnoreCase));
    private SteamCollection? HorizonFolder => horizonAllGames ? ReadyToPlay :
        library.Collections.FirstOrDefault(collection => collection.Id == horizonFolderId);

    private IReadOnlyList<Game>? horizonFallbackGames;
    private SteamLibrary? horizonFallbackLibrary;
    private IReadOnlyList<Game> HorizonGames
    {
        get
        {
            if (HorizonFolder is { } folder) return folder.Games;
            if (!horizonAllGames) return [];
            if (!ReferenceEquals(horizonFallbackLibrary, library))
            {
                horizonFallbackLibrary = library;
                horizonFallbackGames = library.Games.Where(game => game.IsShortcut || game.InstallDirectory is not null)
                    .OrderBy(game => game.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
            }
            return horizonFallbackGames ?? [];
        }
    }

    private SteamCollection[] HorizonFolders => theme is null || horizonSection == 0 ? [] : library.Collections
        .Where(collection => theme.Roles.IsConsole(collection) == (horizonSection == 1))
        .OrderBy(collection => collection.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();

    private Game? HorizonSelectedGame => HorizonInFolder ? HorizonGames.ElementAtOrDefault(horizonIndex) :
        horizonSection == 0 && horizonIndex == 0 ? recent.FirstOrDefault() : null;

    private void RenderHorizon(bool animate)
    {
        var home = HorizonHome;
        var wallpaperFrameChanged = (HorizonBackground.Visibility == Visibility.Visible) != home;
        HorizonBackground.Visibility = home ? Visibility.Visible : Visibility.Collapsed;
        HorizonView.Visibility = HorizonBackground.Visibility;
        if (wallpaperFrameChanged) FrameWallpaper();
        if (!home || theme is null) return;

        HomeLayout.Visibility = Visibility.Hidden;
        HoverLayer.Visibility = Visibility.Hidden;
        SceneSurface.Effect = null;
        if (!horizonWired)
        {
            horizonWired = true;
            HorizonView.SectionChosen += SelectHorizonSection;
            HorizonView.TileChosen += index =>
            {
                if (busy || settingsOpen) return;
                horizonIndex = index;
                ActivateHorizonTile();
            };
            HorizonView.MouseWheel += (_, e) =>
            {
                if (!busy && !settingsOpen) SelectHorizonSection(horizonSection + (e.Delta > 0 ? 1 : -1));
                e.Handled = true;
            };
        }

        if (horizonFolderId is not null && HorizonFolder is null) LeaveHorizonFolder();
        var entries = HorizonEntries();
        horizonIndex = Math.Clamp(horizonIndex, 0, Math.Max(0, entries.Length - 1));
        var rowKey = HorizonInFolder ? horizonAllGames ? "ready-to-play" : "folder:" + horizonFolderId :
            "section:" + horizonSection;
        HorizonView.Update(theme, library.Collections, rowKey, entries, horizonSection, horizonIndex, HorizonInFolder,
            HorizonInFolder ? HorizonFolder?.Name ?? "Ready to Play" : null, animate);

        if (settingsOpen) return;
        BackButton.Visibility = HorizonInFolder || horizonSection > 0 ? Visibility.Visible : Visibility.Collapsed;
        PreviousCollectionButton.Visibility = NextCollectionButton.Visibility = Visibility.Visible;
        PreviousCollectionButton.Content = "Previous section";
        NextCollectionButton.Content = "Next section";
        PreviousCollectionButton.IsEnabled = !busy && horizonSection > 0;
        NextCollectionButton.IsEnabled = !busy && horizonSection < 2;
        PlayButton.Content = horizonSection == 0 && !HorizonInFolder && horizonIndex == 3 ? "Settings" : "Open";
        PlayButton.IsEnabled = !busy && entries.ElementAtOrDefault(horizonIndex) is { Enabled: true };
    }

    private HorizonTile[] HorizonEntries()
    {
        if (HorizonInFolder) return HorizonGames.Select(game => new HorizonTile(MatchedTitle(game), Game: game)).ToArray();
        if (horizonSection != 0)
            return HorizonFolders.Select(folder => new HorizonTile(folder.Name, "\uE8B7", Collection: folder)).ToArray();

        LoadBladesProfile();
        RefreshBladesAccountStatistics();
        var installed = library.Games.Count(game => game.IsShortcut || game.InstallDirectory is not null);
        var statistics = new[]
        {
            bladesStatistics.Level is { } level ? $"Level {level:N0}" : null,
            bladesStatistics.Achievements is { } achievements ? $"{achievements:N0} achievements" : null,
            $"{installed:N0} installed"
        };
        var latest = recent.FirstOrDefault();
        return
        [
            latest is null ? new("Recently played", "\uE81C", Enabled: false) : new(MatchedTitle(latest), Game: latest, Featured: true),
            new(bladesAccount, "\uE77B", Image: bladesAvatar,
                Subtitle: string.Join("  ·  ", statistics.OfType<string>()), Account: true),
            new("All games", "\uE7FC"),
            new("Settings", "\uE713"),
        ];
    }

    private void SelectHorizonSection(int section)
    {
        section = Math.Clamp(section, 0, 2);
        if (section == horizonSection || busy || settingsOpen) return;
        if (!HorizonInFolder) horizonSectionPositions[horizonSection] = horizonIndex;
        horizonAllGames = false;
        horizonFolderId = null;
        horizonSection = section;
        horizonIndex = horizonSectionPositions[section];
        Render(true);
    }

    private void OpenHorizonFolder(SteamCollection? folder, bool allGames)
    {
        horizonSectionPositions[horizonSection] = horizonIndex;
        horizonAllGames = allGames;
        horizonFolderId = allGames ? null : folder?.Id;
        horizonIndex = 0;
        Render(true);
    }

    private void OpenHorizonCollectionFromSearch(SteamCollection folder)
    {
        horizonSection = theme?.Roles.IsConsole(folder) == true ? 1 : 2;
        horizonIndex = Math.Max(0, Array.FindIndex(HorizonFolders, item => item.Id == folder.Id));
        OpenHorizonFolder(folder, false);
    }

    private void LeaveHorizonFolder()
    {
        horizonAllGames = false;
        horizonFolderId = null;
        horizonIndex = horizonSectionPositions[horizonSection];
    }

    private void RestoreHorizonSelection(string? key)
    {
        if (!horizonEnabled || !HorizonInFolder || key is null) return;
        for (var index = 0; index < HorizonGames.Count; index++)
        {
            if (HorizonGames[index].Key != key) continue;
            horizonIndex = index;
            return;
        }
    }

    private void ActivateHorizonTile()
    {
        if (HorizonInFolder)
        {
            if (HorizonSelectedGame is not null) OpenGameDetails();
            return;
        }
        if (horizonSection > 0)
        {
            if (HorizonFolders.ElementAtOrDefault(horizonIndex) is { } folder) OpenHorizonFolder(folder, false);
            return;
        }
        switch (horizonIndex)
        {
            case 0: if (HorizonSelectedGame is not null) OpenGameDetails(); break;
            case 1: Execute(PadAction.Steam); break;
            case 2: OpenHorizonFolder(null, true); break;
            case 3: Execute(PadAction.Settings); break;
        }
    }

    private bool NavigateHorizon(PadAction action)
    {
        switch (action)
        {
            case PadAction.Down or PadAction.AddTrailer: SelectHorizonSection(horizonSection - 1); return true;
            case PadAction.Up or PadAction.Details: SelectHorizonSection(horizonSection + 1); return true;
            case PadAction.Previous or PadAction.Next:
                var count = HorizonInFolder ? HorizonGames.Count : horizonSection == 0 ? 4 : HorizonFolders.Length;
                var next = Math.Clamp(horizonIndex + (action == PadAction.Next ? 1 : -1), 0, Math.Max(0, count - 1));
                if (next != horizonIndex)
                {
                    horizonIndex = next;
                    Render(true);
                }
                return true;
            case PadAction.Play: ActivateHorizonTile(); return true;
            case PadAction.Exit:
                if (HorizonInFolder) { LeaveHorizonFolder(); Render(true); }
                else SelectHorizonSection(0);
                return true;
            default: return false;
        }
    }

    private readonly RectangleGeometry horizonSkyClip = new();
    private void UpdateHorizonWallpaper()
    {
        var home = HorizonHome;
        StandardWallpaperTint.Visibility = home ? Visibility.Collapsed : Visibility.Visible;
        if (home)
        {
            horizonSkyClip.Rect = new Rect(0, 0, WallpaperLayer.ActualWidth,
                WallpaperLayer.ActualHeight * HorizonLandscape.SkyFraction);
            WallpaperLayer.Clip = horizonSkyClip;
        }
        else WallpaperLayer.Clip = null;
        WallpaperPoster.Opacity = !home || wallpaperOverride is { } path && !IsWallpaperVideo(path) ? 1 : 0;
        WallpaperLayer.Opacity = !home || wallpaperOverride is not null || pendingVideoWallpaper is not null ||
            wallpaperPlayback.VideoFolder is not null ? 1 : 0;
    }

    private string? HorizonDropFile(DragEventArgs e)
    {
        if (!HorizonHome || settingsOpen || busy ||
            e.GetPosition(HorizonView).Y >= HorizonView.ActualHeight * HorizonLandscape.SkyFraction ||
            e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: 1 } files || !File.Exists(files[0]))
            return null;
        return Path.GetExtension(files[0]).ToLowerInvariant() switch
        {
            ".mp4" or ".png" or ".jpg" or ".jpeg" or ".bmp" or ".webp" or ".gif" or ".tif" or ".tiff" => files[0],
            _ => null
        };
    }

    private void HorizonDragOver(object sender, DragEventArgs e)
    {
        e.Effects = HorizonDropFile(e) is not null ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void HorizonDrop(object sender, DragEventArgs e)
    {
        var file = HorizonDropFile(e);
        e.Effects = file is not null ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
        if (file is not null) ApplyPickedWallpaper(file);
    }
}
