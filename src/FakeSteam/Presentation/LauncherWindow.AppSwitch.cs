using System.Windows;
using FakeSteam.Windows;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private volatile bool yieldedForAppSwitch;

    private bool CanYieldToOtherApp() => startupComplete && IsVisible && !IsActive &&
        !Desktop.ForegroundOwnedBy(this) && WindowState == WindowState.Normal &&
        !closing.IsCancellationRequested && !sessionWork && !steamUiHandoff && !managementWorking &&
        !screenSnipYielding && !Desktop.ScreenCaptureShortcutDown() && !Desktop.ScreenCaptureHasFocus();

    private async void YieldToOtherApp()
    {
        if (!CanYieldToOtherApp()) return;
        // A scene can briefly activate before its tool-window style is applied.
        // Treating that as Alt+Tab would cancel the very scene being opened.
        if (liveWallpaperRequest is { } request &&
            WallpaperImport.IsRendererWindow(Desktop.GetForegroundWindow(), request.Title)) return;

        // WM_ACTIVATEAPP can arrive before the new foreground window is available.
        // Our own off-screen renderer is part of returning from a game, not an app switch.
        if (Environment.TickCount64 <= returnFocusUntil && !Desktop.AltDown())
        {
            await Task.Delay(75);
            if (!CanYieldToOtherApp()) return;
            if (!Desktop.OnInputDesktop() || CanReclaimGameReturn(Desktop.GetForegroundWindow())) return;
        }

        returnFocusUntil = 0;
        if (!fullscreen || yieldedForAppSwitch) return;

        // While Alt is held, Windows may still be showing the task switcher.
        while (CanYieldToOtherApp() && Desktop.AltDown())
            await Task.Delay(50);
        if (!fullscreen || yieldedForAppSwitch || !CanYieldToOtherApp()) return;

        // Keep the last frame on the WPF surface while another app is in front.
        yieldedForAppSwitch = true;
        UpdateLiveWallpaper();
        QueueWindowLayer([this], topmost: false, sendToBack: true);
        GuideLauncher.SetVisible(false);
        CrashDiagnostics.Note("App switch · yielded fullscreen Z order");
    }

    private bool CanReclaimGameReturn(IntPtr foreground) =>
        Environment.TickCount64 <= returnFocusUntil && !Desktop.AltDown() && !yieldedForAppSwitch &&
        !screenSnipYielding && !managementWorking && !settingsOpen && !avatarEditorOpen &&
        (Desktop.IsDesktopWindow(foreground) || Desktop.IsSteamReturnWindow(foreground) ||
            liveWallpaperRequest is { } request && WallpaperImport.IsRendererWindow(foreground, request.Title));

    private Task? returnActivation;
    private long nextReturnAttempt;
    private IntPtr lastReturnWindow;
    private uint? lastReturnInput;

    private bool RequestReturnFocus()
    {
        var foreground = Desktop.GetForegroundWindow();
        var input = Desktop.LastInputTime();
        if (!Desktop.OnInputDesktop() || Desktop.IsCloaked(this) || !CanReclaimGameReturn(foreground)) return false;
        if (Environment.TickCount64 < nextReturnAttempt && lastReturnWindow == foreground) return true;
        if (Desktop.GetForegroundWindow() != foreground || Desktop.LastInputTime() != input) return true;
        var retry = nextReturnAttempt != 0 && lastReturnWindow == foreground;
        if (retry && input != lastReturnInput)
        {
            returnFocusUntil = 0;
            return false;
        }
        lastReturnInput = input;
        lastReturnWindow = foreground;
        nextReturnAttempt = Environment.TickCount64 + 300;
        Desktop.Activate(this);
        if (Desktop.GetForegroundWindow() != foreground) return true;
        if (retry && input.HasValue && Desktop.LastInputTime() == input && Desktop.ReleaseSteamForeground(this, foreground))
        {
            log.Write("Game return: minimized Steam's foreground window after activation was denied.");
            return true;
        }
        if (returnActivation is { IsCompleted: false }) return true;

        // Windows may deny WPF activation even when SteamBoy is already on top.
        // Never join the dispatcher's input queue to Steam or Wallpaper Engine.
        var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        var until = returnFocusUntil;
        returnActivation = Task.Run(() =>
        {
            if (Environment.TickCount64 <= until && Interlocked.Read(ref returnFocusUntil) == until &&
                !yieldedForAppSwitch && !closing.IsCancellationRequested && Desktop.OnInputDesktop())
            {
                var activated = Desktop.Activate(handle, foreground, input, message => log.Write(message));
                log.Write($"Game return: native activation={activated}, foreground={Desktop.ForegroundStatus()}.");
            }
        });
        return true;
    }

    private async Task VerifyWallpaperReturn(long until)
    {
        // The renderer may briefly take focus *after* the first successful activation.
        // Check the native foreground independently of WPF's cached IsActive state.
        KeepReturnFocus();
        await Task.Delay(1800);
        if (until != returnFocusUntil || Environment.TickCount64 > until || closing.IsCancellationRequested ||
            !IsVisible || yieldedForAppSwitch || steamUiHandoff || managementWorking || sessionWork ||
            WindowState != WindowState.Normal || Desktop.AltDown() || screenSnipYielding) return;
        if (Desktop.ForegroundIs(this) && IsActive)
        {
            if (!IsKeyboardFocusWithin && !settingsOpen && !avatarEditorOpen)
                System.Windows.Input.Keyboard.Focus(this);
            log.Write($"Game return after live wallpaper startup: SteamBoy foreground, keyboard focus={IsKeyboardFocusWithin}.");
        }
        else log.Write($"Game return after live wallpaper startup: {Desktop.ForegroundStatus()}, SteamBoy on input desktop={Desktop.OnInputDesktop()}, cloaked={Desktop.IsCloaked(this)}, active={IsActive}, keyboard focus={Desktop.HasKeyboardFocus(this)}.");
    }

    private void ResumeAfterAppSwitch()
    {
        if (!yieldedForAppSwitch || !IsActive) return;
        yieldedForAppSwitch = false;
        UpdateLiveWallpaper();
        GuideLauncher.SetVisible(IsVisible && WindowState != WindowState.Minimized);
        if (fullscreen && Topmost && WindowState == WindowState.Normal && !sessionWork && !steamUiHandoff)
            QueueWindowLayer([this], topmost: true);
        CrashDiagnostics.Note("App switch · resumed fullscreen presentation");
    }

    internal void RestoreFromAppSwitch()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        if (yieldedForAppSwitch || !IsActive) Desktop.Activate(this);
    }
}
