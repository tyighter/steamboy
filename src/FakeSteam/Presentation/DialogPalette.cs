using System.Windows;
using System.Windows.Media;

namespace FakeSteam.Presentation;

internal sealed record DialogPalette(Brush Surface, Brush Inset, Brush Tile, Brush Selection, Brush Ink, Brush Muted, Brush Line)
{
    internal Brush Focus { get; init; } = Brushes.White;
    internal Brush Accent { get; init; } = Brushes.White;
    internal CornerRadius Radius { get; init; } = new(8);
    internal CornerRadius FrameRadius { get; init; } = new(12);

    internal static DialogPalette For(Window owner, int theme) => owner switch
    {
        ControllerSheet sheet when sheet.ThemeIndex == theme => sheet.Palette,
        LauncherWindow launcher when launcher.DialogThemeIndex == theme => launcher.MenuPalette,
        _ => For(theme)
    };

    internal static DialogPalette For(int theme, bool dark = false, bool gem = true) => theme switch
    {
        1 => Create("#101B63", "#080E38", "#182B50", "#30447A", "#FFFFFF", "#D7DDF0", "#8C96AE") with { Radius = new(2) },
        2 => Create("#0B203F", "#071A33", "#242E6D9D", "#614F93BF", "#FFFFFF", "#C0D9F2", "#6094CEFD") with
        {
            Radius = StandardControls.XmbRadius, Focus = ColorBrush("#7FC1E9FF"), Accent = ColorBrush("#C5EDFF"),
            Tile = StandardControls.XmbSecondary, Selection = StandardControls.XmbPrimary
        },
        3 => new DialogPalette(
            ColorBrush(dark ? "#233D55" : "#ACD2ED"), ColorBrush(dark ? "#162C42" : "#CDE6F9"),
            BladeAction(BladeSurface.Settings, false, dark, gem), BladeAction(BladeSurface.Settings, true, dark, gem),
            dark ? Brushes.White : ColorBrush("#101A22"), ColorBrush(dark ? "#E5F3FF" : "#1D3951"),
            ColorBrush(dark ? "#719FBF" : "#587F9E"))
        {
            Radius = new(13), FrameRadius = new(16),
            Focus = dark ? Brushes.White : ColorBrush("#123F65"), Accent = ColorBrush(dark ? "#BDE6FF" : "#103E61")
        },
        4 => Create("#142D1C", "#0A1E13", "#1C3F21", "#508019", "#F1F8E7", "#CDE3BB", "#688459") with
        {
            Radius = new(0), FrameRadius = new(0), Accent = ColorBrush("#D2F799"), Tile = HorizonMenu.PanelFill
        },
        5 => (dark ? Create("#252628", "#1B1D21", "#343A44", "#324852", "#F4F4F5", "#BFC0C3", "#5C5E61")
                   : Create("#EEEEEF", "#E1E3E6", "#FFFFFF", "#E0F6FC", "#232529", "#55585E", "#B9BABD")) with
        {
            Radius = new(28), Focus = ColorBrush(dark ? "#7DDCFF" : "#009CC4"), Accent = ColorBrush(dark ? "#8CDEFF" : "#0075A8")
        },
        _ => Create("#111B26", "#0C1621", "#263F55", "#249FE2", "#FFFFFF", "#B8CDD8", "#40566A") with
        {
            Tile = StandardControls.Secondary, Selection = StandardControls.Primary, Accent = ColorBrush("#89D6FF")
        }
    };

    internal enum BladeSurface { Settings, Home, Games }

    internal static Brush BladeAction(BladeSurface surface, bool selected, bool dark, bool gem)
    {
        var (top, bottom) = (surface, dark, selected) switch
        {
            (BladeSurface.Settings, false, false) => ("#DFEFFB", "#CDE6F6"),
            (BladeSurface.Settings, false, true)  => ("#BEE6FF", "#85BFE7"),
            (BladeSurface.Settings, true, false)  => ("#30516C", "#19344D"),
            (BladeSurface.Settings, true, true)   => ("#376C93", "#244E70"),
            (BladeSurface.Home, false, false) => ("#FFF1CD", "#F5DFAB"),
            (BladeSurface.Home, false, true)  => ("#FFE687", "#F2A12C"),
            (BladeSurface.Home, true, false)  => ("#6B4A25", "#482D14"),
            (BladeSurface.Home, true, true)   => ("#94570E", "#6C3909"),
            (BladeSurface.Games, false, false) => ("#F3F9DE", "#C6D9A0"),
            (BladeSurface.Games, false, true)  => ("#E4FF97", "#91BF30"),
            (BladeSurface.Games, true, false)  => ("#445D35", "#233A1C"),
            (BladeSurface.Games, true, true)   => ("#537526", "#305115"),
            _ => throw new ArgumentOutOfRangeException(nameof(surface))
        };
        var shade = ColorBrush(bottom);
        if (!gem) return shade;
        var light = ColorBrush(top);
        var face = new LinearGradientBrush(light.Color, shade.Color, 90);
        face.GradientStops.Add(new GradientStop(light.Color, .25));
        face.GradientStops.Add(new GradientStop(shade.Color, .78));
        face.Freeze();
        return face;
    }

    internal void Apply(ResourceDictionary resources)
    {
        resources["ScrollInk"] = Ink;
        resources["ManagementIconInk"] = Ink;
        resources["DialogSurface"] = Surface;
        resources["DialogInset"] = Inset;
        resources["DialogTile"] = Tile;
        resources["DialogSelection"] = Selection;
        resources["DialogInk"] = Ink;
        resources["DialogMuted"] = Muted;
        resources["DialogLine"] = Line;
        resources["DialogFocus"] = Focus;
        resources["DialogAccent"] = Accent;
        resources["DialogRadius"] = Radius;
        resources["DialogFrameRadius"] = FrameRadius;
    }

    private static DialogPalette Create(string surface, string inset, string tile, string selection, string ink, string muted, string line) =>
        new(ColorBrush(surface), ColorBrush(inset), ColorBrush(tile), ColorBrush(selection), ColorBrush(ink), ColorBrush(muted), ColorBrush(line));

    private static SolidColorBrush ColorBrush(string value)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
        brush.Freeze();
        return brush;
    }
}
