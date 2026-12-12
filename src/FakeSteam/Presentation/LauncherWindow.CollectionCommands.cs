using System.Globalization;
using System.Windows;
using FakeSteam.Steam;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private static bool CanDeleteCollection(SteamCollection collection) =>
        collection.Id.StartsWith("uc-", StringComparison.Ordinal);

    private async Task CreateCollection(Game game)
    {
        var prompt = new ControllerSheet(this, "New collection", ThemeIndex, search: true, argumentKeyboard: true);
        prompt.Query.MaxLength = 80;
        prompt.SetRows(["Create collection and add game"]);
        prompt.Status.Text = $"The collection will start with {game.Name}.";
        string? name = null;
        prompt.Chosen += _ =>
        {
            var proposed = prompt.Query.Text.Trim();
            if (proposed.Length == 0 || BrowseCollections.Any(collection =>
                    string.Equals(collection.Name, proposed, StringComparison.OrdinalIgnoreCase)))
            {
                prompt.Status.Text = "Enter a collection name that is not already in use.";
                return;
            }
            name = proposed;
            prompt.Close();
        };
        prompt.ShowDialog();
        pad.Reset();
        if (name is null) return;

        managementWorking = true;
        try
        {
            if (!uint.TryParse(Path.GetFileName(library.UserDirectory), NumberStyles.None, CultureInfo.InvariantCulture, out var account))
                throw new IOException("Sign in to Steam to create a collection.");
            ManagementStatus.Text = "Creating collection in Steam…";
            var result = await SteamUiBridge.Evaluate(SteamManagementCommands.CreateCollection(account, game.ArtworkId, name), closing.Token);
            if (!SteamShortcutCommands.Succeeded(result) || result is not { } response ||
                !response.TryGetProperty("id", out var id) || id.GetString() is not { Length: > 0 } collectionId)
                throw new IOException("Steam could not create the collection. Check that Steam is open and the name is available.");

            var created = new SteamCollection(collectionId, name, [game]);
            lock (pendingCollectionEdits) pendingCollectionChanges[created.Id] = created;
            UpdateCollectionSnapshot(library.Collections.Where(collection => collection.Id != created.Id).Append(created).ToArray());
            CloseManagement();
            RefreshCollectionArtwork();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
        {
            log.Write($"Could not create a Steam collection: {ex.Message}");
            ManagementStatus.Text = ex.Message;
        }
        finally { managementWorking = false; }
    }

    private async Task<bool> DeleteUserCollection(Window owner, SteamCollection collection)
    {
        if (!CanDeleteCollection(collection)) return false;
        if (!uint.TryParse(Path.GetFileName(library.UserDirectory), NumberStyles.None, CultureInfo.InvariantCulture, out var account))
            throw new IOException("Sign in to Steam to delete a collection.");

        var confirm = new ControllerSheet(owner, "Delete collection?", ThemeIndex);
        confirm.SetRows(["Cancel", "Delete collection"]);
        confirm.Status.Text = $"Delete {collection.Name} from Steam? Its games will stay in your library.";
        var approved = false;
        confirm.Chosen += index => { approved = index == 1; confirm.Close(); };
        confirm.ShowDialog();
        pad.Reset();
        if (!approved) return false;

        var result = await SteamUiBridge.Evaluate(SteamManagementCommands.DeleteCollection(account, collection.Id), closing.Token);
        if (!SteamShortcutCommands.Succeeded(result))
            throw new IOException("Steam could not delete the collection. Check that its account is still active.");

        lock (pendingCollectionEdits) pendingCollectionChanges[collection.Id] = null;
        UpdateCollectionSnapshot(library.Collections.Where(item => item.Id != collection.Id).ToArray());
        RefreshCollectionArtwork();
        return true;
    }
}
