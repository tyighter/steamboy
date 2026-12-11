using System.IO;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using FakeSteam;
using FakeSteam.Steam;
using FakeSteam.Presentation;
class Check{
static readonly BindingFlags Static=BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
[STAThread]static void Main(string[] args){var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};var root=Path.GetFullPath(".build/cartridge-fixture");var carts=Path.Combine(root,"assets","Cartridges");Directory.CreateDirectory(carts);Directory.CreateDirectory(Path.Combine(root,"assets","SteamTheme"));File.WriteAllText(Path.Combine(root,"logo.png"),"project marker");Directory.CreateDirectory(Path.Combine(root,"assets","Collection Covers"));foreach(var console in new[]{"ps1","ps2"})File.Copy("assets/Cartridges/"+console+".png",Path.Combine(carts,console+".png"),true);File.Copy("assets/Cartridges/PS5.png",Path.Combine(carts,"PS5.png"),true);File.Copy("assets/Cartridges/3ds.png",Path.Combine(carts,"3ds.png"),true);File.Copy("assets/Cartridges/layout.json",Path.Combine(carts,"layout.json"),true);var layoutPath=Path.Combine(carts,"layout.json");var layout=JsonNode.Parse(File.ReadAllText(layoutPath))!;layout["gbc"]!["File"]="missing-fixture.png";File.WriteAllText(layoutPath,layout.ToJsonString());var gbc=Path.Combine(carts,"gbc.png");if(File.Exists(gbc))File.Delete(gbc);
var runtime=Path.Combine(root,"library-data","runtime");Directory.CreateDirectory(runtime);var settings=Settings.Load(Path.Combine(runtime,"launcher.json")) with{ThemePath=Path.Combine(root,"assets","SteamTheme")};var user=Path.Combine(root,"userdata","1");var grid=Path.Combine(user,"config","grid");Directory.CreateDirectory(grid);var image=new RenderTargetBitmap(600,300,96,96,PixelFormats.Pbgra32);var drawing=new DrawingVisual();using(var dc=drawing.RenderOpen())dc.DrawRectangle(Brushes.RoyalBlue,null,new Rect(0,0,600,300));image.Render(drawing);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));using(var file=File.Create(Path.Combine(grid,"123.png")))encoder.Save(file);
var poster=new RenderTargetBitmap(600,900,96,96,PixelFormats.Pbgra32);var posterDrawing=new DrawingVisual();using(var dc=posterDrawing.RenderOpen())dc.DrawRectangle(Brushes.RoyalBlue,null,new Rect(0,0,600,900));poster.Render(posterDrawing);var posterEncoder=new PngBitmapEncoder();posterEncoder.Frames.Add(BitmapFrame.Create(poster));using(var output=File.Create(Path.Combine(grid,"123p.png")))posterEncoder.Save(output);var game=new Game("native:123","3DS test",123,123,false);var library=new SteamLibrary(null,[],[game],user);var theme=new ThemeAssets(settings,library,new LauncherLog(Path.Combine(runtime,"check.log")));var type=typeof(ThemeAssets).Assembly.GetType("FakeSteam.Presentation.CartridgeVisual")!;var create=type.GetMethod("Create",Static)!;object? Make(string name)=>create.Invoke(null,new object[]{game,theme,new[]{new SteamCollection("test",name,new[]{game})}});
Require(theme.SteamArt(game,SteamArtworkSlot.Wide) is {} steamWide && File.ReadAllBytes(steamWide).SequenceEqual(File.ReadAllBytes(Path.Combine(grid,"123.png"))),"Cartridge label uses Steam horizontal artwork");Require(Make("3DS") is not null&&Make("Nintendo 3DS") is not null,"3DS names select new cartridge");Require(Make("GBC") is not null,"Missing future GBC asset uses default disc");layout["gbc"]!["File"]="gbc.png";layout["gbc"]!["Scale"]=1;File.WriteAllText(layoutPath,layout.ToJsonString());File.Copy("assets/Cartridges/gbc.png",gbc);Require(Make("GBC") is not null&&Make("Game Boy Color") is not null&&Make("Nintendo Game Boy Color") is not null,"GBC filename and aliases pick up newly added asset without rebuild");
var full=Make("GBC")!;var fullElement=(FrameworkElement)full.GetType().GetProperty("Element")!.GetValue(full)!;var originalWidth=ViewportWidth(fullElement);layout["gbc"]!["Scale"]=.7;File.WriteAllText(layoutPath,layout.ToJsonString());var reduced=Make("GBC")!;Require(Math.Abs(ViewportWidth((FrameworkElement)reduced.GetType().GetProperty("Element")!.GetValue(reduced)!)/originalWidth-.7)<.001,"GBC cartridge is 30 percent smaller");
Require(Make("PS5") is not null&&Make("PlayStation 5") is not null&&Make("Sony PlayStation 5") is not null,"PS5 collection names select physical media");
foreach(var name in new[]{"PS1","PlayStation","Sony PlayStation 1","PSX","PS2","PlayStation 2","Sony PlayStation 2"})Require(Make(name) is not null,name+" selects console physical media");
var mediaTemplate=type.GetMethod("MediaTemplate",Static)!;
var majora=new Game("shortcut:15915821065704570880","The Legend of Zelda: Majora's Mask",15915821065704570880UL,3705690863,true);
string Assigned(Game entry,string name)=>(string)mediaTemplate.Invoke(null,[entry,theme,new[]{new SteamCollection(name,name,[entry])}])!;
Require(Assigned(majora,"N64")=="n64 zelda","The current Majora’s Mask shortcut uses the gold N64 cartridge");
Require(Assigned(majora with{ArtworkId=123456789,Name="Majora’s Mask"},"N64")=="n64 zelda","Recreated Majora’s Mask shortcuts can match by title");
Require(Assigned(majora,"Switch 2")=="switch 2","A Switch 2 copy uses its own console cartridge");
Require(Assigned(game,"N64")=="n64","Other N64 games keep the gray cartridge");
foreach(var console in new[]{"ps1","ps2"}){
 var coll=new SteamCollection(console,console.ToUpperInvariant(),new[]{game});var nonsteam=new SteamCollection("nonsteam","Non Steam",new[]{game});
 Require((string)mediaTemplate.Invoke(null,[game,theme,new[]{coll,nonsteam}])! == console,console+" disc takes priority over Non Steam");
 var cover=Path.Combine(root,"assets","Collection Covers",console+".png");File.Copy(Path.Combine(grid,"123p.png"),cover,true);
 Require(theme.CollectionCover(coll)==cover,console+" collection uses its PNG from the usual folder");File.Delete(cover);
}
var ps5=Make("PS5")!;
var metricsType=type.Assembly.GetType("FakeSteam.Presentation.DiscTemplate")!;
object Metrics(BitmapSource source)=>metricsType.GetMethod("Measure",Static)!.Invoke(null,new object[]{source})!;
double Metric(object value,string name)=>(double)value.GetType().GetProperty(name)!.GetValue(value)!;
foreach(var file in new[]{"PS5.png","ps1.png","ps2.png","default.png","Non-steam.png"}){
 var source=ThemeAssets.Image(Path.GetFullPath("assets/Cartridges/"+file),0)!;var metrics=Metrics(source);Require(metrics is not null,file+" supplies a measurable circular silhouette");
 Console.WriteLine($"MEASURE {file} {source.PixelWidth}x{source.PixelHeight}: center {Metric(metrics!,"CenterX")*source.PixelWidth:F2}, {Metric(metrics!,"CenterY")*source.PixelHeight:F2}; diameter {Metric(metrics!,"Diameter")*source.PixelWidth:F2}");
 var padded=new RenderTargetBitmap(source.PixelWidth+140,source.PixelHeight+180,96,96,PixelFormats.Pbgra32);var padDraw=new DrawingVisual();using(var dc=padDraw.RenderOpen())dc.DrawImage(source,new Rect(35,100,source.PixelWidth,source.PixelHeight));padded.Render(padDraw);padded.Freeze();var shifted=Metrics(padded);
 Require(Math.Abs(Metric(shifted,"CenterX")*padded.PixelWidth-(Metric(metrics!,"CenterX")*source.PixelWidth+35))<.1&&Math.Abs(Metric(shifted,"CenterY")*padded.PixelHeight-(Metric(metrics!,"CenterY")*source.PixelHeight+100))<.1,"Transparent export padding does not shift "+file+" geometry");
 Require(Math.Abs(Metric(shifted,"Diameter")*padded.PixelWidth-Metric(metrics!,"Diameter")*source.PixelWidth)<.1,"Transparent export padding does not change "+file+" radius");
}
Require(layout["ps5"]!["AutoDiscGeometry"]!.GetValue<bool>()&&layout["default"]!["AutoDiscGeometry"]!.GetValue<bool>()&&layout["nonsteam"]!["AutoDiscGeometry"]!.GetValue<bool>(),"PS5, default and non-Steam discs use measured geometry");
Require(layout["xbox"]!["AutoDiscGeometry"] is null&&layout["xbox360"]!["AutoDiscGeometry"] is null,"Xbox disc layouts retain their explicit geometry");

