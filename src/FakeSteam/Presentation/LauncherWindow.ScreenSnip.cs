using System.Windows;
using FakeSteam.Windows;
namespace FakeSteam.Presentation;
public partial class LauncherWindow
{
    private long screenSnipUntil,foregroundLostAt;
    private bool screenSnipYielding;
    private readonly List<Window> snipTopmostWindows=[];
    private void BeginScreenSnipYield(int grace=2200){
        screenSnipUntil=Environment.TickCount64+grace;
        if(screenSnipYielding)return;
        screenSnipYielding=true;
        foreach(Window window in Application.Current.Windows)if(window.IsVisible&&window.Topmost){snipTopmostWindows.Add(window);window.Topmost=false;}
        pad.Reset();
    }
    private void EndScreenSnipYield(){
        foreach(var window in snipTopmostWindows)if(window.IsLoaded&&window.IsVisible)window.Topmost=true;
        snipTopmostWindows.Clear();screenSnipYielding=false;screenSnipUntil=0;
    }
    private bool YieldToScreenSnip(){
        if(Desktop.ScreenCaptureShortcutDown()){BeginScreenSnipYield();return true;}
        if(Desktop.ScreenCaptureHasFocus()){BeginScreenSnipYield(750);return true;}
        if(screenSnipYielding){if(Environment.TickCount64<screenSnipUntil)return true;EndScreenSnipYield();}
        return !IsActive&&Environment.TickCount64-foregroundLostAt<300;
    }
}
