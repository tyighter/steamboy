using FakeSteam.Windows;
namespace FakeSteam.Presentation;
public partial class LauncherWindow
{
    private bool libraryRefreshing;
    private string libraryInputContext="";
    private readonly Queue<(PadAction Action,long At,string Context)> deferredLibraryInput=new();
    private string InputContext()=>detailsOpen?"details/"+Selected?.Key:settingsOpen?"settings":
        horizonEnabled ? $"horizon/{horizonSection}/{horizonShelf}/{horizonFolderId}" :
        switchEnabled ? "switch/" + SwitchRow :
        $"{ThemeIndex}/{shelf}/{upperCollections}/{SelectedCollection?.Id}/{openCollection?.Id}/{xmbColumn}/{bladesPage}/{bladesInCollection}";
    private static bool IsDirection(PadAction action)=>action is PadAction.Up or PadAction.Down or PadAction.Previous or PadAction.Next;
    private void DeferLibraryInput(PadAction action)
    {
        if(deferredLibraryInput.Count>=8)return;
        if(!IsDirection(action)&&deferredLibraryInput.Any(item=>!IsDirection(item.Action)))return;
        deferredLibraryInput.Enqueue((action,Environment.TickCount64,libraryInputContext));
    }
    private void DrainLibraryInput()
    {
        while(deferredLibraryInput.TryDequeue(out var input)){
            if(closing.IsCancellationRequested||busy){deferredLibraryInput.Clear();return;}
            if(Environment.TickCount64-input.At>2000||input.Context!=InputContext())continue;
            if(IsDirection(input.Action)&&!adventureEnabled)PlayThemeNavigation();
            Execute(input.Action);
        }
    }
}
