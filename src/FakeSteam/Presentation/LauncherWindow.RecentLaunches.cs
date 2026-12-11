using System.Globalization;
using System.Text.Json;
using FakeSteam.Steam;
namespace FakeSteam.Presentation;
public partial class LauncherWindow
{
    private Dictionary<string,long>? recentLaunches;
    private Dictionary<string,long>? recentAdditions;
    private bool homeLaunchPromoted;
    private CarouselVisual? nextRecentFeatured;
    private Dictionary<string,long> RecentLaunches
    {
        get{
            if(recentLaunches is not null)return recentLaunches;
            try{var file=Path.Combine(settings.BaseDirectory,"recent-launches.json");return recentLaunches=File.Exists(file)?JsonSerializer.Deserialize<Dictionary<string,long>>(File.ReadAllText(file))??[]:[];}
            catch(Exception error)when(error is IOException or JsonException or UnauthorizedAccessException){return recentLaunches=[];}
        }
    }
    private SteamLibrary ApplyRecentLaunches(SteamLibrary snapshot)
    {
        var local=RecentLaunches;
        long Played(Game game)=>Math.Max(long.TryParse(game.LastPlayed,out var seconds)&&seconds>0&&seconds<253402300800?seconds*1000:0,local.GetValueOrDefault(game.Key));
        var available = snapshot.Games.Concat(snapshot.Collections.SelectMany(collection => collection.Games));
        var additions = recentAdditions is { Count: > 0 } pending
            ? snapshot.Recent.Concat(available).DistinctBy(game => game.Key)
                .Where(game => pending.TryGetValue(game.Key, out var added) &&
                    Played(game) <= added && local.GetValueOrDefault(game.Key) < added)
                .OrderByDescending(game => pending[game.Key])
                .ThenBy(game => game.Name, StringComparer.CurrentCultureIgnoreCase).ToArray()
            : [];
        var addedKeys = additions.Select(game => game.Key).ToHashSet();
        var ordered=snapshot.Recent.Concat(available.Where(g=>local.ContainsKey(g.Key))).Where(game => !addedKeys.Contains(game.Key))
            .DistinctBy(g=>g.Key).OrderByDescending(Played).Select(g=>local.ContainsKey(g.Key)?g with{LastPlayed=(Played(g)/1000).ToString(CultureInfo.InvariantCulture)}:g).ToArray();
        if (additions.Length > 0)
        {
            // The regular most-recent game owns the featured slot. An empty shelf uses the first arrival there.
            var featured = ordered.FirstOrDefault() ?? additions.OrderBy(game => recentAdditions![game.Key]).First();
            var rest = additions.Concat(ordered.Skip(1)).Where(game => game.Key != featured.Key)
                .OrderByDescending(game => addedKeys.Contains(game.Key) ? recentAdditions![game.Key] : Played(game));
            ordered = new[] { featured }.Concat(rest).ToArray();
        }
        return snapshot with{Recent=ordered};
    }

    private void TrackLibraryAdditions()
    {
        var additionsFile = Path.Combine(settings.BaseDirectory, "recent-additions.json");
        var historyFile = Path.Combine(settings.BaseDirectory, "library-first-seen.json");
        try
        {
            var initialized = File.Exists(additionsFile);
            recentAdditions ??= initialized
                ? JsonSerializer.Deserialize<Dictionary<string, long>>(File.ReadAllText(additionsFile)) ?? [] : [];
            var hasHistory = File.Exists(historyFile);
            var dates = hasHistory
                ? JsonSerializer.Deserialize<Dictionary<string, DateTimeOffset>>(File.ReadAllText(historyFile)) ?? [] : [];
            var discovered = DateTimeOffset.UtcNow;
            var additionsChanged = false;
            var historyChanged = !hasHistory;
            foreach (var game in AllGames())
            {
                if (!dates.TryAdd(game.Key, discovered)) continue;
                historyChanged = true;
                if (!hasHistory) continue;
                pendingNewMedia.Add(game.Key);
                if (initialized)
                {
                    recentAdditions.TryAdd(game.Key, discovered.ToUnixTimeMilliseconds());
                    additionsChanged = true;
                }
            }
            if (additionsChanged) Save(additionsFile, recentAdditions);
            if (historyChanged) Save(historyFile, dates);
            // Seed the feature after recording the existing library so the first scan never backfills Recents.
            if (!initialized) Save(additionsFile, recentAdditions);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            log.Write("Library dates: " + ex.Message);
        }

        static void Save<T>(string path, T value)
        {
            var temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(value));
            File.Move(temporary, path, overwrite: true);
        }
    }
    private void PromoteHomeLaunch(Game game)
    {
        RecentLaunches[game.Key]=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        try{var file=Path.Combine(settings.BaseDirectory,"recent-launches.json");File.WriteAllText(file+".tmp",JsonSerializer.Serialize(RecentLaunches));File.Move(file+".tmp",file,true);}
        catch(Exception error)when(error is IOException or UnauthorizedAccessException){log.Write("Recent launch could not save: "+error.Message);}
        library=ApplyRecentLaunches(library);
        var reanchor=ThemeIndex!=0&&launchMedia is not null;
        var keepFeatured = launchFromFeaturedCartridge && ReferenceEquals(Cases.VisibleFeatured, launchMedia) &&
            library.Recent.FirstOrDefault()?.Key == game.Key;
        if(ThemeIndex==0&&launchMedia is not null){
            if (!keepFeatured)
            {
                nextRecentFeatured = launchMedia;
                if (launchMedia.Element.Parent is System.Windows.Controls.Panel parent) parent.Children.Remove(launchMedia.Element);
            }
            launchMedia = null;
            launchFromFeaturedCartridge = false;
            RestoreLaunchArtwork();LaunchPosterHost.Children.Clear();LaunchShield.Visibility=System.Windows.Visibility.Collapsed;
            launchEffectTarget=null;launchPreviousEffect=null;launchActiveEffect=null;Cases.FeaturedLaunching=true;
        }else{Cases.FeaturedLaunching=ThemeIndex==0;if(!reanchor)ClearLaunchVisuals();}
        if (!keepFeatured) ResetRecent(game.Key);
        recentIndex=0;shelf=Shelf.Recent;openCollection=null;ResetMembers(false);
        xmbColumn=0;xmbGameIndex=0;xmbGridCollection=null;bladesPage=1;bladesFocus=0;bladesInCollection=false;toolGame=null;
        StopViewportScroll();scrollTarget=RecentPage.TranslatePoint(new System.Windows.Point(),HomeRows).Y;HomeScroll.ScrollToVerticalOffset(scrollTarget);homeLaunchPromoted=true;
        Render(false);if(reanchor)ReanchorRunningMedia(game);
        log.Write("Promoted running game to the first recent slot: "+game.Key);
    }
}
