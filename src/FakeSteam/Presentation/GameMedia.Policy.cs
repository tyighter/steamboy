using System.Text.Json;

namespace FakeSteam.Presentation;

internal sealed partial class GameMedia

{

    private sealed record Policy(bool Paused=false,int LimitGiB=8,bool CacheEnabled=true);

    private volatile Policy policy=ReadPolicy(settings);

    private readonly SemaphoreSlim transferGate=new(1,1);private readonly object backgroundGate=new();private CancellationTokenSource? backgroundTransfer;private int foregroundTransfers;

    private int gameSuspended;
    internal readonly ManualResetEventSlim BackgroundAllowed=new(true);
    private CancellationTokenSource? activeTransfer;
    internal bool GameSuspended=>Volatile.Read(ref gameSuspended)!=0;
    internal void SetGameSuspended(bool value){Volatile.Write(ref gameSuspended,value?1:0);if(value){BackgroundAllowed.Reset();lock(backgroundGate)activeTransfer?.Cancel();}else BackgroundAllowed.Set();}
    internal async Task WaitForBackground(CancellationToken token){while(GameSuspended)await Task.Delay(250,token).ConfigureAwait(false);}
    internal bool DownloadsPaused=>policy.Paused;
    internal bool TrailerCacheEnabled=>policy.CacheEnabled;

    internal int CacheLimitGiB=>policy.LimitGiB;

    private static Policy ReadPolicy(Settings settings){try{var path=Path.Combine(settings.BaseDirectory,"media-policy.json");var value=File.Exists(path)?JsonSerializer.Deserialize<Policy>(File.ReadAllText(path))??new():new Policy();return value with{LimitGiB=Math.Clamp(value.LimitGiB,1,64)};}catch(Exception ex)when(ex is IOException or JsonException){return new();}}

    internal void SetPolicy(bool paused,int gib) =>
        SavePolicy(policy with { Paused = paused, LimitGiB = Math.Clamp(gib, 1, 64) });

    internal void SetTrailerCacheEnabled(bool enabled) => SavePolicy(policy with { CacheEnabled = enabled });

    private void SavePolicy(Policy updated)
    {
        Directory.CreateDirectory(settings.BaseDirectory);
        var path = Path.Combine(settings.BaseDirectory, "media-policy.json");
        File.WriteAllText(path + ".pending", JsonSerializer.Serialize(updated));
        File.Move(path + ".pending", path, overwrite: true);
        lock (backgroundGate)
        {
            policy = updated;
            if (!updated.CacheEnabled) activeTransfer?.Cancel();
            else if (updated.Paused) backgroundTransfer?.Cancel();
        }
    }

    internal void RefreshMediaIndex(){store.Clear();}

    internal void RetryMedia(Game game,uint? themeSteamId){RetryFailedCache(game.Key);settings.Games.TryGetValue(game.Key,out var edit);var id=edit?.MediaAppId??(game.IsShortcut?themeSteamId??SupplementalSteamId(game)??0:game.ArtworkId);if(id!=0){store.TryRemove(id,out _);var path=Path.Combine(settings.BaseDirectory,"store-media",id+".json");if(File.Exists(path))File.SetLastWriteTimeUtc(path,DateTime.UtcNow.AddDays(-2));}}



    public async Task<Uri?> Playable(MediaItem item,CancellationToken token,bool background=false){

        if (token.IsCancellationRequested) return null;
        if(SavedTrailer(item) is {} saved){Touch(saved);return saved;}

        if (!TrailerCacheEnabled) return background ? null : UncachedTrailer(item);
        if(policy.Paused)return null;
        await WaitForBackground(token).ConfigureAwait(false);

        using var request=CancellationTokenSource.CreateLinkedTokenSource(token,shutdown);

        if(!background){Interlocked.Increment(ref foregroundTransfers);lock(backgroundGate)backgroundTransfer?.Cancel();}

        var entered=false;

        try{

            while(true){while(background&&Volatile.Read(ref foregroundTransfers)>0)await Task.Delay(100,request.Token);await transferGate.WaitAsync(request.Token);entered=true;

                if(!background||Volatile.Read(ref foregroundTransfers)==0)break;transferGate.Release();entered=false;}

            if(policy.Paused)return null;

            await WaitForBackground(request.Token).ConfigureAwait(false);
            lock(backgroundGate)
            {
                if (!TrailerCacheEnabled) return background ? null : UncachedTrailer(item);
                activeTransfer=request;
                if(background)backgroundTransfer=request;
                if(GameSuspended)request.Cancel();
            }

            var result=await PlayableCore(item,request.Token).ConfigureAwait(false);if(result is not null){Touch(result);TrimCache(result.LocalPath,false);}return result;

        }catch(OperationCanceledException)when(request.IsCancellationRequested){return null;}

        finally{lock(backgroundGate){if(ReferenceEquals(backgroundTransfer,request))backgroundTransfer=null;if(ReferenceEquals(activeTransfer,request))activeTransfer=null;}if(entered)transferGate.Release();if(!background)Interlocked.Decrement(ref foregroundTransfers);}

    }

    private static Uri? UncachedTrailer(MediaItem item) =>
        !item.External && item.Source.Scheme is "http" or "https" &&
        Path.GetExtension(item.Source.AbsolutePath).Equals(".mp4", StringComparison.OrdinalIgnoreCase)
            ? item.Source : null;

    private static void Touch(Uri saved){try{if(saved.IsFile)File.SetLastAccessTimeUtc(saved.LocalPath,DateTime.UtcNow);}catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){}}

    private readonly object cacheGate=new();

    private static FileInfo? CacheEntry(string path){try{var file=new FileInfo(path);_=file.Length;return file;}catch(IOException){return null;}}

    internal long CacheBytes(){lock(cacheGate)return LibraryStorage.Files(cache).Where(p=>Path.GetExtension(p).Equals(".mp4",StringComparison.OrdinalIgnoreCase)).Select(CacheEntry).OfType<FileInfo>().Sum(p=>p.Length);}

    internal int TrimCache(string? protect=null,bool oldOnly=false){

        lock(cacheGate){

        var files=LibraryStorage.Files(cache).Where(p=>Path.GetExtension(p).Equals(".mp4",StringComparison.OrdinalIgnoreCase)).Select(CacheEntry).OfType<FileInfo>().OrderBy(p=>p.LastAccessTimeUtc).ToArray();var total=files.Sum(p=>p.Length);var removed=0;

        foreach(var file in files){if(file.FullName.Equals(protect,StringComparison.OrdinalIgnoreCase))continue;if(oldOnly?file.LastAccessTimeUtc>DateTime.UtcNow.AddDays(-90):total<=(long)policy.LimitGiB*1024*1024*1024)continue;try{var size=file.Length;file.Delete();total-=size;removed++;}catch(IOException){}catch(UnauthorizedAccessException){}}

        return removed;

        }

    }

}

