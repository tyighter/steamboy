using System.Windows;
using System.Windows.Input;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private GameSearchPage? gameSearch;

    private void GameSearchClicked(object sender, RoutedEventArgs e) => Execute(Windows.PadAction.Search);

    private void OpenGameSearch()
    {
        if (busy || theme is null || libraryTools is not null || gameSearch is not null) return;
        CancelHover();
        StopGalleryMovie();
        var previousFocus = Keyboard.FocusedElement;
        var page = new GameSearchPage(this, AllGames(), theme, MatchedTitle, log);
        page.Closed += game =>
        {
            gameSearch = null;
            GameSearchHost.Visibility = Visibility.Collapsed;
            GameSearchHost.Child = null;
            pad.Reset();
            UpdateGameWorkBudget();
            UpdateHorizonAvatarActivity();
            if (previousFocus is UIElement { IsVisible: true, IsEnabled: true } element) element.Focus();
            else Focus();
            if (game is not null) OpenFoundGame(game);
            else if (detailsOpen) ResumeDetailTrailer();
            else UpdateSelectionPreview();
        };
        gameSearch = page;
        GameSearchHost.Child = page;
        GameSearchHost.Visibility = Visibility.Visible;
        UpdateGameWorkBudget();
        UpdateHorizonAvatarActivity();
    }

    private void OpenFoundGame(Game game)
    {
        if (desktopMode)
        {
            settingsOpen = false;
            DesktopLibrary.SelectGame(game);
            Render();
            return;
        }
        CloseDetails();
        settingsOpen = false;
        toolGame = game;
        OpenGameDetails();
    }
}
