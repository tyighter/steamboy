using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using FakeSteam.Windows;

namespace FakeSteam.Presentation;

public partial class GameSearchPage : UserControl
{
    private sealed record Entry(Game Game, string Title, string Key, string? Alias);
    private readonly OnScreenKeyboard keys = new(showShortcuts: false);
    private readonly Entry[] index;
    private readonly ThemeAssets assets;
    private readonly LauncherLog log;
    private readonly Button browse, open, back, previous, next;
    private Entry[] matches = [];
    private int first, selected = -1;
    private volatile int revision;
    private const int PageSize = 6;
    internal event Action<Game?>? Closed;

    internal GameSearchPage(LauncherWindow owner, IReadOnlyList<Game> games, ThemeAssets assets,
        Func<Game, string> displayTitle, LauncherLog log)
    {
        InitializeComponent();
        this.assets = assets;
        this.log = log;
        var palette = owner.MenuPalette;
        var theme = owner.DialogThemeIndex;
        palette.Apply(Resources);
        StandardControls.ApplyPalette(Resources, theme);
        PromptInput.SetSolidGlyphs(this, theme == 5);
        FontFamily = new FontFamily(theme == 1 ? "Consolas" : "Segoe UI");
        if (theme is 2 or 4) Heading.FontWeight = FontWeights.Light;
        if (theme == 2)
        {
            Background = HorizonLandscape.Gradient("#184674", "#102F55", "#051128");
            Wave.Visibility = Visibility.Visible;
        }
        if (theme == 4) Landscape.Visibility = Visibility.Visible;
        if (theme == 5) Heading.Foreground = palette.Accent;

        index = games.Select(game =>
        {
            var title = displayTitle(game);
            return new Entry(game, title, LibrarySearch.Key(title), title == game.Name ? null : LibrarySearch.Key(game.Name));
        }).ToArray();

        KeyboardHost.Child = keys;
        keys.ApplyPalette(palette);
        keys.Attach(Query);
        keys.Accepted += Browse;
        keys.PreviewMouseLeftButtonDown += (_, _) => Select(-1);
        Query.PreviewMouseLeftButtonDown += (_, _) => Select(-1);
        Query.TextChanged += (_, _) => Search();
        Loaded += (_, _) => Query.Focus();
        Unloaded += (_, _) => revision++;
        MouseWheel += (_, e) => { Page(e.Delta > 0 ? -1 : 1); e.Handled = true; };

        Button Prompt(Panel panel, string tag, string key, string label, PadAction action)
        {
            var button = new Button
            {
                Style = (Style)owner.FindResource(theme == 3 ? "BladesPrompt" : "XboxPrompt"),
                Tag = tag, Content = label, FontSize = 19, Focusable = false, Foreground = palette.Ink,
                Margin = new Thickness(4, 0, 4, 0)
            };
            PromptInput.SetKeyLabel(button, key);
            button.Click += (_, _) => Navigate(action);
            panel.Children.Add(button);
            return button;
        }
        previous = Prompt(Paging, "LB", "PgUp", "Previous", PadAction.AddTrailer);
        next = Prompt(Paging, "RB", "PgDn", "Next", PadAction.Details);
        Prompt(Actions, "X", "Bksp", "Backspace", PadAction.X);
        browse = Prompt(Actions, "Menu", "Enter", "Results", PadAction.Search);
        open = Prompt(Actions, "A", "Enter", "Open", PadAction.Play);
        back = Prompt(Actions, "B", "Esc", "Back", PadAction.Exit);
        Search();
    }

    private void Search()
    {
        var terms = Query.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(LibrarySearch.Key).Where(term => term.Length > 0).ToArray();
        bool Matches(string title) => terms.All(word => title.Contains(word, StringComparison.Ordinal));
        matches = terms.Length == 0 ? [] : index.Where(entry => Matches(entry.Key) ||
            entry.Alias is not null && Matches(entry.Alias)).ToArray();
        Placeholder.Visibility = Query.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Empty.Visibility = matches.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Hint.Text = terms.Length == 0 ? (index.Length == 1 ? "Search 1 game" : $"Search across {index.Length:N0} games") : "No matching games";
        first = 0;
        RenderPage();
        Select(-1);
    }

