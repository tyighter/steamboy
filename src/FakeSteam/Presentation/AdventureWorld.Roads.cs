using System.Windows;
using System.Windows.Media;
namespace FakeSteam.Presentation;

internal sealed partial class AdventureWorld
{
    // Each plan defines door centres in the mid-sized towns. A street through
    // the block joins both exits, and one or two lanes lead to the next block.
    private static readonly Point[][] Plans =
    [
        [new(4,9),new(15,7.5),new(25.5,8.9),new(35.4,8)],
        [new(4.6,7.3),new(15.1,8.8),new(24.9,8.8),new(35.4,7.3)],
        [new(4,8.7),new(16,6.6),new(25.6,7.1),new(35.3,8.9)],
        [new(4.6,8.8),new(15.7,7.3),new(35.2,9)],
        [new(4.7,7),new(21,8.8),new(35.4,7.8)]
    ];
    private int RegionFor(int index)
    {
        if(index==0) return 0;
        uint hash=2166136261;
        foreach(char c in collections[index-1].Id) hash=unchecked((hash^c)*16777619);
        return (int)(hash%Plans.Length);
    }
    private int Growth=>TownDevelopment(games.Count);
    // Grow sideways as well as south. A city block is two adjoining
    // properties between public streets. Keep the first junction at the map.
    private int LotsPerRow=>Growth switch
    {
        0=>3,
        1=>Plans[townStyle].Length,
        2=>4,
        _=>2*Math.Clamp((int)Math.Ceiling(Math.Sqrt(games.Count*.45)),3,14)
    };
    private int BlockDepth=>Growth switch {0=>16,3=>13,_=>17};
    private double CanalX=>Growth==3?27.5:20;
    private double TownWidth=>Growth==3?5+17.5*(LotsPerRow/2):40;
    private Point TownDoor(int index)
    {
        int row=index/LotsPerRow, col=index%LotsPerRow;
        Point local=Growth switch
        {
            // A small cluster opens onto a green. The second group is set
            // back on a short lane instead of receiving its own through road.
            0 when row==0=>col switch
            {
                0=>new(15,7.5),
                1=>new(4.5,9),
                _=>new(25,8.4)
            },
            0=>new(col switch {0=>14.7,1=>25.7,_=>4.4},col==0?6.6:7.7),
            1=>Plans[townStyle][col],
            2=>new(col switch {0=>4,1=>15,2=>25, _=>35},col is 1 or 2?8:9),
            _=>new(4+17.5*(col/2)+(col%2)*11,row%3==0?9:8.6)
        };
        if(Growth==1 && row%2==1)
        {
            local.X+=col%2==0?-.45:.35;
            local.Y-=col%2==0?.65:.15;
        }
        return local+new Vector(0,BlockDepth*row);
    }
    private Point TownLot(int index)=>TownDoor(index)-new Vector(2,6);
    private IEnumerable<Rect> MainStreets(int row)
    {
        if(row<0)yield break;
        double y=10+row*BlockDepth;
        if(Growth==0)
        {
            if(row==0)
            {
                yield return new Rect(0,11,40,2.1);
                yield return new Rect(9.1,10,1.8,TownRows==1?4:18.6);
            }
            else yield return new Rect(9.5,y+1,games.Count==4?6.5:17,1.6);
            yield break;
        }
        if(Growth>=2)
        {
            bool city=Growth==3;
            yield return new Rect(0,y,TownWidth,city && row%3!=0?2.8:3.8);
            // A market square at the station, smaller public spaces at district centres.
            if(row%3==0)yield return new Rect(7.6,y-3,4.1,7.8);
            for(int i=0;i<LotsPerRow/2;i++)
            {
                double x=city?10+i*17.5:10+i*20;
                if(city && townStyle==1 && i==1)continue;
                if(!city && i==1 && row%2==1 && townStyle!=1)continue;
                double width=city && i%3==0?3.3:2.4;
                yield return new Rect(x-width/2,y+1,width,row+1<TownRows?BlockDepth:5);
            }
            if(!city && townStyle!=1)
                yield return new Rect(18.3,y-2,3.4,6);
            yield break;
        }
        if(townStyle is 2 or 3)
        {
            yield return new Rect(0,y,11,3.5);
            yield return new Rect(9,y-1.4,20,3.3);
            yield return new Rect(27,y,13,3.5);
        }
        else yield return new Rect(0,y,TownWidth,3.5);
        if(townStyle==4)yield return new Rect(16,y-.5,10,6);
        if(townStyle==0)yield return new Rect(18.5,y-1.5,3.5,6);
        double lane=row%2==0||townStyle==1?10:30.55;
        yield return new Rect(lane-1.3,y+1,2.6,BlockDepth);
        if(townStyle==1)yield return new Rect(28.65,y+1,2.7,BlockDepth);
    }
    private IEnumerable<Rect> TownRoadBounds(int row)
    {
        foreach(var street in MainStreets(row))yield return street;
        int end=Math.Min(games.Count,(row+1)*LotsPerRow);
        for(int i=row*LotsPerRow;i<end;i++)
        {
            var door=TownDoor(i);
            yield return new Rect(door.X-.8,door.Y,1.6,11.8+row*BlockDepth-door.Y);
        }
    }
    internal bool DecorationClearsRoad(Rect pixels)
    {
        var world=new Rect(pixels.X/Tile,pixels.Y/Tile,pixels.Width/Tile,pixels.Height/Tile);
        world.Inflate(.15,.15);
        for(int row=Math.Max(0,(int)Math.Floor(world.Top/BlockDepth)-1);row<TownRows && row*BlockDepth<=world.Bottom;row++)
            if(TownRoadBounds(row).Any(world.IntersectsWith))return false;
        return true;
    }
    private readonly Dictionary<(int,int),Brush> materials=[];
    private Brush Material(int kind)
    {
        var key=(townStyle,kind);
        if(materials.TryGetValue(key,out var saved))return saved;
        var brush=new ImageBrush(AdventureSprites.Surface(townStyle,kind))
        {
            TileMode=TileMode.Tile,ViewportUnits=BrushMappingMode.Absolute,Viewport=new Rect(0,0,160,160),Stretch=Stretch.Fill
        };
        brush.Freeze();
        return materials[key]=brush;
    }
    private Brush TownSurface(bool road)
    {
        if(ZeldaTown&&AdventureImported.Surface(theme.AdventureImportDirectory,"zelda-kakariko-24",320,road?320:144)is {} zelda)return zelda;
        if(PokemonTown&&AdventureImported.Surface(theme.AdventureImportDirectory,"emerald-town",16,road?288:0)is {} emerald)return emerald;
        return Material(!road?0:TownUsesCobblestone?2:1);
    }

