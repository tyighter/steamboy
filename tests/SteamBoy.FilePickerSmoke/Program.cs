using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FakeSteam;
using FakeSteam.Presentation;
class Check {
 const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
 static readonly Assembly Assembly=typeof(Settings).Assembly;
 [STAThread]static void Main(){
  var root=Path.GetFullPath(".build/file-picker-runtime");var posters=Path.Combine(root,"posters");var child=Path.Combine(posters,"Subfolder");Directory.CreateDirectory(child);
  var bytes=new byte[600*900*4];for(var i=0;i<bytes.Length;i+=4){bytes[i]=180;bytes[i+1]=90;bytes[i+2]=30;bytes[i+3]=255;}
  var source=BitmapSource.Create(600,900,96,96,PixelFormats.Bgra32,null,bytes,2400);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(source));using(var output=File.Create(Path.Combine(posters,"Poster.png")))png.Save(output);
  File.WriteAllText(Path.Combine(posters,"ignore.txt"),"not an image");File.WriteAllText(Path.Combine(posters,"sample.mp4"),"");
  File.WriteAllText(Path.Combine(root,"image-picker-default-folder.json"),System.Text.Json.JsonSerializer.Serialize(posters));File.WriteAllText(Path.Combine(root,"wallpaper-picker-default-folder.json"),System.Text.Json.JsonSerializer.Serialize(posters));
  var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};var settings=Settings.Load(Path.Combine(root,"launcher.json")) with{Input="keyboard",ThemePath=Path.GetFullPath("assets/SteamTheme")};var log=new LauncherLog(Path.Combine(root,"test.log"));
  var picker=NewPicker(settings,log,"Images");picker.Loaded+=async(_,_)=>{
   try{
    await Wait(()=>!(bool)Field(picker,"loading"));Require((string)Field(picker,"currentDirectory")==posters,"Saved default folder opens initially");
    var list=(ListBox)Field(picker,"Entries");Require(list.Items.Count==2,"Images picker shows folders and supported images only");
    list.SelectedIndex=1;await Wait(()=>((Image)Field(picker,"Preview")).Source is not null);
    Require(((TextBlock)Field(picker,"PreviewInfo")).Text.Contains("600 × 900"),"Large preview displays original image dimensions");
    Shot(picker,".build/file-picker.png");
    await (Task)Invoke(picker,"LoadFolder",child,null)!;Action(picker,"AddTrailer");await Wait(()=>!(bool)Field(picker,"loading"));Require((string)Field(picker,"currentDirectory")==posters,"LB goes to parent folder");
    Action(picker,"X");Require(File.Exists(Path.Combine(root,"image-picker-default-folder.json")),"X saves default folder");
    Action(picker,"Details");await Wait(()=>!(bool)Field(picker,"loading"));Require((string)Field(picker,"currentDirectory")==Path.GetFullPath("."),"RB jumps to project folder");Require((string)Field(picker,"defaultDirectory")==posters,"Project shortcut leaves saved default unchanged");
    Action(picker,"Settings");Require((string)Field(picker,"currentDirectory")==""&&!((Button)Field(picker,"SaveDefaultPrompt")).IsEnabled,"Drives browser cannot become invalid default");
    var network=Assembly.GetType("FakeSteam.Windows.NetworkLocations")!;
    Require(string.Equals((string)network.GetMethod("Normalize")!.Invoke(null,new object[]{"smb://NAS/Posters"})!,@"\\NAS\Posters",StringComparison.OrdinalIgnoreCase),"SMB addresses normalize to Windows share paths");
    Require((bool)network.GetMethod("IsServer")!.Invoke(null,new object[]{@"\\NAS"})! && !(bool)network.GetMethod("IsServer")!.Invoke(null,new object[]{@"\\NAS\Posters"})!,"Servers and share folders are distinguished");
    Invoke(picker,"RememberNetwork",@"\\NAS\Posters");
    Require(File.ReadAllText(Path.Combine(root,"network-locations.json")).Contains("Posters"),"Network folders are saved for controller browsing");
    _=Invoke(picker,"ShowNetworkLocations");Require(list.Items.Count>=2&&!((Button)Field(picker,"SaveDefaultPrompt")).IsEnabled,"Network view offers saved locations and cannot become a folder default");
    Action(picker,"Play");Require((bool)Field(picker,"networkAddressOpen"),"A opens controller network address keyboard");
    Action(picker,"Next");Action(picker,"Play");
    Require(((TextBox)Field(picker,"NetworkAddress")).Text==@"\\w","Controller types the next key in the QWERTY address keyboard");
    Action(picker,"AddTrailer");Require(((TextBox)Field(picker,"NetworkAddress")).Text==@"\\","LB removes address character");
    Action(picker,"Exit");Require(!(bool)Field(picker,"networkAddressOpen"),"B closes address keyboard without closing picker");
    Action(picker,"Steam");await Wait(()=>!(bool)Field(picker,"loading"));Require((string)Field(picker,"currentDirectory")==posters,"Y returns to saved default");
    list.SelectedIndex=1;Action(picker,"Play");
   }catch(Exception e){Console.Error.WriteLine(e);Environment.ExitCode=1;picker.Close();}
  };
  var selected=picker.ShowDialog();if(selected==true)Require(((ImageFilePicker)picker).ResultPath==Path.Combine(posters,"Poster.png"),"A chooses highlighted image");
  var second=NewPicker(settings,log,"Images");Require((string)Field(second,"defaultDirectory")==posters,"New picker retains default instead of last visited folder");second.Close();
  var wallpaper=NewPicker(settings,log,"Wallpaper");wallpaper.Loaded+=async(_,_)=>{try{await Wait(()=>!(bool)Field(wallpaper,"loading"));Require(((ListBox)Field(wallpaper,"Entries")).Items.Count==4,"Wallpaper browser offers files and a random MP4 folder option");((ListBox)Field(wallpaper,"Entries")).SelectedIndex=0;Action(wallpaper,"Play");}catch(Exception e){Console.Error.WriteLine(e);Environment.ExitCode=1;}finally{wallpaper.Close();}};Require(wallpaper.ShowDialog()==true&&((ImageFilePicker)wallpaper).ResultIsFolder&&((ImageFilePicker)wallpaper).ResultPath==posters,"Same wallpaper browser selects a random video folder with A");
  var staticPicker=NewPicker(settings,log,"StaticWallpaper");
  staticPicker.Loaded+=async(_,_)=>{try{
   await Wait(()=>!(bool)Field(staticPicker,"loading"));
   var rows=(ListBox)Field(staticPicker,"Entries");
   Require(rows.Items.Count==2,"Static wallpaper browser shows folders and images while omitting videos");
   rows.SelectedIndex=1;Action(staticPicker,"Play");
  }catch(Exception e){Console.Error.WriteLine(e);Environment.ExitCode=1;staticPicker.Close();}};
  Require(staticPicker.ShowDialog()==true && ((ImageFilePicker)staticPicker).ResultPath==Path.Combine(posters,"Poster.png"),
      "Controller selects a static wallpaper image");
  var folders=NewPicker(settings,log,"VideoFolder");folders.Loaded+=async(_,_)=>{try{await Wait(()=>!(bool)Field(folders,"loading"));Require(((ListBox)Field(folders,"Entries")).Items.Count==1,"Folder picker lists folders only");Action(folders,"Play");}catch(Exception e){Console.Error.WriteLine(e);Environment.ExitCode=1;folders.Close();}};Require(folders.ShowDialog()==true&&((ImageFilePicker)folders).ResultPath==posters,"Folder mode accepts current directory with A");
  CheckShortcutFolders(settings,log,root,posters);
  CheckMatchArtwork(root,log);
  CheckPointerToolTips();
  CheckPosterCrop();
  CheckPlayback(settings,log,posters);app.Shutdown();Console.WriteLine("PASS file picker and wallpaper playback checks");
 }
 static void CheckPointerToolTips()
 {
  var button=new Button{Content="Tooltip owner"};
  var window=new Window{Content=button,Width=180,Height=90,ShowInTaskbar=false,ShowActivated=false};
  var hide=Assembly.GetType("FakeSteam.Presentation.PointerToolTips")!.GetMethod("HidePointer",BindingFlags.Static|BindingFlags.NonPublic)!;
  hide.Invoke(null,[window]);
  window.ForceCursor=false;window.Cursor=null;
  window.Show();
  try
  {
   var tooltip=new ToolTip{Content="Hover help",PlacementTarget=button};
   tooltip.IsOpen=true;
   PumpDispatcher(100);
   Require(tooltip.IsOpen,"A tooltip opens while the pointer is visible");
   hide.Invoke(null,[window]);
   Require(!tooltip.IsOpen,"Hiding the pointer immediately closes the current tooltip");
   var opening=typeof(ToolTipEventArgs).GetConstructor(Hidden,null,[typeof(bool)],null)!;
   bool WasSuppressed()
   {
    var args=(ToolTipEventArgs)opening.Invoke([true]);
    button.RaiseEvent(args);
    return args.Handled;
   }
   Require(WasSuppressed(),"Pending tooltip openings are suppressed while the pointer is hidden");
   window.ForceCursor=false;window.Cursor=null;
   Require(!WasSuppressed(),"Tooltip openings resume when the pointer is visible");
  }
  finally{window.Close();}
 }
 static void CheckPosterCrop()
 {
  var type=typeof(LauncherWindow);
  var anchor=type.GetNestedType("PosterAnchor",BindingFlags.NonPublic)!;
  var bounds=type.GetMethod("PosterCropBounds",BindingFlags.Static|BindingFlags.NonPublic)!;
  Int32Rect Crop(int w,int h,string position) => (Int32Rect)bounds.Invoke(null,[w,h,Enum.Parse(anchor,position),2d/3])!;
  Require(Crop(600,1200,"Top")==new Int32Rect(0,0,600,900) &&
      Crop(600,1200,"Bottom")==new Int32Rect(0,300,600,900) &&
      Crop(600,1200,"Center")==new Int32Rect(0,150,600,900),"Poster anchors keep the selected vertical portion");
  var overlaysType=Assembly.GetType("FakeSteam.Presentation.CoverOverlays")!;
  var assets=Path.GetFullPath("assets/overlays");
  var cache=Path.GetFullPath(".build/poster-opening-test");
  var overlays=Activator.CreateInstance(overlaysType,assets,cache,new LauncherLog(Path.Combine(cache,"test.log")))!;
  var ps5Aspect=(double)overlaysType.GetMethod("ArtworkAspect",Hidden)!.Invoke(overlays,["ps5"])!;
  Int32Rect TemplateCrop(string position) => (Int32Rect)bounds.Invoke(null,[600,900,Enum.Parse(anchor,position),ps5Aspect])!;
  Require(TemplateCrop("Top").Y==0 && TemplateCrop("Center").Y>0 && TemplateCrop("Bottom").Y>TemplateCrop("Center").Y,
      "The PS5 template opening gives a standard poster distinct vertical anchors without zoom");
  Require(Crop(900,900,"Top")==new Int32Rect(150,0,600,900) &&
      Crop(600,900,"Bottom")==new Int32Rect(0,0,600,900),"Wide posters crop centrally and standard posters stay intact");
 }
 static void CheckMatchArtwork(string root, LauncherLog log)
 {
  var folder=Path.Combine(root,"match-"+Guid.NewGuid().ToString("N"));
  Directory.CreateDirectory(folder);
  using(var zip=System.IO.Compression.ZipFile.Open(Path.Combine(folder,"launchbox-catalog.zip"),System.IO.Compression.ZipArchiveMode.Create))
  using(var xml=new StreamWriter(zip.CreateEntry("Metadata.xml").Open()))
   xml.Write("<LaunchBox><Game><DatabaseID>4242</DatabaseID><Name>Official Game Title</Name></Game><GameImage><DatabaseID>4242</DatabaseID><Type>Box - Front</Type><FileName>front.png</FileName></GameImage><GameImage><DatabaseID>4242</DatabaseID><Type>Clear Logo</Type><FileName>logo.png</FileName></GameImage><GameImage><DatabaseID>4242</DatabaseID><Type>Box - Spine</Type><FileName>spine.png</FileName><Region>North America</Region></GameImage><GameImage><DatabaseID>4242</DatabaseID><Type>Box - Spine</Type><FileName>spine.png</FileName><Region>North America</Region></GameImage></LaunchBox>");
  var type=Assembly.GetType("FakeSteam.Presentation.LaunchBoxMedia")!;
  var catalog=Activator.CreateInstance(type,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,
      [Settings.Load(Path.Combine(folder,"launcher.json")),log,CancellationToken.None],null)!;
  var task=(Task)type.GetMethod("PreviewMatch",Hidden)!.Invoke(catalog,[4242u,CancellationToken.None])!;
  task.GetAwaiter().GetResult();
  var match=task.GetType().GetProperty("Result")!.GetValue(task)!;
  Require(match.GetType().GetProperty("Title")!.GetValue(match) as string=="Official Game Title","Match reads the official game title");
  var spines=(Array)match.GetType().GetProperty("Spines")!.GetValue(match)!;
  var spine=spines.GetValue(0)!;
  Require(spines.Length==1 && spine.GetType().GetProperty("Region")!.GetValue(spine) as string=="North America" &&
      spine.GetType().GetProperty("Url")!.GetValue(spine) is Uri {AbsolutePath:"/spine.png"},
      "LaunchBox match exposes distinct spine artwork with region and image URL");
  var titleKey=type.GetMethod("ShortcutTitleKey",BindingFlags.Static|BindingFlags.NonPublic)!;
  string Key(string title) => (string)titleKey.Invoke(null,[title])!;
  Require(Key("Ratchet & Clank (2002)")==Key("Ratchet & Clank") &&
      Key("Ratchet & Clank 2 (2003)")!=Key("Ratchet & Clank"),
      "A trailing release year is ignored while sequel numbers remain significant");
  Require(Key("Pok\u00e9mon Emerald Version")==Key("Pokemon Emerald") &&
      Key("Pok\u00e9mon Black Version 2")==Key("Pokemon Black 2") &&
      Key("Pokemon Black 2")!=Key("Pokemon Black"),
      "Pokemon title variants preserve the game and sequel distinction");
  var artwork=(System.Collections.IDictionary)match.GetType().GetProperty("Artwork")!.GetValue(match)!;
  Require(artwork[SteamArtworkSlot.Poster] is Uri[] { Length: 1 } posters && posters[0].AbsolutePath=="/front.png" &&
      artwork[SteamArtworkSlot.Logo] is Uri[] { Length: 1 },"Match reads front covers and logo artwork");
  File.Move(Path.Combine(folder,"launchbox-catalog.zip"),Path.Combine(folder,"previewed-catalog.zip"));
  var game=new Game("fixture:preview-save","Previewed Game",1,1,true);
  var save=(Task)type.GetMethod("SavePreviewedMatch",Hidden)!.Invoke(catalog,[game,match,CancellationToken.None])!;
  save.GetAwaiter().GetResult();
  Require(ReferenceEquals(type.GetMethod("Get")!.Invoke(catalog,[game]),match),
      "Saving a reviewed match uses the prepared metadata without reopening the catalog");
  var imported = game with { Key = "fixture:imported" };
  var saveImport = type.GetMethod("SaveImportedMatch", Hidden)!;
  ((Task)saveImport.Invoke(catalog, [imported, match, CancellationToken.None])!).GetAwaiter().GetResult();
  Require(ReferenceEquals(type.GetMethod("Get")!.Invoke(catalog, [imported]), match) &&
      File.ReadAllText(Path.Combine(folder, "launchbox-matches.json")).Contains(imported.Key),
      "New shortcut installs save their LaunchBox match and expose the metadata immediately");
 }
 static void CheckShortcutFolders(Settings settings,LauncherLog log,string root,string browserRoot)
 {
  var import = Path.Combine(root, "shortcut-test-" + Guid.NewGuid().ToString("N"));
  var consoleFolder = Path.Combine(import, "Nintendo 64");
  Directory.CreateDirectory(consoleFolder);
  var link = Path.Combine(consoleFolder, "My N64 Game.lnk");
  var binary = Path.Combine(browserRoot, "Game.exe");
  File.WriteAllText(binary, "");
  var shellType=Type.GetTypeFromProgID("WScript.Shell",throwOnError:true)!;
  dynamic shell=Activator.CreateInstance(shellType)!;
  dynamic shortcut=shell.CreateShortcut(link);
  shortcut.TargetPath=binary;
  shortcut.WorkingDirectory=browserRoot;
  shortcut.Arguments="--config \"some file.ini\"";
  shortcut.Save();
  System.Runtime.InteropServices.Marshal.FinalReleaseComObject((object)shortcut);
  System.Runtime.InteropServices.Marshal.FinalReleaseComObject((object)shell);
  var ignored = new[] { "Steam Rom Manager", "Unsorted" };
  foreach (var folder in ignored)
  {
   var directory=Path.Combine(import,folder);
   Directory.CreateDirectory(directory);
   File.Copy(link,Path.Combine(directory,"Ignored.lnk"));
  }
  var foldersType = Assembly.GetType("FakeSteam.Steam.ShortcutFolders")!;
  var find = foldersType.GetMethod("Find", BindingFlags.Static|BindingFlags.NonPublic)!;
  object[] Scan() => ((System.Collections.IEnumerable)find.Invoke(null,[import])!).Cast<object>().ToArray();
  Require(Scan().Length==1 && !Directory.Exists(Path.Combine(import,"n64")),
      "Import reuses the existing Nintendo 64 alias and skips unsupported folders");
  var expected = new[] { "360", "3ds", "ds", "gamecube", "gba", "gbc", "Nintendo 64", "nonsteam",
      "ps1", "ps2", "ps5", "snes", "switch", "switch 2", "xbox" }.Concat(ignored);
  Require(Directory.GetDirectories(import).Select(Path.GetFileName).ToHashSet().SetEquals(expected),
      "Only the configured shortcut folder names are created");
  var xboxLink=Path.Combine(import,"360","Xbox Game.lnk");
  File.Copy(link,xboxLink);
  var xboxEntry=Scan().Single(entry => entry.GetType().GetField("Item1")!.GetValue(entry) as string==xboxLink);
  var xboxConsole=xboxEntry.GetType().GetField("Item2")!.GetValue(xboxEntry)!;
  Require(xboxConsole.GetType().GetProperty("Key")!.GetValue(xboxConsole) as string=="xbox360",
      "The 360 folder is scanned as Xbox 360");
  var source = Assembly.GetType("FakeSteam.Steam.ShortcutSource")!.GetMethod("Read",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,[link])!;
  Require(source.GetType().GetProperty("Name")!.GetValue(source) as string=="My N64 Game",
      "Shortcut filename supplies the game title instead of the executable");
  var derivedName=source.GetType().GetMethod("UsesExecutableName",Hidden)!;
  Require((bool)derivedName.Invoke(source,[new Game("shortcut:1","Game.exe",1,1,true)])! &&
      !(bool)derivedName.Invoke(source,[new Game("shortcut:2","My N64 Game",2,2,true)])!,
      "Only executable-derived names qualify for automatic correction");
  var legacy = new Game("shortcut:3","The My N64: Game",3,3,true, Executable:$"\"{binary}\" --config \"some file.ini\"",StartDirectory:browserRoot);
  Require((bool)source.GetType().GetMethod("MatchesTarget",Hidden)!.Invoke(source,[legacy])! &&
      (bool)source.GetType().GetMethod("MatchesName",Hidden)!.Invoke(source,[legacy])! &&
      (bool)source.GetType().GetMethod("MatchesArguments",Hidden)!.Invoke(source,[legacy])! &&
      !(bool)source.GetType().GetMethod("MatchesArguments",Hidden)!.Invoke(source,[legacy with { Executable=legacy.Executable+" --game seasons" }])!,
      "Legacy Steam target arguments match the right game without merging different launch arguments");
  var equivalent = legacy with { Name="Different Steam Title", LaunchOptions="--play --fullscreen" };
  Require(!(bool)source.GetType().GetMethod("MatchesName",Hidden)!.Invoke(source,[equivalent])! &&
      (bool)source.GetType().GetMethod("MatchesTarget",Hidden)!.Invoke(source,[equivalent])! &&
      (bool)source.GetType().GetMethod("MatchesArguments",Hidden)!.Invoke(source,[equivalent])!,
      "Identical launches are recognized across different titles and importer default flags");
  var readArgs = (string)source.GetType().GetProperty("Arguments")!.GetValue(source)!;
  Require(readArgs=="--config \"some file.ini\"" && source.GetType().GetProperty("WorkingDirectory")!.GetValue(source) as string==browserRoot,
      "Windows shortcut reader preserves arguments and working directory");
  var arguments = Assembly.GetType("FakeSteam.Steam.ShortcutArguments")!;
  var groups = arguments.GetMethod("Groups", Hidden | BindingFlags.Static)!;
  var format = arguments.GetMethod("Format", Hidden | BindingFlags.Static)!;
  var tokens = arguments.GetMethod("Tokens", Hidden | BindingFlags.Static)!;
  var capsules = (List<string[]>)groups.Invoke(null, [readArgs + " --play --game EK2A --fullscreen"])!;
  Require(capsules.Count == 4 && capsules[0].SequenceEqual(["--config", "some file.ini"]) &&
      capsules[2].SequenceEqual(["--game", "EK2A"]), "Launch option capsules keep flags with their values");
  capsules.RemoveAt(1);
  var remaining = (string)format.Invoke(null, [capsules.SelectMany(group => group)])!;
  Require(remaining == readArgs + " --game EK2A --fullscreen", "Deleting one flag preserves the other options and quoted paths");
  string[] escaped = ["--path", "C:\\some folder\\", "--text=a\"b", "", "%command%"];
  Require(((string[])tokens.Invoke(null, [format.Invoke(null, [escaped])])!).SequenceEqual(escaped),
      "Launch options round-trip backslashes, quotes, empty values, and Steam's command placeholder");

  var sync=source.GetType().GetMethod("SyncFromSteam",Hidden)!;
  Require((bool)sync.Invoke(source,[legacy with { LaunchOptions="--play --fullscreen" }])!,
      "Steam options are copied back to the existing Windows shortcut");
  var updated=source.GetType().GetMethod("Read",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,[link])!;
  Require(updated.GetType().GetProperty("Arguments")!.GetValue(updated) as string==readArgs+" --play --fullscreen" &&
      updated.GetType().GetProperty("Name")!.GetValue(updated) as string=="My N64 Game" &&
      !(bool)sync.Invoke(updated,[legacy with { LaunchOptions="--play --fullscreen" }])!,
      "Sync preserves the filename, handles quoted Target arguments, and skips unchanged links");

  var folders=NewPicker(settings,log,"ShortcutFolder",import);
  folders.Loaded+=async(_,_)=>{try{
   await Wait(()=>!(bool)Field(folders,"loading"));
   var rows=(ListBox)Field(folders,"Entries");
   rows.SelectedItem=rows.Items.Cast<object>().Single(row=>row.GetType().GetProperty("Name")!.GetValue(row) as string=="Nintendo 64");
   Action(folders,"Play");await Wait(()=>!(bool)Field(folders,"loading"));
   Require((string)Field(folders,"currentDirectory")==consoleFolder && rows.Items.Count==0,
       "A opens the highlighted folder and the shortcut root picker lists folders only");
   Require(!((Button)Field(folders,"ChoosePrompt")).IsEnabled && ((Button)Field(folders,"SaveDefaultPrompt")).IsEnabled,
       "X can choose the current folder even when it contains no subfolders");
   Action(folders,"X");
  }catch(Exception ex){Console.Error.WriteLine(ex);Environment.ExitCode=1;folders.Close();}};
  Require(folders.ShowDialog()==true&&((ImageFilePicker)folders).ResultPath==consoleFolder,"X picks the current shortcut folder");
  var game=NewPicker(settings,log,"GameShortcut",consoleFolder);
  game.Loaded+=async(_,_)=>{try{
   await Wait(()=>!(bool)Field(game,"loading"));
   Require(((ListBox)Field(game,"Entries")).Items.Count==1,"Game picker shows the Windows shortcut");
   Action(game,"Play");
  }catch(Exception ex){Console.Error.WriteLine(ex);Environment.ExitCode=1;game.Close();}};
  Require(game.ShowDialog()==true&&((ImageFilePicker)game).ResultPath==link,"Controller picks a game shortcut");

  var recomp = Path.Combine(root, "recomp-fixture");
  Directory.CreateDirectory(Path.Combine(recomp, "cache"));
  File.WriteAllText(Path.Combine(recomp, "library.json"), System.Text.Json.JsonSerializer.Serialize(new
  {
   installed = new Dictionary<string, object>
   {
    ["ready"] = new { name = "Recomp", path = browserRoot, exe = "Game.exe", set_up = "v2", tag = "v2", args = readArgs },
    ["waiting"] = new { name = "Waiting", path = browserRoot, exe = binary, set_up = "v1", tag = "v2.0" },
    ["interrupted"] = new { name = "Interrupted", path = browserRoot, exe = binary, setup_done = true, build_cut = true },
    ["missing"] = new { name = "Missing", path = browserRoot, exe = "Missing.exe", setup_done = true },
    ["self-managed"] = new { name = "Self-managed", path = browserRoot, exe = "Game.exe", setup_done = false, cover_file = Path.Combine(browserRoot, "Poster.png") }
   }
  }));
  File.WriteAllText(Path.Combine(recomp, "cache", "pc-catalog.json"), """
      {"apps":[{"id":"ready","game":"Fixture: Recomp","origin":"wiiu"},
       {"id":"waiting","origin":"gc","tag":"v2.1","systems":["windows"]},{"id":"interrupted","origin":"gc"},{"id":"missing","origin":"gc"},
       {"id":"self-managed","origin":"switch","boot":{"kind":"portable","start_is":"launcher"}}]}
      """);
  var readLibrary = Assembly.GetType("FakeSteam.Steam.RecompLibrary")!.GetMethod("Read", Hidden | BindingFlags.Static)!;
  var recompGames = ((Array)readLibrary.Invoke(null, [recomp])!).Cast<object>().ToArray();
  string RecompName(object entry) => (string)entry.GetType().GetProperty("Name")!.GetValue(entry)!;
  bool RecompReady(object entry) => (bool)entry.GetType().GetProperty("Ready", Hidden)!.GetValue(entry)!;
  var ready = recompGames.Single(entry => RecompName(entry) == "Fixture: Recomp");
  Require(recompGames.Length == 5 && RecompReady(ready) &&
      recompGames.Where(entry => RecompName(entry) is "Waiting" or "Interrupted" or "Missing").All(entry => !RecompReady(entry)),
      "Recomp installs use the catalog's game title and exclude stale setup, interrupted builds and missing executables");
  var selfManaged = recompGames.Single(entry => RecompName(entry) == "Self-managed");
  Require(RecompReady(selfManaged) && selfManaged.GetType().GetProperty("Cover")!.GetValue(selfManaged) is Uri { IsFile: true },
      "A game with its own launcher can install when setup_done is false and uses its local poster");
  var existingTarget = Path.Combine(root, "Playable.exe");
  File.WriteAllText(existingTarget, "");
  var alreadyInSteam = new Game("shortcut:10", "Waiting", 10, 10, true, Executable: existingTarget);
  var matchLibrary = readLibrary.DeclaringType!.GetMethod("Match", Hidden | BindingFlags.Static)!;
  var matches = (IReadOnlyDictionary<string, Game[]>)matchLibrary.Invoke(null,
      [readLibrary.Invoke(null, [recomp])!, new[] { alreadyInSteam }])!;
  Require(matches["waiting"].SequenceEqual([alreadyInSteam]), "A SteamBoy library match takes priority over a stale Recomp setup status");
  var findForDetails = readLibrary.DeclaringType!.GetMethod("FindForDetails", Hidden | BindingFlags.Static)!;
  var detailRecomp = findForDetails.Invoke(null, [recomp, alreadyInSteam, new[] { alreadyInSteam }])!;
  Require((string?)detailRecomp.GetType().GetProperty("PageLink", Hidden)!.GetValue(detailRecomp) == "recomplauncher://game/waiting" &&
      (string?)detailRecomp.GetType().GetProperty("UpdateTag")!.GetValue(detailRecomp) == "v2.1",
      "A matched shortcut links to its Recomp Launcher game and shows the newer Windows catalog tag");
  CheckRecompTracing(root, readLibrary, matchLibrary);
  var createRecompLink = foldersType.GetMethod("CreateRecompLink", Hidden | BindingFlags.Static)!;
  var wiiUFolder = Path.Combine(import, "Wii U");
  Directory.CreateDirectory(wiiUFolder);
  var recompLink = (string)createRecompLink.Invoke(null, [import, ready])!;
  var recompSource = source.GetType().GetMethod("Read", Hidden | BindingFlags.Static)!.Invoke(null, [recompLink])!;
  Require(Path.GetDirectoryName(recompLink) == wiiUFolder &&
      (string)recompSource.GetType().GetProperty("Target")!.GetValue(recompSource)! == binary &&
      (string)recompSource.GetType().GetProperty("Arguments")!.GetValue(recompSource)! == readArgs &&
      (string)createRecompLink.Invoke(null, [import, ready])! == recompLink &&
      Scan().Any(entry => entry.GetType().GetField("Item1")!.GetValue(entry) as string == recompLink),
      "Recomp shortcuts preserve the executable and arguments, reuse the same link, and participate in console scans");
  var saveLink = foldersType.GetMethod("SaveImportLink", Hidden | BindingFlags.Static)!;
  var manualLink = (string)saveLink.Invoke(null, [import, xboxConsole, updated])!;
  Require(File.Exists(manualLink) && Path.GetDirectoryName(manualLink) == Path.Combine(import, "360") &&
      (string)saveLink.Invoke(null, [import, xboxConsole, updated])! == manualLink,
      "Manual installs stage a reusable shortcut in the selected console's scanned folder");

  var window = new LauncherWindow(settings, log);
  var snapshot = new FakeSteam.Steam.SteamLibrary(null, [], [alreadyInSteam]);
  typeof(LauncherWindow).GetField("library", Hidden)!.SetValue(window, snapshot);
  typeof(LauncherWindow).GetField("theme", Hidden)!.SetValue(window, new ThemeAssets(settings, snapshot, log));
  var frame = new DispatcherFrame();
  var load = window.Dispatcher.InvokeAsync(async () =>
  {
      Invoke(window, "SelectSettingsCategory", 5, true);
      typeof(LauncherWindow).GetField("settingsOpen", Hidden)!.SetValue(window, true);
      var loading = (Task)Invoke(window, "LoadRecompGames", recomp, "")!;
      Invoke(window, "Render", false);
      await loading;
  }).Task.Unwrap();
  _ = load.ContinueWith(_ => window.Dispatcher.BeginInvoke(new Action(() => frame.Continue = false)));
  Dispatcher.PushFrame(frame);
  load.GetAwaiter().GetResult();
  var recompList = (ListBox)Field(window, "RecompGamesList");
  object ByTitle(string title) => recompList.Items.Cast<object>().Single(row => RowValue(row, "Title") as string == title);
  object? RowValue(object row, string property) => row.GetType().GetProperty(property)!.GetValue(row);
  Require(((Border)Field(window, "RecompGamesRow")).Visibility == Visibility.Visible &&
      ((ScrollViewer)Field(window, "SettingsScroll")).Visibility == Visibility.Collapsed &&
      ScrollViewer.GetHorizontalScrollBarVisibility(recompList) == ScrollBarVisibility.Disabled &&
      RowValue(ByTitle("Waiting"), "Status") as string == "Ready to play" &&
      RowValue(ByTitle("Interrupted"), "Status") as string == "Needs setup" &&
      (bool)RowValue(ByTitle("Waiting"), "CanOpen")! &&
      (Visibility)RowValue(ByTitle("Interrupted"), "ManualAddVisibility")! == Visibility.Visible &&
      (Visibility)RowValue(ByTitle("Waiting"), "ManualAddVisibility")! == Visibility.Collapsed &&
      RowValue(ByTitle("Self-managed"), "Poster") is BitmapSource &&
      (Visibility)RowValue(ByTitle("Self-managed"), "InstallVisibility")! == Visibility.Visible,
      "Recomp settings show the inline vertical list, local poster, install action and library-aware statuses");
  Require((string?)RowValue(ByTitle("Fixture: Recomp"), "ProjectLabel") == "Project · Recomp" &&
      (string?)RowValue(ByTitle("Waiting"), "ProjectLabel") == "Recomp project",
      "Recomp entries identify the project under the game title and avoid repeating identical names");
  var interrupted = Field(ByTitle("Interrupted"), "<Game>k__BackingField");
  Require((string?)interrupted.GetType().GetProperty("PickerDirectory", Hidden)!.GetValue(interrupted) == browserRoot,
      "The manual Recomp picker starts in the selected game's install folder");
  var nav = typeof(LauncherWindow).GetMethod("NavigateRecompGames", Hidden)!;
  nav.Invoke(window, [Enum.Parse(nav.GetParameters()[0].ParameterType, "Down")]);
  Require(recompList.SelectedIndex == 1, "D-pad navigation moves within the inline Recomp list");
  var readyFilter = (CheckBox)Field(window, "RecompReadyFilter");
  var notInstalledFilter = (CheckBox)Field(window, "RecompNotInstalledFilter");
  var setupFilter = (CheckBox)Field(window, "RecompSetupFilter");
  notInstalledFilter.IsChecked = false;
  setupFilter.IsChecked = false;
  Require(recompList.Items.Count == 1 && RowValue(recompList.Items[0], "Title") as string == "Waiting",
      "Ready to Play filtering uses SteamBoy library membership");
  readyFilter.IsChecked = false;
  Require(recompList.Items.Count == 0 && ((TextBlock)Field(window, "RecompEmptyFilter")).Visibility == Visibility.Visible,
      "Turning off all Recomp filters shows an empty result");
  setupFilter.IsChecked = true;
  Require(recompList.Items.Count == 1 && RowValue(recompList.Items[0], "Title") as string == "Interrupted",
      "Needs setup filtering excludes games already in SteamBoy");
  var updatesFilter = (CheckBox)Field(window, "RecompUpdatesFilter");
  updatesFilter.IsChecked = true;
  Require(recompList.Items.Count == 1 && RowValue(recompList.Items[0], "Title") as string == "Waiting" &&
      (string?)RowValue(recompList.Items[0], "Update") == "Update available · v2.1",
      "Updates available filters the Recomp tab and shows the project's version");
  updatesFilter.IsChecked = false;
  readyFilter.IsChecked = notInstalledFilter.IsChecked = true;
  var panel = (Border)Field(window, "RecompGamesRow");
  panel.Measure(new Size(730, 460));
  panel.Arrange(new Rect(0, 0, 730, 460));
  Shot(panel, ".build/recomp-settings-test.png");
  typeof(LauncherWindow).GetField("ExitResident", Hidden)!.SetValue(window, true);
  CheckLaunchOptionButtons(window, alreadyInSteam);
  window.Close();
 }
 static void CheckLaunchOptionButtons(LauncherWindow window, Game game)
 {
  var targetFolder = Path.GetFullPath(".build/file-picker-runtime/launch target");
  var startFolder = Path.Combine(targetFolder, "Working folder");
  Directory.CreateDirectory(startFolder);
  var targetPath = Path.Combine(targetFolder, "Current game.exe");
  File.WriteAllText(targetPath, "");
  game = game with { Executable = $"\"{targetPath}\" --keep \"existing flags\"", StartDirectory = $"\"{startFolder}\"" };
  typeof(LauncherWindow).GetField("initialized", Hidden)!.SetValue(window, true);
  window.ShowActivated = false;
  window.Show();
  Exception? failure = null;
  _ = window.Dispatcher.BeginInvoke(DispatcherPriority.Background, new System.Action(() =>
  {
   var sheet = window.OwnedWindows.OfType<Window>().Single();
   try
   {
    var rows = (ListBox)Field(sheet, "Rows");
    var target = (Button)((ListBoxItem)rows.Items[0]).Content;
    var start = (Button)((ListBoxItem)rows.Items[1]).Content;
    CheckPathField(target, "Target", targetPath, targetFolder, targetPath);
    CheckPathField(start, "Start in", startFolder, startFolder, null);
    var initialCount = rows.Items.Count;
    var add = ((System.Collections.IEnumerable)rows.Items).OfType<ListBoxItem>().Select(row => row.Content)
        .OfType<Button>().Single(button => Equals(button.Content, "Add --fullscreen"));
    sheet.UpdateLayout();
    var face = (Border)add.Template.FindName("Surface", add);
    Require(add.IsEnabled && add.ActualHeight >= 34 && face.Background is SolidColorBrush fill &&
        add.Foreground is SolidColorBrush ink && ink.Color.R - fill.Color.R > 100,
        "The enabled launch action has a visible label on its themed button");
    var actionEnd = add.TranslatePoint(new Point(add.ActualWidth, 0), rows).X;
    Require(add.ActualWidth < rows.ActualWidth / 2 && actionEnd > rows.ActualWidth - 40,
        "Launch action buttons are compact and aligned to the right edge");
    add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    var capsule = (Border)((ListBoxItem)rows.Items[rows.Items.Count - 2]).Content;
    var remove = (Button)((DockPanel)capsule.Child).Children[0];
    sheet.UpdateLayout();
    Require(Equals(remove.Content, "\u00D7") && remove.ActualWidth >= 32 &&
        System.Windows.Automation.AutomationProperties.GetName(remove) == "Remove --fullscreen",
        "A flag capsule has a visible, labelled remove button beside it");
    Require(Math.Abs(capsule.TranslatePoint(new Point(capsule.ActualWidth, 0), rows).X - actionEnd) < 1,
        "Argument capsules share the action buttons' right edge");
    remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    Require(rows.Items.Count == initialCount && add.IsEnabled, "The remove button deletes its capsule and re-enables quick add");

    void CheckPathField(Button button, string name, string path, string folder, string? selection)
    {
     var value = (TextBlock)((StackPanel)button.Content).Children[1];
     Require(System.Windows.Automation.AutomationProperties.GetName(button) == name && value.Text == path,
         $"{name} displays the shortcut path");
     Exception? pickerFailure = null;
     _ = sheet.Dispatcher.BeginInvoke(DispatcherPriority.Background, new System.Action(async () =>
     {
      var picker = sheet.OwnedWindows.OfType<Window>().Single();
      try
      {
       await Wait(() => !(bool)Field(picker, "loading"));
       Require((string)Field(picker, "currentDirectory") == folder, $"{name} opens at its current path");
       if (selection is not null)
       {
        var entry = ((ListBox)Field(picker, "Entries")).SelectedItem;
        Require((string?)entry.GetType().GetProperty("Path")!.GetValue(entry) == selection,
            "The picker highlights the current shortcut target");
       }
      }
      catch (Exception ex) { pickerFailure = ex; }
      finally { picker.Close(); }
     }));
     button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
     if (pickerFailure is not null) throw pickerFailure;
     Require(value.Text == path, $"Cancelling the {name} picker leaves the value unchanged");
    }
   }
   catch (Exception ex) { failure = ex; }
   finally { sheet.Close(); }
  }));
  ((Task)Invoke(window, "EditLaunchArguments", game)!).GetAwaiter().GetResult();
  if (failure is not null) throw failure;
 }
 static void CheckRecompTracing(string root, MethodInfo read, MethodInfo match)
 {
  var fixture = Path.Combine(root, "recomp-tracing");
  var variant = Path.Combine(fixture, "Game Folder");
  var bundle = Path.Combine(fixture, "Oracle Bundle");
  var fulldex = Path.Combine(fixture, "Early Pokemon");
  var sibling = variant + " 2";
  Directory.CreateDirectory(Path.Combine(fixture, "cache"));
  File.WriteAllText(Path.Combine(fixture, "library.json"), System.Text.Json.JsonSerializer.Serialize(new
  {
   installed = new Dictionary<string, object>
   {
    ["different-launcher"] = new { name = "Old Launcher Name", path = variant, exe = "Setup.exe" },
    ["bundle"] = new { name = "Oracle Bundle", path = bundle, exe = "Oracles.exe" },
    ["pokemon-fulldex"] = new { name = "pokemon-fulldex", path = fulldex, exe = "Pokemon Fulldex.exe" },
    ["sibling"] = new { name = "Different Game", path = sibling, exe = "Unknown.exe" },
    ["wrapper"] = new { name = "Launcher Label", path = Path.Combine(fixture, "Wrapper"), exe = "Original.exe" }
   }
  }));
  File.WriteAllText(Path.Combine(fixture, "cache", "pc-catalog.json"),
      """{"apps":[{"id":"bundle","game":"Oracle of Ages; Oracle of Seasons","origin":"gbc"},{"id":"pokemon-fulldex","game":"Pokemon FireRed","origin":"gba"}]}""");
  var direct = new Game("shortcut:501", "Pokémon Violet", 501, 501, true,
      Executable: $"\"{Path.Combine(variant, "actual", "game.exe")}\"");
  var executable = Path.Combine(bundle, "Oracles.exe");
  var ages = new Game("shortcut:502", "Oracle of Ages", 502, 502, true, Executable: $"\"{executable}\" --game ages");
  var seasons = new Game("shortcut:503", "Oracle of Seasons", 503, 503, true, Executable: $"\"{executable}\" --game seasons");
  var wrapper = new Game("shortcut:504", "Wrapped Game", 504, 504, true, Executable: "cmd.exe",
      StartDirectory: Path.Combine(fixture, "Wrapper"), LaunchOptions: "/c play.cmd");
  var launcher = $"\"{Path.Combine(fulldex, "Pokemon Fulldex.exe")}\"";
  var fireRed = new Game("shortcut:505", "Pokemon FireRed", 505, 505, true, Executable: launcher, LaunchOptions: "--game BPRE");
  var alphaSapphire = new Game("shortcut:506", "Pokemon Alpha Sapphire", 506, 506, true, Executable: launcher + " --game ECLA");
  var pokemonY = new Game("shortcut:507", "Pokemon Y", 507, 507, true, Executable: launcher, LaunchOptions: "--game EK2A");
  var other = new Game("shortcut:508", "Another Game", 508, 508, true,
      Executable: $"\"{Path.Combine(fulldex, "Other.exe")}\"");
  Game[] games = [direct, ages, seasons, wrapper, fireRed, alphaSapphire, pokemonY, other];
  var result = (IReadOnlyDictionary<string, Game[]>)match.Invoke(null,
      [read.Invoke(null, [fixture])!, games])!;
  var linksType = Assembly.GetType("FakeSteam.Steam.RecompProjectLinks")!;
  var getSnapshot = linksType.GetMethod("Snapshot", Hidden | BindingFlags.Static)!;
  var account = Path.Combine(fixture, "userdata", "42");
  Game[] fullDexGames = [fireRed with { UserDirectory = account }, alphaSapphire with { UserDirectory = account },
      pokemonY with { UserDirectory = account }];
  var oldExecutable = Path.Combine(fulldex, "Pokemon Fulldex.exe");
  Directory.CreateDirectory(fulldex);
  File.WriteAllText(oldExecutable, "");
  getSnapshot.Invoke(null, [fixture, account, read.Invoke(null, [fixture]), fullDexGames]);
  File.Delete(oldExecutable);
  var installFile = Path.Combine(fixture, "library.json");
  var replacementDirectory = Path.Combine(fixture, "Updated FullDex");
  Directory.CreateDirectory(replacementDirectory);
  var replacement = Path.Combine(replacementDirectory, "Pokemon Fulldex.exe");
  File.WriteAllText(replacement, "");
  var updatedLibrary = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(installFile))!;
  updatedLibrary["installed"]!["pokemon-fulldex"]!["path"] = replacementDirectory;
  var movedFixture = Path.Combine(fixture, "moved");
  Directory.CreateDirectory(movedFixture);
  File.WriteAllText(Path.Combine(movedFixture, "library.json"), updatedLibrary.ToJsonString());
  var newProjects = read.Invoke(null, [movedFixture]);
  var savedLinks = getSnapshot.Invoke(null, [fixture, account, newProjects, fullDexGames]);
  var linkedMatcher = read.DeclaringType!.GetMethod("MatchLinked", Hidden | BindingFlags.Static)!;
  var afterUpdate = (IReadOnlyDictionary<string, Game[]>)linkedMatcher.Invoke(null, [newProjects, fullDexGames, savedLinks])!;
  Require(afterUpdate["pokemon-fulldex"].SequenceEqual(fullDexGames),
      "Saved FullDex project links survive a changed installation path for all three variants");
  var needsRepair = linksType.GetMethod("NeedsRepair", Hidden | BindingFlags.Static)!;
  var links = (System.Collections.IDictionary)savedLinks!;
  Require(fullDexGames.All(game => (bool)needsRepair.Invoke(null, [game, links[game.Key]])!),
      "Automatic repair recognizes a vanished, previously verified executable for every linked game");
  var retarget = linksType.GetMethod("Retarget", Hidden | BindingFlags.Static)!;
  var repaired = fullDexGames.Select(game => (Game)retarget.Invoke(null, [game, oldExecutable, replacement])!).ToArray();
  Require(repaired.Zip(fullDexGames).All(pair => pair.First.Key == pair.Second.Key &&
      pair.First.ArtworkId == pair.Second.ArtworkId && pair.First.LaunchId == pair.Second.LaunchId &&
      pair.First.LaunchOptions == pair.Second.LaunchOptions && pair.First.StartDirectory == replacementDirectory) &&
      repaired[1].Executable == $"\"{replacement}\" --game ECLA",
      "Retargeting preserves the Steam IDs and both forms of FullDex game selector");
  Require(result["different-launcher"].SequenceEqual([direct]) && result["sibling"].Length == 0 &&
      result["wrapper"].SequenceEqual([wrapper]),
      "Recomp follows replacement executables and wrapper launch paths inside the install folder");
  Require(result["bundle"].SequenceEqual([ages, seasons]),
      "A shared Recomp executable matches both Oracle games using their distinct Steam shortcuts");
  Require(result["pokemon-fulldex"].SequenceEqual([fireRed, alphaSapphire, pokemonY]),
      "Fulldex matches all per-game shortcuts even when the catalog lists only FireRed");
  var details = read.DeclaringType!.GetMethod("FindForDetails", Hidden | BindingFlags.Static)!;
  Require(new[] { fireRed, alphaSapphire, pokemonY }.All(game =>
      details.Invoke(null, [fixture, game, games]) is { } project &&
      (string?)project.GetType().GetProperty("PageLink", Hidden)!.GetValue(project) == "recomplauncher://game/pokemon-fulldex") &&
      details.Invoke(null, [fixture, other, games]) is null,
      "Each Fulldex details page links to the project and leaves unrelated games alone");
 }
 static Window NewPicker(Settings settings,LauncherLog log,string kind,string? initialFolder=null){var pad=Activator.CreateInstance(Assembly.GetType("FakeSteam.Windows.Gamepad")!,true)!;return (Window)Activator.CreateInstance(typeof(ImageFilePicker),Hidden,null,new object[]{settings,log,pad,"Choose poster",Enum.Parse(Assembly.GetType("FakeSteam.Presentation.FilePickerKind")!,kind),initialFolder!},null)!;}
 static void CheckPlayback(Settings settings,LauncherLog log,string folder){
  File.WriteAllText(Path.Combine(settings.BaseDirectory,"effect-strength.json"),"{\"Disc\":100,\"Cartridge\":50}");
  var window=new LauncherWindow(settings,log);
  var tilt = (Slider)Field(window, "CartridgeTiltSlider");
  Require(tilt.Value == 30, "Selected cartridges default to a 30 degree tilt");
  tilt.Value = 45;
  Invoke(window, "SaveEffectStrength");
  using (var effect = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(settings.BaseDirectory, "effect-strength.json"))))
   Require(effect.RootElement.GetProperty("CartridgeTilt").GetDouble() == 45, "The selected cartridge tilt is saved");
  Require(((Slider)Field(window,"DiscStrengthSlider")).Value==0&&((Slider)Field(window,"CartridgeStrengthSlider")).Value==-25,"Old disc and cartridge preferences move to the new scales");
  using (var effect = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(settings.BaseDirectory, "effect-strength.json"))))
   Require(effect.RootElement.GetProperty("DiscBaseline").GetInt32() == 2 && effect.RootElement.GetProperty("CartridgeBaseline").GetInt32() == 2,"Both migrated baselines are saved");
  var playbackPath=Path.Combine(settings.BaseDirectory,"wallpaper-playback.json");
  File.WriteAllText(playbackPath,System.Text.Json.JsonSerializer.Serialize(new{RandomStart=true,Audio=true,VideoFolder=folder,Alignment=2}));
  var preferences=Invoke(window,"LoadWallpaperPlayback")!;
  var playbackType=preferences.GetType();
  Require(playbackType.GetProperty("Alignment")!.GetValue(preferences)?.ToString()=="Center" &&
      playbackType.GetProperty("Mode")!.GetValue(preferences)?.ToString()=="Anchored","Legacy wallpaper settings keep their center anchor");
  void Set(string field,object value) => window.GetType().GetField(field,Hidden)!.SetValue(window,value);
  void SetEnum(string field,string value) => Set(field,Enum.Parse(window.GetType().GetField(field,Hidden)!.FieldType,value));
  Set("wallpaperPlayback",preferences);
  Invoke(window,"SaveWallpaperPlayback");Require(File.ReadAllText(Path.Combine(settings.BaseDirectory,"wallpaper-playback.json")).Contains("RandomStart"),"Playback preferences saved");
  var chosen=(string)Invoke(window,"FolderWallpaper")!;Require(chosen.EndsWith("sample.mp4")&&(string)Invoke(window,"FolderWallpaper")! ==chosen,"One MP4 is selected and kept through library refreshes");
  var seek=typeof(LauncherWindow).GetMethod("RandomWallpaperPosition",Hidden|BindingFlags.Static)!;var starts=Enumerable.Range(0,30).Select(_=>(TimeSpan)seek.Invoke(null,new object[]{TimeSpan.FromSeconds(60)})!).ToArray();Require(starts.All(t=>t.TotalSeconds>=0&&t.TotalSeconds<60)&&starts.Distinct().Count()>1,"Random starts stay within actual video duration");
  var disc=(Slider)Field(window,"DiscStrengthSlider");var cart=(Slider)Field(window,"CartridgeStrengthSlider");
  disc.Value=0;cart.Value=0;Require((double)Invoke(window,"EffectStrength",true)! ==2&&(double)Invoke(window,"EffectStrength",false)! ==2,"Disc and cartridge zero both use their old +100 percent strength");
  cart.Value=-100;Require((double)Invoke(window,"EffectStrength",false)! ==0,"Cartridge minimum disables distortion");
  cart.Value=100;Require((double)Invoke(window,"EffectStrength",false)! ==4,"Cartridge maximum doubles the new baseline");cart.Value=0;
  disc.Value=-100;Require((double)Invoke(window,"EffectStrength",true)! ==0,"Disc minimum disables distortion");disc.Value=100;Require((double)Invoke(window,"EffectStrength",true)! ==4,"Disc maximum doubles the new baseline");disc.Value=0;
  var movie=(MediaElement)Field(window,"WallpaperMovie");movie.Source=new Uri(chosen);Invoke(window,"ApplyWallpaperAudio");Require(!movie.IsMuted&&movie.Volume==1,"Supplied MP4 audio can be enabled");
  Invoke(window,"FadeWallpaperForGame");
  PumpDispatcher(250);
  Require(movie.Volume>0&&movie.Volume<1&&!movie.IsMuted,"Wallpaper audio fades through intermediate volumes");
  for(var attempt=0;attempt<15&&(!movie.IsMuted||movie.Volume!=0);attempt++)
   PumpDispatcher(75);
  Require(movie.IsMuted&&movie.Volume==0,"Wallpaper audio reaches silence at game handoff");
  Invoke(window,"ResumeWallpaperAfterGame");
  Require(!movie.IsMuted&&movie.Volume==1,"Wallpaper audio is restored after the game");
  movie.Source=new Uri(Path.Combine(settings.BaseDirectory,"imported-wallpapers","recording.mp4"));Invoke(window,"ApplyWallpaperAudio");Require(movie.IsMuted,"Wallpaper Engine recordings remain silent");
  Invoke(window,"UpdateWallpaperPlaybackControls");Require(((CheckBox)Field(window,"WallpaperRandomStartCheck")).IsChecked==true&&((CheckBox)Field(window,"WallpaperAudioCheck")).IsChecked==true,"Settings expose real checkbox states");
  window.GetType().GetField("ExitResident",Hidden)!.SetValue(window,true);var imagePath=Path.Combine(folder,"Poster.png");
  Invoke(window,"ApplyPickedWallpaper",imagePath);
  Require(((Image)Field(window,"WallpaperPoster")).Source is BitmapSource &&
      ((MediaElement)Field(window,"WallpaperMovie")).Source is null &&
      (string?)Invoke(window,"LoadWallpaperPreference")==imagePath,
      "Static wallpaper replaces video and persists the selected image");
  var layer=(Canvas)Field(window,"WallpaperLayer");
  layer.Measure(new Size(800,450));layer.Arrange(new Rect(0,0,800,450));
  var poster=(Image)Field(window,"WallpaperPoster");
  var live=(Image)Field(window,"WallpaperScene");
  var wallpaperPixels=new byte[160*90*4];
  for(var i=0;i<wallpaperPixels.Length;i+=4)
  {
   wallpaperPixels[i/(160*4)<45 ? i+2 : i]=255;
   wallpaperPixels[i+3]=255;
  }
  var wallpaperPattern=BitmapSource.Create(160,90,120,96,PixelFormats.Bgra32,null,wallpaperPixels,160*4);
  poster.Source=live.Source=wallpaperPattern;
  var grid=(System.Windows.Controls.Primitives.UniformGrid)Field(window,"WallpaperAnchorGrid");
  Require(grid.Rows==3&&grid.Columns==3&&grid.Children.Count==9,"Anchor picker offers a square of nine points");
  bool Available(string row) => (bool)Invoke(window,"SettingsAvailable",
      Enum.Parse(window.GetType().GetField("settingsRow",Hidden)!.FieldType,row))!;
  var navigateAnchor=window.GetType().GetMethod("NavigateWallpaperAnchorGrid",Hidden)!;
  void AnchorAction(string action) => navigateAnchor.Invoke(window,[Enum.Parse(navigateAnchor.GetParameters()[0].ParameterType,action)]);
  Require(Available("WallpaperMode")&&Available("WallpaperAlignment"),"Standard anchored mode shows the mode and anchor settings");
  Invoke(window,"OpenWallpaperAnchorGrid");
  Require(grid.Visibility==Visibility.Visible,"Opening the anchor picker reveals the grid");
  AnchorAction("Up");
  AnchorAction("Previous");
  AnchorAction("Play");
  Require(Canvas.GetLeft(poster)==0&&Canvas.GetTop(poster)==0&&Canvas.GetLeft(live)==0&&Canvas.GetTop(live)==0,
      "Top left aligns both still and live wallpapers");
  Require(grid.Visibility==Visibility.Collapsed,"Confirming an anchor closes the grid");
  Invoke(window,"SetWallpaperAnchor",8);
  bool Near(double actual,double expected) => Math.Abs(actual-expected)<.001;
  Require(Near(Canvas.GetLeft(poster)+poster.Width,800)&&Near(Canvas.GetTop(poster)+poster.Height,450)&&
      Canvas.GetLeft(live)==Canvas.GetLeft(poster)&&Canvas.GetTop(live)==Canvas.GetTop(poster)&&
      Equals(((Button)Field(window,"WallpaperAlignmentButton")).Content,"Bottom right"),"Bottom right aligns both layers and updates the control");
  var restored=Invoke(window,"LoadWallpaperPlayback")!;
  Require(playbackType.GetProperty("Alignment")!.GetValue(restored)?.ToString()=="BottomRight","Wallpaper anchor survives reload");

  var mode=(ComboBox)Field(window,"WallpaperModePicker");
  mode.SelectedIndex=1;
  Require(Available("WallpaperMode")&&!Available("WallpaperAlignment"),"Standard expansive mode hides the anchor setting");
  restored=Invoke(window,"LoadWallpaperPlayback")!;
  Require(playbackType.GetProperty("Mode")!.GetValue(restored)?.ToString()=="Expansive","Standard wallpaper mode survives reload");
  Set("recent",Enumerable.Range(0,3).Select(i=>new Game(i.ToString(),$"Game {i}",0,0,false)).ToArray());
  void Frame() => Invoke(window,"FrameWallpaper",false);
  Point Offset()
  {
   var still=(TranslateTransform)poster.RenderTransform;
   var scene=(TranslateTransform)live.RenderTransform;
   Require(Near(still.X,scene.X)&&Near(still.Y,scene.Y),"Still and live layers pan together");
   return new Point(still.X,still.Y);
  }
  Frame();
  var offset=Offset();
  Require(Near(offset.X,0)&&Near(offset.Y,(450-poster.Height)/2),"Expansive starts at the middle of the left edge");
  CheckRenderedWallpaperCenter(settings,log,wallpaperPattern);
  if(SystemParameters.ClientAreaAnimation)
  {
   Set("recentIndex",2);
   Invoke(window,"FrameWallpaper",true);
   Invoke(window,"StepWallpaperPan",.08);
   var moving=((TranslateTransform)poster.RenderTransform).X;
   Require(moving<0&&moving>800-poster.Width,"Wallpaper travels through intermediate positions");
   Set("recentIndex",0);
   Invoke(window,"FrameWallpaper",true);
   Require(Near(((TranslateTransform)poster.RenderTransform).X,moving),"Changing direction keeps the current position");
   Invoke(window,"StepWallpaperPan",.01);
   Require(((TranslateTransform)poster.RenderTransform).X<moving,"Changing direction preserves momentum");
   Invoke(window,"StepWallpaperPan",2d);
   Require(Near(((TranslateTransform)poster.RenderTransform).X,0),"A pan settles exactly at the edge");
  }
  Set("recentIndex",1);
  Frame();
  Require(Near(Offset().X,(800-poster.Width)/2),"Expansive pans proportionally across the row");
  Set("recentIndex",2);
  Frame();
  Require(Near(Offset().X+poster.Width,800),"Expansive reaches the right edge at the last game");
  SetEnum("shelf","Collections");
  Set("upperCollections",true);
  Frame();
  Require(Near(Offset().Y,0),"Collections show the top edge");
  Set("upperCollections",false);
  Frame();
  Require(Near(Offset().Y+poster.Height,450),"Consoles show the bottom edge");
  if(SystemParameters.ClientAreaAnimation)
  {
   SetEnum("shelf","Recent");
   Invoke(window,"FrameWallpaper",true);
   Invoke(window,"StepWallpaperPan",.1);
   var returning=((TranslateTransform)poster.RenderTransform).Y;
   Require(returning>450-poster.Height&&returning<(450-poster.Height)/2,"Wallpaper eases up from Consoles");
   Invoke(window,"StepWallpaperPan",2d);
   Require(Near(Offset().Y,(450-poster.Height)/2),"Returning to Recent settles at the vertical center");
  }
  Set("xmbEnabled",true);
  Require(Available("WallpaperMode")&&!Available("WallpaperAlignment"),"XMB exposes the shared expansive wallpaper mode");
  Set("wallpaperPanPosition",new Point(0,1));
  Set("wallpaperPanVelocity",new Vector(0,-1));
  Invoke(window,"FrameWallpaper",true);
  Require(Near(Offset().Y,(450-poster.Height)/2),"Entering XMB immediately centers the wallpaper vertically");
  Set("xmbColumn",1);
  Invoke(window,"FrameWallpaper",true);
  if(SystemParameters.ClientAreaAnimation)
  {
   Invoke(window,"StepWallpaperPan",.08);
   var moving=Offset();
   Require(moving.X<0&&moving.X>(800-poster.Width)/2&&Near(moving.Y,(450-poster.Height)/2),
     "Changing XMB columns animates horizontally without vertical drift");
  }
  Frame();
  Require(Near(Offset().X,(800-poster.Width)/2),"The middle XMB column centers the wallpaper horizontally");
  Set("xmbGameIndex",2);
  Frame();
  Require(Near(Offset().X,(800-poster.Width)/2)&&Near(Offset().Y,(450-poster.Height)/2),
      "Moving down inside an XMB column leaves the wallpaper in place");
  Set("xmbColumn",2);
  Frame();
  Require(Near(Offset().X+poster.Width,800)&&Near(Offset().Y,(450-poster.Height)/2),
      "The last XMB column reaches the right edge while staying vertically centered");
  mode.SelectedIndex=0;
  Frame();
  Require(Near(Canvas.GetLeft(poster)+poster.Width,800)&&Near(Canvas.GetTop(poster)+poster.Height,450)&&
      poster.RenderTransform.Value.IsIdentity,"XMB anchored mode restores the saved anchor");
  Require(Available("WallpaperMode")&&Available("WallpaperAlignment"),"XMB anchored mode exposes the anchor setting");
  Set("xmbEnabled",false);
  Set("bladesEnabled",true);
  Require(!Available("WallpaperMode")&&Available("WallpaperAlignment"),"Blades shows the anchor setting");
  window.Close();
 }
 static void CheckRenderedWallpaperCenter(Settings settings,LauncherLog log,BitmapSource pattern)
 {
  var launcher=new LauncherWindow(settings,log);
  launcher.GetType().GetField("ExitResident",Hidden)!.SetValue(launcher,true);
  var layer=(Canvas)Field(launcher,"WallpaperLayer");
  ((Panel)layer.Parent).Children.Remove(layer);
  layer.Width=800;
  layer.Height=450;
  var host=new Window{Content=layer,SizeToContent=SizeToContent.WidthAndHeight,WindowStyle=WindowStyle.None,
      Left=-10000,Top=-10000,ShowInTaskbar=false,ShowActivated=false};
  try
  {
   host.Show();
   var poster=(Image)Field(launcher,"WallpaperPoster");
   poster.Source=pattern;
   Invoke(launcher,"UpdateWallpaperPlaybackControls");
   Invoke(launcher,"FrameWallpaper",false);
   host.UpdateLayout();
   var centered=new RenderTargetBitmap(800,450,96,96,PixelFormats.Pbgra32);
   centered.Render(layer);
   byte Sample(int x,int y,int channel)
   {
    var pixel=new byte[4];
    centered.CopyPixels(new Int32Rect(x,y,1,1),pixel,4,0);
    return pixel[channel];
   }
   Require(Sample(2,221,2)>240&&Sample(2,229,0)>240&&Sample(798,221,2)>240,
       "The rendered wallpaper midpoint crosses the viewport center and fills both sides");
  }
  finally
  {
   host.Close();
   launcher.Close();
  }
 }
 static void PumpDispatcher(int milliseconds)
 {
  var frame=new System.Windows.Threading.DispatcherFrame();
  var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(milliseconds)};
  timer.Tick+=(_,_)=>{timer.Stop();frame.Continue=false;};
  timer.Start();
  System.Windows.Threading.Dispatcher.PushFrame(frame);
 }
 static object Field(object o,string name)=>o.GetType().GetField(name,Hidden)!.GetValue(o)!;
 static object? Invoke(object o,string method,params object?[] args)=>o.GetType().GetMethod(method,Hidden|BindingFlags.DeclaredOnly)!.Invoke(o,args);
 static void Action(object o,string action){var m=o.GetType().GetMethod("Navigate",Hidden)!;m.Invoke(o,new[]{Enum.Parse(m.GetParameters()[0].ParameterType,action)});}
 static async Task Wait(Func<bool> ready){for(var i=0;i<100&&!ready();i++)await Task.Delay(40);if(!ready())throw new Exception("UI did not finish loading");}
 static void Require(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS "+text);}
 static void Shot(FrameworkElement view,string path){view.UpdateLayout();var bitmap=new RenderTargetBitmap((int)view.ActualWidth,(int)view.ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(view);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));using var file=File.Create(path);png.Save(file);}
}

