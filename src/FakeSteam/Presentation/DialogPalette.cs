using System.Windows;
using System.Windows.Media;

namespace FakeSteam.Presentation;

internal sealed record DialogPalette(Brush Surface, Brush Inset, Brush Tile, Brush Selection, Brush Ink, Brush Muted, Brush Line)
{
    internal static DialogPalette For(int theme) => theme switch
    {
        1 => Create("#101B63", "#080E38", "#182B50", "#30447A", "#FFFFFF", "#D7DDF0", "#8C96AE"),
        2 => Create("#253448", "#172332", "#34465D", "#506D88", "#FFFFFF", "#D5E1EB", "#8FA9C1"),
        3 => Create("#25381E", "#192615", "#354A25", "#4F6838", "#FFFFFF", "#DDE8D0", "#94A985"),
        4 => Create("#213B21", "#132513", "#324F2E", "#496940", "#FFFFFF", "#DAE8D2", "#8DA484"),
        _ => Create("#191919", "#101010", "#252525", "#3A3A3A", "#FFFFFF", "#CCCCCC", "#777777")
    };

    internal void Apply(ResourceDictionary resources)
    {
        resources["DialogSurface"] = Surface;
        resources["DialogInset"] = Inset;
        resources["DialogTile"] = Tile;
        resources["DialogSelection"] = Selection;
        resources["DialogInk"] = Ink;
        resources["DialogMuted"] = Muted;
        resources["DialogLine"] = Line;
    }

    private static DialogPalette Create(string surface, string inset, string tile, string selection, string ink, string muted, string line) =>
        new(ColorBrush(surface), ColorBrush(inset), ColorBrush(tile), ColorBrush(selection), ColorBrush(ink), ColorBrush(muted), ColorBrush(line));

    private static Brush ColorBrush(string value)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
        brush.Freeze();
        return brush;
    }
}
