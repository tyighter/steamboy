using System.Text.Json;
namespace FakeSteam.Steam;
internal sealed record CollectionRole(string Kind,string? Platform=null);
internal sealed class CollectionRoles
{
    private readonly string path;private Dictionary<string,CollectionRole> roles;
    internal static readonly string[] Platforms=["nes","snes","n64","gb","gbc","gba","ds","3ds","gamecube","wii","wiiu","switch","switch2","xbox","xbox360","xboxone","xboxseries","ps1","ps2","ps3","ps4","ps5","psp","psvita","dreamcast","saturn","genesis","mastersystem","gamegear"];
    internal CollectionRoles(Settings settings){path=Path.Combine(settings.BaseDirectory,"collection-roles.json");try{roles=File.Exists(path)?JsonSerializer.Deserialize<Dictionary<string,CollectionRole>>(File.ReadAllText(path))??[]:[];}catch(Exception ex)when(ex is IOException or JsonException or UnauthorizedAccessException){roles=[];}}
    internal CollectionRole Get(SteamCollection collection)=>roles.GetValueOrDefault(collection.Id)??new("automatic");
    internal bool IsConsole(SteamCollection collection) =>
        collection.IsInstalledSteam || collection.Id == SteamCollection.PcGamesId || Platform(collection) is { } platform &&
        ConsoleCollections.IsConsole(platform);
    internal string? Platform(SteamCollection collection)=>Get(collection) switch
    {
        {Kind:"general"} => null,
        {Kind:"console",Platform:{} platform} => platform,
        _ => collection.ConsolePlatform ?? (ConsoleCollections.IsConsole(collection.Name) ? ConsoleCollections.Key(collection.Name) : null)
    };
    internal string Describe(SteamCollection collection)=>Get(collection) is {Kind:"automatic"}?"Automatic · "+(IsConsole(collection)?Platform(collection):"General"):IsConsole(collection)?"Console · "+Platform(collection):"General";
    internal void Set(SteamCollection collection,CollectionRole role){if(role.Kind is not("automatic" or "general" or "console")||role.Kind=="console"&&!Platforms.Contains(role.Platform))throw new ArgumentException("Choose a valid collection role.");var draft=new Dictionary<string,CollectionRole>(roles);if(role.Kind=="automatic")draft.Remove(collection.Id);else draft[collection.Id]=role;Directory.CreateDirectory(Path.GetDirectoryName(path)!);File.WriteAllText(path+".pending",JsonSerializer.Serialize(draft,new JsonSerializerOptions{WriteIndented=true}));File.Move(path+".pending",path,true);roles=draft;}
}
