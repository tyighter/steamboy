using System.Diagnostics;
using System.Globalization;
using System.Security;
using FakeSteam.Windows;
using Microsoft.Win32;

namespace FakeSteam.Steam;

public sealed record SteamLibrary(string? Root, IReadOnlyList<string> Libraries, IReadOnlyList<Game> Games, string? UserDirectory = null)
{
    public IReadOnlyList<Game> Recent { get; init; } = [];
    public IReadOnlyList<SteamCollection> Collections { get; init; } = [];
}

public sealed class SteamClient(Settings settings, LauncherLog log)
{
    public string? FindRoot()
    {
        if (!string.IsNullOrWhiteSpace(settings.SteamPath))
        {
            var configured = settings.Resolve(settings.SteamPath);
            var root = Path.GetExtension(configured).Equals(".exe", StringComparison.OrdinalIgnoreCase)
                ? Path.GetDirectoryName(configured)! : configured;
            return File.Exists(Path.Combine(root, "steam.exe")) ? root : null;
        }

        var roots = new[] {
            ReadRegistry(Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath"),
            ReadRegistry(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"),
            ReadRegistry(Registry.LocalMachine, @"SOFTWARE\Valve\Steam", "InstallPath"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam")
        };
        return roots.FirstOrDefault(root => root is not null && File.Exists(Path.Combine(root, "steam.exe")));
    }

    private static string? ReadRegistry(RegistryKey hive, string subkey, string name)
    {
        try { using var key = hive.OpenSubKey(subkey); return key?.GetValue(name) as string; }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        { return null; }
    }

    public static ulong ShortcutGameId(uint appId) => ((ulong)appId << 32) | 0x02000000UL;

    public SteamLibrary Scan()
    {
        var root = FindRoot();
        var libraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var games = new Dictionary<string, Game>(StringComparer.OrdinalIgnoreCase);
        string? account = null;
        if (root is not null)
        {
            libraries.Add(root);
            Read(Path.Combine(root, "steamapps", "libraryfolders.vdf"), path =>
            {
                var folders = KeyValues.ReadText(path).Get<Dictionary<string, object>>("libraryfolders");
                if (folders is null) return;
                foreach (var (index, value) in folders)
                {
                    if (!uint.TryParse(index, out _)) continue;
                    var location = value as string ?? (value as Dictionary<string, object>)?.Get<string>("path");
                    if (!string.IsNullOrWhiteSpace(location) && Path.IsPathFullyQualified(location))
                        libraries.Add(location);
                }
            });

            foreach (var library in libraries)
            foreach (var manifest in List(Path.Combine(library, "steamapps"), "appmanifest_*.acf"))
            {
                Read(manifest, path =>
                {
                    var app = KeyValues.ReadText(path).Get<Dictionary<string, object>>("AppState");
                    if (app is null || !uint.TryParse(app.Get<string>("appid"), out var id) || id == 228980
                        || !uint.TryParse(app.Get<string>("StateFlags"), out var flags) || (flags & 4) == 0)
                        return;
                    var name = app.Get<string>("name");
                    var folder = app.Get<string>("installdir");
                    if (string.IsNullOrWhiteSpace(name) || !IsSingleComponent(folder)) return;
                    var directory = Path.Combine(library, "steamapps", "common", folder!);
                    if (!Directory.Exists(directory)) return;
                    var key = $"steam:{id}";
                    games.TryAdd(key, new Game(key, name, id, id, false, directory,
                        LastPlayed: app.Get<string>("LastPlayed")));
                });
            }
            account = ScanShortcuts(root, games);
            var epic = EpicLibrary.Read(EpicLibrary.ManifestDirectory, log);
            if (epic.Length != 0)
                foreach (var (key, game) in games.Where(pair => pair.Value.IsShortcut).ToArray())
                    if (epic.FirstOrDefault(install => install.Matches(game)) is { } install)
                        games[key] = install.Mark(game);
        }

        foreach (var (key, game) in games.ToArray())
        {
            if (!settings.Games.TryGetValue(key, out var edit)) continue;
            if (edit.Hidden) games.Remove(key);
            else if (!string.IsNullOrWhiteSpace(edit.Title)) games[key] = game with { Name = edit.Title };
        }
        foreach (var (key, edit) in settings.Games)
        {
            if (edit.Hidden || games.ContainsKey(key)) continue;
            if (edit.AppId is > 0 && edit.ShortcutGameId is null)
                games.TryAdd(key, new Game(key, edit.Title ?? $"Steam {edit.AppId}", edit.AppId.Value, edit.AppId.Value, false));
            if (edit.ShortcutGameId is { } shortcut && edit.AppId is null &&
                (shortcut & 0xFFFFFFFFUL) == 0x02000000UL && (shortcut >> 63) == 1)
                games.TryAdd(key, new Game(key, edit.Title ?? "Steam shortcut", shortcut, (uint)(shortcut >> 32), true));
        }

        var result = games.Values.GroupBy(game => game.LaunchId).Select(group => group.First())
            .OrderByDescending(game => ulong.TryParse(game.LastPlayed, out var time) ? time : 0)
            .ThenBy(game => game.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        log.Write($"Scanned {libraries.Count} Steam library roots. Found {result.Count(game => !game.IsShortcut)} native entries and {result.Count(game => game.IsShortcut)} shortcuts.");
        var snapshot = new SteamLibrary(root, libraries.ToArray(), result, account);
        if (root is null) return snapshot;
        var home = new SteamHome(log).Read(root, account, result, settings);
        return snapshot with { Recent = home.Recent, Collections = home.Collections };
    }

    private string? ScanShortcuts(string root, Dictionary<string, Game> games)
    {
        var userdata = Path.Combine(root, "userdata");
        var accounts = List(userdata, "*", directories: true)
            .Where(path => uint.TryParse(Path.GetFileName(path), out _)).ToArray();
        string? preferred = settings.SteamAccount;
        if (preferred is null)
        {
            Read(Path.Combine(root, "config", "loginusers.vdf"), path =>
            {
                var users = KeyValues.ReadText(path).Get<Dictionary<string, object>>("users");
                var current = users?.FirstOrDefault(entry =>
                    entry.Value is Dictionary<string, object> user && user.Get<string>("MostRecent") == "1").Key;
                if (ulong.TryParse(current, out var steamId) && steamId >= 76561197960265728UL &&
                    steamId - 76561197960265728UL <= uint.MaxValue)
                    preferred = (steamId - 76561197960265728UL).ToString(CultureInfo.InvariantCulture);
            });
        }
        if (preferred is not null)
        {
            if (ulong.TryParse(preferred, out var id) && id >= 76561197960265728UL &&
                id - 76561197960265728UL <= uint.MaxValue)
                preferred = (id - 76561197960265728UL).ToString(CultureInfo.InvariantCulture);
            accounts = accounts.Where(path => Path.GetFileName(path) == preferred).ToArray();
        }
        else if (accounts.Length > 1)
        {
            accounts = accounts.Where(path => File.Exists(Path.Combine(path, "config", "shortcuts.vdf"))).ToArray();
            if (accounts.Length > 1)
            {
                log.Write("Several accounts have shortcuts. Set SteamAccount to select an account.");
                return null;
            }
        }

        foreach (var account in accounts)
        {
            Read(Path.Combine(account, "config", "shortcuts.vdf"), _ =>
            {
                foreach (var game in ReadShortcutEntries(account, includeHidden: false))
                    games.TryAdd(game.Key, game);
            });
        }
        return accounts.FirstOrDefault();
    }

    internal static IEnumerable<Game> ReadShortcutEntries(string account, bool includeHidden = true)
    {
        var path = Path.Combine(account, "config", "shortcuts.vdf");
        if (!File.Exists(path)) yield break;
        var entries = KeyValues.ReadBinary(path).Get<Dictionary<string, object>>("shortcuts");
        if (entries is null) yield break;
        foreach (var entry in entries.Values.OfType<Dictionary<string, object>>())
        {
            var appId = entry.Get<uint>("appid");
            var name = entry.Get<string>("AppName");
            if ((appId & 0x80000000) == 0 || string.IsNullOrWhiteSpace(name) ||
                (!includeHidden && entry.Get<uint>("IsHidden") != 0)) continue;
            var id = ShortcutGameId(appId);
            yield return new Game($"shortcut:{id}", name, id, appId, true,
                Executable: entry.Get<string>("Exe"), StartDirectory: entry.Get<string>("StartDir"),
                LaunchOptions: entry.Get<string>("LaunchOptions"), UserDirectory: account,
                LastPlayed: entry.Get<uint>("LastPlayTime").ToString(CultureInfo.InvariantCulture), Icon: entry.Get<string>("icon"));
        }
    }

    internal bool StartForShortcutImport(string? root)
    {
        if (root is null) return false;
        var running = Process.GetProcessesByName("steam");
        foreach (var process in running) process.Dispose();
        if (running.Length != 0) return false;
        using var started = Process.Start(new ProcessStartInfo(Path.Combine(root, "steam.exe"), "-silent")
        {
            WorkingDirectory = root,
            UseShellExecute = true,
            WindowStyle = ProcessWindowStyle.Hidden
        });
        return started is not null;
    }

    public string LaunchUri(Game game) => game.IsShortcut
        ? $"steam://rungameid/{game.LaunchId.ToString(CultureInfo.InvariantCulture)}"
        : $"steam://run/{game.LaunchId.ToString(CultureInfo.InvariantCulture)}";

    private bool bigPicturePrepared;
    public async Task<bool> PrepareBigPicture(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();bigPicturePrepared=false;
        // A hidden Big Picture HWND can outlive close/bigpicture. Re-enter on
        // every launch, then verify Steam's mode rather than trusting that HWND.
        log.Write("Entering Steam Big Picture and verifying its UI mode before launching the game.");
        Dispatch("steam://open/bigpicture");
        int? previousMode=null;var modeLogged=false;
        var ready=await BigPictureReadiness.Wait(
            async cancellation=>{
                var state=await SteamUiBridge.Evaluate("(async()=>({mode:await SteamClient.UI.GetUIMode()}))()",cancellation,800);
                var current=state is {} value&&value.TryGetProperty("mode",out var mode)&&mode.ValueKind==System.Text.Json.JsonValueKind.Number&&mode.TryGetInt32(out var number)?number:(int?)null;
                if(!modeLogged||current!=previousMode){log.Write(current is {} observed?$"Steam UI mode observed: {observed} (gamepad={BigPictureReadiness.IsGamepadMode(observed)}).":"Steam UI mode bridge unavailable; checking visible Big Picture readiness.");previousMode=current;modeLogged=true;}
                return current;
            },Desktop.SteamBigPictureVisible,token);
        bigPicturePrepared=ready;
        log.Write(ready?"Steam Big Picture readiness confirmed.":"Steam Big Picture mode did not become ready before the launch deadline.");
        return ready;
    }

    public void Launch(Game game)
    {
        if (!bigPicturePrepared)
            throw new InvalidOperationException("Steam Big Picture has not been prepared for this launch.");
        var uri = LaunchUri(game);
        log.Write($"Dispatching {game.Key} to {uri} with Steam Big Picture active.");
        Dispatch(uri);
    }

    public void ExitBigPicture() { bigPicturePrepared=false;if (Desktop.SteamBigPictureOpen()) Dispatch("steam://close/bigpicture"); }

    public void OpenSteam() => Dispatch("steam://open/library");
    public string InstallUri(Game game)=>$"steam://install/{game.LaunchId.ToString(CultureInfo.InvariantCulture)}";
    public void Install(Game game){if(game.IsShortcut)throw new InvalidOperationException("Steam cannot install a non-Steam shortcut.");Dispatch(InstallUri(game));}
    public void Uninstall(Game game){if(game.IsShortcut)throw new InvalidOperationException("Steam cannot uninstall a non-Steam shortcut.");Dispatch($"steam://uninstall/{game.LaunchId.ToString(CultureInfo.InvariantCulture)}");}
    public void OpenGamePage(Game game)=>Dispatch($"steam://nav/games/details/{game.LaunchId.ToString(CultureInfo.InvariantCulture)}");

    private void Dispatch(string uri)
    {
        var start = string.IsNullOrWhiteSpace(settings.SteamPath)
            ? new ProcessStartInfo(uri) { UseShellExecute = true }
            : ForConfiguredClient(uri);
        using var process = Process.Start(start);
    }

    private ProcessStartInfo ForConfiguredClient(string uri)
    {
        var root = FindRoot() ?? throw new FileNotFoundException("Configured Steam installation was not found.");
        var start = new ProcessStartInfo(Path.Combine(root, "steam.exe")) { UseShellExecute = false };
        start.ArgumentList.Add("--");
        start.ArgumentList.Add(uri);
        return start;
    }

    private void Read(string path, Action<string> read)
    {
        if (!File.Exists(path)) return;
        try { read(path); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or FormatException or ArgumentException)
        { log.Write($"Could not read {Path.GetFileName(path)}: {ex.Message}"); }
    }

    private string[] List(string directory, string pattern, bool directories = false)
    {
        if (!Directory.Exists(directory)) return [];
        try { return directories ? Directory.GetDirectories(directory, pattern) : Directory.GetFiles(directory, pattern); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { log.Write($"Could not list a Steam library directory: {ex.Message}"); return []; }
    }

    private static bool IsSingleComponent(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value is not ("." or "..") && Path.GetFileName(value) == value;
}

