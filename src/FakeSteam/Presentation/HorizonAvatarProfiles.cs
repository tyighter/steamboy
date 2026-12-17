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
    internal sealed record Slot(Guid Id, int Position, bool Legacy = false)
    {
        internal string DefaultName => $"Avatar {Position + 1}";
    }
    internal sealed record Avatar(byte[]? Png, string? Manifest = null, string? Name = null, byte[]? Portrait = null);
    private sealed record Index(Guid Main, Slot[] Slots);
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
                state.Slots.Count(slot => slot.Legacy) > 1 || !state.Slots.Any(slot => slot.Id == state.Main))
                throw new IOException("Avatar profile index is invalid.");
            return;
        }
        var first = new Slot(Guid.NewGuid(), 0, Legacy: true);
        state = new(first.Id, [first]);
        Commit(state);
    }

    internal Slot Main => state.Slots.Single(slot => slot.Id == state.Main);
    internal Slot? At(int position) => state.Slots.FirstOrDefault(slot => slot.Position == position);
    internal string DirectoryFor(Slot slot) => slot.Legacy ? root : Path.Combine(root, "horizon-avatars", slot.Id.ToString("N"));
    internal Slot ForEditing(int position) => At(position) ?? new(Guid.NewGuid(), position);

    internal Avatar? Read(Slot slot)
    {
        var directory = DirectoryFor(slot);
        var path = Path.Combine(directory, AvatarFile);
        if (File.Exists(path))
        {
            using var stream = File.OpenRead(path);
            if (stream.Length > SteamGridDb.MaxImageBytes * 3L) throw new IOException("Avatar file is too large.");
            return JsonSerializer.Deserialize<Avatar>(stream);
        }
        var png = Path.Combine(directory, "horizon-avatar.png");
        return File.Exists(png) && new FileInfo(png).Length <= SteamGridDb.MaxImageBytes ? new(File.ReadAllBytes(png)) : null;
    }

    internal void Register(Slot slot)
    {
        if (At(slot.Position) == slot) return;
        if (At(slot.Position) is not null) throw new IOException("That avatar slot is already in use.");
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
        // Retain removed identities on disk so an external game can still resolve an existing export.
        var remaining = state.Slots.Where(existing => existing != slot).OrderBy(existing => existing.Position).ToArray();
        if (remaining.Length == 0) remaining = [new(Guid.NewGuid(), 0)];
        Commit(new(slot.Id == state.Main ? remaining[0].Id : state.Main, remaining));
    }

    private void Commit(Index next)
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, IndexFile);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".pending";
        try
        {
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(next));
            File.Move(temporary, path, overwrite: true);
            state = next;
        }
        finally { File.Delete(temporary); }
    }
}
