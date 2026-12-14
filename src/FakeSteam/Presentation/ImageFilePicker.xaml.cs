using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FakeSteam.Windows;

namespace FakeSteam.Presentation;
internal enum FilePickerKind { Images, Wallpaper, VideoFolder, ShortcutFolder, GameShortcut, StaticWallpaper, ShortcutTarget, AvatarPng }

public partial class ImageFilePicker : Window
{
    private sealed record Entry(string Path,string Name,bool Folder,string Kind){public string Glyph=>Folder||Kind=="Random MP4 folder"?"▸":"▧";}
    private readonly Settings settings;
    private readonly FilePickerKind kind;
    private readonly LauncherLog log;
    private readonly Gamepad pad;
    private readonly string preferencePath,projectDirectory;
    private readonly CancellationTokenSource closing=new();
    private readonly DispatcherTimer input = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly SemaphoreSlim previewGate=new(1,1);
    private CancellationTokenSource? previewRequest;
    private string defaultDirectory,currentDirectory="";
    private bool loading=true;
    private int navigationVersion;
    public string? ResultPath {get;private set;}
    public bool ResultIsFolder {get;private set;}

    internal ImageFilePicker(Settings settings, LauncherLog log, Gamepad pad, string title,
        FilePickerKind kind = FilePickerKind.Images) : this(settings, log, pad, title, kind, null) { }

    internal ImageFilePicker(Settings settings, LauncherLog log, Gamepad pad, string title,
        FilePickerKind kind, string? initialFolder) : this(settings, log, pad, title, kind, initialFolder, null) { }

