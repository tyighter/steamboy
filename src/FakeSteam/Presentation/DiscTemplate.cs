using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Runtime.CompilerServices;
namespace FakeSteam.Presentation;
// Affinity export canvases may contain arbitrary transparent margins. Measure the disc itself.
internal sealed record DiscTemplateGeometry(Rect Bounds,double CenterX,double CenterY,double Diameter);
internal static class DiscTemplate
{
    private static readonly ConditionalWeakTable<BitmapSource,DiscTemplateGeometry> measured=new();
    internal static DiscTemplateGeometry? Measure(BitmapSource source){var result=measured.GetValue(source,Scan);return result.Bounds.IsEmpty?null:result;}
    private static DiscTemplateGeometry Scan(BitmapSource source){
        var image=new FormatConvertedBitmap(source,PixelFormats.Bgra32,null,0);var w=image.PixelWidth;var h=image.PixelHeight;var data=new byte[w*h*4];image.CopyPixels(data,w*4,0);
        var visited=new bool[w*h];var queue=new int[w*h];var biggest=0;var bounds=Rect.Empty;var edge=new List<Point>();
        for(var seed=0;seed<visited.Length;seed++){
            if(visited[seed]||data[seed*4+3]<128)continue;
            var head=0;var tail=1;queue[0]=seed;visited[seed]=true;var left=w;var right=0;var top=h;var bottom=0;
            while(head<tail){var pixel=queue[head++];var x=pixel%w;var y=pixel/w;left=Math.Min(left,x);right=Math.Max(right,x);top=Math.Min(top,y);bottom=Math.Max(bottom,y);
                if(x>0)Add(pixel-1);if(x<w-1)Add(pixel+1);if(y>0)Add(pixel-w);if(y<h-1)Add(pixel+w);
            }
            if(tail>biggest){biggest=tail;bounds=new Rect(left,top,right-left+1,bottom-top+1);edge.Clear();
                var rowLeft=Enumerable.Repeat(w,h).ToArray();var rowRight=Enumerable.Repeat(-1,h).ToArray();
                for(var i=0;i<tail;i++){var px=queue[i]%w;var py=queue[i]/w;rowLeft[py]=Math.Min(rowLeft[py],px);rowRight[py]=Math.Max(rowRight[py],px);}
                for(var y=top+(int)(bounds.Height*.06);y<bottom-bounds.Height*.06;y++)if(rowRight[y]>=rowLeft[y]){edge.Add(new(rowLeft[y]+.5,y+.5));edge.Add(new(rowRight[y]+.5,y+.5));}
            }
            void Add(int pixel){if(!visited[pixel]&&data[pixel*4+3]>=128){visited[pixel]=true;queue[tail++]=pixel;}}
        }
        // An opaque rectangular export is not a disc silhouette; keep its explicit layout instead.
        if(bounds.IsEmpty||Math.Min(bounds.Width,bounds.Height)<16||Math.Abs(bounds.Width/bounds.Height-1)>.04||biggest/(bounds.Width*bounds.Height) is <.55 or >.84)return new(Rect.Empty,0,0,0);
        var center=new Point(bounds.X+bounds.Width/2,bounds.Y+bounds.Height/2);var radius=(bounds.Width+bounds.Height)/4;
        for(var pass=0;pass<3;pass++){
            var points=pass==0?edge:edge.Where(p=>Math.Abs((p-center).Length-radius)<Math.Max(1.5,radius*.009)).ToList();
            if(points.Count<40||!Fit(points,center,out var next,out var r))break;
            center=next;radius=r;
        }
        return new(new Rect(center.X-radius,center.Y-radius,radius*2,radius*2),center.X/w,center.Y/h,radius*2/w);
    }
    private static bool Fit(List<Point> points,Point origin,out Point center,out double radius){
        var m=new double[3,4];foreach(var p in points){var x=p.X-origin.X;var y=p.Y-origin.Y;double[] a=[x,y,1];var z=x*x+y*y;for(var i=0;i<3;i++){for(var j=0;j<3;j++)m[i,j]+=a[i]*a[j];m[i,3]+=a[i]*z;}}
        center=origin;radius=0;
        for(var i=0;i<3;i++){var pivot=i;for(var j=i+1;j<3;j++)if(Math.Abs(m[j,i])>Math.Abs(m[pivot,i]))pivot=j;
            if(Math.Abs(m[pivot,i])<1e-8)return false;
            for(var k=i;k<4;k++)(m[i,k],m[pivot,k])=(m[pivot,k],m[i,k]);var divisor=m[i,i];for(var k=i;k<4;k++)m[i,k]/=divisor;
            for(var j=0;j<3;j++)if(j!=i){var amount=m[j,i];for(var k=i;k<4;k++)m[j,k]-=amount*m[i,k];}
        }
        var dx=m[0,3]/2;var dy=m[1,3]/2;var squared=m[2,3]+dx*dx+dy*dy;if(!double.IsFinite(squared)||squared<=0)return false;
        center=origin+new Vector(dx,dy);radius=Math.Sqrt(squared);return true;
    }
}
