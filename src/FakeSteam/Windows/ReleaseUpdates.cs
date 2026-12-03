using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FakeSteam.Windows;

internal sealed record ReleaseUpdate(Version Version, Uri Download, long Size, string Sha256);

internal static class ReleaseUpdates
{
    private const string Repository = "tyighter/steamboy";
    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };
    internal static Version InstalledVersion => typeof(ReleaseUpdates).Assembly.GetName().Version!;

    internal static async Task<ReleaseUpdate?> CheckAsync(CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repository}/releases/latest");
        request.Headers.UserAgent.ParseAdd($"SteamBoy/{InstalledVersion.ToString(3)}");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await Http.SendAsync(request, timeout.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        using var release = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token).ConfigureAwait(false);
        return ReadRelease(release.RootElement, InstalledVersion);
    }

    internal static ReleaseUpdate? ReadRelease(JsonElement release, Version installed)
    {
        var tag = release.GetProperty("tag_name").GetString() ?? "";
        if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean() ||
            !tag.StartsWith('v') || !Version.TryParse(tag[1..], out var version) ||
            version.Build < 0 || version.Revision != -1 || tag != $"v{version}" ||
            version <= new Version(installed.Major, installed.Minor, installed.Build))
            return null;

        var name = $"SteamBoy-{version}-win-x64.zip";
        var download = new Uri($"https://github.com/{Repository}/releases/download/{tag}/{name}");
        foreach (var asset in release.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != name || asset.GetProperty("state").GetString() != "uploaded")
                continue;

            var size = asset.GetProperty("size").GetInt64();
            var digest = asset.TryGetProperty("digest", out var value) ? value.GetString() : null;
            if (size > 0 && digest is { Length: 71 } && digest.StartsWith("sha256:", StringComparison.Ordinal) &&
                asset.GetProperty("browser_download_url").GetString() == download.AbsoluteUri &&
                digest[7..].All(Uri.IsHexDigit))
                return new ReleaseUpdate(version, download, size, digest[7..]);
        }

        throw new InvalidDataException($"SteamBoy {version} has no verified Windows x64 ZIP.");
    }

    internal static async Task StartInstallAsync(ReleaseUpdate release, string destination, string config, CancellationToken cancellationToken)
    {
        var helper = Path.Combine(destination, "SteamBoy.Update.ps1");
        if (!File.Exists(helper))
            throw new IOException("The SteamBoy update utility is missing from this installation.");

        var stage = Path.Combine(destination, "recovery", $"download-{Guid.NewGuid():N}");
        var archive = Path.Combine(stage, "release.zip");
        var payload = Path.Combine(stage, "payload");
        Directory.CreateDirectory(stage);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromMinutes(15));
            using var response = await Http.GetAsync(release.Download, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            if (response.RequestMessage?.RequestUri?.Scheme != Uri.UriSchemeHttps)
                throw new InvalidDataException("The release download did not use HTTPS.");

            await using (var input = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false))
            await using (var output = File.Create(archive))
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                var buffer = new byte[81920];
                long size = 0;
                int count;
                while ((count = await input.ReadAsync(buffer, timeout.Token).ConfigureAwait(false)) != 0)
                {
                    size += count;
                    if (size > release.Size)
                        throw new InvalidDataException("The update exceeds the expected download size.");
                    hash.AppendData(buffer, 0, count);
                    await output.WriteAsync(buffer.AsMemory(0, count), timeout.Token).ConfigureAwait(false);
                }
                if (size != release.Size || !Convert.ToHexString(hash.GetHashAndReset()).Equals(release.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The update download failed SHA-256 verification.");
            }

            await Task.Run(() => ExtractPayload(archive, payload, timeout.Token), timeout.Token).ConfigureAwait(false);
            foreach (var file in new[] { "SteamBoy.exe", "SteamBoy.dll", "SteamBoy.deps.json", "SteamBoy.runtimeconfig.json" })
                if (!File.Exists(Path.Combine(payload, file)))
                    throw new InvalidDataException($"The update ZIP is missing {file}.");

            if (System.Reflection.AssemblyName.GetAssemblyName(Path.Combine(payload, "SteamBoy.dll")).Version !=
                new Version(release.Version.Major, release.Version.Minor, release.Version.Build, 0))
                throw new InvalidDataException("The installed version would not match the release tag.");

            cancellationToken.ThrowIfCancellationRequested();
            var powershell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
            var start = new ProcessStartInfo(powershell) { UseShellExecute = false, CreateNoWindow = true };
            foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", helper,
                "-Destination", destination, "-Source", payload, "-WaitForPid", Environment.ProcessId.ToString(), "-RestartConfig", config, "-InApp" })
                start.ArgumentList.Add(arg);
            using var process = Process.Start(start) ?? throw new IOException("Could not start the update utility.");
        }
        catch
        {
            try { Directory.Delete(stage, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            throw;
        }
    }

    private static void ExtractPayload(string archive, string payload, CancellationToken cancellationToken)
    {
        using var zip = ZipFile.OpenRead(archive);
        foreach (var entry in zip.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var name = entry.FullName.Replace('\\', '/');
            if (name.StartsWith("library-data/", StringComparison.OrdinalIgnoreCase) &&
                !System.Text.RegularExpressions.Regex.IsMatch(name, @"\Alibrary-data/runtime/tools/yt-dlp-\d{4}\.\d{2}\.\d{2}\.exe\z") &&
                !(entry.Name.Length == 0 && "library-data/runtime/tools/".StartsWith(name, StringComparison.Ordinal)))
                throw new InvalidDataException("The update ZIP includes files in the user data directory.");
            if (name.StartsWith("recovery/", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("SteamBoy.update.json", StringComparison.OrdinalIgnoreCase) ||
                name.Split('/').Any(segment => segment is "." or ".." || segment.Contains(':') || segment.TrimEnd(' ', '.') != segment))
                throw new InvalidDataException("The update ZIP includes an invalid file path.");
        }
        zip.ExtractToDirectory(payload);
    }
}
