using System.Text.Json;
namespace FakeSteam.Steam;

internal sealed record SteamAccountStatistics(int? Level=null,long? Achievements=null);

internal static class SteamAccountStatisticsReader
{
    // Read the signed-in client's own data; never export session credentials.
    internal static async Task<SteamAccountStatistics?> Read(string steamId,CancellationToken cancellation)
    {
        if(!ulong.TryParse(steamId,out _))return null;
        var expression="""
        (async()=>{
          const cm=window.userProfileStore?.m_CMInterface;
          const id=cm?.m_steamid?.ConvertTo64BitString?.();
          if(id!==STEAMID)return {};
          const mini=window.friendStore?.m_FriendsUIFriendStore?.self?.miniProfileData;
          mini?.EnsureCommunityDataLoaded();
          for(let n=0;n<20&&mini&&!mini.community_data_ready;n++)await new Promise(r=>setTimeout(r,100));
          let req;window.webpackChunksteamui?.push([["steamboy-account-"+Date.now()],{},r=>req=r]);
          let player;
          for(const [key,factory] of Object.entries(req?.m??{})){
            if(!factory.toString().includes('Player.GetAchievementsProgress#1'))continue;
            player=Object.values(req(key)).find(v=>v&&typeof v.GetAchievementsProgress==='function');
            if(player)break;
          }
          let achievements=null;
          if(player&&window.appStore?.m_bIsInitialized&&window.appStore?.allApps){
            const ids=[...new Set(appStore.allApps.filter(a=>a.app_type===1&&a.rt_last_time_played>0&&a.appid<2147483648).map(a=>a.appid))];
            let sum=0,ok=true;
            for(let i=0;i<ids.length;i+=200){
              const response=await player.GetAchievementsProgress(cm.GetServiceTransport(),{steamid:id,include_unvetted_apps:true,appids:ids.slice(i,i+200)});
              if(response.GetEResult()!==1){ok=false;break;}
              for(const game of response.Body().toObject().achievement_progress??[])sum+=Number(game.unlocked)||0;
            }
            if(ok)achievements=sum;
          }
          return {level:mini?.community_data_ready?mini.player_level:null,achievements};
        })()
        """.Replace("STEAMID",JsonSerializer.Serialize(steamId));
        var result=await SteamUiBridge.Evaluate(expression,cancellation,12000);
        return result is {} data?Parse(data):null;
    }
    internal static SteamAccountStatistics? Parse(JsonElement data)
    {
        int? level=data.TryGetProperty("level",out var l)&&l.TryGetInt32Safe(out var n)&&n>=0?n:null;
        long? achievements=data.TryGetProperty("achievements",out var a)&&a.ValueKind==JsonValueKind.Number&&a.TryGetInt64(out var count)&&count>=0?count:null;
        return level is null&&achievements is null?null:new(level,achievements);
    }
    private static bool TryGetInt32Safe(this JsonElement value,out int number){number=0;return value.ValueKind==JsonValueKind.Number&&value.TryGetInt32(out number);}
}
