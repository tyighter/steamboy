using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using FakeSteam.Steam;
using Path=System.Windows.Shapes.Path;

namespace FakeSteam.Presentation;

// The menu owns only presentation; selection, launches and details remain in the launcher.
public sealed class XmbMenu : Grid
{
    internal bool ShowBoxes { get; set; }
    internal bool ShowFeaturedMedia { get; set; }
    internal bool AngledFeaturedMedia { get; set; }
    internal double CartridgeTilt { get; set; } = GameCase.DefaultCartridgeTilt;
    internal double VerticalSpacing { get; set; } = 1;
    private const double CategoryTop = 205;
    private const double SmallPosterHeight = 120, PosterGap = 35;
    private const double GameSlotLeft = 380, TitleLeft = 605, SelectedCartridgeScale = 2.25;
    private readonly Canvas stage=new(){Width=1920,Height=1080,ClipToBounds=true};
    private readonly Canvas columns=new(), games=new();
    private readonly TextBlock title = Text(42), subtitle = Text(23), gridTitle = Text(42);
    private readonly StackPanel selectionLabel = new() { Width = 1120, IsHitTestVisible = false };
    private readonly BladePosterGrid posterGrid = new() { Width = 1500, Height = 810, CenterGrid = true, ColumnPitch = 190 };
    private readonly Canvas folders = new();
    private string columnSignature = "", gridSignature = "";
    internal int GridColumns => posterGrid.Columns;
    private readonly Dictionary<int,FrameworkElement> gameViews=[];
    private int lastColumn=-1,lastIndex=-1;
    private string signature="";
    private ThemeAssets? lastTheme;
    public int ScrollDirection {get;set;}=1;
    public event Action<int>? ColumnChosen;
    public event Action<int>? GameChosen;
    internal event Action<int>? ManageRequested;
    public event Action<int>? VerticalStep;
    public event Action? SettingsChosen;

    internal FrameworkElement? ArtworkElement(int index) => posterGrid.IsVisible
        ? posterGrid.ArtworkElement(index) : gameViews.GetValueOrDefault(index);
    internal CarouselVisual? FeaturedMedia(int index) => (gameViews.GetValueOrDefault(index) as Border)?.Tag as CarouselVisual;

    public XmbMenu()
    {
        Background=new SolidColorBrush(Color.FromArgb(65,0,0,0));
        Children.Add(new Viewbox{Stretch=Stretch.Uniform,Child=stage});
        stage.Children.Add(columns);
        SetZIndex(columns, 1);
        stage.Children.Add(games);
        stage.Children.Add(folders);
        title.TextWrapping = TextWrapping.Wrap;
        title.FontWeight = FontWeights.Normal;
        subtitle.Opacity = .66;
        subtitle.Margin = new Thickness(2, 6, 0, 0);
        selectionLabel.Children.Add(title);
        selectionLabel.Children.Add(subtitle);
        At(selectionLabel, TitleLeft, 0);
        stage.Children.Add(selectionLabel);
        At(gridTitle, 210, 75);
        stage.Children.Add(gridTitle);
        At(posterGrid, 210, 155);
        stage.Children.Add(posterGrid);
        posterGrid.ManageRequested += index => ManageRequested?.Invoke(index);
        posterGrid.Chosen += index => GameChosen?.Invoke(index);
        MouseWheel += (_, e) => { VerticalStep?.Invoke(e.Delta < 0 ? 1 : -1); e.Handled = true; };
    }

