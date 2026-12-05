using System.Text.Json;
using System.Windows;
using System.Windows.Media;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private sealed record WallpaperPlayback(bool RandomStart=false,bool Audio=false,string? VideoFolder=null,
        PosterAnchor Alignment=PosterAnchor.Center);
    private static readonly PosterAnchor[] wallpaperAlignments = [PosterAnchor.Top, PosterAnchor.Center, PosterAnchor.Bottom];
    private WallpaperPlayback wallpaperPlayback=new();
    private bool updatingWallpaperPlayback;
    private string? sessionFolderVideo;
    private string WallpaperPlaybackPath=>Path.Combine(settings.BaseDirectory,"wallpaper-playback.json");
    private WallpaperPlayback LoadWallpaperPlayback(){
        try{return File.Exists(WallpaperPlaybackPath)?JsonSerializer.Deserialize<WallpaperPlayback>(File.ReadAllText(WallpaperPlaybackPath))??new():new();}
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or JsonException){log.Write($"Wallpaper playback settings unavailable: {ex.Message}");return new();}
    }
    private void SaveWallpaperPlayback(){
        try{Directory.CreateDirectory(settings.BaseDirectory);File.WriteAllText(WallpaperPlaybackPath+".pending",JsonSerializer.Serialize(wallpaperPlayback));File.Move(WallpaperPlaybackPath+".pending",WallpaperPlaybackPath,true);}
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){log.Write(ex.Message);WallpaperStatus.Text="Wallpaper playback settings could not be saved.";}
    }
    private void UpdateWallpaperPlaybackControls(){
        updatingWallpaperPlayback=true;
        WallpaperRandomStartCheck.IsChecked=wallpaperPlayback.RandomStart;WallpaperAudioCheck.IsChecked=wallpaperPlayback.Audio;
        updatingWallpaperPlayback=false;
        WallpaperSourceHint.Text=wallpaperPlayback.VideoFolder is null?"":"Random MP4 from this folder at startup";
        WallpaperSourceHint.Visibility=wallpaperPlayback.VideoFolder is null?Visibility.Collapsed:Visibility.Visible;
        WallpaperRandomStartRow.BorderBrush=settingsRow==SettingsRow.WallpaperRandomStart?Brushes.White:Brushes.Transparent;
        WallpaperAudioRow.BorderBrush=settingsRow==SettingsRow.WallpaperAudio?Brushes.White:Brushes.Transparent;
        WallpaperAlignmentRow.BorderBrush=settingsRow==SettingsRow.WallpaperAlignment?Brushes.White:Brushes.Transparent;
        WallpaperAlignmentButton.Content=wallpaperPlayback.Alignment.ToString();
    }
    private void WallpaperAlignmentClicked(object sender, RoutedEventArgs e) => ChangeWallpaperAlignment(1);

    private void ChangeWallpaperAlignment(int step)
    {
        var index = Array.IndexOf(wallpaperAlignments, wallpaperPlayback.Alignment);
        if (index < 0) index = 1;
        var next = wallpaperAlignments[(index + step + wallpaperAlignments.Length) % wallpaperAlignments.Length];
        wallpaperPlayback = wallpaperPlayback with { Alignment = next };
        SaveWallpaperPlayback();
        UpdateWallpaperPlaybackControls();
        FrameWallpaper();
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
    private void ApplyWallpaperAudio(){var audio=wallpaperPlayback.Audio&&WallpaperMovie.Source is { } source&&ManualWallpaperVideo(source.LocalPath);WallpaperMovie.IsMuted=!audio;WallpaperMovie.Volume=audio?1:0;}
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
