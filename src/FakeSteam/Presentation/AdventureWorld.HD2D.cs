using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Media.Effects;
namespace FakeSteam.Presentation;
internal sealed partial class AdventureWorld
{
    private bool hd2d=true;
    public bool HD2D {get=>hd2d;set{if(hd2d==value)return;hd2d=value;atlas=null;InvalidateVisual();}}
    internal bool HDActive=>hd2d&&(place==Place.Overworld||!PokemonTown&&!ZeldaTown);
    internal bool ReadyToPlayTown=>IsReadySettlement(townIndex);
    private bool IsReadySettlement(int index)=>index>0&&index<=collections.Count&&ThemeAssets.CollectionFileKey(collections[index-1].Name)=="READYTOPLAY";
    private static readonly Dictionary<Color,RadialGradientBrush> lightBrushes=[];
    private static RadialGradientBrush Glow(Color center){if(lightBrushes.TryGetValue(center,out var cached))return cached;var brush=new RadialGradientBrush(center,Color.FromArgb(0,center.R,center.G,center.B)){RadiusX=.5,RadiusY=.5};brush.Freeze();lightBrushes[center]=brush;return brush;}
    private void ContactShadow(DrawingContext dc,Rect bounds){dc.DrawEllipse(HDActive?Glow(Color.FromArgb(155,20,22,31)):Brush("#4931262B"),null,new Point(bounds.X+bounds.Width/2,bounds.Y+bounds.Height/2),bounds.Width/2,bounds.Height/2);}
    private void DrawHDGroundShadow(DrawingContext dc,Rect foot,double distance){
        if(!HDActive)return;
        var shadow=LandmarkPolygon(new(foot.Left,foot.Top),new(foot.Right,foot.Top),new(foot.Right+distance,foot.Bottom+distance*.5),new(foot.Left+distance*.55,foot.Bottom+distance*.45));
        var shade=new LinearGradientBrush(Color.FromArgb(112,18,24,35),Colors.Transparent,65);shade.Freeze();dc.DrawGeometry(shade,null,shadow);ContactShadow(dc,foot);
    }
    private void DrawDoorLight(DrawingContext dc,double x,double y){if(!HDActive)return;dc.DrawEllipse(Glow(Color.FromArgb(96,255,196,111)),null,new Point(x,y+8),52,34);}
    private void DrawWindowLights(DrawingContext dc,double x,double y,Vector scale){
        if(!HDActive)return;
        foreach(var wx in new[]{10d,110d})foreach(var wy in TownDevelopment(games.Count)>=3?new[]{86d,114d}:new[]{114d}){
            var center=new Point(x+60+(wx-60)*scale.X,y+180+(wy-180)*scale.Y);
            dc.DrawEllipse(Glow(Color.FromArgb(145,255,187,84)),null,center,27,31);
            dc.DrawRectangle(Brush("#BDFFE4A4"),null,new Rect(center.X-3,center.Y-6,6,12));
        }
    }
    private Image? depthImage;private VisualBrush? depthBrush;
    private static readonly LinearGradientBrush DepthMask=CreateDepthMask();
    private static LinearGradientBrush CreateDepthMask(){var mask=new LinearGradientBrush{StartPoint=new(0,0),EndPoint=new(0,1)};foreach(var stop in new[]{(0d,(byte)240),(.17,(byte)180),(.39,(byte)0),(.69,(byte)0),(.91,(byte)170),(1d,(byte)220)})mask.GradientStops.Add(new(Color.FromArgb(stop.Item2,255,255,255),stop.Item1));mask.Freeze();return mask;}
    private void DrawHDDepth(DrawingContext dc,Rect bounds){
        if(!HDActive||PerspectiveActive||place==Place.Overworld||scenePixels is null)return;
        if(depthImage?.Source!=scenePixels){
            depthImage=new Image{Source=scenePixels,Width=scenePixels.PixelWidth,Height=scenePixels.PixelHeight,Stretch=Stretch.Fill,Effect=new BlurEffect{Radius=Math.Clamp(scenePixels.PixelHeight*.012,2.5,14),KernelType=KernelType.Gaussian,RenderingBias=RenderingBias.Performance}};
            depthImage.Measure(new Size(scenePixels.PixelWidth,scenePixels.PixelHeight));depthImage.Arrange(new Rect(0,0,scenePixels.PixelWidth,scenePixels.PixelHeight));
            depthBrush=new VisualBrush(depthImage){Stretch=Stretch.Fill,ViewboxUnits=BrushMappingMode.Absolute,Viewbox=new Rect(0,0,scenePixels.PixelWidth,scenePixels.PixelHeight)};
        }
        dc.PushOpacityMask(DepthMask);dc.DrawRectangle(depthBrush,null,bounds);dc.Pop();
    }
    private void DrawHDAtmosphere(DrawingContext dc,Rect bounds){
        if(!HDActive)return;
        var vignette=new RadialGradientBrush{Center=new Point(.47,.46),GradientOrigin=new Point(.47,.43),RadiusX=.7,RadiusY=.85};vignette.GradientStops.Add(new(Colors.Transparent,.27));vignette.GradientStops.Add(new(Color.FromArgb(135,10,19,37),1));vignette.Freeze();dc.DrawRectangle(vignette,null,bounds);
        var light=new LinearGradientBrush{StartPoint=new(0,0),EndPoint=new(1,1)};light.GradientStops.Add(new(Color.FromArgb(61,255,210,146),0));light.GradientStops.Add(new(Colors.Transparent,.53));light.GradientStops.Add(new(Color.FromArgb(49,12,27,48),1));light.Freeze();dc.DrawRectangle(light,null,bounds);
    }
    private DrawingGroup? castleArt;
    private void DrawTownCastle(DrawingContext dc){
        if(castleArt is null){
            var castle=new DrawingGroup();using(var art=castle.Open()){
                var edge=new Pen(Brush("#3B3C47"),2);var stone=AdventureTiles.Surface("interior",15,5);var roof=AdventureTiles.Surface("exterior",16,13,2,2);
                art.DrawRectangle(stone,edge,new Rect(-18,87,163,90));art.DrawRectangle(Brush("#38293142"),null,new Rect(124,86,21,91));
                art.DrawRectangle(stone,edge,new Rect(24,39,82,136));
                for(var side=0;side<2;side++){var x=side==0?-24:116;art.DrawRectangle(stone,edge,new Rect(x,35,40,142));art.DrawRectangle(Brush("#38293142"),null,new Rect(x+29,35,11,142));var cone=LandmarkPolygon(new(x-6,36),new(x+20,-20),new(x+46,36));art.DrawGeometry(roof,edge,cone);art.DrawLine(new Pen(Brush("#B8A26D"),2),new(x+20,-20),new(x+20,-35));art.DrawGeometry(Brush("#4C6BBA"),null,LandmarkPolygon(new(x+21,-34),new(x+40,-28),new(x+21,-22)));}
                art.DrawGeometry(roof,edge,LandmarkPolygon(new(15,41),new(39,4),new(97,4),new(116,41)));
                for(var i=0;i<7;i++)art.DrawRectangle(stone,edge,new Rect(-18+i*24,78,13,17));
                foreach(var x in new[]{-13d,128d,35d,85d}){art.DrawRoundedRectangle(Brush("#27334B"),new Pen(Brush("#C8BD9A"),2),new Rect(x,52,10,22),4,4);art.DrawRectangle(Brush("#D9B56C"),null,new Rect(x+4,58,2,11));}
                foreach(var x in new[]{9d,109d}){art.DrawRectangle(Brush("#4C6BBA"),new Pen(Brush("#C7AD6B"),1),new Rect(x,104,13,36));art.DrawLine(new Pen(Brush("#D9C27E"),2),new(x+6,109),new(x+6,131));}
                art.DrawRoundedRectangle(Brush("#2C2831"),new Pen(Brush("#C4B58B"),3),new Rect(43,133,35,46),13,13);art.DrawRectangle(AdventureTiles.Surface("exterior",19,5),null,new Rect(48,148,25,30));
            }castle.Freeze();castleArt=castle;
        }
        ContactShadow(dc,new Rect(-20,170,185,23));dc.DrawDrawing(castleArt);
    }
    private void DrawCastleOnMap(DrawingContext dc,double x,double y){dc.PushTransform(new TranslateTransform(x-60*.56,y-180*.56));dc.PushTransform(new ScaleTransform(.56,.56));DrawTownCastle(dc);dc.Pop();dc.Pop();for(var i=-1;i<=1;i+=2){dc.PushTransform(new TranslateTransform(x+i*62-15,y-13));dc.PushTransform(new ScaleTransform(.2,.2));AdventureTiles.House(dc,0,0,i<0?0:1,2);dc.Pop();dc.Pop();}}
}
