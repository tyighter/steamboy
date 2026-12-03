using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FakeSteam.Steam;
using FakeSteam.Windows;
namespace FakeSteam.Presentation;
public partial class LauncherWindow
{
    private bool openingWorkbench;
    private async Task ChooseAssetWorkbench(Window owner){
        var picker=new ControllerSheet(owner,"Asset workbench / choose a game",ThemeIndex,true);var games=new List<Game>();Game? selected=null;
        void Paint(){games=AllGames().Where(g=>LibrarySearch.Matches(g.Name,picker.Query.Text)).ToList();picker.SetRows(games.Select(g=>g.Name));picker.Status.Text="A Edit artwork | B Back | X Keyboard";}
        picker.RefreshOnQueryChange(Paint);picker.Chosen+=i=>{selected=games.ElementAtOrDefault(i);picker.Close();};Paint();picker.ShowDialog();if(selected is not null)await OpenAssetWorkbench(owner,selected);pad.Reset();
    }
    private async Task OpenAssetWorkbench(Window owner,Game game){
        if(theme is not {} assets||busy||openingWorkbench)return;
        CancelHover();
        StopGalleryMovie();
        GameArt art;
        openingWorkbench = true;
        try
        {
            using var activity = BeginArtworkActivity("Opening Asset Workbench…");
            art = await Task.Run(() => assets.Get(game), closing.Token);
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { return; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            log.Write($"Could not open Asset Workbench ({game.Key}): {ex.Message}");
            DetailStatus.Text = "Could not open Asset Workbench.";
            return;
        }
        finally { openingWorkbench = false; }
        if (closing.IsCancellationRequested) return;
        var sheet = new ControllerSheet(owner, "Asset workbench / " + game.Name, ThemeIndex);
        sheet.Width = Math.Max(sheet.Width, Math.Min(1280, owner.ActualWidth - 48));
        var stage = new Grid { Background = sheet.Palette.Inset, ClipToBounds = true };
        var previewPanel = new Grid();
        previewPanel.RowDefinitions.Add(new RowDefinition());
        previewPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        previewPanel.Children.Add(stage);
        var angleSlider = new Slider
        {
            Minimum = -85, Maximum = 65, TickFrequency = 1, IsSnapToTickEnabled = true,
            IsMoveToPointEnabled = true, Focusable = false, Margin = new Thickness(4, 10, 4, 0),
            Foreground = sheet.Palette.Ink
        };
        System.Windows.Automation.AutomationProperties.SetName(angleSlider, "View angle");
        Grid.SetRow(angleSlider, 1);
        previewPanel.Children.Add(angleSlider);
        var tabStrip = new System.Windows.Controls.Primitives.UniformGrid
        {
            Rows = 1, Margin = new Thickness(0, 12, 0, 0)
        };
        string[] tabNames = ["Front", "Left spine", "Right side", "Top", "Disc / Cartridge"];
        var tabs = new Button[tabNames.Length];
        var activeTab = 0;
        for (var i = 0; i < tabs.Length; i++)
        {
            var button = new Button
            {
                Content = tabNames[i], Focusable = false, Margin = new Thickness(0, 0, 4, 0),
                Padding = new Thickness(6, 8, 6, 8), Foreground = sheet.Palette.Ink
            };
            tabStrip.Children.Add(tabs[i] = button);
        }
        sheet.SetSidePreview(previewPanel, tabStrip);
        var depth=art.Depth;var rotation=art.SpineRotation;var rightRotation=art.RightSideRotation;var useLogo=false;var angle=0d;var mediaMode=false;var flatMode=false;var alignSpine=false;var alignment=art.Alignment;var moving=false;var saved=false;
        CancellationTokenSource? previewRequest = null;
        sheet.HandleNavigation = action => sheet.Working && action == PadAction.Exit;
        sheet.Closing += (_, e) => e.Cancel = sheet.Working && !closing.IsCancellationRequested;
        string? left=null,right=null,top=null,logo=null,shell=null;var template=CartridgeVisual.MediaTemplate(game,assets,library.Collections);double[] center=[0,0],label=[0,0];var diameter=1d;var labelScale=1d;CarouselVisual? visual=null;
        (byte[] Bytes, string Format)? posterDraft = null;
        BitmapSource? posterPreview = null;
        var colorDrafts = new List<string>();
        bool OriginalLogo(){try{var path=Path.Combine(assets.EditableSpineFolder(game),"spine.json");return File.Exists(path)&&JsonNode.Parse(File.ReadAllText(path))?["steamLogo"]?.GetValue<bool>()==true;}catch(Exception ex)when(ex is IOException or JsonException){return false;}}
        useLogo=OriginalLogo();
var ids=new List<string>();var labels=new List<string>();
        void LoadTemplate(){var node=CartridgeVisual.TemplateSettings(assets,template);center=node["CenterOffset"]?.Deserialize<double[]>()??[0,0];label=node["LabelOffset"]?.Deserialize<double[]>()??[0,0];diameter=node["DiameterScale"]?.GetValue<double>()??1;labelScale=node["LabelScale"]?.GetValue<double>()??1;shell=null;}
        void ResetDraft(){alignment=art.Alignment;depth=art.Depth;rotation=art.SpineRotation;rightRotation=art.RightSideRotation;useLogo=OriginalLogo();left=right=top=logo=null;posterDraft=null;posterPreview=null;}
        void SelectTab(int index)
        {
            if (sheet.Working || activeTab == index) return;
            activeTab = index;
            mediaMode = index == 4;
            flatMode = index == 1 && alignSpine;
            angle = index switch { 0 => 0, 1 => 65, 2 => -85, _ => angle };
            angleSlider.Value = angle;
            sheet.Rows.SelectedIndex = 0;
            Rows();
            Preview();
        }
        void Rows()
        {
            ids.Clear();
            labels.Clear();
            void Add(string id, string text) { ids.Add(id); labels.Add(text); }
            string Draft(string? path) => path is null ? "" : " | draft";

            switch (activeTab)
            {
                case 0:
                    Add("poster", "Choose front cover..." + (posterDraft is null ? "" : " | draft"));
                    Add("logo", "Choose Steam logo..." + Draft(logo));
                    break;
                case 1:
                    Add("left", "Choose left spine artwork..." + Draft(left));
                    Add("mode", "Preview: " + (flatMode ? "Flat spine alignment" : "Game box"));
                    Add("depth", $"Spine thickness: {depth:0.00}");
                    Add("rotation", $"Left spine rotation: {rotation}\u00B0");
                    Add("steam-logo", "Spine source: " + (useLogo ? "Live Steam logo" : "Current / chosen image"));
                    if (flatMode)
                    {
                        Add("spine-scale-x", $"Spine scale X: {1 + alignment.ScaleXDelta:P0}");
                        Add("spine-scale-y", $"Spine scale Y: {1 + alignment.ScaleYDelta:P0}");
                        Add("spine-x", $"Spine horizontal pan: {alignment.X:P0}");
                        Add("spine-y", $"Spine vertical pan: {alignment.Y:P1}");
                        Add("spine-reset", "Reset spine alignment");
                    }
                    break;
                case 2:
                    Add("right", "Choose right side artwork..." + Draft(right));
                    Add("right-rotation", $"Right side rotation: {rightRotation}\u00B0");
                    break;
                case 3:
                    Add("top", "Choose top artwork..." + Draft(top));
                    break;
                case 4:
                    Add("template", "Template: " + template);
                    Add("shell", "Choose template PNG..." + Draft(shell));
                    Add("center-x", $"Center X: {center[0]:P1}");
                    Add("center-y", $"Center Y: {center[1]:P1}");
                    Add("diameter", $"Disc diameter: {diameter:P0}");
                    Add("label-x", $"Label X: {label[0]:P1}");
                    Add("label-y", $"Label Y: {label[1]:P1}");
                    Add("label-scale", $"Label scale: {labelScale:P0}");
                    Add("motion", moving ? "Stop motion preview" : "Test motion preview");
                    break;
            }
            if (!mediaMode && !flatMode) Add("angle", $"View angle: {angle:0}\u00B0");
            Add("reset", mediaMode ? "Reset template draft" : "Reset box draft");
            Add("save", mediaMode ? "Save template (affects games using this template)" : "Save box / logo changes");
            angleSlider.Visibility = mediaMode || flatMode ? Visibility.Collapsed : Visibility.Visible;
            for (var index = 0; index < tabs.Length; index++)
            {
                tabs[index].Background = index == activeTab ? sheet.Palette.Selection : sheet.Palette.Tile;
                tabs[index].BorderBrush = index == activeTab ? sheet.Palette.Ink : sheet.Palette.Line;
                tabs[index].FontWeight = index == activeTab ? FontWeights.SemiBold : FontWeights.Normal;
            }
            sheet.SetRows(labels);
            sheet.PromptButtons["LB"].Content = "Previous tab";
            sheet.PromptButtons["RB"].Content = "Next tab";
            sheet.Status.Text = "Up / Down Select | Left / Right Adjust | A Choose / save | B Discard and close";
        }
        BitmapSource? Image(string? chosen,string? original,int width=0)=>assets.BoxImage(chosen??original,width);
        async void Preview()
        {
            previewRequest?.Cancel();
            using var request = CancellationTokenSource.CreateLinkedTokenSource(sheet.Lifetime.Token);
            previewRequest = request;
            var token = request.Token;
            sheet.ShowActivity(true);
            var media = mediaMode;
            var flat = flatMode;
            var groups = library.Collections;
            try
            {
                CarouselVisual? updated;
                if (media)
                {
                    updated = CartridgeVisual.CreateWithSurface(game, assets, groups, null,
                        new(template, shell, center.ToArray(), diameter, label.ToArray(), labelScale));
                }
                else
                {
                    var draft = (left, right, top, logo, posterPreview, useLogo, depth, rotation, rightRotation, alignment);
                    var corners = HasSharpCorners(game);
                    await Task.Delay(45, token);
                    updated = await GameCase.CreateAsync(() =>
                    {
                        var steamLogo = Image(draft.logo, assets.SteamArt(game, SteamArtworkSlot.Logo), 900);
                        return new(game.Name, draft.posterPreview ?? Image(null, art.Cover, 600),
                            draft.useLogo ? steamLogo : assets.SpineImage(draft.left ?? art.Spine),
                            draft.depth, false, draft.rotation, draft.useLogo || draft.left is null && art.SpineLogo,
                            corners, assets.CasePlatform(game, groups), steamLogo, assets.PokemonCollectionMember(game),
                            Image(draft.right, art.RightSide), Image(draft.top, art.TopSide), draft.left is not null || art.CustomSpine,
                            draft.alignment, draft.rightRotation, assets.HasDefaultCoverFrame(game, art.Cover));
                    }, flat, token);
                }
                token.ThrowIfCancellationRequested();
                visual?.Pose(0, false, false);
                stage.Children.Clear();
                moving = false;
                visual = updated;
                if (visual is null)
                {
                    stage.Children.Add(new TextBlock { Text = "Template unavailable. Choose another template.",
                        Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center });
                    return;
                }
                if (media)
                {
                    visual.SetOutline?.Invoke(false);
                    stage.Children.Add(new Viewbox { Stretch = Stretch.Uniform, Child = visual.Element });
                }
                else if (flat) stage.Children.Add(visual.Element);
                else
                {
                    visual.Element.Width = 270;
                    visual.Element.Height = 300;
                    stage.Children.Add(new Viewbox { Stretch = Stretch.Uniform, Child = visual.Element });
                    visual.Pose(angle, false, false);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or NotSupportedException)
            {
                log.Write($"Case preview ({game.Key}): {ex.Message}");
                if (!token.IsCancellationRequested) sheet.Status.Text = "Could not render the case preview.";
            }
            finally
            {
                if (ReferenceEquals(previewRequest, request))
                {
                    previewRequest = null;
                    if (!sheet.Working) sheet.ShowActivity(false);
                }
            }
        }
        string? Browse(string title){var picker=new ImageFilePicker(settings,log,pad,title){Owner=sheet,Topmost=true};if(picker.ShowDialog()!=true||picker.ResultPath is not {} file)return null;if(new FileInfo(file).Length>32*1024*1024||ThemeAssets.Image(file,64) is null)throw new IOException("Choose a valid image smaller than 32 MB.");return file;}
        void Adjust(int step){if(ids.ElementAtOrDefault(sheet.Rows.SelectedIndex) is not {} id)return;switch(id){case "angle":angleSlider.Value += step * 5;return;case "spine-scale-x":alignment=alignment with { ScaleXDelta=Math.Clamp(alignment.ScaleXDelta+step*.02,-.75,3) };break;
            case "spine-scale-y":alignment=alignment with { ScaleYDelta=Math.Clamp(alignment.ScaleYDelta+step*.02,-.75,3) };break;
            case "spine-x":alignment=alignment with { X=Math.Clamp(alignment.X+step*.01,-1,1) };break;
            case "spine-y":alignment=alignment with { Y=Math.Clamp(alignment.Y+step*.005,-1,1) };break;
            case "depth":depth=Math.Clamp(Math.Round(depth+step*.01,2),.12,.48);break;case "rotation":rotation=(rotation+step*90+360)%360;break;case "right-rotation":rightRotation=(rightRotation+step*90+360)%360;break;case "center-x":center[0]=Math.Clamp(center[0]+step*.001,-.25,.25);break;case "center-y":center[1]=Math.Clamp(center[1]+step*.001,-.25,.25);break;case "diameter":diameter=Math.Clamp(diameter+step*.01,.6,1.4);break;case "label-x":label[0]=Math.Clamp(label[0]+step*.005,-.5,.5);break;case "label-y":label[1]=Math.Clamp(label[1]+step*.005,-.5,.5);break;case "label-scale":labelScale=Math.Clamp(labelScale+step*.01,.5,1.5);break;default:return;}Rows();Preview();}
        angleSlider.ValueChanged += (_, change) =>
        {
            if (angle == change.NewValue) return;
            angle = change.NewValue;
            visual?.Pose(angle, false, false);
            Rows();
        };
        sheet.Command+=action=>{if(sheet.Working)return;if(action is PadAction.Previous or PadAction.Next)Adjust(action==PadAction.Next?1:-1);else if(action is PadAction.AddTrailer or PadAction.Details) SelectTab((activeTab + (action == PadAction.Details ? 1 : -1) + tabs.Length) % tabs.Length);};
        sheet.Chosen+=async i=>{if(ids.ElementAtOrDefault(i) is not {} id)return;try{switch(id){
            case "mode":
                alignSpine = !alignSpine;
                flatMode = alignSpine;
                Rows();Preview();break;
            case "spine-reset":alignment=default;Rows();Preview();break;
            case "steam-logo":useLogo=!useLogo;if(useLogo&&rotation==0)rotation=90;Rows();Preview();break;
            case "left": case "right": case "top":
                var source = ChooseWorkbenchImageSource(sheet, $"Choose {id} artwork",
                    new("Local files", "local-files"), new("LaunchBox", "launchbox"),
                    new("Game logo and background color", "logo-color"), new("Solid color", "solid-color"));
                var chosen = source switch
                {
                    0 => Browse($"Choose {id} artwork for {game.Name}"),
                    1 => PickLaunchBoxSpine(sheet, game),
                    2 => CreateColorFace(sheet, id, Image(logo, assets.SteamArt(game, SteamArtworkSlot.Logo), 900), depth, colorDrafts, includeLogo: true),
                    3 => CreateColorFace(sheet, id, null, depth, colorDrafts, includeLogo: false),
                    _ => null
                };
                if (chosen is null) break;
                if (id == "left")
                {
                    left = chosen;
                    useLogo = false;
                    if (source != 0) rotation = 0;
                    if (source == 3) alignment = default;
                }
                else if (id == "right") right = chosen;
                else top = chosen;
                Rows();Preview();break;
            case "poster":
                var posterSource = ChooseWorkbenchImageSource(sheet, "Choose front cover",
                    new("SteamGridDB", "steamgrid"), new("Local files", "local-files"));
                if (posterSource < 0) break;
                var poster = await ChooseArtwork(game, SteamArtworkSlot.Poster, "front cover", posterSource == 0, sheet);
                if (poster is not { } image) break;
                posterPreview = await Task.Run(() =>
                {
                    using var stream = new MemoryStream(image.Bytes, writable: false);
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.DecodePixelWidth = 600;
                    bitmap.StreamSource = stream;
                    bitmap.EndInit();
                    bitmap.Freeze();
                    return bitmap;
                }, closing.Token);
                posterDraft = image;
                Rows();Preview();break;
            case "logo":
                var logoSource = ChooseWorkbenchImageSource(sheet, "Choose game logo",
                    new("SteamGridDB", "steamgrid"), new("Local files", "local-files"));
                if (logoSource < 0) break;
                if (await ChooseArtwork(game, SteamArtworkSlot.Logo, "game logo", logoSource == 0, sheet) is { } logoDraft)
                    logo = await CacheSteamArtwork(logoDraft.Bytes, logoDraft.Format, closing.Token);
                Rows();Preview();break;
            case "shell":shell=Browse("Choose template PNG")??shell;Rows();Preview();break;
            case "template":var picker=new ControllerSheet(sheet,"Choose media template",ThemeIndex);var templates=CartridgeVisual.MediaTemplates;picker.SetRows(templates);picker.Rows.SelectedIndex=Math.Max(0,Array.IndexOf(templates,template));picker.Chosen+=n=>{template=templates[n];LoadTemplate();picker.Close();};picker.ShowDialog();Rows();Preview();break;
            case "motion":if(!moving){visual?.Pose(0,true,true);visual?.SetOutline?.Invoke(false);moving=true;}else{if(visual?.StopMotion is {} stop)await stop();else visual?.Pose(0,false,true);moving=false;}Rows();break;
            case "reset":if(mediaMode)LoadTemplate();else ResetDraft();Rows();Preview();break;
            case "save":
                sheet.Working = true;
                angleSlider.IsEnabled = false;
                previewRequest?.Cancel();
                sheet.ShowActivity(true);
                sheet.Status.Text = mediaMode ? "Saving the cartridge or disc template…"
                    : posterDraft is not null || logo is not null ? "Saving artwork to Steam…" : "Saving case artwork…";
                using (BeginArtworkActivity("Saving Asset Workbench changes…"))
                {
                if(mediaMode)
                {
                    await Task.Run(() =>
                    {
                        var path=Path.Combine(assets.CartridgeDirectory,"layout.json");var root=File.Exists(path)?JsonNode.Parse(File.ReadAllText(path))!.AsObject():new JsonObject();var entry=CartridgeVisual.TemplateSettings(assets,template);entry["CenterOffset"]=JsonSerializer.SerializeToNode(center);entry["DiameterScale"]=diameter;entry["LabelOffset"]=JsonSerializer.SerializeToNode(label);entry["LabelScale"]=labelScale;
                        if(shell is not null){var name=CartridgeVisual.TemplateFile(assets,template)??"workbench-"+ThemeAssets.CollectionFileKey(template)+".png";if(Path.GetFileName(name)!=name)throw new IOException("Template file must be inside the cartridge folder.");SaveWorkbenchImage(shell,Path.Combine(assets.CartridgeDirectory,name));}root[template]=entry;SaveWorkbenchJson(path,root);
                    }, closing.Token);
                }
                else
                {
                    if (posterDraft is { } posterArt)
                    {
                        await SaveSteamArtwork(game, SteamArtworkSlot.Poster, posterArt.Bytes, posterArt.Format, closing.Token);
                    }
                    if(logo is not null)await SaveSteamArtwork(game,SteamArtworkSlot.Logo,await File.ReadAllBytesAsync(logo,closing.Token),Path.GetExtension(logo)[1..],closing.Token);
                    sheet.Status.Text = "Saving case artwork…";
                    await Task.Run(() =>
                    {
                        var folder = assets.EditableSpineFolder(game);
                        if (left is not null) SaveWorkbenchImage(left, Path.Combine(folder, "left.png"));
                        if (right is not null) SaveWorkbenchImage(right, Path.Combine(folder, "right.png"));
                        if (top is not null) SaveWorkbenchImage(top, Path.Combine(folder, "top.png"));
                        var path=Path.Combine(folder,"spine.json");var node=File.Exists(path)?JsonNode.Parse(File.ReadAllText(path))!.AsObject():new JsonObject();node["depth"]=depth;node["rotation"]=rotation;node["rightRotation"]=rightRotation;node["logo"]=useLogo||left is null&&art.SpineLogo;node["steamLogo"]=useLogo;node.Remove("zoomDelta");node["scaleXDelta"]=alignment.ScaleXDelta;node["scaleYDelta"]=alignment.ScaleYDelta;node["panX"]=alignment.X;node["panY"]=alignment.Y;SaveWorkbenchJson(path,node);
                    }, closing.Token);
                }
                }
                saved = true;
                sheet.Working = false;
                sheet.Close();
                break;
            default:Adjust(1);break;
        }}catch(OperationCanceledException)when(closing.IsCancellationRequested){}
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or NotSupportedException or FormatException)
        {sheet.Working=false;angleSlider.IsEnabled=true;sheet.ShowActivity(false);sheet.Status.Text="Could not save / preview: "+ex.Message;log.Write(ex.ToString());}};
        for (var i = 0; i < tabs.Length; i++)
        {
            var index = i;
            tabs[i].Click += (_, _) => SelectTab(index);
        }
        LoadTemplate();Rows();Preview();try{sheet.ShowDialog();}finally
        {
            visual?.Pose(0,false,false);
            pad.Reset();
            foreach (var draft in colorDrafts)
                try { File.Delete(draft); }
                catch (IOException ex) { log.Write(ex.Message); }
                catch (UnauthorizedAccessException ex) { log.Write(ex.Message); }
        }
        if (saved && !closing.IsCancellationRequested)
        {
            using var activity = BeginArtworkActivity("Updating the box preview…");
            await RefreshEditedArtwork();
        }
    }
    private string? PickLaunchBoxSpine(Window owner, Game game, bool reviewing = false)
    {
        var picker = new ControllerSheet(owner, (reviewing ? "Review missing left spine / " : "LaunchBox spines / ") + game.Name, ThemeIndex);
        var image = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(12) };
        picker.SetSidePreview(new Border { Child = image, Background = picker.Palette.Inset });
        picker.Status.Text = "Looking up spine artwork...";
        LaunchBoxMedia.SpineImage[] candidates = [];
        CancellationTokenSource? request = null;
        string? previewPath = null;
        string? result = null;
        picker.Rows.SelectionChanged += async (_, _) =>
        {
            request?.Cancel();
            previewPath = null;
            image.Source = null;
            var index = picker.Rows.SelectedIndex;
            if (index < 0) return;
            if (index >= candidates.Length)
            {
                picker.Status.Text = "Select to skip this game. Back ends the review.";
                return;
            }
            using var load = CancellationTokenSource.CreateLinkedTokenSource(picker.Lifetime.Token);
            request = load;
            picker.Status.Text = "Loading preview...";
            try
            {
                var path = await gameMedia.ResolveScreenshot(candidates[index].Url, load.Token);
                var bitmap = await Task.Run(() => ThemeAssets.Image(path, 512), load.Token);
                if (load.IsCancellationRequested) return;
                image.Source = bitmap;
                previewPath = bitmap is null ? null : path;
                picker.Status.Text = bitmap is null ? "This image could not be loaded. Try another spine."
                    : reviewing ? "Select to approve this spine. Back ends the review." : "Select to use this spine in your draft.";
            }
            catch (OperationCanceledException) when (load.IsCancellationRequested) { }
            finally { if (ReferenceEquals(request, load)) request = null; }
        };
        picker.Loaded += async (_, _) =>
        {
            try
            {
                var entry = await gameMedia.LaunchBox.SpineEntry(game, picker.Lifetime.Token);
                if (picker.Lifetime.IsCancellationRequested) return;
                candidates = LaunchBoxMedia.PreferredSpines(entry?.Spines ?? []);
                if (candidates.Length == 0)
                {
                    picker.Status.Text = entry is null ? "No LaunchBox match. Use Fix match to choose one."
                        : "LaunchBox has no spine artwork for this match.";
                    return;
                }
                var rows = candidates.Select((spine, i) =>
                    string.IsNullOrWhiteSpace(spine.Region) ? $"Spine {i + 1}" : $"Spine {i + 1} / {spine.Region}");
                picker.SetRows(reviewing ? rows.Append("Skip this game") : rows);
            }
            catch (OperationCanceledException) when (picker.Lifetime.IsCancellationRequested) { }
        };
        picker.Chosen += index =>
        {
            if (reviewing && index == candidates.Length)
            {
                result = "";
                picker.Close();
                return;
            }
            if (previewPath is null) return;
            result = previewPath;
            picker.Close();
        };
        picker.ShowDialog();
        return result;
    }

