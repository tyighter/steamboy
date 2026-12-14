namespace FakeSteam.Windows;

// Preserve short press/release transitions while WPF is busy drawing a frame.
internal sealed class ControllerSampler : IDisposable
{
    private readonly object gate=new();
    private readonly Queue<ControllerSnapshot[]> pending=new();
    private ControllerSnapshot[] latest=[];
    private readonly Thread worker;
    private volatile bool disposed,directInputPaused;
    private Action<bool>? setDirectInput;
    private System.Windows.Threading.Dispatcher? inputDispatcher;
    internal ControllerSampler(Func<DirectInputPad,ControllerSnapshot[]> read)
    {
        worker=new Thread(()=>{
            var dispatcher=System.Windows.Threading.Dispatcher.CurrentDispatcher;Volatile.Write(ref inputDispatcher,dispatcher);
            using var direct=new DirectInputPad();
            Volatile.Write(ref setDirectInput,value=>{direct.SetSuspended(value);Publish(read(direct));});
            var timer=new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background,dispatcher){Interval=TimeSpan.FromMilliseconds(8)};
            timer.Tick+=(_,_)=>{
                if(disposed){dispatcher.BeginInvokeShutdown(System.Windows.Threading.DispatcherPriority.Send);return;}
                try{direct.SetSuspended(directInputPaused);Publish(read(direct));}catch(Exception error)when(error is InvalidOperationException or System.Runtime.InteropServices.ExternalException){}
            };
            timer.Start();if(!disposed)System.Windows.Threading.Dispatcher.Run();timer.Stop();
        }){IsBackground=true,Name="SteamBoy controller sampling"};
        worker.SetApartmentState(ApartmentState.STA);worker.Start();
    }
    private static bool SameControls(ControllerSnapshot[] a,ControllerSnapshot[] b)
    {
        if(a.Length!=b.Length)return false;
        for(var i=0;i<a.Length;i++){
            var x=a[i];var y=b[i];var threshold=ControllerProfiles.Threshold(x.Id);
            int Axis(short n)=>n>threshold?1:n < -threshold?-1:0;
            if(x.Id!=y.Id||x.RawButtons!=y.RawButtons||x.Buttons!=y.Buttons||Axis(x.X)!=Axis(y.X)||Axis(x.Y)!=Axis(y.Y)||
                TriggerBand(x.LeftTrigger)!=TriggerBand(y.LeftTrigger)||TriggerBand(x.RightTrigger)!=TriggerBand(y.RightTrigger))return false;
        }
        return true;
    }
    internal Task SetDirectInputPaused(bool paused)
    {
        directInputPaused=paused;var dispatcher=Volatile.Read(ref inputDispatcher);var apply=Volatile.Read(ref setDirectInput);
        if(dispatcher is null||apply is null||dispatcher.HasShutdownStarted)return Task.CompletedTask;
        return dispatcher.InvokeAsync(()=>apply(directInputPaused),System.Windows.Threading.DispatcherPriority.Send).Task;
    }
    internal void Publish(ControllerSnapshot[] frame)
    {
        lock(gate){if(!SameControls(latest,frame)){if(pending.Count>=64)pending.Dequeue();pending.Enqueue(frame);}latest=frame;}
    }
    private static int TriggerBand(byte value) => value <= 45 ? 0 : value < 100 ? 1 : 2;
    internal ControllerSnapshot[] Read(){lock(gate)return pending.Count>0?pending.Dequeue():latest;}
    internal ushort HeldControls
    {
        get{lock(gate){ushort held=0;foreach(var sample in latest){held|=ControllerProfiles.Map(sample);var threshold=ControllerProfiles.Threshold(sample.Id);if(sample.X>threshold)held|=8;if(sample.X < -threshold)held|=4;if(sample.Y>threshold)held|=1;if(sample.Y < -threshold)held|=2;}return held;}}
    }
    internal bool Connected{get{lock(gate)return latest.Length>0;}}
    internal void Reset(){lock(gate)pending.Clear();}
    public void Dispose(){disposed=true;var dispatcher=Volatile.Read(ref inputDispatcher);if(dispatcher is not null&&!dispatcher.HasShutdownStarted)dispatcher.BeginInvokeShutdown(System.Windows.Threading.DispatcherPriority.Send);worker.Join(500);lock(gate)pending.Clear();}
}