var combined=create.Invoke(null,new object[]{game,theme,new[]{new SteamCollection("ps5","PS5",new[]{game}),new SteamCollection("nonsteam","Non Steam",new[]{game})}});Require(combined is not null,"PS5 collection remains valid alongside Non Steam");
foreach(var name in new[]{"PS5","N64"})
{
 var media=Make(name)!;
 var mediaElement=(FrameworkElement)media.GetType().GetProperty("Element")!.GetValue(media)!;
 var view=MediaViewport(mediaElement);
 var model=view.Children.OfType<ModelVisual3D>().Last();
 var setYaw=(Action<double?,bool>)media.GetType().GetProperty("SetMediaYaw",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(media)!;
 var original=model.Transform;
 setYaw(45,false);
 var axes=((Transform3DGroup)model.Transform).Children;
 var yaw=(AxisAngleRotation3D)((RotateTransform3D)axes.Last()).Rotation;
 Require(yaw.Angle==45&&yaw.Axis==new Vector3D(0,1,0) && view.Camera is PerspectiveCamera,
     name + " turns the textured face and shell together in perspective");
 if (name == "N64")
 {
     var cartridge = (Model3DGroup)((Model3DGroup)model.Content).Children[0];
     var front = (GeometryModel3D)cartridge.Children[^1];
     var geometry = (MeshGeometry3D)front.Geometry;
     Require(geometry.TextureCoordinates.Contains(new Point(0, 0)) &&
         geometry.TextureCoordinates.Contains(new Point(1, 1)),
         "The N64 front preserves the full PNG alpha instead of clipping it to the extrusion");
 }
 setYaw(0,false);
 Require(yaw.Angle==0,name+" faces forward again when deselected");
 setYaw(null,false);
 Require(ReferenceEquals(model.Transform,original)||model.Transform.Value.IsIdentity,name+" restores its launch pose");
}
var cache=type.GetField("PreparedArtwork",Static)!.GetValue(null)!;var get=cache.GetType().GetMethod("GetOrCreateValue")!;var keys=(System.Collections.IDictionary)get.Invoke(cache,new object[]{theme})!;
foreach(var console in new[]{"ps1","ps2"})Require(keys.Keys.Cast<string>().Any(k=>k.Contains("|"+console+"|")),console+" renders its own template instead of the default");
Require(!keys.Keys.Cast<string>().Any(k=>k.Contains("|nonsteam|")),"PS5 assignment takes priority over the Non Steam disc");Require(keys.Keys.Cast<string>().Any(k=>k.Contains("|ps5|")),"PS5 renders its own disc rather than the generic default");
Require(Make("Non Steam") is not null, "Non Steam collection renders a disc");
var nonSteamTexture = keys[keys.Keys.Cast<string>().Last(key => key.Contains("|nonsteam|"))]!;
var nonSteamMask = (BitmapSource)nonSteamTexture.GetType().GetProperty("Mask")!.GetValue(nonSteamTexture)!;
var nonSteamPixels = new byte[nonSteamMask.PixelWidth * nonSteamMask.PixelHeight * 4];
new FormatConvertedBitmap(nonSteamMask, PixelFormats.Bgra32, null, 0)
    .CopyPixels(nonSteamPixels, nonSteamMask.PixelWidth * 4, 0);
Require(Enumerable.Range(0, nonSteamPixels.Length / 4).Any(i =>
    nonSteamPixels[i * 4] > 200 && nonSteamPixels[i * 4 + 1] < 130 &&
    nonSteamPixels[i * 4 + 2] < 100), "The generic Non Steam disc prints the static horizontal cover");
var mediaSettingsPath = Path.Combine(runtime, "game-media-crops.json");
var oldMediaSettings = File.Exists(mediaSettingsPath) ? File.ReadAllText(mediaSettingsPath) : null;
try
{
    File.WriteAllText(mediaSettingsPath, """{"native:123":{"X":0.25,"Y":-0.5,"Zoom":1.5,"Image":"legacy.png"}}""");
    var legacy = new ThemeAssets(settings, library, new LauncherLog(Path.Combine(runtime, "check.log")));
    const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
    var cropFor = typeof(ThemeAssets).GetMethod("MediaCropFor", instance)!;
    var cropBefore = cropFor.Invoke(legacy, [game]);
    typeof(ThemeAssets).GetMethod("ClearStandaloneMediaImage", instance)!.Invoke(legacy, [game]);
    var persisted = JsonNode.Parse(File.ReadAllText(mediaSettingsPath))![game.Key]!;
    Require(persisted["Image"] is null && Equals(cropBefore, cropFor.Invoke(legacy, [game])),
        "A new horizontal selection removes a legacy media image and preserves its crop");
}
finally
{
    if (oldMediaSettings is null) File.Delete(mediaSettingsPath);
    else File.WriteAllText(mediaSettingsPath, oldMediaSettings);
}
if (args is ["--horizontal-only"]) { app.Shutdown(); return; }
var collection=new SteamCollection("ps5","PS5",new[]{game});var fallback=theme.CollectionCover(collection);Require(fallback is not null&&File.Exists(fallback)&&fallback.StartsWith(runtime),"Missing collection cover uses a locally cached Steam poster collage");
var custom=Path.Combine(root,"assets","Collection Covers","ps5.png");File.Copy(Path.Combine(grid,"123p.png"),custom,true);Require(theme.CollectionCover(collection)==custom,"New ps5.png collection cover takes priority without rebuilding");File.Delete(custom);Require(theme.CollectionCover(collection)==fallback,"Removing a custom cover restores the Steam fallback");
Require(theme.CollectionCover(new SteamCollection("empty","Empty",[])) is null,"Empty collections without Steam art retain their text fallback");
Require(Make("Unassigned collection") is not null,"Unassigned games receive default disc");
var hidden = BindingFlags.Instance | BindingFlags.NonPublic;
((JsonObject)layout["gba"]!).Remove("DepthToHeight");
File.WriteAllText(layoutPath, layout.ToJsonString());
foreach (var (platform, file, ratio) in new[]
{
 ("Game Boy", "gameboy.png", .115), ("GBC", "gbc.png", .115), ("GBA", "gba.png", .214),
 ("SNES", "snes.png", .227), ("N64", "n64.png", .24), ("DS", "ds.png", .108), ("3DS", "3ds.png", .108),
 ("PSP", "PSP.png", .065), ("Vita", "vita.png", .126),
 ("Switch", "switch.png", .1), ("Switch 2", "Switch 2.png", .1)
})
{
 var media = Make(platform)!;
 var viewport = MediaViewport((FrameworkElement)media.GetType().GetProperty("Element")!.GetValue(media)!);
 var model = (Model3DGroup)viewport.Children.OfType<ModelVisual3D>().Last().Content;
 var solid = (Model3DGroup)model.Children[0];
 var shell = ThemeAssets.Image(Path.GetFullPath(Path.Combine("assets", "Cartridges", file)), 0)!;
 object?[] outlineArgs = [shell, viewport.Width, viewport.Height, null];
 type.GetMethod("VectorOutline", Static)!.Invoke(null, outlineArgs);
 var shellHeight = ((Rect)outlineArgs[3]!).Height;
 Require(Math.Abs(solid.Bounds.SizeZ / shellHeight - ratio) < .0001, platform + " mesh uses its physical depth-to-height ratio");
}
var overlayEnabled = typeof(ThemeAssets).GetField("CoverOverlaysEnabled", hidden)!;
var coverArt = typeof(ThemeAssets).GetMethod("CoverArt", hidden)!;
foreach (var (name, key, file, disc, defaultOverlay) in new[]
{
 ("PlayStation 3", "ps3", "ps3.png", true, false), ("PS4", "ps4", "ps4.png", true, false),
 ("PlayStation Portable", "psp", "PSP.png", false, false), ("Vita", "psvita", "vita.png", false, false),
 ("Game Boy", "gb", "gameboy.png", false, false),
 ("Nintendo Entertainment System", "nes", "NES.png", false, false),
 ("Nintendo Wii", "wii", "wii.png", true, false), ("Nintendo Wii U", "wiiu", "wiiu.png", true, true)
})
{
 var media = Make(name)!;
 var mediaSettings = (JsonObject)type.GetMethod("TemplateSettings", Static)!.Invoke(null, [theme, key])!;
 Require(media is not null && Assigned(game, name) == key && mediaSettings["Disc"]!.GetValue<bool>() == disc,
     name + " renders with the correct disc or cartridge motion");
 var folder = Path.Combine(root, "assets", "Collection Covers");
 File.Copy(Path.Combine("assets", "Collection Covers", file), Path.Combine(folder, file), true);
 var console = new SteamCollection(key, "Renamed console", [game]);
 typeof(SteamCollection).GetProperty("ConsolePlatform", hidden)!.SetValue(console, key);
 var consoleTheme = new ThemeAssets(settings, library with { Collections = [console] }, new LauncherLog(Path.Combine(runtime, "check.log")));
 overlayEnabled.SetValue(consoleTheme, true);
 Require(Path.GetFileName(consoleTheme.CollectionCover(console)) == file, name + " uses its cover after renaming the collection");
 var composed = (string?)coverArt.Invoke(consoleTheme, [game]);
 var overlays = typeof(ThemeAssets).GetField("overlays", hidden)!.GetValue(consoleTheme)!;
 Require(composed is not null && composed != consoleTheme.SteamArt(game, SteamArtworkSlot.Poster) &&
     (bool)overlays.GetType().GetMethod("UsesDefaultFrame", hidden)!.Invoke(overlays, [key])! == defaultOverlay,
     name + " composites its cover overlay");
 if (key is "wii" or "wiiu")
 {
     var shell = (BitmapSource)type.GetMethod("TemplateImage", Static)!.Invoke(null, [theme, key])!;
     var discTemplate = typeof(ThemeAssets).Assembly.GetType("FakeSteam.Presentation.DiscTemplate")!;
     Require(discTemplate.GetMethod("Measure", Static)!.Invoke(null, [shell]) is not null,
         name + " measures the disc silhouette from its own bundled template");
 }
}
foreach (var (title, template) in new[]
{
 ("Red", "Pokemon Red"), ("Blue", "Pokemon Blue"), ("Yellow", "Pokemon Yellow"),
 ("Gold", "Pokemon Gold"), ("Silver", "Pokemon Silver"), ("Sapphire", "Pokemon Sapphire"),
 ("Leaf Green", "Pokemon LeafGreen")
})
{
 var pokemon = game with { Name = "Pokémon " + title + " Version (2000)", IsShortcut = true };
 Require(Assigned(pokemon, "Game Boy Advance") == template &&
     type.GetMethod("TemplateImage", Static)!.Invoke(null, [theme, template]) is BitmapSource,
     title + " resolves to its bundled cartridge even in a mixed-platform collection");
}
Require(Assigned(game with { Name = "Pokemon Alpha Sapphire", IsShortcut = true }, "Game Boy Advance") == "gba",
    "Alpha Sapphire does not use the original Sapphire cartridge");
Require(Assigned(game, "GBC") == "gbc" &&
    type.GetMethod("TemplateImage", Static)!.Invoke(null, [theme, "gbc black"]) is BitmapSource,
    "Game Boy Color keeps the regular default and offers the bundled black variant");
object SharedMesh(DependencyObject node){if(node is System.Windows.Controls.Viewport3D viewport){var model=viewport.Children.OfType<System.Windows.Media.Media3D.ModelVisual3D>().Last().Content;return model is System.Windows.Media.Media3D.Model3DGroup group&&!group.IsFrozen?group.Children[0]:model;}for(var i=0;i<VisualTreeHelper.GetChildrenCount(node);i++){var found=FindMesh(VisualTreeHelper.GetChild(node,i));if(found is not null)return found;}throw new Exception("No physical mesh");}
object? FindMesh(DependencyObject node){try{return SharedMesh(node);}catch(InvalidOperationException){return null;}catch(Exception e)when(e.Message=="No physical mesh"){return null;}}
var reusable=Make("Non Steam")!;var repeated=Make("Non Steam")!;Require(ReferenceEquals(SharedMesh((FrameworkElement)reusable.GetType().GetProperty("Element")!.GetValue(reusable)!),SharedMesh((FrameworkElement)repeated.GetType().GetProperty("Element")!.GetValue(repeated)!)),"Repeated cartridge/disc views reuse their prepared physical mesh");
void Preview(string name,string file){var cart=Make(name)!;var content=(FrameworkElement)cart.GetType().GetProperty("Element")!.GetValue(cart)!;var win=new Window{Width=640,Height=720,Background=Brushes.SlateGray,Content=new Viewbox{Child=content}};win.Show();win.UpdateLayout();var frame=new System.Windows.Threading.DispatcherFrame();var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(160)};timer.Tick+=(_,_)=>{timer.Stop();frame.Continue=false;};timer.Start();System.Windows.Threading.Dispatcher.PushFrame(frame);var shot=new RenderTargetBitmap((int)win.ActualWidth,(int)win.ActualHeight,96,96,PixelFormats.Pbgra32);shot.Render(win);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(shot));using(var output=File.Create(file))png.Save(output);win.Close();}
foreach(var title in new[]{"The Legend of an Extremely Long Non Steam Game Title With Many Words", "Super Mario\nWorld", new string('W',100)}){var ink=(BitmapSource)type.GetMethod("HandwrittenTitle",Static)!.Invoke(null,[title])!;var pixels=new byte[ink.PixelWidth*ink.PixelHeight*4];ink.CopyPixels(pixels,ink.PixelWidth*4,0);var visible=0;for(var y=0;y<ink.PixelHeight;y++)for(var x=0;x<ink.PixelWidth;x++)if(pixels[(y*ink.PixelWidth+x)*4+3]>32){visible++;RequireInk(x>20&&x<580&&y>7&&y<218);}Require(visible>10,"Long and multiline handwritten title fits its printable area");}
void RequireInk(bool okay){if(!okay)throw new Exception("Handwriting exceeds safe disc area");}
game=game with{Name="The Legend of an Extremely Long Non Steam Game Title"};
Preview("PS1",".build/ps1-disc.png");Preview("PS2",".build/ps2-disc.png");Preview("PS5",".build/ps5-disc.png");Preview("Unassigned collection",".build/default-disc.png");Preview("Non Steam",".build/nonsteam-disc.png");
var visual=Make("3DS")!;var element=(FrameworkElement)visual.GetType().GetProperty("Element")!.GetValue(visual)!;var pose=(Action<double,bool,bool>)visual.GetType().GetProperty("Pose")!.GetValue(visual)!;pose(0,true,false);var window=new Window{Width=540,Height=604,Background=new SolidColorBrush(Color.FromRgb(24,30,37)),Content=new Viewbox{Child=element}};window.Show();window.UpdateLayout();var shot=new RenderTargetBitmap(540,604,96,96,PixelFormats.Pbgra32);shot.Render(window);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(shot));using(var file=File.Create(".build/3ds-cartridge.png"))png.Save(file);window.Close();app.Shutdown();Console.WriteLine("PASS cartridge support");}
static double ViewportWidth(DependencyObject node){if(node is Viewport3D view)return view.Width;for(var i=0;i<VisualTreeHelper.GetChildrenCount(node);i++){var width=ViewportWidth(VisualTreeHelper.GetChild(node,i));if(width>0)return width;}return 0;}
static Viewport3D MediaViewport(DependencyObject node)=>Find(node)??throw new Exception("Media viewport not found");
static Viewport3D? Find(DependencyObject node)
{
 if(node is Viewport3D viewport)return viewport;
 for(var i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)
  if(Find(VisualTreeHelper.GetChild(node,i)) is { } child)return child;
 return null;
}
static void Require(bool pass,string message){if(!pass)throw new Exception(message);Console.WriteLine("PASS "+message);}
}
