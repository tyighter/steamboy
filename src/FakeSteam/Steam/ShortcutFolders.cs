using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Text.Json;

namespace FakeSteam.Steam;

internal sealed record ShortcutSource(string File, string Name, string Target, string WorkingDirectory, string Arguments)
{
    internal static ShortcutSource Read(string file) => ReadCore(file, allowMissingTarget: false);
    internal static ShortcutSource ReadForRepair(string file) => ReadCore(file, allowMissingTarget: true);

    private static ShortcutSource ReadCore(string file, bool allowMissingTarget)
    {
        var name = Path.GetFileNameWithoutExtension(file);
        if (Path.GetExtension(file).Equals(".exe", StringComparison.OrdinalIgnoreCase) && System.IO.File.Exists(file))
            return new(file, name, file, Path.GetDirectoryName(file)!, "");
        if (!Path.GetExtension(file).Equals(".lnk", StringComparison.OrdinalIgnoreCase) || !System.IO.File.Exists(file))
            throw new IOException("Choose an existing Windows shortcut or executable.");

        var shellType = Type.GetTypeFromProgID("WScript.Shell", throwOnError: true)!;
        var shell = Activator.CreateInstance(shellType)!;
        object? shortcut = null;
        try
        {
            shortcut = ((dynamic)shell).CreateShortcut(file);
            dynamic link = shortcut!;
            var target = ExpandPath((string)link.TargetPath);
            var working = ExpandPath((string)link.WorkingDirectory);
            var arguments = (string)link.Arguments;
            var folder = Path.GetDirectoryName(file)!;
            if (working.Length != 0) working = Path.GetFullPath(working, folder);
            if (target.Length == 0)
                throw new IOException("The shortcut has no target.");
            target = Path.GetFullPath(target, working.Length == 0 ? folder : working);
            if (!allowMissingTarget && !System.IO.File.Exists(target))
                throw new IOException("The shortcut target is missing or cannot be opened.");
            return new(file, name, target, working.Length == 0 ? Path.GetDirectoryName(target)! : working, arguments);
        }
        finally
        {
            if (shortcut is not null) Marshal.FinalReleaseComObject(shortcut);
            Marshal.FinalReleaseComObject(shell);
        }
    }

    internal bool SyncFromSteam(Game game)
    {
        if (!Path.GetExtension(File).Equals(".lnk", StringComparison.OrdinalIgnoreCase)) return false;
        var tokens = ShortcutArguments.ExecutableTokens(game.Executable);
        if (tokens.FirstOrDefault() is not { } target || !Path.IsPathFullyQualified(target))
            throw new IOException("Steam has no valid executable target for this shortcut.");
        var working = string.IsNullOrWhiteSpace(game.StartDirectory)
            ? Path.GetDirectoryName(target)! : ExpandPath(game.StartDirectory);
        var command = game.Executable!.Trim();
        var argumentStart = command[0] == '"' ? command.IndexOf('"', 1) + 1 : target.Length;
        var embedded = tokens.Length > 1 ? command[argumentStart..].Trim() : "";
        var arguments = string.Join(" ", new[] { embedded, game.LaunchOptions?.Trim() }.Where(value => !string.IsNullOrEmpty(value)));
        if (SamePath(Target, target) && SamePath(WorkingDirectory, working) && Arguments == arguments) return false;
        SaveLink(File, target, working, arguments);
        return true;
    }

    internal static void SaveLink(string file, string target, string working, string arguments)
    {
        var shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", throwOnError: true)!)!;
        object? shortcut = null;
        try
        {
            shortcut = ((dynamic)shell).CreateShortcut(file);
            dynamic link = shortcut!;
            link.TargetPath = target;
            link.WorkingDirectory = working;
            link.Arguments = arguments;
            link.Save();
        }
        finally
        {
            if (shortcut is not null) Marshal.FinalReleaseComObject(shortcut);
            Marshal.FinalReleaseComObject(shell);
        }
    }

    private static string ExpandPath(string value) => Environment.ExpandEnvironmentVariables(value.Trim().Trim('"'));

    internal bool MatchesExecutable(Game game) =>
        game.IsShortcut && SamePath(Target, ShortcutArguments.ExecutableTokens(game.Executable).FirstOrDefault());

    internal bool MatchesTarget(Game game) =>
        MatchesExecutable(game) && SamePath(WorkingDirectory,
            string.IsNullOrWhiteSpace(game.StartDirectory) ? Path.GetDirectoryName(Target) : game.StartDirectory);

    internal bool MatchesName(Game game) => Presentation.LaunchBoxMedia.ShortcutTitleKey(Name) == Presentation.LaunchBoxMedia.ShortcutTitleKey(game.Name);

    internal bool UsesExecutableName(Game game)
    {
        var name = ConsoleCollections.Key(game.Name);
        var executable = ConsoleCollections.Key(Path.GetFileNameWithoutExtension(Target));
        return name.Length > 0 && (name == executable || name == executable + "exe");
    }

