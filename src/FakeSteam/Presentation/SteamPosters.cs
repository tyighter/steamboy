using System.Globalization;
using System.Collections.Concurrent;
using System.Text.Json;
using System.Windows.Media.Imaging;
using FakeSteam.Steam;

namespace FakeSteam.Presentation;

public enum SteamArtworkSlot { Poster, Wide, Hero, Logo, Icon, Square }

internal sealed class SteamPosters
{
    private readonly Dictionary<string, string[]> steamCustom;
    private readonly Dictionary<string, string[]> savedCustom;
    private readonly Lazy<Dictionary<string, string[]>> savedResolved;
    private readonly ConcurrentDictionary<(string Game, SteamArtworkSlot Slot), string?> resolved = new();
    private readonly string? cache;
    private readonly string local;
    private readonly string localStock;
    private readonly string localResolved;
    private readonly bool liveAccount;
    private readonly string? account;
    private readonly object copyGate = new();
    private readonly LauncherLog log;

    public SteamPosters(Settings settings, SteamLibrary library, LauncherLog log)
    {
        this.log = log;
        local=LocalRoot(settings);
        localStock=Path.Combine(local,"stock");
        cache = library.Root is null ? null : Path.Combine(library.Root, "appcache", "librarycache");
        liveAccount=library.UserDirectory is not null && Directory.Exists(Path.Combine(library.UserDirectory,"config"));
        var grid = library.UserDirectory is null ? [] : ReadFiles(Path.Combine(library.UserDirectory, "config", "grid"));
        account=library.UserDirectory is null ? null : Path.GetFileName(library.UserDirectory);
        var savedGrid=account is null ? [] :
            ReadFiles(Path.Combine(local,"custom",account));
        steamCustom = Index(grid);
        savedCustom = Index(savedGrid);
        localResolved = Path.Combine(local, "resolved", account ?? "offline");
        savedResolved = new(() => Index(ReadFiles(localResolved).Concat(settings.SteamArtworkCache is null
            ? [] : ReadFiles(Path.Combine(local, "resolved")))));
    }

