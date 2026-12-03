using System.IO;
using System.Reflection;
using Expression=System.Linq.Expressions.Expression;
using System.Net;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FakeSteam;
using FakeSteam.Steam;
using FakeSteam.Presentation;
class Check
{
 const BindingFlags Flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
 static readonly Assembly Assembly=typeof(Settings).Assembly;
 static object? Call(object target,string method,params object?[] args)=>target.GetType().GetMethod(method,Flags)!.Invoke(target,args);
 static void Set(object target,string property,object value)=>target.GetType().GetProperty(property,Flags)!.SetValue(target,value);
 static Type Type(string name)=>Assembly.GetType("FakeSteam.Presentation."+name)!;
 static object Case(string title,BitmapSource? image,bool square=false)=>Type("GameCase").GetMethod("Create",Flags)!.Invoke(null,new object?[]{title,image,null,.22,square,0,false,false,square?"":"switch",null,false,null,null,false,default(SpineAlignment),false,0,false})!;
 static FrameworkElement Element(object visual)=>(FrameworkElement)visual.GetType().GetProperty("Element")!.GetValue(visual)!;
 static void Pose(object visual,double angle,bool selected)=>((Action<double,bool,bool>)visual.GetType().GetProperty("Pose")!.GetValue(visual)!)(angle,selected,false);
 static Delegate Factory(Func<int,object> make){var p=Expression.Parameter(typeof(int));return Expression.Lambda(typeof(Func<,>).MakeGenericType(typeof(int),Type("CarouselVisual")),Expression.Convert(Expression.Invoke(Expression.Constant(make),p),Type("CarouselVisual")),p).Compile();}
 [STAThread]static void Main(string[] args){try{Run(args);}catch(Exception e){Console.Error.WriteLine(e);Environment.ExitCode=1;}}
 static void Run(string[] args){
 var self=args.Contains("--self-test");if(self){SelfTest();return;}
 var accept=args.Contains("--accept");var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
 var fixture=Path.GetFullPath(".build/visual-regression-fixture");var runtime=Path.Combine(fixture,"library-data","runtime");Directory.CreateDirectory(runtime);
 var user=Path.Combine(fixture,"user");var grid=Path.Combine(user,"config","grid");Directory.CreateDirectory(grid);
 var games=Enumerable.Range(1,8).Select(i=>new Game("fixture:"+i,new[]{"Amber Harbor","Blue Summit","Clockwork Garden","Distant Stars","Emerald Valley","Forest Road","Golden Coast","Hidden Temple"}[i-1],(uint)(900000+i),(uint)(900000+i),true)).ToArray();
 for(var i=0;i<games.Length;i++){Pattern(Path.Combine(grid,games[i].ArtworkId+"p.png"),600,900,i,games[i].Name);Pattern(Path.Combine(grid,games[i].ArtworkId+".png"),600,338,i,games[i].Name);}
 var collections=new[]{new SteamCollection("fixture-gba","GBA",games),new SteamCollection("fixture-pokemon","Pokémon",games),new SteamCollection("fixture-adventure","Adventure",games)};
 var library=new SteamLibrary(null,[],games,user) with{Recent=games,Collections=collections};
 var settings=Settings.Load(Path.Combine(runtime,"launcher.json")) with{ThemePath=Path.GetFullPath("assets/SteamTheme"),Input="keyboard",AnimateWallpaper=false};
 var theme=new ThemeAssets(settings,library,new LauncherLog(Path.Combine(runtime,"visual.log")));
 var baselines=Path.GetFullPath("tests/visual-baselines");var output=Path.GetFullPath(".build/visual-regression");Directory.CreateDirectory(baselines);Directory.CreateDirectory(output);
 var reports=new List<string>();var failures=0;
 var pulse=new Window{Width=2,Height=2,Left=-10000,Top=-10000,WindowStyle=WindowStyle.None,ShowInTaskbar=false,ShowActivated=false};pulse.Show();
 foreach(var size in new[]{(1920,1080),(2560,1440),(3440,1440)})foreach(var name in new[]{"standard","xmb","blades","adventure"}){
   var panel=Scene(name,size.Item1,size.Item2,games,collections,theme);Capture(name+"-"+size.Item1+"x"+size.Item2,panel,size.Item1,size.Item2);
 }
 foreach(var name in new[]{"PS5","Non Steam","Unassigned"}){var group=new[]{new SteamCollection("disc-"+name,name,games)};var media=Type("CartridgeVisual").GetMethod("Create",Flags)!.Invoke(null,new object[]{games[0],theme,group})!;((Action<bool>)media.GetType().GetProperty("SetOutline")!.GetValue(media)!)(true);var panel=new Grid{Background=Brushes.DarkSlateGray,Children={new Viewbox{Child=Element(media)}}};Capture("disc-"+name.Replace(" ","-"),panel,600,720);}
 foreach(var name in new[]{"DS","Pokémon","Resident Evil"}){var c=new SteamCollection(name,name,games);var media=Case(name,theme.CollectionImage(c),true);var element=Element(media);element.Width=440;element.Height=480;Pose(media,0,true);Capture("selector-"+name,new Grid{Background=Brushes.DarkSlateGray,Children={element}},600,600);}
 var html="<!doctype html><meta charset='utf-8'><title>SteamBoy visual regression</title><style>body{background:#15202b;color:#eee;font:16px Segoe UI;padding:24px}section{margin:24px 0}img{max-width:31%;vertical-align:top;margin:4px}a{color:#8dd7ff}</style><h1>SteamBoy visual comparisons</h1><p>"+(accept?"Baselines accepted after review.":failures+" comparison(s) failed.")+"</p>"+string.Join("",reports);
 File.WriteAllText(Path.Combine(output,"report.html"),html);Console.WriteLine("REPORT "+Path.Combine(output,"report.html"));if(failures>0)Environment.ExitCode=1;pulse.Close();app.Shutdown();
 void Capture(string name,FrameworkElement panel,int width,int height){
   panel.Width=width;panel.Height=height;TextOptions.SetTextFormattingMode(panel,TextFormattingMode.Display);
   panel.Measure(new Size(width,height));panel.Arrange(new Rect(0,0,width,height));panel.UpdateLayout();
   void Lifecycle(DependencyObject node,RoutedEvent routed){if(node is FrameworkElement item)item.RaiseEvent(new RoutedEventArgs(routed,item));for(var i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)Lifecycle(VisualTreeHelper.GetChild(node,i),routed);}
   Lifecycle(panel,FrameworkElement.LoadedEvent);Pump();panel.UpdateLayout();Pump();
   var image=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);image.Render(panel);image.Freeze();Lifecycle(panel,FrameworkElement.UnloadedEvent);
   var current=Path.Combine(output,name+".png");Save(image,current);var baseline=Path.Combine(baselines,name+".png");string status;
   if(accept){File.Copy(current,baseline,true);status="ACCEPTED";}
   else if(!File.Exists(baseline)){failures++;status="MISSING BASELINE";}
   else{var reference=BitmapFrame.Create(new Uri(baseline),BitmapCreateOptions.None,BitmapCacheOption.OnLoad);var result=Compare(reference,image);status=result.Passed?"PASS":"FAIL";if(!result.Passed)failures++;status+=$" · {result.Changed} changed pixels · worst tile {result.WorstTile:P1}";Save(result.Difference,Path.Combine(output,name+"-diff.png"));}
   Console.WriteLine(status+" "+name);reports.Add("<section><h2>"+WebUtility.HtmlEncode(name)+"</h2><p>"+WebUtility.HtmlEncode(status)+"</p><img src='"+new Uri(baseline).AbsoluteUri+"' title='Baseline'><img src='"+new Uri(current).AbsoluteUri+"' title='Current'>"+(!accept?"<img src='"+new Uri(Path.Combine(output,name+"-diff.png")).AbsoluteUri+"' title='Difference'>":"")+"</section>");
 }
 }
 static FrameworkElement Scene(string name,int width,int height,Game[] games,SteamCollection[] collections,ThemeAssets theme){
   var root=new Grid{Background=new LinearGradientBrush(Color.FromRgb(14,32,58),Color.FromRgb(28,81,103),35)};
   Func<Game,GameMetadata?> metadata=g=>new("Fixture console","2001-01-01","Adventure","Fixture studio",null,"A fixed synopsis for deterministic layout and typography checks.");
   if(name=="xmb"){var menu=new XmbMenu();root.Children.Add(menu);menu.Update(theme,collections.Where(c => c.Id == "fixture-gba").ToArray(),games,0,1,null,null,false,metadata);return root;}
   if(name=="blades"){var menu=new BladesMenu();root.Children.Add(menu);var type=Type("BladeTile");var items=Array.CreateInstance(type,games.Length-1);for(var i=1;i<games.Length;i++)items.SetValue(Activator.CreateInstance(type,games[i].Name,theme.SteamArt(games[i],SteamArtworkSlot.Poster),null,null,null),i-1);var featured=Activator.CreateInstance(type,games[0].Name,theme.SteamArt(games[0],SteamArtworkSlot.Poster),null,null,null);Call(menu,"Update",theme,1,2,"home",items,featured,"Fixture account",null,"Play",false,false);return root;}
   if(name=="adventure"){var item=Type("MediaItem");var arrayType=item.MakeArrayType();var from=typeof(Task).GetMethod("FromResult")!.MakeGenericMethod(arrayType);var p=Expression.Parameter(typeof(Game));var media=Expression.Lambda(typeof(Func<,>).MakeGenericType(typeof(Game),typeof(Task<>).MakeGenericType(arrayType)),Expression.Call(from,Expression.Constant(Array.CreateInstance(item,0),arrayType)),p).Compile();var world=(FrameworkElement)Activator.CreateInstance(Type("AdventureWorld"),Flags,null,new object[]{games,collections,theme,metadata,media,new Action<Game>(_=>{})},null)!;Set(world,"Paused",true);Set(world,"HD2D",false);root.Children.Add(world);return root;}
   var canvas=new Canvas();root.Children.Add(canvas);var title=new TextBlock{Text=games[1].Name,FontFamily=new FontFamily("Segoe UI Light"),FontSize=height*.065,Foreground=Brushes.White};Canvas.SetLeft(title,38);Canvas.SetTop(title,height*.18);canvas.Children.Add(title);
   var row=(FrameworkElement)Activator.CreateInstance(Type("CarouselRow"),true)!;row.Width=width;row.Height=height*.58;Set(row,"SpacingFactor",.69);Call(row,"SetItems",games.Length,false,Factory(i=>Case(games[i].Name,theme.BoxImage(theme.SteamArt(games[i],SteamArtworkSlot.Poster),600))),new Func<int,string>(i=>games[i].Name),new Action<int>(_=>{}),false,null,0d);Canvas.SetTop(row,height*.34);canvas.Children.Add(row);Call(row,"Select",1,true,false);return root;
 }
 static void Pump(){var frame=new DispatcherFrame();var timer=new DispatcherTimer(DispatcherPriority.Render){Interval=TimeSpan.FromMilliseconds(90)};timer.Tick+=(_,_)=>{timer.Stop();frame.Continue=false;};timer.Start();Dispatcher.PushFrame(frame);}
 static void Pattern(string path,int w,int h,int index,string title){var v=new DrawingVisual();using(var dc=v.RenderOpen()){dc.DrawRectangle(new SolidColorBrush(Color.FromRgb((byte)(40+index*20),(byte)(80+index*13),(byte)(180-index*12))),null,new Rect(0,0,w,h));dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(80,255,255,255)),null,Geometry.Parse($"M 0,{h} L {w},0 L {w},{h} Z"));dc.DrawText(new FormattedText(title,System.Globalization.CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface("Segoe UI"),42,Brushes.White,1){MaxTextWidth=w-60},new Point(30,40));}var bitmap=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);bitmap.Render(v);Save(bitmap,path);}
 static void Save(BitmapSource image,string path){var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));using var file=File.Create(path);encoder.Save(file);}
 record Result(bool Passed,int Changed,double WorstTile,BitmapSource Difference);
 static Result Compare(BitmapSource baseline,BitmapSource current){
   if(baseline.PixelWidth!=current.PixelWidth||baseline.PixelHeight!=current.PixelHeight)return new(false,int.MaxValue,1,current);
   var width=current.PixelWidth;var height=current.PixelHeight;var a=new byte[width*height*4];var b=new byte[a.Length];new FormatConvertedBitmap(baseline,PixelFormats.Bgra32,null,0).CopyPixels(a,width*4,0);new FormatConvertedBitmap(current,PixelFormats.Bgra32,null,0).CopyPixels(b,width*4,0);
   var columns=(width+31)/32;var tiles=new int[columns*((height+31)/32)];var changed=0;
   for(var y=0;y<height;y++)for(var x=0;x<width;x++){var i=(y*width+x)*4;var delta=Math.Max(Math.Max(Math.Abs(a[i]-b[i]),Math.Abs(a[i+1]-b[i+1])),Math.Max(Math.Abs(a[i+2]-b[i+2]),Math.Abs(a[i+3]-b[i+3])));if(delta>24){changed++;tiles[(y/32)*columns+x/32]++;b[i]=32;b[i+1]=32;b[i+2]=255;}else{b[i]/=3;b[i+1]/=3;b[i+2]/=3;}b[i+3]=255;}
   var worst=tiles.Max()/1024d;var diff=BitmapSource.Create(width,height,96,96,PixelFormats.Bgra32,null,b,width*4);diff.Freeze();return new(changed<=width*height*.001&&worst<.03,changed,worst,diff);
 }
 static void SelfTest(){var a=new byte[512*512*4];for(var i=3;i<a.Length;i+=4)a[i]=255;var baseline=BitmapSource.Create(512,512,96,96,PixelFormats.Bgra32,null,a,512*4);if(!Compare(baseline,baseline).Passed)throw new Exception("Identical image failed");for(var y=40;y<54;y++)for(var x=40;x<44;x++){var i=(y*512+x)*4;a[i]=a[i+1]=a[i+2]=255;}var changed=BitmapSource.Create(512,512,96,96,PixelFormats.Bgra32,null,a,512*4);if(Compare(baseline,changed).Passed)throw new Exception("Localized selector tick was not detected");Console.WriteLine("PASS identical screenshots pass and a localized selector tick fails");}
}
