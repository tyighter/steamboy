using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace FakeSteam.Presentation;

internal sealed class CarouselRow : Canvas
{
    private sealed record Tile(Grid Root, CarouselVisual Visual, ScaleTransform Scale, TranslateTransform Offset,
        BitmapCache Cache, Border Hit, GameCase.CaseKey? Key);
    private readonly Dictionary<int, Tile> tiles = new();

    private Func<int, CarouselVisual>? create;
    private Func<int, string>? name;
    private Action<int>? clicked;
    internal event Action<int>? ManageRequested;
    private CarouselVisual? featured;
    private double featuredNeighborDepth;
    private int count;
    private int itemsVersion, windowStart, windowEnd;
    private readonly Dictionary<int, Task<PreparedCover?>> preparingTiles = [];
    private Task nextTileFrame = Task.CompletedTask;
    internal Func<int,Task<PreparedCover?>>? PrepareEnteringTile { get; set; }

    private int selected;
    private bool focused;
    private bool square;
    private bool unfold;
    private bool folding;
    private bool ready;
    private HomeAvatarFigure? standingAvatar;
    private readonly TranslateTransform avatarOffset = new();
    private bool avatarFitQueued;
    private double arrangedHeight;
    private int? previewIndex;
    private const double GameScale = 1.28, GameScaleOrigin = .738;

    internal bool FeaturedLaunching {get;set;}
    private bool angled = true;
    private bool selectorVisible = true;
    private double cartridgeTilt = GameCase.DefaultCartridgeTilt;

    internal void SetCartridgeTilt(double tilt)
    {
        if (cartridgeTilt == tilt) return;
        cartridgeTilt = tilt;
        ready = false;
    }

    private double spacing = 1;
    private double SpacingBlend => angled ? 1 : Math.Clamp(spacing / .6, 0, 1);

    internal void SetAppearance(bool angledCovers, bool showSelector, double coverSpacing = 1)
    {
        if (angled == angledCovers && selectorVisible == showSelector && spacing == coverSpacing) return;
        spacing = coverSpacing;
        angled = angledCovers;
        selectorVisible = showSelector;
        ready = false;
    }

    private double CoverAngle(int index) => angled ? Math.Sign(selected - index) * 28 : 0;
    internal Task StopFeaturedMotion()=>featured?.StopMotion?.Invoke()??Task.CompletedTask;
    public bool FillWidth {get;set;}
    private long presentationUntil, entryUntil;
    internal bool IsMovingVertically => folding || Environment.TickCount64 < Math.Max(presentationUntil, entryUntil);
    internal bool Progressive {get;set;}
    public double SpacingFactor { get; set; } = 1;
    private bool deferRendering;
    public bool DeferRendering {get=>deferRendering;set{if(deferRendering==value)return;deferRendering=value;if(!value)ready=false;}}

    public int InitialTileCount(double availableWidth) => VisibleCount(availableWidth, Height) + 2;

    private double TileWidth(double height) => height * (square ? .89 : .71);

    private double TileStep(double width)
    {
        var blend = SpacingBlend;
        if (blend >= 1) return SpacedTileStep(width, spacing);
        var touching = width * 2 * FlatCoverHalf;
        var normal = SpacedTileStep(width, .6);
        return touching + (normal - touching) * blend;
    }

    private double FlatCoverHalf => GameCase.LeftExtent(0, 0, false, square);

    private double SpacedTileStep(double width, double factor)
    {
        if (angled) return width * (square ? .73 : .65) * SpacingFactor * Math.Max(.6, factor);
        // A fast selection change can leave both adjacent covers partly magnified.
        var largestHalf = GameCase.LeftExtent(0, 0, outlined: true, square: square) * width * FocusedScale;
        return 2 * largestHalf + .2 * Math.Max(8, width * .035) * factor;
    }

    private double FocusedScale => square ? 1.17 : GameScale;

    private int VisibleCount(double availableWidth, double height)
    {
        var width = TileWidth(height);
        return Math.Max(1, (int)((availableWidth - width - 18) / TileStep(width)) + 1);
    }

    public CarouselRow()
    {
        ClipToBounds = false;
        SizeChanged += (_, e) => {if(!square||e.WidthChanged)ArrangeTiles(animate:Environment.TickCount64<presentationUntil);};
    }

