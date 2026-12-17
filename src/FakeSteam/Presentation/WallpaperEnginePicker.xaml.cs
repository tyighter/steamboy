using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using FakeSteam.Windows;

namespace FakeSteam.Presentation;

public partial class WallpaperEnginePicker : Window
{
    private enum WallpaperFilter { All, Video, Live }
    private sealed class Tile(InstalledWallpaper wallpaper) : INotifyPropertyChanged
    {
        public InstalledWallpaper Wallpaper { get; } = wallpaper;
        public ImageSource? Image { get; private set; }
        public event PropertyChangedEventHandler? PropertyChanged;

        public void SetImage(ImageSource? image)
        {
            Image = image;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Image)));
        }
    }
    private const int Columns = 3, PageSize = 3 * Columns;
    private readonly WallpaperEngineLibrary library;
    private readonly WallpaperImport importer;
    private readonly LauncherLog log;
    private readonly Gamepad pad;
    private readonly string optionsDirectory;
    private readonly DispatcherTimer input = new() { Interval = TimeSpan.FromMilliseconds(25) };
    private readonly CancellationTokenSource cancellation = new();
    private InstalledWallpaper[] matches = [];
    private WallpaperFilter filter;
    private int page = -1;
    private bool importing;
    public string? ResultPath { get; private set; }
    internal LiveWallpaperSelection? ResultScene { get; private set; }

    internal WallpaperEnginePicker(WallpaperEngineLibrary library, Settings settings, LauncherLog log, Gamepad pad)
    {
        this.library = library;
        this.log = log;
        this.pad = pad;
        optionsDirectory=Path.Combine(settings.BaseDirectory,"wallpaper-options");
        importer = new WallpaperImport(settings, log);
        InitializeComponent();
        wallpaperPreviewTimer.Tick += StartWallpaperPreview;
        PromptInput.Configure(this, button => Equals(button.Tag, "RB") ? "F1" : null);
        Activated += (_, _) => PromptInput.Sync(this);
        DialogPalette.For(0).Apply(Resources);
        Filter();
        pad.Reset();
        if (settings.Input != "keyboard")
        {
            input.Tick += (_, _) =>
            {
                if (!IsActive || pad.Poll() is not { } action || pad.IsNavigationEcho(action, fromPad: true)) return;
                PromptInput.Use(this, keyboard: false);
                PointerToolTips.HidePointer(this);
                Navigate(action);
            };
            input.Start();
        }
        PreviewMouseMove += (_, _) =>
        {
            if (!ForceCursor) return;
            ForceCursor = false;
            Cursor = null;
        };
        Closed += (_, _) =>
        {
            input.Stop();
            CancelWallpaperImages();
            StopWallpaperPreview();
            cancellation.Cancel();
            cancellation.Dispose();
            pad.Reset();
        };
        Loaded += (_, _) =>
        {
            if (Owner is LauncherWindow launcher) DialogPalette.For(launcher.DialogThemeIndex).Apply(Resources);
            StandardControls.ApplyPalette(Resources, (Owner as LauncherWindow)?.DialogThemeIndex ?? 0);
            Desktop.Fit(this, settings.Monitor);
            Wallpapers.Focus();
        };
    }

    private void SearchChanged(object sender, TextChangedEventArgs e)
    {
        if (IsLoaded) Filter();
    }

    private void Filter()
    {
        var query = SearchBox.Text.Trim();
        matches = library.Wallpapers.Where(item => item.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase)
            && (filter == WallpaperFilter.All || filter == WallpaperFilter.Video && item.Video is not null ||
                filter == WallpaperFilter.Live && item.IsLive)).ToArray();
        page = -1;
        Select(0);
    }

    private void MoveSelection(int step)
    {
        if (matches.Length > 0) Select(page * PageSize + Math.Max(0, Wallpapers.SelectedIndex) + step);
    }

    private void Select(int index)
    {
        if (matches.Length == 0)
        {
            LoadWallpaperTiles([]);
            Wallpapers.ItemsSource = null;
            UpdateSelection();
            return;
        }
        index = Math.Clamp(index, 0, matches.Length - 1);
        var nextPage = index / PageSize;
        if (page != nextPage)
        {
            page = nextPage;
            var tiles = matches.Skip(page * PageSize).Take(PageSize).Select(item => new Tile(item)).ToArray();
            Wallpapers.ItemsSource = tiles;
            LoadWallpaperTiles(tiles);
        }
        Wallpapers.SelectedIndex = index % PageSize;
    }

    private void NavigateKeyboard(object sender, KeyEventArgs e)
    {
        PromptInput.Use(this, keyboard: true);
        if(colorPicker?.HexFocused==true && e.Key is not (Key.Escape or Key.Enter or Key.Up or Key.Down or Key.F1))return;
        if (optionsFocused && propertyEditors[optionIndex].Control is TextBox field &&
            field.IsKeyboardFocusWithin && e.Key is not (Key.Escape or Key.Up or Key.Down or Key.F1)) return;
        if (SearchBox.IsKeyboardFocusWithin && e.Key is not (Key.Escape or Key.Down or Key.Enter)) return;
        if (SearchBox.IsKeyboardFocusWithin && e.Key is (Key.Down or Key.Enter))
        {
            Wallpapers.Focus();
            e.Handled = true;
            return;
        }
        PadAction? action = e.Key switch
        {
            Key.Left => PadAction.Previous,
            Key.Right => PadAction.Next,
            Key.Up => PadAction.Up,
            Key.Down => PadAction.Down,
            Key.Enter => PadAction.Play,
            Key.Escape => PadAction.Exit,
            Key.Y when !e.IsRepeat => PadAction.Steam,
            Key.F1 when !e.IsRepeat => PadAction.Details,
            _ => null
        };
        if (action is null) return;
        e.Handled = true;
        if (!pad.IsNavigationEcho(action.Value, fromPad: false, e.IsRepeat)) Navigate(action.Value);
    }

    private void Navigate(PadAction action)
    {
        if (optionsFocused) { NavigateWallpaperOptions(action); return; }
        if (action == PadAction.Exit) { Close(); return; }
        if (importing) return;
        switch (action)
        {
            case PadAction.Previous: MoveSelection(-1); break;
            case PadAction.Next: MoveSelection(1); break;
            case PadAction.Up: MoveSelection(-Columns); break;
            case PadAction.Down: MoveSelection(Columns); break;
            case PadAction.Play: _ = Import(); break;
            case PadAction.Steam: ChangeFilter(); break;
            case PadAction.Details: ShowWallpaperOptions(); break;
        }
    }

    private void ChangeFilter()
    {
        if (importing) return;
        filter = filter switch
        {
            WallpaperFilter.All => WallpaperFilter.Video,
            WallpaperFilter.Video => WallpaperFilter.Live,
            _ => WallpaperFilter.All
        };
        FilterButton.Content = filter switch
        {
            WallpaperFilter.Video => "MP4 videos",
            WallpaperFilter.Live => "Live wallpapers",
            _ => "All wallpapers"
        };
        Filter();
    }

    private void SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        optionsTile = null;
        UpdateSelection();
    }

    private void UpdateSelection()
    {
        var tile = Wallpapers.SelectedItem as Tile;
        var item = tile?.Wallpaper;
        LoadWallpaperPoster(tile);
        QueueWallpaperPreview(item);
        SelectionTitle.Text = item?.Title ?? "";
        SelectionFormat.Text = item?.Format ?? "";
        Counter.Text = item is null ? "" : $"{page * PageSize + Wallpapers.SelectedIndex + 1} of {matches.Length}";
        WallpaperOptionsPrompt.Visibility = item?.IsLive == true ? Visibility.Visible : Visibility.Collapsed;
        ImportButton.IsEnabled = item is not null && (item.IsLive ? library.Executable is not null : item.Video is not null);
        ImportButton.Content = item switch
        {
            { Kind: WallpaperKind.Scene } => "Use live scene",
            { Kind: WallpaperKind.Web } => "Use live wallpaper",
            { Video: not null } => "Import MP4",
            _ => "Apply wallpaper"
        };
        Message.Text = item switch
        {
            null when library.Wallpapers.Count == 0 => "No installed MP4 or live wallpapers found in Steam.",
            null => "No wallpapers match the current filter.",
            { Kind: WallpaperKind.Scene } when library.Executable is null => "Install Wallpaper Engine to play this scene.",
            { Kind: WallpaperKind.Scene } => "Wallpaper Engine runs this scene live in SteamBoy.",
            { IsLive: true } when library.Executable is null => "Install Wallpaper Engine to play this wallpaper.",
            { IsLive: true } => "Wallpaper Engine runs this wallpaper live in SteamBoy.",
            _ => ""
        };
    }

    private async void ImportClicked(object sender, RoutedEventArgs e)
    {
        if (optionsFocused) NavigateWallpaperOptions(PadAction.Play);
        else await Import();
    }
    private void FilterClicked(object sender, RoutedEventArgs e) => ChangeFilter();
    private void BackClicked(object sender, RoutedEventArgs e)
    {
        if (optionsFocused) NavigateWallpaperOptions(PadAction.Exit);
        else Close();
    }

    private async Task Import()
    {
        if (importing || !ImportButton.IsEnabled || Wallpapers.SelectedItem is not Tile { Wallpaper: var item }) return;
        if (item.IsLive)
        {
            EnsureWallpaperOptions();
            ResultScene = new(item.Project, item.Title, item.Thumbnail, WallpaperPropertyValues());
            SaveWallpaperOptions(item.Project);
            DialogResult = true;
            return;
        }
        if (item.Video is not { } source) return;
        importing = true;
        StopWallpaperPreview();
        Wallpapers.IsEnabled = SearchBox.IsEnabled = ImportButton.IsEnabled = FilterButton.IsEnabled = false;
        Message.Text = "Importing MP4…";
        var token = cancellation.Token;
        try
        {
            ResultPath = await Task.Run(() => importer.ImportVideo(source, token), token);
            if (!token.IsCancellationRequested) DialogResult = true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Write($"Wallpaper Engine import of {item.Title} failed: {ex}");
            if (!token.IsCancellationRequested) Message.Text = ex.Message;
        }
        finally
        {
            if (!token.IsCancellationRequested)
            {
                importing = false;
                QueueWallpaperPreview(item);
                Wallpapers.IsEnabled = SearchBox.IsEnabled = ImportButton.IsEnabled = FilterButton.IsEnabled = true;
            }
        }
    }
}
