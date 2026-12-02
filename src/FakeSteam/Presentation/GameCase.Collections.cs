using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace FakeSteam.Presentation;

internal static partial class GameCase
{
    private sealed record CollectionShape(BitmapSource Cover,BitmapSource Edge,Point[][] Loops,Point[][] OutlineLoops)
    {
        public Point[][] SelectorLoops { get; }=OutlineLoops.Select(loop=>ExpandCollectionLoop(loop,.09)).ToArray();
        public static CollectionShape From(BitmapSource source,string title)
        {
            // Preserve the artwork's aspect ratio inside the square collection slot.
            var size=Math.Max(source.PixelWidth,source.PixelHeight);
            BitmapSource normalized=source;
            if(source.PixelWidth!=source.PixelHeight){
                var drawing=new DrawingVisual();
                using(var dc=drawing.RenderOpen())dc.DrawImage(source,new Rect((size-source.PixelWidth)/2d,(size-source.PixelHeight)/2d,source.PixelWidth,source.PixelHeight));
                var padded=new RenderTargetBitmap(size,size,96,96,PixelFormats.Pbgra32);padded.Render(drawing);padded.Freeze();normalized=padded;
            }
            var sample=new FormatConvertedBitmap(normalized,PixelFormats.Bgra32,null,0);
            var pixels=new byte[size*size*4];sample.CopyPixels(pixels,size*4,0);
            var visible=new bool[size*size];var queue=new Queue<int>();var opaque=0;
            for(var i=0;i<visible.Length;i++)if(pixels[i*4+3]>=64){visible[i]=true;opaque++;}
            Point[][] loops;
            // Only an essentially solid square receives our rounded-square treatment.
            // Transparent circles and silhouettes keep their own contour, even in a square PNG.
            if(source.PixelWidth==source.PixelHeight && opaque>visible.Length*.99)
                loops=[RoundedProfile(1.2,1.2,.18)];
            else loops=TraceCollectionLoops(visible,size);
            var key=new string(title.ToLowerInvariant().Replace('é','e').Where(char.IsLetterOrDigit).ToArray());
            var bounds=Rect.Empty;foreach(var point in loops.SelectMany(loop=>loop))bounds.Union(point);
            if(key=="pokemon"&&!bounds.IsEmpty){
                var center=new Point(bounds.X+bounds.Width/2,bounds.Y+bounds.Height/2);var radius=Math.Min(bounds.Width,bounds.Height)/2;
                loops=[Enumerable.Range(0,192).Select(i=>center+new Vector(Math.Cos(i*Math.PI/96),Math.Sin(i*Math.PI/96))*radius).ToArray()];
            }
            var outlines=loops.Where(loop=>SignedArea(loop)>0).ToArray();
            if(key=="residentevil"&&!bounds.IsEmpty)outlines=[RoundedCollectionOctagon(bounds)];

            // Extend the nearest visible edge colour through transparent pixels. The
            // extrusion samples this opaque texture along its boundary, never a title.
            var filled=(bool[])visible.Clone();
            if(opaque<visible.Length)for(var i=0;i<visible.Length;i++)if(visible[i]){
                var x=i%size;var y=i/size;
                if((x>0&&!visible[i-1])||(x<size-1&&!visible[i+1])||(y>0&&!visible[i-size])||(y<size-1&&!visible[i+size]))queue.Enqueue(i);
            }
            while(queue.TryDequeue(out var current))
            {
                var x=current%size;var y=current/size;
                for(var direction=0;direction<4;direction++)
                {
                    var next=direction switch{0=>x>0?current-1:-1,1=>x<size-1?current+1:-1,2=>y>0?current-size:-1,_=>y<size-1?current+size:-1};
                    if(next<0||filled[next])continue;
                    filled[next]=true;
                    for(var c=0;c<3;c++)pixels[next*4+c]=pixels[current*4+c];
                    queue.Enqueue(next);
                }
            }
            for(var i=0;i<visible.Length;i++)pixels[i*4+3]=255;
            var edge=BitmapSource.Create(size,size,96,96,PixelFormats.Bgra32,null,pixels,size*4);edge.Freeze();
            return new(normalized,edge,loops,outlines);
        }
    }

