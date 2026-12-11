using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using FakeSteam.Steam;

namespace FakeSteam.Presentation;

public partial class DesktopLibraryView : UserControl
{
    private sealed record Section(string? Id, string Name, Game[] Games, ThemeAssets Artwork);

    private sealed record LibraryRow(Section Section, Game? Game, bool Expanded = false, int Count = 0)
    {
        public string Name => Game?.Name ?? Section.Name;
        public bool IsHeader => Game is null;
        public string Chevron => Expanded ? "▾" : "▸";
        public BitmapSource? Icon => Game is not { } game ? null :
            Section.Artwork.BoxImage(Section.Artwork.SteamArt(game, SteamArtworkSlot.Icon), 32) ??
            Section.Artwork.BoxImage(Section.Artwork.CoverArt(game), 32);
    }

    private readonly HashSet<string?> collapsed = [];
    private readonly HashSet<string?> collapsedSearchResults = [];
    private Section[] sections = [];
    private Game? selectedGame;
    private string query = "";
    private bool updatingRows;

    internal Game? SelectedGame => selectedGame;
    internal event Action? GameChanged;
    internal event Action? SettingsRequested;

    public DesktopLibraryView()
    {
        InitializeComponent();
        SearchField.TextChanged += (_, _) =>
        {
            query = SearchField.Text.Trim();
            collapsedSearchResults.Clear();
            RefreshRows();
        };
        GameList.SelectionChanged += (_, _) =>
        {
            if (!updatingRows && GameList.SelectedItem is LibraryRow { Game: { } game })
                SetGame(game);
        };
        GameList.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject element &&
                ItemsControl.ContainerFromElement(GameList, element) is ListBoxItem
                    { Content: LibraryRow { IsHeader: true } header })
            {
                ToggleSection(header);
                e.Handled = true;
            }
        };
        SettingsAction.Click += (_, _) => SettingsRequested?.Invoke();
    }

    internal void ShowLibrary(IReadOnlyList<Game> games, IEnumerable<SteamCollection> collections, ThemeAssets artwork)
    {
        var gamesByKey = games.ToDictionary(game => game.Key, StringComparer.Ordinal);
        var assigned = new HashSet<string>(StringComparer.Ordinal);
        var groups = new List<Section>();
        foreach (var collection in collections)
        {
            var members = collection.Games.DistinctBy(game => game.Key)
                .Select(game => gamesByKey.GetValueOrDefault(game.Key) ?? game)
                .OrderBy(game => game.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
            assigned.UnionWith(members.Select(game => game.Key));
            if (members.Length > 0) groups.Add(new Section(collection.Id, collection.Name, members, artwork));
        }
        var uncollected = games.Where(game => !assigned.Contains(game.Key))
            .OrderBy(game => game.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        if (uncollected.Length > 0) groups.Add(new Section(null, "Uncategorized", uncollected, artwork));
        sections = groups.ToArray();
        RefreshRows();
    }

    private void RefreshRows(LibraryRow? activeRow = null, string? gameKey = null)
    {
        var rows = new List<LibraryRow>();
        var matches = new Dictionary<string, Game>(StringComparer.Ordinal);
        var hidden = query.Length == 0 ? collapsed : collapsedSearchResults;
        foreach (var section in sections)
        {
            var games = query.Length == 0 || Matches(section.Name) ? section.Games :
                section.Games.Where(game => Matches(game.Name)).ToArray();
            if (games.Length == 0) continue;

            var expanded = !hidden.Contains(section.Id);
            rows.Add(new LibraryRow(section, null, expanded, games.Length));
            foreach (var game in games)
            {
                matches.TryAdd(game.Key, game);
                if (expanded) rows.Add(new LibraryRow(section, game));
            }
        }

        var key = gameKey ?? selectedGame?.Key;
        var gameToShow = (key is null ? null : matches.GetValueOrDefault(key)) ??
            rows.FirstOrDefault(row => row.Game is not null)?.Game;
        var selectedRow = activeRow is null ? null : rows.FirstOrDefault(row => row.IsHeader && row.Section.Id == activeRow.Section.Id);
        selectedRow ??= rows.FirstOrDefault(row => row.Game is not null && row.Game.Key == gameToShow?.Key);

        updatingRows = true;
        GameList.ItemsSource = rows;
        GameList.SelectedItem = selectedRow;
        if (selectedRow is not null) GameList.ScrollIntoView(selectedRow);
        updatingRows = false;

        GameCount.Text = matches.Count == 1 ? "1 game" : $"{matches.Count:N0} games";
        EmptyMessage.Text = sections.Length == 0 ? "Your library is empty" :
            matches.Count == 0 ? "No matching games" : "Select a game";
        SetGame(gameToShow);
    }

    private bool Matches(string text) => text.Contains(query, StringComparison.CurrentCultureIgnoreCase);

    private void SetGame(Game? game)
    {
        EmptyMessage.Visibility = game is null ? Visibility.Visible : Visibility.Collapsed;
        if (selectedGame == game) return;
        selectedGame = game;
        GameChanged?.Invoke();
    }

    private void ToggleSection(LibraryRow header, bool? expanded = null)
    {
        var open = expanded ?? !header.Expanded;
        if (header.Expanded == open) return;
        var restoreFocus = GameList.IsKeyboardFocusWithin;
        var hidden = query.Length == 0 ? collapsed : collapsedSearchResults;
        if (open) hidden.Remove(header.Section.Id);
        else hidden.Add(header.Section.Id);
        RefreshRows(activeRow: header);
        if (restoreFocus && GameList.SelectedItem is { } row)
        {
            GameList.UpdateLayout();
            (GameList.ItemContainerGenerator.ContainerFromItem(row) as ListBoxItem)?.Focus();
        }
    }

    private void CollapseAllClicked(object sender, RoutedEventArgs e) => SetAllSectionsExpanded(false);

    private void ExpandAllClicked(object sender, RoutedEventArgs e) => SetAllSectionsExpanded(true);

    private void SetAllSectionsExpanded(bool expanded)
    {
        collapsed.Clear();
        collapsedSearchResults.Clear();
        if (!expanded)
        {
            var keys = sections.Select(section => section.Id);
            collapsed.UnionWith(keys);
            collapsedSearchResults.UnionWith(keys);
        }
        RefreshRows(activeRow: GameList.SelectedItem as LibraryRow);
    }

    internal bool ToggleSelectedSection(bool? expanded = null)
    {
        if (GameList.SelectedItem is not LibraryRow { IsHeader: true } header) return false;
        ToggleSection(header, expanded);
        return true;
    }

    internal void SelectGame(Game game)
    {
        SearchField.Clear();
        var section = sections.FirstOrDefault(group => group.Games.Any(entry => entry.Key == game.Key));
        if (section is not null) collapsed.Remove(section.Id);
        RefreshRows(gameKey: game.Key);
    }

    internal void FocusSearch()
    {
        SearchField.Focus();
        SearchField.SelectAll();
    }

    internal void Step(int offset)
    {
        if (GameList.Items.Count == 0) return;
        GameList.SelectedIndex = Math.Clamp(GameList.SelectedIndex + offset, 0, GameList.Items.Count - 1);
        GameList.ScrollIntoView(GameList.SelectedItem);
    }
}
