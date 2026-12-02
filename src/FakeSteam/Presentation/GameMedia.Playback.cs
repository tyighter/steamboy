using System.Buffers.Binary;
using System.ComponentModel;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace FakeSteam.Presentation;

internal sealed partial class GameMedia
{
    private const long MaximumTrailerBytes = 128 * 1024 * 1024;
    private readonly string cache = Path.Combine(settings.BaseDirectory, "trailer-cache");

    private async Task<Uri?> PlayableCore(MediaItem item, CancellationToken token)
    {
        if (SavedTrailer(item) is { } saved) return saved;
        if (item.Source.IsFile) return null;
        var file = TrailerCachePath(item);
        if(File.Exists(file)&&!IsMp4(file))File.Delete(file);
        var temporary = file + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            if (item.External)
                return LauncherWindow.YouTubeId(item.Source) is { } id
                    ? await DownloadYouTube(id, file, token).ConfigureAwait(false) : null;
            Directory.CreateDirectory(cache);
            if (item.Stream is { } stream)
            {
                try { await DownloadStream(stream, temporary, token).ConfigureAwait(false); }
                catch (Exception ex) when (!token.IsCancellationRequested && IsMediaError(ex) && item.Source != stream)
                {
                    log.Write($"Steam stream for {item.Title}: {ex.Message}");
                    await DownloadFile(item.Source, temporary, token).ConfigureAwait(false);
                }
            }
            else
                await DownloadFile(item.Source, temporary, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (!IsMp4(temporary)) throw new InvalidDataException("The server did not return an MP4 trailer.");
            try { File.Move(temporary, file); }
            catch (IOException) when (File.Exists(file)) { }
            return new Uri(file);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return null; }
        catch (Exception ex) when (IsMediaError(ex))
        {
            log.Write($"Trailer could not download for {item.Title}: {ex.Message}");
            return null;
        }
        finally { Delete(temporary); }
    }

