namespace FakeSteam.Presentation;

public partial class LauncherWindow

{

    private readonly object mediaQueueGate=new();private CancellationTokenSource? mediaQueueCancellation;private volatile string mediaQueueStatus="No trailer downloads queued.";

    private readonly HashSet<string> pendingNewMedia=[];
    private readonly System.Windows.Threading.DispatcherTimer newMediaTimer=new(){Interval=TimeSpan.FromSeconds(2)};
    private void CheckNewMedia(){if(!startupComplete||busy||!IsVisible||!gameMedia.TrailerCacheEnabled||(gameMedia.DownloadsPaused||gameMedia.GameSuspended)||pendingNewMedia.Count==0||mediaQueueCancellation is not null)return;var fresh=AllGames().Where(g=>pendingNewMedia.Contains(g.Key)).ToArray();pendingNewMedia.Clear();if(fresh.Length>0)StartMediaQueue(fresh);}
    private void CancelMediaQueue(){lock(mediaQueueGate)mediaQueueCancellation?.Cancel();}

    private async Task WaitForMediaQueue(CancellationToken token){while(gameMedia.DownloadsPaused||gameMedia.GameSuspended){mediaQueueStatus=gameMedia.GameSuspended?"Trailer queue paused while a game is running.":"Trailer queue paused.";await Task.Delay(500,token);}}

    private void StartMediaQueue(IReadOnlyList<Game> games){

        if (!gameMedia.TrailerCacheEnabled) { mediaQueueStatus = "Trailer caching is off."; return; }
        var assets=theme;if(assets is null)return;var selectedKey=Selected?.Key;var recentKeys=recent.Select(g=>g.Key).ToHashSet();games=games.OrderBy(g=>g.Key==selectedKey?0:recentKeys.Contains(g.Key)?1:2).ToArray();

        var request=CancellationTokenSource.CreateLinkedTokenSource(closing.Token);lock(mediaQueueGate){mediaQueueCancellation?.Cancel();mediaQueueCancellation=request;}var account=library.UserDirectory;

        _=Task.Run(async()=>{var saved=0;var skipped=0;var failed=0;try{

            foreach(var game in games){request.Token.ThrowIfCancellationRequested();await WaitForMediaQueue(request.Token);mediaQueueStatus=$"Trailer queue: {saved} saved / {skipped} cached / {failed} unavailable · {game.Name}";

                var media=await gameMedia.Read(game,account,assets.MediaIdentity(game).SteamId,request.Token,background:true);var trailer=media.Items.FirstOrDefault(m=>m.IsTrailer);if(trailer is null){failed++;continue;}if(gameMedia.SavedTrailer(trailer) is not null){skipped++;continue;}

                Uri? result=null;var attempts=0;
                while(result is null&&attempts<2){request.Token.ThrowIfCancellationRequested();await WaitForMediaQueue(request.Token);result=await gameMedia.Playable(trailer,request.Token,background:true);if(result is not null)break;if(gameMedia.GameSuspended||gameMedia.DownloadsPaused)continue;attempts++;if(attempts<2)await Task.Delay(500,request.Token);}
                if(result is not null){saved++;gameMedia.ClearMediaFailure(game.Key);}else if(!request.IsCancellationRequested){failed++;gameMedia.RecordMediaFailure(game.Key,"Trailer download unavailable",trailer.Source);}


            }

            if(ReferenceEquals(mediaQueueCancellation,request))mediaQueueStatus=$"Trailer queue complete: {saved} saved, {skipped} cached, {failed} unavailable.";

        }catch(OperationCanceledException){if(ReferenceEquals(mediaQueueCancellation,request))mediaQueueStatus="Trailer queue cancelled.";}catch(Exception ex){log.Write(ex.ToString());if(ReferenceEquals(mediaQueueCancellation,request))mediaQueueStatus="Trailer queue stopped: "+ex.Message;}finally{lock(mediaQueueGate){if(ReferenceEquals(mediaQueueCancellation,request))mediaQueueCancellation=null;request.Dispose();}}});

    }

}

