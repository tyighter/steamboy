using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using FakeSteam.Windows;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private enum WallpaperMode { Anchored, Expansive }
    private enum WallpaperAnchor
    {
        // The first three values are stored as numbers in existing playback preferences.
        TopCenter = 0, BottomCenter = 1, Center = 2,
        TopLeft, TopRight, CenterLeft, CenterRight, BottomLeft, BottomRight
    }

    private static readonly (WallpaperAnchor Anchor, string Label)[] wallpaperAnchors =
    [
        (WallpaperAnchor.TopLeft, "Top left"), (WallpaperAnchor.TopCenter, "Top center"), (WallpaperAnchor.TopRight, "Top right"),
        (WallpaperAnchor.CenterLeft, "Center left"), (WallpaperAnchor.Center, "Center"), (WallpaperAnchor.CenterRight, "Center right"),
        (WallpaperAnchor.BottomLeft, "Bottom left"), (WallpaperAnchor.BottomCenter, "Bottom center"), (WallpaperAnchor.BottomRight, "Bottom right")
    ];

    private sealed record WallpaperPlayback(bool RandomStart=false,bool Audio=false,string? VideoFolder=null,
        WallpaperAnchor Alignment=WallpaperAnchor.Center, WallpaperMode Mode=WallpaperMode.Anchored);
    private WallpaperPlayback wallpaperPlayback=new();
    private bool SupportsExpansiveWallpaper => ThemeIndex is 0 or 2;
    private bool ExpansiveWallpaper => SupportsExpansiveWallpaper && wallpaperPlayback.Mode == WallpaperMode.Expansive;
    private int WallpaperAnchorIndex => Math.Max(0, Array.FindIndex(wallpaperAnchors, point => point.Anchor == wallpaperPlayback.Alignment));
    private int wallpaperAnchorCursor;
    private bool cancelWallpaperMode;
    private bool updatingWallpaperPlayback;
    private bool wallpaperGameHandoff;
    private double wallpaperAudioGain = 1;
    private DispatcherTimer? wallpaperAudioFade;
    private string? sessionFolderVideo;
    private string WallpaperPlaybackPath=>Path.Combine(settings.BaseDirectory,"wallpaper-playback.json");
    private WallpaperPlayback LoadWallpaperPlayback(){
        try
        {
            var saved = File.Exists(WallpaperPlaybackPath)
                ? JsonSerializer.Deserialize<WallpaperPlayback>(File.ReadAllText(WallpaperPlaybackPath)) ?? new()
                : new WallpaperPlayback();
            return saved with
            {
                Alignment = Enum.IsDefined(saved.Alignment) ? saved.Alignment : WallpaperAnchor.Center,
                Mode = Enum.IsDefined(saved.Mode) ? saved.Mode : WallpaperMode.Anchored
            };
        }
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or JsonException){log.Write($"Wallpaper playback settings unavailable: {ex.Message}");return new();}
    }
    private void SaveWallpaperPlayback(){
        try{Directory.CreateDirectory(settings.BaseDirectory);File.WriteAllText(WallpaperPlaybackPath+".pending",JsonSerializer.Serialize(wallpaperPlayback));File.Move(WallpaperPlaybackPath+".pending",WallpaperPlaybackPath,true);}
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){log.Write(ex.Message);WallpaperStatus.Text="Wallpaper playback settings could not be saved.";}
    }
    private void UpdateWallpaperPlaybackControls(){
        updatingWallpaperPlayback=true;
        WallpaperRandomStartCheck.IsChecked=wallpaperPlayback.RandomStart;WallpaperAudioCheck.IsChecked=wallpaperPlayback.Audio;
        if (!WallpaperModePicker.IsDropDownOpen) WallpaperModePicker.SelectedIndex = (int)wallpaperPlayback.Mode;
        updatingWallpaperPlayback=false;
        WallpaperSourceHint.Text=wallpaperPlayback.VideoFolder is null?"":"Random MP4 from this folder at startup";
        WallpaperSourceHint.Visibility=wallpaperPlayback.VideoFolder is null?Visibility.Collapsed:Visibility.Visible;
        WallpaperRandomStartRow.BorderBrush=settingsRow==SettingsRow.WallpaperRandomStart?Brushes.White:Brushes.Transparent;
        WallpaperAudioRow.BorderBrush=settingsRow==SettingsRow.WallpaperAudio?Brushes.White:Brushes.Transparent;
        WallpaperAlignmentRow.BorderBrush=settingsRow==SettingsRow.WallpaperAlignment?Brushes.White:Brushes.Transparent;
        WallpaperAlignmentLabel.Text = horizonEnabled ? "Wallpaper alignment" : "Wallpaper anchor";
        WallpaperAlignmentButton.Content = horizonEnabled
            ? (WallpaperAnchorIndex / 3) switch { 0 => "Top", 2 => "Bottom", _ => "Center" }
            : wallpaperAnchors[WallpaperAnchorIndex].Label;
        if (!settingsOpen || settingsRailFocused || settingsRow != SettingsRow.WallpaperAlignment || horizonEnabled || ExpansiveWallpaper)
            WallpaperAnchorGrid.Visibility = Visibility.Collapsed;
    }

    private void SetupWallpaperPositionControls()
    {
        WallpaperModePicker.Template = ThemePicker.Template;
        WallpaperModePicker.ItemContainerStyle = ThemePicker.ItemContainerStyle;
        WallpaperModePicker.GotKeyboardFocus += (_, _) => FocusWallpaperSetting(SettingsRow.WallpaperMode);
        WallpaperAlignmentButton.GotKeyboardFocus += (_, _) => FocusWallpaperSetting(SettingsRow.WallpaperAlignment);
        for (var i = 0; i < wallpaperAnchors.Length; i++)
        {
            var point = i;
            var button = new Button { Margin = new Thickness(2), ToolTip = wallpaperAnchors[i].Label };
            AutomationProperties.SetName(button, wallpaperAnchors[i].Label);
            button.Click += (_, _) => SetWallpaperAnchor(point);
            button.GotKeyboardFocus += (_, _) =>
            {
                wallpaperAnchorCursor = point;
                UpdateWallpaperAnchorGrid();
            };
            WallpaperAnchorGrid.Children.Add(button);
        }
    }

    private void FocusWallpaperSetting(SettingsRow row)
    {
        if (!settingsOpen || !SettingsAvailable(row) || (!settingsRailFocused && settingsRow == row)) return;
        settingsRow = row;
        settingsRailFocused = false;
        Render();
    }

    private void WallpaperAlignmentClicked(object sender, RoutedEventArgs e)
    {
        if (horizonEnabled) { ChangeHorizonWallpaperAlignment(1); return; }
        if (WallpaperAnchorGrid.Visibility == Visibility.Visible) CloseWallpaperAnchorGrid();
        else OpenWallpaperAnchorGrid();
    }

    private void OpenWallpaperAnchorGrid()
    {
        settingsRow = SettingsRow.WallpaperAlignment;
        settingsRailFocused = false;
        wallpaperAnchorCursor = WallpaperAnchorIndex;
        WallpaperAnchorGrid.Visibility = Visibility.Visible;
        Render();
        UpdateWallpaperAnchorGrid();
        WallpaperAnchorGrid.BringIntoView();
        WallpaperAnchorGrid.Children[wallpaperAnchorCursor].Focus();
    }

    private void UpdateWallpaperAnchorGrid()
    {
        for (var i = 0; i < wallpaperAnchors.Length; i++)
        {
            var button = (Button)WallpaperAnchorGrid.Children[i];
            button.Content = i == WallpaperAnchorIndex ? "●" : "○";
            button.BorderThickness = new Thickness(i == wallpaperAnchorCursor ? 2 : 0);
            button.BorderBrush = i == wallpaperAnchorCursor ? settingsColors.Accent : Brushes.Transparent;
        }
    }

    private void CloseWallpaperAnchorGrid()
    {
        if (WallpaperAnchorGrid.IsKeyboardFocusWithin) WallpaperAlignmentButton.Focus();
        WallpaperAnchorGrid.Visibility = Visibility.Collapsed;
    }

    private void NavigateWallpaperAnchorGrid(PadAction action)
    {
        if (action == PadAction.Play) SetWallpaperAnchor(wallpaperAnchorCursor);
        else if (action is PadAction.Exit or PadAction.Settings) CloseWallpaperAnchorGrid();
        else if (action is PadAction.Previous or PadAction.Next or PadAction.Up or PadAction.Down)
        {
            var column = Math.Clamp(wallpaperAnchorCursor % 3 + (action == PadAction.Previous ? -1 : action == PadAction.Next ? 1 : 0), 0, 2);
            var row = Math.Clamp(wallpaperAnchorCursor / 3 + (action == PadAction.Up ? -1 : action == PadAction.Down ? 1 : 0), 0, 2);
            wallpaperAnchorCursor = row * 3 + column;
            if (WallpaperAnchorGrid.IsKeyboardFocusWithin) WallpaperAnchorGrid.Children[wallpaperAnchorCursor].Focus();
            UpdateWallpaperAnchorGrid();
        }
    }

    private void ChangeHorizonWallpaperAlignment(int step)
    {
        var point = WallpaperAnchorIndex;
        SetWallpaperAnchor(((point / 3 + step + 3) % 3) * 3 + point % 3);
    }

    private void SetWallpaperAnchor(int point)
    {
        CloseWallpaperAnchorGrid();
        wallpaperPlayback = wallpaperPlayback with { Alignment = wallpaperAnchors[point].Anchor };
        SaveWallpaperPlayback();
        UpdateWallpaperPlaybackControls();
        FrameWallpaper();
    }

    private void WallpaperModeOpened(object sender, EventArgs e)
    {
        cancelWallpaperMode = false;
        CloseWallpaperAnchorGrid();
        FocusWallpaperSetting(SettingsRow.WallpaperMode);
    }

    private void WallpaperModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!updatingWallpaperPlayback && !WallpaperModePicker.IsDropDownOpen && WallpaperModePicker.SelectedIndex >= 0)
            SetWallpaperMode((WallpaperMode)WallpaperModePicker.SelectedIndex);
    }

    private void WallpaperModeClosed(object sender, EventArgs e)
    {
        if (cancelWallpaperMode) UpdateWallpaperPlaybackControls();
        else if (WallpaperModePicker.SelectedIndex >= 0) SetWallpaperMode((WallpaperMode)WallpaperModePicker.SelectedIndex);
    }

    private void NavigateWallpaperMode(PadAction action)
    {
        if (action is PadAction.Previous or PadAction.Next or PadAction.Up or PadAction.Down)
            WallpaperModePicker.SelectedIndex = action is PadAction.Previous or PadAction.Up ? 0 : 1;
        else if (action is PadAction.Play or PadAction.Exit or PadAction.Settings)
        {
            cancelWallpaperMode = action != PadAction.Play;
            WallpaperModePicker.IsDropDownOpen = false;
        }
    }

    private void SetWallpaperMode(WallpaperMode mode)
    {
        if (wallpaperPlayback.Mode == mode) return;
        wallpaperPlayback = wallpaperPlayback with { Mode = mode };
        SaveWallpaperPlayback();
        UpdateWallpaperPlaybackControls();
        FrameWallpaper();
        UpdateSettingsCategories();
        ApplySettingsAppearance();
        UpdateSettingsFocus();
    }
    private void RandomWallpaperStartChanged(object sender,RoutedEventArgs e){
        if(updatingWallpaperPlayback)return;
        wallpaperPlayback=wallpaperPlayback with{RandomStart=WallpaperRandomStartCheck.IsChecked==true};SaveWallpaperPlayback();
        if(wallpaperPlayback.RandomStart&&WallpaperMovie.Source is { } source&&ManualWallpaperVideo(source.LocalPath))SeekRandomWallpaperStart();
    }
    private void WallpaperAudioChanged(object sender,RoutedEventArgs e){
        if(updatingWallpaperPlayback)return;
        wallpaperPlayback=wallpaperPlayback with{Audio=WallpaperAudioCheck.IsChecked==true};SaveWallpaperPlayback();ApplyWallpaperAudio();
    }
    private bool ManualWallpaperVideo(string path){
        var imported=Path.GetFullPath(Path.Combine(settings.BaseDirectory,"imported-wallpapers"))+Path.DirectorySeparatorChar;
        return string.Equals(path,sessionFolderVideo,StringComparison.OrdinalIgnoreCase)||!Path.GetFullPath(path).StartsWith(imported,StringComparison.OrdinalIgnoreCase);
    }
    private void ApplyWallpaperAudio()
    {
        var audio = wallpaperPlayback.Audio && WallpaperMovie.Source is { } source && ManualWallpaperVideo(source.LocalPath);
        WallpaperMovie.IsMuted = !audio || wallpaperAudioGain <= 0;
        WallpaperMovie.Volume = audio ? wallpaperAudioGain : 0;
    }

    private bool WallpaperPlaybackVisible =>
        !closing.IsCancellationRequested && IsVisible && WindowState != WindowState.Minimized;

    private void UpdateWallpaperPlayback()
    {
        if (wallpaperAudioFade is not null) return;
        if (WallpaperMovie.Source is not null)
        {
            if (WallpaperPlaybackVisible && !wallpaperGameHandoff) WallpaperMovie.Play();
            else WallpaperMovie.Pause();
        }
        UpdateLiveWallpaper();
    }

    private void FadeWallpaperForGame()
    {
        if (wallpaperGameHandoff) return;
        wallpaperGameHandoff = true;
        if (WallpaperMovie.Source is null || WallpaperMovie.IsMuted || WallpaperMovie.Volume <= 0)
        {
            FinishWallpaperFade();
            return;
        }

        const double duration = 750;
        var start = Environment.TickCount64;
        wallpaperAudioFade = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        wallpaperAudioFade.Tick += (_, _) =>
        {
            var remaining = Math.Max(0, 1 - (Environment.TickCount64 - start) / duration);
            if (remaining == 0)
            {
                FinishWallpaperFade();
                return;
            }
            wallpaperAudioGain = remaining * remaining;
            ApplyWallpaperAudio();
        };
        wallpaperAudioFade.Start();
    }

    private void FinishWallpaperFade()
    {
        wallpaperAudioFade?.Stop();
        wallpaperAudioFade = null;
        wallpaperAudioGain = 0;
        ApplyWallpaperAudio();
        UpdateWallpaperPlayback();
    }

    private void ResumeWallpaperAfterGame()
    {
        if (!wallpaperGameHandoff) return;
        wallpaperAudioFade?.Stop();
        wallpaperAudioFade = null;
        wallpaperGameHandoff = false;
        wallpaperAudioGain = 1;
        ApplyWallpaperAudio();
        UpdateWallpaperPlayback();
    }
    private void SeekRandomWallpaperStart(){
        if(WallpaperMovie.NaturalDuration.HasTimeSpan&&WallpaperMovie.NaturalDuration.TimeSpan.TotalSeconds>1)
            WallpaperMovie.Position=RandomWallpaperPosition(WallpaperMovie.NaturalDuration.TimeSpan);
    }
    private static TimeSpan RandomWallpaperPosition(TimeSpan duration)=>TimeSpan.FromSeconds(Random.Shared.NextDouble()*Math.Max(0,duration.TotalSeconds-.5));
    private string? FolderWallpaper(){
        if(wallpaperPlayback.VideoFolder is not { } folder)return null;
        if(sessionFolderVideo is { } chosen&&File.Exists(chosen))return chosen;
        try{
            var files=Directory.EnumerateFiles(folder).Where(IsWallpaperVideo).ToArray();
            if(files.Length>0)return sessionFolderVideo=files[Random.Shared.Next(files.Length)];
            WallpaperStatus.Text="The selected folder has no MP4 files.";
        }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){log.Write(ex.Message);WallpaperStatus.Text="The video folder is unavailable.";}
        return null;
    }
    private void ResetVideoChoiceForLaunch(){
        if(wallpaperPlayback.VideoFolder is null)return;
        var old=WallpaperMovie.Source?.LocalPath;sessionFolderVideo=null;ChangeWallpaper();
        if(wallpaperPlayback.RandomStart&&WallpaperMovie.Source?.LocalPath==old)SeekRandomWallpaperStart();
    }
    private void ClearWallpaperFolder(){wallpaperPlayback=wallpaperPlayback with{VideoFolder=null};sessionFolderVideo=null;SaveWallpaperPlayback();UpdateWallpaperPlaybackControls();ApplyWallpaperAudio();}
    private async void ApplyWallpaperFolder(string folder){
        try{if(!await Task.Run(()=>Directory.EnumerateFiles(folder).Any(IsWallpaperVideo))){WallpaperStatus.Text="Choose a folder containing MP4 files.";return;}}
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){WallpaperStatus.Text="This folder could not be read.";return;}
        pendingScene=null;
        wallpaperPlayback=wallpaperPlayback with{VideoFolder=folder};sessionFolderVideo=null;pendingVideoWallpaper=null;SaveWallpaperPlayback();
        ChangeWallpaper();UpdateWallpaperField();UpdateWallpaperPlaybackControls();
    }
}
