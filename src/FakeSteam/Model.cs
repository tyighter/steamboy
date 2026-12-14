using System.Text.Json;

namespace FakeSteam;

public sealed record Game(
    string Key, string Name, ulong LaunchId, uint ArtworkId, bool IsShortcut,
    string? InstallDirectory = null, string? Executable = null, string? StartDirectory = null,
    string? LaunchOptions = null, string? UserDirectory = null, string? LastPlayed = null, string? Icon = null)
{
    internal string? EpicAppId { get; init; }
    internal string? EpicInstallDirectory { get; init; }
}

public sealed record GameSettings
{
    public string? Title { get; init; }
    public uint? AppId { get; init; }
    public ulong? ShortcutGameId { get; init; }
    public string[]? TrackPaths { get; init; }
    public string? Spine { get; init; }
    public string? Platform { get; init; }
    public string? ReleaseDate { get; init; }
    public string? Esrb { get; init; }
    public string? Genre { get; init; }
    public string? Developer { get; init; }
    public string? Publisher { get; init; }
    public string? Description { get; init; }
    public uint? MediaAppId { get; init; }
    public uint? LaunchBoxId { get; init; }
    public string[]? Screenshots { get; init; }
    public string[]? Trailers { get; init; }
    public bool Hidden { get; init; }
}

public sealed record Settings
{
    public string? SteamPath { get; init; }
    public string? SteamAccount { get; init; }
    public string? ShortcutFolder { get; init; }
    public string? ThemePath { get; init; }
    public string? SteamArtworkCache { get; init; }
    public string? SpineLibrary { get; init; }
    public string? Wallpaper { get; init; }
    public bool AnimateWallpaper { get; init; } = true;
    public string? Monitor { get; init; }
    public string Input { get; init; } = "gamepad";
    public int StartupTimeoutSeconds { get; init; } = 75;
    public int RecentCount { get; init; } = 10;
    public Dictionary<string, GameSettings> Games { get; init; } = new();
    public string BaseDirectory { get; private set; } = AppContext.BaseDirectory;

    public static Settings Load(string path)
    {
        var settings = File.Exists(path)
            ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(path),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                ?? throw new InvalidDataException("Settings must be a JSON object.")
            : new Settings();
        settings.BaseDirectory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        if (settings.Input is not ("gamepad" or "keyboard" or "both"))
            throw new InvalidDataException("Input must be gamepad, keyboard, or both.");
        if (settings.Games is null || settings.Games.Values.Any(game => game is null))
            throw new InvalidDataException("Games must map keys to game settings objects.");
        return settings;
    }

    public string Resolve(string path) =>
        Path.GetFullPath(Environment.ExpandEnvironmentVariables(path), BaseDirectory);
}

public sealed class LauncherLog
{
    public string Path { get; }
    private readonly object gate = new();

    public LauncherLog(string path) => Path = path;

    public void Write(string message)
    {
        CrashDiagnostics.Note(message);
        lock (gate)
        {
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
                File.AppendAllText(Path, $"[{DateTimeOffset.Now:O}] {message}{Environment.NewLine}");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
