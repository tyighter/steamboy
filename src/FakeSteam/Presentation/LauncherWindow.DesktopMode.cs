using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using FakeSteam.Steam;
using FakeSteam.Windows;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private bool desktopMode;
    private bool desktopSelectionQueued;
    private SteamLibrary? desktopLibrarySource;
    private CollectionGroups? desktopCollectionGroups;
    private ThemeAssets? desktopArtwork;
    private bool DesktopInput => desktopMode && !settingsOpen;
    private string DesktopModePath => Path.Combine(settings.BaseDirectory, "desktop-mode.json");

    private void SetupDesktopLibrary()
    {
        try
        {
            if (File.Exists(DesktopModePath))
                desktopMode = JsonSerializer.Deserialize<bool>(File.ReadAllText(DesktopModePath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            log.Write($"Could not read desktop mode preference: {ex.Message}");
        }

        DesktopLibrary.GameChanged += QueueDesktopSelection;
        DesktopLibrary.SettingsRequested += () => Execute(PadAction.Settings);
        DesktopLibrary.UpdateFlag.Click += UpdateRecoveryClicked;
        DesktopLibrary.GameMenuItems = game => GameManagementItems(game)
            .Select(item => (item.Label, item.Icon, (Action)(() => OpenDesktopGameAction(game, item))));
        DesktopLibrary.CollectionEditRequested += id => Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
        {
            // Let the context menu finish closing before the editor takes modal focus.
            if (DesktopInput && BrowseCollections.FirstOrDefault(collection => collection.Id == id) is { } collection)
                EditCollection(this, collection);
        });
        DesktopLibrary.SetBinding(IsEnabledProperty, new Binding(nameof(IsEnabled)) { Source = HomeLayout });
        DesktopLibrary.LibraryStatus.SetBinding(TextBlock.TextProperty, new Binding(nameof(TextBlock.Text)) { Source = Status });
        NameScope.SetNameScope(DetailsPanel, NameScope.GetNameScope(this));
        PlaceGameDetails();
    }

    private void OpenDesktopGameAction(Game game, ManagementItem item)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, async () =>
        {
            if (!DesktopInput || busy || detailGame?.Key != game.Key) return;
            OpenManagement();
            await RunManagementItem(item);
        });
    }

    private void PlaceGameDetails()
    {
        MinWidth = desktopMode ? 780 : 480;
        var host = desktopMode ? DesktopLibrary.DetailsHost : ThemedDetailsHost;
        if (DetailsPanel.Parent == host) return;
        ((Panel)DetailsPanel.Parent).Children.Remove(DetailsPanel);
        host.Children.Add(DetailsPanel);
    }

    private void DesktopModeClicked(object sender, RoutedEventArgs e) => SetDesktopMode(DesktopModeCheck.IsChecked == true);

    private void SetDesktopMode(bool enabled)
    {
        if (desktopMode == enabled) return;
        try
        {
            Directory.CreateDirectory(settings.BaseDirectory);
            File.WriteAllText(DesktopModePath + ".pending", JsonSerializer.Serialize(enabled));
            File.Move(DesktopModePath + ".pending", DesktopModePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Write($"Could not save desktop mode preference: {ex.Message}");
            SettingsError.Text = "Desktop mode could not be saved.";
            Render();
            return;
        }

        var wasFullscreen = fullscreen;
        CloseDetails();
        settingsDetailKey = null;
        desktopMode = enabled;
        PlaceGameDetails();
        if (wasFullscreen != fullscreen) ApplyWindowMode();
        else Desktop.StyleCaption(this, desktopMode);
        if (library.Games.Count > 0 && Status.Text is "" or LibraryBrowseHint)
            Status.Text = enabled ? "" : LibraryBrowseHint;
        HidePointer();
        Render();
    }

    private void RenderDesktopLibrary()
    {
        DesktopModeCheck.IsChecked = desktopMode;
        DesktopModeRow.BorderBrush = settingsRow == SettingsRow.DesktopMode ? Brushes.White : Brushes.Transparent;
        DesktopLibrary.Visibility = desktopMode ? Visibility.Visible : Visibility.Collapsed;
        if (!desktopMode || theme is not { } artwork) return;

        HomeLayout.Visibility = Visibility.Hidden;
        FooterLayer.Visibility = Visibility.Hidden;
        DesktopLibrary.IsHitTestVisible = !settingsOpen;
        var groups = GroupedCollections();
        if (!ReferenceEquals(desktopLibrarySource, library) || !ReferenceEquals(desktopCollectionGroups, groups) ||
            !ReferenceEquals(desktopArtwork, artwork))
        {
            desktopLibrarySource = library;
            desktopCollectionGroups = groups;
            desktopArtwork = artwork;
            var collections = BrowseCollections;
            var ordered = groups.SortedConsoleIndices.Concat(groups.SortedGeneralIndices).Select(index => collections[index]);
            DesktopLibrary.ShowLibrary(AllGames(), ordered, artwork);
        }
        QueueDesktopSelection();
    }

    private void QueueDesktopSelection()
    {
        if (!desktopMode) return;
        var game = DesktopLibrary.SelectedGame;
        DesktopLibrary.DetailsHost.Visibility = detailsOpen && detailGame?.Key == game?.Key
            ? Visibility.Visible : Visibility.Hidden;
        if (desktopSelectionQueued || detailsOpen && detailGame == game || !detailsOpen && game is null) return;

        desktopSelectionQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            desktopSelectionQueued = false;
            if (!DesktopInput || closing.IsCancellationRequested || busy || !IsVisible || theme is null) return;
            var selectedGame = DesktopLibrary.SelectedGame;
            if (detailsOpen && detailGame == selectedGame) return;
            CloseDetails();
            if (selectedGame is null) Render();
            else OpenGameDetails();
        });
    }

    private bool NavigateDesktopHome(PadAction action)
    {
        if (!DesktopInput) return false;
        if (action == PadAction.Exit && !mediaExpanded)
        {
            if (detailsOpen && DetailsPanel.IsKeyboardFocusWithin) DesktopLibrary.GameList.Focus();
            else Execute(PadAction.Settings);
            return true;
        }
        if (detailsOpen && !mediaExpanded && action == PadAction.Previous &&
            DetailsPanel.IsKeyboardFocusWithin && detailFocus == DetailFocus.Play)
        {
            DesktopLibrary.GameList.Focus();
            return true;
        }
        if (detailsOpen && (mediaExpanded || DetailsPanel.IsKeyboardFocusWithin))
            return NavigateDetails(action);
        switch (action)
        {
            case PadAction.Previous:
            case PadAction.Up:
                DesktopLibrary.Step(-1);
                return true;
            case PadAction.Down:
                DesktopLibrary.Step(1);
                return true;
            case PadAction.Next:
            case PadAction.Play:
                if (action == PadAction.Play ? DesktopLibrary.OpenSelectedSection() : DesktopLibrary.ToggleSelectedSection(true))
                    return true;
                if (detailsOpen) DetailsPanel.Focus();
                return true;
            case PadAction.Details:
            case PadAction.ContextShortcut:
            case PadAction.AddTrailer:
                return detailsOpen && NavigateDetails(action);
            default:
                return false;
        }
    }

    private void CloseDesktopSettingsClicked(object sender, RoutedEventArgs e) => Execute(PadAction.Settings);

    private bool HandleDesktopKeyboard(KeyEventArgs e)
    {
        if (!DesktopInput || !DesktopLibrary.IsVisible || busy || screenshotReview is not null ||
            managementOpen || matchRequest is not null) return false;
        if (e.Key == Key.F3 || e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            DesktopLibrary.FocusSearch();
            e.Handled = true;
            return true;
        }
        if (DesktopLibrary.GameList.IsKeyboardFocusWithin)
        {
            if (e.Key is Key.Enter or Key.Space)
            {
                if (!e.IsRepeat)
                {
                    if (e.Key == Key.Space) DesktopLibrary.ToggleSelectedSection();
                    else if (!DesktopLibrary.OpenSelectedSection() && detailsOpen) DetailsPanel.Focus();
                }
                e.Handled = true;
                return true;
            }
            if ((e.Key is Key.Left or Key.Right) && DesktopLibrary.ToggleSelectedSection(e.Key == Key.Right))
            {
                e.Handled = true;
                return true;
            }
        }
        if (e.Key is Key.F2 or Key.F5 or Key.F8 or Key.Escape ||
            e.Key is Key.X or Key.Y && Keyboard.FocusedElement is not TextBox && Keyboard.Modifiers == ModifierKeys.None) return false;
        return DesktopLibrary.IsKeyboardFocusWithin &&
            (!ReferenceEquals(Keyboard.FocusedElement, DetailsPanel) || e.Key == Key.Tab);
    }
}
