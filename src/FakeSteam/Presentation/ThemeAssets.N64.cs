using System.Text.Json;
using System.Text.RegularExpressions;

namespace FakeSteam.Presentation;

public sealed partial class ThemeAssets
{
    private Dictionary<string, string[]> n64BadgeOverrides = [];
    private string N64BadgePreferences => Path.Combine(settings.BaseDirectory, "n64-cover-badges.json");
    internal IReadOnlyList<string> N64BadgeIds => overlays.N64BadgeIds;
    internal bool HasN64Cover(Game game) => !overlayExcludedGames.Contains(game.Key) && CoverTemplate(game) == "n64";

    internal string[]? N64BadgeOverride(Game game) =>
        Volatile.Read(ref n64BadgeOverrides).GetValueOrDefault(game.Key) is { } badges
            ? ValidN64Badges(badges) : null;

    internal string[] AutomaticN64Badges(Game game) => AutomaticN64Badges(game, OverlayMetadata(game));

    private string[] AutomaticN64Badges(Game game, GameMetadata metadata)
    {
        var badges = new List<string>();
        // The supplied Majora's Mask cover is the reference for its accessory badges.
        var majora = CollectionFileKey(game.Name) is "THELEGENDOFZELDAMAJORASMASK" or "MAJORASMASK";
        var players = metadata.MaxPlayers ?? (majora ? 1 : (int?)null);
        if (players == 1) badges.Add("1 player");
        if (players > 1) badges.Add("multiplayer");

        var description = metadata.Description ?? "";
        if (Supports("(?:Controller|Memory|Save) Pa(?:k|ck)")) badges.Add("save pack");
        if (majora || Supports("Rumble Pa(?:k|ck)")) badges.Add("rumble pack");
        if (Supports("Transfer Pa(?:k|ck)")) badges.Add("transfer pack");
        // The supplied Expansion Pak badge says it is required.
        if (majora || Regex.IsMatch(description,
                @"\brequires? (?:the |an )?(?:N64 )?Expansion Pa(?:k|ck)\b|\bExpansion Pa(?:k|ck) (?:is )?required\b",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            badges.Add("expansion pack");
        return N64BadgeIds.Where(badges.Contains).ToArray();

        bool Supports(string accessory) => Regex.IsMatch(description,
            $@"\b(?:supports?|uses?|requires?|compatible with|designed for) (?:the |an? )?(?:N64 )?{accessory}\b|\b{accessory} (?:support|compatible)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private string[] ValidN64Badges(IEnumerable<string> badges)
    {
        var available = N64BadgeIds;
        return badges.Select(id => available.FirstOrDefault(candidate => string.Equals(candidate, id, StringComparison.OrdinalIgnoreCase)))
            .OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal string? PreviewN64Cover(Game game, IReadOnlyList<string> badges, bool useAutomatic) =>
        SteamArt(game, SteamArtworkSlot.Poster) is { } poster
            ? overlays.ApplyN64(poster, OverlayMetadata(game), badges, preserveBaked: useAutomatic) : null;

    internal void SaveN64BadgeOverride(Game game, IReadOnlyList<string>? badges)
    {
        var updated = new Dictionary<string, string[]>(Volatile.Read(ref n64BadgeOverrides));
        if (badges is null) updated.Remove(game.Key);
        else updated[game.Key] = ValidN64Badges(badges);
        Directory.CreateDirectory(settings.BaseDirectory);
        var temp = N64BadgePreferences + "." + Guid.NewGuid().ToString("N") + ".pending";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(updated));
            File.Move(temp, N64BadgePreferences, overwrite: true);
        }
        finally { File.Delete(temp); }
        Volatile.Write(ref n64BadgeOverrides, updated);
    }
}
