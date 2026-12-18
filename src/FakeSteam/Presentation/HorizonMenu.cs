using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using FakeSteam.Steam;

namespace FakeSteam.Presentation;

internal sealed record HorizonTile(string Title, string? Icon = null, string? Image = null,
    string? Subtitle = null, bool Account = false, bool Enabled = true, Game? Game = null,
    SteamCollection? Collection = null, bool Featured = false, BitmapSource? Portrait = null);

public sealed class HorizonMenu : Grid
{
    private const double StageWidth = 1440, StageHeight = 810;
    private const double VanishingY = 415, FrontBaseline = 632;
    private const double RowLeft = 117, RowGap = 4;
    private readonly Canvas floorRow = new()
    {
        IsHitTestVisible = false, Width = StageWidth, Height = StageHeight,
        Clip = new RectangleGeometry(new Rect(0, StageHeight * HorizonLandscape.SkyFraction,
            StageWidth, StageHeight * (1 - HorizonLandscape.SkyFraction)))
    };
    private readonly Canvas tileRow = new() { Width = StageWidth, Height = StageHeight };
    private readonly Canvas avatarLayer = new() { IsHitTestVisible = false, Width = StageWidth, Height = StageHeight };
    private readonly Canvas liveAvatarLayer = new() { IsHitTestVisible = false };
    private readonly Image avatar = new() { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly Rectangle avatarReflection = new() { Visibility = Visibility.Collapsed };
    private readonly Ellipse avatarShadow = new() { Visibility = Visibility.Collapsed };
    private readonly ScaleTransform avatarIdle = new(1, 1);
    private readonly DispatcherTimer avatarLoop = new(DispatcherPriority.Background) { Interval = HorizonLiveAvatar.FrameTime };
    private readonly ImageBrush avatarMirror = new()
    {
        Stretch = Stretch.Fill, RelativeTransform = new ScaleTransform(1, -1, .5, .5)
    };
    private BitmapSource? avatarStill;
    private HorizonAvatarMotion? avatarFrames;
    private double avatarCenter, avatarFeet;
    private CancellationTokenSource? avatarCapture;
    private CancellationTokenSource? liveRequest;
    private HorizonAvatarSurface? liveAvatar;
    private bool liveReady;
    private bool avatarCaptureAttempted;
    private long avatarStartedAt;
    private int displayedAvatarFrame;
    private string? avatarManifest, avatarDataPath;
    private LauncherLog? avatarLog;
    private bool avatarEnabled, avatarActive, avatarOnscreen, avatarMoving;
    private readonly TextBlock[] labels;
    private readonly TextBlock rowHeading, emptyMessage, counter;
    private readonly StackPanel footer = new() { Orientation = Orientation.Horizontal };
    private readonly Button selectPrompt, backPrompt, searchPrompt, playPrompt, settingsPrompt, editAvatarPrompt;
    private readonly Dictionary<int, TileView> tiles = [];
    private HorizonTile[] entries = [];
    private IReadOnlyList<SteamCollection> collections = [];
    private ThemeAssets? assets;
    private string? rowKey;
    private bool moving;
    private int targetIndex, targetSection;
    private double scrollPosition, sectionPosition, fromScroll, fromSection;
    private TimeSpan? motionStart;

    internal event Action<int>? SectionChosen;
    internal event Action<int>? TileChosen, ManageRequested;
    internal event Action? SelectRequested, BackRequested, SearchRequested, PlayRequested, SettingsRequested, EditAvatarRequested;

    public HorizonMenu()
    {
        Background = Brushes.Transparent;
        ClipToBounds = true;
        var stage = new Canvas { Width = StageWidth, Height = StageHeight };
        Children.Add(new Viewbox { Child = stage, Stretch = Stretch.Uniform });
        // Let WebView2 rasterize at the actual output size instead of enlarging its captured texture with the stage.
        Children.Add(liveAvatarLayer);
        SizeChanged += (_, _) => PositionLiveAvatar();
        stage.Children.Add(floorRow);
        stage.Children.Add(tileRow);
        avatar.RenderTransform = avatarReflection.RenderTransform = avatarIdle;
        avatar.RenderTransformOrigin = new Point(.5, 1);
        avatarReflection.RenderTransformOrigin = new Point(.5, 0);
        avatarReflection.Fill = avatarMirror;
        avatarReflection.OpacityMask = ReflectionFade;
        avatarLoop.Tick += (_, _) =>
        {
            if (avatarFrames is not { } motion) return;
            var index = motion.FrameIndexAt(Stopwatch.GetElapsedTime(avatarStartedAt));
            if (index == displayedAvatarFrame) return;
            displayedAvatarFrame = index;
            avatar.Source = avatarMirror.ImageSource = motion.Frames[index];
        };
        avatarLayer.Children.Add(avatar);
        stage.Children.Add(avatarLayer);
        RenderOptions.SetBitmapScalingMode(avatar, BitmapScalingMode.HighQuality);
        var navigation = new Canvas
        {
            Width = 540, Height = 222, ClipToBounds = true
        };
        Canvas.SetLeft(navigation, 116);
        Canvas.SetTop(navigation, 26);
        stage.Children.Add(navigation);
        labels = new[] { "My Steamboy", "Consoles", "Collections" }.Select((name, index) =>
        {
            var label = MakeText(name, 43, FontWeights.Light);
            label.Background = Brushes.Transparent;
            label.Cursor = Cursors.Hand;
            label.Effect = LabelShadow();
            label.MouseLeftButtonDown += (_, e) => { SectionChosen?.Invoke(index); e.Handled = true; };
            navigation.Children.Add(label);
            return label;
        }).ToArray();
        rowHeading = MakeText("", 24, FontWeights.Medium);
        rowHeading.IsHitTestVisible = false;
        rowHeading.Effect = LabelShadow();
        Place(rowHeading, 119, 251);
        emptyMessage = MakeText("", 30, FontWeights.Light);
        emptyMessage.IsHitTestVisible = false;
        emptyMessage.Effect = LabelShadow();
        Place(emptyMessage, 119, 401);
        counter = MakeText("", 21, FontWeights.Normal);
        counter.IsHitTestVisible = false;
        counter.Effect = LabelShadow();
        Place(counter, 117, 644);
        tileRow.LayoutUpdated += (_, _) =>
        {
            if (tiles.TryGetValue(0, out var featured) && featured.MeasureFootprint()) ProjectTiles();
            else PositionCounter();
        };
        selectPrompt = Prompt("A", "Enter", "Select", () => SelectRequested?.Invoke());
        playPrompt = Prompt("X", "X", "Play", () => PlayRequested?.Invoke());
        editAvatarPrompt = Prompt("Y", "Y", "Edit avatar", () => EditAvatarRequested?.Invoke());
        searchPrompt = Prompt("Menu", "F3", "Search", () => SearchRequested?.Invoke());
        settingsPrompt = Prompt("View", "F2", "Settings", () => SettingsRequested?.Invoke());
        backPrompt = Prompt("B", "Esc", "Back", () => BackRequested?.Invoke());
        Canvas.SetLeft(footer, 110);
        Canvas.SetTop(footer, 716);
        stage.Children.Add(footer);
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) StopMotion();
            UpdateAvatarPlayback();
        };
        Unloaded += (_, _) => ResetAvatarCapture();

