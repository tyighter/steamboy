using System.Globalization;
using System.Text.Json;

namespace FakeSteam.Steam;

public sealed record SteamCollection(string Id, string Name, IReadOnlyList<Game> Games)
{
    internal const string InstalledSteamId = "steamboy:installed-steam";
    internal const string PcGamesId = "steamboy:pc-games";
    internal bool IsInstalledSteam => Id == InstalledSteamId;
    internal string? ConsolePlatform { get; init; }
    internal string? SteamName { get; init; }
}

internal sealed class SteamHome(LauncherLog log)
{
    private sealed record CollectionData(string Id, string Name, HashSet<uint> Added, HashSet<uint> Removed, bool InstalledOnly);

    public (IReadOnlyList<Game> Recent, IReadOnlyList<SteamCollection> Collections) Read(
        string root, string? account, IReadOnlyList<Game> games, Settings settings)
    {
        Dictionary<string, object>? config = null;
        if (account is not null)
            Try(() => config = KeyValues.ReadText(Path.Combine(account, "config", "localconfig.vdf"))
                .Get<Dictionary<string, object>>("UserLocalConfigStore"), "account config");

        var apps = config?.Get<Dictionary<string, object>>("Software")?.Get<Dictionary<string, object>>("Valve")
            ?.Get<Dictionary<string, object>>("Steam")?.Get<Dictionary<string, object>>("apps");
        var played = new Dictionary<uint, ulong>();
        if (apps is not null)
            foreach (var (key, data) in apps)
                if (uint.TryParse(key, out var id) && data is Dictionary<string, object> entry &&
                    ulong.TryParse(entry.Get<string>("LastPlayed"), out var timestamp) && timestamp > 0)
                    played[id] = timestamp;

        var collections = new Dictionary<string, CollectionData>(StringComparer.Ordinal);
        var web = config?.Get<Dictionary<string, object>>("WebStorage")?.Get<string>("user-collections");
        if (!string.IsNullOrWhiteSpace(web))
            Try(() =>
            {
                using var local = JsonDocument.Parse(web);
                foreach (var property in local.RootElement.EnumerateObject())
                    Merge(property.Name, property.Value, incomingIsCloud: false);
            }, "local collection cache");
        if (account is not null)
        {
            var path = Path.Combine(account, "config", "cloudstorage", "cloud-storage-namespace-1.json");
            if (File.Exists(path)) Try(() =>
            {
                using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var cloud = JsonDocument.Parse(stream);
                const string prefix = "user-collections.";
                foreach (var row in cloud.RootElement.EnumerateArray())
                {
                    if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() != 2 ||
                        row[0].ValueKind != JsonValueKind.String || row[0].GetString() is not { } key ||
                        !key.StartsWith(prefix, StringComparison.Ordinal) || row[1].ValueKind != JsonValueKind.Object)
                        continue;
                    var id = key[prefix.Length..];
                    if (row[1].TryGetProperty("is_deleted", out var deleted) && deleted.ValueKind == JsonValueKind.True)
                    { collections.Remove(id); continue; }
                    if (String(row[1], "value") is not { Length: > 0 } value) continue;
                    Try(() => { using var item = JsonDocument.Parse(value); Merge(id, item.RootElement, true); }, "collection");
                }
            }, "cloud collection cache");
        }

        var wanted = collections.Values.SelectMany(collection => collection.Added).Concat(played.Keys)
            .Concat(games.Select(game => game.ArtworkId)).Where(id => id < 0x80000000).ToHashSet();
        Dictionary<uint, (string Name, string Type)> catalog = new();
        Try(() => catalog = AppCatalog.Read(Path.Combine(root, "appcache", "appinfo.vdf"), wanted), "app cache");
        var known = games.GroupBy(game => game.ArtworkId).ToDictionary(group => group.Key, group => group.First());
        foreach (var (id, app) in catalog)
        {
            var key = $"steam:{id}";
            settings.Games.TryGetValue(key, out var edit);
            if (string.Equals(app.Type, "Game", StringComparison.OrdinalIgnoreCase) && edit?.Hidden != true)
                known.TryAdd(id, new Game(key, edit?.Title ?? app.Name, id, id, false));
        }

