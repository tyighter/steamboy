using System.Security.Cryptography;
using System.Text.Json;
using FakeSteam.Steam;

namespace FakeSteam.Presentation;

internal static class FullDexFireRed
{
    internal const string Key = "firered";
    internal const string Exe = "Pokemon Fulldex.exe";
    internal const string Rom = "steamboyfr.gba";
    private sealed record Build(string Game, string Model, string Hash);

    internal static string Folder(string runtime) => Path.Combine(runtime, "avatar-mods", Key);
    internal static string Receipt(string runtime) => Path.Combine(Folder(runtime), "ready.json");

    internal static bool Matches(Game game)
    {
        if (!game.IsShortcut || game.Executable?.Contains(Exe, StringComparison.OrdinalIgnoreCase) != true)
            return false;
        var tokens = ShortcutArguments.ExecutableTokens(game.Executable);
        // Only rewrite the launch-options field on a dedicated FullDex shortcut.
        // Never append a second selector to an executable with embedded arguments.
        if (tokens.Length != 1 || !Path.IsPathFullyQualified(tokens[0]) ||
            !string.Equals(Path.GetFileName(tokens[0]), Exe, StringComparison.OrdinalIgnoreCase))
            return false;
        var args = ShortcutArguments.Tokens(game.LaunchOptions ?? "");
        if (args.Length != 2) return false;
        if (args[0] == "--game") return args[1].Equals("BPRE", StringComparison.OrdinalIgnoreCase);
        return args[0] == "--rom" && RecompLibrary.SamePath(args[1],
            Path.Combine(Path.GetDirectoryName(tokens[0])!, "roms", Rom));
    }

    private static string Hash(string file)
    {
        using var stream = File.OpenRead(file);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    // FullDex imports external --rom paths, which can create numbered copies.
    // Deploy to one stable filename inside roms so the save key never changes.
    internal static string? Prepare(Game game, string runtime, string model)
    {
        if (!Matches(game) || !File.Exists(Receipt(runtime))) return null;
        var build = JsonSerializer.Deserialize<Build>(File.ReadAllBytes(Receipt(runtime)))
            ?? throw new IOException("Invalid FireRed mod receipt.");
        var exe = Path.GetFullPath(ShortcutArguments.ExecutableTokens(game.Executable)[0]);
        var root = Path.GetDirectoryName(exe)!;
        if (!RecompLibrary.SamePath(root, build.Game)) return null;
        if (!File.Exists(model) || Hash(model) != build.Model)
            throw new IOException("The FireRed mod needs a fresh Main Avatar export.");
        var folder = Folder(runtime);
        var staged = Path.Combine(folder, Rom);
        if (new FileInfo(staged).Length != 0x1000000 || Hash(staged) != build.Hash)
            throw new IOException("The FireRed mod failed verification. Update avatar mods.");
        var roms = Directory.CreateDirectory(Path.Combine(root, "roms")).FullName;
        var destination = Path.Combine(roms, Rom);
        var marker = Path.Combine(folder, "deployed.sha256");
        var current = File.Exists(destination) ? Hash(destination) : null;
        if (current != build.Hash)
        {
            if (current is not null && (!File.Exists(marker) || File.ReadAllText(marker) != current))
                throw new IOException("Refusing to overwrite an unrelated steamboyfr.gba.");
            CopyVerified(staged, destination, build.Hash, current);
        }
        if (!File.Exists(marker) || File.ReadAllText(marker) != build.Hash)
            File.WriteAllText(marker, build.Hash);
        var saves = Path.Combine(root, "saves");
        var save = Path.Combine(saves, "steamboyfr.sav");
        var original = Path.Combine(saves, "firered.sav");
        if (!File.Exists(save) && File.Exists(original))
            CopyVerified(original, save, Hash(original), null);

        // Keep the same Steam app ID, controller layout and overlay. The ROM
        // path stays fixed when the Main Avatar or its appearance changes.
        return ShortcutArguments.Format(["--rom", destination]);
    }

    private static void CopyVerified(string source, string destination, string expected, string? previous)
    {
        var pending = destination + "." + Guid.NewGuid().ToString("N") + ".pending";
        try
        {
            File.Copy(source, pending);
            if (Hash(pending) != expected || (previous != null && Hash(destination) != previous))
                throw new IOException("FullDex files changed during deployment.");
            File.Move(pending, destination, overwrite: previous != null);
        }
        finally { File.Delete(pending); }
    }
}
