using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace FakeSteam.Presentation;

internal sealed class CarouselRow : Canvas
{
    private sealed record Tile(Grid Root, CarouselVisual Visual, ScaleTransform Scale, TranslateTransform Offset, BitmapCache Cache);
    private readonly Dictionary<int, Tile> tiles = new();
    private Func<int, CarouselVisual>? create;
    private Func<int, string>? name;
    private Action<int>? clicked;
    private CarouselVisual? featured;
    private double featuredNeighborDepth;
    private int count;
    private int itemsVersion, windowStart, windowEnd;
    private readonly HashSet<int> preparingTiles = [];
    internal Func<int,Task>? PrepareEnteringTile { get; set; }

    private int selected;
    private int first;
    private bool focused;
    private bool square;
    private bool unfold;
    private bool folding;
    private bool ready;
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
        folding=false;itemsVersion++;Children.Clear();
        tiles.Clear();
        preparingTiles.Clear();
        previewIndex = null;
        create = factory;
        name = title;
        clicked = onClick;
        featured = firstFeatured;
        featuredNeighborDepth = firstCaseDepth;
        count = length;
        square = squareTiles;
        first = 0;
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

    private void ArrangeTiles(bool animate,int preparedIndex=-1)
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
        }
        var visible=Math.Max(1,(int)Math.Floor((ActualWidth-extra-width-16)/step)+1);
        var anchor=Math.Min(2,visible-1);
        // The selector stays in slot three while the row travels in either direction.
        // At the ends it can move freely through the remaining visible items.
        first=Math.Clamp(selected-anchor,0,Math.Max(0,count-visible));
        var start = Math.Max(0, first - 2);
        var end = Math.Min(count, first + visible + 2);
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
            if(tiles.ContainsKey(index)||Progressive||preparingTiles.Contains(index))continue;
            if(index!=preparedIndex&&(index!=0||featured is null)&&ready&&PrepareEnteringTile is { } prepare)
            {
                _=LoadEnteringTile(index,prepare);
                continue;
            }
            EnsureTile(index);
            newTiles.Add(index);
        }
        double? entryScrollOffset = null;
        if (animate && ready && !expanding && newTiles.Count>0)
        {
            // Give newly revealed covers the same scroll offset as the existing row.
            var anchorTile = tiles.Where(pair => !newTiles.Contains(pair.Key))
                .DefaultIfEmpty().MinBy(pair => Math.Abs(pair.Key - selected));
            if (anchorTile.Value is { } tile) entryScrollOffset = tile.Offset.X - TargetX(anchorTile.Key);
        }
        for(var index=start;index<end;index++){
            if(!tiles.TryGetValue(index,out var tile))continue;var isNew=newTiles.Contains(index);
            var current = tile!;current.Root.Visibility=Visibility.Visible;current.Root.Opacity=1;
            var chosen = index == selected;
            var active = focused && chosen;
            current.Visual.Element.CacheMode=active?null:current.Cache;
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
                if (isNew && entryScrollOffset is { } shift)
                    CarouselMotion.To(current.Offset, TranslateTransform.XProperty, x + shift, false);
                CarouselMotion.To(current.Offset, TranslateTransform.XProperty, x, slide || isNew && entryScrollOffset.HasValue);
                CarouselMotion.To(current.Offset, TranslateTransform.YProperty, square?(layoutHeight-570)*.23:0, slide);
            }

            // Limit pointer hit testing to the painted center so overlapping cells are still clickable.
            var hitWidth = width * .62;
            current.Root.Background = null;
            var hit = current.Root.Children.OfType<Border>().FirstOrDefault();
            if (hit is null)
            {
                hit = new Border { Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center };
                current.Root.Children.Add(hit);
                current.Visual.Element.IsHitTestVisible = false;
            }
            hit.Width = hitWidth;
            hit.Height = layoutHeight * .75;
            if(square){hit.VerticalAlignment=VerticalAlignment.Top;hit.Margin=new Thickness(0,(570-layoutHeight)*.23+layoutHeight*.125,0,0);}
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
            return x - first * step + (square ? (width - TileWidth(570)) / 2 : 0);
        }

        double ScaleFor(int index) => index != selected ? 1 : !focused ? 1.05 : FocusedScale;
    }

    private async Task LoadEnteringTile(int index,Func<int,Task> prepare)
    {
        var version=itemsVersion;
        preparingTiles.Add(index);
        try { await prepare(index); await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background); }
        catch (OperationCanceledException) { return; }
        finally { if(version==itemsVersion)preparingTiles.Remove(index); }
        if(version!=itemsVersion||DeferRendering||folding||!IsVisible)return;
        // The load can finish after a quick reversal. Discard it outside the moving window.
        if(index<windowStart||index>=windowEnd)return;
        ArrangeTiles(animate:true,preparedIndex:index);
    }


    private Tile EnsureTile(int index){
        if(tiles.TryGetValue(index,out var existing))return existing;
        var visual=index==0&&featured is not null?featured:create!(index);
        var scale=new ScaleTransform();var offset=new TranslateTransform();
        var root=new Grid{Background=Brushes.Transparent,Cursor=Cursors.Hand,RenderTransform=offset};
        visual.Element.RenderTransformOrigin=new Point(.5,square?.23:GameScaleOrigin);visual.Element.RenderTransform=scale;root.Children.Add(visual.Element);
        AutomationProperties.SetName(root,name!(index));root.MouseLeftButtonDown+=(_,e)=>{e.Handled=true;clicked?.Invoke(index);};
        var cache=new BitmapCache{RenderAtScale=1.5};visual.Element.CacheMode=cache;
        var tile=new Tile(root,visual,scale,offset,cache);tiles[index]=tile;Children.Add(root);return tile;
    }
    internal int[] VisibleIndices(int length,int index,double availableWidth,double height,bool fill=false){
        if(length==0)return [];
        var width=TileWidth(height);var step=TileStep(width);
        if(fill&&length>1)step+=SpacingBlend*Math.Max(0,(availableWidth-width-16)/(length-1)-step);
        var visible=Math.Max(1,(int)Math.Floor((availableWidth-width-16)/step)+1);
        var first=Math.Clamp(index-Math.Min(2,visible-1),0,Math.Max(0,length-visible));
        var start=Math.Max(0,first-2);var end=Math.Min(length,first+visible+2);
        return Enumerable.Range(start,end-start).OrderBy(i=>Math.Abs(i-index)).ToArray();
    }
    internal void CancelPrime(){itemsVersion++;preparingTiles.Clear();}
    internal async Task PrimeAsync(int index,double targetHeight,bool fill,Func<int,Task> prepare,CancellationToken token,bool reveal=false,double entryY=0){
        var version=itemsVersion;
        foreach(var i in VisibleIndices(count,index,ActualWidth>0?ActualWidth:Width,targetHeight,fill)){
            if(version!=itemsVersion)throw new OperationCanceledException();
            token.ThrowIfCancellationRequested();if(tiles.TryGetValue(i,out var existing)&&existing.Root.Opacity>=1)continue;
            await prepare(i);token.ThrowIfCancellationRequested();if(version!=itemsVersion)throw new OperationCanceledException();
            var tile=EnsureTile(i);tile.Root.Visibility=Visibility.Visible;tile.Root.Opacity=.001;
            tile.Root.Width=square?TileWidth(570):TileWidth(targetHeight);tile.Root.Height=square?570:targetHeight;
            var chosen=i==selected;var active=focused&&chosen;
            var magnification=(chosen?(active?(square?1.17:GameScale):1.05):1)*(square?targetHeight/570:1);
            tile.Scale.ScaleX=tile.Scale.ScaleY=magnification;
            tile.Visual.Pose(CoverAngle(i),active&&selectorVisible,false);
            // A hidden viewport never uploads its textures. Draw a nearly invisible
            // instance for a frame so WPF/GPU setup is also spread across frames.
            var frame=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            EventHandler rendered=(_,_)=>frame.TrySetResult();CompositionTarget.Rendering+=rendered;
            try{await Task.WhenAny(frame.Task,Task.Delay(50,token));token.ThrowIfCancellationRequested();}
            finally{CompositionTarget.Rendering-=rendered;}
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
            if(reveal&&version==itemsVersion){
                ArrangeTiles(true);var targetY=tile.Offset.Y;
                tile.Root.Opacity=0;tile.Root.BeginAnimation(OpacityProperty,CarouselMotion.AtTargetFrameRate(new DoubleAnimation(0,1,CarouselMotion.Duration){EasingFunction=CarouselMotion.Ease,FillBehavior=FillBehavior.HoldEnd}));
                if(entryY!=0)tile.Offset.BeginAnimation(TranslateTransform.YProperty,CarouselMotion.AtTargetFrameRate(new DoubleAnimation(targetY+entryY,targetY,CarouselMotion.Duration){EasingFunction=CarouselMotion.Ease,FillBehavior=FillBehavior.HoldEnd}));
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
