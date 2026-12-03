using System.Windows;
using System.Windows.Media;
namespace FakeSteam.Presentation;
internal sealed partial class AdventureWorld
{
    private readonly Dictionary<string,DrawingGroup> townRoadArt=[];
    private static int RoadNoise(int a,int seed){var hash=unchecked((uint)(a*73856093^seed*19349663));hash^=hash>>16;hash=unchecked(hash*0x7feb352d);hash^=hash>>15;return (int)(hash%5); }
    private static StreamGeometry RoadStrip(Rect area,bool horizontal,int seed){
        var length=horizontal?area.Width:area.Height;var steps=Math.Max(1,(int)Math.Ceiling(length/10));var points=new List<Point>();
        Point At(int index,bool far){var along=Math.Min(length,index*10d);var inset=RoadNoise(index,seed+(far?19:0))*AdventurePixelArt.Pitch/2;inset=Math.Round(inset/AdventurePixelArt.Pitch)*AdventurePixelArt.Pitch;return horizontal?new Point(area.X+along,far?area.Bottom-inset:area.Top+inset):new Point(far?area.Right-inset:area.Left+inset,area.Y+along);}
        for(var i=0;i<=steps;i++)points.Add(At(i,false));for(var i=steps;i>=0;i--)points.Add(At(i,true));
        if(!horizontal)points.Reverse();
        var path=new StreamGeometry();using(var draw=path.Open()){draw.BeginFigure(points[0],true,true);draw.PolyLineTo(points.Skip(1).ToArray(),true,true);}path.Freeze();return path;
    }
    private void DrawTownRoads(DrawingContext dc){
        var key=$"{townIndex}/{games.Count}/{PokemonTown}/{ZeldaTown}";
        if(!townRoadArt.TryGetValue(key,out var road)){
            var strips=new GeometryGroup{FillRule=FillRule.Nonzero};
            for(var row=0;row<TownRows;row++)strips.Children.Add(RoadStrip(new Rect(0,(10+row*17)*Tile,TownWidth*Tile,4*Tile),true,row+7));
            strips.Children.Add(RoadStrip(new Rect(8.6*Tile,10*Tile,3*Tile,Math.Max(1,(TownExitY-9)*Tile)),false,73));
            for(var i=0;i<games.Count;i++){var door=TownDoor(i);strips.Children.Add(RoadStrip(new Rect((door.X-.55)*Tile,door.Y*Tile,1.1*Tile,(10.6+i/4*17-door.Y)*Tile),false,i+109));}
            var joined=strips.GetOutlinedPathGeometry();joined.Freeze();road=new DrawingGroup();RenderOptions.SetBitmapScalingMode(road,BitmapScalingMode.NearestNeighbor);RenderOptions.SetEdgeMode(road,EdgeMode.Aliased);
            using(var paint=road.Open()){
                var grass=Brush(PokemonTown?"#73BE89":ZeldaTown?"#79974C":"#537741");
                paint.DrawGeometry(grass,new Pen(grass,10),joined);
                paint.DrawGeometry(Brush(TownUsesCobblestone?"#8A826A":"#A18C60"),new Pen(Brush(TownUsesCobblestone?"#8A826A":"#A18C60"),5),joined);
                paint.DrawGeometry(TownSurface(true),null,joined);
                paint.PushClip(joined);
                for(var row=0;row<TownRows;row++)for(var x=20;x<TownWidth*Tile;x+=35){
                    var n=RoadNoise(x,row+151);var y=(10+row*17)*Tile;
                    // Grass interrupts the shoulder; scattered wear is restrained and fixed in world space.
                    if(!PokemonTown){paint.DrawRectangle(grass,null,new Rect(x,y,5+n*2.5,2.5+n*2.5));paint.DrawRectangle(grass,null,new Rect(x+12.5,y+4*Tile-5-n*2.5,7.5,5+n*2.5));}
                    if(n==1)paint.DrawRectangle(Brush(TownUsesCobblestone?"#307D7358":"#24C5AD79"),null,new Rect(x-10,y+35,22.5,5));
                }
                paint.Pop();
            }
            road.Freeze();townRoadArt[key]=road;
        }
        dc.DrawDrawing(road);
    }
}
