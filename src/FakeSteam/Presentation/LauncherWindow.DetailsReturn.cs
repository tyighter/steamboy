using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
namespace FakeSteam.Presentation;
public partial class LauncherWindow
{
    private bool detailsReturning;
    private Task returningDiscMotion=Task.CompletedTask;
    private CancellationTokenSource? detailsReturnFade;
    private void BeginDetailsReturn()
    {
        if(!detailsOpen&&launchMedia is null)return;
        CancelDetailsReturn();detailsReturning=true;StopGalleryMovie();
        returningDiscMotion=launchMedia?.StopMotion?.Invoke()??Task.CompletedTask;
        LaunchCancelHint.Visibility=Visibility.Collapsed;LaunchMessage.Text="";
    }
    private void CancelDetailsReturn()
    {
        var returning=detailsReturning;detailsReturnFade?.Cancel();detailsReturnFade=null;detailsReturning=false;
        if(returning)ClearLaunchPresentation();
        DetailsPanel.BeginAnimation(OpacityProperty,null);DetailsPanel.Opacity=1;DetailsPanel.CacheMode=null;

    }
    private async Task FinishDetailsReturn()
    {
        if(!detailsReturning){try{await returningDiscMotion.WaitAsync(closing.Token);}catch(OperationCanceledException)when(closing.IsCancellationRequested){}return;}
        if(launchMedia is null){CancelDetailsReturn();return;}
        using var fade=CancellationTokenSource.CreateLinkedTokenSource(closing.Token);detailsReturnFade=fade;
        try{await returningDiscMotion.WaitAsync(fade.Token);}catch(OperationCanceledException){return;}
        if(!ReferenceEquals(detailsReturnFade,fade)||!detailsReturning)return;
        var done=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var clock=new System.Diagnostics.Stopwatch();double elapsed=0;
        var timer=new DispatcherTimer(DispatcherPriority.Render,Dispatcher){Interval=TimeSpan.FromMilliseconds(16)};
        timer.Tick+=(_,_)=>{
            elapsed+=Math.Min(34,clock.Elapsed.TotalMilliseconds);clock.Restart();
            var progress=Math.Clamp(elapsed/350,0,1);LaunchPosterHost.Opacity=(1-Math.Cos(progress*Math.PI))/2;
            if(progress>=1){timer.Stop();done.TrySetResult();}
        };
        using var cancel=fade.Token.Register(()=>Dispatcher.BeginInvoke(DispatcherPriority.Send,new Action(()=>{timer.Stop();done.TrySetCanceled(fade.Token);})));
        UpdateLayout();timer.Start();
        try{await done.Task;}
        catch(OperationCanceledException)when(fade.IsCancellationRequested){}
        finally{timer.Stop();if(ReferenceEquals(detailsReturnFade,fade)){detailsReturnFade=null;detailsReturning=false;DetailsPanel.Opacity=1;DetailsPanel.CacheMode=null;ClearLaunchPresentation();}}
        if(!fade.IsCancellationRequested&&detailsOpen)ResumeDetailTrailer();
    }
}
