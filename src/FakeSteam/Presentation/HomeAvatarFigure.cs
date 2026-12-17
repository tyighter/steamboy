using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace FakeSteam.Presentation;

internal sealed class HomeAvatarFigure : Canvas
{
    private const double StandingHeight = 340;
    private readonly Image figure = new() { Stretch = Stretch.Fill };
    private readonly ScaleTransform idlePose = new(1, 1);
    // Continuous XMB rendering can starve a background-priority frame timer.
    private readonly DispatcherTimer fallbackTimer = new(DispatcherPriority.Render) { Interval = HorizonLiveAvatar.FrameTime };
    private BitmapSource? still;
    private string? manifest;
    private string profilePath = "";
    private LauncherLog? profileLog;
    private HorizonAvatarSurface? surface;
    private HorizonAvatarMotion? motion;
    private CancellationTokenSource? request;
    private bool liveReady, active, idleMoving;
    private long startedAt;
    internal bool MatchCaseHeight { get; set; }

    internal HomeAvatarFigure()
    {
        IsHitTestVisible = false;
        figure.RenderTransform = idlePose;
        figure.RenderTransformOrigin = new Point(.5, 1);
        Children.Add(figure);
        RenderOptions.SetBitmapScalingMode(figure, BitmapScalingMode.HighQuality);
        SizeChanged += (_, _) => LayoutFigure();
        IsVisibleChanged += (_, _) => UpdatePlayback();
        fallbackTimer.Tick += (_, _) =>
        {
            if (motion is { } clip)
                figure.Source = clip.Frames[clip.FrameIndexAt(Stopwatch.GetElapsedTime(startedAt))];
        };
    }

    private bool Playing => active && IsVisible && CarouselMotion.Enabled;

    internal void UpdateProfile(BitmapSource? image, string? profile, string path, LauncherLog log)
    {
        profilePath = path;
        profileLog = log;
        // Saving a name or an outfit can refresh the PNG without changing the live model.
        if (manifest != profile)
        {
            Stop();
            manifest = profile;
        }
        still = image;
        UpdatePlayback();
    }

    internal void SetActive(bool value)
    {
        if (active == value) return;
        active = value;
        UpdatePlayback();
    }

    private async Task StartLive(string profile, string path, LauncherLog log, CancellationTokenSource playback)
    {
        var token = playback.Token;
        HorizonAvatarSurface? live = null;
        try
        {
            // Leave the home layout and input available while WebView2 starts.
            await Dispatcher.Yield(DispatcherPriority.Background);
            token.ThrowIfCancellationRequested();
            live = surface = new HorizonAvatarSurface(1280);
            Children.Add(live);
            LayoutFigure();
            log.Write("Home avatar: starting live animation.");
            await live.Start(profile, StandingHeight, path, token, Fallback);
            if (!token.IsCancellationRequested && ReferenceEquals(surface, live))
            {
                liveReady = true;
                log.Write("Home avatar: live animation ready.");
                UpdatePlayback();
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (IsPlaybackError(ex) || ex is TimeoutException)
        {
            if (token.IsCancellationRequested) return;
            log.Write($"Home avatar: {ex.Message}");
            Fallback();
        }

        void Fallback()
        {
            if (token.IsCancellationRequested || !ReferenceEquals(request, playback) ||
                live is not null && !ReferenceEquals(surface, live)) return;
            RemoveSurface();
            UpdatePlayback();
            _ = CaptureFallback(profile, path, log, token);
        }
    }

    private async Task CaptureFallback(string profile, string path, LauncherLog log, CancellationToken token)
    {
        try
        {
            var clip = await HorizonLiveAvatar.Capture(profile, path, token);
            if (token.IsCancellationRequested) return;
            motion = clip;
            log.Write("Home avatar: compatibility animation ready.");
            UpdatePlayback();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (IsPlaybackError(ex) || ex is FormatException)
        { log.Write($"Home avatar animation: {ex.Message}"); }
    }

    private static bool IsPlaybackError(Exception ex) => ex is IOException or UnauthorizedAccessException or
        InvalidOperationException or ArgumentException or NotSupportedException or System.Runtime.InteropServices.COMException;

    private void UpdatePlayback()
    {
        var play = Playing;
        if (play && request is null && profileLog is { } log && SonaAccount.ValidManifest(manifest))
        {
            var newRequest = request = new CancellationTokenSource();
            _ = StartLive(manifest!, profilePath, log, newRequest);
        }
        surface?.SetRevealed(play && liveReady);
        CarouselMotion.Fade(figure, play && liveReady ? 0 : 1, animate: play && liveReady);
        if (play && !liveReady && motion is not null)
        {
            if (!fallbackTimer.IsEnabled)
            {
                startedAt = Stopwatch.GetTimestamp();
                fallbackTimer.Start();
            }
        }
        else fallbackTimer.Stop();
        SetIdleMotion(play && !liveReady && !fallbackTimer.IsEnabled && still is not null);
        LayoutFigure();
    }

    private void SetIdleMotion(bool moving)
    {
        if (idleMoving == moving) return;
        idleMoving = moving;
        idlePose.BeginAnimation(ScaleTransform.ScaleYProperty, moving
            ? new DoubleAnimation(.987, 1.01, TimeSpan.FromSeconds(1.35))
            { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase() }
            : null);
    }

    private void LayoutFigure()
    {
        var height = MatchCaseHeight ? ActualHeight * .98 : Math.Min(ActualHeight * .94, ActualWidth * 1.5);
        if (height <= 0) return;
        var useMotion = fallbackTimer.IsEnabled && motion is not null;
        if (useMotion && motion is { } clip)
        {
            var frame = clip.Frames[clip.FrameIndexAt(Stopwatch.GetElapsedTime(startedAt))];
            var scale = height / clip.StandingHeight;
            figure.Source = frame;
            figure.Width = frame.PixelWidth * scale;
            figure.Height = frame.PixelHeight * scale;
            SetLeft(figure, ActualWidth / 2 - clip.Center * scale);
            SetTop(figure, ActualHeight - clip.Feet * scale);
        }
        else if (still is { } image)
        {
            figure.Source = image;
            figure.Width = height * image.PixelWidth / image.PixelHeight;
            figure.Height = height;
            SetLeft(figure, (ActualWidth - figure.Width) / 2);
            SetTop(figure, ActualHeight - height);
        }
        if (surface is not { } live) return;
        var zoom = height / StandingHeight;
        live.SizeForStage(zoom);
        SetLeft(live, (ActualWidth - live.Width) / 2);
        SetTop(live, ActualHeight - HorizonAvatarSurface.FootY * zoom);
    }

    private void RemoveSurface()
    {
        liveReady = false;
        if (surface is not { } live) return;
        surface = null;
        Children.Remove(live);
        Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
        {
            try { live.Dispose(); }
            catch (Exception ex) when (IsPlaybackError(ex)) { Debug.WriteLine(ex.Message); }
        }));
    }

    internal void Stop()
    {
        request?.Cancel();
        request?.Dispose();
        request = null;
        RemoveSurface();
        fallbackTimer.Stop();
        SetIdleMotion(false);
        motion = null;
        figure.Source = still;
        CarouselMotion.Fade(figure, 1, animate: false);
    }
}
