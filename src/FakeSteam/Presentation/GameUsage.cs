using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using FakeSteam.Steam;
namespace FakeSteam.Presentation;
internal sealed class GameUsage(Settings settings)
{
    internal sealed record Entry(double Minutes=0,DateTimeOffset? LastPlayed=null);
    private Dictionary<string,Entry>? tracked;private Dictionary<string,(int? Minutes,string? Last)> steam=[];private string? source;private DateTime stamp;private long readAt;
    private readonly Dictionary<string, (long RefreshAfter, Entry? Entry)> saves = [];
    private string FileName=>Path.Combine(settings.BaseDirectory,"game-usage.json");
    private Dictionary<string,Entry> Tracked {get{if(tracked is not null)return tracked;try{return tracked=File.Exists(FileName)?JsonSerializer.Deserialize<Dictionary<string,Entry>>(File.ReadAllText(FileName))??[]:[];}catch(Exception ex)when(ex is IOException or JsonException){return tracked=[];}}}
    internal void Record(Game game,double minutes){var prior=Tracked.GetValueOrDefault(game.Key)??new();Tracked[game.Key]=new(prior.Minutes+Math.Max(0,minutes),DateTimeOffset.UtcNow);Directory.CreateDirectory(settings.BaseDirectory);File.WriteAllText(FileName+".tmp",JsonSerializer.Serialize(Tracked));File.Move(FileName+".tmp",FileName,true);}
    internal Task RefreshSteam(string? account)=>Task.Run(()=>{
        var path=account is null?null:Path.Combine(account,"config","localconfig.vdf");
        if(Environment.TickCount64>readAt){readAt=Environment.TickCount64+5000;try{var modified=path is null?DateTime.MinValue:File.GetLastWriteTimeUtc(path);if(path!=source||modified!=stamp){source=path;stamp=modified;var loaded=new Dictionary<string,(int? Minutes,string? Last)>();if(path is not null&&File.Exists(path)){var apps=KeyValues.ReadText(path).Get<Dictionary<string,object>>("UserLocalConfigStore")?.Get<Dictionary<string,object>>("Software")?.Get<Dictionary<string,object>>("Valve")?.Get<Dictionary<string,object>>("Steam")?.Get<Dictionary<string,object>>("apps");if(apps is not null)foreach(var (id,value) in apps)if(value is Dictionary<string,object> entry)loaded[id]=(int.TryParse(entry.Get<string>("Playtime"),out var steamMinutes)?steamMinutes:null,entry.Get<string>("LastPlayed"));}Volatile.Write(ref steam,loaded);}}catch(Exception ex)when(ex is IOException or InvalidDataException or UnauthorizedAccessException){}}
    });

    internal async Task Refresh(Game game, string? account)
    {
        await RefreshSteam(account);
        await Task.Run(() => RefreshSave(game));
    }

    private void RefreshSave(Game game)
    {
        var target = LauncherWindow.AvatarModTarget(game);
        if (target is not ("totk" or "diamond")) return;
        lock (saves)
            if (saves.TryGetValue(target, out var cached) && Environment.TickCount64 < cached.RefreshAfter) return;
        Entry? entry = null;
        try { entry = SavePlaytime.Read(target); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        lock (saves) saves[target] = (Environment.TickCount64 + 5000, entry);
    }
    internal string Describe(Game game,string? account,string state) => ActivityFor(game, state).Summary;

    internal readonly record struct Activity(string State, string Duration, string LastPlayed)
    {
        internal string Summary => $"{State}  ·  {Duration}  ·  Last played: {LastPlayed}";
    }

    internal Activity ActivityFor(Game game, string state)
    {
        var known=steam.GetValueOrDefault(game.ArtworkId.ToString(CultureInfo.InvariantCulture));var local=Tracked.GetValueOrDefault(game.Key);
        Entry? saved;
        lock (saves) saved=LauncherWindow.AvatarModTarget(game) is { } target ? saves.GetValueOrDefault(target).Entry : null;
        var minutes=saved?.Minutes??known.Minutes??local?.Minutes;
        var time=minutes is null?"Playtime unavailable":minutes<60?$"{minutes:0} min played":$"{minutes/60:0.#} h played";
        if(saved is not null)time+=" in latest save";
        else if(known.Minutes is null&&local is not null)time+=" in SteamBoy";
        DateTimeOffset? last=null;if(long.TryParse(known.Last??game.LastPlayed,out var seconds)&&seconds>0&&seconds<253402300800)last=DateTimeOffset.FromUnixTimeSeconds(seconds);if(local?.LastPlayed is {} own&&(last is null||own>last))last=own;
        if(saved?.LastPlayed is {} stored&&(last is null||stored>last))last=stored;
        return new(state, time, last is {} date ? date.ToLocalTime().ToString("d", CultureInfo.CurrentCulture) : "Unknown");
    }
}
