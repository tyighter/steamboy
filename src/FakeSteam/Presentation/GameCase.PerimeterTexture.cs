using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace FakeSteam.Presentation;

internal static partial class GameCase
{
    // A nondegenerate UV strip: distance around the cover runs vertically;
    // identical colour columns stretch that edge colour through the depth.
    private sealed class PerimeterTexture
    {
        private readonly BitmapSource source;
        private readonly byte[] pixels;
        private readonly List<Color> rows=[];
        private int atlasHeight;
        public PerimeterTexture(BitmapSource edge){
            source=edge;pixels=new byte[edge.PixelWidth*edge.PixelHeight*4];edge.CopyPixels(pixels,edge.PixelWidth*4,0);
        }
        public (double Start,double End) Segment(Point a,Point b){
            var count=Math.Clamp((int)Math.Ceiling((b-a).Length/2.4*source.PixelWidth)+1,2,128);
            var first=rows.Count;
            for(var i=0;i<count;i++){
                var p=a+(b-a)*(i/(double)(count-1));
                var x=Math.Clamp((p.X+1.2)/2.4*source.PixelWidth-.5,0,source.PixelWidth-1);
                var y=Math.Clamp((1.2-p.Y)/2.4*source.PixelHeight-.5,0,source.PixelHeight-1);
                var x0=(int)x;var y0=(int)y;var x1=Math.Min(x0+1,source.PixelWidth-1);var y1=Math.Min(y0+1,source.PixelHeight-1);
                byte Channel(int c){double At(int px,int py)=>pixels[(py*source.PixelWidth+px)*4+c];
                    var top=At(x0,y0)*(1-(x-x0))+At(x1,y0)*(x-x0);var bottom=At(x0,y1)*(1-(x-x0))+At(x1,y1)*(x-x0);
                    return (byte)Math.Round(top*(1-(y-y0))+bottom*(y-y0));}
                rows.Add(Color.FromRgb(Channel(2),Channel(1),Channel(0)));
            }
            return (first,rows.Count-1);
        }
        public BitmapSource Create(){
            atlasHeight=Math.Clamp(rows.Count,2,4096);var data=new byte[atlasHeight*2*4];
            for(var y=0;y<atlasHeight;y++){
                var position=y*(rows.Count-1d)/(atlasHeight-1);var a=Math.Max(0,(int)position);var b=Math.Min(a+1,rows.Count-1);var t=position-a;
                var ca=rows.Count==0?Colors.Black:rows[a];var cb=rows.Count==0?Colors.Black:rows[b];
                for(var x=0;x<2;x++){var index=(y*2+x)*4;data[index]=(byte)Math.Round(ca.B*(1-t)+cb.B*t);data[index+1]=(byte)Math.Round(ca.G*(1-t)+cb.G*t);data[index+2]=(byte)Math.Round(ca.R*(1-t)+cb.R*t);data[index+3]=255;}
            }
            var bitmap=BitmapSource.Create(2,atlasHeight,96,96,PixelFormats.Bgra32,null,data,8);bitmap.Freeze();return bitmap;
        }
        public void Map(MeshGeometry3D mesh){
            for(var i=0;i<mesh.TextureCoordinates.Count;i++){var uv=mesh.TextureCoordinates[i];
                mesh.TextureCoordinates[i]=new Point(uv.X,(.5+uv.Y/Math.Max(1,rows.Count-1)*(atlasHeight-1))/atlasHeight);}
        }
    }
}
