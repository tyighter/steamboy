using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;

namespace FakeSteam.Presentation;

internal static class SelectionStroke
{
    public static void MatchGba(Shape outline)
    {
        if (Window.GetWindow(outline) is not Window window) return;
        var row = window.FindName("Cases") as FrameworkElement;
        var height = row?.ActualHeight ?? 345;
        var baseline = 3 * Math.Min(height * .71 / 270, height / 302) * 1.28 * 1.035;
        var transform = outline.TransformToVisual(window);
        var origin = transform.Transform(new Point());
        var scale = (transform.Transform(new Point(1,0)) - origin).Length;
        if (scale > 0) outline.StrokeThickness = baseline / scale;
    }
}
