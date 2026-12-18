using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace FakeSteam.Presentation;
internal sealed partial class AdventureWorld
{
    private sealed record InteriorArt(BitmapSource Floor,BitmapSource Wall,BitmapSource Rug,BitmapSource Table,BitmapSource Cabinet,BitmapSource Feature,BitmapSource Album);
    private readonly Dictionary<string,InteriorArt> interiorArt=[];
    internal string InteriorAssetFamily=>ZeldaTown?"zelda":PokemonTown?"emerald":"standard";
    private InteriorArt GetInteriorArt(){
        var family=InteriorAssetFamily;var variant=InteriorVariant(inside?.Key??"");var key=family+variant;
        if(interiorArt.TryGetValue(key,out var cached))return cached;
        BitmapSource General(int x,int y,int w=1,int h=1)=>AdventureTiles.Part("interior",x,y,w,h);
        BitmapSource Game(string name,int w,int h,BitmapSource fallback)=>AdventureImported.Sprite(theme.AdventureImportDirectory,family+"-"+name)??fallback;
        var rug=General(15,12,3,3);
        var standard=new InteriorArt(General(13,3),General(15,3),rug,General(18,3,3,4),General(18,0,3,3),General(21,0,1,2),General(25,4,1,1));
        cached=family=="standard"?standard:family=="emerald"?new(
            Game("floor",16,16,standard.Floor),Game("wall",16,32,standard.Wall),Game("rug",48,32,standard.Rug),
            Game("table",32,32,standard.Table),Game("cabinet",32,32,standard.Cabinet),Game(variant%2==0?"bed":"stove",32,32,standard.Feature),Game("album",32,32,standard.Album)):
            new(Game("floor",32,16,standard.Floor),Game("wall",16,32,standard.Wall),Game("rug",32,32,standard.Rug),
            Game("table",32,24,standard.Table),Game("decoration",32,32,standard.Cabinet),Game(variant%2==0?"bed":"decoration",32,variant%2==0?40:32,standard.Feature),Game("album",32,16,standard.Album));
        interiorArt[key]=cached;return cached;
    }
    private readonly Dictionary<BitmapSource,ImageBrush> indoorMaterials=[];
    private ImageBrush IndoorMaterial(BitmapSource source){
        if(indoorMaterials.TryGetValue(source,out var material))return material;
        material=new ImageBrush(source){TileMode=TileMode.Tile,ViewportUnits=BrushMappingMode.Absolute,Viewport=new Rect(0,0,source.PixelWidth*1.25,source.PixelHeight*1.25),Stretch=Stretch.Fill};material.Freeze();indoorMaterials[source]=material;return material;
    }
    private static Rect IndoorFit(BitmapSource image,Rect area){var scale=Math.Min(area.Width/image.PixelWidth,area.Height/image.PixelHeight);var width=image.PixelWidth*scale;var height=image.PixelHeight*scale;return new Rect(area.X+(area.Width-width)/2,area.Bottom-height,width,height);}
    private void DrawInterior(DrawingContext dc){
        var art=GetInteriorArt();var special=InteriorAssetFamily!="standard";
        var outline=Brush(ZeldaTown?"#473638":PokemonTown?"#54533A":"#49352E");
        Rect(dc,Tile,2*Tile,19*Tile,13*Tile,"#302D35");
        if(special)
        {
            dc.DrawRectangle(IndoorMaterial(art.Floor),null,new Rect(2*Tile,4*Tile,17*Tile,10*Tile));
            dc.DrawRectangle(IndoorMaterial(art.Wall),null,new Rect(2*Tile,2*Tile,17*Tile,2*Tile));
            Rect(dc,2*Tile,4*Tile-3,17*Tile,4,"#70503B32");
            var rug=IndoorFit(art.Rug,new Rect(8*Tile,8*Tile,5*Tile,3*Tile));
            AdventurePixelArt.Draw(dc,art.Rug,rug);
            if(ZeldaTown){dc.DrawRectangle(null,new Pen(outline,3),rug);var inset=rug;inset.Inflate(-5,-5);dc.DrawRectangle(null,new Pen(Brush("#C6A791"),2),inset);}
        }
        else
        {
            AdventurePixelArt.Draw(dc,AdventureSprites.Hall(townStyle),new Rect(2*Tile,2*Tile,17*Tile,12*Tile));
            foreach(int x in new[]{2,17})
                AdventurePixelArt.Draw(dc,AdventureSprites.Prop(townStyle,(int)Garden.Pot),new Rect(x*Tile,11*Tile,60,48));
            foreach(int x in new[]{80,113})
                dc.DrawEllipse(Glow(Color.FromArgb(105,255,202,87)),null,new Point(2*Tile+x*2.5,2*Tile+85),47,47);
        }
        dc.DrawRectangle(null,new Pen(outline,4),new Rect(2*Tile,2*Tile,17*Tile,12*Tile));
        // Draw entire furniture pieces at their native aspect ratio, including all edge tiles.
        var table=IndoorFit(art.Table,new Rect(13.65*Tile,8*Tile,3.35*Tile,2.1*Tile));
        Rect(dc,table.X+3,table.Bottom-1,table.Width,5,"#4931262B");AdventurePixelArt.Draw(dc,art.Table,table);
        AdventurePixelArt.Draw(dc,art.Album,IndoorFit(art.Album,new Rect(14.6*Tile,7.6*Tile,1.7*Tile,1.6*Tile)));
        AdventurePixelArt.Draw(dc,art.Cabinet,IndoorFit(art.Cabinet,new Rect(14*Tile,3.4*Tile,3*Tile,2.6*Tile)));
        var feature=IndoorFit(art.Feature,new Rect(3*Tile,6*Tile,2.5*Tile,3*Tile));
        Rect(dc,feature.X+3,feature.Bottom-1,feature.Width,5,"#4931262B");AdventurePixelArt.Draw(dc,art.Feature,feature);
        Character(dc,10*Tile,6*Tile,true,false);
        if(inside is not null&&Cover(inside)is {} poster)Poster(poster,new Rect(4*Tile,2.3*Tile,52,78));
        // Doorway and album approach remain clear, with a complete mat rather than cut edge tiles.
        Rect(dc,9*Tile,13*Tile,3*Tile,2*Tile,"#302D35");
        if(special)dc.DrawRectangle(IndoorMaterial(art.Floor),null,new Rect(9*Tile,13*Tile,3*Tile,2*Tile));
        else for(var i=0;i<3;i++)AdventureTiles.Draw(dc,"exterior",1,14,(9+i)*Tile,13*Tile);
        AdventurePixelArt.Draw(dc,art.Rug,IndoorFit(art.Rug,new Rect(9*Tile,13*Tile,3*Tile,1.5*Tile)));
    }
}
