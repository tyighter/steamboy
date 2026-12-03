using System.Collections.Concurrent;
using System.Net.Http;
using System.Text.Json;

namespace FakeSteam.Presentation;

internal sealed record MediaItem(string Title, Uri Source, Uri? Thumbnail, bool IsTrailer = false, Uri? Stream = null,
    bool External = false);
internal sealed record GameMediaInfo(IReadOnlyList<MediaItem> Items);

internal sealed partial class GameMedia(Settings settings, LauncherLog log, CancellationToken shutdown)
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };
    private readonly ConcurrentDictionary<uint, Lazy<Task<GameMediaInfo?>>> store = new();
    public LaunchBoxMedia LaunchBox { get; } = new(settings, log, shutdown);

    public async Task<GameMediaInfo> Read(Game game, string? defaultAccount, uint? themeSteamId, CancellationToken token,
        bool preview = false,bool background=false)
    {
        if(background)await WaitForBackground(token).ConfigureAwait(false);
        settings.Games.TryGetValue(game.Key, out var edit);
        var local = await Task.Run(() => LocalMedia(game, edit, defaultAccount), token);
        if (preview && local.Any(item => item.IsTrailer)) return new(local);
        var supplemental = SupplementalTrailers(game);
        var launchBox = LaunchBox.For(game, token);
        var appId = edit?.MediaAppId ?? (game.IsShortcut ? themeSteamId ?? SupplementalSteamId(game) ?? 0 : game.ArtworkId);
        if (appId == 0) return new(Merge(await launchBox));
        var request = store.GetOrAdd(appId, id => new Lazy<Task<GameMediaInfo?>>(() => ReadStore(id)));
        var online = await request.Value.WaitAsync(token);
        if (online is null)
        {
            store.TryRemove(new KeyValuePair<uint, Lazy<Task<GameMediaInfo?>>>(appId, request));
            return new(Merge(await launchBox));
        }
        return online with { Items = Merge(online.Items.Concat(await launchBox)) };

        MediaItem[] Merge(IEnumerable<MediaItem> catalog) =>
            local.Concat(supplemental).Concat(catalog.Where(item => !item.IsTrailer ||
                    LauncherWindow.YouTubeId(item.Source) is not ("p4bSWqgeRUE" or "ZuSgQ8ZLIJE")))
                .DistinctBy(item => item.Source).ToArray();
    }

    private static MediaItem[] SupplementalTrailers(Game game)
    {
        if (!game.IsShortcut) return [];
        return game.Name.Trim().ToUpperInvariant() switch
        {
            "EARTHBOUND" => [YouTubeTrailer("Nintendo Switch Online trailer", "KXQqhRETBeE")],
            "SKATE 3" => [YouTubeTrailer("Skate 3 launch trailer", "xhWPSb0XBFU")],
            "BURNOUT 3: TAKEDOWN" => [YouTubeTrailer("Burnout 3 launch trailer", "sIzZStnODxU")],
            "SUPER SMASH BROS. MELEE" => [YouTubeTrailer("E3 2001 trailer", "fQdegHfjR3w")],
            "METROID FUSION" => [YouTubeTrailer("Metroid Fusion Nintendo Switch Online trailer", "8o-1bhvB1qk")],
            "METROID: ZERO MISSION" => [YouTubeTrailer("Metroid series Nintendo Switch Online trailer", "puSNf9EJJT4")],
            "POKÉMON FIRERED VERSION" => [YouTubeTrailer("Pokémon FireRed trailer", "827yuHTViFY")],
            "POKEMON LEGENDS: ARCEUS" or "POKÉMON LEGENDS: ARCEUS" => [YouTubeTrailer("Pokémon Legends: Arceus overview trailer", "I4RynqpahT8")],
            "THE LEGEND OF ZELDA: MAJORA'S MASK" => [YouTubeTrailer("Nintendo 64 re-release trailer", "fTv_p5hEu0A")],
            "POKEMON LEGENDS: Z-A" or "POKÉMON LEGENDS: Z-A" => [YouTubeTrailer("Pokémon Legends: Z-A launch trailer", "6cbD1nPMJ8U")],
            _ => []
        };
    }

    private static uint? SupplementalSteamId(Game game) => game.Name.Trim().ToUpperInvariant() switch
    {
        "HUMANKIND" or "HUMANKIND™" => 1124300,
        "KINGDOM OF NIGHT" => 1094600,
        "SILENT HILL: TOWNFALL" => 1636440,
        "SPLIT FICTION" => 2001120,
        "TETRIS EFFECT: CONNECTED" or "TETRIS® EFFECT: CONNECTED" => 1003590,
        "THE OUTER WORLDS: SPACER'S CHOICE EDITION" => 1920490,
        _ => null
    };

    private static MediaItem YouTubeTrailer(string title, string id) => new(title,
        new Uri($"https://www.youtube.com/watch?v={id}"),
        new Uri($"https://i.ytimg.com/vi/{id}/hqdefault.jpg"), IsTrailer: true, External: true);

    private List<MediaItem> LocalMedia(Game game, GameSettings? edit, string? defaultAccount)
    {
        var items = new List<MediaItem>();
        if (ReadChosenTrailer(game) is { } chosen) items.Add(chosen);
        foreach (var path in edit?.Trailers ?? []) AddFile(path, true);
        foreach (var path in edit?.Screenshots ?? []) AddFile(path, false);
        var directory = LocalMediaDirectory(game);
        try
        {
            if (Directory.Exists(directory))
            {
                foreach (var file in Directory.EnumerateFiles(directory).OrderBy(Path.GetFileName))
                {
                    switch (Path.GetExtension(file).ToLowerInvariant())
                    {
                        case ".mp4": case ".m4v": case ".wmv": AddFile(file, true); break;
                        case ".jpg": case ".jpeg": case ".png": case ".bmp": AddFile(file, false); break;
                    }
                }
            }
            if ((game.UserDirectory ?? defaultAccount) is { } account)
            {
                foreach (var id in new[] { game.ArtworkId.ToString(), game.LaunchId.ToString() }.Distinct())
                {
                    var screenshots = Path.Combine(account, "760", "remote", id, "screenshots");
                    if (!Directory.Exists(screenshots)) continue;
                    foreach (var file in Directory.EnumerateFiles(screenshots, "*.jpg").OrderDescending().Take(30))
                    {
                        var thumbnail = Path.Combine(screenshots, "thumbnails", Path.GetFileName(file));
                        items.Add(new("Steam screenshot", new Uri(file), new Uri(File.Exists(thumbnail) ? thumbnail : file)));
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { log.Write($"Could not list media for {game.Name}: {ex.Message}"); }
        return items.DistinctBy(item => item.Source).ToList();

        void AddFile(string path, bool trailer)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            try
            {
                var isRemote = Uri.TryCreate(path, UriKind.Absolute, out var address) && address.Scheme == Uri.UriSchemeHttps;
                if (!isRemote)
                {
                    var file = settings.Resolve(path);
                    if (!File.Exists(file)) return;
                    address = new Uri(file);
                }
                if (isRemote && trailer && LauncherWindow.YouTubeId(address!) is { } youtube)
                    items.Add(YouTubeTrailer("Trailer", youtube));
                else
                {
                    var title = Path.GetFileNameWithoutExtension(Uri.UnescapeDataString(address!.AbsolutePath));
                    items.Add(new(title, address, trailer ? null : address, trailer));
                }
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UriFormatException)
            { log.Write($"Invalid media path for {game.Name}: {ex.Message}"); }
        }
    }

    private sealed record ChosenTrailer(string Title, string Id);
    private string ChosenTrailerPath(Game game) => Path.Combine(LocalMediaDirectory(game), "chosen-trailer.json");

    private MediaItem? ReadChosenTrailer(Game game)
    {
        try
        {
            var path = ChosenTrailerPath(game);
            if (!File.Exists(path)) return null;
            var choice = JsonSerializer.Deserialize<ChosenTrailer>(File.ReadAllText(path));
            if (choice?.Id is { } id && !string.IsNullOrWhiteSpace(choice.Title) &&
                System.Text.RegularExpressions.Regex.IsMatch(id, @"\A[A-Za-z0-9_-]{11}\z"))
                return YouTubeTrailer(choice.Title, id);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            log.Write($"Could not load chosen trailer for {game.Key}: {ex.Message}");
        }
        return null;
    }

    internal void SaveChosenTrailer(Game game, MediaItem video)
    {
        var id = LauncherWindow.YouTubeId(video.Source) ?? throw new ArgumentException("Choose a YouTube video.", nameof(video));
        var path = ChosenTrailerPath(game);
        Directory.CreateDirectory(LocalMediaDirectory(game));
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".pending";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(new ChosenTrailer(video.Title, id)));
            File.Move(temporary, path, overwrite: true);
        }
        finally { Delete(temporary); }
    }

    private async Task<GameMediaInfo?> ReadStore(uint appId)
    {
        var path = Path.Combine(settings.BaseDirectory, "store-media", $"{appId}.json");
        GameMediaInfo? cached = null;
        try
        {
            if (File.Exists(path))
            {
                cached = JsonSerializer.Deserialize<GameMediaInfo>(await File.ReadAllTextAsync(path, shutdown).ConfigureAwait(false));
                if (cached is not null && File.GetLastWriteTimeUtc(path) > DateTime.UtcNow.AddDays(-1)) return cached;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }

        try
        {
            using var response = await Http.GetAsync(
                $"https://store.steampowered.com/api/appdetails?appids={appId}&l=english", shutdown).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(shutdown).ConfigureAwait(false));
            if (!json.RootElement.TryGetProperty(appId.ToString(), out var app) ||
                !app.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object) return cached ?? new([]);

            var items = new List<MediaItem>();
            foreach (var movie in Array(data, "movies").Take(12))
            {
                var thumb = Url(String(movie, "thumbnail"));
                var stream = Url(String(movie, "hls_h264"));
                var mp4 = movie.TryGetProperty("mp4", out var sources) ? Url(String(sources, "480")) ??
                    Url(String(sources, "max")) : null;
                if (mp4 is null && thumb is not null &&
                    thumb.AbsolutePath.EndsWith("/movie.293x165.jpg", StringComparison.OrdinalIgnoreCase))
                    mp4 = new Uri(thumb, "movie480.mp4");
                if ((mp4 ?? stream) is { } source)
                    items.Add(new(String(movie, "name") ?? "Trailer", source, thumb, true, stream));
            }
            foreach (var shot in Array(data, "screenshots").Take(30))
            {
                if (Url(String(shot, "path_full")) is { } full)
                    items.Add(new("Screenshot", full, Url(String(shot, "path_thumbnail")) ?? full));
            }

            var result = new GameMediaInfo(items);
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".part";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(result), shutdown).ConfigureAwait(false);
                File.Move(temporary, path, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { log.Write($"Steam media index for {appId} could not be saved: {ex.Message}"); }
            finally { Delete(temporary); }
            return result;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or OperationCanceledException)
        {
            if (!shutdown.IsCancellationRequested) log.Write($"Steam media for {appId} could not load: {ex.Message}");
            return cached;
        }
    }

    private static IEnumerable<JsonElement> Array(JsonElement parent, string key) =>
        parent.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : [];

    private static string? String(JsonElement element, string key) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static Uri? Url(string? input)
    {
        if (input?.StartsWith("http://", StringComparison.OrdinalIgnoreCase) == true)
            input = "https://" + input[7..];
        return Uri.TryCreate(input, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps ? uri : null;
    }
}
