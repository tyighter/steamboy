using System;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using FakeSteam;

static class PerimeterChecks
{
    public static void Run()
    {
        var type=typeof(Settings).Assembly.GetType("FakeSteam.Presentation.GameCase+PerimeterTexture")!;
        var pixels=new byte[16*16*4];
        for(var y=0;y<16;y++)for(var x=0;x<16;x++){
            var i=(y*16+x)*4;pixels[i]=(byte)(255-x*17);pixels[i+2]=(byte)(x*17);pixels[i+3]=255;
        }
        var source=BitmapSource.Create(16,16,96,96,PixelFormats.Bgra32,null,pixels,64);
        var strip=Activator.CreateInstance(type,new object[]{source})!;
        var mesh=new MeshGeometry3D();
        foreach(var x in new[]{-1.2,1.2}){
            var range=type.GetMethod("Segment")!.Invoke(strip,new object[]{new Point(x,-1.2),new Point(x,1.2)})!;
            var start=(double)range.GetType().GetField("Item1")!.GetValue(range)!;
            var end=(double)range.GetType().GetField("Item2")!.GetValue(range)!;
            foreach(var uv in new[]{new Point(.25,start),new Point(.75,start),new Point(.75,end),new Point(.25,end)})mesh.TextureCoordinates.Add(uv);
        }
        var atlas=(BitmapSource)type.GetMethod("Create")!.Invoke(strip,null)!;
        type.GetMethod("Map")!.Invoke(strip,new object[]{mesh});
        for(var i=0;i<8;i+=4){
            var a=mesh.TextureCoordinates[i];var b=mesh.TextureCoordinates[i+1];var c=mesh.TextureCoordinates[i+2];
            if(Math.Abs(Vector.CrossProduct(b-a,c-a))<.00001||a.Y<=0||c.Y>=1)throw new Exception("Collection side UVs collapsed or reached texture border");
        }
        var data=new byte[atlas.PixelHeight*8];atlas.CopyPixels(data,8,0);
        for(var y=0;y<atlas.PixelHeight;y++)for(var c=0;c<4;c++)if(data[y*8+c]!=data[y*8+4+c]||data[y*8+3]!=255)throw new Exception("Collection edge colour does not stretch through depth");
        if(data[0]!=255||data[2]!=0||data[^8]!=0||data[^6]!=255)throw new Exception("Opposite collection edges sampled incorrectly");
        Console.WriteLine("PASS collection sides preserve edge colours with nondegenerate, inset UVs");
    }
}
