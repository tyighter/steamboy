using System.Text.Json;

namespace FakeSteam.Presentation;

internal sealed class HorizonAvatarProfiles
{
    internal const int Capacity = 8;
    internal const string AvatarFile = "horizon-avatar.json";
    internal const string ModelFile = "horizon-avatar.glb";
    internal const string IndexFile = "horizon-avatar-profiles.json";
    internal static readonly (string Key, string Label)[] OutfitSlots =
    [
        ("totk_starter", "Archaic"), ("totk_climb", "Climbing"), ("totk_mid", "Hylian"),
        ("totk_cold", "Snowquill"), ("totk_hot", "Desert Voe"), ("totk_wet", "Zora")
    ];
    internal sealed record Slot(Guid Id, int Position, bool Legacy = false, Guid? SharedId = null)
    {
        internal string DefaultName => $"Avatar {Position + 1}";
        internal bool ReadOnly => SharedId.HasValue;
    }
    internal sealed record Avatar(byte[]? Png, string? Manifest = null, string? Name = null, byte[]? Portrait = null,
        bool CustomPortrait = false);
    private sealed record Removal(Guid Id, string Folder);
    private sealed record Index(Guid Main, Slot[] Slots, string? SyncFolder = null, Removal[]? PendingRemovals = null);
    private static readonly string[] CopyFiles =
    [
        AvatarFile, "horizon-avatar.png", ModelFile, "horizon-avatar-model.json",
        "horizon-outfit-designations.json", .. OutfitSlots.Select(slot => slot.Key + ".glb")
    ];
    private readonly string root;
    private Index state;

    internal HorizonAvatarProfiles(string root)
    {
        this.root = root;
        var path = Path.Combine(root, IndexFile);
        if (File.Exists(path))
        {
            state = JsonSerializer.Deserialize<Index>(File.ReadAllBytes(path))
                ?? throw new IOException("Avatar profile index is empty.");
            if (state.Slots is null || state.Slots.Length is < 1 or > Capacity ||
                state.Slots.Any(slot => slot is null || slot.Id == Guid.Empty || slot.Position is < 0 or >= Capacity) ||
                state.Slots.Select(slot => slot.Id).Distinct().Count() != state.Slots.Length ||
                state.Slots.Select(slot => slot.Position).Distinct().Count() != state.Slots.Length ||
                state.Slots.Count(slot => slot.Legacy) > 1 || !state.Slots.Any(slot => slot.Id == state.Main) ||
                state.SyncFolder is not null && !Path.IsPathFullyQualified(state.SyncFolder) ||
                state.PendingRemovals?.Any(r => r is null || r.Id == Guid.Empty || string.IsNullOrWhiteSpace(r.Folder) ||
                    state.Slots.Any(s => s.Id == r.Id || s.SharedId == r.Id)) == true ||
                state.Slots.Any(slot => slot.ReadOnly && (slot.Legacy || slot.SharedId == Guid.Empty ||
                    state.SyncFolder is null || state.Slots.Count(other => other.SharedId == slot.SharedId) != 1)))
                throw new IOException("Avatar profile index is invalid.");
            return;
        }
        var first = new Slot(Guid.NewGuid(), 0, Legacy: true);
        state = new(first.Id, [first]);
        Commit(state);
    }

    internal Slot Main => state.Slots.Single(slot => slot.Id == state.Main);
    internal string? SyncFolder => state.SyncFolder;
    internal IReadOnlyList<Slot> Slots => state.Slots;
    internal Slot? At(int position) => state.Slots.FirstOrDefault(slot => slot.Position == position);
    internal string DirectoryFor(Slot slot) => slot.Legacy ? root : Path.Combine(root, "horizon-avatars", slot.Id.ToString("N"));
    internal Slot ForEditing(int position)
    {
        var slot = At(position) ?? new(Guid.NewGuid(), position);
        RequireEditable(slot);
        return slot;
    }

    internal void RequireEditable(Slot slot)
    {
        if (slot.ReadOnly || slot.Position is < 0 or >= Capacity ||
            At(slot.Position) is { } existing && existing != slot)
            throw new IOException("This avatar slot cannot be edited.");
    }

