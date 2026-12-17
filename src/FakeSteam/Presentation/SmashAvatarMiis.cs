using System.Globalization;
using System.Text;
using FakeSteam.Steam;

namespace FakeSteam.Presentation;

internal static class SmashAvatarMiis
{
    internal static string? ImportDirectory(Game game)
    {
        if (!game.IsShortcut || RecompLibrary.ResolvedLaunchTarget(game) is not { } target) return null;
        var executable = Path.GetFileName(target);
        var directory = Path.GetDirectoryName(target);
        if (directory is null) return null;
        if (executable.Equals("ssbu.exe", StringComparison.OrdinalIgnoreCase))
            directory = Path.GetDirectoryName(directory);
        else if (!executable.Equals("OpenSmash.exe", StringComparison.OrdinalIgnoreCase)) return null;
        if (directory is null) return null;

        // The Windows installer can leave a launcher one directory above the current game.
        var nested = Path.Combine(directory, "OpenSmash");
        foreach (var candidate in new[] { nested, directory })
            if (File.Exists(Path.Combine(candidate, "build", "ssbu.exe")) &&
                File.Exists(Path.Combine(candidate, "tools", "miis.py")))
                return Path.Combine(candidate, "miis");
        return null;
    }

    internal static async Task Export(string directory, HorizonAvatarProfiles profiles, CancellationToken token)
    {
        Directory.CreateDirectory(directory);
        for (var position = 0; position < HorizonAvatarProfiles.Capacity; position++)
        {
            token.ThrowIfCancellationRequested();
            if (profiles.At(position) is not { } slot || profiles.Read(slot) is not { Manifest: not null } avatar)
                continue;
            var bytes = CharInfo(slot.Id, string.IsNullOrWhiteSpace(avatar.Name) ? slot.DefaultName : avatar.Name, position);
            var file = Path.Combine(directory, $"steamboy-{slot.Id:N}.charinfo");
            if (File.Exists(file))
            {
                var previous = await File.ReadAllBytesAsync(file, token);
                if (previous.AsSpan().SequenceEqual(bytes)) continue;
                if (previous.Length != bytes.Length || !previous.AsSpan(0, 16).SequenceEqual(bytes.AsSpan(0, 16)))
                    throw new IOException($"OpenSmash already has an unrelated file named {Path.GetFileName(file)}.");
            }
            var pending = file + "." + Guid.NewGuid().ToString("N") + ".pending";
            try
            {
                await File.WriteAllBytesAsync(pending, bytes, token);
                File.Move(pending, file, overwrite: true);
            }
            finally { File.Delete(pending); }
        }
    }

    internal static byte[] CharInfo(Guid id, string name, int position)
    {
        // OpenSmash CharInfo stores a UUID, ten UTF-16 display units plus a terminator, then native face parameters.
        // Its default face is a valid stand-in while the renderer has no per-identity model override.
        var info = new byte[0x58];
        id.TryWriteBytes(info, bigEndian: true, out _);
        var elements = StringInfo.GetTextElementEnumerator(name.Trim());
        var displayName = new StringBuilder();
        while (elements.MoveNext())
        {
            var element = elements.GetTextElement();
            if (element.Any(char.IsControl)) continue;
            if (displayName.Length + element.Length > 10) break;
            displayName.Append(element);
        }
        Encoding.Unicode.GetBytes(displayName.Length == 0 ? "Avatar" : displayName.ToString(), info.AsSpan(16, 20));
        ReadOnlySpan<byte> face =
        [
            0, (byte)position, 0, 64, 64, 0, 0, 0, 0, 0, 0, 33, 1, 0, 2, 0, 4, 3, 4, 2, 12,
            6, 1, 4, 3, 6, 2, 10, 1, 4, 9, 23, 0, 4, 3, 13, 0, 0, 0, 4, 10, 0, 0, 4, 10, 0, 4, 2, 20
        ];
        face.CopyTo(info.AsSpan(0x26));
        return info;
    }
}
