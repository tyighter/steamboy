using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Media3D;
using System.Windows.Media.Imaging;

namespace FakeSteam.Presentation;

internal sealed record PreparedCover(GameCase.CaseKey Key, Func<CarouselVisual> Create);

internal sealed record CarouselVisual(FrameworkElement Element, Action<double, bool, bool> Pose,
    Func<Visual, bool, Rect>? CoverBounds = null, Action<bool>? SetOutline = null,
    double FeaturedCenter = .5, double FeaturedRadius = 0, double FeaturedTop = 0, int RestMilliseconds=650, Func<Task>? MotionReady=null,Func<Task>? StopMotion=null, Action? HideFloor=null)
{
    internal Action<double>? SetPitch { get; init; }
    internal Action<double?, bool>? SetMediaYaw { get; init; }
    internal Func<Visual, Rect>? VisibleMediaBounds { get; init; }
    internal bool IsDisc { get; init; }
}

internal static partial class GameCase
{
    internal const double SelectedArtworkYaw = 20;
    internal const double DefaultCartridgeTilt = 30;
    private const double FieldOfView = 25, Tilt = -8, HalfWidth = .8, HalfHeight = 1.2;
    // All covers share a poster height. Use one scale for thickness so a 10 mm
    // case stays 10/14 as deep as a DVD, even with different artwork crops.
    internal const double UnitsPerMillimetre = 2 * HalfHeight / 190;

    internal static double PlatformDepth(string platformKey) => UnitsPerMillimetre * (platformKey switch
    {
        "switch" or "switch2" or "psvita" or "ps1" or "dreamcast" => 10,
        "3ds" or "xboxone" or "xboxseries" => 12,
        "ps3" or "ps4" or "ps5" => 15,
        "saturn" => 24,
        "gb" or "gbc" or "gba" or "nes" or "genesis" or "mastersystem" or "gamegear" => 25,
        "snes" or "n64" => 32,
        // Standard DVD cases, including PS2, GameCube, Wii, Xbox, and all PC stores.
        _ => 14
    });

    private const double OutlineX = .113, OutlineY = 1.313, OutlineZ = .008;
    private const double CornerRadius = .028;
    private static readonly Point3D CameraPosition = new(0, -.16, 7);
    private static readonly Vector3D CameraDirection = new(0, -.01, -1);
    private static readonly Vector3D YawAxis = new(0, 1, 0), PitchAxis = new(1, 0, 0);

    public static double HighestOutlineTop(double width, double height, double focusScale, double scaleOrigin)
    {
        var forward = CameraDirection;
        forward.Normalize();
        var up = Vector3D.CrossProduct(new Vector3D(1, 0, 0), forward);
        var focal = width / (2 * Math.Tan(FieldOfView * Math.PI / 360));
        var top = double.PositiveInfinity;
        var origin = height * scaleOrigin;
        // The case straightens and grows together along the same easing curve.
        for (var step = 0; step <= 16; step++)
        {
            var progress = step / 16d;
            var rotation = Matrix3D.Identity;
            rotation.Rotate(new Quaternion(YawAxis, 28 * progress));
            rotation.Rotate(new Quaternion(PitchAxis, Tilt * progress));
            var x = HalfWidth + OutlineX;
            var scaled = 1 + (focusScale - 1) * (1 - progress);
            var projected = Math.Min(Project(-x), Project(x));
            top = Math.Min(top, origin + (projected - origin) * scaled);

            double Project(double side)
            {
                var relative = rotation.Transform(new Point3D(side, OutlineY, OutlineZ)) - CameraPosition;
                return height / 2 - focal * Vector3D.DotProduct(relative, up) / Vector3D.DotProduct(relative, forward);
            }
        }
        return top;
    }