    internal ImageFilePicker(Settings settings, LauncherLog log, Gamepad pad, string title,
        FilePickerKind kind, string? initialFolder, string? initialSelection)
    {
        this.settings=settings;this.kind=kind;this.log=log;this.pad=pad;projectDirectory=FindProjectDirectory(settings);
        preferencePath=Path.Combine(settings.BaseDirectory,kind switch
        {
            FilePickerKind.Images or FilePickerKind.AvatarPng => "image-picker-default-folder.json",
            FilePickerKind.ShortcutFolder or FilePickerKind.GameShortcut or FilePickerKind.ShortcutTarget => "shortcut-picker-default-folder.json",
            _ => "wallpaper-picker-default-folder.json"
        });
        defaultDirectory=initialFolder??ReadDefault();InitializeComponent();
        PromptInput.Configure(this, button => (string?)button.Tag switch
        {
            "A" when Equals(button.Content, "Type key") => "F6",
            "X" when Equals(button.Content, "Open") => "Enter",
            "Y" when Equals(button.Content, "Upper / lower") => "F7",
            "LB" => "Backspace", "RB" => "PgDn", "View" => "F3", _ => null
        });
        Activated += (_, _) => PromptInput.Sync(this);DialogPalette.For(0).Apply(Resources);LoadNetworkBookmarks();PickerTitle.Text=title;UpdateDefaultLabel();pad.Reset();
        input.Tick+=(_,_)=>{if(!IsActive||settings.Input=="keyboard"||(networkAddressOpen ? pad.PollKeyboard() : pad.Poll()) is not { } action||pad.IsNavigationEcho(action, fromPad: true))return;PromptInput.Use(this, keyboard: false);PointerToolTips.HidePointer(this);Navigate(action);};input.Start();
        PreviewMouseMove+=(_,_)=>{if(ForceCursor){ForceCursor=false;Cursor=null;}};
        Loaded+=async(_,_)=>{
            var palette = Owner switch
            {
                LauncherWindow launcher => DialogPalette.For(launcher.DialogThemeIndex),
                ControllerSheet sheet => sheet.Palette,
                _ => DialogPalette.For(0)
            };
            palette.Apply(Resources);
            StandardControls.ApplyPalette(Resources, Owner switch
            {
                LauncherWindow launcher => launcher.DialogThemeIndex,
                ControllerSheet sheet => sheet.ThemeIndex,
                _ => 0
            });
            Desktop.Fit(this,settings.Monitor);var available=await Task.Run(()=>Directory.Exists(defaultDirectory));await LoadFolder(available?defaultDirectory:projectDirectory, available ? initialSelection : null);if(!available)PickerStatus.Text="Starting folder unavailable. Opened the project folder instead.";Entries.Focus();};
        Closed+=(_,_)=>{input.Stop();closing.Cancel();previewRequest?.Cancel();VideoPreview.Close();pad.Reset();};
    }
    internal static string FindProjectDirectory(Settings settings)
    {
        var executable=Path.GetDirectoryName(Environment.ProcessPath!)!;
        var theme=settings.ThemePath is { } path?settings.Resolve(path):null;
        var candidates=new[]{Path.GetFullPath(Path.Combine(executable,"..")),theme is null?null:Directory.GetParent(theme)?.Parent?.FullName,Path.GetFullPath(Path.Combine(settings.BaseDirectory,"..",".."))};
        return candidates.FirstOrDefault(p=>p is not null&&File.Exists(Path.Combine(p,"logo.png")))??settings.BaseDirectory;
    }
    private string ReadDefault()
    {
        try{if(File.Exists(preferencePath)&&JsonSerializer.Deserialize<string>(File.ReadAllText(preferencePath)) is {Length:>0} folder&&Path.IsPathFullyQualified(folder))return folder;}
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or JsonException){log.Write($"Image folder preference could not load: {ex.Message}");}
        var pictures=Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);return Directory.Exists(pictures)?pictures:projectDirectory;
    }
    private static bool IsImage(string path)=>Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg";
    private bool SelectsShortcutFolder => kind == FilePickerKind.ShortcutFolder;
    private bool ShowsShortcutFiles => kind is FilePickerKind.GameShortcut or FilePickerKind.ShortcutTarget;
    private bool UsesCurrentFolderOnOpen => kind == FilePickerKind.VideoFolder && CanUseFolder;
    private bool ChoosesFolder => kind is FilePickerKind.VideoFolder or FilePickerKind.ShortcutFolder;
    private bool AcceptsFile(string path)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        var wallpaperImage = extension is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" or ".webp";
        return kind switch
        {
            FilePickerKind.GameShortcut => extension is ".lnk" or ".exe",
            FilePickerKind.ShortcutTarget => extension is ".exe" or ".com" or ".cmd" or ".bat" or ".lnk",
            FilePickerKind.Images => IsImage(path),
            FilePickerKind.AvatarPng => Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase),
            FilePickerKind.StaticWallpaper => wallpaperImage,
            FilePickerKind.Wallpaper => wallpaperImage || extension == ".mp4" ||
                Path.GetFileName(path).Equals("project.json", StringComparison.OrdinalIgnoreCase),
            _ => false
        };
    }
    private Task LoadFolder(string path,string? select=null)=>LoadFolderCore(path,select,false);
    private async Task LoadFolderCore(string path,string? select,bool signInAttempted)
    {
        path=NetworkLocations.Normalize(path);
        if(NetworkLocations.IsServer(path)){await LoadServer(path);return;}
        var version=++navigationVersion;loading=true;PickerStatus.Text="Reading folder…";ChoosePrompt.IsEnabled=SaveDefaultPrompt.IsEnabled=false;
        try{
            var absolute=Path.GetFullPath(Environment.ExpandEnvironmentVariables(path.Trim().Trim('"')),string.IsNullOrEmpty(currentDirectory)?projectDirectory:currentDirectory);
            var entries=await Task.Run(()=>{
                var options=new EnumerationOptions{IgnoreInaccessible=false,AttributesToSkip=FileAttributes.Hidden|FileAttributes.System};
                var folders=Directory.EnumerateDirectories(absolute,"*",options).OrderBy(p=>Path.GetFileName(p),StringComparer.CurrentCultureIgnoreCase).Select(p=>new Entry(p,Path.GetFileName(p),true,"Folder"));
                var files=Directory.EnumerateFiles(absolute,"*",options).Where(AcceptsFile)
                    .OrderBy(p=>Path.GetFileName(p),StringComparer.CurrentCultureIgnoreCase)
                    .Select(p=>new Entry(p,Path.GetFileName(p),false,DescribeFile(p))).ToArray();
                var folderOption=kind==FilePickerKind.Wallpaper&&files.Any(e=>e.Kind=="MP4 video")
                    ?new[]{new Entry(absolute,"Use this folder for random MP4s",false,"Random MP4 folder")}:Array.Empty<Entry>();
                return folderOption.Concat(folders).Concat(files).ToArray();
            },closing.Token);
            if(version!=navigationVersion||closing.IsCancellationRequested)return;
            currentDirectory=absolute;PathField.Text=absolute;Entries.ItemsSource=entries;
            RememberNetwork(absolute);
            Entries.SelectedIndex=entries.Length==0?-1:Math.Max(0,Array.FindIndex(entries,e=>string.Equals(e.Path,select,StringComparison.OrdinalIgnoreCase)));
            Entries.ScrollIntoView(Entries.SelectedItem);PickerStatus.Text=SelectsShortcutFolder?"A opens the highlighted folder. X uses the current folder.":ChoosesFolder?"Right: open selected folder · A: use the current folder":entries.Length==0?"No supported files in this folder.":$"{entries.Count(e=>e.Folder)} folders · {entries.Count(e=>!e.Folder)} files";
        }catch(OperationCanceledException)when(closing.IsCancellationRequested){}
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException){if(version==navigationVersion){
            if(!signInAttempted&&path.StartsWith(@"\\",StringComparison.Ordinal)&&NetworkLocations.NeedsSignIn(ex)&&NetworkLocations.SignIn(new System.Windows.Interop.WindowInteropHelper(this).Handle,path)){await LoadFolderCore(path,select,true);return;}
            PickerStatus.Text=path.StartsWith(@"\\",StringComparison.Ordinal)?"That network folder could not be opened. Check the server, share name, and Windows access permissions.":"That folder could not be opened. Choose another folder or drive.";log.Write($"Image folder could not open: {ex.Message}");}}
        finally{if(version==navigationVersion){loading=false;UpdatePrompts();}}
    }
    private string DescribeFile(string path)
    {
        var extension=Path.GetExtension(path).ToLowerInvariant();
        if(ShowsShortcutFiles)
            return extension switch { ".lnk" => "Windows shortcut", ".bat" or ".cmd" => "Command script", _ => "Application" };
        if(extension==".mp4")return "MP4 video";
        if(Path.GetFileName(path).Equals("project.json",StringComparison.OrdinalIgnoreCase))return "Wallpaper Engine project";
        return extension.TrimStart('.').ToUpperInvariant()+" image";
    }
    private void ShowDrives()
    {
        navigationVersion++;loading=false;currentDirectory="";PathField.Text="Computer";previewRequest?.Cancel();
        Entries.ItemsSource=DriveInfo.GetDrives().Select(d=>new Entry(d.Name,d.Name,true,"Drive")).Append(new Entry("::network","Network locations",true,"Network")).ToArray();Entries.SelectedIndex=Entries.Items.Count>0?0:-1;PickerStatus.Text="Choose a drive or network location.";UpdatePrompts();Entries.Focus();
    }
    private void Navigate(PadAction action)
    {
        if(networkAddressOpen){NavigateNetworkAddress(action);return;}
        switch(action){
            case PadAction.Exit:Close();break;
            case PadAction.X:UseFolderClicked();break;
            case PadAction.Steam:_=LoadFolder(defaultDirectory);break;
            case PadAction.Details:_=LoadFolder(projectDirectory);break;
            case PadAction.AddTrailer:case PadAction.Previous:ParentFolder();break;
            case PadAction.Settings:ShowDrives();break;
            case PadAction.Play:if(UsesCurrentFolderOnOpen)ChooseCurrentFolder();else Choose();break;
            case PadAction.Next:Choose();break;
            case PadAction.Up:case PadAction.Down:
                if(loading||Entries.Items.Count==0)break;
                Entries.SelectedIndex=Math.Clamp(Entries.SelectedIndex+(action==PadAction.Down?1:-1),0,Entries.Items.Count-1);Entries.ScrollIntoView(Entries.SelectedItem);break;
        }
    }
    private void Choose()
    {
        if(loading||Entries.SelectedItem is not Entry entry)return;
        if(entry.Path=="::network"){_=ShowNetworkLocations();return;}
        if(entry.Path=="::add-network"){OpenNetworkAddress();return;}
        if(entry.Kind=="Random MP4 folder"){ChooseCurrentFolder();return;}
        if(entry.Folder){_=LoadFolder(entry.Path);return;}
        if(!File.Exists(entry.Path)){PickerStatus.Text="This file is no longer available.";return;}
        ResultPath=entry.Path;DialogResult=true;
    }
    private void ChooseCurrentFolder(){if(!loading&&CanUseFolder){ResultPath=currentDirectory;ResultIsFolder=true;DialogResult=true;}}
    private void ParentFolder()
    {
        if(loading)return;
        if(string.IsNullOrEmpty(currentDirectory)){return;}
        if(NetworkLocations.IsServer(currentDirectory)){_=ShowNetworkLocations();return;}
        var parent=Directory.GetParent(currentDirectory);if(parent is null){if(currentDirectory.StartsWith(@"\\",StringComparison.Ordinal))_=LoadFolder(@"\\"+currentDirectory.Trim('\\').Split('\\')[0]);else ShowDrives();}else _=LoadFolder(parent.FullName,currentDirectory);
    }
    private void SaveDefault()
    {
        if(loading||!CanUseFolder)return;
        try{Directory.CreateDirectory(settings.BaseDirectory);File.WriteAllText(preferencePath+".pending",JsonSerializer.Serialize(currentDirectory));File.Move(preferencePath+".pending",preferencePath,true);defaultDirectory=currentDirectory;UpdateDefaultLabel();PickerStatus.Text="Default folder saved. Every image picker will open here.";}
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){PickerStatus.Text="The default folder could not be saved.";log.Write(ex.Message);}
    }
    private void UpdateDefaultLabel(){DefaultFolderText.Text="Default folder: "+defaultDirectory;DefaultFolderText.ToolTip=defaultDirectory;}
    private void UpdatePrompts(){ChoosePrompt.Content=UsesCurrentFolderOnOpen||Entries.SelectedItem is Entry{Kind:"Random MP4 folder"}?"Use this folder":Entries.SelectedItem is Entry{Folder:false}?kind==FilePickerKind.GameShortcut?"Choose game":kind==FilePickerKind.ShortcutTarget?"Choose target":kind is FilePickerKind.Images or FilePickerKind.AvatarPng?"Choose image":"Choose wallpaper":"Open folder";ChoosePrompt.IsEnabled=!loading&&(UsesCurrentFolderOnOpen||Entries.SelectedItem is Entry);SaveDefaultPrompt.IsEnabled=!loading&&CanUseFolder;SaveDefaultPrompt.Content=SelectsShortcutFolder?"Use this folder":"Use folder as default";}
    private async void EntryChanged(object sender,SelectionChangedEventArgs e)
    {
        if(Preview is null)return;
        previewRequest?.Cancel();previewRequest=new CancellationTokenSource();var token=previewRequest.Token;
        Preview.Source=null;PreviewInfo.Text="";UpdatePrompts();
        VideoPreview.Close();VideoPreview.Source=null;
        if(Entries.SelectedItem is not Entry entry){PreviewName.Text="";PreviewHint.Text=ChoosesFolder?"Select a folder.":ShowsShortcutFiles?"Select a shortcut or application.":"Select a folder or image.";return;}
        PreviewName.Text=entry.Name;
        if(entry.Kind=="Random MP4 folder"){PreviewHint.Text="Pick a random MP4 from this folder each time SteamBoy starts.";return;}
        if(entry.Folder){PreviewHint.Text=SelectsShortcutFolder?"A opens this folder.\nX uses the current folder.":ChoosesFolder?"Right: open folder\nA: use the current folder":"Open folder to browse files";return;}
        if(kind==FilePickerKind.GameShortcut){PreviewHint.Text="Select to add this game to Steam.";return;}
        if(kind==FilePickerKind.ShortcutTarget){PreviewHint.Text="Select to use this file as the shortcut target.";return;}
        if(entry.Kind=="MP4 video"){
            try{await Task.Delay(140,token);if(token.IsCancellationRequested)return;VideoPreview.Source=new Uri(entry.Path);VideoPreview.Play();PreviewHint.Text="Loading video preview…";}catch(OperationCanceledException){}return;
        }
        if(entry.Kind=="Wallpaper Engine project"){PreviewHint.Text="Select to import this project's MP4 wallpaper.";return;}
        PreviewHint.Text="Loading preview…";
        try{
            await Task.Delay(110,token);await previewGate.WaitAsync(token);
            try{
                var result=await Task.Run(()=>{
                    using var stream=File.Open(entry.Path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                    var frame=BitmapDecoder.Create(stream,BitmapCreateOptions.DelayCreation,BitmapCacheOption.None).Frames[0];
                    return (Image:ThemeAssets.Image(entry.Path,0,1200),Width:frame.PixelWidth,Height:frame.PixelHeight,Bytes:stream.Length);
                },token);
                if(token.IsCancellationRequested||closing.IsCancellationRequested)return;
                Preview.Source=result.Image;PreviewHint.Text=result.Image is null?"Preview unavailable":"";PreviewInfo.Text=$"{result.Width} × {result.Height} · {result.Bytes/1024d:0.#} KB";
            }finally{previewGate.Release();}
        }catch(OperationCanceledException){}
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or NotSupportedException or FormatException or ArgumentException){if(!token.IsCancellationRequested)PreviewHint.Text="Preview unavailable. Choose another image.";}
    }
    private void PickerKeyDown(object sender,KeyEventArgs e)
    {
        PromptInput.Use(this, keyboard: true);
        if(networkAddressOpen){if(e.Key is Key.F6 or Key.F7 or Key.PageDown){NavigateNetworkAddress(e.Key==Key.F6?PadAction.Play:e.Key==Key.F7?PadAction.Steam:PadAction.Details);e.Handled=true;}else if(e.Key==Key.Escape){CloseNetworkAddress();e.Handled=true;}else if(e.Key==Key.Enter){ConnectNetworkAddress();e.Handled=true;}else if(!NetworkAddress.IsKeyboardFocusWithin){PadAction? a=e.Key switch{Key.Up=>PadAction.Up,Key.Down=>PadAction.Down,Key.Left=>PadAction.Previous,Key.Right=>PadAction.Next,_=>null};if(a is {} networkAction){e.Handled=true;if(!pad.IsNavigationEcho(networkAction, fromPad: false, e.IsRepeat))NavigateNetworkAddress(networkAction);}}return;}
        if(PathField.IsKeyboardFocusWithin){if(e.Key==Key.Enter){_=LoadFolder(PathField.Text);Entries.Focus();e.Handled=true;}else if(e.Key==Key.Escape){Entries.Focus();e.Handled=true;}return;}
        PadAction? action=e.Key switch{Key.Up=>PadAction.Up,Key.Down=>PadAction.Down,Key.Left or Key.Back=>PadAction.AddTrailer,Key.Right when ChoosesFolder=>PadAction.Next,Key.Right or Key.Enter=>PadAction.Play,Key.Escape=>PadAction.Exit,Key.X or Key.F2=>PadAction.X,Key.Y or Key.Home=>PadAction.Steam,Key.PageDown or Key.F4=>PadAction.Details,Key.F3=>PadAction.Settings,_=>null};
        if(action is { } chosen)
        {
            e.Handled=true;
            var input = e.Key switch { Key.Left => PadAction.Previous, Key.Right => PadAction.Next, _ => chosen };
            if (!pad.IsNavigationEcho(input, fromPad: false, e.IsRepeat)) Navigate(chosen);
        }
    }
    private void EntryConfirmed(object sender,MouseButtonEventArgs e)=>Choose();
    private void ChooseClicked(object sender,RoutedEventArgs e){if(UsesCurrentFolderOnOpen)ChooseCurrentFolder();else Choose();}
    private void CancelClicked(object sender,RoutedEventArgs e)=>Close();
    private void SaveDefaultClicked(object sender,RoutedEventArgs e)=>UseFolderClicked();
    private void UseFolderClicked()
    {
        if (SelectsShortcutFolder) ChooseCurrentFolder();
        else SaveDefault();
    }
    private void DefaultClicked(object sender,RoutedEventArgs e)=>_=LoadFolder(defaultDirectory);
    private void ParentClicked(object sender,RoutedEventArgs e)=>ParentFolder();
    private void ProjectClicked(object sender,RoutedEventArgs e)=>_=LoadFolder(projectDirectory);
    private void DrivesClicked(object sender,RoutedEventArgs e)=>ShowDrives();
    private void VideoPreviewOpened(object sender,RoutedEventArgs e){if(VideoPreview.Source is null)return;PreviewHint.Text="";PreviewInfo.Text=$"{VideoPreview.NaturalVideoWidth} × {VideoPreview.NaturalVideoHeight}";}
    private void VideoPreviewEnded(object sender,RoutedEventArgs e){VideoPreview.Position=TimeSpan.Zero;VideoPreview.Play();}
    private void VideoPreviewFailed(object sender,ExceptionRoutedEventArgs e){if(VideoPreview.Source is not null)PreviewHint.Text="Video preview unavailable.";}
}
