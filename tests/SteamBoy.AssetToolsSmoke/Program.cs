using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FakeSteam;
using FakeSteam.Steam;
using FakeSteam.Presentation;
class Check
{
 const BindingFlags Flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
 static Type T(string name)=>typeof(Settings).Assembly.GetType("FakeSteam."+name)!;
 static object? Call(Type type,string method,object? target,params object?[] args)=>type.GetMethod(method,Flags)!.Invoke(target,args);
 static void Require(bool value,string text){if(!value)throw new Exception(text);Console.WriteLine("PASS "+text);}
 [STAThread]static void Main(){try{Run();}catch(Exception e){Console.Error.WriteLine(e);Environment.ExitCode=1;}}
 static void Run(){
 var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};var root=Path.GetFullPath(".build/asset-tools-"+Guid.NewGuid().ToString("N"));var runtime=Path.Combine(root,"library-data","runtime");Directory.CreateDirectory(runtime);File.WriteAllText(Path.Combine(root,"logo.png"),"fixture marker");var carts=Path.Combine(root,"assets","Cartridges");Directory.CreateDirectory(carts);File.Copy("assets/Cartridges/layout.json",Path.Combine(carts,"layout.json"));File.Copy("assets/Cartridges/PS5.png",Path.Combine(carts,"PS5.png"));
 var settings=Settings.Load(Path.Combine(runtime,"launcher.json")) with{ThemePath=Path.Combine(root,"assets","SteamTheme")};var game=new Game("fixture:1","Fixture Game",777001,777001,true);var custom=new SteamCollection("handheld-id","Family Handhelds",[game]);var ps5=new SteamCollection("ps5-id","PS5",[game]);
 var roleType=T("Steam.CollectionRoles");var roleRecord=T("Steam.CollectionRole");object roles=Activator.CreateInstance(roleType,Flags,null,[settings],null)!;
 bool ConsoleRole(SteamCollection collection)=>(bool)Call(roleType,"IsConsole",roles,collection)!;
 void SetRole(SteamCollection collection,string kind,string? platform=null)=>Call(roleType,"Set",roles,collection,Activator.CreateInstance(roleRecord,kind,platform));
 Require(!ConsoleRole(custom)&&ConsoleRole(ps5),"Automatic roles preserve existing console detection");SetRole(custom,"console","gba");Require(ConsoleRole(custom)&&Call(roleType,"Platform",roles,custom)!.ToString()=="gba","Custom collection names can explicitly select a console");Require(ConsoleRole(custom with{Name="Renamed collection"}),"Collection roles survive renaming by using Steam IDs");SetRole(ps5,"general");Require(!ConsoleRole(ps5),"Explicit general role overrides a console-like name");
 roles=Activator.CreateInstance(roleType,Flags,null,[settings],null)!;Require(ConsoleRole(custom)&&!ConsoleRole(ps5),"Roles persist across reloads");
 var user=Path.Combine(root,"user");var grid=Path.Combine(user,"config","grid");Directory.CreateDirectory(grid);var poster=Path.Combine(grid,game.ArtworkId+"p.png");var logo=Path.Combine(grid,game.ArtworkId+"_logo.png");Pattern(poster,Colors.RoyalBlue,96);Pattern(logo,Colors.Orange);
 var library=new SteamLibrary(null,[],[game],user) with{Collections=[custom]};var theme=new ThemeAssets(settings,library,new LauncherLog(Path.Combine(runtime,"test.log")));
 Require((string)Call(typeof(ThemeAssets),"CasePlatform",theme,game,library.Collections)! =="gba","Explicit console role drives box platform materials");Require((string)Call(T("Presentation.CartridgeVisual"),"MediaTemplate",null,game,theme,library.Collections)! =="gba","Explicit console role drives cartridge assignment");
 CheckOverlays(root, theme, settings, game, poster, library);
 CheckN64Badges(root, settings, game, library);
 CheckSteamGridDb(settings, game);
 CheckSteamArtworkSlots(root, theme, game);
 CheckLibraryArtwork(settings, game);
 CheckMatchedSpine(settings, theme, game);
 CheckGalleryImages(settings, theme.SteamArt(game, SteamArtworkSlot.Poster)!);
 CheckXmbSpacing(theme, game);
 CheckXmbSpine(theme, game);
 var folder=(string)Call(typeof(ThemeAssets),"EditableSpineFolder",theme,game)!;Require(folder.StartsWith(Path.Combine(root,"assets","Spines"))&&folder.Contains("GBA"),"Workbench resolves a safe human-readable spine folder");
 var source=Path.Combine(root,"draft.png");Pattern(source,Colors.Red);var target=Path.Combine(folder,"left.png");Call(typeof(LauncherWindow),"SaveWorkbenchImage",null,source,target);var cached=theme.BoxImage(source,0);Pattern(source,Colors.Green);Require(!ReferenceEquals(cached,theme.BoxImage(source,0)),"Edited PNGs invalidate the decoded artwork cache");Call(typeof(LauncherWindow),"SaveWorkbenchImage",null,source,target);Require(File.Exists(target+".previous"),"Saving a replacement preserves the previous spine image");
 var options=Path.Combine(folder,"spine.json");Call(typeof(LauncherWindow),"SaveWorkbenchJson",null,options,new JsonObject{["depth"]=.31,["rotation"]=180,["steamLogo"]=true});var art=theme.Get(game);Require(Math.Abs(art.Depth-.31)<.001&&art.SpineRotation==180&&art.SpineLogo&&art.Spine==theme.SteamArt(game,SteamArtworkSlot.Logo),"Saved spine controls use the live Steam logo and chosen thickness/rotation");
 Call(typeof(LauncherWindow),"SaveWorkbenchJson",null,options,new JsonObject {["zoomDelta"]=.25});
 Require(theme.Get(game).Alignment==new SpineAlignment(.25,.25,0,0),"Existing uniform spine scale is restored on both axes");
 var rightSource = Path.Combine(folder,"right.png");
 Call(typeof(LauncherWindow),"SaveWorkbenchImage",null,source,rightSource);
 Call(typeof(LauncherWindow),"SaveWorkbenchJson",null,options,new JsonObject {["rotation"]=180,["rightRotation"]=90});
 var sideArt=theme.Get(game);
 Require(sideArt.SpineRotation==180 && sideArt.RightSideRotation==90, "Right-side rotation is saved independently");
 CheckRightFaceRotation(theme.BoxImage(sideArt.RightSide,0)!);
 var alignment = new SpineAlignment(.25, .5, .1, -.05);
 Call(typeof(LauncherWindow),"SaveWorkbenchJson",null,options,new JsonObject
     {["depth"]=.31,["scaleXDelta"]=alignment.ScaleXDelta,["scaleYDelta"]=alignment.ScaleYDelta,["panX"]=alignment.X,["panY"]=alignment.Y});
 art=theme.Get(game);
 Require(art.Alignment==alignment,"Spine scale and pan survive saving and reloading");
 var caseVisual=Call(T("Presentation.GameCase"),"Create",null,game.Name,theme.BoxImage(poster,600),
     theme.BoxImage(target,0),art.Depth,false,0,false,false,"gba",null,false,null,null,true,art.Alignment,true,0,false)!;
 var preview=(System.Windows.Controls.Viewbox)caseVisual.GetType().GetProperty("Element")!.GetValue(caseVisual)!;
 var faces=(System.Windows.Controls.StackPanel)preview.Child;
 var spine=(System.Windows.Controls.Border)faces.Children[0];
 var cover=(System.Windows.Controls.Border)faces.Children[1];
 var drawing=(DrawingGroup)((DrawingBrush)spine.Background).Drawing;
 var print=(GeometryDrawing)drawing.Children[1];
 Require(faces.Children.Count==2 && spine.Width<cover.Width &&
     drawing.ClipGeometry.Bounds==new Rect(0,0,1,1) &&
     Math.Abs(print.Bounds.X + .025)<1e-9 && Math.Abs(print.Bounds.Y + .3)<1e-9 && print.Bounds.Width==1.25 && print.Bounds.Height==1.5 &&
     Math.Abs(spine.Width - art.Depth * 100)<1e-9,
     "Flat alignment draws a clipped, scaled and panned spine immediately left of the cover");
 var layout=Path.Combine(carts,"layout.json");var original=File.ReadAllText(layout);var previewType=T("Presentation.CartridgeVisual+MediaPreviewOptions");var draft=Activator.CreateInstance(previewType,"ps5",null,new[]{.01,-.01},1.02,new[]{.02,0d},1.1)!;var visual=Call(T("Presentation.CartridgeVisual"),"CreateWithSurface",null,game,theme,library.Collections,null,draft);Require(visual is not null&&File.ReadAllText(layout)==original,"Disc preview adjustments do not write template settings");
 SetRole(custom,"automatic");Require(!ConsoleRole(custom),"Returning to Automatic removes the custom role");app.Shutdown();Console.WriteLine("PASS asset tools backend checks");
 }
 static void CheckMatchedSpine(Settings settings, ThemeAssets assets, Game artworkGame)
 {
     var root = settings.BaseDirectory;
     var game = new Game("shortcut:8181", "Spine Match Fixture", 8181, 8181, true);
     var spineType = T("Presentation.LaunchBoxMedia+SpineImage");
     var regionOrder = new[] { "Japan", "Europe", "World", "North America", "Australia" };
     var candidates = Array.CreateInstance(spineType, regionOrder.Length);
     for (var i = 0; i < regionOrder.Length; i++)
     {
         var region = regionOrder[i];
         var file = Path.Combine(root, $"match-spine-{i}.png");
         if (region != "North America")
             Pattern(file, region == "World" ? Colors.Green : Colors.Red, height: 20);
         candidates.SetValue(Activator.CreateInstance(spineType, new Uri(file), region), i);
     }
     var catalogType = T("Presentation.LaunchBoxMedia");
     var sorted = (Array)Call(catalogType, "PreferredSpines", null, candidates)!;
     Require(sorted.Cast<object>().Select(candidate => (string)spineType.GetProperty("Region")!.GetValue(candidate)!)
         .SequenceEqual(["North America", "World", "Europe", "Japan", "Australia"]),
         "LaunchBox spines use the preferred region order with other regions last");

     var log = new LauncherLog(Path.Combine(root, "spine-test.log"));
     var window = new LauncherWindow(settings, log);
     CheckArtworkActivity(window, log);
     CheckSavedPosterRefresh(window, assets, artworkGame);
     var media = typeof(LauncherWindow).GetField("gameMedia", Flags)!.GetValue(window)!;
     var catalog = media.GetType().GetProperty("LaunchBox", Flags)!.GetValue(media)!;
     var entryType = T("Presentation.LaunchBoxMedia+Entry");
     object Entry(uint id) => Activator.CreateInstance(entryType, id, new GameMetadata("N64", null, null, null, null, null),
         Array.CreateInstance(T("Presentation.MediaItem"), 0), game.Name, null, candidates)!;
     var entry = Entry(11);
     ((Task)Call(catalogType, "SavePreviewedMatch", catalog, game, entry, CancellationToken.None)!).GetAwaiter().GetResult();
     ((Task)Call(typeof(LauncherWindow), "FetchMatchedSpine", window, game, entry, CancellationToken.None)!).GetAwaiter().GetResult();

     var reopened = new LauncherWindow(settings, log);
     string? Resolve(Game selected) => (string?)Call(typeof(LauncherWindow), "FindMatchedSpine", reopened, selected);
     var path = Resolve(game);
     Require(path is not null && ThemeAssets.Image(path, 0) is { PixelWidth: 20, PixelHeight: 64 } &&
         Pixel(path, 10, 10) == Colors.Green, "A missing North American spine falls back to World and remains available after reopening");
     var resolver = typeof(ThemeAssets).GetProperty("MatchedSpine", Flags)!;
     resolver.SetValue(assets, (Func<Game, string?>)Resolve);
     Require(assets.Get(game).Spine == path && assets.Get(game).SpineRotation == 0, "3D cases use the downloaded spine");
     var folder = (string)Call(typeof(ThemeAssets), "EditableSpineFolder", assets, game)!;
     Directory.CreateDirectory(folder);
     var manual = Path.Combine(folder, "left.png");
     Pattern(manual, Colors.Blue, 96);
     Require(assets.Get(game).Spine == manual, "A custom spine takes priority over the matched download");
     resolver.SetValue(assets, null);
     foreach (var launcher in new[] { window, reopened })
     {
         typeof(LauncherWindow).GetField("ExitResident", Flags)!.SetValue(launcher, true);
         launcher.Close();
     }
 }
 static void CheckSavedPosterRefresh(LauncherWindow window, ThemeAssets assets, Game game)
 {
     var type = typeof(LauncherWindow);
     type.GetField("theme", Flags)!.SetValue(window, assets);
     type.GetField("detailsOpen", Flags)!.SetValue(window, true);
     type.GetField("detailGame", Flags)!.SetValue(window, game);
     var logo = (System.Windows.Controls.Image)type.GetField("DetailLogo", Flags)!.GetValue(window)!;
     var poster = (System.Windows.Controls.Image)type.GetField("DetailPoster", Flags)!.GetValue(window)!;
     var existingLogo = assets.BoxImage(assets.SteamArt(game, SteamArtworkSlot.Logo), 64);
     logo.Source = existingLogo;
     void Refresh()
     {
         var frame = new DispatcherFrame();
         var refresh = window.Dispatcher.InvokeAsync(() =>
             (Task)Call(type, "RefreshSavedArtwork", window, game, SteamArtworkSlot.Poster)!).Task.Unwrap();
         _ = refresh.ContinueWith(_ => window.Dispatcher.BeginInvoke(() => frame.Continue = false), TaskScheduler.Default);
         Dispatcher.PushFrame(frame);
         refresh.GetAwaiter().GetResult();
     }
     Refresh();
     Require(poster.Source is BitmapSource { IsFrozen: true } && existingLogo is not null &&
         ReferenceEquals(logo.Source, existingLogo), "Saving a poster updates only the poster in the open details view");
     var previous = poster.Source;
     var original = assets.SteamArt(game, SteamArtworkSlot.Poster)!;
     var corrupt = Path.Combine(Path.GetDirectoryName(original)!, "unreadable-preview.png");
     File.WriteAllText(corrupt, "unreadable image data");
     Call(typeof(ThemeAssets), "RememberSteamArtwork", assets, game, SteamArtworkSlot.Poster, corrupt);
     try
     {
         Refresh();
         var status = (System.Windows.Controls.TextBlock)type.GetField("DetailStatus", Flags)!.GetValue(window)!;
         Require(ReferenceEquals(previous, poster.Source) && status.Text.StartsWith("Image saved in Steam."),
             "A failed live preview keeps the old image and reports the save succeeded");
     }
     finally { Call(typeof(ThemeAssets), "RememberSteamArtwork", assets, game, SteamArtworkSlot.Poster, original); }
     type.GetField("detailsOpen", Flags)!.SetValue(window, false);
     type.GetField("detailGame", Flags)!.SetValue(window, null);
 }
 static void CheckArtworkActivity(LauncherWindow window, LauncherLog log)
 {
     var panel = (System.Windows.Controls.Border)typeof(LauncherWindow).GetField("ArtworkActivityPanel", Flags)!.GetValue(window)!;
     var text = (System.Windows.Controls.TextBlock)typeof(LauncherWindow).GetField("ArtworkActivityText", Flags)!.GetValue(window)!;
     using (var outer = (IDisposable)Call(typeof(LauncherWindow), "BeginArtworkActivity", window, "Saving fixture artwork")!)
     {
         using (var inner = (IDisposable)Call(typeof(LauncherWindow), "BeginArtworkActivity", window, "Preparing fixture preview")!)
         {
             Require(panel.Visibility == Visibility.Visible && text.Text == "Preparing fixture preview",
                 "The progress indicator shows the active artwork operation");
         }
         Require(text.Text == "Saving fixture artwork", "Progress returns to the artwork operation still in flight");

         var heartbeat = System.Diagnostics.Stopwatch.GetTimestamp() - System.Diagnostics.Stopwatch.Frequency * 3;
         typeof(LauncherWindow).GetField("lastArtworkHeartbeat", Flags)!.SetValue(window, heartbeat);
         bool Reported()
         {
             using var file = File.Open(log.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
             using var reader = new StreamReader(file);
             return reader.ReadToEnd().Contains("during Saving fixture artwork");
         }
         Require(SpinWait.SpinUntil(Reported, TimeSpan.FromSeconds(3)),
             "A stalled UI heartbeat is logged with its artwork phase from a background thread");
     }
     Require(panel.Visibility == Visibility.Collapsed, "Artwork progress clears when the work finishes");
     Require((string?)typeof(LauncherWindow).GetField("watchedArtworkPhase", Flags)!.GetValue(window) ==
         "follow-up after Saving fixture artwork", "Hang diagnostics stay armed after the artwork progress indicator clears");
 }
 static void CheckRightFaceRotation(BitmapSource art)
 {
     Model3DGroup Faces(BitmapSource? rightArt, int rotation)
     {
         var visual = Call(T("Presentation.GameCase"), "Create", null, "Right face", art, art, .22, false,
             0, false, false, "n64", null, false, rightArt, null, true, default(SpineAlignment), false, rotation, false)!;
         var frame = (System.Windows.Controls.Grid)visual.GetType().GetProperty("Element")!.GetValue(visual)!;
         var view = (System.Windows.Controls.Viewport3D)frame.Children[0];
         return (Model3DGroup)((Model3DGroup)((ModelVisual3D)view.Children[1]).Content).Children[0];
     }

     foreach (var rightArt in new BitmapSource?[] { art, null })
     {
         var original = Faces(rightArt, 0);
         foreach (var rotation in new[] { 90, 180, 270 })
         {
             var rotated = Faces(rightArt, rotation);
             for (var face = 0; face < original.Children.Count; face++)
             {
                 var before = ((MeshGeometry3D)((GeometryModel3D)original.Children[face]).Geometry).TextureCoordinates;
                 var after = ((MeshGeometry3D)((GeometryModel3D)rotated.Children[face]).Geometry).TextureCoordinates;
                 var sample = new RotateTransform(-rotation, .5, .5);
                 if (face == 1)
                     Require(before.Count > 0 && before.Count == after.Count &&
                         before.Zip(after).All(pair => (sample.Transform(pair.First) - pair.Second).Length < 1e-8),
                         $"The {(rightArt is null ? "generated" : "custom")} right texture rotates by {rotation} degrees");
                 else if (!before.SequenceEqual(after)) throw new InvalidOperationException("Right-side rotation changed another face.");
             }
         }
     }
 }
 static void CheckOverlays(string root, ThemeAssets theme, Settings settings, Game game, string poster, SteamLibrary library)
 {
     var assets = Path.GetFullPath("assets/overlays");
     var cache = Path.Combine(root, "overlay-test");
     var rendererType = T("Presentation.CoverOverlays");
     var renderer = Activator.CreateInstance(rendererType, assets, cache, new LauncherLog(Path.Combine(root, "overlay.log")));
     string Badge(string year, string rating) => (string)Call(rendererType, "FindBadge", renderer, year, rating)!;
     Require(Badge("1988", "E - Everyone").Contains("1994-1998"), "Pre-1994 releases use the 1994 ESRB folder");
     Require(Badge("1997", "T - Teen").Contains("1997-2013"), "The newer ESRB folder wins the overlap");
     Require(Badge("2013", "M - Mature").Contains("1997-2013") && Badge("2014", "M - Mature").Contains("2014-pres"),
         "ESRB eras come from the folder rather than years in filenames");

     var metadata = new GameMetadata("GBA", "2004", null, null, null, null) { Esrb = "E - Everyone" };
     string Render(string template, GameMetadata data) => (string)Call(rendererType, "Apply", renderer, poster, template, data)!;
     var gba = Task.Run(() => Render("gba", metadata)).GetAwaiter().GetResult();
     var unrated = Render("gba", metadata with { Esrb = null });
     Require(gba != poster && gba == Render("gba", metadata), "Rendered overlays can be generated on a worker and reused");
     Require(Pixel(gba, 300, 450) == Colors.RoyalBlue, "The pink region contains the Steam poster");
     var shadow = Pixel(gba, 300, 135);
     Require(shadow.B > shadow.R && shadow.B < Colors.RoyalBlue.B, "The template shadow darkens the poster without leaving a pink edge");
     Require(Pixel(gba, 68, 790) != Colors.RoyalBlue && Pixel(unrated, 68, 790) == Colors.RoyalBlue,
         "The orange region contains the ESRB logo or the underlying poster");
     Require(Render("unsupported", metadata) == Render("default", metadata), "Unsupported platforms use the default overlay");
     var tall = Path.Combine(root, "tall-poster.png");
     var bands = new byte[64 * 160 * 4];
     for (var y = 0; y < 160; y++)
         for (var x = 0; x < 64; x++)
         {
             var offset = (y * 64 + x) * 4;
             bands[offset] = y is >= 24 and < 110 ? (byte)255 : (byte)0;
             bands[offset + 1] = y >= 110 ? (byte)255 : (byte)0;
             bands[offset + 2] = y < 24 ? (byte)255 : (byte)0;
             bands[offset + 3] = 255;
         }
     var tallImage = BitmapSource.Create(64, 160, 96, 96, PixelFormats.Bgra32, null, bands, 64 * 4);
     var encoder = new PngBitmapEncoder();
     encoder.Frames.Add(BitmapFrame.Create(tallImage));
     using (var stream = File.Create(tall)) encoder.Save(stream);
     foreach (var template in new[] { "gba", "n64" })
     {
         var cropped = (string)Call(rendererType, "Apply", renderer, tall, template, metadata)!;
         var top = Pixel(cropped, 300, 190);
         var bottom = Pixel(cropped, 300, 705);
         Require(top.R > 180 && top.B < 25 && bottom.B > 180 && bottom.G < 25,
             $"{template.ToUpperInvariant()} keeps the top of tall artwork and crops the bottom");
     }
     foreach (var (platform, year, rating, left) in new[]
     {
         ("ps1", "1999", "M - Mature", 127),
         ("ps2", "2005", "T - Teen", 39)
     })
     {
         var info = metadata with { ReleaseDate = year, Esrb = rating };
         var rated = Render(platform, info);
         var plain = Render(platform, info with { Esrb = null });
         var ratedPixels = Pixels(rated);
         var plainPixels = Pixels(plain);
         var changed = Enumerable.Range(0, ratedPixels.Length / 4)
             .Where(pixel => !ratedPixels.AsSpan(pixel * 4, 4).SequenceEqual(plainPixels.AsSpan(pixel * 4, 4)))
             .ToArray();
         Require(changed.Length > 10000 && changed.All(pixel =>
                 pixel % 600 >= left && pixel % 600 < left + 97 && pixel / 600 is >= 696 and <= 842),
             $"{platform.ToUpperInvariant()} renders a full ESRB badge inside the lower orange slot");
         Require(Pixel(rated, left - 1, 750) == Colors.RoyalBlue,
             $"{platform.ToUpperInvariant()} blends the edge of the orange slot into the cover");
     }
     Require(Pixel(Render("ps1", metadata), 63, 90) == Pixel(Path.Combine(assets, "Game Covers", "ps1.png"), 63, 90),
         "Orange in the PlayStation logo is preserved");
     var gbcTemplate = Path.Combine(assets, "Game Covers", "gbc.png");
     var gbc = Render("gbc", metadata with { ReleaseDate = "2000" });
     Require(Pixel(gbc, 60, 790) != Colors.RoyalBlue && Pixel(gbc, 20, 750) == Colors.RoyalBlue &&
         Pixel(gbc, 118, 750) == Colors.RoyalBlue && Pixel(gbc, 490, 63) == Pixel(gbcTemplate, 490, 63),
         "GBC badge fills its lower slot with clean edges and preserves orange branding");

     settings.Games[game.Key] = new GameSettings { ReleaseDate = "2004", Esrb = "E - Everyone" };
     var raw = theme.SteamArt(game, SteamArtworkSlot.Poster);
     var toggle = typeof(ThemeAssets).GetField("CoverOverlaysEnabled", Flags)!;
     Require(theme.Get(game).Cover == raw && raw is not null, "Overlays start disabled");
     toggle.SetValue(theme, true);
     Require(theme.Get(game).Cover is { } composed && composed != raw && Pixel(composed, 68, 790) != Colors.RoyalBlue
         && theme.SteamArt(game, SteamArtworkSlot.Poster) == raw, "The GBA collection selects its overlay while Steam artwork stays intact");
     Require(theme.Get(game with { Name = "Pokémon" }).Cover == theme.Get(game).Cover,
         "A Pokémon title outside the collection still gets an overlay");
     var pokemonLibrary = library with { Collections = library.Collections.Append(new SteamCollection("pokemon", "Pokémon", [game])).ToArray() };
     var pokemonTheme = new ThemeAssets(settings, pokemonLibrary, new LauncherLog(Path.Combine(root, "pokemon.log")));
     toggle.SetValue(pokemonTheme, true);
     Require(pokemonTheme.Get(game).Cover == raw, "Pokémon collection membership preserves the original cover");
     var launchExclusive = game with { Name = "Fixture Launch Exclusive" };
     var dayOnePort = game with { Key = "fixture:2", Name = "Fixture Day One Port" };
     var unmatched = game with { Key = "fixture:3", Name = "Fixture Unmatched" };
     var n64Exclusive = game with { Key = "fixture:4", Name = "Fixture N64 Exclusive" };
     var n64Port = game with { Key = "fixture:5", Name = "Army Men: Sarge's Heroes" };
     Game[] gameCubeGames = [launchExclusive, dayOnePort, unmatched];
     var gameCubeLibrary = library with { Collections = [new SteamCollection("gamecube", "GameCube", gameCubeGames),
         new SteamCollection("n64", "Nintendo 64", [n64Exclusive, n64Port])] };
     var log = new LauncherLog(Path.Combine(root, "gamecube.log"));
     var gameCubeTheme = new ThemeAssets(settings, gameCubeLibrary, log);
     using (var zip = ZipFile.Open(Path.Combine(settings.BaseDirectory, "launchbox-catalog.zip"), ZipArchiveMode.Create))
     using (var xml = new StreamWriter(zip.CreateEntry("Metadata.xml").Open()))
         xml.Write("""
             <LaunchBox>
               <Game><DatabaseID>1</DatabaseID><Name>Fixture Launch Exclusive</Name><Platform>Nintendo GameCube</Platform><ReleaseDate>2005-01-11</ReleaseDate></Game>
               <Game><DatabaseID>2</DatabaseID><Name>Fixture Launch Exclusive</Name><Platform>Sony Playstation 2</Platform><ReleaseDate>2005-10-25</ReleaseDate></Game>
               <Game><DatabaseID>3</DatabaseID><Name>Fixture Day One Port</Name><Platform>Nintendo GameCube</Platform><ReleaseDate>2003-09-16</ReleaseDate></Game>
               <Game><DatabaseID>4</DatabaseID><Name>Fixture Day One Port</Name><Platform>Microsoft Xbox</Platform><ReleaseDate>2003-09-16</ReleaseDate></Game>
               <Game><DatabaseID>5</DatabaseID><Name>Fixture N64 Exclusive</Name><Platform>Nintendo 64</Platform><ReleaseDate>1997-08-25</ReleaseDate></Game>
               <Game><DatabaseID>7</DatabaseID><Name>Army Men: Sarge's Heroes</Name><Platform>Nintendo 64</Platform><ReleaseDate>1999-09-29</ReleaseDate></Game>
               <Game><DatabaseID>8</DatabaseID><Name>Army Men: Sarge's Heroes</Name><Platform>Sony Playstation</Platform><ReleaseDate>2000-01-31</ReleaseDate></Game>
             </LaunchBox>
             """);
     var catalogType = T("Presentation.LaunchBoxMedia");
     object LoadCatalog()
     {
         var catalog = Activator.CreateInstance(catalogType, settings, log, CancellationToken.None)!;
         ((Task)Call(catalogType, "Prepare", catalog, new Game[] { launchExclusive, dayOnePort, unmatched, n64Exclusive, n64Port },
             gameCubeTheme)!).GetAwaiter().GetResult();
         return catalog;
     }
     LoadCatalog();
     var reloadedCatalog = LoadCatalog();
     typeof(ThemeAssets).GetProperty("CoverMetadata", Flags)!.SetValue(gameCubeTheme, (Func<Game, GameMetadata?>)(candidate =>
     {
         var entry = Call(catalogType, "Get", reloadedCatalog, candidate);
         var info = (GameMetadata?)entry?.GetType().GetProperty("Metadata")!.GetValue(entry);
         return (GameMetadata?)Call(typeof(ThemeAssets), "DisplayMetadata", gameCubeTheme, candidate, info);
     }));
     toggle.SetValue(gameCubeTheme, true);
     var exclusive = gameCubeTheme.Get(launchExclusive).Cover!;
     var multiplatform = gameCubeTheme.Get(dayOnePort).Cover!;
     var corner = Path.Combine(assets, "Gamcube Exclusive.png");
     Require(exclusive != multiplatform
         && Pixel(exclusive, 0, 0) == Pixel(corner, 0, 0)
         && Pixel(multiplatform, 0, 0) == Pixel(Path.Combine(assets, "Game Covers", "gamecube.png"), 0, 0)
         && Pixel(gameCubeTheme.Get(unmatched).Cover!, 0, 0) == Pixel(multiplatform, 0, 0)
         && Pixel(exclusive, 300, 450) == Pixel(multiplatform, 300, 450),
         "Cached catalog release dates apply the Only For corner to a GameCube game with a later port");
     var n64Corner = Path.Combine(assets, "N64 exclusive.png");
     var n64ExclusiveCover = gameCubeTheme.Get(n64Exclusive).Cover!;
     var n64PortCover = gameCubeTheme.Get(n64Port).Cover!;
     Require(Pixel(n64ExclusiveCover, 595, 5) == Pixel(n64Corner, 595, 5) &&
         Pixel(n64PortCover, 595, 5) != Pixel(n64Corner, 595, 5) &&
         Pixel(n64ExclusiveCover, 300, 825) == Pixel(n64PortCover, 300, 825),
         "The N64 Only For corner excludes Army Men with its later PlayStation port and preserves the badge bar");
     var matched = Call(catalogType, "Get", reloadedCatalog, n64Exclusive)!;
     var n64Metadata = (GameMetadata)matched.GetType().GetProperty("Metadata")!.GetValue(matched)!;
     var bakedWithCorner = (string)Call(rendererType, "ApplyN64", renderer, n64PortCover, n64Metadata, Array.Empty<string>(), true)!;
     Require(Pixel(bakedWithCorner, 595, 5) == Pixel(n64Corner, 595, 5) &&
         Pixel(bakedWithCorner, 300, 825) == Pixel(n64PortCover, 300, 825),
         "Already framed N64 covers gain the exclusive corner without replacing embedded badges");
     toggle.SetValue(theme, false);
     settings.Games.Remove(game.Key);
     Require(theme.Get(game).Cover == raw, "Disabling overlays restores the original poster");
 }

 static void CheckN64Badges(string root, Settings settings, Game game, SteamLibrary library)
 {
     var n64 = new SteamCollection("n64", "Nintendo 64", [game]);
     var n64Library = library with { Collections = [n64] };
     var log = new LauncherLog(Path.Combine(root, "n64.log"));
     var assets = new ThemeAssets(settings, n64Library, log);
     typeof(ThemeAssets).GetField("CoverOverlaysEnabled", Flags)!.SetValue(assets, true);
     typeof(ThemeAssets).GetProperty("CoverMetadata", Flags)!.SetValue(assets,
         (Func<Game, GameMetadata?>)(_ => new("Nintendo 64", "1999", null, null, null,
             "Supports the Rumble Pak. The Expansion Pak is optional.") { Esrb = "E - Everyone", MaxPlayers = 4 }));
     Require((bool)Call(typeof(ThemeAssets), "HasN64Cover", assets, game)!, "N64 collection exposes badge editing");
     string Preview(params string[] order) =>
         (string)Call(typeof(ThemeAssets), "PreviewN64Cover", assets, game, order, false)!;
     var plain = Preview();
     var first = Preview("1 player", "rumble pack");
     var reversed = Preview("rumble pack", "1 player");
     Require(Pixel(plain, 10, 10) == Colors.RoyalBlue && Pixel(plain, 300, 700) == Colors.RoyalBlue &&
         Pixel(plain, 575, 30) == Colors.RoyalBlue && Pixel(plain, 580, 890) != Colors.RoyalBlue,
         "The regular N64 overlay keeps the top corner clear and composites the red strip");
     Require(Pixel(plain, 38, 830) != Pixel(plain, 15, 830) && Pixel(plain, 175, 824) != Pixel(plain, 15, 824),
         "The N64 cover places an ESRB badge and preserves the Nintendo seal");
     var noRating = game with { Key = "fixture:no-rating" };
     typeof(ThemeAssets).GetProperty("CoverMetadata", Flags)!.SetValue(assets,
         (Func<Game, GameMetadata?>)(g => new("Nintendo 64", "1999", null, null, null,
             "Supports the Rumble Pak. The Expansion Pak is optional.") { Esrb = g.Key == game.Key ? "E" : null, MaxPlayers = 4 }));
     var withoutRating = (string)Call(typeof(ThemeAssets), "PreviewN64Cover", assets, noRating, Array.Empty<string>(), false)!;
     Require(Pixel(withoutRating, 68, 830) == Pixel(withoutRating, 15, 830) &&
         Pixel(withoutRating, 32, 830) == Pixel(withoutRating, 15, 830),
         "The N64 rating placeholder and antialiasing disappear for unrated games");
     Require(Pixels(assets.Get(game).Cover!).SequenceEqual(Pixels(Preview("multiplayer", "rumble pack"))),
         "N64 badge inference uses LaunchBox player count and explicit accessory support");
     var badgeMetadata = typeof(ThemeAssets).GetProperty("CoverMetadata", Flags)!;
     var originalBadgeMetadata = badgeMetadata.GetValue(assets);
     badgeMetadata.SetValue(assets, (Func<Game, GameMetadata?>)(_ => new("Nintendo 64", "1999", null, null, null,
         "Supports the Transfer Pak. Uses a Rumble Pak. Supports the Controller Pak. Requires the Expansion Pak.")
         { Esrb = "E", MaxPlayers = 4 }));
     Require(Pixels(assets.Get(game).Cover!).SequenceEqual(Pixels(
         Preview("multiplayer", "save pack", "rumble pack", "transfer pack", "expansion pack"))),
         "Transfer Pak is inferred from explicit support and renders in the default badge order");
     badgeMetadata.SetValue(assets, originalBadgeMetadata);
     Require(first != reversed && !Pixels(first).SequenceEqual(Pixels(reversed)),
         "Changing N64 badge order produces different rendered artwork");
     void Save(string[]? order) => Call(typeof(ThemeAssets), "SaveN64BadgeOverride", assets, game, order);
     Save(["rumble pack", "1 player"]);
     Require(assets.Get(game).Cover == reversed, "Custom N64 badge order applies to the normal cover");
     var reopened = new ThemeAssets(settings, n64Library, log);
     Require(((string[])Call(typeof(ThemeAssets), "N64BadgeOverride", reopened, game)!).SequenceEqual(["rumble pack", "1 player"]),
         "Custom N64 badges persist by game key");
     Save([]);
     Require(assets.Get(game).Cover == plain, "An empty custom list suppresses automatic N64 badges");
     Save(null);
     Require(Pixels(assets.Get(game).Cover!).SequenceEqual(Pixels(Preview("multiplayer", "rumble pack"))),
         "Resetting N64 badges restores automatic selection");

     var rendererType = T("Presentation.CoverOverlays");
     var renderer = Activator.CreateInstance(rendererType, Path.GetFullPath("assets/overlays"), Path.Combine(root, "baked"), log);
     var metadata = new GameMetadata("Nintendo 64", "1999", null, null, null, null) { Esrb = "E" };
     string Baked(bool automatic) => (string)Call(rendererType, "ApplyN64", renderer, first, metadata, Array.Empty<string>(), automatic)!;
     Require(Baked(true) == first, "Automatic mode preserves precomposed N64 posters");
     var rebuilt = Baked(false);
     Require(rebuilt != first && Pixel(rebuilt, 575, 30) == Pixel(first, 575, 30) &&
         Pixel(rebuilt, 300, 825) == Pixel(plain, 300, 825) &&
         Pixels(rebuilt).SequenceEqual(Pixels(plain)),
         "Custom badges replace the baked-in bar while preserving the N64 poster and corner");
     CheckN64BadgeEditorCancellation(settings, game, assets, log);
 }

 static void CheckN64BadgeEditorCancellation(Settings settings, Game game, ThemeAssets assets, LauncherLog log)
 {
     var owner = new LauncherWindow(settings, log);
     var type = typeof(LauncherWindow);
     owner.Resources.MergedDictionaries.Add(new ResourceDictionary
     {
         Source = new Uri("/SteamBoy;component/Presentation/ToggleSwitches.xaml", UriKind.Relative)
     });
     type.GetField("theme", Flags)!.SetValue(owner, assets);
     type.GetField("initialized", Flags)!.SetValue(owner, true);
     owner.Show();
     type.GetField("detailGame", Flags)!.SetValue(owner, game);
     type.GetField("detailsOpen", Flags)!.SetValue(owner, true);
     var details = (FrameworkElement)type.GetField("DetailsPanel", Flags)!.GetValue(owner)!;
     details.Visibility = Visibility.Visible;
     var previousEffect = new System.Windows.Media.Effects.BlurEffect { Radius = 2 };
     details.Effect = previousEffect;
     var choices = Path.Combine(settings.BaseDirectory, "n64-cover-badges.json");
     var before = File.ReadAllText(choices);
     try
     {
         CheckDetailsAnchors(owner, assets, game);
         CancelEditor(waitForPreview: false);
         CancelEditor(waitForPreview: true);
         Require(File.ReadAllText(choices) == before, "Backing out of the badge editor discards the draft");
         type.GetField("automaticCoverOverlays", Flags)!.SetValue(owner, true);
         CancelEditor(waitForPreview: true, save: true);
         var poster = (System.Windows.Controls.Image)type.GetField("DetailPoster", Flags)!.GetValue(owner)!;
         Require(owner.IsVisible && poster.Source is not null && File.ReadAllText(choices) != before,
             "Saving badges updates the details poster and keeps the launcher open");
         Require(((string[])Call(typeof(ThemeAssets), "N64BadgeOverride", assets, game)!)
             .SequenceEqual(["rumble pack", "multiplayer"]), "Saving preserves the order chosen with the shoulder button");
         var diagnostics = File.ReadAllText(log.Path);
         Require(diagnostics.Contains("choices written") && diagnostics.Contains("editor closed (saved)") &&
             diagnostics.Contains("cover updated") && diagnostics.Contains("UI responsive after cover refresh"),
             "Badge save reaches dispatcher idle after updating the visible poster");
     }
     finally
     {
         type.GetField("ExitResident", Flags)!.SetValue(owner, true);
         owner.Close();
     }

     void CancelEditor(bool waitForPreview, bool save = false)
     {
         Exception? error = null;
         var deadline = DateTime.UtcNow.AddSeconds(3);
         var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
         timer.Tick += (_, _) =>
         {
             var sheet = owner.OwnedWindows.OfType<Window>().SingleOrDefault();
             if (sheet is null || !sheet.IsLoaded) return;
             var sheetType = sheet.GetType();
             var host = (System.Windows.Controls.Border)sheetType.GetField("PreviewHost", Flags)!.GetValue(sheet)!;
             var preview = (System.Windows.Controls.Image)host.Child;
             if (waitForPreview && preview.Source is null && DateTime.UtcNow < deadline) return;
             timer.Stop();
             try
             {
                 if (waitForPreview)
                     Require(preview.Source is BitmapSource { PixelWidth: 600, PixelHeight: 149 } &&
                         preview.ActualWidth > 2 * Math.Min(250, sheet.Height * .32) * 600 / 900,
                         "Badge preview crops to the red bar and displays at more than double the previous width");
                 Require(details.Effect is System.Windows.Media.Effects.BlurEffect { Radius: 18 },
                     "Details page blurs while the badge editor is open");
                 var action = T("Windows.PadAction");
                 var rows = (System.Windows.Controls.ListBox)sheetType.GetField("Rows", Flags)!.GetValue(sheet)!;
                 System.Windows.Controls.CheckBox ToggleAt(int index) => (System.Windows.Controls.CheckBox)rows.Items[index];
                 Require(rows.Items.OfType<System.Windows.Controls.CheckBox>().Select(toggle => (string)toggle.Content)
                     .SequenceEqual(["1 Player", "Multiplayer", "Save Pak", "Rumble Pak", "Transfer Pak", "Expansion Pak Required"]) &&
                     ToggleAt(0).IsChecked == false && ToggleAt(1).IsChecked == true && ToggleAt(3).IsChecked == true,
                     "The N64 badge menu keeps all six on/off toggles in the default order");
                 rows.SelectedIndex = 1;
                 if (save)
                 {
                     Call(sheetType, "Navigate", sheet, Enum.Parse(action, "Details"));
                     Require((string)ToggleAt(1).Content == "Rumble Pak" && rows.SelectedIndex == 3,
                         "Right shoulder moves the selected enabled badge later");
                 }
                 var selected = rows.SelectedIndex;
                 Call(sheetType, "Navigate", sheet, Enum.Parse(action, "Play"));
                 Require(rows.SelectedIndex == selected && ToggleAt(selected).IsChecked == false,
                     "Toggling off keeps the badge in place");
                 if (save)
                 {
                     Call(sheetType, "Navigate", sheet, Enum.Parse(action, "Play"));
                     rows.SelectedIndex = rows.Items.Count - 1;
                 }
                 Call(sheetType, "Navigate", sheet, Enum.Parse(action, save ? "Play" : "Exit"));
             }
             catch (Exception ex)
             {
                 error = ex;
                 if (sheet.IsVisible) sheet.Close();
             }
         };
         timer.Start();
         try
         {
             var operation = (Task)Call(type, "OpenN64BadgeEditor", owner, game)!;
             if (!operation.IsCompleted)
             {
                 var frame = new DispatcherFrame();
                 _ = operation.ContinueWith(_ => owner.Dispatcher.BeginInvoke(() => frame.Continue = false),
                     TaskScheduler.Default);
                 Dispatcher.PushFrame(frame);
             }
             operation.GetAwaiter().GetResult();
         }
         finally { timer.Stop(); }
         if (error is not null) throw error;
         Require(owner.IsVisible && owner.OwnedWindows.Count == 0,
             "Closing with a pending badge preview returns to the launcher");
         Require(ReferenceEquals(details.Effect, previousEffect), "Closing restores the original details effect");
     }
 }

 static void CheckDetailsAnchors(LauncherWindow owner, ThemeAssets assets, Game game)
 {
     var type = typeof(LauncherWindow);
     FrameworkElement Element(string name) => (FrameworkElement)type.GetField(name, Flags)!.GetValue(owner)!;
     var hero = Element("DetailsHero");
     var logo = (System.Windows.Controls.Image)Element("DetailLogo");
     var buttons = Element("DetailActionCluster");
     logo.Source = assets.BoxImage(assets.SteamArt(game, SteamArtworkSlot.Poster), 120);
     Call(type, "ApplyDetailsMetadata", owner, game, null);
     foreach (var (theme, blades, xmb) in new[] { ("Standard", false, false), ("XMB", false, true), ("Blades", true, false), ("Standard", false, false) })
     {
         type.GetField("bladesEnabled", Flags)!.SetValue(owner, blades);
         type.GetField("xmbEnabled", Flags)!.SetValue(owner, xmb);
         Call(type, "ApplyDetailsAppearance", owner);
         owner.UpdateLayout();
         var metadata = Element(blades ? "DetailBladeMetadataGlass" : "TitleBlock");
         Point Origin(FrameworkElement element) => element.TranslatePoint(new Point(), hero);
         var top = Origin(metadata);
         Require(logo.ActualHeight > 0 && metadata.ActualHeight > 0 && buttons.ActualHeight > 0 &&
             Math.Abs(Origin(logo).Y + logo.ActualHeight + 8 - top.Y) < 2 &&
             Math.Abs(top.Y + metadata.ActualHeight + 8 - Origin(buttons).Y) < 2,
             $"{theme} details place the logo above metadata and metadata above the buttons");
     }
 }

 static void CheckXmbSpacing(ThemeAssets assets, Game game)
 {
     var menu = new XmbMenu();
     var type = typeof(XmbMenu);
     var games = Enumerable.Range(0, 5).Select(i => game with { Key = $"xmb:{i}", Name = $"Game {i}" }).ToArray();
     var collections = games.Select(item => new SteamCollection(item.Key, item.Name, [item])).ToArray();
     var stage = (FrameworkElement)type.GetField("stage", Flags)!.GetValue(menu)!;
     var size = new Size(1920, 1080);
     foreach (var folders in new[] { false, true })
     {
         var views = (Dictionary<int, FrameworkElement>)type.GetField(folders ? "folderViews" : "gameViews", Flags)!.GetValue(menu)!;
         var rowType = folders ? "collection folders" : "game posters";
         var compact = LayOut(0);
         var spaced = LayOut(2);
         Require(Math.Abs(compact.Gap) < 1 && spaced.Gap > compact.Gap && Math.Abs(compact.SelectionTop - spaced.SelectionTop) < 1,
             $"XMB spacing increases the gap between {rowType} while keeping the selection fixed");

         (double Gap, double SelectionTop) LayOut(double spacing)
         {
             type.GetProperty("VerticalSpacing", Flags)!.SetValue(menu, spacing);
             menu.Update(assets, [], games, folders ? 1 : 0, 2, folders ? collections : null, null, false);
             menu.Measure(size);
             menu.Arrange(new Rect(size));
             menu.UpdateLayout();
             Rect Bounds(int index) => views[index].TransformToAncestor(stage)
                 .TransformBounds(new Rect(views[index].RenderSize));
             var previous = Bounds(1);
             Require(previous.Top >= 0 && previous.Bottom <= 205 && views[1].Opacity > 0 && views[1].IsHitTestVisible,
                 $"Scrolled XMB {rowType} remain visible and selectable above the categories");
             var selection = Bounds(2);
             return (Bounds(3).Top - selection.Bottom, selection.Top);
         }
     }
 }

 static void CheckXmbSpine(ThemeAssets assets, Game game)
 {
     game = game with { Name = "Spine Fixture" };
     var folder = (string)Call(typeof(ThemeAssets), "EditableSpineFolder", assets, game)!;
     Directory.CreateDirectory(folder);
     var path = Path.Combine(folder, "left.png");
     Pattern(path, Colors.LimeGreen);
     var spine = (BitmapSource)Call(typeof(ThemeAssets), "SpineImage", assets, path)!;

     var menu = new XmbMenu();
     var type = typeof(XmbMenu);
     type.GetProperty("ShowBoxes", Flags)!.SetValue(menu, true);
     const string matchedTitle = "Matched Spine Fixture";
     menu.Update(assets, [], [game], 0, 0, null, null, false, displayTitle: _ => matchedTitle);

     var label = (System.Windows.Controls.TextBlock)type.GetField("title", Flags)!.GetValue(menu)!;
     Require(label.Text == matchedTitle, "XMB shows the matched display title");
     var views = (Dictionary<int, FrameworkElement>)type.GetField("gameViews", Flags)!.GetValue(menu)!;
     var box = (System.Windows.Controls.Grid)((System.Windows.Controls.Border)views[0]).Child;
     var viewport = (System.Windows.Controls.Viewport3D)box.Children[0];
     var main = (Model3DGroup)((ModelVisual3D)viewport.Children[1]).Content;
     var faces = (Model3DGroup)main.Children[0];
     Require(faces.Children.OfType<GeometryModel3D>()
         .SelectMany(face => face.Material is MaterialGroup group ? group.Children.OfType<DiffuseMaterial>() :
             face.Material is DiffuseMaterial diffuse ? [diffuse] : [])
         .Any(material => material.Brush is DrawingBrush { Drawing: DrawingGroup drawing } &&
             drawing.Children.OfType<ImageDrawing>().Any(image => ReferenceEquals(image.ImageSource, spine))),
         "The XMB box renders the spine from the library name's artwork folder");
 }

 static void CheckGalleryImages(Settings settings, string validImage)
 {
     var log = new LauncherLog(Path.Combine(settings.BaseDirectory, "gallery-test.log"));
     var mediaType = T("Presentation.GameMedia");
     var mediaItem = T("Presentation.MediaItem");
     var media = Activator.CreateInstance(mediaType, Flags, null, [settings, log, CancellationToken.None], null)!;
     var good = new Uri(validImage);
     var bad = new Uri(Path.Combine(settings.BaseDirectory, "broken-screenshot.jpg"));
     File.WriteAllText(bad.LocalPath, "Invalid image");
     BitmapSource? Load(Uri source, Uri thumbnail, bool small)
     {
         var item = Activator.CreateInstance(mediaItem, Flags, null,
             ["Screenshot", source, thumbnail, false, null, false], null)!;
         return ((Task<BitmapSource?>)Call(mediaType, "GalleryImage", media, item, small, CancellationToken.None)!)
             .GetAwaiter().GetResult();
     }
     Require(Load(good, bad, true) is { IsFrozen: true }, "A broken thumbnail falls back to the full screenshot");
     Require(Load(bad, good, false) is { IsFrozen: true }, "An unreadable full screenshot falls back to its thumbnail");
     var remote = new Uri("https://example.invalid/test-screenshot.png");
     var cache = Path.Combine(settings.BaseDirectory, "image-cache", "screenshots");
     Directory.CreateDirectory(cache);
     var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(remote.AbsoluteUri)));
     File.Copy(validImage, Path.Combine(cache, hash + ".jpg"), true);
     Require(Load(remote, remote, false) is { IsFrozen: true }, "A previously downloaded screenshot can load offline");
 }

 static void CheckSteamArtworkSlots(string root, ThemeAssets theme, Game game)
 {
     var types = new[] { SteamArtworkSlot.Poster, SteamArtworkSlot.Hero, SteamArtworkSlot.Logo,
         SteamArtworkSlot.Wide, SteamArtworkSlot.Icon };
     Require(types.Select(slot => (int)Call(typeof(LauncherWindow), "SteamArtworkType", null, slot)!)
         .SequenceEqual(Enumerable.Range(0, 5)), "All five artwork choices map to the Steam slots");
     var wide = Path.Combine(root, "matched-horizontal.png");
     Pattern(wide, Colors.ForestGreen, 32);
     var newGame = game with { Key = "fixture:missing-wide", ArtworkId = 87911, LaunchId = 88200 };
     Require(theme.SteamArt(newGame, SteamArtworkSlot.Wide) is null, "A missing horizontal image is cached as absent");
     Call(typeof(ThemeAssets), "RememberSteamArtwork", theme, newGame, SteamArtworkSlot.Wide, wide);
     Require(theme.SteamArt(newGame, SteamArtworkSlot.Wide) == wide,
         "A newly saved horizontal image replaces a cached miss without a library rescan");
     var image = ThemeAssets.Image(wide, 0)!;
     var crop = (BitmapSource)Call(typeof(LauncherWindow), "CropHorizontal", null, image)!;
     Require(crop.PixelWidth == 64 && crop.PixelHeight == 29,
         "A fallback image is center-cropped to horizontal proportions");
     Require((bool)Call(T("Presentation.SteamGridDb"), "IsCoverAspect", null, SteamArtworkSlot.Logo, 180, 240)! &&
         (bool)Call(T("Presentation.SteamGridDb"), "IsCoverAspect", null, SteamArtworkSlot.Icon, 64, 64)!,
         "Portrait logos and square icons are accepted");
 }

 static void CheckLibraryArtwork(Settings settings, Game game)
 {
     var type = T("Presentation.SteamPosters");
     var root = (string)Call(type, "LocalRoot", null, settings)!;
     var user = Path.Combine(settings.BaseDirectory, "userdata", "42");
     var grid = Path.Combine(user, "config", "grid");
     var custom = Path.Combine(root, "custom", "42");
     var pickedStem = (string)Call(type, "PickedStem", null, root, "42", game, SteamArtworkSlot.Poster)!;
     Directory.CreateDirectory(grid);Directory.CreateDirectory(custom);Directory.CreateDirectory(Path.GetDirectoryName(pickedStem)!);
     var filename = $"{game.ArtworkId}p.png";
     var live = Path.Combine(grid, filename);var backup = Path.Combine(custom, filename);var picked = pickedStem + ".png";
     Pattern(live, Colors.DarkRed, 96);Pattern(backup, Colors.Blue, 96);Pattern(picked, Colors.Green, 96);
     var snapshot = new SteamLibrary(null, [], [game], user);
     var posters = Activator.CreateInstance(type, Flags, null, [settings, snapshot, new LauncherLog(Path.Combine(settings.BaseDirectory, "test.log"))], null)!;
     Require((string?)Call(type,"FindInSteam",posters,game,SteamArtworkSlot.Poster)==live &&
         (string?)Call(type,"FindSavedCustom",posters,game,SteamArtworkSlot.Poster)==backup &&
         (string?)Call(type,"FindPicked",posters,game,SteamArtworkSlot.Poster)==picked &&
         (string?)Call(type,"FindForExport",posters,game,SteamArtworkSlot.Poster)==picked,
         "Library sync distinguishes the Steam image, SteamBoy backup and approved selection");
     var equal = Path.Combine(grid,"same.png");File.Copy(live,equal);
     Require((bool)Call(typeof(LauncherWindow),"SameArtwork",null,live,equal)! &&
         !(bool)Call(typeof(LauncherWindow),"SameArtwork",null,picked,live)!,"Library sync skips identical bytes and detects different artwork");
     var acquired = Path.Combine(root,"acquired");Directory.CreateDirectory(acquired);
     var name = new string('A',64)+".png";File.Copy(picked,Path.Combine(acquired,name));
     var reference = (string)Call(type,"MatchReference",null,root,"42",game,7u,SteamArtworkSlot.Poster)!;
     Directory.CreateDirectory(Path.GetDirectoryName(reference)!);File.WriteAllText(reference,System.Text.Json.JsonSerializer.Serialize(name));
     Require((string?)Call(type,"FindCachedMatch",null,root,"42",game,7u,SteamArtworkSlot.Poster)==Path.Combine(acquired,name) &&
         Call(type,"FindCachedMatch",null,root,"43",game,7u,SteamArtworkSlot.Poster) is null,
         "Downloaded artwork remains addressable by game, match and Steam account after restart");

     var legacyGame = game with { Key = "steam:87912", ArtworkId = 87912, LaunchId = 87912, IsShortcut = false };
     var legacyLive = Path.Combine(grid, "87912p.png");
     Pattern(legacyLive, Colors.DarkRed, 96);
     var legacySnapshot = snapshot with { Games = [legacyGame] };
     object OpenPosters() => Activator.CreateInstance(type, Flags, null,
         [settings, legacySnapshot, new LauncherLog(Path.Combine(settings.BaseDirectory, "test.log"))], null)!;
     var legacy = OpenPosters();
     Require(Call(type, "FindForExport", legacy, legacyGame, SteamArtworkSlot.Poster) is null,
         "Export leaves a Steam-only slot alone before SteamBoy has saved it");
     var original = (string)Call(type, "Find", legacy, legacyGame, SteamArtworkSlot.Poster)!;
     var originalBytes = File.ReadAllBytes(original);
     Pattern(legacyLive, Colors.Gold, 96);
     legacy = OpenPosters();
     Require((string?)Call(type, "Find", legacy, legacyGame, SteamArtworkSlot.Poster) == original &&
         (string?)Call(type, "FindForExport", legacy, legacyGame, SteamArtworkSlot.Poster) == original &&
         File.ReadAllBytes(original).SequenceEqual(originalBytes),
         "After restart, Steam changes cannot replace SteamBoy's saved artwork or change the export source");

     var command = (string)Call(T("Steam.SteamManagementCommands"),"ReplaceArtwork",null,42u,game.ArtworkId,"new","png",0,"old","jpg")!;
     var script = """
     const assert=require('node:assert/strict');
     global.window={g_PopupManager:{m_unCurrentAccountID:42}};
     let image='old', fail=false, clears=0;
     global.SteamClient={Apps:{ClearCustomArtworkForApp:async()=>{image=null;clears++;},
         SetCustomArtworkForApp:async(_,data)=>{if(fail&&data==='new')throw Error('fixture failure');image=data;}}};
     const run=()=>/*command*/;
     (async()=>{
         assert.equal((await run()).ok,true);assert.equal(image,'new');
         image='old';fail=true;assert.deepEqual(await run(),{ok:false,restored:true});assert.equal(image,'old');
         window.g_PopupManager.m_unCurrentAccountID=9;
         assert.equal((await run()).ok,false);assert.equal(clears,2);
     })().catch(error=>{console.error(error);process.exitCode=1;});
     """.Replace("/*command*/", command, StringComparison.Ordinal);
     var file = Path.Combine(settings.BaseDirectory,"library-artwork-command.js");File.WriteAllText(file,script);
     var start=new System.Diagnostics.ProcessStartInfo("node") { UseShellExecute=false, CreateNoWindow=true, RedirectStandardError=true };
     start.ArgumentList.Add(file);
     using var process=System.Diagnostics.Process.Start(start)!;var error=process.StandardError.ReadToEnd();process.WaitForExit();
     Require(process.ExitCode==0,"Replacing a Steam image handles success, rollback and wrong accounts. "+error);
 }

 static void CheckSteamGridDb(Settings settings, Game game)
 {
     var api = T("Presentation.SteamGridDb");
     string Route(bool steam, SteamArtworkSlot slot) => (string)Call(api, "ArtworkPath", null, 123u, steam, slot, 1)!;
     Require(Route(true, SteamArtworkSlot.Hero).StartsWith("heroes/steam/123?") &&
         Route(false, SteamArtworkSlot.Hero).StartsWith("heroes/game/123?") &&
         !Route(true, SteamArtworkSlot.Hero).Contains("dimensions=") &&
         Route(true, SteamArtworkSlot.Wide).StartsWith("grids/steam/123?dimensions=") &&
         Route(false, SteamArtworkSlot.Logo).StartsWith("logos/game/123?") &&
         Route(false, SteamArtworkSlot.Logo).Contains("mimes=image/png&") &&
         Route(true, SteamArtworkSlot.Hero).Contains("mimes=image/png,image/jpeg&") &&
         Route(true, SteamArtworkSlot.Icon).StartsWith("icons/steam/123?") &&
         Route(true, SteamArtworkSlot.Icon).Contains("image/vnd.microsoft.icon"),
         "SteamGridDB routes heroes, covers, logos and icons to their respective endpoints");

     var owner = new Window { Width = 1440, Height = 820, ShowActivated = false };
     owner.Show();
     owner.UpdateLayout();
     var type = T("Presentation.SteamGridDbPicker");
     var picker = Activator.CreateInstance(type, Flags, null,
         [owner, settings, game, SteamArtworkSlot.Hero, 0, new LauncherLog(Path.Combine(settings.BaseDirectory, "test.log")), null, null], null)!;
     var sheet = (Window)type.GetField("sheet", Flags)!.GetValue(picker)!;
     Require(sheet.Width == 1392 && (int)type.GetField("columns", Flags)!.GetValue(picker)! == 4,
         "Hero browsing uses the wider owner and fits four columns");
     var status = (System.Windows.Controls.TextBlock)sheet.GetType().GetField("Status", Flags)!.GetValue(sheet)!;
     var dispatcher = Dispatcher.CurrentDispatcher;
     var frame = new DispatcherFrame();
     var check = dispatcher.InvokeAsync(async () =>
     {
         Func<CancellationToken, Task> stall = _ => new TaskCompletionSource().Task;
         var work = (Task)Call(type, "Work", picker, "Searching SteamGridDB.", stall, null)!;
         Require(!work.IsCompleted && (bool)Call(type, "Navigate", picker, Enum.Parse(T("Windows.PadAction"), "Exit"))!,
             "Back can cancel a stalled SteamGridDB search");
         await work.WaitAsync(TimeSpan.FromSeconds(2));
         Require(status.Text.Contains("cancelled"), "A stalled search releases the picker after cancellation");
         await (Task)Call(type, "Work", picker, "Searching SteamGridDB.",
             (Func<CancellationToken, Task>)(_ => Task.FromCanceled(new CancellationToken(true))), null)!;
         Require(status.Text.Contains("timed out"), "SteamGridDB reports a timeout after retry");
         await (Task)Call(type, "Work", picker, "Loading logos.",
             (Func<CancellationToken, Task>)(_ => Task.FromException(
                 new HttpRequestException("Fixture rejection", null, HttpStatusCode.BadRequest))), null)!;
         Require(status.Text.Contains("HTTP 400"), "SteamGridDB distinguishes a rejected request from a connection failure");
         await (Task)Call(type, "Work", picker, "Searching SteamGridDB.",
             (Func<CancellationToken, Task>)(_ => Task.FromException(
                 new HttpRequestException(HttpRequestError.NameResolutionError, "Fixture DNS failure"))), null)!;
         Require(status.Text.Contains("hostname could not be resolved"), "SteamGridDB identifies DNS failures");
         await CheckPickerRequests(api, type, picker, sheet, settings);
     }).Task.Unwrap();
     _ = check.ContinueWith(_ => dispatcher.BeginInvoke(() => frame.Continue = false), TaskScheduler.Default);
     Dispatcher.PushFrame(frame);
     sheet.Close();
     owner.Close();
     check.GetAwaiter().GetResult();
 }

 sealed class ArtworkTransport : HttpMessageHandler
 {
     public Func<Uri, Task<HttpResponseMessage>> Fetch = _ => throw new InvalidOperationException();
     protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
         Fetch(request.RequestUri!);
 }

 static async Task CheckPickerRequests(Type api, Type type, object picker, Window sheet, Settings settings)
 {
     // The handler can deliberately finish after cancellation, just like a slow transport.
     using var transport = new ArtworkTransport();
     using var testClient = new HttpClient(transport, disposeHandler: false);
     type.GetField("client", Flags)!.SetValue(picker, Activator.CreateInstance(api, Flags, null, ["fixture-key", testClient], null));
     var sheetType = sheet.GetType();
     var rows = (System.Windows.Controls.ListBox)sheetType.GetField("Rows", Flags)!.GetValue(sheet)!;
     var query = (System.Windows.Controls.TextBox)sheetType.GetField("Query", Flags)!.GetValue(sheet)!;
     var status = (System.Windows.Controls.TextBlock)sheetType.GetField("Status", Flags)!.GetValue(sheet)!;
     void Press(string action) => Call(sheetType, "Navigate", sheet, Enum.Parse(T("Windows.PadAction"), action));
     Task Invoke(string action, params object?[] args) => (Task)Call(type, action, picker, args)!;
     int Page() => (int)type.GetField("page", Flags)!.GetValue(picker)!;
     bool Ready() => !(bool)sheetType.GetField("Working", Flags)!.GetValue(sheet)!;
     async Task Until(Func<bool> condition)
     {
         for (var attempt = 0; attempt < 150 && !condition(); attempt++) await Task.Delay(20);
         if (!condition()) throw new TimeoutException(status.Text);
     }
     static HttpResponseMessage Reply(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json) };
     static HttpResponseMessage Covers(int page) => Reply(System.Text.Json.JsonSerializer.Serialize(new
     {
         success = true,
         data = Enumerable.Range(0, 8).Select(i => new
         {
             url = $"https://cdn.steamgriddb.com/full-{page}-{i}.png",
             thumb = i < 2 ? $"https://cdn.steamgriddb.com/thumb-{i}.png" : null,
             width = 128, height = 64
         })
     }));
     var thumbnail = Path.Combine(settings.BaseDirectory, "grid-thumbnail.png");
     Pattern(thumbnail, Colors.Green, 32);
     var png = File.ReadAllBytes(thumbnail);
     static HttpResponseMessage ImageBytes(byte[] bytes) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };

     transport.Fetch = _ => Task.FromResult(Reply("""{"success":true,"data":[{"id":7,"name":"Previous game"}]}"""));
     query.Text = "Previous";
     await Invoke("Search");
     rows.SelectedIndex = 1;
     var previous = rows.ItemsSource;
     var searchStarted = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
     var stalledSearch = new TaskCompletionSource<HttpResponseMessage>();
     transport.Fetch = uri => { searchStarted.TrySetResult(uri); return stalledSearch.Task; };
     query.Text = "Slow game";
     var search = Invoke("Search");
     var searched = await searchStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
     Require(ReferenceEquals(rows.ItemsSource, previous) && rows.SelectedIndex == 1, "A slow search keeps the old results and selection");
     Press("Exit");
     await search.WaitAsync(TimeSpan.FromSeconds(2));
     stalledSearch.SetResult(Reply("""{"success":true,"data":[{"id":9,"name":"Stale search"}]}"""));
     query.Text = "Changed query";
     var retriedSearch = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
     transport.Fetch = uri =>
     {
         retriedSearch.TrySetResult(uri);
         return Task.FromResult(Reply("""{"success":true,"data":[{"id":8,"name":"Retried game"}]}"""));
     };
     Press("Search");
     Require(await retriedSearch.Task.WaitAsync(TimeSpan.FromSeconds(3)) == searched, "Retry uses the original search text");
     await Until(() => Ready() && rows.Items.OfType<DependencyObject>()
         .Any(item => System.Windows.Automation.AutomationProperties.GetName(item) == "Retried game"));

     int pageOneRequests = 0;
     var pageTwo = new TaskCompletionSource<HttpResponseMessage>();
     var pageTwoStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
     transport.Fetch = uri =>
     {
         if (uri.AbsolutePath.Contains("thumb-0")) return Task.FromResult(ImageBytes(png));
         if (uri.AbsolutePath.Contains("thumb-1")) return Task.FromResult(ImageBytes([1, 2, 3]));
         if (uri.Query.EndsWith("page=1") && Interlocked.Increment(ref pageOneRequests) == 1)
             return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
         if (uri.Query.EndsWith("page=2"))
         {
             pageTwoStarted.TrySetResult();
             return pageTwo.Task;
         }
         return Task.FromResult(Covers(uri.Query[^1] - '0'));
     };
     await Invoke("Browse", 8u, false, "Retried game");
     var good = (System.Windows.Controls.Grid)((System.Windows.Controls.DockPanel)rows.Items[0]).Children[1];
     var bad = (System.Windows.Controls.Grid)((System.Windows.Controls.DockPanel)rows.Items[1]).Children[1];
     await Until(() => ((System.Windows.Controls.Image)good.Children[0]).Source is not null &&
         ((System.Windows.Controls.TextBlock)bad.Children[1]).Text == "Preview unavailable");
     Require(rows.Items.Count == 8, "A corrupt thumbnail leaves the other artwork tiles usable");
     rows.SelectedIndex = 3;
     previous = rows.ItemsSource;
     await Invoke("LoadPage", 1);
     Require(ReferenceEquals(rows.ItemsSource, previous) && rows.SelectedIndex == 3, "A failed page change keeps the visible artwork and selection");
     Press("Search");
     await Until(() => Ready() && Page() == 1);
     Require(pageOneRequests == 2, "Retry requests the page that failed");
     Press("Details");
     await pageTwoStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
     Press("Details");
     await Until(() => Ready() && Page() == 3);
     pageTwo.SetResult(Covers(2));
     await Task.Delay(180);
     Require(Page() == 3, "A late page response cannot replace the newest page");

     var fullStarted = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
     var retryFull = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
     var fullStall = new TaskCompletionSource<HttpResponseMessage>();
     transport.Fetch = uri =>
     {
         if (!uri.AbsolutePath.Contains("/full-")) return Task.FromResult(ImageBytes(png));
         if (fullStarted.TrySetResult(uri)) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
         retryFull.TrySetResult(uri);
         return fullStall.Task;
     };
     await Invoke("Choose", 1, null, null);
     rows.SelectedIndex = 2;
     Press("Search");
     Require(await retryFull.Task.WaitAsync(TimeSpan.FromSeconds(3)) == await fullStarted.Task,
         "Retry downloads the original full-size image even after moving the selection");
     Press("Exit");
     await Until(() => Ready() && status.Text.Contains("cancelled"));
     fullStall.SetResult(ImageBytes(png));
     await Task.Delay(100);
     Require(rows.SelectedIndex == 2 && Page() == 3, "Back cancels the full-size download without replacing the current view");
     transport.Fetch = _ => Task.FromResult(ImageBytes(png));
     var confirmType = type.GetMethod("Choose", Flags)!.GetParameters()[1].ParameterType;
     previewCount = 0;
     var confirm = typeof(Check).GetMethod(nameof(DeclineGridPreview), Flags)!
         .MakeGenericMethod(T("Presentation.SteamGridDb+Artwork")).CreateDelegate(confirmType);
     await Invoke("Choose", 2, confirm, null);
     Require(previewCount == 1 && rows.SelectedIndex == 2 && Page() == 3,
         "A successful download opens a preview and declining it returns to the same tile");
 }

 static int previewCount;
 static Task<bool> DeclineGridPreview<TArtwork>(Window owner, TArtwork artwork, CancellationToken token)
 {
     previewCount++;
     return Task.FromResult(false);
 }

 static Color Pixel(string path, int x, int y)
 {
     var image = new FormatConvertedBitmap(ThemeAssets.Image(path, 0), PixelFormats.Bgra32, null, 0);
     var bytes = new byte[4];
     image.CopyPixels(new Int32Rect(x, y, 1, 1), bytes, 4, 0);
     return Color.FromArgb(bytes[3], bytes[2], bytes[1], bytes[0]);
 }

 static byte[] Pixels(string path)
 {
     var image = new FormatConvertedBitmap(ThemeAssets.Image(path, 0), PixelFormats.Bgra32, null, 0);
     var stride = image.PixelWidth * 4;
     var bytes = new byte[stride * image.PixelHeight];
     image.CopyPixels(bytes, stride, 0);
     return bytes;
 }

 static void Pattern(string path,Color color,int height=64){var bytes=new byte[64*height*4];for(var i=0;i<bytes.Length;i+=4){bytes[i]=color.B;bytes[i+1]=color.G;bytes[i+2]=color.R;bytes[i+3]=255;}var image=BitmapSource.Create(64,height,96,96,PixelFormats.Bgra32,null,bytes,64*4);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));using var file=File.Create(path);encoder.Save(file);}
}
