using System.Windows;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private void UpdateTitleGlass(object? sender,EventArgs e)
    {
        if(!HomeTitleGlass.IsVisible||HomeTitleBlock.ActualWidth<=0)return;
        var descriptionVisible=Description.Visibility==Visibility.Visible&&!string.IsNullOrWhiteSpace(Description.Text);
        var textWidth=Math.Max(GameTitle.DesiredSize.Width,Details.DesiredSize.Width);
        if(descriptionVisible)textWidth=Math.Max(textWidth,Description.DesiredSize.Width);
        var width=Math.Clamp(textWidth+28,Math.Min(360,HomeTitleBlock.ActualWidth+28),HomeTitleBlock.ActualWidth+28);
        var height=GameTitle.ActualHeight+Details.Margin.Top+Details.ActualHeight+16;
        if(descriptionVisible)height+=Description.Margin.Top+Description.ActualHeight;
        else height += 4;
        if(double.IsNaN(HomeTitleGlass.Width)||Math.Abs(HomeTitleGlass.Width-width)>.25)HomeTitleGlass.Width=width;
        if(double.IsNaN(HomeTitleGlass.Height)||Math.Abs(HomeTitleGlass.Height-height)>.25)HomeTitleGlass.Height=height;
        if(HomeTitleGlass.ActualWidth<=0||HomeTitleGlass.ActualHeight<=0)return;
        var local=new Rect(0,0,HomeTitleGlass.ActualWidth,HomeTitleGlass.ActualHeight);
        if(HomeTitleGlassClip.Rect!=local)HomeTitleGlassClip.Rect=local;
        var sample=HomeTitleGlass.TransformToVisual(WallpaperLayer).TransformBounds(local);
        if(HomeTitleWallpaperBrush.Viewbox!=sample)HomeTitleWallpaperBrush.Viewbox=sample;
    }
}
