using System.Windows;
namespace FakeSteam.Presentation;
internal sealed partial class AdventureWorld
{
    private Point? zeldaScreenOrigin;
    private Size zeldaScreenSize;
    private Point zeldaScrollFrom,zeldaScrollTo,zeldaPlayerFrom,zeldaPlayerTo;
    private double zeldaScrollElapsed=-1;
    internal bool ZeldaScreenTransition=>ZeldaTown&&place==Place.Town&&zeldaScrollElapsed>=0;
    private void ResetZeldaScreenCamera(){zeldaScreenOrigin=null;zeldaScrollElapsed=-1;}
    private Point ZeldaPageCamera(double width,double height){
        // Page the playable view, leaving the fixed title and button panels clear.
        var top=Math.Min(80,height*.18);var bottom=Math.Min(60,height*.15);
        var size=new Size(width/Tile,Math.Max(1,(height-top-bottom)/Tile));
        if(zeldaScreenOrigin is null||Math.Abs(size.Width-zeldaScreenSize.Width)>.01||Math.Abs(size.Height-zeldaScreenSize.Height)>.01){
            zeldaScreenSize=size;zeldaScrollElapsed=-1;
            zeldaScreenOrigin=new Point(Math.Max(0,Math.Floor(position.X/size.Width))*size.Width,Math.Max(0,Math.Floor(position.Y/size.Height))*size.Height);
        }
        var origin=zeldaScreenOrigin.Value;
        if(ZeldaScreenTransition){var t=Math.Clamp(zeldaScrollElapsed/.36,0,1);t=t*t*(3-2*t);origin=zeldaScrollFrom+(zeldaScrollTo-zeldaScrollFrom)*t;}
        return origin+new Vector(size.Width/2,size.Height/2-(top-bottom)/(2*Tile));
    }
    private bool TryZeldaPageMove(Point next){
        if(!ZeldaTown||place!=Place.Town||zeldaScreenOrigin is not {} origin)return false;
        var target=origin;var player=next;const double edge=.55,landing=.65;
        if(next.X<origin.X+edge&&origin.X>0){target.X=Math.Max(0,origin.X-zeldaScreenSize.Width);player.X=origin.X-landing;}
        else if(next.X>origin.X+zeldaScreenSize.Width-edge&&origin.X+zeldaScreenSize.Width<TownWidth){target.X+=zeldaScreenSize.Width;player.X=target.X+landing;}
        else if(next.Y<origin.Y+2&&origin.Y>0){target.Y=Math.Max(0,origin.Y-zeldaScreenSize.Height);player.Y=origin.Y-landing;}
        else if(next.Y>origin.Y+zeldaScreenSize.Height-edge&&origin.Y+zeldaScreenSize.Height<TownExitY){target.Y+=zeldaScreenSize.Height;player.Y=target.Y+2.5;}
        if(target==origin)return false;
        player.X=Math.Clamp(player.X,.1,TownWidth-.1);player.Y=Math.Clamp(player.Y,1,TownExitY-.1);
        if(Blocked(player))return true;
        zeldaScrollFrom=origin;zeldaScrollTo=target;zeldaPlayerFrom=position;zeldaPlayerTo=player;zeldaScrollElapsed=0;return true;
    }
    private void TickZeldaScreenCamera(double dt){
        if(!ZeldaScreenTransition)return;
        zeldaScrollElapsed+=dt;var t=Math.Clamp(zeldaScrollElapsed/.36,0,1);t=t*t*(3-2*t);
        position=destination=zeldaPlayerFrom+(zeldaPlayerTo-zeldaPlayerFrom)*t;
        if(zeldaScrollElapsed>=.36){zeldaScreenOrigin=zeldaScrollTo;position=destination=zeldaPlayerTo;zeldaScrollElapsed=-1;}
    }
}
