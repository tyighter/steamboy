using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace FakeSteam.Presentation;

// Real, lit meshes underneath the existing placement/selection animation system.
internal sealed class PhysicalArtwork
{
    private readonly double width,height;
    private readonly bool disc;
    private readonly Point center;
    private readonly Model3DGroup mesh;
    private readonly BitmapSource texture;
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BitmapSource, BitmapSource> GreenMasks = new();
    public BitmapSource Mask { get; }

    public PhysicalArtwork(BitmapSource shell,BitmapSource? label,double width,double height,Rect labelBounds,Geometry? labelClip,
        bool disc,Point center,double radius,bool greenLabel,bool measuredDisc,double cartridgeDepth)
    {
        this.width=width;this.height=height;this.disc=disc;this.center=center;
        texture=Composite(shell,label,width,height,labelBounds,labelClip,greenLabel);
        if(disc)mesh=DiscMesh(texture,shell,radius,measuredDisc);
        else {
            var body=new Model3DGroup{Children={GameCase.PhysicalCartridgeMesh(texture,width,height,cartridgeDepth)}};
            if(label is not null&&labelClip is not null)body.Children.Add(LabelLip(labelBounds,labelClip));
            body.Transform = new Transform3DGroup { Children =
            {
                new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 1, 0), -7), width / 2, height / 2, 0),
                new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(1, 0, 0), -3), width / 2, height / 2, 0)
            }};
            body.Freeze();mesh=body;
        }
        Mask=disc?texture:Snapshot(CreateView(new RotateTransform(),out _),width,height);
    }

    private Model3D LabelLip(Rect bounds,Geometry clip)
    {
        var mesh=new MeshGeometry3D();
        foreach(var figure in clip.GetFlattenedPathGeometry(.12,ToleranceType.Absolute).Figures){
            var points=new[]{figure.StartPoint}.Concat(figure.Segments.SelectMany(segment=>segment is PolyLineSegment poly?poly.Points.AsEnumerable():segment is LineSegment line?new[]{line.Point}:[]))
                .Select(p=>new Point(bounds.X+p.X,height-bounds.Y-p.Y)).ToArray();
            if(points.Length<3)continue;
            var area=Enumerable.Range(0,points.Length).Sum(i=>Vector.CrossProduct((Vector)points[i],(Vector)points[(i+1)%points.Length]));
            if(area<0)Array.Reverse(points);
            var inset=ObjectLighting.Inset(points,.45);
            for(var i=0;i<points.Length;i++){
                var j=(i+1)%points.Length;var a=points[i];var b=points[j];var ia=inset[i];var ib=inset[j];
                ObjectLighting.Quad(mesh,new(a.X,a.Y,.04),new(b.X,b.Y,.04),new(ib.X,ib.Y,.26),new(ia.X,ia.Y,.26),new(),new(),new(),new());
            }
        }
        return ObjectLighting.Surface(mesh,new SolidColorBrush(Color.FromArgb(85,28,29,33)),ObjectFinish.Cartridge,false);
    }

    public Canvas CreateView(RotateTransform spin, out Action<double?, bool> setYaw, List<ImageBrush>? animatedTextures = null)
    {
        // Preserve the straight-on size while giving the printed face and shell the same perspective at an angle.
        var distance = width * 3;
        var fieldOfView = 2 * Math.Atan(width / (2 * distance)) * 180 / Math.PI;
        var view=new Viewport3D{Width=width,Height=height,ClipToBounds=false,IsHitTestVisible=false,
            Camera=new PerspectiveCamera(new Point3D(width/2,height/2,distance),new Vector3D(0,0,-1),new Vector3D(0,1,0),fieldOfView)};
        ObjectLighting.AddLights(view);
        Model3D content = animatedTextures is null ? mesh : AnimatedArtwork.AnimateTexture(mesh, texture, animatedTextures);
        if(disc){
            var rotation=new AxisAngleRotation3D(new Vector3D(0,0,-1),0);
            BindingOperations.SetBinding(rotation,AxisAngleRotation3D.AngleProperty,new Binding("Angle"){Source=spin});
            content=new Model3DGroup{Children={content},Transform=new RotateTransform3D(rotation,center.X,height-center.Y,0)};
        }
        var model = new ModelVisual3D { Content = content };
        view.Children.Add(model);
        var yaw = new AxisAngleRotation3D(new Vector3D(0, 1, 0), 0);
        var x = disc ? center.X : width / 2;
        var y = disc ? height - center.Y : height / 2;
        var homePose = new Transform3DGroup();
        if (!disc)
        {
            // Undo the cartridge's launch pose before applying idle yaw.
            homePose.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(1, 0, 0), 3), x, y, 0));
            homePose.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 1, 0), 7), x, y, 0));
        }
        homePose.Children.Add(new RotateTransform3D(yaw, x, y, 0));
        setYaw = (angle, animate) =>
        {
            model.Transform = angle.HasValue ? homePose : Transform3D.Identity;
            CarouselMotion.To(yaw, AxisAngleRotation3D.AngleProperty, angle ?? 0, animate && angle.HasValue);
        };
        return new Canvas{Width=width,Height=height,Children={view}};
    }

    private Model3DGroup DiscMesh(BitmapSource texture,BitmapSource shell,double radius,bool measuredDisc)
    {
        var model=new Model3DGroup();var hole=HoleRadius(shell,radius,measuredDisc);var hub=Math.Min(radius*.40,hole*1.65);
        const double thickness=1.05,bevel=.38;
        ImageBrush Print()=>new(texture){Stretch=Stretch.Fill,ViewportUnits=BrushMappingMode.Absolute,Viewport=new Rect(0,0,1,1)};
        Ring(hub,radius-bevel,0,0,Print(),ObjectFinish.Disc,true);
        Ring(hole+bevel,hub,0,0,Print(),ObjectFinish.Metal,true);
        Ring(radius-bevel,radius,0,-bevel,new SolidColorBrush(Color.FromRgb(169,180,194)),ObjectFinish.Metal);
        Ring(hole,hole+bevel,-bevel,0,new SolidColorBrush(Color.FromRgb(151,162,179)),ObjectFinish.Metal);
        Wall(radius,-bevel,-thickness,false);Wall(hole,-bevel,-thickness,true);
        Ring(hole,radius,-thickness,-thickness,new SolidColorBrush(Color.FromRgb(148,156,173)),ObjectFinish.Metal,false,true);
        model.Freeze();return model;
        void Ring(double inner,double outer,double innerZ,double outerZ,Brush brush,ObjectFinish finish,bool print=false,bool back=false){
            var surface=new MeshGeometry3D();const int segments=192;
            for(var i=0;i<segments;i++){
                var a=i*Math.PI*2/segments;var b=(i+1)*Math.PI*2/segments;
                Point3D At(double angle,double r,double z)=>new(center.X+Math.Cos(angle)*r,height-center.Y+Math.Sin(angle)*r,z);
                var p=At(a,inner,innerZ);var q=At(a,outer,outerZ);var r=At(b,outer,outerZ);var s=At(b,inner,innerZ);
                Point Uv(Point3D v)=>print?new Point(v.X/width,1-v.Y/height):new Point((v.X-center.X)/(radius*2)+.5,.5-(v.Y-(height-center.Y))/(radius*2));
                if(back)ObjectLighting.Quad(surface,s,r,q,p,Uv(s),Uv(r),Uv(q),Uv(p));
                else ObjectLighting.Quad(surface,p,q,r,s,Uv(p),Uv(q),Uv(r),Uv(s));
            }
            model.Children.Add(ObjectLighting.Surface(surface,brush,finish,print,false,print?1:0));
        }
        void Wall(double r,double top,double bottom,bool inward){
            var surface=new MeshGeometry3D();const int segments=192;
            for(var i=0;i<segments;i++){
                var a=i*Math.PI*2/segments;var b=(i+1)*Math.PI*2/segments;
                Point3D At(double angle,double z)=>new(center.X+Math.Cos(angle)*r,height-center.Y+Math.Sin(angle)*r,z);
                var na=new Vector3D(Math.Cos(a),Math.Sin(a),0)*(inward?-1:1);var nb=new Vector3D(Math.Cos(b),Math.Sin(b),0)*(inward?-1:1);
                if(inward)ObjectLighting.Quad(surface,At(b,top),At(b,bottom),At(a,bottom),At(a,top),new(),new(),new(),new(),nb,na);
                else ObjectLighting.Quad(surface,At(a,top),At(a,bottom),At(b,bottom),At(b,top),new(),new(),new(),new(),na,nb);
            }
            model.Children.Add(ObjectLighting.Surface(surface,new SolidColorBrush(Color.FromRgb(128,141,158)),ObjectFinish.Metal,false));
        }
    }

    private double HoleRadius(BitmapSource shell,double outer,bool precise)
    {
        var source=new FormatConvertedBitmap(shell,PixelFormats.Bgra32,null,0);var pixels=new byte[source.PixelWidth*source.PixelHeight*4];source.CopyPixels(pixels,source.PixelWidth*4,0);
        var x=(int)(center.X/width*source.PixelWidth);var y=(int)(center.Y/height*source.PixelHeight);var found=new List<double>();
        foreach(var direction in new (int X,int Y)[]{(1,0),(-1,0),(0,1),(0,-1)})for(var i=0;i<source.PixelWidth/3;i++){
            var px=x+direction.X*i;var py=y+direction.Y*i;if(px<0||py<0||px>=source.PixelWidth||py>=source.PixelHeight)break;
            if(pixels[(py*source.PixelWidth+px)*4+3]>128){found.Add(i*width/source.PixelWidth);break;}
        }
        if(!precise)return Math.Clamp((found.Count>0?found.Max():outer*.15)+.4,outer*.08,outer*.28);
        var radii=found.Order().ToArray();var hole=radii.Length==0?outer*.15:(radii[(radii.Length-1)/2]+radii[radii.Length/2])/2;
        return Math.Clamp(hole+.4,outer*.08,outer*.28);
    }

    internal static BitmapSource Composite(BitmapSource shell,BitmapSource? label,double width,double height,Rect bounds,Geometry? clip,bool greenLabel,double scale=3)
    {
        var drawing=new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(drawing, BitmapScalingMode.HighQuality);
        using(var dc=drawing.RenderOpen()){
            dc.PushTransform(new ScaleTransform(scale,scale));dc.DrawImage(shell,new Rect(0,0,width,height));
            if(label is not null&&clip is not null){var translated=clip.Clone();translated.Transform=new TranslateTransform(bounds.X,bounds.Y);dc.PushClip(translated);
                if(greenLabel)dc.PushOpacityMask(new ImageBrush(GreenMasks.GetValue(shell, GreenMask)){ViewportUnits=BrushMappingMode.Absolute,Viewport=new Rect(0,0,width,height),Stretch=Stretch.Fill});
                dc.DrawRectangle(new ImageBrush(label){Stretch=Stretch.UniformToFill},null,bounds);if(greenLabel)dc.Pop();dc.Pop();}
            dc.Pop();
        }
        var bitmap=new RenderTargetBitmap((int)Math.Ceiling(width*scale),(int)Math.Ceiling(height*scale),96,96,PixelFormats.Pbgra32);bitmap.Render(drawing);bitmap.Freeze();return bitmap;
    }

    private static BitmapSource GreenMask(BitmapSource shell){
        var source=new FormatConvertedBitmap(shell,PixelFormats.Bgra32,null,0);var stride=source.PixelWidth*4;var pixels=new byte[stride*source.PixelHeight];source.CopyPixels(pixels,stride,0);
        for(var i=0;i<pixels.Length;i+=4){var green=pixels[i+1];var confidence=green is >110 and <245?Math.Clamp((green-Math.Max(pixels[i],pixels[i+2])-8)/20d,0,1):0;pixels[i+3]=(byte)(pixels[i+3]*confidence);pixels[i]=pixels[i+1]=pixels[i+2]=255;}
        var mask=BitmapSource.Create(source.PixelWidth,source.PixelHeight,96,96,PixelFormats.Bgra32,null,pixels,stride);mask.Freeze();return mask;
    }
    private static BitmapSource Snapshot(FrameworkElement element,double width,double height)
    {
        element.Measure(new Size(width,height));element.Arrange(new Rect(0,0,width,height));element.UpdateLayout();
        var brush=new VisualBrush(element){ViewboxUnits=BrushMappingMode.Absolute,Viewbox=new Rect(0,0,width,height),Stretch=Stretch.Fill};
        var visual=new DrawingVisual();using(var dc=visual.RenderOpen())dc.DrawRectangle(brush,null,new Rect(0,0,width*3,height*3));
        var bitmap=new RenderTargetBitmap((int)Math.Ceiling(width*3),(int)Math.Ceiling(height*3),96,96,PixelFormats.Pbgra32);bitmap.Render(visual);bitmap.Freeze();return bitmap;
    }
}
