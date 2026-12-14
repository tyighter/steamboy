using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace FakeSteam.Presentation;

public sealed class SolidPromptGlyph : IValueConverter
{
    private readonly Dictionary<string, Geometry> shapes = new(StringComparer.Ordinal);

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not string label || label is not ("A" or "B" or "X" or "Y" or "LB" or "RB" or "Menu" or "View"))
            return Geometry.Empty;
        if (!shapes.TryGetValue(label, out var shape))
        {
            shape = Create(label);
            shapes.Add(label, shape);
        }
        return shape;
    }

    private static Geometry Create(string label)
    {
        var shoulder = label is "LB" or "RB";
        var width = shoulder ? 28 : 22;
        var height = shoulder ? 18 : 22;
        Geometry face = shoulder ? new RectangleGeometry(new Rect(0, 0, width, height), 4, 4)
            : new EllipseGeometry(new Rect(0, 0, width, height));
        var center = new Point(width / 2d, height / 2d);
        Geometry cutout;
        if (label is "Menu" or "View")
        {
            var lines = Geometry.Parse(label == "Menu" ? "M 0,0 H 10 M 0,4 H 10 M 0,8 H 10"
                : "M 7,3 V 0 H 0 V 6 H 3 M 3,3 H 10 V 9 H 3 Z");
            var pen = new Pen(Brushes.Black, 1.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            cutout = lines.GetWidenedPathGeometry(pen);
        }
        else
        {
            var typeface = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
            var text = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface,
                shoulder ? 11 : 13, Brushes.Black, 1);
            cutout = text.BuildGeometry(new Point());
        }

        var bounds = cutout.Bounds;
        var centered = new GeometryGroup
        {
            Children = { cutout },
            Transform = new TranslateTransform(center.X - bounds.Left - bounds.Width / 2, center.Y - bounds.Top - bounds.Height / 2)
        };
        var glyph = new CombinedGeometry(GeometryCombineMode.Exclude, face, centered);
        glyph.Freeze();
        return glyph;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
