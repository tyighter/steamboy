using System.Reflection;
using FakeSteam.Steam;

internal static class BigPictureSmoke
{
    public static async Task Run()
    {
        var gate=typeof(SteamClient).Assembly.GetType("FakeSteam.Steam.BigPictureReadiness")!;
        var wait=gate.GetMethod("Wait",BindingFlags.Static|BindingFlags.NonPublic)!;
        Task<bool> Check(Func<CancellationToken,Task<int?>> read,Func<bool> visible,CancellationToken token=default)
            =>(Task<bool>)wait.Invoke(null,[read,visible,token,(TimeSpan?)TimeSpan.FromMilliseconds(1400)])!;
        static void Require(bool ok,string message){if(!ok)throw new Exception(message);Console.WriteLine("PASS "+message);}
        Require(!await Check(_=>Task.FromResult<int?>(7),()=>true),"Desktop mode cannot pass using a lingering Big Picture window");
        var calls=0;
        Require(await Check(_=>Task.FromResult<int?>(++calls<=3?7:4),()=>true)&&calls>=6,"Waits through closing desktop state until Big Picture is stable");
        calls=0;
        Require(await Check(_=>Task.FromResult<int?>(++calls==1?4:calls<4?7:4),()=>true)&&calls>=6,"A queued close interrupts readiness and requires fresh stable gamepad samples");
        Require(await Check(_=>Task.FromResult<int?>(4),()=>false),"Active Big Picture works when its window is hidden or minimized");
        Require(await Check(_=>Task.FromResult<int?>(null),()=>true),"Visible-window fallback works without the local Steam bridge");
        calls=0;
        Require(!await Check(_=>Task.FromResult<int?>(++calls==1?7:null),()=>true),"Bridge loss does not override a known desktop mode");
        Require(!await Check(_=>Task.FromResult<int?>(null),()=>false),"Hidden stale window cannot pass fallback readiness");
        using var stop=new CancellationTokenSource(100);var cancelled=false;
        try{await Check(_=>Task.FromResult<int?>(7),()=>true,stop.Token);}catch(OperationCanceledException){cancelled=true;}
        Require(cancelled,"Cancelling startup cancels Big Picture waiting");
    }
}
