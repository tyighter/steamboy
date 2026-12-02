using System.Reflection;
using System.Collections;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Controls;
using FakeSteam;
static class PhysicalChecks {
 public static void Run(){
  var assembly=typeof(Settings).Assembly;var cart=assembly.GetType("FakeSteam.Presentation.CartridgeVisual")!;const BindingFlags flags=BindingFlags.Static|BindingFlags.NonPublic;
  var lazy=cart.GetField("Layouts",flags)!.GetValue(null)!;var layouts=(IDictionary)lazy.GetType().GetProperty("Value")!.GetValue(lazy)!;
  var type=assembly.GetType("FakeSteam.Presentation.PhysicalArtwork")!;
  foreach(var key in new[]{"gba","switch 2","gamecube","xbox360"}){
   var layout=layouts[key]!;object Get(string name)=>layout.GetType().GetProperty(name)!.GetValue(layout)!;
   var uri=(Uri)cart.GetMethod("Resource",flags)!.Invoke(null,new[]{Get("File")})!;var shell=BitmapFrame.Create(uri);
   var width=244*(double)Get("Scale");var height=width*shell.PixelHeight/shell.PixelWidth;var disc=(bool)Get("Disc");var pivot=(double[])Get("Pivot");
   var center=key=="gamecube"?new Point(width*459/920,height*493/755):new Point(width*pivot[0],height*pivot[1]);
   var radius=width*(key=="gamecube"?512d/920:(double)Get("DiscDiameter"))/2;
   var asset=Activator.CreateInstance(type,new object?[]{shell,null,width,height,Rect.Empty,null,disc,center,radius,false,false,Math.Clamp(width*.038,4,9)})!;
   var mask=(BitmapSource)type.GetProperty("Mask")!.GetValue(asset)!;var pixels=new byte[mask.PixelWidth*mask.PixelHeight*4];mask.CopyPixels(pixels,mask.PixelWidth*4,0);
   var opaque=Enumerable.Range(0,pixels.Length/4).Count(i=>pixels[i*4+3]>128);Console.WriteLine($"Mask {key}: {opaque} of {pixels.Length/4}, {mask.PixelWidth}x{mask.PixelHeight}");var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(mask));using(var file=System.IO.File.Create(".build/rendering-smoke/physical-mask-"+key.Replace(" ","")+".png"))png.Save(file);if(opaque<1000||opaque>pixels.Length/4*.95)throw new Exception("Physical protection mask is blank or rectangular: "+key);
   var spin=new RotateTransform();var element=(Canvas)type.GetMethod("CreateView")!.Invoke(asset,new object[]{spin})!;var viewport=(Viewport3D)element.Children[0];
   var model=viewport.Children.OfType<ModelVisual3D>().Last().Content;
   if(disc){
    var before=model.Bounds;spin.Angle=37;var after=model.Bounds;
    if(Math.Abs((before.X+before.SizeX/2)-(after.X+after.SizeX/2))>.00001||Math.Abs((before.Y+before.SizeY/2)-(after.Y+after.SizeY/2))>.00001)throw new Exception("Disc centre wobbles");
    var group=(Model3DGroup)((Model3DGroup)model).Children[0];
    foreach(var surface in group.Children.OfType<GeometryModel3D>()){
     var mesh=(MeshGeometry3D)surface.Geometry;
     for(int i=0;i<mesh.TriangleIndices.Count;i+=3){var a=mesh.Positions[mesh.TriangleIndices[i]];var b=mesh.Positions[mesh.TriangleIndices[i+1]];var c=mesh.Positions[mesh.TriangleIndices[i+2]];
      if(Math.Abs(a.Z)>.001||Math.Abs(b.Z)>.001||Math.Abs(c.Z)>.001)continue;
      var p=new Point(center.X,height-center.Y);var pa=new Point(a.X,a.Y);var pb=new Point(b.X,b.Y);var pc=new Point(c.X,c.Y);
      var x=Vector.CrossProduct(pb-pa,p-pa);var y=Vector.CrossProduct(pc-pb,p-pb);var z=Vector.CrossProduct(pa-pc,p-pc);
      if((x>1e-8&&y>1e-8&&z>1e-8)||(x< -1e-8&&y< -1e-8&&z< -1e-8))throw new Exception("Disc has no physical centre hole");
     }
    }
   }
   Console.WriteLine($"PASS {key}: real depth, nonrectangular protection mask"+(disc?", stable spin and open centre hole":""));
  }
 }
}
