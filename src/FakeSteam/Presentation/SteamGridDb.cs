using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Media.Imaging;

namespace FakeSteam.Presentation;

internal sealed class SteamGridDb(string key, HttpClient? transport = null)
{
    internal const string KeyPage = "https://www.steamgriddb.com/profile/preferences/api";
    internal const int PageSize = 8;
    internal const int MaxImageBytes = 32 * 1024 * 1024;
    internal const int MaxWebPBytes = 64 * 1024 * 1024;
    private const string Api = "https://www.steamgriddb.com/api/v2/";
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false });
    private static readonly SemaphoreSlim ThumbnailSlots = new(4);
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true, PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    internal sealed record Match(int Id, string Name, long? ReleaseDate);
    internal sealed record Artist(string Name);
    internal sealed record Cover(string Url, string? Thumb, int Width, int Height, Artist? Author)
    {
        internal bool MayAnimate => Uri.TryCreate(Url, UriKind.Absolute, out var uri) &&
            uri.AbsolutePath.EndsWith(".webp", StringComparison.OrdinalIgnoreCase);
        internal Uri? VideoThumbnail => IsImageUrl(Thumb) && Uri.TryCreate(Thumb, UriKind.Absolute, out var uri) &&
            uri.AbsolutePath.EndsWith(".webm", StringComparison.OrdinalIgnoreCase) ? uri : null;
    }
    internal sealed record Artwork(byte[] Bytes, string Format, BitmapSource Preview);
    internal sealed class InvalidKeyException() : IOException("SteamGridDB rejected the API key. Choose API key to replace it.");
    private sealed record Response<T>(bool Success, T? Data);

    internal Task<Match[]> Search(string title, CancellationToken token) =>
        Get<Match>($"search/autocomplete/{Uri.EscapeDataString(title)}", token);

    internal async Task<(Cover[] Covers, bool HasMore)> Covers(uint id, bool steam, SteamArtworkSlot slot, int page, CancellationToken token)
    {
        var covers = await Get<Cover>(ArtworkPath(id, steam, slot, page), token).ConfigureAwait(false);
        return (covers.Where(c => c is not null && c.Width > 0 && c.Height > 0 && IsCoverAspect(slot, c.Width, c.Height) && IsImageUrl(c.Url)).ToArray(),
            covers.Length >= PageSize);
    }

    private static string ArtworkPath(uint id, bool steam, SteamArtworkSlot slot, int page)
    {
        var (category, dimensions) = slot switch
        {
            SteamArtworkSlot.Poster => ("grids", "dimensions=600x900,342x482,660x930&"),
            SteamArtworkSlot.Wide => ("grids", "dimensions=920x430,460x215&"),
            SteamArtworkSlot.Square => ("grids", "dimensions=512x512,1024x1024&"),
            SteamArtworkSlot.Hero => ("heroes", ""),
            SteamArtworkSlot.Logo => ("logos", ""),
            SteamArtworkSlot.Icon => ("icons", ""),
            _ => throw new ArgumentOutOfRangeException(nameof(slot))
        };
        var animated = slot is SteamArtworkSlot.Poster or SteamArtworkSlot.Wide or SteamArtworkSlot.Hero;
        var mimes = slot switch
        {
            SteamArtworkSlot.Logo => "image/png",
            SteamArtworkSlot.Icon => "image/png,image/vnd.microsoft.icon",
            _ => "image/png,image/jpeg,image/webp"
        };
        return FormattableString.Invariant(
            $"{category}/{(steam ? "steam" : "game")}/{id}?{dimensions}types={(animated ? "static,animated" : "static")}&mimes={mimes}&nsfw=false&humor=false&epilepsy=false&limit={PageSize}&page={page}");
    }

    internal static string RequestFailure(HttpRequestException exception) => exception.StatusCode is { } status
        ? $"SteamGridDB returned HTTP {(int)status}."
        : exception.HttpRequestError switch
        {
            HttpRequestError.NameResolutionError => "The SteamGridDB hostname could not be resolved.",
            HttpRequestError.SecureConnectionError => "A secure connection to SteamGridDB could not be established.",
            HttpRequestError.ConnectionError => "SteamBoy could not connect to SteamGridDB.",
            _ => "The SteamGridDB connection failed."
        };

    private async Task<T[]> Get<T>(string path, CancellationToken token)
    {
        var bytes = await Read(Api + path, key, 2 * 1024 * 1024, token, timeoutSeconds: 10).ConfigureAwait(false);
        if (bytes is null) return [];
        var result = JsonSerializer.Deserialize<Response<T[]>>(bytes, Json);
        return result is { Success: true } ? result.Data ?? [] : throw new IOException("SteamGridDB could not complete the request.");
    }

    internal Task<BitmapSource?> Thumbnail(Cover cover, CancellationToken token, bool animate = false) =>
        cover.VideoThumbnail is null ? ReadThumbnail(cover.Thumb, 2 * 1024 * 1024, animate, token) : Task.FromResult<BitmapSource?>(null);

    internal Task<BitmapSource?> AnimatedThumbnail(Cover cover, CancellationToken token) =>
        ReadThumbnail(cover.Url, MaxImageBytes, animate: true, token);

    private async Task<BitmapSource?> ReadThumbnail(string? url, int limit, bool animate, CancellationToken token)
    {
        await ThumbnailSlots.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var bytes = await Download(url, limit, token).ConfigureAwait(false);
            return await Task.Run(() => Decode(bytes, 256, animate), token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or NotSupportedException or FormatException or ArgumentException
            or InvalidOperationException or System.Runtime.InteropServices.ExternalException
            || ex is OperationCanceledException && !token.IsCancellationRequested)
        {
            return null;
        }
        finally { ThumbnailSlots.Release(); }
    }

    internal async Task<Artwork> DownloadCover(Cover cover, SteamArtworkSlot slot, CancellationToken token)
    {
        var limit = cover.MayAnimate ? MaxWebPBytes : MaxImageBytes;
        var bytes = await Download(cover.Url, limit, token, timeoutSeconds: cover.MayAnimate ? 45 : 20).ConfigureAwait(false);
        return await Task.Run(() =>
        {
            using var stream = new MemoryStream(bytes);
            if (AnimatedArtwork.IsWebP(bytes))
            {
                if (slot is SteamArtworkSlot.Logo or SteamArtworkSlot.Icon)
                    throw new IOException("This WebP image does not fit this artwork slot.");
                var preview = AnimatedArtwork.DecodePreview(stream, 1000, 1600, () => new MemoryStream(bytes, writable: false));
                if (!IsCoverAspect(slot, preview.PixelWidth, preview.PixelHeight))
                    throw new IOException("The downloaded image does not fit this artwork slot.");
                return new Artwork(bytes, "webp", preview);
            }
            if (bytes.Length > MaxImageBytes)
                throw new IOException(DownloadLimitMessage(MaxImageBytes));
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            var frame = decoder.Frames[0];
            var format = decoder switch
            {
                PngBitmapDecoder => "png",
                JpegBitmapDecoder => "jpg",
                IconBitmapDecoder when slot == SteamArtworkSlot.Icon => "ico",
                _ => throw new IOException("SteamGridDB did not return a PNG or JPEG image.")
            };
            if (frame.PixelWidth > 8192 || frame.PixelHeight > 8192 || !IsCoverAspect(slot, frame.PixelWidth, frame.PixelHeight))
                throw new IOException("The downloaded image does not fit this artwork slot.");
            if (format == "ico")
            {
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(decoder.Frames.OrderByDescending(icon => icon.PixelWidth).First()));
                using var converted = new MemoryStream();
                png.Save(converted);
                bytes = converted.ToArray();
                format = "png";
            }
            return new Artwork(bytes, format, Decode(bytes, slot is SteamArtworkSlot.Wide or SteamArtworkSlot.Hero ? 1600 : 1000));
        }, token).ConfigureAwait(false);
    }

    internal static bool IsCoverAspect(SteamArtworkSlot slot, int width, int height) => slot switch
    {
        SteamArtworkSlot.Poster => height > width,
        SteamArtworkSlot.Wide or SteamArtworkSlot.Hero => width > height,
        SteamArtworkSlot.Square => width > 0 && width == height,
        _ => width > 0 && height > 0
    };

    private static BitmapSource Decode(byte[] bytes, int width, bool animate = false)
    {
        using var stream = new MemoryStream(bytes);
        if (AnimatedArtwork.IsWebP(bytes))
        {
            Func<Stream>? reopen = animate && AnimatedArtwork.IsAnimatedWebP(bytes)
                ? () => new MemoryStream(bytes, writable: false) : null;
            return AnimatedArtwork.DecodePreview(stream, width, width * 2, reopen, frameBudget: 8 * 1024 * 1024);
        }
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.DecodePixelWidth = width;
        bitmap.StreamSource = stream;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }

    private static bool IsImageUrl(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
        uri.Host.EndsWith(".steamgriddb.com", StringComparison.OrdinalIgnoreCase);

    private async Task<byte[]> Download(string? url, int limit, CancellationToken token, int timeoutSeconds = 20)
    {
        if (!IsImageUrl(url)) throw new IOException("SteamGridDB did not provide a valid image address.");
        return await Read(url!, null, limit, token, timeoutSeconds).ConfigureAwait(false)
            ?? throw new IOException("This SteamGridDB image is no longer available.");
    }

    private async Task<byte[]?> Read(string url, string? key, int limit, CancellationToken cancellation, int timeoutSeconds = 20)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        var token = timeout.Token;
        return await Task.Run(() => ReadResponse(url, key, limit, token), token).WaitAsync(token).ConfigureAwait(false);
    }

    private async Task<byte[]?> ReadResponse(string url, string? key, int limit, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (key is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        using var response = await (transport ?? Http).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        if (request.Headers.Authorization is not null && response.StatusCode == HttpStatusCode.Unauthorized)
            throw new InvalidKeyException();
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
            throw new IOException("SteamGridDB is receiving too many requests. Try again shortly.");
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > limit) throw new IOException(DownloadLimitMessage(limit));
        using var output = new MemoryStream((int)(response.Content.Headers.ContentLength ?? 0));
        using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        var buffer = new byte[32 * 1024];
        int read;
        while ((read = await input.ReadAsync(buffer, token).ConfigureAwait(false)) != 0)
        {
            if (output.Length + read > limit) throw new IOException(DownloadLimitMessage(limit));
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }

    private static string DownloadLimitMessage(int limit) =>
        $"This SteamGridDB download exceeds the {limit / (1024 * 1024)} MB limit. Choose a smaller image.";

    internal static string? ReadKey(Settings settings)
    {
        var path = KeyPath(settings);
        if (!File.Exists(path)) return null;
        var bytes = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
        try { return Encoding.UTF8.GetString(bytes); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    internal static void SaveKey(Settings settings, string key)
    {
        var path = KeyPath(settings);
        Directory.CreateDirectory(settings.BaseDirectory);
        var bytes = Encoding.UTF8.GetBytes(key);
        try
        {
            var encrypted = ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser);
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".pending";
            try
            {
                File.WriteAllBytes(temp, encrypted);
                File.Move(temp, path, overwrite: true);
            }
            finally { File.Delete(temp); }
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    internal static bool HasKey(Settings settings) => File.Exists(KeyPath(settings));

    private static string KeyPath(Settings settings) => Path.Combine(settings.BaseDirectory, "steamgriddb-key.bin");
}