        var hidden = collections.GetValueOrDefault("hidden")?.Added.Except(collections["hidden"].Removed).ToHashSet() ?? [];
        var installed = games.Where(game => game.IsShortcut || game.InstallDirectory is not null)
            .Select(game => game.ArtworkId).ToHashSet();
        var recent = known.Values.Where(game => !hidden.Contains(game.ArtworkId))
            .Where(game => game.IsShortcut || !catalog.TryGetValue(game.ArtworkId, out var app) ||
                string.Equals(app.Type, "Game", StringComparison.OrdinalIgnoreCase))
            .Select(game => (Game: game, Played: game.IsShortcut || account is null
                ? ulong.TryParse(game.LastPlayed, out var timestamp) ? timestamp : 0
                : played.GetValueOrDefault(game.ArtworkId)))
            .Where(item => item.Played > 0)
            .OrderByDescending(item => item.Played).ThenBy(item => item.Game.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(item => item.Game).ToArray();

        var steamGames = games.Where(game => !game.IsShortcut && game.InstallDirectory is not null &&
                !hidden.Contains(game.ArtworkId) &&
                (!catalog.TryGetValue(game.ArtworkId, out var app) || string.Equals(app.Type, "Game", StringComparison.OrdinalIgnoreCase)))
            .OrderBy(game => game.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        var result = collections.Values.Where(collection => collection.Id != "hidden" && collection.Name.Length > 0)
            .Select(collection => new SteamCollection(collection.Id, collection.Name,
                (collection.InstalledOnly ? collection.Added.Concat(installed) : collection.Added)
                    .Except(collection.Removed).Except(hidden).Where(known.ContainsKey).Select(id => known[id])
                    .OrderBy(game => game.Name, StringComparer.CurrentCultureIgnoreCase).ToArray()))
            .Where(collection => collection.Id != "favorite" || collection.Games.Count > 0)
            .Append(new(SteamCollection.InstalledSteamId, "Steam", steamGames))
            .OrderBy(collection => !collection.IsInstalledSteam && !ConsoleCollections.IsConsole(collection.Name))
            .ThenBy(collection => collection.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        log.Write($"Home loaded {recent.Length} played games and {result.Length} collections.");
        return (recent, result);

        void Merge(string id, JsonElement entry, bool incomingIsCloud)
        {
            if (entry.ValueKind != JsonValueKind.Object) return;
            var name = String(entry, "name") ?? "";
            var added = Ids(entry, "added");
            var removed = Ids(entry, "removed");
            var filter = IsInstalledFilter(entry);
            if (collections.TryGetValue(id, out var existing))
            {
                added.UnionWith(existing.Added);
                removed.UnionWith(existing.Removed);
                if (!incomingIsCloud || name.Length == 0) name = existing.Name;
                filter |= existing.InstalledOnly;
            }
            collections[id] = new CollectionData(id, name, added, removed, filter);
        }
    }

    private static bool IsInstalledFilter(JsonElement entry)
    {
        if (!entry.TryGetProperty("filterSpec", out var spec) || spec.ValueKind != JsonValueKind.Object ||
            !spec.TryGetProperty("filterGroups", out var groups) || groups.ValueKind != JsonValueKind.Array ||
            groups.GetArrayLength() < 2 || !string.IsNullOrEmpty(String(spec, "strSearchText"))) return false;
        for (var i = 0; i < groups.GetArrayLength(); i++)
        {
            if (!groups[i].TryGetProperty("rgOptions", out var options) || options.ValueKind != JsonValueKind.Array)
                return false;
            if (i == 1 ? options.GetArrayLength() != 1 || !options[0].TryGetInt32(out var value) || value != 2
                : options.GetArrayLength() != 0) return false;
        }
        return true;
    }

    private static string? String(JsonElement entry, string key) =>
        entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty(key, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static HashSet<uint> Ids(JsonElement entry, string key)
    {
        var ids = new HashSet<uint>();
        if (!entry.TryGetProperty(key, out var values) || values.ValueKind != JsonValueKind.Array) return ids;
        foreach (var value in values.EnumerateArray())
        {
            if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var id) ||
                value.ValueKind == JsonValueKind.String && long.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out id))
                ids.Add(unchecked((uint)id));
        }
        return ids;
    }

