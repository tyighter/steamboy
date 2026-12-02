using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using FakeSteam.Windows;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private readonly List<ArtworkActivity> artworkActivities = [];
    private DispatcherTimer? artworkHeartbeat;
    private Timer? artworkWatchdog;
    private long lastArtworkHeartbeat;
    private long reportedArtworkHeartbeat;
    private string? watchedArtworkPhase;
    private long artworkWatchUntil;

    private ArtworkActivity BeginArtworkActivity(string message)
    {
        artworkIdle.Stop();
        artworkPrediction?.Cancel();
        artworkPlan = "";
        var activity = new ArtworkActivity(this, message);
        artworkActivities.Add(activity);
        UpdateArtworkActivity();
        log.Write($"Artwork activity started: {message}");
        return activity;
    }

    private void UpdateArtworkActivity()
    {
        if (closing.IsCancellationRequested) return;
        ArtworkActivityPanel.Visibility = artworkActivities.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (artworkActivities.LastOrDefault() is not { } activity)
        {
            return;
        }

        ArtworkActivityText.Text = activity.Message;
        Volatile.Write(ref watchedArtworkPhase, activity.Message);
        if (artworkHeartbeat is null)
        {
            artworkHeartbeat = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(500) };
            artworkHeartbeat.Tick += (_, _) =>
            {
                var now = Stopwatch.GetTimestamp();
                Volatile.Write(ref lastArtworkHeartbeat, now);
                if (artworkActivities.Count > 0 || now < artworkWatchUntil) return;
                Volatile.Write(ref watchedArtworkPhase, null);
                artworkHeartbeat.Stop();
                artworkWatchdog?.Change(Timeout.Infinite, Timeout.Infinite);
            };
            var uiThread = ThreadWaitChain.GetCurrentThreadId();
            artworkWatchdog = new Timer(_ =>
            {
                var heartbeat = Volatile.Read(ref lastArtworkHeartbeat);
                var gap = Stopwatch.GetElapsedTime(heartbeat);
                if (gap >= TimeSpan.FromSeconds(2) && Volatile.Read(ref watchedArtworkPhase) is { } phase &&
                    Interlocked.Exchange(ref reportedArtworkHeartbeat, heartbeat) != heartbeat)
                {
                    log.Write($"Artwork UI dispatcher delayed {gap.TotalMilliseconds:F0} ms during {phase}");
                    log.Write($"Artwork UI wait chain: {ThreadWaitChain.Read(uiThread)}");
                }
            });
            Closed += (_, _) =>
            {
                Volatile.Write(ref watchedArtworkPhase, null);
                artworkHeartbeat.Stop();
                artworkWatchdog?.Dispose();
                artworkWatchdog = null;
            };
        }
        if (!artworkHeartbeat.IsEnabled)
        {
            Volatile.Write(ref lastArtworkHeartbeat, Stopwatch.GetTimestamp());
            artworkHeartbeat.Start();
            artworkWatchdog?.Change(1000, 1000);
        }
    }

    private void ContinueArtworkWatch(string phase)
    {
        if (artworkHeartbeat?.IsEnabled != true || artworkActivities.Count > 0 || closing.IsCancellationRequested) return;
        artworkWatchUntil = Stopwatch.GetTimestamp() + 120 * Stopwatch.Frequency;
        Volatile.Write(ref watchedArtworkPhase, phase);
    }

    private sealed class ArtworkActivity(LauncherWindow window, string message) : IDisposable
    {
        private readonly long started = Stopwatch.GetTimestamp();
        private readonly string operation = message;
        internal string Message { get; private set; } = message;

        internal void Report(string status)
        {
            Message = status;
            window.UpdateArtworkActivity();
        }

        public void Dispose()
        {
            if (!window.artworkActivities.Remove(this)) return;
            window.UpdateArtworkActivity();
            window.ContinueArtworkWatch($"follow-up after {operation}");
            window.log.Write($"Artwork activity ({operation}) took {Stopwatch.GetElapsedTime(started).TotalMilliseconds:F0} ms.");
        }
    }
}
