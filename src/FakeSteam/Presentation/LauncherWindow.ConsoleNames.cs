using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FakeSteam.Steam;
using FakeSteam.Windows;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private sealed record ConsoleNameRow(ShortcutConsole Console, Border Row, Button Capsule, TextBox Field);
    private readonly StackPanel consoleNamesPanel = new() { MaxWidth = 600, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly List<ConsoleNameRow> consoleNameRows = [];
    private SteamLibrary? consoleNamesSnapshot;
    private ConsoleNameRow? consoleNameEditor;
    private int consoleNameIndex;
    private bool savingConsoleName;

    private void UpdateConsoleNames()
    {
        if (!settingsOpen || ConsoleNamesRow.Visibility != Visibility.Visible)
        {
            CloseConsoleNameEditor();
            return;
        }

        if (!ReferenceEquals(consoleNamesSnapshot, library))
        {
            CloseConsoleNameEditor();
            var previous = consoleNameRows.ElementAtOrDefault(consoleNameIndex)?.Console.Key;
            consoleNamesSnapshot = library;
            consoleNameRows.Clear();
            consoleNamesPanel.Children.Clear();
            var preferences = ConsolePreferences.Load(settings, library.UserDirectory);
            var roles = new CollectionRoles(settings);
            var active = library.Collections.Where(collection => collection.Games.Count > 0)
                .ToLookup(collection => preferences.Platform(collection, roles));
            var canRename = uint.TryParse(Path.GetFileName(library.UserDirectory), out _);
            foreach (var console in ShortcutConsole.All.Append(ConsolePreferences.SteamConsole)
                .OrderBy(OfficialConsoleName, StringComparer.CurrentCultureIgnoreCase))
            {
                if (active[console.Key].FirstOrDefault() is not { } collection) continue;
                AddConsoleNameRow(console, collection.Name, canRename);
            }
            consoleNameIndex = Math.Max(0, consoleNameRows.FindIndex(row => row.Console.Key == previous));
        }

        ConsoleNamesRow.BorderBrush = Brushes.Transparent;
        ConsoleNamesRow.Visibility = consoleNameRows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void AddConsoleNameRow(ShortcutConsole console, string name, bool canRename)
    {
        var official = OfficialConsoleName(console);
        var label = new TextBlock { Text = official, FontSize = 22, VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 12, 0) };
        label.SetResourceReference(TextBlock.ForegroundProperty, "SettingsTextBrush");
        var capsule = new Button { Content = name, FontSize = 20, Padding = new Thickness(16, 7, 16, 7), MinHeight = 46,
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, IsEnabled = canRename, Template = ConsoleCapsuleTemplate() };
        capsule.SetResourceReference(Control.BackgroundProperty, "SettingsControlBrush");
        capsule.SetResourceReference(Control.ForegroundProperty, "SettingsTextBrush");
        capsule.SetResourceReference(Control.BorderBrushProperty, "SettingsAccentBrush");
        var field = new TextBox { MaxLength = 80, FontSize = 20, MinHeight = 46, Padding = new Thickness(10, 6, 10, 6),
            Visibility = Visibility.Collapsed, VerticalContentAlignment = VerticalAlignment.Center };
        field.SetResourceReference(Control.BackgroundProperty, "SettingsControlBrush");
        field.SetResourceReference(Control.ForegroundProperty, "SettingsTextBrush");
        field.SetResourceReference(Control.BorderBrushProperty, "SettingsAccentBrush");
        field.SetResourceReference(TextBox.CaretBrushProperty, "SettingsTextBrush");
        AutomationProperties.SetName(capsule, $"Rename {official}: {name}");
        AutomationProperties.SetName(field, $"{official} collection name");

        var grid = new Grid { MinHeight = 39 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = 135 });
        grid.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = 135 });
        Grid.SetColumn(capsule, 1);
        Grid.SetColumn(field, 1);
        grid.Children.Add(label);
        grid.Children.Add(capsule);
        grid.Children.Add(field);
        var border = new Border { Child = grid, Padding = new Thickness(10, 4, 10, 4),
            Margin = new Thickness(0, 0, 0, 4), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7) };
        var row = new ConsoleNameRow(console, border, capsule, field);
        consoleNameRows.Add(row);
        consoleNamesPanel.Children.Add(border);
        capsule.Click += (_, _) => OpenConsoleNameEditor(row);
    }

    private static ControlTemplate ConsoleCapsuleTemplate()
    {
        var border = new FrameworkElementFactory(typeof(Border), "Capsule");
        border.SetValue(Border.CornerRadiusProperty, new DynamicResourceExtension("SettingsCapsuleRadius"));
        border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        var content = new FrameworkElementFactory(typeof(TextBlock));
        content.SetValue(TextBlock.TextProperty, new TemplateBindingExtension(ContentControl.ContentProperty));
        content.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        content.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(content);
        var template = new ControlTemplate(typeof(Button)) { VisualTree = border };
        var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("SettingsHoverBrush"), "Capsule"));
        template.Triggers.Add(hover);
        return template;
    }

    private void OpenConsoleNameEditor(ConsoleNameRow row)
    {
        if (savingConsoleName || shortcutWork || !row.Capsule.IsEnabled) return;
        CloseConsoleNameEditor();
        consoleNameIndex = consoleNameRows.IndexOf(row);
        settingsRow = SettingsRow.ConsoleNames;
        settingsRailFocused = false;
        consoleNameEditor = row;
        row.Field.Text = (string)row.Capsule.Content;
        row.Capsule.Visibility = Visibility.Collapsed;
        row.Field.Visibility = Visibility.Visible;
        SettingsError.Text = "";
        Render(false);
        row.Field.Focus();
        row.Field.SelectAll();
    }

    private void CloseConsoleNameEditor()
    {
        if (consoleNameEditor is not { } row) return;
        consoleNameEditor = null;
        row.Field.Visibility = Visibility.Collapsed;
        row.Capsule.Visibility = Visibility.Visible;
    }

    private async Task SaveConsoleName()
    {
        if (savingConsoleName || shortcutWork || consoleNameEditor is not { } row) return;
        var snapshot = library;
        var value = row.Field.Text.Trim();
        savingConsoleName = true;
        row.Field.IsReadOnly = true;
        try
        {
            if (!string.Equals(value, row.Capsule.Content as string, StringComparison.Ordinal))
            {
                await Task.Run(() => ConsolePreferences.Load(settings, snapshot.UserDirectory)
                    .SaveName(settings, snapshot, row.Console, value));
                CloseConsoleNameEditor();
                await RefreshCollectionLabels();
            }
            else { CloseConsoleNameEditor(); Render(); }
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            SettingsError.Text = ex.Message;
            row.Field.Focus();
        }
        finally
        {
            savingConsoleName = false;
            row.Field.IsReadOnly = false;
        }
    }

    private bool NavigateConsoleNames(PadAction action)
    {
        if (savingConsoleName) return true;
        if (consoleNameEditor is { } editor)
        {
            if (action == PadAction.Play) _ = SaveConsoleName();
            else if (action == PadAction.Exit) { CloseConsoleNameEditor(); Render(); }
            else if (action == PadAction.X)
            {
                var keyboard = new ControllerSheet(this, OfficialConsoleName(editor.Console), ThemeIndex, search: true, argumentKeyboard: true);
                keyboard.Query.Text = editor.Field.Text;
                keyboard.SetRows(["Use name"]);
                keyboard.Chosen += _ => { editor.Field.Text = keyboard.Query.Text; keyboard.Close(); };
                keyboard.ShowDialog();
                pad.Reset();
                editor.Field.Focus();
            }
            return action is PadAction.Play or PadAction.Exit or PadAction.X or PadAction.Up or PadAction.Down
                or PadAction.Previous or PadAction.Next;
        }
        if (consoleNameRows.Count == 0) return false;
        if (action == PadAction.Play)
        {
            OpenConsoleNameEditor(consoleNameRows[consoleNameIndex]);
            return true;
        }
        if (action == PadAction.Up && consoleNameIndex == 0) return false;
        if (action is not (PadAction.Up or PadAction.Down)) return false;
        consoleNameIndex = Math.Clamp(consoleNameIndex + (action == PadAction.Down ? 1 : -1), 0, consoleNameRows.Count - 1);
        UpdateSettingsFocus();
        consoleNameRows[consoleNameIndex].Row.BringIntoView();
        return true;
    }

    private static string OfficialConsoleName(ShortcutConsole console) => console.Key switch
    {
        "nonsteam" => "Non-Steam games",
        "3ds" => "Nintendo 3DS", "ds" => "Nintendo DS", "gamecube" => "Nintendo GameCube",
        "n64" => "Nintendo 64", "nes" => "Nintendo Entertainment System", "snes" => "Super Nintendo Entertainment System",
        "switch" => "Nintendo Switch", "switch2" => "Nintendo Switch 2",
        "ps1" => "PlayStation", "ps2" => "PlayStation 2", "ps3" => "PlayStation 3",
        "ps4" => "PlayStation 4", "ps5" => "PlayStation 5", "psp" => "PlayStation Portable", "psvita" => "PlayStation Vita",
        "dreamcast" => "Sega Dreamcast", "saturn" => "Sega Saturn", "genesis" => "Sega Genesis",
        "mastersystem" => "Sega Master System", "gamegear" => "Sega Game Gear",
        _ => console.Name
    };
}
