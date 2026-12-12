using System.Text.Json;

namespace FakeSteam.Steam;

internal sealed record HiddenGame(string Key, string Name, string Identity);

internal sealed class LibraryVisibility(Settings settings, LauncherLog log)
{
    private readonly object gate = new();
    private string PreferencePath => Path.Combine(settings.BaseDirectory, "hidden-games.json");
    private HiddenGame[]? entries;

    internal IReadOnlyList<HiddenGame> Entries
    {
        get { lock (gate) return Load(); }
    }

    private HiddenGame[] Load()
    {
        if (entries is not null) return entries;
        try
        {
            return entries = File.Exists(PreferencePath)
                ? (JsonSerializer.Deserialize<HiddenGame[]>(File.ReadAllText(PreferencePath)) ?? [])
                    .Where(entry => entry is not null && !string.IsNullOrEmpty(entry.Key) &&
                        !string.IsNullOrEmpty(entry.Name) && !string.IsNullOrEmpty(entry.Identity)).ToArray()
                : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            log.Write($"Could not load hidden games: {ex.Message}");
            return [];
        }
    }

    private void Save(HiddenGame[] updated)
    {
        Directory.CreateDirectory(settings.BaseDirectory);
        File.WriteAllText(PreferencePath + ".pending", JsonSerializer.Serialize(updated));
        File.Move(PreferencePath + ".pending", PreferencePath, overwrite: true);
        entries = updated;
    }

    internal void Hide(Game game)
    {
        lock (gate)
        {
            var saved = Load();
            var identity = Identity(game);
            if (!saved.Any(entry => Matches(entry, game, identity)))
                Save([.. saved, new(game.Key, game.Name, identity)]);
        }
    }

    internal void Restore(HiddenGame? game = null)
    {
        lock (gate)
            Save(game is null ? [] : Load().Where(entry => entry != game).ToArray());
    }

    internal bool IsHidden(Game game)
    {
        var saved = Entries;
        if (saved.Count == 0) return false;
        var identity = Identity(game);
        return saved.Any(entry => Matches(entry, game, identity));
    }

    internal bool IsHidden(EpicGame game) =>
        Entries.Any(entry => entry.Identity.Equals("epic:" + game.Id, StringComparison.OrdinalIgnoreCase));

    internal SteamLibrary Apply(SteamLibrary snapshot)
    {
        var saved = Entries;
        if (saved.Count == 0) return snapshot;
        var identities = saved.Select(entry => entry.Identity).ToHashSet(StringComparer.Ordinal);
        var keys = saved.Select(entry => entry.Key).ToHashSet(StringComparer.Ordinal);
        bool Visible(Game game) => !keys.Contains(game.Key) && !identities.Contains(Identity(game));
        return snapshot with
        {
            Games = snapshot.Games.Where(Visible).ToArray(),
            Recent = snapshot.Recent.Where(Visible).ToArray(),
            Collections = snapshot.Collections.Select(collection => collection with
                { Games = collection.Games.Where(Visible).ToArray() }).ToArray()
        };
    }

    private static bool Matches(HiddenGame entry, Game game, string identity) =>
        entry.Key == game.Key || entry.Identity == identity;

    private static string Identity(Game game)
    {
        if (!game.IsShortcut) return game.Key;
        var command = ShortcutArguments.ExecutableTokens(game.Executable);
        var options = ShortcutArguments.Tokens(game.LaunchOptions ?? "");
        var epicId = game.EpicAppId ?? EpicGame.LaunchAppIds(command, game.LaunchOptions).FirstOrDefault();
        if (!string.IsNullOrEmpty(epicId)) return "epic:" + epicId.ToUpperInvariant();
        if (command.Length == 0) return game.Key;

        var target = Environment.ExpandEnvironmentVariables(command[0]).Trim();
        var arguments = ShortcutArguments.WithoutDefaults(command.Skip(1).Concat(options)).ToArray();
        foreach (var uri in new[] { target }.Concat(arguments))
            if (Uri.TryCreate(uri, UriKind.Absolute, out var link) &&
                link.Scheme == "steam" && (link.Host is "rungameid" or "run") &&
                uint.TryParse(link.AbsolutePath.Trim('/'), out var appId) && appId is > 0 and < 0x80000000)
                return FormattableString.Invariant($"steam:{appId}");
        if (Path.GetFileName(target).Equals("steam.exe", StringComparison.OrdinalIgnoreCase))
        {
            var flag = Array.FindIndex(arguments, value => value.Equals("-applaunch", StringComparison.OrdinalIgnoreCase));
            if (flag >= 0 && flag + 1 < arguments.Length && uint.TryParse(arguments[flag + 1], out var appId) &&
                appId is > 0 and < 0x80000000)
                return FormattableString.Invariant($"steam:{appId}");
        }

        var name = arguments.Length == 0 ? Presentation.LaunchBoxMedia.ShortcutTitleKey(game.Name) : "";
        var directory = string.IsNullOrWhiteSpace(game.StartDirectory)
            ? Path.GetDirectoryName(target) ?? "" : Environment.ExpandEnvironmentVariables(game.StartDirectory.Trim().Trim('"'));
        return "launch:" + JsonSerializer.Serialize(new
        {
            target = target.ToUpperInvariant(),
            directory = Path.TrimEndingDirectorySeparator(directory).ToUpperInvariant(),
            arguments,
            name
        });
    }
}
