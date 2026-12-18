using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using FakeSteam.Steam;
using ShapePath = System.Windows.Shapes.Path;

namespace FakeSteam.Presentation;

internal sealed record SwitchTab(string Key, string Title, SteamCollection? Console = null);
internal sealed record SwitchTile(string Key, string Title, Game? Game = null, SteamCollection? Collection = null);
internal enum SwitchCoverMode { AllSquares, UnselectedSquares, NoSquares }

public sealed class SwitchMenu : Border
{
    private const double SceneHeight = 720;
    private const double CoverWidth = 236, CoverHeight = 354, CoverStep = 260, ShelfInset = 36;
    private const double TitleTop = 83, TitleInset = 48;
    private const double TabDiameter = 86, TabBorder = 3, TabStep = 104, RailInset = 48;
    private const double ShoulderSlot = 48;
    private static readonly Geometry Wifi = Geometry.Parse("M1,6 Q10,-2 19,6 M4,9 Q10,4 16,9 M7,12 Q10,9 13,12 M9.8,15 H10.2");
    private static readonly Geometry Wired = Geometry.Parse("M3,2 H17 V11 H3 Z M10,11 V16 M6,16 H14");
    private static readonly Geometry Offline = Geometry.Parse("M1,6 Q10,-2 19,6 M4,9 Q6,7 9,7 M9.8,15 H10.2 M3,1 L17,16");
    private static readonly Brush Outline = Brush("#7DDCFF");
    private static readonly Brush[] ConsoleColors =
        [Brush("#1767CE"), Brush("#A033A0"), Brush("#168061"), Brush("#C6442B"), Brush("#6444D2"), Brush("#007D9A"), Brush("#9C6200"), Brush("#BE2760")];
    private static readonly Brush[] DarkConsoleColors =
        [Brush("#68ADFF"), Brush("#E48AE4"), Brush("#48D5A6"), Brush("#FF886F"), Brush("#AE9AFF"), Brush("#4DCDDE"), Brush("#E9B661"), Brush("#FF83B3")];
    private static readonly Brush RecentRed = Brush("#D71943");
    private static readonly Brush UtilityGrey = Brush("#5D646D");
    private static readonly Brush DarkUtilityGrey = Brush("#BFC7D0");
    private static readonly Brush DarkCircle = Brush("#343A44");
    private readonly Grid scene = new() { Height = SceneHeight };
    private readonly Ellipse profilePicture = new() { Width = 48, Height = 48 };
    private readonly TextBlock profilePlaceholder = new()
    {
        Text = "\uE77B", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 23,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
    };
    private readonly TextBlock section = Label(18, FontWeights.SemiBold);
    private readonly TextBlock title = Label(32, FontWeights.Normal);
    private readonly TextBlock clock = Label(20, FontWeights.Medium);
    private readonly ShapePath network = new()
    {
        Width = 20, Height = 17, Stretch = Stretch.Uniform, StrokeThickness = 1.6,
        StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
        VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0)
    };
    private readonly DispatcherTimer statusTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly TextBlock empty = Label(20, FontWeights.Normal);
    private readonly Canvas shelf = new() { ClipToBounds = true };
    private readonly Canvas rail = new();
    private readonly TextBlock category = Label(18, FontWeights.SemiBold);
    private readonly Button previousTab = ShoulderPrompt("LB", "PgUp", "Previous category");
    private readonly Button nextTab = ShoulderPrompt("RB", "PgDn", "Next category");
    private readonly Border line = new() { Height = 1 };
    private readonly Dictionary<int, Border> covers = [];
    private readonly List<Border> circles = [];
    private ThemeAssets? assets;
    private SwitchTile[] tiles = [];
    private SwitchTab[] tabs = [];
    private string? row;
    private int coverRevision, collectionRevision, activeTab, selected, firstCover, firstTab;
    private SwitchCoverMode coverMode;
    private bool dark, paletteSet;
    private Brush ink = Brushes.Black, muted = Brushes.DimGray, blue = Brushes.Blue, placeholder = Brushes.LightGray;

    internal event Action<int>? TileChosen, ManageRequested;
    internal event Action<int>? TabChosen;
    internal event Action<int>? TileStep;
    internal event Action<int>? TabStepRequested;
    internal event Action<Game[]>? VisibleGamesChanged;

    public SwitchMenu()
    {
        ClipToBounds = true;
        Child = new Viewbox { Child = scene };
        var profile = new Grid { Width = 48, HorizontalAlignment = HorizontalAlignment.Left };
        profile.Children.Add(profilePicture);
        profile.Children.Add(profilePlaceholder);
        Place(profile, 23, TitleInset, 48);
        section.HorizontalAlignment = HorizontalAlignment.Center;
        var status = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        status.Children.Add(clock);
        status.Children.Add(network);
        Place(status, 36, TitleInset);
        statusTimer.Tick += (_, _) => UpdateStatus();
        Loaded += (_, _) => UpdateStatusTimer();
        IsVisibleChanged += (_, _) => UpdateStatusTimer();
        Unloaded += (_, _) => statusTimer.Stop();
        category.TextAlignment = TextAlignment.Center;
        category.IsHitTestVisible = false;
        Place(section, 36, TitleInset);
        Place(title, TitleTop, TitleInset);
        Place(shelf, 128, ShelfInset, 386);
        empty.VerticalAlignment = VerticalAlignment.Center;
        empty.Margin = new Thickness(12, 170, 0, 0);
        shelf.Children.Add(empty);
        Place(rail, 523, RailInset, 123);
        Canvas.SetTop(category, TabDiameter + 10);
        rail.Children.Add(category);
        previousTab.Click += (_, _) => TabStepRequested?.Invoke(-1);
        nextTab.Click += (_, _) => TabStepRequested?.Invoke(1);
        rail.Children.Add(previousTab);
        rail.Children.Add(nextTab);
        line.VerticalAlignment = VerticalAlignment.Bottom;
        line.Margin = new Thickness(38, 0, 38, 70);
        scene.Children.Add(line);
        SizeChanged += (_, _) => ResizeScene();
        MouseWheel += (_, e) => { TileStep?.Invoke(e.Delta > 0 ? -1 : 1); e.Handled = true; };
    }

    private void Place(FrameworkElement element, double top, double inset, double height = double.NaN)
    {
        element.VerticalAlignment = VerticalAlignment.Top;
        element.Margin = new Thickness(inset, top, inset, 0);
        element.Height = height;
        scene.Children.Add(element);
    }

    internal void Update(ThemeAssets theme, string rowKey, SwitchTab[] categories, SwitchTile[] entries,
        int tab, int selection, string sectionName, string emptyMessage, bool darkMode, SwitchCoverMode mode, bool animate)
    {
        var previous = selected;
        var rowChanged = row != rowKey;
        var newAssets = !ReferenceEquals(assets, theme);
        var paletteChanged = !paletteSet || darkMode != dark;
        if (rowChanged || newAssets || paletteChanged || coverRevision != theme.CoverRevision ||
            collectionRevision != theme.CollectionRevision || !tiles.SequenceEqual(entries))
        {
            foreach (var cover in covers.Values) shelf.Children.Remove(cover);
            covers.Clear();
        }
        if (newAssets || paletteChanged || !tabs.SequenceEqual(categories))
        {
            foreach (var circle in circles) rail.Children.Remove(circle);
            circles.Clear();
        }
        if (rowChanged) firstCover = 0;
        assets = theme;
        row = rowKey;
        tiles = entries;
        tabs = categories;
        activeTab = tab;
        selected = selection;
        coverMode = mode;
        coverRevision = theme.CoverRevision;
        collectionRevision = theme.CollectionRevision;
        if (paletteChanged) SetPalette(darkMode);
        section.Text = sectionName == tabs[activeTab].Title ? "" : sectionName;
        title.Text = tiles.ElementAtOrDefault(selected)?.Title ?? "";
        var titleTop = mode == SwitchCoverMode.AllSquares ? TitleTop + (CoverHeight - CoverWidth) / 2 : TitleTop;
        title.Margin = new Thickness(TitleInset, titleTop, TitleInset, 0);
        category.Text = tabs[activeTab].Title;
        empty.Text = emptyMessage;
        empty.Visibility = tiles.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ResizeScene(!rowChanged && previous != selected && animate && CarouselMotion.Enabled, previous);
    }

    internal Brush FooterInk => ink;

    internal void SetCategoryNavigationEnabled(bool enabled)
    {
        previousTab.IsEnabled = enabled && activeTab > 0;
        nextTab.IsEnabled = enabled && activeTab < tabs.Length - 1;
    }

    private void UpdateStatusTimer()
    {
        if (!IsLoaded || !IsVisible) { statusTimer.Stop(); return; }
        UpdateStatus();
        statusTimer.Start();
    }

    private void UpdateStatus()
    {
        clock.Text = DateTime.Now.ToString("t");
        var connected = false;
        var wireless = false;
        try
        {
            connected = NetworkInterface.GetIsNetworkAvailable();
            wireless = connected && NetworkInterface.GetAllNetworkInterfaces().Any(adapter =>
                adapter.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 &&
                adapter.OperationalStatus == OperationalStatus.Up);
        }
        catch (NetworkInformationException) { }
        network.Data = wireless ? Wifi : connected ? Wired : Offline;
        var label = wireless ? "Wi-Fi connected" : connected ? "Network connected" : "Network disconnected";
        network.ToolTip = label;
        AutomationProperties.SetName(network, label);
    }

    internal void UpdateProfile(BitmapSource? avatar, string account)
    {
        AutomationProperties.SetName(profilePicture, account);
        profilePicture.ToolTip = account;
        profilePlaceholder.IsHitTestVisible = false;
        profilePlaceholder.Visibility = avatar is null ? Visibility.Visible : Visibility.Collapsed;
        if (avatar is not null)
        {
            if (profilePicture.Fill is not ImageBrush current || !ReferenceEquals(current.ImageSource, avatar))
                profilePicture.Fill = new ImageBrush(avatar) { Stretch = Stretch.UniformToFill };
        }
        else profilePicture.Fill = placeholder;
    }

    private void SetPalette(bool darkMode)
    {
        dark = darkMode;
        paletteSet = true;
        Background = Brush(dark ? "#252628" : "#EEEEEF");
        ink = Brush(dark ? "#F4F4F5" : "#232529");
        muted = Brush(dark ? "#BFC0C3" : "#55585E");
        blue = Brush(dark ? "#8CDEFF" : "#0075A8");
        placeholder = Brush(dark ? "#34363A" : "#DCDDE0");
        profilePlaceholder.Foreground = muted;
        section.Foreground = empty.Foreground = muted;
        title.Foreground = category.Foreground = blue;
        clock.Foreground = network.Stroke = previousTab.Foreground = nextTab.Foreground = ink;
        line.Background = Brush(dark ? "#5C5E61" : "#B9BABD");
    }

    private void ResizeScene(bool animate = false, int previous = -1)
    {
        if (assets is null || ActualHeight <= 0 || ActualWidth <= 0) return;
        // Keep the rail and artwork proportional in short windows and let wide screens expose more covers.
        scene.Width = Math.Max(720, SceneHeight * ActualWidth / ActualHeight);
        PaintCovers(animate, previous);
        PaintTabs();
    }

    private void PaintCovers(bool animate, int previous)
    {
        var width = scene.Width - 2 * ShelfInset;
        var capacity = Math.Max(1, (int)((width - 26) / CoverStep));
        firstCover = FirstVisible(firstCover, selected, capacity, tiles.Length);
        var end = Math.Min(tiles.Length, firstCover + capacity + 1);
        foreach (var index in covers.Keys.Where(index => index < firstCover || index >= end).ToArray())
        {
            shelf.Children.Remove(covers[index]);
            covers.Remove(index);
        }
        for (var index = firstCover; index < end; index++)
        {
            var active = index == selected;
            if (!covers.TryGetValue(index, out var frame))
            {
                frame = CreateCover(index);
                covers.Add(index, frame);
                shelf.Children.Add(frame);
            }
            frame.BorderBrush = active ? Outline : Brushes.Transparent;
            Panel.SetZIndex(frame, active ? 1 : 0);
            Canvas.SetLeft(frame, 13 + (index - firstCover) * CoverStep);
            var square = UsesSquare(index);
            var height = square ? CoverWidth : CoverHeight;
            if (frame.Height != height + 8) PaintCoverFace(frame, index);
            Canvas.SetTop(frame, 14 + (CoverHeight - height) / 2);
            var scale = (ScaleTransform)frame.RenderTransform;
            var size = active ? 1.055 : 1;
            var widthScale = coverMode == SwitchCoverMode.UnselectedSquares ? 1 : size;
            if (animate && (active || index == previous))
            {
                var motion = CarouselMotion.AtTargetFrameRate(new DoubleAnimation(scale.ScaleY, size, TimeSpan.FromMilliseconds(115))
                    { FillBehavior = FillBehavior.Stop, EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
                if (coverMode != SwitchCoverMode.UnselectedSquares) scale.BeginAnimation(ScaleTransform.ScaleXProperty, motion);
                else scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, motion);
            }
            else
            {
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            }
            scale.ScaleX = widthScale;
            scale.ScaleY = size;
        }
        VisibleGamesChanged?.Invoke(coverMode == SwitchCoverMode.NoSquares ? [] :
            tiles[firstCover..end].Select(tile => tile.Game).OfType<Game>().ToArray());
    }

    private bool UsesSquare(int index) => coverMode == SwitchCoverMode.AllSquares ||
        coverMode == SwitchCoverMode.UnselectedSquares && index != selected;

    private Border CreateCover(int index)
    {
        var frame = new Border
        {
            Width = CoverWidth + 8, BorderThickness = new Thickness(4),
            CornerRadius = new CornerRadius(9), RenderTransformOrigin = new Point(.5, .5),
            RenderTransform = new ScaleTransform(1, 1),
            Child = ActionButton(tiles[index].Title, new Border(), () => TileChosen?.Invoke(index))
        };
        if (tiles[index].Game is not null)
            frame.MouseRightButtonDown += (_, e) => { e.Handled = true; ManageRequested?.Invoke(index); };
        PaintCoverFace(frame, index);
        return frame;
    }

    internal void RefreshSquareArtwork(Game game)
    {
        foreach (var (index, frame) in covers)
            if (UsesSquare(index) && tiles[index].Game?.Key == game.Key) PaintCoverFace(frame, index);
    }

    private void PaintCoverFace(Border frame, int index)
    {
        var item = tiles[index];
        var square = UsesSquare(index);
        var height = square ? CoverWidth : CoverHeight;
        frame.Height = height + 8;
        var source = item.Game is { } game
            ? (square ? assets!.SteamArt(game, SteamArtworkSlot.Square) : null) ?? assets!.CoverArt(game)
            : item.Collection is { } collection ? assets!.CollectionCover(collection) : null;
        var artwork = assets!.BoxImage(source, 540);
        var fallback = Label(18, FontWeights.SemiBold);
        fallback.Text = item.Title;
        fallback.TextWrapping = TextWrapping.Wrap;
        fallback.TextAlignment = TextAlignment.Center;
        fallback.VerticalAlignment = VerticalAlignment.Center;
        fallback.Foreground = ink;
        fallback.Margin = new Thickness(12);
        var face = (Border)((Button)frame.Child).Content;
        face.Background = placeholder;
        face.CornerRadius = new CornerRadius(5);
        face.Clip = new RectangleGeometry(new Rect(0, 0, CoverWidth, height), 5, 5);
        face.Child = artwork is null ? fallback : AnimatedArtwork.View(artwork,
            item.Game is null ? Stretch.Uniform : Stretch.UniformToFill);
    }

    private void PaintTabs()
    {
        var railWidth = scene.Width - 2 * RailInset;
        var capacity = Math.Max(1, (int)((railWidth - 2 * ShoulderSlot) / TabStep));
        firstTab = FirstVisible(firstTab, activeTab, capacity, tabs.Length);
        var left = (railWidth - Math.Min(capacity, tabs.Length) * TabStep) / 2;
        for (var index = 0; index < tabs.Length; index++)
        {
            if (circles.Count == index)
            {
                var circle = CreateCircle(tabs[index], index);
                circles.Add(circle);
                rail.Children.Add(circle);
            }
            var item = circles[index];
            var active = index == activeTab;
            item.Visibility = index >= firstTab && index < firstTab + capacity ? Visibility.Visible : Visibility.Collapsed;
            item.BorderBrush = active ? Outline : Brushes.Transparent;
            Canvas.SetLeft(item, left + (index - firstTab) * TabStep + (TabStep - TabDiameter) / 2);
            Canvas.SetTop(item, 1);
        }
        var activeCenter = left + (activeTab - firstTab + .5) * TabStep;
        var edgeRoom = Math.Min(activeCenter, railWidth - activeCenter) + RailInset - 16;
        category.Width = Math.Min(320, 2 * edgeRoom);
        Canvas.SetLeft(category, activeCenter - category.Width / 2);
        Canvas.SetLeft(previousTab, left - ShoulderSlot);
        Canvas.SetLeft(nextTab, railWidth - left);
        Canvas.SetTop(previousTab, (TabDiameter - 32) / 2 + 1);
        Canvas.SetTop(nextTab, Canvas.GetTop(previousTab));
    }

    private Border CreateCircle(SwitchTab tab, int index)
    {
        var recents = index == 0;
        var consoleColors = dark ? DarkConsoleColors : ConsoleColors;
        var color = recents ? Brushes.White : tab.Console is { } platform
            ? consoleColors[PlatformColor(assets!.Roles.Platform(platform) ?? platform.Id)]
            : dark ? DarkUtilityGrey : UtilityGrey;
        var background = recents ? RecentRed : dark ? DarkCircle : Brushes.White;
        var icon = new Border { Width = 40, Height = 40 };
        if (tab.Console is { } console && assets!.XmbWireframe(console) is { } bitmap)
        {
            icon.Background = color;
            icon.OpacityMask = new ImageBrush(bitmap) { Stretch = Stretch.Uniform };
        }
        else
        {
            var geometry = tab.Key switch
            {
                "recents" => XmbMenu.RecentsWireframe,
                "collections" => XmbMenu.CollectionsWireframe,
                "settings" => XmbMenu.SettingsWireframe,
                _ => "M 2,8 H 29 V 24 H 2 Z M 6,16 H 14 M 10,12 V 20 M 20,16 H 21 M 25,12 H 26"
            };
            icon.Child = new ShapePath
            {
                Data = Geometry.Parse(geometry), Stroke = color, StrokeThickness = 3.5, Stretch = Stretch.Uniform,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round
            };
        }
        var face = new Border { Background = background, CornerRadius = new CornerRadius(TabDiameter / 2 - TabBorder), Child = icon };
        return new Border
        {
            Width = TabDiameter, Height = TabDiameter, BorderThickness = new Thickness(TabBorder), CornerRadius = new CornerRadius(TabDiameter / 2),
            Child = ActionButton(tab.Title, face, () => TabChosen?.Invoke(index))
        };
    }

    private static int PlatformColor(string platform)
    {
        var hash = 0;
        foreach (var letter in platform) hash = (hash * 31 + char.ToUpperInvariant(letter)) % ConsoleColors.Length;
        return hash;
    }

    private static int FirstVisible(int first, int active, int capacity, int count) =>
        Math.Clamp(first, Math.Max(0, active - capacity + 1), Math.Max(0, Math.Min(active, count - capacity)));

    private static readonly ControlTemplate HitTarget = new(typeof(Button))
    {
        VisualTree = new FrameworkElementFactory(typeof(ContentPresenter))
    };

    private static Button ActionButton(string name, FrameworkElement content, Action click)
    {
        var button = new Button
        {
            Content = content, Template = HitTarget, Focusable = false, Cursor = Cursors.Hand, ToolTip = name,
            Margin = new Thickness(0), Padding = new Thickness(0), BorderThickness = new Thickness(0)
        };
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => click();
        return button;
    }

    private static Button ShoulderPrompt(string tag, string key, string label)
    {
        var button = new Button { Tag = tag, Width = ShoulderSlot, Height = 32, Focusable = false, ToolTip = label };
        button.SetResourceReference(StyleProperty, "XboxPrompt");
        PromptInput.SetKeyLabel(button, key);
        AutomationProperties.SetName(button, label);
        return button;
    }

    private static TextBlock Label(double size, FontWeight weight) => new()
    {
        FontSize = size, FontWeight = weight, TextTrimming = TextTrimming.CharacterEllipsis
    };

    private static SolidColorBrush Brush(string hex)
    {
        var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        brush.Freeze();
        return brush;
    }
}
