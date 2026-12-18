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
 Pattern(Path.Combine(grid,games[1].ArtworkId+"_icon.png"),64,64,5,"");
 var collections=new[]{new SteamCollection("fixture-gba","GBA",games),new SteamCollection("fixture-pokemon","Pokémon",games),new SteamCollection("fixture-adventure","Adventure",games)};
 var library=new SteamLibrary(null,[],games,user) with{Recent=games,Collections=collections};
 var settings=Settings.Load(Path.Combine(runtime,"launcher.json")) with{ThemePath=Path.GetFullPath("assets/SteamTheme"),Input="keyboard",AnimateWallpaper=false};
 var theme=new ThemeAssets(settings,library,new LauncherLog(Path.Combine(runtime,"visual.log")));
 var baselines=Path.GetFullPath("tests/visual-baselines");var output=Path.GetFullPath(".build/visual-regression");Directory.CreateDirectory(baselines);Directory.CreateDirectory(output);
 if(args is ["--search"])
 {
     // The offscreen fixture does not enter Application.Run. Keep async details work on WPF's UI thread.
     SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
     SearchPage(settings, library, output);
     return;
 }
 if(args is ["--adventure-towns"])
 {
     string[] names=["Orchard","Harbor","Harvest","Highlands","Blossom"];
     var all=Enumerable.Range(0,50).Select(i=>new SteamCollection("region-"+i,"Town "+i,games)).ToArray();
     var panel=(Grid)Scene("adventure",1920,1080,games,all,theme);
     var world=(FrameworkElement)panel.Children[0];
     void Field(string name,object value)=>world.GetType().GetField(name,Flags)!.SetValue(world,value);
     panel.Width=1920; panel.Height=1080;
     panel.Measure(new Size(1920,1080)); panel.Arrange(new Rect(0,0,1920,1080));
     void CaptureTown(string name)
     {
         world.InvalidateVisual(); panel.UpdateLayout(); Pump();
         var image=new RenderTargetBitmap(1920,1080,96,96,PixelFormats.Pbgra32);
         image.Render(panel);
         Save(image,Path.Combine(output,"town-"+name+".png"));
     }
     for(int region=0;region<5;region++)
     {
         int id=Enumerable.Range(1,all.Length).First(i=>(int)Call(world,"RegionFor",i)! ==region);
         Call(world,"EnterTown",id);
         Field("town",names[region]);
         Set(world,"HD2D",false);
         CaptureTown(region+"-flat");
         Set(world,"HD2D",true);
         CaptureTown(region+"-hd");
         for(int i=0;i<games.Length;i++)
         {
             var door=(Point)Call(world,"TownDoor",i)!;
             if(!(bool)Call(world,"BuildingClearsMainRoad",i)!)throw new Exception($"Street overlaps {region}/{i}");
             Call(world,"TravelTo",games[i]);
             if((Point)world.GetType().GetField("position",Flags)!.GetValue(world)! !=door+new Vector(0,.9))
                 throw new Exception("Travel point mismatch");
             for(double y=door.Y+.7;y<=12+Math.Floor(door.Y/17)*17;y+=.2)
                 if((bool)Call(world,"Blocked",new Point(door.X,y))!)throw new Exception("Obstructed driveway");
             Call(world,"MoveWorld",new Vector(0,-.7));
             if(!ReferenceEquals(world.GetType().GetField("inside",Flags)!.GetValue(world),games[i]))throw new Exception("Wrong game");
             Call(world,"LeaveInterior");
         }
         if(region==1 && (!(bool)Call(world,"Blocked",new Point(20,6))! || (bool)Call(world,"Blocked",new Point(20,12))!))
             throw new Exception("Canal or bridge collision mismatch");
         Call(world,"EnterInterior",games[0]);
         world.BeginAnimation(UIElement.OpacityProperty,null);
         Field("position",new Point(10,8)); Field("destination",new Point(10,8));
         Call(world,"Interact");
         CaptureTown(region+"-host");
         Call(world,"ResetHome");
         Call(world,"EnterTown",id);
         Field("town",names[region]);
         foreach(int count in new[]{0,1,3,4,5,6,9,10,14,19,20,36,99,250})
         {
             var sample=Enumerable.Range(0,count).Select(i=>games[i%games.Length] with { Key="sample-"+i }).ToArray();
             Field("games",sample);
             int depth=(int)world.GetType().GetProperty("BlockDepth",Flags)!.GetValue(world)!;
             int columns=(int)world.GetType().GetProperty("LotsPerRow",Flags)!.GetValue(world)!;
             if(count>=20 && (columns<=4 || depth>=17))throw new Exception("City did not densify");
             if(count<=5 && columns>3)throw new Exception("Village lots too spread out");
             if(region==1 && count>=20 && ((bool)Call(world,"Blocked",new Point(27.5,13.5))! ||
                !(bool)Call(world,"Blocked",new Point(27.5,14.5))!))throw new Exception("Bridge edge mismatch");
             for(int i=0;i<count;i++)
             {
                 var door=(Point)Call(world,"TownDoor",i)!;
                 if(!(bool)Call(world,"BuildingClearsMainRoad",i)!)
                     throw new Exception($"Street overlaps region {region}, size {count}, door {i}");
                 for(double y=door.Y+.65;y<=12+i/columns*depth;y+=.3)
                     if((bool)Call(world,"Blocked",new Point(door.X,y))!)
                         throw new Exception($"Blocked approach {region}/{count}/{i}");
                 Field("position",door+new Vector(0,.7));
                 Call(world,"MoveWorld",new Vector(0,-.45));
                 if(!ReferenceEquals(world.GetType().GetField("inside",Flags)!.GetValue(world),sample[i]))
                     throw new Exception($"Wrong doorway {region}/{count}/{i}");
                 Call(world,"LeaveInterior");
             }
             if((region==0 && count is 3 or 14 or 36) || (region==1 && count==36))
             {
                 Field("position",new Point(10,12)); Field("destination",new Point(10,12));
                 Field("cameraPosition",new Point(10,12));
                 CaptureTown(region+"-size-"+count);
             }
         }

         Call(world,"ResetHome");
         Console.WriteLine("PASS "+names[region]);
     }
     app.Shutdown();
     return;
 }
 if (args is ["--adventure-player", var first, var second])
 {
     SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
     CheckAdventurePlayer(settings,theme,games,collections,output,[first,second]);
     app.Shutdown();
     return;
 }
 CheckStandardReturn(settings, library);
 if (args is ["--standard-return"]) { app.Shutdown(); return; }
 CheckDesktopLibrary(settings, library, theme, output);
 CheckSwitchHome(settings, library, output);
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
 static void CheckAdventurePlayer(Settings settings, ThemeAssets theme, Game[] games,
     SteamCollection[] collections, string output, string[] models)
 {
     // Optional integration run with two exported profile directories. Never write to the originals.
     var temp = Directory.CreateTempSubdirectory("SteamBoy-Adventure");
     var fixture = Settings.Load(Path.Combine(temp.FullName,"launcher.json")) with
         { ThemePath = settings.ThemePath, Input = "keyboard", AnimateWallpaper = false };
     var log = new LauncherLog(Path.Combine(temp.FullName,"player.log"));
     var window = new LauncherWindow(fixture, log) { ShowActivated = false, ShowInTaskbar = false };
     try
     {
         var profiles = typeof(LauncherWindow).GetProperty("AvatarProfiles", Flags)!.GetValue(window)!;
         var first = Call(profiles,"At",0)!;
         var second = Call(profiles,"ForEditing",1)!;
         Call(profiles,"Register",second);
         var slots = new[]{first,second};
         for (int i=0;i<2;i++)
         {
             var folder = (string)Call(profiles,"DirectoryFor",slots[i])!;
             Directory.CreateDirectory(Path.Combine(folder,"horizon-avatar-sprites"));
             foreach (var file in new[]{"horizon-avatar.glb","horizon-avatar-sprites/adventure.png","horizon-avatar-sprites/index.json"})
                 File.Copy(Path.Combine(models[i],file),Path.Combine(folder,file));
             if (Type("AdventurePlayer").GetMethod("Load",Flags)!.Invoke(null,
                 [folder,Path.GetFullPath("tools/AvatarMods/GBA")]) is null)
                 throw new Exception("Failed Adventure model, renderer or sheet validation");
         }
         var panel = (Grid)Scene("adventure",1920,1080,games,collections,theme);
         var world = (FrameworkElement)panel.Children[0];
         typeof(LauncherWindow).GetField("adventure",Flags)!.SetValue(window,world);
         typeof(LauncherWindow).GetField("adventureEnabled",Flags)!.SetValue(window,true);
         object? Player() => world.GetType().GetProperty("Player",Flags)!.GetValue(world);
         object LoadPlayer()
         {
             for(int retry=0;retry<30 && Player() is null;retry++) Pump();
             return Player() ?? throw new Exception("Player not loaded");
         }
         byte[] Pixels(object player)
         {
             var data = new byte[32*16*32*4];
             for (int d=0;d<8;d++) for(int f=0;f<4;f++)
             {
                 var cell = (BitmapSource)Call(player,"Frame",d,f)!;
                 if (!cell.IsFrozen || cell.PixelWidth!=16 || cell.PixelHeight!=32)
                     throw new Exception("Invalid Adventure cell");
                 cell.CopyPixels(data,64,(4*d+f)*2048);
             }
             return data;
         }
         Call(window,"RefreshAdventurePlayer",false);
         var original = Pixels(LoadPlayer());
         panel.Width=1920; panel.Height=1080;
         panel.Measure(new Size(1920,1080)); panel.Arrange(new Rect(0,0,1920,1080)); panel.UpdateLayout();
         void CapturePlayer(string name)
         {
             world.InvalidateVisual(); panel.UpdateLayout(); Pump();
             var image = new RenderTargetBitmap(1920,1080,96,96,PixelFormats.Pbgra32);
             image.Render(panel);
             Save(image,Path.Combine(output,"adventure-player-"+name+".png"));
         }
         CapturePlayer("front");
         Set(world,"HD2D",true);
         CapturePlayer("hd");
         Call(profiles,"SetMain",second);
         Call(window,"AvatarLinksChanged");
         var alternate = Pixels(LoadPlayer());
         if (original.SequenceEqual(alternate)) throw new Exception("Main avatar did not change");
         CapturePlayer("second");
         foreach (var slot in new[]{first,second,first})
         {
             Call(profiles,"SetMain",slot);
             Call(window,"AvatarLinksChanged");
         }
         if (!original.SequenceEqual(Pixels(LoadPlayer()))) throw new Exception("Stale profile after quick switches");
         var home = (string)Call(profiles,"DirectoryFor",first)!;
         File.WriteAllText(Path.Combine(home,"horizon-avatar-sprites","adventure.png"),"broken");
         Call(window,"RefreshAdventurePlayer",false);
         Pump(); Pump();
         if (Player() is not null) throw new Exception("Invalid sprite was retained");
         CapturePlayer("fallback");
         Console.WriteLine("PASS Adventure profiles, 32 frozen frames, quick switches and fallback");
     }
     finally { window.Close(); temp.Delete(recursive: true); }
 }

 static object TestUpdate() => Activator.CreateInstance(Assembly.GetType("FakeSteam.Windows.ReleaseUpdate")!,
     new Version(9, 8, 7), new Uri("https://example.invalid/fixture.zip"), 1L, new string('0', 64))!;

 static void CheckStandardReturn(Settings settings, SteamLibrary library)
 {
   var recent = library.Recent.ToArray();
   recent[2] = recent[2] with { Name = "Clockwork Garden and the Mystery of the Vanishing Lighthouse" };
   library = library with { Recent = recent };
   var directory = Directory.CreateTempSubdirectory("SteamBoy-Standard");
   File.WriteAllText(Path.Combine(directory.FullName, "theme.json"), "\"xmb\"");
   var fixture = Settings.Load(Path.Combine(directory.FullName, "launcher.json")) with
     { ThemePath = settings.ThemePath, Input = "keyboard", AnimateWallpaper = false };
   var log = new LauncherLog(Path.Combine(directory.FullName, "standard.log"));
   var window = new LauncherWindow(fixture, log)
     { ShowActivated = false, ShowInTaskbar = false, Width = 1920, Height = 1080, Opacity = 0 };
   void Field(string name, object value) => typeof(LauncherWindow).GetField(name, Flags)!.SetValue(window, value);
   void Press(string button) => Call(window, "Execute", Enum.Parse(Assembly.GetType("FakeSteam.Windows.PadAction")!, button));
   try
   {
     Field("initialized", true);
     Field("ExitResident", true);
     Field("library", library);
     Field("theme", new ThemeAssets(fixture, library, log));
     Field("startupComplete", true);
     Call(window, "ResetRecent", library.Recent[1].Key);
     window.Show();
     typeof(LauncherWindow).GetMethod("Render", Flags, [typeof(bool)])!.Invoke(window, [false]);
     Pump();
     var settingsPanel = (FrameworkElement)window.FindName("SettingsPanel");
     var change = window.Dispatcher.InvokeAsync(() =>
     {
       Press("Settings");
       if (!settingsPanel.IsVisible) throw new Exception("XMB settings did not open.");
       ((ComboBox)window.FindName("ThemePicker")).SelectedIndex = 0;
       Press("Settings");
     });
     change.Wait();
     change.Task.GetAwaiter().GetResult();
     Pump();
     var scroll = (ScrollViewer)window.FindName("HomeScroll");
     var cases = (Panel)window.FindName("Cases");
     var page = (FrameworkElement)window.FindName("RecentPage");
     var top = page.TranslatePoint(new Point(), scroll).Y;
     if (Math.Abs(top) > 1)
       throw new Exception($"Recents is {top} pixels from the viewport top after closing settings.");
     for (var i = 0; i < 25 && ((Rect)Call(cases, "SelectionBounds", 1, scroll)!).IsEmpty; i++) Pump();
     var cover = (Rect)Call(cases, "SelectionBounds", 1, scroll)!;
     if (settingsPanel.IsVisible || !cases.IsVisible || cover.IsEmpty || cover.Top < 0 || cover.Bottom > scroll.ViewportHeight)
       throw new Exception($"Recents missing on return from XMB settings. Cover {cover}, viewport {scroll.ViewportHeight}, offset {scroll.VerticalOffset}.");
     Console.WriteLine("PASS returning from XMB settings shows the selected Recent cover");

     var glass = (Border)window.FindName("HomeTitleGlass");
     var title = (TextBlock)window.FindName("GameTitle");
     var host = (FrameworkElement)window.FindName("HomeTitleHost");
     if (SystemParameters.ClientAreaAnimation)
     {
       var shape = (RectangleGeometry)window.FindName("HomeTitleShape");
       var previous = (Image)window.FindName("PreviousHomeTitle");
       var start = shape.Rect;
       var rowHeight = cases.Height;
       Call(window, "StepHorizontal", 1);
       window.UpdateLayout();
       if (previous.Source is not DrawingImage { Drawing: DrawingGroup { Children.Count: > 1 } } ||
           glass.Opacity != 0 || shape.Rect != start)
         throw new Exception("The previous title disappeared before the first animation frame.");
       if (glass.ActualHeight >= start.Height || cases.Height != rowHeight)
         throw new Exception("A shorter title panel should leave the moving row at its original height.");
       Call(window, "RenderTitleTransition", TimeSpan.Zero);
       Call(window, "RenderTitleTransition", TimeSpan.FromMilliseconds(70));
       var middle = shape.Rect;
       if (glass.Opacity <= 0 || glass.Opacity >= 1 || Math.Abs(glass.Opacity + previous.Opacity - 1) > .001 ||
           middle.Width <= start.Width || middle.Width >= glass.ActualWidth - 1 ||
           middle.Height >= start.Height || middle.Height <= glass.ActualHeight - 1)
         throw new Exception($"Title did not crossfade and grow: {start} -> {middle} -> {glass.RenderSize}.");
       Call(window, "StepHorizontal", -1);
       window.UpdateLayout();
       if (shape.Rect != middle) throw new Exception("Reversing jumped to the previous target size.");
       Call(window, "RenderTitleTransition", TimeSpan.Zero);
       Call(window, "RenderTitleTransition", TimeSpan.FromMilliseconds(300));
       if (shape.Rect != start || previous.Source is not null || glass.Opacity != 1 || title.Text != library.Recent[1].Name)
         throw new Exception("Rapid reversal left a stale title or glass size.");
       Console.WriteLine("PASS Standard title crossfades, resizes, and reverses from its displayed size");
     }
     foreach (var width in new[] { 3440, 1920, 1280 })
     {
       window.Width = width;
       foreach (var name in new[] { "The Legend of Zelda: Tears of the Kingdom", "Mario" })
       {
         title.Text = name;
         window.UpdateLayout();
         var bounds = title.TransformToAncestor(glass).TransformBounds(new Rect(title.RenderSize));
         var available = Math.Min(host.ActualWidth, 2015) - glass.Padding.Left - glass.Padding.Right
             - glass.BorderThickness.Left - glass.BorderThickness.Right;
         // Rounding a scaled line's height to a whole pixel can shift its width by several pixels.
         if (title.TextTrimming != TextTrimming.None || title.TextWrapping != TextWrapping.NoWrap ||
             Math.Abs(bounds.Width - Math.Min(title.ActualWidth, available)) > available * .01 ||
             bounds.Right > glass.ActualWidth - glass.Padding.Right || bounds.Height <= 0)
           throw new Exception($"Title failed to fit at {width}: {name}, bounds {bounds}, glass {glass.ActualWidth}.");
       }
     }
     Console.WriteLine("PASS Standard fits long titles and restores short titles at full size");

     var game = recent[0] with { Name = "Luigi's Mansion" };
     const string intro = "Luigi's Mansion pits you as Luigi, Mario's forgotten brother.";
     var description = (TextBlock)window.FindName("Description");
     foreach (var gap in new[] { "\n\n", "\r\n\r\n" })
     {
       fixture.Games[game.Key] = new GameSettings
       {
         Platform = "Nintendo GameCube", ReleaseDate = "2001-09-14", Genre = "Adventure",
         Description = intro + gap + string.Concat(Enumerable.Repeat("A longer paragraph beyond the preview. ", 8))
       };
       Call(window, "ShowMetadata", game, null);
       window.UpdateLayout();
       var preview = glass.RenderSize;
       description.Text = intro;
       window.UpdateLayout();
       if (preview != glass.RenderSize || preview.Width >= description.MaxWidth)
         throw new Exception($"Hidden paragraphs stretched the Standard panel to {preview}, expected {glass.RenderSize}.");
     }
     Console.WriteLine($"PASS Standard fits the visible opening paragraph ({glass.RenderSize})");

     // Dense cover spacing plus both leading items used to leave a visible hole
     // where the row discarded an item two slots before the nominal first slot.
     Set(cases, "PrepareEnteringTile", null!);
     var featured = Type("CartridgeVisual").GetMethod("Create", Flags)!.Invoke(null,
       [library.Recent[0], typeof(LauncherWindow).GetField("theme", Flags)!.GetValue(window), library.Collections]);
     Call(cases, "SetItems", 60, false, Factory(i => Case($"Case {i}", null)),
       new Func<int,string>(i => $"Case {i}"), new Action<int>(_ => {}), false, featured, .22);
     Call(cases, "SetStandingAvatar", Activator.CreateInstance(Type("HomeAvatarFigure"), true)!);
     Call(cases, "SetAppearance", true, false, .6);
     foreach (var width in new[] { 1920, 3440 })
     {
       window.Width = width;
       window.UpdateLayout();
       foreach (var index in new[] { 20, 21, 20, 19 })
       {
         Call(cases, "Select", index, true, false);
         window.UpdateLayout();
         var bounds = Enumerable.Range(0, 60).Select(i => (Rect)Call(cases, "CoverBounds", i, scroll)!)
           .Where(b => !b.IsEmpty).ToArray();
         if (!bounds.Any(b => b.Left < 0 && b.Right > 0) ||
             !bounds.Any(b => b.Left < scroll.ViewportWidth && b.Right > scroll.ViewportWidth) ||
             !bounds.Any(b => b.Right < 0) || !bounds.Any(b => b.Left > scroll.ViewportWidth))
           throw new Exception($"Missing Standard edge cover or spare at {width}, index {index}.");
       }
     }
     Console.WriteLine("PASS Standard keeps covers and offscreen neighbours on both edges at 1920 and 3440");
   }
   finally { window.Close(); directory.Delete(recursive: true); }
 }

 static void CheckSwitchHome(Settings settings, SteamLibrary library, string output)
 {
   var directory = Path.Combine(settings.BaseDirectory, $"switch-{Path.GetRandomFileName()}");
   var steamRoot = Path.Combine(directory, "steam");
   Directory.CreateDirectory(Path.Combine(steamRoot, "config", "avatarcache"));
   const string account = "76561197960265729";
   File.WriteAllText(Path.Combine(steamRoot, "config", "loginusers.vdf"),
     $"\"users\" {{ \"{account}\" {{ \"PersonaName\" \"Fixture Steam Profile\" \"MostRecent\" \"1\" }} }}");
   Pattern(Path.Combine(steamRoot, "config", "avatarcache", account + ".png"), 184, 184, 5, "");
   library = library with { Root = steamRoot };
   Directory.CreateDirectory(directory);
   var fixture = Settings.Load(Path.Combine(directory, "launcher.json")) with
     { ThemePath = settings.ThemePath, Input = "keyboard", AnimateWallpaper = false };
   var log = new LauncherLog(Path.Combine(directory, "switch.log"));
   var theme = new ThemeAssets(fixture, library, log);
   var window = new LauncherWindow(fixture, log)
     { ShowActivated = false, ShowInTaskbar = false, Width = 1280, Height = 720, Opacity = 0 };
   void Field(string name, object value) => typeof(LauncherWindow).GetField(name, Flags)!.SetValue(window, value);
   var action = Assembly.GetType("FakeSteam.Windows.PadAction")!;
   void Press(string button) => Call(window, "Execute", Enum.Parse(action, button));
   var decode = Assembly.GetType("FakeSteam.Windows.Gamepad")!.GetMethod("ButtonAction", Flags)!;
   void PressPad(ushort mask) => Call(window, "ExecuteInput", decode.Invoke(null, [mask]), true, false);
   void CheckAvatarShortcut()
   {
     var opened = false;
     window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
     {
       var dialog = window.OwnedWindows.OfType<Window>().FirstOrDefault();
       opened = dialog?.GetType().Name == "HorizonAvatarEditor";
       dialog?.Close();
     }));
     PressPad(0x8000);
     if (!opened) throw new InvalidOperationException("Y should open the avatar editor directly.");
     Pump();
   }
   Field("initialized", true);
   Field("ExitResident", true);
   Field("library", library);
   Field("recent", library.Recent);
   Field("theme", theme);
   try
   {
     window.Show();
     Field("startupComplete", true);
     Call(window, "ApplyTheme", 5);
     Pump();
     var view = (SwitchMenu)window.FindName("SwitchView");
     var covers = (Dictionary<int, Border>)typeof(SwitchMenu).GetField("covers", Flags)!.GetValue(view)!;
     var picker = (ComboBox)window.FindName("SwitchCoverPicker");
     bool Square(int index) => covers[index].Height == covers[index].Width;
     BitmapSource CoverImage(int index) => (BitmapSource)((Image)((Border)((Button)covers[index].Child).Content).Child).Source;
     string[] Tabs() => ((Array)typeof(SwitchMenu).GetField("tabs", Flags)!.GetValue(view)!).Cast<object>()
       .Select(tab => (string)tab.GetType().GetProperty("Title")!.GetValue(tab)!).ToArray();
     string CurrentTab() => Tabs()[(int)typeof(SwitchMenu).GetField("activeTab", Flags)!.GetValue(view)!];
     Game? Selected() => typeof(LauncherWindow).GetProperty("SwitchSelected", Flags)!.GetValue(window) as Game;
     var circles = (List<Border>)typeof(SwitchMenu).GetField("circles", Flags)!.GetValue(view)!;
     Color[] CircleColors() => circles
       .Select(circle => ((SolidColorBrush)((Border)((Button)circle.Child).Content).Background).Color).ToArray();
     var category = (TextBlock)typeof(SwitchMenu).GetField("category", Flags)!.GetValue(view)!;
     void CheckCategoryLabel()
     {
       var active = (int)typeof(SwitchMenu).GetField("activeTab", Flags)!.GetValue(view)!;
       var circle = circles[active];
       if (category.Text != CurrentTab() || circle.Visibility != Visibility.Visible ||
           Math.Abs(Canvas.GetLeft(category) + category.Width / 2 - (Canvas.GetLeft(circle) + circle.Width / 2)) > .5 ||
           Canvas.GetTop(category) <= Canvas.GetTop(circle) + circle.Height)
         throw new InvalidOperationException("The active category label is not centered below its button.");
     }
     CheckCategoryLabel();
     var avatar = (System.Windows.Shapes.Ellipse)typeof(SwitchMenu).GetField("profilePicture", Flags)!.GetValue(view)!;
     if (avatar.Fill is not ImageBrush || avatar.Width != avatar.Height || !Equals(avatar.ToolTip, "Fixture Steam Profile"))
       throw new InvalidOperationException("Switch did not display the cached Steam account avatar in a circle.");
     if (!view.IsVisible || !Tabs().SequenceEqual(new[] { "Recents", "GBA", "Collections", "Settings" }) ||
         Selected()?.Key != library.Games[0].Key)
       throw new InvalidOperationException("Switch did not open with the expected categories and first recent game.");
     if (picker.SelectedIndex != 1 || Square(0) || !Square(1) || covers[0].Width != covers[1].Width ||
         covers[0].Width <= 206 || circles[0].Width <= 70)
       throw new InvalidOperationException("Switch did not start with same-width squares beside the portrait selection.");
     Call(window, "OpenManagement", "images");
     var management = (ListBox)window.FindName("ManagementItems");
     management.SelectedIndex = management.Items.Count - 1;
     ((Task)Call(window, "ChooseManagement")!).GetAwaiter().GetResult();
     string[] sources = management.Items.Cast<object>()
       .Select(item => (string)item.GetType().GetProperty("Label")!.GetValue(item)!).ToArray();
     if (!sources.SequenceEqual(new[] { "Browse SteamGridDB", "Browse local files" }))
       throw new InvalidOperationException("The Square cover did not open the standard artwork sources.");
     Call(window, "CloseManagement");
     var localSquare = Path.Combine(directory, "fixture-square.png");
     Pattern(localSquare, 512, 512, 2, "Square artwork");
     var save = (Task)Call(window, "SaveSquareArtwork", library.Games[1], File.ReadAllBytes(localSquare), CancellationToken.None)!;
     while (!save.IsCompleted) Pump();
     save.GetAwaiter().GetResult();
     var reopened = new ThemeAssets(fixture, library, log);
     var saved = reopened.SteamArt(library.Games[1], SteamArtworkSlot.Square);
     if (saved is null || !File.ReadAllBytes(saved).SequenceEqual(File.ReadAllBytes(localSquare)) ||
         CoverImage(1).PixelWidth != CoverImage(1).PixelHeight)
       throw new InvalidOperationException("The square cover did not persist locally and refresh the unselected tile.");
     var offscreen = library.Games[0] with { Key = "fixture:offscreen" };
     var scanScope = library with { Games = [library.Games[1], offscreen], Recent = [], Collections = [] };
     var scan = window.Dispatcher.InvokeAsync(() =>
         (Task)Call(window, "ScanMissingSquareArtwork", scanScope, CancellationToken.None)!).Task.Unwrap();
     while (!scan.IsCompleted) Pump();
     scan.GetAwaiter().GetResult();
     var attempted = (Dictionary<string, long>)typeof(LauncherWindow).GetField("squareArtworkRetries", Flags)!.GetValue(window)!;
     if (!attempted.ContainsKey(offscreen.Key) || attempted.ContainsKey(library.Games[1].Key))
       throw new InvalidOperationException("The background scan did not check off-screen games and skip saved square covers.");
     void Snapshot(string name)
     {
       Pump();
       var scene = (FrameworkElement)window.Content;
       var bitmap = new RenderTargetBitmap((int)scene.ActualWidth, (int)scene.ActualHeight, 96, 96, PixelFormats.Pbgra32);
       bitmap.Render(scene);
       Save(bitmap, Path.Combine(output, name.StartsWith("horizon-", StringComparison.Ordinal) || name.StartsWith("update-", StringComparison.Ordinal) ? name + ".png" : $"switch-{name}.png"));
     }
     System.Windows.Shapes.Path Glyph(Button button)
     {
       button.ApplyTemplate();
       var glyph = (System.Windows.Shapes.Path)button.Template.FindName("SolidGlyph", button);
       if (!glyph.IsVisible || !Equals(glyph.Fill, button.Foreground) ||
           glyph.Data is not CombinedGeometry { GeometryCombineMode: GeometryCombineMode.Exclude } cutout ||
           cutout.GetArea() >= cutout.Geometry1.GetArea() || cutout.GetArea() < cutout.Geometry1.GetArea() * .7)
         throw new InvalidOperationException($"Switch controller prompt {button.Tag} did not use a filled shape with a transparent cutout.");
       return glyph;
     }
     PromptInput.SetKeyboard(window, false);
     Snapshot("light");
     Call(window, "HidePointer");
     var queryCursor = new System.Windows.Input.QueryCursorEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount)
       { RoutedEvent = System.Windows.Input.Mouse.QueryCursorEvent };
     window.RaiseEvent(queryCursor);
     if (!window.ForceCursor || !queryCursor.Handled || queryCursor.Cursor != System.Windows.Input.Cursors.None)
       throw new InvalidOperationException("The launcher did not suppress a cursor query after hiding the pointer.");
     var playPrompt = (Button)window.FindName("PlayButton");
     var railNext = (Button)typeof(SwitchMenu).GetField("nextTab", Flags)!.GetValue(view)!;
     var railPrevious = (Button)typeof(SwitchMenu).GetField("previousTab", Flags)!.GetValue(view)!;
     var lightGlyph = Glyph(playPrompt);
     var lightFill = ((SolidColorBrush)lightGlyph.Fill).Color;
     Glyph(railNext);
     if (railPrevious.IsEnabled || !railNext.IsEnabled ||
         new[] { "SteamButton", "SettingsButton", "XButton" }.Any(name => !((Button)window.FindName(name)).IsVisible) ||
         new[] { "PreviousCollectionButton", "NextCollectionButton" }
             .Any(name => ((Button)window.FindName(name)).IsVisible))
       throw new InvalidOperationException("Switch did not put shoulder navigation beside the categories and simplify the footer.");
     var clock = (TextBlock)typeof(SwitchMenu).GetField("clock", Flags)!.GetValue(view)!;
     var network = (System.Windows.Shapes.Path)typeof(SwitchMenu).GetField("network", Flags)!.GetValue(view)!;
     if (!clock.IsVisible || !DateTime.TryParse(clock.Text, out _) || !network.IsVisible || network.Data is null || network.ToolTip is null)
       throw new InvalidOperationException("Switch did not display the clock and network indicator.");
     PromptInput.SetKeyboard(window, true);
     if (lightGlyph.IsVisible) throw new InvalidOperationException("Switch showed controller glyphs while using keyboard prompts.");
     PromptInput.SetKeyboard(window, false);
     var lightCircles = CircleColors();
     Press("Next");
     if (Selected()?.Key != library.Games[1].Key || !Square(0) || Square(1) || CoverImage(1).PixelWidth >= CoverImage(1).PixelHeight)
       throw new InvalidOperationException("Switch did not switch to the portrait art when selecting a game.");
     Press("Details");
     if (CurrentTab() != "GBA") throw new InvalidOperationException("RB did not move to the console tab.");
     CheckCategoryLabel();
     Press("AddTrailer");
     if (CurrentTab() != "Recents" || Selected()?.Key != library.Games[1].Key)
       throw new InvalidOperationException("LB did not restore the previously highlighted recent game.");
     Press("Details");
     Press("Details");
     if (CurrentTab() != "Collections") throw new InvalidOperationException("Collections did not follow the console tabs.");
     Press("Play");
     if (Selected() is null) throw new InvalidOperationException("Opening a collection did not show its games.");
     Press("Exit");
     if (Selected() is not null || CurrentTab() != "Collections")
       throw new InvalidOperationException("Back did not return to the collections list.");
     Press("Details");
     Press("Play");
     Pump();
     var settingsPanel = (Border)window.FindName("SettingsPanel");
     var dark = (CheckBox)window.FindName("SwitchDarkCheck");
     if (CurrentTab() != "Settings" || !settingsPanel.IsVisible || !dark.IsVisible || dark.IsChecked != false)
       throw new InvalidOperationException($"Expected Settings with light mode by default. Tab={CurrentTab()}, panel={settingsPanel.IsVisible}, toggle={dark.IsVisible}, dark={dark.IsChecked}.");
     if (((SolidColorBrush)settingsPanel.Background).Color != Color.FromRgb(0xEE, 0xEE, 0xEF) ||
         !((TextBlock)window.FindName("SwitchSettingsIcon")).IsVisible ||
         !((TextBlock)window.FindName("DesktopSettingsCategoryTitle")).IsVisible)
       throw new InvalidOperationException("Switch settings did not display its light surface and headings.");
     Snapshot("settings-light");
     Press("Play");
     Press("Down");
     Press("Play");
     if (dark.IsChecked != true || File.ReadAllText(Path.Combine(directory, "switch-dark.json")) != "true")
       throw new InvalidOperationException("The Switch dark mode toggle did not persist.");
     if (((SolidColorBrush)settingsPanel.Background).Color != Color.FromRgb(0x25, 0x26, 0x28))
       throw new InvalidOperationException("Switch settings did not immediately follow dark mode.");
     Snapshot("settings-dark");
     dark.IsChecked = false;
     Call(window, "LoadSwitchDark");
     if (dark.IsChecked != true) throw new InvalidOperationException("The saved Switch dark mode could not be reloaded.");
     Press("Settings");
     Call(window, "SelectSwitchTab", 0);
     Snapshot("dark");
     var darkFill = ((SolidColorBrush)Glyph(playPrompt).Fill).Color;
     if (lightFill.R >= darkFill.R) throw new InvalidOperationException("Switch glyphs did not follow the light and dark palettes.");
     var darkCircles = CircleColors();
     if (darkCircles[0] != lightCircles[0] || lightCircles.Skip(1).Any(color => color != Colors.White) ||
         darkCircles.Skip(1).Any(color => color != Color.FromRgb(0x34, 0x3A, 0x44)))
       throw new InvalidOperationException("Switch did not keep Recents red and switch the other circles from white to dark gray.");
     if (!Square(0) || Square(1) || ((ScaleTransform)covers[1].RenderTransform).ScaleY <= 1 ||
         covers[1].BorderBrush == Brushes.Transparent || covers[0].BorderBrush != Brushes.Transparent)
       throw new InvalidOperationException("Switch did not keep the selected portrait and its outline.");
     void ChangeLayout(string direction)
     {
       Press("Settings");
       Press("Play");
       Press("Down");
       Press("Down");
       Press("Play");
       if (!picker.IsDropDownOpen) throw new InvalidOperationException("The controller did not open the Switch cover layout dropdown.");
       Press(direction);
       Press("Play");
       Press("Settings");
       Pump();
     }
     ChangeLayout("Up");
     if (!Square(0) || !Square(1) || CoverImage(1).PixelWidth != CoverImage(1).PixelHeight)
       throw new InvalidOperationException($"All squares did not use square art for the selected game. Picker={picker.SelectedIndex}, selected={Selected()?.Key}, square={Square(1)}.");
     Snapshot("all-squares");
     Press("Settings");
     picker.SelectedIndex = 1;
     Press("Settings");
     ChangeLayout("Down");
     if (Square(0) || Square(1) || CoverImage(1).PixelWidth >= CoverImage(1).PixelHeight)
       throw new InvalidOperationException("No squares did not keep every cover in portrait.");
     Call(window, "LoadSwitchCoverMode");
     if (picker.SelectedIndex != 2 || File.ReadAllText(Path.Combine(directory, "switch-covers.json")) != "2")
       throw new InvalidOperationException("The chosen Switch cover layout did not persist.");
     Snapshot("no-squares");
     string[] consoles = ["DS", "3DS", "NES", "SNES", "PS1", "PS2", "PS3", "PS4", "PS5", "Switch", "Switch 2",
         "Xbox", "Xbox 360", "N64", "Wii", "Wii U", "GameCube", "GBC", "Steam", "Non Steam"];
     var additional = consoles.Select(name => new SteamCollection("extra:" + name, name, library.Games));
     Field("library", library with { Collections = [.. library.Collections, .. additional] });
     Call(window, "SelectSwitchTab", int.MaxValue);
     CheckCategoryLabel();
     if (CurrentTab() != "Settings" || circles[0].Visibility != Visibility.Collapsed)
       throw new InvalidOperationException("Switch did not scroll the category rail to the last icon.");
     Console.WriteLine("PASS Switch artwork, layouts, dark mode, Steam avatar and category alignment across scrolling");
     Field("library", library);
     Call(window, "ApplyTheme", 3);
     Pump();
     var blades = (BladesMenu)window.FindName("BladesView");
     object Grid(string field) => typeof(BladesMenu).GetField(field, Flags)!.GetValue(blades)!;
     var recentsGrid = Grid("homeGrid");
     var recent = (Border)Call(recentsGrid, "ArtworkElement", 0)!;
     var recentArtwork = (BitmapSource)((Image)((Border)recent.Child).Child).Source;
     var bodies = (Array)typeof(BladesMenu).GetField("bodies", Flags)!.GetValue(blades)!;
     var home = (Canvas)bodies.GetValue(1)!;
     var featured = (Border)((DockPanel)home.Children.OfType<Border>().Single(border => Equals(border.Tag, "RaisedRecentGlass")).Child).Children[0];
     if (recent.Width != recent.Height || recentArtwork.PixelWidth != recentArtwork.PixelHeight || featured.Width >= featured.Height)
       throw new InvalidOperationException("Blades did not use saved square art beside the featured portrait.");
     Field("bladesPage", 0);
     Field("bladesInCollection", true);
     Field("bladesCollection", 0);
     Call(window, "RenderBlades", false);
     Pump();
     var gameRow = (Border)Call(Grid("collectionGrid"), "ArtworkElement", 1)!;
     var thumbnail = ((Canvas)gameRow.Child).Children.OfType<Border>().Single();
     var thumbnailArt = (BitmapSource)((Image)thumbnail.Child).Source;
     if (thumbnail.Width != thumbnail.Height || thumbnailArt.PixelWidth != thumbnailArt.PixelHeight)
       throw new InvalidOperationException("Blades collection games did not use saved square art.");
     Console.WriteLine("PASS Blades square artwork in Recents and collection games, with a featured portrait");
     Call(window, "ApplyTheme", 4);
     Pump();
     var horizon = (HorizonMenu)window.FindName("HorizonView");
     var horizonTiles = (System.Collections.IDictionary)typeof(HorizonMenu).GetField("tiles", Flags)!.GetValue(horizon)!;
     Border Face(int index) => (Border)horizonTiles[index]!.GetType().GetProperty("Face", Flags)!.GetValue(horizonTiles[index])!;
     string Title(Border face) => System.Windows.Automation.AutomationProperties.GetName(face);
     Rect Footprint(int index) => (Rect)horizonTiles[index]!.GetType().GetProperty("ProjectedBounds", Flags)!.GetValue(horizonTiles[index])!;
     var featuredFoot = Footprint(0);
     var profileFoot = Footprint(1);
     var recentsFoot = Footprint(2);
     var vanishingY = (double)typeof(HorizonMenu).GetField("VanishingY", Flags)!.GetRawConstantValue()!;
     if (Title(Face(0)) != library.Games[0].Name || Title(Face(1)) != "Fixture Steam Profile" || Title(Face(2)) != library.Games[1].Name ||
         Math.Abs(featuredFoot.Bottom - 632) > .1 ||
         !(featuredFoot.Bottom > profileFoot.Bottom && profileFoot.Bottom > recentsFoot.Bottom) ||
         Math.Abs(profileFoot.Bottom - (vanishingY + (632 - vanishingY) * .75)) > .1 ||
         Math.Abs(recentsFoot.Bottom - (vanishingY + (632 - vanishingY) * .60)) > .1)
       throw new InvalidOperationException("Horizon home did not preserve the featured tile and the upward card slope.");
     if (Face(2).Background != Brushes.Transparent || Face(2).BorderBrush != Brushes.Transparent ||
         Face(1).Background == Brushes.Transparent)
       throw new InvalidOperationException("Horizon game covers should be transparent around the art while the profile keeps its panel.");
     var wallpaperPoster = (Image)window.FindName("WallpaperPoster");
     Field("wallpaperOverride", "fixture.mp4");
     Call(window, "UpdateHorizonWallpaper");
     if (wallpaperPoster.Opacity != 1)
       throw new InvalidOperationException("Horizon should show a poster while a saved video wallpaper opens.");
     Field("wallpaperOverride", null!);
     Call(window, "UpdateHorizonWallpaper");
     var gap = (double)typeof(HorizonMenu).GetField("RowGap", Flags)!.GetRawConstantValue()!;
     for (var index = 1; horizonTiles.Contains(index); index++)
       if (Math.Abs(Footprint(index).Left - Footprint(index - 1).Right - gap) > .01)
         throw new InvalidOperationException("Horizon cards did not keep their edge-to-edge gap across different widths.");
     var counter = (TextBlock)typeof(HorizonMenu).GetField("counter", Flags)!.GetValue(horizon)!;
     var footer = (StackPanel)typeof(HorizonMenu).GetField("footer", Flags)!.GetValue(horizon)!;
     var floor = (Canvas)horizonTiles[1]!.GetType().GetProperty("Floor", Flags)!.GetValue(horizonTiles[1])!;
     if (counter.Text != $"1 of {library.Recent.Count + 3}" || floor.Children[0] is not System.Windows.Shapes.Rectangle { Fill: VisualBrush, OpacityMask: not null } ||
         floor.Children[1] is not System.Windows.Shapes.Ellipse || Canvas.GetLeft(footer) > 120 || Canvas.GetTop(footer) < 680 ||
         !footer.Children.OfType<Button>().Where(button => button.IsVisible).Select(button => button.Tag).SequenceEqual(new object[] { "A", "X", "Y", "Menu", "View" }))
       throw new InvalidOperationException("Horizon did not show its count, card reflections and shadows, and lower-left prompts.");
     Snapshot("horizon-home");
     var horizonSectionField = typeof(LauncherWindow).GetField("horizonSection", Flags)!;
     Press("Down");
     if (!Equals(horizonSectionField.GetValue(window), 2))
       throw new InvalidOperationException("Horizon Down should wrap from the bottom category to the top.");
     Press("Up");
     if (!Equals(horizonSectionField.GetValue(window), 0))
       throw new InvalidOperationException("Horizon Up should wrap from the top category to the bottom.");
     Press("Settings");
     if (!settingsPanel.IsVisible)
       throw new InvalidOperationException("Horizon View should open Settings with a game tile selected.");
     Press("Settings");
     var avatarPath = Path.Combine(directory, "avatar-fixture.png");
     var figure = new DrawingVisual();
     using (var drawing = figure.RenderOpen())
     {
       drawing.DrawEllipse(Brushes.BurlyWood, null, new Point(60, 42), 18, 21);
       drawing.DrawRoundedRectangle(Brushes.SteelBlue, null, new Rect(36, 63, 48, 68), 12, 12);
       drawing.DrawRoundedRectangle(Brushes.MidnightBlue, null, new Rect(40, 123, 17, 60), 6, 6);
       drawing.DrawRoundedRectangle(Brushes.MidnightBlue, null, new Rect(63, 123, 17, 60), 6, 6);
     }
     var avatarPixels = new RenderTargetBitmap(120, 220, 96, 96, PixelFormats.Pbgra32);
     avatarPixels.Render(figure);
     Save(avatarPixels, avatarPath);
     var import = (Task)Call(window, "ImportHorizonAvatar", localSquare, CancellationToken.None)!;
     while (!import.IsCompleted) Pump();
     import.GetAwaiter().GetResult();
     var manifest = Convert.ToBase64String(new byte[1000]);
     var profiles = typeof(LauncherWindow).GetProperty("AvatarProfiles", Flags)!.GetValue(window)!;
     var mainSlot = profiles.GetType().GetProperty("Main", Flags)!.GetValue(profiles)!;
     var avatarType = profiles.GetType().GetNestedType("Avatar", Flags)!;
     var avatarPng = File.ReadAllBytes(avatarPath);
     var profileAvatar = Activator.CreateInstance(avatarType, avatarPng, manifest, "Test avatar", File.ReadAllBytes(localSquare), true)!;
     import = (Task)Call(window, "SaveHorizonAvatar", mainSlot, profileAvatar, CancellationToken.None)!;
     while (!import.IsCompleted) Pump();
     import.GetAwaiter().GetResult();
     File.Delete(avatarPath);
     Field("horizonAvatarLoaded", false);
     Call(window, "RenderHorizon", false);
     var horizonAvatarImage = (Image)typeof(HorizonMenu).GetField("avatar", Flags)!.GetValue(horizon)!;
     var mirror = (System.Windows.Shapes.Rectangle)typeof(HorizonMenu).GetField("avatarReflection", Flags)!.GetValue(horizon)!;
     var shadow = (System.Windows.Shapes.Ellipse)typeof(HorizonMenu).GetField("avatarShadow", Flags)!.GetValue(horizon)!;
     if (horizonAvatarImage.Source is not BitmapSource { PixelWidth: 48, PixelHeight: 162 } || !horizonAvatarImage.IsVisible || horizonAvatarImage.IsHitTestVisible ||
         !mirror.IsVisible || !shadow.IsVisible || Math.Abs(Canvas.GetTop(horizonAvatarImage) + horizonAvatarImage.Height - Canvas.GetTop(mirror)) > .1 ||
         Canvas.GetLeft(horizonAvatarImage) >= profileFoot.Right ||
         Canvas.GetLeft(horizonAvatarImage) + horizonAvatarImage.Width <= profileFoot.Right - profileFoot.Width / 2 ||
         Canvas.GetTop(mirror) <= profileFoot.Bottom ||
         !Equals(typeof(LauncherWindow).GetField("horizonAvatarManifest", Flags)!.GetValue(window), manifest))
       throw new InvalidOperationException("Horizon did not reload the trimmed local avatar and place its reflection at foot level.");
     Snapshot("horizon-avatar");
     if (Call(profiles, "Duplicate", mainSlot) is not true)
       throw new InvalidOperationException("The existing Main Avatar could not be duplicated.");
     var copySlot = Call(profiles, "At", 1)!;
     if (Equals(copySlot, mainSlot) || !Equals(profiles.GetType().GetProperty("Main", Flags)!.GetValue(profiles), mainSlot))
       throw new InvalidOperationException("Duplicate avatars must have independent identities and leave Main selected.");
     var copiedAvatar = Call(profiles, "Read", copySlot)!;
     if (!Equals(avatarType.GetProperty("Manifest")!.GetValue(copiedAvatar), manifest))
       throw new InvalidOperationException("The duplicate lost the saved appearance.");
     object? selectedAvatar = null;
     Action<object> setSelection = selected => selectedAvatar = selected;
     var selectedSlotParameter = Expression.Parameter(mainSlot.GetType());
     var selectAvatar = Expression.Lambda(typeof(Action<>).MakeGenericType(mainSlot.GetType()),
       Expression.Invoke(Expression.Constant(setSelection), Expression.Convert(selectedSlotParameter, typeof(object))),
       selectedSlotParameter).Compile();
     var pickerOpened = false;
     window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, (Action)(() =>
     {
       var picker = window.OwnedWindows.OfType<Window>().Single(dialog => dialog.Title == "Select Avatar");
       var rows = (ListBox)picker.GetType().GetField("Rows", Flags)!.GetValue(picker)!;
       pickerOpened = rows.Items.Count == 8 && rows.SelectedIndex == 0;
       Call(picker, "ChooseRow", 1);
     }));
     Call(window, "SelectHorizonAvatar", window, mainSlot, false, selectAvatar, false);
     if (!pickerOpened || !Equals(selectedAvatar, copySlot) ||
         !Equals(profiles.GetType().GetProperty("Main", Flags)!.GetValue(profiles), mainSlot))
       throw new InvalidOperationException("The editor picker must show eight slots and switch profiles independently of Main.");
     Press("Next");
     var pickedMain = false;
     window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
     {
       var picker = window.OwnedWindows.OfType<Window>().Single(dialog => dialog.Title == "Select Avatar");
       Call(picker, "ChooseRow", 1);
       pickedMain = Equals(profiles.GetType().GetProperty("Main", Flags)!.GetValue(profiles), copySlot);
     }));
     Press("Play");
     if (!pickedMain)
       throw new InvalidOperationException("Horizon A should open the avatar chooser and let A choose Main.");
     Call(profiles, "Remove", copySlot);
     if (!Equals(profiles.GetType().GetProperty("Main", Flags)!.GetValue(profiles), mainSlot))
       throw new InvalidOperationException("Removing Main did not promote the remaining avatar.");
     Press("Previous");

     var keyboardControl = new OnScreenKeyboard();
     var keyboardText = new TextBox { Text = "A👋🏽Z", CaretIndex = 5 };
     Call(keyboardControl, "Attach", keyboardText, false);
     var navigateKeyboard = typeof(OnScreenKeyboard).GetMethod("Navigate", Flags)!;
     void KeyboardAction(string action) =>
       navigateKeyboard.Invoke(keyboardControl, [Enum.Parse(navigateKeyboard.GetParameters()[0].ParameterType, action)]);
     var accepted = 0;
     var dismissed = 0;
     typeof(OnScreenKeyboard).GetEvent("Accepted", Flags)!.GetAddMethod(true)!.Invoke(keyboardControl, [(Action)(() => accepted++)]);
     typeof(OnScreenKeyboard).GetEvent("Dismissed", Flags)!.GetAddMethod(true)!.Invoke(keyboardControl, [(Action)(() => dismissed++)]);
     KeyboardAction("X");
     KeyboardAction("Search");
     KeyboardAction("Exit");
     if (keyboardText.Text != "AZ" || accepted != 1 || dismissed != 1)
       throw new InvalidOperationException("On-screen keyboard shortcuts did not edit and close independently.");
     if (SystemParameters.ClientAreaAnimation)
     {
       var still = (BitmapSource)horizonAvatarImage.Source;
       var motion = still.Clone();
       motion.Freeze();
       Call(horizon, "SetAvatarActive", false);
       Call(horizon, "ResetAvatarCapture");
       var motionType = Assembly.GetType("FakeSteam.Presentation.HorizonAvatarMotion")!;
       var clip = Activator.CreateInstance(motionType, new BitmapSource[] { still, motion, still }, new double[] { 0, 65, 150 }, 220d,
         still.PixelWidth / 2d, (double)still.PixelHeight, (double)still.PixelHeight);
       if (!Equals(Call(clip!, "FrameIndexAt", TimeSpan.FromMilliseconds(110)), 1))
         throw new InvalidOperationException("Horizon avatar playback did not skip ahead after a delayed frame.");
       typeof(HorizonMenu).GetField("avatarFrames", Flags)!.SetValue(horizon, clip);
       typeof(HorizonMenu).GetField("avatarCaptureAttempted", Flags)!.SetValue(horizon, true);
       Call(horizon, "SetAvatarActive", true);
       for (var step = 0; step < 20 && !ReferenceEquals(horizonAvatarImage.Source, motion); step++)
       {
         Thread.Sleep(15);
         Pump();
       }
       if (!ReferenceEquals(horizonAvatarImage.Source, motion) || mirror.Fill is not ImageBrush avatarMirror ||
           !ReferenceEquals(avatarMirror.ImageSource, motion))
         throw new InvalidOperationException("Horizon did not advance the avatar and its reflection together during idle playback.");
       Call(horizon, "SetAvatarActive", false);
       if (!ReferenceEquals(horizonAvatarImage.Source, still))
         throw new InvalidOperationException("Horizon did not pause the animated avatar when inactive.");
     }
     Exception? avatarSheetError = null;
     Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
     {
       var sheet = Application.Current.Windows.OfType<Window>().Single(candidate => candidate.Owner == window && candidate.Title == "Horizon avatar");
       try
       {
         sheet.UpdateLayout();
         var sheetType = sheet.GetType();
         var rows = (ListBox)sheetType.GetField("Rows", Flags)!.GetValue(sheet)!;
         var preview = (Border)sheetType.GetField("PreviewHost", Flags)!.GetValue(sheet)!;
         var navigate = (Delegate)sheetType.GetProperty("HandleNavigation", Flags)!.GetValue(sheet)!;
         var first = (ListBoxItem)rows.ItemContainerGenerator.ContainerFromIndex(0)!;
         var second = (ListBoxItem)rows.ItemContainerGenerator.ContainerFromIndex(1)!;
         var third = (ListBoxItem)rows.ItemContainerGenerator.ContainerFromIndex(2)!;
         var fourth = (ListBoxItem)rows.ItemContainerGenerator.ContainerFromIndex(3)!;
         var origin = new Point();
         var firstPosition = first.TranslatePoint(origin, rows);
         var lastCorner = fourth.TranslatePoint(new Point(fourth.ActualWidth, fourth.ActualHeight), rows);
         if (rows.Items.Count != 4 || second.TranslatePoint(origin, rows).X <= firstPosition.X ||
             third.TranslatePoint(origin, rows).Y <= firstPosition.Y || preview.Child is not Image { Source: not null } ||
             lastCorner.X > rows.ActualWidth || lastCorner.Y > rows.ActualHeight ||
             navigate.DynamicInvoke(Enum.Parse(action, "Next")) is not true || rows.SelectedIndex != 1 ||
             navigate.DynamicInvoke(Enum.Parse(action, "Down")) is not true || rows.SelectedIndex != 3)
           throw new InvalidOperationException("Horizon avatar actions did not use the two-column grid, preview, and directional navigation.");
         rows.SelectedIndex = 0;
         sheet.UpdateLayout();
         var pixels = new RenderTargetBitmap((int)sheet.ActualWidth, (int)sheet.ActualHeight, 96, 96, PixelFormats.Pbgra32);
         pixels.Render(sheet);
         Save(pixels, Path.Combine(output, "horizon-avatar-menu.png"));
       }
       catch (Exception ex) { avatarSheetError = ex; }
       finally { sheet.Close(); }
     }));
     Call(window, "OpenHorizonAvatar");
     if (avatarSheetError is not null) throw avatarSheetError;
     Press("Next");
     var profilePrompt = (Button)typeof(HorizonMenu).GetField("editAvatarPrompt", Flags)!.GetValue(horizon)!;
     var horizonPlay = (Button)typeof(HorizonMenu).GetField("playPrompt", Flags)!.GetValue(horizon)!;
     var horizonSettingsPrompt = (Button)typeof(HorizonMenu).GetField("settingsPrompt", Flags)!.GetValue(horizon)!;
     if (!profilePrompt.IsVisible || !Equals(profilePrompt.Tag, "Y") || horizonPlay.IsVisible || !horizonSettingsPrompt.IsVisible)
       throw new InvalidOperationException("Horizon did not show the profile shortcuts.");
     PressPad(0x4000);
     if (Selected() is not null || !profilePrompt.IsVisible)
       throw new InvalidOperationException("X should leave a non-game profile tile alone.");
     PressPad(0x40);
     if (management.IsVisible) throw new InvalidOperationException("L3 opened game management on the profile.");
     CheckAvatarShortcut();
     Press("Next");
     var direct = typeof(LauncherWindow).GetProperty("HorizonSelectedGame", Flags)!.GetValue(window) as Game;
     if (counter.Text != $"3 of {library.Recent.Count + 3}" || direct?.Key != library.Games[1].Key || !profilePrompt.IsVisible ||
         !horizonPlay.IsVisible || !Equals(horizonPlay.Content, "Play"))
       throw new InvalidOperationException("Horizon did not select the individual recent game directly from Home.");
     var export = (CheckBox)window.FindName("HorizonAvatarExportCheck");
     if (export.IsChecked != false) throw new InvalidOperationException("Horizon avatar export did not default to disabled.");
     Call(window, "SetHorizonAvatarExport", true);
     if (export.IsChecked != true || File.ReadAllText(Path.Combine(directory, "horizon-avatar-export.json")) != "true")
       throw new InvalidOperationException("Horizon did not persist the enabled export setting.");
     Field("exportHorizonAvatar", false);
     Call(window, "LoadHorizonAvatarExport");
     if (export.IsChecked != true) throw new InvalidOperationException("The enabled export setting was not restored.");
     Call(window, "SetHorizonAvatarExport", false);
     Console.WriteLine("PASS Horizon recent game tiles, PNG import, and locally editable 360sona avatar storage");

     Call(window, "ResetToHome");
     var readingLibrary = typeof(LauncherWindow).GetField("readingWallpaperLibrary", Flags)!;
     var backDuringRead = false;
     var pickerClosed = false;
     var closePicker = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
     closePicker.Tick += (_, _) =>
     {
       if (window.OwnedWindows.OfType<WallpaperEnginePicker>().FirstOrDefault() is not { } wallpaperPicker) return;
       wallpaperPicker.Close();
       pickerClosed = true;
     };
     closePicker.Start();
     try
     {
       window.Dispatcher.BeginInvoke(new Action(() =>
       {
         Press("Settings");
         Call(window, "BrowseWallpaperEngine");
         Press("Exit");
         backDuringRead = !settingsPanel.IsVisible;
       }));
       var timeout = System.Diagnostics.Stopwatch.StartNew();
       do { Pump(); } while ((bool)readingLibrary.GetValue(window)! && timeout.Elapsed < TimeSpan.FromSeconds(5));
       if (!backDuringRead || (bool)readingLibrary.GetValue(window)! || pickerClosed)
         throw new InvalidOperationException("Back did not dismiss the wallpaper discovery and return Home.");

       window.Dispatcher.BeginInvoke(new Action(() =>
       {
         Press("Settings");
         Call(window, "BrowseWallpaperEngine");
       }));
       timeout.Restart();
       while (!pickerClosed && timeout.Elapsed < TimeSpan.FromSeconds(5)) Pump();
     }
     finally { closePicker.Stop(); }
     if (!pickerClosed) throw new InvalidOperationException("The Wallpaper Engine picker did not reopen.");
     Press("Exit");
     Press("Next");
     if (settingsPanel.IsVisible || !profilePrompt.IsVisible)
       throw new InvalidOperationException("Home navigation did not respond after closing the wallpaper picker.");
     Console.WriteLine("PASS Horizon Home navigation after wallpaper discovery and picker dismissal");

     Field("horizonAvatarManifest", null!);
     // Run the transition with WPF's dispatcher context, as input does in the app.
     var transition = window.Dispatcher.InvokeAsync(() =>
     {
       Call(window, "ApplyTheme", 0);
       Call(window, "ResetToHome");
     });
     Pump();
     transition.Task.GetAwaiter().GetResult();
     var cases = (Panel)window.FindName("Cases");
     var coverWait = System.Diagnostics.Stopwatch.StartNew();
     while (((Rect)Call(cases, "CoverBounds", 1, cases)!).IsEmpty && coverWait.Elapsed < TimeSpan.FromSeconds(3))
         Pump();
     var standing = cases.Children.OfType<FrameworkElement>().Single(child => child.GetType().Name == "HomeAvatarFigure");
     var avatarCenter = standing.TranslatePoint(new Point(standing.ActualWidth / 2, 0), cases).X;
     var featuredBounds = (Rect)Call(cases, "CoverBounds", 0, cases)!;
     var nextBounds = (Rect)Call(cases, "CoverBounds", 1, cases)!;
     if (!standing.IsVisible || featuredBounds.IsEmpty || nextBounds.IsEmpty ||
         avatarCenter <= featuredBounds.Right || avatarCenter >= nextBounds.Left)
       throw new InvalidOperationException($"Standard must place one full-body avatar between the featured game ({featuredBounds.Right}) and the other covers ({nextBounds.Left}); avatar was at {avatarCenter}.");
     var standingFrame = (Image)standing.GetType().GetField("figure", Flags)!.GetValue(standing)!;
     if (standingFrame.Height < nextBounds.Height * .92 || standingFrame.Height > nextBounds.Height * 1.08)
       throw new InvalidOperationException($"Standard avatar height {standingFrame.Height} should match the adjacent case height {nextBounds.Height}.");
     var stillFrame = (BitmapSource)standingFrame.Source;
     var widePaint = new DrawingVisual();
     using (var paint = widePaint.RenderOpen())
       paint.DrawImage(stillFrame, new Rect(stillFrame.PixelWidth * 2, 0, stillFrame.PixelWidth, stillFrame.PixelHeight));
     var wideFrame = new RenderTargetBitmap(stillFrame.PixelWidth * 5, stillFrame.PixelHeight, 96, 96, PixelFormats.Pbgra32);
     wideFrame.Render(widePaint);
     wideFrame.Freeze();
     var nextFrame = wideFrame.Clone();
     nextFrame.Freeze();
     var animationType = Assembly.GetType("FakeSteam.Presentation.HorizonAvatarMotion")!;
     var animation = Activator.CreateInstance(animationType, new BitmapSource[] { wideFrame, nextFrame }, new double[] { 0, 100 }, 1000d,
       wideFrame.PixelWidth / 2d, (double)wideFrame.PixelHeight, (double)wideFrame.PixelHeight);
     standing.GetType().GetField("motion", Flags)!.SetValue(standing, animation);
     void CheckStandingMotion()
     {
       if (!SystemParameters.ClientAreaAnimation) return;
       Call(standing, "SetActive", false);
       Call(standing, "SetActive", true);
       // Keep the second frame visible across multiple 90 ms dispatcher pumps.
       for (var attempt = 0; attempt < 15 && !ReferenceEquals(standingFrame.Source, nextFrame); attempt++) Pump();
       if (!ReferenceEquals(standingFrame.Source, nextFrame))
         throw new InvalidOperationException($"The full-body avatar did not animate. Visible={standing.IsVisible}, playing={standing.GetType().GetProperty("Playing", Flags)!.GetValue(standing)}, clip present={standing.GetType().GetField("motion", Flags)!.GetValue(standing) != null}.");
       if (standing.ClipToBounds || standingFrame.Width <= standing.ActualWidth)
         throw new InvalidOperationException("A wide avatar animation must be able to extend past the avatar slot.");
     }
     CheckStandingMotion();
     if (cases.Children.OfType<Grid>().Any(tile => Panel.GetZIndex(tile) >= Panel.GetZIndex(standing)))
       throw new InvalidOperationException("The Standard avatar must render in front of every game cover.");
     Snapshot("standard-avatar");
     void CheckHomeManagement(int themeIndex, UIElement tile)
     {
       var target = library.Recent[1];
       var click = new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,
         Environment.TickCount, System.Windows.Input.MouseButton.Right) { RoutedEvent = System.Windows.Input.Mouse.MouseDownEvent };
       tile.RaiseEvent(click);
       void CheckMenu(string source)
       {
         if (!management.IsVisible || ((TextBlock)window.FindName("ManagementGame")).Text != target.Name ||
             ((FrameworkElement)window.FindName("DetailsPanel")).IsVisible)
           throw new InvalidOperationException($"{source} failed to open Manage game for {target.Name} in theme {themeIndex}.");
         window.UpdateLayout();
         ListBoxItem Row(int index) => (ListBoxItem)management.ItemContainerGenerator.ContainerFromIndex(index);
         var first = Row(0);
         var second = Row(1);
         if (first.ActualWidth < management.ActualWidth * .8 ||
             second.TranslatePoint(new Point(),first).Y < first.ActualHeight ||
             management.Items.Cast<object>().Any(item => item.GetType().GetProperty("Icon")!.GetValue(item) is not string))
             throw new InvalidOperationException($"Theme {themeIndex} did not show a vertical action list with icons.");
         Press("Down");
         if (management.SelectedIndex != 1) throw new InvalidOperationException("Down skipped a game action.");
         Press("Up");
         if (management.SelectedIndex != 0) throw new InvalidOperationException("Up skipped the first game action.");
         Press("Exit");
         if (management.IsVisible || (typeof(LauncherWindow).GetProperty("Selected", Flags)!.GetValue(window) as Game)?.Key != target.Key)
           throw new InvalidOperationException($"Back lost game focus in theme {themeIndex}.");
       }
       CheckMenu("Right-click");
       PressPad(0x40);
       CheckMenu("L3");
       Console.WriteLine($"PASS Right-click, L3, and Back in theme {themeIndex}");
     }
     CheckHomeManagement(0, (UIElement)Call(cases, "ArtworkElement", 1)!);
     Press("Previous");

     Call(window, "ApplyTheme", 2);
     Call(window, "ResetToHome");
     Pump();
     var xmbAvatar = (Button)window.FindName("SteamButton");
     var xmbAvatarHost = (Panel)window.FindName("XmbAvatarHost");
     if (!xmbAvatar.IsVisible || !xmbAvatarHost.Children.Contains(standing) ||
         !standing.IsVisible || cases.Children.Contains(standing) ||
         PromptInput.GetKeyLabel(xmbAvatar) != "Y" || !((Button)window.FindName("XButton")).IsVisible)
       throw new InvalidOperationException("XMB did not show the same full-body avatar and shortcut.");
     if (xmbAvatarHost.Width != 220 || xmbAvatarHost.Height != 300)
       throw new InvalidOperationException("Standard's avatar scaling should not affect XMB.");
     CheckStandingMotion();
     Snapshot("xmb-avatar");
     CheckAvatarShortcut();
     Console.WriteLine("PASS Standard avatar artwork and XMB avatar shortcut");

     window.Topmost = true;
     for (var index = 0; index < 10; index++)
     {
       Call(window, "BeginScreenSnipYield", 2200);
       if (!(bool)typeof(LauncherWindow).GetField("screenSnipYielding", Flags)!.GetValue(window)! || !window.Topmost)
         throw new InvalidOperationException("Screen snip must preserve the launcher Topmost preference.");
       Call(window, "EndScreenSnipYield");
     }
     var placement = (Task)typeof(LauncherWindow).GetField("pendingWindowLayer", Flags)!.GetValue(window)!;
     var deadline = System.Diagnostics.Stopwatch.StartNew();
     while (!placement.IsCompleted && deadline.Elapsed < TimeSpan.FromSeconds(5)) Pump();
     if (!placement.IsCompletedSuccessfully || !window.Topmost)
       throw new InvalidOperationException("Screen snip Z-order changes did not complete without blocking the dispatcher.");
     Console.WriteLine("PASS repeated screen snip Z-order transitions");

     var otherWindow = new Window { Width = 2, Height = 2, Opacity = 0, ShowInTaskbar = false };
     var yielded = typeof(LauncherWindow).GetField("yieldedForAppSwitch", Flags)!;
     var wasFullscreen = typeof(LauncherWindow).GetField("fullscreenPreference", Flags)!.GetValue(window)!;
     Field("fullscreenPreference", true);
     try
     {
       otherWindow.Show();
       for (var index = 0; index < 10; index++)
       {
         otherWindow.Activate();
         Pump();
         Call(window, "YieldToOtherApp");
         Pump();
         if (!(bool)yielded.GetValue(window)! || window.WindowState != WindowState.Normal ||
             !standing.IsVisible || !window.Topmost)
           throw new InvalidOperationException("Switching apps should preserve the fullscreen window and avatar surface.");
         Call(window, "RestoreFromAppSwitch");
         Pump();
         if ((bool)yielded.GetValue(window)! || !window.IsActive || window.WindowState != WindowState.Normal)
           throw new InvalidOperationException("The fullscreen launcher did not regain focus from another window.");
       }
     }
     finally
     {
       otherWindow.Close();
       Field("fullscreenPreference", wasFullscreen);
     }
     Console.WriteLine("PASS repeated fullscreen app switches keep the window and avatar available");

     var homeAvatarToggle = (CheckBox)window.FindName("HomeScreenAvatarCheck");
     if (homeAvatarToggle.IsChecked != true)
       throw new InvalidOperationException("Home screen avatars should be enabled by default.");
     homeAvatarToggle.IsChecked = false;
     homeAvatarToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
     Pump();
     if (xmbAvatarHost.Visibility != Visibility.Collapsed || !xmbAvatar.IsVisible ||
         File.ReadAllText(Path.Combine(directory, "home-screen-avatar.json")) != "false")
       throw new InvalidOperationException("Turning off the XMB Home screen avatar should hide the figure and keep the editor shortcut.");
     Field("homeScreenAvatarEnabled", true);
     Call(window, "LoadHomeScreenAvatarPreference");
     Call(window, "ApplyTheme", 0);
     Call(window, "ResetToHome");
     Pump();
     if (homeAvatarToggle.IsChecked != false || cases.Children.OfType<FrameworkElement>().Any(child => child.GetType().Name == "HomeAvatarFigure"))
       throw new InvalidOperationException("Standard should honor the saved Home screen avatar setting.");
     homeAvatarToggle.IsChecked = true;
     homeAvatarToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
     Pump();
     if (!cases.Children.OfType<FrameworkElement>().Any(child => child.GetType().Name == "HomeAvatarFigure" && child.IsVisible))
       throw new InvalidOperationException("Turning Home screen avatars back on should restore the figure.");
     Console.WriteLine("PASS shared Home screen avatar toggle defaults on and persists across themes");

     Press("Settings");
     var tabs = ((Panel)window.FindName("SettingsCategoryRail")).Children.OfType<Button>().ToList();
     var avatarTab = tabs.FindIndex(tab => Equals(tab.Content, "Avatar"));
     var avatarRows = new[] { "HorizonAvatarRow", "AvatarSharingRow", "HomeScreenAvatarRow", "AvatarPortraitRow", "HorizonAvatarExportRow", "AvatarModsRow" }
         .Select(name => (Border)window.FindName(name)).ToArray();
     if (avatarTab < 0 || tabs.Any(tab => Equals(tab.Content, "Avatar mods")) || avatarRows.Any(row => row.IsVisible))
       throw new InvalidOperationException("Avatar settings should have their own tab outside Appearance.");
     for (var i = 0; i < avatarTab; i++) Press("Down");
     Press("Play");
     if (!avatarRows.All(row => row.IsVisible))
       throw new InvalidOperationException("Standard did not group all avatar controls together.");
     for (var i = 1; i < avatarRows.Length; i++) Press("Down");
     Press("Play");
     string SelectedSetting() => typeof(LauncherWindow).GetField("settingsRow", Flags)!.GetValue(window)!.ToString()!;
     if (SelectedSetting() != "AvatarModsUpdate" || homeAvatarToggle.IsVisible)
       throw new InvalidOperationException("Opening Avatar mods should select updates and hide the parent settings.");
     Press("Down");
     if (SelectedSetting() != "AvatarModsTotk")
       throw new InvalidOperationException("Game mods should follow updates in the submenu.");
     for (var i = 0; i < 5; i++) Press("Down");
     if (SelectedSetting() != "AdventureSprite")
       throw new InvalidOperationException("Build sprite should be reachable after the game mods.");
     Press("Exit");
     if (SelectedSetting() != "AvatarMods" || !homeAvatarToggle.IsVisible)
       throw new InvalidOperationException("Back did not return to the Avatar mods entry.");
     Press("Exit");
     Press("Exit");
     if (settingsPanel.IsVisible) throw new InvalidOperationException("Back did not exit through the category rail.");
     Console.WriteLine("PASS Avatar settings and controller navigation into and out of Avatar mods");
     if (decode.Invoke(null, [(ushort)0x4000])?.ToString() != "X")
       throw new InvalidOperationException("X did not map to the play shortcut.");
     Field("adventureAmbience", false);
     var updateFlag = (Button)window.FindName("HomeUpdateFlag");
     if (updateFlag.IsVisible) throw new InvalidOperationException("Unexpected update flag before the check.");
     Call(window, "SetAvailableUpdate", TestUpdate());
     foreach (var themeIndex in new[] { 0, 1, 2, 3, 4, 5 })
     {
       var changeTheme = window.Dispatcher.InvokeAsync(() =>
       {
         Call(window, "ApplyTheme", themeIndex);
         Call(window, "ResetToHome");
         // The category scrolling test left Switch on its Settings tile.
         if (themeIndex == 5) Call(window, "SelectSwitchTab", 0);
       });
       Pump();
       changeTheme.Task.GetAwaiter().GetResult();

       Snapshot($"update-{themeIndex}");
       if (themeIndex is 3 or 4 or 5)
       {
         var steamPicture = Path.Combine(steamRoot, "config", "avatarcache", account + ".png");
         var original = File.ReadAllBytes(steamPicture);
         var portrait = (BitmapSource)typeof(LauncherWindow).GetField("mainPortrait", Flags)!.GetValue(window)!;
         bool ShowsPortrait(DependencyObject node)
         {
           if (node is Image image && ReferenceEquals(image.Source, portrait)) return true;
           for (var n = 0; n < VisualTreeHelper.GetChildrenCount(node); n++)
             if (ShowsPortrait(VisualTreeHelper.GetChild(node, n))) return true;
           return false;
         }
         bool Active() => themeIndex == 5
           ? avatar.Fill is ImageBrush brush && ReferenceEquals(brush.ImageSource, portrait)
           : ShowsPortrait(themeIndex == 3 ? blades : Face(1));
         Call(window, "SetAvatarPortrait", true);
         Pump();
         if (portrait.PixelWidth != 512 || portrait.PixelHeight != 512 || !Active())
           throw new InvalidOperationException($"Missing Main portrait in theme {themeIndex}.");
         Call(window, "SetAvatarPortrait", false);
         Pump();
         if (Active() || !original.SequenceEqual(File.ReadAllBytes(steamPicture)))
           throw new InvalidOperationException($"Steam picture was not restored in theme {themeIndex}.");
         Console.WriteLine($"PASS local portrait override and unchanged Steam cache in theme {themeIndex}");
       }
       var centre = updateFlag.TranslatePoint(new Point(updateFlag.ActualWidth / 2, updateFlag.ActualHeight / 2), window);
       if (!updateFlag.IsVisible || window.InputHitTest(centre) is not DependencyObject hit ||
           (hit != updateFlag && !updateFlag.IsAncestorOf(hit)) ||
           !Equals(updateFlag.ToolTip, "SteamBoy 9.8.7 available"))
         throw new InvalidOperationException($"Update flag missing or obscured in theme {themeIndex}.");

       if (themeIndex != 0)
       {
         var host = (Panel)window.FindName("AdventureHost");
         if (themeIndex == 1) Call(host.Children[0], "EnterInterior", library.Recent[1]);
         CheckHomeManagement(themeIndex, (UIElement)(themeIndex switch
         {
           1 => host.Children[0],
           2 => Call(window.FindName("XmbView"), "ArtworkElement", 1),
           3 => Call(recentsGrid, "ArtworkElement", 0),
           4 => Face(2),
           _ => covers[1].Child
         } ?? throw new InvalidOperationException($"Missing game tile in theme {themeIndex}.")));
         if (themeIndex == 1) Call(host.Children[0], "ResetHome");
       }
       if (themeIndex is 0 or 2 or 3 or 5)
       {
         foreach (var (name, tag, label) in new[] { ("XButton", "X", "Play"), ("SteamButton", "Y", "Edit avatar"), ("SettingsButton", "View", "Settings") })
         {
           var prompt = (Button)window.FindName(name);
           if (prompt.Visibility != Visibility.Visible || !Equals(prompt.Tag, tag) || !Equals(prompt.Content, label))
             throw new InvalidOperationException($"Theme {themeIndex} has an incorrect {tag} prompt: {prompt.Content} ({prompt.Visibility}).");
         }
       }
       CheckAvatarShortcut();
       PressPad(0x20);
       if (!settingsPanel.IsVisible) throw new InvalidOperationException($"View did not open Settings in theme {themeIndex}.");
       if (updateFlag.IsVisible || !((Button)window.FindName("SettingsUpdateFlag")).IsVisible)
         throw new InvalidOperationException($"Settings should have its own update flag in theme {themeIndex}.");
       PressPad(0x20);
       if (settingsPanel.IsVisible) throw new InvalidOperationException($"View did not close Settings in theme {themeIndex}.");
       if (!updateFlag.IsVisible) throw new InvalidOperationException($"Lost update flag in theme {themeIndex}.");
     }
     Call(window, "SetAvailableUpdate", (object?)null);
     if (updateFlag.IsVisible) throw new InvalidOperationException("Stale update flag after clearing the release.");
     Console.WriteLine("PASS SteamBoy update availability across all six home screens and settings");
     Console.WriteLine("PASS X, Y and View prompts and avatar editor and settings shortcuts across all six themes");
   }
   finally { window.Close(); }
 }
 static void CheckDesktopLibrary(Settings settings, SteamLibrary library, ThemeAssets theme, string output)
 {
   var games = library.Games;
   library = library with { Collections = [
     new SteamCollection("general", "Adventure", [games[1], games[2]]),
     new SteamCollection("gba", "GBA", [games[1], games[0]]),
     new SteamCollection("ds", "DS", [games[0]])
   ] };
   var fixture = Path.Combine(settings.BaseDirectory, $"desktop-{Path.GetRandomFileName()}");
   Directory.CreateDirectory(fixture);
   var desktopSettings = Settings.Load(Path.Combine(fixture, "launcher.json")) with
     { ThemePath = settings.ThemePath, Input = "keyboard", AnimateWallpaper = false };
   var window = new LauncherWindow(desktopSettings, new LauncherLog(Path.Combine(fixture, "desktop.log")))
     { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
   void Field(string name, object value) => typeof(LauncherWindow).GetField(name, Flags)!.SetValue(window, value);
   Field("initialized", true);
   Field("ExitResident", true);
   try
   {
     Field("library", library);
     Field("theme", theme);
     window.Show();
     Call(window, "LoadWindowMode");
     var discordSwitch = (CheckBox)window.FindName("DiscordPresenceCheck");
     var discordPath = Path.Combine(fixture, "discord-presence.txt");
     var discordId = typeof(LauncherWindow).GetField("discordApplicationId", Flags)!;
     if (discordId.GetValue(window) is not null || discordSwitch.IsChecked != false)
       throw new InvalidOperationException("Discord presence should default to off.");
     discordSwitch.IsChecked = true;
     discordSwitch.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, discordSwitch));
     var sharedId = discordId.GetValue(window) as string;
     if (sharedId is null || File.ReadAllText(discordPath) != "enabled" ||
         discordSwitch.IsChecked != true)
       throw new InvalidOperationException("Discord presence did not enable with the bundled application ID.");
     Field("discordApplicationId", "");
     Call(window, "LoadDiscordPresence");
     if (discordId.GetValue(window) as string != sharedId || discordSwitch.IsChecked != true)
       throw new InvalidOperationException("Discord presence did not restore the bundled ID.");
     const string customId = "123456789012345678";
     File.WriteAllText(discordPath, customId);
     Call(window, "LoadDiscordPresence");
     if (discordId.GetValue(window) as string != customId)
       throw new InvalidOperationException("Discord presence did not preserve an existing custom ID.");
     Call(window, "SetDiscordPresence", false);
     if (discordId.GetValue(window) is not null || File.Exists(discordPath) || discordSwitch.IsChecked != false)
       throw new InvalidOperationException("Discord presence did not turn off.");
     var view = (DesktopLibraryView)window.FindName("DesktopLibrary");
     var details = (Grid)window.FindName("DetailsPanel");
     var themedHost = (Grid)window.FindName("ThemedDetailsHost");
     var desktopHost = (Grid)view.FindName("DetailsHost");
     var search = (TextBox)view.FindName("SearchField");
     var list = (ListBox)view.FindName("GameList");
     var title = (TextBlock)window.FindName("DetailsTitle");
     var count = (TextBlock)view.FindName("GameCount");
     string RowName(object row) => (string)row.GetType().GetProperty("Name")!.GetValue(row)!;
     string[] Headers() => list.Items.Cast<object>()
       .Where(row => (bool)row.GetType().GetProperty("IsHeader")!.GetValue(row)!)
       .Select(RowName).ToArray();
     var emptyMessage = (TextBlock)view.FindName("EmptyMessage");
     if (window.WindowStyle != WindowStyle.None || details.Parent != themedHost)
       throw new InvalidOperationException("Desktop mode should start disabled.");
     Call(window, "SetDesktopMode", true);
     window.Width = 1100;
     window.Height = 720;
     Pump();
     if (window.WindowStyle != WindowStyle.SingleBorderWindow || window.Topmost || details.Parent != desktopHost ||
         !view.IsVisible || !details.IsVisible || title.Text != games[0].Name)
       throw new InvalidOperationException("Desktop mode did not display the selected game inline in a resizable window.");
     Call(window, "SetAvailableUpdate", TestUpdate());
     if (!((Button)view.FindName("UpdateFlag")).IsVisible || ((Button)window.FindName("HomeUpdateFlag")).IsVisible)
       throw new InvalidOperationException("Desktop mode should show the update in the library header only.");
     Call(window, "SetAvailableUpdate", (object?)null);
     if (!Headers().SequenceEqual(new[] { "DS", "GBA", "Adventure", "Uncategorized" }) ||
         RowName(list.Items[3]) != games[0].Name || count.Text != "8 games")
       throw new InvalidOperationException("Desktop sections did not put consoles before collections and sort their games.");
     list.SelectedIndex = 2;
     Call(view, "ToggleSelectedSection", (object?)null);
     if (RowName(list.Items[3]) != "Adventure" || title.Text != games[0].Name)
       throw new InvalidOperationException("Collapsing a section should hide its games and preserve the displayed details.");
     Call(view, "SetAllSectionsExpanded", false);
     if (!Headers().SequenceEqual(new[] { "DS", "GBA", "Adventure", "Uncategorized" }) || list.Items.Count != 4 ||
         title.Text != games[0].Name)
       throw new InvalidOperationException("Collapse all should hide every game row and preserve inline details.");
     Call(view, "SetAllSectionsExpanded", true);
     if (list.Items.Count <= 4)
       throw new InvalidOperationException("Expand all did not restore the game rows.");
     list.SelectedIndex = 2;
     Call(view, "ToggleSelectedSection", (object?)null);
     search.Text = "summit";
     Pump();
     if (!Headers().SequenceEqual(new[] { "GBA", "Adventure" }) || count.Text != "1 game" ||
         title.Text != games[1].Name || !list.IsVisible)
       throw new InvalidOperationException("Search did not show a matching game in both of its collections.");
     search.Text = "no such game";
     Pump();
     if (list.Items.Count != 0 || emptyMessage.Visibility != Visibility.Visible || details.IsVisible)
       throw new InvalidOperationException("An empty desktop search should clear the inline details.");
     search.Clear();
     Pump();
     if (RowName(list.Items[3]) != "Adventure")
       throw new InvalidOperationException("Clearing search did not restore the collapsed collection.");
     Call(view, "SelectGame", games[1]);
     Pump();
     if (RowName(list.Items[3]) != games[0].Name || title.Text != games[1].Name || !details.IsVisible)
       throw new InvalidOperationException("Opening a game from library tools did not expand its collection and show inline details.");
     IEnumerable<T> VisualChildren<T>(DependencyObject root) where T : DependencyObject
     {
       for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
       {
         var child = VisualTreeHelper.GetChild(root, index);
         if (child is T matching) yield return matching;
         foreach (var nested in VisualChildren<T>(child)) yield return nested;
       }
     }
     void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
     Button SectionButton(string accessibleName)
     {
       list.ScrollIntoView(list.Items[2]);
       window.UpdateLayout();
       return VisualChildren<Button>(list).Single(button =>
         System.Windows.Automation.AutomationProperties.GetName(button) == accessibleName);
     }

     var pane = (DockPanel)view.FindName("CollectionPane");
     var grid = (ListBox)view.FindName("CollectionGrid");
     Click(SectionButton("Collapse GBA"));
     if (RowName(list.Items[3]) != "Adventure" || pane.IsVisible || title.Text != games[1].Name)
       throw new InvalidOperationException("The collection arrow changed the right pane.");
     Click(SectionButton("GBA"));
     Pump();
     if (!pane.IsVisible || details.IsVisible || RowName(list.Items[3]) != "Adventure")
       throw new InvalidOperationException("Clicking the collection name should show its grid while keeping the section collapsed.");
     var gridImage = new RenderTargetBitmap((int)view.ActualWidth, (int)view.ActualHeight, 96, 96, PixelFormats.Pbgra32);
     gridImage.Render(view);
     Save(gridImage, Path.Combine(output, "desktop-collection-grid.png"));
     Click(VisualChildren<Button>(grid).Single(button =>
       System.Windows.Automation.AutomationProperties.GetName(button) == games[1].Name));
     Pump();
     if (pane.IsVisible || !details.IsVisible || title.Text != games[1].Name || RowName(list.SelectedItem) != games[1].Name)
       throw new InvalidOperationException("Clicking a grid tile did not select the same game in the sidebar and details pane.");

     object RowIcon(object row) => row.GetType().GetProperty("Icon")!.GetValue(row)!;
     if (RowIcon(list.SelectedItem) is not BitmapSource { PixelWidth: 32, PixelHeight: 32 } ||
         RowIcon(list.Items[3]) is not BitmapSource { PixelWidth: 32, PixelHeight: > 32 })
       throw new InvalidOperationException("Game rows did not prefer the game icon and fall back to a cover thumbnail.");

     var selectedRow = (System.ComponentModel.INotifyPropertyChanged)list.SelectedItem;
     var iconChanged = false;
     selectedRow.PropertyChanged += (_, change) => iconChanged |= change.PropertyName == "Icon";
     var oldIcon = RowIcon(selectedRow);
     var replacement = Path.Combine(fixture, "saved-icon.png");
     Pattern(replacement, 64, 64, 0, "");
     Call(theme, "RememberSteamArtwork", games[1], SteamArtworkSlot.Icon, replacement);
     ((Task)Call(window, "RefreshSavedArtwork", games[1], SteamArtworkSlot.Icon)!).GetAwaiter().GetResult();
     if (!iconChanged || ReferenceEquals(oldIcon, RowIcon(selectedRow)) || !ReferenceEquals(selectedRow, list.SelectedItem))
       throw new InvalidOperationException("Saving a game icon did not update the existing sidebar row.");

     var nativeGame = games[1] with { IsShortcut = false };
     ((Task)Call(window, "SaveNativeSteamIcon", fixture, nativeGame, replacement, CancellationToken.None)!).GetAwaiter().GetResult();
     var steamIcon = Path.Combine(fixture, "config", "grid", $"{nativeGame.ArtworkId}_icon.png");
     if (!File.ReadAllBytes(steamIcon).SequenceEqual(File.ReadAllBytes(replacement)))
       throw new InvalidOperationException("Steam's grid directory did not receive the selected native game icon.");

     var image = new RenderTargetBitmap((int)view.ActualWidth, (int)view.ActualHeight, 96, 96, PixelFormats.Pbgra32);
     image.Render(view);
     Save(image, Path.Combine(output, "desktop-library.png"));
     Field("startupComplete", true);
     var gear = (Button)view.FindName("SettingsAction");
     Click(gear);
     Pump();
     var settingsPanel = (Border)window.FindName("SettingsPanel");
     var closeSettings = (Button)window.FindName("DesktopSettingsClose");
     var categoryTitle = (TextBlock)window.FindName("DesktopSettingsCategoryTitle");
     if (gear.Content is not TextBlock || !settingsPanel.IsVisible || !closeSettings.IsVisible ||
         categoryTitle.Text != "Appearance" || ((Grid)window.FindName("FooterLayer")).IsVisible)
       throw new InvalidOperationException("The gear did not open the desktop settings panel.");
     Button Category(string name) => ((Panel)window.FindName("SettingsCategoryRail")).Children.OfType<Button>()
         .Single(tab => Equals(tab.Content, name));
     Click(Category("Avatar"));
     var modsButton = (Button)window.FindName("AvatarModsButton");
     if (!modsButton.IsVisible || ((CheckBox)window.FindName("HomeScreenAvatarCheck")).IsVisible)
       throw new InvalidOperationException("Desktop should show Avatar mods and hide the home screen toggle.");
     Click(modsButton);
     if (!Equals(modsButton.Content, "Back") || !categoryTitle.Text.Contains("Avatar mods"))
       throw new InvalidOperationException("Avatar mods should show its title and a Back button.");
     Click(modsButton);
     if (!Equals(modsButton.Content, "Open") || categoryTitle.Text != "Avatar")
       throw new InvalidOperationException("Back should restore the Avatar tab.");
     Click(modsButton);
     Click(Category("System"));
     if (!Equals(modsButton.Content, "Open") || categoryTitle.Text != "System")
       throw new InvalidOperationException("Changing tabs should leave Avatar mods.");
     Pump();
     var openButtons = VisualChildren<Button>(settingsPanel).Where(button => button.IsVisible && Equals(button.Content, "Open")).ToArray();
     if (openButtons.Length != 3 || openButtons.Select(button => button.ActualWidth).Distinct().Count() != 1 ||
         openButtons.Select(button => button.TranslatePoint(new Point(button.ActualWidth, 0), settingsPanel).X).Distinct().Count() != 1)
       throw new InvalidOperationException("Desktop System settings did not align and size its Open buttons consistently.");
     var settingsImage = new RenderTargetBitmap((int)view.ActualWidth, (int)view.ActualHeight, 96, 96, PixelFormats.Pbgra32);
     settingsImage.Render((Visual)window.Content);
     Save(settingsImage, Path.Combine(output, "desktop-settings.png"));
     Click(closeSettings);
     Pump();
     if (settingsPanel.IsVisible || !details.IsVisible)
       throw new InvalidOperationException("Closing desktop settings did not return to the current game.");
     var version = typeof(LauncherWindow).Assembly.GetName().Version!.ToString(3);
     if (version == "0.1.8")
       File.WriteAllText(Path.Combine(fixture, "release-notes-seen"), "0.1.7");
     Call(window, "ShowReleaseNotesIfNew");
     var notes = (Grid)window.FindName("ReleaseNotesPanel");
     var noteTitle = (TextBlock)window.FindName("ReleaseNotesTitle");
     var notesContent = (StackPanel)window.FindName("ReleaseNotesContent");
     var displayedNotes = notesContent.Children.OfType<TextBlock>()
       .Select(line => new System.Windows.Documents.TextRange(line.ContentStart, line.ContentEnd).Text).ToArray();
     if (!notes.IsVisible || !noteTitle.Text.EndsWith(version) || displayedNotes.Length == 0 ||
         version == "0.1.8" && (new[] { "cover tiles", "gear", "Steam grid folder", "application ID", "F5", "Collapse all", "Hidden games", "wireframe PNGs" }
           .Any(change => !displayedNotes.Any(line => line.Contains(change))) ||
           displayedNotes.Any(line => line.Contains("Use live scene"))))
       throw new InvalidOperationException("The first-launch panel did not load the current release notes.");
     window.UpdateLayout();
     var notesImage = new RenderTargetBitmap((int)view.ActualWidth, (int)view.ActualHeight, 96, 96, PixelFormats.Pbgra32);
     notesImage.Render((Visual)window.Content);
     Save(notesImage, Path.Combine(output, "desktop-release-notes.png"));
     Call(window, "DismissReleaseNotes");
     Field("releaseNotesDismissed", false);
     Call(window, "ShowReleaseNotesIfNew");
     if (notes.IsVisible || File.ReadAllText(Path.Combine(fixture, "release-notes-seen")) != version)
       throw new InvalidOperationException("Dismissed release notes reappeared for the same build.");
     Call(window, "SetDesktopMode", false);
     if (window.WindowStyle != WindowStyle.None || details.Parent != themedHost || view.IsVisible)
       throw new InvalidOperationException("Disabling desktop mode did not restore the fullscreen preference and themed details host.");
     Console.WriteLine("PASS desktop game icons, collection order, grid selection, bulk toggles, search, inline details, fullscreen restoration, desktop settings, release notes and Discord opt-in");
   }
   finally { window.Close(); }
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
 static void SearchPage(Settings settings, SteamLibrary library, string output)
 {
     var win = new LauncherWindow(settings, new LauncherLog(Path.Combine(output, "search.log")));
     var titles = library.Games.Select((g,i) => g with { Name = i == 0 ? "Pokémon FireRed" : "Quest " + g.Name }).ToArray();
     void Field(string name, object value) => win.GetType().GetField(name, Flags)!.SetValue(win, value);
     object? Read(object target, string name) => target.GetType().GetField(name, Flags)!.GetValue(target);
     void Input(string name) => Call(win, "Execute", Enum.Parse(Assembly.GetType("FakeSteam.Windows.PadAction")!, name));
     void Require(bool value, string what) { if (!value) throw new Exception(what); }
     Field("startupComplete", true);
     titles[1] = titles[1] with { Name = "Quest 1080\u00b0 Snowboarding" };
     titles[2] = titles[2] with { IsShortcut = false };
     titles[3] = titles[3] with { IsShortcut = false };
     library = library with
     {
         Games = titles, Recent = titles,
         Collections = [
             new SteamCollection("n64", "N64", [titles[1]]),
             new SteamCollection("gba", "GBA", [titles[0], titles[2]]),
             new SteamCollection("steam", "Steam", [titles[2], titles[3]]),
             new SteamCollection("general", "Ready to play", titles)]
     };
     var assets = new ThemeAssets(settings, library, new LauncherLog(Path.Combine(output,"search.log")));
     Field("theme", assets);
     Field("library", library);
     Field("recent", titles);
     var modes = new[] { "adventureEnabled", "xmbEnabled", "bladesEnabled", "horizonEnabled", "switchEnabled" };
     foreach (var mode in Enumerable.Range(0,7))
     {
         for (int i = 0; i < modes.Length; i++) Field(modes[i], i + 1 == Math.Min(mode, 5));
         Field("switchDark", mode == 6);
         Input("Search");
         var page = (GameSearchPage)Read(win, "gameSearch")!;
         var query = (TextBox)Read(page, "Query")!;
         var grid = (Panel)Read(page, "Results")!;
         void Snapshot(string name)
         {
             page.Measure(new Size(1280,720));
             page.Arrange(new Rect(0,0,1280,720));
             page.UpdateLayout();
             var image = new RenderTargetBitmap(1280,720,96,96,PixelFormats.Pbgra32);
             image.Render(page);
             Save(image, Path.Combine(output, $"search-{mode}-{name}.png"));
         }
         Require(grid.Children.Count == 0 && query.Text == "" && ((Border)Read(page, "KeyboardHost")!).Child is OnScreenKeyboard, "Empty keyboard page");
         if (mode == 0) Snapshot("empty");
         Input("Play");
         Require(query.Text == "q" && grid.Children.Count == 6, "Live keyboard matches");
         Input("X");
         Require(query.Text == "" && grid.Children.Count == 0, "Erase resets results");
         query.Text = "pokemon fire red";
         Require(grid.Children.Count == 1, "Accent and spacing normalization");
         query.Text = " notfound ";
         Require(grid.Children.Count == 0, "No stale matches");
         query.Text = "   ";
         Require(grid.Children.Count == 0, "Blank query");
         query.Text = "quest";
         string Label(int i) => ((DockPanel)((ContentControl)grid.Children[i]).Content).Children.OfType<TextBlock>().First().Text;
         Require(Label(0) == "N64" && Label(1) == "GBA" && Label(2) == "Steam" && Label(3) == "Non-Steam shortcut",
             "Console assignments take priority over storefront labels, with fallback for unassigned games");
         Input("Up"); Input("Up");
         Require((int)Read(page,"selected")! == 0, "Move up from keyboard to results");
         Input("Down");
         Require((int)Read(page,"selected")! == -1, "Move down to keyboard");
         Input("Search");
         Input("Details");
         Require(grid.Children.Count == 1 && (int)Read(page,"selected")! == 6, "Last page");
         Input("AddTrailer");
         Input("Next");
         Require((int)Read(page,"selected")! == 1, "Grid navigation");
         Pump(); Pump(); Pump();
         Snapshot("results");
         var keyboard = (Border)Read(page, "KeyboardHost")!;
         Require(grid.TranslatePoint(new Point(0, grid.ActualHeight), page).Y < query.TranslatePoint(new Point(),page).Y &&
             query.TranslatePoint(new Point(0,query.ActualHeight),page).Y < keyboard.TranslatePoint(new Point(),page).Y,
             "Results above the field and keyboard");
         Require(grid.Children.OfType<ContentControl>().All(tile =>
             ((Grid)((DockPanel)tile.Content).Children[2]).Children.OfType<Image>().Single().Source is not null),
             "Visible search covers loaded");
         Input("Exit");
         Require((int)Read(page,"selected")! == -1 && query.Text == "quest", "Back returns to keyboard");
         Input("Exit");
         Require(Read(win,"gameSearch") is null && Read(win,"libraryTools") is null, "Back exits search");
         Console.WriteLine($"PASS search theme {mode}");
     }
     Field("switchEnabled", false);
     Input("Search");
     var search = Read(win, "gameSearch")!;
     ((TextBox)Read(search,"Query")!).Text = "pokemon";
     Input("Search");
     Input("Play");
     Require(Read(win,"gameSearch") is null && Equals(Read(win,"detailGame"), titles[0]), "Search opens game details");
     Pump(); Pump();
     Require((bool)Read(win,"detailsOpen")!, "Details remain open after loading media");
     Call(win,"CloseDetails");
     Pump();
     Console.WriteLine("PASS open game details");
     Field("ExitResident", true);
     win.Close();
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
