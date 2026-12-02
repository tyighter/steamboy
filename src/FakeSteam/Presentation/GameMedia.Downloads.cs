using System.ComponentModel;
using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace FakeSteam.Presentation;

internal sealed partial class GameMedia
{
    private readonly SemaphoreSlim youtubeDownloads = new(1, 1);
    private string? verifiedDownloader;
    private const string DownloaderVersion = "2026.10.26";
    private const string DownloaderHash = "F5389D3698ECDE4EF06F4E6B1CE0294FE9AC1396228C8990B8D3416D6D177A7D";

    internal sealed record TrailerResult(MediaItem Video, string Channel);

    internal async Task<TrailerResult[]> SearchYouTubeTrailers(string query, CancellationToken token)
    {
        var tool = await PrepareDownloader(token).ConfigureAwait(false);
        var start = new ProcessStartInfo(tool)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var argument in new[]
        {
            "--ignore-config", "--no-cache-dir", "--no-plugin-dirs", "--flat-playlist", "--skip-download",
            "--no-warnings", "--encoding", "utf-8", "--socket-timeout", "10", "--retries", "1",
            "--dump-single-json", "--", "ytsearch12:" + query
        }) start.ArgumentList.Add(argument);

        using var process = Process.Start(start) ?? throw new IOException("Could not start YouTube search.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(25));
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { }
            token.ThrowIfCancellationRequested();
            throw new TimeoutException("YouTube search timed out.");
        }

