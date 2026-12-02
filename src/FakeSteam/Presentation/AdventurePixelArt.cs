using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace FakeSteam.Presentation;
// A source pixel occupies two display pixels at 1080p, in either resolution mode.
internal static class AdventurePixelArt
{
    internal const double Pitch=1.25;
    private static readonly Dictionary<(ImageSource,int,int),BitmapSource> normalized=[];
    private static readonly Dictionary<BitmapSource,BitmapSource> graded=[];
    private static readonly Color[][] materialRamps=[
        [Color.FromRgb(26,39,34),Color.FromRgb(48,73,47),Color.FromRgb(83,119,65),Color.FromRgb(134,160,89),Color.FromRgb(202,208,146)],
        [Color.FromRgb(34,39,49),Color.FromRgb(49,67,79),Color.FromRgb(77,105,119),Color.FromRgb(136,161,163),Color.FromRgb(213,219,203)],
        [Color.FromRgb(43,29,32),Color.FromRgb(91,47,43),Color.FromRgb(150,74,54),Color.FromRgb(194,125,81),Color.FromRgb(227,185,131)],
        [Color.FromRgb(34,29,30),Color.FromRgb(70,56,47),Color.FromRgb(118,99,73),Color.FromRgb(168,149,111),Color.FromRgb(220,204,167)]];
    internal static BitmapSource StandardPalette(BitmapSource source){
        if(graded.TryGetValue(source,out var cached))return cached;
        var input=new FormatConvertedBitmap(source,PixelFormats.Bgra32,null,0);var stride=input.PixelWidth*4;var data=new byte[stride*input.PixelHeight];input.CopyPixels(data,stride,0);
        for(var i=0;i<data.Length;i+=4){if(data[i+3]==0)continue;double b=data[i],g=data[i+1],r=data[i+2];var family=g>r*1.08&&g>b*1.15?0:b>r*1.08&&b>g*.95?1:r>g*1.28&&r>b*1.2?2:3;var ramp=materialRamps[family];var lum=(r*.25+g*.6+b*.15)/255*4;var lo=Math.Min(3,(int)lum);var mix=lum-lo;var c0=ramp[lo];var c1=ramp[lo+1];data[i]=(byte)Math.Clamp(b*.22+(c0.B+(c1.B-c0.B)*mix)*.78,0,255);data[i+1]=(byte)Math.Clamp(g*.22+(c0.G+(c1.G-c0.G)*mix)*.78,0,255);data[i+2]=(byte)Math.Clamp(r*.22+(c0.R+(c1.R-c0.R)*mix)*.78,0,255);}
        var bitmap=BitmapSource.Create(input.PixelWidth,input.PixelHeight,96,96,PixelFormats.Bgra32,null,data,stride);bitmap.Freeze();graded[source]=bitmap;graded[bitmap]=bitmap;return bitmap;
    }
    internal static BitmapSource Normalize(ImageSource source,int width,int height){
        var key=(source,width,height);if(normalized.TryGetValue(key,out var cached))return cached;
        BitmapSource result;
        if(source is BitmapSource bitmap){
            var input=new FormatConvertedBitmap(bitmap,PixelFormats.Pbgra32,null,0);var stride=input.PixelWidth*4;var pixels=new byte[stride*input.PixelHeight];input.CopyPixels(pixels,stride,0);var output=new byte[width*height*4];
            for(var y=0;y<height;y++)for(var x=0;x<width;x++){var sx=Math.Min(input.PixelWidth-1,(int)((x+.5)*input.PixelWidth/width));var sy=Math.Min(input.PixelHeight-1,(int)((y+.5)*input.PixelHeight/height));Buffer.BlockCopy(pixels,sy*stride+sx*4,output,(y*width+x)*4,4);}
            result=BitmapSource.Create(width,height,96,96,PixelFormats.Pbgra32,null,output,width*4);
        }else{
            var visual=new DrawingVisual();RenderOptions.SetBitmapScalingMode(visual,BitmapScalingMode.NearestNeighbor);RenderOptions.SetEdgeMode(visual,EdgeMode.Aliased);
            using(var dc=visual.RenderOpen())DrawNearest(dc,source,new Rect(0,0,width,height));
            var rendered=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);rendered.Render(visual);result=rendered;
        }
        result.Freeze();normalized[key]=result;return result;
    }
    internal static void DrawNearest(DrawingContext dc,ImageSource source,Rect bounds){
        var group=new DrawingGroup();RenderOptions.SetBitmapScalingMode(group,BitmapScalingMode.NearestNeighbor);RenderOptions.SetEdgeMode(group,EdgeMode.Aliased);
        using(var pixels=group.Open())pixels.DrawImage(source,bounds);dc.DrawDrawing(group);
    }
    internal static void Draw(DrawingContext dc,ImageSource source,Rect bounds){
        var width=Math.Max(1,(int)Math.Round(bounds.Width/Pitch));var height=Math.Max(1,(int)Math.Round(bounds.Height/Pitch));
        var rect=new Rect(Math.Round(bounds.X/Pitch)*Pitch,Math.Round(bounds.Y/Pitch)*Pitch,width*Pitch,height*Pitch);
        DrawNearest(dc,Normalize(source,width,height),rect);
    }
}
