using System.Diagnostics;

using System.Text.Json;

namespace FakeSteam.Presentation;

internal sealed class PerformanceJournal

{

    private readonly object gate=new();

    private readonly Dictionary<string,(long Count,double Total,double Max)> operations=[];

    private readonly Queue<double> frames=[];

    private long lastFrame,interactionUntil;

    internal void BeginInteraction(){interactionUntil=Stopwatch.GetTimestamp()+(long)(Stopwatch.Frequency*2.5);lastFrame=0;}
    internal void Pause()=>lastFrame=0;
    internal IDisposable Measure(string name)=>new Timing(this,name);

    internal void Record(string name,double ms){lock(gate){var old=operations.GetValueOrDefault(name);operations[name]=(old.Count+1,old.Total+ms,Math.Max(ms,old.Max));}}

    internal void Frame(bool active){if(!active||Stopwatch.GetTimestamp()>interactionUntil){lastFrame=0;return;}var now=Stopwatch.GetTimestamp();var before=lastFrame;lastFrame=now;if(before==0)return;var ms=Stopwatch.GetElapsedTime(before,now).TotalMilliseconds;if(ms>2000)return;lock(gate){frames.Enqueue(ms);while(frames.Count>3600)frames.Dequeue();}}

    internal string Report(){lock(gate){var sorted=frames.Order().ToArray();var p95=sorted.Length==0?0:sorted[(int)((sorted.Length-1)*.95)];return $"Navigation frame samples: {sorted.Length} · 95% at or below {p95:0.0} ms · over 33 ms: {sorted.Count(v=>v>33.34)}\n\n"+string.Join("\n",operations.OrderByDescending(p=>p.Value.Max).Select(p=>$"{p.Key}: {p.Value.Total/p.Value.Count:0.0} ms average / {p.Value.Max:0.0} ms worst ({p.Value.Count} samples)"));}}

    private sealed class Timing(PerformanceJournal owner,string name):IDisposable{private readonly long start=Stopwatch.GetTimestamp();public void Dispose()=>owner.Record(name,Stopwatch.GetElapsedTime(start).TotalMilliseconds);}

}

