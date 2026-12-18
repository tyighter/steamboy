using System.Globalization;
using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FakeSteam.Steam;

namespace FakeSteam.Presentation;

public sealed record GameArt(string? Cover, string? Spine, double Depth, GameMetadata Metadata,
    int SpineRotation = 0, bool SpineLogo = false, string? RightSide = null, string? TopSide = null,
    bool CustomSpine = false, SpineAlignment Alignment = default, int RightSideRotation = 0,
    CaseSideEdits SideEdits = default);

public readonly record struct SpineAlignment(double ScaleXDelta, double ScaleYDelta, double X, double Y);
public readonly record struct CaseSideEdits(SpineAlignment Right, SpineAlignment Top, int TopRotation);

public sealed record GameMetadata(string Platform, string? ReleaseDate, string? Genre,
    string? Developer, string? Publisher, string? Description)
{
    public string? Esrb { get; init; }
    public int? MaxPlayers { get; init; }
    [System.Text.Json.Serialization.JsonInclude]
    internal bool GameCubeLaunchExclusive { get; init; }
    [System.Text.Json.Serialization.JsonInclude]
    internal bool N64Exclusive { get; init; }
    public string Summary => string.Join("   ·   ", new[] { Platform, ReleaseDate, Genre }
        .Where(value => !string.IsNullOrWhiteSpace(value)));
}

public sealed partial class ThemeAssets
{
    private readonly Settings settings;
    private readonly Dictionary<uint, (string Path, double Depth, int Rotation, bool Logo)> spines = new();
    private readonly SteamPosters posters;
    private readonly CoverOverlays overlays;
    private sealed record CollectionArtwork(IReadOnlyList<SteamCollection> Collections,
        Dictionary<string, string[]> Platforms, HashSet<string> PokemonMembers)
    {
        public ConcurrentDictionary<string, string> Templates { get; } = new();
    }
    private volatile CollectionArtwork collectionArtwork = new([], new(), new());
    private SteamCollection? pcAppearanceCollection;
    internal IReadOnlyList<SteamCollection> ArtworkCollections => collectionArtwork.Collections;
    private volatile HashSet<string> overlayExcludedGames = [];
    private readonly record struct BoxAppearance(CollectionBoxType? Type, bool? ColoredSides);
    private sealed record BoxPreferences(Dictionary<string, BoxAppearance> Collections, Dictionary<string, BoxAppearance> Games);
    private volatile BoxPreferences boxPreferences = new(new(), new());
    private volatile Dictionary<string, string> collectionImageOverrides = new();
    private readonly ConcurrentDictionary<string, string> cartridgeTemplates = new(StringComparer.Ordinal);
    internal Func<Game, GameMetadata?>? CoverMetadata { get; set; }
    internal volatile bool CoverOverlaysEnabled;
    internal volatile bool PcCoverOverlaysEnabled = true;
    internal int SpineWidthPixels { get; set; }
    internal double SpineDepth(double configuredDepth) => SpineWidthPixels == 0 ? configuredDepth : SpineWidthPixels * (1.6 / 600);
    internal bool CartridgeMediaEnabled { get; set; } = true;
    internal int CoverRevision { get; set; }
    internal int CollectionRevision { get; set; }
    private readonly BoundedCache<(string Path,int Width,long Stamp),Lazy<BitmapSource?>> boxImages;
    internal long CachedArtworkBytes=>boxImages.Bytes;
    private readonly JsonElement metadata;
    private readonly JsonElement spineSources;
    internal CollectionRoles Roles { get; private set; }
    private readonly Dictionary<string,string> noSteamLogoCovers = new(StringComparer.Ordinal);
    internal bool NoSteamLogos { get; set; }
    private readonly string collectionCoverDirectory;
    private readonly Dictionary<string, string> collectionCovers = new(StringComparer.Ordinal);
    public string? Wallpaper { get; }
    public string? Poster { get; }
    internal string AdventureImportDirectory => Path.Combine(ImageFilePicker.FindProjectDirectory(settings),"assets","Adventure","Imported");
    internal string CartridgeDirectory => Path.Combine(ImageFilePicker.FindProjectDirectory(settings),"assets","Cartridges");
    internal static string PackagedCartridgeDirectory => Path.Combine(AppContext.BaseDirectory, "assets", "Cartridges");
    internal string CartridgeTemplatesPath => Path.Combine(settings.BaseDirectory, "cartridge-templates.json");
    internal string? CartridgeOverride(Game game) =>
        cartridgeTemplates.GetValueOrDefault(game.Key) is { } template && CartridgeVisual.IsMediaTemplate(template) ? template : null;

