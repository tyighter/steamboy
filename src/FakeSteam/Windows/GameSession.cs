using System.Diagnostics;

using System.ComponentModel;

using System.Text.RegularExpressions;



namespace FakeSteam.Windows;



public sealed record TrackTarget(string Path, bool Directory)

{

    public bool Matches(string candidate) => Directory

        ? candidate.StartsWith(Path.TrimEnd(System.IO.Path.DirectorySeparatorChar) + System.IO.Path.DirectorySeparatorChar,

            StringComparison.OrdinalIgnoreCase)

        : string.Equals(Path, candidate, StringComparison.OrdinalIgnoreCase);



    public static TrackTarget[] For(Game game, Settings settings)

    {

        if (settings.Games.TryGetValue(game.Key, out var edit) && edit.TrackPaths is { } configured)

            return configured.Select(path =>

            {

                var absolute = settings.Resolve(path);

                return new TrackTarget(absolute, System.IO.Directory.Exists(absolute) || System.IO.Path.EndsInDirectorySeparator(path));

            }).ToArray();



        if (game.InstallDirectory is { } installed) return [new TrackTarget(installed, true)];
        if (game.EpicInstallDirectory is { } epicInstall) return [new TrackTarget(epicInstall, true)];

        var command = game.Executable?.Trim();

        if (string.IsNullOrEmpty(command)) return [];

        var exe = FirstExecutable(Environment.ExpandEnvironmentVariables(command));

        if (exe is null) return [];

        var start = game.StartDirectory?.Trim().Trim('"');

        if (!System.IO.Path.IsPathFullyQualified(exe) && !string.IsNullOrEmpty(start)

            && System.IO.Path.IsPathFullyQualified(start))

            exe = System.IO.Path.Combine(start, exe);

        return System.IO.Path.IsPathFullyQualified(exe) && System.IO.Path.GetExtension(exe).Equals(".exe", StringComparison.OrdinalIgnoreCase)

            && !SharedHosts.Contains(System.IO.Path.GetFileName(exe))

            ? [new TrackTarget(System.IO.Path.GetFullPath(exe), false)] : [];

    }



    private static string? FirstExecutable(string command)

    {

        if (command.StartsWith('"'))

        {

            var end = command.IndexOf('"', 1);

            return end > 1 ? command[1..end] : null;

        }

        var suffix = Regex.Match(command, @"\.exe(?=\s|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        return suffix.Success ? command[..(suffix.Index + suffix.Length)] : null;

    }



    private static readonly HashSet<string> SharedHosts = new(StringComparer.OrdinalIgnoreCase)

    { "cmd.exe", "powershell.exe", "pwsh.exe", "explorer.exe", "wscript.exe", "cscript.exe",

        "conhost.exe", "rundll32.exe", "msedge.exe", "chrome.exe", "python.exe", "pythonw.exe" };

}



public enum SessionPhase { Idle, Launching, WaitingForWindow, Running, Minimized, Background, TimedOut, Returned, Detached }

public enum SessionResult { Exited, StartupTimedOut, Untracked }

public sealed record SessionOutcome(SessionResult Result);



internal sealed record SessionSnapshot(string? GameKey,SessionPhase Phase,IntPtr Window,int ProcessId,DateTimeOffset Changed);

public sealed class GameSession(Settings settings, LauncherLog log)

{

