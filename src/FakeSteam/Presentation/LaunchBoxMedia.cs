using System.Globalization;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace FakeSteam.Presentation;

internal sealed partial class LaunchBoxMedia(Settings settings, LauncherLog log, CancellationToken shutdown)
{
    internal Action<CancellationToken>? BackgroundCheckpoint;
    internal Func<bool>? WorkSuspended;
    private const string CatalogUrl = "https://gamesdb.launchbox-app.com/Metadata.zip";
    private static readonly Uri ImageServer = new("https://images.launchbox-app.com/");
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(2) };
    private readonly string archive = Path.Combine(settings.BaseDirectory, "launchbox-catalog.zip");
    private readonly string cachedIndex = Path.Combine(settings.BaseDirectory, "launchbox-metadata.json");
    private string? previousKey;
    private DateTime refreshAttempt;
    private Dictionary<string, Entry> current = [];
    private Task catalog = Task.CompletedTask;
    private readonly object prepareGate = new();
    private Task prepareQueue = Task.CompletedTask;

    private sealed record Query(string Key, string Name, string[] Platforms, bool InferredPlatform, uint? Id, string? Spine);
    internal sealed record SpineImage(Uri Url, string? Region);
    internal sealed record Entry(uint DatabaseId, GameMetadata Metadata, MediaItem[] Media, string? Title = null, Dictionary<SteamArtworkSlot, Uri[]>? Artwork = null, SpineImage[]? Spines = null);
    private sealed record Index(string Key, long ArchiveTimestamp, Dictionary<string, Entry> Games);

    internal static SpineImage[] PreferredSpines(IEnumerable<SpineImage> candidates) => candidates
        .OrderBy(spine => spine.Region?.Trim().ToUpperInvariant() switch
        {
            "NORTH AMERICA" => 0,
            "WORLD" => 1,
            "EUROPE" => 2,
            "JAPAN" => 3,
            _ => 4
        })
        .DistinctBy(spine => spine.Url)
        .ToArray();

    internal Task RefreshCatalog(IEnumerable<Game> games, ThemeAssets theme, CancellationToken token) =>
        QueuePrepare(games, theme, force: true).WaitAsync(token);
    public Task Prepare(IEnumerable<Game> games, ThemeAssets theme) => QueuePrepare(games, theme, force: false);

    private Task QueuePrepare(IEnumerable<Game> games, ThemeAssets theme, bool force)
    {
        var snapshot = games.ToArray();
        var edits = new Dictionary<string, GameSettings>(settings.Games, settings.Games.Comparer);
        lock (prepareGate)
        {
            var scheduled = prepareQueue.ContinueWith(_ => ScheduleCatalog(snapshot, edits, theme, force),
                shutdown, TaskContinuationOptions.None, TaskScheduler.Default);
            prepareQueue = scheduled;
            return scheduled.Unwrap();
        }
    }

    private Task ScheduleCatalog(IEnumerable<Game> games, Dictionary<string, GameSettings> edits, ThemeAssets theme, bool force)
    {
        var queries = games.OrderBy(game => game.Key, StringComparer.Ordinal).Select(game =>
        {
            var (id, spine, _) = theme.MediaIdentity(game);
            var edit = edits.GetValueOrDefault(game.Key);
            var (platform, inferred) = game.IsShortcut ? theme.CatalogPlatform(game, edit?.Platform) : (edit?.Platform ?? "Windows", false);
            var platforms = platform.Split([';', '|', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(NormalizePlatform).Where(value => value.Length > 0).Distinct().ToArray();
            var chosen = Overrides.GetValueOrDefault(game.Key);
            return new Query(game.Key, ShortcutTitleKey(game.Name), platforms, inferred,
                chosen == 0 ? edit?.LaunchBoxId ?? id : chosen, spine);
        }).ToArray();
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("16\n" + JsonSerializer.Serialize(queries))));
        var now = DateTime.UtcNow;
        var stale = File.GetLastWriteTimeUtc(archive) < now.AddDays(-7);
        if (!force && key == previousKey && (!catalog.IsCompleted || !stale || refreshAttempt > now.AddHours(-1)))
            return catalog;
        previousKey = key;
        var update = stale && refreshAttempt <= now.AddHours(-1);
        if (update) refreshAttempt = now;
        var prior = catalog;
        var download = force ? Task.Run(async () =>
        {
            await prior.ConfigureAwait(false);
            await Download().ConfigureAwait(false);
        }, shutdown) : null;
        catalog = Task.Run(async () =>
        {
            await prior.ConfigureAwait(false);
            try
            {
                BackgroundCheckpoint?.Invoke(shutdown);
                if (download is not null) await download.ConfigureAwait(false);
                else if (!File.Exists(archive)) await Download().ConfigureAwait(false);
                LoadIndex();
                if (update && File.GetLastWriteTimeUtc(archive) < now.AddDays(-7))
                {
                    await Download().ConfigureAwait(false);
                    LoadIndex();
                }
            }
            catch (OperationCanceledException) when (shutdown.IsCancellationRequested) { }
            catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or
                UnauthorizedAccessException or XmlException or OperationCanceledException)
            { log.Write($"LaunchBox catalog could not load: {ex.Message}"); }
        }, shutdown);
        return download is null ? catalog : Task.WhenAll(download, catalog);

        void LoadIndex()
        {
            var timestamp = File.GetLastWriteTimeUtc(archive).Ticks;
            var cached = ReadCachedIndex();
            var entries = cached?.Key == key && cached.ArchiveTimestamp == timestamp ? cached.Games : null;
            if (entries is null)
            {
                if (cached is not null && cached.ArchiveTimestamp == timestamp && Volatile.Read(ref current).Count == 0)
                    Volatile.Write(ref current, cached.Games.Where(item => queries.Any(query => query.Key == item.Key))
                        .ToDictionary());
                entries = Read(queries);
                SaveCachedIndex(new Index(key, timestamp, entries));
            }
            Volatile.Write(ref current, entries);
        }
    }

    public Entry? Get(Game game)
    {
        var match = Volatile.Read(ref current).GetValueOrDefault(game.Key);
        if (!Overrides.TryGetValue(game.Key, out var id)) return match;
        if (manualEntries.TryGetValue(game.Key, out var manual) && manual.DatabaseId == id) return manual;
        return match?.DatabaseId == id ? match : null;
    }

    private Index? ReadCachedIndex()
    {
        try
        {
            if (!File.Exists(cachedIndex)) return null;
            return JsonSerializer.Deserialize<Index>(File.ReadAllText(cachedIndex));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { return null; }
    }

    private void SaveCachedIndex(Index index)
    {
        var partial = cachedIndex + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            File.WriteAllText(partial, JsonSerializer.Serialize(index));
            File.Move(partial, cachedIndex, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { log.Write($"LaunchBox could not cache its metadata: {ex.Message}"); }
        finally { DeletePartial(partial); }
    }

    public async Task<MediaItem[]> For(Game game, CancellationToken token)
    {
        if (Get(game) is { } ready) return ready.Media;
        await catalog.WaitAsync(token).ConfigureAwait(false);
        return Get(game)?.Media ?? [];
    }

    internal async Task<Entry?> SpineEntry(Game game, CancellationToken token)
    {
        if (Get(game) is { Spines: not null } ready) return ready;
        await catalog.WaitAsync(token).ConfigureAwait(false);
        return Get(game);
    }

    private async Task Download()
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(shutdown);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        Directory.CreateDirectory(settings.BaseDirectory);
        var partial = archive + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            using var response = await Http.GetAsync(CatalogUrl, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > 256_000_000)
                throw new InvalidDataException("LaunchBox catalog exceeds the cache size limit.");
            await using (var target = File.Create(partial))
            await using (var source=await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false))
            {var buffer=new byte[65536];long total=0;while(true){if(WorkSuspended?.Invoke()==true){timeout.CancelAfter(Timeout.InfiniteTimeSpan);BackgroundCheckpoint?.Invoke(shutdown);timeout.CancelAfter(TimeSpan.FromMinutes(2));}else BackgroundCheckpoint?.Invoke(timeout.Token);var read=await source.ReadAsync(buffer,timeout.Token).ConfigureAwait(false);if(read==0)break;total+=read;if(total>256_000_000)throw new InvalidDataException("LaunchBox catalog exceeds the cache size limit.");await target.WriteAsync(buffer.AsMemory(0,read),timeout.Token).ConfigureAwait(false);}}

            using (var zip = ZipFile.OpenRead(partial))
                if (zip.GetEntry("Metadata.xml") is null) throw new InvalidDataException("LaunchBox catalog is missing Metadata.xml.");
            File.Move(partial, archive, overwrite: true);
        }
        finally { DeletePartial(partial); }
    }

    private Dictionary<string, Entry> Read(Query[] queries)
    {
        var wantedNames = queries.Select(query => query.Name).ToHashSet();
        var pinned = queries.Select(query => query.Spine).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var names = new Dictionary<string, HashSet<uint>>();
        var aliases = new Dictionary<string, HashSet<uint>>();
        var spines = new Dictionary<string, HashSet<uint>>(StringComparer.OrdinalIgnoreCase);
        var candidates = new Dictionary<uint, string>();
        using var zip = ZipFile.OpenRead(archive);

        foreach (var item in ReadRows(zip, includeImages: pinned.Count > 0))
        {
            BackgroundCheckpoint?.Invoke(shutdown);
            if (!uint.TryParse(Field(item, "DatabaseID"), out var id)) continue;
            switch (item.Name.LocalName)
            {
                case "Game":
                    candidates[id] = NormalizePlatform(Field(item, "Platform") ?? "");
                    var name = ShortcutTitleKey(Field(item, "Name") ?? "");
                    if (wantedNames.Contains(name)) Add(names, name, id);
                    break;
                case "GameAlternateName":
                    var alias = ShortcutTitleKey(Field(item, "AlternateName") ?? "");
                    if (wantedNames.Contains(alias)) Add(aliases, alias, id);
                    break;
                case "GameImage":
                    if (Field(item, "Type") == "Box - Spine" && Field(item, "FileName") is { } file && pinned.Contains(file))
                        Add(spines, file, id);
                    break;
            }
        }

        var matched = new Dictionary<string, uint>();
        foreach (var query in queries)
        {
            BackgroundCheckpoint?.Invoke(shutdown);
            var id = query.Id.GetValueOrDefault();
            if (!candidates.ContainsKey(id) && query.Spine is { } spine && spines.TryGetValue(spine, out var bySpine)
                && bySpine.Count == 1) id = bySpine.Single();
            if (!candidates.ContainsKey(id))
                id = FindMatch(names, query) ?? FindMatch(aliases, query) ?? 0;
            if (candidates.ContainsKey(id)) matched[query.Key] = id;
        }

        var entries = ReadEntries(zip, matched.Values.ToHashSet(), shutdown);
        var result = matched.Where(pair => entries.ContainsKey(pair.Value))
            .ToDictionary(pair => pair.Key, pair => entries[pair.Value]);
        log.Write($"LaunchBox supplied metadata for {result.Count} of {queries.Length} library entries.");
        return result;

        uint? FindMatch(Dictionary<string, HashSet<uint>> index, Query query)
        {
            if (!index.TryGetValue(query.Name, out var ids)) return null;
            var possible = ids.Where(id => candidates.TryGetValue(id, out var platform) &&
                (query.Platforms.Length == 0 || query.Platforms.Contains(platform))).Take(2).ToArray();
            if (possible.Length == 0 && query.InferredPlatform && ids.Count == 1) return ids.Single();
            return possible.Length == 1 ? possible[0] : null;
        }
    }

    private Dictionary<uint, Entry> ReadEntries(ZipArchive zip, HashSet<uint> selected, CancellationToken token)
    {
        if (selected.Count == 0) return [];
        var records = new Dictionary<uint, (GameMetadata Metadata, string? Video, string? Title)>();
        var debutsByTitle = new Dictionary<string, (DateOnly? GameCube, DateOnly? N64, DateOnly? Other)>();
        var n64EraPorts = new HashSet<string>();
        var artwork = new Dictionary<uint, Dictionary<SteamArtworkSlot, List<Uri>>>();
        var screenshots = new Dictionary<uint, List<MediaItem>>();
        var spines = new Dictionary<uint, List<SpineImage>>();
        foreach (var item in ReadRows(zip, includeImages: true, ids: selected, token))
        {
            if (!uint.TryParse(Field(item, "DatabaseID"), out var id)) continue;
            if (item.Name.LocalName == "Game")
            {
                var platform = Field(item, "Platform") ?? "";
                var title = Field(item, "Name");
                var release = Field(item, "ReleaseDate") ?? Field(item, "ReleaseYear");
                if (title is not null && platform.Length > 0)
                {
                    var titleKey = ShortcutTitleKey(title);
                    var earliest = ReleaseBound(release, latest: false) ?? DateOnly.MinValue;
                    var debuts = debutsByTitle.GetValueOrDefault(titleKey);
                    var platformKey = NormalizePlatform(platform);
                    switch (platformKey)
                    {
                        case "gamecube": debuts.GameCube = Earlier(debuts.GameCube, earliest); break;
                        case "n64": debuts.N64 = Earlier(debuts.N64, earliest); break;
                        default: debuts.Other = Earlier(debuts.Other, earliest); break;
                    }
                    debutsByTitle[titleKey] = debuts;
                    if (IsN64EraPort(titleKey, platformKey, earliest))
                        n64EraPorts.Add(titleKey);
                }
                if (!selected.Contains(id)) continue;
                records[id] = (new GameMetadata(platform, release, Field(item, "Genres"), Field(item, "Developer"),
                    Field(item, "Publisher"), Field(item, "Overview"))
                {
                    Esrb = Field(item, "ESRB"),
                    MaxPlayers = int.TryParse(Field(item, "MaxPlayers"), out var players) && players > 0 ? players : null
                }, Field(item, "VideoURL"), title);
            }
            else if (Field(item, "FileName") is { Length: > 0 } file && file == Path.GetFileName(file))
            {
                var url = new Uri(ImageServer, Uri.EscapeDataString(file));
                var type = Field(item, "Type");
                if (type == "Box - Spine")
                {
                    if (!spines.TryGetValue(id, out var images)) spines[id] = images = [];
                    var spine = new SpineImage(url, Field(item, "Region"));
                    if (!images.Contains(spine)) images.Add(spine);
                    continue;
                }
                if (type == "Screenshot - Gameplay")
                {
                    if (!screenshots.TryGetValue(id, out var images)) screenshots[id] = images = [];
                    if (images.Count < 12 && images.All(image => image.Source != url))
                        images.Add(new("Gameplay screenshot", url, url));
                    continue;
                }
                SteamArtworkSlot? slot = type switch
                {
                    "Box - Front" => SteamArtworkSlot.Poster,
                    "Banner" => SteamArtworkSlot.Wide,
                    "Fanart - Background" => SteamArtworkSlot.Hero,
                    "Clear Logo" => SteamArtworkSlot.Logo,
                    "Icon" or "Square" => SteamArtworkSlot.Icon,
                    _ => null
                };
                if (slot is not { } artSlot) continue;
                if (!artwork.TryGetValue(id, out var slots)) artwork[id] = slots = [];
                if (!slots.TryGetValue(artSlot, out var urls)) slots[artSlot] = urls = [];
                if (urls.Count < 4 && !urls.Contains(url)) urls.Add(url);
            }
        }

        var entries = new Dictionary<uint, Entry>();
        foreach (var (id, record) in records)
        {
            var items = screenshots.GetValueOrDefault(id) ?? [];
            if (Uri.TryCreate(record.Video, UriKind.Absolute, out var video) && video.Scheme is "https" or "http")
            {
                if (video.Scheme == "http") video = new UriBuilder(video) { Scheme = "https", Port = -1 }.Uri;
                var youtube = LauncherWindow.YouTubeId(video);
                var poster = youtube is null ? null : new Uri($"https://i.ytimg.com/vi/{youtube}/hqdefault.jpg");
                var external = !Path.GetExtension(video.AbsolutePath).Equals(".mp4", StringComparison.OrdinalIgnoreCase);
                items.Add(new("Game video", video, poster, IsTrailer: true, External: external));
            }
            var metadata = record.Metadata;
            var platform = NormalizePlatform(metadata.Platform);
            if (record.Title is { } title && platform is "gamecube" or "n64")
            {
                var titleKey = ShortcutTitleKey(title);
                var releases = debutsByTitle.GetValueOrDefault(titleKey);
                if (platform == "n64" && !n64EraPorts.Contains(titleKey))
                    metadata = metadata with { N64Exclusive = true };
                else if (platform == "gamecube" && ReleaseBound(metadata.ReleaseDate, latest: true) is { } debut &&
                    (releases.Other is null || debut < releases.Other) && (releases.N64 is null || debut < releases.N64))
                    metadata = metadata with { GameCubeLaunchExclusive = true };
            }
            entries[id] = new(id, metadata, items.ToArray(), record.Title,
                artwork.GetValueOrDefault(id)?.ToDictionary(slot => slot.Key, slot => slot.Value.ToArray()),
                PreferredSpines(spines.GetValueOrDefault(id) ?? []));
        }
        return entries;

        static DateOnly Earlier(DateOnly? existing, DateOnly candidate) =>
            existing is { } previous && previous < candidate ? previous : candidate;
    }

    private static bool IsN64EraPort(string titleKey, string platform, DateOnly earliest)
    {
        // The corner represents exclusivity during the N64's original retail run, which ended in 2002.
        if (earliest.Year > 2002 || platform is "" or "n64" or "nintendo64dd") return false;

        // Perfect Dark on Game Boy Color was a separate game with the same title.
        if (titleKey == "perfectdark" && platform == "gbc") return false;

        // Some modern reissues have no release date in LaunchBox.
        return earliest != DateOnly.MinValue || platform is not (
            "ds" or "3ds" or "wii" or "wiiu" or "switch" or "switch2" or
            "xbox360" or "xboxone" or "xboxseries" or "ps3" or "ps4" or "ps5" or "psp" or "psvita");
    }

    private static DateOnly? ReleaseBound(string? release, bool latest)
    {
        if (DateOnly.TryParseExact(release, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return date;
        // A year alone only establishes order when the release windows do not overlap.
        if (release?.Length == 4 && int.TryParse(release, out var year) && year is >= 1 and <= 9999)
            return latest ? new DateOnly(year, 12, 31) : new DateOnly(year, 1, 1);
        return null;
    }

    private IEnumerable<XElement> ReadRows(ZipArchive zip, bool includeImages, HashSet<uint>? ids = null,
        CancellationToken token = default)
    {
        using var stream = (zip.GetEntry("Metadata.xml") ?? throw new InvalidDataException("Missing Metadata.xml.")).Open();
        using var xml = XmlReader.Create(stream, new XmlReaderSettings { IgnoreWhitespace = true, DtdProcessing = DtdProcessing.Prohibit });
        xml.MoveToContent();
        xml.Read();
        var checkedRecords = 0;
        while (!xml.EOF)
        {
            if (++checkedRecords % 2048 == 0)
            {
                BackgroundCheckpoint?.Invoke(shutdown);
                shutdown.ThrowIfCancellationRequested();
                token.ThrowIfCancellationRequested();
            }
            if (xml.NodeType != XmlNodeType.Element || xml.Depth != 1) { xml.Read(); continue; }
            var kind = xml.LocalName;
            if (kind != "Game" && !(kind == "GameImage" && includeImages) && !(kind == "GameAlternateName" && ids is null))
            { xml.Skip(); continue; }
            if (ids is not null && kind == "GameImage")
            {
                // Image rows start with DatabaseID. Skip unrelated artwork without building its XML tree.
                xml.Read();
                if (xml.NodeType == XmlNodeType.Element && xml.LocalName == "DatabaseID"
                    && uint.TryParse(xml.ReadElementContentAsString(), out var id) && ids.Contains(id))
                {
                    var image = new XElement("GameImage", new XElement("DatabaseID", id));
                    while (xml.Depth > 1)
                    {
                        if (xml.NodeType == XmlNodeType.Element && xml.LocalName is "Type" or "FileName" or "Region")
                            image.Add(new XElement(xml.LocalName, xml.ReadElementContentAsString()));
                        else xml.Read();
                    }
                    yield return image;
                }
                else while (xml.Depth > 1 && !xml.EOF) xml.Read();
                if (xml.NodeType == XmlNodeType.EndElement) xml.Read();
                continue;
            }
            yield return (XElement)XNode.ReadFrom(xml);
        }
    }

    private static string? Field(XElement item, string field) =>
        ((string?)item.Element(field))?.Trim() is { Length: > 0 } value ? value : null;

    private static string NormalizeTitle(string title) =>
        Normalize(title.Replace("&", "and").Replace("™", "").Replace("®", "").Replace("℠", "")) switch
        {
            "batmanarkhamcitygoty" => "batmanarkhamcitygameoftheyearedition",
            "grandtheftautovlegacy" => "grandtheftautov",
            "pokemonlegendszanintendoswitch2edition" => "pokemonlegendsza",
            var normalized => normalized
        };

    private static string NormalizePlatform(string platform) => Normalize(platform) switch
    {
        "steam" or "microsoftwindows" or "pcwindows" or "pc" => "windows",
        "nonsteamshortcut" => "",
        "gba" or "gameboyadvance" or "nintendogameboyadvance" => "gba",
        "gbc" or "gameboycolor" or "nintendogameboycolor" => "gbc",
        "gb" or "gameboy" or "nintendogameboy" => "gb",
        "nes" or "nintendoentertainmentsystem" => "nes",
        "snes" or "supernintendo" or "supernintendoentertainmentsystem" => "snes",
        "n64" or "nintendo64" => "n64",
        "ds" or "nintendods" => "ds",
        "3ds" or "nintendo3ds" => "3ds",
        "gamecube" or "nintendogamecube" => "gamecube",
        "switch" or "nintendoswitch" => "switch",
        "switch2" or "nintendoswitch2" => "switch2",
        "wii" or "nintendowii" => "wii",
        "wiiu" or "nintendowiiu" => "wiiu",
        "xbox" or "microsoftxbox" => "xbox",
        "xbox360" or "microsoftxbox360" => "xbox360",
        "xboxone" or "microsoftxboxone" => "xboxone",
        "xboxseries" or "microsoftxboxseriesxs" => "xboxseries",
        "playstation" or "ps1" or "sonyplaystation" => "ps1",
        "ps2" or "sonyplaystation2" => "ps2",
        "ps3" or "sonyplaystation3" => "ps3",
        "ps4" or "sonyplaystation4" => "ps4",
        "ps5" or "sonyplaystation5" => "ps5",
        "psp" or "sonypsp" or "sonyplaystationportable" => "psp",
        "psvita" or "sonyplaystationvita" => "psvita",
        "genesis" or "megadrive" or "segagenesis" or "segamegadrive" => "genesis",
        "dreamcast" or "segadreamcast" => "dreamcast",
        "saturn" or "segasaturn" => "saturn",
        "mastersystem" or "segamastersystem" => "mastersystem",
        "gamegear" or "segagamegear" => "gamegear",
        var normalized => normalized
    };

    private static void Add(Dictionary<string, HashSet<uint>> index, string name, uint id)
    {
        if (!index.TryGetValue(name, out var ids)) index[name] = ids = [];
        ids.Add(id);
    }

    private static void DeletePartial(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static string Normalize(string name)
    {
        var builder = new StringBuilder(name.Length);
        foreach (var character in name.Normalize(NormalizationForm.FormKD))
            if (char.IsLetterOrDigit(character)) builder.Append(char.ToLower(character, CultureInfo.InvariantCulture));
        return builder.ToString();
    }
}
