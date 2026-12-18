using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using FakeSteam.Windows;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private sealed record SettingsGroup(string Name, (SettingsRow Row, Border Control)[] Rows);
    private SettingsGroup[] settingsGroups = [];
    private readonly List<Button> settingsCategoryButtons = [];
    private int settingsCategory;
    private bool settingsRailFocused;
    private enum SettingsRailAction { None, Update, Quit }
    private SettingsRailAction settingsRailAction;
    private SettingsControlOutline? settingsOutline;
    private AdornerLayer? settingsOutlineLayer;
    private bool fullscreenPreference = true;
    private bool fullscreen => fullscreenPreference && !desktopMode;
    private string WindowModePath => Path.Combine(settings.BaseDirectory, "fullscreen.json");

    private void LoadWindowMode()
    {
        try
        {
            if (File.Exists(WindowModePath))
                fullscreenPreference = JsonSerializer.Deserialize<bool>(File.ReadAllText(WindowModePath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            log.Write($"Could not read fullscreen preference: {ex.Message}");
        }
        ApplyWindowMode();
    }

    private void FullscreenClicked(object sender, RoutedEventArgs e) => SetFullscreen(FullscreenCheck.IsChecked == true);

    private void HomeButtonListenerClicked(object sender, RoutedEventArgs e) =>
        SetHomeButtonListener(HomeButtonListenerCheck.IsChecked == true);

    private void ReadHomeButtonListener()
    {
        try { HomeButtonListenerCheck.IsChecked = GuideLauncher.IsEnabled; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            HomeButtonListenerCheck.IsEnabled = false;
            log.Write($"Could not read Home-button listener preference: {ex.Message}");
        }
    }

    private void SetHomeButtonListener(bool enabled)
    {
        if (!HomeButtonListenerCheck.IsEnabled) return;
        try
        {
            GuideLauncher.SetEnabled(enabled);
            HomeButtonListenerCheck.IsChecked = enabled;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or System.Security.SecurityException)
        {
            ReadHomeButtonListener();
            log.Write($"Could not change Home-button listener: {ex.Message}");
            Status.Text = "The Home-button listener setting could not be changed.";
        }
    }

    private void SetFullscreen(bool enabled)
    {
        if (desktopMode || fullscreenPreference == enabled) return;
        fullscreenPreference = enabled;
        ApplyWindowMode();
        try
        {
            Directory.CreateDirectory(settings.BaseDirectory);
            File.WriteAllText(WindowModePath + ".pending", JsonSerializer.Serialize(fullscreenPreference));
            File.Move(WindowModePath + ".pending", WindowModePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Write($"Could not save fullscreen preference: {ex.Message}");
        }
    }

    private void ApplyWindowMode()
    {
        FullscreenCheck.IsChecked = fullscreen;
        WindowState = WindowState.Normal;
        WindowStyle = fullscreen ? WindowStyle.None : WindowStyle.SingleBorderWindow;
        ResizeMode = fullscreen ? ResizeMode.NoResize : ResizeMode.CanResize;
        Topmost = fullscreen && startupComplete;
        Desktop.Fit(this, settings.Monitor, fullscreen);
        Desktop.StyleCaption(this, desktopMode);
    }

    private void SetupSettingsCategories()
    {
        ReadHomeButtonListener();
        settingsGroups =
        [
            new("Appearance", [(SettingsRow.Theme, ThemeSettingsRow), (SettingsRow.SwitchDark, SwitchDarkRow),
                (SettingsRow.SwitchCovers, SwitchCoverRow),
                (SettingsRow.StandardAngles, StandardAnglesRow),
                (SettingsRow.StandardBoxes, StandardBoxesRow), (SettingsRow.StandardSelector, StandardSelectorRow),
                (SettingsRow.CoverSpacing, CoverSpacingRow),
                (SettingsRow.XmbBoxes, XmbBoxesRow), (SettingsRow.XmbSpacing, XmbSpacingRow), (SettingsRow.BladesGem, BladesGemRow),
                (SettingsRow.BladesOpaqueSides, BladesOpaqueSidesRow), (SettingsRow.BladesWhiteText, BladesWhiteTextRow),
                (SettingsRow.BladesOpacity, BladesOpacityRow), (SettingsRow.AdventureHD2D, AdventureHD2DRow),
                (SettingsRow.AdventurePixelDetail, AdventurePixelDetailRow), (SettingsRow.CoverOverlays, CoverOverlaysRow),
                (SettingsRow.CartridgeMedia, CartridgeMediaRow),
                (SettingsRow.PcCoverOverlays, PcCoverOverlaysRow), (SettingsRow.SpineWidth, SpineWidthRow),
                (SettingsRow.DiscStrength, DiscStrengthRow), (SettingsRow.CartridgeStrength, CartridgeStrengthRow),
                (SettingsRow.CartridgeTilt, CartridgeTiltRow)]),
            new("Wallpaper & trailers", [(SettingsRow.StaticWallpaper, StaticWallpaperRow), (SettingsRow.Wallpaper, WallpaperSettingsRow),
                (SettingsRow.WallpaperMode, WallpaperModeRow), (SettingsRow.WallpaperAlignment, WallpaperAlignmentRow),
                (SettingsRow.WallpaperRandomStart, WallpaperRandomStartRow), (SettingsRow.WallpaperAudio, WallpaperAudioRow),
                (SettingsRow.HomeTrailers, HomeTrailersRow), (SettingsRow.TrailerCache, TrailerCacheRow),
                (SettingsRow.TrailerDelay, TrailerDelayRow)]),
            new("Sound", [(SettingsRow.ThemeSounds, ThemeSoundsRow), (SettingsRow.AdventureAmbience, AdventureAmbienceRow)]),
            new("Screenshots", [(SettingsRow.ScreenshotInterval, ScreenshotIntervalRow), (SettingsRow.ScreenshotCleanup, ScreenshotCleanupRow)]),
            new("Library", [(SettingsRow.RecentCount, RecentSettingsRow), (SettingsRow.ScanSpines, ScanSpinesRow), (SettingsRow.LibraryTools, LibraryToolsRow),
                (SettingsRow.HiddenGames, HiddenGamesRow), (SettingsRow.SyncLibraryArtwork, SyncLibraryArtworkRow),
                (SettingsRow.ShortcutFolder, ShortcutFolderRow), (SettingsRow.ScanShortcuts, ScanShortcutsRow), (SettingsRow.AddShortcut, AddShortcutRow),
                (SettingsRow.EpicGames, EpicGamesRow)]),
            new("Recomp Launcher", [(SettingsRow.RecompGames, RecompGamesRow)]),
            new("Console collections", [(SettingsRow.MergePcCollections, MergePcCollectionsRow), (SettingsRow.NoSteamLogos, NoSteamLogosRow), (SettingsRow.ConsoleNames, ConsoleNamesRow)]),
            new("Avatar", [(SettingsRow.HorizonAvatar, HorizonAvatarRow), (SettingsRow.AvatarSharing, AvatarSharingRow),
                (SettingsRow.AvatarPortrait, AvatarPortraitRow),
                (SettingsRow.HomeScreenAvatar, HomeScreenAvatarRow), (SettingsRow.HorizonAvatarExport, HorizonAvatarExportRow),
                (SettingsRow.AvatarMods, AvatarModsRow), .. CreateAvatarModRows()]),
            new("System", [(SettingsRow.FirstRunSetup, FirstRunSetupRow), (SettingsRow.ControllerSetup, ControllerSetupRow),
                (SettingsRow.HomeButtonListener, HomeButtonListenerRow), (SettingsRow.DesktopMode, DesktopModeRow), (SettingsRow.Fullscreen, FullscreenRow),
                (SettingsRow.DiscordPresence, DiscordPresenceRow), (SettingsRow.UpdateRecovery, UpdateRecoveryRow)])
        ];
        var content = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
        for (var i = 0; i < settingsGroups.Length; i++)
        {
            var index = i;
            var button = new Button
            {
                Content = settingsGroups[i].Name, FontSize = 20, Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 6), HorizontalContentAlignment = HorizontalAlignment.Left
            };
            button.Click += (_, _) => SelectSettingsCategory(index, enter: true);
            settingsCategoryButtons.Add(button);
            SettingsCategoryRail.Children.Add(button);
            foreach (var (_, row) in settingsGroups[i].Rows)
            {
                if (row == RecompGamesRow) continue;
                if (row.Parent is Panel panel) panel.Children.Remove(row);
                else if (row.Parent is Decorator decorator) decorator.Child = null;
                row.Margin = new Thickness(0, 0, 0, 5);
                row.Padding = new Thickness(14, 10, 14, 10);
                foreach (var label in SettingsDescendants(row).OfType<TextBlock>().Where(label => label.FontSize >= 18))
                    label.FontSize = Math.Max(label.FontSize, 22);
                foreach (var toggle in SettingsDescendants(row).OfType<CheckBox>())
                {
                    toggle.HorizontalAlignment = HorizontalAlignment.Stretch;
                    toggle.FontSize = 22;
                    toggle.MinHeight = 44;
                }
                content.Children.Add(row);
            }
        }
        AlignSettingActions();
        foreach (var button in SettingsDescendants(content).OfType<Button>().Append(SettingsUpdateFlag).Append((Button)QuitSettingsRow.Child))
        {
            button.FontSize = 20;
            button.MinHeight = 46;
            button.MinWidth = Math.Max(48, button.MinWidth);
            button.Padding = ReferenceEquals(button.Parent, WallpaperAnchorGrid) ? new Thickness(0) : new Thickness(16, 8, 16, 8);
            button.Foreground = Brushes.White;
            button.Template = SettingsButtonTemplate(0, Brushes.DimGray, Brushes.White);
        }
        ThemePicker.FontSize = 22;
        ThemePicker.MinHeight = 46;
        ShortcutFolderPath.FontSize = 17;
        SettingsScroll.Content = new AdornerDecorator { Child = content };
        SettingsCategoryLayout.ColumnDefinitions[0].Width = new GridLength(235);
    }

    private void AlignSettingActions()
    {
        foreach (var (row, label, action) in new (Border Row, string Label, string Action)[]
        {
            (StaticWallpaperRow, "Static image wallpaper", "Choose image"),
            (ControllerSetupRow, "Controller mapping and input test", "Open"),
            (LibraryToolsRow, "Library maintenance and backups", "Open"),
            (HiddenGamesRow, "Hidden games", "Open"),
            (SyncLibraryArtworkRow, "Sync artwork to Steam", "Sync"),
            (ScanSpinesRow, "Scan for missing left spines", "Scan and review"),
            (ShortcutFolderRow, "Shortcut import folder", "Browse"),
            (ScanShortcutsRow, "Scan shortcut folder", "Scan now"),
            (AddShortcutRow, "Add game", "Browse"),
            (AvatarModsRow, "Avatar mods", "Open"),
            (UpdateRecoveryRow, "Updates and recovery", "Open")

        })
        {
            var button = SettingsDescendants(row).OfType<Button>().First();
            if (button.Parent is Panel parent)
            {
                parent.Children.Remove(button);
                parent.Children.Insert(0, SettingsActionHeader(button, label, action));
            }
            else
            {
                row.Child = null;
                row.Child = SettingsActionHeader(button, label, action);
            }
        }

        if (RecentSettingsRow.Child is StackPanel recentRow && recentRow.Children.Count == 2)
        {
            var label = (TextBlock)recentRow.Children[0];
            label.FontSize = 22;
            var stepper = (StackPanel)recentRow.Children[1];
            recentRow.Children.Clear();
            var header = new DockPanel();
            DockPanel.SetDock(stepper, Dock.Right);
            label.HorizontalAlignment = HorizontalAlignment.Left;
            label.VerticalAlignment = VerticalAlignment.Center;
            label.Margin = new Thickness(0);
            header.Children.Add(stepper);
            header.Children.Add(label);
            RecentSettingsRow.Child = header;
        }

        foreach (var slider in new[] { BladesOpacitySlider, DiscStrengthSlider, CartridgeStrengthSlider, CoverSpacingSlider, XmbSpacingSlider, CartridgeTiltSlider })
        {
            if (slider.Parent is not StackPanel parent || parent.Children[0] is not DockPanel header) continue;
            parent.Children.Remove(slider);
            slider.Width = 200;
            slider.MinHeight = 38;
            slider.Margin = new Thickness(12, 0, 12, 0);
            DockPanel.SetDock(slider, Dock.Right);
            header.Children.Insert(1, slider);
        }
        ShortcutFolderPath.TextAlignment = TextAlignment.Left;
        ShortcutScanStatus.TextAlignment = TextAlignment.Left;
    }

    private static DockPanel SettingsActionHeader(Button button, string label, string action)
    {
        const double actionWidth = 134;
        button.Content = action;
        button.MinWidth = actionWidth;
        if (action == "Open") button.Width = actionWidth;
        button.HorizontalAlignment = HorizontalAlignment.Right;
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.Margin = new Thickness(12, 0, 0, 0);
        DockPanel.SetDock(button, Dock.Right);
        return new DockPanel
        {
            Children =
            {
                button,
                new TextBlock
                {
                    Text = label, FontSize = 22, TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center
                }
            }
        };
    }

    private void SelectSettingsCategory(int index, bool enter)
    {
        ShowAvatarModSettings(false);
        settingsRailAction = SettingsRailAction.None;
        settingsCategory = index;
        CloseConsoleNameEditor();
        consoleNameIndex = 0;
        settingsRailFocused = !enter;
        settingsRow = SettingsNavigation[0];
        SettingsScroll.ScrollToTop();
        Render();
        settingsCategoryButtons[index].BringIntoView();
    }

    private void UpdateSettingsCategories()
    {
        if (settingsGroups.Length == 0) return;
        if (!settingsOpen)
        {
            ShowAvatarModSettings(false);
            UpdateRecompBrowser(false);
            CloseConsoleNameEditor();
            SettingsError.Text = "";
            return;
        }
        if (!settingsRailFocused)
        {
            var selectedGroup = Array.FindIndex(settingsGroups, group => group.Rows.Any(item => item.Row == settingsRow));
            if (selectedGroup >= 0 && SettingsAvailable(settingsRow)) settingsCategory = selectedGroup;
        }
        if (!SettingsNavigation.Contains(settingsRow) && SettingsNavigation.Length > 0)
            settingsRow = SettingsNavigation[0];
        for (var i = 0; i < settingsGroups.Length; i++)
        {
            var hasRows = settingsGroups[i].Rows.Any(item => SettingsAvailable(item.Row));
            settingsCategoryButtons[i].Visibility = hasRows ? Visibility.Visible : Visibility.Collapsed;
            var button = settingsCategoryButtons[i];
            var active = i == settingsCategory;
            button.BorderThickness = new Thickness(active && settingsRailFocused && settingsRailAction == SettingsRailAction.None ? 2 : 1);
            button.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            foreach (var (key, control) in settingsGroups[i].Rows)
            {
                var visible = i == settingsCategory && SettingsAvailable(key);
                control.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                control.BorderBrush = visible && !settingsRailFocused && settingsRow == key ? Brushes.White : Brushes.Transparent;
            }
        }
        var recompVisible = RecompGamesRow.Visibility == Visibility.Visible;
        SettingsScroll.Visibility = recompVisible ? Visibility.Collapsed : Visibility.Visible;
        UpdateRecompBrowser(recompVisible);
        UpdateConsoleNames();
        if (consoleNameEditor is null) SettingsError.Text = "";
    }

    private void UpdateSettingsFocus()
    {
        FrameworkElement? target = null;
        if (settingsOpen && settingsRailFocused)
            target = settingsRailAction switch
            {
                SettingsRailAction.Update => SettingsUpdateFlag,
                SettingsRailAction.Quit => (Button)QuitSettingsRow.Child,
                _ => null
            };
        else if (settingsOpen && !settingsRailFocused && settingsRow == SettingsRow.ConsoleNames &&
            consoleNameRows.ElementAtOrDefault(consoleNameIndex) is { } console)
            target = console == consoleNameEditor ? console.Field : console.Capsule;
        else if (settingsOpen && !settingsRailFocused && settingsRow != SettingsRow.RecompGames &&
            settingsGroups[settingsCategory].Rows.FirstOrDefault(item => item.Row == settingsRow).Control is { } row)
        {
            var controls = SettingsDescendants(row).OfType<Control>().ToArray();
            target = controls.FirstOrDefault(control => control is CheckBox or ComboBox or Slider or TextBox)
                ?? controls.OfType<Button>().FirstOrDefault();
            if (target is CheckBox toggle)
            {
                toggle.ApplyTemplate();
                target = toggle.Template.FindName("SwitchState", toggle) as FrameworkElement ?? toggle;
            }
            else if (target is Button && settingsRow is SettingsRow.RecentCount or SettingsRow.TrailerDelay or SettingsRow.ScreenshotInterval)
                target = target.Parent as StackPanel ?? target;
        }

        var layer = target is null ? null : AdornerLayer.GetAdornerLayer(target);
        if (settingsOutline?.AdornedElement == target && settingsOutlineLayer == layer)
        {
            settingsOutline?.InvalidateVisual();
            return;
        }
        if (settingsOutline is not null) settingsOutlineLayer?.Remove(settingsOutline);
        settingsOutlineLayer = layer;
        settingsOutline = target is not null && layer is not null ? new SettingsControlOutline(target) : null;
        if (settingsOutline is not null) layer!.Add(settingsOutline);
    }

    private sealed class SettingsControlOutline(FrameworkElement target) : Adorner(target)
    {
        protected override void OnRender(DrawingContext context)
        {
            if (AdornedElement.RenderSize.Width <= 4 || AdornedElement.RenderSize.Height <= 4) return;
            var bounds = new Rect(AdornedElement.RenderSize);
            bounds.Inflate(-1.5, -1.5);
            var accent = target.TryFindResource("SettingsAccentBrush") as Brush ?? Brushes.White;
            var radius = target.TryFindResource("ThemeButtonRadius") is CornerRadius corner ? corner.TopLeft : 8;
            if (target.TryFindResource("SettingsFocusTheme") is int theme && theme is 2 or 4 or 5)
            {
                if (theme == 2)
                    context.DrawLine(new Pen(accent, 2), bounds.BottomLeft, bounds.BottomRight);
                else
                    context.DrawRoundedRectangle(null, new Pen((Brush)target.FindResource("DialogFocus"), 2.5), bounds, radius, radius);
                return;
            }
            context.DrawRoundedRectangle(null, new Pen(Brushes.Black, 4), bounds, radius, radius);
            context.DrawRoundedRectangle(null, new Pen(accent, 2.5), bounds, radius, radius);
        }

        protected override HitTestResult? HitTestCore(PointHitTestParameters hitTestParameters) => null;
    }

    private bool NavigateSettingsCategories(PadAction action)
    {
        if (!settingsRailFocused)
        {
            if (action != PadAction.Exit) return false;
            if (avatarModsVisible)
            {
                ToggleAvatarModMenu();
                return true;
            }
            settingsRailFocused = true;
            Render();
            return true;
        }

        if (action is PadAction.Up or PadAction.Down)
        {
            var visible = Enumerable.Range(0, settingsGroups.Length)
                .Where(index => settingsGroups[index].Rows.Any(item => SettingsAvailable(item.Row))).ToArray();
            var index = Array.IndexOf(visible, settingsCategory);
            var updateAvailable = SettingsUpdateFlag.IsVisible;
            if (action == PadAction.Down && (settingsRailAction == SettingsRailAction.Update ||
                settingsRailAction == SettingsRailAction.None && index == visible.Length - 1))
            {
                settingsRailAction = settingsRailAction == SettingsRailAction.None && updateAvailable
                    ? SettingsRailAction.Update : SettingsRailAction.Quit;
                Render();
            }
            else if (action == PadAction.Up && settingsRailAction != SettingsRailAction.None)
            {
                if (settingsRailAction == SettingsRailAction.Quit && updateAvailable)
                {
                    settingsRailAction = SettingsRailAction.Update;
                    Render();
                }
                else SelectSettingsCategory(visible[^1], false);
            }
            else if (settingsRailAction == SettingsRailAction.None)
                SelectSettingsCategory(visible[Math.Clamp(index + (action == PadAction.Up ? -1 : 1), 0, visible.Length - 1)], false);
        }
        else if (action is PadAction.Play or PadAction.Next)
        {
            switch (settingsRailAction)
            {
                case SettingsRailAction.Update: OpenSteamBoyUpdates(); break;
                case SettingsRailAction.Quit: OpenQuitMenu(); break;
                default: SelectSettingsCategory(settingsCategory, true); break;
            }
        }
        else if (action is PadAction.Exit or PadAction.Settings or PadAction.AddTrailer or PadAction.Details) return false;
        return true;
    }

    private void XmbBoxesChanged(object sender, RoutedEventArgs e)
    {
        if (!effectSettingsReady) return;
        RenderXmb(false);
        effectSaveTimer.Stop();
        effectSaveTimer.Start();
    }
}
