using System.Reflection;
using System.IO;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FakeSteam;
using FakeSteam.Presentation;
class Check {
 const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
 static Assembly assembly=typeof(Settings).Assembly;
 [STAThread]static void Main(string[] args){
  try{
   var app=new Application();var root=Path.GetFullPath(".build/wallpaper-options-test");Directory.CreateDirectory(root);
   if(args is ["--capture",var executable,var project]){CheckLiveCapture(executable,project);return;}
   var folder=Path.Combine(root,"steamapps/workshop/content/431960/1234");Directory.CreateDirectory(folder);
   File.WriteAllText(Path.Combine(folder,"project.json"),"""{"title":"Controller options test","type":"scene","preview":"preview.gif","general":{"properties":{"accent":{"type":"color","text":"Accent color","value":"1 0 0"},"clock":{"type":"bool","text":"Clock","value":true},"speed":{"type":"slider","text":"Speed","value":5,"min":0,"max":10,"step":0.5},"look":{"type":"combo","text":"Appearance","value":1,"options":[{"label":"Night","value":1},{"label":"Day","value":2}]}}}}""");
   // Two GIF frames with an entirely black opener followed by a red image.
   File.WriteAllBytes(Path.Combine(folder, "preview.gif"), Convert.FromBase64String(
       "R0lGODlhAgACAIAAAAAAAP8AACH5BAQQAAAALAAAAAACAAIAAAIEBEEQBQAh+QQEEAAAACwAAAAAAgACAAACBAzDMAUAOw=="));
   var log=new LauncherLog(Path.Combine(root,"test.log"));var libraryType=assembly.GetType("FakeSteam.Presentation.WallpaperEngineLibrary")!;
   CheckDuplicateDiscovery(root,log,libraryType);
   var library=libraryType.GetMethod("Read")!.Invoke(null,new object[]{new[]{root},log})!;
   var pad=Activator.CreateInstance(assembly.GetType("FakeSteam.Windows.Gamepad")!,true)!;
   var settings=Settings.Load(Path.Combine(root,"launcher.json")) with{Input="keyboard"};
   var window=(Window)Activator.CreateInstance(typeof(WallpaperEnginePicker),Flags,null,new object[]{library,settings,log,pad},null)!;
   var tile = ((ListBox)Field(window, "Wallpapers")!).Items[0];
   var thumbnail = (BitmapSource)tile.GetType().GetProperty("Image")!.GetValue(tile)!;
   var pixel = new byte[4];
   new FormatConvertedBitmap(thumbnail, PixelFormats.Bgra32, null, 0).CopyPixels(new Int32Rect(0, 0, 1, 1), pixel, 4, 0);
   Require(pixel[2] > 200 && pixel[1] < 30 && pixel[0] < 30, "The grid skips a blank GIF opener and shows the visible preview frame");
   Require(Equals(((Button)Field(window,"ImportButton")!).Content,"Use live scene")&&
      ((FrameworkElement)Field(window,"DurationRow")!).Visibility==Visibility.Collapsed,
      "Scenes offer live playback without a recording length");
   window.Width=1280;window.Height=900;window.Measure(new Size(1280,900));window.Arrange(new Rect(0,0,1280,900));window.UpdateLayout();
   Invoke(window,"ShowWallpaperOptions");
   var values=(Dictionary<string,object>)Invoke(window,"WallpaperPropertyValues")!;
   Require((bool)values["clock"]==false,"Clock defaults off");Require((string)values["accent"]=="1 0 0","Color reads normalized Wallpaper Engine format");
   var options=(Panel)Field(window,"WallpaperOptions")!;
   var clock=options.Children.OfType<Border>().SelectMany(row=>((Panel)row.Child).Children.OfType<CheckBox>()).Single();
   clock.ApplyTemplate();
   var clockState=(TextBlock)clock.Template.FindName("StateText",clock);
   Require(Equals(clock.Content,"Clock")&&clockState.Text=="Off","Wallpaper switches display the setting name and shared Off state");
   Action(window,"Play");var picker=Field(window,"colorPicker")!;Require(picker is not null,"A opens visual color picker");
   Action(window,"Next");Require((Color)picker!.GetType().GetProperty("Value")!.GetValue(picker)! ==Colors.Black,"D-pad selects color preset");
   Action(window,"Exit");Require(Field(window,"colorPicker") is null,"B cancels color picker");
   Require((string)((Dictionary<string,object>)Invoke(window,"WallpaperPropertyValues")!)["accent"]=="1 0 0","Cancel preserves original color");
   Action(window,"Play");picker=Field(window,"colorPicker")!;Action(window,"Next");Action(window,"Play");
   Require((string)((Dictionary<string,object>)Invoke(window,"WallpaperPropertyValues")!)["accent"]=="0 0 0","A applies color in export format");
   Action(window,"Play");picker=Field(window,"colorPicker")!;
   var hex=(TextBox)Field(picker,"hex")!;hex.Text="#4080FF";Action(window,"Play");
   CultureInfo.CurrentCulture=CultureInfo.GetCultureInfo("fr-FR");
   var encoded=(string)((Dictionary<string,object>)Invoke(window,"WallpaperPropertyValues")!)["accent"];
   Require(encoded=="0.25098 0.501961 1","Hex color exports culture-independent RGB");
   Action(window,"Play");picker=Field(window,"colorPicker")!;hex=(TextBox)Field(picker,"hex")!;hex.Text="invalid";Action(window,"Play");Require(Field(window,"colorPicker") is not null,"Invalid hex does not silently apply");Action(window,"X");
   Action(window,"Down");Action(window,"Next");Action(window,"Down");Action(window,"Previous");Action(window,"Down");Action(window,"Previous");
   var changed=(Color)picker!.GetType().GetProperty("Value")!.GetValue(picker)!;Require(changed!=Color.FromRgb(64,128,255),"Controller adjusts hue, saturation and brightness");
   ((FrameworkElement)picker).Width=760;((FrameworkElement)picker).MaxHeight=820;Shot((FrameworkElement)picker,".build/wallpaper-color-picker.png");Action(window,"Play");
   Action(window,"Down");Action(window,"Play");Require((bool)((Dictionary<string,object>)Invoke(window,"WallpaperPropertyValues")!)["clock"],"Controller toggles booleans");
   Require(clockState.Text=="On","Wallpaper switches display the shared On state after input");
   Action(window,"Down");Action(window,"Next");Require((double)((Dictionary<string,object>)Invoke(window,"WallpaperPropertyValues")!)["speed"]==5.5,"Controller adjusts slider in wallpaper step size");
   Action(window,"Down");Action(window,"Next");Require(((System.Text.Json.JsonElement)((Dictionary<string,object>)Invoke(window,"WallpaperPropertyValues")!)["look"]).GetInt32()==2,"Controller cycles choices preserving numeric values");
   var xmb=new XmbMenu();var stage=(Canvas)Field(xmb,"stage")!;Require(!stage.Children.OfType<System.Windows.Shapes.Path>().Any(),"XMB contains no generated waves");
      var condition=assembly.GetType("FakeSteam.Presentation.WallpaperOptionCondition")!.GetMethod("Visible")!;
   var choices=new Dictionary<string,object>{{"showclock",false},{"mode",System.Text.Json.JsonSerializer.SerializeToElement("0")},{"night",true}};
   bool Visible(string expression)=>(bool)condition.Invoke(null,new object[]{expression,choices})!;
   Require(!Visible("showclock.value")&&Visible("!showclock.value && mode.value == 0"),"Conditional options follow boolean and numeric-string mode values");
   Require(Visible("(night.value || showclock.value) && mode != 2")&&!Visible("false"),"Nested wallpaper conditions and hidden controls");
   Require(Visible("unsupported + expression"),"Unsupported conditions remain accessible");
   var command=(System.Diagnostics.ProcessStartInfo)assembly.GetType("FakeSteam.Presentation.WallpaperImport")!.GetMethod("PropertyCommand",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,new object[]{"C:/test/wallpaper64.exe","SteamBoy test window",new Dictionary<string,object>{{"accent","0.25 0.5 1"}}})!;
   Require(command.ArgumentList.Count==0&&command.Arguments.Contains("RAW~({\"accent\":\"0.25 0.5 1\"})~END")&&!command.Arguments.Contains("\\\""),"Wallpaper Engine receives literal raw JSON quotes");
      File.WriteAllText(Path.Combine(folder,"project.json"),"""{"title":"Custom color modes","type":"scene","file":"scene.pkg","general":{"properties":{"schemecolor":{"type":"color","text":"Scheme color","value":"1 0 0"},"background":{"type":"combo","text":"Background","value":"-1","options":[{"label":"Auto (by month)","value":"-1"},{"label":"Scheme color","value":"0"}]}}}}""");
   File.WriteAllText(Path.Combine(folder,"scene.pkg"),"synthetic asset");
   Invoke(window,"LoadWallpaperOptions");Invoke(window,"ShowWallpaperOptions");Action(window,"Play");picker=Field(window,"colorPicker")!;((TextBox)Field(picker,"hex")!).Text="#0040FF";Action(window,"Play");
   var custom=(Dictionary<string,object>)Invoke(window,"WallpaperPropertyValues")!;
   Require(((System.Text.Json.JsonElement)custom["background"]).GetString()=="0","Applying scheme color selects custom background mode");
   Invoke(window,"SaveWallpaperOptions",Path.Combine(folder,"project.json"));Invoke(window,"LoadWallpaperOptions");
   var restored=(Dictionary<string,object>)Invoke(window,"WallpaperPropertyValues")!;Require((string)restored["schemecolor"]=="0 0.25098 1"&&((System.Text.Json.JsonElement)restored["background"]).GetString()=="0","Wallpaper colors and modes persist on reopen");
   var prepare=assembly.GetType("FakeSteam.Presentation.WallpaperImport")!.GetMethod("PrepareProject",BindingFlags.Static|BindingFlags.NonPublic)!;
   var prepared=(string)prepare.Invoke(null,new object[]{Path.Combine(folder,"project.json"),Path.Combine(root,"prepared"),restored,CancellationToken.None})!;
   var doc=System.Text.Json.JsonDocument.Parse(File.ReadAllText(prepared));Require(doc.RootElement.GetProperty("general").GetProperty("properties").GetProperty("schemecolor").GetProperty("value").GetString()=="0 0.25098 1","Color settings embedded before renderer startup");
   Require(File.ReadAllText(Path.Combine(Path.GetDirectoryName(prepared)!,"scene.pkg"))=="synthetic asset","Recording project retains scene assets");
   Require(System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(folder,"project.json"))).RootElement.GetProperty("general").GetProperty("properties").GetProperty("schemecolor").GetProperty("value").GetString()=="1 0 0","Installed wallpaper remains unchanged");
   restored["schemecolor"]="0 1 0";var different=(string)prepare.Invoke(null,new object[]{Path.Combine(folder,"project.json"),Path.Combine(root,"prepared"),restored,CancellationToken.None})!;Require(different!=prepared,"Different colors cannot reuse renderer preset cache");
   window.Close();Console.WriteLine("PASS Wallpaper options");
  }catch(Exception e){Console.Error.WriteLine(e);Environment.ExitCode=1;}
 }

 static void CheckDuplicateDiscovery(string root,LauncherLog log,Type libraryType)
 {
    var first=Path.Combine(root,"duplicates-first");
    var second=Path.Combine(root,"duplicates-second");
    const string same="""{"title":"Neon Sunset","type":"scene","file":"scene.json","description":"An animated sunset."}""";
    Write(first,"steamapps/workshop/content/431960/100",same);
    Write(second,"steamapps/workshop/content/431960/100",same);
    Write(second,"steamapps/common/wallpaper_engine/projects/backup/100",same);
    Write(second,"steamapps/common/wallpaper_engine/projects/myprojects/export",
       """{"title":"Exported project","type":"scene","workshopid":"100"}""");
    Write(second,"steamapps/common/wallpaper_engine/projects/defaultprojects/neon_sunset",
       """{"title":"Neon Sunset","type":"scene","file":"scene.json","description":"An animated sunset.\n\nBuilt-in edition."}""");
    Write(second,"steamapps/common/wallpaper_engine/projects/templates/ignore",same);
    Write(second,"steamapps/common/wallpaper_engine/projects/myprojects/unrelated",
       """{"title":"Neon Sunset","type":"scene","file":"scene.json","description":"An unrelated project."}""");
    var result=libraryType.GetMethod("Read")!.Invoke(null,new object[]{new[]{first,second,first},log})!;
    var entries=((System.Collections.IEnumerable)libraryType.GetProperty("Wallpapers")!.GetValue(result)!).Cast<object>().ToArray();
    var projects=entries.Select(item=>(string)item.GetType().GetProperty("Project")!.GetValue(item)!).ToArray();
    Require(projects.Length==2&&projects.Any(path=>path.StartsWith(first))&&projects.Any(path=>path.Contains("unrelated")),
       "Workshop copies, backups and bundled editions collapse while unrelated same-title projects remain");

    static void Write(string library,string directory,string json)
    {
       var path=Path.Combine(library,directory);
       Directory.CreateDirectory(path);
       File.WriteAllText(Path.Combine(path,"project.json"),json);
    }
 }

 static void CheckLiveCapture(string executable,string project)
 {
    var window=new Window{Width=320,Height=240,WindowStyle=WindowStyle.None,ShowActivated=false,
       ShowInTaskbar=false,WindowStartupLocation=WindowStartupLocation.Manual,Left=100,Top=100,
       Topmost=true,Background=Brushes.Black};
    window.Loaded+=async (_,_) =>
    {
       try{await CheckEngine(executable,project,window);}
       catch(Exception exception){Console.Error.WriteLine(exception);Environment.ExitCode=1;}
       finally{window.Close();}
    };
    window.ShowDialog();
 }

 static async Task CheckEngine(string executable,string project,Window launcher)
 {
    var import=assembly.GetType("FakeSteam.Presentation.WallpaperImport")!;
    var desktop=assembly.GetType("FakeSteam.Windows.Desktop")!;
    var name="SteamBoy smoke "+Guid.NewGuid().ToString("N")[..10];
    var cmd=import.GetMethod("Command",BindingFlags.Static|BindingFlags.NonPublic)!;
    using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(18));
    cmd.Invoke(null,new object[]{executable,new[]{"-control","openWallpaper","-file",project,"-playInWindow",name,
       "-width","320","-height","240","-borderless","true","-activate","false","-x","-4096"}});
    try
    {
       var hwnd=await (Task<IntPtr>)import.GetMethod("FindRendererWindow",BindingFlags.Static|BindingFlags.NonPublic)!
          .Invoke(null,new object[]{name,timeout.Token})!;
       var bounds=desktop.GetMethod("BackgroundWindowBounds",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,new object[]{launcher})!;
       await Task.Run(() => desktop.GetMethod("PlaceBackgroundWindow",BindingFlags.Static|BindingFlags.NonPublic)!
          .Invoke(null,new[]{(object)hwnd,bounds}),timeout.Token);
       var captureType=assembly.GetType("FakeSteam.Presentation.WallpaperWindowCapture")!;
       var read=captureType.GetMethod("ReadFrame")!;
       var present=captureType.GetMethod("TryPresent",BindingFlags.Static|BindingFlags.NonPublic)!;
       WriteableBitmap? image=null;
       await Task.Run(async () =>
       {
          using var capture=(IDisposable)Activator.CreateInstance(captureType,new object[]{hwnd})!;
          var first=await ChangedFrame();
          await launcher.Dispatcher.InvokeAsync(() =>
          {
             launcher.Width=513;launcher.Height=277;launcher.UpdateLayout();
             bounds=desktop.GetMethod("BackgroundWindowBounds",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,new object[]{launcher})!;
             desktop.GetMethod("MoveBackgroundWindow",BindingFlags.Static|BindingFlags.NonPublic)!
                .Invoke(null,new[]{(object)hwnd,bounds,false});
          });
          await ChangedFrame(first);
          Console.WriteLine("PASS Wallpaper Engine frames advance on a capture worker and recover after resizing");

          async Task<(int Width,int Height)> ChangedFrame((int Width,int Height)? previous=null)
          {
             string? firstHash=null;
             for(var i=0;i<85;i++)
             {
                await Task.Delay(55,timeout.Token);
                var pending=(Task)read.Invoke(capture,new object[]{timeout.Token})!;
                await pending;
                var frame=pending.GetType().GetProperty("Result")!.GetValue(pending);
                if(frame is null)continue;
                var presented=await launcher.Dispatcher.InvokeAsync(() =>
                {
                   object?[] args=[frame,image];
                   if(!(bool)present.Invoke(null,args)!)return (Size:(Width:0,Height:0),Hash:(string?)null);
                   image=(WriteableBitmap)args[1]!;
                   if(launcher.Content is not Image displayed)launcher.Content=displayed=new Image();
                   displayed.Source=image;
                   var pixels=new byte[image.PixelWidth*image.PixelHeight*4];
                   image.CopyPixels(pixels,image.PixelWidth*4,0);
                   return (Size:(Width:image.PixelWidth,Height:image.PixelHeight),
                      Hash:(string?)Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(pixels)));
                });
                if(presented.Hash is null||presented.Size==previous)continue;
                if(firstHash is not null&&presented.Hash!=firstHash)return presented.Size;
                firstHash=presented.Hash;
             }
             throw new TimeoutException("Wallpaper Engine did not supply changing frames at the requested size.");
          }
       },timeout.Token);
    }
    finally{cmd.Invoke(null,new object[]{executable,new[]{"-control","closeWallpaper","-location",name}});}
 }
 static object? Field(object o,string n)=>o.GetType().GetField(n,Flags)!.GetValue(o);
 static object? Invoke(object o,string n,params object[] args)=>o.GetType().GetMethod(n,Flags)!.Invoke(o,args);
 static void Action(object o,string action){var m=o.GetType().GetMethod("NavigateWallpaperOptions",Flags)!;m.Invoke(o,new[]{Enum.Parse(m.GetParameters()[0].ParameterType,action)});}
 static void Require(bool ok,string message){if(!ok)throw new Exception(message);Console.WriteLine("PASS "+message);}
 static void Shot(FrameworkElement view,string file){view.Measure(new Size(760,820));view.Arrange(new Rect(0,0,760,820));view.UpdateLayout();var bmp=new RenderTargetBitmap((int)view.ActualWidth,(int)view.ActualHeight,96,96,PixelFormats.Pbgra32);bmp.Render(view);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));using var output=File.Create(file);encoder.Save(output);}
}





