using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace FakeSteam.Presentation;

public partial class WallpaperEnginePicker
{
    private readonly DispatcherTimer wallpaperPreviewTimer = new() { Interval = TimeSpan.FromMilliseconds(180) };
    private readonly DispatcherTimer wallpaperGifTimer = new();
    private InstalledWallpaper? pendingWallpaperPreview;
    private MediaElement? wallpaperPreviewMovie;
    private System.Drawing.Image? wallpaperPreviewGif;

    private void QueueWallpaperPreview(InstalledWallpaper? item)
    {
        StopWallpaperPreview();
        if (item is null || importing || (item.AnimatedPreview ?? item.Video) is null) return;
        pendingWallpaperPreview = item;
        wallpaperPreviewTimer.Start();
    }

    private void StartWallpaperPreview(object? sender, EventArgs e)
    {
        wallpaperPreviewTimer.Stop();
        var item = pendingWallpaperPreview;
        pendingWallpaperPreview = null;
        if (item is null) return;
        if (item.AnimatedPreview is { } animation && TryWallpaperPreview(animation, item.Video)) return;
        if (item.Video is { } video && video != item.AnimatedPreview) TryWallpaperPreview(video, fallback: null);
    }

    private bool TryWallpaperPreview(string path, string? fallback)
    {
        if (!File.Exists(path)) return false;
        if (Path.GetExtension(path).Equals(".gif", StringComparison.OrdinalIgnoreCase))
            return StartWallpaperGif(path);

        var movie = new MediaElement
        {
            LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Close,
            IsMuted = true, Volume = 0, Stretch = Stretch.Uniform, Source = new Uri(path), Opacity = 0
        };
        wallpaperPreviewMovie = movie;
        movie.MediaOpened += (_, _) => { if (wallpaperPreviewMovie == movie) movie.Opacity = 1; };
        movie.MediaEnded += (_, _) =>
        {
            if (wallpaperPreviewMovie != movie) return;
            movie.Position = TimeSpan.Zero;
            movie.Play();
        };
        movie.MediaFailed += (_, _) =>
        {
            if (wallpaperPreviewMovie != movie) return;
            StopWallpaperPreview();
            if (fallback is not null && fallback != path) TryWallpaperPreview(fallback, fallback: null);
        };
        PreviewStage.Children.Add(movie);
        movie.Play();
        return true;
    }

    private bool StartWallpaperGif(string path)
    {
        try
        {
            var gif = wallpaperPreviewGif = System.Drawing.Image.FromFile(path);
            var frameCount = gif.GetFrameCount(FrameDimension.Time);
            if (frameCount <= 1) { StopWallpaperPreview(); return false; }
            var delays = gif.PropertyIdList.Contains(0x5100) ? gif.GetPropertyItem(0x5100)?.Value : null;
            var frame = 0;
            void DrawFrame()
            {
                gif.SelectActiveFrame(FrameDimension.Time, frame);
                Preview.Source = WallpaperGifFrame(gif, 640);

                var delay = delays is not null && delays.Length >= (frame + 1) * 4 ? BitConverter.ToInt32(delays, frame * 4) : 10;
                wallpaperGifTimer.Interval = TimeSpan.FromMilliseconds(delay <= 1 ? 100 : delay * 10d);
                frame = (frame + 1) % frameCount;
            }

            DrawFrame();
            wallpaperGifTick = (_, _) =>
            {
                try { DrawFrame(); }
                catch (ExternalException) { StopWallpaperPreview(); }
            };
            wallpaperGifTimer.Tick += wallpaperGifTick;
            wallpaperGifTimer.Start();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or ExternalException)
        {
            StopWallpaperPreview();
            log.Write($"Could not animate wallpaper preview: {ex.Message}");
            return false;
        }
    }

    private static BitmapSource? WallpaperThumbnail(string? path, int size)
    {
        if (!string.Equals(Path.GetExtension(path), ".gif", StringComparison.OrdinalIgnoreCase))
            return ThemeAssets.Image(path, size);

        try
        {
            using var gif = System.Drawing.Image.FromFile(path!);
            var count = Math.Min(gif.GetFrameCount(FrameDimension.Time), 24);
            for (var frame = 0; frame < count; frame++)
            {
                gif.SelectActiveFrame(FrameDimension.Time, frame);
                if (count == 1 || HasVisibleGifContent(gif)) return WallpaperGifFrame(gif, size);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or ExternalException) { }
        return ThemeAssets.Image(path, size);
    }

    private static bool HasVisibleGifContent(System.Drawing.Image gif)
    {
        using var sample = new System.Drawing.Bitmap(gif, 12, 12);
        var visiblePixels = 0;
        for (var y = 0; y < sample.Height; y++)
        for (var x = 0; x < sample.Width; x++)
        {
            var pixel = sample.GetPixel(x, y);
            if (pixel.A > 16 && Math.Max(pixel.R, Math.Max(pixel.G, pixel.B)) > 18 && ++visiblePixels >= 4)
                return true;
        }
        return false;
    }

    private static BitmapSource WallpaperGifFrame(System.Drawing.Image gif, int size)
    {
        var scale = Math.Min(1d, (double)size / Math.Max(gif.Width, gif.Height));
        using var bitmap = new System.Drawing.Bitmap(gif,
            Math.Max(1, (int)(gif.Width * scale)), Math.Max(1, (int)(gif.Height * scale)));
        var handle = bitmap.GetHbitmap(System.Drawing.Color.Black);
        try
        {
            var frame = Imaging.CreateBitmapSourceFromHBitmap(handle, IntPtr.Zero, Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            frame.Freeze();
            return frame;
        }
        finally { DeleteObject(handle); }
    }

    private EventHandler? wallpaperGifTick;

    private void StopWallpaperPreview()
    {
        wallpaperPreviewTimer.Stop();
        pendingWallpaperPreview = null;
        wallpaperGifTimer.Stop();
        if (wallpaperGifTick is { } tick) wallpaperGifTimer.Tick -= tick;
        wallpaperGifTick = null;
        wallpaperPreviewGif?.Dispose();
        wallpaperPreviewGif = null;
        if (wallpaperPreviewMovie is not { } movie) return;
        wallpaperPreviewMovie = null;
        movie.Close();
        PreviewStage.Children.Remove(movie);
    }

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr handle);
}
