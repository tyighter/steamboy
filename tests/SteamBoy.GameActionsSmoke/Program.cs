using System.IO;
using System.Reflection;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using FakeSteam;
using FakeSteam.Steam;
using FakeSteam.Windows;
class Check {
 const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
 static Assembly assembly=typeof(Settings).Assembly; [System.Runtime.InteropServices.DllImport("user32.dll")]static extern bool ShowWindow(IntPtr handle,int command);
 [STAThread]static void Main(){
  try{
   var app=new Application();var root=Path.GetFullPath(".build/game-actions-test");var library=Path.Combine(root,"library");Directory.CreateDirectory(Path.Combine(library,"steamapps"));
   var settings=Settings.Load(Path.Combine(root,"launcher.json"));var log=new LauncherLog(Path.Combine(root,"test.log"));
   var game=new Game("steam:12345","Test game",12345,12345,false);
   var read=assembly.GetType("FakeSteam.Steam.SteamInstallation")!.GetMethod("Read")!;
   object State()=>read.Invoke(null,new object[]{game,new[]{library}})!;
   bool Flag(object state,string name)=>(bool)state.GetType().GetProperty(name, Hidden | BindingFlags.Public)!.GetValue(state)!;
   var manifest=Path.Combine(library,"steamapps/appmanifest_12345.acf");
   void Write(string flags,string extra="")=>File.WriteAllText(manifest,"\"AppState\" { \"appid\" \"12345\" \"StateFlags\" \""+flags+"\" \"installdir\" \"Test Game\" "+extra+" }");
   if(File.Exists(manifest))File.Delete(manifest);
   Require(!Flag(State(),"Installed"),"Missing native manifest needs Install");
   Write("1048576","\"BytesToDownload\" \"1000\" \"BytesDownloaded\" \"250\"");var downloading=State();
   Require(Flag(downloading,"Installing")&&!Flag(downloading,"Installed")&&(double)downloading.GetType().GetProperty("Progress")!.GetValue(downloading)! ==.25,"Download progress comes from Steam manifest");
   Write("512");Require(Flag(State(),"Paused"),"Paused install recognized");
   Directory.CreateDirectory(Path.Combine(library,"steamapps/common/Test Game"));Write("4");Require(Flag(State(),"Installed"),"Completed install becomes playable without rescan");
   Write("6");
   Require(Flag(State(),"Installed") && Flag(State(),"UpdateAvailable"), "Installed native Steam games report the manifest update flag");
   Write("2");
   Require(!Flag(State(),"UpdateAvailable"), "An initial Steam install does not masquerade as an update");
   Write("2", "\"buildid\" \"42\"");
   Require(Flag(State(),"UpdateAvailable"), "An existing Steam build retains its update flag during the update");
   Write("4");var shortcut=game with{IsShortcut=true};Require(Flag(read.Invoke(null,new object[]{shortcut,Array.Empty<string>()})!,"Installed"),"Shortcuts are never offered Steam installation");
   var steam=new SteamClient(settings,log);Require(steam.InstallUri(game)=="steam://install/12345","Install handoff targets selected Steam app");
   CheckEpicUpdate(root);
   var trackingType=assembly.GetType("FakeSteam.Windows.SteamGameProcesses")!;var logs=Path.Combine(root,"logs");Directory.CreateDirectory(logs);
   var current=Process.GetCurrentProcess();var now=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");var path=Path.Combine(logs,"gameprocess_log.txt");
   File.WriteAllText(path,$"[{now}] AppID 12345 adding PID {current.Id} as a tracked process test\n");
   var tracking=Activator.CreateInstance(trackingType,new object[]{root,12345UL,true})!;var ids=new HashSet<int>();trackingType.GetMethod("Include")!.Invoke(tracking,new object[]{ids});Require(ids.Contains(current.Id),"Detects games already running before SteamBoy opens");
   File.AppendAllText(path,$"[{now}] AppID 12345 no longer tracking PID {current.Id}, exit code 0\n");ids.Clear();trackingType.GetMethod("Include")!.Invoke(tracking,new object[]{ids});Require(!ids.Contains(current.Id),"Exited game removed from running state");
   File.WriteAllText(path,$"[2000-01-01 00:00:00] AppID 12345 adding PID {current.Id} as a tracked process old\n");tracking=Activator.CreateInstance(trackingType,new object[]{root,12345UL,true})!;ids.Clear();trackingType.GetMethod("Include")!.Invoke(tracking,new object[]{ids});Require(!ids.Contains(current.Id),"Historical PID reuse cannot produce Resume");
   var other=game with{IsShortcut=true,Executable="\""+Environment.ProcessPath+"\""};var session=new GameSession(settings,log);
   var find=typeof(GameSession).GetMethod("FindRunningWindow",Hidden)!;
   Require((IntPtr)find.Invoke(session,new object?[]{other,null})! ==IntPtr.Zero,"Shared executable alone cannot identify an emulated game");
      File.WriteAllText(path,$"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] AppID 12345 adding PID {current.Id} as a tracked process test\n");
   var stub=new Window{Title="SteamBoy Resume test game",Width=640,Height=360,ShowInTaskbar=false};stub.Show();var handle=new WindowInteropHelper(stub).Handle;ShowWindow(handle,5);
   try{
    var observe=typeof(GameSession).GetMethod("ObserveWindow",Hidden)!;var tracked=typeof(GameSession).GetMethod("TrackedWindow",Hidden)!;
    observe.Invoke(session,new object[]{game.Key,handle,current.Id});Require((IntPtr)tracked.Invoke(session,new object[]{game})! ==handle,"Session associates a window with its original game and PID");
    Require((IntPtr)tracked.Invoke(session,new object[]{game with{Key="steam:other"}})! ==IntPtr.Zero,"Session never resumes a different game through a shared window");
    ShowWindow(handle,6);observe.Invoke(session,new object[]{game.Key,handle,current.Id});Require(session.Phase==SessionPhase.Minimized,"Session distinguishes a minimized game from an exited game");ShowWindow(handle,9);
    observe.Invoke(session,new object[]{game.Key,handle,int.MaxValue});Require((IntPtr)tracked.Invoke(session,new object[]{game})! ==IntPtr.Zero,"Original PID validation rejects reused window handles");session.Detach();
    var trackingLive=Activator.CreateInstance(trackingType,new object[]{root,12345UL,true})!;
    Require((IntPtr)find.Invoke(session,new object?[]{game,trackingLive})! ==handle,"Existing game window identified without dispatching launch");
    var launcher=new FakeSteam.Presentation.LauncherWindow(settings,log);
    void Set(string name,object value)=>launcher.GetType().GetField(name,Hidden)!.SetValue(launcher,value);
    object Get(string name)=>launcher.GetType().GetField(name,Hidden)!.GetValue(launcher)!;
    Set("library",new SteamLibrary(root,new[]{library},new[]{game}));Set("recent",new[]{game});
    var showSteam = launcher.GetType().GetMethod("ShowSteamDetailLauncher", Hidden)!;
    Write("6");
    showSteam.Invoke(launcher, [game, State()]);
    var launcherPrompt = (Button)Get("DetailLauncherPrompt");
    var updateBadge = (TextBlock)Get("DetailLauncherUpdate");
    Require(Equals(launcherPrompt.Content, "Update in Steam") && Equals(launcherPrompt.Tag, "LB") &&
        updateBadge.Visibility == Visibility.Visible, "The details footer shows the Steam update action and badge");
    Write("4");
    showSteam.Invoke(launcher, [game, State()]);
    Require(Equals(launcherPrompt.Content, "Open in Steam") && updateBadge.Visibility == Visibility.Collapsed,
        "Completing a Steam update restores the open action and clears its badge");
    Get("Cases").GetType().GetProperty("FeaturedLaunching",Hidden)!.SetValue(Get("Cases"),true);
    var action=launcher.GetType().GetMethod("ReadPrimaryAction",Hidden)!.Invoke(launcher,new object[]{game})!;Set("primaryAction",action);
    launcher.GetType().GetMethod("UpdatePrimaryActionLabels",Hidden)!.Invoke(launcher,null);
    Require((string)((Button)Get("DetailPlayButton")).Content=="Resume"&&(string)((Button)Get("XButton")).Content=="Resume","Details and controller prompt show Resume");
    Set("busy",true);Require((bool)launcher.GetType().GetMethod("ResumeRunningGame",Hidden)!.Invoke(launcher,null)!,"Resume activates the existing window while session tracking is busy");
    Require((bool)Get("busy")&&!launcher.Topmost,"Resume retains existing session and releases launcher foreground priority");
    Set("busy",false);
    Set("detailsOpen",true);
    var avatarGame=game with { Key="shortcut:avatar-update", Name="Super Mario 64", IsShortcut=true };
    Set("detailGame",avatarGame);
    var jobs=(System.Collections.IDictionary)Get("avatarModJobs");
    var jobType=launcher.GetType().GetNestedType("AvatarModJob",Hidden)!;
    var job=Activator.CreateInstance(jobType,nonPublic:true)!;
    jobType.GetField("Running",Hidden)!.SetValue(job,true);
    jobType.GetField("Message",Hidden)!.SetValue(job,"Updating avatar mods…");
    jobs.Add("sm64",job);
    var refresh=launcher.GetType().GetMethod("UpdatePrimaryActionLabels",Hidden)!;
    refresh.Invoke(launcher,null);
    var play=(Button)Get("DetailPlayButton");
    Require(!play.IsEnabled && Equals(play.Content,"Updating mods") &&
        ((FrameworkElement)Get("AvatarModStatusPanel")).Visibility==Visibility.Visible &&
        ((ProgressBar)Get("AvatarModProgress")).Visibility==Visibility.Visible,
        "An affected game's details show avatar mod progress and disable launch");
    var block=launcher.GetType().GetMethod("BlockAvatarModLaunch",Hidden)!;
    Require((bool)block.Invoke(launcher,[avatarGame])! && !(bool)block.Invoke(launcher,[game])!,
        "The avatar update guard blocks only the affected game");
    // Exercise Play without launching a game. The active mod job stops the launch at its guard.
    var status = (TextBlock)Get("Status");
    var decode = assembly.GetType("FakeSteam.Windows.Gamepad")!.GetMethod("ButtonAction", BindingFlags.Static | BindingFlags.NonPublic)!;
    var press = launcher.GetType().GetMethod("Execute", Hidden)!;
    Set("startupComplete", true);
    foreach (var details in new[] { false, true })
    {
        Set("detailsOpen", details);
        Set("detailGame", details ? avatarGame : null!);
        Set("recent", new[] { avatarGame });
        status.Text = "";
        press.Invoke(launcher, [decode.Invoke(null, [(ushort)0x4000])]);
        Require(status.Text.StartsWith("Avatar mods are updating"), "X reaches Play from " + (details ? "details" : "the library"));
    }
    jobs.Clear();
    refresh.Invoke(launcher,null);
    Require(play.IsEnabled && ((FrameworkElement)Get("AvatarModStatusPanel")).Visibility==Visibility.Collapsed,
        "A completed avatar update clears progress and restores launch");
    Set("ExitResident",true);launcher.Close();
   }finally{stub.Close();}
      var snapshotType=assembly.GetType("FakeSteam.Steam.SteamDownloadSnapshot")!;
   object Snapshot(string json){using var doc=System.Text.Json.JsonDocument.Parse(json);return snapshotType.GetMethod("Parse")!.Invoke(null,new object[]{doc.RootElement})!;}
   var first=Snapshot("""{"progress":0.1,"started":true,"paused":false,"installerState":14,"installerMatches":true}""");
   var second=Snapshot("""{"progress":0.6,"started":true,"paused":false,"installerState":14,"installerMatches":true}""");
   Require((double)snapshotType.GetProperty("Progress")!.GetValue(second)! > (double)snapshotType.GetProperty("Progress")!.GetValue(first)!,"Live Steam progress advances independently of manifest checkpoints");
   var unavailable=Snapshot("""{"progress":null,"started":false,"installerState":null,"installerMatches":false}""");Require(snapshotType.GetProperty("Progress")!.GetValue(unavailable) is null,"Unavailable live progress is indeterminate rather than false zero");
   var handoffType=assembly.GetType("FakeSteam.Steam.SteamInstallHandoff")!;var started=DateTime.UtcNow.AddSeconds(-5);var monitor=Activator.CreateInstance(handoffType,new object[]{started})!;
   bool Return(object? live,object state)=>(bool)handoffType.GetMethod("ShouldReturn")!.Invoke(monitor,new object?[]{live,state,DateTime.UtcNow})!;
   Write("1048576","\"BytesToDownload\" \"1000\" \"BytesDownloaded\" \"0\"");var inProgress=State();
   var dialog=Snapshot("""{"progress":0,"started":true,"installerState":7,"installerMatches":true}""");Require(!Return(dialog,inProgress),"Do not steal focus from install destination dialog");
   var eula=Snapshot("""{"started":true,"installerState":8,"installerMatches":true}""");Require(!Return(eula,inProgress),"Wait through license prompts");
   Require(Return(second,inProgress),"Return automatically after wizard completes and download starts");
   var failed=Snapshot("""{"started":false,"installerState":15,"installerMatches":true}""");Require(!Return(failed,inProgress),"Keep Steam installation error dialog visible");
   var cancelled=Snapshot("""{"started":false,"installerState":16,"installerMatches":true}""");Require(Return(cancelled,inProgress),"Return when installer is cancelled");
   Require(Return(null,inProgress),"Queued manifest provides return fallback when local interface is unavailable");
   Console.WriteLine("PASS game action status checks");
  }catch(Exception e){Console.Error.WriteLine(e);Environment.ExitCode=1;}
 }
 static void CheckEpicUpdate(string root)
 {
  var directory = Path.Combine(root, "epic-log");
  Directory.CreateDirectory(directory);
  var path = Path.Combine(directory, "EpicGamesLauncher.log");
  var epic = Activator.CreateInstance(assembly.GetType("FakeSteam.Steam.EpicGame")!,
      ["fixture", "Epic fixture", directory, "Fixture.exe",
       "com.epicgames.launcher://apps/ns%3Aitem%3Afixture?action=launch&silent=true", "build-1", null])!;
  var library = assembly.GetType("FakeSteam.Steam.EpicLibrary")!;
  bool HasUpdate() => (bool)library.GetMethod("HasUpdate", BindingFlags.Static | BindingFlags.NonPublic)!
      .Invoke(null, [epic, directory])!;
  string Response(string app, string version, bool available) =>
      "LogEOSNotificationBridge: Sending response: " + System.Text.Json.JsonSerializer.Serialize(new
      {
       name = "get-installed-apps-response",
       payload = new { products = new[] { new { appName = app, installedVersion = version, isInstalled = true, hasUpdate = available } } }
      }) + "\n";
  File.WriteAllText(path, Response("fixture", "build-1", true) + Response("other", "build-1", false));
  Require(HasUpdate(), "Epic update availability is matched to the selected app and installed build");
  File.AppendAllText(path, Response("fixture", "build-1", false));
  Require(!HasUpdate(), "Epic's latest status clears an earlier update badge");
  File.WriteAllText(path, Response("fixture", "older-build", true));
  Require(!HasUpdate(), "An Epic status for a different installed build does not produce a stale badge");
  var uri = (string)epic.GetType().GetProperty("UpdateUri", Hidden)!.GetValue(epic)!;
  Require(uri == "com.epicgames.launcher://apps/ns%3Aitem%3Afixture?action=updatecheck",
      "Epic requests an update check for the selected app");
 }
 static void Require(bool condition,string text){if(!condition)throw new Exception(text);Console.WriteLine("PASS "+text);}
}



