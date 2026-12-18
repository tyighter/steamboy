using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FakeSteam.Windows;

namespace FakeSteam.Presentation;

internal sealed record LiveWallpaperSelection(string Project, string Title, string? Thumbnail,
    Dictionary<string, object> Properties);

public partial class LauncherWindow
{
    private sealed class LiveWallpaperRequest
    {
        public string Title { get; } = WallpaperImport.NewRendererTitle();
        public CancellationTokenSource Cancellation { get; } = new();
        public Task? CancellationCompletion { get; set; }
        public TaskCompletionSource Closed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private LiveWallpaperSelection? liveWallpaper;
    private LiveWallpaperSelection? pendingScene;
    private LiveWallpaperSelection? failedLiveScene;
    private volatile bool wallpaperPickerOpen;
    private bool WallpaperFramesDeferred => wallpaperPickerOpen || screenSnipYielding || yieldedForAppSwitch || avatarEditorOpen;
    private LiveWallpaperRequest? liveWallpaperRequest;
    private Task reclaimWallpaperWindows = Task.CompletedTask;

    internal void ReclaimWallpaperWindows() =>
        reclaimWallpaperWindows = Task.Run(() => WallpaperImport.CloseAbandonedRenderers(log));

    private void StopLiveWallpaper(bool clearFrame = true)
    {
        var request = liveWallpaperRequest;
        if (request is { CancellationCompletion: null })
        {
            request.CancellationCompletion = request.Cancellation.CancelAsync();
            CrashDiagnostics.WallpaperStage("Stopping");
        }
        if (clearFrame)
        {
            WallpaperScene.Source = null;
            CarouselMotion.Fade(WallpaperScene, 0, animate: false);
        }
    }

    private void UpdateLiveWallpaper()
    {
        if (wallpaperAudioFade is not null) return;
        if (ExitResident || (!startupComplete && !preparingForegroundMedia) || !WallpaperPlaybackVisible ||
            wallpaperGameHandoff || yieldedForAppSwitch)
        {
            StopLiveWallpaper(clearFrame: false);
            return;
        }

        if (liveWallpaperRequest is null && (pendingScene ?? liveWallpaper) is { } scene &&
            !ReferenceEquals(scene, failedLiveScene) &&
            (pendingScene is not null || wallpaperPlayback.VideoFolder is null))
            _ = PlayLiveWallpaper(scene);
    }