    public static double LowestOutlineBottom(double width, double height, double focusScale, double scaleOrigin)
    {
        var forward = CameraDirection;
        forward.Normalize();
        var up = Vector3D.CrossProduct(new Vector3D(1, 0, 0), forward);
        var focal = width / (2 * Math.Tan(FieldOfView * Math.PI / 360));
        var top = double.NegativeInfinity;
        var origin = height * scaleOrigin;
        // The case straightens and grows together along the same easing curve.
        for (var step = 0; step <= 16; step++)
        {
            var progress = step / 16d;
            var rotation = Matrix3D.Identity;
            rotation.Rotate(new Quaternion(YawAxis, 28 * progress));
            rotation.Rotate(new Quaternion(PitchAxis, Tilt * progress));
            var x = HalfWidth + OutlineX;
            var scaled = 1 + (focusScale - 1) * (1 - progress);
            var projected = Math.Max(Project(-x), Project(x));
            top = Math.Max(top, origin + (projected - origin) * scaled);

            double Project(double side)
            {
                var relative = rotation.Transform(new Point3D(side, -OutlineY, OutlineZ)) - CameraPosition;
                return height / 2 - focal * Vector3D.DotProduct(relative, up) / Vector3D.DotProduct(relative, forward);
            }
        }
        return top;
    }

    public static double LeftExtent(double depth, double angle, bool outlined, bool square = false)
    {
        var rotation = Matrix3D.Identity;
        rotation.Rotate(new Quaternion(YawAxis, angle));
        if (angle != 0) rotation.Rotate(new Quaternion(PitchAxis, Tilt));
        var forward = CameraDirection;
        forward.Normalize();
        var focal = .5 / Math.Tan(FieldOfView * Math.PI / 360);
        var halfWidth = square ? HalfHeight : HalfWidth;
        var extent = Math.Max(LeftFace(halfWidth, HalfHeight, 0), LeftFace(halfWidth, HalfHeight, -depth));
        return outlined ? Math.Max(extent, LeftFace(halfWidth + OutlineX, OutlineY, OutlineZ)) : extent;

        double LeftFace(double x, double y, double z) =>
            Math.Max(Project(new Point3D(-x, -y, z)), Project(new Point3D(-x, y, z)));

        double Project(Point3D point)
        {
            var relative = rotation.Transform(point) - CameraPosition;
            return -relative.X * focal / Vector3D.DotProduct(relative, forward);
        }
    }

    public static double SelectedPosterHeight(double width, double scale)
    {
        var forward = CameraDirection;
        forward.Normalize();
        var up = Vector3D.CrossProduct(new Vector3D(1, 0, 0), forward);
        var focal = width / (2 * Math.Tan(FieldOfView * Math.PI / 360));
        return scale * (Project(HalfHeight) - Project(-HalfHeight));

        double Project(double y)
        {
            var relative = new Point3D(0, y, 0) - CameraPosition;
            return focal * Vector3D.DotProduct(relative, up) / Vector3D.DotProduct(relative, forward);
        }
    }

    public static CarouselVisual Create(string title, BitmapSource? cover, BitmapSource? spine, double depth,
        bool square = false, int spineRotation = 0, bool spineLogo = false, bool sharpCorners = false, string platform = "",
        BitmapSource? steamLogo = null, bool pokemon = false, BitmapSource? rightArt = null,
        BitmapSource? topArt = null, bool customSpine = false, SpineAlignment alignment = default, bool flatPreview = false,
        int rightRotation = 0, bool defaultCoverFrame = false)
    {
        var key = new CaseKey(title, cover, spine, depth, square, spineRotation, spineLogo, sharpCorners,
            platform, steamLogo, pokemon, rightArt, topArt, customSpine, alignment, rightRotation, defaultCoverFrame);
        return CreateVisual(Prepared(key), depth, flatPreview ? Face.Left : null);
    }

    internal enum Face { Left, Right, Top }

    internal static async Task<CarouselVisual> CreateAsync(Func<CaseKey> getKey, Face? flatFace, CancellationToken token)
    {
        var (model, depth) = await Task.Run(() =>
        {
            var key = getKey();
            token.ThrowIfCancellationRequested();
            return (Prepared(key), key.Depth);
        }, token);
        token.ThrowIfCancellationRequested();
        return CreateVisual(model, depth, flatFace);
    }

    internal static CarouselVisual CreateFromKey(CaseKey key) => CreateVisual(Prepared(key), key.Depth, null);
    internal static void PrepareKey(CaseKey key) => _ = Prepared(key);

    internal static PreparedCover PrepareVisual(CaseKey key)
    {
        // Keep the frozen model alive until the dispatcher creates its viewport.
        // Looking up the key again can decode images or rebuild an evicted model.
        var model = Prepared(key);
        var depth = key.Depth;
        return new(key, () => CreateVisual(model, depth, null));
    }

