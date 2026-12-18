using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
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
        Slider? angleSlider = null;
        var tabStrip = new System.Windows.Controls.Primitives.UniformGrid
        {
            Rows = 1, Margin = new Thickness(0, 12, 0, 0)
        };
        string[] tabNames = ["Front", "Left spine", "Right side", "Top", "Disc and cartridge"];
        var tabs = new Button[tabNames.Length];
        var activeTab = 0;
        var xmb = ThemeIndex == 2;
        for (var i = 0; i < tabs.Length; i++)
        {
            var button = new Button
            {
                Content = tabNames[i], Focusable = false, Margin = new Thickness(0, 0, 4, 0),
                Padding = new Thickness(6, 8, 6, 8), Foreground = sheet.Palette.Ink
            };
            if (sheet.ThemedButtons) button.FontSize = 17;
            tabStrip.Children.Add(tabs[i] = button);
        }
        sheet.SetSidePreview(stage, tabStrip, minimumControlsWidth: 236);
        var platformDepth = GameCase.PlatformDepth(assets.CasePlatform(game));
        var depth=art.Depth;var rotation=art.SpineRotation;var rightRotation=art.RightSideRotation;var useLogo=false;var angle=0d;var mediaMode=false;var flatMode=false;var alignment=art.Alignment;var saved=false;
        var sideEdits = art.SideEdits;
        GameCase.Face? SideFace() => activeTab is >= 1 and <= 3 ? (GameCase.Face)(activeTab - 1) : null;
        SpineAlignment FaceAlignment() => SideFace() switch { GameCase.Face.Left => alignment, GameCase.Face.Right => sideEdits.Right, _ => sideEdits.Top };
        CancellationTokenSource? previewRequest = null;
        sheet.Closing += (_, e) => e.Cancel = sheet.Working && !closing.IsCancellationRequested;
        string? left=null,right=null,top=null,logo=null;CarouselVisual? visual=null;
        var savedMediaCrop = assets.MediaCropFor(game);
        var mediaCrop = savedMediaCrop;
        string? mediaImageDraft = null;
        var savedSquare = assets.UsesSquareMedia(game);
        var useSquare = savedSquare;
        string? alternateDraft = null;
        var alternateCrop = MediaCrop.Centered;
        var wideArt = new Lazy<string?>(() => assets.MediaArtworkFor(game, false));
        var squareArt = new Lazy<string?>(() => assets.MediaArtworkFor(game, true));
        string? MediaPath() => mediaImageDraft ?? (useSquare ? squareArt : wideArt).Value;
        bool HasMediaArtwork() => MediaPath() is not null;
        var cropTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        var cropButtonTemplate = SettingsButtonTemplate(ThemeIndex, sheet.Palette.Selection, sheet.Palette.Ink);
        var iconButtonTemplate = new ControlTemplate(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
        var cropButtons = new Dictionary<string, Button[]>();
        var cropIcons = new Dictionary<string, BitmapSource>();
        var cropFocus = 0;
        SettingsControlOutline? cropOutline = null;
        AdornerLayer? cropOutlineLayer = null;
        (byte[] Bytes, string Format)? posterDraft = null;
        BitmapSource? posterPreview = null;
        var colorDrafts = new List<string>();
        bool OriginalLogo(){try{var path=Path.Combine(assets.EditableSpineFolder(game),"spine.json");return File.Exists(path)&&JsonNode.Parse(File.ReadAllText(path))?["steamLogo"]?.GetValue<bool>()==true;}catch(Exception ex)when(ex is IOException or JsonException){return false;}}
        useLogo=OriginalLogo();
        var ids = new List<string>();
        void ResetDraft(){alignment=art.Alignment;sideEdits=art.SideEdits;depth=art.Depth;rotation=art.SpineRotation;rightRotation=art.RightSideRotation;useLogo=OriginalLogo();left=right=top=logo=null;posterDraft=null;posterPreview=null;}
        void SelectTab(int index)
        {
            if (sheet.Working || activeTab == index) return;
            activeTab = index;
            mediaMode = index == 4;
            flatMode = false;
            angle = index switch { 1 or 3 => 65, 2 => -65, _ => 0 };
            sheet.Rows.SelectedIndex = 0;
            Rows();
            Preview();
        }
        void Rows()
        {
            var previous = sheet.Rows.SelectedIndex;
            ids.Clear();
            cropButtons.Clear();
            angleSlider = null;
            string Draft(string? path) => path is null ? "" : " | draft";
            var items = new List<ListBoxItem>();
            if (activeTab == 0)
            {
                items.Add(CropAction("Choose front cover…" + (posterDraft is null ? "" : " | draft"), "poster"));
                items.Add(CropAction("Choose Steam logo…" + Draft(logo), "logo"));
                items.Add(AngleRow());
                items.Add(CropAction("Reset box draft", "reset"));
                items.Add(CropAction("Save box / logo changes", "save"));
            }
            else
            {
                items.AddRange(CropRows());
                if (SideFace() is { } face)
                {
                    items.Add(AngleRow());
                    items.Add(CropAction(flatMode ? "Preview game box" : "Preview flat artwork", "mode"));
                    if (face == GameCase.Face.Left)
                    {
                        var mode = depth == platformDepth ? "Auto" : "Custom";
                        items.Add(CropAction($"Thickness: {depth / GameCase.UnitsPerMillimetre:0.#} mm ({mode})", "depth"));
                        items.Add(CropAction(useLogo ? "Use chosen spine image" : "Use live Steam logo", "steam-logo"));
                    }
                }
            }
            for (var index = 0; index < tabs.Length; index++)
            {
                var selected = index == activeTab;
                tabs[index].Background = selected ? sheet.PrimaryActionFill : sheet.ActionFill;
                tabs[index].BorderBrush = selected ? sheet.Palette.Focus : sheet.ThemedButtons ? Brushes.Transparent : sheet.Palette.Line;
                if (sheet.ThemedButtons) tabs[index].BorderThickness = new Thickness(selected ? 2 : 0);
                tabs[index].FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
            }
            sheet.Rows.ItemTemplate = null;
            sheet.ChooseOnDoubleClick = false;
            sheet.Rows.ItemsSource = items;
            sheet.Rows.SelectedIndex = Math.Clamp(previous, 0, items.Count - 1);
            sheet.PromptButtons["LB"].Content = "Previous tab";
            sheet.PromptButtons["RB"].Content = "Next tab";
            sheet.Status.Text = mediaMode
                ? mediaImageDraft is not null ? useSquare ? "Saving also updates the square cover in SteamBoy." : "Saving this image also updates the horizontal cover in Steam."
                    : HasMediaArtwork() ? "Use the D-pad to move and A to select. Drag or scroll the preview with a mouse."
                    : "Choose an image to start cropping."
                : activeTab == 1 ? "On Thickness, use Left and Right or the mouse wheel to adjust. Select it to restore the platform default."
                : "Use the D-pad to move and A to select. Use Left and Right to adjust View angle.";
        }
        List<ListBoxItem> CropRows()
        {
            var choose = CropAction("Choose image", mediaMode ? "art-image" : "face-image");
            ListBoxItem SquareToggle() => CropAction($"Use square art: {(useSquare ? "On" : "Off")}", "square-art");
            if (mediaMode && !HasMediaArtwork()) return [choose, SquareToggle(), CropAction("Save settings", "save")];
            List<ListBoxItem> rows =
            [
                choose,
                CropGroup("pan", "Pan", 3,
                    [("pan", 0, "Pan up", 0, 1, 0, .05, 0), ("pan", -90, "Pan left", 1, 0, .05, 0, 0),
                     ("pan", 180, "Pan down", 1, 1, 0, -.05, 0), ("pan", 90, "Pan right", 1, 2, -.05, 0, 0)]),
                CropGroup("zoom", "Zoom", 2,
                    [("zoom-out", 0, "Zoom out", 0, 0, 0, 0, -.10), ("zoom-in", 0, "Zoom in", 0, 1, 0, 0, .10)])
            ];
            if (!mediaMode)
                rows.Add(CropGroup("rotate", "Rotate", 2, [("rotate", 0, "Rotate clockwise", 0, 1, 0, 0, 0)]));
            else rows.Add(SquareToggle());
            rows.Add(CropAction("Reset crop", "art-reset"));
            rows.Add(CropAction(mediaMode ? mediaImageDraft is null ? "Save crop and settings" : useSquare ? "Save square image" : "Save image to Steam" : "Save", "save"));
            return rows;
        }
        ListBoxItem AngleRow()
        {
            ids.Add("angle");
            var label = new TextBlock { Text = $"View angle: {angle:0}°", FontSize = 17 };
            var slider = new Slider
            {
                Minimum = -85, Maximum = 65, TickFrequency = 1, IsSnapToTickEnabled = true,
                IsMoveToPointEnabled = true, Focusable = false, Margin = new Thickness(0, 5, 0, 0),
                Value = angle, Foreground = sheet.Palette.Ink
            };
            System.Windows.Automation.AutomationProperties.SetName(slider, "View angle");
            slider.ValueChanged += (_, change) =>
            {
                angle = change.NewValue;
                label.Text = $"View angle: {angle:0}°";
                if (flatMode)
                {
                    flatMode = false;
                    var mode = ids.IndexOf("mode");
                    if (mode >= 0 && sheet.Rows.Items[mode] is ListBoxItem { Content: Button button })
                        button.Content = "Preview flat artwork";
                    Preview();
                }
                else PosePreview();
            };
            angleSlider = slider;
            return new ListBoxItem { Padding = new Thickness(6, 4, 6, 4), Content = new StackPanel { Children = { label, slider } } };
        }
        ListBoxItem CropAction(string caption, string id)
        {
            ids.Add(id);
            var button = new Button
            {
                Content = caption, Focusable = false, Template = cropButtonTemplate, FontSize = 17,
                Padding = new Thickness(8, 4, 8, 4), MinHeight = 32,
                Background = sheet.ThemedButtons && id == "save" ? sheet.PrimaryActionFill : sheet.ActionFill,
                Foreground = sheet.Palette.Ink, BorderBrush = sheet.ThemedButtons ? Brushes.Transparent : sheet.Palette.Line,
                BorderThickness = new Thickness(sheet.ThemedButtons ? 0 : 1)
            };
            button.Click += (_, _) => _ = ChooseRow(ids.IndexOf(id));
            if (id == "depth") button.PreviewMouseWheel += (_, args) =>
            {
                if (sheet.Working) return;
                sheet.Rows.SelectedIndex = ids.IndexOf(id);
                Adjust(Math.Sign(args.Delta));
                args.Handled = true;
            };
            var row = new ListBoxItem { Content = button, Padding = new Thickness(6, 2, 6, 2) };
            if (sheet.ThemedButtons) row.Background = Brushes.Transparent;
            return row;
        }
        ListBoxItem CropGroup(string id, string caption, int columns,
            (string Icon, int Rotation, string Name, int Row, int Column, double X, double Y, double Zoom)[] controls)
        {
            ids.Add(id);
            var grid = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
            for (var i = 0; i < columns; i++) grid.ColumnDefinitions.Add(new ColumnDefinition());
            for (var i = 0; i <= controls.Max(control => control.Row); i++) grid.RowDefinitions.Add(new RowDefinition());
            var buttons = new Button[controls.Length];
            for (var i = 0; i < controls.Length; i++)
            {
                var (icon, rotation, name, row, column, x, y, zoom) = controls[i];
                if (!cropIcons.TryGetValue(icon, out var image))
                {
                    var path = $"Workbench/{icon}.png";
                    image = PackagedArtwork.Image(path);
                    if (xmb && PackagedArtwork.FindOverride(path) is null) image = XmbWorkbenchGlyph(image);
                    cropIcons.Add(icon, image);
                }
                var iconImage = new Image { Source = image, Width = 56, Height = 56, RenderTransformOrigin = new Point(.5, .5),
                    RenderTransform = new RotateTransform(rotation) };
                var button = new Button
                {
                    Content = iconImage,
                    ToolTip = name, Focusable = false, Template = xmb ? cropButtonTemplate : iconButtonTemplate,
                    Width = 56, Height = 56, Padding = new Thickness(0), Margin = new Thickness(0, 0, 6, 3),
                    Background = xmb ? sheet.ActionFill : Brushes.Transparent, BorderThickness = new Thickness(0)
                };
                button.Loaded += (_, _) => UpdateCropFocus();
                System.Windows.Automation.AutomationProperties.SetName(button, name);
                var index = i;
                button.Click += (_, _) =>
                {
                    sheet.Rows.SelectedIndex = ids.IndexOf(id);
                    FocusCropButton(index);
                    if (id == "rotate") RotateArtwork();
                    else NudgeCrop(x, y, zoom);
                };
                Grid.SetRow(button, row);
                Grid.SetColumn(button, column);
                grid.Children.Add(buttons[i] = button);
            }
            cropButtons.Add(id, buttons);
            return new ListBoxItem
            {
                Padding = new Thickness(6, 4, 6, 4),
                Background = Brushes.Transparent, BorderBrush = Brushes.Transparent,
                Content = new StackPanel { Children =
                    { new TextBlock { Text = caption, FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) }, grid } }
            };
        }
        void UpdateCropFocus()
        {
            var target = ids.ElementAtOrDefault(sheet.Rows.SelectedIndex) is { } id && cropButtons.TryGetValue(id, out var buttons)
                ? buttons[cropFocus] : null;
            var layer = target is null ? null : AdornerLayer.GetAdornerLayer(target);
            if (cropOutline?.AdornedElement == target && cropOutlineLayer == layer) return;
            ClearCropOutline();
            if (target is null || layer is null) return;
            cropOutlineLayer = layer;
            cropOutline = new SettingsControlOutline(target);
            layer.Add(cropOutline);
        }
        void ClearCropOutline()
        {
            if (cropOutline is not null) cropOutlineLayer?.Remove(cropOutline);
            cropOutline = null;
            cropOutlineLayer = null;
        }
        void FocusCropButton(int index)
        {
            cropFocus = index;
            UpdateCropFocus();
            if (ids.ElementAtOrDefault(sheet.Rows.SelectedIndex) is { } id && cropButtons.TryGetValue(id, out var controls))
                controls[index].BringIntoView();
        }
        bool NavigateCrop(PadAction action)
        {
            if (sheet.Working) return action == PadAction.Exit;
            if (action is not (PadAction.Up or PadAction.Down or PadAction.Previous or PadAction.Next)) return false;

            var rowIndex = sheet.Rows.SelectedIndex;
            var id = ids.ElementAtOrDefault(rowIndex);
            var vertical = action is PadAction.Up or PadAction.Down;
            var direction = action is PadAction.Down or PadAction.Next ? 1 : -1;
            if (!vertical && id is ("angle" or "depth"))
            {
                Adjust(direction);
                return true;
            }
            int? originColumn = null;
            if (id is not null && cropButtons.TryGetValue(id, out var controls))
            {
                var current = controls[cropFocus];
                var row = Grid.GetRow(current);
                var column = Grid.GetColumn(current);
                originColumn = column;
                var neighbor = controls.Select((control, index) => (Index: index,
                    Rows: Grid.GetRow(control) - row, Columns: Grid.GetColumn(control) - column))
                    .Where(candidate => vertical ? direction * candidate.Rows > 0 : direction * candidate.Columns > 0)
                    .OrderBy(candidate => Math.Abs(candidate.Rows)).ThenBy(candidate => Math.Abs(candidate.Columns))
                    .Select(candidate => (int?)candidate.Index).FirstOrDefault();
                if (neighbor is { } index)
                {
                    FocusCropButton(index);
                    return true;
                }
            }
            if (!vertical) return true;

            var nextRow = rowIndex + direction;
            if (ids.ElementAtOrDefault(nextRow) is not { } nextId) return true;
            sheet.Rows.SelectedIndex = nextRow;
            sheet.Rows.ScrollIntoView(sheet.Rows.SelectedItem);
            if (cropButtons.TryGetValue(nextId, out var nextControls))
            {
                var entry = nextControls.Select((button, index) => (Button: button, Index: index))
                    .OrderBy(candidate => direction * Grid.GetRow(candidate.Button))
                    .ThenBy(candidate => originColumn is { } column ? Math.Abs(Grid.GetColumn(candidate.Button) - column) : 0).First();
                FocusCropButton(entry.Index);
            }
            return true;
        }
        void NudgeCrop(double x, double y, double zoom)
        {
            if (mediaMode)
            {
                ChangeCrop(new(Math.Clamp(mediaCrop.X + x, -1, 1), Math.Clamp(mediaCrop.Y + y, -1, 1),
                    Math.Clamp(Math.Round(mediaCrop.Zoom + zoom, 2), 1, 4)));
                return;
            }
            var face = FaceAlignment();
            SetFaceAlignment(face with
            {
                X = Math.Clamp(face.X - x, -1, 1), Y = Math.Clamp(face.Y - y, -1, 1),
                ScaleXDelta = Math.Clamp(Math.Round(face.ScaleXDelta + zoom, 2), -.75, 3),
                ScaleYDelta = Math.Clamp(Math.Round(face.ScaleYDelta + zoom, 2), -.75, 3)
            });
        }

        void SetFaceAlignment(SpineAlignment value)
        {
            if (sheet.Working || FaceAlignment() == value) return;
            switch (SideFace())
            {
                case GameCase.Face.Left: alignment = value; break;
                case GameCase.Face.Right: sideEdits = sideEdits with { Right = value }; break;
                case GameCase.Face.Top: sideEdits = sideEdits with { Top = value }; break;
                default: return;
            }
            if (!cropTimer.IsEnabled) cropTimer.Start();
        }

        void RotateArtwork()
        {
            if (sheet.Working) return;
            int Clockwise(int value) => ((value + 90) % 360 + 360) % 360;
            switch (SideFace())
            {
                case GameCase.Face.Left: rotation = Clockwise(rotation); break;
                case GameCase.Face.Right: rightRotation = Clockwise(rightRotation); break;
                case GameCase.Face.Top: sideEdits = sideEdits with { TopRotation = Clockwise(sideEdits.TopRotation) }; break;
            }
            if (!cropTimer.IsEnabled) cropTimer.Start();
        }

        void ChangeCrop(MediaCrop crop)
        {
            if (!mediaMode || sheet.Working || mediaCrop == crop) return;
            mediaCrop = crop;
            if (!cropTimer.IsEnabled) cropTimer.Start();
        }
        BitmapSource? Image(string? chosen,string? original,int width=0)=>assets.BoxImage(chosen??original,width);
        void PosePreview()
        {
            var topFace = SideFace() == GameCase.Face.Top;
            visual?.Pose(topFace ? 0 : angle, false, false);
            if (topFace) visual?.SetPitch?.Invoke(angle);
        }
        async void Preview()
        {
            previewRequest?.Cancel();
            using var request = CancellationTokenSource.CreateLinkedTokenSource(sheet.Lifetime.Token);
            previewRequest = request;
            var token = request.Token;
            sheet.ShowActivity(true);
            var media = mediaMode;
            var flat = flatMode ? SideFace() : null;
            var groups = library.Collections;
            try
            {
                CarouselVisual? updated;
                if (media)
                {
                    updated = CartridgeVisual.CreateWithSurface(game, assets, groups, null,
                        new CartridgeVisual.MediaPreview(mediaCrop, MediaPath()));
                }
                else
                {
                    var draft = (left, right, top, logo, posterPreview, useLogo, depth, rotation, rightRotation, alignment, sideEdits);
                    var (type, coverColoredSides) = assets.BoxStyle(game, ArtworkCollectionContext);
                    await Task.Delay(45, token);
                    updated = await GameCase.CreateAsync(() =>
                    {
                        var steamLogo = Image(draft.logo, assets.SteamArt(game, SteamArtworkSlot.Logo), 900);
                        return new(game.Name, draft.posterPreview ?? Image(null, art.Cover, 600),
                            draft.useLogo ? steamLogo : assets.SpineImage(draft.left ?? art.Spine),
                            draft.depth, false, draft.rotation, draft.useLogo || draft.left is null && art.SpineLogo,
                            assets.HasSharpBoxCorners(game, type), assets.CasePlatform(game, groups), steamLogo, false,
                            Image(draft.right, art.RightSide), Image(draft.top, art.TopSide), draft.left is not null || art.CustomSpine,
                            draft.alignment, draft.rightRotation, assets.HasDefaultCoverFrame(game, art.Cover), type, coverColoredSides, draft.sideEdits);
                    }, flat, token);
                }
                token.ThrowIfCancellationRequested();
                visual?.Pose(0, false, false);
                stage.Children.Clear();
                visual = updated;
                if (visual is null)
                {
                    stage.Children.Add(new TextBlock { Text = "Preview unavailable", Foreground = sheet.Palette.Ink,
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
                    return;
                }
                if (media)
                {
                    visual.SetOutline?.Invoke(false);
                    stage.Children.Add(new Viewbox { Stretch = Stretch.Uniform, Child = visual.Element });
                }
                else if (flat is not null) stage.Children.Add(visual.Element);
                else
                {
                    visual.Element.Width = 270;
                    visual.Element.Height = 300;
                    stage.Children.Add(new Viewbox { Stretch = Stretch.Uniform, Child = visual.Element });
                    PosePreview();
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
        void Adjust(int step)
        {
            if (ids.ElementAtOrDefault(sheet.Rows.SelectedIndex) == "angle" && angleSlider is not null)
                angleSlider.Value += step * 5;
            else if (ids.ElementAtOrDefault(sheet.Rows.SelectedIndex) == "depth")
            {
                var millimetres = Math.Round(depth / GameCase.UnitsPerMillimetre) + step;
                depth = Math.Clamp(millimetres * GameCase.UnitsPerMillimetre, .12, .48);
                Rows(); Preview();
            }
        }
        cropTimer.Tick += (_, _) => { cropTimer.Stop(); if (!sheet.Working) Preview(); };
        sheet.Closed += (_, _) => { cropTimer.Stop(); ClearCropOutline(); };
        Point? cropDragStart = null;
        MediaCrop cropAtDragStart = default;
        SpineAlignment alignmentAtDragStart = default;
        bool CanDragCrop() => !sheet.Working && (mediaMode ? HasMediaArtwork() : SideFace() is not null);
        stage.MouseLeftButtonDown += (_, args) =>
        {
            if (!CanDragCrop() || !stage.CaptureMouse()) return;
            cropDragStart = args.GetPosition(stage);
            cropAtDragStart = mediaCrop;
            alignmentAtDragStart = FaceAlignment();
            args.Handled = true;
        };
        stage.MouseMove += (_, args) =>
        {
            if (cropDragStart is not { } start || !stage.IsMouseCaptured) return;
            var offset = args.GetPosition(stage) - start;
            var dx = 2 * offset.X / Math.Max(1, stage.ActualWidth);
            var dy = 2 * offset.Y / Math.Max(1, stage.ActualHeight);
            if (mediaMode) ChangeCrop(mediaCrop with { X = Math.Clamp(cropAtDragStart.X - dx, -1, 1), Y = Math.Clamp(cropAtDragStart.Y - dy, -1, 1) });
            else SetFaceAlignment(FaceAlignment() with { X = Math.Clamp(alignmentAtDragStart.X + dx, -1, 1), Y = Math.Clamp(alignmentAtDragStart.Y + dy, -1, 1) });
        };
        stage.MouseLeftButtonUp += (_, _) => { if (stage.IsMouseCaptured) stage.ReleaseMouseCapture(); };
        stage.LostMouseCapture += (_, _) => cropDragStart = null;
        stage.MouseWheel += (_, args) =>
        {
            if (!CanDragCrop()) return;
            NudgeCrop(0, 0, Math.Sign(args.Delta) * .10);
            args.Handled = true;
        };
        sheet.Rows.SelectionChanged += (_, _) => { cropFocus = 0; UpdateCropFocus(); };
        sheet.HandleNavigation = NavigateCrop;
        sheet.Command += action =>
        {
            if (sheet.Working) return;
            var step = action is PadAction.Next or PadAction.Details ? 1 : -1;
            if (action is PadAction.AddTrailer or PadAction.Details) SelectTab((activeTab + step + tabs.Length) % tabs.Length);
        };
        sheet.Chosen += i => _ = ChooseRow(i);
        async Task ChooseRow(int i)
        {
            if (sheet.Working || ids.ElementAtOrDefault(i) is not { } id) return;
            if (cropButtons.TryGetValue(id, out var buttons))
            {
                buttons[cropFocus].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                return;
            }
            try{switch(id){
            case "depth":
                depth = platformDepth;
                Rows(); Preview(); break;
            case "mode":
                flatMode = !flatMode;
                Rows();Preview();break;
            case "steam-logo":useLogo=!useLogo;if(useLogo&&rotation==0)rotation=90;Rows();Preview();break;
            case "face-image":
                var face = SideFace()!.Value;
                var faceName = face == GameCase.Face.Left ? "left spine" : face == GameCase.Face.Right ? "right side" : "top";
                var faceId = face.ToString().ToLowerInvariant();
                var source = ChooseWorkbenchImageSource(sheet, $"Choose {faceName} artwork",
                    new("SteamGridDB", "steamgrid"), new("Local files", "local-files"), new("LaunchBox", "launchbox"),
                    new("Game logo and background color", "logo-color"), new("Solid color", "solid-color"));
                string? chosen;
                if (source == 0)
                {
                    sheet.Working = true;
                    try
                    {
                        var slot = face == GameCase.Face.Top ? SteamArtworkSlot.Wide : SteamArtworkSlot.Poster;
                        var current = face switch { GameCase.Face.Left => left ?? art.Spine, GameCase.Face.Right => right ?? art.RightSide, _ => top ?? art.TopSide };
                        var replacement = await ChooseArtwork(game, slot, faceName + " artwork", true, sheet,
                            caseArtwork: true, caseArtworkPath: current);
                        chosen = replacement is { } faceArt
                            ? await CacheSteamArtwork(faceArt.Bytes, faceArt.Format, sheet.Lifetime.Token) : null;
                    }
                    finally { sheet.Working = false; }
                }
                else
                    chosen = source switch
                    {
                        1 => Browse($"Choose {faceName} artwork for {game.Name}"),
                        2 => PickLaunchBoxSpine(sheet, game),
                        3 => CreateColorFace(sheet, faceId, Image(logo, assets.SteamArt(game, SteamArtworkSlot.Logo), 900), depth, colorDrafts, includeLogo: true),
                        4 => CreateColorFace(sheet, faceId, null, depth, colorDrafts, includeLogo: false),
                        _ => null
                    };
                if (chosen is null) break;
                if (face == GameCase.Face.Left)
                {
                    left = chosen;
                    useLogo = false;
                    if (source != 1) rotation = 0;
                    if (source == 4) alignment = default;
                }
                else if (face == GameCase.Face.Right) right = chosen;
                else top = chosen;
                Rows();
                sheet.Rows.SelectedIndex = 1;
                Preview();break;
            case "poster":
                var posterSource = ChooseWorkbenchImageSource(sheet, "Choose front cover",
                    new("SteamGridDB", "steamgrid"), new("Local files", "local-files"));
                if (posterSource < 0) break;
                var poster = await ChooseArtwork(game, SteamArtworkSlot.Poster, "front cover", posterSource == 0, sheet);
                if (poster is not { } image) break;
                posterPreview = await Task.Run(() =>
                {
                    using var stream = new MemoryStream(image.Bytes, writable: false);
                    if (image.Format == "webp") return AnimatedArtwork.DecodePreview(stream, 600, 900,
                        () => new MemoryStream(image.Bytes, writable: false));
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.DecodePixelWidth = 600;
                    bitmap.StreamSource = stream;
                    bitmap.EndInit();
                    bitmap.Freeze();
                    return (BitmapSource)bitmap;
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
            case "square-art":
                useSquare = !useSquare;
                (mediaImageDraft, alternateDraft) = (alternateDraft, mediaImageDraft);
                (mediaCrop, alternateCrop) = (alternateCrop, mediaCrop);
                Rows();
                sheet.Rows.SelectedIndex = ids.IndexOf("square-art");
                Preview();
                break;
            case "art-image":
                var mediaSource = ChooseWorkbenchImageSource(sheet, "Choose disc or cartridge artwork",
                    new("SteamGridDB", "steamgrid"), new("Local files", "local-files"));
                if (mediaSource < 0) break;
                sheet.Working = true;
                try
                {
                    var replacement = await ChooseArtwork(game, useSquare ? SteamArtworkSlot.Square : SteamArtworkSlot.Wide, "disc or cartridge artwork", mediaSource == 0, sheet, mediaArtwork: true);
                    if (replacement is not { } mediaArt) break;
                    mediaImageDraft = await CacheSteamArtwork(mediaArt.Bytes, mediaArt.Format, sheet.Lifetime.Token);
                }
                finally { sheet.Working = false; }
                mediaCrop = MediaCrop.Centered;
                Rows();
                sheet.Rows.SelectedIndex = 1;
                Preview();
                break;
            case "art-reset":
                if (mediaMode) ChangeCrop(MediaCrop.Centered);
                else SetFaceAlignment(default);
                break;
            case "reset":ResetDraft();Rows();Preview();break;
            case "save":
                if (mediaMode && useSquare == savedSquare && mediaCrop == savedMediaCrop && mediaImageDraft is null) { sheet.Close(); break; }
                sheet.Working = true;
                if (angleSlider is not null) angleSlider.IsEnabled = false;
                previewRequest?.Cancel();
                sheet.ShowActivity(true);
                sheet.Status.Text = mediaMode ? mediaImageDraft is null ? "Saving crop…" : "Saving horizontal artwork to Steam…"
                    : posterDraft is not null || logo is not null ? "Saving artwork to Steam…" : "Saving case artwork…";
                using (BeginArtworkActivity("Saving Asset Workbench changes…"))
                {
                if(mediaMode)
                {
                    if (mediaImageDraft is { } draft)
                    {
                        var bytes = await File.ReadAllBytesAsync(draft, closing.Token);
                        if (useSquare) await SaveSquareArtwork(game, bytes, closing.Token);
                        else await SaveSteamArtwork(game, SteamArtworkSlot.Wide, bytes, Path.GetExtension(draft)[1..], closing.Token);
                    }
                    if (useSquare != savedSquare || mediaCrop != savedMediaCrop)
                        await Task.Run(() => assets.SaveMediaSettings(game, mediaCrop, useSquare), closing.Token);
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
                        var path = Path.Combine(folder, "spine.json");
                        var node = File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path))!.AsObject() : new JsonObject();
                        if (depth == platformDepth)
                        {
                            node.Remove("depth");
                            node.Remove("depthOverride");
                        }
                        else
                        {
                            node["depth"] = depth;
                            node["depthOverride"] = true;
                        }
                        node["rotation"] = rotation;
                        node["rightRotation"] = rightRotation;
                        node["logo"] = useLogo || left is null && art.SpineLogo;
                        node["steamLogo"] = useLogo;
                        node.Remove("zoomDelta");
                        node["scaleXDelta"] = alignment.ScaleXDelta;
                        node["scaleYDelta"] = alignment.ScaleYDelta;
                        node["panX"] = alignment.X;
                        node["panY"] = alignment.Y;
                        node["topRotation"] = sideEdits.TopRotation;
                        WriteAlignment("right", sideEdits.Right);
                        WriteAlignment("top", sideEdits.Top);
                        SaveWorkbenchJson(path, node);

                        void WriteAlignment(string face, SpineAlignment crop)
                        {
                            node[face + "ScaleXDelta"] = crop.ScaleXDelta;
                            node[face + "ScaleYDelta"] = crop.ScaleYDelta;
                            node[face + "PanX"] = crop.X;
                            node[face + "PanY"] = crop.Y;
                        }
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
        {sheet.Working=false;if(angleSlider is not null)angleSlider.IsEnabled=true;sheet.ShowActivity(false);sheet.Status.Text="Could not save / preview: "+ex.Message;log.Write(ex.ToString());}}
        for (var i = 0; i < tabs.Length; i++)
        {
            var index = i;
            tabs[i].Click += (_, _) => SelectTab(index);
        }
        Rows();Preview();try{sheet.ShowDialog();}finally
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
    private static BitmapSource XmbWorkbenchGlyph(BitmapSource icon)
    {
        // Keep the supplied white pictogram and let the XMB button draw its own surface.
        var source = new FormatConvertedBitmap(icon, PixelFormats.Bgra32, null, 0);
        var stride = source.PixelWidth * 4;
        var pixels = new byte[stride * source.PixelHeight];
        source.CopyPixels(pixels, stride, 0);
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var lightness = Math.Min(pixels[i], Math.Min(pixels[i + 1], pixels[i + 2]));
            pixels[i + 3] = (byte)(pixels[i + 3] * Math.Clamp((lightness - 40) / 215d, 0, 1));
            pixels[i] = pixels[i + 1] = pixels[i + 2] = 255;
        }
        var glyph = BitmapSource.Create(source.PixelWidth, source.PixelHeight, source.DpiX, source.DpiY,
            PixelFormats.Bgra32, null, pixels, stride);
        glyph.Freeze();
        return glyph;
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
        var games = await Task.Run(() => libraryGames.Where(game => assets.Get(game) is var art &&
            (art.SpineLogo || !File.Exists(art.Spine))).ToArray(), token);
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
            if (approved > 0) await RefreshEditedArtwork();
        }
        return $"{(stopped ? "Review stopped. " : "")}{games.Length} missing left spines. {approved} approved, {skipped} skipped, {unavailable} without LaunchBox artwork.";
    }

    private static void SaveWorkbenchJson(string path,JsonObject node){Directory.CreateDirectory(Path.GetDirectoryName(path)!);if(File.Exists(path))File.Copy(path,path+".previous",true);File.WriteAllText(path+".pending",node.ToJsonString(new JsonSerializerOptions{WriteIndented=true}));File.Move(path+".pending",path,true);}
    private static void SaveWorkbenchImage(string source,string destination)
    {
        var limit = Path.GetExtension(source).Equals(".webp", StringComparison.OrdinalIgnoreCase)
            ? SteamGridDb.MaxWebPBytes : SteamGridDb.MaxImageBytes;
        if (new FileInfo(source).Length > limit) throw new IOException($"Choose an image smaller than {limit / (1024 * 1024)} MB.");
        var image = ThemeAssets.Image(source,0) ?? throw new IOException("Image could not be opened.");
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        if (File.Exists(destination)) File.Copy(destination,destination+".previous",true);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using (var file=File.Create(destination+".pending")) encoder.Save(file);
        File.Move(destination+".pending",destination,true);
    }
}
