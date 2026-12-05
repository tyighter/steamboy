using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace FakeSteam.Presentation;

internal static class SteamGridVideoPreview
{
    private const string PreviewPage = "https://steamboy/steamgrid-preview.html";

    internal static async Task<bool> Play(Grid host, Uri source, Func<Task<CoreWebView2Environment>> environment, CancellationToken token)
    {
        var player = new WebView2CompositionControl
        {
            Focusable = false, IsHitTestVisible = false, Margin = new Thickness(0, 0, 0, 3),
            DefaultBackgroundColor = System.Drawing.Color.Transparent
        };
        var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var keep = false;
        var removed = false;
        host.Children.Insert(0, player);
        host.Unloaded += HostUnloaded;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        try
        {
            var browserEnvironment = await environment().WaitAsync(timeout.Token);
            await player.EnsureCoreWebView2Async(browserEnvironment).WaitAsync(timeout.Token);
            var browser = player.CoreWebView2;
            browser.IsMuted = true;
            browser.Settings.AreDefaultContextMenusEnabled = false;
            browser.Settings.AreBrowserAcceleratorKeysEnabled = false;
            browser.Settings.AreDevToolsEnabled = false;
            browser.Settings.IsStatusBarEnabled = false;
            browser.NewWindowRequested += (_, args) => args.Handled = true;
            browser.NavigationStarting += (_, args) => args.Cancel = args.Uri != PreviewPage;
            browser.AddWebResourceRequestedFilter(PreviewPage, CoreWebView2WebResourceContext.Document,
                CoreWebView2WebResourceRequestSourceKinds.Document);
            browser.WebResourceRequested += (_, args) =>
            {
                if (args.Request.Uri != PreviewPage) return;
                args.Response = browserEnvironment.CreateWebResourceResponse(
                    new MemoryStream(Encoding.UTF8.GetBytes(PreviewHtml(source))), 200, "OK", "Content-Type: text/html; charset=utf-8");
            };
            browser.WebMessageReceived += (_, args) =>
            {
                if (args.Source != PreviewPage) return;
                var message = args.TryGetWebMessageAsString();
                if (message is "playing" or "error") ready.TrySetResult(message == "playing");
            };
            browser.Navigate(PreviewPage);
            keep = await ready.Task.WaitAsync(timeout.Token);
            return keep;
        }
        catch (Exception ex) when (ex is OperationCanceledException or InvalidOperationException or COMException or IOException
            or ArgumentException or WebView2RuntimeNotFoundException)
        { return false; }
        finally { if (!keep) Remove(); }

        void HostUnloaded(object sender, RoutedEventArgs args)
        {
            ready.TrySetResult(false);
            Remove();
        }
        void Remove()
        {
            if (removed) return;
            removed = true;
            host.Unloaded -= HostUnloaded;
            host.Children.Remove(player);
            // Let WebView2 finish its event callback before releasing the controller.
            _ = host.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                try { player.Dispose(); }
                catch (Exception ex) when (ex is InvalidOperationException or COMException) { }
            }));
        }
    }

    private static string PreviewHtml(Uri source) => $$"""
        <!doctype html><html><head><meta charset="utf-8">
        <meta http-equiv="Content-Security-Policy" content="default-src 'none'; media-src {{source.GetLeftPart(UriPartial.Authority)}}; script-src 'unsafe-inline'; style-src 'unsafe-inline'">
        <meta name="referrer" content="no-referrer">
        <style>html,body,video{margin:0;width:100%;height:100%;overflow:hidden}video{object-fit:contain;display:block}</style>
        </head><body><video muted autoplay loop playsinline></video>
        <script>
        const video = document.querySelector('video');
        video.addEventListener('playing', () => window.chrome.webview.postMessage('playing'), {once:true});
        video.addEventListener('error', () => window.chrome.webview.postMessage('error'), {once:true});
        video.src = {{JsonSerializer.Serialize(source.AbsoluteUri)}};
        </script></body></html>
        """;
}