    private void Try(Action read, string source)
    {
        try { read(); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        { log.Write($"Could not read Steam {source}: {ex.Message}"); }
    }
}

internal static class ConsoleCollections
{
    private static readonly Dictionary<string, string> AlternateNames = new()
    {
        ["nonsteamshortcuts"] = "nonsteam", ["nonsteamgames"] = "nonsteam",
        ["epicgames"] = "epic", ["epicgamesstore"] = "epic",
        ["nintendoentertainmentsystem"] = "nes", ["gameboy"] = "gb", ["nintendogameboy"] = "gb",
        ["supernintendo"] = "snes", ["supernintendoentertainmentsystem"] = "snes",
        ["nintendo64"] = "n64", ["gameboyadvance"] = "gba", ["nintendogameboyadvance"] = "gba",
        ["gameboycolor"] = "gbc", ["nintendogameboycolor"] = "gbc", ["gameboycolour"] = "gbc", ["nintendogameboycolour"] = "gbc",
        ["nintendods"] = "ds", ["nintendo3ds"] = "3ds", ["nintendogamecube"] = "gamecube",
        ["nintendowii"] = "wii", ["nintendowiiu"] = "wiiu",
        ["nintendoswitch"] = "switch", ["nintendoswitch2"] = "switch2",
        ["playstation"] = "ps1", ["playstation1"] = "ps1", ["sonyplaystation"] = "ps1", ["sonyplaystation1"] = "ps1", ["psx"] = "ps1",
        ["playstation2"] = "ps2", ["sonyplaystation2"] = "ps2",
        ["playstation3"] = "ps3", ["sonyplaystation3"] = "ps3",
        ["playstation4"] = "ps4", ["sonyplaystation4"] = "ps4",
        ["playstation5"] = "ps5", ["sonyplaystation5"] = "ps5",
        ["playstationportable"] = "psp", ["sonyplaystationportable"] = "psp", ["sonypsp"] = "psp",
        ["vita"] = "psvita", ["playstationvita"] = "psvita", ["sonyplaystationvita"] = "psvita", ["sonypsvita"] = "psvita",
        ["microsoftxbox"] = "xbox", ["microsoftxbox360"] = "xbox360", ["360"] = "xbox360", ["microsoftxboxone"] = "xboxone",
        ["microsoftxboxseries"] = "xboxseries", ["xboxseriesxs"] = "xboxseries",
        ["megadrive"] = "genesis", ["segamegadrive"] = "genesis", ["segagenesis"] = "genesis",
        ["segasaturn"] = "saturn", ["segadreamcast"] = "dreamcast",
        ["segamastersystem"] = "mastersystem", ["segagamegear"] = "gamegear"
    };

    public static string Key(string name)
    {
        var key = string.Concat(name.Where(char.IsLetterOrDigit)).ToLowerInvariant();
        return AlternateNames.GetValueOrDefault(key, key);
    }

    internal static IEnumerable<string> Aliases(string platform) =>
        AlternateNames.Where(pair => pair.Value == platform).Select(pair => pair.Key).Append(platform);

    public static bool HasSharpCorners(string platform) => Key(platform) is "gba" or "snes" or "n64";

    public static bool IsConsole(string name)
    {
        var key = Key(name);
        return key is "nonsteam" or EpicLibrary.Key || CollectionRoles.Platforms.Contains(key);
    }
}
