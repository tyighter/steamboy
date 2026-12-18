using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Windows;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    internal const string RecompRoot = "D:/Games/recomps";
    internal const string TotkFolder = "The Legend of Zelda - Tears of the Kingdom [2023]";
    private const string DiamondFolder = "Pokémon Diamond (Luminescent Platinum) [2006]";
    private const string Sm64Folder = "Super Mario 64 [1996]";
    private const string SmashFolder = "Super Smash Bros. Ultimate [2018]";
    private const string SmashAvatarMod = "SteamBoy Mii Baseline";
    private sealed class AvatarModJob
    {
        internal bool Running;
        internal bool Queued;
        internal bool Force;
        internal bool Install;
        internal string? Message;
    }
    private readonly Dictionary<string, AvatarModJob> avatarModJobs = [];

    private string? AvatarModScript()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Update-AvatarMods.ps1");
        return File.Exists(path) ? path : null;
    }

    private IEnumerable<string> InstalledAvatarMods()
    {
        if (AvatarModScript() is null) yield break;
        foreach (var game in AvatarModGames)
            if (SupportsMod(game, ModDirectory(game)) && AvatarModInstallCount(game) > 0 &&
                (game.Key != "smash" || SmashAvatarModEnabled())) yield return game.Key;
    }

    private bool SmashAvatarModEnabled()
    {
        try
        {
            var root = Path.Combine(ModDirectory(AvatarModGames.Single(g => g.Key == "smash")), "mods");
            if (!File.Exists(Path.Combine(root, SmashAvatarMod, "native", "AvatarHeadgear.dll"))) return false;
            using var state = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root, "mods.json")));
            return state.RootElement.TryGetProperty("mods", out var mods) &&
                mods.TryGetProperty(SmashAvatarMod, out var mod) &&
                mod.TryGetProperty("enabled", out var enabled) && enabled.ValueKind == JsonValueKind.True;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            log.Write($"Smash avatar mod state: {ex.Message}");
            return false;
        }
    }

    private void QueueSavedAvatarMods(HorizonAvatarProfiles.Slot slot)
    {
        var main = AvatarProfiles.Main == slot;
        var targets = main ? InstalledAvatarMods().ToList() : new List<string>();
        if (!main && SmashAvatarModEnabled()) targets.Add("smash");
        // A FireRed build already renders the Main Avatar. Every other model
        // export still needs its own sheets, even when no game is installed.
        if (!targets.Contains(FullDexFireRed.Key)) QueueSprites(slot);
        QueueAvatarMods(targets);
    }

    internal static string? AvatarModTarget(Game? game)
    {
        if (game is not { IsShortcut: true }) return null;
        if (FullDexFireRed.Matches(game)) return FullDexFireRed.Key;
        var location = $"{game.Executable}|{game.StartDirectory}|{game.InstallDirectory}|{game.LaunchOptions}";
        if (location.Contains(TotkFolder, StringComparison.OrdinalIgnoreCase) ||
            game.Name.Contains("Tears of the Kingdom", StringComparison.OrdinalIgnoreCase)) return "totk";
        if (location.Contains(DiamondFolder, StringComparison.OrdinalIgnoreCase) ||
            game.Name.Contains("Luminescent Platinum", StringComparison.OrdinalIgnoreCase)) return "diamond";
        if (location.Contains(Sm64Folder, StringComparison.OrdinalIgnoreCase) ||
            game.Name.Equals("Super Mario 64", StringComparison.OrdinalIgnoreCase)) return "sm64";
        if (location.Contains(SmashFolder, StringComparison.OrdinalIgnoreCase) ||
            game.Name.Contains("Super Smash Bros. Ultimate", StringComparison.OrdinalIgnoreCase)) return "smash";
        return null;
    }

    private AvatarModJob? AvatarModStatus(Game? game) =>
        AvatarModTarget(game) is { } key ? avatarModJobs.GetValueOrDefault(key) : null;

    private bool AvatarModUpdating(Game? game)
    {
        if (AvatarModStatus(game)?.Running == true) return true;
        if (AvatarModTarget(game) is not { } key) return false;
        try
        {
            if (!Mutex.TryOpenExisting($"Local\\SteamBoy.AvatarMods.{key}", out var update)) return false;
            update.Dispose();
            return true;
        }
        catch (UnauthorizedAccessException) { return false; }
    }

    private bool BlockAvatarModLaunch(Game game)
    {
        if (!AvatarModUpdating(game)) return false;
        Status.Text = "Avatar mods are updating. Try again when the update finishes.";
        UpdateAvatarModStatus();
        return true;
    }

    private void UpdateAvatarModStatus()
    {
        var job = AvatarModStatus(Selected);
        var running = AvatarModUpdating(Selected);
        var message = job?.Running == true ? job.Message : running ? "Updating avatar mods…" : job?.Message;
        AvatarModStatusText.Text = message ?? "";
        AvatarModStatusPanel.Visibility = detailsOpen && message is not null ? Visibility.Visible : Visibility.Collapsed;
        AvatarModProgress.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        RefreshAvatarModButtons();
    }

    private void QueueSprites(HorizonAvatarProfiles.Slot slot, bool install = false)
    {
        if (AvatarModScript() is not { } script) return;
        var key = $"sprites-{slot.Id:N}";
        if (!avatarModJobs.TryGetValue(key, out var job)) avatarModJobs[key] = job = new();
        job.Install |= install;
        if (job.Running) job.Queued = true;
        else _ = RunAvatarModUpdate(key, job, script, slot);
    }

    private void QueueAvatarMods(IEnumerable<string>? targets = null, bool force = false, bool install = false)
    {
        if (AvatarModScript() is not { } script) return;
        foreach (var key in targets ?? InstalledAvatarMods())
        {
            if (!avatarModJobs.TryGetValue(key, out var job)) avatarModJobs[key] = job = new();
            job.Force |= force;
            job.Install |= install;
            if (job.Running)
            {
                job.Queued = true;
                continue;
            }
            _ = RunAvatarModUpdate(key, job, script);
        }
        UpdatePrimaryActionLabels();
    }

    private async Task RunAvatarModUpdate(string key, AvatarModJob job, string script, HorizonAvatarProfiles.Slot? sheetSlot = null)
    {
        job.Running = true;
        do
        {
            job.Queued = false;
            var force = job.Force;
            job.Force = false;
            var install = job.Install;
            job.Install = false;
            job.Message = sheetSlot is not null ? "Building avatar sprites." : "Updating avatar mods…";
            try
            {
                var powershell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
                var start = new ProcessStartInfo(powershell)
                {
                    WorkingDirectory = Path.GetDirectoryName(script)!,
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true
                };
                var folder = sheetSlot is null ? ModDirectory(AvatarModGames.Single(g => g.Key == key)) : settings.BaseDirectory;
                foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "RemoteSigned",
                             "-File", script, "-GameDirectory", folder, "-OnlyGame", sheetSlot is null ? key : "sprites",
                             "-AvatarRuntime", settings.BaseDirectory })
                    start.ArgumentList.Add(arg);
                if (key != "smash")
                {
                    start.ArgumentList.Add("-GlbPath");
                    start.ArgumentList.Add(Path.Combine(AvatarProfiles.DirectoryFor(sheetSlot ?? AvatarProfiles.Main), HorizonAvatarProfiles.ModelFile));
                }
                if (install) start.ArgumentList.Add("-Install");
                if (force) start.ArgumentList.Add("-Force");
                using var process = Process.Start(start) ?? throw new IOException("Could not start the avatar updater.");
                var errors = process.StandardError.ReadToEndAsync();
                while (await process.StandardOutput.ReadLineAsync() is { } line)
                {
                    var stage = line.StartsWith("Preparing avatar tools.") ? "Preparing avatar tools."
                        : line.Contains("] Waiting for ", StringComparison.Ordinal) ? "Avatar update waits for the game to close"
                        : line.Contains("] Applying avatar mods in uDPRE", StringComparison.Ordinal) ? "Applying avatar mods in uDPRE…"
                        : line.Contains("] Updating ", StringComparison.Ordinal) ? "Updating avatar mods…"
                        : null;
                    if (stage is not null && stage != job.Message && !closing.IsCancellationRequested)
                    {
                        job.Message = stage;
                        UpdateAvatarModStatus();
                    }
                }
                await process.WaitForExitAsync();
                var error = await errors;
                if (process.ExitCode != 0)
                    throw new IOException(string.IsNullOrWhiteSpace(error) ? $"Updater exited with code {process.ExitCode}." : error.Trim());
                if (key == "smash" && !closing.IsCancellationRequested)
                    await SmashAvatarMiis.Export(Path.Combine(folder, "miis"), AvatarProfiles, closing.Token);
                job.Message = null;
            }
            catch (OperationCanceledException) when (closing.IsCancellationRequested) { break; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException)
            {
                log.Write($"Avatar mod update ({key}): {ex.Message}");
                job.Message = sheetSlot is not null ? "Sprite export failed. See the SteamBoy log and retry with Build sprite."
                    : key == FullDexFireRed.Key ? "FireRed setup failed. See the SteamBoy log for the ROM or tool error."
                    : "Mod setup failed. See the SteamBoy log and retry setup.";
                if (sheetSlot != null && !closing.IsCancellationRequested)
                    Status.Text = "Sprite export failed. See the SteamBoy log, then choose Avatar mods > Build sprite.";
            }
        } while (job.Queued && !closing.IsCancellationRequested);
        job.Running = false;
        if (!closing.IsCancellationRequested)
        {
            if (key == FullDexFireRed.Key || sheetSlot is not null && avatarProfiles?.Main == sheetSlot)
                RefreshAdventurePlayer(repair: false);
            UpdatePrimaryActionLabels();
            RefreshAvatarModButtons();
        }
    }
}
