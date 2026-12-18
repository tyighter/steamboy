using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FakeSteam.Presentation;

internal static class AdventureSprites
{
    private static readonly Lazy<BitmapSource[]> Hero = new(() => RegisterHero(Atlas("hero-walk-v3.png",5,8)));
    private static readonly Lazy<BitmapSource[]> Props = new(() => Atlas("town-props.png",3,2));
    private static readonly Lazy<BitmapSource[]> Biomes = new(() => Atlas("town-biomes-v1.png",3,2));
    private static readonly Lazy<BitmapSource[]> Keeper = new(() => Atlas("gamesmaster-towns-v3.png",2,3));
    private static readonly Lazy<BitmapSource[]> KeeperSprites = new(() => Atlas("village-keepers.png",6,1));
    private static readonly Lazy<BitmapSource[]> KeeperPortraits = new(() =>
    {
        BitmapSource Portrait(int i) => CrispPortrait(CropVisible(Keeper.Value[i*2]));
        var host = Portrait(0);
        return [host, Portrait(1), Portrait(2), Mantle(host,55,85,142), Mantle(host,160,62,53), Mantle(host,119,68,129)];
    });
    public static BitmapSource GamesmasterFor(int town)=>KeeperSprites.Value[town];
    public static BitmapSource PortraitFor(int town)=>KeeperPortraits.Value[town];

    // Palette swap only the blue-green wool. Preserve the source's folds and gold trim.
    private static BitmapSource Mantle(BitmapSource source,int red,int green,int blue)
    {
        int width=source.PixelWidth, height=source.PixelHeight;
        var pixels=new byte[width*height*4];
        source.CopyPixels(pixels,width*4,0);
        for(int i=width*(height/2)*4;i<pixels.Length;i+=4)
        {
            int b=pixels[i],g=pixels[i+1],r=pixels[i+2];
            if(g-r<12 || b-r<14) continue;
            byte Tone(int channel)=>(byte)Math.Min(255,channel*(b+g)/174);
            pixels[i]=Tone(blue); pixels[i+1]=Tone(green); pixels[i+2]=Tone(red);
        }
        var image=BitmapSource.Create(width,height,96,96,PixelFormats.Bgra32,null,pixels,width*4);
        image.Freeze();
        return image;
    }

    private static readonly Lazy<BitmapSource[]> Shops = new(() => Atlas("village-shops.png",4,5));
    private static readonly Lazy<BitmapSource[]> Halls = new(() => Atlas("village-halls.png",5,1));
    public static BitmapSource Hall(int region)=>Halls.Value[region];
    private static readonly Lazy<BitmapSource[]> Houses = new(() => Atlas("village-houses.png",4,5));
    private static readonly Lazy<BitmapSource[]> Scenery = new(() =>
        Atlas("village-props.png",8,5).Select((cell,i)=>
        {
            // Props share a foot line on the sheet. Trim headroom before fitting smaller props.
            int top=(i%8) switch {2=>29,3=>31,5=>33,6=>18,7=>8,_=>0};
            var crop=new CroppedBitmap(cell,new Int32Rect(0,top,40,48-top));
            crop.Freeze();
            return (BitmapSource)crop;
        }).ToArray());
    private static readonly Lazy<BitmapSource[]> Surfaces = new(() => Atlas("village-surfaces.png",6,5));
    public static BitmapSource House(int design,int palette,bool shop)=>(shop?Shops:Houses).Value[palette*4+design];
    public static BitmapSource Prop(int region,int kind)=>Scenery.Value[region*8+kind];
    public static BitmapSource Surface(int region,int kind)=>Surfaces.Value[region*6+kind];

