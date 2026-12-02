namespace FakeSteam.Presentation;
public partial class LauncherWindow
{
    private readonly Dictionary<string,string?> bladesScreenshots=[];
    private string? bladesScreenshotKey;
    private CancellationTokenSource? bladesScreenshotRequest;
    private string BladesScreenshotKey(Game game)=>game.Key+"/"+gameMedia.LaunchBox.Get(game)?.DatabaseId;
    private void UpdateBladesScreenshot(){
        var game=bladesEnabled&&!detailsOpen&&bladesPage==0&&bladesInCollection?BladesSelected:null;
        var key=game is null?null:BladesScreenshotKey(game);if(key==bladesScreenshotKey)return;
        bladesScreenshotRequest?.Cancel();bladesScreenshotKey=key;
        if(game is null||key is null)return;
        if(bladesScreenshots.TryGetValue(key,out var cached)&&cached is not null)return;
        bladesScreenshots.Remove(key);
        var request=CancellationTokenSource.CreateLinkedTokenSource(closing.Token);bladesScreenshotRequest=request;
        var account=library.UserDirectory;var appId=theme?.MediaIdentity(game).SteamId;
        _=Load();
        async Task Load(){
            try{
                var file=await Task.Run(()=>gameMedia.Screenshot(game,account,appId,request.Token),request.Token);
                request.Token.ThrowIfCancellationRequested();bladesScreenshots[key]=file;
                if(bladesScreenshotKey==key&&bladesEnabled&&!detailsOpen)RenderBlades(false);
            }catch(OperationCanceledException){}catch(Exception ex){log.Write("Could not load Blades screenshot: "+ex.Message);bladesScreenshots[key]=null;if(bladesScreenshotKey==key&&bladesEnabled&&!detailsOpen)RenderBlades(false);}
            finally{if(ReferenceEquals(bladesScreenshotRequest,request))bladesScreenshotRequest=null;request.Dispose();}
        }
    }
}
