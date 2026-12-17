using System.Text.Json;
using System.Windows;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace FakeSteam.Presentation;

internal sealed record HorizonAvatarMotion(BitmapSource[] Frames, double[] FrameStarts, double Duration,
    double Center, double Feet, double StandingHeight)
{
    internal int FrameIndexAt(TimeSpan elapsed)
    {
        var index = Array.BinarySearch(FrameStarts, elapsed.TotalMilliseconds % Duration);
        return index >= 0 ? index : Math.Max(0, ~index - 1);
    }
}

internal static class HorizonLiveAvatar
{
    private const string Location = "https://steamboy-avatar.invalid/idle.html";
    // The live surface follows the display refresh rate. The PNG compatibility path targets 30 fps.
    private const int CaptureMilliseconds = 40_000, MaxCaptureFrames = 1250;
    private sealed record CaptureTiming(double[] Starts, double Duration);
    internal static readonly TimeSpan FrameTime = TimeSpan.FromSeconds(1d / 30);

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
        string?[] encodedFrames = [];
        var received = 0;
        var encodedSize = 0L;
        var result = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var anchor = new double[3];
        CaptureTiming? timing = null;
        try
        {
            window.Show();
            var path = Path.Combine(dataPath, "webview", "avatar-motion");
            var settings = new CoreWebView2EnvironmentOptions(
                "--disable-backgrounding-occluded-windows --disable-background-timer-throttling");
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
                        manifest, captureTime = CaptureMilliseconds, frameTime = FrameTime.TotalMilliseconds
                    }));
                    else if (message.StartsWith("bounds:", StringComparison.Ordinal))
                    {
                        anchor = JsonSerializer.Deserialize<double[]>(message[7..]) ?? [];
                        if (anchor.Length != 3 || anchor.Any(value => !double.IsFinite(value) || value <= 0))
                            throw new IOException("360sona returned invalid animation bounds.");
                    }
                    else if (message.StartsWith("timing:", StringComparison.Ordinal))
                    {
                        var schedule = JsonSerializer.Deserialize<CaptureTiming>(message[7..]);
                        if (timing is not null || schedule?.Starts is not { Length: >= 2 and <= MaxCaptureFrames } starts ||
                            !double.IsFinite(schedule.Duration) || schedule.Duration > CaptureMilliseconds + 5_000 ||
                            schedule.Duration <= starts[^1] || !double.IsFinite(starts[0]) || starts[0] < 0 ||
                            starts.Skip(1).Where((start, index) => !double.IsFinite(start) || start <= starts[index]).Any())
                            throw new IOException("360sona returned invalid animation timing.");
                        timing = schedule;
                        encodedFrames = new string?[starts.Length];
                    }
                    else if (message.StartsWith("error:", StringComparison.Ordinal))
                        result.TrySetException(new IOException(message[6..]));
                    else if (received < encodedFrames.Length && message.Length <= 4_000_000 &&
                        (encodedSize += message.Length) <= 96_000_000)
                    {
                        encodedFrames[received++] = message;
                        if (received == encodedFrames.Length) result.TrySetResult();
                    }
                    else result.TrySetException(new IOException("An avatar frame exceeded the size limit."));
                }
                catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException or IOException
                    or ArgumentException or NotSupportedException or System.Runtime.InteropServices.COMException)
                { result.TrySetException(ex); }
            };
            web.ProcessFailed += (_, _) => result.TrySetException(new IOException("The 360sona preview process stopped."));
            web.Navigate(Location);
            await result.Task.WaitAsync(token);
            if (anchor[2] <= 0 || timing is null) throw new IOException("360sona did not supply animation bounds and timing.");
            return await Task.Run(() =>
            {
                var frames = new BitmapSource[encodedFrames.Length];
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
                return new HorizonAvatarMotion(frames, timing.Starts, timing.Duration, anchor[0], anchor[1], anchor[2]);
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

