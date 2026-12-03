using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FakeSteam.Windows;

namespace FakeSteam.Presentation;

public partial class ImageFilePicker
{
    private string NetworkBookmarkPath=>Path.Combine(settings.BaseDirectory,"network-locations.json");
    private List<string> networkBookmarks=[];
    private bool networkAddressOpen,upperCase;
    private int networkKey;
    private readonly List<Button> networkKeys=[];
    private static readonly string[] NetworkCharacters = [.. OnScreenKeys.Qwerty, .. "\\/-_.:$@".Select(key => key.ToString()), "Space", "?"];
    private void LoadNetworkBookmarks(){
        try{if(File.Exists(NetworkBookmarkPath))networkBookmarks=JsonSerializer.Deserialize<List<string>>(File.ReadAllText(NetworkBookmarkPath))?.Where(p=>p.StartsWith(@"\\",StringComparison.Ordinal)).Distinct(StringComparer.OrdinalIgnoreCase).Take(50).ToList()??[];}
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or JsonException){log.Write(ex.Message);}
    }
    private void RememberNetwork(string path){
        if(!path.StartsWith(@"\\",StringComparison.Ordinal))return;
        networkBookmarks.RemoveAll(p=>p.Equals(path,StringComparison.OrdinalIgnoreCase));networkBookmarks.Insert(0,path);if(networkBookmarks.Count>50)networkBookmarks.RemoveRange(50,networkBookmarks.Count-50);
        try{Directory.CreateDirectory(settings.BaseDirectory);File.WriteAllText(NetworkBookmarkPath+".pending",JsonSerializer.Serialize(networkBookmarks));File.Move(NetworkBookmarkPath+".pending",NetworkBookmarkPath,true);}catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){log.Write(ex.Message);}
    }
    private async Task ShowNetworkLocations(){
        var version=++navigationVersion;loading=false;currentDirectory="";PathField.Text="Network locations";
        var saved=networkBookmarks.Select(p=>new Entry(p,p,true,NetworkLocations.IsServer(p)?"Network server":"Saved network folder")).ToArray();
        Entries.ItemsSource=new[]{new Entry("::add-network","Add network location…",true,"Network address")}.Concat(saved).ToArray();Entries.SelectedIndex=0;UpdatePrompts();
        PickerStatus.Text="Saved network folders · Add a server or share if it isn't listed.";Entries.Focus();
        var servers=await Task.Run(NetworkLocations.Servers);
        if(version!=navigationVersion||closing.IsCancellationRequested)return;
        var current=Entries.SelectedIndex;
        Entries.ItemsSource=new[]{new Entry("::add-network","Add network location…",true,"Network address")}.Concat(saved).Concat(servers.Where(s=>!networkBookmarks.Contains(s.Path,StringComparer.OrdinalIgnoreCase)).Select(s=>new Entry(s.Path,s.Name,true,"Network server"))).ToArray();Entries.SelectedIndex=current;
    }
    private async Task LoadServer(string path){
        var version=++navigationVersion;loading=true;PickerStatus.Text="Finding shared folders…";UpdatePrompts();
        try{
            var shares=await Task.Run(()=>NetworkLocations.Shares(path));if(version!=navigationVersion||closing.IsCancellationRequested)return;
            currentDirectory=path;PathField.Text=path;Entries.ItemsSource=new[]{new Entry("::add-network","Enter a full share path…",true,"Network address")}.Concat(shares.Select(s=>new Entry(s.Path,s.Name,true,"Shared folder"))).ToArray();Entries.SelectedIndex=0;
            RememberNetwork(path);PickerStatus.Text="Choose a shared folder, or enter its full path.";
        }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){PickerStatus.Text=ex.Message;}
        finally{if(version==navigationVersion){loading=false;UpdatePrompts();}}
    }
    private bool CanUseFolder=>!string.IsNullOrEmpty(currentDirectory)&&!NetworkLocations.IsServer(currentDirectory);
    private void OpenNetworkAddress(){
        networkAddressOpen=true;NetworkAddressLayer.Visibility=Visibility.Visible;NetworkAddress.Text=@"\\";NetworkAddress.CaretIndex=NetworkAddress.Text.Length;
        networkKey = OnScreenKeys.Columns;
        RenderNetworkKeys();
        Entries.Focus();
    }
    private void RenderNetworkKeys(){
        NetworkKeyboard.Children.Clear();networkKeys.Clear();
        for(var i=0;i<NetworkCharacters.Length;i++){
            var index=i;var caption=NetworkCharacters[i];var button=new Button{Content=upperCase?caption.ToUpperInvariant():caption,FontSize=21,MinHeight=40,Margin=new Thickness(3),Background=new SolidColorBrush(Color.FromRgb(36,55,71)),Foreground=Brushes.White,BorderThickness=new Thickness(2),BorderBrush=index==networkKey?Brushes.White:Brushes.Transparent,Padding=new Thickness(3),Visibility=caption.Length==0?Visibility.Hidden:Visibility.Visible};
            button.Click += (_, _) => { SelectNetworkKey(index); PressNetworkKey(); };
            networkKeys.Add(button);NetworkKeyboard.Children.Add(button);
        }
    }
    private void PressNetworkKey(){
        var key=NetworkCharacters[networkKey];if(key=="⌫"){NetworkBackspace();return;}
        InsertNetworkText(key=="Space"?" ":upperCase?key.ToUpperInvariant():key);
    }
    private void InsertNetworkText(string text){var caret=NetworkAddress.CaretIndex;NetworkAddress.Text=NetworkAddress.Text.Insert(caret,text);NetworkAddress.CaretIndex=caret+text.Length;}
    private void NetworkBackspace(){var caret=NetworkAddress.CaretIndex;if(caret>0){NetworkAddress.Text=NetworkAddress.Text.Remove(caret-1,1);NetworkAddress.CaretIndex=caret-1;}}
    private void SelectNetworkKey(int index)
    {
        if (index == networkKey) return;
        networkKeys[networkKey].BorderBrush = Brushes.Transparent;
        networkKey = index;
        networkKeys[networkKey].BorderBrush = Brushes.White;
    }
    private void NavigateNetworkAddress(PadAction action){
        switch(action){
            case PadAction.Exit:CloseNetworkAddress();return;
            case PadAction.X:ConnectNetworkAddress();return;
            case PadAction.Steam:ToggleNetworkCase();return;
            case PadAction.AddTrailer:NetworkBackspace();return;
            case PadAction.Details:InsertNetworkText(@"\");return;
            case PadAction.Play:PressNetworkKey();return;
            default:SelectNetworkKey(OnScreenKeys.Move(NetworkCharacters, networkKey, action));return;
        }
    }
    private void CloseNetworkAddress(){networkAddressOpen=false;NetworkAddressLayer.Visibility=Visibility.Collapsed;Entries.Focus();}
    private void ConnectNetworkAddress(){var address=NetworkLocations.Normalize(NetworkAddress.Text);CloseNetworkAddress();_=LoadFolder(address);}
    private void NetworkOpenClicked(object sender,RoutedEventArgs e)=>ConnectNetworkAddress();
    private void NetworkCancelClicked(object sender,RoutedEventArgs e)=>CloseNetworkAddress();
    private void NetworkTypeClicked(object sender,RoutedEventArgs e)=>PressNetworkKey();
    private void NetworkCaseClicked(object sender,RoutedEventArgs e)=>ToggleNetworkCase();
    private void ToggleNetworkCase()
    {
        upperCase = !upperCase;
        for (var index = OnScreenKeys.Columns; index < OnScreenKeys.Qwerty.Length; index++)
            networkKeys[index].Content = upperCase ? NetworkCharacters[index].ToUpperInvariant() : NetworkCharacters[index];
    }
    private void NetworkBackspaceClicked(object sender,RoutedEventArgs e)=>NetworkBackspace();
    private void NetworkSlashClicked(object sender,RoutedEventArgs e)=>InsertNetworkText(@"\");
}