    private string TrailerCachePath(MediaItem item)
    {
        if (item.External && LauncherWindow.YouTubeId(item.Source) is { } id) return Path.Combine(cache, $"yt-{id}.mp4");
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(item.Stream?.AbsoluteUri ?? item.Source.AbsoluteUri)));
        return Path.Combine(cache, key + ".mp4");
    }

    private static bool IsMediaError(Exception ex) =>
        ex is HttpRequestException or IOException or UnauthorizedAccessException or FormatException or
            InvalidDataException or InvalidOperationException or OperationCanceledException or Win32Exception;

    private static async Task DownloadFile(Uri source, string target, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(40));
        using var response = await Http.GetAsync(source, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > MaximumTrailerBytes)
            throw new InvalidDataException("Trailer exceeds the cache size limit.");
        await using var input = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        await using var file = File.Create(target);
        var buffer = new byte[65536];
        int read;
        while ((read = await input.ReadAsync(buffer, timeout.Token).ConfigureAwait(false)) > 0)
        {
            if (file.Length + read > MaximumTrailerBytes) throw new InvalidDataException("Trailer exceeds the cache size limit.");
            await file.WriteAsync(buffer.AsMemory(0, read), timeout.Token).ConfigureAwait(false);
        }
    }

    private static async Task DownloadStream(Uri master, string target, CancellationToken token)
    {
        var lines = await Playlist(master, token).ConfigureAwait(false);
        var variants = new List<(int Height, Uri Url)>();
        Uri? audioUrl = null;
        for (var i = 0; i < lines.Length - 1; i++)
        {
            var line = lines[i];
            if (line.StartsWith("#EXT-X-MEDIA:TYPE=AUDIO,"))
                audioUrl ??= AttributeUri(master, line);
            if (!line.StartsWith("#EXT-X-STREAM-INF:") || lines[i + 1].StartsWith('#')) continue;
            var resolution = Regex.Match(line, @"RESOLUTION=\d+x(\d+)");
            if (resolution.Success && int.TryParse(resolution.Groups[1].Value, out var height))
                variants.Add((height, Relative(master, lines[i + 1])));
        }
        var videoUrl = variants.MinBy(candidate => Math.Abs(candidate.Height - 480)).Url ??
            throw new InvalidDataException("Steam trailer has no supported video stream.");
        var videoTask = ReadTrack(videoUrl, token);
        var audioTask = audioUrl is null ? Task.FromResult<Track?>(null) : ReadTrack(audioUrl, token);
        await Task.WhenAll(videoTask, audioTask).ConfigureAwait(false);
        var video = await videoTask.ConfigureAwait(false) ?? throw new InvalidDataException("Missing video track.");
        var audio = await audioTask.ConfigureAwait(false);
        await using var file = File.Create(target);
        await file.WriteAsync(audio is null ? video.Init : CombineTracks(video.Init, audio.Init), token).ConfigureAwait(false);
        uint sequence = 0;
        for (var i = 0; i < Math.Max(video.Segments.Length, audio?.Segments.Length ?? 0); i += 8)
        {
            var batch = video.Segments.Skip(i).Take(8).Select((uri, index) => (Index: index, Audio: false, Uri: uri))
                .Concat((audio?.Segments ?? []).Skip(i).Take(8).Select((uri, index) => (Index: index, Audio: true, Uri: uri)))
                .OrderBy(item => item.Index).ThenBy(item => item.Audio);
            var segments = await Task.WhenAll(batch.Select(async part =>
                (part.Audio, Bytes: await Http.GetByteArrayAsync(part.Uri, token).ConfigureAwait(false)))).ConfigureAwait(false);
            foreach (var part in segments)
            {
                if (file.Length + part.Bytes.Length > MaximumTrailerBytes)
                    throw new InvalidDataException("Trailer exceeds the cache size limit.");
                var fragment = Box(part.Bytes, "moof");
                SetUInt(Box(fragment, "mfhd"), 12, ++sequence);
                if (part.Audio) SetUInt(Box(Box(fragment, "traf"), "tfhd"), 12, 2);
                var data = Box(part.Bytes, "mdat");
                await file.WriteAsync(fragment, token).ConfigureAwait(false);
                await file.WriteAsync(data, token).ConfigureAwait(false);
            }
        }
    }

    private sealed record Track(byte[] Init, Uri[] Segments);

    private static async Task<Track?> ReadTrack(Uri uri, CancellationToken token)
    {
        var lines = await Playlist(uri, token).ConfigureAwait(false);
        // Steam's H.264 trailers use independent, unencrypted fragmented MP4 segments.
        var map = lines.FirstOrDefault(line => line.StartsWith("#EXT-X-MAP:"));
        var init = map is null ? null : AttributeUri(uri, map);
        var segments = lines.Where(line => !line.StartsWith('#')).Select(line => Relative(uri, line)).ToArray();
        if (init is null || segments.Length is 0 or > 300 ||
            lines.Any(line => line.StartsWith("#EXT-X-BYTERANGE:") || line.StartsWith("#EXT-X-KEY:")))
            throw new InvalidDataException("Unsupported Steam trailer playlist.");
        return new(await Http.GetByteArrayAsync(init, token).ConfigureAwait(false), segments);
    }

    private static async Task<string[]> Playlist(Uri uri, CancellationToken token) =>
        (await Http.GetStringAsync(uri, token).ConfigureAwait(false)).Split('\n',
            StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    private static Uri? AttributeUri(Uri parent, string line)
    {
        var match = Regex.Match(line, "URI=\"([^\"]+)\"");
        return match.Success ? Relative(parent, match.Groups[1].Value) : null;
    }

    private static Uri Relative(Uri parent, string value)
    {
        var uri = new Uri(parent, value);
        if (uri.Scheme != Uri.UriSchemeHttps || uri.Host != parent.Host)
            throw new InvalidDataException("Trailer playlist refers to another server.");
        return uri;
    }

    private static byte[] CombineTracks(byte[] video, byte[] audio)
    {
        var videoMovie = Box(video, "moov");
        var audioMovie = Box(audio, "moov");
        var header = Box(videoMovie, "mvhd");
        SetUInt(header, header.Length - 4, 3);
        var audioTrack = Box(audioMovie, "trak");
        var trackHeader = Box(audioTrack, "tkhd");
        SetUInt(trackHeader, trackHeader.Span[8] == 1 ? 28 : 20, 2);
        var audioDefaults = Box(Box(audioMovie, "mvex"), "trex");
        SetUInt(audioDefaults, 12, 2);
        var defaults = Container("mvex", Box(Box(videoMovie, "mvex"), "trex"), audioDefaults);
        var movie = Container("moov", header, Box(videoMovie, "trak"), audioTrack, defaults);
        using var result = new MemoryStream();
        result.Write(Box(video, "ftyp").Span);
        result.Write(movie);
        return result.ToArray();
    }

    private static Memory<byte> Box(Memory<byte> parent, string type)
    {
        var first = parent.Length < 8 ? "" : Encoding.ASCII.GetString(parent.Span.Slice(4, 4));
        var offset = first != type && first is "moov" or "trak" or "mvex" or "moof" or "traf" &&
            BinaryPrimitives.ReadInt32BigEndian(parent.Span) == parent.Length ? 8 : 0;
        for (; offset <= parent.Length - 8;)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(parent.Span[offset..]);
            if (length < 8 || length > parent.Length - offset) break;
            if (Encoding.ASCII.GetString(parent.Span.Slice(offset + 4, 4)) == type)
                return parent.Slice(offset, length);
            offset += length;
        }
        throw new InvalidDataException($"Video data does not contain a valid {type} box.");
    }

    private static byte[] Container(string kind, params Memory<byte>[] children)
    {
        var box = new byte[8 + children.Sum(child => child.Length)];
        SetUInt(box, 0, (uint)box.Length);
        Encoding.ASCII.GetBytes(kind, box.AsSpan(4));
        var offset = 8;
        foreach (var child in children)
        {
            child.CopyTo(box.AsMemory(offset));
            offset += child.Length;
        }
        return box;
    }

    private static void SetUInt(Memory<byte> box, int offset, uint value)
    {
        if (box.Length < offset + 4) throw new InvalidDataException("Truncated video data.");
        BinaryPrimitives.WriteUInt32BigEndian(box.Span[offset..], value);
    }

    private static void Delete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
