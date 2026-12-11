using System.Diagnostics;

namespace FakeSteam.Presentation;

internal sealed class PerformanceJournal

{

    private readonly object gate=new();

    private readonly Dictionary<string,(long Count,double Total,double Max)> operations=[];

    private readonly Queue<(string Theme, int? TargetFps, double Milliseconds)> frames = [];

    private long interactionUntil, lastFrameTimestamp;
    private TimeSpan? lastRenderingTime;

    internal void BeginInteraction(){interactionUntil=Stopwatch.GetTimestamp()+(long)(Stopwatch.Frequency*2.5);Pause();}
    internal void Pause() => lastRenderingTime = null;
    internal IDisposable Measure(string name)=>new Timing(this,name);

    internal void Record(string name,double ms){lock(gate){var old=operations.GetValueOrDefault(name);operations[name]=(old.Count+1,old.Total+ms,Math.Max(ms,old.Max));}}

    internal void Frame(bool active, TimeSpan renderingTime, string theme, int? targetFps)
    {
        var now = Stopwatch.GetTimestamp();
        if (!active || now > interactionUntil)
        {
            Pause();
            return;
        }
        var previousRenderingTime = lastRenderingTime;
        if (renderingTime == previousRenderingTime) return;
        var previousTimestamp = lastFrameTimestamp;
        lastRenderingTime = renderingTime;
        lastFrameTimestamp = now;
        if (previousRenderingTime is null) return;
        var milliseconds = Stopwatch.GetElapsedTime(previousTimestamp, now).TotalMilliseconds;
        if (milliseconds > 2000) return;
        lock (gate)
        {
            frames.Enqueue((theme, targetFps, milliseconds));
            while (frames.Count > 3600) frames.Dequeue();
        }
    }

    internal string Report()
    {
        lock (gate)
        {
            var summaries = frames.GroupBy(frame => (frame.Theme, frame.TargetFps)).Select(group =>
            {
                var sorted = group.Select(frame => frame.Milliseconds).Order().ToArray();
                var p95 = sorted[(int)((sorted.Length - 1) * .95)];
                var summary = $"{group.Key.Theme} · {sorted.Length} navigation frames · p95 {p95:0.0} ms";
                if (group.Key.TargetFps is { } fps)
                {
                    var budget = Math.Round(1000d / fps);
                    summary += $" · {fps} fps target · {sorted.Count(ms => ms > budget)} over {budget:0} ms";
                }
                return summary;
            });
            return (frames.Count == 0 ? "Navigation frame samples: 0" : string.Join("\n", summaries)) + "\n\n" +
                string.Join("\n", operations.OrderByDescending(p => p.Value.Max).Select(p =>
                    $"{p.Key}: {p.Value.Total / p.Value.Count:0.0} ms average / {p.Value.Max:0.0} ms worst ({p.Value.Count} samples)"));
        }
    }

    private sealed class Timing(PerformanceJournal owner,string name):IDisposable{private readonly long start=Stopwatch.GetTimestamp();public void Dispose()=>owner.Record(name,Stopwatch.GetElapsedTime(start).TotalMilliseconds);}

}

