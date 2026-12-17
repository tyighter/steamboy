using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using FakeSteam;
using FakeSteam.Presentation;
using Microsoft.Web.WebView2.Wpf;

class AvatarPerformance
{
    const BindingFlags Members = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static readonly Type LauncherType = typeof(LauncherWindow);
    static object? Field(object target, string name) => target.GetType().GetField(name, Members)!.GetValue(target);
    static object? Property(object target, string name) => target.GetType().GetProperty(name, Members)!.GetValue(target);
    static object? Call(object target, string name, params object?[] args)
    {
        try { return target.GetType().GetMethod(name, Members)!.Invoke(target, args); }
        catch (TargetInvocationException ex) when (ex.InnerException is { } inner)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(inner).Throw();
            throw;
        }
    }
    static void Press(LauncherWindow launcher, string action) =>
        Call(launcher, "Execute", Enum.Parse(LauncherType.Assembly.GetType("FakeSteam.Windows.PadAction")!, action));

    [STAThread] static int Main()
    {
        var args = Environment.GetCommandLineArgs();
        if (args is not [_, "--config", var path] ||
            !File.Exists(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, ".stress-copy")) ||
            Settings.Load(path).ShortcutFolder is not null)
            throw new ArgumentException("Provide --config for an isolated runtime copy with .stress-copy and startup imports disabled.");
        foreach (var location in new[] { AppContext.BaseDirectory, Path.GetDirectoryName(Path.GetFullPath(path))! })
            for (var dir = new DirectoryInfo(location); dir != null; dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "Update-AvatarMods.ps1")))
                    throw new ArgumentException("Run the probe and runtime copy outside the mod updater tree.");
        var app = new App();
        app.InitializeComponent();
        // A second instance may exit before the probe runs.
        var exit = 1;
        app.Startup += async (_, _) =>
        {
            await Task.Delay(220);
            try { await Check(app); exit = 0; }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                if (app.MainWindow is LauncherWindow launcher)
                {
                    foreach (var owned in launcher.OwnedWindows.OfType<Window>().ToArray()) owned.Close();
                    Call(launcher, "QuitCompletely");
                }
                else app.Shutdown(1);
            }
        };
        var result = app.Run();
        return exit == 0 ? result : exit;
    }

    static async Task Check(App app)
    {
        Console.WriteLine($"Production App startup under PID {Environment.ProcessId}");
        LauncherWindow? window = null;
        await Until(() => (window = app.MainWindow as LauncherWindow) is not null &&
            Field(window, "startupComplete") is true && window.IsLoaded, 35, "real library startup");
        var launcher = window!;
        var library = Field(launcher, "library")!;
        var settings = (Settings)Field(launcher, "settings")!;
        var recent = (IReadOnlyList<Game>)Field(launcher, "recent")!;
        var gameCount = ((IReadOnlyList<Game>)Property(library, "Games")!).Count;
        var collections = (System.Collections.ICollection)Property(library, "Collections")!;
        if (gameCount == 0 || recent.Count == 0)
            throw new IOException($"Real library did not load: {gameCount} games, {recent.Count} recent, {collections.Count} collections.");
        Console.WriteLine($"Real library: {gameCount} games, {recent.Count} recent, {collections.Count} collections under {settings.BaseDirectory}");

        var scene = (Image)launcher.FindName("WallpaperScene");
        bool Live() => Field(launcher, "homeAvatarFigure") is { } avatar && Field(avatar, "liveReady") is true &&
            Property(avatar, "Playing") is true;
        var cycles = int.Parse(Environment.GetEnvironmentVariable("STEAMBOY_STRESS_CYCLES") ?? "3");
        if (cycles < 1) throw new ArgumentOutOfRangeException(nameof(cycles));
        var profiles = Property(launcher, "AvatarProfiles")!;
        var directory = (string)Call(profiles, "DirectoryFor", Property(profiles, "Main"))!;
        var expected = new List<string> { "horizon-avatar.json", "horizon-avatar.glb" };
        var assignments = Path.Combine(directory, "horizon-outfit-designations.json");
        if (File.Exists(assignments))
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(assignments));
            expected.AddRange(doc.RootElement.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.Object)
                .Select(p => p.Name + ".glb"));
        }
        if (Field(launcher, "exportHorizonAvatar") is not true)
            throw new Exception("Enable avatar export in the isolated runtime.");
        foreach (var theme in new[] { 2, 0 })
        {
            Call(launcher, "ApplyTheme", theme);
            Call(launcher, "ResetToHome");
            var name = theme == 2 ? "XMB" : "Standard";
            await Until(() => scene.Source != null, 24, "live wallpaper frame");
            var request = Field(launcher, "liveWallpaperRequest") ?? throw new Exception("Wallpaper inactive");
            await Until(Live, 30, "live avatar");
            Console.WriteLine($"{name} {launcher.ActualWidth}x{launcher.ActualHeight} live media ready");
            for (int i = 1; i <= cycles; i++)
            {
                var files = expected.Select(f => Path.Combine(directory, f)).ToDictionary(f => f, File.GetLastWriteTimeUtc);
                var clock = Stopwatch.StartNew();
                var pulse = new List<double>();
                var webTimes = new List<double>();
                using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(3));
                var watch = Task.Run(async () =>
                {
                    while (!stop.IsCancellationRequested)
                    {
                        await Task.Delay(16);
                        var at = Stopwatch.GetTimestamp();
                        await launcher.Dispatcher.InvokeAsync(() => pulse.Add(Stopwatch.GetElapsedTime(at).TotalMilliseconds), DispatcherPriority.Input);
                    }
                });
                Console.WriteLine($"{name} {i} opening");
                var probe = DriveEditor();
                if (theme == 2) Press(launcher, "X");
                else
                {
                    Press(launcher, "Settings");
                    Call(launcher, "OpenHorizonAvatar");
                    if (Field(launcher, "settingsOpen") is true) Press(launcher, "Settings");
                }
                var returned = clock.ElapsedMilliseconds;
                var exportInput = Stats(pulse);
                pulse.Clear();
                await probe;
                await Dispatcher.Yield(DispatcherPriority.Input);
                var start = Stopwatch.GetTimestamp();
                Press(launcher, "Settings");
                if (Field(launcher, "settingsOpen") is not true) throw new Exception("Settings ignored");
                await Dispatcher.Yield(DispatcherPriority.Input);
                var latency = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                Press(launcher, "Settings");
                if (Field(launcher, "settingsOpen") is not false) throw new Exception("Settings stuck");
                await Until(Live, 25, "live avatar after save");
                if (scene.Source == null || !ReferenceEquals(request, Field(launcher, "liveWallpaperRequest")))
                    throw new Exception("Wallpaper lost or restarted");
                stop.Cancel();
                await watch;
                foreach (var (path, stamp) in files)
                    if (File.GetLastWriteTimeUtc(path) <= stamp || new FileInfo(path).Length < 1000)
                        throw new Exception($"Export missing or stale: {Path.GetFileName(path)}");
                Console.WriteLine($"PASS {name} {i} return={returned}ms settings={latency:F1}ms live={clock.ElapsedMilliseconds}ms export={exportInput} returnInput={Stats(pulse)} web={Stats(webTimes)}");
                async Task DriveEditor()
                {
                    Window? chooser = null, editor = null;
                    try
                    {
                        if (theme == 0)
                        {
                            await Until(() => (chooser = launcher.OwnedWindows.OfType<Window>()
                                .FirstOrDefault(w => w.IsVisible && w.Title == "Horizon avatar")) != null, 6, "chooser");
                            _ = launcher.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => Call(chooser!, "ChooseRow", 0)));
                        }
                        var owner = chooser ?? (Window)launcher;
                        await Until(() => (editor = owner.OwnedWindows.OfType<Window>().FirstOrDefault(w =>
                            w.IsVisible && w.GetType().Name == "HorizonAvatarEditor")) != null, 8, "editor");
                        var preview = (WebView2CompositionControl)Field(editor!, "browser")!;
                        await Until(() => preview.CoreWebView2 != null && preview.Source?.Host == "steamboy-avatar.invalid", 16, "browser");
                        var web = preview.CoreWebView2;
                        string? status = null;
                        while (editor!.IsVisible)
                        {
                            var state = await web.ExecuteScriptAsync("document.querySelector('#save')?.disabled === false ? 'ready' : document.querySelector('#status')?.textContent").WaitAsync(TimeSpan.FromSeconds(5));
                            if (state != status) Console.WriteLine($"  {clock.ElapsedMilliseconds}ms {status = state}");
                            if (state == "\"ready\"") break;
                            if (clock.Elapsed.TotalSeconds > 40) throw new TimeoutException("Save unavailable");
                            await Task.Delay(100);
                        }
                        Console.WriteLine($"  opening input={Stats(pulse)}");
                        pulse.Clear();
                        clock.Restart();
                        await web.ExecuteScriptAsync("window.steamboyPad('save');window.steamboyPad('save');true");
                        while (editor.IsVisible)
                        {
                            await Task.Delay(30);
                            if (!editor.IsVisible) break;
                            var at = Stopwatch.GetTimestamp();
                            try
                            {
                                var state = await web.ExecuteScriptAsync("document.querySelector('#status').textContent").WaitAsync(TimeSpan.FromSeconds(5));
                                if (editor.IsVisible) webTimes.Add(Stopwatch.GetElapsedTime(at).TotalMilliseconds);
                                if (state != status) Console.WriteLine($"  +{clock.ElapsedMilliseconds}ms {status = state}");
                            }
                            catch (Exception) when (!editor.IsVisible) { break; }
                            if (clock.Elapsed.TotalSeconds > 100) throw new TimeoutException("Saving avatar");
                        }
                        if (editor.DialogResult != true) throw new Exception("Save failed");
                    }
                    finally
                    {
                        if (editor?.IsVisible == true) editor.Close();
                        if (chooser?.IsVisible == true) chooser.Close();
                    }
                }
            }
        }
        Call(launcher, "QuitCompletely");
    }

    static string Stats(List<double> times)
    {
        if (times.Count == 0) return "none";
        times.Sort();
        return $"n={times.Count},p95={times[(int)(times.Count * .95)]:F1},max={times[^1]:F1}ms";
    }
    static async Task Until(Func<bool> test, double seconds, string description)
    {
        var watch = Stopwatch.StartNew();
        while (!test())
        {
            if (watch.Elapsed.TotalSeconds > seconds) throw new TimeoutException("Waiting for " + description);
            await Task.Delay(45);
        }
    }
}