    private static readonly Dictionary<(int,int,int),BitmapSource> Villagers=[];
    public static BitmapSource Villager(int palette,int direction,int frame){
        var key=(palette,direction,frame);if(Villagers.TryGetValue(key,out var cached))return cached;
        var source=new FormatConvertedBitmap(HeroFrame(direction,frame),PixelFormats.Bgra32,null,0);var stride=source.PixelWidth*4;var data=new byte[stride*source.PixelHeight];source.CopyPixels(data,stride,0);
        for(var i=0;i<data.Length;i+=4){if(data[i+3]==0)continue;var b=data[i];var g=data[i+1];var r=data[i+2];if(b>r*1.12&&g>r*1.05){data[i]=(byte)(b*.48);data[i+1]=(byte)(g*(palette==0?.85:.6));data[i+2]=(byte)Math.Min(255,r*(palette==0?.9:1.5));}}
        var result=BitmapSource.Create(source.PixelWidth,source.PixelHeight,96,96,PixelFormats.Bgra32,null,data,stride);result.Freeze();Villagers[key]=result;return result;
    }
    public static BitmapSource HeroFrame(int direction,int frame) => Hero.Value[direction*5+1+frame];
    public static BitmapSource HeroIdle(int direction) => Hero.Value[direction*5];
    public static BitmapSource Prop(int index) => Props.Value[index];
    public static BitmapSource Biome(int index) => Biomes.Value[index];
    public static BitmapSource Gamesmaster => GamesmasterFor(0);
    public static BitmapSource GamesmasterPortrait => PortraitFor(0);

    private static Int32Rect VisibleBounds(BitmapSource source)
    {
        var pixels=new FormatConvertedBitmap(source,PixelFormats.Pbgra32,null,0);
        var stride=pixels.PixelWidth*4; var data=new byte[stride*pixels.PixelHeight];
        pixels.CopyPixels(data,stride,0);
        var left=pixels.PixelWidth; var top=pixels.PixelHeight; var right=-1; var bottom=-1;
        for(var y=0;y<pixels.PixelHeight;y++) for(var x=0;x<pixels.PixelWidth;x++)
            if(data[y*stride+x*4+3]>=128)
            { left=Math.Min(left,x); right=Math.Max(right,x); top=Math.Min(top,y); bottom=Math.Max(bottom,y); }
        return right<left ? new Int32Rect(0,0,pixels.PixelWidth,pixels.PixelHeight) : new Int32Rect(left,top,right-left+1,bottom-top+1);
    }
    private static BitmapSource CropVisible(BitmapSource source)
    {
        var crop=new CroppedBitmap(source,VisibleBounds(source)); crop.Freeze(); return crop;
    }
    private static BitmapSource[] RegisterHero(BitmapSource[] frames)
    {
        var result=new BitmapSource[frames.Length];
        for(var row=0;row<8;row++)
        {
            // One scale for a whole directional cycle. Never stretch a contact
            // pose to match a passing pose or recenter on the swinging feet.
            var scale=78d/VisibleBounds(frames[row*5]).Height;
            for(var column=0;column<5;column++)
            {
                var source=frames[row*5+column]; var bounds=VisibleBounds(source);
                var pixels=new FormatConvertedBitmap(source,PixelFormats.Pbgra32,null,0);
                var stride=pixels.PixelWidth*4; var data=new byte[stride*pixels.PixelHeight];
                pixels.CopyPixels(data,stride,0);
                double sum=0,count=0;
                for(var y=bounds.Y;y<bounds.Y+bounds.Height/3;y++)
                for(var x=bounds.X;x<bounds.X+bounds.Width;x++)
                    if(data[y*stride+x*4+3]>=128) { sum+=x; count++; }
                var head=count>0 ? sum/count : bounds.X+bounds.Width/2d;
                var crop=new CroppedBitmap(source,bounds);
                var visual=PixelVisual();
                using(var dc=visual.RenderOpen())
                    dc.DrawImage(crop,new Rect(48-(head-bounds.X)*scale,10,bounds.Width*scale,bounds.Height*scale));
                var bitmap=new RenderTargetBitmap(96,96,96,96,PixelFormats.Pbgra32);
                bitmap.Render(visual);result[row*5+column]=CharacterGrid(bitmap);
            }
        }
        return result;
    }

