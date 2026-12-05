using System.Windows;
using FakeSteam.Windows;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private bool minimizedForAppSwitch;

    private bool CanYieldToOtherApp() => startupComplete && IsVisible && !IsActive &&
        !Desktop.ForegroundOwnedBy(this) && WindowState == WindowState.Normal &&
        !closing.IsCancellationRequested && !sessionWork && !steamUiHandoff && !managementWorking &&
        !screenSnipYielding && !Desktop.ScreenCaptureShortcutDown() && !Desktop.ScreenCaptureHasFocus();

    private async void YieldToOtherApp()
    {
        if (!CanYieldToOtherApp()) return;

        if (Environment.TickCount64 <= returnFocusUntil && !Desktop.AltDown() && Desktop.SteamHasFocus())
            return;

        returnFocusUntil = 0;
        if (!fullscreen) return;

        // While Alt is held, Windows may still be showing the task switcher.
        while (CanYieldToOtherApp() && Desktop.AltDown())
            await Task.Delay(50);
        if (!fullscreen || !CanYieldToOtherApp()) return;

        minimizedForAppSwitch = true;
        Topmost = false;
        if (!Desktop.MinimizeWithoutActivation(this))
        {
            minimizedForAppSwitch = false;
            return;
        }
        GuideLauncher.SetVisible(false);
        log.Write("Minimized fullscreen SteamBoy for an app switch.");
    }

    internal void RestoreFromAppSwitch()
    {
        if (!minimizedForAppSwitch) return;

        WindowState = WindowState.Normal;
        Desktop.Activate(this);
    }
}
