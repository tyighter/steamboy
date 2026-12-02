using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.IO;
using FakeSteam;
static class SelectorSeamChecks
{
 internal static void Run(){
    var type=typeof(Settings).Assembly.GetType("FakeSteam.Presentation.GameCase+CollectionShape")!;
    foreach(var name in new[]{"DS","GBA","Pokémon","Resident Evil"}){
        var file=Path.GetFullPath("assets/Collection Covers/"+name+".png");if(!File.Exists(file))continue;
        var image=BitmapFrame.Create(new Uri(file),BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
        var shape=type.GetMethod("From",BindingFlags.Public|BindingFlags.Static)!.Invoke(null,new object[]{image,name})!;
        var loops=(Point[][])type.GetProperty("SelectorLoops")!.GetValue(shape)!;
        foreach(var loop in loops){for(var i=0;i<loop.Length;i++){var before=loop[i]-loop[(i+loop.Length-1)%loop.Length];var after=loop[(i+1)%loop.Length]-loop[i];if(before.Length*after.Length>1e-12&&Vector.Multiply(before,after)/(before.Length*after.Length)<-.9)throw new Exception("Selector has an inward seam spur: "+name);}var lengths=Enumerable.Range(0,loop.Length).Select(i=>(loop[(i+1)%loop.Length]-loop[i]).Length).ToArray();if(lengths.Min()<1e-6)throw new Exception("Selector has duplicate closing points: "+name);Console.WriteLine($"PASS {name} selector has no seam spur or zero-length edge: {loop.Length} points, minimum edge {lengths.Min():F9}; first {loop[0]}, last {loop[^1]}");}
        var geometry=new StreamGeometry();using(var draw=geometry.Open()){foreach(var loop in loops){var points=loop.Select(p=>new Point(220+p.X*150,220-p.Y*150)).ToArray();draw.BeginFigure(points[0],false,true);draw.PolyLineTo(points.Skip(1).ToArray(),true,true);}}
        var visual=new DrawingVisual();using(var dc=visual.RenderOpen()){dc.DrawRectangle(Brushes.DarkSlateGray,null,new Rect(0,0,440,440));dc.DrawImage(image,new Rect(40,40,360,360));dc.DrawGeometry(null,new Pen(Brushes.White,6){LineJoin=PenLineJoin.Round},geometry);}
        var result=new RenderTargetBitmap(440,440,96,96,PixelFormats.Pbgra32);result.Render(visual);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(result));using var output=File.Create(".build/rendering-smoke/selector-seam-"+name+".png");encoder.Save(output);
    }
 }
}
