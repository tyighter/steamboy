using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media.Imaging;

namespace FakeSteam.Presentation;

internal sealed partial class GameMedia
{
    private readonly SemaphoreSlim thumbnailDownloads = new(4);

    internal async Task<string?> Screenshot(Game game, string? account, uint? appId, CancellationToken token)
    {
        settings.Games.TryGetValue(game.Key, out var edit);
        var tried = new HashSet<Uri>();
        var available = LocalMedia(game, edit, account).Concat(LaunchBox.Get(game)?.Media ?? []);
        if (await FirstAvailable(available).ConfigureAwait(false) is { } cached) return cached;
        var media = await Read(game, account, appId, token).ConfigureAwait(false);
        return await FirstAvailable(media.Items).ConfigureAwait(false);

        async Task<string?> FirstAvailable(IEnumerable<MediaItem> candidates)
        {
            foreach (var item in candidates.Where(item => !item.IsTrailer && tried.Add(item.Source)).Take(4))
            {
                if (await ResolveScreenshot(item.Source, token).ConfigureAwait(false) is { } full) return full;
                if (item.Thumbnail is { } thumb && thumb != item.Source &&
                    await ResolveScreenshot(thumb, token).ConfigureAwait(false) is { } thumbnail) return thumbnail;
            }
            return null;
        }
    }

    internal Task<BitmapSource?> GalleryImage(MediaItem item, bool thumbnail, CancellationToken token) =>
        Task.Run(async () =>
        {
            if (thumbnail) await thumbnailDownloads.WaitAsync(token).ConfigureAwait(false);
            try
            {
                var preferred = thumbnail || item.IsTrailer ? item.Thumbnail : item.Source;
                var fallback = item.IsTrailer ? null : thumbnail ? item.Source : item.Thumbnail;
                var width = thumbnail ? 288 : 2048;
                var image = await Decode(preferred, width).ConfigureAwait(false);
                return image ?? (preferred != fallback ? await Decode(fallback, width).ConfigureAwait(false) : null);
            }
            finally { if (thumbnail) thumbnailDownloads.Release(); }

            async Task<BitmapSource?> Decode(Uri? uri, int width)
            {
                if (uri is null) return null;
                var path = uri.IsFile ? uri.LocalPath : await ResolveScreenshot(uri, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                return ThemeAssets.Image(path, width);
            }
        }, token);

    internal async Task<string?> ResolveScreenshot(Uri uri, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (uri.IsFile) return ThemeAssets.Image(uri.LocalPath, 64) is null ? null : uri.LocalPath;
        if (uri.Scheme != Uri.UriSchemeHttps) return null;
        const int limit = 16 * 1024 * 1024;
        var directory = Path.Combine(settings.BaseDirectory, "image-cache", "screenshots");
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(uri.AbsoluteUri)));
        var file = Path.Combine(directory, hash + ".jpg");
        var partial = file + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            if (ThemeAssets.Image(file, 64) is not null) return file;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            using var response = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > limit) throw new IOException("Screenshot exceeds size limit.");
            Directory.CreateDirectory(directory);
            await using (var source = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false))
            await using (var target = File.Create(partial))
            {
                var buffer = new byte[32768];
                long total = 0;
                while (true)
                {
                    var count = await source.ReadAsync(buffer, timeout.Token).ConfigureAwait(false);
                    if (count == 0) break;
                    if ((total += count) > limit) throw new IOException("Screenshot exceeds size limit.");
                    await target.WriteAsync(buffer.AsMemory(0, count), timeout.Token).ConfigureAwait(false);
                }
            }
            token.ThrowIfCancellationRequested();
            if (ThemeAssets.Image(partial, 64) is null) throw new IOException("The server returned an unreadable image.");
            File.Move(partial, file, overwrite: true);
            return file;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        { log.Write($"Screenshot download timed out ({uri.Host})."); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException or NotSupportedException)
        { log.Write($"Screenshot could not load ({uri.Host}): {ex.Message}"); }
        finally { Delete(partial); }
        return null;
    }
}
