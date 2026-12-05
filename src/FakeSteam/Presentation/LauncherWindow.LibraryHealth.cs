using System.Windows;
using System.Diagnostics;
using FakeSteam.Steam;
using FakeSteam.Windows;
namespace FakeSteam.Presentation;
public partial class LauncherWindow
{
    private List<string> LibraryIssues(Game game,ThemeAssets assets,GameMediaInfo media){
        var art=assets.Get(game);var issues=new List<string>();
        if(art.Cover is null||!File.Exists(art.Cover))issues.Add("Poster");
        if(assets.SteamArt(game,SteamArtworkSlot.Wide) is null)issues.Add("Horizontal artwork");
        if(assets.SteamArt(game,SteamArtworkSlot.Hero) is null)issues.Add("Hero artwork");
        if(assets.SteamArt(game,SteamArtworkSlot.Logo) is null)issues.Add("Logo artwork");
        if((art.Spine is null||!File.Exists(art.Spine))&&!assets.BoxStyle(game).CoverColoredSides)issues.Add(assets.SteamArt(game,SteamArtworkSlot.Logo) is null?"Spine (text fallback)":"Spine (Steam logo fallback)");
        if(string.IsNullOrWhiteSpace(DisplayMetadata(game)?.Description))issues.Add("Description");
        if(game.IsShortcut&&gameMedia.LaunchBox.Get(game) is null)issues.Add("Metadata match");
        if(!media.Items.Any(m=>m.IsTrailer))issues.Add("No listed trailer");
        else if(gameMedia.TrailerCacheEnabled&&!media.Items.Any(m=>m.IsTrailer&&gameMedia.SavedTrailer(m) is not null))issues.Add("Trailer not downloaded");
        if(gameMedia.HasInvalidTrailer(media.Items))issues.Add("Invalid MP4 file");
        if(gameMedia.MediaFailure(game.Key) is {} failure)issues.Add("Playback failed: "+failure);
        return issues;
    }
    private Game? OpenLibraryHealth(Window owner,IReadOnlyList<(Game Game,string Issue)> auditRows)
    {
        var assets=theme;
        if(assets is null)return null;
        Game? chosen=null;
        var audit=new ControllerSheet(owner,"Library health / select a game to fix",ThemeIndex,true);
        var rows=auditRows.ToList();var visible=new List<(Game Game,string Issue)>();
        var issueFilter=0;
        string[] categories=["All issues","Artwork","Metadata","Trailers"];
        audit.PromptButtons["View"].Visibility=Visibility.Visible;audit.PromptButtons["View"].Content="Spine folder";
        audit.Preview.Visibility=Visibility.Visible;
        audit.Rows.SelectionChanged+=(_,_)=>{audit.Preview.Source=visible.ElementAtOrDefault(audit.Rows.SelectedIndex).Game is {} game?assets.BoxImage(assets.Get(game).Cover,420):null;};
        void PaintAudit()
        {
            visible=rows.Where(r=>LibrarySearch.Matches(r.Game.Name+" "+r.Issue,audit.Query.Text))
                .Where(r=>issueFilter switch{
                    1=>r.Issue.Contains("artwork",StringComparison.OrdinalIgnoreCase)||r.Issue.Contains("Poster")||r.Issue.Contains("Spine"),
                    2=>r.Issue.Contains("match")||r.Issue.Contains("Description"),
                    3=>r.Issue.Contains("trailer",StringComparison.OrdinalIgnoreCase)||r.Issue.Contains("Playback")||r.Issue.Contains("MP4"),
                    _=>true}).ToList();
            audit.SetRows(visible.Select(r=>r.Game.Name+" / "+r.Issue));
            audit.Status.Text=$"{categories[issueFilter]} · {visible.Count} games\nA Open details for Fix match / Manage images · Y Filter · Menu Retry media · View Spine folder · B Back";
        }
        audit.RefreshOnQueryChange(() => { if (!audit.Working) PaintAudit(); });
        audit.Command+=async action=>
        {
            if(action==PadAction.Settings&&visible.ElementAtOrDefault(audit.Rows.SelectedIndex).Game is {} spineGame){Process.Start(new ProcessStartInfo(assets.SpineFolder(spineGame)){UseShellExecute=true});}
            else if(action==PadAction.Steam){issueFilter=(issueFilter+1)%categories.Length;PaintAudit();}
            else if(action is PadAction.AddTrailer or PadAction.Details)
            {
                audit.Rows.SelectedIndex=Math.Clamp(audit.Rows.SelectedIndex+(action==PadAction.Details?10:-10),0,Math.Max(0,visible.Count-1));
                if(audit.Rows.SelectedItem is {} row)audit.Rows.ScrollIntoView(row);
            }
            else if(action is PadAction.Search or PadAction.Refresh&&visible.ElementAtOrDefault(audit.Rows.SelectedIndex).Game is {} repair)
            {
                audit.Working=true;
                audit.Status.Text="Retrying media for "+repair.Name+"… B cancels.";
                try
                {
                    gameMedia.RetryMedia(repair,assets.MediaIdentity(repair).SteamId);
                    var refreshed=await gameMedia.Read(repair,library.UserDirectory,assets.MediaIdentity(repair).SteamId,audit.Lifetime.Token);
                    if(refreshed.Items.FirstOrDefault(m=>m.IsTrailer) is {} video)await gameMedia.Playable(video,audit.Lifetime.Token);
                    if(audit.IsVisible){var index=rows.FindIndex(r=>r.Game.Key==repair.Key);var issues=LibraryIssues(repair,assets,refreshed);if(index>=0){if(issues.Count==0)rows.RemoveAt(index);else rows[index]=(repair,string.Join(", ",issues));}audit.Working=false;PaintAudit();audit.Status.Text="Media retried. Issue list updated; open the game to preview playback.";}
                }
                catch(OperationCanceledException){}
                catch(Exception ex){log.Write(ex.ToString());if(audit.IsVisible){audit.Working=false;audit.Status.Text="Could not retry media: "+ex.Message;}}
            }
        };
        audit.Chosen+=i=>{chosen=visible[i].Game;audit.Close();};
        PaintAudit();audit.ShowDialog();pad.Reset();return chosen;
    }
}