    private Dictionary<string, string[]> Index(IEnumerable<string> paths) =>
        paths.Where(IsImage).GroupBy(path => Path.GetFileNameWithoutExtension(path), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.OrderBy(path => path.StartsWith(local,StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                .ThenByDescending(File.GetLastWriteTimeUtc).ToArray(),
                StringComparer.OrdinalIgnoreCase);

    internal static string LocalRoot(Settings settings) => settings.SteamArtworkCache is { } configured
        ? settings.Resolve(configured) : Path.Combine(settings.BaseDirectory, "steam-artwork");

    public string? Find(Game game, SteamArtworkSlot slot) =>
        resolved.GetOrAdd((game.Key, slot), _ =>
            FindLocalSelection(game, slot) ?? KeepLocal(Resolve(game, slot), game, slot));

    internal string? FindForExport(Game game, SteamArtworkSlot slot) =>
        resolved.TryGetValue((game.Key, slot), out var file) && file is not null && File.Exists(file)
            ? file : FindLocalSelection(game, slot);

    private string? FindLocalSelection(Game game, SteamArtworkSlot slot) =>
        FindPicked(game, slot) ?? FindSavedResolved(game, slot);

    internal void Remember(Game game, SteamArtworkSlot slot, string file) => resolved[(game.Key, slot)] = file;

    internal string? FindInSteam(Game game, SteamArtworkSlot slot) => Resolve(game, slot, steamOnly: true);
    internal string? FindCustomInSteam(Game game, SteamArtworkSlot slot) => CustomArtwork(steamCustom, game, slot);

    internal string? FindSavedCustom(Game game, SteamArtworkSlot slot) => CustomArtwork(savedCustom, game, slot);

    internal string? FindSavedResolved(Game game, SteamArtworkSlot slot) =>
        savedResolved.Value.GetValueOrDefault(CacheName(game, slot))?.FirstOrDefault(path => FitsSlot(slot, path));

    internal string? FindPicked(Game game, SteamArtworkSlot slot) =>
        account is null ? null : FindPickedForAccount(local, account, game, slot);

    internal static string? FindPickedForAccount(string root, string account, Game game, SteamArtworkSlot slot)
    {
        var stem = PickedStem(root, account, game, slot);
        if (ReadArtworkReference(root, stem + ".json") is { } selected && FitsSlot(slot, selected))
            return selected;
        return new[] { stem + ".png", stem + ".jpg", stem + ".webp" }.Where(File.Exists)
            .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault(path => FitsSlot(slot, path));
    }

    internal static IEnumerable<string> CurrentGridPaths(string userDirectory, Game game, SteamArtworkSlot slot)
    {
        var grid = Path.Combine(userDirectory, "config", "grid");
        return CustomArtworkNames(game, slot).SelectMany(stem => new[] { ".png", ".jpg", ".jpeg", ".webp" }
            .Select(extension => Path.Combine(grid, stem + extension)));
    }

    internal static string PickedStem(string root, string account, Game game, SteamArtworkSlot slot) =>
        Path.Combine(root, "picked", account, $"{game.ArtworkId}-{slot.ToString().ToLowerInvariant()}");

    internal static string MatchReference(string root, string account, Game game, uint match, SteamArtworkSlot slot) =>
        Path.Combine(root, "matched", account, $"{game.ArtworkId}-{match}-{slot.ToString().ToLowerInvariant()}.json");

    internal static string? FindCachedMatch(string root, string account, Game game, uint match, SteamArtworkSlot slot)
    {
        return ReadArtworkReference(root, MatchReference(root, account, game, match, slot));
    }

    private static string? ReadArtworkReference(string root, string reference)
    {
        if (!File.Exists(reference)) return null;
        try
        {
            using var stream = File.Open(reference, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var name = JsonSerializer.Deserialize<string>(stream);
            if (name is not { Length: 68 or 69 } || Path.GetExtension(name) is not (".png" or ".jpg" or ".webp") ||
                name[64] != '.' ||
                !name[..64].All(char.IsAsciiHexDigit)) return null;
            var path = Path.Combine(root, "acquired", name);
            return File.Exists(path) ? path : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    private static string CacheName(Game game,SteamArtworkSlot slot) => game.Key.Replace(':','_')+"-"+slot.ToString().ToLowerInvariant();

    private string? KeepLocal(string? source,Game game,SteamArtworkSlot slot)
    {
        if(source is null) return null;
        var target=Path.Combine(localResolved,CacheName(game,slot)+Path.GetExtension(source));
        if(string.Equals(source,target,StringComparison.OrdinalIgnoreCase)) return source;
        try
        {
            lock(copyGate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                var original=new FileInfo(source);
                var saved=new FileInfo(target);
                if(!saved.Exists || saved.Length!=original.Length || saved.LastWriteTimeUtc!=original.LastWriteTimeUtc)
                    File.Copy(source,target,overwrite:true);
            }
            return target;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
        { log.Write($"Could not cache Steam artwork for {game.Key}: {ex.Message}"); return source; }
    }

    private string? Resolve(Game game, SteamArtworkSlot slot, bool steamOnly = false)
    {
        if (slot == SteamArtworkSlot.Icon && game.Icon is { } icon && File.Exists(icon)) return icon;
        var artwork = FindCustomInSteam(game, slot);
        if (artwork is null && !steamOnly && !liveAccount) artwork = FindSavedCustom(game, slot);
        if (artwork is not null) return artwork;
        if (!game.IsShortcut)
        {
            var artId = game.ArtworkId.ToString(CultureInfo.InvariantCulture);
            artwork = (cache is null ? [] : StockCandidates(cache, artId, slot))
                .Concat(steamOnly ? [] : StockCandidates(localStock, artId, slot)).FirstOrDefault(path => FitsSlot(slot, path));
            if (artwork is not null) return artwork;
        }
        return null;
    }

    private static string? CustomArtwork(Dictionary<string, string[]> files, Game game, SteamArtworkSlot slot)
    {
        foreach (var stem in CustomArtworkNames(game, slot))
            if (files.GetValueOrDefault(stem)?.FirstOrDefault(path => FitsSlot(slot, path)) is { } artwork)
                return artwork;
        return null;
    }

    private static IEnumerable<string> CustomArtworkNames(Game game, SteamArtworkSlot slot)
    {
        var artId = game.ArtworkId.ToString(CultureInfo.InvariantCulture);
        var launchId = game.LaunchId.ToString(CultureInfo.InvariantCulture);
        var suffix = slot switch
        {
            SteamArtworkSlot.Poster => "p",
            SteamArtworkSlot.Hero => "_hero",
            SteamArtworkSlot.Logo => "_logo",
            SteamArtworkSlot.Icon => "_icon",
            _ => ""
        };
        var primaryId = slot == SteamArtworkSlot.Wide ? launchId : artId;
        var secondaryId = slot == SteamArtworkSlot.Wide ? artId : launchId;
        yield return primaryId + suffix;
        if (secondaryId != primaryId) yield return secondaryId + suffix;
    }

    private static bool FitsSlot(SteamArtworkSlot slot, string path) => slot switch
        {
            SteamArtworkSlot.Poster => HasAspect(path, portrait: true),
            SteamArtworkSlot.Wide or SteamArtworkSlot.Hero => HasAspect(path, portrait: false),
            _ => File.Exists(path)
        };

    private IEnumerable<string> StockCandidates(string root, string id, SteamArtworkSlot slot)
    {
        string[] names = slot switch
        {
            SteamArtworkSlot.Poster => ["library_600x900", "library_capsule"],
            SteamArtworkSlot.Wide => ["library_header", "header"],
            SteamArtworkSlot.Hero => ["library_hero", "library_hero_2x", "hero"],
            SteamArtworkSlot.Icon => ["icon", "clienticon", "library_icon"],
            _ => ["logo", "logo_2x", "library_logo"]
        };
        var directory = Path.Combine(root, id);
        var folders = Enumerate(directory, Directory.GetDirectories).Prepend(directory);
        return folders.SelectMany(ReadFiles).Where(path => IsImage(path) && Matches(Path.GetFileNameWithoutExtension(path)))
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .Concat(names.SelectMany(name => new[] { Path.Combine(root, id + "_" + name + ".jpg"),
                Path.Combine(root, id + "_" + name + ".png") }));

        bool Matches(string file) => slot == SteamArtworkSlot.Poster
            ? names.Any(name => file.StartsWith(name, StringComparison.OrdinalIgnoreCase))
            : names.Contains(file, StringComparer.OrdinalIgnoreCase);
    }

    private string[] ReadFiles(string directory) => Enumerate(directory, Directory.GetFiles);

    private string[] Enumerate(string directory, Func<string, string[]> read)
    {
        if (!Directory.Exists(directory)) return [];
        try { return read(directory); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { log.Write($"Could not read Steam artwork files: {ex.Message}"); return []; }
    }

    private static bool IsImage(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".bmp" or ".ico";

    private static bool HasAspect(string path, bool portrait)
    {
        if (!File.Exists(path)) return false;
        try
        {
            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            Span<byte> header = stackalloc byte[12];
            if (AnimatedArtwork.IsWebP(header[..AnimatedArtwork.ReadHeader(stream, header)]))
            {
                var (width, height) = AnimatedArtwork.Dimensions(stream);
                return portrait ? height > width : width > height;
            }
            var frames = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames;
            return frames.Count > 0 && (portrait ? frames[0].PixelHeight > frames[0].PixelWidth
                : frames[0].PixelWidth > frames[0].PixelHeight);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or FormatException)
        { return false; }
    }
}