    internal void RememberCartridgeOverride(Game game, string? template)
    {
        if (template is null) cartridgeTemplates.TryRemove(game.Key, out _);
        else cartridgeTemplates[game.Key] = template;
    }

    public ThemeAssets(Settings settings, SteamLibrary library, LauncherLog log)
        : this(settings, library, log, null) { }

    internal ThemeAssets(Settings settings, SteamLibrary library, LauncherLog log, ThemeAssets? previous)
    {
        // A return scan updates the catalog while the details page is still on
        // screen. Path, decode width and file timestamp already identify edits.
        boxImages = previous?.boxImages ?? new(96, 128L * 1024 * 1024);
        this.settings = settings;Roles=new CollectionRoles(settings);
        TryRead(MediaCropPath, text => mediaCrops = JsonSerializer.Deserialize<Dictionary<string, MediaAppearance>>(text) ?? new());
        var consolePreferences = ConsolePreferences.Load(settings, library.UserDirectory);
        TryRead(CartridgeTemplatesPath, text =>
        {
            var saved = JsonSerializer.Deserialize<Dictionary<string, string>>(text);
            if (saved is null) return;
            foreach (var (gameKey, template) in saved)
                if (!string.IsNullOrWhiteSpace(template)) cartridgeTemplates[gameKey] = template;
        });
        posters = new SteamPosters(settings, library, log);
        var collectionEdits = new CollectionEdits(settings, library.UserDirectory);
        UpdateArtworkCollections(library.Collections, collectionEdits);
        ReloadCollectionImages(collectionEdits);
        var overlayRoot = Path.Combine(ImageFilePicker.FindProjectDirectory(settings), "assets", "overlays");
        if (!Directory.Exists(overlayRoot)) overlayRoot = Path.Combine(AppContext.BaseDirectory, "assets", "overlays");
        if (!Directory.Exists(overlayRoot)) overlayRoot = Path.Combine(AppContext.BaseDirectory, "overlays");
        overlays = new CoverOverlays(overlayRoot, Path.Combine(settings.BaseDirectory, "image-cache", "cover-overlays"), log);
        TryRead(N64BadgePreferences, text =>
            n64BadgeOverrides = JsonSerializer.Deserialize<Dictionary<string, string[]>>(text) ?? []);
        var root = settings.ThemePath is { } theme ? settings.Resolve(theme) :
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "homebrew", "themes", "3D Game Boxes");
        LoadSpineLibrary(root,log);
        var legacy = Path.Combine(root, "spines.css");
        TryRead(legacy, text =>
        {
            foreach (Match block in Regex.Matches(text, "data-id=\"(\\d+)\"[^{}]+\\{([^}]+)\\}"))
            {
                var declarations = block.Groups[2].Value;
                var image = Regex.Match(declarations, "spines/([^\"/]+)");
                var depth = Regex.Match(declarations, "--game-box-depth:\\s*([0-9.]+)cqh");
                if (!image.Success || !uint.TryParse(block.Groups[1].Value, out var id)) continue;
                var scale = double.TryParse(depth.Groups[1].Value, CultureInfo.InvariantCulture, out var amount)
                    ? Math.Clamp(amount * .025, .12, .48) : .22;
                var turn = Regex.Match(declarations, "--game-box-print-turn:\\s*(90|180|270|-90)deg");
                var rotation = turn.Success ? int.Parse(turn.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
                var logo = Regex.IsMatch(declarations, "--game-box-print-size:\\s*contain\\b");
                spines[id] = (Path.Combine(root, "spines", Uri.UnescapeDataString(image.Groups[1].Value)), scale, rotation, logo);
            }
        });

        JsonElement imported = default;
        TryRead(Path.Combine(root, "game-metadata.json"), text =>
        {
            using var json = JsonDocument.Parse(text);
            imported = json.RootElement.Clone();
        });
        metadata = imported;
        imported = default;
        TryRead(Path.Combine(root, "spine-sources.json"), text =>
        {
            using var json = JsonDocument.Parse(text);
            imported = json.RootElement.Clone();
        });
        spineSources = imported;

        var projectAssets = Path.Combine(ImageFilePicker.FindProjectDirectory(settings), "assets");
        var packagedAssets = Path.Combine(AppContext.BaseDirectory, "assets");
        IndexXmbConsoleIcons(projectAssets, packagedAssets, log);
        var coverFolder = new[] { Path.Combine(projectAssets, "Collection Covers"),
            Path.Combine(packagedAssets, "Collection Covers"), Path.Combine(root, "Collection Covers") }
            .FirstOrDefault(Directory.Exists) ?? Path.Combine(projectAssets, "Collection Covers");
        collectionCoverDirectory=coverFolder;
        NoSteamLogos = consolePreferences.NoSteamLogos;
        var logoFreeFolder = new[] { Path.Combine(projectAssets, "no steam logos"), Path.Combine(packagedAssets, "no steam logos") }
            .FirstOrDefault(Directory.Exists);
        if (logoFreeFolder is not null)
            foreach (var file in Directory.EnumerateFiles(logoFreeFolder, "*.png"))
                noSteamLogoCovers[ConsoleCollections.Key(Path.GetFileNameWithoutExtension(file))] = file;
        TryRead(Path.Combine(coverFolder, "collections.json"), text =>
        {
            using var json = JsonDocument.Parse(text);
            if (json.RootElement.ValueKind != JsonValueKind.Array) return;
            foreach (var item in json.RootElement.EnumerateArray())
                if (Value(item, "id") is { } id && Value(item, "file") is { } file && Path.GetFileName(file) == file)
                    collectionCovers[id] = Path.Combine(coverFolder, file);
        });

        var wallpaperDir = Path.Combine(root, "Wallpapers");
        string? selected = null;
        TryRead(Path.Combine(wallpaperDir, "wallpaper.json"), text =>
        {
            using var json = JsonDocument.Parse(text);
            var file = Value(json.RootElement, "file");
            if (!string.IsNullOrEmpty(file) && Path.GetFileName(file) == file)
                selected = Path.Combine(wallpaperDir, file);
        });
        Wallpaper = settings.Wallpaper is { } wallpaper ? settings.Resolve(wallpaper) : selected;
        Poster = File.Exists(Path.Combine(wallpaperDir, "home-wallpaper.jpg"))
            ? Path.Combine(wallpaperDir, "home-wallpaper.jpg") : null;

        void TryRead(string path, Action<string> parse)
        {
            if (!File.Exists(path)) return;
            try { parse(File.ReadAllText(path)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
            { log.Write($"Could not import theme asset {Path.GetFileName(path)}: {ex.Message}"); }
        }
    }

    internal static string CollectionFileKey(string value)=>new(value.Normalize(System.Text.NormalizationForm.FormD).Where(c=>CharUnicodeInfo.GetUnicodeCategory(c)!=UnicodeCategory.NonSpacingMark&&char.IsLetterOrDigit(c)).Select(char.ToUpperInvariant).ToArray());

    public BitmapSource? CollectionImage(SteamCollection collection) => BoxImage(CollectionCover(collection),-1);

    internal string CasePlatform(Game game, IReadOnlyList<SteamCollection>? collections = null)
    {
        if (settings.Games.TryGetValue(game.Key, out var edit) && !string.IsNullOrWhiteSpace(edit.Platform))
            return ConsoleCollections.Key(edit.Platform);
        var snapshot = collectionArtwork;
        var platforms = collections is null || ReferenceEquals(collections, snapshot.Collections)
            ? snapshot.Platforms.GetValueOrDefault(game.Key) ?? []
            : collections.Where(collection => collection.Games.Any(member => member.Key == game.Key))
                .Select(Roles.Platform).OfType<string>().Where(CollectionRoles.Platforms.Contains).Distinct().ToArray();
        if (platforms.Contains("switch2")) return "switch2";
        if (platforms.Contains("xbox360")) return "xbox360";
        return platforms.Length == 1 ? platforms[0] : ConsoleCollections.Key(CatalogPlatform(game).Platform);
    }

    internal string SearchPlatform(Game game)
    {
        // Use the same per-game override and console roles as the case, even for
        // native Steam releases filed under a console and recomp shortcuts.
        var key = CasePlatform(game);
        if (key is "" or "nonsteam" or "nonsteamshortcut" && game.IsShortcut &&
            CoverMetadata?.Invoke(game)?.Platform is { } matched)
            key = ConsoleCollections.Key(matched);

        if (CollectionRoles.Platforms.Contains(key))
        {
            var collection = ArtworkCollections.FirstOrDefault(c => Roles.Platform(c) == key &&
                (c.ConsolePlatform == key || ConsoleCollections.Key(c.Name) == key));
            return collection?.Name ?? ShortcutConsole.All.First(console => console.Key == key).Name;
        }
        if (game.EpicAppId is not null) return "Epic Games";
        return GetMetadata(game).Platform;
    }

    internal Func<Game, SteamArtworkSlot, string?>? MatchedArtwork { get; set; }
    public string? SteamArt(Game game, SteamArtworkSlot slot)
    {
        if (slot != SteamArtworkSlot.Square) return posters.Find(game, slot) ?? MatchedArtwork?.Invoke(game, slot);
        var path = SquareArtworkPath(settings, game);
        return File.Exists(path) ? path : null;
    }

    internal static string SquareArtworkPath(Settings settings, Game game) => Path.Combine(
        SteamPosters.LocalRoot(settings), "square",
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(game.Key))) + ".png");
    internal string? SteamArtForExport(Game game, SteamArtworkSlot slot) => posters.FindForExport(game, slot);
    internal void RememberSteamArtwork(Game game, SteamArtworkSlot slot, string file) => posters.Remember(game, slot, file);

