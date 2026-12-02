using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FakeSteam.Presentation;

internal sealed partial class LaunchBoxMedia
{
    internal sealed record MatchCandidate(uint Id, string Name, string Platform, string? Year, string SearchTitle)
    {
        public string Label => Year is null ? Platform : $"{Platform}  ·  {Year}";
    }

    private readonly string overridePath = Path.Combine(settings.BaseDirectory, "launchbox-matches.json");
    private Dictionary<string, uint> overrides = LoadOverrides(settings.BaseDirectory, log);
    private Dictionary<string, uint> Overrides => Volatile.Read(ref overrides);
    private readonly ConcurrentDictionary<string, Entry> manualEntries = new();
    private readonly object overrideGate = new();

    public bool HasManualMatch(Game game) => Overrides.ContainsKey(game.Key);
    internal uint? SavedMatchId(Game game) => Overrides.TryGetValue(game.Key, out var id) ? id : null;

    private static Dictionary<string, uint> LoadOverrides(string directory, LauncherLog log)
    {
        var path = Path.Combine(directory, "launchbox-matches.json");
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<Dictionary<string, uint>>(File.ReadAllText(path)) ?? [] : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            log.Write($"Could not load LaunchBox match choices: {ex.Message}");
            return [];
        }
    }

    public async Task<MatchCandidate[]> Candidates(CancellationToken token)
    {
        // An installed archive is enough to open the picker while the catalog refreshes.
        if (!File.Exists(archive)) await catalog.WaitAsync(token);
        if (!File.Exists(archive)) throw new FileNotFoundException("The LaunchBox catalog is unavailable.");
        return await Task.Run(() =>
        {
            using var zip = ZipFile.OpenRead(archive);
            var games = new List<MatchCandidate>();
            var aliases = new Dictionary<uint, List<string>>();
            foreach (var item in ReadRows(zip, includeImages: false, token: token))
            {
                if (!uint.TryParse(Field(item, "DatabaseID"), out var id)) continue;
                if (item.Name.LocalName == "Game" && Field(item, "Name") is { } name)
                {
                    var year = Regex.Match(Field(item, "ReleaseYear") ?? Field(item, "ReleaseDate") ?? "", @"\b\d{4}\b");
                    games.Add(new(id, name, Field(item, "Platform") ?? "", year.Success ? year.Value : null, NormalizeTitle(name)));
                }
                else if (Field(item, "AlternateName") is { } alias)
                {
                    if (!aliases.TryGetValue(id, out var titles)) aliases[id] = titles = [];
                    titles.Add(NormalizeTitle(alias));
                }
            }
            for (var i = 0; i < games.Count; i++)
            {
                var game = games[i];
                if (aliases.TryGetValue(game.Id, out var titles))
                    games[i] = game with { SearchTitle = game.SearchTitle + "|" + string.Join('|', titles) };
            }
            return games.ToArray();
        }, token);
    }

    internal static string ShortcutTitleKey(string title)
    {
        var withoutYear = Regex.Replace(title.Trim(), @"\s+\((?:19|20)\d{2}\)$", "");
        var clean = Regex.Replace(withoutYear, @"^the\s+|,\s*the$", "", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (NormalizeTitle(clean).StartsWith("pokemon", StringComparison.Ordinal))
            clean = Regex.Replace(clean, @"\s+version(?=\s+\d+$|$)", "", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return NormalizeTitle(clean);
    }

    internal static MatchCandidate? ResolveShortcutTitle(IEnumerable<MatchCandidate> candidates, string title, string platform)
    {
        var key = ShortcutTitleKey(title);
        if (key.Length == 0) return null;
        var matches = candidates.Where(candidate =>
            (platform == "nonsteam" || NormalizePlatform(candidate.Platform) == platform) &&
            (ShortcutTitleKey(candidate.Name) == key ||
             candidate.SearchTitle.Split('|').Contains(NormalizeTitle(title))))
            .DistinctBy(candidate => candidate.Id).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    internal static MatchCandidate[] RankCandidates(IEnumerable<MatchCandidate> games, string search, string platform,
        uint? currentId)
    {
        var query = NormalizeTitle(search);
        var words = Regex.Matches(search, @"[\p{L}\p{M}\p{N}]+").Select(match => Normalize(match.Value))
            .Where(word => word.Length > 2 && word is not ("the" or "and" or "version" or "edition")).Distinct().ToArray();
        var platforms = platform.Split([';', '|', ',']).Select(NormalizePlatform).ToHashSet();
        return games.Select(game =>
            {
                var score = 0;
                if (query.Length > 0)
                {
                    var titles = game.SearchTitle.Split('|');
                    if (titles[0] == query) score = 4;
                    else if (titles.Contains(query)) score = 3;
                    else if (titles.Any(title => title.Contains(query, StringComparison.Ordinal) ||
                        title.Length >= 5 && query.Contains(title, StringComparison.Ordinal))) score = 2;
                    else if (words.Length > 0 && titles.Any(title =>
                        words.Count(word => title.Contains(word, StringComparison.Ordinal)) >= Math.Max(1, words.Length - 1)))
                        score = 1;
                }
                return (Game: game, Score: score, Current: currentId == game.Id);
            })
            .Where(item => item.Score > 0 || item.Current)
            .OrderByDescending(item => item.Current)
            .ThenByDescending(item => item.Score)
            .ThenByDescending(item => platforms.Contains(NormalizePlatform(item.Game.Platform)))
            .ThenBy(item => item.Game.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(item => item.Game.Year)
            .Take(50).Select(item => item.Game).ToArray();
    }

    internal Task<Entry?> PreviewMatch(uint id,CancellationToken token)=>Task.Run(()=>{using var zip=ZipFile.OpenRead(archive);return ReadEntries(zip,[id],token).GetValueOrDefault(id);},token);

    internal Task<Dictionary<uint, Entry>> PreviewMatches(uint[] ids, CancellationToken token) => Task.Run(() =>
    {
        using var zip = ZipFile.OpenRead(archive);
        return ReadEntries(zip, ids.ToHashSet(), token);
    }, token);
    public Task ChooseMatch(Game game, uint id, CancellationToken token) => Task.Run(() =>
    {
        using var zip = ZipFile.OpenRead(archive);
        if (!ReadEntries(zip, [id], token).TryGetValue(id, out var entry))
            throw new InvalidDataException("That match is no longer available in the LaunchBox catalog.");
        SaveMatch(game, entry, token);
    }, token);

    internal Task SavePreviewedMatch(Game game, Entry entry, CancellationToken token) =>
        Task.Run(() => SaveMatch(game, entry, token), token);

    internal Task SaveImportedMatch(Game game, Entry entry, CancellationToken token) =>
        Task.Run(() => SaveMatch(game, entry, token, preserveExisting: true), token);

    private void SaveMatch(Game game, Entry entry, CancellationToken token, bool preserveExisting = false)
    {
        lock (overrideGate)
        {
            token.ThrowIfCancellationRequested();
            if (preserveExisting && Overrides.ContainsKey(game.Key)) return;
            var next = new Dictionary<string, uint>(Overrides) { [game.Key] = entry.DatabaseId };
            Directory.CreateDirectory(settings.BaseDirectory);
            var partial = overridePath + "." + Guid.NewGuid().ToString("N") + ".part";
            try
            {
                File.WriteAllText(partial, JsonSerializer.Serialize(next));
                File.Move(partial, overridePath, overwrite: true);
            }
            finally { DeletePartial(partial); }
            manualEntries[game.Key] = entry;
            Volatile.Write(ref overrides, next);
        }
    }
}