    private static Point[] RoundedCollectionOctagon(Rect bounds)
    {
        var x=bounds.X+bounds.Width/2;var y=bounds.Y+bounds.Height/2;var rx=bounds.Width/2;var ry=bounds.Height/2;
        const double cut=.414213562373095;
        Point[] corners=[new(x+rx,y-ry*cut),new(x+rx,y+ry*cut),new(x+rx*cut,y+ry),new(x-rx*cut,y+ry),
            new(x-rx,y+ry*cut),new(x-rx,y-ry*cut),new(x-rx*cut,y-ry),new(x+rx*cut,y-ry)];
        var result=new List<Point>();
        for(var i=0;i<corners.Length;i++){
            var corner=corners[i];var before=corners[(i+7)%8]-corner;var after=corners[(i+1)%8]-corner;
            var trim=Math.Min(.065,Math.Min(before.Length,after.Length)*.15);before.Normalize();after.Normalize();
            var a=corner+before*trim;var b=corner+after*trim;
            for(var step=0;step<=8;step++){var t=step/8d;result.Add(new Point((1-t)*(1-t)*a.X+2*(1-t)*t*corner.X+t*t*b.X,(1-t)*(1-t)*a.Y+2*(1-t)*t*corner.Y+t*t*b.Y));}
        }
        return result.ToArray();
    }

    private static Point[][] TraceCollectionLoops(bool[] mask,int size)
    {
        var edges=new Dictionary<(int X,int Y),List<(int X,int Y)>>();
        bool On(int x,int y)=>x>=0&&y>=0&&x<size&&y<size&&mask[y*size+x];
        void Add((int,int) a,(int,int) b){if(!edges.TryGetValue(a,out var list))edges[a]=list=[];list.Add(b);}
        for(var y=0;y<size;y++)for(var x=0;x<size;x++)if(On(x,y))
        {
            if(!On(x,y-1))Add((x,y),(x+1,y));
            if(!On(x+1,y))Add((x+1,y),(x+1,y+1));
            if(!On(x,y+1))Add((x+1,y+1),(x,y+1));
            if(!On(x-1,y))Add((x,y+1),(x,y));
        }
        var loops=new List<Point[]>();
        while(edges.Count>0)
        {
            var start=edges.First().Key;var at=start;var points=new List<Point>();
            do {
                points.Add(new Point(at.X*2.4/size-1.2,1.2-at.Y*2.4/size));
                if(!edges.TryGetValue(at,out var list))break;
                var next=list[^1];list.RemoveAt(list.Count-1);if(list.Count==0)edges.Remove(at);
                at=next;
            }while(at!=start);
            if(at!=start||points.Count<4)continue;
            points.Reverse();
            var loop=SimplifyCollectionLoop(points.ToArray());
            if(Math.Abs(SignedArea(loop))>.0005)loops.Add(loop);
        }
        return loops.ToArray();
    }

    private static Point[] SimplifyCollectionLoop(Point[] points)
    {
        var split=Enumerable.Range(1,points.Length-1).MaxBy(i=>(points[i]-points[0]).LengthSquared);
        var first=Simplify(points.Take(split+1).ToArray());
        var second=Simplify(points.Skip(split).Append(points[0]).ToArray());
        var result=first.SkipLast(1).Concat(second.SkipLast(1)).ToList();
        for(var i=result.Count-1;i>=0&&result.Count>3;i--)
            if(Math.Abs(Vector.CrossProduct(result[i]-result[(i+result.Count-1)%result.Count],result[(i+1)%result.Count]-result[i]))<1e-9)
                result.RemoveAt(i);
        return result.ToArray();
        static Point[] Simplify(Point[] path)
        {
            if(path.Length<3)return path;
            var line=path[^1]-path[0];var length=line.Length;
            var best=0d;var index=0;
            for(var i=1;i<path.Length-1;i++){
                var offset=path[i]-path[0];
                var distance=length>0?Math.Abs(Vector.CrossProduct(line,offset))/length:offset.Length;
                if(distance>best){best=distance;index=i;}
            }
            if(best<.009)return [path[0],path[^1]];
            return Simplify(path.Take(index+1).ToArray()).SkipLast(1).Concat(Simplify(path.Skip(index).ToArray())).ToArray();
        }
    }

    private static double SignedArea(Point[] loop)=>Enumerable.Range(0,loop.Length).Sum(i=>
        Vector.CrossProduct((Vector)loop[i],(Vector)loop[(i+1)%loop.Length]))*.5;

