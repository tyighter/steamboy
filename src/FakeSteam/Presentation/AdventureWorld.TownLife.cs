using System.Diagnostics;

using System.Windows;

using System.Windows.Media;

namespace FakeSteam.Presentation;

internal sealed partial class AdventureWorld

{

    internal System.Windows.Media.Imaging.BitmapSource? TownMapArt=>PokemonTown
        ?AdventureImported.Part(theme.AdventureImportDirectory,"emerald-map-sign",0,0,16,16)
        :AdventureImported.Part(theme.AdventureImportDirectory,"minish-noticeboard",0,0,16,20);
    private static StreamGeometry LandmarkPolygon(params Point[] points){var shape=new StreamGeometry();using(var g=shape.Open()){g.BeginFigure(points[0],true,true);g.PolyLineTo(points.Skip(1).ToArray(),true,true);}shape.Freeze();return shape;}
    private void DrawMapPedestal(DrawingContext dc)
    {
        var x=TownMapPosition.X*Tile;var y=TownMapPosition.Y*Tile;
        if(TownMapArt is not {} sign)return;
        Rect(dc,x-19,y+6,38,4,"#49352E25");Rect(dc,x-13,y+10,26,3,"#30352E25");
        var height=sign.PixelHeight*3;
        StandingOrFlat(dc,PokemonTown||ZeldaTown?sign:AdventurePixelArt.StandardPalette(sign),new Rect(x-sign.PixelWidth*1.5,y+9-height,sign.PixelWidth*3,height),new Point(x,y+9));
    }
    private void DrawWestRoadMarker(DrawingContext dc,int row)
    {
        DrawRoadArrow(dc,1.1*Tile,(10+row*BlockDepth)*Tile,false);
        DrawRoadArrow(dc,(TownWidth-1.1)*Tile,(10+row*BlockDepth)*Tile,true);
    }
    private void DrawRoadArrow(DrawingContext dc,double x,double y,bool east){
        if(east){dc.PushTransform(new ScaleTransform(-1,1,x,y));}
        Rect(dc,x-2,y-14,4,26,"#72533B");
        dc.DrawGeometry(Brush("#C5A575"),new Pen(Brush("#5C4633"),2),LandmarkPolygon(new(x-19,y-13),new(x-8,y-23),new(x-8,y-18),new(x+15,y-18),new(x+15,y-7),new(x-8,y-7),new(x-8,y-2)));
        if(east)dc.Pop();
    }

}