    private async Task PlayLiveWallpaper(LiveWallpaperSelection scene)
    {
        var request = new LiveWallpaperRequest();
        using var cancellation = request.Cancellation;
        liveWallpaperRequest = request;
        var token = cancellation.Token;
        var title = request.Title;
        try
        {
            var bounds = Desktop.BackgroundWindowBounds(this);
            if (bounds.IsEmpty) throw new IOException("SteamBoy's wallpaper area is unavailable.");
            var libraries = library.Libraries;
            var fallbackPoster = theme?.Poster;
            await reclaimWallpaperWindows.WaitAsync(token);
            CrashDiagnostics.WallpaperStage($"Preparing {scene.Title}");
            await Task.Run(async () =>
            {
                if (!File.Exists(scene.Project)) throw new IOException("The selected Wallpaper Engine scene is missing.");
                var executable = WallpaperEngineLibrary.FindExecutable(libraries)
                    ?? throw new IOException("Install Wallpaper Engine to play this scene.");
                CrashDiagnostics.WallpaperStage($"Starting Wallpaper Engine for {scene.Title}");
                await WallpaperImport.EnsureRendererRunning(executable, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                var window = IntPtr.Zero;
                try
                {
                    await WallpaperImport.OpenRendererWindow(executable, scene.Project, title, bounds).ConfigureAwait(false);
                    window = await WallpaperImport.FindRendererWindow(title, token).ConfigureAwait(false);
                    CrashDiagnostics.WallpaperStage($"Moving {scene.Title} off the display");
                    await Desktop.PlaceBackgroundWindow(window, bounds, token).ConfigureAwait(false);
                    if (scene.Properties.Count > 0)
                    {
                        CrashDiagnostics.WallpaperStage($"Applying options for {scene.Title}");
                        await WallpaperImport.ApplyProperties(executable, title, scene.Properties, token).ConfigureAwait(false);
                    }
                    var poster = ReadWallpaperImage(scene.Thumbnail) ?? ThemeAssets.Image(fallbackPoster, 1920);
                    CrashDiagnostics.WallpaperStage($"Capturing first frame of {scene.Title}");
                    await CaptureLiveWallpaper(scene, window, bounds, poster, token).ConfigureAwait(false);
                }
                finally { await WallpaperImport.CloseRendererWindow(executable, title, log, window == IntPtr.Zero).ConfigureAwait(false); }
            }, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or COMException or
            TimeoutException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            if (token.IsCancellationRequested) return;
            failedLiveScene = scene;
            CrashDiagnostics.WallpaperStage($"Failed to render {scene.Title}");
            log.Write($"Live wallpaper {scene.Title} failed: {ex}");
            WallpaperStatus.Text = ex.Message;
            if (ReferenceEquals(pendingScene, scene))
            {
                pendingScene = null;
                liveWallpaperRequest = null;
                ChangeWallpaper();
                UpdateWallpaperField();
            }
            else WallpaperScene.Source = null;
        }
        finally
        {
            if (request.CancellationCompletion is { } completion)
            {
                await completion;
                if (ReferenceEquals(liveWallpaperRequest, request))
                {
                    liveWallpaperRequest = null;
                    CrashDiagnostics.WallpaperStage("Stopped");
                    UpdateLiveWallpaper();
                }
            }
            else if (ReferenceEquals(liveWallpaperRequest, request)) liveWallpaperRequest = null;
            request.Closed.TrySetResult();
        }
    }

    private async Task CaptureLiveWallpaper(LiveWallpaperSelection scene, IntPtr window,
        System.Drawing.Rectangle bounds, BitmapSource? poster, CancellationToken token)
    {
        using var capture = new WallpaperWindowCapture(window);
        var deadline = Environment.TickCount64 + 10000;
        var checkPlacement = Environment.TickCount64 + 500;
        var started = false;
        WriteableBitmap? image = null;
        using var cadence = new PeriodicTimer(TimeSpan.FromMilliseconds(1000d / 30));
        while (await cadence.WaitForNextTickAsync(token).ConfigureAwait(false))
        {
            if (!IsWindow(window)) throw new IOException("The Wallpaper Engine scene window closed.");
            // The engine can reposition its window after initialization or a display change.
            if (Environment.TickCount64 >= checkPlacement)
            {
                if (!Desktop.IsBackgroundWindow(window))
                    await Desktop.PlaceBackgroundWindow(window, bounds, token).ConfigureAwait(false);
                checkPlacement = Environment.TickCount64 + 1000;
            }
            if (WallpaperFramesDeferred)
            {
                deadline = Environment.TickCount64 + 10000;
                continue;
            }
            using var frameDeadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            frameDeadline.CancelAfter(TimeSpan.FromSeconds(4));
            WallpaperCaptureFrame? next;
            try { next = await capture.ReadFrame(frameDeadline.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            { throw new TimeoutException("Wallpaper Engine stopped supplying a readable capture frame."); }
            // Off-display renderers can return black frames on some graphics drivers.
            if (next is { } frame && (started || HasVisibleWallpaperContent(frame)))
            {
                // Wait for this upload before reusing the capture buffer. Controller input takes priority.
                await Dispatcher.InvokeAsync(() =>
                {
                    token.ThrowIfCancellationRequested();
                    if (WallpaperFramesDeferred || Desktop.ScreenCaptureShortcutDown()) return;
                    if (!WallpaperWindowCapture.TryPresent(frame, ref image)) return;
                    if (!started)
                    {
                        started = true;
                        CrashDiagnostics.WallpaperStage($"Playing {scene.Title} ({frame.Width} × {frame.Height})");
                        log.Write($"Live wallpaper {scene.Title} supplied its first frame ({frame.Width} × {frame.Height}).");
                        if (Environment.TickCount64 < returnFocusUntil) _ = VerifyWallpaperReturn(returnFocusUntil);
                        StopWallpaperVideo();
                        if (ReferenceEquals(pendingScene, scene))
                        {
                            pendingScene = null;
                            if (wallpaperPlayback.VideoFolder is not null) ClearWallpaperFolder();
                            liveWallpaper = scene;
                            SetWallpaperPoster(poster);
                            WallpaperStatus.Text = "";
                            RememberWallpaper(scene.Project);
                        }
                    }
                    if (WallpaperScene.Source == image) return;
                    var firstVisibleFrame = WallpaperScene.Source is null;
                    if (firstVisibleFrame) CarouselMotion.Fade(WallpaperScene, 0, animate: false);
                    WallpaperScene.Source = image;
                    FrameWallpaper();
                    if (firstVisibleFrame) CarouselMotion.Fade(WallpaperScene, 1, animate: true);
                }, DispatcherPriority.Background, token).Task.ConfigureAwait(false);
                if (started) deadline = Environment.TickCount64 + 10000;
            }
            if (Environment.TickCount64 >= deadline)
                throw new IOException("Windows could not capture frames from the Wallpaper Engine scene.");
        }
    }

    private static bool HasVisibleWallpaperContent(WallpaperCaptureFrame frame)
    {
        for (var y = 2; y < frame.Height; y += 17)
        for (var x = 2; x < frame.Width; x += 19)
        {
            var index = (y * frame.Width + x) * 4;
            if ((frame.Pixels[index] | frame.Pixels[index + 1] | frame.Pixels[index + 2]) != 0) return true;
        }
        return false;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr window);

}