    private bool WaterBlocks(Point point)
    {
        if(townStyle!=1 || Math.Abs(point.X-CanalX)>=1.5)return false;
        // A city bridge extends a little past the block boundary.
        return Math.Abs(Math.IEEERemainder(point.Y-12,BlockDepth))>1.9;
    }

    private void DrawSidewalks(DrawingContext dc)
    {
        if(Growth!=3 || PokemonTown || ZeldaTown)return;
        // Paving wraps the commercial blocks. Leave planted strips on the outer edges.
        var curb=new Pen(Brush("#88706b"),3);
        for(int row=0;row<TownRows;row++)
        {
            var area=new Rect(2*Tile,(row*BlockDepth+4.5)*Tile,(TownWidth-4)*Tile,9*Tile);
            dc.DrawRectangle(Material(5),curb,area);
        }
    }

    private void DrawChannel(DrawingContext dc)
    {
        if(townStyle!=1)return;
        var area=new Rect((CanalX-1.5)*Tile,-2000,3*Tile,TownExitY*Tile+4000);
        var edge=new Pen(Brush("#72564e"),12);
        dc.DrawRectangle(Material(3),edge,area);
        dc.DrawRectangle(null,new Pen(Brush("#ffc588"),5),area);
        for(int row=0;row<TownRows;row++)
        {
            var bridge=new Rect((CanalX-2)*Tile,(10+row*BlockDepth)*Tile,4*Tile,4*Tile);
            dc.DrawRectangle(Material(4),new Pen(Brush("#5d3e44"),4),bridge);
            foreach(double y in new[]{bridge.Top,bridge.Bottom})
            {
                Rect(dc,bridge.X-3,y-5,bridge.Width+6,10,"#633945");
                Rect(dc,bridge.X-3,y-5,bridge.Width+6,4,"#f8b560");
                for(double x=bridge.Left;x<=bridge.Right;x+=40)
                {
                    Rect(dc,x-6,y-9,12,15,"#492e3a");
                    Rect(dc,x-4,y-7,8,10,"#b25737");
                    Rect(dc,x-4,y-7,8,4,"#ffdd92");
                }
            }
        }
    }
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
        var key=$"{townStyle}/{games.Count}/{PokemonTown}/{ZeldaTown}";
        if(!townRoadArt.TryGetValue(key,out var road)){
            var strips=new GeometryGroup{FillRule=FillRule.Nonzero};
            for(int row=0;row<TownRows;row++)
            {
                int seed=row*13;
                foreach(var r in TownRoadBounds(row))
                {
                    var area=new Rect(r.X*Tile,r.Y*Tile,r.Width*Tile,r.Height*Tile);
                    strips.Children.Add(RoadStrip(area,r.Width>r.Height,seed++));
                    // The camera can see beyond the playable boundary on wide monitors.
                    // Continue the road past the sign without moving either exit.
                    if(r.Right==TownWidth)
                        strips.Children.Add(RoadStrip(new Rect(area.Right-12,area.Top,1200,area.Height),true,1000+row));
                    if(r.Left==0)
                        strips.Children.Add(RoadStrip(new Rect(-1200,area.Top,1212,area.Height),true,2000+row));
                }
            }
            var joined=strips.GetOutlinedPathGeometry();joined.Freeze();road=new DrawingGroup();RenderOptions.SetBitmapScalingMode(road,BitmapScalingMode.NearestNeighbor);RenderOptions.SetEdgeMode(road,EdgeMode.Aliased);
            using(var paint=road.Open()){
                var grass=Brush(PokemonTown?"#73BE89":ZeldaTown?"#79974C":townStyle==2?"#9f863f":"#548752");
                paint.DrawGeometry(grass,new Pen(grass,10),joined);
                paint.DrawGeometry(Brush(TownUsesCobblestone?"#8A826A":"#A18C60"),new Pen(Brush(TownUsesCobblestone?"#8A826A":"#A18C60"),5),joined);
                paint.DrawGeometry(TownSurface(true),null,joined);
                DrawChannel(paint);
            }
            road.Freeze();townRoadArt[key]=road;
        }
        dc.DrawDrawing(road);
    }
}
