using System.Text.Json;
using System.Text.Json.Serialization;

namespace FakeSteam.Steam;

[JsonConverter(typeof(JsonStringEnumConverter<CollectionBoxType>))]
internal enum CollectionBoxType { Default, Cardboard, Clamshell }

internal sealed record CollectionEdit(string? Name = null, string? Image = null, bool? IgnoreOverlays = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CollectionBoxType? BoxType { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? CoverColoredSides { get; init; }
}

internal sealed class CollectionEdits(Settings settings, string? userDirectory)
{
    private readonly string path = Path.Combine(settings.BaseDirectory,
        $"collection-edits-{(uint.TryParse(Path.GetFileName(userDirectory), out var account) ? account.ToString() : "offline")}.json");

    private Dictionary<string, CollectionEdit> Read(bool tolerateErrors = true)
    {
        try
        {
            return File.Exists(path)
                ? JsonSerializer.Deserialize<Dictionary<string, CollectionEdit>>(File.ReadAllText(path)) ?? [] : [];
        }
        catch (Exception ex) when (tolerateErrors && ex is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }

    internal CollectionEdit Get(SteamCollection collection) => Read().GetValueOrDefault(collection.Id) ?? new();

    internal void Save(SteamCollection collection, CollectionEdit edit)
    {
        var edits = Read(tolerateErrors: false);
        if (edit == new CollectionEdit()) edits.Remove(collection.Id);
        else edits[collection.Id] = edit;
        Directory.CreateDirectory(settings.BaseDirectory);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".pending";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(edits));
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    internal string ImagePath(string image) => Path.Combine(settings.BaseDirectory, "collection-images", image + ".png");

    internal Dictionary<string, string> ImageOverrides() => Read()
        .Where(pair => pair.Value?.Image is { Length: 64 } image && image.All(char.IsAsciiHexDigit))
        .ToDictionary(pair => pair.Key, pair => ImagePath(pair.Value.Image!));

    internal HashSet<string> OverlayExclusions(IEnumerable<SteamCollection> collections)
    {
        var edits = Read();
        return collections.Where(collection => IgnoresOverlays(collection, edits.GetValueOrDefault(collection.Id)))
            .SelectMany(collection => collection.Games).Select(game => game.Key).ToHashSet();
    }

    internal static bool IgnoresOverlays(SteamCollection collection, CollectionEdit? edit) =>
        edit?.IgnoreOverlays ?? IsPokemon(collection);

    internal Dictionary<string, CollectionEdit> BoxAppearance() => Read();

    internal static bool IsPokemon(SteamCollection collection) =>
        ConsoleCollections.Key(collection.SteamName ?? collection.Name) is "pokemon" or "pokémon";

    internal bool CanRename(SteamCollection collection, CollectionRoles roles) =>
        ConsolePreferences.Load(settings, userDirectory).Platform(collection, roles) is null;

    internal void ValidateName(SteamCollection collection, IReadOnlyList<SteamCollection> collections,
        CollectionRoles roles, string name)
    {
        if (!CanRename(collection, roles)) throw new ArgumentException("Rename console collections in Settings → Console collections.");
        if (name.Length > 80 || name.Any(char.IsControl) || !name.Any(char.IsLetterOrDigit))
            throw new ArgumentException("Use up to 80 characters, including at least one letter or number.");

        var key = ConsoleCollections.Key(name);
        var proposed = new SteamCollection(collection.Id, name, []);
        if (ConsoleCollections.IsConsole(name) || !CanRename(proposed, roles) ||
            collections.Any(other => other.Id != collection.Id && ConsoleCollections.Key(other.Name) == key))
            throw new ArgumentException("That name is reserved or already used by another collection.");
    }

    internal SteamLibrary ApplyNames(SteamLibrary library, CollectionRoles roles)
    {
        var edits = Read();
        if (!edits.Values.Any(edit => edit?.Name is not null)) return library;
        var consoleNames = ConsolePreferences.Load(settings, userDirectory);
        return library with
        {
            Collections = library.Collections.Select(collection =>
                edits.GetValueOrDefault(collection.Id)?.Name is { } name && consoleNames.Platform(collection, roles) is null
                    ? collection with { Name = name, SteamName = collection.SteamName ?? collection.Name } : collection).ToArray()
        };
    }
}
