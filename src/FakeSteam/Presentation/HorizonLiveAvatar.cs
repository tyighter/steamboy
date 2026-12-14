using System.Text.Json;
using System.Windows;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace FakeSteam.Presentation;

internal sealed record HorizonAvatarMotion(BitmapSource[] Frames, int IdleCount, double Center, double Feet, double StandingHeight)
{
    internal int IdleWait => ((HorizonLiveAvatar.IdleTicks + IdleCount - 1) / IdleCount) * IdleCount;
    internal int CycleLength => IdleWait + Frames.Length - IdleCount;

    internal int FrameIndex(int tick) => tick < IdleWait ? tick % IdleCount : IdleCount + tick - IdleWait;

    internal int FrameIndexAt(TimeSpan elapsed) =>
        FrameIndex((int)((elapsed.Ticks / HorizonLiveAvatar.FrameTime.Ticks) % CycleLength));
}

internal static class HorizonLiveAvatar
{
    private const string Location = "https://steamboy-avatar.invalid/idle.html";
    // The live surface follows the display refresh rate. The PNG compatibility path targets 30 fps.
    private const int IdleCount = 160, GestureCount = 228, FrameCount = IdleCount + GestureCount;
    internal static readonly TimeSpan FrameTime = TimeSpan.FromSeconds(1d / 30);
    internal static readonly int IdleTicks = (int)(TimeSpan.FromSeconds(24) / FrameTime);

    internal static async Task<HorizonAvatarMotion> Capture(string manifest, string dataPath, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));
        var token = deadline.Token;
        using var browser = new WebView2 { Focusable = false };
        var window = new Window
        {
            Content = browser, Width = 1000, Height = 720,
            Left = SystemParameters.VirtualScreenLeft - 1400,
            Top = SystemParameters.VirtualScreenTop - 1100,
            WindowStartupLocation = WindowStartupLocation.Manual,
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
            ShowActivated = false, ShowInTaskbar = false
        };
        var encodedFrames = new string?[FrameCount];
        var received = 0;
        var result = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var anchor = new double[3];
        try
        {
            window.Show();
            var path = Path.Combine(dataPath, "webview", "avatar-motion");
            var settings = new CoreWebView2EnvironmentOptions("--disable-backgrounding-occluded-windows");
            var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: path, options: settings).WaitAsync(token);
            await browser.EnsureCoreWebView2Async(environment).WaitAsync(token);
            var web = browser.CoreWebView2;
            Configure(web, environment);
            web.WebMessageReceived += (_, args) =>
            {
                if (args.Source != Location || token.IsCancellationRequested || result.Task.IsCompleted) return;
                try
                {
                    var message = args.TryGetWebMessageAsString();
                    if (message == "ready") web.PostWebMessageAsJson(JsonSerializer.Serialize(new
                    {
                        manifest, idleCount = IdleCount, gestureCount = GestureCount, frameTime = FrameTime.TotalMilliseconds
                    }));
                    else if (message.StartsWith("bounds:", StringComparison.Ordinal))
                    {
                        anchor = JsonSerializer.Deserialize<double[]>(message[7..]) ?? [];
                        if (anchor.Length != 3 || anchor.Any(value => !double.IsFinite(value) || value <= 0))
                            throw new IOException("360sona returned invalid animation bounds.");
                    }
                    else if (message.StartsWith("error:", StringComparison.Ordinal))
                        result.TrySetException(new IOException(message[6..]));
                    else if (message.Length <= 4_000_000)
                    {
                        encodedFrames[received++] = message;
                        if (received == FrameCount) result.TrySetResult();
                    }
                    else result.TrySetException(new IOException("An avatar frame exceeded the size limit."));
                }
                catch (Exception ex) when (ex is FormatException or InvalidOperationException or IOException
                    or ArgumentException or NotSupportedException or System.Runtime.InteropServices.COMException)
                { result.TrySetException(ex); }
            };
            web.ProcessFailed += (_, _) => result.TrySetException(new IOException("The 360sona preview process stopped."));
            web.Navigate(Location);
            await result.Task.WaitAsync(token);
            if (anchor[2] <= 0) throw new IOException("360sona did not supply animation bounds.");
            return await Task.Run(() =>
            {
                var frames = new BitmapSource[FrameCount];
                for (var index = 0; index < frames.Length; index++)
                {
                    token.ThrowIfCancellationRequested();
                    using var stream = new MemoryStream(Convert.FromBase64String(encodedFrames[index]!), writable: false);
                    encodedFrames[index] = null;
                    var decoded = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                    // Keep the displayed frame independent of the decoder and its worker dispatcher.
                    var frame = new WriteableBitmap(decoded);
                    frame.Freeze();
                    frames[index] = frame;
                }
                return new HorizonAvatarMotion(frames, IdleCount, anchor[0], anchor[1], anchor[2]);
            }, token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new IOException("The 360sona idle animation timed out.");
        }
        finally
        {
            window.Close();
        }
    }

    internal static string Page => Location;

    internal static void Configure(CoreWebView2 web, CoreWebView2Environment environment)
    {
        web.Settings.AreDevToolsEnabled = false;
        web.Settings.AreDefaultContextMenusEnabled = false;
        web.Settings.AreBrowserAcceleratorKeysEnabled = false;
        web.Settings.IsStatusBarEnabled = false;
        web.NavigationStarting += (_, args) => args.Cancel = args.Uri != Location;
        web.NewWindowRequested += (_, args) => args.Handled = true;
        web.AddWebResourceRequestedFilter(Location, CoreWebView2WebResourceContext.Document,
            CoreWebView2WebResourceRequestSourceKinds.Document);
        web.WebResourceRequested += (_, args) =>
        {
            if (args.Request.Uri != Location) return;
            var stream = typeof(HorizonLiveAvatar).Assembly.GetManifestResourceStream("SteamBoy.HorizonLiveAvatar.html")!;
            args.Response = environment.CreateWebResourceResponse(stream, 200, "OK", "Content-Type: text/html; charset=utf-8");
        };
    }
}

