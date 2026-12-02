using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Path=System.Windows.Shapes.Path;
namespace FakeSteam.Presentation;
public partial class BladesMenu
{
    private Path EdgePanel(bool bottom, Color color, double depth = 114){
        var rightEdge = BodyWidth + 24;
        const double overhang = 20;
        const double shoulder = 104;
        var shoulderStart = depth * (48d / 114);
        const double shoulderControl = 24;
        var lip = depth;
        var geometry=new StreamGeometry();
        Point P(double x,double y)=>new(x,bottom?stage.Height-y:y);
        using(var g=geometry.Open()){
            // Let the same animated clips that shape the blade cut both ends of the cap.
            g.BeginFigure(P(-overhang,-12),true,true);
            g.LineTo(P(rightEdge+overhang,-12),true,false);
            g.LineTo(P(rightEdge+overhang,shoulderStart),true,false);
            g.BezierTo(P(rightEdge-shoulderControl,shoulderStart),P(rightEdge-shoulderControl,lip),P(rightEdge-shoulder,lip),true,true);
            g.LineTo(P(shoulder,lip),true,false);
            g.BezierTo(P(shoulderControl,lip),P(shoulderControl,shoulderStart),P(-overhang,shoulderStart),true,true);
        }
        geometry.Freeze();
        return new Path{Tag=bottom?"BladeFooterGlass":"BladeHeaderGlass",Data=geometry,Fill=EdgeGlassBrush(color,bottom,GemShading),
            Stroke=new SolidColorBrush(Color.FromArgb(50,255,248,222)),StrokeThickness=1,IsHitTestVisible=false,
            Effect=new DropShadowEffect{Color=Colors.Black,Opacity=.16,BlurRadius=7,ShadowDepth=2,Direction=bottom?90:270}};
    }

    internal static Brush EdgeGlassBrush(Color color, bool bottom, bool shaded)
    {
        if (!shaded) return new SolidColorBrush(GlassTone(color, .90, 156));
        var finish = new LinearGradientBrush
        {
            StartPoint = new Point(0, bottom ? 1 : 0),
            EndPoint = new Point(0, bottom ? 0 : 1)
        };
        var tones = bottom
            ? new (double Offset, double Brightness, byte Alpha)[]
            {
                (0, .97, 182), (.28, 1.12, 176), (.58, 1.30, 178),
                (.83, 1.50, 194), (.92, 1.44, 191), (.985, .83, 181), (1, 1.29, 158)
            }
            : new (double Offset, double Brightness, byte Alpha)[]
            {
                (0, 1.05, 196), (.24, 1.16, 173), (.51, 1.32, 185),
                (.73, 1.45, 201), (.87, 1.43, 194), (.97, 1.21, 171),
                (.992, .84, 185), (1, 1.22, 157)
            };
        foreach (var (offset, brightness, alpha) in tones)
            finish.GradientStops.Add(new GradientStop(GlassTone(color, brightness, alpha), offset));
        return finish;
    }

    internal static Color GlassTone(Color color, double brightness, byte opacity = 255)
    {
        var highlight = color == HomeGlassColor
            ? Color.FromRgb(255, 218, 133)
            : color == GamesGlassColor
                ? Color.FromRgb(209, 234, 126)
                : Color.FromRgb(147, 203, 245);
        byte Channel(byte value, byte ceiling) => (byte)(brightness <= 1
            ? value * brightness
            : value + (ceiling - value) * Math.Min(1, brightness - 1));
        return Color.FromArgb(opacity, Channel(color.R, highlight.R), Channel(color.G, highlight.G), Channel(color.B, highlight.B));
    }
}
