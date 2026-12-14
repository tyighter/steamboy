using System.Windows;
using System.Windows.Controls;

namespace FakeSteam.Presentation;

public static class PromptInput
{
    public static readonly DependencyProperty KeyboardProperty = DependencyProperty.RegisterAttached(
        "Keyboard", typeof(bool), typeof(PromptInput), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));
    public static bool GetKeyboard(DependencyObject element) => (bool)element.GetValue(KeyboardProperty);
    public static void SetKeyboard(DependencyObject element, bool value) => element.SetValue(KeyboardProperty, value);

    public static readonly DependencyProperty SolidGlyphsProperty = DependencyProperty.RegisterAttached(
        "SolidGlyphs", typeof(bool), typeof(PromptInput), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));
    public static bool GetSolidGlyphs(DependencyObject element) => (bool)element.GetValue(SolidGlyphsProperty);
    public static void SetSolidGlyphs(DependencyObject element, bool value) => element.SetValue(SolidGlyphsProperty, value);

    public static readonly DependencyProperty KeyLabelProperty = DependencyProperty.RegisterAttached(
        "KeyLabel", typeof(string), typeof(PromptInput), new PropertyMetadata(""));
    public static string GetKeyLabel(DependencyObject element) => (string)element.GetValue(KeyLabelProperty);
    public static void SetKeyLabel(DependencyObject element, string value) => element.SetValue(KeyLabelProperty, value);

    private static bool keyboard;

    internal static void Use(Window window, bool keyboard)
    {
        PromptInput.keyboard = keyboard;
        Sync(window);
    }

    internal static void Sync(Window window)
    {
        if (GetKeyboard(window) != keyboard) SetKeyboard(window, keyboard);
    }

    internal static void Configure(Window window, Func<Button, string?> keyLabel)
    {
        foreach (var button in Buttons(window))
        {
            if (button.Tag is not ("A" or "B" or "X" or "Y" or "LB" or "RB" or "Menu" or "View")) continue;
            var label = keyLabel(button) ?? button.Tag switch { "A" => "Enter", "B" => "Esc", _ => (string)button.Tag };
            SetKeyLabel(button, label);
        }
        Sync(window);
    }

    private static IEnumerable<Button> Buttons(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is Button button) yield return button;
            foreach (var buttonInChild in Buttons(child)) yield return buttonInChild;
        }
    }
}
