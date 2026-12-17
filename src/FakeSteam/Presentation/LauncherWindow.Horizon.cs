using System.Windows;
using System.Windows.Media;
using FakeSteam.Steam;
using FakeSteam.Windows;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private enum HorizonShelf { Sections, AllGames, Collection }
    private bool horizonEnabled, horizonWired;
    private HorizonShelf horizonShelf;
    private int horizonSection, horizonIndex;
    private readonly int[] horizonSectionPositions = new int[3];
    private string? horizonFolderId;

    private bool HorizonHome => horizonEnabled && !detailsOpen && !desktopMode;
    private bool HorizonInFolder => horizonShelf != HorizonShelf.Sections;
    private bool HorizonProfileSelected => !HorizonInFolder && horizonSection == 0 && horizonIndex == 1;
    private SteamCollection? ReadyToPlay => BrowseCollections.FirstOrDefault(collection =>
        string.Equals(collection.Name.Trim(), "Ready to Play", StringComparison.OrdinalIgnoreCase));
    private SteamCollection? HorizonFolder => horizonShelf == HorizonShelf.AllGames ? ReadyToPlay :
        BrowseCollections.FirstOrDefault(collection => collection.Id == horizonFolderId);

    private IReadOnlyList<Game>? horizonFallbackGames;
    private SteamLibrary? horizonFallbackLibrary;
    private IReadOnlyList<Game> HorizonGames
    {
        get
        {
            if (HorizonFolder is { } folder) return folder.Games;
            if (horizonShelf != HorizonShelf.AllGames) return [];
            if (!ReferenceEquals(horizonFallbackLibrary, library))
            {
                horizonFallbackLibrary = library;
                horizonFallbackGames = library.Games.Where(game => game.IsShortcut || game.InstallDirectory is not null)
                    .OrderBy(game => game.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
            }
            return horizonFallbackGames ?? [];
        }
    }

    private SteamCollection[] HorizonFolders => theme is null || horizonSection == 0 ? [] : BrowseCollections
        .Where(collection => theme.Roles.IsConsole(collection) == (horizonSection == 1))
        .OrderBy(collection => collection.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();

    private int HorizonHomeCount => Math.Max(1, recent.Count) + 3;
    private Game? HorizonSelectedGame => HorizonInFolder ? HorizonGames.ElementAtOrDefault(horizonIndex) :
        horizonSection != 0 || horizonIndex == 1 ? null :
        recent.ElementAtOrDefault(horizonIndex == 0 ? 0 : horizonIndex - 1);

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
            HorizonView.SelectRequested += () => Execute(PadAction.Play);
            HorizonView.BackRequested += () => Execute(PadAction.Exit);
            HorizonView.SearchRequested += () => Execute(PadAction.Search);
            HorizonView.OptionsRequested += () => Execute(PadAction.Options);
            HorizonView.SettingsRequested += () => Execute(PadAction.Settings);
            HorizonView.EditAvatarRequested += () => Execute(PadAction.X);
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
        var rowKey = HorizonInFolder ? horizonShelf + ":" + horizonFolderId :
            "section:" + horizonSection;
        HorizonView.Update(theme, library.Collections, rowKey, entries, horizonSection, horizonIndex, HorizonInFolder,
            HorizonInFolder ? HorizonFolder?.Name ?? "Ready to Play" : null, animate);
        var avatar = ReadHorizonAvatar();
        HorizonView.UpdateAvatar(avatar, horizonAvatarManifest, horizonSection == 0 && !HorizonInFolder && !settingsOpen,
            settings.BaseDirectory, log);
        if (preparingForegroundMedia && !settingsOpen) HorizonView.WarmAvatar();
        UpdateHorizonAvatarActivity();

        HorizonView.UpdatePrompts(!settingsOpen, !busy, entries.ElementAtOrDefault(horizonIndex) is { Enabled: true },
            HorizonInFolder || horizonSection > 0, HorizonProfileSelected);
    }

    private void UpdateHorizonAvatarActivity()
    {
        HorizonView.SetAvatarActive(HorizonHome && !settingsOpen && !busy && !avatarEditorOpen && IsVisible && WindowState != WindowState.Minimized);
        UpdateOtherThemeAvatarActivity();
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
            .. recent.Skip(1).Select(game => new HorizonTile(MatchedTitle(game), Game: game)),
            new("All games", "\uE7FC"),
            new("Settings", "\uE713"),
        ];
    }

    private void SelectHorizonSection(int section)
    {
        section = (section % horizonSectionPositions.Length + horizonSectionPositions.Length) % horizonSectionPositions.Length;
        if (section == horizonSection || busy || settingsOpen) return;
        if (!HorizonInFolder) horizonSectionPositions[horizonSection] = horizonIndex;
        horizonShelf = HorizonShelf.Sections;
        horizonFolderId = null;
        horizonSection = section;
        horizonIndex = horizonSectionPositions[section];
        Render(true);
    }

    private void OpenHorizonFolder(HorizonShelf shelf, SteamCollection? folder = null)
    {
        horizonSectionPositions[horizonSection] = horizonIndex;
        horizonShelf = shelf;
        horizonFolderId = folder?.Id;
        horizonIndex = 0;
        Render(true);
    }

    private void OpenHorizonCollectionFromSearch(SteamCollection folder)
    {
        horizonSection = theme?.Roles.IsConsole(folder) == true ? 1 : 2;
        horizonIndex = Math.Max(0, Array.FindIndex(HorizonFolders, item => item.Id == folder.Id));
        OpenHorizonFolder(HorizonShelf.Collection, folder);
    }

    private void LeaveHorizonFolder()
    {
        horizonShelf = HorizonShelf.Sections;
        horizonFolderId = null;
        horizonIndex = horizonSectionPositions[horizonSection];
    }

    private void RestoreHorizonSelection(string? key)
    {
        if (!horizonEnabled || key is null || !HorizonInFolder && horizonSection != 0) return;
        var games = HorizonInFolder ? HorizonGames : recent;
        for (var index = 0; index < games.Count; index++)
        {
            if (games[index].Key != key) continue;
            horizonIndex = HorizonInFolder || index == 0 ? index : index + 1;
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
            if (HorizonFolders.ElementAtOrDefault(horizonIndex) is { } folder) OpenHorizonFolder(HorizonShelf.Collection, folder);
            return;
        }
        if (HorizonSelectedGame is not null) OpenGameDetails();
        else if (horizonIndex == 1) SelectHorizonAvatar(this, selectMain: true);
        else if (horizonIndex == HorizonHomeCount - 2) OpenHorizonFolder(HorizonShelf.AllGames);
        else if (horizonIndex == HorizonHomeCount - 1) Execute(PadAction.Settings);
    }

    private bool NavigateHorizon(PadAction action)
    {
        switch (action)
        {
            case PadAction.Down or PadAction.AddTrailer: SelectHorizonSection(horizonSection - 1); return true;
            case PadAction.Up or PadAction.Details: SelectHorizonSection(horizonSection + 1); return true;
            case PadAction.Previous or PadAction.Next:
                var count = HorizonInFolder ? HorizonGames.Count : horizonSection == 0 ? HorizonHomeCount : HorizonFolders.Length;
                var next = Math.Clamp(horizonIndex + (action == PadAction.Next ? 1 : -1), 0, Math.Max(0, count - 1));
                if (next != horizonIndex)
                {
                    horizonIndex = next;
                    Render(true);
                }
                return true;
            case PadAction.Play: ActivateHorizonTile(); return true;
            case PadAction.X when HorizonProfileSelected:
                if (EditHorizonAvatar(this)) Render(false);
                return true;
            case PadAction.Steam: OpenLibraryTools(); return true;
            case PadAction.Options when HorizonProfileSelected: Execute(PadAction.Settings); return true;
            case PadAction.Options:
                if (Selected is not null) OpenManagement();
                else if (CollectionToEdit is { } collection) EditCollection(this, collection);
                else Execute(PadAction.Settings);
                return true;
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
        WallpaperPoster.Opacity = !home || wallpaperOverride is not null || pendingVideoWallpaper is not null ||
            wallpaperPlayback.VideoFolder is not null ? 1 : 0;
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