    public void SetItems(int length, bool squareTiles, Func<int, CarouselVisual> factory, Func<int, string> title,
        Action<int> onClick, bool animateEntry = false, CarouselVisual? firstFeatured = null, double firstCaseDepth = 0)
    {
        folding=false;CancelPrime();Children.Clear();
        tiles.Clear();
        previewIndex = null;
        create = factory;
        name = title;
        clicked = onClick;
        featured = firstFeatured;
        featuredNeighborDepth = firstCaseDepth;
        count = length;
        square = squareTiles;
        ready = false;
        unfold = animateEntry;
    }

    public void Select(int index, bool active, bool animate)
    {
        var changed = selected != index || focused != active;
        selected = index;
        focused = active;
        if (changed || !ready) ArrangeTiles(animate);
    }

    internal void SetStandingAvatar(HomeAvatarFigure? avatar)
    {
        if (ReferenceEquals(standingAvatar, avatar)) return;
        if (standingAvatar is not null) Children.Remove(standingAvatar);
        standingAvatar = avatar;
        if (avatar is not null) avatar.RenderTransform = avatarOffset;
        ready = false;
    }

    internal FrameworkElement? ArtworkElement(int index) => tiles.TryGetValue(index,out var tile)?tile.Visual.Element:null;

    internal CarouselVisual? VisibleFeatured => tiles.TryGetValue(0, out var tile) &&
        ReferenceEquals(tile.Visual, featured) ? featured : null;

    internal void RestoreFeaturedPose() => ArrangeTiles(animate: false);

    internal void InvalidateCover(int index)
    {
        if ((index == 0 && featured is not null) || !tiles.Remove(index, out var tile)) return;
        Children.Remove(tile.Root);
        ready = false;
    }

    public Rect CoverBounds(int index, Visual target) => ItemBounds(index, target, outline: false);

    public Rect SelectionBounds(int index, Visual target) => ItemBounds(index, target, outline: true);

    public double? FeaturedPreviewHeight(int index) => index == 0 && featured is not null
        ? GameCase.SelectedPosterHeight(TileWidth(ActualHeight), GameScale) : null;

    private Rect ItemBounds(int index, Visual target, bool outline) => tiles.TryGetValue(index, out var tile)
        ? tile.Visual.CoverBounds?.Invoke(target, outline) ?? Rect.Empty : Rect.Empty;

    public double LowestSelectionBottom() => GameCase.LowestOutlineBottom(TileWidth(Height),Height,GameScale,GameScaleOrigin);

    public double HighestSelectionTop()
    {
        var height = ActualHeight;
        var width = TileWidth(height);
        var top = count > (featured is null ? 0 : 1)
            ? GameCase.HighestOutlineTop(width, height, GameScale, GameScaleOrigin) : double.PositiveInfinity;
        if (featured is not null)
        {
            var artHeight = Math.Min(height, width / CartridgeVisual.StageAspect);
            top = Math.Min(top, (height - artHeight) / 2 + ScaledTop(featured.FeaturedTop * artHeight, artHeight));
        }
        var offset = 0d;
        if (folding || Environment.TickCount64 < entryUntil)
            foreach (var tile in tiles.Values) offset = Math.Min(offset, tile.Offset.Y);
        return top + offset;

        static double ScaledTop(double y, double height)
        {
            var origin = height * GameScaleOrigin;
            return origin + (y - origin) * GameScale;
        }
    }

    public void SetPreviewOutline(int index, bool preview)
    {
        if (!preview && previewIndex != index) return;
        previewIndex = preview ? index : null;
        if (tiles.TryGetValue(index, out var tile))
            tile.Visual.SetOutline?.Invoke(selectorVisible && !preview && focused && index == selected);
    }