    private readonly Dictionary<string,DateTime> launchTimes=[];
    private readonly object stateLock=new();
    private readonly HashSet<string> hostedGames=[];
    private SessionSnapshot snapshot=new(null,SessionPhase.Idle,IntPtr.Zero,0,DateTimeOffset.UtcNow);
    internal SessionSnapshot Snapshot {get{lock(stateLock)return snapshot;}}
    public SessionPhase Phase {get=>Snapshot.Phase;private set{lock(stateLock){var terminal=value is SessionPhase.Returned or SessionPhase.TimedOut or SessionPhase.Idle; snapshot=snapshot with{Phase=value,Window=terminal?IntPtr.Zero:snapshot.Window,ProcessId=terminal?0:snapshot.ProcessId,Changed=DateTimeOffset.UtcNow};}}}
    private void ObserveWindow(string game,IntPtr window,int owner){lock(stateLock){var phase=Desktop.IsGameWindowMinimized(window)?SessionPhase.Minimized:Desktop.IsForegroundGameWindow(window)?SessionPhase.Running:SessionPhase.Background;if(snapshot.GameKey!=game||snapshot.Window!=window||snapshot.ProcessId!=owner||snapshot.Phase!=phase)snapshot=new(game,phase,window,owner,DateTimeOffset.UtcNow);}}
    internal IntPtr TrackedWindow(Game game){var state=Snapshot;return state.GameKey==game.Key&&Desktop.GameWindowOpen(state.Window,state.ProcessId)?state.Window:IntPtr.Zero;}

    public void Detach()=>Phase=SessionPhase.Detached;

    internal IntPtr FindRunningWindow(Game game,SteamGameProcesses? tracking)

    {

        var ids=new HashSet<int>();tracking?.Include(ids);

        // An emulator executable can belong to many shortcuts. Only Steam's exact

        // shortcut process tracking identifies which of those games is running.

        var targets=TrackTarget.For(game,settings);
        if(!game.IsShortcut&&targets.Length>0)ids.UnionWith(Capture(targets,DateTime.MinValue).Keys.Select(p=>p.Item1));
        if(tracking is not null&&targets.Any(target=>!target.Directory)){
            var hosted=Desktop.GameWindow(ids.Where(id=>!IsLaunchExecutable(id,targets)).ToHashSet());
            lock(stateLock){if(hosted!=IntPtr.Zero)hostedGames.Add(game.Key);if(hostedGames.Contains(game.Key))return hosted;}
        }
        return Desktop.GameWindow(ids);

    }

    public async Task<SessionOutcome> RunAsync(Game game, Action dispatch, Action<string> status,

        CancellationToken cancellation, Action<IntPtr>? windowReady = null, string? steamRoot = null,

        Action<IntPtr>? windowChanged = null,bool attachExisting=false,IntPtr attachedWindow=default,
        Action<IntPtr>? loadingWindow = null)

