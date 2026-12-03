using System.Windows;
using System.Windows.Media;

namespace FakeSteam.Presentation;

internal sealed partial class AdventureWorld
{
    private int townIndex;
    private DrawingGroup? atlas;
    private System.Windows.Media.Imaging.BitmapSource? atlasPixels;private DrawingGroup? atlasPixelsSource;
    private int MapWidth => 58;
    private int MapHeight => Math.Max(34, ((collections.Count / 5) + 1) * 11 + 12);
    private static readonly string[] TownGround = ["#496e55", "#bb9861", "#72928b", "#42676d", "#686e66"];
    private static readonly string[] TownLight = ["#53765c", "#c8a96c", "#86a39a", "#527979", "#798274"];
    private static readonly string[] TownRoad = ["#b69b6d", "#d7b77e", "#b9b9ab", "#967c60", "#a4a390"];

    // Stagger the settlements, then connect them with a winding, traversable road network.
    private static Point MapTown(int index) => new(7 + index % 5 * 10 + index / 5 % 2 * 2,
        7 + index / 5 * 11 + new[] { 0, 3, -1, 2, 0 }[index % 5]);

    private IEnumerable<(Point A, Point B)> Routes()
    {
        for (var i = 1; i <= collections.Count; i++)
        {
            var a = MapTown(i % 5 == 0 ? i - 5 : i - 1);
            var b = MapTown(i);
            var bend = new Point((a.X+b.X)/2, a.Y + 2);
            yield return (a, bend);
            yield return (bend, new Point(b.X,b.Y+2));
            yield return (new Point(b.X,b.Y+2),b);
        }
    }
    private static double SegmentDistance(Point p, Point a, Point b)
    {
        var d = b-a;
        var t = d.LengthSquared == 0 ? 0 : Math.Clamp(Vector.Multiply(p-a,d)/d.LengthSquared,0,1);
        return (p-(a+d*t)).Length;
    }
    private bool AtlasRoad(double x,double y) => Routes().Any(r => SegmentDistance(new Point(x,y),r.A,r.B)<.72);
    private bool Settlement(double x,double y) => Enumerable.Range(0,collections.Count+1).Any(i =>
        (new Point(x,y)-MapTown(i)).Length < 2.5);
    // Broad, continuous landforms rather than a repeating checkerboard.
    private int Terrain(int x,int y)
    {
        var coast = 3 + 1.6*Math.Sin(y*.23) + .7*Math.Sin(y*.61);
        if (x < coast || x > 54+Math.Sin(y*.3)*1.7 || y < 2 || y > MapHeight-4+Math.Sin(x*.25)*1.4) return 0;
        var river = 27 + 3*Math.Sin(y*.19) + 1.5*Math.Sin(y*.37);
        if (Math.Abs(x-river)<1.05) return 0;
        if (y < 5 + 2.3*Math.Sin(x*.17) || (x>39 && y>18 && Math.Sin(x*.16+y*.11)>.45)) return 3;
        if (x>35 && y<18) return 4;
        if (Math.Sin(x*.31)+Math.Cos(y*.29)+Math.Sin((x+y)*.17)>.95) return 2;
        return 1;
    }
    private bool MapWalkable(Point p)
    {
        if (Settlement(p.X,p.Y) || AtlasRoad(p.X,p.Y)) return true;
        return Terrain((int)Math.Floor(p.X),(int)Math.Floor(p.Y)) is 1 or 2 or 4;
    }