    private void ArrangeTiles(bool animate,int preparedIndex=-1,PreparedCover? prepared=null)
    {
        if (folding || DeferRendering || create is null || name is null || ActualWidth <= 0 || ActualHeight <= 0 || count == 0) return;
        var layoutHeight=square?Height:ActualHeight;
        var resizingFlatSquare = !angled && square && layoutHeight != arrangedHeight;
        var width = TileWidth(layoutHeight);
        var step = TileStep(width);
        var spacedBlend = SpacingBlend;
        if(FillWidth&&count>1)step += spacedBlend * Math.Max(0,(ActualWidth-width-16)/(count-1)-step);
        var neighborSpread = !angled || FillWidth ? 0 : spacedBlend *
            (focused ? Math.Max(step * .16, width * .59 - step) : step * .07);
        const double leadingInset = 8;
        var flatHalf = spacedBlend < 1 ? FlatCoverHalf : 0;
        var selectedEdge = flatHalf * ScaleFor(selected);
        var extra = 0.0;
        var featuredX = 0.0;
        var avatarGap = standingAvatar is null ? 0 : Math.Clamp(layoutHeight * .46, 170, 300);
        var avatarLeft = leadingInset + width * .85;
        if (featured is not null)
        {
            var caseLeft = ActualWidth;
            if (count > 1)
            {
                var firstCaseTilt = CoverAngle(1);
                var firstCaseOutlined = !angled || selectorVisible && focused && selected == 1;
                var leftExtent = GameCase.LeftExtent(featuredNeighborDepth, firstCaseTilt, firstCaseOutlined) *
                    (angled ? ScaleFor(1) : FocusedScale);
                caseLeft = leadingInset + step - Math.Sign(selected - 1) * neighborSpread + width * (.5 - leftExtent);
                var clearance = featured.FeaturedRadius * width * (angled ? ScaleFor(0) : FocusedScale) + spacing * (angled ? 1 : .2) * Math.Clamp(width * .035, 10, 20);
                extra = Math.Max(0, 2 * clearance - caseLeft);
            }
            featuredX = (caseLeft + extra) * .5 - width * featured.FeaturedCenter;
            avatarLeft = count > 1 ? caseLeft + extra :
                featuredX + width * (featured.FeaturedCenter + featured.FeaturedRadius * ScaleFor(0));
        }
        else if (count > 1)
        {
            avatarLeft = leadingInset + step + Math.Sign(1 - selected) * neighborSpread +
                width * (.5 - GameCase.LeftExtent(0, CoverAngle(1), outlined: false, square: square) * ScaleFor(1));
        }
        var (scroll, start, end) = TileWindow(count, selected, ActualWidth, width, step, extra + avatarGap);
        windowStart=start;windowEnd=end;
        foreach (var old in tiles.Keys.Where(index => index < start || index >= end).ToArray())
        {
            var tile = tiles[old];
            Children.Remove(tile.Root);
            if (old == 0 && featured is not null) tile.Root.Children.Remove(featured.Element);
            tiles.Remove(old);
        }

        var expanding = unfold && CarouselMotion.Enabled;
        var newTiles=new HashSet<int>();
        for(var index=start;index<end;index++){
            if (tiles.ContainsKey(index) || (index != preparedIndex && (Progressive || preparingTiles.ContainsKey(index)))) continue;
            if(index!=preparedIndex&&(index!=0||featured is null)&&PrepareEnteringTile is { } prepare)
            {
                _=LoadEnteringTile(index,prepare);
                continue;
            }
            EnsureTile(index,index==preparedIndex?prepared:null);
            newTiles.Add(index);
        }
        // Follow the nearest travelling neighbour. The selected tile has its own
        // extra movement as the gap around the enlarged cover opens and closes.
        var travelling = animate && ready && !expanding && newTiles.Count > 0
            ? tiles.Where(pair => !newTiles.Contains(pair.Key))
                .Select(pair => (Index: pair.Key, Shift: pair.Value.Offset.X - TargetX(pair.Key))).ToArray()
            : [];
        for(var index=start;index<end;index++){
            if(!tiles.TryGetValue(index,out var tile))continue;var isNew=newTiles.Contains(index);
            // A completed background load changes only its own slot. Selection,
            // geometry and presentation changes still arrange the entire row.
            if (preparedIndex >= 0 && ready && !isNew) continue;
            var current = tile!;current.Root.Visibility=Visibility.Visible;current.Root.Opacity=1;
            var chosen = index == selected;
            var active = focused && chosen;
            // New compact collection tiles never need a full-size 570 DIP texture.
            // Keep existing full-size caches for the shrink animation and grow a
            // compact cache before expanding the row again.
            if (square && (isNew || layoutHeight > arrangedHeight))
                current.Cache.RenderAtScale = 1.5 * Math.Min(1, layoutHeight / 570);
            var cache = active ? null : current.Cache;
            if (current.Visual.Element.CacheMode != cache) current.Visual.Element.CacheMode = cache;
            current.Root.Width = square?TileWidth(570):width;
            current.Root.Height = square?570:ActualHeight;
            var x = TargetX(index);
            var magnification = ScaleFor(index)*(square?layoutHeight/570:1);
            var slide = animate && ready && !isNew;
            SetZIndex(current.Root, chosen ? count + 1 : count - Math.Abs(index - selected));
            var idleMedia=index==0&&featured is not null;
            if (idleMedia)
                current.Visual.SetMediaYaw?.Invoke(FeaturedLaunching ? null : angled && active ? cartridgeTilt : 0, slide);
            current.Visual.Pose(idleMedia ? 0 : CoverAngle(index),
                idleMedia ? FeaturedLaunching : active && selectorVisible, slide);
            if(idleMedia)current.Visual.SetOutline?.Invoke(selectorVisible&&active&&!FeaturedLaunching);
            if (previewIndex == index) current.Visual.SetOutline?.Invoke(false);
            CarouselMotion.To(current.Scale, ScaleTransform.ScaleXProperty, magnification, slide && !resizingFlatSquare);
            CarouselMotion.To(current.Scale, ScaleTransform.ScaleYProperty, magnification, slide && !resizingFlatSquare);
            if (expanding)
                Unfold(current, x, index);
            else
            {
                var entering = isNew && travelling.Length > 0;
                if (entering)
                {
                    var shift = travelling.MinBy(other => Math.Abs(other.Index - index)).Shift;
                    CarouselMotion.To(current.Offset, TranslateTransform.XProperty, x + shift, false);
                }
                CarouselMotion.To(current.Offset, TranslateTransform.XProperty, x, slide || entering);
                CarouselMotion.To(current.Offset, TranslateTransform.YProperty, square?(layoutHeight-570)*.23:0, slide);
            }

            // Limit pointer hit testing to the painted center so overlapping cells are still clickable.
            var hitWidth = width * .62;
            var hit = current.Hit;
            hit.Width = hitWidth;
            hit.Height = layoutHeight * .75;
            if(square){hit.VerticalAlignment=VerticalAlignment.Top;hit.Margin=new Thickness(0,(570-layoutHeight)*.23+layoutHeight*.125,0,0);}
        }
        if (standingAvatar is { } avatar)
        {
            if (!Children.Contains(avatar)) Children.Add(avatar);
            SetZIndex(avatar, count + 2);
            var existingClearance = Math.Clamp(layoutHeight * .14, 32, 80);
            avatar.Width = avatarGap + existingClearance;
            FitStandingAvatar(avatar, layoutHeight);
            var x = avatarLeft - scroll - existingClearance;
            CarouselMotion.To(avatarOffset, TranslateTransform.XProperty, x, animate && ready);
            avatar.Visibility = !FeaturedLaunching && x + avatar.Width > 0 && x < ActualWidth
                ? Visibility.Visible : Visibility.Collapsed;
        }
        unfold = false;
        arrangedHeight = layoutHeight;
        ready = true;

        double TargetX(int index)
        {
            var x = index == 0 && featured is not null ? featuredX
                : leadingInset + index * step + Math.Sign(index - selected) * neighborSpread + extra;
            if (spacedBlend < 1 && (index != 0 || featured is null))
            {
                var distance = index - selected;
                var direction = Math.Sign(distance);
                var span = distance == 0 ? 0 : (2 * Math.Abs(distance) - 1) * flatHalf + selectedEdge;
                var touchingX = leadingInset + selected * step + direction * span * width + extra;
                x = touchingX + (x - touchingX) * spacedBlend;
            }
            return x + (index > 0 ? avatarGap : 0) - scroll + (square ? (width - TileWidth(570)) / 2 : 0);
        }

        double ScaleFor(int index) => index != selected ? 1 : !focused ? 1.05 : FocusedScale;
    }

