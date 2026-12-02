using System.Text.Json;

namespace FakeSteam.Steam;

internal sealed record ConsolePreferences(bool NoSteamLogos = false, Dictionary<string, string>? Names = null,
    Dictionary<string, string>? CollectionPlatforms = null)
{
    internal static readonly ShortcutConsole SteamConsole = new("steam", "Steam", false);
    private sealed record AccountPreferences(Dictionary<string, string> Names, Dictionary<string, string> CollectionPlatforms);

    private static string AccountFile(Settings settings, string? userDirectory) =>
        Path.Combine(settings.BaseDirectory, "console-names",
            uint.TryParse(Path.GetFileName(userDirectory), out var account) ? account + ".json" : "offline.json");

    internal static ConsolePreferences Load(Settings settings, string? userDirectory)
    {
        var account = Read<AccountPreferences>(AccountFile(settings, userDirectory));
        return new(Read<bool>(Path.Combine(settings.BaseDirectory, "no-steam-logos.json")),
            account?.Names, account?.CollectionPlatforms);
    }

    internal static void SaveLogos(Settings settings, bool enabled) =>
        Save(Path.Combine(settings.BaseDirectory, "no-steam-logos.json"), enabled);

    internal string Name(ShortcutConsole console) => Names?.GetValueOrDefault(console.Key) ?? console.Name;

    internal void SaveName(Settings settings, SteamLibrary library, ShortcutConsole console, string value)
    {
        if (!uint.TryParse(Path.GetFileName(library.UserDirectory), out _))
            throw new ArgumentException("Sign in to Steam before changing console names.");
        if (value.Length > 80 || value.Any(char.IsControl) || (value.Length != 0 && !value.Any(char.IsLetterOrDigit)))
            throw new ArgumentException("Use up to 80 characters, including at least one letter or number.");

        var names = Names is null ? new Dictionary<string, string>() : new(Names);
        if (value.Length == 0) names.Remove(console.Key);
        else
        {
            var roles = new CollectionRoles(settings);
            var key = ConsoleCollections.Key(value);
            if (ShortcutConsole.All.Append(SteamConsole).Any(other => other.Key != console.Key &&
                    (other.Key == key || ConsoleCollections.Key(Name(other)) == key)) ||
                library.Collections.Any(collection => ConsoleCollections.Key(collection.Name) == key &&
                    Platform(collection, roles) != console.Key))
                throw new ArgumentException("That name is already used by another collection.");
            names[console.Key] = value;
        }
        var platforms = CollectionPlatforms is null ? new Dictionary<string, string>() : new(CollectionPlatforms);
        var collectionRoles = new CollectionRoles(settings);
        foreach (var collection in library.Collections.Where(collection => Platform(collection, collectionRoles) == console.Key))
            platforms[collection.Id] = console.Key;
        Save(AccountFile(settings, library.UserDirectory), new AccountPreferences(names, platforms));
    }

    internal string? Platform(SteamCollection collection, CollectionRoles roles)
    {
        if (collection.IsInstalledSteam) return SteamConsole.Key;
        if (roles.Get(collection).Kind == "general") return null;
        var platform = roles.Platform(collection);
        if (platform is not null) return platform;
        if (CollectionPlatforms?.GetValueOrDefault(collection.Id) is { } saved) return saved;
        var key = ConsoleCollections.Key(collection.Name);
        if (Names is not null)
            foreach (var (console, name) in Names)
                if (ConsoleCollections.Key(name) == key) return console;
        return key is "nonsteam" or EpicLibrary.Key ? key : null;
    }

    internal SteamLibrary ApplyNames(SteamLibrary library, CollectionRoles roles)
    {
        if (Names is not { Count: > 0 } && CollectionPlatforms is not { Count: > 0 }) return library;
        return library with
        {
            Collections = library.Collections.Select(collection =>
            {
                var platform = Platform(collection, roles);
                if (platform is null) return collection;
                var name = Names?.GetValueOrDefault(platform);
                if (name is null && roles.Platform(collection) is null && ConsoleCollections.Key(collection.Name) != platform)
                    name = ShortcutConsole.All.Append(SteamConsole).FirstOrDefault(console => console.Key == platform)?.Name;
                return collection with { Name = name ?? collection.Name, ConsolePlatform = platform, SteamName = collection.Name };
            })
                .OrderBy(collection => !roles.IsConsole(collection))
                .ThenBy(collection => collection.Name, StringComparer.CurrentCultureIgnoreCase).ToArray()
        };
    }

    private static T? Read<T>(string file)
    {
        try { return File.Exists(file) ? JsonSerializer.Deserialize<T>(File.ReadAllText(file)) : default; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return default; }
    }

    private static void Save<T>(string file, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file + ".pending", JsonSerializer.Serialize(value));
        File.Move(file + ".pending", file, overwrite: true);
    }
}
