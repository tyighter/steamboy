using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using FakeSteam.Windows;

namespace FakeSteam.Presentation;

public sealed class OnScreenKeyboard : Border
{
    private sealed record Key(string Value, string Label, double Width = 1);
    private sealed record KeyView(Key Key, Button Button, double Center);

    private static readonly Brush Deck = ColorBrush("#202326");
    private static readonly Brush KeyFill = ColorBrush("#363D42");
    private static readonly Brush ActionFill = ColorBrush("#465159");
    private static readonly Brush SelectedFill = ColorBrush("#54738A");
    private static readonly Brush ConfirmFill = ColorBrush("#9AC8ED");
    private static readonly Brush FocusLine = ColorBrush("#D7ECFF");
    private static readonly Brush Ink = ColorBrush("#F4F7F9");
    private static readonly Brush ConfirmInk = ColorBrush("#112837");
    private static readonly ControlTemplate KeyTemplate = CreateTemplate();

    private DialogPalette? palette;
    private readonly StackPanel board = new();
    private readonly List<List<KeyView>> rows = [];
    private TextBox? target;
    internal Action<string>? EditRequested { get; set; }
    private bool shifted, symbols;
    private int rowIndex = 1, columnIndex;
    private double preferredX = .5;

    internal event Action? Accepted;
    internal event Action? Dismissed;

    private readonly bool showShortcuts;
    internal bool AtTopEdge => rowIndex == 0;

    public OnScreenKeyboard() : this(true) { }

    internal OnScreenKeyboard(bool showShortcuts)
    {
        this.showShortcuts = showShortcuts;
        Resources["KeyRadius"] = new CornerRadius(8);
        Background = Deck;
        CornerRadius = new CornerRadius(13);
        Padding = new Thickness(9);
        MaxWidth = 850;
        MaxHeight = 300;
        Child = new Viewbox { Child = board, Stretch = Stretch.Uniform };
        AutomationProperties.SetName(this, "On-screen keyboard");
        RenderKeys();
    }

    internal void ApplyPalette(DialogPalette colors)
    {
        // Keep the large Horizon panel highlight off the small, repeating key faces.
        palette = colors.Tile == HorizonMenu.PanelFill ? colors with { Tile = ColorBrush("#244930") } : colors;
        Background = colors.Inset;
        CornerRadius = colors.FrameRadius;
        Resources["KeyRadius"] = colors.Radius;
        RenderKeys();
    }

    internal void Attach(TextBox text, bool moveToEnd = false)
    {
        target = text;
        if (moveToEnd) target.CaretIndex = target.Text.Length;
    }

    internal void Navigate(PadAction action)
    {
        switch (action)
        {
            case PadAction.X: Erase(); return;
            case PadAction.Search: Accepted?.Invoke(); return;
            case PadAction.Exit: Dismissed?.Invoke(); return;
        }
        if (action == PadAction.Play) { Press(); return; }
        if (action is PadAction.Previous or PadAction.Next)
        {
            Select(rowIndex, Math.Clamp(columnIndex + (action == PadAction.Next ? 1 : -1), 0, rows[rowIndex].Count - 1), true);
            return;
        }
        if (action is not (PadAction.Up or PadAction.Down)) return;
        var row = Math.Clamp(rowIndex + (action == PadAction.Down ? 1 : -1), 0, rows.Count - 1);
        if (row == rowIndex) return;
        var next = Enumerable.Range(0, rows[row].Count).MinBy(index => Math.Abs(rows[row][index].Center - preferredX));
        Select(row, next, false);
    }

    internal void Press()
    {
        var key = rows[rowIndex][columnIndex].Key;
        switch (key.Value)
        {
            case "done": Accepted?.Invoke(); break;
            case "shift": ToggleCase(); break;
            case "symbols":
                symbols = !symbols;
                RenderKeys();
                break;
            case "erase": Erase(); break;
            case "clear":
                if (target is { } box) box.Clear();
                else EditRequested?.Invoke("clear");
                break;
            default: Insert(shifted && !symbols ? key.Value.ToUpperInvariant() : key.Value); break;
        }
    }

    internal void ToggleCase()
    {
        shifted = !shifted;
        symbols = false;
        RenderKeys();
    }

    internal void Insert(string text)
    {
        if (target is null) { EditRequested?.Invoke(text); return; }
        if (target.MaxLength > 0 && target.Text.Length - target.SelectionLength + text.Length > target.MaxLength) return;
        var start = target.SelectionStart;
        target.SelectedText = text;
        target.CaretIndex = start + text.Length;
    }

    internal void Erase()
    {
        if (target is null) { EditRequested?.Invoke("erase"); return; }
        if (target.SelectionLength == 0 && target.CaretIndex > 0)
        {
            var caret = target.CaretIndex;
            var start = StringInfo.ParseCombiningCharacters(target.Text[..caret])[^1];
            target.Select(start, caret - start);
        }
        Insert("");
    }