    private static Point[] ExpandCollectionLoop(Point[] loop,double distance)
    {
        var path=new StreamGeometry();
        using(var dc=path.Open()){
            dc.BeginFigure(loop[0],true,true);
            for(var i=0;i<loop.Length;i++){
                var next=(i+1)%loop.Length;var edge=loop[next]-loop[i];
                var a=Tangent(i);var b=Tangent(next);
                dc.BezierTo(loop[i]+(a??edge/3),loop[next]-(b??edge/3),loop[next],true,false);
            }
        }
        var pen=new Pen(Brushes.White,distance*2){LineJoin=PenLineJoin.Round,MiterLimit=1};
        var stroke=path.GetWidenedPathGeometry(pen,.001,ToleranceType.Absolute);
        // Union the offset with the original face so concave corners cannot curl
        // back over themselves or leave loops at narrow cartridge-like notches.
        var outer=Geometry.Combine(path,stroke,GeometryCombineMode.Union,null,.001,ToleranceType.Absolute)
            .GetFlattenedPathGeometry(.001,ToleranceType.Absolute);
        var expanded=outer.Figures.Select(figure=>new[]{figure.StartPoint}.Concat(figure.Segments.SelectMany(segment=>
            segment is PolyLineSegment poly ? poly.Points.AsEnumerable() : segment is LineSegment line ? new[]{line.Point} : [])).ToArray())
            .Where(points=>points.Length>2).MaxBy(points=>Math.Abs(SignedArea(points))) ?? loop;
        return CleanSelectorContour(expanded);
        Vector? Tangent(int index){
            var before=loop[index]-loop[(index+loop.Length-1)%loop.Length];var after=loop[(index+1)%loop.Length]-loop[index];
            var length=before.Length*after.Length;if(length<1e-12||Vector.Multiply(before,after)/length<.707)return null;
            var tangent=(before+after)/6;var limit=Math.Min(before.Length,after.Length)*.45;
            if(tangent.Length>limit)tangent*=limit/tangent.Length;
            return tangent;
        }
    }

    private static Point[] CleanSelectorContour(Point[] loop){
        // WPF's widened-path union can retain a hairline excursion at a closed Bezier seam.
        // It encloses no visible face area but becomes a conspicuous tick when stroked.
        const double epsilon=1e-5;
        var points=loop.ToList();bool changed;
        do{changed=false;for(var i=points.Count-1;i>=0&&points.Count>3;i--){
            var before=points[(i+points.Count-1)%points.Count];var after=points[(i+1)%points.Count];
            if((points[i]-before).Length<=epsilon||(before-after).Length<=epsilon){points.RemoveAt(i);changed=true;}
        }}while(changed&&points.Count>3);
        return points.ToArray();
    }

