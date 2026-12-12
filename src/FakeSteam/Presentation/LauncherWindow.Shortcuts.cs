using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FakeSteam.Steam;
using FakeSteam.Windows;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private ShortcutFolders ShortcutFolderStore => shortcutFolderStore ??= new(settings, log);
    private ShortcutFolders? shortcutFolderStore;
    private ShortcutImporter ShortcutImport => shortcutImporter ??= new(steam, settings, log, gameMedia.LaunchBox, ApplyMatchToSteam, libraryVisibility);
    private ShortcutImporter? shortcutImporter;
    private bool shortcutWork;
    private bool shortcutFolderLoaded;
    private string? shortcutFolder;
    private string? ShortcutFolder
    {
        get
        {
            if (!shortcutFolderLoaded)
            {
                shortcutFolderLoaded = true;
                try { shortcutFolder = ShortcutFolderStore.ReadRoot(); }
                catch (ArgumentException ex) { log.Write($"Invalid shortcut folder: {ex.Message}"); }
            }
            return shortcutFolder;
        }
    }

    private void UpdateShortcutSettings()
    {
        ShortcutFolderRow.BorderBrush = settingsRow == SettingsRow.ShortcutFolder ? Brushes.White : Brushes.Transparent;
        ScanShortcutsRow.BorderBrush = settingsRow == SettingsRow.ScanShortcuts ? Brushes.White : Brushes.Transparent;
        AddShortcutRow.BorderBrush = settingsRow == SettingsRow.AddShortcut ? Brushes.White : Brushes.Transparent;
        ShortcutFolderPath.Text = ShortcutFolder ?? "Choose a folder to enable startup scans.";
        ScanShortcutsButton.IsEnabled = ShortcutFolder is not null && !shortcutWork;
        AddShortcutButton.IsEnabled = !shortcutWork;
    }

    private void ShortcutFolderClicked(object sender, RoutedEventArgs e) => ChooseShortcutFolder();
    private async void ScanShortcutsClicked(object sender, RoutedEventArgs e) => await ScanShortcutFolder();
    private async void AddShortcutClicked(object sender, RoutedEventArgs e) => await PickGameShortcut();

    private void ChooseShortcutFolder(bool scan = true, Window? owner = null)
    {
        if (shortcutWork) return;
        var sheet = new ControllerSheet(owner ?? this, "Shortcut import folder", ThemeIndex);
        sheet.SetRows(ShortcutFolder is null ? ["Choose folder"] : ["Choose folder", "Turn off startup scans"]);
        sheet.Status.Text = ShortcutFolder ?? "SteamBoy creates the console subfolders under the folder you choose.";
        foreach (var prompt in new[] { "LB", "RB" }) sheet.PromptButtons[prompt].Visibility = Visibility.Collapsed;
        sheet.Chosen += index =>
        {
            string? selected = null;
            if (index == 0)
            {
                var picker = new ImageFilePicker(settings, log, pad, "Choose the shortcut import folder",
                    FilePickerKind.ShortcutFolder, ShortcutFolder) { Owner = sheet, Topmost = true };
                if (picker.ShowDialog() != true) return;
                selected = picker.ResultPath;
            }

            try
            {
                ShortcutFolderStore.SaveRoot(selected);
                shortcutFolder = selected;
                sheet.DialogResult = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.Write($"Shortcut folder preference could not save: {ex.Message}");
                sheet.Status.Text = "Could not save the shortcut folder. " + ex.Message;
            }
        };
        if (sheet.ShowDialog() != true) return;
        ShortcutScanStatus.Text = "";
        UpdateShortcutSettings();
        if (scan && ShortcutFolder is not null) _ = ScanShortcutFolder();
    }

    private Task ScanShortcutFolder(bool startup = false)
    {
        if (ShortcutFolder is not { } root) return Task.CompletedTask;
        return RunShortcutImport(token => ShortcutImport.Scan(root, startup, token));
    }

    private async Task PickGameShortcut()
    {
        if (shortcutWork) return;
        var picker = new ImageFilePicker(settings, log, pad, "Choose a Windows shortcut or executable",
            FilePickerKind.GameShortcut, ShortcutFolder) { Owner = this, Topmost = true };
        if (picker.ShowDialog() != true || picker.ResultPath is not { } file) return;

        var sheet = new ControllerSheet(this, "Choose the Steam collection", ThemeIndex);
        var consoles = ShortcutConsole.All;
        var consolePreferences = ConsolePreferences.Load(settings, library.UserDirectory);
        sheet.SetRows(consoles.Select(consolePreferences.Name));
        var inferred = ShortcutFolders.InferConsole(ShortcutFolder, file);
        if (inferred is not null) sheet.Rows.SelectedIndex = Array.IndexOf(consoles, inferred);
        sheet.Rows.ScrollIntoView(sheet.Rows.SelectedItem);
        sheet.PromptButtons["LB"].Content = "Previous page";
        sheet.PromptButtons["RB"].Content = "Next page";
        sheet.Status.Text = Path.GetFileName(file);
        ShortcutConsole? chosen = null;
        sheet.Chosen += index => { chosen = consoles[index]; sheet.DialogResult = true; };
        if (sheet.ShowDialog() != true || chosen is null) return;
        if (ShortcutFolder is null) ChooseShortcutFolder(scan: false);
        if (ShortcutFolder is { } root)
            await RunShortcutImport(token => ShortcutImport.Add(file, chosen, token, root));
    }

    private async Task RunShortcutImport(Func<CancellationToken, Task<ShortcutImportResult>> run)
    {
        if (shortcutWork) return;
        shortcutWork = true;
        ShortcutScanStatus.Text = "Checking Steam for shortcuts.";
        UpdateShortcutSettings();
        try
        {
            var result = await run(closing.Token);
            ShortcutScanStatus.Text = result.Message;
            log.Write("Shortcut import. " + result.Message);
            if (result.Added == 0 && result.Filed == 0 && result.Renamed == 0 && result.Failed != 0) return;
            // Let an active refresh finish before merging the new Steam entries.
            while (libraryRefreshing || busy)
                await Task.Delay(250, closing.Token);
            if (result.Added != 0 || result.Filed != 0 || result.Renamed != 0)
                await RefreshLibrary(true);
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
        finally
        {
            shortcutWork = false;
            if (!closing.IsCancellationRequested) UpdateShortcutSettings();
        }
    }

    private static (string Path, string Suffix) SplitShortcutTarget(string? executable)
    {
        var command = executable?.Trim() ?? "";
        var end = command.StartsWith('"') ? command.IndexOf('"', 1) : -1;
        if (end > 0)
            return (command[1..end], command[(end + 1)..]);
        var extension = System.Text.RegularExpressions.Regex.Match(command,
            @"\.(?:exe|com|bat|cmd|lnk)(?=\s|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return extension.Success ? (command[..(extension.Index + extension.Length)], command[(extension.Index + extension.Length)..])
            : (command.Trim('"'), "");
    }

    private async Task EditLaunchArguments(Game game)
    {
        var sheet = new ControllerSheet(this, "Launch options / " + game.Name, ThemeIndex, search: true, argumentKeyboard: true);
        sheet.Query.FontFamily = new FontFamily("Consolas");
        System.Windows.Automation.AutomationProperties.SetName(sheet.Query, "New launch argument");
        sheet.Rows.ItemTemplate = null;
        sheet.ChooseOnDoubleClick = false;
        var buttons = SettingsButtonTemplate(ThemeIndex, sheet.Palette.Selection, sheet.Palette.Line);
        ScrollViewer.SetHorizontalScrollBarVisibility(sheet.Rows, ScrollBarVisibility.Disabled);
        foreach (var prompt in new[] { "Y", "LB", "RB", "View", "Menu" }) sheet.PromptButtons[prompt].Visibility = Visibility.Collapsed;
        sheet.Status.Text = "Type an argument above or press X for the keyboard. Select a capsule to remove it.";

        var original = game.LaunchOptions ?? "";
        var originalTokens = ShortcutArguments.Tokens(original);
        var arguments = new List<(string[] Tokens, ListBoxItem Row)>();
        var saved = false;
        var targetCommand = game.Executable;
        var startIn = game.StartDirectory;
        var targetField = new TextBlock();
        var startField = new TextBlock();
        AddPathRow("Target", targetField, () => BrowseShortcutPath(true));
        AddPathRow("Start in", startField, () => BrowseShortcutPath(false));
        UpdatePaths();
        ((Panel)sheet.Query.Parent).Children.Remove(sheet.Query);
        sheet.Rows.Items.Add(new ListBoxItem { Content = sheet.Query, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Tag = (Action)(() => sheet.Query.Focus()) });
        var addTyped = RightAlignedRow();
        var addFullscreen = RightAlignedRow();
        var addPlay = RightAlignedRow();
        var save = RightAlignedRow();
        AddActionRow(addTyped, "Add typed arguments", AddTypedArguments);
        AddActionRow(addFullscreen, "Add --fullscreen", () => AddArgument(["--fullscreen"]));
        AddActionRow(addPlay, "Add --play", () => AddArgument(["--play"]));
        AddActionRow(save, "Save launch options", () => _ = SaveArguments());
        foreach (var group in ShortcutArguments.Groups(original)) AddArgument(group);
        UpdateActions();
        sheet.Rows.SelectedIndex = 0;
        sheet.Query.TextChanged += (_, _) => UpdateActions();
        sheet.Chosen += index => Run((ListBoxItem)sheet.Rows.Items[index]);
        sheet.HandleNavigation = action =>
        {
            if (sheet.Working) return action == PadAction.Exit;
            if (action != PadAction.Play || !sheet.Query.IsKeyboardFocusWithin) return false;
            AddTypedArguments();
            return true;
        };
        sheet.Closing += (_, e) => e.Cancel = sheet.Working && !closing.IsCancellationRequested;

        void AddPathRow(string caption, TextBlock value, Action open)
        {
            var row = new ListBoxItem { Tag = open, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            value.TextWrapping = TextWrapping.Wrap;
            value.FontFamily = sheet.Query.FontFamily;
            value.FontSize = 16;
            var label = new TextBlock { Text = caption, FontSize = 17, FontWeight = FontWeights.SemiBold };
            var button = MakeButton("");
            button.Padding = new Thickness(12, 6, 12, 6);
            button.HorizontalContentAlignment = HorizontalAlignment.Left;
            button.Content = new StackPanel { Children = { label, value } };
            button.Click += (_, _) => Run(row);
            System.Windows.Automation.AutomationProperties.SetName(button, caption);
            value.SetBinding(ToolTipProperty, new System.Windows.Data.Binding(nameof(TextBlock.Text)) { Source = value });
            row.Content = button;
            sheet.Rows.Items.Add(row);
        }

        void UpdatePaths()
        {
            var target = SplitShortcutTarget(targetCommand).Path;
            targetField.Text = string.IsNullOrWhiteSpace(target) ? "Unset" : target;
            startField.Text = string.IsNullOrWhiteSpace(startIn) ? "Unset" : startIn.Trim().Trim('"');
        }

        void BrowseShortcutPath(bool chooseTarget)
        {
            var (target, suffix) = SplitShortcutTarget(targetCommand);
            string? FullPath(string? path, string basePath)
            {
                if (string.IsNullOrWhiteSpace(path)) return null;
                try { return Path.GetFullPath(Environment.ExpandEnvironmentVariables(path.Trim().Trim('"')), basePath); }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
            }
            var basePath = settings.BaseDirectory;
            var absoluteTargetFolder = Path.IsPathFullyQualified(Environment.ExpandEnvironmentVariables(target))
                && FullPath(target, basePath) is { } absoluteTarget ? Path.GetDirectoryName(absoluteTarget) : null;
            var workingFolder = FullPath(startIn, absoluteTargetFolder ?? basePath);
            var expandedTarget = FullPath(target, workingFolder ?? basePath);
            var targetFolder = expandedTarget is null ? null : Path.GetDirectoryName(expandedTarget);
            var picker = new ImageFilePicker(settings, log, pad, chooseTarget ? "Choose shortcut target" : "Choose Start in folder",
                chooseTarget ? FilePickerKind.ShortcutTarget : FilePickerKind.ShortcutFolder,
                chooseTarget ? targetFolder ?? workingFolder : workingFolder ?? targetFolder, chooseTarget ? expandedTarget : null)
            { Owner = sheet, Topmost = true };
            try
            {
                if (picker.ShowDialog() != true || picker.ResultPath is not { } selected) return;
                if (chooseTarget && !string.Equals(expandedTarget, selected, StringComparison.OrdinalIgnoreCase))
                    targetCommand = $"\"{selected}\"{suffix}";
                else if (!chooseTarget && !string.Equals(workingFolder, selected, StringComparison.OrdinalIgnoreCase))
                    startIn = selected;
                UpdatePaths();
            }
            finally { pad.Reset(); }
        }

        void AddActionRow(ListBoxItem row, string caption, Action run)
        {
            row.Tag = run;
            row.FontSize = 17;
            var button = MakeButton(caption);
            button.Padding = new Thickness(10, 6, 10, 6);
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            button.Click += (_, _) => Run(row);
            row.Content = button;
            sheet.Rows.Items.Add(row);
        }

        static ListBoxItem RightAlignedRow() => new() { HorizontalAlignment = HorizontalAlignment.Right };

        Button MakeButton(string caption) => new()
        {
            Content = caption,
            Focusable = false,
            Template = buttons,
            Background = sheet.ActionFill,
            Foreground = sheet.Palette.Ink,
            BorderBrush = sheet.ThemedButtons ? Brushes.Transparent : sheet.Palette.Line,
            BorderThickness = new Thickness(sheet.ThemedButtons ? 0 : 1),
            MinHeight = 34
        };

        void Run(ListBoxItem row)
        {
            if (sheet.Working || !row.IsEnabled || row.Content is Button { IsEnabled: false }) return;
            sheet.Rows.SelectedItem = row;
            ((Action)row.Tag)();
        }

        void AddTypedArguments()
        {
            if (string.IsNullOrWhiteSpace(sheet.Query.Text)) return;
            foreach (var group in ShortcutArguments.Groups(sheet.Query.Text)) AddArgument(group);
            sheet.Query.Clear();
        }

        void AddArgument(string[] tokens)
        {
            var text = ShortcutArguments.Format(tokens);
            var row = RightAlignedRow();
            row.Tag = (Action)(() =>
            {
                arguments.RemoveAll(argument => ReferenceEquals(argument.Row, row));
                var index = sheet.Rows.Items.IndexOf(row);
                sheet.Rows.Items.Remove(row);
                sheet.Rows.SelectedIndex = Math.Min(index, sheet.Rows.Items.Count - 1);
                UpdateActions();
            });
            var remove = MakeButton("\u00D7");
            if (!sheet.ThemedButtons) remove.Background = sheet.Palette.Inset;
            remove.MinWidth = 32;
            remove.FontSize = 21;
            remove.FontWeight = FontWeights.SemiBold;
            remove.HorizontalContentAlignment = HorizontalAlignment.Center;
            remove.Margin = new Thickness(10, 0, 0, 0);
            remove.ToolTip = "Remove " + text;
            System.Windows.Automation.AutomationProperties.SetName(remove, "Remove " + text);
            remove.Click += (_, _) => Run(row);
            DockPanel.SetDock(remove, Dock.Right);
            var label = new TextBlock { Text = text, Foreground = sheet.Palette.Ink,
                FontFamily = sheet.Query.FontFamily, FontSize = 17,
                TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            row.Content = new Border { Background = sheet.Palette.Tile, CornerRadius = new CornerRadius(16),
                Padding = new Thickness(12, 4, 6, 4), HorizontalAlignment = HorizontalAlignment.Right,
                Child = new DockPanel { Children = { remove, label } } };
            arguments.Add((tokens, row));
            sheet.Rows.Items.Insert(sheet.Rows.Items.IndexOf(save), row);
            UpdateActions();
        }

        void UpdateActions()
        {
            ((Button)addTyped.Content).IsEnabled = !string.IsNullOrWhiteSpace(sheet.Query.Text);
            ((Button)addFullscreen.Content).IsEnabled = !HasFlag("--fullscreen");
            ((Button)addPlay.Content).IsEnabled = !HasFlag("--play");
        }

        bool HasFlag(string flag) => arguments.Any(argument => argument.Tokens[0].Equals(flag, StringComparison.Ordinal) ||
            argument.Tokens[0].StartsWith(flag + "=", StringComparison.Ordinal));

        async Task SaveArguments()
        {
            if (sheet.Working) return;
            AddTypedArguments();
            var tokens = arguments.SelectMany(argument => argument.Tokens).ToArray();
            var pathChanged = game.Executable != targetCommand || game.StartDirectory != startIn;
            var argumentsChanged = !tokens.SequenceEqual(originalTokens);
            if (!pathChanged && !argumentsChanged)
            {
                sheet.DialogResult = true;
                return;
            }
            sheet.Working = true;
            sheet.Status.Text = "Saving shortcut properties in Steam.";
            try
            {
                var updated = game with { Executable = targetCommand, StartDirectory = startIn,
                    LaunchOptions = argumentsChanged ? ShortcutArguments.Format(tokens) : game.LaunchOptions };
                var applied = pathChanged ? await ShortcutImport.SetLaunchProperties(game, updated, sheet.Lifetime.Token)
                    : await ShortcutImport.SetLaunchOptions(game, updated.LaunchOptions!, sheet.Lifetime.Token);
                if (!applied)
                {
                    sheet.Status.Text = "Steam did not save the shortcut properties. Check that Steam is open to this account.";
                    return;
                }
                saved = true;
                sheet.Working = false;
                sheet.DialogResult = true;
            }
            catch (OperationCanceledException) when (sheet.Lifetime.IsCancellationRequested) { }
            finally { sheet.Working = false; }
        }
        sheet.ShowDialog();
        if (!saved || closing.IsCancellationRequested) return;
        await RefreshLibrary(true);
        DetailStatus.Text = "Shortcut properties saved in Steam.";
    }

    private void DetailControllerClicked(object sender, RoutedEventArgs e)
    {
        SetDetailFocus(DetailFocus.Controller);
        _ = OpenSteamControllerSettings();
    }

    private async Task OpenSteamControllerSettings()
    {
        if (busy || Selected is not { } game) return;
        busy = true;
        steamUiHandoff = true;
        focusReturnTimer.Stop();
        CancelHover();
        StopGalleryMovie();
        DetailStatus.Text = "Opening controller settings in Steam.";
        try
        {
            Topmost = false;
            WindowState = WindowState.Minimized;
            if (!await steam.PrepareBigPicture(closing.Token))
                throw new IOException("Steam Big Picture did not open.");

            var opened = false;
            for (var attempt = 0; attempt < 10 && steamUiHandoff; attempt++)
            {
                if (SteamShortcutCommands.Succeeded(await SteamUiBridge.Evaluate(
                        SteamControllerSettings.Open(game.ArtworkId), closing.Token, 1500)) &&
                    await SteamControllerSettings.IsOpen(game.ArtworkId, closing.Token) == true)
                {
                    opened = true;
                    break;
                }
                await Task.Delay(250, closing.Token);
            }

            if (!steamUiHandoff) return;
            if (!opened) throw new IOException("Steam could not open this game’s Big Picture controller page.");
            Desktop.ShowBigPicture();
            DetailStatus.Text = "";
            busy = false;
            var inactiveFrames = 0;
            var unreadableFrames = 0;
            while (steamUiHandoff && WindowState == WindowState.Minimized)
            {
                await Task.Delay(350, closing.Token);
                var page = await SteamControllerSettings.IsOpen(game.ArtworkId, closing.Token);
                inactiveFrames = page == false || !Desktop.SteamBigPictureVisible() ? inactiveFrames + 1 : 0;
                unreadableFrames = page is null ? unreadableFrames + 1 : 0;
                if (inactiveFrames >= 2 || unreadableFrames >= 4 && !Desktop.SteamHasFocus())
                {
                    await Restore(true);
                    break;
                }
            }
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            log.Write($"Controller settings for {game.Key}: {ex.Message}");
            await Restore(true);
            DetailStatus.Text = ex.Message;
        }
        finally { busy = false; }
    }
}
