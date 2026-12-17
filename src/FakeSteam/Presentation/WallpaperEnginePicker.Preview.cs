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
    private InstalledWallpaper? pendingWallpaperPreview;
    private MediaElement? wallpaperPreviewMovie;
    private CancellationTokenSource? wallpaperGifRequest;
    private bool wallpaperGifShowing;
    private static readonly SemaphoreSlim wallpaperImageDecoder = new(1);
    private static readonly BoundedCache<(string Path, int Width, long Stamp), BitmapSource?> wallpaperImages =
        new(96, 32 * 1024 * 1024);
    private CancellationTokenSource? wallpaperTiles;
    private CancellationTokenSource? wallpaperPoster;

    private void LoadWallpaperTiles(Tile[] tiles)
    {
        wallpaperTiles?.Cancel();
        if (tiles.Length == 0) return;
        var request = wallpaperTiles = new CancellationTokenSource();
        _ = LoadWallpaperImages(tiles, request, poster: false);
    }

    private void LoadWallpaperPoster(Tile? tile)
    {
        wallpaperPoster?.Cancel();
        Preview.Source = tile?.Image;
        if (tile?.Wallpaper.Thumbnail is null) return;
        var request = wallpaperPoster = new CancellationTokenSource();
        _ = LoadWallpaperImages([tile], request, poster: true);
    }

    private void CancelWallpaperImages()
    {
        wallpaperTiles?.Cancel();
        wallpaperPoster?.Cancel();
    }

    private async Task LoadWallpaperImages(Tile[] tiles, CancellationTokenSource request, bool poster)
    {
        var token = request.Token;
        try
        {
            foreach (var tile in tiles)
            {
                if (tile.Wallpaper.Thumbnail is not { } path) continue;
                await wallpaperImageDecoder.WaitAsync(token).ConfigureAwait(false);
                BitmapSource? image;
                try { image = await Task.Run(() => CachedWallpaperThumbnail(path, poster ? 900 : 400), token).ConfigureAwait(false); }
                finally { wallpaperImageDecoder.Release(); }
                await Dispatcher.InvokeAsync(() =>
                {
                    if (poster)
                    {
                        if (!wallpaperGifShowing) Preview.Source = image ?? tile.Image;
                    }
                    else
                    {
                        tile.SetImage(image);
                        if (ReferenceEquals(Wallpapers.SelectedItem, tile) && Preview.Source is null)
                            Preview.Source = image;
                    }
                }, DispatcherPriority.Background, token).Task.ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            try
            {
                await Dispatcher.InvokeAsync(() =>
                {
                    if (ReferenceEquals(wallpaperPoster, request)) wallpaperPoster = null;
                    if (ReferenceEquals(wallpaperTiles, request)) wallpaperTiles = null;
                }, DispatcherPriority.Background).Task.ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (Dispatcher.HasShutdownStarted) { }
            finally { request.Dispose(); }
        }
    }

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
        if ((item.AnimatedPreview ?? item.Video) is { } path)
            StartPreview(path, item.Video == path ? null : item.Video);
    }

    private void StartPreview(string path, string? fallback)
    {
        if (Path.GetExtension(path).Equals(".gif", StringComparison.OrdinalIgnoreCase))
        {
            var request = wallpaperGifRequest = new CancellationTokenSource();
            _ = PlayWallpaperGif(path, fallback, request);
            return;
        }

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
            if (fallback is not null) StartPreview(fallback, fallback: null);
        };
        PreviewStage.Children.Add(movie);
        movie.Play();
    }

    private async Task PlayWallpaperGif(string path, string? fallback, CancellationTokenSource request)
    {
        var token = request.Token;
        try
        {
            await Task.Run(async () =>
            {
                using var gif = System.Drawing.Image.FromFile(path);
                var frameCount = gif.GetFrameCount(FrameDimension.Time);
                if (frameCount <= 1) return;
                var delays = gif.PropertyIdList.Contains(0x5100) ? gif.GetPropertyItem(0x5100)?.Value : null;
                for (var frame = 0; ; frame = (frame + 1) % frameCount)
                {
                    token.ThrowIfCancellationRequested();
                    gif.SelectActiveFrame(FrameDimension.Time, frame);
                    var image = WallpaperGifFrame(gif, 640);
                    await Dispatcher.InvokeAsync(() =>
                    {
                        wallpaperGifShowing = true;
                        Preview.Source = image;
                    }, DispatcherPriority.Background, token).Task.ConfigureAwait(false);
                    var delay = delays is not null && delays.Length >= (frame + 1) * 4 ? BitConverter.ToInt32(delays, frame * 4) : 10;
                    await Task.Delay(TimeSpan.FromMilliseconds(delay <= 1 ? 100 : delay * 10d), token).ConfigureAwait(false);
                }
            }, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or ExternalException)
        {
            log.Write($"Could not animate wallpaper preview: {ex.Message}");
        }
        finally
        {
            if (ReferenceEquals(wallpaperGifRequest, request))
            {
                wallpaperGifRequest = null;
                wallpaperGifShowing = false;
                if (fallback is not null && !token.IsCancellationRequested) StartPreview(fallback, fallback: null);
            }
            request.Dispose();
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

    private static BitmapSource? CachedWallpaperThumbnail(string path, int width)
    {
        long stamp;
        try { stamp = File.GetLastWriteTimeUtc(path).Ticks; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        var key = (path, width, stamp);
        var image = wallpaperImages.GetOrAdd(key, key => WallpaperThumbnail(key.Path, key.Width));
        if (image is not null) wallpaperImages.SetCost(key, image, (long)image.PixelWidth * image.PixelHeight * 4);
        else wallpaperImages.Remove(key, null);
        return image;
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

    private void StopWallpaperPreview()
    {
        wallpaperPreviewTimer.Stop();
        pendingWallpaperPreview = null;
        var gif = wallpaperGifRequest;
        wallpaperGifRequest = null;
        wallpaperGifShowing = false;
        gif?.Cancel();
        if (wallpaperPreviewMovie is not { } movie) return;
        wallpaperPreviewMovie = null;
        movie.Close();
        PreviewStage.Children.Remove(movie);
    }

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr handle);
}
