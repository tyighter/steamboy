using System.Text.Json;
using FakeSteam.Steam;
namespace FakeSteam.Presentation;
public partial class LauncherWindow
{
    private string? bladesSteamId;
    private SteamAccountStatistics bladesStatistics=new();
    private DateTime bladesStatisticsRefresh;
    private bool bladesStatisticsReading;
    private string? bladesStatisticsCacheAccount;
    private void RefreshBladesAccountStatistics(){
        if(bladesSteamId is not {} id)return;
        var path=Path.Combine(settings.BaseDirectory,"steam-cache","account-"+id+".json");
        if(bladesStatisticsCacheAccount!=id){
            bladesStatisticsCacheAccount=id;bladesStatistics=new();bladesStatisticsRefresh=DateTime.MinValue;
            try{if(File.Exists(path))bladesStatistics=JsonSerializer.Deserialize<SteamAccountStatistics>(File.ReadAllText(path))??new();}catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or JsonException){}
        }
        if(bladesStatisticsReading||DateTime.UtcNow<bladesStatisticsRefresh)return;
        bladesStatisticsReading=true;bladesStatisticsRefresh=DateTime.UtcNow.AddMinutes(5);
        _=Refresh();
        async Task Refresh(){
            try{
                var live=await SteamAccountStatisticsReader.Read(id,CancellationToken.None);
                if(live is null||bladesSteamId!=id)return;
                bladesStatistics=new(live.Level??bladesStatistics.Level,live.Achievements??bladesStatistics.Achievements);
                try{Directory.CreateDirectory(Path.GetDirectoryName(path)!);File.WriteAllText(path,JsonSerializer.Serialize(bladesStatistics));}catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){}
                if(bladesEnabled || horizonEnabled)Render(false);
            }catch(Exception ex){log.Write("Account statistics unavailable: "+ex.GetType().Name);}
            finally{bladesStatisticsReading=false;}
        }
    }
}
