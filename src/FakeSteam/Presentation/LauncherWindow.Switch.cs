using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FakeSteam.Steam;
using FakeSteam.Windows;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private bool switchEnabled, switchDark, switchWired, switchFooterColored;
    private string switchTabKey = "recents";
    private string? switchFolderId;
    private int switchIndex;
    private readonly Dictionary<string, int> switchPositions = [];

    private string SwitchDarkPath => Path.Combine(settings.BaseDirectory, "switch-dark.json");
    private bool SwitchHome => switchEnabled && !detailsOpen && !desktopMode;
    private string SwitchRow => switchFolderId is { } id ? "folder/" + id : switchTabKey;
    private bool SwitchBrowsingCollections => switchTabKey == "collections" && switchFolderId is null;
    private SteamCollection? SwitchFolder => switchFolderId is { } id
        ? XmbCollections.FirstOrDefault(collection => collection.Id == id) : null;
    private SteamCollection? SwitchConsole => switchTabKey.StartsWith("console/", StringComparison.Ordinal)
        ? XmbConsoles.FirstOrDefault(collection => "console/" + collection.Id == switchTabKey) : null;
    private IReadOnlyList<Game> SwitchGames => switchTabKey == "recents" ? recent :
        SwitchFolder?.Games ?? SwitchConsole?.Games ?? [];
    private int SwitchItemCount => SwitchBrowsingCollections ? XmbCollections.Length : SwitchGames.Count;
    private Game? SwitchSelected => SwitchGames.ElementAtOrDefault(switchIndex);
    private SteamCollection? SwitchCollectionContext => SwitchFolder ?? SwitchConsole ??
        (SwitchBrowsingCollections ? XmbCollections.ElementAtOrDefault(switchIndex) : null);
    private SwitchTab[] SwitchTabs => [new("recents", "Recents"),
        .. XmbConsoles.Select(console => new SwitchTab("console/" + console.Id, console.Name, console)),
        new("collections", "Collections"), new("settings", "Settings")];

    private void LoadSwitchDark()
    {
        try
        {
            if (File.Exists(SwitchDarkPath)) switchDark = JsonSerializer.Deserialize<bool>(File.ReadAllText(SwitchDarkPath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            log.Write($"Could not load Switch dark mode: {ex.Message}");
        }
        SwitchDarkCheck.IsChecked = switchDark;
    }

    private void SwitchDarkClicked(object sender, RoutedEventArgs e) => SetSwitchDark(SwitchDarkCheck.IsChecked == true);

    private void SetSwitchDark(bool dark)
    {
        if (switchDark == dark) return;
        try
        {
            Directory.CreateDirectory(settings.BaseDirectory);
            File.WriteAllText(SwitchDarkPath + ".pending", JsonSerializer.Serialize(dark));
            File.Move(SwitchDarkPath + ".pending", SwitchDarkPath, overwrite: true);
            switchDark = dark;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Write($"Could not save Switch dark mode: {ex.Message}");
            Status.Text = "Dark mode could not be saved.";
        }
        SwitchDarkCheck.IsChecked = switchDark;
        Render();
    }

    private void RenderSwitch(bool animate)
    {
        var home = SwitchHome;
        SwitchView.Visibility = home ? Visibility.Visible : Visibility.Collapsed;
        if (!home || theme is null) return;
        HomeLayout.Visibility = HoverLayer.Visibility = Visibility.Hidden;
        SceneSurface.Effect = null;
        if (!switchWired)
        {
            switchWired = true;
            SwitchView.TileChosen += index =>
            {
                if (busy || settingsOpen) return;
                switchIndex = index;
                ActivateSwitchTile();
            };
            SwitchView.TabChosen += index =>
            {
                if (busy || settingsOpen) return;
                SelectSwitchTab(index);
                if (switchTabKey == "settings") ActivateSwitchTile();
            };
            SwitchView.TileStep += MoveSwitchTile;
            SwitchView.TabStepRequested += step => Execute(step < 0 ? PadAction.AddTrailer : PadAction.Details);
            SwitchView.VisibleGamesChanged += QueueSquareArtwork;
        }

        var tabs = SwitchTabs;
        var tabIndex = Array.FindIndex(tabs, tab => tab.Key == switchTabKey);
        if (tabIndex < 0) { SetSwitchRow("recents"); tabIndex = 0; }
        if (switchFolderId is not null && SwitchFolder is null) SetSwitchRow("collections");
        switchIndex = Math.Clamp(switchIndex, 0, Math.Max(0, SwitchItemCount - 1));
        var tiles = SwitchBrowsingCollections
            ? XmbCollections.Select(folder => new SwitchTile(folder.Id, folder.Name, Collection: folder)).ToArray()
            : SwitchGames.Select(game => new SwitchTile(game.Key, MatchedTitle(game), Game: game)).ToArray();
        var empty = switchTabKey switch
        {
            "settings" => "Open Settings to customize SteamBoy.",
            "recents" => "No recently played games.",
            "collections" when SwitchBrowsingCollections => "No collections.",
            _ => "No games in this collection."
        };
        SwitchView.Update(theme, SwitchRow, tabs, tiles, tabIndex, switchIndex, SwitchFolder?.Name ?? tabs[tabIndex].Title,
            empty, switchDark, switchCoverMode, animate);
        LoadBladesProfile();
        SwitchView.UpdateProfile(theme.BoxImage(bladesAvatar, 144), bladesAccount);
        SwitchView.SetCategoryNavigationEnabled(!busy && !settingsOpen);
        if (settingsOpen) return;

        PreviousCollectionButton.Visibility = NextCollectionButton.Visibility = Visibility.Collapsed;
        BackButton.Visibility = tabIndex > 0 ? Visibility.Visible : Visibility.Collapsed;
        PlayButton.Content = switchTabKey == "settings" ? "Settings" : "Open";
        PlayButton.IsEnabled = !busy && (tiles.Length > 0 || switchTabKey == "settings");
    }

    private void UpdateSwitchFooter()
    {
        var colorHome = SwitchHome && !settingsOpen;
        var colorSettings = switchEnabled && !desktopMode && settingsOpen;
        if (!colorHome && !colorSettings && !switchFooterColored) return;
        switchFooterColored = colorHome || colorSettings;
        SteamButton.Visibility = colorHome || colorSettings && settingsRow != SettingsRow.Wallpaper ? Visibility.Collapsed : Visibility.Visible;
        SettingsButton.Visibility = colorHome || colorSettings ? Visibility.Collapsed : Visibility.Visible;
        XButton.Visibility = colorSettings && !XButton.IsEnabled ? Visibility.Collapsed : Visibility.Visible;
        LibraryToolsPrompt.Visibility = colorSettings ? Visibility.Collapsed : Visibility.Visible;
        foreach (var button in SettingsDescendants(HomePrompts).OfType<Button>())
            button.Foreground = colorHome ? SwitchView.FooterInk : colorSettings ? (Brush)Resources["SettingsTextBrush"] : Brushes.White;
    }

    private void SetSwitchRow(string tab, string? folder = null)
    {
        switchPositions[SwitchRow] = switchIndex;
        switchTabKey = tab;
        switchFolderId = folder;
        switchIndex = Math.Clamp(switchPositions.GetValueOrDefault(SwitchRow), 0, Math.Max(0, SwitchItemCount - 1));
    }

    private void SelectSwitchTab(int index)
    {
        if (busy || settingsOpen) return;
        var tabs = SwitchTabs;
        var tab = tabs[Math.Clamp(index, 0, tabs.Length - 1)];
        if (tab.Key == switchTabKey) return;
        SetSwitchRow(tab.Key);
        Render(true);
    }

    private void OpenSwitchCollection(SteamCollection collection)
    {
        var key = "console/" + collection.Id;
        if (XmbConsoles.Any(console => console.Id == collection.Id)) SetSwitchRow(key);
        else
        {
            SetSwitchRow("collections");
            switchIndex = Math.Max(0, Array.FindIndex(XmbCollections, folder => folder.Id == collection.Id));
            SetSwitchRow("collections", collection.Id);
        }
        Render(true);
    }

    private void RestoreSwitchSelection(string? key)
    {
        if (key is null) return;
        for (var index = 0; index < SwitchGames.Count; index++)
        {
            if (SwitchGames[index].Key != key) continue;
            switchIndex = index;
            return;
        }
    }

    private void ActivateSwitchTile()
    {
        if (switchTabKey == "settings") Execute(PadAction.Settings);
        else if (SwitchBrowsingCollections && XmbCollections.ElementAtOrDefault(switchIndex) is { } folder)
            OpenSwitchCollection(folder);
        else if (SwitchSelected is not null) OpenGameDetails();
    }

    private void MoveSwitchTile(int step)
    {
        if (busy || settingsOpen) return;
        var next = Math.Clamp(switchIndex + step, 0, Math.Max(0, SwitchItemCount - 1));
        if (next == switchIndex) return;
        switchIndex = next;
        Render(true);
    }

    private bool NavigateSwitch(PadAction action)
    {
        switch (action)
        {
            case PadAction.AddTrailer or PadAction.Details:
                var index = Array.FindIndex(SwitchTabs, tab => tab.Key == switchTabKey);
                SelectSwitchTab(index + (action == PadAction.Details ? 1 : -1));
                return true;
            case PadAction.Previous or PadAction.Next:
                MoveSwitchTile(action == PadAction.Next ? 1 : -1);
                return true;
            case PadAction.Play:
                ActivateSwitchTile();
                return true;
            case PadAction.Exit:
                SetSwitchRow(switchFolderId is not null ? "collections" : "recents");
                Render(true);
                return true;
            case PadAction.Up or PadAction.Down:
                return true;
            default:
                return false;
        }
    }
}
