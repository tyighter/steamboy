using System.Globalization;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FakeSteam.Steam;
using FakeSteam.Windows;

namespace FakeSteam.Presentation;

internal sealed partial class AdventureWorld : FrameworkElement
{
    private enum Place { Town, Overworld, Interior }
    private Place place;
    private readonly IReadOnlyList<Game> recents;
    private IReadOnlyList<SteamCollection> collections;
    private ThemeAssets theme;
    private readonly Func<Game, GameMetadata?> metadata;
    private readonly Func<Game, Task<MediaItem[]>> media;
    private readonly Action<Game> launch;
    private IReadOnlyList<Game> games;
    private string town = "Recenthaven";
    private Game? inside;
    private Point position = new(10, 12), destination = new(10, 12), townReturn;
    private readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromSeconds(1d/60) };
    private long lastTick;
    private bool paused;
    internal bool Paused {get=>paused;set{if(paused==value)return;paused=value;if(value){clock.Stop();walking=false;}else if(IsVisible){lastTick=Stopwatch.GetTimestamp();clock.Start();}}}
    private double walkDistance;
    private Point cameraPosition;private Place? cameraPlace;private string? cameraTown;private double frameSeconds=.016;
    private Rect townViewport;
    private readonly List<Rect> townTreeBounds=[];
    private readonly List<Rect> townFlowerBounds=[];
    private bool walking;
    private int townStyle;
    public Func<Vector>? MovementInput { get; set; }
    public event Action? ChoiceChanged;
    public event Action? Stepped;
    private int lastFootstep;
    private int facing = 4, choice, page;
    private string? dialog;
    private bool conversation, book, loadingBook;
    private bool GamesmasterSpeaking=>dialog is not null&&inside is not null;
    private bool settingsVisible;
    public bool SettingsVisible {get=>settingsVisible;set{if(settingsVisible==value)return;settingsVisible=value;InvalidateVisual();}}
    private double synopsisOffset, synopsisMaximum;
    private MediaItem[] photos = [];
    private readonly Dictionary<string, ImageSource?> images = new();
    private readonly Typeface font = new("Consolas");
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string,Brush> Brushes = new();
    private static readonly Brush Ink = Brush("#E5E9F2"), Night = Brush("#162635");
    private const double Tile = 30;
    private int pixelDetail = 1;
    public int PixelDetail
    {
        get => pixelDetail;
        set
        {
            var next=Math.Clamp(value,0,1);
            if(pixelDetail==next) return;
            pixelDetail=next;
            InvalidateVisual();
        }
    }
    private int NativeHeight => Math.Max(1,(int)Math.Floor(ActualHeight*VisualTreeHelper.GetDpi(this).DpiScaleY/(pixelDetail==0?4:1)));
    private double WorldPixels => 675d/NativeHeight;
    private RenderTargetBitmap? scenePixels;
    private readonly List<(string Text,Rect Bounds,double Size)> worldLabels=[];
    private readonly List<(ImageSource Image, Rect Bounds,Point? Foot)> posterOverlays = new();
    private readonly List<(ImageSource Image, Rect Bounds)> mediaOverlays = new();
    private Vector sceneOrigin;
    private readonly List<(ImageSource Image,Rect Bounds,Point Foot)> characterOverlays=[];

    public AdventureWorld(IReadOnlyList<Game> recents, IReadOnlyList<SteamCollection> collections, ThemeAssets theme,
        Func<Game, GameMetadata?> metadata, Func<Game, Task<MediaItem[]>> media, Action<Game> launch)
    {
        this.recents = recents; this.collections = collections; this.theme = theme;
        this.metadata = metadata; this.media = media; this.launch = launch;
        games = recents;
        Focusable = true;
        RenderOptions.SetBitmapScalingMode(this,BitmapScalingMode.NearestNeighbor);
        SnapsToDevicePixels = true;
        TextOptions.SetTextRenderingMode(this,TextRenderingMode.Aliased);
        TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
        clock.Tick += (_, _) => {
            var now = Stopwatch.GetTimestamp();
            var dt = Math.Min(.15, Math.Max(0, (now - lastTick) / (double)Stopwatch.Frequency));
            lastTick = now;frameSeconds=dt;
            TickZeldaScreenCamera(dt);
            if(!(ZeldaTown&&place==Place.Town)&&cameraPlace==place&&cameraTown==town){var delta=position-cameraPosition;if(delta.Length>8)cameraPosition=position;else cameraPosition+=delta*(1-Math.Exp(-9*dt));}
            walking = false;
            if (MovementInput is { } input && dialog is null && !book)
            {
                var direction = input();
                if (direction.Length > .01)
                {
                    direction.Normalize();
                    facing = ((int)Math.Round(Math.Atan2(direction.Y,direction.X)*4/Math.PI)+10)%8;
                    var before = position;
                    // Keep wall-clock speed through brief stalls, with small collision-safe steps.
                    for(var remaining=dt;remaining>0;){var slice=Math.Min(remaining,1d/60);var priorPlace=place;MoveWorld(direction*(slice*4.8));remaining-=slice;if(place!=priorPlace)break;}
                    var distance = (position-before).Length;
                    walking = distance > .0001;
                    walkDistance += distance;
                    var stepIndex=(int)(walkDistance/1.2);if(stepIndex!=lastFootstep){lastFootstep=stepIndex;Stepped?.Invoke();}
                }
            }
            InvalidateVisual();
        };
        IsVisibleChanged += (_, _) => {
            if(IsVisible&&!paused) { lastTick=Stopwatch.GetTimestamp(); clock.Start(); }
            else clock.Stop();
        };
        Unloaded += (_, _) => clock.Stop();
    }

    private static Brush Brush(string hex) => Brushes.GetOrAdd(hex, color => {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze(); return brush;
    });

    public bool CanWalk => dialog is null && !book;
    public bool ChoiceMenu => conversation && dialog is not null;
    public Game? CurrentGame=>inside;
    public Func<Game,string>? GameActionLabel {get;set;}

    public void Navigate(PadAction action)
    {
        if(place==Place.Town&&dialog is null&&!book&&action==PadAction.Details){TravelRequested?.Invoke();return;}
        if (book)
        {
            if (action == PadAction.Exit) { book = false; InvalidateVisual(); }
            if (action is PadAction.Next or PadAction.Previous && photos.Length > 0)
                page = Math.Clamp(page + (action == PadAction.Next ? 1 : -1), 0, photos.Length - 1);
            return;
        }
        if (dialog is not null)
        {
            if (!conversation && action is PadAction.Up or PadAction.Down)
                synopsisOffset = Math.Clamp(synopsisOffset + (action == PadAction.Down ? 42 : -42),0,synopsisMaximum);
            if (conversation && action is PadAction.Up or PadAction.Down)
            {
                var previousChoice = choice;
                choice = Math.Clamp(choice + (action == PadAction.Down ? 1 : -1), 0, 2);
                if(choice != previousChoice) ChoiceChanged?.Invoke();
            }
            if (action == PadAction.Exit) { dialog = null; conversation = false; }
            if (action == PadAction.Play)
            {
                if (!conversation) dialog = null;
                else if (choice == 0 && inside is not null) { dialog = null; conversation = false; launch(inside); }
                else if (choice == 1) {
                    conversation = false;
                    synopsisOffset = 0;
                    dialog = metadata(inside!)?.Description ?? "The town records have no tale for this adventure yet.";
                }
                else { dialog = null; conversation = false; }
            }
            return;
        }
        if (action == PadAction.Exit)
        {
            if (place == Place.Interior) LeaveInterior();
            else if (place == Place.Town) EnterOverworld();
            else ResetHome();
            return;
        }
        if (action == PadAction.Play) { Interact(); return; }
        var step = action switch {
            PadAction.Previous => new Vector(-1,0), PadAction.Next => new Vector(1,0),
            PadAction.NorthEast => new Vector(1,-1), PadAction.SouthEast => new Vector(1,1),
            PadAction.SouthWest => new Vector(-1,1), PadAction.NorthWest => new Vector(-1,-1),
            PadAction.Up => new Vector(0,-1), PadAction.Down => new Vector(0,1), _ => new Vector()
        };
        if (step.Length == 0) return;
        facing = ((int)Math.Round(Math.Atan2(step.Y,step.X)*4/Math.PI)+10)%8;
        if (MovementInput is not null) return;
        MoveWorld(step);
    }

    private void MoveWorld(Vector step)
    {
        if(ZeldaScreenTransition)return;
        var next = position + step;
        if (place == Place.Interior)
        {
            if (next.Y >= 14 && next.X >= 9 && next.X <= 11) { LeaveInterior(); return; }
            if (Blocked(next)) return;
        }
        else if (place == Place.Town)
        {
            if (next.X < 0) { EnterOverworld(); return; }
            if(next.X>TownWidth){EnterOverworld(true);return;}
            if (next.Y < 1 || next.Y > TownExitY) return;
            for (var i = 0; i < games.Count; i++)
            {
                var door=TownDoor(i);
                if(Math.Abs(next.X-door.X)<.65&&next.Y>=door.Y-.3&&next.Y<door.Y+.6)
                {position=destination=door+new Vector(0,.9);EnterInterior(games[i]);return;}
            }
            if (Blocked(next)) return;
        }
        else
        {
            if (next.X < 1 || next.Y < 1 || next.X > MapWidth-2 || next.Y > MapHeight-2 || !MapWalkable(next)) return;
            for (var i = 0; i <= collections.Count; i++)
                if ((next - MapTown(i)).Length < .9) { EnterTown(i); return; }
        }
        if(TryZeldaPageMove(next))return;
        position = destination = next;
    }

    private int TownRows=>Math.Max(1,(games.Count+3)/4);
    private double TownWidth=>40;
    private double TownExitY=>TownRows*17;
    internal static readonly Point TownMapPosition=new(10,8.9);
    internal bool NearTownMap=>place==Place.Town&&(position-TownMapPosition).Length<2.4;
    internal bool NearWorldRoad=>place==Place.Town&&(position.X<4||position.X>TownWidth-4)&&Enumerable.Range(0,TownRows).Any(row=>Math.Abs(position.Y-(12+row*17))<3);
    internal IReadOnlyList<string> DestinationTowns=>new[]{"Recenthaven"}.Concat(collections.Select(c=>c.Name)).ToArray();
    internal int CurrentTownIndex=>townIndex;
    internal SteamCollection? CurrentCollection => place == Place.Overworld ? null : collections.ElementAtOrDefault(townIndex - 1);

    internal void UseCollections(IReadOnlyList<SteamCollection> updated)
    {
        var currentId = CurrentCollection?.Id;
        collections = updated;
        if (currentId is not null)
        {
            var index = collections.ToList().FindIndex(collection => collection.Id == currentId);
            if (index >= 0)
            {
                townIndex = index + 1;
                town = collections[index].Name;
                games = collections[index].Games;
            }
            else EnterTown(0);
        }
        InvalidateVisual();
    }
    internal void WarpTown(int index){if(index<0||index>collections.Count)return;inside=null;dialog=null;conversation=book=false;photos=[];EnterTown(index);position=destination=TownMapPosition+new Vector(0,1.6);cameraPlace=null;BeginAnimation(OpacityProperty,new System.Windows.Media.Animation.DoubleAnimation(0,1,TimeSpan.FromMilliseconds(280)));InvalidateVisual();}
    public event Action? TravelRequested;
    internal IReadOnlyList<Game> TownGames=>games;
    internal string TownName=>town;
    internal void VisitCollection(string id){var index=collections.ToList().FindIndex(c=>c.Id==id);if(index>=0)EnterTown(index+1);InvalidateVisual();}
    internal void TravelTo(Game game){var i=games.ToList().FindIndex(g=>g.Key==game.Key);if(i<0)return;place=Place.Town;inside=null;dialog=null;book=false;position=destination=TownDoor(i)+new Vector(0,.9);BeginAnimation(OpacityProperty,new System.Windows.Media.Animation.DoubleAnimation(0,1,TimeSpan.FromMilliseconds(280)));InvalidateVisual();}
    private static Point TownLot(int index){
        var offset=(index%4) switch{1=>.35,2=>1d,3=>.2,_=>0d};
        var setback=(index%5) switch{1=>.65,2=>.25,3=>1.1,4=>.4,_=>0d};
        return new Point(4+(index%4)*8.5+offset-(index%4==0?2:0),3+(index/4)*17-setback);
    }
    private static Vector TownSize(int index)=>new(1,1);
    private static Point TownDoor(int index){var lot=TownLot(index);return new Point(lot.X+2,lot.Y+6);}
    private bool Blocked(Point p)
    {
        if(place==Place.Interior)
            return p.X<2 || p.X>18 || p.Y<4 ||
                p.Y>13 && !(p.Y<14 && p.X>=9 && p.X<=11) ||
                Math.Abs(p.X-10)<.65 && Math.Abs(p.Y-6)<.65 || p.X>=14 && p.X<=17 && p.Y>=4 && p.Y<=6 ||
                p.X>=13.65 && p.X<=17 && p.Y>=8 && p.Y<=10.1 ||
                p.X>=3 && p.X<=5.5 && p.Y>=6 && p.Y<=9;
        if(place!=Place.Town) return false;
        if((p-TownMapPosition).Length<.75)return true;
        for(var i=0;i<games.Count;i++){
            var lot=TownLot(i);var size=BuildingVisualScale;var door=TownDoor(i);
            if(p.X>=door.X-2.5*size.X&&p.X<=door.X+3.4*size.X&&p.Y>=door.Y-6*size.Y&&p.Y<=door.Y&&!(Math.Abs(p.X-door.X)<.65&&p.Y>=door.Y-.3))return true;
        }
        return false;
    }
    public void ResetHome()
    {
        place = Place.Town;
        games = recents;
        town = "Recenthaven";
        townStyle = townIndex = 0;
        inside = null;
        dialog = null;
        conversation = book = false;
        position = destination = new(10,12);
        facing = 4;
        InvalidateVisual();
    }
    private void EnterOverworld(bool east=false) { ResetZeldaScreenCamera();place = Place.Overworld; position = destination = MapTown(townIndex) + new Vector(east?2:-2,0); }
    private void EnterTown(int index)
    {
        ResetZeldaScreenCamera();
        townIndex = index; townStyle = index % 5;
        place = Place.Town; games = index == 0 ? recents : collections[index-1].Games;
        town = index == 0 ? "Recenthaven" : collections[index-1].Name;
        position = destination = new(6,12);
    }
    private void EnterInterior(Game game)
    {
        inside = game; townReturn = destination; place = Place.Interior;
        position = destination = new(10,12); photos = []; page = 0;
    }
    private void LeaveInterior() { ResetZeldaScreenCamera();place = Place.Town; inside = null; position = destination = townReturn; }
    private void Interact()
    {
        if (place != Place.Interior)
        {
            if (place == Place.Town)
            {
                if(NearTownMap){TravelRequested?.Invoke();return;}
                var nearest = Enumerable.Range(0,games.Count).FirstOrDefault(i =>
                    (destination - (TownDoor(i)+new Vector(0,.9))).Length < 3, -1);
                if (nearest >= 0) EnterInterior(games[nearest]);
            }
            return;
        }
        if ((destination - new Point(10,6)).Length < 3)
        {
            conversation = true; choice = 0;
            dialog = $"Welcome, traveller. The story of {inside!.Name} awaits. Shall we begin, or would you hear its tale?";
        }
        else if ((destination - new Point(15,9)).Length < 3) _ = OpenBook();
    }
    private async Task OpenBook()
    {
        if (inside is not { } game || loadingBook) return;
        loadingBook = true; book = true;
        try { photos = (await media(game)).Where(item => !item.IsTrailer).ToArray(); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or OperationCanceledException) { photos = []; }
        finally { loadingBook = false; InvalidateVisual(); }
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth < 1 || ActualHeight < 1) return;
        dc.DrawRectangle(Night,null,new Rect(RenderSize));
        var dpi = VisualTreeHelper.GetDpi(this);
        var physicalWidth = ActualWidth*dpi.DpiScaleX;
        var physicalHeight = ActualHeight*dpi.DpiScaleY;
        var zoom = pixelDetail==0 ? 4 : 1;
        var pixelWidth = Math.Max(1,(int)Math.Floor(physicalWidth/zoom));
        if(scenePixels is null || scenePixels.PixelWidth!=pixelWidth || scenePixels.PixelHeight!=NativeHeight)
        {
            scenePixels = new RenderTargetBitmap(pixelWidth,NativeHeight,96,96,PixelFormats.Pbgra32);
        }
        var w = pixelWidth*WorldPixels;
        var h = NativeHeight*WorldPixels;
        perspectiveWidth=w;perspectiveHeight=h;standingArt.Clear();
        worldLabels.Clear();
        posterOverlays.Clear();characterOverlays.Clear();
        mediaOverlays.Clear();
        var world = PixelLayer();
        var sceneDrawing=new DrawingGroup();RenderOptions.SetBitmapScalingMode(sceneDrawing,BitmapScalingMode.NearestNeighbor);RenderOptions.SetEdgeMode(sceneDrawing,EdgeMode.Aliased);
        using(var layer = sceneDrawing.Open())
        {
            layer.PushTransform(new ScaleTransform(1/(PerspectiveActive?GroundPixelSize:WorldPixels),1/(PerspectiveActive?GroundPixelSize:WorldPixels)));
            if(PerspectiveActive)layer.PushTransform(new TranslateTransform(220+TerrainMargin,360+TerrainMargin));
            DrawWorld(layer,w,h);
            if(PerspectiveActive)layer.Pop();
            layer.Pop();
        }
        using(var layer=world.RenderOpen())layer.DrawDrawing(sceneDrawing);
        if(PerspectiveActive)RenderPerspectiveGround(world,pixelWidth,NativeHeight);
        else{scenePixels.Clear();scenePixels.Render(world);}
        var bounds = new Rect((ActualWidth-pixelWidth*zoom/dpi.DpiScaleX)/2,
            (ActualHeight-NativeHeight*zoom/dpi.DpiScaleY)/2,
            pixelWidth*zoom/dpi.DpiScaleX,NativeHeight*zoom/dpi.DpiScaleY);
        dc.PushClip(new RectangleGeometry(bounds));
        if(PerspectiveActive)DrawPerspectiveGround(dc,bounds,zoom/WorldPixels/dpi.DpiScaleX,zoom/WorldPixels/dpi.DpiScaleY);
        else AdventurePixelArt.DrawNearest(dc,scenePixels,bounds);
        DrawHDDepth(dc,bounds);
        DrawHDAtmosphere(dc,bounds);
        DrawStandingLayers(dc,bounds,zoom/WorldPixels/dpi.DpiScaleX,zoom/WorldPixels/dpi.DpiScaleY);
        dc.PushTransform(new TranslateTransform(bounds.X,bounds.Y));
        dc.PushTransform(new ScaleTransform(zoom/WorldPixels/dpi.DpiScaleX,zoom/WorldPixels/dpi.DpiScaleY));
        foreach(var label in worldLabels){var box=label.Bounds;if(PerspectiveActive){var anchor=ProjectGround(new Point(box.X+box.Width/2,box.Bottom));box=new Rect(anchor.X-box.Width/2,anchor.Y-box.Height,box.Width,box.Height);}Panel(dc,box);Text(dc,label.Text,box.X+6,box.Y+5,label.Size,box.Width-12);}
        DrawInterface(dc,w,h);
        dc.Pop();dc.Pop();
        foreach(var media in mediaOverlays)
        {
            var r=media.Bounds;
            DrawSharp(dc,media.Image,new Rect(bounds.X+r.X/WorldPixels*zoom/dpi.DpiScaleX,
                bounds.Y+r.Y/WorldPixels*zoom/dpi.DpiScaleY,
                r.Width/WorldPixels*zoom/dpi.DpiScaleX,r.Height/WorldPixels*zoom/dpi.DpiScaleY));
        }
        dc.Pop();
    }

    private static void DrawSharp(DrawingContext dc,ImageSource image,Rect bounds)
    {
        var drawing=new DrawingGroup();
        RenderOptions.SetBitmapScalingMode(drawing,BitmapScalingMode.HighQuality);
        using(var content=drawing.Open()) content.DrawImage(image,bounds);
        dc.DrawDrawing(drawing);
    }

    private static DrawingVisual PixelLayer()
    {
        var visual=new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual,BitmapScalingMode.NearestNeighbor);
        RenderOptions.SetEdgeMode(visual,EdgeMode.Aliased);
        TextOptions.SetTextRenderingMode(visual,TextRenderingMode.Aliased);
        TextOptions.SetTextFormattingMode(visual,TextFormattingMode.Display);
        return visual;
    }

    internal static Point ClampTownCamera(Point desired,double width,double height,double townWidth,double townHeight)=>new(Math.Clamp(desired.X,width/Tile/2,Math.Max(width/Tile/2,townWidth-width/Tile/2)),Math.Clamp(desired.Y,height/Tile/2,Math.Max(height/Tile/2,townHeight-height/Tile/2)));
    private void DrawWorld(DrawingContext dc,double w,double h)
    {
        var renderedPosition = new Point(Math.Round(position.X*Tile/WorldPixels)*WorldPixels,
            Math.Round(position.Y*Tile/WorldPixels)*WorldPixels);
        if(cameraPlace!=place||cameraTown!=town){cameraPlace=place;cameraTown=town;cameraPosition=position;ResetZeldaScreenCamera();}
        var camera = place == Place.Interior ? new Point(10,8) : new Point(Math.Round(cameraPosition.X*Tile/WorldPixels)*WorldPixels/Tile,Math.Round(cameraPosition.Y*Tile/WorldPixels)*WorldPixels/Tile);
        if(place==Place.Town)camera=ZeldaTown?ZeldaPageCamera(w,h):ClampTownCamera(camera,w,h,TownWidth,TownExitY);
        if(place==Place.Overworld)
            camera=new Point(Math.Clamp(camera.X,w/Tile/2,Math.Max(w/Tile/2,MapWidth-w/Tile/2)),
                Math.Clamp(camera.Y,h/Tile/2,Math.Max(h/Tile/2,MapHeight-h/Tile/2)));
        var ox = w / 2 - camera.X * Tile; var oy = h / 2 - camera.Y * Tile;
        dc.PushClip(new RectangleGeometry(PerspectiveActive?new Rect(-220-TerrainMargin,-360-TerrainMargin,w+440+TerrainMargin*2,h+510+TerrainMargin*2):new Rect(0,0,w,h)));
        sceneOrigin=new Vector(Math.Floor(ox/WorldPixels+1e-7)*WorldPixels,Math.Floor(oy/WorldPixels+1e-7)*WorldPixels);
        dc.PushTransform(new TranslateTransform(sceneOrigin.X,sceneOrigin.Y));
        if (place == Place.Interior) DrawInterior(dc);
        else DrawLandscape(dc,camera,PerspectiveActive?w+440+TerrainMargin*2:w,PerspectiveActive?h+510+TerrainMargin*2:h);
        Character(dc, renderedPosition.X, renderedPosition.Y, false, walking);
        dc.Pop(); dc.Pop();
    }

    private void DrawInterface(DrawingContext dc,double w,double h)
    {
        DrawTextPanel(dc, place == Place.Overworld ? "The Atlas of Adventures" : place == Place.Interior ? inside?.Name ?? "" : town,
            14, 12, 20, Math.Min(w-28, 580));
        var prompt = place == Place.Interior ? "D-pad · Walk    A · Talk / Read    B · Leave    View · Settings" :
            place == Place.Town ? (NearTownMap?"D-pad · Walk    A · Town map / Warp    View · Settings":NearWorldRoad?"D-pad · Walk    Walk left / right · World road    View · Settings":"D-pad · Walk    A · Enter    View · Settings") :
            "D-pad · Walk into a town    B · Recenthaven    View · Settings";
        if (!settingsVisible)
            DrawTextPanel(dc, CurrentCollection is null ? prompt : prompt + "    X · Edit collection", 14, h-14, 13, w-28, bottom: true);
        if (dialog is { } message) DrawDialog(dc, message, w, h);
        if (book)
        {
            Panel(dc,new Rect(30,75,w-60,h-135));
            Text(dc,"The Traveller’s Photo Book",48,88,22,w-100);
            var item = photos.ElementAtOrDefault(page);
            var image = item is null ? null : Image(item.Source);
            if (image is not null) mediaOverlays.Add((image,Fit(image,new Rect(50,130,w-100,h-245))));
            else Text(dc,loadingBook ? "Opening the pages…" : "No photographs have reached this town yet.",50,155,17,w-100);
            Text(dc,$"Left / Right · Turn page     B · Close     { (photos.Length==0 ? 0 : page+1) } / {photos.Length}",50,h-95,14,w-100);
        }
    }

    private void DrawDialog(DrawingContext dc, string message, double width, double height)
    {
        const double margin = 25, padding = 15;
        var speaking = GamesmasterSpeaking;
        var textLeft = speaking ? 150 : margin + padding;
        var textWidth = width - textLeft - margin - padding;
        if (textWidth <= 36) return;

        var heading = FormatText(speaking ? "The Gamesmaster" : "The Chronicle", 18, textWidth);
        var body = new FormattedText(message, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, font, 21, Ink, 1)
            { MaxTextWidth = textWidth, Trimming = TextTrimming.None };
        var options = conversation ? new[] { inside is not null ? GameActionLabel?.Invoke(inside) ?? "Begin the adventure" : "Begin the adventure",
            "Tell me more", "Not just yet" }.Select(label => FormatText(label, 15, textWidth - 30)).ToArray() : [];
        var hint = conversation ? null : FormatText("Up / Down · Read on     A / B · Close", 13, textWidth);
        var controlsHeight = hint?.Height ?? options.Sum(option => option.Height + 3);
        var bodyHeight = Math.Min(body.Height, Math.Max(35, height * .44 - heading.Height - controlsHeight - 48));
        var panelHeight = heading.Height + bodyHeight + controlsHeight + 2 * padding + 17;
        var textExtent = Math.Max(heading.Width, Math.Max(body.Width, hint?.Width ?? options.Max(option => option.Width + 30)));
        var top = height - 65 - panelHeight;
        Panel(dc, new Rect(margin, top, Math.Min(width - 2 * margin, textLeft - margin + textExtent + padding), panelHeight));
        if (speaking)
        {
            var portrait = AdventureSprites.PortraitFor(GamesmasterStyle);
            AdventurePixelArt.Draw(dc, portrait, Fit(portrait, new Rect(margin + 9, top + 9, 108, panelHeight - 18)));
        }
        DrawText(dc, heading, textLeft, top + padding);
        var bodyTop = top + padding + heading.Height + 6;
        synopsisMaximum = Math.Max(0, body.Height - bodyHeight);
        dc.PushClip(new RectangleGeometry(new Rect(textLeft, bodyTop, textWidth, bodyHeight + 2)));
        DrawText(dc, body, textLeft, bodyTop - (conversation ? 0 : Math.Min(synopsisOffset, synopsisMaximum)));
        dc.Pop();
        var y = bodyTop + bodyHeight + 10;
        if (hint is not null) DrawText(dc, hint, textLeft, y);
        for (var index = 0; index < options.Length; index++)
        {
            if (choice == index) HandCursor(dc, textLeft, y);
            DrawText(dc, options[index], textLeft + 30, y);
            y += options[index].Height + 3;
        }
    }

    internal bool PokemonTown=>townIndex>0&&townIndex<=collections.Count&&ThemeAssets.CollectionFileKey(collections[townIndex-1].Name)=="POKEMON";
    internal bool ZeldaTown=>townIndex>0&&townIndex<=collections.Count&&ThemeAssets.CollectionFileKey(collections[townIndex-1].Name)is "ZELDA" or "THELEGENDOFZELDA";
    internal bool TownHasFountain=>false;
    internal bool TownUsesCobblestone=>!PokemonTown&&!ZeldaTown&&games.Count>=10;
    internal static int TownDevelopment(int count)=>count<=5?0:count<=9?1:count<=19?2:3;
    private Vector BuildingVisualScale=>PokemonTown||ZeldaTown?new(1,1):AdventureTiles.DevelopmentScale(TownDevelopment(games.Count));
    private Brush? townCobbles;
    private Brush TownSurface(bool road){
        if(road&&TownUsesCobblestone){
            if(townCobbles is not null)return townCobbles;
            var source=AdventureImported.Part(theme.AdventureImportDirectory,"chrono-tiles-00",0,256)??AdventureTiles.Part("interior",15,5);
            var brush=new ImageBrush(AdventurePixelArt.Normalize(AdventurePixelArt.StandardPalette(source),8,8)){TileMode=TileMode.Tile,ViewportUnits=BrushMappingMode.Absolute,Viewport=new Rect(0,0,20,20),Stretch=Stretch.Fill};brush.Freeze();return townCobbles=brush;
        }
        if(ZeldaTown&&AdventureImported.Surface(theme.AdventureImportDirectory,"zelda-kakariko-24",320,road?320:144)is {} zelda)return zelda;
        if(!PokemonTown&&!road)return AdventureImported.QuietGrass;
        var imported=PokemonTown?AdventureImported.Surface(theme.AdventureImportDirectory,"emerald-town",16,road?288:0):AdventureImported.Surface(theme.AdventureImportDirectory,"chrono-tiles-27",road?144:16,0);
        return imported??AdventureTiles.Surface("exterior",1,road?14:9);
    }
    internal IEnumerable<Rect> TownRoadBounds(){
        for(var row=0;row<TownRows;row++)yield return new Rect(0,10+row*17,TownWidth,4);
        yield return new Rect(8.6,10,3,Math.Max(1,TownExitY-9));
        for(var i=0;i<games.Count;i++){var door=TownDoor(i);yield return new Rect(door.X-.55,door.Y,1.1,10.6+i/4*17-door.Y);}
    }
    internal bool DecorationClearsRoad(Rect pixels){var world=new Rect(pixels.X/Tile,pixels.Y/Tile,pixels.Width/Tile,pixels.Height/Tile);world.Inflate(.15,.15);return !TownRoadBounds().Any(r=>r.IntersectsWith(world));}

    private void DrawLandscape(DrawingContext dc, Point camera, double w, double h)
    {
        if (place == Place.Overworld) { DrawAtlas(dc,camera,w,h); return; }
        townViewport=new Rect(camera.X*Tile-w/2-120,camera.Y*Tile-h/2-120,w+240,h+240);townTreeBounds.Clear();townFlowerBounds.Clear();
        var left = (int)Math.Floor(camera.X-w/Tile/2)-2; var top = (int)Math.Floor(camera.Y-h/Tile/2)-2;
        dc.DrawRectangle(TownSurface(false),null,new Rect(-4000,-4000,TownWidth*Tile+8000,TownExitY*Tile+8000));
        DrawTownRoads(dc);
        for(var y=top;y<top+h/Tile+5;y++)for(var x=left;x<left+w/Tile+5;x++)if(PokemonTown&&unchecked((uint)(x*73856093^y*19349663))%17==0&&DecorationClearsRoad(new Rect(x*Tile,y*Tile,Tile,Tile))){
            townFlowerBounds.Add(new Rect(x*Tile,y*Tile,Tile,Tile));
            var flowers=PokemonTown?AdventureImported.Part(theme.AdventureImportDirectory,"emerald-town",64,0):AdventureImported.Part(theme.AdventureImportDirectory,"chrono-tiles-27",32,320);
            if(flowers is not null)AdventurePixelArt.Draw(dc,flowers,new Rect(x*Tile,y*Tile,Tile,Tile));else AdventureTiles.Draw(dc,"exterior",18,9,x*Tile,y*Tile);
        }
        if(place==Place.Town)
        {
            for(var i=0;i<games.Count;i++){
                var lot=TownLot(i);if(Math.Abs(lot.X+2-camera.X)>w/Tile/2+9||Math.Abs(lot.Y+3-camera.Y)>h/Tile/2+9)continue;
                Building(dc,lot.X*Tile,lot.Y*Tile,games[i],i);
                if(!PokemonTown&&!ZeldaTown&&i%3==1)StandingOrFlat(dc,AdventureTiles.Part("interior",18,9),new Rect((lot.X-.8)*Tile,(lot.Y+6)*Tile,23,23),new Point((lot.X-.8)*Tile+11.5,(lot.Y+6)*Tile+23));
                if(!PokemonTown&&!ZeldaTown&&i%4==2)StandingOrFlat(dc,AdventureTiles.Part("interior",26,6),new Rect((lot.X+4.5)*Tile,(lot.Y+6.15)*Tile,23,23),new Point((lot.X+4.5)*Tile+11.5,(lot.Y+6.15)*Tile+23));
            }
            DrawMapPedestal(dc);
            if(NearTownMap)Sign(dc,(TownMapPosition.X-1.8)*Tile,(TownMapPosition.Y-2.3)*Tile,"Town map");
            for(var road=0;road<TownRows;road++){if(Math.Abs(12+road*17-camera.Y)>h/Tile/2+3)continue;DrawWestRoadMarker(dc,road);if(NearWorldRoad&&Math.Abs(position.Y-(12+road*17))<3)Sign(dc,(position.X>TownWidth/2?TownWidth-5:.35)*Tile,(9.1+road*17)*Tile,"World road");}
            if(games.Count==0)Sign(dc,7*Tile,8*Tile,"This town awaits its first story.");
            for(var row=0;row<TownRows;row++){
                for(var col=0;col<5;col++){
                    var tx=2+col*8.4;var ty=row*17;
                    Tree(dc,tx*Tile,(.8+ty+col%2*.25)*Tile);
                    var lowerX=tx+.7;if(lowerX>6.6&&lowerX<13.7)lowerX=14.1;
                    Tree(dc,lowerX*Tile,(16.3+ty+col%3*.15)*Tile);
                    if(col%2==0)AdventureTiles.Draw(dc,"exterior",18,9,(tx+2)*Tile,(14.5+ty)*Tile,30,2,1);
                }
            }

        }
    }
    internal static string PokemonBuildingKind(int index)=>index==0?"center":index==1?"mart":"house";
    internal static Rect TownBuildingBounds(int index){
        var lot=TownLot(index);var scale=TownSize(index);
        return new Rect(lot.X+(60-88*scale.X)/Tile,lot.Y+(180-198*scale.Y)/Tile,216*scale.X/Tile,214*scale.Y/Tile);
    }
    internal bool BuildingClearsMainRoad(int index){
        var bounds=TownBuildingBounds(index);
        if(bounds.IntersectsWith(new Rect(8.6,10,3,Math.Max(1,TownExitY-9))))return false;
        return !Enumerable.Range(0,TownRows).Any(row=>bounds.IntersectsWith(new Rect(0,10+row*17,TownWidth,4)));
    }
    private void Building(DrawingContext dc,double x,double y,Game game,int index)
    {
        var foot=new Point(x+60,y+180);
        if(HDActive)DrawHDGroundShadow(dc,new Rect(x-8,y+170,155,17),38);
        StandingOrFlat(dc,HouseCard(index),new Rect(x-40,y-40,240,240),foot);
        var shape=BuildingVisualScale;var bounds=new Rect(x+60-18*shape.X,y+180-101*shape.Y,36*shape.X,54*shape.Y);
        var door=TownDoor(index);DrawDoorLight(dc,door.X*Tile,door.Y*Tile);
        if(Cover(game)is {} poster)Poster(poster,bounds,foot);
    }

    internal static int InteriorVariant(string key){uint hash=2166136261;foreach(var c in key)hash=(hash^c)*16777619;return (int)(hash%4);}
    internal int GamesmasterStyle=>PokemonTown?1:ZeldaTown?2:0;
    private void Character(DrawingContext dc,double x,double y,bool npc,bool walking)
    {
        if(!npc)
        {
            if(!PerspectiveActive)ContactShadow(dc,new Rect(x-14,y+1,28,10));
            var frame=(int)(walkDistance*1.4)%4;
            var sprite=walking ? AdventureSprites.HeroFrame(facing,frame) : AdventureSprites.HeroIdle(facing);
            var bounds=new Rect(x-30,y-50,60,60);
            characterOverlays.Add((sprite,new Rect(bounds.Location+sceneOrigin,bounds.Size),new Point(x+sceneOrigin.X,y+5+sceneOrigin.Y)));
            return;
        }
        if(!PerspectiveActive)ContactShadow(dc,new Rect(x-14,y+1,28,10));
        characterOverlays.Add((AdventureSprites.GamesmasterFor(GamesmasterStyle),new Rect(x-30+sceneOrigin.X,y-50+sceneOrigin.Y,60,60),new Point(x+sceneOrigin.X,y+5+sceneOrigin.Y)));
    }
    private void Tree(DrawingContext dc,double x,double y){
        var imported=ZeldaTown?AdventureImported.Part(theme.AdventureImportDirectory,"zelda-tree",0,0,64,80):PokemonTown?AdventureImported.Part(theme.AdventureImportDirectory,"emerald-tree",0,0,32,32):AdventureImported.Part(theme.AdventureImportDirectory,"chrono-tree",0,0,96,112);
        var source=imported??AdventureTiles.Part("exterior",22,8,2,2);
        if(!PokemonTown&&!ZeldaTown)source=AdventurePixelArt.StandardPalette(source);
        var height=Math.Round(Math.Min(90,80d*source.PixelHeight/source.PixelWidth)/AdventurePixelArt.Pitch)*AdventurePixelArt.Pitch;
        var width=Math.Round(height*source.PixelWidth/source.PixelHeight/AdventurePixelArt.Pitch)*AdventurePixelArt.Pitch;
        var bounds=new Rect(x-width/2,y+30-height,width,height);var footprint=bounds;footprint.Height+=8;
        if(!townViewport.IntersectsWith(footprint)||!DecorationClearsRoad(footprint))return;
        townTreeBounds.Add(bounds);
        if(HDActive){DrawHDGroundShadow(dc,new Rect(x-width*.3,y+23,width*.65,12),26);}
        else{Rect(dc,x-27.5,y+25,55,5,"#44303C28");Rect(dc,x-22.5,y+30,45,5,"#30303C28");}
        StandingOrFlat(dc,source,bounds,new Point(x,y+30));
    }
    private void Sign(DrawingContext dc,double x,double y,string label) =>worldLabels.Add((label,new Rect(x+sceneOrigin.X,y+sceneOrigin.Y,132,29),13));
    private static void Rect(DrawingContext dc,double x,double y,double w,double h,string color) =>
        dc.DrawRectangle(Brush(color),null,new Rect(x,y,Math.Max(0,w),Math.Max(0,h)));
    private void Poster(ImageSource image,Rect bounds,Point? foot=null) =>
        posterOverlays.Add((image,new Rect(bounds.Location+sceneOrigin,bounds.Size),foot is {} p?p+sceneOrigin:null));
    private FormattedText FormatText(string text, double size, double width) =>
        new(text,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,font,Math.Max(13,size),Ink,1)
        { MaxTextWidth=Math.Max(1,width),MaxTextHeight=Math.Max(13,size)*2.5,Trimming=TextTrimming.CharacterEllipsis };

    private void Text(DrawingContext dc,string text,double x,double y,double size,double width) =>
        DrawText(dc, FormatText(text, size, width), x, y);

    private static void DrawText(DrawingContext dc, FormattedText formatted, double x, double y)
    {
        formatted.SetForegroundBrush(Brush("#A6000000"));dc.DrawText(formatted,new Point(x+1,y+2));formatted.SetForegroundBrush(Ink);dc.DrawText(formatted,new Point(x,y));
    }

    private void DrawTextPanel(DrawingContext dc, string text, double x, double y, double size, double maxWidth, bool bottom = false)
    {
        if (maxWidth <= 24) return;
        var measured = FormatText(text, size, maxWidth - 24);
        var height = Math.Ceiling(measured.Height) + 16;
        if (bottom) y -= height;
        Panel(dc, new Rect(x, y, Math.Min(maxWidth, Math.Ceiling(measured.Width) + 24), height));
        DrawText(dc, measured, x + 11, y + 8);
    }
    private static readonly Geometry HandShape=Geometry.Parse("M 2,12 L 8,10 L 12,5 Q 17,3 22,6 L 42,6 Q 48,6 46,10 L 29,13 L 29,17 Q 27,20 24,18 Q 24,23 20,22 Q 18,25 14,22 L 9,23 L 5,21 L 0,22 Z");
    private static void HandCursor(DrawingContext dc,double x,double y){
        dc.PushTransform(new TranslateTransform(x,y));dc.PushTransform(new ScaleTransform(.65,.65));
        dc.DrawGeometry(Brush("#F1F3F8"),new Pen(Brush("#424A61"),1.7),HandShape);
        dc.DrawLine(new Pen(Brush("#8A94A8"),1.5),new Point(8,11),new Point(12,20));
        dc.DrawLine(new Pen(Brush("#8A94A8"),1.2),new Point(24,13),new Point(22,18));dc.Pop();dc.Pop();
    }
    private static void Panel(DrawingContext dc,Rect area) {
        dc.DrawRoundedRectangle(Brush("#A6000000"),null,new Rect(area.X+3,area.Y+3,area.Width,area.Height),4,4);
        dc.DrawRoundedRectangle(new LinearGradientBrush(Color.FromRgb(245,247,251),Color.FromRgb(102,111,132),90),new Pen(Brush("#353D56"),1),area,4,4);
        var inner=area;inner.Inflate(-2,-2);
        dc.DrawRoundedRectangle(new LinearGradientBrush(Color.FromRgb(11,23,148),Color.FromRgb(0,0,47),90),null,inner,2,2);
    }
    private int coverRevision;
    private readonly Dictionary<string, ImageSource?> covers = new();

    internal void UseArtwork(ThemeAssets assets)
    {
        if (ReferenceEquals(theme, assets) && coverRevision == assets.CoverRevision) return;
        theme = assets;
        coverRevision = assets.CoverRevision;
        covers.Clear();
        InvalidateVisual();
    }

    private ImageSource? Cover(Game game)
    {
        if (!covers.TryGetValue(game.Key, out var image))
            covers[game.Key] = image = theme.BoxImage(theme.CoverArt(game), 180);
        return image;
    }
    private ImageSource? Image(Uri uri)
    {
        var key=uri.AbsoluteUri;
        if(!images.TryGetValue(key,out var image))
        {
            try {
                var bitmap=new System.Windows.Media.Imaging.BitmapImage();
                bitmap.BeginInit();bitmap.UriSource=uri;bitmap.EndInit();
                images[key]=image=bitmap;
            } catch(Exception ex) when(ex is IOException or NotSupportedException or ArgumentException) { images[key]=null; }
        }
        return image;
    }
    private static Rect Fit(ImageSource image,Rect box)
    {
        var ratio=Math.Min(box.Width/image.Width,box.Height/image.Height);
        return new Rect(box.X+(box.Width-image.Width*ratio)/2,box.Y+(box.Height-image.Height*ratio)/2,image.Width*ratio,image.Height*ratio);
    }
}