    public void Update(ThemeAssets theme, IReadOnlyList<SteamCollection> consoles, IReadOnlyList<Game> items,
        int column, int selected, SteamCollection[]? collections, SteamCollection? grid, bool animate,
        Func<Game, GameMetadata?>? metadata = null, Func<Game, string>? displayTitle = null)
    {
        var titles = items.Select(displayTitle ?? (game => game.Name)).ToArray();
        var itemSignature = string.Join('|', items.Select((game, index) => $"{game.Key}:{game.Name}:{titles[index]}"));
        var gridOpen = grid is not null;
        gridTitle.Visibility = posterGrid.Visibility = gridOpen ? Visibility.Visible : Visibility.Collapsed;
        columns.Visibility = gridOpen ? Visibility.Collapsed : Visibility.Visible;
        folders.Visibility = !gridOpen && collections is not null ? Visibility.Visible : Visibility.Collapsed;
        games.Visibility = !gridOpen && collections is null ? Visibility.Visible : Visibility.Collapsed;
        selectionLabel.Visibility = !gridOpen && collections is null ? Visibility.Visible : Visibility.Collapsed;
        if (grid is not null)
        {
            gridTitle.Text = grid.Name;
            var gridKey = grid.Id + "/" + theme.CoverRevision + "/" + itemSignature;
            if (gridSignature != gridKey || !ReferenceEquals(theme, lastTheme))
            {
                gridSignature = gridKey;
                lastTheme = theme;
                posterGrid.TextInk = Brushes.White;
                posterGrid.Configure(gridKey, items.Select((game, index) => new BladeTile(titles[index], null) { Game = game }).ToArray(),
                    selected, 270, 224, true, (tile, _) =>
                    {
                        var poster = tile.Game is { } game ? theme.BoxImage(theme.CoverArt(game), 300) : null;
                        return new Border { Width = 150, Height = 224, Background = new SolidColorBrush(Color.FromRgb(22, 31, 44)),
                            Child = poster is null ? new TextBlock { Text = tile.Title, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10) }
                                : AnimatedArtwork.View(poster, Stretch.UniformToFill) };
                    }, false);
                FadeIn(posterGrid, animate);
            }
            else posterGrid.Select(selected, animate);
            return;
        }

        var previousColumn = lastColumn;
        var nextColumns = theme.CollectionRevision + "/" + string.Join('|', consoles.Select(c => c.Id + ":" + c.Name));
        var changedTheme = !ReferenceEquals(theme, lastTheme);
        if (columnSignature != nextColumns || changedTheme || columns.Children.Count == 0)
        {
            BuildColumns(theme, consoles, column, animate);
            columnSignature = nextColumns;
        }
        else if (column != lastColumn || !animate) MoveColumns(column, animate);

        var revision = collections is null ? theme.CoverRevision : theme.CollectionRevision;
        var nextSignature = ShowBoxes + "/" + ShowFeaturedMedia + "/" + AngledFeaturedMedia + "/" + CartridgeTilt + "/" + VerticalSpacing + "/" + revision + "/" +
            (collections is null ? itemSignature : string.Join('|', collections.Select(c => c.Id + ":" + c.Name)));
        var game = items.ElementAtOrDefault(selected);
        if (column == lastColumn && selected == lastIndex && signature == nextSignature && !changedTheme)
        {
            if (game is not null) subtitle.Text = metadata?.Invoke(game)?.Summary ?? "";
            return;
        }
        var changedColumn = column != lastColumn || signature != nextSignature || changedTheme;
        lastColumn = column;
        lastIndex = selected;
        signature = nextSignature;
        lastTheme = theme;