    internal void ReloadOverlayExclusions(CollectionEdits edits) =>
        overlayExcludedGames = edits.OverlayExclusions(AppearanceCollections());

    private IEnumerable<SteamCollection> AppearanceCollections() => pcAppearanceCollection is { } pc
        ? collectionArtwork.Collections.Append(pc) : collectionArtwork.Collections;

    internal void UpdateArtworkCollections(IReadOnlyList<SteamCollection> collections, CollectionEdits edits,
        CollectionRoles? roles = null, SteamCollection? pcCollection = null)
    {
        if (roles is not null) Roles = roles;
        pcAppearanceCollection = pcCollection;
        var platforms = collections.Select(collection => (Collection: collection, Platform: Roles.Platform(collection)))
            .Where(item => item.Platform is not null && CollectionRoles.Platforms.Contains(item.Platform))
            .SelectMany(item => item.Collection.Games.Select(game => (game.Key, Platform: item.Platform!)))
            .GroupBy(item => item.Key).ToDictionary(group => group.Key, group => group.Select(item => item.Platform).Distinct().ToArray());
        var pokemon = collections.Where(CollectionEdits.IsPokemon).SelectMany(collection => collection.Games)
            .Select(game => game.Key).ToHashSet();
        collectionArtwork = new(collections, platforms, pokemon);
        ReloadOverlayExclusions(edits);
        ReloadBoxAppearance(edits);
    }

