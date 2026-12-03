using System;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using FakeSteam;
class Check {
 [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window,int command);
 [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int width,int height,uint flags);
 [STAThread] static void Main(string[] args){
  var identity=typeof(Settings).Assembly;if(identity.GetName().Name!="SteamBoy"||identity.GetCustomAttribute<AssemblyTitleAttribute>()?.Title!="SteamBoy")throw new Exception("Application identity is not SteamBoy");Console.WriteLine("PASS SteamBoy application identity");var app=new Application();System.IO.Directory.CreateDirectory(".build/rendering-smoke");NativeSelectorCheck.Run();PhysicalChecks.Run();PerimeterChecks.Run();SelectorSeamChecks.Run();if(!args.Contains("--gpu")){Console.WriteLine("PASS rendering geometry and protection checks");return;}var discMode=args.Contains("--disc");var scene=new Canvas{Width=400,Height=400};
  for(int y=0;y<400;y+=10)for(int x=0;x<400;x+=10){var tile=new Rectangle{Width=10,Height=10,Fill=new SolidColorBrush(Color.FromRgb((byte)(x%240),(byte)(y%240),(byte)((x+y)%240)))};Canvas.SetLeft(tile,x);Canvas.SetTop(tile,y);scene.Children.Add(tile);}
  if(args.Contains("--overflow")){var overflow=new Rectangle{Width=400,Height=160,Fill=Brushes.Red};Canvas.SetTop(overflow,400);scene.Children.Add(overflow);}var clipped=new Canvas{Width=400,Height=400,ClipToBounds=true};var children=scene.Children.Cast<UIElement>().ToArray();scene.Children.Clear();foreach(var child in children)clipped.Children.Add(child);scene.Children.Add(clipped);var window=new Window{Content=scene,Width=400,Height=400,WindowStyle=WindowStyle.None,ShowInTaskbar=false,Topmost=true,ShowActivated=true,Left=40,Top=40,Title="SteamBoy rendering check"};
  window.Loaded+=(_,_)=>{var handle=new System.Windows.Interop.WindowInteropHelper(window).Handle;ShowWindow(handle,5);SetWindowPos(handle,new IntPtr(-1),0,0,0,0,0x43);window.Activate();};byte[] Capture(string name){scene.UpdateLayout();var bitmap=new RenderTargetBitmap(400,400,96,96,PixelFormats.Pbgra32);bitmap.Render(scene);
   if(args.Contains("--gpu")){
    var origin=scene.PointToScreen(new Point());using(var capture=new System.Drawing.Bitmap(400,400,System.Drawing.Imaging.PixelFormat.Format32bppArgb)){
          var dpi=VisualTreeHelper.GetDpi(scene);
     using(var native=new System.Drawing.Bitmap((int)Math.Round(400*dpi.DpiScaleX),(int)Math.Round(400*dpi.DpiScaleY),System.Drawing.Imaging.PixelFormat.Format32bppArgb)){
      using(var graphics=System.Drawing.Graphics.FromImage(native))graphics.CopyFromScreen((int)origin.X,(int)origin.Y,0,0,native.Size);
      using(var graphics=System.Drawing.Graphics.FromImage(capture)){graphics.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;graphics.PixelOffsetMode=System.Drawing.Drawing2D.PixelOffsetMode.Half;graphics.DrawImage(native,new System.Drawing.Rectangle(0,0,400,400));}
     }
     var locked=capture.LockBits(new System.Drawing.Rectangle(0,0,400,400),System.Drawing.Imaging.ImageLockMode.ReadOnly,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
     var pixels=new byte[400*400*4];System.Runtime.InteropServices.Marshal.Copy(locked.Scan0,pixels,0,pixels.Length);capture.UnlockBits(locked);
     capture.Save(".build/rendering-smoke/ripple-live-"+name+".png",System.Drawing.Imaging.ImageFormat.Png);return pixels;
    }
   }
   var bytes=new byte[400*400*4];bitmap.CopyPixels(bytes,1600,0);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));using(var file=System.IO.File.Create(".build/rendering-smoke/ripple-"+name+".png"))png.Save(file);return bytes;}
  var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(350)};byte[]? before=null;
  timer.Tick+=(_,_)=>{try {if(before is null){before=Capture("before");var type=typeof(Settings).Assembly.GetType("FakeSteam.Presentation.LiquidEffect")!;var effect=(Effect)Activator.CreateInstance(type,true)!;foreach(var pair in new (string,object)[]{("Center",new Point(.25,.5)),("Size",new Point(.25,discMode?.25:.1)),("CartridgeBounds",new System.Windows.Media.Media3D.Point4D(.1,.05,.5,.95)),("Strength",1d),("Progress",.4d),("Disc",discMode?1d:0d),("DiscOutlineRadius",1.15d),("SelectionBounds",new System.Windows.Media.Media3D.Point4D(.6,.2,.9,.7))})type.GetProperty(pair.Item1)!.SetValue(effect,pair.Item2);   var mask=new DrawingGroup();mask.Children.Add(new GeometryDrawing(Brushes.Transparent,null,new RectangleGeometry(new Rect(0,0,1,1))));
   mask.Children.Add(new GeometryDrawing(Brushes.White,null,new EllipseGeometry(new Point(.25,.38),.10,.10)));
   mask.Children.Add(new GeometryDrawing(null,new Pen(new SolidColorBrush(Colors.White){Opacity=.2},.008),new EllipseGeometry(new Point(.25,.38),.115,.115)));
   var maskVisual=new DrawingVisual();using(var dc=maskVisual.RenderOpen())dc.DrawDrawing(mask); type.GetProperty("Protection")!.SetValue(effect,new VisualBrush(maskVisual){ViewboxUnits=BrushMappingMode.Absolute,Viewbox=new Rect(0,0,1,1),Stretch=Stretch.Fill});
   scene.Effect=effect;return;}
   var after=Capture("after");int above=0,below=0,formerMask=0,body=0,selector=0,box=0;for(int y=0;y<400;y++)for(int x=0;x<400;x++){var p=(y*400+x)*4;bool changed=false;for(int c=0;c<4;c++)changed|=before[p+c]!=after[p+c];if(changed){var centerY=discMode?200:152;var radius=Math.Sqrt((x+.5-100)*(x+.5-100)+(y+.5-centerY)*(y+.5-centerY));if(radius<(discMode?95:34))body++;if(radius>=(discMode?107:45)&&radius<=(discMode?110:47))selector++;if(x>245&&x<355&&y>85&&y<275)box++;if(y<200)above++;else{below++;if(x>=40&&x<200)formerMask++;}}}
   Console.WriteLine($"Shader pixel differences: above={above}, reflection={below}, formerly masked region={formerMask}");if(above<100||below<100||formerMask<50||body!=0||selector!=0||box!=0)throw new Exception($"Scene ripple check failed: body={body}, selector={selector}, box={box}");Console.WriteLine("PASS scene-wide ripples preserve the exact artwork silhouette and selector");timer.Stop();window.Close();
  }catch(Exception e){Console.Error.WriteLine(e);Environment.ExitCode=1;timer.Stop();window.Close();}};timer.Start();app.Run(window);
 }
}

