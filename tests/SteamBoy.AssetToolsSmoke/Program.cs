using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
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
 [STAThread]static void Main(string[] args){try{Run(args is ["--xmb-media-only"], args is ["--shared-workbench"], args is ["--animated-artwork"], args is ["--case-depths"]);}catch(Exception e){Console.Error.WriteLine(e);Environment.ExitCode=1;}}
 static void Run(bool xmbMediaOnly, bool sharedWorkbench, bool animatedArtworkOnly, bool caseDepthsOnly){
 var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};var root=Path.GetFullPath(".build/asset-tools-"+Guid.NewGuid().ToString("N"));var runtime=Path.Combine(root,"library-data","runtime");Directory.CreateDirectory(runtime);File.WriteAllText(Path.Combine(root,"logo.png"),"fixture marker");var carts=Path.Combine(root,"assets","Cartridges");Directory.CreateDirectory(carts);File.Copy("assets/Cartridges/layout.json",Path.Combine(carts,"layout.json"));File.Copy("assets/Cartridges/PS5.png",Path.Combine(carts,"PS5.png"));
 var settings=Settings.Load(Path.Combine(runtime,"launcher.json")) with{ThemePath=Path.Combine(root,"assets","SteamTheme")};var game=new Game("fixture:1","Fixture Game",777001,777001,true);var custom=new SteamCollection("handheld-id","Family Handhelds",[game]);var ps5=new SteamCollection("ps5-id","PS5",[game]);
 var roleType=T("Steam.CollectionRoles");var roleRecord=T("Steam.CollectionRole");object roles=Activator.CreateInstance(roleType,Flags,null,[settings],null)!;
 bool ConsoleRole(SteamCollection collection)=>(bool)Call(roleType,"IsConsole",roles,collection)!;
 void SetRole(SteamCollection collection,string kind,string? platform=null)=>Call(roleType,"Set",roles,collection,Activator.CreateInstance(roleRecord,kind,platform));
 Require(!ConsoleRole(custom)&&ConsoleRole(ps5),"Automatic roles preserve existing console detection");SetRole(custom,"console","gba");Require(ConsoleRole(custom)&&Call(roleType,"Platform",roles,custom)!.ToString()=="gba","Custom collection names can explicitly select a console");Require(ConsoleRole(custom with{Name="Renamed collection"}),"Collection roles survive renaming by using Steam IDs");SetRole(ps5,"general");Require(!ConsoleRole(ps5),"Explicit general role overrides a console-like name");
 roles=Activator.CreateInstance(roleType,Flags,null,[settings],null)!;Require(ConsoleRole(custom)&&!ConsoleRole(ps5),"Roles persist across reloads");
 var user=Path.Combine(root,"user");var grid=Path.Combine(user,"config","grid");Directory.CreateDirectory(grid);var poster=Path.Combine(grid,game.ArtworkId+"p.png");var logo=Path.Combine(grid,game.ArtworkId+"_logo.png");Pattern(poster,Colors.RoyalBlue,96);Pattern(logo,Colors.Orange);
 var library=new SteamLibrary(null,[],[game],user) with{Collections=[custom]};var theme=new ThemeAssets(settings,library,new LauncherLog(Path.Combine(runtime,"test.log")));
 if (caseDepthsOnly)
 {
     CheckCaseDepths(root, settings, game, library);
     CheckMediaCropControls(settings, game, library with { Collections = [new SteamCollection("ps5-preview", "PS5", [game])] }, caseSides: true);
     app.Shutdown();
     return;
 }
 if (animatedArtworkOnly) { CheckAnimatedArtwork(settings, game, library); app.Shutdown(); return; }
 if (xmbMediaOnly) { CheckXmbMediaPlacement(settings, library, game); app.Shutdown(); return; }
 if (sharedWorkbench)
 {
     Pattern(Path.Combine(grid, game.ArtworkId + ".png"), Colors.DodgerBlue, 29);
     CheckMediaCropControls(settings, game, library with { Collections = [ps5] });
     app.Shutdown();
     return;
 }
 Require((string)Call(typeof(ThemeAssets),"CasePlatform",theme,game,library.Collections)! =="gba","Explicit console role drives box platform materials");Require((string)Call(T("Presentation.CartridgeVisual"),"MediaTemplate",null,game,theme,library.Collections)! =="gba","Explicit console role drives cartridge assignment");
 CheckCaseDepths(root, settings, game, library);
 CheckOverlays(root, theme, settings, game, poster, library);
 CheckCollectionEdits(settings, game, library);
 CheckPcAndMediaPreferences(settings, game, library, poster);
 CheckAnimatedArtwork(settings, game, library);
 CheckN64Badges(root, settings, game, library);
 CheckSteamGridDb(settings, game);
 CheckSteamArtworkSlots(root, theme, game);
 CheckLibraryArtwork(settings, game);
 CheckMatchedSpine(settings, theme, game);
 CheckGalleryImages(settings, theme.SteamArt(game, SteamArtworkSlot.Poster)!);
 CheckXmbSpacing(theme, game);
 CheckXmbSelectionOutline(theme, game);
 CheckXmbMediaPlacement(settings, library, game);
 CheckXmbSpine(theme, game);
 CheckPackagedArtworkOverrides(theme);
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
 CheckConsoleShellColors(theme.BoxImage(poster, 600)!);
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
 var layout=Path.Combine(carts,"layout.json");var original=File.ReadAllText(layout);
 var previewLibrary = library with { Collections = [new SteamCollection("ps5-preview", "PS5", [game])] };
 Pattern(Path.Combine(grid, game.ArtworkId + ".png"), Colors.DodgerBlue, 29);
 CheckMediaCropControls(settings, game, previewLibrary);
 CheckMediaCropControls(settings, game, previewLibrary, caseSides: true);
 Require(File.ReadAllText(layout)==original,"Saving a crop leaves shared template settings intact");
 SetRole(custom,"automatic");Require(!ConsoleRole(custom),"Returning to Automatic removes the custom role");app.Shutdown();Console.WriteLine("PASS asset tools backend checks");
 }
 static void CheckCaseDepths(string root, Settings settings, Game game, SteamLibrary library)
 {
     var folder = Path.Combine(root, "depths");
     var spine = Path.Combine(folder, "Spines", "test");
     Directory.CreateDirectory(spine);
     File.WriteAllText(Path.Combine(folder, "Spines", "index.json"),
         """[{"key":"fixture:1","folder":"test","depth":0.459,"rotation":90}]""");
     var themePath = Directory.CreateDirectory(Path.Combine(folder, "theme")).FullName;
     File.WriteAllText(Path.Combine(themePath, "spines.css"),
         """[data-id="777002"] { background: url("spines/test.png"); --game-box-depth: 16cqh; }""");
     var options = Path.Combine(spine, "spine.json");
     var config = settings with { ThemePath = themePath, SpineLibrary = Path.GetDirectoryName(spine), Games = new() };
     var assets = new ThemeAssets(config, library, new LauncherLog(Path.Combine(folder, "test.log")));
     const double mm = 2.4 / 190;
     bool Close(double actual, double expected) => Math.Abs(actual - expected) < 1e-8;
     Require(Close(assets.Get(game).Depth, 25 * mm) && assets.Get(game).SpineRotation == 90,
         "A custom GBA collection sets thickness independently of imported spine dimensions");
     var pc = game with { Key = "shortcut:777002", ArtworkId = 777002 };
     Require(Close(assets.Get(pc).Depth, 14 * mm), "A legacy CSS spine cannot resize a PC shortcut");
     foreach (var (name, thickness) in new (string, int)[] {
         ("Nintendo Switch", 10), ("Switch 2", 10), ("PlayStation 2", 14), ("Nintendo GameCube", 14),
         ("Nintendo Game Boy Advance", 25), ("Nintendo 64", 32), ("SNES", 32), ("Nintendo 3DS", 12),
         ("PS5", 15), ("Sega Dreamcast", 10), ("Steam", 14), ("Epic Games", 14), ("Non-Steam", 14) })
     {
         config.Games[game.Key] = new GameSettings { Platform = name };
         var key = Call(typeof(LauncherWindow), "GameBoxKey", null, game, assets, library.Collections, true, game.Name, null)!;
         var model = Call(T("Presentation.GameCase"), "Prepared", null, key)!;
         var mesh = (Model3DGroup)model.GetType().GetProperty("Main")!.GetValue(model)!;
         Require(Close(mesh.Bounds.SizeZ, thickness * mm) && Close(mesh.Bounds.SizeY, 2.4) && Close(mesh.Bounds.SizeX, 1.6),
             $"{name} mesh has {thickness} mm depth and unchanged front dimensions");
     }
     config.Games.Clear();
     foreach (var old in new[] { .22, .459 })
     {
         File.WriteAllText(options, new JsonObject { ["depth"] = old, ["steamLogo"] = false, ["rotation"] = 180 }.ToJsonString());
         Require(Close(assets.Get(game).Depth, 25 * mm) && assets.Get(game).SpineRotation == 180,
             "Old workbench saves follow platform thickness and retain rotation");
     }
     File.WriteAllText(options, """{"depth":0.22,"steamLogo":false,"depthOverride":true}""");
     Require(Close(assets.Get(game).Depth, .22), "An explicit thickness can still match the old default");
     var flat = Call(typeof(LauncherWindow), "GameBoxKey", null, game, assets, library.Collections, false, game.Name, null)!;
     Require((double)flat.GetType().GetProperty("Depth")!.GetValue(flat)! == 0, "Flat covers remain flat");
 }
 static void CheckMediaCropControls(Settings settings, Game game, SteamLibrary library, bool caseSides = false)
 {
     var log = new LauncherLog(Path.Combine(settings.BaseDirectory, "crop-test.log"));
     var theme = new ThemeAssets(settings, library, log);
     var original = theme.Get(game);
     var steamWide = theme.SteamArt(game, SteamArtworkSlot.Wide)!;
     var localArt = Path.Combine(settings.BaseDirectory, "disc-art");
     Directory.CreateDirectory(localArt);
     var replacement = Path.Combine(localArt, "Replacement.png");
     Pattern(replacement, Colors.Orange, 64);
     File.WriteAllText(Path.Combine(settings.BaseDirectory, "image-picker-default-folder.json"), System.Text.Json.JsonSerializer.Serialize(localArt));
     var window = new LauncherWindow(settings, log) { ShowActivated = false, Width = 950, Height = 680 };
     var type = typeof(LauncherWindow);
     type.GetField("initialized", Flags)!.SetValue(window, true);
     type.GetField("ExitResident", Flags)!.SetValue(window, true);
     type.GetField("theme", Flags)!.SetValue(window, theme);
     type.GetField("library", Flags)!.SetValue(window, library);
     window.Show();
     Exception? failure = null;
     var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
     var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
     timeout.Tick += (_, _) =>
     {
         timeout.Stop();
         if (window.OwnedWindows.OfType<Window>().SingleOrDefault() is not { } sheet) return;
         var status = (TextBlock)sheet.GetType().GetField("Status", Flags)!.GetValue(sheet)!;
         failure = new InvalidOperationException("The crop editor did not close. " + status.Text);
         sheet.Close();
     };
     timer.Tick += async (_, _) =>
     {
         if (window.OwnedWindows.OfType<Window>().SingleOrDefault() is not { } sheet) return;
         timer.Stop();
         try
         {
             var sheetType = sheet.GetType();
             var rows = (ListBox)sheetType.GetField("Rows", Flags)!.GetValue(sheet)!;
             Button ActionButton(int index) => (Button)((ListBoxItem)rows.Items[index]).Content;
             if (caseSides)
             {
                 for (var tab = 1; tab <= 3; tab++)
                 {
                     Navigate(sheet, "Details");
                     if (tab == 1)
                     {
                         rows.SelectedIndex = 8;
                         Navigate(sheet, "Next");
                         Require(Equals(ActionButton(8).Content, "Thickness: 16 mm (Custom)"), "Workbench adjusts PS5 thickness in millimetres");
                         Navigate(sheet, "Play");
                         Require(Equals(ActionButton(8).Content, "Thickness: 15 mm (Auto)"), "Selecting thickness restores platform sizing");
                         var choose = ChooseCaseLocalImage(sheet);
                         ActionButton(0).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                         await choose;
                     }
                     var controls = rows.Items.OfType<ListBoxItem>().Select(item => item.Content).OfType<StackPanel>()
                         .SelectMany(panel => panel.Children.OfType<Grid>()).SelectMany(grid => grid.Children.OfType<Button>())
                         .ToDictionary(System.Windows.Automation.AutomationProperties.GetName);
                     controls["Pan up"].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                     controls["Zoom in"].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                     Navigate(sheet, "Down");
                     Navigate(sheet, "Play");
                 }
                 ActionButton(5).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                 return;
             }
             Navigate(sheet, "AddTrailer");
             Require(rows.Items.Count == 6 && Equals(ActionButton(0).Content, "Choose image"),
                 "Media workbench offers Choose image above the crop controls");
             Require(Equals(ActionButton(3).Content, "Use square art: Off"), "Square art defaults off");
             ActionButton(3).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
             Require(Equals(ActionButton(1).Content, "Use square art: On") && Equals(ActionButton(2).Content, "Save settings"),
                 "Square mode remains editable and savable without existing square art");
             ActionButton(1).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
             var chooseImage = ChooseLocalImage(sheet);
             ActionButton(0).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
             await chooseImage;
             await WaitFor(() => Equals(ActionButton(5).Content, "Save image to Steam") ? rows : null);
             await sheet.Dispatcher.InvokeAsync(() => sheet.UpdateLayout(), DispatcherPriority.ContextIdle);
             var controlButtons = rows.Items.Cast<ListBoxItem>().Skip(1).Take(2).SelectMany(row =>
                 ((StackPanel)row.Content).Children.OfType<Grid>().Single().Children.OfType<Button>()).ToArray();
             var names = controlButtons.Select(System.Windows.Automation.AutomationProperties.GetName).ToArray();
             Require(names.SequenceEqual(["Pan up", "Pan left", "Pan down", "Pan right", "Zoom out", "Zoom in"]),
                 "The four arrows and two zoom buttons have distinct accessible labels");
             var icons = controlButtons.Select(button => (Image)button.Content).ToArray();
             Require(icons.Take(4).Select(image => ((RotateTransform)image.RenderTransform).Angle).SequenceEqual([0d, -90d, 180d, 90d]) &&
                 icons.Take(4).All(image => ReferenceEquals(image.Source, icons[0].Source)) &&
                 !ReferenceEquals(icons[4].Source, icons[5].Source), "The artwork controls use the three supplied images and rotate the same arrow");
             Require(icons.All(icon => icon.Width == 56 && icon.Height == 56) && controlButtons.All(button =>
                 button.BorderThickness == new Thickness(0) && Equals(button.Background, Brushes.Transparent)),
                 "The artwork controls show the original PNGs at double size without button chrome");
             string FocusedButton()
             {
                 sheet.UpdateLayout();
                 var focused = controlButtons.Single(button => System.Windows.Documents.AdornerLayer.GetAdornerLayer(button)
                     ?.GetAdorners(button)?.Any(adorner => adorner.GetType().Name == "SettingsControlOutline") == true);
                 return System.Windows.Automation.AutomationProperties.GetName(focused);
             }
             void MoveTo(string direction, string expected)
             {
                 Navigate(sheet, direction);
                 Require(FocusedButton() == expected, $"{direction} moves to {expected} according to the displayed button positions");
             }
             Require(FocusedButton() == "Pan up", "The controller starts on the top arrow after choosing artwork");
             MoveTo("Down", "Pan down");
             MoveTo("Previous", "Pan left");
             MoveTo("Next", "Pan down");
             MoveTo("Next", "Pan right");
             MoveTo("Next", "Pan right");
             MoveTo("Up", "Pan up");
             MoveTo("Previous", "Pan left");
             MoveTo("Up", "Pan up");
             MoveTo("Next", "Pan right");
             MoveTo("Up", "Pan up");
             MoveTo("Down", "Pan down");
             MoveTo("Down", "Zoom in");
             MoveTo("Previous", "Zoom out");
             MoveTo("Up", "Pan left");
             sheet.UpdateLayout();
             var preview = new RenderTargetBitmap((int)sheet.ActualWidth, (int)sheet.ActualHeight, 96, 96, PixelFormats.Pbgra32);
             preview.Render(sheet);
             var png = new PngBitmapEncoder();
             png.Frames.Add(BitmapFrame.Create(preview));
             using (var file = File.Create(Path.Combine(settings.BaseDirectory, "crop-controls-preview.png"))) png.Save(file);
             controlButtons[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
             Require(FocusedButton() == "Pan up", "Mouse clicks move the controller focus to the clicked icon");
             MoveTo("Down", "Pan down");
             MoveTo("Previous", "Pan left");
             Navigate(sheet, "Play");
             controlButtons[5].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
             ActionButton(5).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
             var status = (TextBlock)sheetType.GetField("Status", Flags)!.GetValue(sheet)!;
             await WaitFor(() => status.Text.Contains("active artwork account could not be identified") ? status : null);
             sheet.Close();
         }
         catch (Exception ex) { failure = ex; sheet.Close(); }
     };
     timer.Start();
     timeout.Start();
     var work = window.Dispatcher.InvokeAsync(() => (Task)Call(type, "OpenAssetWorkbench", window, window, game)!).Task.Unwrap();
     var frame = new DispatcherFrame();
     _ = work.ContinueWith(_ => window.Dispatcher.BeginInvoke(new Action(() => frame.Continue = false)));
     Dispatcher.PushFrame(frame);
     timer.Stop();
     timeout.Stop();
     work.GetAwaiter().GetResult();
     window.Close();
     if (failure is not null) throw failure;
     if (caseSides)
     {
         var updated = new ThemeAssets(settings, library, log).Get(game);
         var path = Path.Combine((string)Call(typeof(ThemeAssets), "EditableSpineFolder", theme, game)!, "spine.json");
         Require(updated.Depth == original.Depth && JsonNode.Parse(File.ReadAllText(path))!["depth"] is null,
             "Saving artwork in Auto mode does not pin the current thickness");
         SpineAlignment Adjusted(SpineAlignment previous) => previous with
         {
             Y = Math.Clamp(previous.Y - .05, -1, 1),
             ScaleXDelta = Math.Clamp(Math.Round(previous.ScaleXDelta + .10, 2), -.75, 3),
             ScaleYDelta = Math.Clamp(Math.Round(previous.ScaleYDelta + .10, 2), -.75, 3)
         };
         Require(updated.Alignment == Adjusted(original.Alignment) && updated.SideEdits.Right == Adjusted(original.SideEdits.Right) &&
             updated.SideEdits.Top == Adjusted(original.SideEdits.Top), "Pan and zoom persist independently for all three case faces");
         Require(updated.SpineRotation == (original.SpineRotation + 90) % 360 &&
             updated.RightSideRotation == (original.RightSideRotation + 90) % 360 &&
             updated.SideEdits.TopRotation == (original.SideEdits.TopRotation + 90) % 360,
             "Down from Zoom in reaches Rotate clockwise and saves each face's independent quarter turn");
         Require(updated.Spine is not null && ThemeAssets.Image(updated.Spine, 0) is { PixelWidth: 64, PixelHeight: 64 },
             "A case face can choose a local image and save it without changing Steam artwork");
         return;
     }
     var reopened = new ThemeAssets(settings, library, log);
     var savedImage = Call(typeof(ThemeAssets), "MediaImageFor", reopened, game) as string;
     Require(savedImage is null && reopened.SteamArt(game, SteamArtworkSlot.Wide) == steamWide,
         "A failed Steam save leaves the horizontal art in place without creating a separate media image");

     async Task ChooseLocalImage(Window sheet)
     {
         var chooser = await WaitFor(() => sheet.OwnedWindows.OfType<Window>().SingleOrDefault(window => window.Title == "Choose disc or cartridge artwork"));
         var choices = (ListBox)chooser.GetType().GetField("Rows", Flags)!.GetValue(chooser)!;
         Require(choices.Items.Cast<object>().Select(item => item.GetType().GetProperty("Label")!.GetValue(item)).SequenceEqual(["SteamGridDB", "Local files"]),
             "Choose image opens the standard visual source menu");
         choices.SelectedIndex = 1;
         var pickFile = PickFile(sheet);
         Navigate(chooser, "Play");
         await pickFile;
     }
     async Task ChooseCaseLocalImage(Window sheet)
     {
         var chooser = await WaitFor(() => sheet.OwnedWindows.OfType<Window>().SingleOrDefault(window => window.Title == "Choose left spine artwork"));
         var choices = (ListBox)chooser.GetType().GetField("Rows", Flags)!.GetValue(chooser)!;
         Require(choices.Items.Cast<object>().Take(2).Select(item => item.GetType().GetProperty("Label")!.GetValue(item))
             .SequenceEqual(["SteamGridDB", "Local files"]), "Side artwork uses the same visual source menu as disc artwork");
         choices.SelectedIndex = 1;
         var pickFile = PickFile(sheet, confirmMedia: false);
         Navigate(chooser, "Play");
         await pickFile;
     }
     async Task PickFile(Window sheet, bool confirmMedia = true)
     {
         var picker = await WaitFor(() => sheet.OwnedWindows.OfType<Window>().SingleOrDefault(window => window is ImageFilePicker));
         var entries = (ListBox)picker.GetType().GetField("Entries", Flags)!.GetValue(picker)!;
         entries.SelectedItem = await WaitFor(() => entries.Items.Cast<object>().FirstOrDefault(entry =>
             Equals(entry.GetType().GetProperty("Path")!.GetValue(entry), replacement)));
         Call(picker.GetType(), "Choose", picker);
         if (!confirmMedia) return;
         var confirm = await WaitFor(() => sheet.OwnedWindows.OfType<Window>().SingleOrDefault(window => window.Title.StartsWith("Preview disc or cartridge artwork")));
         Navigate(confirm, "Play");
     }
     static void Navigate(Window sheet, string action)
     {
         var navigate = sheet.GetType().GetMethod("Navigate", Flags)!;
         navigate.Invoke(sheet, [Enum.Parse(navigate.GetParameters()[0].ParameterType, action)]);
     }
     static async Task<T> WaitFor<T>(Func<T?> find) where T : class
     {
         for (var i = 0; i < 60; i++)
         {
             if (find() is { } found) return found;
             await Task.Delay(30);
         }
         throw new InvalidOperationException("The expected artwork picker state did not appear.");
     }
 }
 static void CheckPcAndMediaPreferences(Settings settings, Game fixture, SteamLibrary library, string poster)
 {
     var native = fixture with { Key = "steam:701", ArtworkId = 701, LaunchId = 701, IsShortcut = false };
     var epic = fixture with { Key = "shortcut:702", ArtworkId = 702, LaunchId = 702 };
     var other = fixture with { Key = "shortcut:703", ArtworkId = 703, LaunchId = 703 };
     var gba = fixture with { Key = "shortcut:704", ArtworkId = 704, LaunchId = 704 };
     var groups = new[] { new SteamCollection("steamboy:installed-steam", "Steam", [native]),
         new SteamCollection("epic", "Epic Games", [epic]), new SteamCollection("local", "Non-Steam", [other, native]),
         new SteamCollection("gba", "GBA", [gba]) };
     var snapshot = library with { Games = [native, epic, other, gba], Collections = groups };
     var projected = (IReadOnlyList<SteamCollection>)Call(typeof(LauncherWindow), "ProjectPcCollections", null, snapshot, null)!;
     Require(projected.Select(c => c.Name).SequenceEqual(["PC Games", "GBA"]) &&
         projected[0].Games.Select(g => g.Key).ToHashSet().SetEquals([native.Key, epic.Key, other.Key]) && snapshot.Collections.Count == 4,
         "PC collection merges storefront memberships without changing the underlying tags or console groups");

     var dir = Path.Combine(library.UserDirectory!, "config", "grid");
     foreach (var game in snapshot.Games) File.Copy(poster, Path.Combine(dir, game.ArtworkId + "p.png"), overwrite: true);
     var log = new LauncherLog(Path.Combine(settings.BaseDirectory, "media-preferences.log"));
     var assets = new ThemeAssets(settings, snapshot, log);
     var type = typeof(ThemeAssets);
     type.GetField("CoverOverlaysEnabled", Flags)!.SetValue(assets, true);
     var original = snapshot.Games.Select(game => assets.SteamArt(game, SteamArtworkSlot.Poster)).ToArray();
     var overlays = snapshot.Games.Select(game => Call(type, "CoverArt", assets, game)).ToArray();
     type.GetField("PcCoverOverlaysEnabled", Flags)!.SetValue(assets, false);
     var filtered = snapshot.Games.Select(game => Call(type, "CoverArt", assets, game)).ToArray();
     Require(overlays.Take(3).Zip(original).All(pair => !Equals(pair.First, pair.Second)) &&
         filtered.Take(3).SequenceEqual(original.Take(3)) && Equals(filtered[3], overlays[3]) && !Equals(filtered[3], original[3]),
         "The PC overlay switch affects Steam, Epic and Non-Steam while leaving GBA overlays active");
     var spineWidth = type.GetProperty("SpineWidthPixels", Flags)!;
     Require((double)Call(type, "SpineDepth", assets, .32)! == .32,"Zero leaves per-case spine depth active");
     spineWidth.SetValue(assets, 90);
     Require(Math.Abs((double)Call(type, "SpineDepth", assets, .32)! - .24) < 1e-8 &&
         (double)Call(type, "SpineDepth", assets, .12)! == (double)Call(type, "SpineDepth", assets, .48)!,
         "Universal spine pixels replace per-case depths consistently");

     var cropType = T("Presentation.MediaCrop");
     var saved = Activator.CreateInstance(cropType, 1d, -1d, 2d)!;
     var source = assets.BoxImage(poster, 0)!;
     var crop = (CroppedBitmap)Call(cropType, "Apply", saved, source, 1d)!;
     Require(crop.PixelWidth == source.PixelWidth / 2 && crop.SourceRect.X == source.PixelWidth - crop.PixelWidth && crop.SourceRect.Y == 0,
         "Media artwork is zoomed and panned within the original before masking");
     Require(!(bool)Call(type, "UsesSquareMedia", assets, epic)!, "Media defaults to horizontal");
     Call(type, "SaveMediaSettings", assets, epic, Call(type, "MediaCropFor", assets, epic), true);
     assets = new ThemeAssets(settings, snapshot, log);
     Require((bool)Call(type, "UsesSquareMedia", assets, epic)! && !(bool)Call(type, "UsesSquareMedia", assets, gba)!,
         "Square mode persists independently with a centred crop");
     Call(type, "SaveMediaCrop", assets, epic, saved);
     var reopened = new ThemeAssets(settings, snapshot, log);
     Require((bool)Call(type, "UsesSquareMedia", reopened, epic)!, "Crop changes retain square mode");
     Require(Equals(Call(type, "MediaCropFor", reopened, epic), saved) && !Equals(Call(type, "MediaCropFor", reopened, gba), saved),
         "Disc and cartridge artwork crops persist independently per game");
 }
 static void CheckCollectionEdits(Settings settings, Game game, SteamLibrary library)
 {
     var general = new SteamCollection("user-list", "Portable games", [game]);
     var console = new SteamCollection("ds-list", "Nintendo DS", [game]);
     var snapshot = library with { Collections = [general, console] };
     var log = new LauncherLog(Path.Combine(settings.BaseDirectory, "collection-edits.log"));
     var type = T("Steam.CollectionEdits");
     var editType = T("Steam.CollectionEdit");
     var edits = Activator.CreateInstance(type, settings, snapshot.UserDirectory)!;
     var assets = new ThemeAssets(settings, snapshot, log);
     var roles = typeof(ThemeAssets).GetProperty("Roles", Flags)!.GetValue(assets)!;
     var overlay = typeof(ThemeAssets).GetField("CoverOverlaysEnabled", Flags)!;
     overlay.SetValue(assets, true);
     var poster = assets.SteamArt(game, SteamArtworkSlot.Poster)!;
     var wrapped = (string)Call(typeof(ThemeAssets), "CoverArt", assets, game)!;
     Require(wrapped != poster, "Collection members get their console overlay by default");
     Require((bool)Call(type, "CanRename", edits, general, roles)! && !(bool)Call(type, "CanRename", edits, console, roles)!,
         "General collections can be renamed and console names stay in console settings");
     try
     {
         Call(type, "ValidateName", edits, general, snapshot.Collections, roles, "Nintendo DS");
         throw new Exception("Console name should be reserved");
     }
     catch (TargetInvocationException ex) when (ex.InnerException is ArgumentException) { }

     var imageId = new string('A', 64);
     var image = (string)Call(type, "ImagePath", edits, imageId)!;
     Directory.CreateDirectory(Path.GetDirectoryName(image)!);
     Pattern(image, Colors.Red);
     var defaultCover = assets.CollectionCover(console);
     void Save(SteamCollection collection, string? name, string? picture, bool? ignore) =>
         Call(type, "Save", edits, collection, Activator.CreateInstance(editType, name, picture, ignore));
     Save(general, "On the go", null, true);
     Save(console, null, imageId, null);
     var renamed = (SteamLibrary)Call(type, "ApplyNames", edits, snapshot, roles)!;
     Require(renamed.Collections[0].Name == "On the go" && renamed.Collections[0].Id == general.Id &&
         renamed.Collections[0].Games.SequenceEqual(general.Games) && renamed.Collections[1].Name == console.Name,
         "Rename persists by collection ID without changing membership or console names");

     assets = new ThemeAssets(settings, renamed, log);
     overlay.SetValue(assets, true);
     Require(assets.CollectionCover(console) == image &&
         (string)Call(typeof(ThemeAssets), "CoverArt", assets, game)! == poster &&
         (string)Call(typeof(ThemeAssets), "CasePlatform", assets, game, renamed.Collections)! == "ds",
         "A custom collection image and overlay opt-out preserve console detection");
     var launcher = new LauncherWindow(settings, log);
     var launcherType = typeof(LauncherWindow);
     launcherType.GetField("library", Flags)!.SetValue(launcher, renamed);
     launcherType.GetField("theme", Flags)!.SetValue(launcher, assets);
     var owner = new Window { Width = 800, Height = 640, ShowActivated = false };
     owner.Show();
     try
     {
         string[] MenuRows(SteamCollection collection)
         {
             string[] rows = [];
             var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
             timer.Tick += (_, _) =>
             {
                 var menu = Application.Current.Windows.Cast<Window>()
                     .FirstOrDefault(window => window.Owner == owner && window.GetType().Name == "ControllerSheet");
                 if (menu is null) return;
                 timer.Stop();
                 var list = (System.Windows.Controls.ListBox)menu.GetType().GetField("Rows", Flags)!.GetValue(menu)!;
                 rows = list.Items.Cast<FrameworkElement>().Select(item => item is System.Windows.Controls.CheckBox check
                     ? $"{check.Content}: {(check.IsChecked == true ? "On" : "Off")}"
                     : System.Windows.Automation.AutomationProperties.GetName(item)).ToArray();
                 menu.Close();
             };
             timer.Start();
             try { Call(launcherType, "EditCollection", launcher, owner, collection); }
             finally { timer.Stop(); }
             return rows;
         }
         Require(MenuRows(renamed.Collections[0]).SequenceEqual(
             ["Rename collection", "Change image", "Ignore cover overlays: On", "Box type", "Cover-colored sides: Off"]),
             "General collection menu offers renaming, artwork and the saved overlay setting");
         Require(MenuRows(console).SequenceEqual(
             ["Change image", "Reset image", "Ignore cover overlays: Off", "Box type", "Cover-colored sides: Off"]),
             "Console collection menu offers image reset and uses the default overlay setting");
         launcher.Dispatcher.Invoke(() => CheckOverlayToggle(launcher, owner, renamed, assets, edits, game, poster, wrapped),
             DispatcherPriority.Normal);
         launcher.Dispatcher.Invoke(() => CheckLocalCollectionEditor(launcher, owner, assets, console, defaultCover),
             DispatcherPriority.Normal);
     }
     finally
     {
         owner.Close();
         launcherType.GetField("ExitResident", Flags)!.SetValue(launcher, true);
         launcher.Close();
     }
     Save(console, null, null, null);
     Save(general, "On the go", null, false);
     assets = new ThemeAssets(settings, renamed, log);
     overlay.SetValue(assets, true);
     Require(assets.CollectionCover(console) == defaultCover &&
         (string)Call(typeof(ThemeAssets), "CoverArt", assets, game)! == wrapped,
         "Reset restores the default console image and re-enabling overlays restores game artwork");
     Save(general, null, null, null);

     var pokemon = new SteamCollection("pokemon-list", "Pokémon", [game]);
     var overlapping = snapshot with { Collections = [general, console, pokemon] };
     var legacy = new ThemeAssets(settings, overlapping, log);
     Require(Call(typeof(ThemeAssets), "BoxStyle", legacy, game, pokemon)?.ToString() == "(Cardboard, True)",
         "An existing Pokémon collection keeps its legacy style until a box type is chosen");
     var boxProperty = editType.GetProperty("BoxType")!;
     void SaveBox(SteamCollection group, string style, bool? coloredSides = null)
     {
         var boxEdit = Activator.CreateInstance(editType, [null, null, null])!;
         boxProperty.SetValue(boxEdit, Enum.Parse(T("Steam.CollectionBoxType"), style));
         editType.GetProperty("CoverColoredSides")!.SetValue(boxEdit, coloredSides);
         Call(type, "Save", edits, group, boxEdit);
     }
     SaveBox(pokemon, "Default");
     SaveBox(console, "Clamshell", false);
     var reloaded = new ThemeAssets(settings, overlapping, log);
     Require(Call(typeof(ThemeAssets), "BoxStyle", reloaded, game, pokemon)?.ToString() == "(Default, True)" &&
         Call(typeof(ThemeAssets), "BoxStyle", reloaded, game, console)?.ToString() == "(Clamshell, False)",
         "Explicit Default survives a restart and each open collection wins for a shared game");
     SaveBox(pokemon, "Cardboard", true);
     reloaded = new ThemeAssets(settings, overlapping, log);
     Require(Call(typeof(ThemeAssets), "BoxStyle", reloaded, game, pokemon)?.ToString() == "(Cardboard, True)" &&
         Call(typeof(ThemeAssets), "BoxStyle", reloaded, game, console)?.ToString() == "(Clamshell, False)" &&
         Call(typeof(ThemeAssets), "BoxStyle", reloaded, game, null)?.ToString() == "(Cardboard, True)",
         "Conflicting collections use their own box and side settings, with the general collection winning outside both");
     var caseKey = Call(typeof(LauncherWindow), "GameBoxKey", null, game, reloaded, overlapping.Collections, true, game.Name, pokemon)!;
     var keyType = caseKey.GetType();
     var cover = reloaded.BoxImage(reloaded.SteamArt(game, SteamArtworkSlot.Poster), 600)!;
     keyType.GetProperty("Cover")!.SetValue(caseKey, cover);
     keyType.GetProperty("Spine")!.SetValue(caseKey, cover);
     keyType.GetProperty("CustomSpine")!.SetValue(caseKey, true);
     keyType.GetProperty("RightArt")!.SetValue(caseKey, cover);
     keyType.GetProperty("TopArt")!.SetValue(caseKey, cover);
     var gameCase = T("Presentation.GameCase");
     var coloredModel = Call(gameCase, "BuildPrepared", null, caseKey)!;
     keyType.GetProperty("CoverColoredSides")!.SetValue(caseKey, false);
     var customModel = Call(gameCase, "BuildPrepared", null, caseKey)!;
     object? Face(object model, string side) => model.GetType().GetProperty(side)!.GetValue(model);
     Require(Face(coloredModel, "Spine") is DrawingBrush && Face(coloredModel, "Right") is DrawingBrush &&
         Face(coloredModel, "Top") is SolidColorBrush { Color: var color } && color == Colors.RoyalBlue &&
         Face(customModel, "Right") is ImageBrush && Face(customModel, "Top") is ImageBrush,
         "Cover colors override custom artwork on all sides, and disabling the option restores side artwork");
 }

 static void CheckLocalCollectionEditor(LauncherWindow launcher, Window owner, ThemeAssets assets,
     SteamCollection console, string? defaultCover)
 {
     var type = typeof(LauncherWindow);
     SteamLibrary Library() => (SteamLibrary)type.GetField("library", Flags)!.GetValue(launcher)!;
     var general = Library().Collections[0];
     var priorLibrary = Library();
     RunAction(general, "Rename collection", "Road trip games");
     var renamed = Library().Collections.Single(collection => collection.Id == general.Id);
     Require(renamed.Name == "Road trip games" && ReferenceEquals(renamed.Games, general.Games) &&
         ReferenceEquals(type.GetProperty("CollectionToEdit", Flags)!.GetValue(launcher), renamed),
         "Renaming immediately updates the open collection without disturbing membership or selection");
     RunAction(console, "Reset image");
     Require(assets.CollectionCover(console) == defaultCover && ReferenceEquals(type.GetField("theme", Flags)!.GetValue(launcher), assets) &&
         ReferenceEquals(Library().Games, priorLibrary.Games) && ReferenceEquals(Library().Recent, priorLibrary.Recent),
         "Rename and image reset retain the existing library, recents and artwork caches");

     var game = renamed.Games[0];
     object Style(ThemeAssets artwork, SteamCollection collection) => Call(typeof(ThemeAssets), "BoxStyle", artwork, game, collection)!;
     double Radius()
     {
         var key = Call(type, "GameBoxKey", null, game, assets, Library().Collections, true, game.Name, renamed)!;
         var model = Call(T("Presentation.GameCase"), "Prepared", null, key)!;
         return (double)model.GetType().GetProperty("Radius")!.GetValue(model)!;
     }
     var defaultRadius = Radius();
     var originalCover = Call(typeof(ThemeAssets), "CoverArt", assets, game);
     RunAction(renamed, "Box type");
     var cardboardRadius = Radius();
     Require(Style(assets, renamed).ToString() == "(Cardboard, False)" && cardboardRadius < .02,
         "Box type cycles from Default to sharp-edged cardboard");
     RunAction(renamed, "Box type");
     Require(Style(assets, renamed).ToString() == "(Clamshell, False)" && Radius() > cardboardRadius &&
         Call(typeof(ThemeAssets), "CoverArt", assets, game)?.Equals(originalCover) == true,
         "Clamshell rounds the model without changing the overlay or poster");
     RunAction(renamed, "Box type");
     Require(Style(assets, renamed).ToString() == "(Default, False)" && Radius() == defaultRadius &&
         ReferenceEquals(type.GetField("theme", Flags)!.GetValue(launcher), assets),
         "Returning to Default restores the console shape with the same theme assets");
     RunAction(renamed, "Cover-colored sides");
     Require(Style(assets, renamed).ToString() == "(Default, True)" && Radius() == defaultRadius &&
         Equals(Call(typeof(ThemeAssets), "CoverArt", assets, game), originalCover),
         "The collection-side toggle changes the side style independently of shape and overlay");
     RunAction(renamed, "Cover-colored sides");
     Require(Style(assets, renamed).ToString() == "(Default, False)", "The collection-side toggle restores the regular side finish");

     void RunAction(SteamCollection collection, string label, string? proposed = null)
     {
         var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
         var time = System.Diagnostics.Stopwatch.StartNew();
         var dispatched = false;
         var accepted = false;
         Exception? failure = null;
         timer.Tick += (_, _) =>
         {
             var collectionMenu = Application.Current.Windows.OfType<Window>().FirstOrDefault(window => window.Owner == owner);
             if (collectionMenu is null) return;
             try
             {
                 var menuType = collectionMenu.GetType();
                 if (time.Elapsed > TimeSpan.FromSeconds(8)) throw new Exception($"{label} did not finish");
                 if (!dispatched)
                 {
                     dispatched = true;
                     var rows = (System.Windows.Controls.ListBox)menuType.GetField("Rows", Flags)!.GetValue(collectionMenu)!;
                     var choice = rows.Items.OfType<FrameworkElement>().Single(item => System.Windows.Automation.AutomationProperties.GetName(item) == label);
                     launcher.Dispatcher.BeginInvoke(() => ((Action<int>)menuType.GetField("Chosen", Flags)!.GetValue(collectionMenu)!)(rows.Items.IndexOf(choice)));
                     return;
                 }
                 if (proposed is not null && !accepted)
                 {
                     var prompt = Application.Current.Windows.OfType<Window>().FirstOrDefault(window => window.Owner == collectionMenu);
                     if (prompt is null) return;
                     accepted = true;
                     ((System.Windows.Controls.TextBox)prompt.GetType().GetField("Query", Flags)!.GetValue(prompt)!).Text = proposed;
                     ((Action<int>)prompt.GetType().GetField("Chosen", Flags)!.GetValue(prompt)!)(0);
                 }
                 if ((bool)menuType.GetField("Working", Flags)!.GetValue(collectionMenu)!) return;
                 timer.Stop();
                 collectionMenu.Close();
             }
             catch (Exception ex)
             {
                 failure = ex;
                 timer.Stop();
                 collectionMenu.GetType().GetField("Working", Flags)!.SetValue(collectionMenu, false);
                 collectionMenu.Close();
             }
         };
         timer.Start();
         try { Call(type, "EditCollection", launcher, owner, collection); }
         finally { timer.Stop(); }
         if (failure is not null) throw failure;
         Console.WriteLine($"{label} dialog test finished in {time.Elapsed.TotalMilliseconds:F0}ms");
     }
 }

 static void CheckOverlayToggle(LauncherWindow launcher, Window owner, SteamLibrary library,
     ThemeAssets assets, object edits, Game game, string poster, string wrapped)
 {
     var type = typeof(LauncherWindow);
     void Set(string name, object value) => type.GetField(name, Flags)!.SetValue(launcher, value);
     object? Get(string name) => type.GetField(name, Flags)!.GetValue(launcher);
     var collection = library.Collections[0];
     var snapshot = library with { Recent = [new Game("fixture:other", "Other game", 777002, 777002, true), game] };
     var repeats = int.TryParse(Environment.GetEnvironmentVariable("STEAMBOY_OVERLAY_TOGGLE_REPEATS"), out var count) && count > 0 ? count : 3;
     Set("library", snapshot);
     Set("openCollection", collection);
     Call(type, "ResetRecent", launcher, game.Key);
     Call(type, "ResetStandardCollections", launcher);
     Call(type, "ResetMembers", launcher, false);
     Set("initialized", true);
     launcher.ShowActivated = false;
     launcher.WindowState = WindowState.Normal;
     launcher.Width = 1600;
     launcher.Height = 900;
     launcher.Show();
     launcher.UpdateLayout();
     var ignore = true;
     var longestToggle = TimeSpan.Zero;
     var all = System.Diagnostics.Stopwatch.StartNew();
     foreach (var view in new[] { "Recent", "Members", "Details" })
     {
         var details = view == "Details";
         var shelf = view == "Recent" ? "Recent" : "Members";
         var detailPoster = (System.Windows.Controls.Image)Get("DetailPoster")!;
         if (details)
         {
             Set("detailGame", game);
             Set("detailsOpen", true);
             detailPoster.Source = assets.BoxImage(ignore ? poster : wrapped, 450);
         }
         Set("shelf", Enum.Parse(type.GetNestedType("Shelf", Flags)!, shelf));
         type.GetMethod("Render", Flags, null, [typeof(bool)], null)!.Invoke(launcher, [false]);
         if (view == "Members")
         {
             Require(ReferenceEquals(type.GetProperty("CollectionToEdit", Flags)!.GetValue(launcher), collection),
                 "An open Standard collection can be edited from its games shelf");
             Require(Equals(((Button)Get("SteamButton")!).Content, "Edit avatar") &&
                 Equals(((Button)Get("XButton")!).Content, "Play"),
                 "The collection footer offers avatar editing on Y and playing on X");
         }
         var row = Get(shelf == "Recent" ? "Cases" : "MembersRow")!;
         var index = shelf == "Recent" ? 1 : 0;
         var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
         var toggle = new System.Diagnostics.Stopwatch();
         var completed = 0;
         Exception? failure = null;
         var before = Call(row.GetType(), "ArtworkElement", row, index);
         timer.Tick += (_, _) =>
         {
             var menu = Application.Current.Windows.Cast<Window>()
                 .FirstOrDefault(window => window.Owner == owner && window.GetType().Name == "ControllerSheet");
             if (menu is null) return;
             try
             {
                 var menuType = menu.GetType();
                 var rows = (System.Windows.Controls.ListBox)menuType.GetField("Rows", Flags)!.GetValue(menu)!;
                 if ((bool)menuType.GetField("Working", Flags)!.GetValue(menu)!)
                 {
                     if (toggle.Elapsed > TimeSpan.FromSeconds(6)) throw new Exception("Overlay toggle stalled");
                     return;
                 }
                 if (toggle.IsRunning)
                 {
                     launcher.UpdateLayout();
                     var expectedPath = ignore ? poster : wrapped;
                     var cover = (string?)Call(typeof(ThemeAssets), "CoverArt", assets, game);
                     var tile = (FrameworkElement?)Call(row.GetType(), "ArtworkElement", row, index);
                     var expected = assets.BoxImage(expectedPath, details ? 450 : 600)!;
                     var redrawn = details ? ReferenceEquals(detailPoster.Source, expected) &&
                         HasCoverTexture((FrameworkElement)Get("DetailCaseHost")!, expected) :
                         tile is not null && !ReferenceEquals(before, tile) && HasCoverTexture(tile, expected);
                     // RefreshCovers keeps the old mesh visible until the replacement is
                     // ready on a later frame, even after the editor finishes saving.
                     if (!details && !redrawn && toggle.Elapsed < TimeSpan.FromSeconds(1)) return;
                     var saved = Call(edits.GetType(), "Get", edits, collection)!;
                     var sameLibrary = ReferenceEquals(assets, Get("theme")) && ReferenceEquals(snapshot, Get("library"));
                     var sameSelection = ReferenceEquals(collection, Get("openCollection")) &&
                         (int)Get(shelf == "Recent" ? "recentIndex" : "memberIndex")! == index;
                     var savedToggle = Equals(saved.GetType().GetProperty("IgnoreOverlays")!.GetValue(saved), ignore);
                     if (!sameLibrary || !sameSelection || cover != expectedPath || !redrawn || !savedToggle)
                         throw new Exception($"{view} toggle {completed + 1}: same library={sameLibrary}, same selection={sameSelection}, " +
                             $"saved={savedToggle}, cover path={cover == expectedPath}, new tile={tile is not null && !ReferenceEquals(before, tile)}, drawn={redrawn}, " +
                             $"row size={((FrameworkElement)row).RenderSize}.");
                     before = tile;
                     longestToggle = TimeSpan.FromTicks(Math.Max(toggle.Elapsed.Ticks, longestToggle.Ticks));
                     toggle.Reset();
                     completed++;
                 }
                 var check = rows.Items.OfType<System.Windows.Controls.CheckBox>().Single(item => Equals(item.Content, "Ignore cover overlays"));
                 if (check.IsChecked != ignore) throw new Exception("Collection editor showed the wrong overlay state");
                 if (completed == repeats) { timer.Stop(); menu.Close(); return; }
                 ignore = !ignore;
                 toggle.Start();
                 if (completed % 2 == 0)
                     ((Action<int>)menuType.GetField("Chosen", Flags)!.GetValue(menu)!)(rows.Items.IndexOf(check));
                 else
                 {
                     check.IsChecked = ignore;
                     check.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                 }
             }
             catch (Exception ex)
             {
                 failure = ex;
                 timer.Stop();
                 menu.GetType().GetField("Working", Flags)!.SetValue(menu, false);
                 menu.Close();
             }
         };
         timer.Start();
         try { Call(type, "EditCollection", launcher, owner, collection); }
         finally { timer.Stop(); }
         if (failure is not null) throw failure;
         Require(completed == repeats, $"{completed} actual collection editor toggles repainted {view} and preserved selection");
         if (details)
         {
             Call(type, "CloseDetails", launcher);
             type.GetMethod("Render", Flags, null, [typeof(bool)], null)!.Invoke(launcher, [false]);
             // RefreshCovers keeps the old tile visible until the replacement is ready.
             var expectedCover = assets.BoxImage(ignore ? poster : wrapped, 600)!;
             bool HasCurrentCover() => Call(row.GetType(), "ArtworkElement", row, index) is FrameworkElement tile &&
                 HasCoverTexture(tile, expectedCover);
             var refresh = System.Diagnostics.Stopwatch.StartNew();
             while (!HasCurrentCover() && refresh.Elapsed < TimeSpan.FromSeconds(2))
             {
                 var frame = new DispatcherFrame();
                 var tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
                 tick.Tick += (_, _) => { tick.Stop(); frame.Continue = false; };
                 tick.Start();
                 Dispatcher.PushFrame(frame);
             }
             Require(HasCurrentCover(),
                 "Returning from details draws the current overlay state on the member carousel");
         }
     }
     Console.WriteLine($"Overlay toggles finished in {all.Elapsed.TotalSeconds:F2}s; slowest observed completion {longestToggle.TotalMilliseconds:F0}ms");
 }

 static bool HasCoverTexture(DependencyObject node, BitmapSource expected)
 {
     if (node is System.Windows.Controls.Image { Source: BitmapSource image } && MatchesBitmap(image)) return true;
     if (node is System.Windows.Controls.Border border && MatchesBrush(border.Background)) return true;
     if (node is System.Windows.Controls.Viewport3D viewport)
         return viewport.Children.OfType<ModelVisual3D>().Any(MatchesVisual);
     return Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(node))
         .Any(index => HasCoverTexture(VisualTreeHelper.GetChild(node, index), expected));

     bool MatchesVisual(ModelVisual3D model) => MatchesModel(model.Content) || model.Children.OfType<ModelVisual3D>().Any(MatchesVisual);
     bool MatchesModel(Model3D? model) => model switch
     {
         Model3DGroup group => group.Children.Any(MatchesModel),
         GeometryModel3D geometry => MatchesMaterial(geometry.Material),
         _ => false
     };
     bool MatchesMaterial(Material? material) => material switch
     {
         MaterialGroup group => group.Children.Any(MatchesMaterial),
         DiffuseMaterial diffuse => MatchesBrush(diffuse.Brush),
         _ => false
     };
     bool MatchesBrush(Brush? brush) => brush switch
     {
         ImageBrush { ImageSource: BitmapSource image } => MatchesBitmap(image),
         DrawingBrush drawing => MatchesDrawing(drawing.Drawing),
         _ => false
     };
     bool MatchesDrawing(Drawing? drawing) => drawing switch
     {
         DrawingGroup group => group.Children.Any(MatchesDrawing),
         GeometryDrawing geometry => MatchesBrush(geometry.Brush),
         ImageDrawing { ImageSource: BitmapSource image } => MatchesBitmap(image),
         _ => false
     };
     bool MatchesBitmap(BitmapSource source) => ReferenceEquals(source, expected) ||
         source.PixelWidth == expected.PixelWidth && source.PixelHeight == expected.PixelHeight &&
         Pixels(source).AsSpan().SequenceEqual(Pixels(expected));
     static byte[] Pixels(BitmapSource source)
     {
         var pixels = new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);
         var stride = pixels.PixelWidth * 4;
         var result = new byte[stride * pixels.PixelHeight];
         pixels.CopyPixels(result, stride, 0);
         return result;
     }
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
 static void CheckConsoleShellColors(BitmapSource cover)
 {
     foreach (var (platform, color) in new[] { ("ds", Color.FromRgb(48,48,51)), ("3ds", Colors.White),
         ("wii", Colors.White), ("wiiu", Colors.White) })
     {
         var visual = Call(T("Presentation.GameCase"), "Create", null, platform, cover, null, .22, false,
             0, false, false, platform, null, false, null, null, false, default(SpineAlignment), false, 0, true)!;
         var frame = (System.Windows.Controls.Grid)visual.GetType().GetProperty("Element")!.GetValue(visual)!;
         var view = (System.Windows.Controls.Viewport3D)frame.Children[0];
         var model = (Model3DGroup)((Model3DGroup)((ModelVisual3D)view.Children[1]).Content).Children[0];
         Require(model.Children.Skip(1).Take(3).Cast<GeometryModel3D>().All(face =>
         {
             var diffuse = face.Material is MaterialGroup group ? group.Children.OfType<DiffuseMaterial>().Single() : (DiffuseMaterial)face.Material;
             return diffuse.Brush is SolidColorBrush solid && solid.Color == color;
         }), $"{platform} uses its default color on the right, top and bottom faces");
     }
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
     var ds = Render("ds", metadata);
     var threeDs = Render("3ds", metadata);
     Require(ds != threeDs && ds != Render("default", metadata) && threeDs != Render("default", metadata) &&
         Pixel(ds, 300, 450) == Colors.RoyalBlue && Pixel(threeDs, 300, 450) == Colors.RoyalBlue,
         "DS and 3DS use their own cover overlays and fill the artwork opening");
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
     var perfectDark = game with { Key = "fixture:6", Name = "Perfect Dark" };
     Game[] gameCubeGames = [launchExclusive, dayOnePort, unmatched];
     var gameCubeLibrary = library with { Collections = [new SteamCollection("gamecube", "GameCube", gameCubeGames),
         new SteamCollection("n64", "Nintendo 64", [n64Exclusive, n64Port, perfectDark])] };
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
               <Game><DatabaseID>6</DatabaseID><Name>Fixture N64 Exclusive</Name><Platform>Nintendo Switch</Platform></Game>
               <Game><DatabaseID>7</DatabaseID><Name>Army Men: Sarge's Heroes</Name><Platform>Nintendo 64</Platform><ReleaseDate>1999-09-29</ReleaseDate></Game>
               <Game><DatabaseID>8</DatabaseID><Name>Army Men: Sarge's Heroes</Name><Platform>Sony Playstation</Platform><ReleaseDate>2000-01-31</ReleaseDate></Game>
               <Game><DatabaseID>9</DatabaseID><Name>Perfect Dark</Name><Platform>Nintendo 64</Platform><ReleaseDate>2000-05-22</ReleaseDate></Game>
               <Game><DatabaseID>10</DatabaseID><Name>Perfect Dark</Name><Platform>Nintendo Game Boy Color</Platform><ReleaseDate>2000-08-28</ReleaseDate></Game>
               <Game><DatabaseID>11</DatabaseID><Name>Perfect Dark</Name><Platform>Microsoft Xbox 360</Platform><ReleaseDate>2010-03-17</ReleaseDate></Game>
             </LaunchBox>
             """);
     var catalogType = T("Presentation.LaunchBoxMedia");
     object LoadCatalog()
     {
         var catalog = Activator.CreateInstance(catalogType, settings, log, CancellationToken.None)!;
         ((Task)Call(catalogType, "Prepare", catalog, new Game[] { launchExclusive, dayOnePort, unmatched, n64Exclusive, n64Port, perfectDark },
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
         Pixel(gameCubeTheme.Get(perfectDark).Cover!, 595, 5) == Pixel(n64Corner, 595, 5) &&
         Pixel(n64PortCover, 595, 5) != Pixel(n64Corner, 595, 5) &&
         Pixel(n64ExclusiveCover, 300, 825) == Pixel(n64PortCover, 300, 825),
         "The N64 Only For corner survives modern reissues and separate games while excluding original-era ports");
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
             Math.Abs(top.Y + metadata.ActualHeight + (xmb ? 22 : 18) - Origin(buttons).Y) < 2,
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

 static void CheckXmbSelectionOutline(ThemeAssets assets, Game game)
 {
     var menu = new XmbMenu();
     var games = Enumerable.Range(0, 3).Select(i => game with { Key = $"outline:{i}" }).ToArray();
     var views = (Dictionary<int, FrameworkElement>)typeof(XmbMenu).GetField("gameViews", Flags)!.GetValue(menu)!;
     menu.Update(assets, [], games, 0, 1, null, null, false);
     var formerSelection = (Border)views[1];
     Require(formerSelection.BorderThickness.Left == 2 &&
         ((Border)views[0]).BorderThickness.Left == 0 && ((Border)views[2]).BorderThickness.Left == 0,
         "Only the selected flat cover in an XMB column has an outline");
     menu.Update(assets, [], games, 0, 2, null, null, true);
     Require(ReferenceEquals(views[1], formerSelection) && formerSelection.BorderThickness.Left == 0 &&
         ((Border)views[2]).BorderThickness.Left == 2, "Reused XMB covers lose the outline when selection moves");
 }

 static void CheckXmbMediaPlacement(Settings settings, SteamLibrary library, Game game)
 {
     var type = typeof(XmbMenu);
     var fixture = game with { Key = "xmb:media", Name = "Featured game" };
     var log = new LauncherLog(Path.Combine(settings.BaseDirectory, "xmb-media.log"));
     var window = new Window { Width = 1000, Height = 600, ShowActivated = false, ShowInTaskbar = false };
     window.Show();
     try
     {
         foreach (var (platform, cartridge) in new[] { ("Nintendo Switch 2", true), ("Game Boy Advance", true), ("Xbox 360", false) })
         {
             var collection = new SteamCollection(platform, platform, [fixture]);
             var artwork = new ThemeAssets(settings, library with { Collections = [collection] }, log);
             var menu = new XmbMenu();
             type.GetProperty("ShowFeaturedMedia", Flags)!.SetValue(menu, true);
             window.Content = menu;
             menu.Update(artwork, [collection], [fixture], 0, 0, null, null, false);
             window.UpdateLayout();
             window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
             var stage = (Canvas)type.GetField("stage", Flags)!.GetValue(menu)!;
             var mediaLayer = (Canvas)type.GetField("games", Flags)!.GetValue(menu)!;
             mediaLayer.Width = stage.Width;
             mediaLayer.Height = stage.Height;
             window.UpdateLayout();
             var title = (TextBlock)type.GetField("title", Flags)!.GetValue(menu)!;
             var titleCenter = title.TranslatePoint(new Point(0, title.ActualHeight / 2), stage).Y;
             var frame = (Border)Call(type, "ArtworkElement", menu, 0)!;
             var visual = Call(type, "FeaturedMedia", menu, 0)!;
             Require((bool)visual.GetType().GetProperty("IsDisc", Flags)!.GetValue(visual)! == !cartridge,
                 $"XMB uses the physical media type for {platform}");
             Require(frame.RenderTransform is ScaleTransform scale && scale.ScaleX == (cartridge ? 2.25 : 1.5) && scale.ScaleX == scale.ScaleY,
                 cartridge ? $"{platform} cartridges get a 50% selected-size increase" : $"{platform} discs retain their selected size");

             var snapshot = new RenderTargetBitmap(1920, 1080, 96, 96, PixelFormats.Pbgra32);
             snapshot.Render(mediaLayer);
             const int height = 500, top = 285, width = 360;
             var pixels = new byte[width * height * 4];
             snapshot.CopyPixels(new Int32Rect(280, top, width, height), pixels, width * 4, 0);
             var first = height;
             var last = -1;
             var right = -1;
             for (var y = 0; y < height; y++)
             for (var x = 0; x < width; x++)
             {
                 if (pixels[(y * width + x) * 4 + 3] < 128) continue;
                 first = Math.Min(first, y);
                 last = y;
                 right = Math.Max(right, x);
             }
             var pixelCenter = top + (first + last + 1) / 2d;
             Require(first < last && Math.Abs(pixelCenter - titleCenter) <= 5,
                 $"{platform} visible pixels line up with the title (offset {pixelCenter - titleCenter:0.0} px)");
             Require(280 + right < title.TranslatePoint(new Point(), stage).X, $"{platform} artwork leaves room for the title");
         }
     }
     finally { window.Close(); }
 }

 static void CheckPackagedArtworkOverrides(ThemeAssets theme)
 {
     var artwork = T("Presentation.PackagedArtwork");
     var overrides = (string)artwork.GetProperty("Overrides", Flags)!.GetValue(null)!;
     var name = "Override Smoke " + Guid.NewGuid().ToString("N");
     var collection = new SteamCollection(name, name, []);
     var cover = Path.Combine(overrides, "Collection Covers", name + ".png");
     var overlay = Path.Combine(overrides, "overlays", "Game Covers", name + ".png");
     var sprite = Path.Combine(overrides, "Workbench", name + ".png");
     try
     {
         foreach (var path in new[] { cover, overlay, sprite })
         {
             Directory.CreateDirectory(Path.GetDirectoryName(path)!);
             Pattern(path, Colors.LimeGreen, 48);
         }
         Require(theme.CollectionCover(collection) == cover, "A collection PNG can be supplied in the override folder");
         var overlayType = T("Presentation.CoverOverlays");
         var renderer = Activator.CreateInstance(overlayType, Flags, null,
             [Path.Combine(overrides, "unused"), overrides, new LauncherLog(Path.Combine(overrides, "unused.log"))], null);
         Require((string)Call(overlayType, "TemplatePath", renderer, name)! == overlay,
             "The overlay renderer resolves a replacement PNG before the default");
         Require(Call(artwork, "Image", null, Path.Combine("Workbench", name + ".png")) is BitmapSource { PixelHeight: 48 },
             "An override PNG is decoded directly from disk");
     }
     finally
     {
         foreach (var path in new[] { cover, overlay, sprite }) File.Delete(path);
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

     var launcher = new LauncherWindow(settings, new LauncherLog(Path.Combine(settings.BaseDirectory, "artwork-save.log")));
     var launcherType = typeof(LauncherWindow);
     launcherType.GetField("library", Flags)!.SetValue(launcher, snapshot);
     try
     {
         Require(!(bool)Call(launcherType, "CanApplyMatchedArtwork", launcher, game, 7u, SteamArtworkSlot.Poster, 0)! &&
             (bool)Call(launcherType, "CanApplyMatchedArtwork", launcher, game, 7u, SteamArtworkSlot.Wide, 0)!,
             "A saved poster blocks automatic writes after restart while unpicked artwork slots remain available to matching");
         var different = (Task<bool>)Call(launcherType, "WaitForSteamArtwork", null, user, game, SteamArtworkSlot.Poster, picked, CancellationToken.None)!;
         Require(!different.GetAwaiter().GetResult(), "A Steam acknowledgment cannot verify a poster with different bytes");
         File.Copy(picked, live, overwrite: true);
         var matching = (Task<bool>)Call(launcherType, "WaitForSteamArtwork", null, user, game, SteamArtworkSlot.Poster, picked, CancellationToken.None)!;
         Require(matching.GetAwaiter().GetResult(), "Manual poster verification reads the accepted image from the live Steam grid");
     }
     finally
     {
         launcherType.GetField("ExitResident", Flags)!.SetValue(launcher, true);
         launcher.Close();
     }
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
         Route(true, SteamArtworkSlot.Hero).Contains("types=static,animated&mimes=image/png,image/jpeg,image/webp&") &&
         Route(false, SteamArtworkSlot.Poster).Contains("types=static,animated") &&
         Route(false, SteamArtworkSlot.Wide).Contains("types=static,animated") &&
         Route(true, SteamArtworkSlot.Square).StartsWith("grids/steam/123?dimensions=512x512,1024x1024&types=static&") &&
         (bool)Call(api, "IsCoverAspect", null, SteamArtworkSlot.Square, 512, 512)! &&
         !(bool)Call(api, "IsCoverAspect", null, SteamArtworkSlot.Square, 600, 900)! &&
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

 static void CheckAnimatedArtwork(Settings settings, Game game, SteamLibrary library)
 {
     var portrait = Convert.FromBase64String("UklGRoQAAABXRUJQVlA4WAoAAAACAAAACwAADwAAQU5JTQYAAAD/////AABBTk1GKAAAAAAAAAAAAAsAAA8AAPQBAAJWUDhMDwAAAC8LwAMABxD1j/4HIqL/AQBBTk1GKAAAAAAAAAAAAAsAAA8AAPQBAABWUDhMDwAAAC8LwAMABxDR//4HIqL/AQA=");
     var landscape = Convert.FromBase64String("UklGRoQAAABXRUJQVlA4WAoAAAACAAAADwAACwAAQU5JTQYAAAD/////AABBTk1GKAAAAAAAAAAAAA8AAAsAAPQBAAJWUDhMDwAAAC8PwAIABxD1j/4HIqL/AQBBTk1GKAAAAAAAAAAAAA8AAAsAAPQBAABWUDhMDwAAAC8PwAIABxDR//4HIqL/AQA=");
     var api = T("Presentation.SteamGridDb");
     var animated = T("Presentation.AnimatedArtwork");
     var url = "https://cdn2.steamgriddb.com/fixture.webp";
     using var transport = new ArtworkTransport();
     using var client = new HttpClient(transport);
     var connection = Activator.CreateInstance(api, Flags, null, ["fixture", client], null)!;
     BitmapSource Download(SteamArtworkSlot slot, byte[] bytes, int width, int height)
     {
         transport.Fetch = _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
         var cover = Activator.CreateInstance(T("Presentation.SteamGridDb+Cover"), url, null, width, height, null)!;
         var task = (Task)Call(api, "DownloadCover", connection, cover, slot, CancellationToken.None)!;
         task.GetAwaiter().GetResult();
         var result = task.GetType().GetProperty("Result")!.GetValue(task)!;
         Require(Equals(result.GetType().GetProperty("Format")!.GetValue(result), "webp") &&
             ((byte[])result.GetType().GetProperty("Bytes")!.GetValue(result)!).SequenceEqual(bytes), $"Animated {slot} downloads preserve every original WebP frame");
         return (BitmapSource)result.GetType().GetProperty("Preview")!.GetValue(result)!;
     }
     var poster = Download(SteamArtworkSlot.Poster, portrait, 12, 16);
     var hero = Download(SteamArtworkSlot.Hero, landscape, 16, 12);
     Download(SteamArtworkSlot.Wide, landscape, 16, 12);
     var largePoster = new byte[(33 * 1024 * 1024) + portrait.Length + 8];
     portrait.CopyTo(largePoster, 0);
     System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(largePoster.AsSpan(4), largePoster.Length - 8);
     "JUNK"u8.CopyTo(largePoster.AsSpan(portrait.Length));
     System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(largePoster.AsSpan(portrait.Length + 4), 33 * 1024 * 1024);
     var largePreview = Download(SteamArtworkSlot.Poster, largePoster, 12, 16);
     Require((bool)Call(animated, "HasAnimation", null, largePreview)!,
         "SteamGridDB WebP files over 32 MB retain animation");
     transport.Fetch = _ =>
     {
         var content = new ByteArrayContent(portrait);
         content.Headers.ContentLength = (64 * 1024 * 1024) + 1;
         return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
     };
     var oversized = Activator.CreateInstance(T("Presentation.SteamGridDb+Cover"), url, null, 12, 16, null)!;
     try
     {
         ((Task)Call(api, "DownloadCover", connection, oversized, SteamArtworkSlot.Poster, CancellationToken.None)!).GetAwaiter().GetResult();
         throw new InvalidOperationException("An oversized SteamGridDB download was accepted.");
     }
     catch (IOException ex) when (ex.Message.Contains("64 MB", StringComparison.Ordinal))
     {
         Require(true, "Downloads above 64 MB report the WebP limit");
     }
     var posters = T("Presentation.SteamPosters");
     var root = (string)Call(posters, "LocalRoot", null, settings)!;
     const string account = "43";
     var pickedStem = (string)Call(posters, "PickedStem", null, root, account, game, SteamArtworkSlot.Poster)!;
     var oldCover = pickedStem + ".webp";
     Directory.CreateDirectory(Path.GetDirectoryName(oldCover)!);
     File.WriteAllBytes(oldCover, portrait);
     var directory = Path.Combine(root, "acquired");
     Directory.CreateDirectory(directory);
     var newCover = Path.Combine(directory, new string('B', 64) + ".webp");
     File.WriteAllBytes(newCover, portrait);
     using (File.Open(oldCover, FileMode.Open, FileAccess.Read, FileShare.Read))
     {
         var save = (Task)Call(typeof(LauncherWindow), "RememberPickedArtwork", null,
             root, account, game, SteamArtworkSlot.Poster, newCover, CancellationToken.None)!;
         save.GetAwaiter().GetResult();
         var picked = (string)Call(posters, "FindPickedForAccount", null, root, account, game, SteamArtworkSlot.Poster)!;
         Require(picked == newCover && (bool)Call(animated, "IsAnimatedFile", null, picked)!,
             "An animated cover can be replaced and reopened while the old file is locked by a reader");
     }
     var path = Path.Combine(settings.BaseDirectory, "steam-renamed-animation.png");
     File.WriteAllBytes(path, landscape);
     var wide = ThemeAssets.Image(path, 16)!;
     Require((bool)Call(animated, "HasAnimation", null, wide)!, "WebP payloads saved with Steam's PNG extension retain animation");

     var theme = new ThemeAssets(settings, library, new LauncherLog(Path.Combine(settings.BaseDirectory, "animated-art.log")));
     Call(typeof(ThemeAssets), "RememberSteamArtwork", theme, game, SteamArtworkSlot.Wide, path);
     var posterPath = Path.Combine(settings.BaseDirectory, "animated-cover.webp");
     File.WriteAllBytes(posterPath, portrait);
     Call(typeof(ThemeAssets), "RememberSteamArtwork", theme, game, SteamArtworkSlot.Poster, posterPath);
     typeof(ThemeAssets).GetField("CoverOverlaysEnabled", Flags)!.SetValue(theme, false);
     Require(Equals(Call(typeof(ThemeAssets), "CoverArt", theme, game), posterPath), "Animated covers respect the automatic overlay toggle");
     typeof(ThemeAssets).GetField("CoverOverlaysEnabled", Flags)!.SetValue(theme, true);
     var framedPath = (string)Call(typeof(ThemeAssets), "CoverArt", theme, game)!;
     var framed = theme.BoxImage(framedPath, 300)!;
     Require(framedPath != posterPath && (bool)Call(animated, "HasAnimation", null, framed)!,
         "The normal cover resolver registers animation for the composed cover");
     var animatedOverlay = (Image)Call(animated, "View", null, framed, Stretch.Uniform)!;
     var box = Call(T("Presentation.GameCase"), "Create", null, game.Name, framed, null, 0d, false, 0, false,
         false, "ps5", null, false, null, null, false, default(SpineAlignment), false, 0, false)!;
     var disc = Call(T("Presentation.CartridgeVisual"), "Create", null, game, theme, new[] { new SteamCollection("ps5", "PS5", [game]) })!;
     FrameworkElement Element(object visual) => (FrameworkElement)visual.GetType().GetProperty("Element")!.GetValue(visual)!;
     var heroImage = (Image)Call(animated, "View", null, hero, Stretch.Uniform)!;
     const int frameHeader = 44;
     var repeated = new byte[frameHeader + (portrait.Length - frameHeader) * 8];
     portrait.AsSpan(0, frameHeader).CopyTo(repeated);
     for (var i = frameHeader; i < repeated.Length; i += portrait.Length - frameHeader)
         portrait.AsSpan(frameHeader).CopyTo(repeated.AsSpan(i));
     System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(repeated.AsSpan(4), repeated.Length - 8);
     Func<Stream> openLongCover = () => new MemoryStream(repeated, writable: false);
     using var longCoverInput = openLongCover();
     var longCover = (BitmapSource)Call(animated, "DecodePreview", null, longCoverInput, 12, 16, openLongCover, 4096)!;
     var streamedImage = (Image)Call(animated, "View", null, longCover, Stretch.Uniform)!;
     var panel = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Children = { heroImage, Element(box), Element(disc), animatedOverlay, streamedImage } };
     var window = new Window { Width = 720, Height = 320, Content = panel };
     window.Show();
     window.Activate();
     var dispatcher = window.Dispatcher;
     var frame = new DispatcherFrame();
     var check = dispatcher.InvokeAsync(async () =>
     {
         ImageBrush[] Textures(FrameworkElement element) => Visuals(element).OfType<Viewport3D>().SelectMany(view =>
             view.Children.OfType<ModelVisual3D>().SelectMany(model => (IEnumerable<ImageBrush>)Call(animated, "ImageBrushes", null, model.Content)!)).ToArray();
         var boxTextures = Textures(Element(box));
         var discTextures = Textures(Element(disc));
         var firstBox = boxTextures.Select(brush => brush.ImageSource).ToArray();
         var firstDisc = discTextures.Select(brush => brush.ImageSource).ToArray();
         bool Changed(ImageBrush[] brushes, ImageSource[] first) => brushes.Where((brush, index) => !ReferenceEquals(brush.ImageSource, first[index])).Any();
         var playback = false;
         for (var attempt = 0; attempt < 80 && !playback; attempt++)
         {
             await Task.Delay(30);
             playback = !ReferenceEquals(heroImage.Source, hero) && Changed(boxTextures, firstBox) && Changed(discTextures, firstDisc);
         }
         Require(playback, "Hero previews, 3D covers and printed disc artwork advance to another animation frame");
         for (var attempt = 0; attempt < 80 && ReferenceEquals(streamedImage.Source, longCover); attempt++)
             await Task.Delay(30);
         Require(streamedImage.Source is BitmapSource liveCover && !ReferenceEquals(liveCover, longCover) &&
             liveCover.PixelWidth == longCover.PixelWidth && liveCover.PixelHeight == longCover.PixelHeight,
             "A loop larger than the cache budget retains the still cover's pixel dimensions during animation");
         Color Sample(BitmapSource bitmap, double x, double y)
         {
             var pixels = bitmap.Format == PixelFormats.Bgra32 ? bitmap : new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
             var sample = new byte[4];
             pixels.CopyPixels(new Int32Rect((int)(x * bitmap.PixelWidth), (int)(y * bitmap.PixelHeight), 1, 1), sample, 4, 0);
             return Color.FromArgb(sample[3], sample[2], sample[1], sample[0]);
         }
         BitmapSource? overlaidFrame = null;
         for (var attempt = 0; attempt < 85 && overlaidFrame is null; attempt++)
         {
             if (animatedOverlay.Source is BitmapSource raster && Sample(raster, .5, .5).B > 150) overlaidFrame = raster;
             else await Task.Delay(30);
         }
         var fixedPixels = 0;
         if (overlaidFrame is not null)
         {
             for (var y = 1; y < 20; y++)
             for (var x = 1; x < 20; x++)
             {
                 var first = Sample(framed, x / 20d, y / 20d);
                 var next = Sample(overlaidFrame, x / 20d, y / 20d);
                 if (first.A > 240 && next.A > 240 && Math.Abs(first.R - next.R) < 8 &&
                     Math.Abs(first.G - next.G) < 8 && Math.Abs(first.B - next.B) < 8) fixedPixels++;
             }
         }
         Require(overlaidFrame is not null && Sample(framed, .5, .5).R > 150 && fixedPixels > 8 &&
             Math.Abs(overlaidFrame.PixelWidth / (double)overlaidFrame.PixelHeight - framed.PixelWidth / (double)framed.PixelHeight) < .01,
             "The artwork animates inside the existing cover crop while the printed overlay stays fixed");
         heroImage.Visibility = Visibility.Collapsed;
         Require(ReferenceEquals(heroImage.Source, hero), "Hidden artwork stops playback and restores its still frame");

         var encodedStill = new PngBitmapEncoder();
         encodedStill.Frames.Add(BitmapFrame.Create(poster));
         using var stillStream = new MemoryStream();
         encodedStill.Save(stillStream);
         var still = stillStream.ToArray();
         var requested = new System.Collections.Concurrent.ConcurrentBag<string>();
         transport.Fetch = uri =>
         {
             var path = uri.AbsolutePath;
             requested.Add(path);
             var bytes = path switch
             {
                 "/small-animation.webp" or "/missing-preview.webp" or "/still-preview.webp" => portrait,
                 "/still-preview.png" or "/unavailable-animation.png" => still,
                 _ => null
             };
             return Task.FromResult(bytes is null ? new HttpResponseMessage(HttpStatusCode.NotFound)
                 : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
         };

         var grid = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
         window.Content = grid;
         var cards = new[]
         {
             AddCard("/unused-full.webp", "/small-animation.webp"),
             AddCard("/missing-preview.webp", "/gone.webp"),
             AddCard("/still-preview.webp", "/still-preview.png"),
             AddCard("/unavailable-animation.webp", "/unavailable-animation.png")
         };
         await Task.WhenAll(cards.Select(card => card.Load));
         Require(cards.All(card => card.Placeholder.Visibility == Visibility.Collapsed), "Animated grid tiles show either the available preview or recovered artwork");
         Require(!requested.Contains("/unused-full.webp") && requested.Contains("/missing-preview.webp") && requested.Contains("/still-preview.webp"),
             "Grid tiles use animated thumbnails directly and request full artwork only when the thumbnail lacks animation");
         bool IsBlue(Image image)
         {
             if (image.Source is not BitmapSource bitmap || bitmap.Format != PixelFormats.Pbgra32) return false;
             var pixel = new byte[4];
             bitmap.CopyPixels(new Int32Rect(2, 2, 1, 1), pixel, 4, 0);
             return pixel[0] > pixel[2];
         }
         var animatedCards = new HashSet<Image>();
         for (var attempt = 0; attempt < 80 && animatedCards.Count < 3; attempt++)
         {
             await Task.Delay(30);
             foreach (var card in cards.Take(3)) if (IsBlue(card.Image)) animatedCards.Add(card.Image);
         }
         Require(animatedCards.Count == 3, "Animated grid tiles visibly advance when the thumbnail is animated, missing, or a still image");
         Require(cards[3].Image.Source is not null && !IsBlue(cards[3].Image), "A working still preview survives a failed animation download");

         (Image Image, TextBlock Placeholder, Task Load) AddCard(string full, string thumb)
         {
             var cover = Activator.CreateInstance(T("Presentation.SteamGridDb+Cover"),
                 "https://cdn2.steamgriddb.com" + full, "https://cdn2.steamgriddb.com" + thumb, 12, 16, null)!;
             var image = new Image();
             var placeholder = new TextBlock { Text = "Loading…" };
             grid.Children.Add(new Grid { Children = { image, placeholder } });
             var load = (Task)Call(T("Presentation.SteamGridDbPicker"), "LoadThumbnail", null,
                 connection, cover, image, placeholder, CancellationToken.None)!;
             return (image, placeholder, load);
         }
     }).Task.Unwrap();
     _ = check.ContinueWith(_ => dispatcher.BeginInvoke(new Action(() => frame.Continue = false)));
     Dispatcher.PushFrame(frame);
     window.Close();
     check.GetAwaiter().GetResult();

     static IEnumerable<DependencyObject> Visuals(DependencyObject root)
     {
         yield return root;
         for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
             foreach (var item in Visuals(VisualTreeHelper.GetChild(root, i))) yield return item;
     }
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
