using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Media.Imaging;

namespace FakeSteam.Presentation;

internal static partial class GameCase
{
    private static Model3DGroup Reflection(Model3DGroup original,double alpha)
    {
        var result=new Model3DGroup();
        foreach(var surface in original.Children.OfType<GeometryModel3D>()){
            var diffuse=surface.Material is DiffuseMaterial simple?simple:
                (surface.Material as MaterialGroup)?.Children.OfType<DiffuseMaterial>().FirstOrDefault();
            if(diffuse is null)continue;
            var brush=Reflect(diffuse.Brush,alpha);
            if(diffuse.Brush is TileBrush {ViewportUnits:BrushMappingMode.Absolute} && brush is TileBrush tile){tile.ViewportUnits=BrushMappingMode.Absolute;tile.Viewport=new Rect(0,0,1,1);}
            var material=new DiffuseMaterial(brush);var reflected=new GeometryModel3D(surface.Geometry,material){BackMaterial=material};
            if(reflected.CanFreeze)reflected.Freeze();result.Children.Add(reflected);
        }
        return result;
    }
    internal static Model3DGroup PhysicalCartridgeMesh(BitmapSource texture,double width,double height,double depth)
    {
        var scale=Math.Max(width,height)/2.4;
        var result=CollectionMesh(CollectionShape.From(texture,""),depth/scale,1,false,ObjectFinish.Cartridge);
        result.Transform=new Transform3DGroup{Children={
            new ScaleTransform3D(scale,scale,scale),new TranslateTransform3D(width/2,height/2,0)}};
        result.Freeze();return result;
    }
    private static Model3DGroup LitCaseMesh(Brush front,Brush spine,double depth,double halfWidth,double radius,double alpha,
        Brush rightSide,Brush topSide,bool fades,ObjectFinish finish,Brush? bevelShell,int rightRotation,Brush? bottomSide)
    {
        var profile=radius>0?RoundedProfile(halfWidth,HalfHeight,radius):new Point[]{new(-halfWidth,-HalfHeight),new(halfWidth,-HalfHeight),new(halfWidth,HalfHeight),new(-halfWidth,HalfHeight)};
        var edgeRadius = finish == ObjectFinish.Cardboard ? 0 : Math.Min(.018, depth * .12) * .22;
        var inner = edgeRadius > 0 ? ObjectLighting.Inset(profile, edgeRadius) : profile;
        var innerRight = inner.Max(point => point.X);
        var innerTop = inner.Max(point => point.Y);
        var innerLeft = inner.Min(point => point.X);
        var bendWidth = Math.PI * edgeRadius / 2;
        var unfoldedWidth = innerRight - innerLeft + 2 * bendWidth;
        var model=new Model3DGroup();var cover=new MeshGeometry3D();
        var shell = bevelShell ?? new SolidColorBrush(Color.FromRgb(47,47,50));
        var gradientShell = shell is LinearGradientBrush;
        for(var i=0;i<profile.Length;i++){
            cover.Positions.Add(new(inner[i].X,inner[i].Y,0));cover.Normals.Add(new(0,0,1));
            cover.TextureCoordinates.Add(Uv(inner[i]));
        }
        for(var i=1;i<profile.Length-1;i++)foreach(var v in new[]{0,i,i+1})cover.TriangleIndices.Add(v);
        if (depth <= 0)
        {
            Add(cover, front, true, 3);
            return model;
        }
        cover = ObjectLighting.Subdivide(cover, finish == ObjectFinish.Cardboard ? 2 : 3);
        var leftMesh=new MeshGeometry3D();var rightMesh=new MeshGeometry3D();var topMesh=new MeshGeometry3D();var bottomMesh=new MeshGeometry3D();var roundingMesh=new MeshGeometry3D();var seam=new MeshGeometry3D();
        for(var i=0;i<profile.Length;i++){
            var j=(i+1)%profile.Length;var a=profile[i];var b=profile[j];var ia=inner[i];var ib=inner[j];
            var face=Math.Abs(a.X+halfWidth)<1e-8&&Math.Abs(b.X+halfWidth)<1e-8?leftMesh:
                Math.Abs(a.X-halfWidth)<1e-8&&Math.Abs(b.X-halfWidth)<1e-8?rightMesh:
                Math.Abs(a.Y-HalfHeight)<1e-8&&Math.Abs(b.Y-HalfHeight)<1e-8?topMesh:bottomMesh;
            // The left print reads from its back edge towards the cover, matching the legacy UVs.
            if(ReferenceEquals(face,leftMesh))ObjectLighting.Quad(face,new(b.X,b.Y,-depth),new(b.X,b.Y,-edgeRadius),new(a.X,a.Y,-edgeRadius),new(a.X,a.Y,-depth),new(0,1),new(1,1),new(1,0),new(0,0),SideNormal(j,i),SideNormal(i,i));
            else if(ReferenceEquals(face,topMesh)&&(radius==0||finish==ObjectFinish.Cardboard))ObjectLighting.Quad(face,new(b.X,b.Y,-edgeRadius),new(a.X,a.Y,-edgeRadius),new(a.X,a.Y,-depth),new(b.X,b.Y,-depth),new(0,1),new(1,1),new(1,0),new(0,0));
            else ObjectLighting.Quad(face,new(a.X,a.Y,-edgeRadius),new(a.X,a.Y,-depth),new(b.X,b.Y,-depth),new(b.X,b.Y,-edgeRadius),new(0,1),new(1,1),new(1,0),new(0,0),SideNormal(i,i),SideNormal(j,i));
            var na=ObjectLighting.Normal(profile,i);var nb=ObjectLighting.Normal(profile,j);
            if (edgeRadius > 0)
            {
                var left = ReferenceEquals(face, leftMesh);
                var printed = left || ReferenceEquals(face, rightMesh);
                var mesh = printed ? cover : roundingMesh;
                var edgeU = left ? 0d : 1d;
                const int segments = 6;
                for (var segment = 0; segment < segments; segment++)
                {
                    var t0 = (double)segment / segments;
                    var t1 = (double)(segment + 1) / segments;
                    var offset = mesh.Positions.Count;
                    var a0 = Bend(ia, a, t0);
                    var a1 = Bend(ia, a, t1);
                    var b0 = Bend(ib, b, t0);
                    var b1 = Bend(ib, b, t1);
                    ObjectLighting.Quad(mesh, a0, a1, b1, b0,
                        Print(ia, a0, t0), Print(ia, a1, t1), Print(ib, b1, t1), Print(ib, b0, t0));
                    mesh.Normals[offset] = BendNormal(na, t0);
                    mesh.Normals[offset + 1] = BendNormal(na, t1);
                    mesh.Normals[offset + 2] = BendNormal(nb, t1);
                    mesh.Normals[offset + 3] = BendNormal(nb, t0);
                }

                // Unroll across the bend while keeping each artwork row at a fixed height.
                Point Print(Point inside, Point3D vertex, double t)
                {
                    if (!printed && gradientShell) return Uv(new Point(vertex.X, vertex.Y));
                    var u = Uv(inside).X;
                    return new(u + (edgeU - u) * t, ArtworkV(vertex.Y));
                }
            }
            if(finish==ObjectFinish.Plastic)ObjectLighting.Quad(seam,new(a.X,a.Y,-depth*.76),new(a.X,a.Y,-depth*.80),new(b.X,b.Y,-depth*.80),new(b.X,b.Y,-depth*.76),new(),new(),new(),new());
        }
        if (rightRotation != 0)
        {
            // Texture coordinates sample the inverse of the requested image rotation.
            var rotation = Matrix.Identity;
            rotation.RotateAt(-rightRotation, .5, .5);
            for (var i = 0; i < rightMesh.TextureCoordinates.Count; i++)
                rightMesh.TextureCoordinates[i] = rotation.Transform(rightMesh.TextureCoordinates[i]);
        }
        if (gradientShell)
            for (var i = 0; i < bottomMesh.TextureCoordinates.Count; i++)
                bottomMesh.TextureCoordinates[i] = new Point(bottomMesh.TextureCoordinates[i].X, ArtworkV(bottomMesh.Positions[i].Y));
        Add(leftMesh,spine);Add(rightMesh,rightSide);Add(topMesh,topSide);Add(bottomMesh,gradientShell ? shell : bottomSide ?? topSide);
        var back=new MeshGeometry3D();ObjectLighting.Quad(back,new(halfWidth,-HalfHeight,-depth),new(-halfWidth,-HalfHeight,-depth),new(-halfWidth,HalfHeight,-depth),new(halfWidth,HalfHeight,-depth),new(0,1),new(1,1),new(1,0),new(0,0));Add(back,new SolidColorBrush(Color.FromRgb(32,32,35)));
        if (roundingMesh.Positions.Count > 0) Add(roundingMesh, shell);
        Brush printBrush = front;
        if (edgeRadius > 0)
        {
            var artwork = new DrawingGroup();
            using (var drawing = artwork.Open())
            {
                var area = new Rect(0, 0, 1, 1);
                drawing.DrawRectangle(shell, null, area);
                drawing.DrawRectangle(front, null, area);
            }
            artwork.Freeze();
            printBrush = new DrawingBrush(artwork)
            {
                Stretch = Stretch.Fill,
                ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = new Rect(0, 0, 1, 1),
                ViewportUnits = BrushMappingMode.Absolute,
                Viewport = new Rect(0, 0, 1, 1)
            };
        }
        Add(cover, printBrush, true);
        if(seam.Positions.Count>0)Add(seam,new SolidColorBrush(Color.FromArgb(35,0,0,0)));
        return model;
        Point3D Bend(Point inside, Point outside, double t)
        {
            var angle = t * Math.PI / 2;
            var point = inside + (outside - inside) * Math.Sin(angle);
            return new(point.X, point.Y, -edgeRadius * (1 - Math.Cos(angle)));
        }
        static Vector3D BendNormal(Vector outward, double t)
        {
            var angle = t * Math.PI / 2;
            return new(outward.X * Math.Sin(angle), outward.Y * Math.Sin(angle), Math.Cos(angle));
        }
        Vector3D SideNormal(int vertex,int edge){var d=profile[(edge+1)%profile.Length]-profile[edge];var flat=new Vector(d.Y,-d.X);flat.Normalize();
            var normal=ObjectLighting.Normal(profile,vertex);if(Vector.Multiply(normal,flat)<.94)normal=flat;return new(normal.X,normal.Y,0);}
        Point Uv(Point p) => new((p.X - innerLeft + bendWidth) / unfoldedWidth, ArtworkV(p.Y));
        double ArtworkV(double y) => (innerTop - y) / (2 * innerTop);
        void Add(MeshGeometry3D mesh,Brush brush,bool frontFace=false,int tessellation=0){
            if(fades)brush=Reflect(brush,alpha);model.Children.Add(ObjectLighting.Surface(mesh,brush,finish,frontFace,fades,tessellation));
        }
    }
}
