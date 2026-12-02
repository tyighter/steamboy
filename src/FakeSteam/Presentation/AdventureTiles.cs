using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace FakeSteam.Presentation;
// Original Open RPG sheets are retained beside their license in assets/Adventure/OpenRPG.
internal static class AdventureTiles
{
    private static readonly Dictionary<string,BitmapSource> sheets=[];
    private static readonly Dictionary<(string,int,int,int,int),BitmapSource> pieces=[];
    internal static BitmapSource Part(string sheet,int x,int y,int width=1,int height=1){
        var key=(sheet,x,y,width,height);if(pieces.TryGetValue(key,out var found))return found;
        if(!sheets.TryGetValue(sheet,out var source)){
            var image=new BitmapImage(new Uri($"pack://application:,,,/SteamBoy;component/Adventure/OpenRPG/{sheet}.png"));
            var pixels=new FormatConvertedBitmap(image,PixelFormats.Bgra32,null,0);var stride=pixels.PixelWidth*4;var data=new byte[stride*pixels.PixelHeight];pixels.CopyPixels(data,stride,0);
            // RM2K chipset index zero is the magenta transparency key.
            for(var i=0;i<data.Length;i+=4)if(data[i]==139&&data[i+1]==103&&data[i+2]==255)data[i+3]=0;
            source=BitmapSource.Create(pixels.PixelWidth,pixels.PixelHeight,96,96,PixelFormats.Bgra32,null,data,stride);source.Freeze();sheets[sheet]=source;
        }
        var crop=new CroppedBitmap(source,new Int32Rect(x*16,y*16,width*16,height*16));crop.Freeze();var unified=AdventurePixelArt.StandardPalette(crop);pieces[key]=unified;return unified;
    }
    internal static void Draw(DrawingContext dc,string sheet,int sx,int sy,double x,double y,double size=30,int width=1,int height=1)=>AdventurePixelArt.Draw(dc,Part(sheet,sx,sy,width,height),new Rect(x,y,size*width,size*height));
    private static readonly Dictionary<(string,int,int,int,int),ImageBrush> floors=[];
    internal static ImageBrush Surface(string sheet,int x,int y,int width=1,int height=1){
        var key=(sheet,x,y,width,height);if(floors.TryGetValue(key,out var brush))return brush;
        brush=new ImageBrush(Part(sheet,x,y,width,height)){TileMode=TileMode.Tile,ViewportUnits=BrushMappingMode.Absolute,Viewport=new Rect(0,0,40*width,40*height),Stretch=Stretch.Fill};brush.Freeze();floors[key]=brush;return brush;
    }
    internal static void Panel(DrawingContext dc,string sheet,int sx,int sy,double x,double y,int width,int height,double size=30){
        for(var row=0;row<height;row++)for(var col=0;col<width;col++)Draw(dc,sheet,sx+(col==0?0:col==width-1?2:1),sy+(row==0?0:row==height-1?2:1),x+col*size,y+row*size,size);
    }
    private static readonly Dictionary<(int,int),DrawingGroup> houses=[];
    internal static Vector DevelopmentScale(int level)=>level==0?new(.82,.76):level==1?new(.94,.9):new(1,1);
    internal static void House(DrawingContext dc,double x,double y,int style,int development=1){
        style%=5;var key=(style,development);if(!houses.TryGetValue(key,out var house)){
            var raw=new DrawingGroup();RenderOptions.SetBitmapScalingMode(raw,BitmapScalingMode.NearestNeighbor);using(var content=raw.Open())BuildHouse(content,style,development);raw.Freeze();
            // Fix the canvas around the doorway; do not fit each silhouette independently.
            var framed=new DrawingGroup();RenderOptions.SetBitmapScalingMode(framed,BitmapScalingMode.NearestNeighbor);using(var content=framed.Open()){content.DrawRectangle(System.Windows.Media.Brushes.Transparent,null,new Rect(-40,-30,240,235));content.DrawDrawing(raw);}framed.Freeze();
            var framedImage=new DrawingImage(framed);framedImage.Freeze();house=new DrawingGroup();RenderOptions.SetBitmapScalingMode(house,BitmapScalingMode.NearestNeighbor);using(var content=house.Open())AdventurePixelArt.Draw(content,framedImage,new Rect(-40,-30,240,235));house.Freeze();houses[key]=house;
        }
        dc.PushTransform(new TranslateTransform(x,y));dc.DrawDrawing(house);dc.Pop();
    }
    private static void BuildHouse(DrawingContext dc,int style,int development){
        var size=DevelopmentScale(development);dc.PushTransform(new ScaleTransform(size.X,size.Y,60,180));
        // Match the existing doorway trigger, but build one clean silhouette rather
        // than treating unrelated chipset cells as a ready-made building.
        Brush B(string hex)=>(SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        var outline=new Pen(B("#49352e"),2);
        StreamGeometry Polygon(params Point[] points){var shape=new StreamGeometry();using(var g=shape.Open()){g.BeginFigure(points[0],true,true);g.PolyLineTo(points.Skip(1).ToArray(),true,true);}shape.Freeze();return shape;}
        var groundShadow=Polygon(new(-18,176),new(139,176),new(170,151),new(188,165),new(144,196),new(0,189));
        dc.DrawRectangle(B("#342e2b"),null,new Rect(-18,174,154,9));
        var wall=development>=2?Surface("interior",15,5):style%5==2?Surface("exterior",19,5):style%5 is 1 or 4?Surface("interior",15,5):Surface("interior",15,3);
        // Extrude away from the viewer: the right wall and roof share the same
        // 26-by-22 depth vector, so their ridges, corners and base stay connected.
        var side=Polygon(new(135,74),new(161,52),new(161,156),new(135,178));
        dc.PushTransform(new MatrixTransform(new Matrix(1,-22d/26,0,1,135,74)));
        dc.DrawRectangle(wall,null,new Rect(0,0,26,104));
        Draw(dc,"interior",24,1,6,34,17);
        dc.Pop();
        dc.DrawGeometry(B("#650f1922"),outline,side);
        dc.DrawLine(new Pen(B("#85745c"),3),new Point(136,177),new Point(161,156));
        dc.DrawRectangle(wall,outline,new Rect(-15,64,150,114));
        dc.DrawRectangle(B("#624731"),null,new Rect(-15,70,5,108));dc.DrawRectangle(B("#624731"),null,new Rect(130,70,5,108));
        
        var roof=new StreamGeometry();using(var g=roof.Open()){g.BeginFigure(new Point(-28,75),true,true);g.PolyLineTo(new[]{new Point(7,4),new Point(113,4),new Point(148,75)},true,true);}roof.Freeze();
        var slate=style%5 is 1 or 3;
        var roofMaterial=slate?Surface("exterior",16,13,2,2):Surface("exterior",14,12,2,2);
        var roofTop=Polygon(new(7,4),new(33,-18),new(139,-18),new(113,4));
        var roofSide=Polygon(new(113,4),new(139,-18),new(174,53),new(148,75));
        dc.DrawGeometry(roofMaterial,outline,roofTop);dc.DrawGeometry(B("#28fff0cb"),null,roofTop);
        dc.PushClip(roofSide);
        dc.PushTransform(new MatrixTransform(new Matrix(1,-22d/26,0,1,113,4)));
        dc.DrawRectangle(roofMaterial,null,new Rect(0,-10,70,145));dc.Pop();dc.Pop();
        dc.DrawGeometry(B("#700e1927"),outline,roofSide);
        dc.DrawLine(new Pen(B(slate?"#253d49":"#57312e"),4),new Point(148,77),new Point(175,54));
        dc.PushTransform(new TranslateTransform(0,6));dc.DrawGeometry(B("#483831"),null,roof);dc.Pop();
        dc.DrawGeometry(roofMaterial,outline,roof);
        var roofLine=new Pen(B(slate?"#264a56":"#792f28"),3);
        dc.DrawLine(roofLine,new Point(7,5),new Point(25,73));dc.DrawLine(roofLine,new Point(113,5),new Point(95,73));
        dc.DrawLine(new Pen(B(slate?"#6296a2":"#d37e59"),3),new Point(8,5),new Point(112,5));
        dc.DrawRectangle(B(slate?"#293f45":"#5f3027"),null,new Rect(-28,73,176,5));
        if(style!=2){var chimney=style%2==0?7:85;dc.DrawRectangle(Surface("interior",15,5),outline,new Rect(chimney,-7,15,32));dc.DrawRectangle(B("#615448"),null,new Rect(chimney-3,-10,21,6));}
        if(style==2){var dormer=Polygon(new(39,41),new(60,20),new(81,41));dc.DrawGeometry(B("#6a432d"),outline,dormer);dc.DrawRectangle(Surface("interior",15,3),outline,new Rect(43,41,34,23));Draw(dc,"interior",24,1,51,42,18);}
        Draw(dc,"interior",24,1,-5,99);Draw(dc,"interior",24,1,95,99);
        if(development>=3){dc.DrawRectangle(B("#705c4c"),null,new Rect(-15,108,150,4));Draw(dc,"interior",24,1,-5,74,25);Draw(dc,"interior",24,1,98,74,25);}
        dc.DrawRoundedRectangle(B("#342b28"),null,new Rect(43,135,34,43),10,10);
        dc.DrawRoundedRectangle(Surface("exterior",19,5),outline,new Rect(47,139,26,39),8,8);
        dc.DrawLine(new Pen(B("#60432e"),2),new Point(60,143),new Point(60,176));dc.DrawRectangle(B("#e4bc6b"),null,new Rect(66,158,3,4));
        dc.DrawRectangle(B("#a79978"),null,new Rect(39,178,42,5));
        if(style is 1 or 4){
            var awning=Polygon(new(19,132),new(97,132),new(106,146),new(10,146));
            dc.DrawGeometry(B(style==1?"#517866":"#9b7154"),outline,awning);
            dc.PushClip(awning);for(var i=0;i<7;i++)dc.DrawRectangle(B(i%2==0?"#ead8ae":style==1?"#517866":"#9b7154"),null,new Rect(10+i*14,132,7,15));dc.Pop();
            dc.DrawLine(new Pen(B("#503f31"),2),new Point(11,147),new Point(104,147));
        }
        dc.Pop();
    }
}