    private void RenderKeys()
    {
        Key[] Characters(string text) => text.Select(character =>
            new Key(character.ToString(), shifted && !symbols ? char.ToUpperInvariant(character).ToString() : character.ToString())).ToArray();
        Key[][] layout =
        [
            Characters(symbols ? "!@#$%^&*()" : "1234567890"),
            Characters(symbols ? "-_=+[]{}<>" : "qwertyuiop"),
            Characters(symbols ? "\\|/:;'\"?~" : "asdfghjkl"),
            [symbols ? new("clear", "Clear", 1.5) : new("shift", "⇧", 1.5),
                .. Characters(symbols ? "\u0060…–—€£·" : "zxcvbnm"), new("erase", "⌫", 1.5)],
            [new("symbols", symbols ? "ABC" : "?123", 1.6), new(",", ","), new(" ", "Space", 4.6),
                new(".", "."), new("done", "Done", 1.8)]
        ];
        board.Children.Clear();
        rows.Clear();
        for (var row = 0; row < layout.Length; row++)
        {
            var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            var buttons = new List<KeyView>();
            rows.Add(buttons);
            board.Children.Add(bar);
            var center = (10 - layout[row].Sum(key => key.Width)) / 2;
            for (var column = 0; column < layout[row].Length; column++)
            {
                var key = layout[row][column];
                var button = new Button
                {
                    Content = key.Label, Template = KeyTemplate, Focusable = false, Width = key.Width * 62 - 6, Height = 43,
                    Margin = new Thickness(3), BorderThickness = new Thickness(2), FontFamily = new FontFamily("Segoe UI"),
                    FontSize = key.Value is "erase" or "shift" ? 25 : key.Value is "symbols" or "done" or " " or "clear" ? 17 : 23
                };
                AutomationProperties.SetName(button, key.Value switch { "shift" => "Shift", "erase" => "Backspace", _ => key.Label });
                var keyRow = row;
                var keyColumn = column;
                button.Click += (_, _) => { Select(keyRow, keyColumn, true); Press(); };
                buttons.Add(new KeyView(key, button, center + key.Width / 2));
                center += key.Width;
                bar.Children.Add(button);
            }
        }
        columnIndex = Math.Min(columnIndex, rows[rowIndex].Count - 1);
        Paint();
        if (!showShortcuts) return;
        var shortcuts = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var (label, action) in new[] { ("X Backspace", PadAction.X), ("Menu Done", PadAction.Search), ("B Close", PadAction.Exit) })
        {
            var prompt = new Button
            {
                Content = label, Focusable = false, Foreground = palette?.Ink ?? Ink, Background = palette?.Tile ?? ActionFill, Template = KeyTemplate,
                Width = 126, Height = 28, FontSize = 14, Margin = new Thickness(5, 4, 5, 0)
            };
            prompt.Click += (_, _) => Navigate(action);
            shortcuts.Children.Add(prompt);
        }
        board.Children.Add(shortcuts);
    }

    private void Select(int row, int column, bool rememberX)
    {
        if (rememberX) preferredX = rows[row][column].Center;
        if (row == rowIndex && column == columnIndex) return;
        PaintKey(rows[rowIndex][columnIndex], false);
        rowIndex = row;
        columnIndex = column;
        PaintKey(rows[rowIndex][columnIndex], true);
    }

    private void Paint()
    {
        foreach (var row in rows)
        foreach (var key in row) PaintKey(key, false);
        PaintKey(rows[rowIndex][columnIndex], true);
    }

    private void PaintKey(KeyView view, bool selected)
    {
        var key = view.Key.Value;
        if (palette != null)
        {
            view.Button.Background = selected || key == "done" || key == "shift" && shifted ? palette.Selection : palette.Tile;
            view.Button.Foreground = palette.Ink;
            view.Button.BorderBrush = selected ? palette.Focus : Brushes.Transparent;
            return;
        }
        view.Button.Background = key == "done" ? ConfirmFill : selected ? SelectedFill :
            key == "shift" && shifted ? SelectedFill : key is "shift" or "erase" or "clear" or "symbols" ? ActionFill : KeyFill;
        view.Button.Foreground = key == "done" ? ConfirmInk : Ink;
        view.Button.BorderBrush = selected ? FocusLine : Brushes.Transparent;
    }

    private static Brush ColorBrush(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    private static ControlTemplate CreateTemplate()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetResourceReference(CornerRadiusProperty, "KeyRadius");
        border.SetValue(BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        border.SetValue(BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        content.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(content);
        return new ControlTemplate(typeof(Button)) { VisualTree = border };
    }
}

