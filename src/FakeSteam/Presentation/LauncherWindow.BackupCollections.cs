using System.Text.Json;
using FakeSteam.Steam;
namespace FakeSteam.Presentation;
public partial class LauncherWindow
{
    private sealed record SavedCollection(string Id,string Name,uint[] AppIds);
    private string CollectionSnapshotPath=>Path.Combine(settings.BaseDirectory,"collection-memberships.json");
    private void SaveCollectionSnapshot()=>File.WriteAllText(CollectionSnapshotPath,JsonSerializer.Serialize(library.Collections.Where(c=>!c.IsInstalledSteam).Select(c=>new SavedCollection(c.Id,c.Name,c.Games.Select(g=>g.ArtworkId).Distinct().ToArray()))));
    private async Task<string> RestoreCollectionMemberships(CancellationToken token){
        if(!File.Exists(CollectionSnapshotPath))return "No saved collection snapshot.";
        var saved=JsonSerializer.Deserialize<SavedCollection[]>(await File.ReadAllTextAsync(CollectionSnapshotPath,token))??[];
        var result=await SteamUiBridge.Evaluate(SteamManagementCommands.RestoreCollections(JsonSerializer.Serialize(saved)),token,20000);
        return result is {} value&&value.TryGetProperty("updated",out var updated)?$"Restored {updated.GetInt32()} Steam collections; {value.GetProperty("skipped").GetInt32()} missing or dynamic collections kept unchanged. Membership snapshot retained.":"Settings and artwork restored. Open Steam, then use Restore saved collection memberships to finish collections.";
    }
}
