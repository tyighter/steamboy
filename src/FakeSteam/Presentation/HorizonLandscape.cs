using System.Windows;
using System.Windows.Media;

namespace FakeSteam.Presentation;

public sealed class HorizonLandscape : FrameworkElement
{
    internal const double SkyFraction = .50;
    internal static readonly Brush Ink = Brush("#F1F8E7");
    private static readonly Brush Sky = Gradient("#15291E", "#365E2D", "#92B453");
    private static readonly Brush Ground = Gradient("#626F66", "#46534D", "#192724");
    private static readonly Brush SkyLight = Radial("#859EB954", "#009EB954", new Point(.79, .94), .66, .94);
    private static readonly Brush GroundLight = Radial("#5CB0BF80", "#00B0BF80", new Point(.72, .08), .74, .94);
    private static readonly Brush EdgeFade = PanelFade();
    private static readonly Pen Bands = new(Brush("#0CDAE4B9"), 1);

    public HorizonLandscape() => IsHitTestVisible = false;

    protected override void OnRender(DrawingContext dc)
    {
        var width = RenderSize.Width;
        var height = RenderSize.Height;
        if (width <= 0 || height <= 0) return;
        var horizon = height * SkyFraction;
        var sky = new Rect(0, 0, width, horizon);
        var ground = new Rect(0, horizon, width, height - horizon);
        dc.DrawRectangle(Sky, null, sky);
        dc.DrawRectangle(SkyLight, null, sky);
        dc.DrawRectangle(Ground, null, ground);
        dc.DrawRectangle(GroundLight, null, ground);
        dc.DrawRectangle(EdgeFade, null, new Rect(0, horizon, width, height * .065));
        foreach (var position in new[] { .034, .09, .17, .29, .47, .72 })
        {
            var y = horizon + ground.Height * position;
            dc.DrawLine(Bands, new Point(0, y), new Point(width, y));
        }
    }

    private static Brush PanelFade()
    {
        var brush = new LinearGradientBrush(Brush("#33141D19").Color, Colors.Transparent, 90);
        brush.Freeze();
        return brush;
    }

    internal static SolidColorBrush Brush(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    internal static LinearGradientBrush Gradient(string top, string middle, string bottom)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0), EndPoint = new Point(0, 1),
            GradientStops = [new(Brush(top).Color, 0), new(Brush(middle).Color, .56), new(Brush(bottom).Color, 1)]
        };
        brush.Freeze();
        return brush;
    }

    private static RadialGradientBrush Radial(string center, string edge, Point point, double x, double y)
    {
        var brush = new RadialGradientBrush(Brush(center).Color, Brush(edge).Color)
        {
            Center = point, GradientOrigin = point, RadiusX = x, RadiusY = y
        };
        brush.Freeze();
        return brush;
    }
}
