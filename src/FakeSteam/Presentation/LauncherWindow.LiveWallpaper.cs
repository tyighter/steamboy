using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using FakeSteam.Windows;

namespace FakeSteam.Presentation;

internal sealed record LiveWallpaperSelection(string Project, string Title, string? Thumbnail,
    Dictionary<string, object> Properties);

public partial class LauncherWindow
{
    private LiveWallpaperSelection? liveWallpaper;
    private LiveWallpaperSelection? pendingScene;
    private CancellationTokenSource? liveWallpaperRequest;
    private IntPtr liveWallpaperWindow;

    private void StopLiveWallpaper(bool clearFrame = true)
    {
        var request = liveWallpaperRequest;
        liveWallpaperRequest = null;
        liveWallpaperWindow = IntPtr.Zero;
        request?.Cancel();
        if (clearFrame) WallpaperScene.Source = null;
    }

    private void PlaceLiveWallpaperWindow()
    {
        if (liveWallpaperWindow != IntPtr.Zero && IsVisible && WindowState != WindowState.Minimized &&
            Desktop.BackgroundWindowBounds(this) is { IsEmpty: false } bounds)
            Desktop.PlaceBackgroundWindow(liveWallpaperWindow, bounds);
    }

    private void UpdateLiveWallpaper()
    {
        if (closing.IsCancellationRequested || !IsVisible || WindowState == WindowState.Minimized ||
            detailsOpen || gameMedia.GameSuspended)
        {
            StopLiveWallpaper(clearFrame: false);
            return;
        }

        if (liveWallpaperRequest is null && (pendingScene ?? liveWallpaper) is { } scene &&
            (pendingScene is not null || wallpaperPlayback.VideoFolder is null))
            _ = PlayLiveWallpaper(scene);
    }

    private async Task PlayLiveWallpaper(LiveWallpaperSelection scene)
    {
        using var request = new CancellationTokenSource();
        liveWallpaperRequest = request;
        var token = request.Token;
        var title = "SteamBoy live wallpaper " + Guid.NewGuid().ToString("N")[..10];
        try
        {
            if (!File.Exists(scene.Project)) throw new IOException("The selected Wallpaper Engine scene is missing.");
            var executable = WallpaperEngineLibrary.FindExecutable(library.Libraries)
                ?? throw new IOException("Install Wallpaper Engine to play this scene.");
            await WallpaperImport.EnsureRendererRunning(executable, token);
            token.ThrowIfCancellationRequested();
            var bounds = Desktop.BackgroundWindowBounds(this);
            if (bounds.IsEmpty) throw new IOException("SteamBoy's wallpaper area is unavailable.");
            // Open out of view, then place it below SteamBoy so the compositor keeps updating it.
            var offscreenX = checked((int)SystemParameters.VirtualScreenLeft - 4096);
            WallpaperImport.Command(executable, "-control", "openWallpaper", "-file", scene.Project, "-playInWindow", title,
                "-width", bounds.Width.ToString(CultureInfo.InvariantCulture), "-height", bounds.Height.ToString(CultureInfo.InvariantCulture),
                "-borderless", "true", "-activate", "false",
                "-x", offscreenX.ToString(CultureInfo.InvariantCulture));

            void CloseRenderer() => WallpaperImport.CloseRendererWindow(executable, title, log);
            using var closeOnCancel = token.Register(CloseRenderer);
            try
            {
                var window = await WallpaperImport.FindRendererWindow(title, token);
                token.ThrowIfCancellationRequested();
                liveWallpaperWindow = window;
                PlaceLiveWallpaperWindow();
                if (scene.Properties.Count > 0)
                    await WallpaperImport.ApplyProperties(executable, title, scene.Properties, token);
                using var capture = new WallpaperWindowCapture(window);
                var deadline = Environment.TickCount64 + 10000;
                var started = false;
                using var cadence = new PeriodicTimer(TimeSpan.FromMilliseconds(1000d / 30));
                while (await cadence.WaitForNextTickAsync(token))
                {
                    token.ThrowIfCancellationRequested();
                    if (!IsWindow(window)) throw new IOException("The Wallpaper Engine scene window closed.");
                    var frame = await capture.ReadFrame(token);
                    if (frame is null)
                    {
                        if (!started && Environment.TickCount64 >= deadline)
                            throw new IOException("Windows could not capture frames from the Wallpaper Engine scene.");
                        continue;
                    }
                    if (!started)
                    {
                        started = true;
                        StopWallpaperVideo();
                        if (ReferenceEquals(pendingScene, scene))
                        {
                            pendingScene = null;
                            if (wallpaperPlayback.VideoFolder is not null) ClearWallpaperFolder();
                            liveWallpaper = scene;
                            SetWallpaperPoster(ReadWallpaperImage(scene.Thumbnail) ?? ThemeAssets.Image(theme?.Poster, 1920));
                            WallpaperStatus.Text = "";
                            RememberWallpaper(scene.Project);
                        }
                    }
                    if (WallpaperScene.Source == frame) continue;
                    WallpaperScene.Source = frame;
                    FrameWallpaper();
                }
            }
            finally { if (!token.IsCancellationRequested) CloseRenderer(); }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or COMException or
            TimeoutException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            if (token.IsCancellationRequested) return;
            liveWallpaperWindow = IntPtr.Zero;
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
            if (ReferenceEquals(liveWallpaperRequest, request)) liveWallpaperRequest = null;
        }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr window);
}
