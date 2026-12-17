using System.Windows;
using System.Windows.Interop;
using FakeSteam.Windows;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private long screenSnipUntil, foregroundLostAt;
    private volatile bool screenSnipYielding;
    private readonly List<Window> snipTopmostWindows = [];
    private Task pendingWindowLayer = Task.CompletedTask;

    private void BeginScreenSnipYield(int grace = 2200)
    {
        screenSnipUntil = Environment.TickCount64 + grace;
        if (screenSnipYielding) return;
        screenSnipYielding = true;
        CrashDiagnostics.Note("Screen snip · yielding Z order and suspending live wallpaper uploads");
        snipTopmostWindows.AddRange(Application.Current.Windows.OfType<Window>().Where(window =>
            window.IsVisible && window.Topmost && (window != this || !yieldedForAppSwitch)));
        QueueWindowLayer(snipTopmostWindows, topmost: false);
        pad.Reset();
    }

    private void EndScreenSnipYield()
    {
        QueueWindowLayer(snipTopmostWindows.Where(window => window.IsLoaded && window.IsVisible && window.Topmost), topmost: true);
        snipTopmostWindows.Clear();
        screenSnipYielding = false;
        screenSnipUntil = 0;
        ResumeAfterAppSwitch();
        pad.Reset();
        UpdateHorizonAvatarActivity();
        CrashDiagnostics.Note("Screen snip · resumed presentation");
    }

    private void QueueWindowLayer(IEnumerable<Window> windows, bool topmost, bool sendToBack = false)
    {
        var handles = windows.Select(window => new WindowInteropHelper(window).Handle)
            .Where(handle => handle != IntPtr.Zero).ToArray();
        if (handles.Length == 0) return;

        // Keep the WPF Topmost preference intact and post Z-order changes in sequence.
        var previous = pendingWindowLayer;
        pendingWindowLayer = Task.Run(async () =>
        {
            await previous.ConfigureAwait(false);
            foreach (var handle in handles) Desktop.QueueWindowLayer(handle, topmost, sendToBack);
        });
    }

    private bool CheckScreenSnip()
    {
        if (Desktop.ScreenCaptureShortcutDown()) BeginScreenSnipYield();
        else if (!IsActive && Desktop.ScreenCaptureHasFocus()) BeginScreenSnipYield(750);
        return screenSnipYielding;
    }

    private bool YieldToScreenSnip()
    {
        if (CheckScreenSnip())
        {
            if (Environment.TickCount64 < screenSnipUntil) return true;
            EndScreenSnipYield();
        }
        return !IsActive && Environment.TickCount64 - foregroundLostAt < 300;
    }
}
