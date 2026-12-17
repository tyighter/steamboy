using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using FakeSteam.Windows;

namespace FakeSteam;

internal sealed class CrashDiagnostics : IDisposable
{
    private static readonly TimeSpan StallThreshold = TimeSpan.FromSeconds(8);
    private static CrashDiagnostics? current;
    private readonly ConcurrentQueue<string> recent = new();
    private readonly object reportGate = new();
    private readonly DispatcherTimer heartbeat;
    private readonly Timer monitor;
    private readonly string file;
    private readonly DateTimeOffset started = DateTimeOffset.UtcNow;
    private readonly int uiThread = Environment.CurrentManagedThreadId;
    private readonly uint nativeUiThread = ThreadWaitChain.GetCurrentThreadId();
    private long lastPulse = Stopwatch.GetTimestamp();
    private long lastReportedPulse;
    private bool fatal;
    private string phase = "Starting the application";
    private string wallpaper = "Inactive";
    private string? launcherLog;

    internal CrashDiagnostics(string installationDirectory, Dispatcher dispatcher)
    {
        file = Path.Combine(installationDirectory, "crash.log");
        current = this;
        AppDomain.CurrentDomain.UnhandledException += OnUnhandled;
        heartbeat = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(1) };
        heartbeat.Tick += (_, _) => Volatile.Write(ref lastPulse, Stopwatch.GetTimestamp());
        heartbeat.Start();
        monitor = new Timer(_ => CheckHeartbeat(), null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
    }

    internal string ReportPath => file;

    internal void UseLauncherLog(string path) => Volatile.Write(ref launcherLog, path);

    internal static void Stage(string label)
    {
        if (Volatile.Read(ref current) is { } diagnostics)
        {
            Volatile.Write(ref diagnostics.phase, label);
            diagnostics.Add("Startup · " + label);
        }
    }

    internal static void WallpaperStage(string label)
    {
        if (Volatile.Read(ref current) is { } diagnostics)
        {
            Volatile.Write(ref diagnostics.wallpaper, label);
            diagnostics.Add("Wallpaper · " + label);
        }
    }

    internal static void Note(string message) => Volatile.Read(ref current)?.Add(message);

    private void Add(string message)
    {
        recent.Enqueue($"[{DateTimeOffset.UtcNow:O}] {message[..Math.Min(message.Length, 3000)]}");
        while (recent.Count > 80) recent.TryDequeue(out _);
    }

    internal void RecordFailure(string operation, object? error) => WriteReport(operation, error, fail: true);

    private void OnUnhandled(object sender, UnhandledExceptionEventArgs args) =>
        RecordFailure("Unhandled process exception", args.ExceptionObject);

    private void CheckHeartbeat()
    {
        var pulse = Volatile.Read(ref lastPulse);
        var delay = Stopwatch.GetElapsedTime(pulse);
        if (delay >= StallThreshold && Interlocked.Exchange(ref lastReportedPulse, pulse) != pulse)
            WriteReport($"UI dispatcher stalled for {delay.TotalSeconds:F1} seconds", null, fail: false);
    }

    private void WriteReport(string reason, object? error, bool fail)
    {
        lock (reportGate)
        {
            // Both WPF and AppDomain can report the same fatal exception.
            if (fatal) return;
            fatal = fail;
            var temporary = file + "." + Environment.ProcessId + ".pending";
            try
            {
                var report = new StringBuilder()
                    .AppendLine("SteamBoy crash and responsiveness report")
                    .AppendLine($"Time UTC: {DateTimeOffset.UtcNow:O}")
                    .AppendLine($"Started UTC: {started:O}")
                    .AppendLine($"SteamBoy: {typeof(App).Assembly.GetName().Version}")
                    .AppendLine($"Runtime: {RuntimeInformation.FrameworkDescription}; {RuntimeInformation.OSDescription}; {RuntimeInformation.ProcessArchitecture}")
                    .AppendLine($"Process: {Environment.ProcessId}; UI thread: {uiThread}; reporting thread: {Environment.CurrentManagedThreadId}")
                    .AppendLine($"Incident: {reason}")
                    .AppendLine($"Startup phase: {Volatile.Read(ref phase)}")
                    .AppendLine($"Live wallpaper phase: {Volatile.Read(ref wallpaper)}")
                    .AppendLine($"Last UI heartbeat: {Stopwatch.GetElapsedTime(Volatile.Read(ref lastPulse)).TotalSeconds:F1} seconds ago")
                    .AppendLine($"Launcher log: {Volatile.Read(ref launcherLog) ?? "(not initialized)"}");
                if (error is not null)
                    report.AppendLine().AppendLine("Exception and stack trace").AppendLine(error.ToString());
                else
                    report.AppendLine().AppendLine("The UI was blocked. The last recorded stages and events are listed below.")
                        .AppendLine($"UI wait chain: {ThreadWaitChain.Read(nativeUiThread)}");
                report.AppendLine().AppendLine("Recent events");
                foreach (var line in recent.ToArray()) report.AppendLine(line);
                File.WriteAllText(temporary, report.ToString());
                File.Move(temporary, file, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            { Debug.WriteLine($"Could not write {file}: {ex.Message}"); }
        }
    }

    public void Dispose()
    {
        heartbeat.Stop();
        monitor.Dispose();
        AppDomain.CurrentDomain.UnhandledException -= OnUnhandled;
        Interlocked.CompareExchange(ref current, null, this);
    }
}

