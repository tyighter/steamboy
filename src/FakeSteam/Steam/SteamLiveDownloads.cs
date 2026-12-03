using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace FakeSteam.Steam;

internal sealed record SteamDownloadSnapshot(double? Progress,bool Started,bool Paused,int? InstallerState,bool InstallerMatches)
{
    public static SteamDownloadSnapshot Parse(JsonElement value){
        bool Flag(string key)=>value.TryGetProperty(key,out var flag)&&flag.ValueKind==JsonValueKind.True;
        double? progress=value.TryGetProperty("progress",out var p)&&p.ValueKind==JsonValueKind.Number&&p.TryGetDouble(out var n)&&double.IsFinite(n)?Math.Clamp(n,0,1):null;
        int? state=value.TryGetProperty("installerState",out var s)&&s.ValueKind==JsonValueKind.Number&&s.TryGetInt32(out var i)?i:null;
        return new(progress,Flag("started"),Flag("paused"),state,Flag("installerMatches"));
    }
}

// Read-only access to the same live counters used by Steam's Downloads view.
// Steam already exposes this interface locally on this setup; no client flags are changed.
internal sealed class SteamLiveDownloads
{
    private DateTime retryAfter;
    public async Task<SteamDownloadSnapshot?> Read(ulong appId,CancellationToken cancellation)
    {
        if(DateTime.UtcNow<retryAfter)return null;
            var expression="(async()=>{const id="+appId.ToString(System.Globalization.CultureInfo.InvariantCulture)+";"+
                "const item=window.downloadsStore?.GetDownloadItem(id,'0');const overview=window.downloadsStore?.LocalDownloadOverview;"+
                "const update=item?.update_type_info?.[0];const primary=overview?.update_appid===id&&!overview.update_is_workshop&&!overview.update_is_shader&&!overview.update_is_upload;"+
                "const percent=primary?overview.overall_percent_complete:update?.has_update?update.overall_percent_complete:null;"+
                "const manager=await window.SteamClient?.Installs?.GetInstallManagerInfo();"+
                "return {progress:Number.isFinite(percent)?percent/100:null,started:!!item&&!item.completed&&(item.active||item.paused||item.queue_index>=0||!!update?.has_update),"+
                "paused:!!item?.paused,installerState:manager?.eInstallState??null,installerMatches:manager?.currentAppID===id||!!manager?.rgApps?.some(a=>a.nAppID===id)};})()";
        var result=await SteamUiBridge.Evaluate(expression,cancellation,1500);
        if(result is { } value)return SteamDownloadSnapshot.Parse(value);
        retryAfter=DateTime.UtcNow.AddSeconds(10);return null;
    }
}

internal sealed class SteamInstallHandoff(DateTime started)
{
    private bool sawDialog;
    public bool ShouldReturn(SteamDownloadSnapshot? live,SteamInstallation manifest,DateTime now)
    {
        var elapsed=(now-started).TotalSeconds;
        if(live is {InstallerMatches:true,InstallerState:>0 and <14}){sawDialog=true;return false;}
        if(live is {InstallerMatches:true,InstallerState:15}){sawDialog=true;return false;}
        if(live is {InstallerMatches:true,InstallerState:16})return sawDialog||elapsed>=2;
        if(live is {InstallerMatches:true,InstallerState:14}&&(live.Started||manifest.Installing||manifest.Installed))return elapsed>=1;
        if(live is {InstallerMatches:true,InstallerState:0}&&sawDialog)return true;
        return (live is null||!live.InstallerMatches)&&elapsed>=2&&(manifest.Installing||manifest.Installed);
    }
}
