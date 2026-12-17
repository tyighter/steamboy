using System.IO;
using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FakeSteam;
using FakeSteam.Steam;
using FakeSteam.Presentation;
class Check
{
const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;const BindingFlags Static=BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
static object Field(object o,string name)=>o.GetType().GetField(name,Hidden)!.GetValue(o)!;
static void Set(object o,string name,object? value)=>o.GetType().GetField(name,Hidden)!.SetValue(o,value);
static object? Call(object o,string name,params object?[] args)=>o.GetType().GetMethod(name,Hidden|BindingFlags.DeclaredOnly)!.Invoke(o,args);
static double DiscAngle(object media){
 var root=(DependencyObject)media.GetType().GetProperty("Element")!.GetValue(media)!;
 double? Find(DependencyObject node){if(node is System.Windows.Controls.Viewport3D viewport){var content=viewport.Children.OfType<System.Windows.Media.Media3D.ModelVisual3D>().Last().Content;return content.Transform is System.Windows.Media.Media3D.RotateTransform3D spin?((System.Windows.Media.Media3D.AxisAngleRotation3D)spin.Rotation).Angle:null;}for(var i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)if(Find(VisualTreeHelper.GetChild(node,i)) is {} found)return found;return null;}
 return Find(root)??throw new Exception("Disc rotation not found");
}
static void Require(bool ok,string message){if(!ok)throw new Exception(message);Console.WriteLine("PASS "+message);}
static void Shot(FrameworkElement view,string file){view.UpdateLayout();var image=new RenderTargetBitmap((int)view.ActualWidth,(int)view.ActualHeight,96,96,PixelFormats.Pbgra32);image.Render(view);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));using var stream=File.Create(file);png.Save(stream);}
[STAThread]static void Main(string[] args)
{
var root=Path.GetFullPath(".build/launch-collections-runtime");Directory.CreateDirectory(root);File.WriteAllText(Path.Combine(root,"theme.json"),"\"standard\"");File.WriteAllText(Path.Combine(root,"home-trailers.json"),"false");File.WriteAllText(Path.Combine(root,"audio-options.json"),"{\"ThemeSounds\":false,\"AdventureAmbience\":false}");foreach(var file in new[]{"launchbox-catalog.zip","launchbox-metadata.json","launchbox-media.json","launchbox-matches.json"})if(File.Exists("library-data/runtime/"+file))File.Copy("library-data/runtime/"+file,Path.Combine(root,file),true);
File.Delete(Path.Combine(root,"recent-launches.json"));var app=new Application();var settings=Settings.Load(Path.Combine(root,"launcher.json")) with{Input="keyboard",AnimateWallpaper=false,ThemePath=Path.GetFullPath("assets/SteamTheme")};var win=new LauncherWindow(settings,new LauncherLog(Path.Combine(root,"check.log")));
typeof(LauncherWindow).GetEvent("StartupReady",Hidden)!.GetAddMethod(true)!.Invoke(win,[new EventHandler(async(_,_)=>{try{
Set(win,"startupComplete",true);Call(win,"Render",false);await Task.Delay(100);var theme=(ThemeAssets)Field(win,"theme");var library=(SteamLibrary)Field(win,"library");var recent=(IReadOnlyList<Game>)Field(win,"recent");
if (args is ["--featured-cartridge"])
{
    var featuredGame = library.Collections.First(c => c.Name.Equals("GBA", StringComparison.OrdinalIgnoreCase)).Games.First();
    await CheckFeaturedCartridge(win, featuredGame);
    return;
}
var cover=theme.CollectionCover(new SteamCollection("brand-new-3ds-id","3DS",[]));Require(cover is not null&&Path.GetFullPath(cover)==Path.GetFullPath("assets/Collection Covers/3DS.png"),"New 3DS collection resolves its named PNG without a manifest entry");Require(!Directory.Exists("assets/SteamTheme/Collection Covers")&&File.Exists("assets/Collection Covers/untitled.af"),"Collection cover folder moved with editing files preserved");
var gameCase=typeof(ThemeAssets).Assembly.GetType("FakeSteam.Presentation.GameCase")!;var bitmap=ThemeAssets.Image(cover,120)!;object?[] preparedArgs=["Background case",bitmap,null,.22,false,0,false,false,"switch",null,false,null,null,false,default(SpineAlignment),0,false];await Task.Run(()=>gameCase.GetMethod("Prepare",Static)!.Invoke(null,preparedArgs));var keyType=gameCase.GetNestedType("CaseKey",BindingFlags.NonPublic)!;object?[] keyArgs=[..preparedArgs,Enum.Parse(keyType.GetProperty("BoxType")!.PropertyType,"Default"),false,default(CaseSideEdits)];var key=Activator.CreateInstance(keyType,BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public,null,keyArgs,null)!;var prepared=gameCase.GetMethod("Prepared",Static)!.Invoke(null,[key])!;var repeated=gameCase.GetMethod("Prepared",Static)!.Invoke(null,[key]);Require(ReferenceEquals(prepared,repeated),"Case models are reused across visits");Require(((System.Windows.Media.Media3D.Model3DGroup)prepared.GetType().GetProperty("Main")!.GetValue(prepared)!).IsFrozen,"Background-prepared geometry is frozen and shareable");
Call(win,"ApplyTheme",3);var many=Enumerable.Range(0,45).Select(i=>recent[i%recent.Count] with{Key="fixture:"+i,Name="Game "+i}).ToArray();Set(win,"recent",many);Set(win,"bladesPage",1);Call(win,"Render",false);var view=Field(win,"BladesView");var columns=(int)view.GetType().GetProperty("GridColumns",Hidden)!.GetValue(view)!;var home=Field(view,"homeGrid");Require(((System.Collections.ICollection)Field(home,"items")).Count==columns*2,"Blades recents are capped at two rows");Set(win,"bladesFocus",columns*2+1);Call(win,"Render",false);var execute=typeof(LauncherWindow).GetMethod("Execute",Hidden)!;var padType=execute.GetParameters()[0].ParameterType;execute.Invoke(win,[Enum.Parse(padType,"Down")]);Require((int)Field(win,"bladesFocus")<=columns*2+1,"Blades controller cannot enter a third row");
Set(win,"bladesFocus",2);Call(win,"Render",false);win.UpdateLayout();
var posterViews=(System.Collections.IDictionary)Field(home,"views");
var nextPoster=(FrameworkElement)posterViews[1]!;
var panes=(Array)Field(view,"paneSurfaces");
var selector=(TranslateTransform)Field(home,"selectorOffset");
var left=selector.X;var right=Canvas.GetLeft(nextPoster);
void Navigate(string direction)
{
    var first=posterViews[0];var next=posterViews[1];var pane=panes.GetValue(1);
    execute.Invoke(win,[Enum.Parse(padType,direction)]);
    if(!ReferenceEquals(first,posterViews[0])||!ReferenceEquals(next,posterViews[1])||!ReferenceEquals(pane,panes.GetValue(1)))
        throw new Exception("Recents navigation replaced the pane or poster visuals");
}
Navigate("Next");
var movedBetweenCovers=false;
for(var frame=0;frame<20&&!movedBetweenCovers;frame++)
{
    await Task.Delay(10);
    movedBetweenCovers=selector.X>left+.1&&selector.X<right-.1;
}
if(SystemParameters.ClientAreaAnimation)Require(movedBetweenCovers,"Recents selector renders intermediate positions between covers");
for(var step=0;step<8;step++)
{
    Navigate("Previous");Navigate("Next");
    await Task.Delay(12);
}
Navigate("Down");Navigate("Up");await Task.Delay(500);
Require((int)Field(win,"bladesFocus")==3&&Math.Abs(selector.X-right)<.1&&Math.Abs(selector.Y)<.1,"Fast reversals and row changes settle on the current cover");
Console.WriteLine("PASS Recents navigation reuses the pane and poster visuals on every input");

Set(win,"bladesFocus",6);Call(win,"Render",false);var launched=many[5];Call(win,"OpenGameDetails");await Task.Delay(100);Set(win,"recent",new[]{launched}.Concat(many.Where(g=>g.Key!=launched.Key)).ToArray());Call(win,"Render",false);Require(((Game)typeof(LauncherWindow).GetProperty("Selected",Hidden)!.GetValue(win)!).Key==launched.Key,"Open details remains on the launched game after recents reorder");Call(win,"RestoreBladesSelection",launched.Key,true);Call(win,"CloseDetails");Require(((Game)typeof(LauncherWindow).GetProperty("Selected",Hidden)!.GetValue(win)!).Key==launched.Key,"Closing details retains the same Blades selection after reorder");Set(win,"recent",recent);Call(win,"ApplyTheme",0);Call(win,"Render",false);
var index=library.Collections.ToList().FindIndex(c=>c.Games.Count>=4);Require(index>=0,"A collection is available for responsiveness checks");var clock=Stopwatch.StartNew();Call(win,"OpenCollection",index);Require(!(bool)Field(win,"busy"),"Opening a collection does not lock navigation during preparation");Console.WriteLine("MEASURE collection open request "+clock.ElapsedMilliseconds+" ms");execute.Invoke(win,[Enum.Parse(padType,"Exit")]);for(var wait=0;wait<100&&(bool)Field(win,"collectionClosing");wait++)await Task.Delay(20);Require(Field(win,"shelf").ToString()=="Collections","Backing out while preparing does not reopen the collection");clock.Restart();Call(win,"OpenCollection",index);for(var wait=0;wait<800&&(Field(win,"shelf").ToString()!="Members"||(bool)Field(win,"collectionOpening"));wait++)await Task.Delay(25);Require(Field(win,"shelf").ToString()=="Members"&&!(bool)Field(win,"collectionOpening"),"Prepared collection opens after staged visual creation");Console.WriteLine("MEASURE warm collection ready "+clock.ElapsedMilliseconds+" ms");Shot(win,".build/collections-responsive.png");
Call(win,"ReturnToCollections");
if(SystemParameters.ClientAreaAnimation){Require((bool)Field(win,"collectionClosing")&&Field(win,"shelf").ToString()=="Members","Closing keeps members present while their reverse motion runs");await Task.Delay(150);Require((bool)Field(Field(win,"MembersRow"),"folding"),"Member row folds without being rearranged mid-animation");}
for(var wait=0;wait<100&&(bool)Field(win,"collectionClosing");wait++)await Task.Delay(20);
Require(Field(win,"shelf").ToString()=="Collections"&&Field(win,"openCollection") is null,"Reverse motion ends on the expanded collection row");
Call(win,"OpenCollection",index);for(var wait=0;wait<250&&(Field(win,"shelf").ToString()!="Members"||(bool)Field(win,"collectionOpening"));wait++)await Task.Delay(25);
Require(!(bool)Field(Field(win,"MembersRow"),"folding"),"Reopening releases reverse animation state");

Require(!(bool)Call(win,"HandoffToGameWindow",IntPtr.Zero,CancellationToken.None)!&&win.WindowState==WindowState.Normal,"A vanished startup window cannot minimize SteamBoy");
var game=(Game)typeof(LauncherWindow).GetProperty("Selected",Hidden)!.GetValue(win)!;using var cancel=new CancellationTokenSource();var intro=(Task)Call(win,"BeginLaunchPresentation",game,cancel.Token)!;
for(var wait=0;wait<300&&Field(win,"launchVisualPhase").ToString()!="Fading";wait++)await Task.Delay(10);
var elapsed=Stopwatch.StartNew();await Task.Delay(130);Console.WriteLine("MEASURE wait "+elapsed.ElapsedMilliseconds+" dispatcher "+win.Dispatcher.CheckAccess()+" assembly "+typeof(LauncherWindow).Assembly.Location);var fade=((UIElement)Field(win,"LaunchPosterHost")).Opacity;Console.WriteLine("MEASURE cover fade "+fade+" children "+((Grid)Field(win,"LaunchPosterHost")).Children.Count+" phase "+Field(win,"launchVisualPhase"));for(var wait=0;wait<100&&(fade>=.98||fade<=.05);wait++){await Task.Delay(10);fade=((UIElement)Field(win,"LaunchPosterHost")).Opacity;}Console.WriteLine("MEASURE sampled fade "+fade);Require(fade>.05&&fade<.98,"Cover has a continuous intermediate fade rather than disappearing abruptly");Shot(win,".build/launch-cover-mid-fade.png");for(var wait=0;wait<300&&Field(win,"launchVisualPhase").ToString()!="Hold";wait++)await Task.Delay(10);Require(((UIElement)Field(win,"launchArtwork")).Opacity<.01&&((UIElement)Field(win,"LaunchMediaHost")).Opacity>.99,"Launch cover fades out to reveal the physical media");Require(((UIElement)Field(win,"SceneSurface")).Effect is null,"Physical media pauses before its selection animation");var target=(Rect)Field(win,"launchBounds");var media=Field(win,"launchMedia");var measure=(Delegate)media.GetType().GetProperty("CoverBounds")!.GetValue(media)!;var actual=(Rect)measure.DynamicInvoke(Field(win,"LaunchShield"),false)!;Require(Math.Abs((actual.Left+actual.Width/2)-(target.Left+target.Width/2))<2&&Math.Abs((actual.Top+actual.Height/2)-(target.Top+target.Height/2))<2,"Media stays centered on the original selected artwork");Require(((FrameworkElement)Field(win,"MembersRow")).IsVisible,"Collection page remains visible during launch");var pause=Stopwatch.StartNew();while(Field(win,"launchVisualPhase").ToString()=="Hold")await Task.Delay(10);Console.WriteLine("MEASURE still pause "+pause.ElapsedMilliseconds+" ms");Require(pause.ElapsedMilliseconds>=400,"Media remains still for half a second after the fade finishes");await intro.WaitAsync(TimeSpan.FromSeconds(15));Require((long)Field(win,"launchHandoffReadyAt")-(long)Field(win,"launchMotionReadyAt")>=1000,"Handoff waits at least one second after actual media readiness");Require(((UIElement)Field(win,"SceneSurface")).Effect is not null,"Launch uses the home-screen ripple or vortex on the existing scene");Shot(win,".build/launch-media-motion.png");
var desktop=typeof(ThemeAssets).Assembly.GetType("FakeSteam.Windows.Desktop")!;var ownsFocus=(bool)desktop.GetMethod("ForegroundOwnedBy",Static)!.Invoke(null,[win])!;
var fixture=new Window{Title="SteamBoy handoff fixture",Width=500,Height=350,Background=Brushes.DarkSlateBlue};fixture.Show();fixture.UpdateLayout();
var handle=new System.Windows.Interop.WindowInteropHelper(fixture).Handle;
Require((bool)Call(win,"HandoffToGameWindow",handle,CancellationToken.None)!,"A valid game window accepts the initial handoff");
await Task.Delay(450);var foreground=(IntPtr)desktop.GetMethod("GetForegroundWindow",Static)!.Invoke(null,null)!;Console.WriteLine("MEASURE native foreground "+foreground);
bool GameAboveLauncher(){var launcherHandle=new System.Windows.Interop.WindowInteropHelper(win).Handle;var next=handle;for(var i=0;i<512&&next!=IntPtr.Zero;i++){next=(IntPtr)desktop.GetMethod("GetWindow",Static)!.Invoke(null,[next,(uint)2])!;if(next==launcherHandle)return true;}return false;}
Require(GameAboveLauncher(),"The launcher is placed behind the game in native window order");if(!ownsFocus)Console.WriteLine("INFO Test process lacks foreground permission; verified native window ordering instead.");
if(ownsFocus)Require((bool)desktop.GetMethod("IsForegroundGameWindow",Static)!.Invoke(null,[handle])!,"The game window is actually in the foreground after handoff");
Require(Field(win,"launchMedia") is not null&&((UIElement)Field(win,"LaunchShield")).Visibility==Visibility.Visible&&Field(win,"launchVisualPhase").ToString()=="Ready","Physical media remains active during the running game");
win.Topmost=true;win.Activate();Call(win,"VerifyGameHandoff");Require(GameAboveLauncher(),"A raised launcher is placed behind the game again");if(ownsFocus)Require((bool)desktop.GetMethod("IsForegroundGameWindow",Static)!.Invoke(null,[handle])!,"A stolen initial focus is handed back to the game");fixture.Close();
Set(win,"busy",true);Call(win,"ReadyAfterGame");Require(!(bool)Field(win,"busy")&&Field(win,"launchMedia") is not null&&((UIElement)Field(win,"LaunchShield")).Visibility==Visibility.Visible,"Return keeps the media visible without an input lock");
// Exercise the game-return path without sending a command to the user's Steam client.
var closeRequests=0;
await (Task)Call(win,"RestoreLauncher",(Action)(()=>closeRequests++))!;
await Task.Delay(1450);
Call(win,"KeepReturnFocus");
Require(closeRequests==1,"Returning closes Big Picture once even after delayed focus checks");
var onInputDesktop=(bool)desktop.GetMethod("OnInputDesktop",Static)!.Invoke(null,null)!;
Console.WriteLine($"MEASURE input desktop {onInputDesktop}, foreground permission {ownsFocus}");
if(ownsFocus && onInputDesktop)
    Require((bool)desktop.GetMethod("ForegroundOwnedBy",Static)!.Invoke(null,[win])!,
        "Closing the game restores the native launcher foreground");
Require(!(bool)desktop.GetMethod("ReleaseSteamForeground",Static)!.Invoke(null,[win,new System.Windows.Interop.WindowInteropHelper(win).Handle])!,
    "The Steam fallback ignores a non-Steam window");
if(ownsFocus && onInputDesktop)
{
    var other = new Window { Title="Other selected window", Width=240, Height=120, ShowInTaskbar=false };
    try
    {
        other.Show();
        other.Activate();
        await Task.Delay(180);
        Call(win,"KeepReturnFocus");
        Require((bool)desktop.GetMethod("ForegroundOwnedBy",Static)!.Invoke(null,[other])!,
            "The return timer leaves a newly selected application window in front");
    }
    finally { other.Close(); }
    win.Activate();
}
var coverReturn=(Task)Call(win,"FinishDetailsReturn")!;for(var i=0;i<400&&((UIElement)Field(win,"LaunchPosterHost")).Opacity<.05;i++)await Task.Delay(10);
Require(((UIElement)Field(win,"LaunchPosterHost")).Opacity is >0 and <1&&Field(win,"launchMedia") is not null,"Only the cover fades back over the still-present media");await coverReturn;
Require(((Grid)Field(win,"LaunchMediaHost")).Children.Count==0&&((UIElement)Field(win,"LaunchShield")).Visibility==Visibility.Collapsed,"Media is released only after the cover returns");
Require(((System.Windows.Threading.DispatcherTimer)Field(win,"inputTimer")).IsEnabled&&!(bool)Field(win,"steamUiHandoff"),"Controller polling and launcher focus ownership are restored after a game");Shot(win,".build/launch-media-return.png");
((CheckBox)Field(win,"StandardAnglesCheck")).IsChecked=false;
var discGame=library.Collections.FirstOrDefault(c=>c.Name.Contains("gamecube",StringComparison.OrdinalIgnoreCase))?.Games.FirstOrDefault();if(discGame is not null){Set(win,"toolGame",discGame);Call(win,"OpenGameDetails");await Task.Delay(100);await ((Task)Call(win,"BeginLaunchPresentation",discGame,CancellationToken.None)!).WaitAsync(TimeSpan.FromSeconds(15));Require((long)Field(win,"launchHandoffReadyAt")-(long)Field(win,"launchMotionReadyAt")>=1000,"Disc handoff waits at least a second after reaching full speed");var disc=(UIElement)Field(win,"DetailsBackdropSurface");Require(disc.Effect is not null&&(double)disc.Effect.GetType().GetProperty("Disc")!.GetValue(disc.Effect)! ==1,"Disc launch uses its rotational vortex");var center=(Point)disc.Effect!.GetType().GetProperty("Center")!.GetValue(disc.Effect)!;Require(center.X>0&&center.X<1&&center.Y>0&&center.Y<1,"Disc vortex tracks the visible disc in the launch surface");var backdrop=(FrameworkElement)Field(win,"DetailsBackdropSurface");var liveMedia=Field(win,"launchMedia");var measureDisc=(Delegate)liveMedia.GetType().GetProperty("CoverBounds")!.GetValue(liveMedia)!;var actualDisc=(Rect)measureDisc.DynamicInvoke(backdrop,false)!;var size=(Point)disc.Effect.GetType().GetProperty("Size")!.GetValue(disc.Effect)!;Require(backdrop.ClipToBounds&&Math.Abs(center.X*backdrop.ActualWidth-(actualDisc.Left+actualDisc.Width/2))<2&&Math.Abs(center.Y*backdrop.ActualHeight-(actualDisc.Top+actualDisc.Height/2))<2&&Math.Abs(size.X*backdrop.ActualWidth-actualDisc.Width/2)<2,"Details vortex origin and radius match the visible disc on the clipped background");Require((double)disc.Effect.GetType().GetProperty("DiscOutlineRadius")!.GetValue(disc.Effect)! == 1,"Vortex starts at the disc edge when the outline is hidden");Require(ReferenceEquals(((Image)((Grid)Field(win,"LaunchPosterHost")).Children[0]).Source,((Image)Field(win,"DetailPoster")).Source),"Detail launch reuses the poster image without a rendered snapshot");Shot(win,".build/launch-disc-motion.png");Call(win,"ReadyAfterGame");Require(((UIElement)Field(win,"DetailsPanel")).Opacity==1,"Returning never fades the full details page");var coastReturn=(Task)Call(win,"FinishDetailsReturn")!;await Task.Delay(250);var angleA=DiscAngle(liveMedia);await Task.Delay(250);var angleB=DiscAngle(liveMedia);Require(!coastReturn.IsCompleted&&((UIElement)Field(win,"LaunchPosterHost")).Opacity<.05,"Disc remains visible while it coasts before the cover returns");await Task.Delay(800);var angleC=DiscAngle(liveMedia);await Task.Delay(250);var angleD=DiscAngle(liveMedia);double Forward(double a,double b)=>(b-a+720)%360;Require(Forward(angleA,angleB)>Forward(angleC,angleD)+10&&Forward(angleC,angleD)>0,"Disc slows progressively instead of stopping or changing speed abruptly");await coastReturn;var stoppedAngle=DiscAngle(liveMedia);await Task.Delay(150);Require(Math.Abs(DiscAngle(liveMedia)-stoppedAngle)<.01,"Returned disc comes to a complete stop");Require(((UIElement)Field(win,"DetailPoster")).Opacity>.99,"Disc return restores its poster after the cover fade");}
var skate=library.Games.FirstOrDefault(g=>g.Name.Replace(" ","").Contains("skate3",StringComparison.OrdinalIgnoreCase));
if(skate is not null){Call(win,"CloseDetails");Set(win,"toolGame",skate);Call(win,"OpenGameDetails");await Task.Delay(150);await ((Task)Call(win,"BeginLaunchPresentation",skate,CancellationToken.None)!).WaitAsync(TimeSpan.FromSeconds(15));
var surface=(FrameworkElement)Field(win,"DetailsBackdropSurface");var effect=surface.Effect!;var origin=(Point)effect.GetType().GetProperty("Center")!.GetValue(effect)!;var radius=(Point)effect.GetType().GetProperty("Size")!.GetValue(effect)!;var live=Field(win,"launchMedia");var bounds=(Rect)((Delegate)live.GetType().GetProperty("CoverBounds")!.GetValue(live)!).DynamicInvoke(surface,false)!;
Require(Math.Abs(origin.X*surface.ActualWidth-(bounds.Left+bounds.Width/2))<2&&Math.Abs(origin.Y*surface.ActualHeight-(bounds.Top+bounds.Height/2))<2&&Math.Abs(radius.X*surface.ActualWidth-bounds.Width/2)<2,"Skate 3 details vortex aligns with the disc center and edge");Call(win,"ReadyAfterGame");await (Task)Call(win,"FinishDetailsReturn")!;}
var cartridgeGame=library.Collections.FirstOrDefault(c=>c.Name.Equals("GBA",StringComparison.OrdinalIgnoreCase))?.Games.FirstOrDefault();
if(cartridgeGame is not null){Call(win,"CloseDetails");Set(win,"toolGame",cartridgeGame);Call(win,"OpenGameDetails");await Task.Delay(100);await ((Task)Call(win,"BeginLaunchPresentation",cartridgeGame,CancellationToken.None)!).WaitAsync(TimeSpan.FromSeconds(15));Require((long)Field(win,"launchHandoffReadyAt")-(long)Field(win,"launchMotionReadyAt")>=1000,"Cartridge handoff waits at least one second after insertion settles");Call(win,"ReadyAfterGame");await (Task)Call(win,"FinishDetailsReturn")!;}
Set(win,"lastConfirmAt",0L);Set(win,"confirmSources",0);Require(!(bool)Call(win,"IsConfirmEcho",false)!&&(bool)Call(win,"IsConfirmEcho",true)!&&!(bool)Call(win,"IsConfirmEcho",true)!,"Ignoring a Steam keyboard echo does not swallow the next fresh controller press");
((System.Windows.Threading.DispatcherTimer)Field(win,"gameActionTimer")).Stop();
var selectedForRunning=(Game)typeof(LauncherWindow).GetProperty("Selected",Hidden)!.GetValue(win)!;var testGame=new Window{Width=500,Height=350,Title="Running media fixture"};testGame.Show();await Task.Delay(150);var testHandle=new System.Windows.Interop.WindowInteropHelper(testGame).Handle;
var actionType=typeof(LauncherWindow).GetNestedType("PrimaryAction",BindingFlags.NonPublic)!;
Set(win,"primaryAction",Activator.CreateInstance(actionType,selectedForRunning.Key,"Resume",testHandle,null));Call(win,"UpdateRunningArtwork");Require(Field(win,"launchMedia") is not null&&((Image)Field(win,"DetailPoster")).Opacity==0,"A running game shows native media rather than its cover in details");
Set(win,"primaryAction",Activator.CreateInstance(actionType,selectedForRunning.Key,"Play",IntPtr.Zero,null));Call(win,"UpdateRunningArtwork");for(var i=0;i<250&&(bool)Field(win,"detailsReturning");i++)await Task.Delay(10);Require(Field(win,"launchMedia") is null&&((Image)Field(win,"DetailPoster")).Opacity==1,"A stopped game returns to its cover");testGame.Close();
var focusType=typeof(LauncherWindow).GetNestedType("DetailFocus",BindingFlags.NonPublic)!;
Call(win,"SetDetailFocus",Enum.Parse(focusType,"Play"));Call(win,"ExecuteInput",Enum.Parse(padType,"Next"),true,false);
Require(Field(win,"detailFocus").ToString()=="Controller","One Right press from Play selects Controller");
Call(win,"ExecuteInput",Enum.Parse(padType,"Next"),false,false);Require(Field(win,"detailFocus").ToString()=="Controller","Steam keyboard echo cannot move selection a second time");
Call(win,"SetDetailFocus",Enum.Parse(focusType,"Play"));Set(win,"busy",true);Set(win,"libraryRefreshing",true);Set(win,"libraryInputContext",Call(win,"InputContext"));Call(win,"Execute",Enum.Parse(padType,"Next"));Require(Field(win,"detailFocus").ToString()=="Play","Input waits while the library refresh is applying");Set(win,"busy",false);Set(win,"libraryRefreshing",false);Call(win,"DrainLibraryInput");Require(Field(win,"detailFocus").ToString()=="Controller","A press during a library refresh is delivered afterward");
var poster=((Image)Field(win,"DetailPoster")).Source;var thumbnails=Field(win,"MediaStrip");Call(win,"BeginDetailsReturn");await (Task)Call(win,"RefreshLibrary",true)!;
Require(ReferenceEquals(poster,((Image)Field(win,"DetailPoster")).Source)&&ReferenceEquals(thumbnails,Field(win,"MediaStrip"))&&Field(win,"detailFocus").ToString()=="Controller","Return refresh preserves the loaded page and its selection");
Require(((UIElement)Field(win,"DetailsPanel")).Opacity==1&&((FrameworkElement)Field(win,"DetailsPanel")).CacheMode is null,"The rest of the details page remains fully visible without a full-page cache or fade");await (Task)Call(win,"FinishDetailsReturn")!;
var pad=Field(win,"pad");Set(pad,"previous",(ushort)0x1000);pad.GetType().GetMethod("Reset")!.Invoke(pad,null);
Require((bool)pad.GetType().GetMethod("ArmInput",Hidden)!.Invoke(pad,[(ushort)2])!,"A fresh Down press after releasing confirm is accepted without an extra neutral sample");
Set(pad,"previous",(ushort)2);pad.GetType().GetMethod("Reset")!.Invoke(pad,null);Set(pad,"blockedButtons",(ushort)2);Require(!(bool)pad.GetType().GetMethod("ArmInput",Hidden)!.Invoke(pad,[(ushort)2])!,"A direction already held across reset is still blocked");
Call(win,"CloseDetails");Set(win,"toolGame",null);
foreach(var selection in new[]{(Theme:3,Focus:0),(Theme:3,Focus:3),(Theme:2,Focus:0)}){Call(win,"ApplyTheme",selection.Theme);if(selection.Theme==3){Set(win,"bladesPage",1);Set(win,"bladesFocus",selection.Focus);}Call(win,"Render",false);await Task.Delay(350);var selectedGame=(Game)typeof(LauncherWindow).GetProperty("Selected",Hidden)!.GetValue(win)!;Call(win,"ShowLaunchPoster",selectedGame);Require(Field(win,"launchArtwork") is FrameworkElement,"Launch finds actual artwork in theme "+selection.Theme+" focus "+selection.Focus);Call(win,"ClearLaunchPresentation");}
Call(win,"ApplyTheme",0);Call(win,"Render",false);var before=(SteamLibrary)Field(win,"library");var promote=before.Recent.ElementAt(3);Set(win,"recentIndex",3);Call(win,"Render",false);await (Task)Call(win,"BeginLaunchPresentation",promote,CancellationToken.None)!;
var runningMedia=Field(win,"launchMedia");Call(win,"PromoteHomeLaunch",promote);Require(ReferenceEquals(Field(Field(win,"Cases"),"featured"),runningMedia)&&Field(win,"launchMedia") is null&&((UIElement)Field(win,"LaunchShield")).Visibility==Visibility.Collapsed,"The single running media visual moves into recents and the old overlay disappears before returning");Require(((IReadOnlyList<Game>)Field(win,"recent"))[0].Key==promote.Key&&(int)Field(win,"recentIndex")==0,"Running home game moves directly to the selected first recent slot");
var merged=(SteamLibrary)Call(win,"ApplyRecentLaunches",before)!;Require(merged.Recent[0].Key==promote.Key&&merged.Recent.Count(g=>g.Key==promote.Key)==1,"Recent promotion survives a Steam rescan without duplicates");Require(File.Exists(Path.Combine(root,"recent-launches.json")),"Recent launch order is saved locally");var featured=Field(Field(win,"Cases"),"featured");var ready=(Func<Task>)featured.GetType().GetProperty("MotionReady")!.GetValue(featured)!;Require(ready().IsCompletedSuccessfully,"Transferred media keeps its already-running launch motion");var beforeHomeReturn=Field(Field(win,"Cases"),"featured");Call(win,"ReadyAfterGame");Require(ReferenceEquals(beforeHomeReturn,Field(Field(win,"Cases"),"featured")),"Home return preserves the same media instance for spin-down");await (Task)Call(win,"FinishDetailsReturn")!;Require(Field(Field(win,"Cases"),"featured") is not null,"Returned most-recent slot retains idle physical media");Require(!(bool)Field(win,"detailsReturning")&&Field(win,"launchMedia") is null&&Field(Field(win,"Cases"),"featured") is not null,"Home return shows one idle physical-media visual with no old overlay");
if (cartridgeGame is not null) await CheckFeaturedCartridge(win, cartridgeGame);
Console.WriteLine("PASS launch and collection integration");
}catch(Exception error){foreach(var other in app.Windows.Cast<Window>().Where(window=>window!=win).ToArray())other.Close();Console.Error.WriteLine(error);Environment.ExitCode=1;}finally{Call(win,"ClearLaunchPresentation");Set(win,"ExitResident",true);win.Close();}})]);app.Run(win);
}