    internal void ReloadBoxAppearance(CollectionEdits edits)
    {
        var selected = edits.BoxAppearance().Where(pair => pair.Value is { BoxType: not null } or { CoverColoredSides: not null })
            .ToDictionary(pair => pair.Key, pair => new BoxAppearance(
                pair.Value.BoxType is { } type && Enum.IsDefined(type) ? type : null, pair.Value.CoverColoredSides));
        var games = new Dictionary<string, BoxAppearance>();
        foreach (var collection in AppearanceCollections().Where(collection => selected.ContainsKey(collection.Id))
            .OrderBy(Roles.IsConsole).ThenBy(collection => collection.Id, StringComparer.Ordinal))
        {
            var appearance = selected[collection.Id];
            foreach (var game in collection.Games)
            {
                var inherited = games.GetValueOrDefault(game.Key);
                games[game.Key] = new(inherited.Type ?? appearance.Type, inherited.ColoredSides ?? appearance.ColoredSides);
            }
        }
        boxPreferences = new(selected, games);
    }

    internal (CollectionBoxType Type, bool CoverColoredSides) BoxStyle(Game game, SteamCollection? collection = null)
    {
        var current = boxPreferences;
        var fallback = current.Games.GetValueOrDefault(game.Key);
        var pokemon = PokemonCollectionMember(game);
        var active = collection is null ? default : current.Collections.GetValueOrDefault(collection.Id);
        var activePokemon = pokemon && collection is not null && CollectionEdits.IsPokemon(collection);
        if (collection is not null && (active != default || activePokemon) &&
            !collection.Games.Any(member => member.Key == game.Key))
        {
            active = default;
            activePokemon = false;
        }
        return (active.Type ?? fallback.Type ?? (pokemon ? CollectionBoxType.Cardboard : CollectionBoxType.Default),
            active.ColoredSides ?? (activePokemon ? true : fallback.ColoredSides ?? pokemon));
    }

