using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FakeSteam.Steam;
using FakeSteam.Windows;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private sealed class RecompRow(RecompGame game, Game[] libraryGames) : INotifyPropertyChanged
    {
        internal RecompGame Game { get; } = game;
        internal IReadOnlyList<Game> LibraryGames { get; } = libraryGames;
        internal bool InLibrary => LibraryGames.Count > 0;
        internal bool CanPlay { get; } = libraryGames.Any(RecompLibrary.HasLaunchTarget);
        internal bool CanInstall => !InLibrary && Game.Ready;
        internal bool CanAddManually => !InLibrary && !Game.SetupComplete;
        public string Title => LibraryGames.Count > 1 ? Game.ProjectName ?? Game.Name
            : !Game.HasGameTitle && InLibrary ? LibraryGames[0].Name : Game.Name.Replace("; ", " / ");
        public string ProjectLabel
        {
            get
            {
                var project = string.IsNullOrWhiteSpace(Game.ProjectName) ? Game.Name : Game.ProjectName;
                return project.Equals(Title, StringComparison.OrdinalIgnoreCase) ? "Recomp project" : $"Project · {project}";
            }
        }
        public string Platform => LibraryGames.Count < 2 ? Game.Console.Name
            : $"{Game.Console.Name}  ·  {LibraryGames.Count} SteamBoy shortcuts";
        public string Status => InLibrary ? CanPlay ? "Ready to play" : "Shortcut needs repair" : Game.Status;
        public Brush StatusColor => InLibrary ? CanPlay ? Brushes.DarkGreen : SettingsBrush("#A8460A")
            : Game.SetupComplete ? Brushes.DimGray : SettingsBrush("#A8460A");
        public Visibility TagVisibility => CanInstall ? Visibility.Collapsed : Visibility.Visible;
        public Visibility InstallVisibility => CanInstall ? Visibility.Visible : Visibility.Collapsed;
        public Visibility ManualAddVisibility => CanAddManually ? Visibility.Visible : Visibility.Collapsed;
        public Visibility AddVariantVisibility => InLibrary ? Visibility.Visible : Visibility.Collapsed;
        public Visibility VariantsVisibility => InLibrary ? Visibility.Visible : Visibility.Collapsed;
        public string? Update => Game.UpdateTag is { } tag ? $"Update available · {tag}" : null;
        public string LauncherAction => Game.UpdateTag is null ? "Open in Recomp Launcher" : "Update in Recomp Launcher";
        public string? SetupNotice => InLibrary && !Game.SetupComplete ? "Recomp Launcher reports setup pending" : null;
        public IReadOnlyList<string> MemberNames { get; } = libraryGames.Select(game => game.Name).ToArray();
        public bool ShowMembers
        {
            get;
            set
            {
                if (field == value) return;
                field = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShowMembers)));
            }
        }
        public bool CanOpen => Game.PageLink is not null;
        public BitmapSource? Poster { get; private set; }
        public event PropertyChangedEventHandler? PropertyChanged;

        internal void SetPoster(BitmapSource? poster)
        {
            Poster = poster;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Poster)));
        }
    }

    private CancellationTokenSource? recompRequest;
    private SteamLibrary? recompSnapshot;
    private string? returningToRecompProject;
    private CheckBox[] RecompFilters => [RecompReadyFilter, RecompNotInstalledFilter, RecompSetupFilter, RecompUpdatesFilter];

    private void UpdateRecompBrowser(bool visible)
    {
        if (!visible)
        {
            recompRequest?.Cancel();
            recompRequest = null;
            recompSnapshot = null;
            return;
        }
        if (recompSnapshot != library) _ = LoadRecompGames(RecompLibrary.DataDirectory);
    }

    private async Task LoadRecompGames(string directory, string message = "")
    {
        recompRequest?.Cancel();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
        recompRequest = request;
        recompSnapshot = library;
        var token = request.Token;
        var games = AllGames();
        var user = library.UserDirectory;
        var selected = (RecompGamesList.SelectedItem as RecompRow)?.Game.Id;
        var expanded = (RecompGamesList.ItemsSource as RecompRow[] ?? []).Where(row => row.ShowMembers)
            .Select(row => row.Game.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        RecompStatus.Text = "Reading Recomp Launcher's library.";
        try
        {
            var rows = await Task.Run(() =>
            {
                var installs = RecompLibrary.ReadWithUpdates(directory);
                var links = RecompProjectLinks.Snapshot(settings.BaseDirectory, user, installs, games);
                var matches = RecompLibrary.MatchLinked(installs, games, links);
                return installs.Select(game => new RecompRow(game, matches[game.Id]) { ShowMembers = expanded.Contains(game.Id) })
                    .OrderBy(row => row.Title, StringComparer.CurrentCultureIgnoreCase).ToArray();
            }, token);
            token.ThrowIfCancellationRequested();
            RecompGamesList.ItemsSource = rows;
            ApplyRecompFilters(selected);
            RecompStatus.Text = rows.Length == 0 ? "No installed games found in Recomp Launcher." : message;
            var assets = theme;
            await Task.WhenAll(rows.Select(async row =>
            {
                BitmapSource? poster = null;
                if (row.InLibrary && assets is not null)
                    poster = await Task.Run(() => row.LibraryGames.Select(game =>
                        assets.BoxImage(assets.SteamArt(game, SteamArtworkSlot.Poster), 144)).FirstOrDefault(image => image is not null), token);
                if (poster is null && row.Game.Cover is { } cover)
                    poster = await gameMedia.GalleryImage(new MediaItem(row.Title, cover, cover), true, token);
                if (!token.IsCancellationRequested) row.SetPoster(poster);
            }));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException)
        {
            log.Write($"Could not load Recomp Launcher games: {ex.Message}");
            if (!token.IsCancellationRequested) RecompStatus.Text = "Could not load Recomp Launcher games. Press F5 to retry.";
        }
        finally
        {
            if (ReferenceEquals(recompRequest, request)) recompRequest = null;
        }
    }

    private void RecompFilterChanged(object sender, RoutedEventArgs e) =>
        ApplyRecompFilters((RecompGamesList?.SelectedItem as RecompRow)?.Game.Id);

    private void ApplyRecompFilters(string? selected)
    {
        if (RecompGamesList?.ItemsSource is not { } source) return;
        var view = CollectionViewSource.GetDefaultView(source);
        view.Filter = item => item is RecompRow row && (RecompUpdatesFilter.IsChecked == true
            ? row.Game.UpdateTag is not null
            : row.InLibrary ? (row.CanPlay ? RecompReadyFilter : RecompSetupFilter).IsChecked == true
            : !row.Game.SetupComplete ? RecompSetupFilter.IsChecked == true : RecompNotInstalledFilter.IsChecked == true);
        var rows = view.Cast<RecompRow>();
        RecompGamesList.SelectedItem = rows.FirstOrDefault(row => row.Game.Id == selected) ?? rows.FirstOrDefault();
        if (RecompGamesList.SelectedItem is { } highlighted) RecompGamesList.ScrollIntoView(highlighted);
        RecompEmptyFilter.Visibility = view.IsEmpty && source.Cast<object>().Any() ? Visibility.Visible : Visibility.Collapsed;
    }

    private bool NavigateRecompGames(PadAction action)
    {
        var filters = RecompFilters;
        var currentFilter = Array.FindIndex(filters, filter => filter.IsKeyboardFocused);
        switch (action)
        {
            case PadAction.Previous:
            case PadAction.Next:
                var nextFilter = currentFilter < 0 ? 0 : (currentFilter + (action == PadAction.Next ? 1 : filters.Length - 1)) % filters.Length;
                filters[nextFilter].Focus();
                return true;
            case PadAction.Up:
                if (currentFilter >= 0) return true;
                if (RecompGamesList.SelectedIndex <= 0)
                {
                    filters[0].Focus();
                    return true;
                }
                goto case PadAction.Down;
            case PadAction.Down:
                if (RecompGamesList.Items.Count == 0) return true;
                if (currentFilter >= 0)
                {
                    RecompGamesList.Focus();
                    return true;
                }
                var step = action == PadAction.Up ? -1 : 1;
                RecompGamesList.SelectedIndex = Math.Clamp(RecompGamesList.SelectedIndex + step, 0, RecompGamesList.Items.Count - 1);
                RecompGamesList.ScrollIntoView(RecompGamesList.SelectedItem);
                return true;
            case PadAction.Play:
                if (currentFilter >= 0) filters[currentFilter].IsChecked = filters[currentFilter].IsChecked != true;
                else if (RecompGamesList.SelectedItem is RecompRow row) ChooseRecompAction(row);
                return true;
            case PadAction.Refresh:
                if (!shortcutWork) _ = LoadRecompGames(RecompLibrary.DataDirectory);
                return true;
            default:
                return false;
        }
    }

    private void ChooseRecompAction(RecompRow row)
    {
        if (shortcutWork || !RecompGamesList.IsEnabled) return;
        var actions = new List<(string Label, Func<Task> Run)>();
        if (row.CanInstall) actions.Add(("Install", () => InstallRecomp(row)));
        if (row.CanAddManually) actions.Add(("Add manually", () => AddRecompManually(row)));
        if (row.InLibrary) actions.Add(("Add another game", () => AddRecompManually(row, variant: true)));
        if (row.InLibrary) actions.Add((row.ShowMembers ? "Hide linked games" : "Show linked games", () =>
        {
            row.ShowMembers = !row.ShowMembers;
            return Task.CompletedTask;
        }));
        if (row.CanOpen) actions.Add((row.LauncherAction, () => OpenRecompPage(row.Game, RecompStatus)));
        if (actions.Count == 0) return;
        if (actions.Count == 1) { _ = actions[0].Run(); return; }

        var sheet = new ControllerSheet(this, row.Title, ThemeIndex);
        sheet.SetRows(actions.Select(action => action.Label));
        var selected = -1;
        sheet.Chosen += index => { selected = index; sheet.DialogResult = true; };
        if (sheet.ShowDialog() == true) _ = actions[selected].Run();
        pad.Reset();
    }

    private async void OpenRecompClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: RecompRow row })
        {
            RecompGamesList.SelectedItem = row;
            await OpenRecompPage(row.Game, RecompStatus);
        }
    }

    private async void AddRecompManuallyClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: RecompRow row })
        {
            RecompGamesList.SelectedItem = row;
            await AddRecompManually(row);
        }
    }

    private async void AddRecompVariantClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: RecompRow row })
        {
            RecompGamesList.SelectedItem = row;
            await AddRecompManually(row, variant: true);
        }
    }

    private async Task AddRecompManually(RecompRow row, bool variant = false)
    {
        if (!(variant ? row.InLibrary : row.CanAddManually) || shortcutWork || closing.IsCancellationRequested) return;
        var picker = new ImageFilePicker(settings, log, pad, $"Choose a shortcut or executable for {row.Title}",
            FilePickerKind.GameShortcut, row.Game.PickerDirectory) { Owner = this, Topmost = true };
        if (picker.ShowDialog() != true || picker.ResultPath is not { } file) return;
        string? title = null;
        string? arguments = null;
        ShortcutConsole? console = null;
        if (variant && Path.GetExtension(file).Equals(".exe", StringComparison.OrdinalIgnoreCase))
        {
            title = ReadRecompVariantField("Game title", Path.GetFileNameWithoutExtension(file));
            if (string.IsNullOrWhiteSpace(title)) return;
            arguments = ReadRecompVariantField($"Launch arguments / {title}", "");
            if (arguments is null) return;
        }
        if (variant)
        {
            console = PickRecompVariantConsole(row.Game.Console);
            if (console is null) return;
        }
        await InstallRecomp(row, file, variant, title, arguments, console);
    }

    private ShortcutConsole? PickRecompVariantConsole(ShortcutConsole current)
    {
        var sheet = new ControllerSheet(this, "Choose the Steam collection", ThemeIndex);
        var consoles = ShortcutConsole.All;
        var names = ConsolePreferences.Load(settings, library.UserDirectory);
        sheet.SetRows(consoles.Select(names.Name));
        sheet.Rows.SelectedIndex = Array.IndexOf(consoles, current);
        sheet.Rows.ScrollIntoView(sheet.Rows.SelectedItem);
        ShortcutConsole? chosen = null;
        sheet.Chosen += index => { chosen = consoles[index]; sheet.Close(); };
        sheet.ShowDialog();
        pad.Reset();
        return chosen;
    }

    private string? ReadRecompVariantField(string heading, string value)
    {
        var sheet = new ControllerSheet(this, heading, ThemeIndex, search: true, argumentKeyboard: true);
        sheet.Query.Text = value;
        sheet.SetRows(["Continue"]);
        string? result = null;
        sheet.Chosen += _ => { result = sheet.Query.Text.Trim(); sheet.Close(); };
        sheet.ShowDialog();
        pad.Reset();
        return result;
    }

    private Task OpenRecompPage(RecompGame game, TextBlock status)
    {
        if (openingGameLauncher || closing.IsCancellationRequested || game.PageLink is not { } link) return Task.CompletedTask;
        returningToRecompProject = game.Id;
        return OpenGameLauncher("Recomp Launcher", () => OpenLauncherUri(link), status);
    }

    private async void InstallRecompClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: RecompRow row })
        {
            RecompGamesList.SelectedItem = row;
            await InstallRecomp(row);
        }
    }

    private async Task InstallRecomp(RecompRow selected, string? manualFile = null, bool variant = false,
        string? variantTitle = null, string? variantArguments = null, ShortcutConsole? variantConsole = null)
    {
        if ((variant ? !selected.InLibrary : manualFile is null ? !selected.CanInstall : !selected.CanAddManually) ||
            shortcutWork || closing.IsCancellationRequested) return;
        if (ShortcutFolder is null) ChooseShortcutFolder(scan: false);
        if (ShortcutFolder is not { } root) return;
        var directory = RecompLibrary.DataDirectory;
        var message = "";
        RecompStatus.Text = $"Installing {selected.Title}…";
        RecompGamesList.IsEnabled = false;
        try
        {
            await RunShortcutImport(async token =>
            {
                var games = AllGames();
                var user = library.UserDirectory;
                var (current, installed) = await Task.Run(() =>
                {
                    var installs = RecompLibrary.Read(directory);
                    var candidate = installs.FirstOrDefault(game => game.Id == selected.Game.Id);
                    var links = RecompProjectLinks.Snapshot(settings.BaseDirectory, user, installs, games);
                    return (candidate, candidate is not null && RecompLibrary.MatchLinked(installs, games, links)[candidate.Id].Length > 0);
                }, token);
                if (installed && !variant)
                    return new(0, 0, 0, message = $"{selected.Title} is already in SteamBoy.");
                if (current is null || manualFile is null && !current.Ready)
                    return new(0, 0, 1, message = current?.Status ?? "This game is no longer installed in Recomp Launcher.");
                var file = manualFile ?? await Task.Run(() => ShortcutFolders.CreateRecompLink(root, current), token);
                var title = variant ? variantTitle ?? Path.GetFileNameWithoutExtension(file) : current.Name;
                var result = await ShortcutImport.AddRecomp(file, variantConsole ?? current.Console, title, token,
                    manualFile is null ? null : root, variant, variantArguments);
                if (result.RecompShortcut is { } shortcut)
                    await Task.Run(() => RecompProjectLinks.Set(settings.BaseDirectory, shortcut, current), token);
                message = result.Failed == 0 ? $"{result.RecompShortcut?.Name ?? title} is in SteamBoy." : result.Message;
                return result;
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or JsonException or COMException
            or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            log.Write($"Recomp install ({selected.Game.Id}): {ex.Message}");
            message = $"Could not add {selected.Title}. {ex.Message}";
        }
        finally
        {
            RecompGamesList.IsEnabled = true;
            if (!closing.IsCancellationRequested && settingsOpen && RecompGamesRow.Visibility == Visibility.Visible)
            {
                _ = LoadRecompGames(directory, message);
            }
        }
    }
}
