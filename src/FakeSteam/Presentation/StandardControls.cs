using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FakeSteam.Presentation;

internal static class StandardControls
{
    private static readonly Lazy<ResourceDictionary> styles = new(() => new ResourceDictionary
    {
        Source = new Uri("/SteamBoy;component/Presentation/StandardControls.xaml", UriKind.Relative)
    });

    internal static Style MenuButton => (Style)styles.Value["MenuButton"];
    internal static Style Button => (Style)styles.Value["StandardButton"];
    internal static ControlTemplate ButtonTemplate => (ControlTemplate)styles.Value["StandardButtonTemplate"];
    internal static Brush Secondary => (Brush)styles.Value["StandardButtonFill"];
    internal static Brush Primary => (Brush)styles.Value["StandardPrimaryFill"];
    internal static CornerRadius Radius => (CornerRadius)styles.Value["ThemeButtonRadius"];
    internal static Style XmbButton => (Style)styles.Value["XmbButton"];
    internal static Brush XmbSecondary => (Brush)styles.Value["XmbButtonFill"];
    internal static Brush XmbPrimary => (Brush)styles.Value["XmbPrimaryFill"];
    internal static CornerRadius XmbRadius => (CornerRadius)styles.Value["XmbButtonRadius"];

    internal static void ApplyPalette(ResourceDictionary resources, int theme)
    {
        if (theme != 1)
        {
            var radius = resources["DialogRadius"] is CornerRadius value ? value : Radius;
            resources["ThemeButtonRadius"] = radius;
            resources["PromptHoverBrush"] = theme switch { 2 => XmbSecondary, 0 => Secondary, _ => new SolidColorBrush(Color.FromArgb(40, 123, 169, 190)) };
            resources["PromptCornerRadius"] = radius;
        }
        else
        {
            resources.Remove("PromptHoverBrush");
            resources.Remove("PromptCornerRadius");
            resources.Remove("ThemeButtonRadius");
        }
    }
}