    private void DrawAtlas(DrawingContext dc,Point camera,double w,double h)
    {
        if (atlas is null)
        {
            atlas = new DrawingGroup();
            using (var map = atlas.Open())
            {
                Rect(map,-400,-400,MapWidth*Tile+800,MapHeight*Tile+800,"#23485c");
                var scenery=new List<(ImageSource Image,Rect Bounds)>();
                for (var y=0;y<MapHeight;y++)
                for (var x=0;x<MapWidth;x++)
                {
                    var kind=Terrain(x,y);
                    var road=AtlasRoad(x+.5,y+.5);
                    var townLand=Settlement(x+.5,y+.5);
                    var nearTown=Enumerable.Range(0,collections.Count+1).Any(i => (new Point(x,y)-MapTown(i)).Length < 5);
                    var noise=unchecked((uint)(x*73856093 ^ y*19349663));
                    var px=x*Tile; var py=y*Tile;
                    if(kind==0 && !road && !townLand)
                    {
                        Rect(map,px,py,Tile,Tile,(noise%3)==0 ? "#2d586b" : "#2b566b");
                        Rect(map,px+noise%13,py+8,13,2,"#497789");
                        Rect(map,px+8,py+22,11,1,"#3a697e");
                        continue;
                    }
                    var shore=kind!=0 && (Terrain(x-1,y)==0 || Terrain(x+1,y)==0 || Terrain(x,y-1)==0 || Terrain(x,y+1)==0);
                    var ground=shore ? "#c4b585" : kind==4 ? "#c8ad78" : kind==3 ? "#7c8577" : kind==2 ? "#3c6151" : "#68835b";
                    Rect(map,px,py,Tile,Tile,ground);
                    if(!shore)AdventureTiles.Draw(map,"exterior",1,kind==4?14:9,px,py);
                    if(shore) Rect(map,px+4,py+6,19,2,"#d8c89c");
                    if(road)
                    {
                        // Bridges follow the same routes and collision rules as dry roads.
                        Rect(map,px,py,Tile,Tile,kind==0 ? "#826b53" : "#b4a078");
                        if(kind==0) for(var k=3;k<30;k+=7) Rect(map,px,py+k,Tile,2,"#594b41");
                        else Rect(map,px+noise%14,py+(noise/5)%24,7,1,"#ac986f");
                        if(kind==0) { Rect(map,px,py,2,Tile,"#d3b77e"); Rect(map,px+28,py,2,Tile,"#d3b77e"); }
                    }
                    else if(!nearTown && kind==3 && x%3==0 && y%3==0)
                    {
                        var size=96+noise%30;
                        scenery.Add((AdventureTiles.Part("world",9,8,3,4),new Rect(px-24+noise%15,py-47+(noise/7)%17,size,size)));
                    }
                    else if(!townLand && kind==2 && noise%3!=0)
                    {
                        scenery.Add((AdventureTiles.Part("exterior",22,8,2,2),new Rect(px-5,py-16,38,44)));
                    }
                    else
                    {
                        for(var k=0;k<3;k++)
                        {
                            var tx=px+(noise/(uint)(k+1))%25;
                            var ty=py+(noise/(uint)(k+3))%26;
                            Rect(map,tx,ty,3,2,kind==4 ? "#b59a68" : "#7e9665");
                        }
                    }
                }
                foreach(var prop in scenery.OrderBy(p=>p.Bounds.Bottom)) AdventurePixelArt.Draw(map,prop.Image is System.Windows.Media.Imaging.BitmapSource bitmap?AdventurePixelArt.StandardPalette(bitmap):prop.Image,prop.Bounds);
                for(var i=0;i<=collections.Count;i++)
                {
                    var p=MapTown(i);
                    if(IsReadySettlement(i))DrawCastleOnMap(map,p.X*Tile,p.Y*Tile);else MapVillage(map,p.X*Tile,p.Y*Tile,i%5,i==0?recents.Count:collections[i-1].Games.Count);
                }
            }
            atlas.Freeze();
        }
        if(atlasPixelsSource!=atlas){
            var extent=new Rect(-400,-400,MapWidth*Tile+800,MapHeight*Tile+800);var pitch=AdventurePixelArt.Pitch;
            var visual=new DrawingVisual();using(var draw=visual.RenderOpen()){draw.PushTransform(new ScaleTransform(1/pitch,1/pitch));draw.PushTransform(new TranslateTransform(400,400));draw.DrawDrawing(atlas);}
            var pixels=new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(extent.Width/pitch),(int)Math.Ceiling(extent.Height/pitch),96,96,PixelFormats.Pbgra32);pixels.Render(visual);pixels.Freeze();atlasPixels=pixels;atlasPixelsSource=atlas;
        }
        AdventurePixelArt.DrawNearest(dc,atlasPixels!,new Rect(-400,-400,atlasPixels!.PixelWidth*AdventurePixelArt.Pitch,atlasPixels.PixelHeight*AdventurePixelArt.Pitch));
        for(var i=0;i<=collections.Count;i++){
            var p=MapTown(i);var x=p.X*Tile-88+sceneOrigin.X;var y=p.Y*Tile-140+sceneOrigin.Y;
            if(x+176<0||x>w||y+80<0||y>h)continue;
            var name=i==0?"Recenthaven":collections[i-1].Name;
            var title=new FormattedText(name,System.Globalization.CultureInfo.CurrentCulture,FlowDirection.LeftToRight,font,21,Ink,1){MaxTextWidth=165,MaxTextHeight=54,Trimming=TextTrimming.CharacterEllipsis};
            worldLabels.Add((name,new Rect(x,p.Y*Tile-(IsReadySettlement(i)?145:82)-title.Height+sceneOrigin.Y,176,title.Height+10),21));
        }
    }
    internal static int SettlementTier(int count)=>count<=0?0:count<=2?1:count<=5?2:count<=9?3:count<=19?4:5;
    private void MapVillage(DrawingContext dc,double x,double y,int style,int count)
    {
        var tier=SettlementTier(count);
        if(tier==0){Rect(dc,x-9,y-15,18,18,"#a79779");Rect(dc,x-5,y-11,10,6,"#625c54");return;}
        // All tiers share the entrance at the map point; density grows around it.
        Rect(dc,x-45,y-8,90,13,TownRoad[style]);
        var positions=new[]{new Point(0,-25),new Point(-35,-14),new Point(35,-14),new Point(-28,-49),new Point(28,-49),new Point(-57,-39),new Point(57,-39),new Point(-52,9),new Point(52,9)};
        var buildings=new[]{0,1,3,5,7,9}[tier];
        for(var i=0;i<buildings;i++){
            var p=positions[i];var central=i==0&&tier>=4;var width=central?64:36;var height=central?72:41;
            dc.PushTransform(new TranslateTransform(x+p.X-width/2,y+p.Y-height*.65));dc.PushTransform(new ScaleTransform(width/206d,height/220d));AdventureTiles.House(dc,28,22,(style+i*3)%5,TownDevelopment(count));dc.Pop();dc.Pop();
        }
        if(tier>=4){
            // Gates and lamps distinguish a busy town from a cluster of cottages.
            for(var side=-1;side<=1;side+=2){Rect(dc,x+side*72-5,y-16,10,36,"#777e87");Rect(dc,x+side*72-7,y-19,14,7,"#b1b7b5");Rect(dc,x+side*22-2,y+20,4,15,"#665247");Rect(dc,x+side*22-4,y+15,8,7,"#f4cf79");}
        }
        if(tier==5){for(var i=-1;i<=1;i++) {Rect(dc,x+i*19-7,y+35,14,8,i%2==0?"#ad5e56":"#d1ad67");Rect(dc,x+i*19-6,y+43,12,7,"#6d5544");}}
    }
    private void DrawTownHouse(DrawingContext dc,double x,double y,int style)
    {
        AdventureTiles.House(dc,x,y,style);
    }
}