    internal Avatar? Read(Slot slot)
    {
        var directory = DirectoryFor(slot);
        var path = Path.Combine(directory, AvatarFile);
        if (File.Exists(path))
        {
            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length > SteamGridDb.MaxImageBytes * 3L) throw new IOException("Avatar file is too large.");
            return JsonSerializer.Deserialize<Avatar>(stream);
        }
        var png = Path.Combine(directory, "horizon-avatar.png");
        return File.Exists(png) && new FileInfo(png).Length <= SteamGridDb.MaxImageBytes ? new(File.ReadAllBytes(png)) : null;
    }

    internal void Register(Slot slot)
    {
        RequireEditable(slot);
        if (At(slot.Position) == slot) return;
        Commit(state with { Slots = [.. state.Slots, slot] });
    }

    internal void SetMain(Slot slot)
    {
        if (slot == Main) return;
        if (At(slot.Position) != slot) throw new IOException("That avatar slot is empty.");
        Commit(state with { Main = slot.Id });
    }

    internal bool Duplicate(Slot source)
    {
        RequireEditable(source);
        var position = Enumerable.Range(0, Capacity).FirstOrDefault(index => At(index) is null, -1);
        if (position < 0) return false;
        var duplicate = ForEditing(position);
        var destination = DirectoryFor(duplicate);
        Directory.CreateDirectory(destination);
        foreach (var name in CopyFiles)
        {
            var file = Path.Combine(DirectoryFor(source), name);
            if (File.Exists(file)) File.Copy(file, Path.Combine(destination, name));
        }
        Register(duplicate);
        return true;
    }

    internal void Remove(Slot slot)
    {
        RequireEditable(slot);
        if (At(slot.Position) != slot) throw new IOException("This avatar is no longer in the selected slot.");
        Keep(state.Slots.Where(existing => existing != slot), SyncFolder, slot.Id);
    }

    // Only process deletions for the connected folder. A failed removal survives a restart or folder change.
    internal Guid[] PendingRemovals => (state.PendingRemovals ?? [])
        .Where(r => string.Equals(r.Folder, SyncFolder, StringComparison.OrdinalIgnoreCase))
        .Select(r => r.Id).ToArray();

    internal void CompleteRemovals(IReadOnlyCollection<Guid> removed)
    {
        if (removed.Count == 0 || state.PendingRemovals is null) return;
        Commit(state with { PendingRemovals = state.PendingRemovals.Where(r =>
            !string.Equals(r.Folder, SyncFolder, StringComparison.OrdinalIgnoreCase) || !removed.Contains(r.Id)).ToArray() });
    }

    internal void SetSyncFolder(string? folder)
    {
        if (folder is not null) folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (string.Equals(folder, SyncFolder, StringComparison.OrdinalIgnoreCase)) return;
        Keep(state.Slots.Where(slot => !slot.ReadOnly), folder);
    }

    internal void Unlink(Guid source) =>
        Keep(state.Slots.Where(slot => slot.SharedId != source), SyncFolder);

    private void Keep(IEnumerable<Slot> slots, string? folder, Guid? deleted = null)
    {
        // Retain removed identities on disk so an external game can still resolve an existing export.
        var remaining = slots.OrderBy(existing => existing.Position).ToArray();
        if (remaining.Length == 0) remaining = [new(Guid.NewGuid(), 0)];
        var main = remaining.FirstOrDefault(slot => slot.Id == state.Main) ??
            remaining.FirstOrDefault(slot => !slot.ReadOnly) ?? remaining[0];
        // Record the local deletion and its shared file together before any network access.
        var pending = state.PendingRemovals;
        if (deleted is { } id && folder is not null) pending = [.. pending ?? [], new(id, folder)];
        Commit(new(main.Id, remaining, folder, pending));
    }

    internal Slot? Linked(Guid source) => state.Slots.FirstOrDefault(slot => slot.SharedId == source);

    internal bool Available(int position)
    {
        if (position is < 0 or >= Capacity) return false;
        // A fresh installation has a Main placeholder even before the first avatar is saved.
        if (At(position) is not { } slot) return true;
        return !slot.ReadOnly && !CopyFiles.Any(file => File.Exists(Path.Combine(DirectoryFor(slot), file)));
    }

    internal void Link(Guid source, int position, byte[]? avatar)
    {
        var previous = Linked(source);
        if (SyncFolder is null || source == Guid.Empty || state.Slots.Any(slot => slot.Id == source) ||
            state.PendingRemovals?.Any(r => r.Id == source) == true ||
            (previous?.Position != position && !Available(position)) || previous is null && avatar is null)
            throw new IOException("Choose an empty slot for this shared avatar.");
        var slot = previous is null ? new Slot(Guid.NewGuid(), position, SharedId: source)
            : previous with { Position = position };
        if (avatar is not null)
        {
            var directory = DirectoryFor(slot);
            Directory.CreateDirectory(directory);
            // A GLB generated locally for the old appearance is no longer current.
            File.Delete(Path.Combine(directory, ModelFile));
            WriteAtomic(Path.Combine(directory, AvatarFile), avatar);
        }
        if (slot == previous) return;
        var main = Main.Position == position ? slot.Id : state.Main;
        Commit(state with { Main = main, Slots = [.. state.Slots.Where(s => s != previous && s.Position != position), slot] });
    }

    private void Commit(Index next)
    {
        Directory.CreateDirectory(root);
        WriteAtomic(Path.Combine(root, IndexFile), JsonSerializer.SerializeToUtf8Bytes(next));
        state = next;
    }

    internal static void WriteAtomic(string path, byte[] data)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".pending";
        try
        {
            File.WriteAllBytes(temporary, data);
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }
}