    internal bool HasSharpBoxCorners(Game game, CollectionBoxType type) => type switch
    {
        CollectionBoxType.Cardboard => true,
        CollectionBoxType.Clamshell => false,
        _ => CatalogPlatform(game).Platform.Split([';', '|', ',']).Any(ConsoleCollections.HasSharpCorners)
    };

    internal void ReloadCollectionImages(CollectionEdits edits) => collectionImageOverrides = edits.ImageOverrides();

    internal double? PosterArtworkAspect(Game game)
    {
        if (!CoverOverlaysEnabled || overlayExcludedGames.Contains(game.Key)) return null;
        var key = CoverTemplate(game);
        if (SkipPcOverlay(game, key)) return null;
        return overlays.ArtworkAspect(key == "nonsteam" ? "non-steam" : key);
    }

    internal string? CoverArt(Game game)
    {
        var poster = SteamArt(game, SteamArtworkSlot.Poster);
        if (poster is null || !CoverOverlaysEnabled || overlayExcludedGames.Contains(game.Key)) return poster;
        var key = CoverTemplate(game);
        if (SkipPcOverlay(game, key)) return poster;
        var metadata = OverlayMetadata(game);
        if (key == "gamecube" && metadata.GameCubeLaunchExclusive)
            return overlays.ApplyGameCubeExclusive(poster, metadata);
        if (key != "n64") return overlays.Apply(poster, key == "nonsteam" ? "non-steam" : key, metadata);
        var custom = N64BadgeOverride(game);
        return overlays.ApplyN64(poster, metadata, custom ?? AutomaticN64Badges(game, metadata), preserveBaked: custom is null);
    }

    private bool SkipPcOverlay(Game game, string key) => !PcCoverOverlaysEnabled &&
        (key is "nonsteam" or EpicLibrary.Key || key == "default" && (!game.IsShortcut ||
            ConsoleCollections.Key(CasePlatform(game)) is "pc" or "windows" or "steam"));

