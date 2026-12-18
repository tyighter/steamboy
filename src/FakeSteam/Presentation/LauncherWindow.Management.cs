using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FakeSteam.Steam;
using FakeSteam.Windows;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private sealed record ManagementItem(string Label, string Action, string? Value = null, BitmapSource? Cover = null)
    {
        public bool HasSubmenu => Action is "add" or "remove" or "images" or "image";
        public string? Icon => (Action, Value) switch
        {
            ("steamgrid", _) => "M3,3 H10 V10 H3 Z M14,3 H21 V10 H14 Z M3,14 H10 V21 H3 Z M14,14 H21 V21 H14 Z",
            ("local-files", _) => "M2,7 V20 H22 V7 H12 L9,4 H2 Z M2,10 H22",
            ("launchbox", _) => "M3,6 L12,2 L21,6 V18 L12,22 L3,18 Z M3,6 L12,10 L21,6 M12,10 V22",
            ("logo-color", _) => "M3,20 L10,4 H14 L21,20 M6,14 H18",
            ("solid-color", _) => "M4,4 H20 V20 H4 Z M7,17 L17,7",
            ("add" or "new-collection", _) => "M2,7 V19 H22 V7 H12 L10,4 H2 Z M9.5,12.5 H14.5 M12,10 V15",
            ("remove", _) => "M2,7 V19 H22 V7 H12 L10,4 H2 Z M9.5,12.5 H14.5",
            ("images", _) or ("image", nameof(SteamArtworkSlot.Hero)) =>
                "M2,4 H22 V20 H2 Z M2,16 L8,10 L13,15 L16,12 L22,18 M17,8 H17.1",
            ("avatar-edit", _) => "M16,7 A4,4 0 1 1 8,7 A4,4 0 1 1 16,7 M4,21 V19 A8,6 0 0 1 20,19 V21 Z",
            ("avatar-account", _) => "M13,5 H21 V19 H13 M2,12 H16 M11,7 L16,12 L11,17",
            ("choose-trailer", _) => "M2,4 H22 V20 H2 Z M10,8 L16,12 L10,16 Z",
            ("workbench", _) => "M3,6 H21 M3,12 H21 M3,18 H21 M7,3 V9 M16,9 V15 M10,15 V21",
            ("match", _) => "M16,10 A6,6 0 1 1 4,10 A6,6 0 1 1 16,10 M14.5,14.5 L21,21",
            ("cartridge", _) => "M4,4 H20 L22,7 V19 H2 V7 Z M6,8 H18 V14 H6 Z M6,19 V21 M18,19 V21",
            ("n64-badges", _) => "M4,5 H14 L21,12 L13,20 L4,11 Z M8,9 H8.1 M9,10 L12,14 M12,14 L16,10",
            ("launch-arguments", _) => "M3,4 H21 V20 H3 Z M6,8 L10,12 L6,16 M12,16 H18",
            ("recomp-link", _) => "M10,8 L14,4 A4.25,4.25 0 0 1 20,10 L16,14 M8,10 L4,14 A4.25,4.25 0 0 0 10,20 L14,16 M8,16 L16,8",
            ("recomp-repair", _) => "M14,3 L11,6 L12,10 L16,11 L20,7 A6,6 0 0 1 13,15 L7,21 A2.8,2.8 0 0 1 3,17 L9,11 A6,6 0 0 1 14,3 Z",
            ("hide", _) => "M2,12 Q12,0 22,12 Q12,24 2,12 Z M9,12 A3,3 0 1 0 15,12 A3,3 0 1 0 9,12 M3,3 L21,21",
            ("uninstall", _) => "M3,6 H21 M9,6 V3 H15 V6 M5,6 L6,21 H18 L19,6 M10,10 V17 M14,10 V17",
            ("minimize", _) => "M3,4 H21 V20 H3 Z M8,15 H16",
            ("close-launcher", _) => "M3,4 H21 V20 H3 Z M8,8 L16,16 M16,8 L8,16",
            ("quit", _) => "M12,2 V11 M7,5 A8.5,8.5 0 1 0 17,5",
            ("cancel-quit", _) => "M9,5 L3,11 L9,17 M3,11 H17 A4,4 0 0 1 17,19 H14",
            ("image", nameof(SteamArtworkSlot.Poster)) => "M5,2 H19 V22 H5 Z M8,15 L11,11 L16,17 M15,7 H15.1",
            ("image", nameof(SteamArtworkSlot.Square)) => "M3,3 H21 V21 H3 Z M6,16 L10,11 L17,17 M16,8 H16.1",
            ("image", nameof(SteamArtworkSlot.Wide)) => "M2,6 H22 V18 H2 Z M2,14 L8,9 L13,14 L16,11 L22,16",
            ("image", nameof(SteamArtworkSlot.Logo)) => "M4,19 L9,5 H12 L17,19 M6,14 H15 M17,5 H21 M19,3 V7",
            ("image", nameof(SteamArtworkSlot.Icon)) => "M4,4 H20 V20 H4 Z M8,17 L12,7 L16,17 M10,13 H14",
            _ => null
        };
    }
    internal int DialogThemeIndex => ThemeIndex;
    internal DialogPalette MenuPalette => DialogPalette.For(ThemeIndex,
        ThemeIndex == 5 ? switchDark : ThemeIndex == 3 && BladesWhiteTextCheck.IsChecked == true,
        BladesGemCheck.IsChecked == true);
    private int artworkSlotIndex;
    private bool ManagementList => managementPage is "root" or "images" or "image-source";
    private int managementRootIndex;
    private bool managementOpen,managementWorking;
    private string managementPage="root";
    private Game? managementGame;
    private readonly Dictionary<(string Collection,string Game),(Game Entry,bool Add)> pendingCollectionEdits=[];
    private readonly Dictionary<string, SteamCollection?> pendingCollectionChanges = [];
    private SteamLibrary ApplyCollectionEdits(SteamLibrary snapshot)
    {
        lock(pendingCollectionEdits){
            var visible = snapshot.Collections.ToList();
            foreach (var (id, change) in pendingCollectionChanges.ToArray())
            {
                var exists = visible.Any(collection => collection.Id == id);
                if (exists == (change is not null)) { pendingCollectionChanges.Remove(id); continue; }
                if (change is not null) visible.Add(change);
                else visible.RemoveAll(collection => collection.Id == id);
            }
            var collections = visible.ToArray();
            foreach(var (key,edit) in pendingCollectionEdits.ToArray()){
                var index=Array.FindIndex(collections,c=>c.Id==key.Collection);if(index<0)continue;
                var collection=collections[index];
                if(collection.Games.Any(g=>g.Key==key.Game)==edit.Add){pendingCollectionEdits.Remove(key);continue;}
                var game = snapshot.Games.Concat(snapshot.Recent).FirstOrDefault(g=>g.Key==key.Game) ?? edit.Entry;
                collections[index] = ApplyMembership(collection, game, edit.Add);
            }
            return snapshot with{Collections=collections};
        }
    }
    private static SteamCollection ApplyMembership(SteamCollection collection, Game game, bool add)
    {
        var games = collection.Games.Where(member => member.Key != game.Key);
        if (add) games = games.Append(game);
        return collection with { Games = games.OrderBy(member => member.Name, StringComparer.CurrentCultureIgnoreCase).ToArray() };
    }
    private void DetailManageClicked(object sender,RoutedEventArgs e){SetDetailFocus(DetailFocus.Manage);OpenManagement();}
    private void DetailConfirmClicked(object sender, RoutedEventArgs e)
    {
        if (detailFocus == DetailFocus.Manage) OpenManagement();
        else if (detailFocus == DetailFocus.Controller) _ = OpenSteamControllerSettings();
        else DetailPlayClicked(sender, e);
    }
    private void ApplyManagementPalette()
    {
        ManagementCard.MinHeight = 0;
        ManagementCard.MaxWidth = 620;
        ManagementCard.MaxHeight = 700;
        ManagementItems.Height = double.NaN;
        var palette = MenuPalette;
        ManagementCard.CornerRadius = palette.FrameRadius;
        var xmb = ThemeIndex == 2;
        ManagementCard.Background = xmb ? SettingsBrush("#ED0B203F") : palette.Surface;
        ManagementCard.BorderBrush = xmb ? SettingsBrush("#6394CEFD") : palette.Line;
        ManagementTitle.FontWeight = xmb ? FontWeights.Light : FontWeights.SemiBold;
        ManagementCard.SetValue(System.Windows.Documents.TextElement.ForegroundProperty, palette.Ink);
        ManagementItems.Foreground = palette.Ink;
        ManagementGame.Foreground = palette.Muted;
        palette.Apply(ManagementCard.Resources);
        ManagementCard.Resources["PromptInk"] = palette.Ink;
        foreach (var button in SettingsDescendants(ManagementCard).OfType<Button>())
        {
            button.Style = (Style)FindResource(ThemeIndex == 3 ? "BladesPrompt" : "XboxPrompt");
            button.Foreground = palette.Ink;
        }
        ApplyManagementTilePalette(ManagementCard.Resources, palette);
    }

    private void ApplyManagementTilePalette(ResourceDictionary resources, DialogPalette palette)
    {
        resources["ManagementIconInk"] = ThemeIndex == 5 ? palette.Accent : palette.Ink;
        resources["ManagementTileFill"] = ThemeIndex == 2 ? Brushes.Transparent : palette.Tile;
        resources["ManagementTileLine"] = ThemeIndex is 0 or 2 or 5 ? Brushes.Transparent : palette.Line;
        resources["ManagementTileRadius"] = ThemeIndex switch { 1 => new CornerRadius(6), 5 => new CornerRadius(16), _ => palette.Radius };
        resources["ManagementSelection"] = ThemeIndex == 2 ? SettingsBrush("#1A93D3FF") : palette.Selection;
        resources["ManagementFocusLine"] = ThemeIndex == 2 ? SettingsBrush("#5593D3FF") : palette.Focus;
        if (ThemeIndex == 2) resources["ManagementFocusGlow"] = XmbMenu.ColumnSelectionGlow;
        else resources.Remove("ManagementFocusGlow");
    }

    private void OpenQuitMenu()
    {
        ApplyManagementPalette();
        managementOpen = true;
        managementPage = "quit";
        ManagementTitle.Text = "Leave SteamBoy";
        ManagementGame.Text = "";
        ManagementStatus.Text = "Close launcher keeps SteamBoy running in the background.";
        ManagementItems.ItemsSource = null;
        ManagementItems.ItemsPanel = (ItemsPanelTemplate)ManagementItems.Resources["TwoColumnTiles"];
        ManagementItems.ItemTemplate = (DataTemplate)ManagementItems.Resources["ManagementTile"];
        ManagementItems.ItemsSource = new ManagementItem[]
        {
            new("Minimize", "minimize"),
            new("Close launcher", "close-launcher"),
            new("Quit completely", "quit"),
            new("Cancel", "cancel-quit")
        };
        ManagementLayer.Visibility = Visibility.Visible;
        ManagementItems.SelectedIndex = 0;
        ManagementItems.Focus();
    }

    private int ChooseWorkbenchImageSource(Window owner, string title, params ManagementItem[] items) =>
        ChooseManagementTile(owner, title, items);

    private int ChooseManagementTile(Window owner, string title, ManagementItem[] items, string? status = null)
    {
        var sheet = new ControllerSheet(owner, title, ThemeIndex);
        sheet.Height = Math.Min(sheet.Height, (items.Length > 2 ? 390 : 285) + (status is null ? 0 : 36));
        if (status is not null)
        {
            sheet.Width = Math.Min(sheet.Width, 620);
            sheet.Heading.TextTrimming = TextTrimming.CharacterEllipsis;
            sheet.Status.Text = status;
            sheet.Status.Foreground = sheet.Palette.Muted;
        }
        ConfigureManagementTiles(sheet, items, status is not null);
        var choice = -1;
        sheet.Chosen += index => { choice = index; sheet.Close(); };
        sheet.ShowDialog();
        pad.Reset();
        return choice;
    }

    private void ConfigureManagementTiles(ControllerSheet sheet, ManagementItem[] items, bool useTilePalette)
    {
        sheet.Rows.Margin = new Thickness(0, 12, 0, 0);
        sheet.Rows.ItemsPanel = (ItemsPanelTemplate)ManagementItems.Resources["TwoColumnTiles"];
        sheet.Rows.ItemTemplate = (DataTemplate)ManagementItems.Resources["ManagementTile"];
        if (sheet.ThemedButtons || useTilePalette)
        {
            ApplyManagementTilePalette(sheet.Resources, sheet.Palette);
            sheet.Rows.ItemContainerStyle = ManagementItems.ItemContainerStyle;
        }
        sheet.Rows.ItemsSource = items;
        sheet.Rows.SelectedIndex = 0;
        sheet.PromptButtons["LB"].Visibility = sheet.PromptButtons["RB"].Visibility = Visibility.Collapsed;
        sheet.HandleNavigation = action =>
        {
            if (action is not (PadAction.Previous or PadAction.Next or PadAction.Up or PadAction.Down)) return false;
            var index = sheet.Rows.SelectedIndex;
            sheet.Rows.SelectedIndex = MoveTileSelection(action, index, items.Length, 2);
            if (sheet.Rows.SelectedItem is { } item) sheet.Rows.ScrollIntoView(item);
            return true;
        };
        sheet.ChooseOnDoubleClick = false;
        sheet.Rows.PreviewMouseLeftButtonUp += (_, args) =>
        {
            if (args.OriginalSource is not DependencyObject hit ||
                ItemsControl.ContainerFromElement(sheet.Rows, hit) is not ListBoxItem tile) return;
            args.Handled = true;
            if (args.ClickCount == 1) sheet.ChooseRow(sheet.Rows.ItemContainerGenerator.IndexFromContainer(tile));
        };
    }

    private void SetupHomeManagement()
    {
        Cases.ManageRequested += index => ManageHomeGame(() => FocusGame(Shelf.Recent, index));
        MembersRow.ManageRequested += index => ManageHomeGame(() => FocusGame(Shelf.Members, index));
        XmbView.ManageRequested += index => ManageHomeGame(() => xmbGameIndex = index);
        BladesView.ManageRequested += focus => ManageHomeGame(() => bladesFocus = focus);
        HorizonView.ManageRequested += index => ManageHomeGame(() => horizonIndex = index);
        SwitchView.ManageRequested += index => ManageHomeGame(() => switchIndex = index);
        AdventureHost.MouseRightButtonDown += (_, e) =>
        {
            if (adventure?.CurrentGame is null) return;
            e.Handled = true;
            ManageHomeGame();
        };
    }

    private void ManageHomeGame(Action? focusTile = null)
    {
        if (!startupComplete || busy || desktopMode || detailsOpen || settingsOpen || managementOpen ||
            collectionOpening || collectionClosing || CoverTransitionActive || ReleaseNotesPanel.IsVisible ||
            screenshotReview is not null || matchRequest is not null || pointerGesture) return;

        // Right-click can target a different tile. Keep the selection in sync for submenus and Back.
        focusTile?.Invoke();
        if (Selected is null) return;
        CancelHover(animate: false);
        if (focusTile is not null) Render(false);
        OpenManagement();
    }

    private List<ManagementItem> GameManagementItems(Game game)
    {
        var items = new List<ManagementItem>();
        items.Add(new("Add to collection","add"));items.Add(new("Remove from collection","remove"));items.Add(new("Set images","images"));items.Add(new("Asset workbench","workbench"));
        items.Add(new("Set cartridge / disc", "cartridge"));
        items.Add(new("Choose trailer", "choose-trailer"));
        items.Add(new("Fix match", "match"));
        items.Add(new("Hide from SteamBoy", "hide"));
        if (theme?.HasN64Cover(game) == true) items.Add(new("Set N64 cover badges", "n64-badges"));
        if (game.IsShortcut)
        {
            items.Add(new("Launch arguments", "launch-arguments"));
            items.Add(new(detailGame?.Key != game.Key || detailLauncher?.RecompProject is null ? "Link to Recomp Project" : "Change Recomp Link", "recomp-link"));
            if (detailGame?.Key == game.Key && detailLauncher?.CanRepair == true)
                items.Add(new("Repair Recomp Shortcut", "recomp-repair"));
        }
        if(!game.IsShortcut&&!(Selected?.Key == game.Key && GameActionLabel == "Resume")&&SteamInstallation.Read(game,library.Libraries) is { } state&&(state.Installed||state.Installing))items.Add(new("Uninstall from Steam","uninstall"));
        return items;
    }

    private void OpenManagement(string page="root")
    {
        if (busy || (managementOpen ? managementGame : Selected) is not { } game) return;
        ApplyManagementPalette();
        var returningToRoot = page == "root" && managementOpen && managementPage != "root";
        if (page != "root" && managementPage == "root") managementRootIndex = ManagementItems.SelectedIndex;
        managementGame=game;managementOpen=true;managementPage=page;ManagementLayer.Visibility=Visibility.Visible;
        ManagementGame.Text=game.Name;ManagementStatus.Text="";
        var items=new List<ManagementItem>();
        if(page=="root"){
            ManagementTitle.Text="Manage game";
            items.AddRange(GameManagementItems(game));
        }else if(page is "add" or "remove"){
            ManagementTitle.Text=page=="add"?"Add to collection":"Remove from collection";
            if (page == "add") items.Add(new("New collection…", "new-collection"));
            items.AddRange(library.Collections.Where(c=>!c.IsInstalledSteam && c.Games.Any(g=>g.Key==game.Key)==(page=="remove")).Select(c=>new ManagementItem(c.Name,page+"-collection",c.Id, theme?.BoxImage(theme.CollectionCover(c), 240))));
            if(items.Count==0)ManagementStatus.Text=page=="add"?"This game is already in every available collection.":"This game is not in any collection.";
        }else{
            ManagementTitle.Text="Set images";
            items.Add(new("Poster · vertical cover","image",nameof(SteamArtworkSlot.Poster)));items.Add(new("Horizontal cover · cartridge / disc","image",nameof(SteamArtworkSlot.Wide)));
            items.Add(new("Hero background","image",nameof(SteamArtworkSlot.Hero)));items.Add(new("Game logo","image",nameof(SteamArtworkSlot.Logo)));
            items.Add(new("Game icon", "image", nameof(SteamArtworkSlot.Icon)));
            items.Add(new("Square cover", "image", nameof(SteamArtworkSlot.Square)));
        }
        ManagementItems.ItemsSource = null;
        if (ManagementList)
        {
            ManagementCard.MaxWidth = 480;
            ManagementCard.MaxHeight = 780;
            ManagementCard.Resources["ManagementTileFill"] = Brushes.Transparent;
            ManagementCard.Resources["ManagementTileLine"] = Brushes.Transparent;
        }
        ManagementItems.ItemsPanel = (ItemsPanelTemplate)ManagementItems.Resources[ManagementList ? "ManagementList" : "ManagementGrid"];
        ManagementItems.ItemTemplate = (DataTemplate)ManagementItems.Resources[ManagementList ? "ManagementRow" : "CollectionManagementTile"];
        ManagementItems.ItemsSource = items;
        ManagementItems.SelectedIndex = items.Count == 0 ? -1
            : returningToRoot ? Math.Clamp(managementRootIndex, 0, items.Count - 1) : 0;
        ManagementItems.Focus();
    }
    private void CloseManagement()
    {
        var wasOpen = managementOpen;
        managementTap = null;
        ManagementCard.MinHeight = 0;
        ManagementItems.Height = double.NaN;
        managementOpen = false;
        managementWorking = false;
        managementGame = null;
        ManagementLayer.Visibility = Visibility.Collapsed;
        ManagementItems.ItemsSource = null;
        if (!wasOpen) return;
        if (detailsOpen) RestoreDetailsInput();
        else if (managementPage != "quit") Dispatcher.BeginInvoke(new Action(UpdateSelectionPreview));
    }
    private void NavigateManagement(PadAction action){
        if(managementWorking)return;
        if(action==PadAction.Settings){CloseManagement();Execute(action);return;}
        if(action==PadAction.Exit){
            if(managementPage is "root" or "quit")CloseManagement();
            else if (managementPage == "image-source")
            {
                OpenManagement("images");
                ManagementItems.SelectedIndex = artworkSlotIndex;
            }
            else OpenManagement();
            return;
        }
        if (action == PadAction.Play) { _ = ChooseManagement(); return; }
        var count = ManagementItems.Items.Count;
        if (count == 0) return;
        var index = Math.Max(0, ManagementItems.SelectedIndex);
        var columns = ManagementList ? 1 : managementPage == "quit" ? 2 : 3;
        ManagementItems.SelectedIndex = MoveTileSelection(action, index, count, columns);
    }

    private static int MoveTileSelection(PadAction action, int index, int count, int columns)
    {
        var column = index % columns;
        return action switch
        {
            PadAction.Previous when column > 0 => index - 1,
            PadAction.Next when column < columns - 1 && index + 1 < count => index + 1,
            PadAction.Up when index >= columns => index - columns,
            PadAction.Down when index / columns < (count - 1) / columns => Math.Min(index + columns, count - 1),
            _ => index
        };
    }
    private bool ConfirmArtwork(Window owner, Game game, SteamArtworkSlot slot, BitmapSource replacement,
        bool mediaArtwork = false, string? caseArtwork = null, string? caseArtworkPath = null)
    {
        var accepted = false;
        var workbenchArtwork = mediaArtwork || caseArtwork is not null;
        var localArtwork = slot == SteamArtworkSlot.Square;
        var label = caseArtwork ?? (mediaArtwork ? "disc or cartridge artwork" : slot.ToString());
        var sheet = new ControllerSheet(owner, $"Preview {label} / {game.Name}", ThemeIndex);
        SteamGridDbPicker.WidenLandscapeViewer(sheet, owner, slot);
        sheet.Preview.Visibility = Visibility.Visible;
        sheet.Preview.Height = Math.Clamp(sheet.Height - 330, 80, 430);
        AnimatedArtwork.Watch(sheet.Preview);
        sheet.Preview.Source = replacement;
        sheet.PromptButtons["LB"].Visibility = sheet.PromptButtons["RB"].Visibility = Visibility.Collapsed;
        sheet.SetRows([workbenchArtwork ? "Use this image" : localArtwork ? "Save this image in SteamBoy" : "Use this image in Steam",
            "Show current image", "Show replacement image", "Cancel"]);
        sheet.Status.Text = workbenchArtwork ? "Use this image to adjust the crop in Asset Workbench. B cancels."
            : localArtwork ? "Review the square cover. B cancels." : "Review before replacing Steam artwork. B cancels.";
        sheet.Chosen += i =>
        {
            if (i == 0 || i == 3)
            {
                accepted = i == 0;
                sheet.Close();
            }
            else
            {
                sheet.Preview.Source = i == 1
                    ? theme?.BoxImage(caseArtwork is not null ? caseArtworkPath :
                        (mediaArtwork && slot == SteamArtworkSlot.Wide ? theme.MediaImageFor(game) : null) ?? theme.SteamArt(game, slot), 1000)
                    : replacement;
                sheet.Status.Text = sheet.Preview.Source is null ? "This slot has no current image." : i == 1 ? "Current image" : "Replacement image";
            }
        };
        sheet.ShowDialog();
        pad.Reset();
        return accepted;
    }

    private void OpenArtworkSources(ManagementItem item)
    {
        artworkSlotIndex = ManagementItems.SelectedIndex;
        ManagementCard.MinHeight = ManagementCard.ActualHeight;
        ManagementItems.Height = ManagementItems.ActualHeight;
        managementPage = "image-source";
        ManagementTitle.Text = $"Set {item.Label}";
        ManagementStatus.Text = "";
        ManagementItems.ItemsSource = null;
        ManagementItems.ItemsSource = new ManagementItem[]
        {
            new("Browse SteamGridDB", "steamgrid", item.Value),
            new("Browse local files", "local-files", item.Value)
        };
        ManagementItems.SelectedIndex = 0;
        ManagementItems.Focus();
    }

    private async Task<(byte[] Bytes, string Format)?> ChooseArtwork(Game game, SteamArtworkSlot slot, string label, bool useSteamGrid,
        Window? owner = null, bool mediaArtwork = false, bool caseArtwork = false, string? caseArtworkPath = null)
    {
        owner ??= this;
        var cropPoster = slot == SteamArtworkSlot.Poster && !caseArtwork;
        var faceLabel = caseArtwork ? label : null;
        if (useSteamGrid)
        {
                (byte[] Bytes, string Format)? croppedPoster = null;
                var browser = new SteamGridDbPicker(owner, settings, game, slot, ThemeIndex, log,
                    async (owner, art, token) => cropPoster && art.Format != "webp"
                        ? (croppedPoster = await ChoosePosterCrop(owner, game, art.Bytes, art.Format, token)) is not null
                        : ConfirmArtwork(owner, game, slot, art.Preview, mediaArtwork, faceLabel, caseArtworkPath),
                    gameMedia.LaunchBox.Get(game)?.Title);
                var resumeFocusTimer = focusReturnTimer.IsEnabled;
                focusReturnTimer.Stop();
                SteamGridDb.Artwork? artwork;
                try { artwork = browser.Show(); }
                finally
                {
                    if (resumeFocusTimer && !closing.IsCancellationRequested) focusReturnTimer.Start();
                    pad.Reset();
                }
                if (artwork is null) return null;
                if (slot == SteamArtworkSlot.Square) return (EncodeArtwork(artwork.Preview), "png");
                return cropPoster && artwork.Format != "webp" ? croppedPoster : (artwork.Bytes, artwork.Format);
        }

        var picker = new ImageFilePicker(settings, log, pad, $"Choose {label} for {game.Name}") { Owner = owner, Topmost = true };
        if (picker.ShowDialog() != true || picker.ResultPath is not { } imagePath) return null;
        if (new FileInfo(imagePath).Length > SteamGridDb.MaxImageBytes) throw new IOException("Choose an image smaller than 32 MB.");
        if (cropPoster)
        {
            var poster = await File.ReadAllBytesAsync(imagePath, closing.Token);
            var posterFormat = Path.GetExtension(imagePath).Equals(".png", StringComparison.OrdinalIgnoreCase) ? "png" : "jpg";
            return await ChoosePosterCrop(owner, game, poster, posterFormat, closing.Token);
        }
        var bitmap = await Task.Run(() => ThemeAssets.Image(imagePath, 1000), closing.Token)
            ?? throw new IOException("That image could not be opened.");
        if (slot == SteamArtworkSlot.Square)
        {
            var size = Math.Min(bitmap.PixelWidth, bitmap.PixelHeight);
            var square = new CroppedBitmap(bitmap, new Int32Rect((bitmap.PixelWidth - size) / 2,
                (bitmap.PixelHeight - size) / 2, size, size));
            return ConfirmArtwork(owner, game, slot, square, mediaArtwork) ? (EncodeArtwork(square), "png") : null;
        }
        if (slot == SteamArtworkSlot.Wide && !caseArtwork && bitmap.PixelWidth <= bitmap.PixelHeight)
        {
            var horizontal = CropHorizontal(bitmap);
            return ConfirmArtwork(owner, game, slot, horizontal, mediaArtwork)
                ? (EncodeArtwork(horizontal), "png") : null;
        }
        if (!ConfirmArtwork(owner, game, slot, bitmap, mediaArtwork, faceLabel, caseArtworkPath)) return null;
        var bytes = await File.ReadAllBytesAsync(imagePath, closing.Token);
        var format = Path.GetExtension(imagePath).Equals(".png", StringComparison.OrdinalIgnoreCase) ? "png" : "jpg";
        return (bytes, format);
    }
    private bool ChooseCartridge(Game game, ThemeAssets assets)
    {
        var current = assets.CartridgeOverride(game);
        var automatic = CartridgeVisual.AutomaticMediaTemplate(game, assets, library.Collections);
        string?[] templates = [null, .. CartridgeVisual.MediaTemplates.OrderBy(CartridgeLabel, StringComparer.CurrentCultureIgnoreCase)];
        var sheet = new ControllerSheet(this, $"Set cartridge / disc · {game.Name}", ThemeIndex);
        sheet.Heading.TextTrimming = TextTrimming.CharacterEllipsis;
        sheet.Preview.Visibility = Visibility.Visible;
        sheet.Preview.Height = Math.Clamp(sheet.Height - 380, 75, 200);
        sheet.PromptButtons["A"].Content = "Use for this game";
        sheet.PromptButtons["LB"].Visibility = sheet.PromptButtons["RB"].Visibility = Visibility.Collapsed;
        sheet.Status.Text = "Automatic uses the game’s console collection.";
        sheet.Rows.SelectionChanged += (_, _) =>
            sheet.Preview.Source = CartridgeVisual.TemplateImage(assets, templates.ElementAtOrDefault(sheet.Rows.SelectedIndex) ?? automatic);
        sheet.SetRows(templates.Select(template => template is null ? $"Automatic · {CartridgeLabel(automatic)}" : CartridgeLabel(template)));
        sheet.Rows.SelectedIndex = Math.Max(0, Array.IndexOf(templates, current));
        sheet.Rows.ScrollIntoView(sheet.Rows.SelectedItem);
        int? selected = null;
        sheet.Chosen += index => { selected = index; sheet.Close(); };
        sheet.ShowDialog();
        pad.Reset();
        if (selected is not { } index || templates[index] == current) return false;

        var path = assets.CartridgeTemplatesPath;
        var choices = File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject : new JsonObject();
        if (choices is null) throw new IOException("Saved cartridge choices could not be read.");
        var replacement = templates[index];
        if (replacement is not null) choices[game.Key] = replacement;
        else choices.Remove(game.Key);
        SaveWorkbenchJson(path, choices);
        var currentAssets = theme ?? assets;
        currentAssets.RememberCartridgeOverride(game, replacement);
        currentAssets.CoverRevision++;
        nextRecentFeatured = null;
        coverShelvesNeedRefresh = true;
        return true;
    }

    private static string CartridgeLabel(string key) => key switch
    {
        "default" => "Default disc",
        "nonsteam" => "Non-Steam disc",
        "n64" => "Nintendo 64 · Gray",
        "n64 zelda" => "Nintendo 64 · Gold",
        "FireRed" => "GBA · FireRed",
        "Ruby" => "GBA · Ruby",
        "Emerald" => "GBA · Emerald",
        "gb" => "Game Boy",
        "gbc" => "Game Boy Color",
        "gbc black" => "Game Boy Color (Black)",
        "psp" => "PSP UMD cartridge",
        "psvita" => "PlayStation Vita cartridge",
        "ps3" => "PlayStation 3 disc",
        "ps4" => "PlayStation 4 disc",
        "gamecube" => "GameCube",
        "switch" => "Switch",
        "switch 2" => "Switch 2",
        "xbox" => "Xbox",
        "xbox360" => "Xbox 360",
        _ => key.ToUpperInvariant()
    };

    private Task ChooseManagement() => ManagementItems.SelectedItem is ManagementItem item
        ? RunManagementItem(item) : Task.CompletedTask;

    private async Task RunManagementItem(ManagementItem item)
    {
        if (managementWorking) return;
        if (managementPage == "quit")
        {
            CloseManagement();
            switch (item.Action)
            {
                case "minimize": WindowState = WindowState.Minimized; break;
                case "close-launcher": Close(); break;
                case "quit": QuitCompletely(); break;
            }
            return;
        }
        if (managementGame is not { } game) return;
        if (item.Action == "new-collection") { await CreateCollection(game); return; }
        if(item.Action is "add" or "remove" or "images"){OpenManagement(item.Action);return;}
        if(item.Action=="workbench"){CloseManagement();await OpenAssetWorkbench(this,game);return;}
        if (item.Action == "match") { CloseManagement(); await OpenMatchPicker(); return; }
        if (item.Action == "choose-trailer") { CloseManagement(); await ChooseTrailer(game); return; }
        if (item.Action == "n64-badges") { CloseManagement(); await OpenN64BadgeEditor(game); return; }
        if (item.Action == "launch-arguments") { CloseManagement(); await EditLaunchArguments(game); return; }
        if (item.Action is "recomp-link" or "recomp-repair")
        {
            CloseManagement();
            if (item.Action == "recomp-link") await ChooseRecompProject(game);
            else await ChooseRecompReplacement(game);
            return;
        }
        if (item.Action == "hide") { CloseManagement(); await ManageGameVisibility(game); return; }
        if(item.Action=="uninstall"){CloseManagement();await UninstallFromSteam(game);return;}
        if (item.Action == "image")
        {
            OpenArtworkSources(item);
            return;
        }
        managementWorking=true;ManagementStatus.Text="Updating Steam…";
        try{
            if(item.Action=="cartridge"){
                ManagementStatus.Text = "";
                if (theme is { } assets && ChooseCartridge(game, assets))
                {
                    CloseManagement();
                    if (!detailsOpen) Render(false);
                }
                return;
            }
            if(item.Action is "image" or "steamgrid" or "local-files"){
                var slot=Enum.Parse<SteamArtworkSlot>(item.Value!);
                ManagementStatus.Text = "";
                using (BeginArtworkActivity("Pausing the trailer for artwork editing."))
                {
                    StopGalleryMovie();
                    CancelTrailerPreparation();
                }
                (byte[] Bytes, string Format)? chosen;
                ManagementCard.Visibility = Visibility.Hidden;
                try
                {
                    chosen = await ChooseArtwork(game, slot, slot == SteamArtworkSlot.Wide ? "horizontal cover" : slot.ToString(), item.Action == "steamgrid");
                }
                finally
                {
                    ManagementCard.Visibility = Visibility.Visible;
                    if (managementOpen && IsActive) ManagementItems.Focus();
                }
                if (chosen is not { } artwork) return;
                if (slot == SteamArtworkSlot.Square)
                {
                    ManagementStatus.Text = "Saving square cover in SteamBoy.";
                    await SaveSquareArtwork(game, artwork.Bytes, closing.Token);
                    DetailStatus.Text = "Square cover saved in SteamBoy.";
                    CloseManagement();
                    return;
                }
                using var activity = BeginArtworkActivity($"Saving {slot.ToString().ToLowerInvariant()} artwork to Steam for {game.Key}.");
                ManagementStatus.Text = "Saving image in Steam.";
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                await SaveSteamArtwork(game, slot, artwork.Bytes, artwork.Format, closing.Token);
                log.Write($"Steam artwork saved ({game.Key}, {slot}).");
                activity.Report($"Updating the {slot.ToString().ToLowerInvariant()} preview.");
                DetailStatus.Text = slot == SteamArtworkSlot.Icon && !game.IsShortcut
                    ? "Icon saved to Steam’s grid folder. Steam may still display its default icon."
                    : "Image saved in Steam.";
                await RefreshSavedArtwork(game, slot);
                CloseManagement();
                return;
            }else{
                var add=item.Action=="add-collection";
                var expression=SteamManagementCommands.Collection(game.ArtworkId,item.Value!,add);
                if(await SteamUiBridge.Evaluate(expression,closing.Token) is not { } result||!result.TryGetProperty("ok",out var success)||!success.GetBoolean())throw new IOException("Steam could not update that collection. Keep Steam open and try again.");
                var collectionId = item.Value!;
                lock(pendingCollectionEdits)pendingCollectionEdits[(collectionId,game.Key)]=(game,add);
                ManagementStatus.Text=add?"Added to collection.":"Removed from collection.";
                UpdateCollectionSnapshot(library.Collections.Select(collection => collection.Id == collectionId
                    ? ApplyMembership(collection, game, add) : collection).ToArray());
                CloseManagement();
                if (theme is { } assets) assets.CollectionRevision++;
                if (ThemeIndex == 0) ResetStandardCollections();
                await RefreshEditedArtwork();
            }
        }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or InvalidOperationException or FormatException or JsonException){log.Write($"Game management failed: {ex.Message}");ManagementStatus.Text=ex.Message;}
        catch(OperationCanceledException)when(closing.IsCancellationRequested){}
        finally{managementWorking=false;}
    }
    private async Task UninstallFromSteam(Game game)
    {
        if(busy||game.IsShortcut)return;
        busy=true;steamUiHandoff=true;focusReturnTimer.Stop();
        try{
            if(!await steam.PrepareBigPicture(closing.Token))throw new IOException("Steam Big Picture did not open.");
            Topmost=false;WindowState=WindowState.Minimized;Desktop.ShowBigPicture();steam.Uninstall(game);_=WatchUninstall(game);
        }catch(OperationCanceledException)when(closing.IsCancellationRequested){}
        catch(Exception ex)when(ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception){steamUiHandoff=false;log.Write(ex.Message);await Restore();DetailStatus.Text="Steam uninstall could not open.";}
        finally{busy=false;}
    }
    private async Task WatchUninstall(Game game){
        try{var until=DateTime.UtcNow.AddMinutes(3);while(steamUiHandoff&&WindowState==WindowState.Minimized&&DateTime.UtcNow<until){
            await Task.Delay(700,closing.Token);var state=await Task.Run(()=>SteamInstallation.Read(game,library.Libraries));closing.Token.ThrowIfCancellationRequested();
            if(state.Installed||state.Installing)continue;
            steamUiHandoff=false;await Restore(true);await Refresh();return;
        }}catch(OperationCanceledException)when(closing.IsCancellationRequested){}
    }
    private void ManagementSelectionChanged(object sender,SelectionChangedEventArgs e){if(ManagementItems.SelectedItem is not null)ManagementItems.ScrollIntoView(ManagementItems.SelectedItem);}
    private (int Device, object Item, Point Start)? managementTap;

    private object? ManagementItemAt(Point point)
    {
        if (ManagementItems.InputHitTest(point) is not DependencyObject hit) return null;
        return ItemsControl.ContainerFromElement(ManagementItems, hit) is ListBoxItem container
            ? ManagementItems.ItemContainerGenerator.ItemFromContainer(container) : null;
    }

    private void ManagementTouchDown(object sender, TouchEventArgs e)
    {
        var point = e.GetTouchPoint(ManagementItems).Position;
        managementTap = managementTap is null && !managementWorking && ManagementItemAt(point) is { } item
            ? (e.TouchDevice.Id, item, point) : null;
    }

    private void ManagementTouchUp(object sender, TouchEventArgs e)
    {
        var tap = managementTap;
        managementTap = null;
        if (!managementOpen || managementWorking || tap is not { } press || press.Device != e.TouchDevice.Id) return;
        var point = e.GetTouchPoint(ManagementItems).Position;
        if ((point - press.Start).Length > 12 || !ReferenceEquals(ManagementItemAt(point), press.Item)) return;
        e.Handled = true;
        ActivateManagementItem(press.Item);
    }

    private void ManagementMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.StylusDevice is not null || !managementOpen || managementWorking ||
            ManagementItemAt(e.GetPosition(ManagementItems)) is not { } item ||
            !ReferenceEquals(item, ManagementItems.SelectedItem)) return;
        e.Handled = true;
        ActivateManagementItem(item);
    }

    private void ActivateManagementItem(object item)
    {
        ManagementItems.SelectedItem = item;
        _ = ChooseManagement();
    }
    private void ManagementChooseClicked(object sender,RoutedEventArgs e)=>_=ChooseManagement();
    private void ManagementBackClicked(object sender,RoutedEventArgs e)=>NavigateManagement(PadAction.Exit);
    private void ManagementShadeClicked(object sender,MouseButtonEventArgs e){if(!managementWorking)CloseManagement();}
    private void ManagementCardClicked(object sender,MouseButtonEventArgs e)=>e.Handled=true;
}
