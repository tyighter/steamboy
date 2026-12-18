using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using FakeSteam;
using FakeSteam.Steam;
using FakeSteam.Presentation;
class Check {
 const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
 [STAThread]static void Main(string[] args){
  var badgeCheck=args is ["--badge-release-check"] or ["--badge-restart-check"];
  var mediaSettingsOnly = args is ["--media-settings"];
  var workbenchOnly = args is ["--workbench-only"];
  var xmbWorkbenchOnly = args is ["--xmb-workbench"];
  var coverMotionOnly = args is ["--cover-motion"];
  var titleClearanceOnly = args is ["--title-clearance"];
  var appearanceOnly = args is ["--appearance-only"];
  var detailsBackOnly = args is ["--details-back"];
  var matchGalleryOnly = args is ["--match-gallery"];
  var selectorInputOnly = args is ["--selector-input"];
  var restart=args is ["--badge-restart-check"];
  var root=Path.GetFullPath(badgeCheck?".build/badge-release-fullscreen":coverMotionOnly?".build/details-cover-motion":titleClearanceOnly?".build/details-title-clearance":".build/details-buttons-runtime");Directory.CreateDirectory(root);File.WriteAllText(Path.Combine(root,"theme.json"),"\"standard\"");File.WriteAllText(Path.Combine(root,"home-trailers.json"),"false");
  if(badgeCheck)File.WriteAllText(Path.Combine(root,"automatic-cover-overlays.json"),"true");
  if(badgeCheck&&!restart)File.WriteAllText(Path.Combine(root,"n64-cover-badges.json"),"{}");
  if(!badgeCheck)File.WriteAllText(Path.Combine(root,"effect-strength.json"),"{\"DiscBaseline\":2}");
  File.WriteAllText(Path.Combine(root,"media-selections.json"),"{}");
  foreach(var name in new[]{"launchbox-catalog.zip","launchbox-metadata.json","launchbox-media.json","launchbox-matches.json"})File.Copy(Path.GetFullPath("library-data/runtime/"+name),Path.Combine(root,name),true);
  var app=new Application();var settings=Settings.Load(Path.Combine(root,"launcher.json")) with{Input="keyboard",AnimateWallpaper=badgeCheck,ThemePath=Path.GetFullPath("assets/SteamTheme")};
  if(badgeCheck)app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/SteamBoy;component/Presentation/ToggleSwitches.xaml",UriKind.Relative)});
  var window=new LauncherWindow(settings,new LauncherLog(Path.Combine(root,"test.log")));
  window.GetType().GetEvent("StartupReady",Flags)!.GetAddMethod(true)!.Invoke(window,new object[]{new EventHandler(async(_,_)=>{
   try{
    if (args is ["--theme-menus"])
    {
     await CheckThemeMenus(window, root);
     return;
    }
    if (args is ["--theme-pages"])
    {
     await CheckThemePages(window, root);
     return;
    }
    Invoke(window,"TakeForeground");window.Width=1920;window.Height=1080;
    if(titleClearanceOnly){await CheckTitleClearance(window);return;}
    if(coverMotionOnly){await CheckCoverMotion(window,root);return;}
    if(badgeCheck){await CheckBadgeRelease(window,restart);return;}
    if (selectorInputOnly)
    {
     Invoke(window, "ResetToHome");
     window.GetType().GetField("recentIndex", Flags)!.SetValue(window, 0);
     Invoke(window, "Render", false);
     var input = window.GetType().GetMethod("ExecuteInput", Flags)!;
     var next = Enum.Parse(input.GetParameters()[0].ParameterType, "Next");
     input.Invoke(window, [next, true, false]);
     Require((int)Field(window, "recentIndex") == 1, "One controller direction advances the Standard selector one cover");
     input.Invoke(window, [next, false, false]);
     Require((int)Field(window, "recentIndex") == 1, "The matching keyboard event does not move the Standard selector again");
     input.Invoke(window, [next, true, false]);
     Require((int)Field(window, "recentIndex") == 2, "A second physical tap advances the selector one more cover");
     Invoke(window, "OpenGameDetails");
     var details = (FrameworkElement)Field(window, "DetailsPanel");
     var transition = window.GetType().GetProperty("CoverTransitionActive", Flags)!;
     bool DetailsReady() => details.IsVisible && (bool)transition.GetValue(window)! == false;
     for (var attempt = 0; attempt < 80 && !DetailsReady(); attempt++) await Task.Delay(30);
     Require(DetailsReady(), "The details cover transition finishes before input is tested");
     await Task.Delay(170);
     input.Invoke(window, [next, true, false]);
     Require(Field(window, "detailFocus").ToString() == "Controller", "One Right press from Play selects Controller in Details");
     input.Invoke(window, [next, false, false]);
     Require(Field(window, "detailFocus").ToString() == "Controller", "The matching keyboard event advances Details only once");
     return;
    }
    var library=(SteamLibrary)Field(window,"library");var game=library.Collections.First(c=>c.Name.Equals("Gamecube",StringComparison.OrdinalIgnoreCase)).Games.First(g=>g.IsShortcut);
    if (detailsBackOnly) { await CheckDetailsBack(window, game); return; }
    if (matchGalleryOnly) { CheckGalleryAfterMatch(window); return; }
    if (mediaSettingsOnly)
    {
      window.GetType().GetField("toolGame",Flags)!.SetValue(window,game);
      Invoke(window,"OpenGameDetails");
      await CheckCartridgeOverride(window,game,library,root);
      await CheckMatchKeyboardAndCache(window,game,root);
      return;
    }
    if (xmbWorkbenchOnly)
    {
     Invoke(window, "ApplyTheme", 2);
     window.GetType().GetField("toolGame", Flags)!.SetValue(window, game);
     Invoke(window, "OpenGameDetails");
    }
    else await CheckStandardAppearance(window,game,root,appearanceOnly);
    if (appearanceOnly) return;
    var workbenchCheck = window.Dispatcher.InvokeAsync(async () =>
    {
     Window? workbench = null;
     for (var attempt = 0; attempt < 150 && workbench is null; attempt++)
     {
      workbench = window.OwnedWindows.Cast<Window>().SingleOrDefault(dialog => dialog.Title.StartsWith("Asset workbench / "));
      if (workbench is null) await Task.Delay(30);
     }
     if (workbench is null) throw new Exception("Asset Workbench did not open.");
     try
     {
      var rows = (ListBox)Field(workbench,"Rows");
      string FirstRow() => rows.Items[0] switch
      {
       string caption => caption,
       ListBoxItem { Content: Button { Content: string caption } } => caption,
       _ => throw new InvalidOperationException("The Workbench row has no caption.")
      };
      Require(FirstRow().StartsWith("Choose front cover"),"Workbench opens on the Front tab");
      var previewHost = (Border)Field(workbench,"PreviewHost");
      var previewProgress = (ProgressBar)Field(workbench, "activityProgress");
      var detailPrimary = ((Button)Field(window, "DetailPlayButton")).Background;
      var detailSecondary = ((Button)Field(window, "DetailManageButton")).Background;
      bool Matches(Brush first, Brush second) => (first, second) switch
      {
       (SolidColorBrush a, SolidColorBrush b) => a.Color == b.Color,
       (LinearGradientBrush a, LinearGradientBrush b) => a.GradientStops.Select(stop => stop.Color)
           .SequenceEqual(b.GradientStops.Select(stop => stop.Color)),
       _ => false
      };
      var buttonRadius = xmbWorkbenchOnly ? 12 : 8;
      var tabs = Descendants(workbench).OfType<Button>().Where(button =>
          button.Content is string text && new[] { "Front", "Left spine", "Right side", "Top", "Disc and cartridge" }.Contains(text)).ToArray();
      Require(tabs.Length == 5 && Matches(tabs[0].Background, detailPrimary) &&
          tabs.Skip(1).All(tab => Matches(tab.Background, detailSecondary)) &&
          tabs[0].Template.FindName("Surface", tabs[0]) is Border surface && surface.CornerRadius.TopLeft == buttonRadius,
          "Workbench tabs use the active theme's details action colors and rounded surface");
      async Task WaitForPreview()
      {
       for (var attempt = 0; attempt < 150 && previewProgress.Visibility == Visibility.Visible; attempt++)
        await Task.Delay(30);
       Require(previewProgress.Visibility == Visibility.Collapsed, "Workbench finishes preparing the preview");
      }
      await WaitForPreview();
      Slider AngleSlider() => rows.Items.OfType<ListBoxItem>().Select(item => item.Content)
          .OfType<StackPanel>().SelectMany(panel => panel.Children.OfType<Slider>()).Single();
      var slider = AngleSlider();
      Require(!Descendants(previewHost).OfType<Slider>().Any(), "View angle is in the left controls");
      slider.Value = 35;
      Require(Descendants(previewHost).OfType<System.Windows.Shapes.Path>().Any(path=>path.Stroke?.Opacity==0),
          "The angled Workbench preview hides its selector outline");
      foreach (var (face, startAngle) in new[] { ("Left spine", 65d), ("Right side", -65d), ("Top", 65d) })
      {
       InvokeEnum(workbench,"Navigate","Details");
       Require(FirstRow() == "Choose image", $"{face} offers the shared Choose image control");
       var buttons = rows.Items.OfType<ListBoxItem>().Select(item => item.Content).OfType<StackPanel>()
           .SelectMany(panel => panel.Children.OfType<System.Windows.Controls.Grid>())
           .SelectMany(grid => grid.Children.OfType<Button>()).ToArray();
       Require(buttons.Select(System.Windows.Automation.AutomationProperties.GetName).SequenceEqual(
           ["Pan up", "Pan left", "Pan down", "Pan right", "Zoom out", "Zoom in", "Rotate clockwise"]),
           $"{face} uses the disc arrows and zoom buttons plus Rotate clockwise");
       var rotate = buttons[^1];
       Require(rotate.Content is Image { Width: 56, Height: 56 } && rotate.BorderThickness == new Thickness(0) &&
           (xmbWorkbenchOnly ? buttons.All(button => Matches(button.Background, detailSecondary) &&
               button.Content is Image { Source: BitmapSource glyph } && glyph.Format == PixelFormats.Bgra32)
               : Equals(rotate.Background, Brushes.Transparent)), $"{face} displays the supplied icons with the active button treatment");
       await WaitForPreview();
       var actions = rows.Items.OfType<ListBoxItem>().Select(item => item.Content).OfType<Button>().ToArray();
       Require(Matches(actions.Single(button => Equals(button.Content, "Choose image")).Background, detailSecondary) &&
           Matches(actions.Single(button => Equals(button.Content, "Save")).Background, detailPrimary),
           $"{face} uses the details secondary and primary action colors");
       if (face == "Right side")
           Shot(workbench, xmbWorkbenchOnly ? ".build/xmb-workbench-buttons.png" : ".build/standard-workbench-buttons.png");
       slider = AngleSlider();
       Require(slider.Value == startAngle && Descendants(previewHost).OfType<Viewport3D>().Any(),
           $"{face} opens in 3D with the edited face angled out at 65 degrees");
       var angleRow = rows.Items.OfType<ListBoxItem>().Single(row => row.Content is StackPanel panel && panel.Children.Contains(slider));
       for (var attempt = 0; attempt < 12 && rows.SelectedItem != angleRow; attempt++)
           InvokeEnum(workbench, "Navigate", "Down");
       Require(rows.SelectedItem == angleRow, $"D-pad Down reaches the {face} viewing angle");
       InvokeEnum(workbench, "Navigate", "Previous");
       Require(slider.Value == startAngle - 5, $"D-pad Left adjusts the {face} viewing angle from the left controls");
       rotate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
       await Task.Delay(100);
       await WaitForPreview();
      }
      InvokeEnum(workbench,"Navigate","Details");
      Require(FirstRow() == "Choose image", "Right shoulder opens the disc and cartridge tab");
      InvokeEnum(workbench,"Navigate","AddTrailer");
      Require(FirstRow() == "Choose image" && AngleSlider().Value == 65, "Left shoulder returns to the top-side tab");
     }
     finally { workbench.Close(); }
    },DispatcherPriority.ApplicationIdle).Task.Unwrap();
    await (Task)Invoke(window,"OpenAssetWorkbench",window,game)!;
    await workbenchCheck;
    if (workbenchOnly || xmbWorkbenchOnly) return;
    var gameMedia = Field(window,"gameMedia");
    var launchBox = gameMedia.GetType().GetProperty("LaunchBox")!.GetValue(gameMedia)!;
    await ((Task)Field(launchBox,"catalog")).WaitAsync(TimeSpan.FromSeconds(90));
    var screenshot=Path.Combine(root,"fixture-screenshot.png");
    var screenshotEncoder=new PngBitmapEncoder();
    screenshotEncoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(48,36,96,96,PixelFormats.Bgr32,null,new byte[48*36*4],48*4)));
    using(var file=File.Create(screenshot))screenshotEncoder.Save(file);
    settings.Games[game.Key]=new GameSettings{Screenshots=[screenshot]};
    window.GetType().GetField("toolGame",Flags)!.SetValue(window,game);Invoke(window,"OpenGameDetails");await Task.Delay(600);await window.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ContextIdle);
    var galleryImage=(Image)Field(window,"GalleryImage");
    for(var attempt=0;attempt<80&&galleryImage.Source is null;attempt++)await Task.Delay(50);
    Require(galleryImage.Source is BitmapSource{IsFrozen:true},"The details gallery displays the asynchronous screenshot");
    var screenshotFrame=(FrameworkElement)Field(window,"GalleryFrame");
    var screenshotSlot=(FrameworkElement)Field(window,"GallerySlot");
    var screenshotStage=(FrameworkElement)Field(window,"GalleryStage");
    window.UpdateLayout();
    Require(Math.Abs(screenshotFrame.ActualWidth-screenshotFrame.ActualHeight*4/3)<2&&
        screenshotFrame.ActualWidth<screenshotSlot.ActualWidth,
        "Inline frame hugs the 4:3 screenshot inside the wider slot");
    Invoke(window,"SetMediaExpanded",true,false);
    window.UpdateLayout();
    Require(Math.Abs(screenshotStage.ActualWidth-screenshotStage.ActualHeight*4/3)<2&&
        screenshotStage.ActualWidth<screenshotFrame.ActualWidth,
        "Expanded screenshot frame hugs the image while the controls keep their space");
    Invoke(window,"SetMediaExpanded",false,false);
    await CheckTrailerGallery(window,root);
    var cluster=(FrameworkElement)Field(window,"DetailActionCluster");var play=(FrameworkElement)Field(window,"DetailPlayButton");var manage=(FrameworkElement)Field(window,"DetailManageButton");var controller=(FrameworkElement)Field(window,"DetailControllerButton");
    void CheckActionPosition(string theme)
    {
     window.UpdateLayout();
     var left=play.TranslatePoint(new Point(),cluster);var middle=controller.TranslatePoint(new Point(),cluster);var right=manage.TranslatePoint(new Point(),cluster);
     Require(play.ActualWidth>manage.ActualWidth&&Math.Abs(left.Y-right.Y)<1&&
         Math.Abs(middle.X-left.X-play.ActualWidth-8)<1&&Math.Abs(right.X-middle.X-controller.ActualWidth-8)<1&&
         Math.Abs(controller.ActualWidth-controller.ActualHeight)<1&&Math.Abs(manage.ActualWidth-manage.ActualHeight)<1,
         theme+" places Controller between Play and Manage");
    }
    CheckActionPosition("Standard");
    var hero=(FrameworkElement)Field(window,"DetailsHero");
    var metadataPanel=(FrameworkElement)Field(window,"TitleBlock");
    var logo=(FrameworkElement)Field(window,"DetailLogo");
    var buttonsTop=cluster.TranslatePoint(new Point(),hero);
    var metadataBottom=metadataPanel.TranslatePoint(new Point(0,metadataPanel.ActualHeight),hero);
    var metadataTop=metadataPanel.TranslatePoint(new Point(),hero);
    var logoBottom=logo.TranslatePoint(new Point(0,logo.ActualHeight),hero);
    Require(Math.Abs(metadataBottom.X-buttonsTop.X)<1&&Math.Abs(buttonsTop.Y-metadataBottom.Y-8)<1&&
     Math.Abs(metadataTop.Y-logoBottom.Y-8)<1,"Standard stacks the logo and metadata directly above the buttons");
    InvokeEnum(window,"SetDetailFocus","Play");Action(window,"Next");Require(Field(window,"detailFocus").ToString()=="Controller","Right selects controller settings");
    Action(window,"Next");Require(Field(window,"detailFocus").ToString()=="Manage","Right from controller settings selects management");
    Action(window,"Previous");Require(Field(window,"detailFocus").ToString()=="Controller","Left from management selects controller settings");
    Action(window,"Next");
    Shot(window,".build/details-buttons.png");Action(window,"Play");Require((bool)Field(window,"managementOpen"),"A opens management popover");
    var list=(ListBox)Field(window,"ManagementItems");Require(list.Items.Cast<object>().Any(item=>item.GetType().GetProperty("Label")!.GetValue(item) as string=="Launch arguments"),"Shortcut management includes editable launch arguments");Shot(window,".build/details-management.png");
    Require(Descendants(list).OfType<System.Windows.Shapes.Path>().Count(icon=>icon.IsVisible && icon.Data is not null)>=list.Items.Count,"Management renders an icon on each row");
    Action(window,"Down");Require(list.SelectedIndex==1,"Down advances one action");
    Action(window,"Up");Require(list.SelectedIndex==0,"Up returns to the first action");
    Action(window,"Play");Require((string)Field(window,"managementPage")=="add","Add-to-collection submenu opens");
    window.UpdateLayout();
    Require(Descendants(list).OfType<System.Windows.Controls.Primitives.UniformGrid>().Any(grid=>grid.Columns==3) &&
        Descendants(list).OfType<Image>().Any(image=>image.Source is not null),"Add to collection displays covers in a three-column grid");Action(window,"Exit");list.SelectedIndex=1;Action(window,"Play");Require((string)Field(window,"managementPage")=="remove"&&list.Items.Count>0,"Remove lists current collection memberships");
    window.UpdateLayout();
    Require(Descendants(list).OfType<System.Windows.Controls.Primitives.UniformGrid>().Any(grid=>grid.Columns==3) &&
        Descendants(list).OfType<Image>().Any(image=>image.Source is not null),"Remove from collection displays a cover grid");Action(window,"Exit");Require(list.SelectedIndex==1,"Back returns to the parent row");list.SelectedIndex=2;Action(window,"Play");Require(list.Items.Count==6,"Image menu includes all six artwork types");
    window.UpdateLayout();
    var card=(Border)Field(window,"ManagementCard");var imageHeight=card.ActualHeight;var imageWidth=card.ActualWidth;
    var beforeTile=(ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0);
    var tileWidth=beforeTile.ActualWidth;var tileHeight=beforeTile.ActualHeight;
    Action(window,"Play");window.UpdateLayout();
    var afterTile=(ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0);
    Require(Math.Abs(afterTile.ActualWidth-tileWidth)<1&&Math.Abs(afterTile.ActualHeight-tileHeight)<1,
        "Image type and image source tiles are the same size");
    Require((string)Field(window,"managementPage")=="image-source"&&list.Items.Count==2&&
        Math.Abs(card.ActualHeight-imageHeight)<1&&Math.Abs(card.ActualWidth-imageWidth)<1,
        "Artwork sources replace the image menu in the same panel bounds");
    Require(card.Background == card.Resources["DialogSurface"],"Management uses the current theme surface");
    var sourceTile = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(1);
    var tileCenter = sourceTile.TranslatePoint(new Point(sourceTile.ActualWidth/2,sourceTile.ActualHeight/2),list);
    Require(ReferenceEquals(Invoke(window,"ManagementItemAt",tileCenter),list.Items[1]) &&
        Invoke(window,"ManagementItemAt",new Point(-10,-10)) is null,
        "Pointer hit testing resolves a source tile and ignores space outside the menu");
    Action(window,"Down");Require(list.SelectedIndex==1,"Down selects local files on the source list");
    Action(window,"Exit");Require((string)Field(window,"managementPage")=="images"&&list.SelectedIndex==0,
        "Back returns to the current artwork slot");
    Action(window,"Exit");Action(window,"Exit");Require(!(bool)Field(window,"managementOpen"),"B closes popover");
    Action(window,"Play");list.SelectedItem=list.Items.Cast<object>().Single(i=>i.GetType().GetProperty("Action")!.GetValue(i) as string=="match");Action(window,"Play");await Task.Delay(100);Require(Field(window,"matchRequest") is not null,"Management's Fix Match row opens the picker");Action(window,"Exit");
    var pending=(Dictionary<(string Collection,string Game),(Game Entry,bool Add)>)Field(window,"pendingCollectionEdits");var collection=library.Collections.First(c=>c.Games.Any(g=>g.Key==game.Key));pending[(collection.Id,game.Key)]=(game,false);
    var changed=(SteamLibrary)Invoke(window,"ApplyCollectionEdits",library)!;Require(!changed.Collections.First(c=>c.Id==collection.Id).Games.Any(g=>g.Key==game.Key),"Membership changes display immediately while Steam saves");Invoke(window,"ApplyCollectionEdits",changed);Require(pending.Count==0,"Steam becomes authoritative after saved change is observed");
    var commands=typeof(Settings).Assembly.GetType("FakeSteam.Steam.SteamManagementCommands")!;File.WriteAllText(".build/management-commands.json",System.Text.Json.JsonSerializer.Serialize(new[]{commands.GetMethod("Collection")!.Invoke(null,new object[]{123U,"test\"collection",true}),commands.GetMethod("Collection")!.Invoke(null,new object[]{123U,"test\"collection",false}),commands.GetMethod("Artwork")!.Invoke(null,new object?[]{123U,"BASE64","png",0,null})}));
    await CheckCartridgeOverride(window,game,library,root);
    foreach(var (index,name) in new[]{(1,"Adventure"),(2,"XMB"),(3,"Blades"),(4,"Horizon")})
    {
     Invoke(window,"ApplyTheme",index);
     if (index == 2)
     {
      Invoke(window,"CloseDetails");
      var xmbBoxes=(CheckBox)Field(window,"XmbBoxesCheck");
      xmbBoxes.IsChecked=true;
      Invoke(window,"MoveXmbGame",1);
      await window.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ContextIdle);
      window.UpdateLayout();
      var views=(Dictionary<int,FrameworkElement>)Field(Field(window,"XmbView"),"gameViews");
      Require(views.Values.OfType<Border>().Any(frame => frame.Child is Grid grid &&
          grid.Children.OfType<Viewport3D>().Any(view => view.Children.OfType<ModelVisual3D>()
              .Select(model=>model.Content).OfType<Model3DGroup>().Any(model=>model.Transform is Transform3DGroup pose &&
                  pose.Children.OfType<RotateTransform3D>().FirstOrDefault()?.Rotation is AxisAngleRotation3D yaw &&
                  Math.Abs(yaw.Angle-20)<.1))),"XMB renders real cases with a 20-degree left-edge-forward yaw");
      Require(views.Values.OfType<Border>().Count(frame=>frame.Child is Grid)==1 &&
          views[(int)Field(window,"xmbGameIndex")] is Border { Child: Grid },
          "Only the selected XMB game uses a 3D case");
      Invoke(window,"MoveXmbGame",1);
      Require(views.Values.OfType<Border>().Count(frame=>frame.Child is Grid)==1 &&
          views[(int)Field(window,"xmbGameIndex")] is Border { Child: Grid },
          "The 3D case follows XMB selection during animation");
      await window.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ContextIdle);
      Require(views.Values.OfType<Border>().Where(frame=>frame.Child is Grid).All(frame =>
          ((Grid)frame.Child).RenderTransform is TransformGroup layout &&
          layout.Children[0] is ScaleTransform sizing && sizing.ScaleY>1.5),
          "XMB compensates for the 3D projection to fill the existing poster frame");
      xmbBoxes.IsChecked=false;
     }
     window.GetType().GetField("toolGame",Flags)!.SetValue(window,game);
     Invoke(window,"OpenGameDetails");
     CheckActionPosition(name);
     Action(window,"Settings");
     Require((bool)Field(window,"settingsRailFocused"),name+" Settings opens on its category rail");
     window.UpdateLayout();
     var settingsPanel=(FrameworkElement)Field(window,"SettingsPanel");
     var settingsWidth = index == 3
         ? ((FrameworkElement)Field(Field(window,"BladesView"),"settingsHost")).ActualWidth : window.ActualWidth;
     Require(Math.Abs(settingsPanel.ActualWidth-settingsWidth)<1 && settingsWidth>800,
         name+" Settings fills its content width");
     if (index == 3)
     {
         Require(((UIElement)Field(window,"SettingsBackdropScene")).IsHitTestVisible &&
             ((UIElement)Field(window,"SettingsBackdropScene")).Effect is null,
             "Inline Blades settings stays sharp and accepts pointer input");
         Require(((FrameworkElement)Field(window,"SettingsHeading")).Visibility==Visibility.Collapsed &&
             Math.Abs(Canvas.GetLeft((FrameworkElement)settingsPanel.Parent)-88)<1,
             "Blades settings is inset from the blade edges and only its header has a title");
     }
     Action(window,"Down");
     Require(((Border)Field(window,"ThemeSettingsRow")).Visibility==Visibility.Collapsed &&
         ((Border)Field(window,"BladesGemRow")).Visibility==Visibility.Collapsed,
         name+" Settings hides appearance controls in another category");
     Action(window,"Exit");
    }
    Console.WriteLine("PASS details button checks");
   }catch(Exception e){Console.Error.WriteLine(e);Environment.ExitCode=1;}
   finally{window.GetType().GetField("ExitResident",Flags)!.SetValue(window,true);window.Close();}
  })});app.Run(window);
 }
 static object Field(object o,string name)=>o.GetType().GetField(name,Flags)!.GetValue(o)!;
 static async Task CheckTitleClearance(LauncherWindow window)
 {
  var game=new Game("title-layout","Pokémon Alpha Sapphire",0,0,true);
  var library=(SteamLibrary)Field(window,"library");
  window.GetType().GetField("library",Flags)!.SetValue(window,library with
  {
   Games=[game], Recent=[game],
   Collections=[new SteamCollection("clearance-3ds","3DS",[game]),new SteamCollection("clearance-other","Handheld Favorites",[game])]
  });
  Invoke(window,"ResetRecent",new object[]{null!});
  Invoke(window,"ResetToHome");

  var host=(FrameworkElement)Field(window,"HomeTitleHost");
  var glass=(FrameworkElement)Field(window,"HomeTitleGlass");
  var title=(TextBlock)Field(window,"GameTitle");
  var heading=(FrameworkElement)Field(window,"CollectionHeading");
  var scale=(ScaleTransform)Field(window,"HomeTitleScale");
  double Top(FrameworkElement element) => element.TranslatePoint(new Point(),host).Y;
  double Bottom(FrameworkElement element) => element.TranslatePoint(new Point(0,element.ActualHeight),host).Y;
  void CheckCovers(string rowName,string description)
  {
   window.UpdateLayout();
   Invoke(window,"PositionHomeTitle");
   var row=(FrameworkElement)Field(window,rowName);
   var cover=(Rect)row.GetType().GetMethod("SelectionBounds")!.Invoke(row,[0,host])!;
   Require(!cover.IsEmpty && scale.ScaleY>0 && Bottom(glass)<=cover.Top-10,description);
  }

  await Task.Delay(450);
  title.FontSize=180;
  CheckCovers("Cases","A tall Recent title stays above the cases");
  foreach(var (upper,direction) in new[]{(true,"Up"),(false,"Down")})
  {
   Invoke(window,"ResetToHome");
   Action(window,direction);
   Require((bool)Field(window,"upperCollections")==upper&&Field(window,"shelf").ToString()=="Collections",
       $"Standard opens {(upper?"Collections":"Consoles")}");
   Action(window,"Play");
   var transitionClears = true;
   for(var frame=0;frame<8;frame++)
   {
    await Task.Delay(45);
    if(heading.IsVisible&&scale.ScaleY>0)
     transitionClears &= Top(glass)>=Bottom(heading)+10;
   }
   Require(transitionClears,"The title clears the collection label during the transition");
   for(var attempt=0;attempt<60&&(bool)Field(window,"collectionOpening");attempt++)await Task.Delay(50);
   await Task.Delay(450);
   Require(Field(window,"shelf").ToString()=="Members","Opening the collection shows its games");
   CheckCovers("MembersRow","The title stays above the collection's game cases");
   Require(heading.IsVisible&&Top(glass)>=Bottom(heading)+11,"The title stays below the collection label");
  }
 }
 static void CheckGalleryAfterMatch(LauncherWindow window)
 {
    Invoke(window, "ClearDetailsMedia");
    var itemType = typeof(LauncherWindow).Assembly.GetType("FakeSteam.Presentation.MediaItem")!;
    var video = new Uri("https://www.youtube.com/watch?v=VJatGXHVK-k");
    var fixtures = Array.CreateInstance(itemType, 1);
    fixtures.SetValue(Activator.CreateInstance(itemType, ["Matched trailer", video, null, true, null, true]), 0);
    typeof(LauncherWindow).GetField("gallery", Flags)!.SetValue(window, fixtures);
    Invoke(window, "AddThumbnail", 0);
    Invoke(window, "SelectGalleryMedia", 0, false, false);
    var play = (Button)Field(window, "TrailerButton");
    Require((int)Field(window,"galleryIndex") == 0 && Equals(play.Content, "Play trailer") &&
        play.Visibility == Visibility.Visible, "A newly matched trailer shows its thumbnail and a Play trailer action");
    Require(!(bool)Field(window,"trailerPlaying") && Field(window,"detailsWeb") is null && Field(window,"galleryRequest") is null,
        "Restoring the matched gallery does not start a native player or a network playback request");
    Invoke(window, "ClearDetailsMedia");
 }
 static async Task CheckMatchKeyboardAndCache(LauncherWindow window, Game game, string root)
 {
    window.GetType().GetField("toolGame", Flags)!.SetValue(window, game);
    Invoke(window, "OpenGameDetails");
    await (Task)Invoke(window, "OpenMatchPicker")!;
    var search = (TextBox)Field(window, "MatchSearch");
    Require(search.IsEnabled, "Fix Match opens its search field");
    Exception? failure = null;
    var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
    timer.Tick += (_, _) =>
    {
        var keyboard = window.OwnedWindows.OfType<Window>().FirstOrDefault(dialog => dialog.IsLoaded && dialog.Title == "Search LaunchBox titles");
        if (keyboard is null) return;
        timer.Stop();
        try
        {
            Require(((UIElement)Field(keyboard, "keys")).Visibility == Visibility.Visible &&
                ((string[])Field(keyboard, "keyNames")).Skip(10).Take(6).SequenceEqual(["q", "w", "e", "r", "t", "y"]),
                "X opens the Fix Match QWERTY keyboard immediately");
            var query = (TextBox)Field(keyboard, "Query");
            query.Text = "zelda";
            var keys = (string[])Field(keyboard, "keyNames");
            Invoke(keyboard, "FocusKey", Array.IndexOf(keys, "Done"));
            InvokeEnum(keyboard, "Navigate", "Play");
        }
        catch (Exception ex) { failure = ex; keyboard.Close(); }
    };
    timer.Start();
    try { InvokeEnum(window, "NavigateMatchPicker", "X"); }
    finally { timer.Stop(); }
    if (failure is not null) throw failure;
    Require(search.Text == "zelda", "Done applies the typed Fix Match query and returns to the results");
    Invoke(window, "CloseMatchPicker", false);
    Invoke(window, "CloseDetails");

    var media = Field(window, "gameMedia");
    var mediaType = media.GetType();
    var enabled = mediaType.GetProperty("TrailerCacheEnabled", Flags)!;
    if (!(bool)enabled.GetValue(media)!) Invoke(window, "ToggleTrailerCache");
    Invoke(window, "ToggleTrailerCache");
    Require(!(bool)enabled.GetValue(media)! && ((CheckBox)Field(window, "TrailerCacheButton")).IsChecked == false,
        "The Trailer Cache settings toggle switches caching off");
    var source = new Uri("https://example.invalid/trailer.mp4");
    var item = Activator.CreateInstance(mediaType.Assembly.GetType("FakeSteam.Presentation.MediaItem")!,
        ["Fixture trailer", source, null, true, null, false])!;
    var playable = mediaType.GetMethod("Playable")!;
    async Task<Uri?> Playable(bool background) =>
        await (Task<Uri?>)playable.Invoke(media, [item, CancellationToken.None, background])!;
    Require(await Playable(false) == source && await Playable(true) is null,
        "With caching off, a direct MP4 streams and background downloads do not start");
    using var stored = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "media-policy.json")));
    Require(!stored.RootElement.GetProperty("CacheEnabled").GetBoolean(), "The cache preference is saved");
    Invoke(window, "ToggleTrailerCache");
 }

 static async Task CheckCartridgeOverride(LauncherWindow window, Game game, SteamLibrary library, string root)
 {
    var list = (ListBox)Field(window,"ManagementItems");
    var otherKey="fixture:another-game";
    var choices=Path.Combine(root,"cartridge-templates.json");
    File.WriteAllText(choices,System.Text.Json.JsonSerializer.Serialize(new Dictionary<string,string>{{otherKey,"gba"}}));
    async Task PickCartridge(string label, bool save)
    {
      Invoke(window,"OpenManagement","root");list.SelectedIndex=4;
      Exception? pickerError=null;
      var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(50)};
      timer.Tick+=(_,_)=>{
        var picker=window.OwnedWindows.OfType<Window>().FirstOrDefault(candidate=>candidate.IsLoaded&&candidate.Title.StartsWith("Set cartridge / disc"));
        if(picker is null)return;
        timer.Stop();
        try {
          var rows=(ListBox)Field(picker,"Rows");
          rows.SelectedItem=rows.Items.Cast<string>().Single(item=>item.StartsWith(label,StringComparison.Ordinal));
          Require(((Image)Field(picker,"Preview")).Source is not null,"Selected cartridge has a shell preview");
          InvokeEnum(picker,"Navigate",save?"Play":"Exit");
        } catch(Exception ex){pickerError=ex;picker.Close();}
      };
      timer.Start();
      try { await (Task)Invoke(window,"ChooseManagement")!; }
      finally { timer.Stop(); }
      if(pickerError is not null)throw pickerError;
    }
    Dictionary<string,string> SavedChoices()=>System.Text.Json.JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllText(choices))!;
    string? CurrentTemplate()=> (string?)Invoke(Field(window,"theme"),"CartridgeOverride",game);
    var libraryField = window.GetType().GetField("library", Flags)!;
    var windowTheme = Field(window,"theme");
    var switchLibrary = library with
    {
        Recent = [game, .. library.Recent.Where(item => item.Key != game.Key)],
        Collections = [new SteamCollection("switch-fixture", "Switch", [game])]
    };
    libraryField.SetValue(window, switchLibrary);
    Invoke(window,"ResetRecent",game.Key);
    Viewport3D FeaturedCartridge()
    {
        var visual = Field(Field(window,"Cases"),"featured");
        var element = (FrameworkElement)visual.GetType().GetProperty("Element")!.GetValue(visual)!;
        return Descendants(element).OfType<Viewport3D>().First();
    }
    var switchCartridge = FeaturedCartridge();
    await PickCartridge("Nintendo 64 · Gold",false);
    Require(!SavedChoices().ContainsKey(game.Key),"Cancelling the cartridge picker keeps the current assignment");
    await PickCartridge("NES",true);
    Require(SavedChoices()[game.Key]=="nes"&&CurrentTemplate()=="nes"&&ReferenceEquals(Field(window,"theme"),windowTheme),
        "Choosing the NES cartridge persists and applies the override to the current theme");
    Invoke(window,"CloseDetails");
    Invoke(window,"Render",false);
    var nesCartridge = FeaturedCartridge();
    Require(!ReferenceEquals(switchCartridge,nesCartridge)&&Math.Abs(nesCartridge.Height/nesCartridge.Width-780d/920)<.001,
        "Returning from details replaces the Switch cartridge on the home screen with the NES cartridge");
    window.GetType().GetField("toolGame",Flags)!.SetValue(window,game);
    Invoke(window,"OpenGameDetails");
    await PickCartridge("Automatic",true);
    Require(!SavedChoices().ContainsKey(game.Key)&&CurrentTemplate() is null&&SavedChoices()[otherKey]=="gba","Automatic clears this game’s override and preserves other choices");
    Invoke(window,"CloseDetails");
    Invoke(window,"Render",false);
    var automaticCartridge = FeaturedCartridge();
    Require(Math.Abs(automaticCartridge.Height/automaticCartridge.Width-switchCartridge.Height/switchCartridge.Width)<.001,
        "Automatic restores the Switch cartridge on the home screen");
    libraryField.SetValue(window, library);
    Invoke(window,"ResetRecent",game.Key);
 }

 static bool FaceMatches(Brush face, Func<Color,bool> matches) => face switch
 {
  SolidColorBrush flat => matches(flat.Color),
  GradientBrush glass => glass.GradientStops.All(stop => matches(stop.Color)),
  _ => false
 };

 static async Task CheckThemeMenus(LauncherWindow window, string root)
 {
  window.WindowState = WindowState.Normal;
  window.ShowInTaskbar = false;
  window.Left = -5000;
  window.GetType().GetField("startupComplete",Flags)!.SetValue(window,true);
  if (((FrameworkElement)Field(window,"ReleaseNotesPanel")).IsVisible) Invoke(window,"DismissReleaseNotes");
  async Task Layout() => await window.Dispatcher.InvokeAsync(window.UpdateLayout,DispatcherPriority.ContextIdle);
  var panel = (Border)Field(window,"SettingsPanel");
  foreach (var (index,name) in new[] { (5,"switch"),(5,"switch-dark"),(2,"xmb"),(3,"blades"),(4,"horizon"),(0,"standard") })
  {
   window.Width=1440; window.Height=810;
   Invoke(window,"ApplyTheme",index);
   if (index == 5) Invoke(window,"SetSwitchDark",name=="switch-dark");
   Invoke(window,"Render",false);
   await Task.Delay(350);
   if(index == 5)
   {
    var view=(FrameworkElement)Field(window,"SwitchView");
    foreach(var width in new[] {1280,1920,2340})
    {
     window.Width=width;window.Height=width==1280?720:1080;
     foreach(var keyboard in new[]{true,false})
     {
      PromptInput.SetKeyboard(window,keyboard);
      await Layout();
      var part=keyboard?"Keycap":"SolidGlyph";
      foreach(var key in new[]{"previousTab","nextTab"})
      {
       var button=(Button)Field(view,key);
       var glyph=(FrameworkElement)button.Template.FindName(part,button);
       var bounds=glyph.TransformToAncestor(button).TransformBounds(new Rect(glyph.RenderSize));
       Require(glyph.IsVisible && bounds.Left>=0 && bounds.Right<=button.ActualWidth && bounds.Top>=0 &&
          bounds.Bottom<=button.ActualHeight && bounds.Width>=25 && Math.Abs(bounds.Left+bounds.Right-button.ActualWidth)<=2,
          $"{name} {key} {part} fits at {width}");
      }
      if(width==1920 && keyboard) Shot(window,Path.Combine(root,$"rail-{name}.png"));
     }
    }
    window.Width=1440; window.Height=810;
   }
   PromptInput.SetKeyboard(window,false);
   if (index == 3)
   {
    var home = Field(window,"BladesView");
    Require(new[]{"homePlayButton","homeDetailsButton"}.All(key =>
      FaceMatches(((Button)Field(home,key)).Background,c => c.R > c.G && c.G > c.B)),
      "Blades Home actions match the amber pane");
    Shot(window,Path.Combine(root,"home-blades.png"));
   }
   Action(window,"Settings");
   await Task.Delay(index==3 ? 1100 : 300);
   await Layout();
   Require(panel.IsVisible,name+" settings open");
   Shot(window,Path.Combine(root,$"settings-{name}.png"));
   var tabs=(List<Button>)Field(window,"settingsCategoryButtons");
   if (index == 3)
   {
    var white = (CheckBox)Field(window,"BladesWhiteTextCheck");
    var gem = (CheckBox)Field(window,"BladesGemCheck");
    var original = (white.IsChecked,gem.IsChecked);
    foreach (var dark in new[]{false,true})
    foreach (var shaded in new[]{true,false})
    {
     white.IsChecked=dark;
     gem.IsChecked=shaded;
     await Layout();
     var faces = tabs.Where(tab=>tab.IsVisible).Select(tab=>tab.Background)
        .Concat(new[]{"DialogTile","DialogSelection"}.Select(key=>(Brush)window.Resources[key]));
     Require(faces.All(face => (face is GradientBrush)==shaded &&
       FaceMatches(face,c => c.B > c.G && c.G > c.R)),
       $"Blades settings and dialogs stay blue (white text {dark}, gem shading {shaded})");
     if (dark && shaded) Shot(window,Path.Combine(root,"settings-blades-dark.png"));
    }
    (white.IsChecked,gem.IsChecked)=original;
    await Layout();
   }
   foreach (var tab in tabs.Where(t=>t.IsVisible))
   {
    Invoke(window,"SelectSettingsCategory",tabs.IndexOf(tab),false);
    await Layout();
    Require(tab.IsVisible && tabs.Count(t=>t.IsVisible && t.FontWeight==FontWeights.SemiBold)==1 &&
        tab.FontWeight==FontWeights.SemiBold && tab.ActualWidth > 100, $"{name} selects {tab.Content}");
   }
   Invoke(window,"SelectSettingsCategory",tabs.Count-1,true);
   await Layout();
   Shot(window,Path.Combine(root,$"system-{name}.png"));
   Action(window,"Exit"); Action(window,"Exit");
   await Layout();
   Require(!panel.IsVisible,name+" settings close");
   Invoke(window,"OpenManagement","root");
   await Layout();
   Shot(window,Path.Combine(root,$"menu-{name}.png"));
   var menu=(ListBox)Field(window,"ManagementItems");
   var images=menu.Items.Cast<object>().ToList().FindIndex(item=>item.GetType().GetProperty("Action")!.GetValue(item) as string=="images");
   Require(images>=0 && menu.SelectedIndex==0,name+" opens the game action list at the first row");
   for (var row=0;row<images;row++) Action(window,"Down");
   Action(window,"Play");
   await Layout();
   Require((string)Field(window,"managementPage")=="images" && menu.Items.Count==6,name+" opens all artwork choices");
   Action(window,"Down");
   Action(window,"Play");
   await Layout();
   Action(window,"Down");
   Require((string)Field(window,"managementPage")=="image-source" && menu.SelectedIndex==1,name+" reaches local artwork sources");
   Action(window,"Exit");
   Require(menu.SelectedIndex==1,name+" remembers the artwork row");
   Action(window,"Exit");
   await Layout();
   Require(menu.SelectedIndex==images,name+" remembers the Manage game row");
   window.Height=560;
   await Layout();
   for (var row=images;row<menu.Items.Count-1;row++) Action(window,"Down");
   await Layout();
   var last=(ListBoxItem)menu.ItemContainerGenerator.ContainerFromIndex(menu.Items.Count-1);
   var centre=last.TranslatePoint(new Point(last.ActualWidth/2,last.ActualHeight/2),menu);
   Require(centre.Y<menu.ActualHeight && ReferenceEquals(Invoke(window,"ManagementItemAt",centre),menu.SelectedItem),
       name+" scrolls to the final action and accepts a pointer on it");
   window.Height=810;
   Invoke(window,"CloseManagement");
   var sheetType=typeof(LauncherWindow).Assembly.GetType("FakeSteam.Presentation.ControllerSheet")!;
   var sheet=(Window)Activator.CreateInstance(sheetType,Flags,null,new object[]{window,"Library tools / Search",index,true},null)!;
   sheet.WindowStartupLocation=WindowStartupLocation.Manual;
   sheet.Left=-5000;sheet.Topmost=false;sheet.ShowActivated=false;
   var library=(SteamLibrary)Field(window,"library");
   Invoke(sheet,"SetRows",(object)library.Games.Take(25).Select(g=>g.Name).ToArray());
   sheet.Show();
   try
   {
    Invoke(sheet,"OpenKeyboard");
    await sheet.Dispatcher.InvokeAsync(sheet.UpdateLayout,DispatcherPriority.ContextIdle);
    Require(((ListBox)Field(sheet,"Rows")).SelectedIndex==0 && ((FrameworkElement)Field(sheet,"keys")).IsVisible &&
        sheet.Foreground.ToString()==window.Resources["DialogInk"].ToString() && PromptInput.GetSolidGlyphs(sheet)==(index==5),
        name+" carries theme into the search dialog and keyboard");
    Shot(sheet,Path.Combine(root,$"keyboard-{name}.png"));
   }
   finally { sheet.Close(); }
  }
 }

 static async Task CheckThemePages(LauncherWindow window, string root)
 {
  var library = (SteamLibrary)Field(window,"library");
  var game = library.Collections.First(c => c.Name.Equals("Gamecube",StringComparison.OrdinalIgnoreCase)).Games.First(g => g.IsShortcut);
  var details = (Grid)Field(window,"DetailsPanel");
  FrameworkElement Element(string name) => (FrameworkElement)Field(window,name);
  Rect Bounds(string name)
  {
   var view = Element(name);
   return view.TransformToAncestor(details).TransformBounds(new Rect(view.RenderSize));
  }
  bool GalleryInFront()
  {
   var frame = Bounds("GalleryFrame");
   var hit = details.InputHitTest(new Point(frame.X + frame.Width/2,frame.Y + frame.Height/2)) as DependencyObject;
   if (hit != null && (hit == Element("GalleryFrame") || Element("GalleryFrame").IsAncestorOf(hit))) return true;
   Console.Error.WriteLine($"Gallery centre hit {hit} {(hit as FrameworkElement)?.Name} at {frame}");
   return false;
  }
  window.WindowState = WindowState.Normal;
  window.ShowInTaskbar = false;
  window.Left = -5000;
  // Exercise the input router offscreen without calling TakeForeground.
  window.GetType().GetField("startupComplete",Flags)!.SetValue(window,true);
  var launchBox = Field(window,"gameMedia").GetType().GetProperty("LaunchBox")!.GetValue(Field(window,"gameMedia"))!;
  await ((Task)Field(launchBox,"catalog")).WaitAsync(TimeSpan.FromSeconds(90));
  if (Element("ReleaseNotesPanel").IsVisible) Invoke(window,"DismissReleaseNotes");
  foreach (var (index,name) in new[] { (0,"standard"), (2,"xmb"), (3,"blades"), (4,"horizon"), (5,"switch"), (0,"restored") })
  {
   Invoke(window,"CloseDetails");
   Invoke(window,"ApplyTheme",index);
   if (index == 5) Invoke(window,"SetSwitchDark",false);
   window.GetType().GetField("toolGame",Flags)!.SetValue(window,game);
   Invoke(window,"OpenGameDetails");
   await Task.Delay(550);
   for (var i=0; i<60 && !Element("MediaGallery").IsVisible; i++) await Task.Delay(50);
   foreach (var (width,height) in new[]{(1920,1080),(1280,720),(2340,1080)})
   {
    window.Width = width;
    window.Height = height;
    await window.Dispatcher.InvokeAsync(window.UpdateLayout, DispatcherPriority.ContextIdle);
    Shot(details,Path.Combine(root,$"page-{name}-{width}.png"));
    if (width == 1920)
    {
     var buttons = new[] { "Play", "Controller", "Manage" }.Select(key => (Button)Element($"Detail{key}Button")).ToArray();
     InvokeEnum(window,"SetDetailFocus","Play");
     foreach (var button in buttons)
     {
      if (button != buttons[0]) Action(window,"Next");
      await window.Dispatcher.InvokeAsync(window.UpdateLayout, DispatcherPriority.ContextIdle);
      var box = Bounds(button.Name);
      var hit = details.InputHitTest(new Point(box.X + box.Width/2, box.Y + box.Height/2)) as DependencyObject;
      Require(hit != null && (hit == button || button.IsAncestorOf(hit)) &&
        buttons.All(b => System.Windows.Controls.Primitives.Selector.GetIsSelected(b) == (b == button)),
        $"{name} has one selected action and a clickable {button.Content} target");
      if (index == 3)
      {
       Require(buttons.All(b => FaceMatches(b.Background,c => c.G > c.R && c.G > c.B) &&
         b.Template.FindName("Label",b) is TextBlock t && t.IsVisible && t.Text == b.Content.ToString()) &&
         buttons[0].Template.FindName("Ring",buttons[0]) == null,
         $"Blades shows labelled actions without LEDs on {button.Content}");
      }
      if (index == 2)
      {
       Require(buttons.All(b => b.Background is SolidColorBrush &&
         VisualTreeHelper.GetChild(b,0) is Grid { Background: SolidColorBrush { Color.A: 0 } } &&
         b.Template.FindName("Glyph",b) is System.Windows.Shapes.Path glyph && (glyph.Effect != null) == (b == button) &&
         b.Template.FindName("Label",b) is Viewbox caption && (caption.Opacity == 1) == (b == button)),
         $"XMB glow and caption follow {button.Content} without painted button faces");
      }
      if (button != buttons[0]) Shot(details, Path.Combine(root,$"focus-{name}-{button.Content}.png"));
     }
     if (index == 2)
     {
      Invoke(window,"OpenManagement","root");
      await window.Dispatcher.InvokeAsync(window.UpdateLayout, DispatcherPriority.ContextIdle);
      var items = (ListBox)Element("ManagementItems");
      Require(items.IsVisible && items.Items.Count > 0 && items.Items.Cast<object>().All(item =>
        item.GetType().GetProperty("Icon")!.GetValue(item) is string), "Every XMB game management action has an icon");
      Shot(window,Path.Combine(root,"management-xmb.png"));
      Invoke(window,"CloseManagement");
     }
     InvokeEnum(window,"SetDetailFocus","Play");
    }
    var actions = Bounds("DetailActionCluster");
    var title = Bounds("DetailsTitle");
    var media = Bounds("GallerySlot");
    var desc = Bounds("DescriptionOutline");
    var frame = Bounds("GalleryFrame");
    var info = Bounds("DetailInformation");
    if (index == 3)
    {
     var card = Bounds("BladeGameCard");
     Require(card.Contains(Bounds("DetailPoster")) && card.Contains(Bounds("DetailLogo")) &&
             card.Contains(Bounds("DetailsSubtitle")) && card.Bottom < actions.Top && actions.Right < media.Left,
             $"Blades separates artwork, credits, controls and gallery at {width}");
     if (width == 1280)
     {
      var titleText=(TextBlock)Element("DetailsTitle");
      var saved=titleText.Text;
      titleText.Text=library.Games.OrderByDescending(g=>g.Name.Length).First().Name;
      var white=(CheckBox)Element("BladesWhiteTextCheck");
      var old=white.IsChecked;
      white.IsChecked=true;
      window.UpdateLayout();
      Require(Bounds("DetailsTitle").Right<=media.Right && Bounds("DetailsTitle").Bottom<card.Top &&
        ((TextBlock)Element("FullDescription")).Foreground==Brushes.White,
        "Blades fits the longest title with white text");
      Shot(details,Path.Combine(root,"long-blades.png"));
      white.IsChecked=old;
      titleText.Text=saved;
      window.UpdateLayout();
     }
    }
    Require(details.IsVisible && Bounds("DetailPlayButton").Width > 100 && title.Height > 0 && desc.Height > 0 &&
      Element("MediaGallery").IsVisible && Element("GalleryFrame").IsVisible && GalleryInFront() &&
      Bounds("MediaThumbnails").Right <= details.ActualWidth + 1 &&
      (index is 0 or 3 or 4 or 5
       ? Element("DetailActivity").IsVisible && Bounds("DetailActivity").Right < desc.Left &&
         Bounds("DetailLastPlayed").Bottom <= Bounds("DetailActivity").Bottom + 1 && !Element("GameFacts").IsVisible
       : Element("GameFacts").IsVisible && Bounds("GameFacts").Bottom <= actions.Top) &&
      media.Right <= details.ActualWidth + 1 && media.Left >= info.Right - 1 &&
      frame.Left >= media.Left - 1 && frame.Top >= media.Top - 1 && frame.Bottom <= media.Bottom + 1 &&
      media.Width > 0 && !media.IntersectsWith(actions) && !title.IntersectsWith(actions) &&
      !desc.IntersectsWith(actions) && Bounds("DetailArtwork").Bottom <= desc.Bottom + 1,
      $"{name} content fits at {details.ActualWidth}x{details.ActualHeight}");
   }
   InvokeEnum(window,"SetDetailFocus","Play");
   Action(window,"Next");
   Action(window,"Next");
   Require(Field(window,"detailFocus").ToString()=="Manage",name+" reaches Manage with two Right presses");
   Action(window,"Next");
   Require(Field(window,"detailFocus").ToString()=="Media",name+" reaches the gallery");
   var inline = Bounds("GalleryFrame");
   Invoke(window,"SetMediaExpanded",true,false);
   window.UpdateLayout();
   Require(Bounds("GalleryFrame").Width > inline.Width,name+" enlarges the gallery");
   Invoke(window,"SetMediaExpanded",false,false);
   await window.Dispatcher.InvokeAsync(window.UpdateLayout,DispatcherPriority.ContextIdle);
   if (Bounds("GalleryFrame")!=inline) Console.Error.WriteLine($"Gallery changed from {inline} to {Bounds("GalleryFrame")}");
   Require(Bounds("GalleryFrame")==inline && GalleryInFront(),name+" restores the inline gallery");
   Action(window,"Down");
   Require(Field(window,"detailFocus").ToString()=="Description",name+" reaches the description");
   Action(window,"Up");
   if (index == 5)
   {
    InvokeEnum(window,"SetDetailFocus","Play");
    Invoke(window,"SetSwitchDark",true);
    window.Width=1920;
    await window.Dispatcher.InvokeAsync(window.UpdateLayout, DispatcherPriority.ContextIdle);
    Require(((SolidColorBrush)details.Background).Color.R==0x25,"Switch dark mode updates the open details page");
    Shot(details,Path.Combine(root,"page-switch-dark.png"));
    foreach (var action in new[] { "Controller", "Manage" })
    {
     Action(window,"Next");
     await window.Dispatcher.InvokeAsync(window.UpdateLayout, DispatcherPriority.ContextIdle);
     Shot(details,Path.Combine(root,$"focus-switch-dark-{action}.png"));
    }
   }
   if (name == "restored") continue;
   var alternate = library.Games.FirstOrDefault(g => g.Name.Contains(
       index == 0 ? "Dragon Quest XI" : "Wonder", StringComparison.OrdinalIgnoreCase))
       ?? library.Games.OrderByDescending(g => g.Name.Length).First();
   Invoke(window,"CloseDetails");
   window.Width=1920;
   window.GetType().GetField("toolGame",Flags)!.SetValue(window,alternate);
   Invoke(window,"OpenGameDetails");
   await Task.Delay(900);
   await window.Dispatcher.InvokeAsync(window.UpdateLayout,DispatcherPriority.ContextIdle);
   Shot(details,Path.Combine(root,$"variant-{name}.png"));
   if (Element("GalleryFrame").IsVisible)
       Require(Bounds("GalleryFrame").Top >= Bounds("GallerySlot").Top-1 &&
           Bounds("GalleryFrame").Bottom <= Bounds("GallerySlot").Bottom+1,
           name+" keeps the preview inside the media area even without a downloaded screenshot");
   Require(!Bounds("DetailActionCluster").IntersectsWith(Bounds("DetailsTitle")) &&
       Bounds("DetailsTitle").Right < details.ActualWidth, name+" fits "+alternate.Name);
   Invoke(window,"ClearDetailsMedia");
   Element("GalleryFrame").Visibility=Element("MediaGallery").Visibility=Visibility.Hidden;
   ((TextBlock)Element("MediaStatus")).Text = "No screenshots or trailers available.";
   Element("MediaStatus").Visibility=Visibility.Visible;
   Invoke(window,"UpdateMediaArtwork");
   window.UpdateLayout();
   Require(Element("DetailMediaArtwork").IsVisible && Bounds("DetailMediaArtwork").Left >= Bounds("DetailInformation").Right - 1,
       name+" provides a fallback when no media is listed");
   Shot(details,Path.Combine(root,$"empty-{name}.png"));
  }
 }

 static async Task CheckStandardAppearance(LauncherWindow window,Game game,string root,bool appearanceOnly)
 {
  var type=typeof(LauncherWindow);
  var boxes=(CheckBox)Field(window,"StandardBoxesCheck");
  var angles=(CheckBox)Field(window,"StandardAnglesCheck");
  var selector=(CheckBox)Field(window,"StandardSelectorCheck");
  var xmbBoxes=(CheckBox)Field(window,"XmbBoxesCheck");
  Require(xmbBoxes.IsChecked==false,"XMB 3D boxes default to off");
  var selectorRow=(Border)Field(window,"StandardSelectorRow");
  Require(boxes.IsChecked==true&&angles.IsChecked==true&&selector.IsChecked==false,
      "Existing settings default to boxes and angles on, selector off");

  var recentIndex=type.GetField("recentIndex",Flags)!;
  recentIndex.SetValue(window,1);
  Invoke(window,"Render",false);
  var row=Field(window,"Cases");
  var coverRow=(FrameworkElement)row;
  var titleHeight=((FrameworkElement)Field(window,"HomeTitleBlock")).ActualHeight;
  var caseType=typeof(LauncherWindow).Assembly.GetType("FakeSteam.Presentation.GameCase")!;
  var spinePixels = BitmapSource.Create(120, 300, 96, 96, PixelFormats.Bgr32, null, new byte[120*300*4], 120*4);
  var spineBrush = (DrawingBrush)caseType.GetMethod("SpineTexture",BindingFlags.Static|BindingFlags.NonPublic)!
      .Invoke(null,["Spine test",spinePixels,.15,0,false])!;
  var print = ((DrawingGroup)spineBrush.Drawing).Children.OfType<ImageDrawing>().Single();
  Require(print.Rect == spineBrush.Drawing.Bounds && print.Rect.Top == 0 && print.Rect.Bottom == 1200,
      "Full spine art meets both case edges even when the source ratio differs");
  Model3DGroup CaseMaterial(string platform, bool pokemon, BitmapSource? cover = null)
  {
   var visual=caseType.GetMethod("Create")!.Invoke(null,["Case test",cover ?? spinePixels,null,.22,false,0,false,false,platform,null,pokemon,null,null,false,default(SpineAlignment),false,0,false])!;
   var frame=(Grid)visual.GetType().GetProperty("Element")!.GetValue(visual)!;
   var view=frame.Children.OfType<Viewport3D>().Single();
   return view.Children.OfType<ModelVisual3D>().Select(model=>model.Content).OfType<Model3DGroup>()
       .SelectMany(group=>group.Children.OfType<Model3DGroup>()).First();
  }
  DiffuseMaterial Diffuse(GeometryModel3D face) => ((MaterialGroup)face.Material).Children.OfType<DiffuseMaterial>().First();
  bool Bevel(GeometryModel3D face) => ((MeshGeometry3D)face.Geometry).Positions.Any(p=>p.Z==0) &&
      ((MeshGeometry3D)face.Geometry).Positions.Any(p=>p.Z<0);
  foreach(var (platform,color) in new[]{("switch",Colors.White),("ps5",Color.FromRgb(2,114,224))})
  {
   var faces=CaseMaterial(platform,false).Children.OfType<GeometryModel3D>().Where(Bevel).ToArray();
   Require(faces.Any(face=>Diffuse(face).Brush is SolidColorBrush shell && shell.Color==color) &&
       faces.Any(face=>Diffuse(face).Brush is DrawingBrush) &&
       faces.All(face=>((MeshGeometry3D)face.Geometry).Positions.Min(point=>point.Z)>-.005),"Case bevels use shell color and cover art on the left for "+platform);
  }
  var switchFaces=CaseMaterial("switch",false).Children.OfType<GeometryModel3D>().ToArray();
  var chamfer=(MeshGeometry3D)switchFaces.Single(face=>Bevel(face)&&Diffuse(face).Brush is DrawingBrush).Geometry;
  var uv=chamfer.TextureCoordinates;
  Require(uv.Any(point=>point.X==0) && uv.Any(point=>point.X==1) &&
      chamfer.Positions.Any(point=>point.Z==0) &&
      chamfer.Positions.Any(point=>point.Z<0 && point.Z>-.01),
      "One continuous printed mesh wraps the front and both rounded edges");
  var printTop = chamfer.Positions.Where(point=>point.Z==0).Max(point=>point.Y);
  Require(chamfer.Positions.Zip(uv).All(vertex=>
      Math.Abs(vertex.Second.Y - (printTop - vertex.First.Y) / (2 * printTop)) < 1e-9),
      "Artwork rows stay at the same height across the flat cover and rounded edges");
  Require(chamfer.Positions.Where(point=>point.X<0).Min(point=>point.Z) > -.005 &&
      chamfer.Positions.Where(point=>point.X>0).Min(point=>point.Z) > -.005,
      "Both printed edges use a slight roundover");
  Require(!CaseMaterial("switch",true).Children.OfType<GeometryModel3D>().Any(face =>
      ((MeshGeometry3D)face.Geometry).Positions.Any(p=>p.Z==0) &&
      ((MeshGeometry3D)face.Geometry).Positions.Any(p=>p.Z<0&&p.Z>-.22)),
      "Pokemon collection cases use straight cardboard edges");
  var splitPoster = BitmapSource.Create(4, 5, 96, 96, PixelFormats.Bgr32, null,
      Enumerable.Repeat(new byte[] { 255, 0, 0, 255, 255, 0, 0, 255, 0, 128, 0, 255, 0, 128, 0, 255 }, 5).SelectMany(row=>row).ToArray(), 16);
  var pokemonSides = CaseMaterial("switch", true, splitPoster).Children.OfType<GeometryModel3D>().Take(2)
      .Select(face => ((SolidColorBrush)((GeometryDrawing)((DrawingGroup)((DrawingBrush)Diffuse(face).Brush)
          .Drawing).Children[0]).Brush).Color).ToArray();
  Require(pokemonSides.SequenceEqual(new[] { Colors.Blue, Colors.Green }),
      "Pokemon collection spines take their colors from the corresponding poster edges");
  double OutlineHeight(string method) => (double)caseType.GetMethod(method)!.Invoke(null,[.71,1d,1.28,.738])!;
  var formerLimit=(window.ActualHeight-72-window.ActualHeight*.20-titleHeight-24)/
      (OutlineHeight("LowestOutlineBottom")-OutlineHeight("HighestOutlineTop"));
  var homeHeight=((FrameworkElement)Field(window,"HomeScroll")).ActualHeight;
  var header=(RowDefinition)Field(window,"HomeHeaderRow");
  var formerDesired=Math.Clamp((homeHeight-(header.Height.Value==0?135:0))*.98,130,900);
  Require(coverRow.Height>Math.Min(formerDesired,formerLimit),"Standard uses more vertical space for its game covers");
  window.UpdateLayout();
  Invoke(window,"PositionHomeTitle");
  var titleHost=(FrameworkElement)Field(window,"HomeTitleHost");
  var titleGlass=(FrameworkElement)Field(window,"HomeTitleGlass");
  var selectedBounds=(Rect)row.GetType().GetMethod("SelectionBounds")!.Invoke(row,[1,titleHost])!;
  var titleBottom=titleGlass.TranslatePoint(new Point(0,titleGlass.ActualHeight),titleHost).Y;
  Require(!selectedBounds.IsEmpty && titleBottom+20 <= selectedBounds.Top,
      "Standard title glass clears the selected cover on the recent shelf");
  var title = (TextBlock)Field(window, "GameTitle");
  var description = (TextBlock)Field(window, "Description");
  var originalTitle = title.Text;
  var originalDescription = description.Text;
  var originalVisibility = description.Visibility;
  title.Text = "Dune";
  description.Visibility = Visibility.Collapsed;
  window.UpdateLayout();
  var shortPanel = titleGlass.RenderSize;
  title.Text = "An extended collection title with a subtitle";
  description.Text = "A short collection description that is visible beneath the title.";
  description.Visibility = Visibility.Visible;
  window.UpdateLayout();
  Require(titleGlass.ActualWidth > shortPanel.Width && titleGlass.ActualHeight > shortPanel.Height &&
      description.TranslatePoint(new Point(0, description.ActualHeight), titleGlass).Y < titleGlass.ActualHeight,
      "The title panel grows with the visible text and contains the description");
  title.Text = originalTitle;
  description.Text = originalDescription;
  description.Visibility = originalVisibility;
  window.UpdateLayout();
  Grid Cover(int index)=>(Grid)Invoke(row,"ArtworkElement",index)!;
  Model3DGroup Model(Grid cover)=>cover.Children.OfType<Viewport3D>().Single().Children.OfType<ModelVisual3D>()
      .Select(visual=>visual.Content).OfType<Model3DGroup>().First(model=>model.Transform is Transform3DGroup);
  double Yaw(Grid cover)=>((AxisAngleRotation3D)((RotateTransform3D)((Transform3DGroup)Model(cover).Transform)
      .Children[0]).Rotation).Angle;
  double Outline(Grid cover)=>cover.Children.OfType<System.Windows.Shapes.Path>().Single().Stroke.Opacity;
  Require(Math.Abs(Yaw(Cover(2)))>20&&Outline(Cover(1))==0,"Standard covers angle while the selector is hidden by default");
  Require(((CheckBox)Field(window,"CartridgeMediaCheck")).IsChecked == true, "Cartridge and disc visuals default to on");
  Invoke(window,"ToggleCartridgeMedia");
  Require(((CheckBox)Field(window,"CartridgeMediaCheck")).IsChecked == false &&
      (bool)Field(window,"cartridgeMediaEnabled") == false &&
      File.ReadAllText(Path.Combine(root,"cartridge-disc-visuals.json")) == "false",
      "Cartridge and disc visuals can be turned off and persisted without reloading the library");
  Invoke(window,"ToggleCartridgeMedia");
  if (appearanceOnly) return;

  Action(window,"Settings");
  Require((bool)Field(window,"settingsRailFocused"),"Settings opens on the category rail");
  Action(window,"Down");
  Require((int)Field(window,"settingsCategory")==1,"Down selects the next settings category");
  for(var category=1;category<4;category++) Action(window,"Down");
  Action(window,"Play");Action(window,"Down");
  Require(Field(window,"settingsRow").ToString()=="ScanSpines" &&
      ((FrameworkElement)Field(window,"ScanSpinesRow")).Visibility==Visibility.Visible,
      "Controller reaches the missing left spine scan directly in Library settings ("+Field(window,"settingsRow")+")");
  Action(window,"Exit");
  for(var category=4;category>0;category--) Action(window,"Up");
  Action(window,"Play");
  Require(!(bool)Field(window,"settingsRailFocused"),"A opens the selected settings category");
  Action(window,"Down");Action(window,"Play");
  Require(angles.IsChecked==false&&boxes.IsChecked==false&&!boxes.IsEnabled,
      "Turning off angles automatically disables 3D boxes");
  var flatVisual=Invoke(window,"Box",game)!;
  var flat=Model((Grid)flatVisual.GetType().GetProperty("Element")!.GetValue(flatVisual)!);
  var surfaces=flat.Children.OfType<Model3DGroup>().Single().Children.OfType<GeometryModel3D>().ToArray();
  Require(surfaces.Length==1&&surfaces.All(surface=>((MeshGeometry3D)surface.Geometry).Positions.All(vertex=>vertex.Z==0)),
      "With boxes off the cover has a front face and no side or back mesh");
  Action(window,"Down");
  Action(window,"Down");
  Require(angles.IsChecked==false&&selectorRow.BorderBrush==Brushes.White,
      "Turning off angles keeps the Settings selection visible with the shelf selector off");
  Action(window,"Play");
  var stepMethod=row.GetType().GetMethod("TileStep",Flags)!;
  double Step() => (double)stepMethod.Invoke(row,[300d])!;
  var originalStep=Step();
  Action(window,"Down");Action(window,"Next");
  var spacing=(Slider)Field(window,"CoverSpacingSlider");
  Require(spacing.Value==105 && Step()>originalStep,"Controller increases the flat cover gap");
  Invoke(window,"SaveEffectStrength");
  using var json=System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(root,"effect-strength.json")));
  Require(!json.RootElement.GetProperty("StandardBoxes").GetBoolean()&&!json.RootElement.GetProperty("StandardAngles").GetBoolean()&&
      json.RootElement.GetProperty("StandardSelector").GetBoolean() &&
      json.RootElement.GetProperty("CoverSpacing").GetDouble()==105,"Standard appearance and spacing are saved");
  Action(window,"Exit");Action(window,"Exit");
  Invoke(window,"Render",false);
  await Task.Delay(750);
  Require(Outline(Cover(1))==1&&Yaw(Cover(2))==0,"Head-on covers and the visible selector work independently");
  bool Separated(object shelf)
  {
   var coverBounds=shelf.GetType().GetMethod("CoverBounds")!;
   var count=(int)Field(shelf,"count");
   var previous=Rect.Empty;
   var measured=0;
   for(var index=0;index<count;index++)
   {
    var bounds=(Rect)coverBounds.Invoke(shelf,[index,shelf])!;
    if(bounds.IsEmpty)continue;
    if(!previous.IsEmpty&&previous.Right>bounds.Left+.5)return false;
    previous=bounds;
    measured++;
   }
   return measured>1;
  }
  Require(Separated(row),"Head-on covers leave a gap with the selected cover enlarged");
  spacing.Value=0;
  await Task.Delay(350);
  var boundsMethod=row.GetType().GetMethod("CoverBounds")!;
  var visibleCovers=Enumerable.Range(1,(int)Field(row,"count")-1)
      .Select(index=>(Rect)boundsMethod.Invoke(row,[index,row])!).Where(bounds=>!bounds.IsEmpty).ToArray();
  Require(visibleCovers.Length>1 && visibleCovers.Zip(visibleCovers.Skip(1))
      .All(pair=>Math.Abs(pair.First.Right-pair.Second.Left)<1),"Zero spacing brings adjacent head-on covers edge to edge");
  spacing.Value=105;
  await Task.Delay(350);
  for(var step=0;step<4;step++)
  {
   Action(window,"Next");
   await Task.Delay(50);
   Require(Separated(row),"Head-on covers keep their gap while scrolling");
  }
  Action(window,"Down");
  await Task.Delay(750);
  Require(Separated(Field(window,"CollectionsRow")),"Head-on collection covers leave a gap");
  Action(window,"Exit");
  boxes.IsChecked=true;
  angles.IsChecked=true;
  selector.IsChecked=false;
 }
 static async Task CheckTrailerGallery(LauncherWindow window,string root)
 {
  var type=typeof(LauncherWindow);
  var galleryField=type.GetField("gallery",Flags)!;
  var indexField=type.GetField("galleryIndex",Flags)!;
  var aspectField=type.GetField("galleryTrailerAspect",Flags)!;
  var originalGallery=galleryField.GetValue(window);
  var originalIndex=indexField.GetValue(window);
  var strip=(Panel)Field(window,"MediaStrip");
  var originalTiles=strip.Children.Cast<UIElement>().ToArray();
  var itemType=type.Assembly.GetType("FakeSteam.Presentation.MediaItem")!;
  var originalItems=((System.Collections.IEnumerable)originalGallery!).Cast<object>().ToArray();
  var missing=new Uri(Path.Combine(root,"unavailable-image.jpg"));
  var fixtures=Array.CreateInstance(itemType,3);
  fixtures.SetValue(originalItems[0],0);
  fixtures.SetValue(Activator.CreateInstance(itemType,Flags|BindingFlags.Public,null,["Missing screenshot",missing,missing,false,null,false],null),1);
  fixtures.SetValue(Activator.CreateInstance(itemType,Flags|BindingFlags.Public,null,["Fixture trailer",missing,missing,true,null,false],null),2);
  var frame=(FrameworkElement)Field(window,"GalleryFrame");
  var slot=(FrameworkElement)Field(window,"GallerySlot");
  var stage=(FrameworkElement)Field(window,"GalleryStage");
  try
  {
   galleryField.SetValue(window,fixtures);
   strip.Children.Clear();
   for(var i=0;i<fixtures.Length;i++)Invoke(window,"AddThumbnail",i);
   var trailer=(Button)strip.Children[2];
   for(var attempt=0;attempt<100&&trailer.Content is not TextBlock;attempt++)await Task.Delay(20);
   Require(trailer.Content is TextBlock{Text:"Play trailer"}&&strip.Children[1].Visibility==Visibility.Collapsed,
      "Failed artwork leaves no broken thumbnail and the trailer remains selectable");
   Require((int)Invoke(window,"AdjacentGalleryIndex",0,1)! == 2,"Gallery navigation skips the missing screenshot");
   indexField.SetValue(window,2);
   aspectField.SetValue(window,4.0/3);
   Invoke(window,"SizeMediaViewer",false);
   window.UpdateLayout();
   Require(Math.Abs(frame.ActualWidth-frame.ActualHeight*4/3)<2&&frame.ActualWidth<slot.ActualWidth,
      "An inline 4:3 trailer fits its frame");
   // Change the layout mode directly so this fixture does not try to play the unavailable file.
   type.GetField("mediaExpanded",Flags)!.SetValue(window,true);
   var expanded=(FrameworkElement)Field(window,"ExpandedMediaControls");
   expanded.Visibility=Visibility.Visible;
   Invoke(window,"SizeMediaViewer",false);
   window.UpdateLayout();
   Require(Math.Abs(stage.ActualWidth-stage.ActualHeight*4/3)<2&&stage.ActualWidth<frame.ActualWidth,
      "An expanded 4:3 trailer fits its frame without squeezing the controls");
  }
  finally
  {
   galleryField.SetValue(window,originalGallery);
   indexField.SetValue(window,originalIndex);
   aspectField.SetValue(window,null);
   strip.Children.Clear();
   foreach(var tile in originalTiles)strip.Children.Add(tile);
   Invoke(window,"SetMediaExpanded",false,false);
  }
 }
 static async Task CheckBadgeRelease(LauncherWindow window,bool restart)
 {
  var library=(SteamLibrary)Field(window,"library");
  var choices=new[]{
   ("shortcut:11951939668838187008",new[]{"rumble pack","multiplayer"},new[]{"Rumble Pak","Multiplayer"}),
   ("shortcut:9875381594640875520",new[]{"expansion pack","1 player"},new[]{"Expansion Pak Required","1 Player"})
  };
  var details=(FrameworkElement)Field(window,"DetailsPanel");
  var poster=(Image)Field(window,"DetailPoster");
  var manage=(ListBox)Field(window,"ManagementItems");
  var liveAssets=(ThemeAssets)Field(window,"theme");
  var settings=(Settings)Field(window,"settings");
  foreach(var (key,ids,labels) in choices)
  {
   var baked=key==choices[1].Item1;
   var assets=liveAssets;
   var game=library.Collections.SelectMany(collection=>collection.Games).FirstOrDefault(game=>game.Key==key);
   if(baked)
   {
    // Use the saved reference poster even if its matching Steam shortcut has been replaced.
    game=new Game(key,"The Legend of Zelda: Majora's Mask",9875381594640875520,2299291453,true);
    var original=Path.GetFullPath("library-data/steam-artwork/custom/210639073");
    var grid=Path.Combine(settings.BaseDirectory,"steam-artwork","custom","badge-fixture");
    Directory.CreateDirectory(grid);
    foreach(var image in Directory.EnumerateFiles(original,"2299291453*.png"))
     File.Copy(image,Path.Combine(grid,Path.GetFileName(image)),true);
    var n64=new SteamCollection("badge-fixture-n64","Nintendo 64",[game]);
    assets=new ThemeAssets(settings,library with{UserDirectory=null,Collections=[n64]},
     new LauncherLog(Path.Combine(settings.BaseDirectory,"test.log")));
    typeof(ThemeAssets).GetField("CoverOverlaysEnabled",Flags)!.SetValue(assets,true);
   }
   if(game is null)throw new InvalidOperationException("Could not find the Racer shortcut in the Steam library.");
   window.GetType().GetField("theme",Flags)!.SetValue(window,assets);
   Invoke(window,"CloseDetails");
   window.GetType().GetField("toolGame",Flags)!.SetValue(window,game);
   Invoke(window,"OpenGameDetails");
   await window.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ContextIdle);
   Require(details.IsVisible&&poster.Source is not null,game.Name+" opens with its poster in the fullscreen launcher");
   string[]? Saved()=>(string[]?)Invoke(assets,"N64BadgeOverride",game);
   if(restart)
   {
    Require(Saved()?.SequenceEqual(ids)==true,game.Name+" retains the badge order after restarting the launcher");
    continue;
   }
   var raw=assets.SteamArt(game,SteamArtworkSlot.Poster);
   if(baked)Require((string?)Invoke(assets,"CoverArt",game)==raw,"Majora's Mask starts with its baked artwork");

   await Edit(labels.Reverse().ToArray(),save:true);
   Require(Saved()?.SequenceEqual(ids.Reverse())==true,game.Name+" saves a custom badge order");
   await Edit(labels,save:false);
   Require(Saved()?.SequenceEqual(ids.Reverse())==true,game.Name+" discards an unsaved reorder");
   await Edit(null,save:true);
   Require(Saved() is null,game.Name+" restores automatic badges");
   if(baked)Require((string?)Invoke(assets,"CoverArt",game)==raw,"Automatic mode restores the baked Majora's Mask cover");
   await Edit(labels,save:true);
   Require(Saved()?.SequenceEqual(ids)==true,game.Name+" saves the reordered badges");

   async Task Edit(string[]? orderedLabels,bool save)
   {
    Invoke(window,"OpenManagement","root");
    manage.SelectedItem=manage.Items.Cast<object>().Single(item=>
       (string?)item.GetType().GetProperty("Label")!.GetValue(item)=="Set N64 cover badges");
    Exception? error=null;
    var deadline=DateTime.UtcNow.AddSeconds(6);
    var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(35)};
    timer.Tick+=(_,_)=>{
     var sheet=window.OwnedWindows.OfType<Window>().FirstOrDefault(candidate=>candidate.Title=="N64 cover badges"&&candidate.IsLoaded);
     if(sheet is null)return;
     var preview=(Image)((Border)Field(sheet,"PreviewHost")).Child;
     if(preview.Source is null&&DateTime.UtcNow<deadline)return;
     timer.Stop();
     try
     {
      Require(preview.Source is BitmapSource,"Badge bar loads for "+game.Name);
      var rows=(ListBox)Field(sheet,"Rows");
      if(orderedLabels is null)
      {
       rows.SelectedItem="Use automatic badges";
       InvokeEnum(sheet,"Navigate","Play");
      }
      else
      {
       foreach(var label in rows.Items.OfType<CheckBox>().Select(toggle=>(string)toggle.Content).ToArray())
       {
        var toggle=rows.Items.OfType<CheckBox>().Single(toggle=>(string)toggle.Content==label);
        if((toggle.IsChecked==true)==orderedLabels.Contains(label))continue;
        rows.SelectedItem=toggle;
        InvokeEnum(sheet,"Navigate","Play");
       }
       rows.SelectedItem=rows.Items.OfType<CheckBox>().Single(toggle=>(string)toggle.Content==orderedLabels[0]);
       if(rows.Items.OfType<CheckBox>().First(toggle=>toggle.IsChecked==true)!=rows.SelectedItem)
        InvokeEnum(sheet,"Navigate","AddTrailer");
      }
      if(save)rows.SelectedItem="Save badges";
      InvokeEnum(sheet,"Navigate",save?"Play":"Exit");
     }
     catch(Exception ex){error=ex;sheet.Close();}
    };
    timer.Start();
    try{await ((Task)Invoke(window,"ChooseManagement")!).WaitAsync(TimeSpan.FromSeconds(15));}
    finally{timer.Stop();}
    if(error is not null)throw error;
    await window.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ContextIdle);
    Require(window.IsVisible&&details.IsVisible&&((Game)Field(window,"detailGame")).Key==key&&poster.Source is not null,
       (save?"Save":"Back")+" returns to the visible details page for "+game.Name);
   }
  }
 }
 static object? Invoke(object o,string name,params object[] args)=>o.GetType().GetMethod(name,Flags|BindingFlags.DeclaredOnly)!.Invoke(o,args);
 static void Action(object o,string action)=>InvokeEnum(o,"Execute",action);
 static void InvokeEnum(object o,string method,string value){var m=o.GetType().GetMethod(method,Flags)!;m.Invoke(o,new[]{Enum.Parse(m.GetParameters()[0].ParameterType,value)});}
 static void Require(bool condition,string message){if(!condition)throw new Exception(message);Console.WriteLine("PASS "+message);}
 static IEnumerable<DependencyObject> Descendants(DependencyObject node)
 {
  for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)
  {
   var child=VisualTreeHelper.GetChild(node,i);
   yield return child;
   foreach(var descendant in Descendants(child))yield return descendant;
  }
 }
 static async Task CheckDetailsBack(LauncherWindow window, Game game)
 {
  var details = (Grid)Field(window, "DetailsPanel");
  var transition = (Canvas)Field(window, "DetailCoverTransition");
  var menu = (ListBox)Field(window, "ManagementItems");
  var prompts = (Panel)Field(window, "DetailPrompts");
  var back = prompts.Children.OfType<Button>().Single(button => Equals(button.Tag, "B"));

  async Task OpenDetails()
  {
   typeof(LauncherWindow).GetField("toolGame", Flags)!.SetValue(window, game);
   Invoke(window, "OpenGameDetails");
   for (var attempt = 0; attempt < 50 && (!details.IsVisible || transition.IsVisible); attempt++) await Task.Delay(30);
   Require(details.IsVisible && !transition.IsVisible, "Details are ready to open a menu");
   window.UpdateLayout();
  }
  void Escape()
  {
   var focused = Keyboard.FocusedElement as UIElement ?? throw new InvalidOperationException("Keyboard focus was lost");
   focused.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(focused), Environment.TickCount, Key.Escape)
       { RoutedEvent = Keyboard.PreviewKeyDownEvent });
  }
  void ClickBack()
  {
   window.UpdateLayout();
   var point = back.TranslatePoint(new Point(back.ActualWidth / 2, back.ActualHeight / 2), window);
   var hit = window.InputHitTest(point) as DependencyObject;
   while (hit is Visual && hit != back) hit = VisualTreeHelper.GetParent(hit);
   Require(hit == back, "The visible Back glyph receives the pointer hit");
   back.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
  }

  await OpenDetails();
  Invoke(window, "OpenManagement", "root");
  Require(menu.IsKeyboardFocusWithin, "Management owns keyboard focus while open");
  Escape();
  Require(!(bool)Field(window, "managementOpen") && details.IsKeyboardFocusWithin, "Closing Management restores keyboard focus to details");
  Escape();
  Require(!details.IsVisible, "Esc leaves details after closing an inline menu");

  await OpenDetails();
  Invoke(window, "OpenManagement", "root");
  menu.SelectedItem = menu.Items.Cast<object>().Single(item => Equals(item.GetType().GetProperty("Action")!.GetValue(item), "launch-arguments"));
  _ = window.Dispatcher.BeginInvoke(DispatcherPriority.Background, new System.Action(() =>
      window.OwnedWindows.OfType<Window>().Single(sheet => sheet.Title.StartsWith("Launch options / ")).Close()));
  await (Task)Invoke(window, "ChooseManagement")!;
  await window.Dispatcher.InvokeAsync(() => {}, DispatcherPriority.ContextIdle);
  Require(details.IsKeyboardFocusWithin, "Closing an owned Launch Arguments dialog gives focus back to details");
  typeof(LauncherWindow).GetField("transitionDestination", Flags)!.SetValue(window, Field(window, "DetailPoster"));
  transition.Visibility = Visibility.Visible;
  ClickBack();
  Require(!details.IsVisible, "Back leaves details even if cover rendering has stalled");

  await OpenDetails();
  var refresh = (Task)Invoke(window, "RefreshLibrary", true)!;
  Require((bool)Field(window, "libraryRefreshing"), "The library scan is still running");
  ClickBack();
  Require(!details.IsVisible, "Back works immediately during a library scan");
  await refresh;
  Require(!details.IsVisible && Field(window, "detailGame") is null, "A scan finishing after Back leaves the details page closed");
 }

 static async Task CheckCoverMotion(LauncherWindow window,string root)
 {
  var layer=(Canvas)Field(window,"DetailCoverTransition");
  var host=(Grid)Field(window,"DetailCaseHost");
  var poster=(Image)Field(window,"DetailPoster");
  var angles=(CheckBox)Field(window,"StandardAnglesCheck");
  var standardBoxes=(CheckBox)Field(window,"StandardBoxesCheck");
  var xmbBoxes=(CheckBox)Field(window,"XmbBoxesCheck");
  var motion=typeof(LauncherWindow).Assembly.GetType("FakeSteam.Presentation.CarouselMotion")!;
  Require((bool)motion.GetProperty("Enabled")!.GetValue(null)!,"Windows animations are enabled for this transition check");
  (double Yaw,double Pitch) Rotation()
  {
   var viewport=Descendants(host).OfType<Viewport3D>().Single();
   var body=(Model3DGroup)((ModelVisual3D)viewport.Children[1]).Content;
   var rotations=((Transform3DGroup)body.Transform).Children.Cast<RotateTransform3D>().Select(rotate=>((AxisAngleRotation3D)rotate.Rotation).Angle).ToArray();
   return (rotations[0],rotations[1]);
  }
  void VerifyFit()
  {
   window.UpdateLayout();
   var model=Field(window,"detailCase");
   var measure=(Delegate)model.GetType().GetProperty("CoverBounds")!.GetValue(model)!;
   var bounds=(Rect)measure.DynamicInvoke(host,false)!;
   Require(Math.Abs(bounds.Height-poster.ActualHeight)<3,"The angled cover fills the details slot after its overlay is removed");
  }
  double HomeMediaYaw(bool xmb)
  {
   var row=Field(window,xmb?"XmbView":"Cases");
   var entry=Invoke(row,"ArtworkElement",0) as FrameworkElement;
   var view=Descendants(entry!).OfType<Viewport3D>().Last(view=>view.IsVisible);
   var model=view.Children.OfType<ModelVisual3D>().Last();
   return ((AxisAngleRotation3D)((RotateTransform3D)((Transform3DGroup)model.Transform).Children.Last()).Rotation).Angle;
  }
  static bool Painted(Image image)
  {
   var bitmap=(BitmapSource)image.Source;
   var stride=bitmap.PixelWidth*4;
   var data=new byte[stride*bitmap.PixelHeight];
   bitmap.CopyPixels(data,stride,0);
   return Enumerable.Range(0,data.Length/4).Count(pixel=>data[4*pixel+3]>100)>data.Length/80;
  }
  async Task VerifyTransfer(string name)
  {
   Require(layer.IsVisible,name+" starts a cover transfer");
   var moving=(Grid)layer.Children[0];
   var frames=moving.Children.OfType<Image>().ToArray();
   Require(Painted(frames[0]),name+" captures the departing cover");
   Require(Painted(frames[1]),name+" captures the arriving cover");
   var position=(TranslateTransform)((TransformGroup)moving.RenderTransform).Children[1];
   var from=new Point(position.X,position.Y);
   await Task.Delay(175);
   Require(layer.IsVisible&&(new Point(position.X,position.Y)-from).Length>10,name+" moves continuously between slots");
   if(name is "standard-enter" or "xmb-enter")Shot(window,Path.Combine(root,name+".png"));
   for(var attempt=0;attempt<25&&layer.IsVisible;attempt++)await Task.Delay(30);
   Require(!layer.IsVisible&&layer.Children.Count==0,name+" finishes and releases its overlay");
  }
  foreach(var (index,label) in new[]{(0,"standard"),(2,"xmb")})
  {
   Invoke(window,"ApplyTheme",index);
   Invoke(window,"ResetToHome");
   angles.IsChecked=true;
   standardBoxes.IsChecked=index==0;
   xmbBoxes.IsChecked=false;
   var move=index==0?"StepHorizontal":"MoveXmbGame";
   window.UpdateLayout();
   Require(Math.Abs(HomeMediaYaw(index==2)-20)<.01,label+" gives selected physical media the 20-degree pose");
   Invoke(window,move,1);
   window.UpdateLayout();
   await Task.Delay(460);
   Require(Math.Abs(HomeMediaYaw(index==2))<.01,label+" straightens physical media when another game is selected");
   if(index==2)
   {
    Invoke(window,move,-1);
    window.UpdateLayout();
    await Task.Delay(460);
   }
   Invoke(window,"OpenGameDetails");
   await VerifyTransfer(label+"-enter");
   Require(host.IsVisible&&poster.Visibility==Visibility.Hidden&&Rotation()==(20,0),label+" details settles at 20 degrees left-edge-forward");
   VerifyFit();
   Shot(window,Path.Combine(root,label+"-settled.png"));
   Action(window,"Exit");
   await VerifyTransfer(label+"-return");
   Require(!(bool)Field(window,"detailsOpen"),label+" returns to the same home view");
  }
  xmbBoxes.IsChecked=true;
  Invoke(window,"MoveXmbGame",1);
  window.UpdateLayout();
  await window.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ContextIdle);
  Invoke(window,"OpenGameDetails");
  await VerifyTransfer("xmb-box-enter");
  Require(Rotation()==(20,0),"XMB 3D box settles at the same angle");
  VerifyFit();
  Shot(window,Path.Combine(root,"xmb-box-settled.png"));
  Invoke(window,"ShowLaunchPoster",(Game)Field(window,"detailGame"));
  Invoke(window,"CaptureLaunchArtwork");
  var launchPoster=(Grid)Field(window,"LaunchPosterHost");
  Require(launchPoster.Children.OfType<Image>().Any(Painted)&&host.Opacity==0,"Game launch captures and hides the angled detail box");
  Invoke(window,"ClearLaunchPresentation");
  Require(host.Opacity==1,"Cancelling launch restores the angled detail box");
  Action(window,"Exit");
  await VerifyTransfer("xmb-box-return");
  xmbBoxes.IsChecked=false;
  angles.IsChecked=false;
  Invoke(window,"MoveXmbGame",-1);
  window.UpdateLayout();
  await window.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ContextIdle);
  Require(Math.Abs(HomeMediaYaw(true))<.01,"The selected XMB disc or cartridge stays straight with angled covers disabled");
  Invoke(window,"OpenGameDetails");
  await VerifyTransfer("flat-enter");
  Require(!host.IsVisible&&poster.IsVisible,"Turning off angled covers restores the flat details image");
  Action(window,"Exit");
  await VerifyTransfer("flat-return");
 }
 static void Shot(FrameworkElement view,string path){view.UpdateLayout();var image=new RenderTargetBitmap((int)view.ActualWidth,(int)view.ActualHeight,96,96,PixelFormats.Pbgra32);image.Render(view);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));using var file=File.Create(path);png.Save(file);}
}

