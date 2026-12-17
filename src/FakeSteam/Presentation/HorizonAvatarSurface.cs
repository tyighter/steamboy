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
    private readonly double stageWidth;
    private bool ready;
    private bool revealed;

    internal HorizonAvatarSurface(double stageWidth = SurfaceWidth)
    {
        this.stageWidth = stageWidth;
        Width = stageWidth;
        Height = SurfaceHeight;
        DefaultBackgroundColor = System.Drawing.Color.Transparent;
        IsHitTestVisible = Focusable = false;
        ((UIElement)this).Opacity = .001;
    }

    internal void SizeForStage(double scale)
    {
        if (Math.Abs(ZoomFactor - scale) < .001) return;
        Width = stageWidth * scale;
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
            {
                web.PostWebMessageAsJson(JsonSerializer.Serialize(new
                    { live = true, manifest, standingHeight, centerX = stageWidth / 2, footY = FootY }));
            }
            else if (message == "live")
                result.TrySetResult();
            else if (message.StartsWith("error:", StringComparison.Ordinal))
                Fail();
        };
        web.ProcessFailed += (_, _) => { if (!token.IsCancellationRequested) Fail(); };
        web.Navigate(HorizonLiveAvatar.Page);
        await result.Task.WaitAsync(TimeSpan.FromSeconds(24), token);
        ready = true;

        void Fail()
        {
            if (!result.TrySetException(new IOException("360sona live rendering ended."))) onFailure();
        }
    }

    internal void SetRevealed(bool visible)
    {
        visible &= ready;
        if (revealed == visible) return;
        revealed = visible;
        CarouselMotion.Fade(this, visible ? 1 : .001, animate: visible);
        Visibility = visible || !ready ? Visibility.Visible : Visibility.Hidden;
    }
}
