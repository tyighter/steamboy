using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace FakeSteam.Presentation;

internal enum ObjectFinish { Cardboard, Plastic, Cartridge, Badge, Disc, Metal }

internal static class ObjectLighting
{
    public static ObjectFinish Finish(string platform) => FakeSteam.Steam.ConsoleCollections.Key(platform) is
        "snes" or "n64" or "gba" or "gbc" or "nes" ? ObjectFinish.Cardboard : ObjectFinish.Plastic;

    private static readonly Lazy<Model3DGroup> Rig=new(()=>{
        var rig=new Model3DGroup{Children={new AmbientLight(Color.FromRgb(96,96,100)),new DirectionalLight(Color.FromRgb(148,145,140),new Vector3D(.65,-.9,-1.7)),new DirectionalLight(Color.FromRgb(32,37,46),new Vector3D(-.8,-.2,-1.4)),new DirectionalLight(Color.FromRgb(18,23,31),new Vector3D(.5,-.3,1))}};rig.Freeze();return rig;
    });
    public static void AddLights(Viewport3D view)=>view.Children.Add(new ModelVisual3D{Content=Rig.Value});

    public static Material Material(Brush artwork,ObjectFinish finish,bool front=true,bool reflection=false)
    {
        var diffuse=new DiffuseMaterial(artwork);
        if(reflection)return diffuse;
        var (level,power)=finish switch {
            ObjectFinish.Cardboard => (front?5:4,12d),
            ObjectFinish.Badge => (front?30:42,34d),
            ObjectFinish.Cartridge => (front?32:48,32d),
            ObjectFinish.Disc => (front?46:65,75d),
            ObjectFinish.Metal => (front?85:105,90d),
            _ => (front?38:60,42d)
        };
        // The gloss inherits artwork transparency, including holes and split logos.
        var mask=artwork.Clone();
        var drawing=new DrawingGroup{OpacityMask=mask,Children={new GeometryDrawing(
            new SolidColorBrush(Color.FromRgb((byte)level,(byte)level,(byte)level)),null,new RectangleGeometry(new Rect(0,0,1,1)))}};
        var sheen=new DrawingBrush(drawing){Stretch=Stretch.Fill};
        if(artwork is TileBrush tile){sheen.ViewportUnits=tile.ViewportUnits;sheen.Viewport=tile.Viewport;}
        RenderOptions.SetCachingHint(sheen,CachingHint.Cache);
        var material=new MaterialGroup{Children={diffuse,new SpecularMaterial(sheen,power)}};
        if(material.CanFreeze)material.Freeze();return material;
    }

    public static GeometryModel3D Surface(MeshGeometry3D mesh,Brush brush,ObjectFinish finish,bool front=true,bool reflection=false,int subdivisions=0)
    {
        if(subdivisions>0)mesh=Subdivide(mesh,subdivisions);
        var material=Material(brush,finish,front,reflection);
        var result=new GeometryModel3D(mesh,material){BackMaterial=reflection?material:null};if(result.CanFreeze)result.Freeze();return result;
    }

    public static Model3D ContactShadow(double halfWidth,double floor,double centerZ,double depth,double opacity=.32)
    {
        var brush=new RadialGradientBrush{GradientStops={new GradientStop(Color.FromArgb((byte)(opacity*255),0,0,0),0),
            new GradientStop(Color.FromArgb((byte)(opacity*90),0,0,0),.45),new GradientStop(Colors.Transparent,1)}};
        var mesh=new MeshGeometry3D{Positions=new Point3DCollection{
            new(-halfWidth+.06,floor,centerZ+depth),new(halfWidth+.06,floor,centerZ+depth),
            new(halfWidth+.06,floor,centerZ-depth),new(-halfWidth+.06,floor,centerZ-depth)},
            TextureCoordinates=new PointCollection{new(0,1),new(1,1),new(1,0),new(0,0)},TriangleIndices=new Int32Collection{0,1,2,0,2,3}};
        var material=new EmissiveMaterial(brush);var model=new GeometryModel3D(mesh,material){BackMaterial=material};model.Freeze();return model;
    }

    public static Point[] Inset(Point[] loop,double amount)
    {
        var minX=loop.Min(p=>p.X);var maxX=loop.Max(p=>p.X);var minY=loop.Min(p=>p.Y);var maxY=loop.Max(p=>p.Y);
        var cx=(minX+maxX)/2;var cy=(minY+maxY)/2;
        var sx=Math.Max(.8,1-2*amount/Math.Max(amount*2,maxX-minX));var sy=Math.Max(.8,1-2*amount/Math.Max(amount*2,maxY-minY));
        return loop.Select(p=>new Point(cx+(p.X-cx)*sx,cy+(p.Y-cy)*sy)).ToArray();
    }

    public static Vector Normal(Point[] loop,int index)
    {
        var a=loop[index]-loop[(index+loop.Length-1)%loop.Length];var b=loop[(index+1)%loop.Length]-loop[index];
        a.Normalize();b.Normalize();var n=new Vector(a.Y+b.Y,-a.X-b.X);if(n.LengthSquared<1e-10)n=new(b.Y,-b.X);n.Normalize();return n;
    }

    public static void Quad(MeshGeometry3D mesh,Point3D a,Point3D b,Point3D c,Point3D d,Point ua,Point ub,Point uc,Point ud,Vector3D? na=null,Vector3D? nb=null)
    {
        var normal=Vector3D.CrossProduct(b-a,c-a);if(normal.LengthSquared<1e-20)return;normal.Normalize();
        var index=mesh.Positions.Count;foreach(var p in new[]{a,b,c,d})mesh.Positions.Add(p);
        foreach(var uv in new[]{ua,ub,uc,ud})mesh.TextureCoordinates.Add(uv);
        foreach(var n in new[]{na??normal,na??normal,nb??normal,nb??normal})mesh.Normals.Add(n);
        foreach(var i in new[]{0,1,2,0,2,3})mesh.TriangleIndices.Add(index+i);
    }

    public static MeshGeometry3D Subdivide(MeshGeometry3D source,int levels)
    {
        var mesh=source.Clone();
        if(mesh.Normals.Count==0)for(var i=0;i<mesh.Positions.Count;i++)mesh.Normals.Add(new(0,0,1));
        for(var level=0;level<levels;level++){
            var edges=new Dictionary<(int,int),int>();var triangles=new Int32Collection();
            int Mid(int a,int b){var key=a<b?(a,b):(b,a);if(edges.TryGetValue(key,out var found))return found;
                var index=mesh.Positions.Count;mesh.Positions.Add(mesh.Positions[a]+(mesh.Positions[b]-mesh.Positions[a])*.5);
                mesh.TextureCoordinates.Add(mesh.TextureCoordinates[a]+(mesh.TextureCoordinates[b]-mesh.TextureCoordinates[a])*.5);
                var n=mesh.Normals[a]+mesh.Normals[b];n.Normalize();mesh.Normals.Add(n);edges[key]=index;return index;}
            for(var i=0;i<mesh.TriangleIndices.Count;i+=3){var a=mesh.TriangleIndices[i];var b=mesh.TriangleIndices[i+1];var c=mesh.TriangleIndices[i+2];
                var ab=Mid(a,b);var bc=Mid(b,c);var ca=Mid(c,a);foreach(var v in new[]{a,ab,ca,ab,b,bc,ca,bc,c,ab,bc,ca})triangles.Add(v);}
            mesh.TriangleIndices=triangles;
        }
        return mesh;
    }
}