    // Generated frames have different transparent padding and silhouettes. Register
    // every frame to the same foot position and body height instead of its cell edges.
    private static BitmapSource AnchorHero(BitmapSource source)
    {
        var pixels=new FormatConvertedBitmap(source,PixelFormats.Pbgra32,null,0);
        var width=pixels.PixelWidth; var height=pixels.PixelHeight;
        var stride=width*4; var data=new byte[stride*height];
        pixels.CopyPixels(data,stride,0);
        var left=width; var top=height; var right=-1; var bottom=-1;
        for(var y=0;y<height;y++) for(var x=0;x<width;x++)
            if(data[y*stride+x*4+3]>=128)
            { left=Math.Min(left,x); right=Math.Max(right,x); top=Math.Min(top,y); bottom=Math.Max(bottom,y); }
        if(right<left || bottom<top) return source;
        double sum=0,count=0;
        for(var y=Math.Max(top,bottom-(bottom-top)/8);y<=bottom;y++) for(var x=left;x<=right;x++)
            if(data[y*stride+x*4+3]>=128) { sum+=x; count++; }
        var foot=count>0 ? sum/count : (left+right)/2d;
        var crop=new CroppedBitmap(pixels,new Int32Rect(left,top,right-left+1,bottom-top+1));
        var scale=78d/(bottom-top+1);
        var visual=PixelVisual();
        using(var dc=visual.RenderOpen())
            dc.DrawImage(crop,new Rect(48-(foot-left)*scale,10,(right-left+1)*scale,78));
        var result=new RenderTargetBitmap(96,96,96,96,PixelFormats.Pbgra32);
        result.Render(visual); return CharacterGrid(result);
    }

    private static BitmapSource CharacterGrid(BitmapSource source){var pixels=HardAlpha(source);return AdventurePixelArt.Normalize(AdventurePixelArt.Normalize(pixels,48,48),96,96);}
    private static DrawingVisual PixelVisual(){var visual=new DrawingVisual();RenderOptions.SetBitmapScalingMode(visual,BitmapScalingMode.NearestNeighbor);RenderOptions.SetEdgeMode(visual,EdgeMode.Aliased);return visual;}
    private static BitmapSource HardAlpha(BitmapSource source){
        var converted=new FormatConvertedBitmap(source,PixelFormats.Bgra32,null,0);var stride=source.PixelWidth*4;var data=new byte[stride*source.PixelHeight];converted.CopyPixels(data,stride,0);
        for(var i=0;i<data.Length;i+=4)data[i+3]=(byte)(data[i+3]>=160?255:0);
        var bitmap=BitmapSource.Create(source.PixelWidth,source.PixelHeight,96,96,PixelFormats.Bgra32,null,data,stride);bitmap.Freeze();return bitmap;
    }
    private static BitmapSource CrispPortrait(BitmapSource source){
        var height=96;var width=Math.Max(1,(int)Math.Round(source.PixelWidth*height/(double)source.PixelHeight));var visual=PixelVisual();using(var dc=visual.RenderOpen())dc.DrawImage(source,new Rect(0,0,width,height));
        var bitmap=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);bitmap.Render(visual);return HardAlpha(bitmap);
    }

    private static BitmapSource[] Atlas(string file,int columns,int rows)
    {
        var image = PackagedArtwork.Image($"Adventure/{file}");
        var frames = new BitmapSource[columns*rows];
        for(var y=0;y<rows;y++)
        for(var x=0;x<columns;x++)
        {
            var left=x*image.PixelWidth/columns;
            var top=y*image.PixelHeight/rows;
            var right=(x+1)*image.PixelWidth/columns;
            var bottom=(y+1)*image.PixelHeight/rows;
            var frame=new CroppedBitmap(image,new Int32Rect(left,top,right-left,bottom-top));
            frame.Freeze();
            frames[y*columns+x]=frame;
        }
        return frames;
    }
}
