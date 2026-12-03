using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace FakeSteam.Presentation;
internal static class AdventureImported
{
    private static readonly Dictionary<string,BitmapSource> pieces=[];
    private static readonly Dictionary<string,ImageBrush> surfaces=[];
    private static DrawingBrush? quietGrass;
    internal static DrawingBrush QuietGrass {
        get {
            if(quietGrass is not null)return quietGrass;
            var pattern=new DrawingGroup();using(var dc=pattern.Open()){
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(83,119,65)),null,new Rect(0,0,16,16));
                foreach(var p in new[]{new Point(2,3),new Point(11,1),new Point(7,9),new Point(14,12)}){
                    dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(99,132,72)),null,new Rect(p.X,p.Y,2,1));
                    dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(70,104,57)),null,new Rect(p.X+1,p.Y+1,1,1));
                }
            }
            pattern.Freeze();quietGrass=new DrawingBrush(pattern){TileMode=TileMode.Tile,ViewportUnits=BrushMappingMode.Absolute,Viewport=new Rect(0,0,40,40),Stretch=Stretch.Fill};quietGrass.Freeze();return quietGrass;
        }
    }
    internal static BitmapSource? Sprite(string root,string name){
        var key=root+"/whole/"+name;if(pieces.TryGetValue(key,out var saved))return saved;
        var file=Path.Combine(root,name+".png");if(!File.Exists(file))return null;
        try{var source=new BitmapImage();source.BeginInit();source.UriSource=new Uri(file);source.CacheOption=BitmapCacheOption.OnLoad;source.EndInit();source.Freeze();pieces[key]=source;return source;}catch(Exception ex)when(ex is IOException or NotSupportedException or ArgumentException){return null;}
    }
    internal static BitmapSource? Part(string root,string sheet,int x,int y,int width=16,int height=16){
        var key=$"{root}/{sheet}/{x}/{y}/{width}/{height}";if(pieces.TryGetValue(key,out var cached))return cached;
        var file=Path.Combine(root,sheet+".png");if(!File.Exists(file))return null;
        try{var bitmap=new BitmapImage();bitmap.BeginInit();bitmap.UriSource=new Uri(file);bitmap.CacheOption=BitmapCacheOption.OnLoad;bitmap.EndInit();bitmap.Freeze();
            var crop=new CroppedBitmap(bitmap,new Int32Rect(x,y,width,height));crop.Freeze();pieces[key]=crop;return crop;
        }catch(Exception ex)when(ex is IOException or NotSupportedException or ArgumentException){return null;}
    }
    internal static ImageBrush? Surface(string root,string sheet,int x,int y){
        var key=$"{root}/{sheet}/{x}/{y}";if(surfaces.TryGetValue(key,out var saved))return saved;
        if(Part(root,sheet,x,y)is not {} tile)return null;
        if(sheet.StartsWith("chrono-",StringComparison.Ordinal))tile=AdventurePixelArt.StandardPalette(tile);
        var brush=new ImageBrush(tile){TileMode=TileMode.Tile,ViewportUnits=BrushMappingMode.Absolute,Viewport=new Rect(0,0,40,40),Stretch=Stretch.Fill};brush.Freeze();surfaces[key]=brush;return brush;
    }
}
