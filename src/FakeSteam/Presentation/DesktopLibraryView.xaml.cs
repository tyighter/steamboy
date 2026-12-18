using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using FakeSteam.Steam;

namespace FakeSteam.Presentation;

public partial class DesktopLibraryView : UserControl
{
    private sealed record Section(string? Id, string Name, Game[] Games, ThemeAssets Artwork);

    private sealed class LibraryRow(Section section, Game? game, bool expanded = false, int count = 0) : INotifyPropertyChanged
    {
        public Section Section { get; } = section;
        public Game? Game { get; } = game;
        public bool Expanded { get; } = expanded;
        public int Count { get; } = count;
        public event PropertyChangedEventHandler? PropertyChanged;

        public void RefreshArtwork(SteamArtworkSlot slot)
        {
            if (slot is SteamArtworkSlot.Icon or SteamArtworkSlot.Poster)
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Icon)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Poster)));
        }

        public string Name => Game?.Name ?? Section.Name;
        public bool IsHeader => Game is null;
        public string Chevron => Expanded ? "▾" : "▸";
        public string ExpandLabel => $"{(Expanded ? "Collapse" : "Expand")} {Name}";
        public BitmapSource? Poster => Game is not { } game ? null :
            Section.Artwork.BoxImage(Section.Artwork.CoverArt(game), 256) ??
            Section.Artwork.BoxImage(Section.Artwork.SteamArt(game, SteamArtworkSlot.Wide), 256) ?? Icon;
        public BitmapSource? Icon => Game is not { } game ? null :
            Section.Artwork.BoxImage(Section.Artwork.SteamArt(game, SteamArtworkSlot.Icon), 32) ??
            Section.Artwork.BoxImage(Section.Artwork.CoverArt(game), 32);
    }

    private readonly HashSet<string?> collapsed = [];
    private readonly HashSet<string?> collapsedSearchResults = [];
    private Section[] sections = [];
    private Game? selectedGame;
    private Section? activeCollection;
    private Game[]? gridGames;
    private int gridColumns;
    private string query = "";
    private bool updatingRows;

    internal Game? SelectedGame => selectedGame;
    internal event Action? GameChanged;
    internal event Action? SettingsRequested;
    internal event Action<string>? CollectionEditRequested;
    internal Func<Game, IEnumerable<(string Label, string? Icon, Action Run)>>? GameMenuItems { get; set; }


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
                SelectSidebarGame(game);
        };
        CollectionGrid.SizeChanged += (_, _) => LayoutCollectionGrid();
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

    private void RefreshRows(LibraryRow? activeRow = null, string? gameKey = null, Section? preferredSection = null)
    {
        var rows = new List<LibraryRow>();
        var matches = new Dictionary<string, Game>(StringComparer.Ordinal);
        Section? visibleCollection = null;
        Game[]? visibleCollectionGames = null;
        var hidden = query.Length == 0 ? collapsed : collapsedSearchResults;
        foreach (var section in sections)
        {
            var games = MatchingGames(section);
            if (games.Length == 0) continue;

            if (activeCollection is not null && section.Id == activeCollection.Id && gameKey is null)
            {
                visibleCollection = section;
                visibleCollectionGames = games;
            }

            var expanded = !hidden.Contains(section.Id);
            rows.Add(new LibraryRow(section, null, expanded, games.Length));
            foreach (var game in games)
            {
                matches.TryAdd(game.Key, game);
                if (expanded) rows.Add(new LibraryRow(section, game));
            }
        }

        var key = gameKey ?? selectedGame?.Key;
        var gameToShow = visibleCollection is not null ? null :
            (key is null ? null : matches.GetValueOrDefault(key)) ?? rows.FirstOrDefault(row => row.Game is not null)?.Game;
        var selectedRow = activeRow is null ? null : rows.FirstOrDefault(row => row.IsHeader && row.Section.Id == activeRow.Section.Id);
        if (visibleCollection is not null)
            selectedRow ??= rows.FirstOrDefault(row => row.IsHeader && row.Section == visibleCollection);
        if (preferredSection is not null)
            selectedRow ??= rows.FirstOrDefault(row => row.Section == preferredSection && row.Game?.Key == gameToShow?.Key && !row.IsHeader);
        selectedRow ??= rows.FirstOrDefault(row => row.Game is not null && row.Game.Key == gameToShow?.Key);

        updatingRows = true;
        GameList.ItemsSource = rows;
        GameList.SelectedItem = selectedRow;
        if (selectedRow is not null) GameList.ScrollIntoView(selectedRow);
        updatingRows = false;

        GameCount.Text = matches.Count == 1 ? "1 game" : $"{matches.Count:N0} games";
        EmptyMessage.Text = sections.Length == 0 ? "Your library is empty" :
            matches.Count == 0 ? "No matching games" : "Select a game";
        SetCollection(visibleCollection, visibleCollectionGames);
        SetGame(gameToShow);
    }

    private Game[] MatchingGames(Section section) => query.Length == 0 || Matches(section.Name)
        ? section.Games : section.Games.Where(game => Matches(game.Name)).ToArray();

    private bool Matches(string text) => text.Contains(query, StringComparison.CurrentCultureIgnoreCase);

    private void SetGame(Game? game)
    {
        EmptyMessage.Visibility = game is null && activeCollection is null ? Visibility.Visible : Visibility.Collapsed;
        if (selectedGame == game) return;
        selectedGame = game;
        GameChanged?.Invoke();
    }

    private void SetCollection(Section? section, Game[]? games)
    {
        CollectionPane.Visibility = section is null ? Visibility.Collapsed : Visibility.Visible;
        var changed = activeCollection != section || gridGames is null || games is null || !gridGames.SequenceEqual(games);
        activeCollection = section;
        gridGames = games;
        if (section is null)
        {
            CollectionGrid.ItemsSource = null;
            return;
        }
        CollectionTitle.Text = section.Name;
        if (changed)
        {
            gridColumns = 0;
            LayoutCollectionGrid();
        }
    }

    private void LayoutCollectionGrid()
    {
        if (activeCollection is not { } section || gridGames is not { } games) return;
        const double tileWidth = 136;
        var columns = Math.Max(1, (int)((CollectionGrid.ActualWidth - 22) / tileWidth));
        if (columns == gridColumns) return;
        gridColumns = columns;
        CollectionGrid.ItemsSource = games.Select(game => new LibraryRow(section, game)).Chunk(columns).ToArray();
    }

    private void SelectSidebarGame(Game game)
    {
        SetCollection(null, null);
        SetGame(game);
    }

    private void ExpandSectionClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: LibraryRow header }) ToggleSection(header);
    }

    private void OpenSectionClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: LibraryRow header }) OpenSection(header);
    }

    private void OpenSection(LibraryRow header)
    {
        GameList.SelectedItem = header;
        SetCollection(header.Section, MatchingGames(header.Section));
        SetGame(null);
    }

    internal bool OpenSelectedSection()
    {
        if (GameList.SelectedItem is not LibraryRow { IsHeader: true } header) return false;
        OpenSection(header);
        return true;
    }

    private void GridGameClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: LibraryRow { Game: { } game } })
            SelectGridGame(game);
    }

    private void SelectGridGame(Game game)
    {
        if (activeCollection is not { } section) return;
        (query.Length == 0 ? collapsed : collapsedSearchResults).Remove(section.Id);
        RefreshRows(gameKey: game.Key, preferredSection: section);
        if (GameList.SelectedItem is { } row)
        {
            GameList.UpdateLayout();
            (GameList.ItemContainerGenerator.ContainerFromItem(row) as ListBoxItem)?.Focus();
        }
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

    private void LibraryContextMenuOpened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu || menu.PlacementTarget is not ListBoxItem { Content: LibraryRow row }) return;
        menu.Items.Clear();
        void Add(string name, Action action, string? icon = null)
        {
            var item = new MenuItem { Header = name, Icon = icon };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }

        if (row.Game is { } game)
        {
            if (GameMenuItems is not { } actions) return;
            foreach (var (label, icon, run) in actions(game))
                Add(label, () =>
                {
                    GameList.SelectedItem = row;
                    SelectSidebarGame(game);
                    run();
                }, icon);
        }
        else
        {
            if (row.Section.Id is { } id)
                Add("Edit collection", () => CollectionEditRequested?.Invoke(id));
            Add("Collapse all", () => SetAllSectionsExpanded(false));
            Add("Expand all", () => SetAllSectionsExpanded(true));
        }
    }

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

    internal void RefreshGameArtwork(Game game, SteamArtworkSlot slot)
    {
        foreach (var row in GameList.Items.OfType<LibraryRow>())
            if (row.Game?.Key == game.Key) row.RefreshArtwork(slot);
        foreach (var row in CollectionGrid.Items.OfType<LibraryRow[]>().SelectMany(row => row))
            if (row.Game?.Key == game.Key) row.RefreshArtwork(slot);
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