    internal bool MatchesArguments(Game game) => ShortcutArguments.WithoutDefaults(Arguments)
        .SequenceEqual(ShortcutArguments.WithoutDefaults(
            ShortcutArguments.ExecutableTokens(game.Executable).Skip(1)
                .Concat(ShortcutArguments.Tokens(game.LaunchOptions ?? ""))));

    private static bool SamePath(string path, string? other) => other is not null &&
        Path.TrimEndingDirectorySeparator(path).Equals(Path.TrimEndingDirectorySeparator(ExpandPath(other)), StringComparison.OrdinalIgnoreCase);
}

internal static class ShortcutArguments
{
    // Existing imports may still have these flags. Ignore them when matching those shortcuts.
    private static readonly string[] LegacyDefaults = ["--play", "--fullscreen"];

    internal static IEnumerable<string> WithoutDefaults(string text) =>
        WithoutDefaults(Tokens(text));

    internal static IEnumerable<string> WithoutDefaults(IEnumerable<string> tokens) =>
        tokens.Where(token => !LegacyDefaults.Contains(token, StringComparer.Ordinal));

    internal static List<string[]> Groups(string text)
    {
        var tokens = Tokens(text);
        var groups = new List<string[]>();
        for (var start = 0; start < tokens.Length;)
        {
            var flag = tokens[start];
            var end = start + 1;
            if (flag != "--" && IsOption(flag) && !flag.Contains('=') && !LegacyDefaults.Contains(flag, StringComparer.Ordinal))
                while (end < tokens.Length && !IsOption(tokens[end]) &&
                    !tokens[end].Equals("%command%", StringComparison.OrdinalIgnoreCase)) end++;
            groups.Add(tokens[start..end]);
            start = end;
        }
        return groups;

        static bool IsOption(string token) => token.Length > 1 && token[0] == '-' &&
            !char.IsAsciiDigit(token[1]) && token[1] != '.';
    }

    internal static string Format(IEnumerable<string> tokens) => string.Join(' ', tokens.Select(token =>
        token.Length > 0 && !token.Any(char.IsWhiteSpace) && !token.Contains('"') ? token
            : "\"" + Regex.Replace(token, @"(\\*)(""|\z)", match =>
                match.Groups[1].Value + (match.Groups[2].Length == 0 ? "" : "\\") + match.Value) + "\""));

    internal static string[] ExecutableTokens(string? executable)
    {
        if (string.IsNullOrWhiteSpace(executable)) return [];
        var value = executable.Trim();
        // Steam also stores bare executable paths containing spaces.
        if (value[0] != '"' && Path.IsPathFullyQualified(value) &&
            value.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(value))
            return [value];
        return Tokens(value);
    }

    internal static string[] Tokens(string text)
    {
        // A dummy executable makes the Windows parser apply its argument rules to every real token.
        var argv = CommandLineToArgvW("shortcut.exe " + text, out var count);
        if (argv == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            var tokens = new string[count - 1];
            for (var i = 1; i < count; i++)
                tokens[i - 1] = Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * IntPtr.Size))!;
            return tokens;
        }
        finally { _ = LocalFree(argv); }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CommandLineToArgvW(string command, out int count);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr pointer);
}

internal sealed record ShortcutConsole(string Key, string Name, bool CreateOnScan = true)
{
    internal static readonly ShortcutConsole[] All =
    [
        new("nonsteam", "Non Steam"),
        new(EpicLibrary.Key, "Epic Games", false),
        new("xbox360", "Xbox 360"),
        new("3ds", "3DS"),
        new("ds", "DS"),
        new("gamecube", "GameCube"),
        new("gba", "Game Boy Advance"),
        new("gbc", "Game Boy Color"),
        new("n64", "N64"),
        new("ps1", "PS1"),
        new("ps2", "PS2"),
        new("ps5", "PS5"),
        new("snes", "SNES"),
        new("switch", "Switch"),
        new("switch2", "Switch 2"),
        new("xbox", "Xbox"),
        new("wii", "Wii", false),
        new("wiiu", "Wii U", false),
        new("nes", "NES", false),
        new("gb", "Game Boy", false),
        new("ps3", "PS3", false),
        new("ps4", "PS4", false),
        new("psp", "PSP", false),
        new("psvita", "PS Vita", false),
        new("xboxone", "Xbox One", false),
        new("xboxseries", "Xbox Series X|S", false),
        new("dreamcast", "Dreamcast", false),
        new("saturn", "Saturn", false),
        new("genesis", "Genesis", false),
        new("mastersystem", "Master System", false),
        new("gamegear", "Game Gear", false)
    ];

    internal string FolderName => Key switch
    {
        "xbox360" => "360",
        "switch2" => "switch 2",
        _ => Key
    };

    internal static IEnumerable<string> Aliases(ShortcutConsole console) =>
        ConsoleCollections.Aliases(console.Key).Append(console.Name);

}