    {

        var targets = TrackTarget.For(game, settings);

        lock(stateLock)snapshot=new(game.Key,SessionPhase.Launching,IntPtr.Zero,0,DateTimeOffset.UtcNow);

        var baseline = !attachExisting&&targets.Length > 0 ? Capture(targets, DateTime.MinValue).Keys.ToHashSet() : [];

        cancellation.ThrowIfCancellationRequested();

        var windowSearchSince=DateTime.UtcNow;
        var dispatchTime=attachExisting&&launchTimes.TryGetValue(game.Key,out var priorLaunch)?priorLaunch:windowSearchSince;
        if(!attachExisting)launchTimes[game.Key]=dispatchTime;

        var steamProcesses = windowReady is not null && steamRoot is not null ? new SteamGameProcesses(steamRoot, game.LaunchId,includeExisting:attachExisting) : null;

        dispatch();Phase=SessionPhase.WaitingForWindow;



        bool preferHostedGame;lock(stateLock)preferHostedGame=hostedGames.Contains(game.Key);
        var lastLoadingWindow = IntPtr.Zero;

        var timer = Stopwatch.StartNew();

        var deadline = TimeSpan.FromSeconds(Math.Clamp(settings.StartupTimeoutSeconds, 5, 300));

        if(attachedWindow!=IntPtr.Zero&&windowReady is not null)return await FollowWindow(attachedWindow,windowReady,()=>WithSteamProcesses([])).ConfigureAwait(false);

        if (targets.Length == 0)

        {

            if (windowReady is not null)

            {

                log.Write($"{game.Key}: detecting a new game window.");

                var fallback = IntPtr.Zero;

                var fallbackSince = TimeSpan.Zero;

                while (timer.Elapsed < deadline)

                {

                    cancellation.ThrowIfCancellationRequested();

                    var tracked = WithSteamProcesses([]);

                    var window = SelectWindow(tracked);

                    if (window != IntPtr.Zero)

                    {

                        return await FollowWindow(window, windowReady, () => WithSteamProcesses([])).ConfigureAwait(false);

                    }

                    // A tracked script can start its engine later. An unrelated new

                    // console or splash must not win that race and end the session.

                    var candidate = tracked.Count == 0 ? Desktop.NewGameWindow(windowSearchSince) : IntPtr.Zero;

                    if(candidate != fallback) { fallback=candidate; fallbackSince=timer.Elapsed; }

                    if(fallback != IntPtr.Zero && timer.Elapsed-fallbackSince >= TimeSpan.FromSeconds(1))

                        return await FollowWindow(fallback,windowReady,() => WithSteamProcesses([])).ConfigureAwait(false);

                    await Task.Delay(150, cancellation).ConfigureAwait(false);

                }

                Phase=SessionPhase.TimedOut;return new SessionOutcome(SessionResult.StartupTimedOut);

            }

            log.Write($"{game.Key}: no reliable executable to monitor. Configure TrackPaths.");

            Phase=SessionPhase.Detached;return new SessionOutcome(SessionResult.Untracked);

        }



        var lastSeen = TimeSpan.Zero;

        var seen = false;

        var ready = false;

        var logged = new HashSet<(int, DateTime)>();

        while (true)

        {

            cancellation.ThrowIfCancellationRequested();

            var processes = Capture(targets, dispatchTime.AddSeconds(-1));

            var fresh = processes.Where(pair => !baseline.Contains(pair.Key)).ToArray();

            if (fresh.Length > 0)

            {

                lastSeen = timer.Elapsed;

                seen = true;

                foreach (var (identity, path) in fresh)

                    if (logged.Add(identity)) log.Write($"{game.Key}: matched {Path.GetFileName(path)} (PID {identity.Item1}).");

                if (!ready)

                {

                    if (windowReady is null)

                    {

                        ready = true;

                        status($"Playing {game.Name}");

                    }

                }

            }

            else if (seen && windowReady is null)

            {

                if (timer.Elapsed - lastSeen >= TimeSpan.FromSeconds(2))

                {

                    log.Write($"{game.Key}: matched processes exited.");

                    Phase=SessionPhase.Returned;return new SessionOutcome(SessionResult.Exited);

                }

            }

            if (windowReady is not null)

            {

                var window = SelectWindow(WithSteamProcesses(fresh.Select(pair => pair.Key.Item1).ToHashSet()));

                if (window != IntPtr.Zero)

                    return await FollowWindow(window, windowReady, () => WithSteamProcesses(Capture(targets, dispatchTime.AddSeconds(-1))

                        .Keys.Where(key => !baseline.Contains(key)).Select(key => key.Item1).ToHashSet())).ConfigureAwait(false);

            }

            if (!ready && timer.Elapsed >= deadline)

            {

                log.Write($"{game.Key}: no playable window before the startup deadline.");

                Phase=SessionPhase.TimedOut;return new SessionOutcome(SessionResult.StartupTimedOut);

            }

            await Task.Delay(400, cancellation).ConfigureAwait(false);

        }



        HashSet<int> WithSteamProcesses(HashSet<int> ids)

        {

            steamProcesses?.Include(ids);

            return ids;

        }



        IntPtr SelectWindow(HashSet<int> ids)
        {
            // Steam may track a visible launcher and its game engine simultaneously.
            // Once the engine has a playable window, never fall back to that launcher.
            if (steamProcesses is not null && targets.Any(target => !target.Directory))
            {
                var engines = ids.Where(id => !IsLaunchExecutable(id,targets)).ToHashSet();
                var hosted = Desktop.GameWindow(engines, ReportLoadingWindow);
                if (hosted != IntPtr.Zero) {preferHostedGame = true;lock(stateLock)hostedGames.Add(game.Key);}
                if (preferHostedGame) return hosted;
            }
            return Desktop.GameWindow(ids, ReportLoadingWindow);
        }

        void ReportLoadingWindow(IntPtr window)
        {
            if (Phase != SessionPhase.WaitingForWindow || window == lastLoadingWindow) return;
            lastLoadingWindow = window;
            loadingWindow?.Invoke(window);
        }

        async Task<SessionOutcome> FollowWindow(IntPtr window, Action<IntPtr> handoff, Func<HashSet<int>> replacements)

        {

            var owner = Desktop.WindowProcessId(window);

            ObserveWindow(game.Key,window,owner);handoff(window);

            status($"Playing {game.Name}");

            log.Write($"{game.Key}: tracking the game window (PID {owner}).");

            var missingSince = timer.Elapsed;
            var nextCandidateCheck = TimeSpan.Zero;

            while (true)

            {

                cancellation.ThrowIfCancellationRequested();

                // Keep window-state observation responsive without scanning every process
                // on every poll throughout gameplay.
                if(timer.Elapsed>=nextCandidateCheck||!Desktop.GameWindowOpen(window,owner))
                {
                    nextCandidateCheck=timer.Elapsed+TimeSpan.FromMilliseconds(750);
                    var candidates = replacements();
                    candidates.Add(owner);
                    var replacement = SelectWindow(candidates);
                    if (replacement != IntPtr.Zero && replacement != window)
                    {
                        // The engine can appear before the launcher/splash disappears.
                        window = replacement;
                        owner = Desktop.WindowProcessId(window);
                        log.Write($"{game.Key}: handing off to game engine / replacement window (PID {owner}, handle {window}).");
                        ObserveWindow(game.Key,window,owner);windowChanged?.Invoke(window);
                        missingSince = timer.Elapsed;
                    }
                    else if (replacement == window && Desktop.GameWindowOpen(window, owner))
                    {
                        ObserveWindow(game.Key,window,owner);missingSince = timer.Elapsed;
                    }
                    else if (timer.Elapsed - missingSince >= (candidates.Any(ProcessAlive)
                        ? TimeSpan.FromSeconds(5) : TimeSpan.FromMilliseconds(900)))
                    {
                        log.Write($"{game.Key}: game window closed.");
                        Phase=SessionPhase.Returned;return new(SessionResult.Exited);
                    }
    
                }
                else ObserveWindow(game.Key,window,owner);

                await Task.Delay(150, cancellation).ConfigureAwait(false);

            }

        }

    }



    private static bool IsLaunchExecutable(int id,TrackTarget[] targets)
        {
            try
            {
                using var process = Process.GetProcessById(id);
                var path = process.MainModule?.FileName;
                return path is not null && targets.Any(target => !target.Directory && target.Matches(path));
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception) { return true; }
        }


    private static bool ProcessAlive(int id)

    {

        try { using var process=Process.GetProcessById(id); return !process.HasExited; }

        catch(Exception ex) when(ex is ArgumentException or InvalidOperationException or Win32Exception) { return false; }

    }



    private static Dictionary<(int, DateTime), string> Capture(TrackTarget[] targets, DateTime earliest)

    {

        var result = new Dictionary<(int, DateTime), string>();

        var processes = Process.GetProcesses();

        foreach (var process in processes)

        {

            using (process)

            {

                try

                {

                    var started = process.StartTime.ToUniversalTime();

                    if (started < earliest) continue;

                    var path = process.MainModule?.FileName;

                    if (!string.IsNullOrWhiteSpace(path) && targets.Any(target => target.Matches(path)))

                        result[(process.Id, started)] = path;

                }

                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException) { }

            }

        }

        return result;

    }

}

