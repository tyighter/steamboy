using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private sealed record WebPlayback(IWebView2 Player, Border Frame);
    private WebPlayback? previewWeb;
    private WebPlayback? detailsWeb;
    private Task<CoreWebView2Environment>? mediaBrowserEnvironment;
    private bool detailCompositionUnavailable;
    private bool galleryLinkFallback;
    private readonly HashSet<string> blockedYouTube = new(StringComparer.Ordinal);
    private const string PlayerOrigin = "https://fakesteam.local";
    private const string TrailerPickerOrigin = "https://steamboy";
    private const double YouTubeMinimumSize = 200;

    internal async Task<CoreWebView2Environment> PrepareVideoBrowser()
    {
        if (mediaBrowserEnvironment is null || mediaBrowserEnvironment.IsFaulted)
            mediaBrowserEnvironment = CreateVideoBrowser(settings);
        return await mediaBrowserEnvironment;
    }

    internal static Task<CoreWebView2Environment> CreateVideoBrowser(Settings settings) => CoreWebView2Environment.CreateAsync(
        userDataFolder: Path.Combine(settings.BaseDirectory, "video-browser"),
        options: new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required"));

    internal static string? YouTubeId(Uri uri)
    {
        string? id = null;
        if (uri.Host == "youtu.be") id = uri.AbsolutePath.Trim('/');
        else if (uri.Host is "youtube.com" or "www.youtube.com" or "m.youtube.com")
        {
            var path = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (path.Length == 2 && path[0] is "embed" or "shorts" or "v")
                id = path[1];
            else if (uri.AbsolutePath == "/watch")
                id = uri.Query.TrimStart('?').Split('&').FirstOrDefault(part => part.StartsWith("v="))?[2..];
        }
        return id is not null && Regex.IsMatch(id, @"\A[A-Za-z0-9_-]{11}\z") ? id : null;
    }

    private async Task<bool> OpenYouTubePreview(WebView2CompositionControl player, Uri video, CancellationToken token,
        Action<string> reportError)
    {
        if (YouTubeId(video) is not { } id) return false;
        var location = TrailerPickerOrigin + "/trailer-preview.html";
        var loaded = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var environment = await PrepareVideoBrowser().WaitAsync(token);
        await player.EnsureCoreWebView2Async(environment).WaitAsync(token);
        token.ThrowIfCancellationRequested();
        var browser = player.CoreWebView2;
        browser.Settings.AreDevToolsEnabled = false;
        browser.Settings.AreBrowserAcceleratorKeysEnabled = false;
        browser.Settings.IsStatusBarEnabled = false;
        browser.NewWindowRequested += (_, args) => args.Handled = true;
        browser.NavigationStarting += (_, args) =>
        {
            args.Cancel = args.Uri != location;
        };
        browser.AddWebResourceRequestedFilter(location, CoreWebView2WebResourceContext.Document,
            CoreWebView2WebResourceRequestSourceKinds.Document);
        browser.WebResourceRequested += (_, args) =>
        {
            if (args.Request.Uri != location) return;
            args.Response = environment.CreateWebResourceResponse(
                new MemoryStream(Encoding.UTF8.GetBytes(TrailerPreviewHtml(id))), 200, "OK",
                "Content-Type: text/html; charset=utf-8\r\nReferrer-Policy: strict-origin-when-cross-origin");
        };
        browser.WebMessageReceived += (_, args) =>
        {
            if (token.IsCancellationRequested || args.Source != location) return;
            var message = args.TryGetWebMessageAsString();
            if (message.StartsWith("error ", StringComparison.Ordinal)) reportError(message[6..]);
        };
        browser.NavigationCompleted += (_, args) => loaded.TrySetResult(args.IsSuccess);
        browser.Navigate(location);
        return await loaded.Task.WaitAsync(TimeSpan.FromSeconds(20), token);
    }

    private static string TrailerPreviewHtml(string id) => $$"""
        <!doctype html><html><head><meta charset="utf-8">
        <meta name="referrer" content="strict-origin-when-cross-origin">
        <style>html,body,iframe{box-sizing:border-box;width:100%;height:100%;margin:0;border:0;background:#111}</style>
        </head><body>
        <iframe id="player" title="YouTube trailer" allow="autoplay; encrypted-media; picture-in-picture"
            referrerpolicy="strict-origin-when-cross-origin"
            src="https://www.youtube.com/embed/{{id}}?autoplay=1&amp;controls=1&amp;cc_load_policy=0&amp;playsinline=1&amp;fs=0&amp;enablejsapi=1&amp;origin={{Uri.EscapeDataString(TrailerPickerOrigin)}}"></iframe>
        <script>
        let player;
        function onYouTubeIframeAPIReady() {
            player = new YT.Player('player', {
                events: {
                    onReady: event => event.target.setOption('captions', 'track', {}),
                    onError: event => window.chrome.webview.postMessage('error ' + event.data)
                }
            });
        }
        </script>
        <script src="https://www.youtube.com/iframe_api"></script>
        </body></html>
        """;

    private async Task<bool> ShowYouTube(string id, bool preview, CancellationToken token, Task? playbackRequested = null)
    {
        if (token.IsCancellationRequested || blockedYouTube.Contains(id)) return false;
        // Inline detail videos need to compose beneath the title, like screenshots and local trailers.
        var composited = !preview && !detailCompositionUnavailable;
        FrameworkElement view = composited ? new WebView2CompositionControl() : new WebView2();
        view.Focusable = false;
        view.IsHitTestVisible = !preview;
        var player = (IWebView2)view;
        player.DefaultBackgroundColor = System.Drawing.Color.Transparent;
        var frame = new Border { Child = view, Opacity = 0,
            RenderTransform = new TranslateTransform(0, -10000) };
        var playback = new WebPlayback(player, frame);
        var cued = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (preview)
        {
            var bounds = SelectedCoverBounds();
            if (bounds.IsEmpty) bounds = new Rect(0, 0, 0, YouTubeMinimumSize);
            PositionPreview(frame, PreviewTargetCover(bounds), 16.0 / 9, YouTubeMinimumSize);
            previewWeb = playback;
            HoverLayer.Children.Add(frame);
        }
        else
        {
            detailsWeb = playback;
            GalleryStage.Children.Add(frame);
            SizeMediaViewer(animate: false);
        }

        try
        {
            var environment = await PrepareVideoBrowser().WaitAsync(token);
            try { await player.EnsureCoreWebView2Async(environment).WaitAsync(token); }
            catch (Exception ex) when (composited && Current() && ex is
                (InvalidOperationException or NotSupportedException or System.Runtime.InteropServices.COMException))
            {
                log.Write($"Composited video is unavailable. Using the standard browser player: {ex.Message}");
                detailCompositionUnavailable = true;
                CloseWebPlayer(ref detailsWeb, GalleryStage);
                return await ShowYouTube(id, false, token, playbackRequested);
            }
            if (!Current()) return false;
            var browser = player.CoreWebView2;
            browser.Settings.AreDefaultContextMenusEnabled = false;
            browser.Settings.AreDevToolsEnabled = false;
            browser.Settings.AreBrowserAcceleratorKeysEnabled = false;
            browser.Settings.IsStatusBarEnabled = false;
            browser.IsMuted = preview || detailFocus != DetailFocus.Media;
            var location = PlayerOrigin + "/player.html";
            browser.NewWindowRequested += (_, args) => args.Handled = true;
            browser.NavigationStarting += (_, args) => args.Cancel = !string.Equals(args.Uri, location, StringComparison.Ordinal);
            browser.AddWebResourceRequestedFilter(location, CoreWebView2WebResourceContext.Document,
                CoreWebView2WebResourceRequestSourceKinds.Document);
            browser.WebResourceRequested += (_, args) =>
            {
                if (args.Request.Uri == location)
                    args.Response = environment.CreateWebResourceResponse(
                        new MemoryStream(Encoding.UTF8.GetBytes(PlayerHtml(id, preview, playbackRequested is not null))), 200, "OK",
                        "Content-Type: text/html; charset=utf-8");
            };
            browser.WebMessageReceived += (_, args) =>
            {
                if (!Current() || args.Source != location) return;
                var message = args.TryGetWebMessageAsString();
                if (message.StartsWith("error", StringComparison.Ordinal))
                {
                    log.Write($"YouTube player {id}: {message}");
                    if (message is "error 100" or "error 101" or "error 150") blockedYouTube.Add(id);
                    Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Failed));
                    return;
                }
                switch (message)
                {
                    case "cued":
                        cued.TrySetResult(true);
                        break;
                    case "playing":
                        if (preview && frame.Opacity == 0)
                        {
                            var bounds = SelectedCoverBounds();
                            if (bounds.IsEmpty)
                            {
                                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Failed));
                                break;
                            }
                            PositionPreview(frame, PreviewTargetCover(bounds), 16.0 / 9, YouTubeMinimumSize);
                            WidenPreview(frame, bounds, YouTubeMinimumSize);
                        }
                        else if (!preview)
                        {
                            frame.RenderTransform = Transform.Identity;
                            frame.Opacity = 1;
                            MediaCaption.Text = gallery[galleryIndex].Title;
                        }
                        started.TrySetResult(Current());
                        break;
                    case "ended":
                        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                        {
                            if (!Current()) return;
                            if (preview) ClosePreviewWeb();
                            else StopGalleryMovie();
                        }));
                        break;
                }
            };
            browser.Navigate(location);
            if (playbackRequested is not null)
            {
                if (!await cued.Task.WaitAsync(TimeSpan.FromSeconds(15), token)) return false;
                await playbackRequested.WaitAsync(token);
                if (!Current()) return false;
                if (preview && (!IsActive || SelectedCoverBounds().IsEmpty)) { Failed(); return false; }
                browser.PostWebMessageAsString("play");
            }
            return await started.Task.WaitAsync(TimeSpan.FromSeconds(12), token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or IOException or
            System.Runtime.InteropServices.COMException or DllNotFoundException or TimeoutException)
        {
            log.Write($"Linked video could not open: {ex}");
            Failed();
        }
        return false;

        bool Current() => !token.IsCancellationRequested &&
            (preview ? previewWeb == playback : detailsWeb == playback);

        void Failed()
        {
            cued.TrySetResult(false);
            started.TrySetResult(false);
            if (!Current()) return;
            if (preview) ClosePreviewWeb();
            else if (!trailerPlaying) CloseWebPlayer(ref detailsWeb, GalleryStage);
            else _ = RecoverGalleryVideo();
        }
    }

    private void ClosePreviewWeb(bool animate = true)
    {
        if (previewWeb is not { } playback) return;
        previewWeb = null;
        if (homePreview?.Frame == playback.Frame)
            playback.Player.CoreWebView2?.PostWebMessageAsString("pause");
        CloseHomePreview(playback.Frame, () =>
        {
            HoverLayer.Children.Remove(playback.Frame);
            DisposeTrailerBrowser(playback);
        }, animate);
    }

    private static string PlayerHtml(string id, bool preview, bool preload) => $$"""
        <!doctype html><html><head><meta charset="utf-8"><meta name="referrer" content="strict-origin-when-cross-origin">
        <style>html,body,#video{width:100%;height:100%;margin:0;overflow:hidden;background:#101923}</style></head>
        <body><div id="video"></div><script>
        const notify = value => window.chrome.webview.postMessage(value);
        let player;
        window.chrome.webview.addEventListener('message', event => {
            if (event.data === 'play') player.playVideo();
            if (event.data === 'pause') player.pauseVideo();
        });
        function onYouTubeIframeAPIReady() {
            player = new YT.Player('video', {
                videoId: '{{id}}',
                playerVars: { autoplay: {{(preload ? "0" : "1")}}, controls: {{(preview ? "0" : "1")}}, cc_load_policy: 0, fs: 0, playsinline: 1, origin: '{{PlayerOrigin}}' },
                events: {
                    onReady: event => {
                        event.target.setOption('captions', 'track', {});
                        {{(preview ? "event.target.mute();" : "")}}
                        {{(preload ? $"event.target.cueVideoById('{id}');" : "event.target.playVideo();")}}
                    },
                    onStateChange: event => {
                        if (event.data === YT.PlayerState.CUED) notify('cued');
                        if (event.data === YT.PlayerState.PLAYING) notify('playing');
                        if (event.data === YT.PlayerState.ENDED) notify('ended');
                    },
                    onError: event => notify('error ' + event.data),
                    onAutoplayBlocked: () => notify('error autoplay blocked')
                }
            });
        }
        </script><script src="https://www.youtube.com/iframe_api" onerror="notify('error')"></script></body></html>
        """;

    private void CloseWebPlayer(ref WebPlayback? field, Panel host)
    {
        var player = field;
        field = null;
        if (player is null) return;
        host.Children.Remove(player.Frame);
        DisposeTrailerBrowser(player);
    }

    private void DisposeTrailerBrowser(WebPlayback playback)
    {
        // Closing the controller can synchronously enter WebView2. Let its callbacks finish first.
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            ContinueArtworkWatch("closing the trailer browser");
            try { playback.Player.Dispose(); }
            catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
            { log.Write($"Trailer browser close failed: {ex.Message}"); }
        }));
    }
}