    private string CoverTemplate(Game game)
    {
        var snapshot = collectionArtwork;
        return snapshot.Templates.GetOrAdd(game.Key, _ => CartridgeVisual.PlatformTemplate(game, this, snapshot.Collections));
    }

    internal bool HasDefaultCoverFrame(Game game, string? cover)
    {
        if (!CoverOverlaysEnabled || cover is null || overlayExcludedGames.Contains(game.Key)) return false;
        var key = CoverTemplate(game);
        return !SkipPcOverlay(game, key) && overlays.UsesDefaultFrame(key == "nonsteam" ? "non-steam" : key) &&
            !string.Equals(cover, SteamArt(game, SteamArtworkSlot.Poster), StringComparison.OrdinalIgnoreCase);
    }

    private GameMetadata OverlayMetadata(Game game)
    {
        var imported = GetMetadata(game);
        var catalog = CoverMetadata?.Invoke(game);
        return catalog is null ? imported : catalog with
        {
            ReleaseDate = catalog.ReleaseDate ?? imported.ReleaseDate,
            Esrb = catalog.Esrb ?? imported.Esrb,
            Description = catalog.Description ?? imported.Description,
            MaxPlayers = catalog.MaxPlayers ?? imported.MaxPlayers
        };
    }

    public GameArt Get(Game game)
    {
        settings.Games.TryGetValue(game.Key, out var edit);
        spines.TryGetValue(game.ArtworkId, out var spine);
        var customSpine = edit?.Spine;
        var organized=OrganizedSpine(game,spine.Depth,spine.Rotation,spine.Logo);
        return new GameArt(CoverArt(game), customSpine is null ? organized.Left ?? spine.Path : settings.Resolve(customSpine),
            organized.Depth,GetMetadata(game),customSpine is null ? organized.Rotation : 0,
            customSpine is null && organized.Logo,organized.Right,organized.Top,customSpine is not null || organized.Manual,
            organized.Alignment,organized.RightRotation,organized.SideEdits);
    }

    public GameMetadata GetMetadata(Game game)
    {
        settings.Games.TryGetValue(game.Key, out var edit);
        var artId = game.ArtworkId.ToString(CultureInfo.InvariantCulture);
        var raw = metadata.ValueKind == JsonValueKind.Object && metadata.TryGetProperty(artId, out var result)
            ? result : default;
        return new GameMetadata(
            edit?.Platform ?? Value(raw, "platform") ?? (game.IsShortcut ? "Non-Steam shortcut" : "Steam"),
            edit?.ReleaseDate ?? Value(raw, "release_date"),
            edit?.Genre ?? Value(raw, "genre"),
            edit?.Developer ?? Value(raw, "developer"),
            edit?.Publisher ?? Value(raw, "publisher"),
            edit?.Description ?? Value(raw, "description")) { Esrb = edit?.Esrb ?? Value(raw, "esrb") };
    }

    internal GameMetadata DisplayMetadata(Game game, GameMetadata? catalog)
    {
        settings.Games.TryGetValue(game.Key, out var edit);
        return new(
            edit?.Platform ?? catalog?.Platform ?? (game.IsShortcut ? "Non-Steam shortcut" : "Steam"),
            edit?.ReleaseDate ?? catalog?.ReleaseDate, edit?.Genre ?? catalog?.Genre,
            edit?.Developer ?? catalog?.Developer, edit?.Publisher ?? catalog?.Publisher,
            edit?.Description ?? catalog?.Description)
        {
            Esrb = edit?.Esrb ?? catalog?.Esrb,
            MaxPlayers = catalog?.MaxPlayers,
            GameCubeLaunchExclusive = catalog?.GameCubeLaunchExclusive == true,
            N64Exclusive = catalog?.N64Exclusive == true
        };
    }

    internal (string Platform, bool Inferred) CatalogPlatform(Game game) =>
        CatalogPlatform(game, settings.Games.GetValueOrDefault(game.Key)?.Platform);