    private static CarouselVisual CreateVisual(PreparedCase prepared, double depth, Face? flatFace)
    {
        if (flatFace is { } face)
        {
            var strip = new StackPanel { Orientation = face == Face.Top ? Orientation.Vertical : Orientation.Horizontal };
            var front = new Border { Width = prepared.HalfWidth * 200, Height = HalfHeight * 200, Background = prepared.Front };
            var edge = new Border
            {
                Width = face == Face.Top ? (prepared.HalfWidth - prepared.Radius) * 200 : depth * 100,
                Height = face == Face.Top ? depth * 100 : (HalfHeight - prepared.Radius) * 200,
                Background = face switch { Face.Left => prepared.Spine, Face.Right => prepared.Right, _ => prepared.Top },
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            if (face == Face.Right) strip.Children.Add(front);
            strip.Children.Add(edge);
            if (face != Face.Right) strip.Children.Add(front);
            return new CarouselVisual(new Viewbox { Child = strip, Margin = new Thickness(12) }, (_, _, _) => { });
        }

        var camera = new PerspectiveCamera(CameraPosition, CameraDirection, YawAxis, FieldOfView);
        var viewport = new Viewport3D {
            ClipToBounds = false,
            IsHitTestVisible = false,
            Camera = camera
        };
        ObjectLighting.AddLights(viewport);

        var halfWidth=prepared.HalfWidth;var radius=prepared.Radius;var collectionShape=prepared.Shape;
        var yaw = new AxisAngleRotation3D(YawAxis, -28);
        var pitch = new AxisAngleRotation3D(PitchAxis, Tilt);
        var transform = new Transform3DGroup();
        transform.Children.Add(new RotateTransform3D(yaw));
        transform.Children.Add(new RotateTransform3D(pitch));

        var source = (prepared.Front as ImageBrush)?.ImageSource as BitmapSource;
        var textures = AnimatedArtwork.HasAnimation(source) ? new List<ImageBrush>() : null;
        var mainMesh = textures is null ? prepared.Main : AnimatedArtwork.AnimateTexture(prepared.Main, source!, textures);
        var main=new Model3DGroup{Children={mainMesh}};
        var stroke = new SolidColorBrush(Colors.White) { Opacity = 0 };
        main.Transform = transform;
        viewport.Children.Add(new ModelVisual3D { Content = main });

        var reflectionMesh = textures is null ? prepared.Reflection : AnimatedArtwork.AnimateTexture(prepared.Reflection, source!, textures);
        var reflected = new Model3DGroup{Children={reflectionMesh}};
        var reflection = new Transform3DGroup();
        reflection.Children.Add(transform);
        reflection.Children.Add(new ScaleTransform3D(1, -1, 1, 0, -1.32, 0));
        reflected.Transform = reflection;
        var reflectionVisual = new ModelVisual3D { Content = reflected };
        var shadowVisual = new ModelVisual3D { Content = ObjectLighting.ContactShadow(halfWidth*1.13,-1.225,-depth*.6,.8) };
        viewport.Children.Add(reflectionVisual);
        viewport.Children.Add(shadowVisual);
        var frame = new Grid { ClipToBounds = false, Children = { viewport } };
        if (textures is { Count: > 0 }) AnimatedArtwork.Bind(frame, source!, bitmap =>
        {
            foreach (var texture in textures) texture.ImageSource = bitmap;
        });
        var selector = new System.Windows.Shapes.Path {
            Stroke = stroke, StrokeThickness = 3, StrokeLineJoin = PenLineJoin.Round,
            IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top
        };
        frame.Children.Add(selector);
        (double Width, double Height, double Yaw, double Pitch) outlinePose = default;
        var outlineProfile = radius > 0 ? RoundedProfile(halfWidth + .09, 1.29, radius + .09) :
            [new(-halfWidth-.09,-1.29), new(halfWidth+.09,-1.29),
                new(halfWidth+.09,1.29), new(-halfWidth-.09,1.29)];
        var outlines = collectionShape is null ? new[]{outlineProfile} : collectionShape.SelectorLoops;
        EventHandler updateSelector = (_, _) =>
        {
            if ((!viewport.IsVisible&&PresentationSource.FromVisual(viewport) is not null) || stroke.Opacity <= 0 || viewport.ActualWidth <= 0 || viewport.ActualHeight <= 0) return;
            SelectionStroke.MatchGba(selector);
            var pose = (viewport.ActualWidth, viewport.ActualHeight, yaw.Angle, pitch.Angle);
            if (outlinePose == pose) return;
            outlinePose = pose;
            var forward = camera.LookDirection;
            forward.Normalize();
            var horizontal = Vector3D.CrossProduct(forward,camera.UpDirection);
            horizontal.Normalize();
            var vertical = Vector3D.CrossProduct(horizontal,forward);
            var focal = viewport.ActualWidth / (2 * Math.Tan(camera.FieldOfView * Math.PI / 360));
            var geometry = new StreamGeometry();
            using (var drawing = geometry.Open())
            {
              foreach(var outline in outlines) {
                var projected = outline.Select(point => {
                    var relative = transform.Transform(new Point3D(point.X,point.Y,OutlineZ)) - camera.Position;
                    var factor = focal / Vector3D.DotProduct(relative,forward);
                    return new Point(viewport.ActualWidth / 2 + Vector3D.DotProduct(relative,horizontal) * factor,
                        viewport.ActualHeight / 2 - Vector3D.DotProduct(relative,vertical) * factor);
                }).ToArray();
                drawing.BeginFigure(projected[0],false,true);
                drawing.PolyLineTo(projected.Skip(1).ToArray(),true,true);
              }
            }
            geometry.Freeze();
            selector.Data = geometry;
        };
        frame.Loaded += (_, _) => CompositionTarget.Rendering += updateSelector;
        frame.Unloaded += (_, _) => CompositionTarget.Rendering -= updateSelector;
        return new CarouselVisual(frame, (angle, selected, animate) =>
        {
            CarouselMotion.To(yaw, AxisAngleRotation3D.AngleProperty, angle, animate);
            CarouselMotion.To(pitch, AxisAngleRotation3D.AngleProperty, angle == 0 ? 0 : Tilt, animate);
            CarouselMotion.To(stroke, Brush.OpacityProperty, selected ? 1 : 0, animate);
        }, CoverBounds: (target, outline) =>
        {
            if (!viewport.IsVisible || viewport.ActualWidth <= 0 || viewport.ActualHeight <= 0)
                return Rect.Empty;
            var forward = camera.LookDirection;
            forward.Normalize();
            var right = Vector3D.CrossProduct(forward, camera.UpDirection);
            right.Normalize();
            var up = Vector3D.CrossProduct(right, forward);
            var focal = viewport.ActualWidth / (2 * Math.Tan(camera.FieldOfView * Math.PI / 360));
            var toTarget = viewport.TransformToVisual(target);
            var bounds = Rect.Empty;
            var x = halfWidth + (outline ? OutlineX : 0);
            var y = outline ? OutlineY : HalfHeight;
            var z = outline ? OutlineZ : 0;
            var corners = collectionShape is null ? new Point3D[]{new(-x, -y, z), new(x, -y, z), new(-x, y, z), new(x, y, z)} :
                (outline ? collectionShape.SelectorLoops.SelectMany(loop=>loop) : collectionShape.Loops.SelectMany(loop=>loop)).Select(point=>new Point3D(point.X,point.Y,z)).ToArray();
            foreach (var corner in corners)
            {
                var relative = transform.Transform(corner) - camera.Position;
                var scale = focal / Vector3D.DotProduct(relative, forward);
                bounds.Union(toTarget.Transform(new Point(
                    viewport.ActualWidth / 2 + Vector3D.DotProduct(relative, right) * scale,
                    viewport.ActualHeight / 2 - Vector3D.DotProduct(relative, up) * scale)));
            }
            return bounds;
        }, SetOutline: visible => CarouselMotion.To(stroke, Brush.OpacityProperty, visible ? 1 : 0, false),
            HideFloor: () =>
            {
                viewport.Children.Remove(reflectionVisual);
                viewport.Children.Remove(shadowVisual);
            }) { SetPitch = angle => CarouselMotion.To(pitch, AxisAngleRotation3D.AngleProperty, angle, false) };
    }

    private static Brush RotateFace(Brush source, int angle)
    {
        if (angle == 0) return source;
        var frame = new Rect(0, 0, 1, 1);
        var drawing = new DrawingGroup();
        using (var canvas = drawing.Open())
        {
            canvas.PushTransform(new RotateTransform(angle, .5, .5));
            canvas.DrawRectangle(source, null, frame);
            canvas.Pop();
        }
        drawing.Freeze();
        return new DrawingBrush(drawing) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = frame };
    }