    private void RenderPage()
    {
        revision++;
        Results.Children.Clear();
        var end = Math.Min(first + PageSize, matches.Length);
        // Keep the cover size stable as a query narrows to a single result.
        Results.Columns = Math.Max(1, end - first);
        Results.Width = Results.Columns * 224;
        Count.Text = matches.Length switch
        {
            0 => "",
            1 => "1 result",
            var total when total > PageSize => $"{first + 1:N0}\u2013{end:N0} of {total:N0} results",
            var total => $"{total:N0} results"
        };
        Paging.Visibility = matches.Length > PageSize ? Visibility.Visible : Visibility.Collapsed;
        previous.IsEnabled = first > 0;
        next.IsEnabled = end < matches.Length;
        for (var i = first; i < end; i++)
        {
            var entry = matches[i];
            var cover = new Image { Stretch = Stretch.Uniform };
            var caption = new TextBlock
            {
                Text = entry.Title, FontSize = 17, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Height = 46,
                TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed
            };
            var platform = new TextBlock
            {
                Text = assets.SearchPlatform(entry.Game), FontSize = 16, Opacity = .85,
                TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
            };
            var fallback = new TextBlock
            {
                Text = entry.Title, TextWrapping = TextWrapping.Wrap, FontSize = 22, TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
            };
            var body = new DockPanel();
            DockPanel.SetDock(platform, Dock.Bottom);
            DockPanel.SetDock(caption, Dock.Bottom);
            body.Children.Add(platform);
            body.Children.Add(caption);
            body.Children.Add(new Grid { Children = { fallback, cover } });
            var tile = new ToggleButton { Content = body, Style = (Style)Resources["CoverButton"], ToolTip = entry.Title };
            AutomationProperties.SetName(tile, $"{entry.Title}, {platform.Text}");
            tile.Click += (_, _) => Closed?.Invoke(entry.Game);
            Results.Children.Add(tile);
            _ = LoadCover(entry.Game, cover, caption, fallback, revision);
        }
    }

    private async Task LoadCover(Game game, Image cover, TextBlock caption, TextBlock fallback, int request)
    {
        try
        {
            // Only decode the visible page once rapid typing has settled.
            await Task.Delay(90).ConfigureAwait(false);
            if (request != revision) return;
            var image = assets.BoxImage(assets.CoverArt(game), 260);
            if (image is null) return;
            await Dispatcher.InvokeAsync(() =>
            {
                if (request != revision) return;
                cover.Source = image;
                fallback.Visibility = Visibility.Collapsed;
                caption.Visibility = Visibility.Visible;
            });
        }
        catch (Exception ex) { log.Write($"Search cover ({game.Key}): {ex.Message}"); }
    }

    private void Select(int position)
    {
        if (position >= 0 && position / PageSize * PageSize != first)
        {
            first = position / PageSize * PageSize;
            RenderPage();
        }
        selected = position;
        for (var i = 0; i < Results.Children.Count; i++)
            ((ToggleButton)Results.Children[i]).IsChecked = selected == first + i;
        keys.Opacity = selected < 0 ? 1 : .65;
        SelectionTitle.Text = selected < 0 ? "" : matches[selected].Title;
        browse.Visibility = selected < 0 && matches.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        open.Visibility = selected >= 0 ? Visibility.Visible : Visibility.Collapsed;
        back.Content = selected < 0 ? "Back" : "Keyboard";
    }

    private void Browse()
    {
        if (matches.Length > 0) Select(first);
    }

    private void Page(int direction)
    {
        var target = first + direction * PageSize;
        if (target >= 0 && target < matches.Length) Select(target);
    }

    internal void Navigate(PadAction action)
    {
        switch (action)
        {
            case PadAction.Exit:
                if (selected >= 0) Select(-1);
                else Closed?.Invoke(null);
                return;
            case PadAction.Details: Page(1); return;
            case PadAction.AddTrailer: Page(-1); return;
            case PadAction.X: Select(-1); keys.Erase(); return;
        }
        if (selected < 0)
        {
            if (action == PadAction.Up && keys.AtTopEdge) Browse();
            else keys.Navigate(action);
            return;
        }
        switch (action)
        {
            case PadAction.Play: Closed?.Invoke(matches[selected].Game); break;
            case PadAction.Previous: Select(Math.Max(selected - 1, 0)); break;
            case PadAction.Next: Select(Math.Min(selected + 1, matches.Length - 1)); break;
            case PadAction.Down: Select(-1); break;
        }
    }

    internal void HandleKey(KeyEventArgs e)
    {
        PadAction? action = e.Key switch
        {
            Key.Escape => PadAction.Exit,
            Key.Enter => selected < 0 ? PadAction.Search : PadAction.Play,
            Key.Tab => selected < 0 ? PadAction.Search : PadAction.Exit,
            Key.PageDown => PadAction.Details,
            Key.PageUp => PadAction.AddTrailer,
            Key.Up => selected < 0 ? PadAction.Search : PadAction.Up,
            Key.Down when selected >= 0 => PadAction.Down,
            Key.Left when selected >= 0 => PadAction.Previous,
            Key.Right when selected >= 0 => PadAction.Next,
            _ => null
        };
        if (action is null) return; // TextBox handles typing, paste, cursor movement and deletion.
        e.Handled = true;
        if (!e.IsRepeat || e.Key is Key.Up or Key.Down or Key.Left or Key.Right) Navigate(action.Value);
    }
}