    private static Model3DGroup CollectionMesh(CollectionShape shape,double depth,double alpha,bool reflected,ObjectFinish finish=ObjectFinish.Badge)
    {
        var model=new Model3DGroup();var face=new MeshGeometry3D();var back=new MeshGeometry3D();var sides=new MeshGeometry3D();var rim=new MeshGeometry3D();
        var bevel=Math.Min(.014,depth*.12);
        var perimeter=depth > 0 ? new PerimeterTexture(shape.Edge) : null;
        var alphaFront = finish == ObjectFinish.Cartridge;
        foreach(var contour in shape.Loops)
        {
            // Keep the extrusion under the PNG edge. The original alpha supplies the visible front silhouette.
            var wall = alphaFront ? ObjectLighting.Inset(contour, .008) : contour;
            var loop=SignedArea(wall)>0?wall:wall.Reverse().ToArray();
            var inset=ObjectLighting.Inset(loop,bevel);
            var offset=face.Positions.Count;
            for(var i=0;i<loop.Length;i++){var p=loop[i];face.Positions.Add(new(inset[i].X,inset[i].Y,0));face.Normals.Add(new(0,0,1));face.TextureCoordinates.Add(Uv(p));back.Positions.Add(new(p.X,p.Y,-depth));back.TextureCoordinates.Add(Uv(p));}
            var remaining=Enumerable.Range(0,loop.Length).ToList();
            while(remaining.Count>2)
            {
                var cut=false;
                for(var i=0;i<remaining.Count;i++)
                {
                    var a=remaining[(i+remaining.Count-1)%remaining.Count];var b=remaining[i];var c=remaining[(i+1)%remaining.Count];
                    if(Cross(loop[a],loop[b],loop[c])<=1e-9)continue;
                    if(remaining.Any(j=>j!=a&&j!=b&&j!=c&&Inside(loop[j],loop[a],loop[b],loop[c])))continue;
                    if (!alphaFront) foreach(var j in new[]{a,b,c})face.TriangleIndices.Add(offset+j);
                    foreach(var j in new[]{c,b,a})back.TriangleIndices.Add(offset+j);
                    remaining.RemoveAt(i);cut=true;break;
                }
                if(!cut)break;
            }
            if (perimeter is null) continue;
            for(var i=0;i<wall.Length;i++)
            {
                var a=wall[i];var b=wall[(i+1)%wall.Length];var start=sides.Positions.Count;
                var strip=perimeter.Segment(contour[i],contour[(i+1)%contour.Length]);
                foreach(var p in new[]{new Point3D(a.X,a.Y,-bevel),new Point3D(a.X,a.Y,-depth),new Point3D(b.X,b.Y,-depth),new Point3D(b.X,b.Y,-bevel)})sides.Positions.Add(p);
                foreach(var uv in new Point[]{new(.25,strip.Start),new(.75,strip.Start),new(.75,strip.End),new(.25,strip.End)})sides.TextureCoordinates.Add(uv);
                var edge=b-a;var flat=new Vector(edge.Y,-edge.X);flat.Normalize();
                var n=ObjectLighting.Normal(wall,i);var m=ObjectLighting.Normal(wall,(i+1)%wall.Length);
                if(Vector.Multiply(n,flat)<.94)n=flat;if(Vector.Multiply(m,flat)<.94)m=flat;
                foreach(var normal in new[]{n,n,m,m})sides.Normals.Add(new(normal.X,normal.Y,0));
                AddQuad(sides,start);
            }
            for(var i=0;!alphaFront && i<loop.Length;i++){
                var j=(i+1)%loop.Length;var a=loop[i];var b=loop[j];var ia=inset[i];var ib=inset[j];
                var strip=perimeter.Segment(a,b);
                var n=ObjectLighting.Normal(loop,i);var m=ObjectLighting.Normal(loop,j);
                var na=new Vector3D(n.X,n.Y,1);na.Normalize();var nb=new Vector3D(m.X,m.Y,1);nb.Normalize();
                ObjectLighting.Quad(rim,new(ia.X,ia.Y,0),new(a.X,a.Y,-bevel),new(b.X,b.Y,-bevel),new(ib.X,ib.Y,0),
                    new(.25,strip.Start),new(.75,strip.Start),new(.75,strip.End),new(.25,strip.End),na,nb);
            }
        }
        if (alphaFront)
        {
            face = new MeshGeometry3D();
            ObjectLighting.Quad(face, new(-1.2, -1.2, 0), new(1.2, -1.2, 0), new(1.2, 1.2, 0), new(-1.2, 1.2, 0),
                new(0, 1), new(1, 1), new(1, 0), new(0, 0));
        }
        if (!alphaFront) Surface(face,shape.Cover,true);
        if (perimeter is not null)
        {
            var atlas=perimeter.Create();perimeter.Map(sides);
            Surface(back,shape.Cover);Surface(sides,atlas);
            if (!alphaFront) { perimeter.Map(rim); Surface(rim,atlas); }
        }
        if (alphaFront) Surface(face,shape.Cover,true);
        return model;
        static Point Uv(Point p)=>new((p.X+1.2)/2.4,(1.2-p.Y)/2.4);
        static double Cross(Point a,Point b,Point c)=>Vector.CrossProduct(b-a,c-a);
        static bool Inside(Point p,Point a,Point b,Point c)=>Cross(a,b,p)>=-1e-9&&Cross(b,c,p)>=-1e-9&&Cross(c,a,p)>=-1e-9;
        void Surface(MeshGeometry3D mesh,BitmapSource texture,bool frontFace=false)
        {
            // UVs refer to the whole square artwork, including transparent padding.
            // Absolute viewports prevent WPF from stretching that padding a second
            // time to the smaller silhouette's texture-coordinate bounds.
            Brush brush=new ImageBrush(texture){Stretch=Stretch.Fill,ViewportUnits=BrushMappingMode.Absolute,Viewport=new Rect(0,0,1,1)};
            if(reflected)brush=Reflect(brush,alpha);
            if(brush is TileBrush tile){tile.ViewportUnits=BrushMappingMode.Absolute;tile.Viewport=new Rect(0,0,1,1);}
            model.Children.Add(ObjectLighting.Surface(mesh,brush,finish,frontFace,reflected,frontFace?2:0));
        }
    }
}