        var json = await output.ConfigureAwait(false);
        var diagnostics = await errors.ConfigureAwait(false);
        if (process.ExitCode != 0)
        {
            log.Write("YouTube trailer search failed: " + diagnostics.Trim());
            throw new IOException("YouTube search could not load results.");
        }
        return ReadYouTubeSearchResults(json);
    }

    internal static TrailerResult[] ReadYouTubeSearchResults(string json)
    {
        using var result = JsonDocument.Parse(json);
        if (result.RootElement.ValueKind != JsonValueKind.Object ||
            !result.RootElement.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array)
            return [];
        var videos = new List<TrailerResult>();
        foreach (var entry in entries.EnumerateArray())
        {
            var id = Text(entry, "id");
            var title = Text(entry, "title");
            if (id is null || !System.Text.RegularExpressions.Regex.IsMatch(id, @"\A[A-Za-z0-9_-]{11}\z") ||
                string.IsNullOrWhiteSpace(title)) continue;
            videos.Add(new(YouTubeTrailer(title, id), Text(entry, "channel") ?? Text(entry, "uploader") ?? ""));
        }
        return videos.DistinctBy(result => result.Video.Source).ToArray();

        static string? Text(JsonElement entry, string name) =>
            entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty(name, out var value)
                && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    public Uri? SavedTrailer(MediaItem item)
    {
        if (item.Source.IsFile) return File.Exists(item.Source.LocalPath) ? item.Source : null;
        var file = TrailerCachePath(item);
        return IsMp4(file) ? new Uri(file) : null;
    }

    private async Task<Uri?> DownloadYouTube(string id, string file, CancellationToken token)
    {
        await youtubeDownloads.WaitAsync(token).ConfigureAwait(false);
        var temporary = Path.Combine(cache, "yt-" + id + "." + Guid.NewGuid().ToString("N") + ".mp4");
        try
        {
            if (File.Exists(file)) return new Uri(file);
            Directory.CreateDirectory(cache);
            var tool = await PrepareDownloader(token).ConfigureAwait(false);
            var start = new ProcessStartInfo(tool) {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true
            };
            foreach (var argument in new[] {
                "--ignore-config", "--no-cache-dir", "--no-plugin-dirs", "--no-playlist", "--no-progress", "--no-part", "--no-warnings",
                "--js-runtimes", "node", "--socket-timeout", "10", "--retries", "1", "--max-filesize", "100M",
                "--match-filter", "duration <= 600", "-f", "b[ext=mp4][vcodec^=avc1][height<=720]",
                "-o", temporary, $"https://www.youtube.com/watch?v={id}"
            }) start.ArgumentList.Add(argument);
            using var process = Process.Start(start) ?? throw new IOException("yt-dlp could not start.");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(65));
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            try { await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false); }
            catch (OperationCanceledException)
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { }
                throw;
            }
            await stdout.ConfigureAwait(false);
            var errors = await stderr.ConfigureAwait(false);
            if (process.ExitCode != 0 || !IsMp4(temporary))
            {
                var reason = errors.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();
                log.Write($"Could not save YouTube trailer {id}: {reason ?? "No compatible MP4 was returned."}");
                return null;
            }
            token.ThrowIfCancellationRequested();
            try { File.Move(temporary, file); }
            catch (IOException) when (File.Exists(file)) { }
            return new Uri(file);
        }
        finally
        {
            Delete(temporary);
            youtubeDownloads.Release();
        }
    }

    private async Task<string> PrepareDownloader(CancellationToken token)
    {
        if (verifiedDownloader is { } ready && File.Exists(ready)) return ready;
        var directory = Path.Combine(settings.BaseDirectory, "tools");
        Directory.CreateDirectory(directory);
        var executable = Path.Combine(directory, $"yt-dlp-{DownloaderVersion}.exe");
        if (File.Exists(executable) && await MatchesHash(executable, token).ConfigureAwait(false))
            return verifiedDownloader = executable;

        var temporary = executable + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            var uri = new Uri($"https://github.com/yt-dlp/yt-dlp/releases/download/{DownloaderVersion}/yt-dlp.exe");
            await DownloadFile(uri, temporary, token).ConfigureAwait(false);
            if (!await MatchesHash(temporary, token).ConfigureAwait(false))
                throw new InvalidDataException("The yt-dlp download failed its checksum.");
            File.Move(temporary, executable, overwrite: true);
            return verifiedDownloader = executable;
        }
        finally { Delete(temporary); }
    }

    private static async Task<bool> MatchesHash(string file, CancellationToken token)
    {
        await using var stream = File.OpenRead(file);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, token).ConfigureAwait(false)) == DownloaderHash;
    }

    private static bool IsMp4(string file)
    {
        if (!File.Exists(file)) return false;
        using var stream = File.OpenRead(file);
        if (stream.Length < 16) return false;
        Span<byte> signature = stackalloc byte[8];
        stream.ReadExactly(signature);
        return signature[4..].SequenceEqual("ftyp"u8);
    }

    public async Task<MediaItem> ImportTrailer(Game game, string source, CancellationToken token)
    {
        if (!IsMp4(source)) throw new InvalidDataException("Choose an MP4 video.");
        var directory = LocalMediaDirectory(game);
        Directory.CreateDirectory(directory);
        var title = Path.GetFileNameWithoutExtension(source);
        var target = Path.Combine(directory, title + ".mp4");
        if (string.Equals(Path.GetFullPath(source), target, StringComparison.OrdinalIgnoreCase))
            return new(title, new Uri(target), null, IsTrailer: true);
        var temporary = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".part");
        try
        {
            await using (var input = File.OpenRead(source))
            await using (var output = File.Create(temporary))
                await input.CopyToAsync(output, token).ConfigureAwait(false);
            for (var suffix = 2; ; suffix++)
            {
                token.ThrowIfCancellationRequested();
                try { File.Move(temporary, target); break; }
                catch (IOException) when (File.Exists(target)) { target = Path.Combine(directory, $"{title} ({suffix}).mp4"); }
            }
            return new(Path.GetFileNameWithoutExtension(target), new Uri(target), null, IsTrailer: true);
        }
        finally { Delete(temporary); }
    }

    internal string LocalMediaDirectory(Game game) => Path.Combine(settings.BaseDirectory, "media", game.ArtworkId.ToString());
}
