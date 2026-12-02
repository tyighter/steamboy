using System.Diagnostics;
using System.IO;
using FakeSteam;
using FakeSteam.Presentation;
using FakeSteam.Steam;
using FakeSteam.Windows;

if (args is ["--handoff-window", var mode])
{
    HandoffSmoke.ShowWindow(mode);
    return;
}
if (args is ["--carousel-smoke"])
{
    CarouselSmoke.Run();
    return;
}

if (args is ["--bigpicture-smoke"])
{
    await BigPictureSmoke.Run();
    return;
}

if (args is ["--handoff-smoke"])
{
    await HandoffSmoke.Run();
    return;
}

if (args is ["--wait"])
{
    await Task.Delay(2200);
    return;
}

if (args is ["--ui-smoke", var image])
{
    UiSmoke.Run(Path.GetFullPath(image));
    return;
}

var configPath = args is ["--config", var custom] ? custom : "launcher.json";
var settings = Settings.Load(configPath);
var log = new LauncherLog(Path.GetFullPath("probe.log"));
var steam = new SteamClient(settings, log);
if (args is ["--scan"] or ["--config", _])
{
    var library = steam.Scan();
    var theme = new ThemeAssets(settings, library, log);
    Console.WriteLine($"Steam roots: {library.Libraries.Count}");
    Console.WriteLine($"Native entries: {library.Games.Count(game => !game.IsShortcut)}");
    Console.WriteLine($"Existing shortcuts: {library.Games.Count(game => game.IsShortcut)}");
    Console.WriteLine($"Recent titles: {library.Recent.Count}, collections: {library.Collections.Count}");
    Console.WriteLine($"Leading collections: {string.Join(", ", library.Collections.Take(12).Select(item => $"{item.Name} ({item.Games.Count})"))}");
    var art = library.Games.Select(theme.Get).ToArray();
    Console.WriteLine($"Covers: {art.Count(item => File.Exists(item.Cover))}");
    Console.WriteLine($"Spines: {art.Count(item => File.Exists(item.Spine))}");
    Console.WriteLine($"Descriptions: {art.Count(item => !string.IsNullOrWhiteSpace(item.Metadata.Description))}");
    Console.WriteLine($"Wallpaper: {(File.Exists(theme.Wallpaper) ? Path.GetFileName(theme.Wallpaper) : "none")}");
    foreach (var game in library.Games.Take(8))
        Console.WriteLine($"{game.Key}  {game.Name}");
    return;
}

PosterSmoke.Run(log);

const uint shortcutAppId = 4000000000;
const ulong shortcutId = 17179869184033554432;
Check(SteamClient.ShortcutGameId(shortcutAppId) == shortcutId, "Unsigned shortcut ID encoding");
var native = new Game("steam:620", "Example", 620, 620, false);
var shortcut = new Game($"shortcut:{shortcutId}", "Example shortcut", shortcutId, shortcutAppId, true);
Check(steam.LaunchUri(native) == "steam://run/620", "Native Steam URI");
Check(steam.LaunchUri(shortcut) == $"steam://rungameid/{shortcutId}", "Shortcut Steam URI");

var executable = Environment.ProcessPath ?? throw new InvalidOperationException("Run using the probe executable.");
Check(TrackTarget.For(shortcut with { Executable = $"\"{executable}\" --game sample.gba" }, settings).Single().Path == executable,
    "Steam shortcut with inline arguments tracks its executable");
var monitored = shortcut with { Executable = executable };
var session = new GameSession(settings, log);
using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(22));
using var existing = StartProbe(executable);
Process? launched = null;
string? playing = null;
try
{
    var sessionResult = await session.RunAsync(monitored, () => launched = StartProbe(executable),
        value => playing = value, cancellation.Token);
    Check(sessionResult.Result == SessionResult.Exited && playing == "Playing Example shortcut",
        "Observed a new Windows process and its exit");
    Check(launched is { HasExited: true }, "Completed after launched process exited");
}
finally { launched?.Dispose(); }
var dispatched = false;
var untracked = await session.RunAsync(shortcut, () => dispatched = true, _ => { }, cancellation.Token);
Check(dispatched && untracked.Result == SessionResult.Untracked, "Dispatched a shortcut without a track target");
Console.WriteLine("All integration probe checks passed.");

static Process StartProbe(string executable) =>
    Process.Start(new ProcessStartInfo(executable, "--wait") { UseShellExecute = false, CreateNoWindow = true })
    ?? throw new InvalidOperationException("Probe child did not start.");

static void Check(bool condition, string description)
{
    if (!condition) throw new InvalidOperationException(description);
    Console.WriteLine($"PASS {description}");
}