    private void FitStandingAvatar(HomeAvatarFigure avatar, double rowHeight)
    {
        Rect CaseBounds() => tiles.TryGetValue(1, out var next) ?
            next.Visual.CoverBounds?.Invoke(next.Visual.Element, false) ?? Rect.Empty : Rect.Empty;

        var bounds = CaseBounds();
        if (!bounds.IsEmpty)
        {
            Fit(bounds);
            return;
        }
        avatar.Height = rowHeight * .60;
        SetTop(avatar, rowHeight * .14);
        if (avatarFitQueued) return;
        avatarFitQueued = true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() =>
        {
            avatarFitQueued = false;
            if (ReferenceEquals(avatar, standingAvatar) && CaseBounds() is { IsEmpty: false } measured)
                Fit(measured);
        }));

        void Fit(Rect measured)
        {
            avatar.Height = measured.Height / .98;
            SetTop(avatar, measured.Bottom - avatar.Height);
        }
    }

    // Rendering can fire several times within a display interval as new WPF
    // viewports invalidate layout. Pace uploads by elapsed time instead.
    private Task WaitForTileFrame()
    {
        var current = nextTileFrame;
        nextTileFrame = NextFrame(current);
        return current;

        static async Task NextFrame(Task previous)
        {
            await previous;
            await Task.Delay(1000 / CarouselMotion.TargetFramesPerSecond);
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
        }
    }

    internal void RefreshCovers(CarouselVisual? firstFeatured = null, double firstCaseDepth = 0)
    {
        CancelPrime();
        if (featured != firstFeatured && tiles.Remove(0, out var firstTile))
            Children.Remove(firstTile.Root);
        featured = firstFeatured;
        featuredNeighborDepth = firstCaseDepth;
        ready = false;
        if (PrepareEnteringTile is not { } prepare || DeferRendering) return;
        // Leave the last good image in place during a catalog or artwork refresh.
        foreach (var (index, tile) in tiles.OrderBy(pair => Math.Abs(pair.Key - selected)))
            if (index != 0 || featured is null) _ = LoadEnteringTile(index, prepare, tile);
    }

    private async Task LoadEnteringTile(int index,Func<int,Task<PreparedCover?>> prepare, Tile? replacing = null)
    {
        var version=itemsVersion;
        var job = preparingTiles[index] = prepare(index);
        PreparedCover? prepared;
        try
        {
            prepared = await job;
            if (version != itemsVersion || Progressive || index < windowStart || index >= windowEnd) return;
            if (replacing is not null && tiles.ContainsKey(index) && (prepared is null || replacing.Key == prepared.Key)) return;
            await WaitForTileFrame();
        }
        catch (OperationCanceledException) { return; }
        finally { if(version==itemsVersion)preparingTiles.Remove(index); }
        if(version!=itemsVersion||DeferRendering||Progressive||folding)return;
        // The load can finish after a quick reversal. Discard it outside the moving window.
        if(index<windowStart||index>=windowEnd)return;
        if (tiles.TryGetValue(index, out var current))
        {
            if (!ReferenceEquals(current, replacing)) return;
            Children.Remove(current.Root);
            tiles.Remove(index);
        }
        ArrangeTiles(animate:true,preparedIndex:index,prepared:prepared);
    }


    private Tile EnsureTile(int index,PreparedCover? prepared){
        if(tiles.TryGetValue(index,out var existing))return existing;
        var visual=index==0&&featured is not null?featured:prepared?.Create()??create!(index);
        var scale=new ScaleTransform();var offset=new TranslateTransform();
        var root=new Grid{Cursor=Cursors.Hand,RenderTransform=offset};
        visual.Element.RenderTransformOrigin=new Point(.5,square?.23:GameScaleOrigin);visual.Element.RenderTransform=scale;root.Children.Add(visual.Element);
        AutomationProperties.SetName(root,name!(index));root.MouseLeftButtonDown+=(_,e)=>{e.Handled=true;clicked?.Invoke(index);};
        if (!square) root.MouseRightButtonDown += (_, e) => { e.Handled = true; ManageRequested?.Invoke(index); };
        var hit = new Border { Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center };
        root.Children.Add(hit);
        visual.Element.IsHitTestVisible = false;
        var cache=new BitmapCache{RenderAtScale=1.5};
        var tile=new Tile(root,visual,scale,offset,cache,hit,prepared?.Key);
        tiles[index]=tile;Children.Add(root);return tile;
    }
    private static (double Scroll, int Start, int End) TileWindow(int length, int index,
        double viewport, double width, double step, double leadingSpace)
    {
        const int overscan = 2;
        // Keep the third-slot anchor where it fits. Stop scrolling at the actual
        // end of the track, even when the viewport ends partway through a slot.
        var room = viewport - width - 16;
        var anchor = Math.Clamp(Math.Floor((room - leadingSpace) / step), 0, 2);
        var target = index == 0 ? 0 : Math.Max((index - anchor) * step, leadingSpace + index * step - room);
        var scroll = Math.Max(0, Math.Min(target, leadingSpace + (length - 1) * step - room));

        // Invert the track position before adding overscan. The featured item and
        // avatar can shift the first regular cover by several tightly packed slots.
        var origin = 8 + leadingSpace - scroll;
        var start = (int)Math.Floor((-origin - width) / step) + 1 - overscan;
        var end = (int)Math.Ceiling((viewport - origin) / step) + overscan;
        return (scroll, Math.Max(0, Math.Min(index, start)), Math.Min(length, Math.Max(index + 1, end)));
    }

    internal int[] VisibleIndices(int length,int index,double availableWidth,double height,bool fill=false){
        if(length==0)return [];
        var width=TileWidth(height);var step=TileStep(width);
        if(fill&&length>1)step+=SpacingBlend*Math.Max(0,(availableWidth-width-16)/(length-1)-step);
        var (_, start, end) = TileWindow(length, index, availableWidth, width, step, 0);
        return Enumerable.Range(start,end-start).OrderBy(i=>Math.Abs(i-index)).ToArray();
    }
    internal bool HasTile(int index) => tiles.ContainsKey(index);
    internal async Task PrepareLaunchTile(int index, Task<PreparedCover?>? staged, CancellationToken token)
    {
        if (HasTile(index) || (preparingTiles.GetValueOrDefault(index) ?? staged) is not { } job) return;
        var version = itemsVersion;
        PreparedCover? cover;
        try { cover = await job.WaitAsync(TimeSpan.FromMilliseconds(350), token); }
        catch (TimeoutException) { return; }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return; }
        if (cover is not null && version == itemsVersion && index == selected && !HasTile(index))
            ArrangeTiles(false, index, cover);
    }
    internal void CancelPrime(){itemsVersion++;preparingTiles.Clear();nextTileFrame=Task.CompletedTask;}
    internal async Task PrimeAsync(int index, double targetHeight, bool fill,
        Func<int, Task<PreparedCover?>> prepare, CancellationToken token, double entryY = 0)
    {
        var version = itemsVersion;
        var visible = VisibleIndices(count, index, ActualWidth > 0 ? ActualWidth : Width, targetHeight, fill);
        token.ThrowIfCancellationRequested();
        var jobs = visible.Where(i => !tiles.ContainsKey(i))
            .Select(i => (Index: i, Job: preparingTiles.GetValueOrDefault(i) ?? prepare(i))).ToArray();
        foreach (var (i, job) in jobs)
        {
            token.ThrowIfCancellationRequested();
            if (version != itemsVersion) throw new OperationCanceledException();
            if (selected != index) return;
            if (tiles.ContainsKey(i)) continue;
            var prepared = await job.WaitAsync(token);
            await WaitForTileFrame();
            token.ThrowIfCancellationRequested();
            if (version != itemsVersion) throw new OperationCanceledException();
            if (selected != index) return;
            if (tiles.ContainsKey(i)) continue;
            ArrangeTiles(true, i, prepared);
            if (!tiles.TryGetValue(i, out var tile)) continue;

            // Fade from a drawing opacity so the first frame also uploads the texture.
            if (CarouselMotion.Enabled)
            {
                tile.Root.BeginAnimation(OpacityProperty, CarouselMotion.AtTargetFrameRate(
                    new DoubleAnimation(.001, 1, CarouselMotion.Duration) { EasingFunction = CarouselMotion.Ease, FillBehavior = FillBehavior.Stop }));
                if (entryY != 0)
                {
                    var y = tile.Offset.Y;
                    tile.Offset.BeginAnimation(TranslateTransform.YProperty, CarouselMotion.AtTargetFrameRate(
                        new DoubleAnimation(y + entryY, y, CarouselMotion.Duration) { EasingFunction = CarouselMotion.Ease, FillBehavior = FillBehavior.Stop }));
                }
            }
        }
    }

    // Fixed artwork dimensions keep 3D geometry out of animated layout passes.
    public void SetPresentation(double height,double top,bool animate,int? selection=null,bool active=false){
        animate|=Environment.TickCount64<presentationUntil;
        if(animate)presentationUntil=Environment.TickCount64+CarouselMotion.DurationMilliseconds;
        if(selection is {} index){selected=index;focused=active;}
        var priorTop=Margin.Top;var currentOffset=RenderTransform is TranslateTransform current?current.Y:0;
        Height=height;Margin=new Thickness(0,top,0,0);
        var offset=RenderTransform as TranslateTransform??new TranslateTransform();RenderTransform=offset;
        offset.BeginAnimation(TranslateTransform.YProperty,null);offset.Y=priorTop+currentOffset-top;
        ArrangeTiles(animate);
        // Keep the displayed offset as the base until the replacement clock starts.
        // Setting the base to zero here exposes the destination for one frame,
        // then jumps back to the old position when the new clock begins.
        if(animate&&CarouselMotion.Enabled)
            offset.BeginAnimation(TranslateTransform.YProperty,CarouselMotion.AtTargetFrameRate(new DoubleAnimation(offset.Y,0,CarouselMotion.Duration){EasingFunction=CarouselMotion.Ease,FillBehavior=FillBehavior.HoldEnd}));
        else offset.Y=0;
    }
    internal async Task FoldAsync(double exitY){
        if(!CarouselMotion.Enabled||tiles.Count==0)return;
        folding=true;var duration=TimeSpan.FromMilliseconds(420);
        foreach(var pair in tiles){
            var tile=pair.Value;tile.Visual.SetOutline?.Invoke(false);
            if (angled)
            {
                var fold = new DoubleAnimation(tile.Offset.X, 16, TimeSpan.FromMilliseconds(280))
                    { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }, FillBehavior = FillBehavior.HoldEnd };
                tile.Offset.BeginAnimation(TranslateTransform.XProperty, CarouselMotion.AtTargetFrameRate(fold));
            }
            tile.Offset.BeginAnimation(TranslateTransform.YProperty,CarouselMotion.AtTargetFrameRate(new DoubleAnimation(tile.Offset.Y,exitY,duration){BeginTime=TimeSpan.FromMilliseconds(80),EasingFunction=new CubicEase{EasingMode=EasingMode.EaseIn},FillBehavior=FillBehavior.HoldEnd}));
            tile.Root.BeginAnimation(OpacityProperty,CarouselMotion.AtTargetFrameRate(new DoubleAnimation(tile.Root.Opacity,0,TimeSpan.FromMilliseconds(160)){BeginTime=TimeSpan.FromMilliseconds(260),FillBehavior=FillBehavior.HoldEnd}));
        }
        await Task.Delay(500);
    }
    internal void EndFold(){folding=false;foreach(var tile in tiles.Values){tile.Root.BeginAnimation(OpacityProperty,null);tile.Offset.BeginAnimation(TranslateTransform.XProperty,null);tile.Offset.BeginAnimation(TranslateTransform.YProperty,null);}ready=false;}
    public void AnimateEntry(double startY=-90){
        foreach(var pair in tiles){var tile=pair.Value;Unfold(tile,tile.Offset.X,pair.Key,startY);}
    }

    private void Unfold(Tile tile, double x, int index,double startY=-90)
    {
        entryUntil = Environment.TickCount64 + CarouselMotion.DurationMilliseconds;
        var offset = tile.Offset;
        offset.X = x;
        offset.Y = 0;
        if (angled)
        {
            var delay = Math.Min(index, 11) * 7;
            var horizontal = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(CarouselMotion.DurationMilliseconds + delay),
                FillBehavior = FillBehavior.Stop };
            horizontal.KeyFrames.Add(new DiscreteDoubleKeyFrame(16, TimeSpan.Zero));
            horizontal.KeyFrames.Add(new DiscreteDoubleKeyFrame(16, TimeSpan.FromMilliseconds(110 + delay)));
            horizontal.KeyFrames.Add(new EasingDoubleKeyFrame(x, TimeSpan.FromMilliseconds(CarouselMotion.DurationMilliseconds + delay), CarouselMotion.Ease));
            offset.BeginAnimation(TranslateTransform.XProperty, CarouselMotion.AtTargetFrameRate(horizontal));
        }
        else offset.BeginAnimation(TranslateTransform.XProperty, null);
        offset.BeginAnimation(TranslateTransform.YProperty, CarouselMotion.AtTargetFrameRate(new DoubleAnimation(startY, 0, CarouselMotion.Duration) {
            EasingFunction = CarouselMotion.Ease, FillBehavior = FillBehavior.Stop
        }));
        tile.Root.BeginAnimation(OpacityProperty, CarouselMotion.AtTargetFrameRate(new DoubleAnimation(0, 1, CarouselMotion.Duration) {
            FillBehavior = FillBehavior.Stop
        }));
    }
}
