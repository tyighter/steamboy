using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
namespace FakeSteam.Presentation;

internal sealed class BladeChrome : FrameworkElement
{
    private static readonly DependencyProperty BowProperty=DependencyProperty.Register(nameof(Bow),typeof(double),typeof(BladeChrome),new PropertyMetadata(1d,(d,_)=>((BladeChrome)d).Rebuild()));
    private static readonly Color[] Metal=[Color.FromRgb(69,74,73),Color.FromRgb(148,159,153),Color.FromRgb(215,223,215),Color.FromRgb(233,237,234),Color.FromRgb(196,204,199),Color.FromRgb(216,224,218),Color.FromRgb(160,171,162),Color.FromRgb(89,101,94)];
    private static readonly double[] MetalStops=[0,.055,.20,.38,.60,.78,.93,1];
    private static readonly BitmapSource MetalRow=MakeMetal();
    private const double EdgeShadowWidth = 34;
    private static readonly Brush EdgeShadow = MakeEdgeShadow();
    private double currentWidth=84,currentHeight=1080,targetBow=1;
    private bool active;
    private Color pageColor;
    private Geometry silhouette=Geometry.Empty;
    private Geometry? paneOpening;
    internal void SetPaneOpening(Geometry? shape){paneOpening=shape;InvalidateVisual();}
    private double Bow=>(double)GetValue(BowProperty);
    internal Geometry Silhouette=>silhouette;
    internal string Label {get;set;}="";
    internal bool PageFace {get;set;}
    internal Geometry? GlassOpening {
        get {
            if(!PageFace||currentWidth<=85)return paneOpening;
            var open=Math.Clamp((currentWidth-84)/160,0,1);var rightBow=Bow*(1-open)-open;
            var pane=new StreamGeometry();using(var g=pane.Open()){
                g.BeginFigure(new Point(82,0),true,true);
                g.BezierTo(new Point(82+72*Bow,currentHeight/3),new Point(82+72*Bow,currentHeight*2/3),new Point(82,currentHeight),true,true);
                g.LineTo(new Point(currentWidth,currentHeight),true,false);
                g.BezierTo(new Point(currentWidth+72*rightBow,currentHeight*2/3),new Point(currentWidth+72*rightBow,currentHeight/3),new Point(currentWidth,0),true,true);
            }pane.Freeze();return pane;
        }
    }
    internal double LabelLeft=>TabLeft(Bow)+20+Profile(300,Bow,currentHeight);
    private static double TabLeft(double bow)=>14*(bow+1)/2;
    internal bool GemShading {get;set;}=true;
    internal event Action? ProfileChanged;
    internal BladeChrome(){RenderOptions.SetBitmapScalingMode(this,BitmapScalingMode.HighQuality);Rebuild();}
    internal void Update(double width,double height=1080){if(Math.Abs(currentWidth-width)<.05&&Math.Abs(currentHeight-height)<.05)return;currentWidth=width;currentHeight=height;Rebuild();}
    internal void Aim(double direction,bool animate){
        if(Math.Abs(targetBow-direction)<.01)return;targetBow=direction;
        var from=Bow;BeginAnimation(BowProperty,null);SetValue(BowProperty,direction);
        if(animate)BeginAnimation(BowProperty,new DoubleAnimation(from,direction,TimeSpan.FromMilliseconds(480)){EasingFunction=new SineEase{EasingMode=EasingMode.EaseInOut}});
    }
    internal void SetTab(Color color,bool selected){if(color==pageColor&&selected==active)return;pageColor=color;active=selected;InvalidateVisual();ProfileChanged?.Invoke();}
    private void Rebuild(){silhouette=Sheet(currentWidth,Bow,currentHeight);InvalidateVisual();ProfileChanged?.Invoke();}
    private static double Profile(double y,double direction,double height){var t=y/height;return direction*54*4*t*(1-t);}
    private static double Slope(double y,double direction,double height)=>direction*216/height*(1-2*y/height);
    private static Brush MakeEdgeShadow()
    {
        var brush = new LinearGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute,
            StartPoint = new Point(0, 0),
            EndPoint = new Point(EdgeShadowWidth, 0)
        };
        foreach (var (position, opacity) in new[] { (0d, 101), (.14, 78), (.32, 50), (.55, 23), (.77, 8), (1d, 0) })
            brush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)opacity, 0, 0, 0), position));
        brush.Freeze();
        return brush;
    }

    private void DrawEdgeShadow(DrawingContext context, double edge, double curve, double inward)
    {
        const double stripHeight = 12;
        for (var top = 0d; top < currentHeight; top += stripHeight)
        {
            var height = Math.Min(stripHeight, currentHeight - top);
            var middle = top + height / 2;
            var slope = Slope(middle, curve, currentHeight);
            var offset = edge + Profile(middle, curve, currentHeight) - slope * middle;
            context.PushTransform(new MatrixTransform(inward, 0, slope, 1, offset, 0));
            context.DrawRectangle(EdgeShadow, null, new Rect(-1, top, EdgeShadowWidth + 1, height));
            context.Pop();
        }
    }
    private static Geometry Sheet(double width,double bow,double height){
        var open=Math.Clamp((width-84)/160,0,1);var rightBow=bow*(1-open)-open;
        var path=new StreamGeometry();using(var g=path.Open()){
            g.BeginFigure(new Point(0,0),true,true);g.BezierTo(new Point(72*bow,height/3),new Point(72*bow,height*2/3),new Point(0,height),true,true);
            g.LineTo(new Point(width,height),true,false);g.BezierTo(new Point(width+72*rightBow,height*2/3),new Point(width+72*rightBow,height/3),new Point(width,0),true,true);
        }path.Freeze();return path;
    }
    protected override HitTestResult? HitTestCore(PointHitTestParameters hitTestParameters)
    {
        var point = hitTestParameters.HitPoint;
        if (!silhouette.FillContains(point)) return null;
        var hasOpening = currentWidth > 84 && GlassOpening is { } opening && opening.FillContains(point);
        return hasOpening ? null : new PointHitTestResult(this, point);
    }
    protected override void OnRender(DrawingContext dc){
        var open=Math.Clamp((currentWidth-84)/160,0,1);var rightBow=Bow*(1-open)-open;
        var opening=GlassOpening;
        var metalShape=open>0&&opening is not null?new CombinedGeometry(GeometryCombineMode.Exclude,silhouette,opening):silhouette;
        if(PageFace&&open>0){
            dc.PushClip(opening!);
            dc.PushOpacity(GemShading ? 1 : .77);
            DrawEdgeShadow(dc,82,Bow,1);
            DrawEdgeShadow(dc,currentWidth,rightBow,-1);
            dc.Pop();
            dc.Pop();
        }
        dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(183,191,187)),null,metalShape);dc.PushClip(metalShape);
        for(var y=0d;y<currentHeight;y+=12){
            var mid=y+6;var slope=Slope(mid,Bow,currentHeight);var offset=Profile(mid,Bow,currentHeight)-slope*mid;
            dc.PushTransform(new MatrixTransform(1,0,slope,1,offset,0));dc.DrawImage(MetalRow,new Rect(0,y,84,12.15));dc.Pop();
            if(open>0){var rs=Slope(mid,rightBow,currentHeight);var ro=currentWidth+Profile(mid,rightBow,currentHeight)-rs*mid;
                dc.PushOpacity(open);dc.PushTransform(new MatrixTransform(-1,0,rs,1,ro,0));dc.DrawImage(MetalRow,new Rect(0,y,24,12.15));dc.Pop();dc.Pop();}
        }
        var reflection=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(0,1)};
        reflection.GradientStops.Add(new GradientStop(Color.FromArgb(22,255,255,235),0));reflection.GradientStops.Add(new GradientStop(Colors.Transparent,.37));reflection.GradientStops.Add(new GradientStop(Color.FromArgb(22,16,31,19),.78));reflection.GradientStops.Add(new GradientStop(Color.FromArgb(12,255,255,230),1));dc.DrawGeometry(reflection,null,metalShape);
        // Tight contact, rounded lip and broad soft reflection use the same curved edge.
        dc.DrawGeometry(null,new Pen(new SolidColorBrush(Color.FromArgb(45,13,28,17)),7),silhouette);
        // A narrow rolled lip and inner seam give the curved sheet thickness.
        dc.PushTransform(new TranslateTransform(1.5,0));dc.DrawGeometry(null,new Pen(new SolidColorBrush(Color.FromArgb(135,255,255,245)),1.4),silhouette);dc.Pop();
        dc.PushTransform(new TranslateTransform(-1,0));dc.DrawGeometry(null,new Pen(new SolidColorBrush(Color.FromArgb(125,42,51,49)),1.2),silhouette);dc.Pop();
        dc.Pop();dc.PushClip(silhouette);
        var tab=Tab(Bow,active,currentHeight);
        var baseColor=active?pageColor:Color.FromRgb(176,184,174);
        Color Tone(double factor,int lift=0)=>Color.FromRgb((byte)Math.Clamp(baseColor.R*factor+lift,0,255),(byte)Math.Clamp(baseColor.G*factor+lift,0,255),(byte)Math.Clamp(baseColor.B*factor+lift,0,255));
        Brush fill=new SolidColorBrush(baseColor);
        if(GemShading){
            var plastic=new RadialGradientBrush{Center=new Point(.25,.22),GradientOrigin=new Point(.20,.18),RadiusX=.95,RadiusY=.88};
            plastic.GradientStops.Add(new GradientStop(Tone(1.13,22),0));plastic.GradientStops.Add(new GradientStop(Tone(1.02,6),.38));plastic.GradientStops.Add(new GradientStop(Tone(.79),1));fill=plastic;
        }
        dc.PushTransform(new TranslateTransform(1.6,1));dc.DrawGeometry(null,new Pen(new SolidColorBrush(Color.FromArgb(125,18,27,21)),3),tab);dc.Pop();
        dc.DrawGeometry(fill,null,tab);
        dc.PushClip(tab);
        if(GemShading){
            var left=TabLeft(Bow);
            void Glow(double y,double inset,double rx,double ry,Color color){
                var light=new RadialGradientBrush(color,Color.FromArgb(0,color.R,color.G,color.B)){Center=new Point(.5,.5),GradientOrigin=new Point(.5,.5),RadiusX=.5,RadiusY=.5};
                dc.DrawEllipse(light,null,new Point(Profile(y,Bow,currentHeight)+left+inset,y),rx,ry);
            }
            Glow(245,15,72,165,Color.FromArgb(88,255,255,238));
            Glow(440,77,78,200,Color.FromArgb(54,21,30,24));
            Glow(548,4,72,94,Color.FromArgb(52,245,255,235));
            // An elongated soft reflection avoids a flat triangular facet boundary.
            var glintPoint=new Point(Profile(430,Bow,currentHeight)+left+28,430);
            dc.PushTransform(new RotateTransform(-26,glintPoint.X,glintPoint.Y));
            Glow(430,28,24,176,Color.FromArgb(42,248,255,240));dc.Pop();

        }
        var rimLight=active?Color.FromArgb(115,(byte)(pageColor.R+(255-pageColor.R)*.48),(byte)(pageColor.G+(255-pageColor.G)*.48),(byte)(pageColor.B+(255-pageColor.B)*.48)):Color.FromArgb(115,255,255,240);
        dc.DrawGeometry(null,new Pen(new SolidColorBrush(Color.FromArgb(24,22,33,24)),8),tab);
        dc.PushTransform(new TranslateTransform(-1.6,-.8));dc.DrawGeometry(null,new Pen(new SolidColorBrush(rimLight),2.6),tab);dc.Pop();
        dc.PushTransform(new TranslateTransform(1.1,.7));dc.DrawGeometry(null,new Pen(new SolidColorBrush(Color.FromArgb(70,29,43,32)),1.2),tab);dc.Pop();
        dc.Pop();dc.DrawGeometry(null,new Pen(new SolidColorBrush(active?Color.FromArgb(65,rimLight.R,rimLight.G,rimLight.B):Color.FromArgb(55,218,232,215)),.7),tab);
        dc.Pop();
        if(!PageFace||open<.01)dc.DrawGeometry(null,new Pen(new SolidColorBrush(Color.FromRgb(90,107,119)),1.2),silhouette);
        DrawLabel(dc);
    }
    private static Geometry Tab(double bow,bool selected,double height){
        const double top=176,bottom=548,leading=10;
        var left=TabLeft(bow);var right=left+70;var curve=bow;
        Point P(double inset,double y)=>new(Profile(y,curve,height)+inset,y);
        var anchor=84*(bow+1)/2;var outerLeft=Math.Min(left,anchor);var outerRight=Math.Max(right,anchor+leading);
        var shape=new StreamGeometry();using(var g=shape.Open()){
            void Curve(double inset,double a,double b){var d=(b-a)/3;var pa=P(inset,a);var pb=P(inset,b);g.BezierTo(new Point(pa.X+Slope(a,curve,height)*d,a+d),new Point(pb.X-Slope(b,curve,height)*d,b-d),pb,true,true);}
            g.BeginFigure(P(anchor+leading,0),true,true);Curve(anchor+leading,0,top-18);
            g.BezierTo(P(anchor+leading,top),P(outerRight,top-18),P(outerRight,top+12),true,true);
            Curve(outerRight,top+12,bottom-45);
            g.BezierTo(P(outerRight,bottom+10),P(anchor+leading,bottom+65),P(anchor+leading,bottom+140),true,true);
            Curve(anchor+leading,bottom+140,height);g.LineTo(P(anchor,height),true,false);Curve(anchor,height,bottom+140);
            g.BezierTo(P(anchor,bottom+65),P(outerLeft,bottom+10),P(outerLeft,bottom-45),true,true);
            Curve(outerLeft,bottom-45,top+12);
            g.BezierTo(P(outerLeft,top-18),P(anchor,top),P(anchor,top-18),true,true);Curve(anchor,top-18,0);
        }shape.Freeze();return shape;
    }

    private void DrawLabel(DrawingContext dc){
        var y=216d;var dpi=VisualTreeHelper.GetDpi(this).PixelsPerDip;
        foreach(var character in Label){
            var text=new FormattedText(character.ToString(),System.Globalization.CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,new Typeface("Segoe UI"),30,Brushes.Black,dpi);
            var x=Profile(y,Bow,currentHeight)+TabLeft(Bow)+35;
            dc.PushTransform(new RotateTransform(90-Math.Atan(Slope(y,Bow,currentHeight))*180/Math.PI,x,y));
            var point=new Point(x,y-text.Height/2);
            text.SetForegroundBrush(new SolidColorBrush(Color.FromArgb(85,250,255,240)));dc.DrawText(text,new Point(point.X-.45,point.Y-.45));
            text.SetForegroundBrush(new SolidColorBrush(Color.FromRgb(43,49,44)));dc.DrawText(text,point);dc.Pop();y+=text.WidthIncludingTrailingWhitespace;
        }
    }
    private static BitmapSource MakeMetal(){
        const int width=336,height=12;var data=new byte[width*height*4];
        for(var y=0;y<height;y++)for(var x=0;x<width;x++){
            var value=x/(double)(width-1);var i=0;while(i<Metal.Length-2&&value>MetalStops[i+1])i++;
            var f=(value-MetalStops[i])/(MetalStops[i+1]-MetalStops[i]);var a=Metal[i];var b=Metal[i+1];
            var grain=((x*37+y*17)%7-3)*.32+(y%4==0?-.6:0);var offset=(y*width+x)*4;
            data[offset]=(byte)Math.Clamp(a.B+(b.B-a.B)*f+grain,0,255);data[offset+1]=(byte)Math.Clamp(a.G+(b.G-a.G)*f+grain,0,255);data[offset+2]=(byte)Math.Clamp(a.R+(b.R-a.R)*f+grain,0,255);data[offset+3]=255;
        }var bitmap=BitmapSource.Create(width,height,96,96,PixelFormats.Bgra32,null,data,width*4);bitmap.Freeze();return bitmap;
    }
}