    private string? CreateColorFace(Window owner, string face, BitmapSource? logo, double depth, List<string> drafts, bool includeLogo)
    {
        if (includeLogo && logo is null)
        {
            ChooseToolAction(owner, "No game logo is available", ["Back"]);
            return null;
        }
        var sheet = new ControllerSheet(owner, $"Choose {face} background color", ThemeIndex);
        var color = new WallpaperColorPicker(Colors.Black, includeLogo ? "Game logo background" : "Solid face color") { Width = double.NaN };
        sheet.Rows.Visibility = Visibility.Collapsed;
        sheet.SetPreview(color, Math.Max(180, sheet.Height - 150));
        sheet.HandleNavigation = action => { color.Navigate(action); return true; };
        Color? selected = null;
        color.Applied += value => { selected = value; sheet.Close(); };
        color.Cancelled += () => sheet.Close();
        sheet.ShowDialog();
        if (selected is not { } background) return null;

        var top = face == "top";
        const int longEdge = 900;
        var shortEdge = (int)Math.Round(longEdge * depth / (top ? 1.6 : 2.4));
        var width = top ? longEdge : shortEdge;
        var height = top ? shortEdge : longEdge;
        var drawing = new DrawingVisual();
        using (var canvas = drawing.RenderOpen())
        {
            canvas.DrawRectangle(new SolidColorBrush(background), null, new Rect(0, 0, width, height));
            if (logo is not null)
            {
                BitmapSource oriented = top ? logo : new TransformedBitmap(logo, new RotateTransform(face == "left" ? 90 : 270));
                var scale = Math.Min(width * .82 / oriented.PixelWidth, height * .72 / oriented.PixelHeight);
                var w = oriented.PixelWidth * scale;
                var h = oriented.PixelHeight * scale;
                canvas.DrawImage(oriented, new Rect((width - w) / 2, (height - h) / 2, w, h));
            }
        }
        var image = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        image.Render(drawing);
        var file = Path.Combine(Path.GetTempPath(), $"steamboy-color-face-{Guid.NewGuid():N}.png");
        drafts.Add(file);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var output = File.Create(file);
        encoder.Save(output);
        return file;
    }