    internal (string Platform, bool Inferred) CatalogPlatform(Game game, string? customPlatform)
    {
        var artId = game.ArtworkId.ToString(CultureInfo.InvariantCulture);
        var raw = metadata.ValueKind == JsonValueKind.Object && metadata.TryGetProperty(artId, out var result)
            ? result : default;
        var platform = customPlatform ?? Value(raw, "platform") ?? (game.IsShortcut ? "Non-Steam shortcut" : "Steam");
        if (platform == "Non-Steam shortcut" && game.EpicAppId is not null) return ("Windows", false);
        return platform == "Non-Steam shortcut"
            ? (collectionArtwork.Platforms.GetValueOrDefault(game.Key) is [var inferred] ? inferred : "", true)
            : (platform, false);
    }

    internal (uint? DatabaseId, string? Spine, uint? SteamId) MediaIdentity(Game game)
    {
        var id = game.ArtworkId.ToString(CultureInfo.InvariantCulture);
        if (spineSources.ValueKind != JsonValueKind.Object || !spineSources.TryGetProperty(id, out var item) ||
            item.ValueKind != JsonValueKind.Object) return default;
        var databaseId = item.TryGetProperty("database_id", out var raw) && uint.TryParse(raw.ToString(), out var catalog)
            ? (uint?)catalog : null;
        var source = item.TryGetProperty("metadata", out var edit) ? Value(edit, "source") : null;
        uint? steamId = null;
        if (Uri.TryCreate(source, UriKind.Absolute, out var link) && link.Host == "store.steampowered.com" &&
            link.Segments.Length > 2 && link.Segments[1] == "app/" && uint.TryParse(link.Segments[2].TrimEnd('/'), out var app))
            steamId = app;
        return (databaseId, Value(item, "spine"), steamId);
    }

    internal BitmapSource? SpineImage(string? path) => BoxImage(path, -2);

    public BitmapSource? BoxImage(string? path, int width)
    {
        if (path is null) return null;
        long stamp;try{stamp=File.GetLastWriteTimeUtc(path).Ticks;}catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){return null;}
        var key = (path, width, stamp);
        var cached = boxImages.GetOrAdd(key, k => new Lazy<BitmapSource?>(() =>
        {
            var image = Image(k.Path, Math.Max(0, k.Width), maxDimension: k.Width switch { -2 => 2048, 0 => 1024, _ => 0 });
            if (image is not null) overlays.AttachAnimation(k.Path, image);
            return image;
        },
            LazyThreadSafetyMode.PublicationOnly));
        try{var image=cached.Value;boxImages.SetCost(key,cached,image is null?0:(long)image.PixelWidth*image.PixelHeight*4);return image;}
        catch{boxImages.Remove(key,cached);throw;}
    }

    private static string? Value(JsonElement json, string key) =>
        json.ValueKind == JsonValueKind.Object && json.TryGetProperty(key, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    public static BitmapSource? Image(string? path, int decodeWidth = 420, int maxDimension = 0)
    {
        if (path is null || !File.Exists(path)) return null;
        try
        {
            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            Span<byte> header = stackalloc byte[21];
            var count = AnimatedArtwork.ReadHeader(stream, header);
            if (AnimatedArtwork.IsWebP(header[..count]))
                return AnimatedArtwork.DecodePreview(stream, decodeWidth, maxDimension, () => AnimatedArtwork.OpenFile(path));
            var decodeHeight = 0;
            if (maxDimension > 0)
            {
                var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
                if (frame.PixelWidth >= frame.PixelHeight && frame.PixelWidth > maxDimension) decodeWidth = maxDimension;
                else if (frame.PixelHeight > maxDimension) decodeHeight = maxDimension;
                stream.Position = 0;
            }
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            if (decodeWidth > 0) image.DecodePixelWidth = decodeWidth;
            if (decodeHeight > 0) image.DecodePixelHeight = decodeHeight;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or FormatException)
        { return null; }
    }
}