internal sealed class ShortcutFolders(Settings settings, LauncherLog log)
{
    private string PreferenceFile => Path.Combine(settings.BaseDirectory, "shortcut-folder.json");

    internal string? ReadRoot()
    {
        try
        {
            if (File.Exists(PreferenceFile)) return JsonSerializer.Deserialize<string>(File.ReadAllText(PreferenceFile));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            log.Write($"Shortcut folder preference could not load: {ex.Message}");
        }
        return settings.ShortcutFolder is { Length: > 0 } root ? settings.Resolve(root) : null;
    }

    internal void SaveRoot(string? path)
    {
        Directory.CreateDirectory(settings.BaseDirectory);
        File.WriteAllText(PreferenceFile + ".pending", JsonSerializer.Serialize(path));
        File.Move(PreferenceFile + ".pending", PreferenceFile, true);
    }

    internal static ShortcutConsole? InferConsole(string? root, string file)
    {
        if (string.IsNullOrEmpty(root)) return null;
        var relative = Path.GetRelativePath(root, file).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (relative.Length < 2 || relative[0] == ".." || Path.IsPathRooted(relative[0])) return null;
        var key = ConsoleCollections.Key(relative[0]);
        return ShortcutConsole.All.FirstOrDefault(console => console.Key == key);
    }

    internal static string CreateRecompLink(string root, RecompGame game)
    {
        if (!game.Ready || game.Executable is not { } target || !File.Exists(target))
            throw new IOException("Finish setting up this game in Recomp Launcher first.");
        return SaveImportLink(root, game.Console, new ShortcutSource("", game.Name, target, Path.GetDirectoryName(target)!, game.Arguments));
    }

    internal static string SaveImportLink(string root, ShortcutConsole console, ShortcutSource source)
    {
        if (Path.GetExtension(source.File).Equals(".lnk", StringComparison.OrdinalIgnoreCase) &&
            InferConsole(root, source.File)?.Key == console.Key)
            return source.File;
        var folder = Path.Combine(root, console.FolderName);
        if (!Directory.Exists(folder) && Directory.Exists(root))
            folder = Directory.EnumerateDirectories(root).Order(StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault(path => ConsoleCollections.Key(Path.GetFileName(path)) == console.Key) ?? folder;
        Directory.CreateDirectory(folder);
        var invalid = Path.GetInvalidFileNameChars();
        var name = string.Concat(source.Name.Select(character => invalid.Contains(character) ? ' ' : character)).Trim(' ', '.');
        if (name.Length == 0) name = "Game";
        if (name.Length > 120) name = name[..120].TrimEnd(' ', '.');
        if (System.Text.RegularExpressions.Regex.IsMatch(name,
            @"^(CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³])(\.|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            name = "_" + name;
        for (var number = 1; ; number++)
        {
            var file = Path.Combine(folder, (number == 1 ? name : $"{name} ({number})") + ".lnk");
            if (!File.Exists(file))
            {
                ShortcutSource.SaveLink(file, source.Target, source.WorkingDirectory, source.Arguments);
                return file;
            }
            try
            {
                var existing = ShortcutSource.Read(file);
                if (existing.Target.Equals(source.Target, StringComparison.OrdinalIgnoreCase) &&
                    existing.WorkingDirectory.Equals(source.WorkingDirectory, StringComparison.OrdinalIgnoreCase) &&
                    ShortcutArguments.WithoutDefaults(existing.Arguments).SequenceEqual(ShortcutArguments.WithoutDefaults(source.Arguments)))
                    return file;
            }
            catch (Exception ex) when (ex is IOException or COMException) { }
        }
    }

    internal static IEnumerable<(string File, ShortcutConsole Console)> Find(string root)
    {
        Directory.CreateDirectory(root);
        var existing = Directory.GetDirectories(root).ToLookup(path => ConsoleCollections.Key(Path.GetFileName(path)));
        // Materialize first so all expected folders exist even when a console has unreadable shortcuts.
        var consoles = ShortcutConsole.All.Select(console => (Console: console, Folders: FoldersFor(console))).ToArray();
        foreach (var entry in consoles)
            foreach (var folder in entry.Folders)
                Directory.CreateDirectory(folder);
        foreach (var entry in consoles)
            foreach (var folder in entry.Folders)
                foreach (var file in Directory.EnumerateFiles(folder, "*.lnk").Order(StringComparer.OrdinalIgnoreCase))
                    if (Path.GetExtension(file).Equals(".lnk", StringComparison.OrdinalIgnoreCase))
                        yield return (file, entry.Console);

        string[] FoldersFor(ShortcutConsole console)
        {
            var canonical = Path.Combine(root, console.FolderName);
            var folders = existing[console.Key].ToArray();
            return folders.Length == 0 && console.CreateOnScan ? [canonical] : folders;
        }
    }
}
