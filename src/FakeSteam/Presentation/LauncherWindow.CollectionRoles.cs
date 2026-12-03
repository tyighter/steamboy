using System.Windows;
using FakeSteam.Steam;
namespace FakeSteam.Presentation;
public partial class LauncherWindow
{
    private async Task OpenCollectionRoles(Window owner){
        if(theme is null)return;var roles=theme.Roles;var changed=false;var rows=new List<SteamCollection>();var sheet=new ControllerSheet(owner,"Collection roles",ThemeIndex,true);
        void Paint(){rows=library.Collections.Where(c=>!c.IsInstalledSteam&&LibrarySearch.Matches(c.Name,sheet.Query.Text)).ToList();sheet.SetRows(rows.Select(c=>c.Name+" / "+roles.Describe(c)));sheet.Status.Text="A Choose role · B Back. Console roles control grouping and hardware artwork; Steam collections are unchanged.";}
        sheet.RefreshOnQueryChange(Paint);
        sheet.Chosen+=i=>{if(rows.ElementAtOrDefault(i) is not {} collection)return;var choices=new ControllerSheet(sheet,collection.Name+" / role",ThemeIndex);var options=new[]{"Automatic (infer from name)","General collection"}.Concat(CollectionRoles.Platforms.Select(p=>"Console · "+p.ToUpperInvariant())).ToArray();choices.SetRows(options);var current=roles.Get(collection);choices.Rows.SelectedIndex=current.Kind=="general"?1:current.Kind=="console"?Array.IndexOf(CollectionRoles.Platforms,current.Platform)+2:0;choices.Status.Text="A Save role · B Cancel";choices.Chosen+=index=>{try{roles.Set(collection,index==0?new("automatic"):index==1?new("general"):new("console",CollectionRoles.Platforms[index-2]));changed=true;choices.Close();Paint();}catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){choices.Status.Text=ex.Message;}};choices.ShowDialog();};
        Paint();sheet.ShowDialog();pad.Reset();if(changed){await RefreshLibrary(true);ResetStandardCollections();Render(false);ScrollToShelf();}
    }
}