        if (collections is not null)
        {
            BuildFolders(theme, collections, selected, animate);
            if (changedColumn) FadeIn(folders, animate);
        }
        else
        {
            title.Text = titles.ElementAtOrDefault(selected) ?? (column == consoles.Count + 2 ? "Settings" : "No games");
            subtitle.Text = game is null ? "" : metadata?.Invoke(game)?.Summary ?? "";
            selectionLabel.Measure(new Size(1120, double.PositiveInfinity));
            var labelTop = GameY(0) + 120 - selectionLabel.DesiredSize.Height / 2;
            At(selectionLabel, TitleLeft, labelTop);
            BuildGames(theme, consoles, items, titles, selected, labelTop + title.DesiredSize.Height / 2, !changedColumn && animate);
            if (changedColumn)
            {
                FadeIn(games, animate);
                if (animate && previousColumn >= 0)
                {
                    var slide = new TranslateTransform();
                    games.RenderTransform = slide;
                    slide.BeginAnimation(TranslateTransform.XProperty,
                        CarouselMotion.AtTargetFrameRate(new DoubleAnimation(Math.Sign(column - previousColumn) * 84, 0, TimeSpan.FromMilliseconds(230))
                        { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } }));
                }
            }
            FadeIn(selectionLabel, animate);
        }
        ScrollDirection = 1;
    }

    private static void FadeIn(UIElement element, bool animate)
    {
        element.BeginAnimation(OpacityProperty, animate
            ? CarouselMotion.AtTargetFrameRate(new DoubleAnimation(.18, 1, TimeSpan.FromMilliseconds(220)) { FillBehavior = FillBehavior.Stop })
            : null);
    }

    private readonly Dictionary<int, FrameworkElement> folderViews = [];
    private IReadOnlyList<SteamCollection>? folderItems;
    private ThemeAssets? folderTheme;
    private int folderRevision;
    private void BuildFolders(ThemeAssets theme, IReadOnlyList<SteamCollection> items, int selected, bool animate)
    {
        if (!ReferenceEquals(theme, folderTheme) || folderRevision != theme.CollectionRevision || folderItems is null || !items.SequenceEqual(folderItems))
        {
            folderRevision = theme.CollectionRevision;
            folders.Children.Clear();
            folderViews.Clear();
            folderItems = items;
            folderTheme = theme;
        }
        foreach (var index in folderViews.Keys.Where(index => Math.Abs(index - selected) > 4).ToArray())
        {
            folders.Children.Remove(folderViews[index]);
            folderViews.Remove(index);
        }
        for (var index = Math.Max(0, selected - 4); index < Math.Min(items.Count, selected + 5); index++)
        {
            var offset = index - selected;
            var y = ItemY(offset, selectedTop: 472, selectedBottom: 556, inactiveHeight: 84,
                inactiveInset: 0, gap: 29);
            var active = offset == 0;
            if (!folderViews.TryGetValue(index, out var row))
            {
                var collection = items[index];
                var icon = new Image { Source = theme.BoxImage(theme.CollectionCover(collection), 144), Width = 90,
                    Height = 84, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 55, 0) };
                var label = Text(29);
                label.Text = collection.Name;
                label.VerticalAlignment = VerticalAlignment.Center;
                var panel = new StackPanel { Orientation = Orientation.Horizontal, Cursor = Cursors.Hand };
                panel.Children.Add(icon);
                panel.Children.Add(label);
                var itemIndex = index;
                panel.MouseLeftButtonDown += (_, e) => { GameChosen?.Invoke(itemIndex); e.Handled = true; };
                row = panel;
                folderViews.Add(index, row);
                At(row, 415, y + (animate ? ScrollDirection * 65 : 0));
                folders.Children.Add(row);
            }
            Animate(row, Canvas.TopProperty, y, animate);
            Animate(row, OpacityProperty, ItemOpacity(offset, .38), animate);
            if (row is StackPanel panelRow && panelRow.Children[1] is TextBlock text)
                text.FontSize = active ? 39 : 29;
        }
    }

    public static DropShadowEffect ColumnSelectionGlow { get; } = CreateColumnSelectionGlow();

    private static DropShadowEffect CreateColumnSelectionGlow()
    {
        var glow = new DropShadowEffect
        {
            Color = Color.FromRgb(160, 222, 255), BlurRadius = 18, ShadowDepth = 0, Opacity = .7
        };
        glow.Freeze();
        return glow;
    }

    internal const string RecentsWireframe = "M 12,5 A 15,15 0 1 1 3,18 M 3,7 L 3,18 14,18 M 18,10 L 18,20 25,24";
    internal const string CollectionsWireframe = "M 3,9 H 13 L 17,13 H 33 V 29 H 3 Z M 3,13 H 17";
    internal const string SettingsWireframe = "M 5,8 L 31,8 M 5,18 L 31,18 M 5,28 L 31,28 M 12,3 L 12,13 M 25,13 L 25,23 M 15,23 L 15,33";

    private void BuildColumns(ThemeAssets theme,IReadOnlyList<SteamCollection> collections,int selected,bool animate)
    {
        columns.Children.Clear();
        for(var i=0;i<collections.Count+3;i++){
            var column = i;
            var tile = new Canvas { Width = 142, Height = 160, Cursor = Cursors.Hand, Background = Brushes.Transparent };
            if (i > 0 && i <= collections.Count && theme.XmbConsoleImage(collections[i - 1]) is { } image)
            {
                var icon = new Image { Source = image, Width = 105, Height = 105, Stretch = Stretch.Uniform };
                At(icon, 18.5, 6);
                tile.Children.Add(icon);
            }
            else
            {
                var icon = new Path
                {
                    Width = 72, Height = 72,
                    Data = Geometry.Parse(i == 0 ? RecentsWireframe
                        : i <= collections.Count + 1 ? CollectionsWireframe : SettingsWireframe),
                    Stroke = Brushes.White, StrokeThickness = 3, Stretch = Stretch.Uniform,
                    StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round
                };
                At(icon, 35, 22.5);
                tile.Children.Add(icon);
            }
            var label=Text(17);label.Text=i==0 ? "Recents" : i==collections.Count+2 ? "Settings" : i==collections.Count+1 ? "Collections" : collections[i-1].Name;
            label.Width=226;label.FontSize=24;label.TextAlignment=TextAlignment.Center;label.TextWrapping=TextWrapping.Wrap;
            At(label,-42,125);tile.Children.Add(label);
            tile.Opacity=i==selected ? 1 : .45;
            At(tile,390+i*180,CategoryTop);columns.Children.Add(tile);
            tile.MouseLeftButtonDown+=(_,e)=>{if(column==lastColumn&&column==collections.Count+2)SettingsChosen?.Invoke();else ColumnChosen?.Invoke(column);e.Handled=true;};
        }
        MoveColumns(selected,animate);
    }
    private void MoveColumns(int selected,bool animate)
    {
        if(columns.RenderTransform is not TranslateTransform motion)columns.RenderTransform=motion=new TranslateTransform();
        Animate(motion,TranslateTransform.XProperty,-selected*180,animate);
        for (var index = 0; index < columns.Children.Count; index++)
        {
            var tile = (Canvas)columns.Children[index];
            var active = index == selected;
            var label = tile.Children[1];
            var wasActive = label.Visibility == Visibility.Visible;
            tile.Children[0].Effect = active ? ColumnSelectionGlow : null;
            if (active != wasActive || !animate)
            {
                Animate(tile, OpacityProperty, active ? 1 : .42, animate);
                label.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            }
        }
    }

    private void BuildGames(ThemeAssets theme, IReadOnlyList<SteamCollection> collections, IReadOnlyList<Game> items,
        IReadOnlyList<string> titles, int selected, double titleCenterY, bool animate)
    {
        var old=new Dictionary<int,FrameworkElement>(gameViews);
        if(!animate){games.Children.Clear();gameViews.Clear();old.Clear();}
        var visible=new Dictionary<int,int>();
        foreach(var offset in new[]{0,1,-1,2,-2,3,-3}){
            if(items.Count==0)break;
            var index=selected+offset;
            if (index < 0 || index >= items.Count) continue;
            visible.TryAdd(index,offset);
        }
        foreach(var pair in old.Where(pair=>!visible.ContainsKey(pair.Key))){games.Children.Remove(pair.Value);gameViews.Remove(pair.Key);}
        foreach(var (index,offset) in visible){
            if (!gameViews.TryGetValue(index, out var view))
            {
                var newFrame = new Border
                {
                    Width = 160, Height = 240, CornerRadius = new CornerRadius(3), Cursor = Cursors.Hand,
                    CacheMode = new BitmapCache { RenderAtScale = 1.5 },
                    RenderTransform = new ScaleTransform(.5, .5), RenderTransformOrigin = new Point(.5, .5)
                };
                newFrame.MouseRightButtonDown += (_, e) => { e.Handled = true; ManageRequested?.Invoke(index); };
                newFrame.MouseLeftButtonDown += (_, e) => { GameChosen?.Invoke(index); e.Handled = true; };
                view = gameViews[index] = newFrame;
                games.Children.Add(view);
                At(view, GameSlotLeft, GameY(offset) + (animate ? ScrollDirection * GamePitch : 0));
            }
            var frame = (Border)view;
            var useBox = ShowBoxes && offset == 0;
            if (ShowFeaturedMedia && index == 0)
            {
                if (frame.Tag is not CarouselVisual && CartridgeVisual.Create(items[index], theme, theme.ArtworkCollections) is { } featured)
                {
                    frame.Tag = featured;
                    frame.BorderThickness = new Thickness(0);
                    frame.Background = Brushes.Transparent;
                    featured.HideFloor?.Invoke();
                    // Give the Viewbox a fixed origin inside the slot so its layout offset
                    // cannot move the physical artwork after applying the fit transform.
                    var mediaHost = new Canvas();
                    featured.Element.Width = frame.Width;
                    featured.Element.Height = frame.Height;
                    mediaHost.Children.Add(featured.Element);
                    frame.Child = mediaHost;
                    var fitQueued = false;
                    var fitted = false;
                    featured.Element.Loaded += (_, _) => QueueFit();
                    featured.Element.IsVisibleChanged += (_, change) =>
                    {
                        if (change.NewValue is true) QueueFit();
                    };

                    void QueueFit()
                    {
                        if (fitQueued || fitted) return;
                        fitQueued = true;
                        featured.Element.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
                        {
                            fitQueued = false;
                            if (featured.Element.IsVisible && featured.Element.IsLoaded) FitMedia();
                        }));
                    }

                    void FitMedia()
                    {
                        var bounds = featured.CoverBounds?.Invoke(featured.Element, false) ?? Rect.Empty;
                        if (bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0) return;
                        var visible = featured.VisibleMediaBounds?.Invoke(frame) ?? featured.CoverBounds!.Invoke(frame, false);
                        var origin = featured.Element.TranslatePoint(new Point(), frame);
                        var center = new Point(visible.Left + visible.Width / 2, visible.Top + visible.Height / 2);
                        var size = Math.Min((frame.Width - 6) / bounds.Width, (frame.Height - 6) / bounds.Height);
                        featured.Element.RenderTransform = new TransformGroup
                        {
                            Children =
                            {
                                new ScaleTransform(size, size),
                                new TranslateTransform(frame.Width / 2 - origin.X - (center.X - origin.X) * size,
                                    frame.Height / 2 - origin.Y - (center.Y - origin.Y) * size)
                            }
                        };
                        if (!featured.IsDisc)
                        {
                            var right = GameSlotLeft + frame.Width / 2 + visible.Width * size * SelectedCartridgeScale / 2;
                            mediaHost.Tag = Math.Max(0, right - TitleLeft + 12);
                            if (index == lastIndex) Animate(frame, Canvas.LeftProperty, SelectedMediaLeft(frame), animate);
                        }
                        fitted = true;
                    }
                }
                if (frame.Tag is CarouselVisual media)
                {
                    media.SetMediaYaw?.Invoke(AngledFeaturedMedia && offset == 0 ? CartridgeTilt : 0, animate);
                    // Leave the viewport live while the previously selected media straightens.
                    frame.CacheMode = null;
                }
            }
            if (frame.Tag is not CarouselVisual && (frame.Tag is not bool displayedBox || displayedBox != useBox))
            {
                frame.Tag = useBox;
                var game = items[index];
                var name = titles[index];
                var poster = theme.BoxImage(theme.CoverArt(game), 540);
                frame.BorderBrush = Brushes.White;
                frame.Background = useBox ? Brushes.Transparent : new SolidColorBrush(Color.FromRgb(22,31,44));
                if (useBox)
                {
                    var art = theme.Get(game);
                    var (type, coverColoredSides) = theme.BoxStyle(game, collections.ElementAtOrDefault(lastColumn - 1));
                    var box = GameCase.CreateFromKey(new(name, poster, theme.SpineImage(art.Spine), theme.SpineDepth(art.Depth),
                        false, art.SpineRotation, art.SpineLogo, theme.HasSharpBoxCorners(game, type), theme.CasePlatform(game),
                        theme.BoxImage(theme.SteamArt(game, SteamArtworkSlot.Logo), 900), false,
                        theme.BoxImage(art.RightSide, 0), theme.BoxImage(art.TopSide, 0), art.CustomSpine, art.Alignment,
                        art.RightSideRotation, theme.HasDefaultCoverFrame(game, art.Cover), type, coverColoredSides, art.SideEdits));
                    box.Pose(GameCase.SelectedArtworkYaw, false, false);
                    box.HideFloor?.Invoke();
                    frame.Child = box.Element;
                    box.Element.Loaded += FitBoxToPoster;

                    void FitBoxToPoster(object sender, RoutedEventArgs e)
                    {
                        var bounds = box.CoverBounds?.Invoke(frame, false) ?? Rect.Empty;
                        if (bounds.IsEmpty || bounds.Height <= 0) return;
                        box.Element.Loaded -= FitBoxToPoster;
                        var scale = (frame.Height - 4) / bounds.Height;
                        var center = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
                        box.Element.RenderTransform = new TransformGroup
                        {
                            Children =
                            {
                                new ScaleTransform(scale, scale, center.X, center.Y),
                                new TranslateTransform(frame.Width / 2 - center.X, frame.Height / 2 - center.Y)
                            }
                        };
                    }
                }
                else
                {
                    frame.Child = poster is null
                        ? new TextBlock { Text = name, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12), FontSize = 18 }
                        : AnimatedArtwork.View(poster, Stretch.UniformToFill);
                }
            }
            frame.BorderThickness = new Thickness(frame.Tag is false && offset == 0 ? 2 : 0);
            // The list straddles the category strip, with a gap for its icon and label.
            var selectedMedia = offset == 0 ? frame.Tag as CarouselVisual : null;
            var y = selectedMedia is null ? GameY(offset) : titleCenterY - frame.Height / 2;
            // Recycled edge posters enter from their own edge rather than flying across the selected poster.
            if (animate && Math.Abs(Canvas.GetTop(view) - y) > 3 * GamePitch && Math.Abs(offset) > 1)
            {
                view.BeginAnimation(Canvas.TopProperty, null);
                Canvas.SetTop(view, y + ScrollDirection * GamePitch);
            }
            Panel.SetZIndex(view,offset==0?2:0);
            if (frame.Tag is CarouselVisual)
                Animate(view, Canvas.LeftProperty, selectedMedia is null ? GameSlotLeft : SelectedMediaLeft(frame), animate);
            Animate(view,Canvas.TopProperty,y,animate);
            var scale=(ScaleTransform)view.RenderTransform;
            var selectedScale = selectedMedia is { IsDisc: false } ? SelectedCartridgeScale : 1.5;
            Animate(scale,ScaleTransform.ScaleXProperty,offset==0 ? selectedScale : .5,animate);
            Animate(scale,ScaleTransform.ScaleYProperty,offset==0 ? selectedScale : .5,animate);
            Animate(view, OpacityProperty, ItemOpacity(offset, .42), animate);
        }
    }
    private static double SelectedMediaLeft(Border frame) =>
        frame.Child is Canvas { Tag: double inset } ? GameSlotLeft - inset : GameSlotLeft;
    private double GamePitch => SmallPosterHeight + PosterGap * VerticalSpacing;

    private double GameY(int offset) => ItemY(offset, selectedTop: 435, selectedBottom: 735,
        inactiveHeight: SmallPosterHeight, inactiveInset: 60, gap: PosterGap, trailingGap: 20);

    private double ItemY(int offset, double selectedTop, double selectedBottom,
        double inactiveHeight, double inactiveInset, double gap, double? trailingGap = null)
    {
        var pitch = inactiveHeight + gap * VerticalSpacing;
        return offset switch
        {
            < 0 => CategoryTop - 20 * VerticalSpacing - inactiveHeight + (offset + 1) * pitch - inactiveInset,
            > 0 => selectedBottom + (trailingGap ?? gap) * VerticalSpacing + (offset - 1) * pitch - inactiveInset,
            _ => selectedTop
        };
    }

    private static double ItemOpacity(int offset, double inactiveOpacity) => offset switch
    {
        0 => 1,
        < 0 => inactiveOpacity / Math.Abs(offset),
        _ => inactiveOpacity
    };
    private static TextBlock Text(double size)=>new(){FontSize=size,Foreground=Brushes.White,FontWeight=FontWeights.Light};
    private static void At(UIElement element,double x,double y){SetLeft(element,x);SetTop(element,y);}
    private static void SetLeft(UIElement element,double value)=>Canvas.SetLeft(element,value);
    private static void SetTop(UIElement element,double value)=>Canvas.SetTop(element,value);
    private static void Animate(Animatable target,DependencyProperty property,double value,bool animate){
        var current=(double)target.GetValue(property);target.BeginAnimation(property,null);target.SetValue(property,value);
        if(animate&&double.IsFinite(current))target.BeginAnimation(property,Slide(current,value));
    }
    private static void Animate(UIElement target,DependencyProperty property,double value,bool animate){
        var current=(double)target.GetValue(property);target.BeginAnimation(property,null);target.SetValue(property,value);
        if(animate&&double.IsFinite(current))target.BeginAnimation(property,Slide(current,value));
    }

    private static DoubleAnimation Slide(double from, double to) =>
        CarouselMotion.AtTargetFrameRate(new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(220))
        { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
}