static async Task CheckFeaturedCartridge(LauncherWindow win, Game cartridgeGame)
{
    var current = (SteamLibrary)Field(win, "library");
    Set(win, "library", current with { Recent = [cartridgeGame, .. current.Recent.Where(g => g.Key != cartridgeGame.Key)] });
    Call(win, "ResetRecent", cartridgeGame.Key);
    Call(win, "Render", false);
    win.UpdateLayout();
    var cases = Field(win, "Cases");
    var cartridge = Field(cases, "featured");
    var element = (FrameworkElement)cartridge.GetType().GetProperty("Element")!.GetValue(cartridge)!;
    var tile = element.Parent;
    Set(win, "busy", true);
    var launch = (Task)Call(win, "BeginLaunchPresentation", cartridgeGame, CancellationToken.None)!;
    for (var i = 0; i < 100 && Field(win, "launchVisualPhase").ToString() == "Poster"; i++) await Task.Delay(10);
    Require(ReferenceEquals(cartridge, Field(win, "launchMedia")) &&
        ReferenceEquals(tile, element.Parent) && ((Grid)Field(win, "LaunchPosterHost")).Children.Count == 0 &&
        ((Grid)Field(win, "LaunchMediaHost")).Children.Count == 0, "Launching a featured cartridge keeps the original in its tile without an overlay copy");
    await launch.WaitAsync(TimeSpan.FromSeconds(15));
    Call(win, "PromoteHomeLaunch", cartridgeGame);
    Require(ReferenceEquals(cartridge, Field(cases, "featured")), "The running-game handoff reuses the featured cartridge");
    Require(ReferenceEquals(tile, element.Parent), "The featured cartridge stays in the same tile during handoff");
    Call(win, "ReadyAfterGame");
}
}
