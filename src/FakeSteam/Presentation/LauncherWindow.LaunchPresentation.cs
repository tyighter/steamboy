using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using FakeSteam.Windows;
namespace FakeSteam.Presentation;
public partial class LauncherWindow
{
    private DispatcherTimer? gameHandoffTimer;
    private IntPtr handoffWindow;
    private int handoffOwner,handoffStable;
    private long handoffDeadline;
    private bool HandoffToGameWindow(IntPtr window,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();var owner=Desktop.WindowProcessId(window);
        if(!Desktop.GameWindowOpen(window,owner))return false;
        FadeWallpaperForGame();
        _ = pad.SetGameInput(true);focusReturnTimer.Stop();Topmost=false;
        Desktop.MinimizeBigPicture();
        var activated=Desktop.ActivateGame(this,window);
        handoffWindow=window;handoffOwner=owner;handoffStable=0;handoffDeadline=Environment.TickCount64+3000;
        if(gameHandoffTimer is null){gameHandoffTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(125)};gameHandoffTimer.Tick+=(_,_)=>VerifyGameHandoff();}
        gameHandoffTimer.Start();
        LaunchCancelHint.Visibility=Visibility.Collapsed;LaunchShield.IsHitTestVisible=false;
        log.Write($"Game handoff to PID {owner}: foreground activated={activated}; verifying foreground stability.");
        return true;
    }
    private void VerifyGameHandoff()
    {
        if(closing.IsCancellationRequested||!Desktop.GameWindowOpen(handoffWindow,handoffOwner)||Environment.TickCount64>handoffDeadline){gameHandoffTimer?.Stop();return;}
        if(Desktop.IsForegroundGameWindow(handoffWindow)){if(++handoffStable>=3)gameHandoffTimer?.Stop();return;}
        handoffStable=0;Topmost=false;
        var activated=Desktop.ActivateGame(this,handoffWindow);
        if(!activated&&Desktop.ForegroundOwnedBy(this)){WindowState=WindowState.Minimized;activated=Desktop.Activate(handoffWindow);}
        log.Write($"Retried game foreground handoff to PID {handoffOwner}: activated={activated}.");
    }
    private CarouselVisual? launchMedia;
    private bool launchFromFeaturedCartridge;
    private string? launchMediaGameKey;
    private bool statusMedia;
    private string launchVisualPhase="Idle";
    private int launchVisualSequence;
    private long launchMotionReadyAt,launchHandoffReadyAt;
    private FrameworkElement? launchArtwork;
    private FrameworkElement? launchEffectTarget;
    private System.Windows.Media.Effects.Effect? launchPreviousEffect;
    private System.Windows.Media.Effects.Effect? launchActiveEffect;
    private Rect launchBounds;
    private double launchArtworkOpacity=1;
    private FrameworkElement LaunchEffectSurface => detailsOpen?DetailsBackdropSurface:SceneSurface;
    private void RestoreLaunchArtwork()
    {
        if(launchArtwork is null)return;
        launchArtwork.BeginAnimation(OpacityProperty,null);launchArtwork.Opacity=launchArtworkOpacity;launchArtwork=null;
    }
    private static IEnumerable<Image> PosterImages(DependencyObject parent)
    {
        for(var i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){
            var child=VisualTreeHelper.GetChild(parent,i);
            if(child is Image image)yield return image;
            foreach(var descendant in PosterImages(child))yield return descendant;
        }
    }
    private void ShowLaunchPoster(Game game)
    {
        CancelDetailsReturn();statusMedia=false;launchMediaGameKey=game.Key;LaunchShield.IsHitTestVisible=true;
        LaunchShield.Visibility=Visibility.Visible;UpdateLayout();RestoreLaunchArtwork();LaunchMediaHost.Children.Clear();LaunchPosterHost.Children.Clear();launchMedia=null;
        launchBounds=Rect.Empty;
        if(detailsOpen){launchArtwork=DetailArtworkElement;launchBounds=DetailArtworkBounds(LaunchShield);}
        else if(ThemeIndex==0){var row=shelf==Shelf.Members?MembersRow:Cases;var index=shelf==Shelf.Members?memberIndex:recentIndex;launchArtwork=row.ArtworkElement(index);launchBounds=row.CoverBounds(index,LaunchShield);}
        else if(xmbEnabled && XmbView.FeaturedMedia(xmbGameIndex) is { } featured)
        {
            launchArtwork = featured.Element;
            launchBounds = featured.CoverBounds?.Invoke(LaunchShield, false) ?? Rect.Empty;
        }
        else {
        var path=theme?.CoverArt(game);
            launchArtwork=PosterImages(this).Where(image=>image.IsVisible&&image.ActualWidth>0&&image.Source is not null&&
                (image.Source.ToString().Equals(path,StringComparison.OrdinalIgnoreCase)||
                 (image.Source is System.Windows.Media.Imaging.BitmapImage bitmap&&
                    (bitmap.UriSource?.LocalPath.Equals(path,StringComparison.OrdinalIgnoreCase)==true||
                     bitmap.StreamSource is System.IO.FileStream stream&&stream.Name.Equals(path,StringComparison.OrdinalIgnoreCase)))))
                .OrderByDescending(image=>image.ActualWidth*image.ActualHeight).FirstOrDefault();
            while(launchArtwork?.Parent is Border border)launchArtwork=border;
            if(launchArtwork is not null)launchBounds=launchArtwork.TransformToVisual(LaunchShield).TransformBounds(new Rect(launchArtwork.RenderSize));
        }
        if(launchBounds.IsEmpty)launchBounds=new Rect(ActualWidth*.4,ActualHeight*.35,ActualWidth*.2,ActualHeight*.4);
        launchArtworkOpacity=launchArtwork?.Opacity??1;
        launchEffectTarget=LaunchEffectSurface;launchPreviousEffect=launchEffectTarget.Effect;launchEffectTarget.Effect=null;
        LaunchPosterHost.Opacity=1;LaunchMediaHost.BeginAnimation(OpacityProperty,null);LaunchMediaHost.Opacity=0;
        LaunchMediaHost.Width=launchBounds.Height*CartridgeVisual.StageAspect*2;LaunchMediaHost.Height=launchBounds.Height*2;
        LaunchMediaHost.Margin=new Thickness(launchBounds.Left,launchBounds.Top,0,0);
        LaunchCancelHint.Visibility=Visibility.Visible;LaunchShield.Visibility=Visibility.Visible;
    }
    // Snapshot only the artwork so WPF's 3D viewport fades as a single composited layer.
    private void CaptureLaunchArtwork()
    {
        if(launchArtwork is null)return;
        if(launchArtwork is Image poster&&poster.Source is not null){
            var bounds=poster.TransformToVisual(LaunchShield).TransformBounds(new Rect(poster.RenderSize));
            LaunchPosterHost.HorizontalAlignment=HorizontalAlignment.Left;LaunchPosterHost.VerticalAlignment=VerticalAlignment.Top;
            LaunchPosterHost.Width=bounds.Width;LaunchPosterHost.Height=bounds.Height;LaunchPosterHost.Margin=new Thickness(bounds.Left,bounds.Top,0,0);
            LaunchPosterHost.Children.Add(new Image{Source=poster.Source,Stretch=poster.Stretch,Clip=poster.Clip});
            poster.BeginAnimation(OpacityProperty,null);poster.Opacity=0;return;
        }
        var snapshotBounds = detailsOpen && ReferenceEquals(launchArtwork, DetailCaseHost)
            ? DetailArtworkBounds(DetailCoverTransition)
            : xmbEnabled && XmbView.FeaturedMedia(xmbGameIndex) is { } featured && ReferenceEquals(launchArtwork, featured.Element)
                ? featured.CoverBounds?.Invoke(DetailCoverTransition, false) ?? Rect.Empty : Rect.Empty;
        if (!snapshotBounds.IsEmpty && CaptureCover(launchArtwork, snapshotBounds) is { } cover)
        {
            LaunchPosterHost.HorizontalAlignment = HorizontalAlignment.Left;
            LaunchPosterHost.VerticalAlignment = VerticalAlignment.Top;
            LaunchPosterHost.Width = cover.Bounds.Width;
            LaunchPosterHost.Height = cover.Bounds.Height;
            LaunchPosterHost.Margin = new Thickness(cover.Bounds.Left, cover.Bounds.Top, 0, 0);
            LaunchPosterHost.Children.Add(new Image { Source = cover.Bitmap, Stretch = Stretch.Fill });
            launchArtwork.Opacity = 0;
            return;
        }
        var local=new Rect(launchArtwork.RenderSize);
        var drawn=VisualTreeHelper.GetDescendantBounds(launchArtwork);if(!drawn.IsEmpty)local.Union(drawn);
        if(local.Width<=0||local.Height<=0)return;
        var screen=launchArtwork.TransformToVisual(LaunchShield).TransformBounds(local);
        var dpi=VisualTreeHelper.GetDpi(this);
        var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap(Math.Max(1,(int)Math.Ceiling(local.Width*dpi.DpiScaleX)),Math.Max(1,(int)Math.Ceiling(local.Height*dpi.DpiScaleY)),96*dpi.DpiScaleX,96*dpi.DpiScaleY,PixelFormats.Pbgra32);
        var transform=launchArtwork.RenderTransform;var origin=launchArtwork.RenderTransformOrigin;var offset=VisualTreeHelper.GetOffset(launchArtwork);
        try{launchArtwork.RenderTransformOrigin=new Point();launchArtwork.RenderTransform=new TranslateTransform(-offset.X-local.X,-offset.Y-local.Y);bitmap.Render(launchArtwork);}
        finally{launchArtwork.RenderTransform=transform;launchArtwork.RenderTransformOrigin=origin;}
        bitmap.Freeze();
        LaunchPosterHost.HorizontalAlignment=HorizontalAlignment.Left;LaunchPosterHost.VerticalAlignment=VerticalAlignment.Top;
        LaunchPosterHost.Width=screen.Width;LaunchPosterHost.Height=screen.Height;LaunchPosterHost.Margin=new Thickness(screen.Left,screen.Top,0,0);
        LaunchPosterHost.Children.Add(new Image{Source=bitmap,Stretch=Stretch.Fill});
        launchArtwork.BeginAnimation(OpacityProperty,null);launchArtwork.Opacity=0;
    }
    private void PositionLaunchMedia()
    {
        UpdateLayout();
        var bounds=launchMedia?.CoverBounds?.Invoke(LaunchShield,false)??Rect.Empty;
        if(bounds.IsEmpty||bounds.Width<=0||bounds.Height<=0)return;
        var scale=Math.Min(launchBounds.Width/bounds.Width,launchBounds.Height/bounds.Height);
        LaunchMediaHost.Width*=scale;LaunchMediaHost.Height*=scale;UpdateLayout();
        bounds=launchMedia!.CoverBounds?.Invoke(LaunchShield,false)??Rect.Empty;
        if(bounds.IsEmpty)return;
        var margin=LaunchMediaHost.Margin;
        LaunchMediaHost.Margin=new Thickness(margin.Left+launchBounds.Left+(launchBounds.Width-bounds.Width)/2-bounds.Left,
            margin.Top+launchBounds.Top+(launchBounds.Height-bounds.Height)/2-bounds.Top,0,0);
        UpdateLayout();
    }
    private async Task BeginLaunchPresentation(Game game,CancellationToken token)
    {
        var sequence=++launchVisualSequence;launchVisualPhase="Poster";
        try
        {
            // A quick launch can beat the first visible row. Reuse its pending
            // decode and let the selected case bypass the remaining tile queue.
            if (!detailsOpen && ThemeIndex == 0)
            {
                var members = shelf == Shelf.Members;
                var row = members ? MembersRow : Cases;
                var index = members ? memberIndex : recentIndex;
                await row.PrepareLaunchTile(index, members ? preparedMembers.GetValueOrDefault(index) : null, token);
                token.ThrowIfCancellationRequested();
                if (sequence != launchVisualSequence) return;
            }
            ShowLaunchPoster(game);await Dispatcher.Yield(DispatcherPriority.Normal);token.ThrowIfCancellationRequested();
            if(sequence!=launchVisualSequence||theme is not { CartridgeMediaEnabled: true }||launchArtwork is null)return;
            if (!detailsOpen && ThemeIndex == 0 && shelf == Shelf.Recent && recentIndex == 0 &&
                recent.FirstOrDefault()?.Key == game.Key && Cases.VisibleFeatured is { IsDisc: false } featured &&
                ReferenceEquals(launchArtwork, featured.Element))
            {
                // Keep the cartridge in its laid-out tile so there is no resized copy during the handoff.
                launchMedia = featured;
                launchFromFeaturedCartridge = true;
                launchArtwork = null;
                launchVisualPhase = "Hold";
                await Task.Delay(500, token);
            }
            else
            {
                var preparation=System.Diagnostics.Stopwatch.StartNew();
                launchMedia=CartridgeVisual.CreateWithSurface(game,theme,library.Collections,LaunchEffectSurface);
                if(launchMedia is null)return;
                LaunchMediaHost.Children.Add(launchMedia.Element);PositionLaunchMedia();CaptureLaunchArtwork();
                log.Write($"Launch media and cover prepared in {preparation.ElapsedMilliseconds} ms.");
                token.ThrowIfCancellationRequested();launchVisualPhase="Fading";
                await FadeLaunchMedia(token);launchVisualPhase="Hold";await Task.Delay(500,token);
            }
            if(sequence!=launchVisualSequence)return;
            if (launchFromFeaturedCartridge) launchMedia.SetMediaYaw?.Invoke(null, true);
            launchVisualPhase="Animating";launchMedia.Pose(0,true,true);launchMedia.SetOutline?.Invoke(false);launchActiveEffect=launchEffectTarget?.Effect;
            if(launchMedia.MotionReady is {} ready)await ready().WaitAsync(token);
            launchMotionReadyAt=Environment.TickCount64;launchVisualPhase="ReadyHold";
            await Task.Delay(1050,token);
            launchHandoffReadyAt=Environment.TickCount64;launchVisualPhase="Ready";
        }
        catch(OperationCanceledException){throw;}
        catch(Exception ex){log.Write("Launch presentation: "+ex.Message);ClearLaunchPresentation();}
    }
    private async Task FadeLaunchMedia(CancellationToken token)
    {
        LaunchPosterHost.BeginAnimation(OpacityProperty,null);LaunchMediaHost.BeginAnimation(OpacityProperty,null);
        var clock=new System.Diagnostics.Stopwatch();double elapsed=0;
        var done=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var timer=new DispatcherTimer(DispatcherPriority.Render,Dispatcher){Interval=TimeSpan.FromMilliseconds(16)};
        timer.Tick+=(_,_)=>{
            elapsed+=Math.Min(34,clock.Elapsed.TotalMilliseconds);clock.Restart();
            var progress=Math.Clamp(elapsed/500,0,1);
            var eased=(1-Math.Cos(progress*Math.PI))/2;
            LaunchPosterHost.Opacity=1-eased;LaunchMediaHost.Opacity=eased;
            if(progress>=1){timer.Stop();done.TrySetResult();}
        };
        using var cancellation=token.Register(()=>Dispatcher.BeginInvoke(DispatcherPriority.Send,new Action(()=>{timer.Stop();done.TrySetCanceled(token);})));
        timer.Start();
        try{await done.Task;}finally{timer.Stop();}
    }
    private void ClearLaunchPresentation(){gameHandoffTimer?.Stop();handoffWindow=IntPtr.Zero;ClearLaunchVisuals();}
    private void ClearLaunchVisuals()
    {
        statusMedia = false;
        launchMediaGameKey = null;
        launchVisualPhase = "Idle";
        launchVisualSequence++;
        launchMedia?.Pose(0, false, false);
        launchMedia = null;
        if (launchFromFeaturedCartridge)
        {
            launchFromFeaturedCartridge = false;
            Cases.RestoreFeaturedPose();
        }
        if (launchEffectTarget is not null && ReferenceEquals(launchEffectTarget.Effect, launchActiveEffect))
            launchEffectTarget.Effect = launchPreviousEffect;
        launchEffectTarget = null;
        launchPreviousEffect = null;
        launchActiveEffect = null;
        RestoreLaunchArtwork();
        LaunchSceneSurface.Effect = null;
        LaunchMediaHost.Children.Clear();
        LaunchPosterHost.Children.Clear();
        LaunchShield.Visibility = Visibility.Collapsed;
    }
}