    private static Brush AlignedFace(Brush source, Brush matte, SpineAlignment alignment)
    {
        var frame = new Rect(0, 0, 1, 1);
        var scaleX = 1 + alignment.ScaleXDelta;
        var scaleY = 1 + alignment.ScaleYDelta;
        var drawing = new DrawingGroup { ClipGeometry = new RectangleGeometry(frame) };
        using (var canvas = drawing.Open())
        {
            canvas.DrawRectangle(matte, null, frame);
            canvas.DrawRectangle(source, null, new Rect((1 - scaleX) / 2 + alignment.X, (1 - scaleY) / 2 + alignment.Y, scaleX, scaleY));
        }
        drawing.Freeze();
        return new DrawingBrush(drawing) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = frame };
    }

    private static Brush SpineTexture(string title, BitmapSource? image, double depth, int rotation, bool logo)
    {
        if (image is null) return TextTexture(title, rotate: true);
        BitmapSource oriented = rotation == 0 ? image : new TransformedBitmap(image, new RotateTransform(rotation));
        const double height = 1200;
        var width = height * Math.Max(.01, depth) / (2 * HalfHeight);
        var face = new Rect(0, 0, width, height);
        var print = face;
        if (logo)
        {
            var scale = Math.Min(width * .84 / oriented.PixelWidth, height * .68 / oriented.PixelHeight);
            var imageWidth = oriented.PixelWidth * scale;
            var imageHeight = oriented.PixelHeight * scale;
            print = new Rect((width - imageWidth) / 2, (height - imageHeight) / 2, imageWidth, imageHeight);
        }

        var drawings = new DrawingGroup();
        using (var canvas = drawings.Open())
        {
            var matte = logo ? Color.FromRgb(34, 34, 39) : PosterEdge(oriented, false);
            canvas.DrawRectangle(new SolidColorBrush(matte), null, face);
            // Full spine prints are registered to the case edges. A logo is a separate inset.
            canvas.DrawImage(oriented, print);
        }
        RenderOptions.SetBitmapScalingMode(drawings, BitmapScalingMode.HighQuality);
        drawings.Freeze();
        return new DrawingBrush(drawings) { Stretch = Stretch.Fill };
    }

    private static Color PosterEdge(BitmapSource poster, bool right)
    {
        var image = new FormatConvertedBitmap(poster, PixelFormats.Bgra32, null, 0);
        var width = image.PixelWidth;
        var height = image.PixelHeight;
        var pixels = new byte[width * height * 4];
        image.CopyPixels(pixels, width * 4, 0);
        var colors = new Dictionary<int, List<Color>>();
        for (var y = height / 5; y < height * 4 / 5; y++)
        for (var offset = 1; offset <= Math.Max(1, width / 100); offset++)
        {
            var x = right ? Math.Max(0, width - 1 - offset) : Math.Min(width - 1, offset);
            var i = (y * width + x) * 4;
            if (pixels[i + 3] < 128) continue;
            var color = Color.FromRgb(pixels[i + 2], pixels[i + 1], pixels[i]);
            var key = (color.R / 8 << 10) | (color.G / 8 << 5) | color.B / 8;
            if (!colors.TryGetValue(key, out var group)) colors[key] = group = [];
            group.Add(color);
        }
        var common = colors.Values.OrderByDescending(group => group.Count).FirstOrDefault();
        return common is null ? Color.FromRgb(204, 204, 204) : Color.FromRgb(
            (byte)common.Average(color => color.R), (byte)common.Average(color => color.G), (byte)common.Average(color => color.B));
    }

    private static Brush LogoSpine(Color background, BitmapSource? logo, double depth, int rotation) =>
        LogoSpine(new SolidColorBrush(background), logo, depth, rotation);

    private static Brush LogoSpine(Brush background, BitmapSource? logo, double depth, int rotation)
    {
        const double height = 720;
        var width = height * depth / 2.4;
        var drawing = new DrawingGroup();
        using (var canvas = drawing.Open())
        {
            canvas.DrawRectangle(background, null, new Rect(0, 0, width, height));
            if (logo is not null)
            {
                var oriented = new TransformedBitmap(logo, new RotateTransform(rotation));
                var scale = Math.Min(width * .82 / oriented.PixelWidth, height * .72 / oriented.PixelHeight);
                var w = oriented.PixelWidth * scale;
                var h = oriented.PixelHeight * scale;
                canvas.DrawImage(oriented, new Rect((width - w) / 2, (height - h) / 2, w, h));
            }
        }
        drawing.Freeze();
        return Cached(new DrawingBrush(drawing) { Stretch = Stretch.Fill });
    }

    private static Model3DGroup Mesh(Brush front,Brush spine,double depth,double halfWidth,double radius,double alpha,Brush rightSide,Brush topSide,bool fades=false,ObjectFinish finish=ObjectFinish.Plastic,Brush? bevelShell=null,int rightRotation=0,Brush? bottomSide=null)
        => LitCaseMesh(front,spine,depth,halfWidth,radius,alpha,rightSide,topSide,fades,finish,bevelShell,rightRotation,bottomSide);
    private static Point[] RoundedProfile(double halfWidth, double halfHeight, double radius)
    {
        Point[] centers = [new(halfWidth - radius, -halfHeight + radius), new(halfWidth - radius, halfHeight - radius),
            new(-halfWidth + radius, halfHeight - radius), new(-halfWidth + radius, -halfHeight + radius)];
        const int segments = 12;
        var points = new Point[centers.Length * (segments + 1)];
        for (var corner = 0; corner < centers.Length; corner++)
        for (var step = 0; step <= segments; step++)
        {
            var angle = (corner - 1 + (double)step / segments) * Math.PI / 2;
            points[corner * (segments + 1) + step] = centers[corner] +
                new Vector(radius * Math.Cos(angle), radius * Math.Sin(angle));
        }
        return points;
    }

    private static void AddQuad(MeshGeometry3D mesh, int start)
    {
        foreach (var offset in new[] { 0, 1, 2, 0, 2, 3 }) mesh.TriangleIndices.Add(start + offset);
    }

    private static Brush Reflect(Brush brush, double alpha)
    {
        if (brush is SolidColorBrush solid)
        {
            var color = solid.Color;
            color.A = (byte)Math.Round(color.A * alpha);
            return new LinearGradientBrush([new GradientStop(Colors.Transparent, .32), new GradientStop(color, 1)], 90);
        }

        var drawing = new DrawingGroup {
            Opacity = alpha,
            OpacityMask = new LinearGradientBrush(
                [new GradientStop(Colors.Transparent, .32), new GradientStop(Colors.Black, 1)], 90),
            Children = { new GeometryDrawing(brush, null, new RectangleGeometry(
                brush is TileBrush { ViewportUnits: BrushMappingMode.Absolute } ? new Rect(0,0,1,1) : new Rect(0,0,160,240))) }
        };
        return Cached(new DrawingBrush(drawing) { Stretch = Stretch.Fill });
    }

    private static T Cached<T>(T brush) where T : TileBrush
    {
        RenderOptions.SetCachingHint(brush, CachingHint.Cache);
        return brush;
    }

    private static Brush TextTexture(string title,bool rotate,Brush? background=null)
    {
        var width=rotate?70d:260d;const double height=390;
        var group=new DrawingGroup();using(var dc=group.Open()){
            dc.DrawRectangle(background ?? new LinearGradientBrush(Color.FromRgb(47,51,58),Color.FromRgb(16,18,22),120),null,new Rect(0,0,width,height));
            var text=new FormattedText(title,System.Globalization.CultureInfo.CurrentCulture,FlowDirection.LeftToRight,new Typeface(new FontFamily("Segoe UI"),FontStyles.Normal,FontWeights.SemiBold,FontStretches.Normal),rotate?25:29,Brushes.White,1){MaxTextWidth=rotate?340:236,MaxTextHeight=rotate?60:365,TextAlignment=TextAlignment.Center,Trimming=TextTrimming.CharacterEllipsis};
            if(rotate)dc.PushTransform(new RotateTransform(-90,width/2,height/2));
            dc.DrawText(text,new Point(width/2-text.MaxTextWidth/2,(height-text.Height)/2));if(rotate)dc.Pop();
        }group.Freeze();return Cached(new DrawingBrush(group){Stretch=Stretch.Fill});
    }
}
