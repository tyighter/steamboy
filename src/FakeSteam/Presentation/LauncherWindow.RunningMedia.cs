using System.Windows;
using FakeSteam.Windows;
namespace FakeSteam.Presentation;
public partial class LauncherWindow
{
    private void ReanchorRunningMedia(Game game)
    {
        if(launchMedia is not null&&launchMediaGameKey!=game.Key)ClearLaunchVisuals();
        var media=launchMedia;var effect=launchActiveEffect;var previous=launchPreviousEffect;
        if(media is not null){LaunchMediaHost.Children.Remove(media.Element);launchMedia=null;}
        ShowLaunchPoster(game);
        launchMedia=media??(theme is null?null:CartridgeVisual.CreateWithSurface(game,theme,library.Collections,LaunchEffectSurface));
        if(launchMedia is null){ClearLaunchVisuals();return;}
        LaunchMediaHost.Children.Add(launchMedia.Element);PositionLaunchMedia();CaptureLaunchArtwork();
        LaunchPosterHost.Opacity=0;LaunchMediaHost.Opacity=1;LaunchCancelHint.Visibility=Visibility.Collapsed;LaunchMessage.Text="";LaunchShield.IsHitTestVisible=false;
        if(media is not null&&launchEffectTarget is not null){launchEffectTarget.Effect=effect;launchPreviousEffect=previous;}
        launchMedia.Pose(0,true,true);launchMedia.SetOutline?.Invoke(false);launchActiveEffect=launchEffectTarget?.Effect;statusMedia=true;launchVisualPhase="Running";
    }
    private void UpdateRunningArtwork()
    {
        if(!cartridgeMediaEnabled||busy||settingsOpen||detailsReturning||CoverTransitionActive||adventureEnabled||Selected is not {} game||primaryAction?.Key!=game.Key)return;
        var running=primaryAction.Window!=IntPtr.Zero&&Desktop.GameWindowOpen(primaryAction.Window,Desktop.WindowProcessId(primaryAction.Window));
        if(detailsOpen||ThemeIndex!=0||shelf!=Shelf.Recent||recent.FirstOrDefault()?.Key!=game.Key){
            if(running&&(launchMedia is null||launchMediaGameKey!=game.Key))ReanchorRunningMedia(game);
            else if(!running&&statusMedia&&launchMediaGameKey==game.Key){BeginDetailsReturn();_=FinishDetailsReturn();}
        }
        else if(recent.FirstOrDefault()?.Key==game.Key&&Cases.FeaturedLaunching!=running){
            Cases.FeaturedLaunching=running;ResetRecent(game.Key);Render(false);
        }
    }
}
