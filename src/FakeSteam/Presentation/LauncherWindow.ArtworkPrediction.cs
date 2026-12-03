using System.Windows.Threading;
using FakeSteam.Steam;
namespace FakeSteam.Presentation;
public partial class LauncherWindow
{
    private readonly DispatcherTimer artworkIdle=new(){Interval=TimeSpan.FromMilliseconds(240)};
    private readonly SemaphoreSlim artworkWorker=new(1,1);
    private CancellationTokenSource? artworkPrediction;
    private string artworkPlan="";private ThemeAssets? artworkPlanAssets;
    private Game[] predictedGames=[];private SteamCollection[] predictedCollections=[];
    private void SetupArtworkPrediction(){artworkIdle.Tick+=(_,_)=>{artworkIdle.Stop();_=WarmPredictedArtwork();};Closed+=(_,_)=>{artworkIdle.Stop();artworkPrediction?.Cancel();};}
    private void QueueArtworkPrediction(){
        if(theme is null||!startupComplete||busy||artworkActivities.Count>0||collectionOpening||settingsOpen||!IsActive||adventureEnabled||horizonEnabled)return;
        IReadOnlyList<Game> row=detailsOpen&&Selected is {} detail?[detail]:xmbEnabled?XmbGames:bladesEnabled?BladesGames:shelf==Shelf.Members?openCollection?.Games??[]:recent;
        var index=Selected is {} game?row.ToList().FindIndex(g=>g.Key==game.Key):0;
        var collections=Array.Empty<SteamCollection>();
        if(shelf==Shelf.Collections&&!xmbEnabled&&!bladesEnabled){
            var indices=StandardCollectionIndices;var ci=Math.Max(0,Array.IndexOf(indices,collectionIndex));
            collections=indices.Skip(Math.Max(0,ci-1)).Take(ci==0?2:3).Select(i=>library.Collections[i]).ToArray();
        }
        if(xmbEnabled||bladesEnabled){var center=xmbEnabled?xmbColumn-1:bladesPage==0?(bladesInCollection?bladesCollection:bladesFocus):-1;
            collections=(xmbEnabled ? XmbConsoles : library.Collections).Skip(Math.Max(0,center-1)).Take(center>=0?3:0).ToArray();}
        // Recents is bounded to 30 games. Prepare it in carousel order so quick repeats don't keep restarting the worker.
        var games=ThemeIndex==0&&!detailsOpen&&shelf==Shelf.Recent?recent.Skip(1).ToArray():
            row.Skip(Math.Max(0,index-2)).Take(7).Concat(collections.SelectMany(c=>c.Games.Take(4))).DistinctBy(g=>g.Key).Take(16).ToArray();
        var plan=ThemeIndex+"|"+theme.CoverRevision+"|"+standardBoxes+"|"+string.Join("/",games.Select(g=>g.Key))+"|"+string.Join("/",collections.Select(c=>c.Id));
        if(plan==artworkPlan&&ReferenceEquals(artworkPlanAssets,theme))return;
        artworkPlan=plan;artworkPlanAssets=theme;predictedGames=games;predictedCollections=collections;
        artworkPrediction?.Cancel();artworkIdle.Stop();artworkIdle.Start();
    }
    private async Task WarmPredictedArtwork(){
        if(theme is not {} assets||busy||artworkActivities.Count>0||!IsActive||closing.IsCancellationRequested)return;
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(closing.Token);artworkPrediction=cancel;var token=cancel.Token;
        var collections=predictedCollections;var groups=library.Collections;var mode=ThemeIndex;var bladeWidth=bladesPage==1?292:320;var boxes=standardBoxes;
        var games=predictedGames.Select(game=>(Game:game,Title:mode==0?MatchedTitle(game):game.Name)).ToArray();
        try{await Task.Run(async()=>{await artworkWorker.WaitAsync(token);try{using var timing=performance.Measure("Predictive artwork");foreach(var (game,title) in games){token.ThrowIfCancellationRequested();gameMedia.BackgroundAllowed.Wait(token);if(mode==0)PrepareGameArtwork(game,assets,groups,boxes,title);else{var cover=assets.CoverArt(game);assets.BoxImage(cover,mode==2?540:bladeWidth);if(mode==3)assets.BoxImage(cover,260);}}
            foreach(var c in collections){token.ThrowIfCancellationRequested();gameMedia.BackgroundAllowed.Wait(token);if(mode==0)GameCase.Prepare(c.Name,assets.CollectionImage(c),null,boxes ? .14 : 0,square:true);else assets.BoxImage(assets.CollectionCover(c),mode==2?288:340);}
        }finally{artworkWorker.Release();}},token);}catch(OperationCanceledException){}catch(Exception ex){log.Write("Artwork prediction: "+ex.Message);}finally{if(ReferenceEquals(artworkPrediction,cancel))artworkPrediction=null;}
    }
    private static void PrepareGameArtwork(Game game,ThemeAssets assets,IReadOnlyList<SteamCollection> groups,bool boxes,string title){
        var art=assets.Get(game);var platform=assets.CatalogPlatform(game).Platform;
        GameCase.Prepare(title,assets.BoxImage(art.Cover,600),assets.SpineImage(art.Spine),boxes ? art.Depth : 0,spineRotation:art.SpineRotation,spineLogo:art.SpineLogo,
            sharpCorners:platform is not null&&platform.Split([';','|',',']).Any(ConsoleCollections.HasSharpCorners),platform:assets.CasePlatform(game,groups),steamLogo:assets.BoxImage(assets.SteamArt(game,SteamArtworkSlot.Logo),900),pokemon:assets.PokemonCollectionMember(game),rightArt:assets.BoxImage(art.RightSide,0),topArt:assets.BoxImage(art.TopSide,0),customSpine:art.CustomSpine,alignment:art.Alignment,rightRotation:art.RightSideRotation,
            defaultCoverFrame: assets.HasDefaultCoverFrame(game, art.Cover));
    }
}
