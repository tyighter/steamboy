using System.Windows;
using System.Text.RegularExpressions;
using FakeSteam.Steam;
using FakeSteam.Windows;
namespace FakeSteam.Presentation;
public partial class LauncherWindow
{
    private int bladesPage=1,bladesFocus,bladesCollection;
    private readonly Dictionary<int,int> bladePositions=[];
    private readonly Dictionary<string,int> bladeGamePositions=[];
    private bool bladesInCollection,bladesWired;

    private string? bladesProfileSource,bladesAvatar;
    private string bladesAccount="Steam account";
    private IReadOnlyList<Game> BladesGames=>bladesPage==1?recent:bladesPage==0&&bladesInCollection?BrowseCollections.ElementAtOrDefault(bladesCollection)?.Games??[]:[];
    private int BladesRecentLimit=>Math.Min(Math.Max(0,recent.Count-1),BladesView.GridColumns*2);
    private Game? BladesSelected=>bladesPage==1?recent.ElementAtOrDefault(bladesFocus<2?0:bladesFocus-1):bladesPage==0&&bladesInCollection?BladesGames.ElementAtOrDefault(bladesFocus):null;
    private void RestoreBladesSelection(string key,bool details){if(bladesPage==1){var index=recent.ToList().FindIndex(g=>g.Key==key);if(index>=0)bladesFocus=index==0?(details?1:0):Math.Min(index+1,BladesRecentLimit+1);}else if(bladesPage==0&&bladesInCollection){var index=BladesGames.ToList().FindIndex(g=>g.Key==key);if(index>=0)bladesFocus=index;}}
    private void LoadBladesProfile(){
        var source=library.Root+"/"+library.UserDirectory;if(source==bladesProfileSource)return;bladesProfileSource=source;bladesAccount="Steam account";bladesAvatar=null;bladesSteamId=null;
        bladesStatistics=new();bladesStatisticsCacheAccount=null;
        if(library.Root is not {} root)return;
        try{
            var users=KeyValues.ReadText(Path.Combine(root,"config","loginusers.vdf")).Get<Dictionary<string,object>>("users");
            if(users is null)return;
            var userId=Path.GetFileName(library.UserDirectory?.TrimEnd(Path.DirectorySeparatorChar));
            var account=users.FirstOrDefault(p=>ulong.TryParse(p.Key,out var id)&&(id-76561197960265728UL).ToString()==userId);
            if(account.Value is null)account=users.FirstOrDefault(p=>p.Value is Dictionary<string,object> u&&u.Get<string>("MostRecent")=="1");
            if(account.Value is not Dictionary<string,object> info)return;
            bladesSteamId=account.Key;
            bladesAccount=info.Get<string>("PersonaName")??info.Get<string>("AccountName")??"Steam account";
            bladesAvatar=new[]{".png",".jpg",".jpeg"}.Select(ext=>Path.Combine(root,"config","avatarcache",account.Key+ext)).FirstOrDefault(File.Exists);
        }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or FormatException){log.Write("Steam profile unavailable: "+ex.Message);}
    }
    private void RenderBlades(bool animate){
        UpdateBladesScreenshot();
        var useBladeSettings = bladesEnabled && !desktopMode;
        if (useBladeSettings && SettingsPanel.Parent == SettingsOverlay)
        {
            SettingsOverlay.Children.Remove(SettingsPanel);
            BladesView.AttachSettings(SettingsPanel);
            SettingsBackdropScene.Effect = null;
            SettingsBackdropScene.IsHitTestVisible = true;
        }
        else if (!useBladeSettings && SettingsPanel.Parent != SettingsOverlay)
        {
            BladesView.DetachSettings(SettingsPanel);
            SettingsOverlay.Children.Add(SettingsPanel);
            SettingsBackdropScene.ClearValue(EffectProperty);
            SettingsBackdropScene.ClearValue(IsHitTestVisibleProperty);
        }
        SettingsOverlay.Visibility = SettingsShade.Visibility =
            settingsOpen && !useBladeSettings ? Visibility.Visible : Visibility.Collapsed;

        BladesView.Visibility=bladesEnabled&&!desktopMode&&!detailsOpen?Visibility.Visible:Visibility.Collapsed;
        if(!bladesEnabled||desktopMode||detailsOpen||theme is null)return;
        HomeScroll.Visibility=HomeTitleHost.Visibility=HoverLayer.Visibility=Visibility.Hidden;SceneSurface.Effect=null;
        LoadBladesProfile();RefreshBladesAccountStatistics();
        BladesView.AccountStatistics=bladesStatistics;BladesView.InstalledGames=library.Games.Where(g=>g.IsShortcut||g.InstallDirectory is not null).Select(g=>g.Key).Distinct().Count();
        var collectionList=bladesPage==0&&!bladesInCollection;
        var entries=collectionList?BrowseCollections.Select(c=>new BladeTile(c.Name,theme.CollectionCover(c))).ToArray():
            bladesPage==1?recent.Skip(1).Select(g=>new BladeTile(MatchedTitle(g),null){Game=g}).ToArray():
            BladesGames.Select(g=>{var info=DisplayMetadata(g);var screenshot=bladesScreenshots.TryGetValue(BladesScreenshotKey(g),out var cachedScreenshot)?cachedScreenshot:"";return new BladeTile(MatchedTitle(g),null,info?.Developer,info?.Description,screenshot){Game=g};}).ToArray();
        var max=bladesPage==1?BladesRecentLimit+1:Math.Max(0,entries.Length-1);bladesFocus=Math.Clamp(bladesFocus,0,max);
        if(!bladesWired){
            bladesWired=true;BladesView.BladeChosen+=ChangeBlade;
            BladesView.ItemChosen+=i=>{bladesFocus=bladesPage==1?i+2:i;Render(false);ActivateBlade();};
            BladesView.PlayRequested+=()=>{bladesFocus=0;Render(false);_=Play();};
            BladesView.DetailsRequested+=()=>{bladesFocus=1;Render(false);OpenGameDetails();};
        }
        var featured=recent.FirstOrDefault();
        var action=featured is not null&&primaryAction?.Key==featured.Key?primaryAction.Label:featured is {IsShortcut:false,InstallDirectory:null}?"Install":"Play";
        BladeTile? featuredTile = null;
        if (bladesPage == 1 && featured is not null)
        {
            var info = DisplayMetadata(featured);
            var facts = string.Join("   ·   ", new[] { info?.Summary, info?.Developer ?? info?.Publisher }
                .Where(value => !string.IsNullOrWhiteSpace(value)));
            var description = Regex.Replace(info?.Description ?? "", @"\s+", " ").Trim();
            featuredTile = new BladeTile(featured.Name, theme.CoverArt(featured), facts, description);
        }
        BladesView.Update(theme,bladesPage,bladesFocus,bladesPage==1?"home":bladesPage==2?"settings":bladesInCollection?BrowseCollections.ElementAtOrDefault(bladesCollection)?.Name??"games":"games",entries,
            featuredTile,bladesAccount,bladesAvatar,action,animate,collectionList);
        QueueSquareArtwork((bladesPage == 1 ? entries.Take(BladesRecentLimit) :
            entries.Skip(Math.Max(0, bladesFocus - 4)).Take(9)).Select(tile => tile.Game).OfType<Game>().ToArray());
        if(settingsOpen){
            PlayButton.Content=settingsRailFocused?"Open":"Select";PlayButton.IsEnabled=!busy;
            BackButton.Content=settingsRailFocused?"Home":avatarModsVisible?"Avatar":"Categories";
            // The category rail supplies the settings navigation hints.
            PreviousCollectionButton.Visibility=NextCollectionButton.Visibility=Visibility.Visible;
            PreviousCollectionButton.Content="Previous blade";NextCollectionButton.Content="Next blade";
            PreviousCollectionButton.IsEnabled=bladesPage>0;NextCollectionButton.IsEnabled=bladesPage<2;
            return;
        }
        PreviousCollectionButton.Visibility=NextCollectionButton.Visibility=Visibility.Visible;
        PreviousCollectionButton.Content="Previous blade";NextCollectionButton.Content="Next blade";
        PreviousCollectionButton.IsEnabled=bladesPage>0;NextCollectionButton.IsEnabled=bladesPage<2;
        BackButton.Visibility=bladesPage==0?Visibility.Visible:Visibility.Collapsed;
        BackButton.Content=bladesInCollection?"Collections":"Home";
        PlayButton.Content=bladesPage==1?(bladesFocus==0?GameActionLabel:"Details"):bladesPage==2?"Settings":"Open";
        PlayButton.IsEnabled=!busy&&(Selected is not null||collectionList&&entries.Length>0||bladesPage==2);
    }
    private void ChangeBlade(int page)
    {
        page = Math.Clamp(page, 0, 2);
        if (page == bladesPage && (page != 2 || settingsOpen)) return;
        FreezeBladeFooterCopy();
        bladePositions[bladesPage] = bladesPage == 0 && bladesInCollection ? bladesCollection : bladesFocus;
        settingsOpen = page == 2;
        if (settingsOpen)
        {
            settingsRow = SettingsRow.Theme;
            settingsCategory = 0;
            settingsRailFocused = true;
        }
        settingsDetailKey = null;
        bladesPage = page;
        bladesFocus = Math.Clamp(bladePositions.GetValueOrDefault(page), 0,
            page == 1 ? BladesRecentLimit + 1 : page == 0 ? Math.Max(0, BrowseCollections.Count - 1) : 0);
        bladesInCollection = false;
        CancelHover();
        Render(true);
        if (settingsOpen) SettingsScroll.ScrollToTop();
    }
    private void ActivateBlade(){
        if(bladesPage==2){Execute(PadAction.Settings);return;}
        if(bladesPage==0&&!bladesInCollection){if(BrowseCollections.Count==0)return;bladesCollection=bladesFocus;var collection=BrowseCollections[bladesCollection];bladesFocus=Math.Clamp(bladeGamePositions.GetValueOrDefault(collection.Id),0,Math.Max(0,collection.Games.Count-1));bladesInCollection=true;Render(true);return;}
        if(Selected is null)return;
        if(bladesPage==1&&bladesFocus==0)_=Play();else OpenGameDetails();
    }
    private bool NavigateBlades(PadAction action){
        if(bladesPage==1)bladesFocus=Math.Min(bladesFocus,BladesRecentLimit+1);
        var columns=bladesPage==0?(bladesInCollection?1:BladesView.CollectionColumns):BladesView.GridColumns;
        switch(action){
            case PadAction.AddTrailer:ChangeBlade(bladesPage-1);return true;
            case PadAction.Details:ChangeBlade(bladesPage+1);return true;
            case PadAction.Play:ActivateBlade();return true;
            case PadAction.Exit:
                if(bladesPage==0&&bladesInCollection){if(BrowseCollections.ElementAtOrDefault(bladesCollection) is {} collection)bladeGamePositions[collection.Id]=bladesFocus;bladesInCollection=false;bladesFocus=bladesCollection;Render(true);}else if(bladesPage!=1)ChangeBlade(1);return true;
            case PadAction.Previous:case PadAction.Next:case PadAction.Up:case PadAction.Down:
                if(bladesPage==2)return true;
                var previousFocus=bladesFocus;
                if(bladesPage==1){
                    if(bladesFocus<2){if(action==PadAction.Down&&recent.Count>1)bladesFocus=2;else if(action==PadAction.Previous){if(bladesFocus==0){ChangeBlade(0);return true;}bladesFocus=0;}else if(action==PadAction.Next){if(bladesFocus==1){ChangeBlade(2);return true;}bladesFocus=1;}}
                    else if(action==PadAction.Previous&&(bladesFocus-2)%columns==0){ChangeBlade(0);return true;}
                    else if(action==PadAction.Next&&((bladesFocus-2)%columns==columns-1||bladesFocus==BladesRecentLimit+1)){ChangeBlade(2);return true;}
                    else if(action==PadAction.Up)bladesFocus=bladesFocus<columns+2?0:bladesFocus-columns;
                    else bladesFocus=Math.Clamp(bladesFocus+(action==PadAction.Down?columns:action==PadAction.Next?1:-1),2,Math.Max(2,BladesRecentLimit+1));
                }else{
                    var count=bladesInCollection?BladesGames.Count:BrowseCollections.Count;
                    if(action==PadAction.Next&&(count==0||bladesFocus%columns==columns-1||bladesFocus==count-1)){ChangeBlade(1);return true;}
                    if(action==PadAction.Previous&&bladesFocus%columns==0)return true;
                    bladesFocus=Math.Clamp(bladesFocus+(action==PadAction.Down?columns:action==PadAction.Up?-columns:action==PadAction.Next?1:-1),0,Math.Max(0,count-1));
                }
                if(bladesFocus==previousFocus)return true;
                if(bladesPage==1&&startupComplete&&!busy&&!statusMedia&&BladesView.SelectHome(bladesFocus,true))
                {
                    performance.BeginInteraction();
                    PlayButton.Content=bladesFocus==0?GameActionLabel:"Details";
                    PlayButton.IsEnabled=Selected is not null;
                    XButton.Content=Selected is null?"Refresh":GameActionLabel;
                    QueueArtworkPrediction();
                    _=RefreshPrimaryAction();
                }
                else Render(true);
                return true;
            case PadAction.X when Selected is null:return true;
            default:return false;
        }
    }
}
