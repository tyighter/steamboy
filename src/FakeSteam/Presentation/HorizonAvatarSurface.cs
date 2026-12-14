using System.Text.Json;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace FakeSteam.Presentation;

internal sealed class HorizonAvatarSurface : WebView2CompositionControl
{
    internal const double FootY = 455;
    internal const double SurfaceWidth = 920;
    internal const double SurfaceHeight = FootY + 128;
    private bool playing;
    private bool ready;

    internal HorizonAvatarSurface()
    {
        Width = SurfaceWidth;
        Height = SurfaceHeight;
        DefaultBackgroundColor = System.Drawing.Color.Transparent;
        IsHitTestVisible = Focusable = false;
        ((UIElement)this).Opacity = .001;
    }

    internal void SizeForStage(double scale)
    {
        if (Math.Abs(ZoomFactor - scale) < .001) return;
        Width = SurfaceWidth * scale;
        Height = SurfaceHeight * scale;
        ZoomFactor = scale;
    }

    internal async Task Start(string manifest, double standingHeight, string profile, CancellationToken token, Action onFailure)
    {
        var environment = await CoreWebView2Environment.CreateAsync(
            userDataFolder: Path.Combine(profile, "webview", "avatar-live")).WaitAsync(token);
        await EnsureCoreWebView2Async(environment).WaitAsync(token);
        var web = CoreWebView2;
        HorizonLiveAvatar.Configure(web, environment);
        var result = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        web.WebMessageReceived += (_, args) =>
        {
            if (token.IsCancellationRequested || args.Source != HorizonLiveAvatar.Page) return;
            var message = args.TryGetWebMessageAsString();
            if (message == "ready")
                web.PostWebMessageAsJson(JsonSerializer.Serialize(new { live = true, manifest, standingHeight, footY = FootY, playing }));
            else if (message == "live")
                result.TrySetResult();
            else if (message.StartsWith("error:", StringComparison.Ordinal))
                Fail();
        };
        web.ProcessFailed += (_, _) => { if (!token.IsCancellationRequested) Fail(); };
        web.Navigate(HorizonLiveAvatar.Page);
        await result.Task.WaitAsync(TimeSpan.FromSeconds(24), token);
        ready = true;
        ((UIElement)this).Opacity = 1;
        Visibility = playing ? Visibility.Visible : Visibility.Hidden;
        web.PostWebMessageAsJson(JsonSerializer.Serialize(new { playing }));

        void Fail()
        {
            if (!result.TrySetException(new IOException("360sona live rendering ended."))) onFailure();
        }
    }

    internal void SetPlaying(bool active)
    {
        if (playing == active) return;
        playing = active;
        if (!ready) return;
        Visibility = active ? Visibility.Visible : Visibility.Hidden;
        CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(new { playing }));
    }
}