    private void ScanSpinesClicked(object sender, RoutedEventArgs e) => OpenSpineScan();

    private void OpenSpineScan()
    {
        if (busy) return;
        CancelHover();
        StopGalleryMovie();
        var scan = new ControllerSheet(this, "Scan for missing left spines", ThemeIndex);
        scan.Working = true;
        scan.Status.Text = "Scanning the whole library for missing left spine images. Back stops the scan.";
        scan.Loaded += async (_, _) =>
        {
            try { scan.Status.Text = await ReviewMissingLeftSpines(scan, scan.Lifetime.Token); }
            catch (OperationCanceledException) when (scan.Lifetime.IsCancellationRequested) { }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
            {
                log.Write(ex.ToString());
                scan.Status.Text = "Could not finish the spine scan. " + ex.Message;
            }
            finally
            {
                if (scan.IsVisible)
                {
                    scan.Working = false;
                    scan.SetRows(["Done"]);
                }
            }
        };
        scan.Chosen += _ => scan.Close();
        scan.ShowDialog();
        pad.Reset();
    }

    private async Task<string> ReviewMissingLeftSpines(Window owner, CancellationToken token)
    {
        if (theme is not { } assets) return "Artwork is still loading.";
        var libraryGames = AllGames();
        var games = libraryGames.Where(game => assets.Get(game) is var art &&
            (art.SpineLogo || !File.Exists(art.Spine))).ToArray();
        if (games.Length == 0) return $"Scanned {libraryGames.Count} games. No missing left spine images.";
        await gameMedia.LaunchBox.Prepare(libraryGames, assets).WaitAsync(token);
        var queue = games.Where(game => gameMedia.LaunchBox.Get(game) is { Spines.Length: > 0 }).ToArray();
        var approved = 0;
        var skipped = 0;
        var unavailable = games.Length - queue.Length;
        var stopped = false;
        try
        {
            foreach (var game in queue)
            {
                token.ThrowIfCancellationRequested();
                var choice = PickLaunchBoxSpine(owner, game, reviewing: true);
                if (choice is null) { stopped = true; break; }
                if (choice.Length == 0) { skipped++; continue; }

                var folder = assets.EditableSpineFolder(game);
                var path = Path.Combine(folder, "spine.json");
                var options = File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path))!.AsObject() : new JsonObject();
                options["rotation"] = 0;
                options["logo"] = false;
                options["steamLogo"] = false;
                SaveWorkbenchImage(choice, Path.Combine(folder, "left.png"));
                SaveWorkbenchJson(path, options);
                approved++;
            }
        }
        finally
        {
            if (approved > 0) { await RefreshLibrary(true); Render(false); }
        }
        return $"{(stopped ? "Review stopped. " : "")}{games.Length} missing left spines. {approved} approved, {skipped} skipped, {unavailable} without LaunchBox artwork.";
    }

    private static void SaveWorkbenchJson(string path,JsonObject node){Directory.CreateDirectory(Path.GetDirectoryName(path)!);if(File.Exists(path))File.Copy(path,path+".previous",true);File.WriteAllText(path+".pending",node.ToJsonString(new JsonSerializerOptions{WriteIndented=true}));File.Move(path+".pending",path,true);}
    private static void SaveWorkbenchImage(string source,string destination){if(new FileInfo(source).Length>32*1024*1024)throw new IOException("Choose an image smaller than 32 MB.");var image=ThemeAssets.Image(source,0)??throw new IOException("Image could not be opened.");Directory.CreateDirectory(Path.GetDirectoryName(destination)!);if(File.Exists(destination))File.Copy(destination,destination+".previous",true);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));using(var file=File.Create(destination+".pending"))encoder.Save(file);File.Move(destination+".pending",destination,true);}
}