        void Place(TextBlock label, double x, double y)
        {
            Canvas.SetLeft(label, x);
            Canvas.SetTop(label, y);
            stage.Children.Add(label);
        }
    }

    internal void UpdateAvatar(BitmapSource? image, string? manifest, bool show, string dataPath, LauncherLog log)
    {
        var nextManifest = SonaAccount.ValidManifest(manifest) ? manifest : null;
        var visibilityChanged = avatarEnabled != show;
        avatarEnabled = show;
        if (ReferenceEquals(avatarStill, image) && avatarManifest == nextManifest)
        {
            if (visibilityChanged) PositionAvatar();
            return;
        }
        ResetAvatarCapture();
        avatarStill = image;
        avatarManifest = nextManifest;
        avatarDataPath = dataPath;
        avatarLog = log;
        SizeAvatar(image);
        PositionAvatar();
    }

    private void SizeAvatar(BitmapSource? image)
    {
        avatar.Source = avatarMirror.ImageSource = image;
        if (image is null) return;
        var scale = Math.Min(242d / image.PixelWidth, 360d / image.PixelHeight);
        avatar.Width = avatarReflection.Width = image.PixelWidth * scale;
        avatar.Height = avatarReflection.Height = image.PixelHeight * scale;
        avatarCenter = avatar.Width / 2;
        avatarFeet = avatar.Height;
        avatarShadow.Width = Math.Clamp(avatar.Width * .8, 36, 150);
        avatarShadow.Height = 20;
        avatarShadow.Fill = Contact;
    }

    internal void SetAvatarActive(bool active)
    {
        if (avatarActive == active) return;
        avatarActive = active;
        UpdateAvatarPlayback();
    }

    internal void WarmAvatar()
    {
        if (!avatarOnscreen || !IsVisible || !CarouselMotion.Enabled ||
            avatarCaptureAttempted || avatarManifest is not { } manifest) return;
        avatarCaptureAttempted = true;
        _ = StartLiveAvatar(manifest, avatarDataPath!, avatarLog!);
    }

    private void PositionAvatar()
    {
        avatarOnscreen = false;
        if (avatarEnabled && avatar.Source is not null && tiles.TryGetValue(1, out var profile) && profile.Entry.Account)
        {
            var bounds = profile.ProjectedBounds;
            var center = bounds.Right - Math.Clamp(bounds.Width * .16, 25, 48);
            var feet = bounds.Bottom + 31;
            avatarOnscreen = profile.Host.Opacity > .04 && center > -40 && center < StageWidth + 40;
            if (avatarOnscreen)
            {
                avatarLayer.Opacity = avatarReflection.Opacity = avatarShadow.Opacity = profile.Host.Opacity;
                var frameCenter = center - avatarCenter + avatar.Width / 2;
                AvatarPosition(avatar, frameCenter, feet - avatarFeet);
                AvatarPosition(avatarReflection, frameCenter, feet - (avatar.Height - avatarFeet));
                AvatarPosition(avatarShadow, center, feet - avatarShadow.Height / 2);
                PositionLiveAvatar();
            }
        }
        UpdateAvatarPlayback();
    }

    private static void AvatarPosition(FrameworkElement element, double center, double top)
    {
        Canvas.SetLeft(element, center - element.Width / 2);
        Canvas.SetTop(element, top);
    }

    private void PositionLiveAvatar()
    {
        if (liveAvatar is not { } surface || ActualWidth <= 0 || ActualHeight <= 0) return;
        var scale = Math.Min(ActualWidth / StageWidth, ActualHeight / StageHeight);
        surface.SizeForStage(scale);
        var center = Canvas.GetLeft(avatarShadow) + avatarShadow.Width / 2;
        var feet = Canvas.GetTop(avatarShadow) + avatarShadow.Height / 2;
        var originX = (ActualWidth - StageWidth * scale) / 2;
        var originY = (ActualHeight - StageHeight * scale) / 2;
        liveAvatarLayer.Opacity = avatarLayer.Opacity;
        AvatarPosition(surface, originX + center * scale, originY + (feet - HorizonAvatarSurface.FootY) * scale);
    }

    private void UpdateAvatarPlayback()
    {
        var canAnimate = avatarOnscreen && avatarActive && IsVisible && CarouselMotion.Enabled;
        if (canAnimate) WarmAvatar();
        var showLive = canAnimate && liveReady;
        liveAvatar?.SetRevealed(showLive);
        var playing = canAnimate && !showLive && avatarFrames is not null;
        var shouldMove = canAnimate && !playing && !showLive;
        if (avatarMoving != shouldMove)
        {
            avatarMoving = shouldMove;
            avatarIdle.BeginAnimation(ScaleTransform.ScaleXProperty, shouldMove ? IdleScale(.991, 1.01) : null);
            avatarIdle.BeginAnimation(ScaleTransform.ScaleYProperty, shouldMove ? IdleScale(.988, 1.008) : null);
        }
        avatar.Visibility = avatarOnscreen ? Visibility.Visible : Visibility.Collapsed;
        CarouselMotion.Fade(avatar, showLive ? 0 : 1, animate: showLive);
        avatarReflection.Visibility = avatarOnscreen ? Visibility.Visible : Visibility.Collapsed;
        avatarShadow.Visibility = avatarOnscreen ? Visibility.Visible : Visibility.Collapsed;
        if (playing && !avatarLoop.IsEnabled)
        {
            var motion = avatarFrames!;
            var frame = motion.Frames[0];
            var scale = avatar.Height / motion.StandingHeight;
            avatar.Source = avatarMirror.ImageSource = frame;
            avatar.Width = avatarReflection.Width = frame.PixelWidth * scale;
            avatar.Height = avatarReflection.Height = frame.PixelHeight * scale;
            avatarCenter = motion.Center * scale;
            avatarFeet = motion.Feet * scale;
            avatarStartedAt = Stopwatch.GetTimestamp();
            displayedAvatarFrame = 0;
            avatarLoop.Start();
            PositionAvatar();
        }
        else if (!playing && avatarLoop.IsEnabled)
        {
            avatarLoop.Stop();
            SizeAvatar(avatarStill);
            PositionAvatar();
        }

        static DoubleAnimation IdleScale(double from, double to) => new(from, to, TimeSpan.FromSeconds(2.15))
        {
            AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase()
        };
    }

    private async Task StartLiveAvatar(string manifest, string path, LauncherLog log)
    {
        var request = new CancellationTokenSource();
        var token = request.Token;
        liveRequest = request;
        var surface = new HorizonAvatarSurface();
        liveAvatar = surface;
        PositionLiveAvatar();
        liveAvatarLayer.Children.Add(surface);
        try
        {
            await Dispatcher.Yield(DispatcherPriority.Background);
            token.ThrowIfCancellationRequested();
            await surface.Start(manifest, avatar.Height, path, token, Fallback);
            if (token.IsCancellationRequested) return;
            liveReady = true;
            UpdateAvatarPlayback();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
            or NotSupportedException or ArgumentException or TimeoutException or System.Runtime.InteropServices.COMException)
        {
            log.Write($"Horizon live avatar: {ex.Message}");
            Fallback();
        }

        void Fallback()
        {
            if (token.IsCancellationRequested) return;
            RemoveLiveAvatar();
            UpdateAvatarPlayback();
            _ = CaptureAvatarMotion(manifest, path, log);
        }
    }

    private void RemoveLiveAvatar()
    {
        liveReady = false;
        liveRequest?.Cancel();
        liveRequest?.Dispose();
        liveRequest = null;
        if (liveAvatar is not { } surface) return;
        liveAvatar = null;
        liveAvatarLayer.Children.Remove(surface);
        surface.Dispose();
    }

    private async Task CaptureAvatarMotion(string manifest, string path, LauncherLog log)
    {
        using var request = new CancellationTokenSource();
        avatarCapture = request;
        try
        {
            var frames = await HorizonLiveAvatar.Capture(manifest, path, request.Token);
            if (!request.IsCancellationRequested)
            {
                avatarFrames = frames;
                UpdateAvatarPlayback();
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
            or NotSupportedException or FormatException or ArgumentException or System.Runtime.InteropServices.COMException)
        { log.Write($"Horizon avatar animation: {ex.Message}"); }
        finally
        {
            if (ReferenceEquals(avatarCapture, request)) avatarCapture = null;
        }
    }

    private void ResetAvatarCapture()
    {
        RemoveLiveAvatar();
        avatarCapture?.Cancel();
        avatarCapture = null;
        avatarCaptureAttempted = false;
        avatarFrames = null;
        avatarLoop.Stop();
    }

    private Button Prompt(string tag, string key, string label, Action choose)
    {
        var button = new Button { Content = label, Tag = tag, FontSize = 19, Margin = new Thickness(0, 0, 13, 0) };
        button.SetResourceReference(StyleProperty, "BladesPrompt");
        PromptInput.SetKeyLabel(button, key);
        button.Click += (_, _) => choose();
        footer.Children.Add(button);
        return button;
    }

    internal void UpdatePlayPrompt(string label, bool hasGame, bool enabled)
    {
        playPrompt.Content = label;
        playPrompt.Visibility = hasGame ? Visibility.Visible : Visibility.Collapsed;
        playPrompt.IsEnabled = enabled;
    }

    internal void UpdatePrompts(bool visible, bool enabled, bool canSelect, bool canGoBack, bool profileSelected)
    {
        selectPrompt.Content = profileSelected ? "Choose avatar" : "Select";
        footer.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        selectPrompt.IsEnabled = enabled && canSelect;
        searchPrompt.IsEnabled = settingsPrompt.IsEnabled = backPrompt.IsEnabled = editAvatarPrompt.IsEnabled = enabled;
        backPrompt.Visibility = canGoBack ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void Update(ThemeAssets theme, IReadOnlyList<SteamCollection> libraryCollections, string key,
        HorizonTile[] row, int section, int index, bool games, string? title, bool animate)
    {
        animate &= CarouselMotion.Enabled;
        key += "/" + (games || section == 0 ? theme.CoverRevision : theme.CollectionRevision);
        var changedRow = rowKey != key || !ReferenceEquals(assets, theme);
        if (changedRow)
        {
            tileRow.Children.Clear();
            floorRow.Children.Clear();
            floorRow.Children.Add(avatarReflection);
            floorRow.Children.Add(avatarShadow);
            Panel.SetZIndex(avatarReflection, 1);
            Panel.SetZIndex(avatarShadow, 2);
            tiles.Clear();
            scrollPosition = index;
            tileRow.BeginAnimation(OpacityProperty, animate
                ? CarouselMotion.AtTargetFrameRate(new DoubleAnimation(.2, 1, TimeSpan.FromMilliseconds(220))) : null);
        }
        else
        {
            foreach (var (tileIndex, tile) in tiles.ToArray())
                if (row.ElementAtOrDefault(tileIndex) != tile.Entry) RemoveTile(tileIndex);
        }
        rowKey = key;
        assets = theme;
        collections = libraryCollections;
        entries = row;
        rowHeading.Text = title ?? "";
        emptyMessage.Text = row.Length == 0 ? games ? "No games in this folder" :
            section == 1 ? "No consoles" : "No collections" : "";
        var changedTarget = index != targetIndex || section != targetSection || changedRow;
        targetIndex = index;
        targetSection = section;
        counter.Text = row.Length == 0 ? "" : $"{index + 1} of {row.Length}";
        if (!animate && changedTarget)
        {
            StopMotion();
            scrollPosition = targetIndex;
            sectionPosition = targetSection;
        }
        else if (animate && changedTarget)
        {
            fromScroll = scrollPosition;
            fromSection = sectionPosition;
            motionStart = null;
            if (!moving)
            {
                CompositionTarget.Rendering += Animate;
                moving = true;
            }
        }
        ArrangeStage();
    }

    private void Animate(object? sender, EventArgs e)
    {
        if (e is not RenderingEventArgs frame) return;
        motionStart ??= frame.RenderingTime;
        var t = Math.Clamp((frame.RenderingTime - motionStart.Value).TotalMilliseconds / 265, 0, 1);
        var eased = 1 - Math.Pow(1 - t, 3);
        scrollPosition = fromScroll + (targetIndex - fromScroll) * eased;
        sectionPosition = fromSection + (targetSection - fromSection) * eased;
        ArrangeStage();
        if (t >= 1) StopMotion();
    }

    private void StopMotion()
    {
        if (!moving) return;
        CompositionTarget.Rendering -= Animate;
        moving = false;
        scrollPosition = targetIndex;
        sectionPosition = targetSection;
    }

    private void ArrangeStage()
    {
        for (var i = 0; i < labels.Length; i++)
        {
            var delta = i - sectionPosition;
            var label = labels[i];
            Canvas.SetTop(label, 155 - delta * 56);
            label.Opacity = delta >= 0 ? Math.Max(0, 1 - delta * .36) : Math.Max(0, 1 + delta * 3);
            label.Visibility = label.Opacity > 0 ? Visibility.Visible : Visibility.Hidden;
            label.IsHitTestVisible = label.Opacity > .13 && i >= targetSection;
        }

        if (assets is null) return;
        var first = Math.Max(0, (int)Math.Floor(scrollPosition));
        var last = Math.Min(entries.Length - 1, first + 8);
        foreach (var i in tiles.Keys.ToArray())
            if (i < first || i > last) RemoveTile(i);
        for (var i = first; i <= last; i++)
        {
            if (!tiles.TryGetValue(i, out var tile))
            {
                var entry = entries[i];
                var tileIndex = i;
                var media = entry is { Featured: true, Game: { } game }
                    ? CartridgeVisual.Create(game, assets, collections) : null;
                tile = new TileView(entry, TileFace(assets, entry, media), media, () => TileChosen?.Invoke(tileIndex));
                if (entry.Game is not null)
                    tile.Face.MouseRightButtonDown += (_, e) => { e.Handled = true; ManageRequested?.Invoke(tileIndex); };
                tiles.Add(i, tile);
                tileRow.Children.Add(tile.Host);
                if (tile.Floor is { } floor) floorRow.Children.Add(floor);
            }
        }
        ProjectTiles();
    }

    private void ProjectTiles()
    {
        var first = Math.Max(0, (int)Math.Floor(scrollPosition));
        var left = RowLeft;
        if (tiles.TryGetValue(first, out var outgoing))
            left -= (scrollPosition - first) * (outgoing.Footprint.Width * TileView.ScaleAt(first - scrollPosition) + RowGap);
        for (var i = first; tiles.TryGetValue(i, out var tile); i++)
        {
            var distance = i - scrollPosition;
            tile.Project(distance, left);
            left += tile.ProjectedBounds.Width + RowGap;
        }
        PositionCounter();
        PositionAvatar();
    }

    private void PositionCounter()
    {
        if (!tiles.TryGetValue(targetIndex, out var tile)) return;
        var point = tile.CounterPosition(tileRow);
        if (Canvas.GetLeft(counter) != point.X) Canvas.SetLeft(counter, point.X);
        if (Canvas.GetTop(counter) != point.Y) Canvas.SetTop(counter, point.Y);
    }

    private void RemoveTile(int index)
    {
        var tile = tiles[index];
        tileRow.Children.Remove(tile.Host);
        if (tile.Floor is { } floor) floorRow.Children.Remove(floor);
        tiles.Remove(index);
    }

    private static Border TileFace(ThemeAssets assets, HorizonTile entry, CarouselVisual? media)
    {
        if (media is not null)
            return new Border { Width = 320, Height = 342, Background = Brushes.Transparent, Child = media.Element };

        var grid = new Grid { ClipToBounds = true };
        var face = new Border
        {
            Width = entry.Game is null ? 320 : 228, Height = 342, ClipToBounds = true,
            BorderThickness = new Thickness(2), Child = grid,
            Background = entry.Game is null ? PanelFill : Brushes.Transparent
        };
        if (entry.Game is { } game)
        {
            var poster = assets.BoxImage(assets.CoverArt(game), 420);
            if (poster is not null) grid.Children.Add(AnimatedArtwork.View(poster, Stretch.UniformToFill));
            else grid.Children.Add(Icon("\uE7FC", 58));
            return face;
        }

        grid.Children.Add(new Border { Background = PanelHighlight, IsHitTestVisible = false });
        var art = entry.Collection is { } collection ? assets.BoxImage(assets.CollectionCover(collection), 340) :
            entry.Portrait ?? assets.BoxImage(entry.Image, 192);
        if (art is not null)
        {
            var image = new Image
            {
                Source = art, Width = entry.Account ? 104 : 182, Height = entry.Account ? 104 : 167,
                Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(24, 24, 0, 0)
            };
            grid.Children.Add(image);
        }
        else
        {
            var glyph = Icon(entry.Icon ?? "", entry.Account ? 66 : 88);
            glyph.HorizontalAlignment = HorizontalAlignment.Left;
            glyph.VerticalAlignment = VerticalAlignment.Top;
            glyph.Margin = new Thickness(30, 35, 0, 0);
            grid.Children.Add(glyph);
        }

        var caption = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(24, 0, 21, 26) };
        var title = MakeText(entry.Title, 33, FontWeights.SemiBold);
        title.TextWrapping = TextWrapping.Wrap;
        title.MaxHeight = 124;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        caption.Children.Add(title);
        if (entry.Subtitle is { } subtitle)
        {
            var facts = MakeText(subtitle, 17, FontWeights.Normal);
            facts.Margin = new Thickness(0, 6, 0, 0);
            facts.TextWrapping = TextWrapping.Wrap;
            caption.Children.Add(facts);
        }
        grid.Children.Add(caption);
        return face;
    }

    internal static readonly Brush PanelFill = PanelBrush(new LinearGradientBrush
    {
        StartPoint = new Point(0, 0), EndPoint = new Point(.14, 1),
        GradientStops =
        [
            new(Color.FromRgb(119, 167, 52), 0),
            new(Color.FromRgb(76, 125, 29), .19),
            new(Color.FromRgb(41, 82, 23), .45),
            new(Color.FromRgb(16, 39, 17), .79),
            new(Color.FromRgb(6, 25, 14), 1)
        ]
    });

    internal static readonly Brush PanelHighlight = PanelBrush(new RadialGradientBrush
    {
        Center = new Point(.23, 0), GradientOrigin = new Point(.23, 0), RadiusX = .82, RadiusY = .53,
        GradientStops =
        [
            new(Color.FromArgb(150, 227, 243, 140), 0),
            new(Color.FromArgb(61, 197, 225, 104), .43),
            new(Color.FromArgb(0, 197, 225, 104), 1)
        ]
    });

    private static Brush PanelBrush(Brush brush)
    {
        brush.Freeze();
        return brush;
    }

    private static TextBlock MakeText(string text, double size, FontWeight weight) => new()
    {
        Text = text, FontFamily = new FontFamily("Segoe UI"), FontSize = size, FontWeight = weight,
        Foreground = HorizonLandscape.Ink
    };

    private static TextBlock Icon(string text, double size) => new()
    {
        Text = text, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = size, Foreground = HorizonLandscape.Ink,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
    };

    private static DropShadowEffect LabelShadow() => new()
    {
        Color = Colors.Black, BlurRadius = 13, ShadowDepth = 2, Opacity = .8
    };

    internal static readonly Brush ReflectionFade = PanelBrush(new LinearGradientBrush
    {
        StartPoint = new Point(0, 0), EndPoint = new Point(0, 1),
        GradientStops = [new(Color.FromArgb(74, 0, 0, 0), 0), new(Color.FromArgb(24, 0, 0, 0), .19), new(Colors.Transparent, .52)]
    });
    private static readonly Brush Contact = PanelBrush(new RadialGradientBrush
    {
        GradientStops = [new(Color.FromArgb(142, 0, 0, 0), 0), new(Color.FromArgb(82, 0, 0, 0), .54), new(Colors.Transparent, 1)]
    });

    private sealed class TileView
    {
        private static readonly Brush SelectedEdge = HorizonLandscape.Brush("#DCF89F");
        private static readonly Brush Edge = HorizonLandscape.Gradient("#A3C66A", "#5C8342", "#253F28");
        private readonly ScaleTransform scale = new();
        private readonly TranslateTransform offset = new();
        private readonly CarouselVisual? media;
        private bool? outlined;
        internal HorizonTile Entry { get; }
        internal Border Face { get; }
        internal Grid Host { get; }
        internal Canvas? Floor { get; }
        internal Rect Footprint { get; private set; }
        internal Rect ProjectedBounds { get; private set; }

        internal TileView(HorizonTile entry, Border face, CarouselVisual? media, Action chosen)
        {
            Entry = entry;
            Face = face;
            this.media = media;
            Footprint = new Rect(0, 0, face.Width, face.Height);
            var projection = new TransformGroup { Children = { scale, offset } };
            Host = new Grid { Width = face.Width, Height = face.Height, RenderTransform = projection, Children = { face } };
            if (media is null)
            {
                Floor = new Canvas { RenderTransform = projection };
                var mirror = new Rectangle
                {
                    Width = face.Width, Height = face.Height, OpacityMask = ReflectionFade,
                    Fill = new VisualBrush(face) { AutoLayoutContent = false, Stretch = Stretch.Fill,
                        RelativeTransform = new ScaleTransform(1, -1, .5, .5) }
                };
                Canvas.SetTop(mirror, face.Height + 1);
                Floor.Children.Add(mirror);
                var shadow = new Ellipse { Width = face.Width + 34, Height = 24, Fill = Contact };
                Canvas.SetLeft(shadow, -17);
                Canvas.SetTop(shadow, face.Height - 12);
                Floor.Children.Add(shadow);
            }
            AutomationProperties.SetName(face, entry.Title);
            if (entry.Enabled) face.Cursor = Cursors.Hand;
            face.MouseLeftButtonDown += (_, e) =>
            {
                if (entry.Enabled) chosen();
                e.Handled = true;
            };
        }

        internal Point CounterPosition(Visual stage)
        {
            if (media?.CoverBounds?.Invoke(stage, true) is { IsEmpty: false } bounds)
                return new Point(bounds.Left, bounds.Bottom + 9);
            return new Point(offset.X, offset.Y + Face.Height * scale.ScaleY + 9);
        }

        internal bool MeasureFootprint()
        {
            if (media?.VisibleMediaBounds?.Invoke(Host) is not { IsEmpty: false } bounds ||
                bounds.Width <= 0 || bounds.Height <= 0) return false;
            // Reserve the featured item's outline during the slide out as well.
            if (media.CoverBounds?.Invoke(Host, true) is { IsEmpty: false } outline) bounds.Union(outline);
            if (Math.Abs(bounds.Left - Footprint.Left) + Math.Abs(bounds.Top - Footprint.Top) +
                Math.Abs(bounds.Width - Footprint.Width) + Math.Abs(bounds.Height - Footprint.Height) < .01) return false;
            Footprint = bounds;
            return true;
        }

        internal static double ScaleAt(double distance) =>
            1 / (1 + Math.Max(0, distance) / 3 + Math.Min(0, distance) * .10);

        internal void Project(double distance, double left)
        {
            var ahead = Math.Max(0, distance);
            var passed = Math.Min(0, distance);
            var size = ScaleAt(distance);
            scale.ScaleX = scale.ScaleY = size;
            offset.X = left - Footprint.Left * size;
            var baseline = VanishingY + (FrontBaseline - VanishingY) * size;
            offset.Y = baseline - Footprint.Bottom * size;
            ProjectedBounds = new Rect(left, baseline - Footprint.Height * size, Footprint.Width * size, Footprint.Height * size);
            Host.Opacity = Math.Clamp((1 + passed * 1.7) * Math.Clamp((StageWidth - left) / 125, 0, 1) *
                (1 - Math.Min(.32, ahead * .10)), 0, 1);
            if (!Entry.Enabled) Host.Opacity *= .65;
            Face.IsHitTestVisible = Entry.Enabled && distance >= -.22 && Host.Opacity > .25;
            var depth = -(int)(Math.Abs(distance) * 1000);
            Panel.SetZIndex(Host, depth);
            if (Floor is { } floor) { floor.Opacity = Host.Opacity; Panel.SetZIndex(floor, depth); }
            var focused = Math.Abs(distance) < .35;
            if (outlined == focused) return;
            outlined = focused;
            if (media is not null) media.SetOutline?.Invoke(focused);
            else Face.BorderBrush = focused ? SelectedEdge : Entry.Game is null ? Edge : Brushes.Transparent;
        }
    }
}
