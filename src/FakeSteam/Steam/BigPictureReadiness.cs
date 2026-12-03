using System.Diagnostics;

namespace FakeSteam.Steam;

internal static class BigPictureReadiness
{
    // Steam's installed UI uses 4 for Gamepad UI, 1 for legacy tenfoot,
    // and 7 for desktop. Window presence alone does not identify the mode.
    internal static bool IsGamepadMode(int mode)=>mode is 4 or 1;
    internal static async Task<bool> Wait(Func<CancellationToken,Task<int?>> readMode,
        Func<bool> visibleWindow,CancellationToken token,TimeSpan? timeout=null)
    {
        var watch=Stopwatch.StartNew();var knownModeSeen=false;var stable=0;
        while(watch.Elapsed<(timeout??TimeSpan.FromSeconds(30)))
        {
            await Task.Delay(150,token).ConfigureAwait(false);
            var mode=await readMode(token).ConfigureAwait(false);token.ThrowIfCancellationRequested();
            if(mode is {} current){knownModeSeen=true;stable=IsGamepadMode(current)?stable+1:0;}
            else stable=!knownModeSeen&&visibleWindow()?stable+1:0;
            // Allow queued close/open URI requests to settle. If the bridge is
            // unavailable, require a visible (possibly minimized) gamepad window.
            var minimum=knownModeSeen?500:900;
            if(stable>=3&&watch.ElapsedMilliseconds>=minimum)return true;
        }
        return false;
    }
}
