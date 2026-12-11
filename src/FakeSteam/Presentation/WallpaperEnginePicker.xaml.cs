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
    private sealed record Tile(InstalledWallpaper Wallpaper, ImageSource? Image);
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
    private bool recordInstead;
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
            && (filter == WallpaperFilter.All || (filter == WallpaperFilter.Video) == (item.Video is not null))).ToArray();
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
            Wallpapers.ItemsSource = null;
            UpdateSelection();
            return;
        }
        index = Math.Clamp(index, 0, matches.Length - 1);
        var nextPage = index / PageSize;
        if (page != nextPage)
        {
            page = nextPage;
            Wallpapers.ItemsSource = matches.Skip(page * PageSize).Take(PageSize)
                .Select(item => new Tile(item, WallpaperThumbnail(item.Thumbnail, 400))).ToArray();
        }
        Wallpapers.SelectedIndex = index % PageSize;
    }

    private void NavigateKeyboard(object sender, KeyEventArgs e)
    {
        PromptInput.Use(this, keyboard: true);
        if(colorPicker?.HexFocused==true && e.Key is not (Key.Escape or Key.Enter or Key.Up or Key.Down or Key.F1))return;
        if (optionsFocused && propertyEditors[optionIndex].Control is TextBox field &&
            field.IsKeyboardFocusWithin && e.Key is not (Key.Escape or Key.Up or Key.Down or Key.F1)) return;
        if (Duration.IsDropDownOpen) return;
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
            Key.X when !e.IsRepeat => PadAction.X,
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
            case PadAction.X: ChangeDuration(); break;
            case PadAction.Steam: ChangeFilter(); break;
            case PadAction.Details: ShowWallpaperOptions(); break;
        }
    }

    private void ChangeDuration()
    {
        if (!importing && DurationRow.IsVisible)
            Duration.SelectedIndex = (Duration.SelectedIndex + 1) % Duration.Items.Count;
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
            WallpaperFilter.Video => "Videos",
            WallpaperFilter.Live => "Live wallpapers",
            _ => "All wallpapers"
        };
        Filter();
    }

    private void SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        recordInstead = false;
        LoadWallpaperOptions();
        UpdateSelection();
    }

    private void UpdateSelection()
    {
        var tile = Wallpapers.SelectedItem as Tile;
        var item = tile?.Wallpaper;
        DurationButton.Visibility = DurationRow.Visibility = Visibility.Collapsed;
        Preview.Source = WallpaperThumbnail(item?.Thumbnail, 900) ?? tile?.Image;
        QueueWallpaperPreview(item);
        SelectionTitle.Text = item?.Title ?? "";
        SelectionFormat.Text = item?.Format ?? "";
        Counter.Text = item is null ? "" : $"{page * PageSize + Wallpapers.SelectedIndex + 1} of {matches.Length}";
        ImportButton.IsEnabled = item is not null && (item.Video is not null || library.Executable is not null);
        ImportButton.Content = item switch
        {
            { Kind: WallpaperKind.Scene } => "Use live scene",
            { Kind: WallpaperKind.Web } => "Use live wallpaper",
            { Video: { } path } when !Path.GetExtension(path).Equals(".mp4", StringComparison.OrdinalIgnoreCase) => "Convert to MP4",
            _ => "Import MP4"
        };
        Message.Text = item switch
        {
            null when library.Wallpapers.Count == 0 => "No installed Wallpaper Engine wallpapers found in Steam.",
            null => "No wallpapers match the current filter.",
            { Kind: WallpaperKind.Scene } when library.Executable is null => "Install Wallpaper Engine to play this scene.",
            { Kind: WallpaperKind.Scene } => "Wallpaper Engine runs this scene live in SteamBoy.",
            { Video: null } when library.Executable is null => "Install Wallpaper Engine to play this wallpaper.",
            { Video: null } => "Wallpaper Engine runs this wallpaper live in SteamBoy.",
            _ => ""
        };
    }

    private async void ImportClicked(object sender, RoutedEventArgs e)
    {
        if (optionsFocused) NavigateWallpaperOptions(PadAction.Play);
        else await Import();
    }
    private void DurationClicked(object sender, RoutedEventArgs e) => ChangeDuration();
    private void FilterClicked(object sender, RoutedEventArgs e) => ChangeFilter();
    private void BackClicked(object sender, RoutedEventArgs e)
    {
        if (optionsFocused) NavigateWallpaperOptions(PadAction.Exit);
        else Close();
    }

    private async Task Import()
    {
        if (importing || !ImportButton.IsEnabled || Wallpapers.SelectedItem is not Tile { Wallpaper: var item }) return;
        if (item.Kind is WallpaperKind.Scene or WallpaperKind.Web)
        {
            ResultScene = new(item.Project, item.Title, item.Thumbnail, WallpaperPropertyValues());
            SaveWallpaperOptions(item.Project);
            DialogResult = true;
            return;
        }
        importing = true;
        StopWallpaperPreview();
        Wallpapers.IsEnabled = SearchBox.IsEnabled = Duration.IsEnabled = ImportButton.IsEnabled =
            DurationButton.IsEnabled = FilterButton.IsEnabled = false;
        var token = cancellation.Token;
        var progress = new Progress<string>(value => { if (!token.IsCancellationRequested) Message.Text = value; });
        try
        {
            ResultPath = await importer.Run(recordInstead ? item with { Video = null } : item,
                library.Executable, 10 * (Duration.SelectedIndex + 1), progress, token, WallpaperPropertyValues());
            SaveWallpaperOptions(item.Project);
            if (!token.IsCancellationRequested) DialogResult = true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or TimeoutException or
            InvalidOperationException or System.Runtime.InteropServices.COMException or BadImageFormatException)
        {
            log.Write($"Wallpaper Engine import of {item.Title} failed: {ex}");
            if (!token.IsCancellationRequested)
            {
                if (!recordInstead && item.Video is { } file && library.Executable is not null &&
                    !Path.GetExtension(file).Equals(".mp4", StringComparison.OrdinalIgnoreCase) &&
                    ex is IOException or System.Runtime.InteropServices.COMException)
                {
                    recordInstead = true;
                    DurationButton.Visibility = DurationRow.Visibility = Visibility.Visible;
                    ImportButton.Content = "Record MP4";
                    Message.Text = "Direct conversion failed. You can record the video as it plays in Wallpaper Engine.";
                }
                else Message.Text = ex.Message;
            }
        }
        finally
        {
            if (!token.IsCancellationRequested)
            {
                importing = false;
                QueueWallpaperPreview(item);
                Wallpapers.IsEnabled = SearchBox.IsEnabled = Duration.IsEnabled = ImportButton.IsEnabled =
                    DurationButton.IsEnabled = FilterButton.IsEnabled = true;
            }
        }
    }
}
