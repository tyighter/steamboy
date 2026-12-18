using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Media.Effects;
namespace FakeSteam.Presentation;
internal sealed partial class AdventureWorld
{
    private readonly record struct StandingArt(ImageSource Image,Rect Bounds,Point Foot,int Layer);
    private readonly List<StandingArt> standingArt=[];
    private readonly Dictionary<string,ImageSource> houseCards=[];
    private readonly Dictionary<(ImageSource,int),VisualBrush> softCards=[];
    private RenderTargetBitmap? groundPixels;
    private sealed record TerrainBand(ImageBrush Brush,Rect Target,double SourceY,double SourceHeight);
    private readonly List<TerrainBand> groundBands=[];
    private readonly List<StandingArt> sortedCards=[];
    private Rect terrainWorldBounds;private string? terrainKey;private double terrainPixelSize;
    private int terrainCacheBuilds;
    private const double TerrainMargin=240;

    private double perspectiveWidth,perspectiveHeight;
    private double GroundPixelSize=>Math.Max(WorldPixels,AdventurePixelArt.Pitch);
    internal bool PerspectiveActive=>HDActive&&place==Place.Town;
    internal Point ProjectGround(Point point){
        var cx=perspectiveWidth/2;var cy=perspectiveHeight*.55;var distance=perspectiveHeight*2.4;var scale=distance/(distance-(point.Y-cy)*.55);
        return new Point(cx+(point.X-cx)*scale,cy+(point.Y-cy)*.68*scale);
    }
    private double GroundScale(Point foot)=>perspectiveHeight*2.4/(perspectiveHeight*2.4-(foot.Y-perspectiveHeight*.55)*.55);
    private Rect ProjectStanding(Rect rect,Point foot){var at=ProjectGround(foot);var scale=GroundScale(foot);return new Rect(at.X+(rect.X-foot.X)*scale,at.Y+(rect.Y-foot.Y)*scale,rect.Width*scale,rect.Height*scale);}
    private void StandingOrFlat(DrawingContext dc,ImageSource image,Rect rect,Point foot){
        if(!PerspectiveActive){AdventurePixelArt.Draw(dc,image,rect);return;}
        var bitmap=AdventurePixelArt.Normalize(image,Math.Max(1,(int)Math.Round(rect.Width/AdventurePixelArt.Pitch)),Math.Max(1,(int)Math.Round(rect.Height/AdventurePixelArt.Pitch)));
        standingArt.Add(new(bitmap,new Rect(rect.Location+sceneOrigin,rect.Size),foot+sceneOrigin,0));
    }
    private void RenderPerspectiveGround(DrawingVisual world,int width,int height){
        var needed=new Rect(-220-sceneOrigin.X,-360-sceneOrigin.Y,perspectiveWidth+440,perspectiveHeight+510);
        var key=$"{townIndex}/{townStyle}/{town}/{games.Count}/{TownWidth}/{perspectiveWidth}/{perspectiveHeight}/{GroundPixelSize}";
        if(groundPixels is null||terrainKey!=key||!terrainWorldBounds.Contains(needed)){
            terrainWorldBounds=needed;terrainWorldBounds.Inflate(TerrainMargin,TerrainMargin);terrainPixelSize=GroundPixelSize;
            var sw=(int)Math.Ceiling(terrainWorldBounds.Width/terrainPixelSize);var sh=(int)Math.Ceiling(terrainWorldBounds.Height/terrainPixelSize);
            var snapshot=new RenderTargetBitmap(sw,sh,96,96,PixelFormats.Pbgra32);snapshot.Render(world);snapshot.Freeze();groundPixels=snapshot;terrainKey=key;terrainCacheBuilds++;
            groundBands.Clear();var step=8*terrainPixelSize;
            for(var y=-360d;y<perspectiveHeight+150;y+=step){
                var end=Math.Min(y+step,perspectiveHeight+150);var middle=(y+end)/2;var scale=GroundScale(new Point(0,middle));var top=ProjectGround(new Point(0,y)).Y;var bottom=ProjectGround(new Point(0,end)).Y;var left=ProjectGround(new Point(-220,middle)).X;
                var brush=new ImageBrush(snapshot){Stretch=Stretch.Fill,ViewboxUnits=BrushMappingMode.Absolute};
                groundBands.Add(new(brush,new Rect(left,top,(perspectiveWidth+440)*scale,Math.Max(.01,bottom-top+.08)),y,end-y));
            }
        }
        foreach(var band in groundBands)band.Brush.Viewbox=new Rect((-220-sceneOrigin.X-terrainWorldBounds.X)/terrainPixelSize,(band.SourceY-sceneOrigin.Y-terrainWorldBounds.Y)/terrainPixelSize,(perspectiveWidth+440)/terrainPixelSize,band.SourceHeight/terrainPixelSize);
    }
    private void DrawPerspectiveGround(DrawingContext dc,Rect viewport,double sx,double sy){
        foreach(var band in groundBands){var r=band.Target;dc.DrawRectangle(band.Brush,null,new Rect(viewport.X+r.X*sx,viewport.Y+r.Y*sy,r.Width*sx,r.Height*sy));}
    }
    private void DrawStandingLayers(DrawingContext dc,Rect viewport,double sx,double sy){
        var cards=sortedCards;cards.Clear();cards.AddRange(standingArt);
        foreach(var p in posterOverlays)cards.Add(new StandingArt(p.Image,p.Bounds,p.Foot??new Point(p.Bounds.X+p.Bounds.Width/2,p.Bounds.Bottom),1));
        foreach(var p in characterOverlays)cards.Add(new StandingArt(p.Image,p.Bounds,p.Foot,2));
        cards.Sort(static(a,b)=>{var depth=a.Foot.Y.CompareTo(b.Foot.Y);return depth!=0?depth:a.Layer.CompareTo(b.Layer);});
        foreach(var card in cards){
            var r=PerspectiveActive?ProjectStanding(card.Bounds,card.Foot):card.Bounds;var output=new Rect(viewport.X+r.X*sx,viewport.Y+r.Y*sy,r.Width*sx,r.Height*sy);
            if(!output.IntersectsWith(viewport))continue;
            if(card.Layer==2&&PerspectiveActive){var foot=ProjectGround(card.Foot);var size=GroundScale(card.Foot);ContactShadow(dc,new Rect(viewport.X+(foot.X-14*size)*sx,viewport.Y+(foot.Y-2*size)*sy,28*size*sx,7*size*sy));}
            if(card.Layer==1){DrawSharp(dc,card.Image,output);continue;}
            var distance=PerspectiveActive?Math.Abs(ProjectGround(card.Foot).Y/perspectiveHeight-.55):0;var blur=card.Layer==0&&HDActive?(distance>.36?2:distance>.23?1:0):0;
            if(blur==0){AdventurePixelArt.DrawNearest(dc,card.Image,output);continue;}
            var key=(card.Image,blur);if(!softCards.TryGetValue(key,out var brush)){
                var image=new Image{Source=card.Image,Width=card.Image.Width,Height=card.Image.Height,Stretch=Stretch.Fill,Effect=new BlurEffect{Radius=blur*.7,RenderingBias=RenderingBias.Performance}};image.Measure(new Size(image.Width,image.Height));image.Arrange(new Rect(0,0,image.Width,image.Height));brush=new VisualBrush(image){Stretch=Stretch.Fill,ViewboxUnits=BrushMappingMode.Absolute,Viewbox=new Rect(0,0,image.Width,image.Height)};softCards[key]=brush;
            }
            dc.DrawRectangle(brush,null,output);
        }
    }
    private ImageSource HouseCard(int index){
        int design=(index%LotsPerRow+townStyle+2*(index/LotsPerRow))%4;
        int palette=(townStyle+index*3+index/LotsPerRow)%5;
        var kind=PokemonBuildingKind(index);var key=PokemonTown?$"pokemon/{kind}/{index%2}":ZeldaTown?$"zelda/{index%3}":$"standard/{ReadyToPlayTown&&index==0}/{design}/{palette}/{TownDevelopment(games.Count)}";
        if(houseCards.TryGetValue(key,out var saved))return saved;
        var group=new DrawingGroup();RenderOptions.SetBitmapScalingMode(group,BitmapScalingMode.NearestNeighbor);using(var draw=group.Open()){
            draw.DrawRectangle(System.Windows.Media.Brushes.Transparent,null,new Rect(-40,-40,240,240));
            var zelda=ZeldaTown?AdventureImported.Sprite(theme.AdventureImportDirectory,$"zelda-house-{index%3}"):null;
            var pokemon=PokemonTown?AdventureImported.Sprite(theme.AdventureImportDirectory,"emerald-building-"+(kind=="house"?"house"+(index%2):kind)):null;
            if(ReadyToPlayTown&&index==0)DrawTownCastle(draw);
            else if(zelda is not null){var h=150d*zelda.PixelHeight/zelda.PixelWidth;AdventurePixelArt.Draw(draw,zelda,new Rect(-15,180-h,150,h));}
            else if(pokemon is not null){var h=150d*pokemon.PixelHeight/pokemon.PixelWidth;AdventurePixelArt.Draw(draw,pokemon,new Rect(-15,180-h,150,h));}
            else
            {
                var scale=BuildingVisualScale;
                var rect=new Rect(60-100*scale.X,180-200*scale.Y,200*scale.X,200*scale.Y);
                draw.DrawImage(AdventureSprites.House(design,palette,Growth==3 || Growth==2 && design%2==0),rect);
            }
        }
        group.Freeze();var image=new DrawingImage(group);image.Freeze();houseCards[key]=image;return image;
    }
}
