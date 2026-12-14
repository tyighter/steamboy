using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using FakeSteam.Steam;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private SteamCollection? CollectionToEdit => desktopMode || detailsOpen || settingsOpen ? null : ArtworkCollectionContext;

    private SteamCollection? ArtworkCollectionContext => ThemeIndex switch
    {
        0 when shelf == Shelf.Collections => SelectedCollection,
        0 when shelf == Shelf.Members => openCollection,
        1 => adventure?.CurrentCollection,
        2 => xmbGridCollection ?? (xmbColumn == XmbCollectionsColumn
            ? XmbCollections.ElementAtOrDefault(xmbGameIndex) : XmbConsoles.ElementAtOrDefault(xmbColumn - 1)),
        3 when bladesPage == 0 => BrowseCollections.ElementAtOrDefault(bladesInCollection ? bladesCollection : bladesFocus),
        4 => HorizonInFolder ? HorizonFolder : HorizonFolders.ElementAtOrDefault(horizonIndex),
        5 => SwitchCollectionContext,
        _ => null
    };

    private void ChooseCollectionToEdit(Window owner)
    {
        var picker = new ControllerSheet(owner, "Edit collections", ThemeIndex, search: true);
        SteamCollection[] rows = [];
        void Paint()
        {
            rows = BrowseCollections.Where(collection => LibrarySearch.Matches(collection.Name, picker.Query.Text))
                .OrderBy(collection => collection.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
            picker.SetRows(rows.Select(collection => collection.Name));
            picker.Status.Text = rows.Length == 0 ? "No matching collections." : "A Edit · B Back · X Keyboard";
        }
        picker.RefreshOnQueryChange(Paint);
        picker.Chosen += index =>
        {
            if (rows.ElementAtOrDefault(index) is not { } selected) return;
            EditCollection(picker, selected);
            if (picker.IsVisible) Paint();
        };
        Paint();
        picker.ShowDialog();
        pad.Reset();
    }

    private void EditCollection(Window owner, SteamCollection chosen)
    {
        if (busy || theme is null) return;
        CancelHover();
        StopGalleryMovie();
        var sheet = new ControllerSheet(owner, chosen.Name, ThemeIndex) { ChooseOnDoubleClick = false };
        sheet.Heading.TextWrapping = TextWrapping.Wrap;
        sheet.Height = Math.Min(sheet.Height, 550);
        sheet.PromptButtons["LB"].Visibility = sheet.PromptButtons["RB"].Visibility = Visibility.Collapsed;
        sheet.Rows.ItemTemplate = null;
        var preview = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(12) };
        var emptyPreview = new TextBlock { Text = "No collection image", HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        sheet.SetSidePreview(new Border { Background = sheet.Palette.Inset, CornerRadius = new CornerRadius(10),
            Child = new Grid { Children = { emptyPreview, preview } } });
        var account = library.UserDirectory;
        var edits = new CollectionEdits(settings, account);
        var collection = chosen;
        var edit = edits.Get(collection);
        var options = new List<FrameworkElement>();
        var actions = new List<Func<Task>>();
        var boxToggle = new Button { Focusable = false, Background = sheet.Palette.Tile, Foreground = sheet.Palette.Ink,
            BorderBrush = sheet.Palette.Line, Padding = new Thickness(12, 9, 12, 9), FontSize = 19,
            HorizontalContentAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(boxToggle, "Box type");
        CollectionBoxType CurrentBoxType() => edit.BoxType ?? (CollectionEdits.IsPokemon(collection)
            ? CollectionBoxType.Cardboard : CollectionBoxType.Default);
        Task CycleBoxType() => Save(edit with { BoxType = CurrentBoxType() switch
        {
            CollectionBoxType.Default => CollectionBoxType.Cardboard,
            CollectionBoxType.Cardboard => CollectionBoxType.Clamshell,
            _ => CollectionBoxType.Default
        } });
        CheckBox Toggle(string label) => new() { Content = label, FontSize = 19, FontWeight = FontWeights.Medium,
            Foreground = sheet.Palette.Ink, Focusable = false };
        var overlayToggle = Toggle("Ignore cover overlays");
        var sidesToggle = Toggle("Cover-colored sides");
        bool CurrentColoredSides() => edit.CoverColoredSides ?? CollectionEdits.IsPokemon(collection);
        sidesToggle.ToolTip = "Use colors sampled from the left and right edges of the cover.";
        overlayToggle.Click += (_, _) =>
        {
            sheet.Rows.SelectedItem = overlayToggle;
            _ = Run(() => Save(edit with { IgnoreOverlays = overlayToggle.IsChecked == true }));
        };
        AutomationProperties.SetName(overlayToggle, "Ignore cover overlays");
        AutomationProperties.SetName(sidesToggle, "Cover-colored sides");
        sidesToggle.Click += (_, _) =>
        {
            sheet.Rows.SelectedItem = sidesToggle;
            _ = Run(() => Save(edit with { CoverColoredSides = sidesToggle.IsChecked == true }));
        };
        boxToggle.Click += (_, _) => { sheet.Rows.SelectedItem = boxToggle; _ = Run(CycleBoxType); };

        void Add(string label, string glyph, Func<Task> action)
        {
            var icon = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"),
                Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(icon, Dock.Left);
            var button = new Button { Focusable = false, Background = sheet.Palette.Tile, Foreground = sheet.Palette.Ink,
                BorderBrush = sheet.Palette.Line, Padding = new Thickness(12, 9, 12, 9),
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Content = new DockPanel { Children = { icon,
                    new TextBlock { Text = label, FontSize = 19, TextWrapping = TextWrapping.Wrap } } } };
            AutomationProperties.SetName(button, label);
            button.Click += (_, _) => { sheet.Rows.SelectedItem = button; _ = Run(action); };
            options.Add(button);
            actions.Add(action);
        }

        void Paint(bool refreshImage = true)
        {
            var canRename = edits.CanRename(collection, theme!.Roles);
            var selected = sheet.Rows.SelectedItem is FrameworkElement item ? AutomationProperties.GetName(item) : "";
            if (options.Count == 0 || options.Any(option => AutomationProperties.GetName(option) == "Reset image") != (edit.Image is not null))
            {
                sheet.Rows.ItemsSource = null;
                options.Clear();
                actions.Clear();
                if (canRename) Add("Rename collection", "\uE8AC", Rename);
                if (CanDeleteCollection(collection)) Add("Delete collection", "\uE74D", Delete);
                Add("Change image", "\uEB9F", ChooseImage);
                if (edit.Image is not null) Add("Reset image", "\uE72C", () => Save(edit with { Image = null }));
                options.Add(overlayToggle);
                actions.Add(() => Save(edit with { IgnoreOverlays = !CollectionEdits.IgnoresOverlays(collection, edit) }));
                options.Add(boxToggle);
                actions.Add(CycleBoxType);
                options.Add(sidesToggle);
                actions.Add(() => Save(edit with { CoverColoredSides = !CurrentColoredSides() }));
                sheet.Rows.ItemsSource = options;
                sheet.Rows.SelectedItem = options.Find(option => AutomationProperties.GetName(option) == selected) ?? options[0];
            }
            overlayToggle.IsChecked = CollectionEdits.IgnoresOverlays(collection, edit);
            sidesToggle.IsChecked = CurrentColoredSides();
            boxToggle.Content = new TextBlock { Text = $"Box type · {CurrentBoxType()}", TextWrapping = TextWrapping.Wrap };
            AutomationProperties.SetItemStatus(boxToggle, CurrentBoxType().ToString());
            sheet.Heading.Text = collection.Name;
            sheet.Title = $"Edit collection — {collection.Name}";
            if (refreshImage)
            {
                preview.Source = theme.BoxImage(theme.CollectionCover(collection), 420);
                emptyPreview.Visibility = preview.Source is null ? Visibility.Visible : Visibility.Collapsed;
            }
            sheet.Status.Text = canRename ? ""
                : "Console names are managed in Settings → Console collections.";
        }

        async Task Delete()
        {
            if (await DeleteUserCollection(sheet, collection))
            {
                sheet.Working = false;
                sheet.Close();
            }
        }

        async Task Rename()
        {
            var prompt = new ControllerSheet(sheet, "Rename collection", ThemeIndex, search: true, argumentKeyboard: true);
            prompt.Query.MaxLength = 80;
            prompt.Query.Text = collection.Name;
            prompt.SetRows(["Save name"]);
            string? name = null;
            prompt.Chosen += _ =>
            {
                var proposed = prompt.Query.Text.Trim();
                try { edits.ValidateName(collection, library.Collections, theme!.Roles, proposed); }
                catch (ArgumentException ex) { prompt.Status.Text = ex.Message; return; }
                name = proposed;
                prompt.Close();
            };
            prompt.ShowDialog();
            if (name is null || name == collection.Name) return;
            await Save(edit with { Name = name == (collection.SteamName ?? collection.Name) ? null : name });
        }

        async Task ChooseImage()
        {
            var picker = new ImageFilePicker(settings, log, pad, $"Choose a collection image for {collection.Name}")
                { Owner = sheet, Topmost = true };
            if (picker.ShowDialog() != true || picker.ResultPath is not { } path) return;

            var bytes = await Task.Run(() =>
            {
                if (new FileInfo(path).Length > SteamGridDb.MaxImageBytes)
                    throw new IOException("Choose an image smaller than 32 MB.");
                return EncodeArtwork(ThemeAssets.Image(path, 0, maxDimension: 1024)
                    ?? throw new IOException("That image could not be opened."));
            }, closing.Token);
            var image = Convert.ToHexString(SHA256.HashData(bytes));
            var destination = edits.ImagePath(image);
            if (!File.Exists(destination)) await WriteLocalArtwork(bytes, destination, closing.Token);
            await Save(edit with { Image = image });
        }

        async Task Save(CollectionEdit updated)
        {
            while (libraryRefreshing) await Task.Delay(100, closing.Token);
            if (!string.Equals(library.UserDirectory, account, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The active Steam account changed. Reopen the collection editor.");
            var gameArtworkOnly = edit.Name == updated.Name && edit.Image == updated.Image;
            if (edit == updated) return;
            var editedCollection = collection;
            await Task.Run(() => edits.Save(editedCollection, updated), closing.Token);
            while (libraryRefreshing) await Task.Delay(100, closing.Token);
            if (!string.Equals(library.UserDirectory, account, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The active Steam account changed. Reopen the collection editor.");
            collection = library.Collections.FirstOrDefault(item => item.Id == editedCollection.Id) ?? editedCollection;
            var rename = edit.Name != updated.Name;
            var boxChanged = edit.BoxType != updated.BoxType || edit.CoverColoredSides != updated.CoverColoredSides;
            edit = updated;
            if (gameArtworkOnly && theme is { } assets)
            {
                if (boxChanged) assets.ReloadBoxAppearance(edits);
                else assets.ReloadOverlayExclusions(edits);
                CancelCollectionPreparation();
                await RefreshEditedArtwork();
            }
            else
            {
                if (theme is not { } currentAssets) return;
                currentAssets.ReloadCollectionImages(edits);
                if (rename)
                {
                    var originalName = collection.SteamName ?? collection.Name;
                    collection = collection with { Name = edit.Name ?? originalName, SteamName = originalName };
                    UpdateCollectionSnapshot(library.Collections.Select(item => item.Id == collection.Id ? collection : item).ToArray());
                }
                RefreshCollectionArtwork();
            }
            if (sheet.IsVisible) Paint(refreshImage: !gameArtworkOnly);
        }

        sheet.Closing += (_, args) => args.Cancel = sheet.Working && !closing.IsCancellationRequested;
        async Task Run(Func<Task> action)
        {
            if (sheet.Working) return;
            sheet.Working = true;
            sheet.Rows.IsEnabled = false;
            sheet.ShowActivity(true);
            try { await action(); }
            catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or
                InvalidOperationException or NotSupportedException or FormatException or System.Text.Json.JsonException)
            {
                log.Write($"Collection edit failed ({collection.Id}): {ex}");
                if (sheet.IsVisible) sheet.Status.Text = ex.Message;
            }
            finally
            {
                overlayToggle.IsChecked = CollectionEdits.IgnoresOverlays(collection, edit);
                sidesToggle.IsChecked = CurrentColoredSides();
                sheet.Working = false;
                sheet.Rows.IsEnabled = true;
                sheet.ShowActivity(false);
            }
        }
        sheet.Chosen += index => { if (actions.ElementAtOrDefault(index) is { } action) _ = Run(action); };
        Paint();
        sheet.ShowDialog();
        pad.Reset();
        if (detailsOpen) ResumeDetailTrailer(); else UpdateSelectionPreview();
    }
}
