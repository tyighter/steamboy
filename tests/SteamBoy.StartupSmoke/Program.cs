using System.IO;
using System.Reflection;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using FakeSteam;
using FakeSteam.Presentation;
using FakeSteam.Steam;
class Check {
 const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
 [STAThread]static void Main(){
  var root=Path.GetFullPath(".build/startup-runtime");Directory.CreateDirectory(root);File.WriteAllText(Path.Combine(root,"theme.json"),"\"xmb\"");
  foreach(var name in new[]{"launchbox-catalog.zip","launchbox-metadata.json","launchbox-media.json","launchbox-matches.json"})File.Copy(Path.GetFullPath("library-data/runtime/"+name),Path.Combine(root,name),true);
  var defaultConfig=typeof(App).GetMethod("DefaultConfig",BindingFlags.NonPublic|BindingFlags.Static)!;
  var portableRoot=Path.GetFullPath(".build/portable-empty");
  Require((string)defaultConfig.Invoke(null,new object[]{Path.Combine(portableRoot,"dist","SteamBoy.exe")})! == Path.Combine(portableRoot,"library-data","runtime","launcher.json"),"Missing project data still resolves locally without AppData fallback");
  Require((string)defaultConfig.Invoke(null,new object[]{Path.Combine(portableRoot,"SteamBoy.exe")})! == Path.Combine(portableRoot,"library-data","runtime","launcher.json"),"Standalone copies keep data beside their executable");
  var storage=typeof(App).Assembly.GetType("FakeSteam.PortableStorage")!;
  storage.GetMethod("Configure",BindingFlags.NonPublic|BindingFlags.Static)!.Invoke(null,new object[]{root});
  Require(Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar)==Path.Combine(root,"temp"),"Temporary storage is project-local");
  var app=new Application();var settings=Settings.Load(Path.Combine(root,"launcher.json")) with{Input="keyboard",AnimateWallpaper=false,ThemePath=Path.GetFullPath("assets/SteamTheme")};
  var watch=Stopwatch.StartNew();var window=new LauncherWindow(settings,new LauncherLog(Path.Combine(root,"check.log")));
  var ready=typeof(LauncherWindow).GetEvent("StartupReady",Hidden)!;ready.GetAddMethod(true)!.Invoke(window,new object[]{new EventHandler(async(_,_)=>{
   try{
    Require(window.ForceCursor&&window.Cursor==System.Windows.Input.Cursors.None,"Cursor starts hidden");
    Invoke(window,"HidePointer");
    window.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice,Environment.TickCount){RoutedEvent=System.Windows.Input.Mouse.PreviewMouseMoveEvent});
    Require(window.ForceCursor&&window.Cursor==System.Windows.Input.Cursors.None,"Synthetic mouse events without physical movement keep cursor hidden");
    Console.WriteLine("XMB ready after "+watch.ElapsedMilliseconds+" ms");
    await window.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ContextIdle);
    Require(((Panel)Field(window,"Cases")).Children.Count==0&&((Panel)Field(window,"CollectionsRow")).Children.Count==0,"XMB startup creates no hidden 3D shelves");
    Require(((FrameworkElement)Field(window,"XmbView")).IsVisible,"XMB home renders while shelves deferred");
    Invoke(window,"ApplyTheme",0);await window.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ContextIdle);
    Require(((Panel)Field(window,"Cases")).Children.Count>0,"Switching to Standard builds its shelves");
    Invoke(window,"ApplyTheme",2);var reveal=Stopwatch.StartNew();Invoke(window,"ResetToHome");await window.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ContextIdle);Console.WriteLine("Resident home reset "+reveal.ElapsedMilliseconds+" ms");
    var clientBounds=typeof(App).Assembly.GetType("FakeSteam.Windows.Desktop")!
        .GetMethod("ClientWindowBounds",BindingFlags.NonPublic|BindingFlags.Static)!;
    var bounds=(System.Drawing.Rectangle)clientBounds.Invoke(null,[window])!;
    var task=(Task)typeof(App).GetMethod("StartBoot",BindingFlags.NonPublic|BindingFlags.Static)!.Invoke(null,[true,bounds])!;await task;
    var boot=(Window)task.GetType().GetProperty("Result")!.GetValue(task)!;
    try{
     Require(boot.Dispatcher.Thread.ManagedThreadId!=Thread.CurrentThread.ManagedThreadId,"Startup animation owns an independent UI thread");
     var bootBounds=await boot.Dispatcher.InvokeAsync(()=>(System.Drawing.Rectangle)clientBounds.Invoke(null,[boot])!);
     Require(!bounds.IsEmpty&&bootBounds==bounds,"Startup animation covers the launcher client area on the same display");
     int ticks=0;DispatcherTimer? timer=null;await boot.Dispatcher.InvokeAsync(()=>{timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(20)};timer.Tick+=(_,_)=>Interlocked.Increment(ref ticks);timer.Start();});
     Thread.Sleep(300);Require(Volatile.Read(ref ticks)>=5,"Animation dispatcher keeps running while home UI is busy");
     await boot.Dispatcher.InvokeAsync(()=>timer!.Stop());
    }finally{await boot.Dispatcher.InvokeAsync(boot.Close);}
    var actionType=typeof(LauncherWindow).Assembly.GetType("FakeSteam.Windows.PadAction")!;
    Invoke(window,"ApplyTheme",0);typeof(LauncherWindow).GetField("settingsOpen",Hidden)!.SetValue(window,true);Invoke(window,"Render",false);
    await window.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ContextIdle);
    var categories = (StackPanel)Field(window,"SettingsCategoryRail");
    int Category(string name) => categories.Children.OfType<Button>().ToList().FindIndex(button => Equals(button.Content,name));
    Require(Equals(categories.Children.OfType<Button>().Last().Content,"System"),"System is the bottom settings category");
    var storeRoles = typeof(SteamCollection).Assembly.GetType("FakeSteam.Steam.CollectionRoles")!;
    var builtInSteam = ((SteamLibrary)Field(window,"library")).Collections.Single(collection => collection.Id == "steamboy:installed-steam");
    var roles = Activator.CreateInstance(storeRoles, Hidden, null, [settings], null)!;
    bool OnConsoleShelf(SteamCollection collection) => (bool)storeRoles.GetMethod("IsConsole", Hidden)!.Invoke(roles, [collection])!;
    Require(OnConsoleShelf(builtInSteam) && OnConsoleShelf(new("epic-fixture", "Epic Games", [])),
        "Steam and Epic Games collections use the console shelf");
    Require(builtInSteam.Games.Count > 0 && builtInSteam.Games.All(game => !game.IsShortcut && game.InstallDirectory is not null),
        "Steam collection contains installed Steam titles and excludes shortcuts");
    var assets = (ThemeAssets)Field(window,"theme");
    Require(Path.GetFileName(assets.CollectionCover(builtInSteam)) == "Steam.png" &&
        Path.GetFileName(assets.CollectionCover(new("epic-fixture", "Epic Games", []))) == "Epic.png",
        "Steam and Epic Games resolve their supplied collection covers");
    Invoke(window,"SelectSettingsCategory",Category("Library"),true);
    Require(((FrameworkElement)Field(window,"EpicGamesRow")).IsVisible && Category("Epic Games") < 0,
        "Epic importing is a Library setting");
    await (Task)Field(window, "releaseCheck");
    var flag = (Button)Field(window, "SettingsUpdateFlag");
    var quit = (FrameworkElement)Field(window, "QuitSettingsRow");
    var updateType = typeof(LauncherWindow).Assembly.GetType("FakeSteam.Windows.ReleaseUpdate")!;
    var update = Activator.CreateInstance(updateType, new Version(0, 1, 3), new Uri("https://github.com/tyighter/steamboy/releases"), 1L, "")!;
    Invoke(window, "SetAvailableUpdate", update);
    Require(flag.IsVisible && ((TextBlock)Field(window, "SettingsUpdateText")).Text.Contains("0.1.3"),
        "Settings shows the available update version outside the System category");
    Require(flag.Parent is StackPanel railActions && railActions.Children.IndexOf(flag) + 1 == railActions.Children.IndexOf(quit),
        "The update button is directly above Quit");
    void VerifyUpdateMenu(Action open)
    {
     var opened = false;
     var closeSheet = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
     closeSheet.Tick += (_, _) =>
     {
      var sheet = app.Windows.Cast<Window>().FirstOrDefault(item => item.GetType().Name == "ControllerSheet");
      if (sheet is null) return;
      opened = ((ListBox)Field(sheet, "Rows")).Items.Cast<string>().Contains("Download and install SteamBoy 0.1.3");
      sheet.Close();
     };
     closeSheet.Start();
     try { open(); } finally { closeSheet.Stop(); }
     Require(opened, "The update button opens the update menu");
    }
    VerifyUpdateMenu(() => flag.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
    Invoke(window, "SelectSettingsCategory", Category("System"), false);
    Invoke(window, "NavigateSettingsCategories", Enum.Parse(actionType, "Down"));
    Require(Field(window, "settingsRailAction").ToString() == "Update", "Controller moves from System to Update");
    VerifyUpdateMenu(() => Invoke(window, "NavigateSettingsCategories", Enum.Parse(actionType, "Play")));
    Invoke(window, "NavigateSettingsCategories", Enum.Parse(actionType, "Down"));
    Require(Field(window, "settingsRailAction").ToString() == "Quit", "Controller moves from Update to Quit");
    Invoke(window, "NavigateSettingsCategories", Enum.Parse(actionType, "Up"));
    Require(Field(window, "settingsRailAction").ToString() == "Update", "Controller moves back from Quit to Update");
    typeof(LauncherWindow).GetMethod("SetAvailableUpdate", Hidden)!.Invoke(window, [null]);
    Require(flag.Visibility == Visibility.Collapsed && Field(window, "settingsRailAction").ToString() == "Quit",
        "Settings hides the update button and returns controller selection to Quit when no update is available");
    Invoke(window,"SelectSettingsCategory",Category("System"),true);
    Require(((FrameworkElement)Field(window,"QuitSettingsRow")).Visibility==Visibility.Visible,"Quit is available in System");
    Require(((FrameworkElement)Field(window,"FirstRunSetupRow")).IsVisible,"Steam and artwork setup can be reopened from System");
    Invoke(window,"SelectSettingsCategory",Category("Console collections"),true);
    var pcConsolidation = (FrameworkElement)Field(window, "MergePcCollectionsRow");
    Require(ReferenceEquals(((Panel)pcConsolidation.Parent).Children.OfType<FrameworkElement>().First(row => row.IsVisible), pcConsolidation),
        "PC consolidation is the first visible setting in Console collections");
    Require(((FrameworkElement)Field(window,"NoSteamLogosRow")).IsVisible &&
        ((FrameworkElement)Field(window,"ConsoleNamesRow")).IsVisible,"Console settings contain the logo toggle and name editor");
    var pcSwitch = (CheckBox)Field(window, "MergePcCollectionsCheck");
    var logoSwitch = (CheckBox)Field(window, "noSteamLogosCheck");
    pcSwitch.ApplyTemplate();
    logoSwitch.ApplyTemplate();
    Require(ReferenceEquals(pcSwitch.Template, logoSwitch.Template), "Settings use a shared switch template");
    var toggleState = (TextBlock)pcSwitch.Template.FindName("StateText", pcSwitch);
    var toggleTrack = (Border)pcSwitch.Template.FindName("Track", pcSwitch);
    var toggleThumb = (System.Windows.Shapes.Ellipse)pcSwitch.Template.FindName("Thumb", pcSwitch);
    var pcChecked = pcSwitch.IsChecked;
    pcSwitch.SetCurrentValue(CheckBox.IsCheckedProperty, false);
    Require(toggleState.Text == "Off" && toggleThumb.HorizontalAlignment == HorizontalAlignment.Left &&
        toggleTrack.BorderBrush.ToString() == "#FF9E9E9E", "Off uses a gray outlined track and a left thumb");
    pcSwitch.SetCurrentValue(CheckBox.IsCheckedProperty, true);
    Require(toggleState.Text == "On" && toggleThumb.HorizontalAlignment == HorizontalAlignment.Right &&
        toggleTrack.Background.ToString() == "#FF67B4C3", "On uses a cyan track and a right thumb");
    pcSwitch.SetCurrentValue(CheckBox.IsCheckedProperty, pcChecked);
    var currentLibrary = (SteamLibrary)Field(window, "library");
    var libraryField = typeof(LauncherWindow).GetField("library", Hidden)!;
    try
    {
     var activeConsole = new SteamCollection("n64-fixture", "N64", [builtInSteam.Games[0]]);
     libraryField.SetValue(window, currentLibrary with
     {
      Collections = [activeConsole, new("empty-fixture", "Master System", []), builtInSteam]
     });
     Invoke(window, "UpdateConsoleNames");
     var consolePanel = (StackPanel)Field(window, "consoleNamesPanel");
     var nameRows = consolePanel.Children.OfType<Border>().Select(border => (Grid)border.Child).ToArray();
     Require(nameRows.Length == 2 && nameRows.All(row => row.Children.OfType<TextBlock>().Single().Text != "Sega Master System"),
         "Console settings only list collections with games");
     var n64 = nameRows.Single(row => row.Children.OfType<TextBlock>().Single().Text == "Nintendo 64");
     var capsule = n64.Children.OfType<Button>().Single();
     var editor = n64.Children.OfType<TextBox>().Single();
     Require(Equals(capsule.Content, "N64") && Grid.GetColumn(capsule) == 1 && capsule.Visibility == Visibility.Visible,
         "The official console name sits alongside the current collection name");
     capsule.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
     Require(editor.Visibility == Visibility.Visible && capsule.Visibility == Visibility.Collapsed && editor.Text == "N64",
         "Clicking the capsule opens an inline field prefilled with the collection name");
     editor.Text = "Unsaved name";
     Invoke(window, "NavigateConsoleNames", Enum.Parse(actionType, "Exit"));
     Require(capsule.Visibility == Visibility.Visible && Equals(capsule.Content, "N64"),
         "Cancelling inline rename restores the capsule");
    }
    finally
    {
     libraryField.SetValue(window, currentLibrary);
     Invoke(window, "UpdateConsoleNames");
    }
    Invoke(window,"SelectSettingsCategory",0,true);
    var order=(Array)typeof(LauncherWindow).GetProperty("SettingsNavigation",Hidden)!.GetValue(window)!;
    Require(order.GetValue(0)!.ToString()=="Theme" && !order.Cast<object>().Any(row=>row.ToString()=="QuitCompletely"),"Controller order is limited to the active category");
    Require(((FrameworkElement)Field(window,"AdventurePixelDetailRow")).Visibility==Visibility.Collapsed,"Standard hides Adventure-only settings");
    Require(((FrameworkElement)Field(window,"SettingsPanel")).IsVisible,"Grouped settings are actually visible");
    Shot(window,".build/settings-standard.png");
    var dialogTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(150)};
    dialogTimer.Tick+=(_,_)=>{
     var sheet=app.Windows.Cast<Window>().FirstOrDefault(w=>w.GetType().Name=="ControllerSheet");if(sheet is null)return;
     dialogTimer.Stop();
     try{var rows=(ListBox)Field(sheet,"Rows");Require(rows.Items.Cast<string>().SequenceEqual(new[]{"Close launcher","Quit completely","Cancel"}),"Quit dialog offers close, complete quit, and cancel");Shot(sheet,".build/settings-quit-dialog.png");}
     finally{sheet.Close();}
    };
    dialogTimer.Start();Invoke(window,"OpenQuitMenu");Require(window.IsVisible,"Cancelling Quit leaves launcher open");
    Invoke(window,"ApplyTheme",3);await window.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ContextIdle);
    Invoke(window,"SelectSettingsCategory",Category("System"),true);
    Require(((FrameworkElement)Field(window,"QuitSettingsRow")).Visibility==Visibility.Visible,"Blades keeps Quit in System");
    Require(((FrameworkElement)Field(window,"HomeTrailersRow")).Visibility==Visibility.Collapsed,"Blades hides unsupported home hover-trailer controls");
    Shot(window,".build/settings-blades.png");
    Invoke(window,"ApplyTheme",1);await window.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ContextIdle);
    Invoke(window,"SelectSettingsCategory",2,true);
    Require(((FrameworkElement)Field(window,"AdventureAmbienceRow")).Visibility==Visibility.Visible,"Adventure exposes ambience in Sound");
    Invoke(window,"SelectSettingsCategory",0,true);
    Require(((FrameworkElement)Field(window,"AdventurePixelDetailRow")).Visibility==Visibility.Visible,"Adventure exposes pixel detail in Appearance");
    Require(((FrameworkElement)Field(window,"WallpaperSettingsRow")).Visibility==Visibility.Collapsed,"Adventure hides unused wallpaper settings");
    var adventureOrder=(Array)typeof(LauncherWindow).GetProperty("SettingsNavigation",Hidden)!.GetValue(window)!;
    Require(!adventureOrder.Cast<object>().Any(r=>r.ToString() is "Wallpaper" or "HomeTrailers" or "TrailerDelay"),"Controller navigation skips hidden theme settings");
    await Task.Delay(200);window.UpdateLayout();
    var panel=(FrameworkElement)Field(window,"SettingsPanel");var overlay=(FrameworkElement)Field(window,"SettingsOverlay");
    Console.WriteLine($"Settings after theme switch: {panel.Visibility}, visible {panel.IsVisible}, width {panel.ActualWidth}, height {panel.ActualHeight}; overlay {overlay.Visibility} {overlay.ActualWidth}");
    Require(panel.IsVisible&&panel.ActualWidth>300,"Settings remain visible after leaving Blades");
    Shot(window,".build/settings-adventure.png");
    typeof(LauncherWindow).GetField("startupComplete",Hidden)!.SetValue(window,true);
    Invoke(window,"ResetToHome");Invoke(window,"ApplyTheme",0);await window.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ContextIdle);
    bool Begin(Point point,object source,bool native=false)=>(bool)typeof(LauncherWindow).GetMethod("BeginPointerGesture",Hidden)!.Invoke(window,new object[]{point,source,native})!;
    var covers=(Panel)Field(window,"Cases");
    Require(Begin(new Point(300,400),covers),"Mouse-style Moonlight drag starts on the game shelf");
    Invoke(window,"MovePointerGesture",new Point(220,400));Invoke(window,"EndPointerGesture");
    Require((int)Field(window,"recentIndex")==1&&!(bool)Field(window,"detailsOpen"),"Swiping moves selection without opening the cover");
    Invoke(window,"ResetToHome");await window.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ContextIdle);
    Require(Begin(new Point(300,400),covers,true),"Native touch starts on the game shelf");Invoke(window,"MovePointerGesture",new Point(300,300));Invoke(window,"EndPointerGesture");
    Require(Field(window,"shelf").ToString()=="Collections","Upward touch swipe reaches Collections");
    Invoke(window,"ResetToHome");await window.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ContextIdle);
    var tile=covers.Children.OfType<FrameworkElement>().First();Require(Begin(new Point(300,400),tile),"Cover tap is deferred until release");Invoke(window,"MovePointerGesture",new Point(302,402));Invoke(window,"EndPointerGesture");
    Require((bool)Field(window,"detailsOpen"),"A stationary cover tap still opens game details");Invoke(window,"CloseDetails");
    typeof(LauncherWindow).GetField("settingsOpen",Hidden)!.SetValue(window,true);Invoke(window,"Render",false);window.UpdateLayout();
    Invoke(window,"SelectSettingsCategory",0,true);
    var scroll=(ScrollViewer)Field(window,"SettingsScroll");scroll.MaxHeight=200;scroll.ScrollToTop();window.UpdateLayout();
    Require(scroll.PanningMode!=PanningMode.None,"Settings supports native finger scrolling");
    Require(!Begin(new Point(300,400),scroll,true),"Native settings scrolling stays with the ScrollViewer");
    Require(!Begin(new Point(300,400),Field(window,"DiscStrengthSlider")),"Sliders retain their existing drag interaction");
    Require(Begin(new Point(300,500),scroll),"Moonlight mouse-style settings drag is supported");Invoke(window,"MovePointerGesture",new Point(300,300));Invoke(window,"EndPointerGesture");await window.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ContextIdle);
    Require(scroll.VerticalOffset>0,"Dragging settings moves the scroll position");scroll.ClearValue(FrameworkElement.MaxHeightProperty);
    Invoke(window,"ResetToHome");Invoke(window,"ApplyTheme",2);Require(Begin(new Point(300,400),Field(window,"XmbView")),"XMB accepts swipe input");Invoke(window,"MovePointerGesture",new Point(220,400));Invoke(window,"EndPointerGesture");Require((int)Field(window,"xmbColumn")==1,"XMB horizontal swipe changes collection columns");
    Invoke(window,"ApplyTheme",3);Invoke(window,"ResetToHome");Require(Begin(new Point(300,400),Field(window,"BladesView")),"Blades accepts swipe input");Invoke(window,"MovePointerGesture",new Point(220,400));Invoke(window,"EndPointerGesture");Require((int)Field(window,"bladesPage")==2,"Blades horizontal swipe switches blades");
    Invoke(window,"ApplyTheme",1);Invoke(window,"ResetToHome");Require(Begin(new Point(300,400),Field(window,"AdventureHost"),true),"Adventure accepts a finger drag");Invoke(window,"MovePointerGesture",new Point(370,400));Require(((Vector)Field(window,"touchMovement")).X>.5,"Adventure drag supplies walking direction");Invoke(window,"EndPointerGesture");Require(((Vector)Field(window,"touchMovement")).LengthSquared==0,"Lifting a finger stops Adventure walking");
    async Task SimulateAppDeactivation()
    {
     var hwnd = new System.Windows.Interop.WindowInteropHelper(window).Handle;
     Invoke(window, "DisplayMessage", hwnd, 0x001C, IntPtr.Zero, IntPtr.Zero, false);
     await window.Dispatcher.InvokeAsync(() => {}, DispatcherPriority.ContextIdle);
    }
    var owned = new Window { Owner = window, Width = 300, Height = 160, ShowInTaskbar = false };
    try
    {
     owned.Show();
     owned.Activate();
     await SimulateAppDeactivation();
     Require(owned.IsActive && window.WindowState == WindowState.Normal, "Owned dialogs keep fullscreen SteamBoy open");
    }
    finally { owned.Close(); }

    var other = new Window { Width = 300, Height = 160 };
    var fullscreen = typeof(LauncherWindow).GetField("fullscreen", Hidden)!;
    try
    {
     other.Show();
     other.Topmost = true;
     other.Activate();
     fullscreen.SetValue(window, false);
     await SimulateAppDeactivation();
     Require(other.IsActive && window.WindowState == WindowState.Normal, "Windowed SteamBoy stays open while another window has focus");

     fullscreen.SetValue(window, true);
     window.Topmost = true;
     other.Activate();
     await SimulateAppDeactivation();
     for (var attempt = 0; attempt < 10 && window.WindowState != WindowState.Minimized; attempt++)
      await Task.Delay(50);
     Require(other.IsActive && window.WindowState == WindowState.Minimized && !window.Topmost,
         $"Fullscreen SteamBoy minimizes without taking focus from the selected window ({other.IsActive}, {window.WindowState}, topmost {window.Topmost})");
     Invoke(window, "KeepReturnFocus");
     Require(other.IsActive && window.WindowState == WindowState.Minimized, "The focus timer leaves the selected window active");
     other.Close();
     Invoke(window, "RestoreFromAppSwitch");
     Require(window.WindowState == WindowState.Normal && !(bool)Field(window, "minimizedForAppSwitch"),
         "Open SteamBoy restores the minimized window");
    }
    finally { if (other.IsVisible) other.Close(); }
    Console.WriteLine("PASS startup checks");
   }catch(Exception e){Console.Error.WriteLine(e);Environment.ExitCode=1;}
   finally{window.GetType().GetField("ExitResident",Hidden)!.SetValue(window,true);window.Close();}
  })});app.Run(window);
 }
 static void Shot(Window window,string file){window.UpdateLayout();var image=new System.Windows.Media.Imaging.RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,System.Windows.Media.PixelFormats.Pbgra32);image.Render(window);var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));using var output=File.Create(file);encoder.Save(output);}
 static object Field(object o,string name)=>o.GetType().GetField(name,Hidden)!.GetValue(o)!;
 static void Invoke(object o,string name,params object[] args)=>o.GetType().GetMethod(name,Hidden|BindingFlags.DeclaredOnly)!.Invoke(o,args);
 static void Require(bool ok,string message){if(!ok)throw new Exception(message);Console.WriteLine("PASS "+message);}
}

