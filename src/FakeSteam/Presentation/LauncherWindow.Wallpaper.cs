using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private string? wallpaperOverride;
    private string? pendingVideoWallpaper;
    private string WallpaperPreferencePath => Path.Combine(settings.BaseDirectory, "wallpaper-preference.json");

    private void FrameWallpaper()
    {
        UpdateHorizonWallpaper();
        if (WallpaperPoster.Source is BitmapSource poster)
            Frame(WallpaperPoster, poster.PixelWidth, poster.PixelHeight);
        if (WallpaperScene.Source is BitmapSource scene)
            Frame(WallpaperScene, scene.PixelWidth, scene.PixelHeight);
        Frame(WallpaperMovie, WallpaperMovie.NaturalVideoWidth, WallpaperMovie.NaturalVideoHeight);

        void Frame(FrameworkElement element, int mediaWidth, int mediaHeight)
        {
            var width = WallpaperLayer.ActualWidth;
            var height = WallpaperLayer.ActualHeight;
            if (HorizonHome)
                height *= HorizonLandscape.SkyFraction;
            if (width <= 0 || height <= 0 || mediaWidth <= 0 || mediaHeight <= 0) return;
            if (HorizonHome)
            {
                var skyScale = Math.Max(width / mediaWidth, height / mediaHeight);
                element.Width = mediaWidth * skyScale;
                element.Height = mediaHeight * skyScale;
                Canvas.SetLeft(element, (width - element.Width) * .5);
                Canvas.SetTop(element, -VerticalCropOffset(element.Height - height, wallpaperPlayback.Alignment));
                return;
            }
            // Leave enough image below the frame to raise the artwork without exposing an empty strip.
            var scale = Math.Max(width / mediaWidth, height * 1.32 / mediaHeight);
            element.Width = mediaWidth * scale;
            element.Height = mediaHeight * scale;
            var overflow = element.Height - height;
            Canvas.SetLeft(element, (width - element.Width) * .5);
            Canvas.SetTop(element, -VerticalCropOffset(overflow, wallpaperPlayback.Alignment));
        }
    }

    private void SetWallpaperPoster(BitmapSource? image)
    {
        WallpaperPoster.Source = image;
        FrameWallpaper();
    }

    private string? LoadWallpaperPreference()
    {
        try
        {
            if (File.Exists(WallpaperPreferencePath))
            {
                using var preference = JsonDocument.Parse(File.ReadAllText(WallpaperPreferencePath));
                if (preference.RootElement.ValueKind == JsonValueKind.Object)
                {
                    var scene = preference.RootElement.Deserialize<LiveWallpaperSelection>();
                    if (scene is { Project.Length: > 0, Properties: not null })
                    {
                        liveWallpaper = scene;
                        return scene.Project;
                    }
                }
                else return preference.RootElement.Deserialize<string>();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { log.Write($"Could not read wallpaper preference: {ex.Message}"); }
        return null;
    }

    private void RememberWallpaper(string? path)
    {
        wallpaperOverride = path;
        if (path is null || path != liveWallpaper?.Project)
        {
            liveWallpaper = null;
            StopLiveWallpaper();
        }
        try
        {
            Directory.CreateDirectory(settings.BaseDirectory);
            var preference = liveWallpaper is { } scene ? JsonSerializer.Serialize(scene) : JsonSerializer.Serialize(path);
            File.WriteAllText(WallpaperPreferencePath + ".pending", preference);
            File.Move(WallpaperPreferencePath + ".pending", WallpaperPreferencePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Write($"Could not save wallpaper preference: {ex.Message}");
            WallpaperStatus.Text = "Wallpaper changed for this session. The preference could not be saved.";
        }
        UpdateWallpaperField();
    }

    private void UpdateWallpaperField()
    {
        UpdateHorizonWallpaper();
        WallpaperPathField.Text = pendingScene?.Title ?? pendingVideoWallpaper ?? wallpaperPlayback.VideoFolder ??
            liveWallpaper?.Title ?? wallpaperOverride ?? theme?.Wallpaper ?? "Theme default";
        WallpaperPathField.ToolTip = WallpaperPathField.Text;
        WallpaperReset.IsEnabled = wallpaperPlayback.VideoFolder is not null || wallpaperOverride is not null ||
            pendingVideoWallpaper is not null || pendingScene is not null;
    }

    private void ChangeWallpaper()
    {
        if (pendingVideoWallpaper is not null) return;
        if (pendingScene is not null || (liveWallpaper is not null && wallpaperPlayback.VideoFolder is null))
        {
            if (pendingScene is null)
            {
                StopWallpaperVideo();
                SetWallpaperPoster(ReadWallpaperImage(liveWallpaper?.Thumbnail) ?? ThemeAssets.Image(theme?.Poster, 1920));
            }
            UpdateLiveWallpaper();
            return;
        }
        StopLiveWallpaper();
        var path = FolderWallpaper()??wallpaperOverride ?? theme?.Wallpaper;
        if (path is not null && File.Exists(path))
        {
            if (IsWallpaperVideo(path))
            {
                SetWallpaperPoster(ThemeAssets.Image(theme?.Poster, 1920));
                if (settings.AnimateWallpaper || wallpaperOverride is not null || wallpaperPlayback.VideoFolder is not null)
                {
                    StartWallpaperVideo(path);
                    return;
                }
            }
            else if (ReadWallpaperImage(path) is { } image)
            {
                StopWallpaperVideo();
                SetWallpaperPoster(image);
                return;
            }
        }
        StopWallpaperVideo();
        SetWallpaperPoster(ThemeAssets.Image(theme?.Poster, 1920));
    }

    private static BitmapSource? ReadWallpaperImage(string? path)
    {
        try { return ThemeAssets.Image(path, 1920); }
        catch (FormatException) { return null; }
    }

    private static bool IsWallpaperVideo(string path) =>
        Path.GetExtension(path).Equals(".mp4", StringComparison.OrdinalIgnoreCase);

    private void StartWallpaperVideo(string path)
    {
        if (WallpaperMovie.Source?.LocalPath == path) return;
        StopWallpaperVideo();
        WallpaperMovie.Source = new Uri(path);
        ApplyWallpaperAudio();
        WallpaperMovie.Play();
    }

    private void StopWallpaperVideo()
    {
        WallpaperMovie.Visibility = Visibility.Hidden;
        if (WallpaperMovie.Source is null) return;
        WallpaperMovie.Close();
        WallpaperMovie.Source = null;
    }

    private void LoopWallpaper(object sender, RoutedEventArgs e)
    {
        if (WallpaperMovie.Source is null) return;
        WallpaperMovie.Position = TimeSpan.Zero;
        WallpaperMovie.Play();
    }

    private void WallpaperOpened(object sender, RoutedEventArgs e)
    {
        if (WallpaperMovie.Source is null) return;
        if (WallpaperMovie.NaturalVideoWidth == 0)
        {
            RejectVideoWallpaper("This file has no playable video.");
            return;
        }
        FrameWallpaper();
        if(wallpaperPlayback.RandomStart&&WallpaperMovie.Source is { } current&&ManualWallpaperVideo(current.LocalPath))SeekRandomWallpaperStart();
        ApplyWallpaperAudio();
        WallpaperMovie.Visibility = Visibility.Visible;
        log.Write($"Wallpaper opened at {WallpaperMovie.NaturalVideoWidth} × {WallpaperMovie.NaturalVideoHeight}.");
        if (pendingVideoWallpaper is not { } path) return;
        pendingVideoWallpaper = null;
        if(wallpaperPlayback.VideoFolder is not null)ClearWallpaperFolder();
        WallpaperStatus.Text = "";
        RememberWallpaper(path);
    }

    private void WallpaperFailed(object sender, ExceptionRoutedEventArgs e)
    {
        log.Write($"Wallpaper playback failed: {e.ErrorException.Message}");
        RejectVideoWallpaper("Windows could not play this video. Try an H.264 MP4.");
    }

    private void RejectVideoWallpaper(string message)
    {
        var changing = pendingVideoWallpaper is not null;
        pendingVideoWallpaper = null;
        StopWallpaperVideo();
        if (changing) ChangeWallpaper();
        WallpaperStatus.Text = message;
        UpdateWallpaperField();
    }

    private void BrowseWallpaperClicked(object sender, RoutedEventArgs e) => BrowseWallpaper();
    private void BrowseStaticWallpaperClicked(object sender, RoutedEventArgs e) => BrowseStaticWallpaper();
    private void ResetWallpaperClicked(object sender, RoutedEventArgs e) => ResetWallpaper();
    private void BrowseWallpaperEngineClicked(object sender, RoutedEventArgs e) => BrowseWallpaperEngine();

    private async void BrowseWallpaperEngine()
    {
        if (busy) return;
        busy = true;
        WallpaperStatus.Text = "Reading installed Wallpaper Engine wallpapers…";
        try
        {
            var sources = library.Libraries;
            var installed = await Task.Run(() => WallpaperEngineLibrary.Read(sources, log));
            if (closing.IsCancellationRequested) return;
            WallpaperStatus.Text = "";
            var picker = new WallpaperEnginePicker(installed, settings, log, pad) { Owner = this };
            if (picker.ShowDialog() == true)
            {
                if (picker.ResultScene is { } scene)
                {
                    StopLiveWallpaper(clearFrame: false);
                    pendingVideoWallpaper = null;
                    pendingScene = scene;
                    WallpaperStatus.Text = "Opening live scene…";
                    UpdateWallpaperField();
                    UpdateLiveWallpaper();
                }
                else if (picker.ResultPath is { } selected) ApplyPickedWallpaper(selected);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            log.Write($"Could not browse Wallpaper Engine wallpapers: {ex}");
            WallpaperStatus.Text = "The Wallpaper Engine library could not open.";
        }
        finally { busy = false; }
    }

    private void BrowseStaticWallpaper()
    {
        if (busy) return;
        var picker = new ImageFilePicker(settings, log, pad, "Choose a static wallpaper image", FilePickerKind.StaticWallpaper)
            { Owner = this, Topmost = true };
        if (picker.ShowDialog() == true && picker.ResultPath is { } path)
            ApplyPickedWallpaper(path);
    }

    private void BrowseWallpaper()
    {
        var picker=new ImageFilePicker(settings,log,pad,"Choose a wallpaper",FilePickerKind.Wallpaper){Owner=this,Topmost=true};
        if(picker.ShowDialog()==true&&picker.ResultPath is { } path){if(picker.ResultIsFolder)ApplyWallpaperFolder(path);else ApplyPickedWallpaper(path);}
    }

    private void ApplyPickedWallpaper(string file)
    {
        try
        {
            var path = ResolveWallpaperFile(file);
            if (pendingScene is not null)
            {
                pendingScene = null;
                StopLiveWallpaper(clearFrame: false);
            }
            WallpaperStatus.Text = "";
            pendingVideoWallpaper = null;
            if (IsWallpaperVideo(path))
            {
                if (WallpaperMovie.Source?.LocalPath == path && WallpaperMovie.Visibility == Visibility.Visible)
                {
                    if(wallpaperPlayback.VideoFolder is not null)ClearWallpaperFolder();
                    RememberWallpaper(path);
                    return;
                }
                pendingVideoWallpaper = path;
                WallpaperStatus.Text = "Opening video…";
                UpdateWallpaperField();
                StartWallpaperVideo(path);
                return;
            }
            if (ReadWallpaperImage(path) is not { } image)
                throw new InvalidDataException("Windows could not read this image.");
            if(wallpaperPlayback.VideoFolder is not null)ClearWallpaperFolder();
            StopWallpaperVideo();
            SetWallpaperPoster(image);
            RememberWallpaper(path);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            WallpaperStatus.Text = ex.Message;
            UpdateWallpaperField();
        }
    }

    private void ResetWallpaper()
    {
        if(wallpaperPlayback.VideoFolder is not null)ClearWallpaperFolder();
        pendingScene = null;
        pendingVideoWallpaper = null;
        WallpaperStatus.Text = "";
        RememberWallpaper(null);
        ChangeWallpaper();
    }

    private static string ResolveWallpaperFile(string file)
    {
        var path = Path.GetFullPath(file);
        if (Path.GetFileName(path).Equals("project.json", StringComparison.OrdinalIgnoreCase))
        {
            using var project = JsonDocument.Parse(File.ReadAllText(path));
            var root = project.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("file", out var media) ||
                media.ValueKind != JsonValueKind.String || media.GetString() is not { Length: > 0 } relative || !IsWallpaperVideo(relative))
                throw new InvalidDataException("Use the Wallpaper Engine picker to open a live scene.");
            path = Path.GetFullPath(relative, Path.GetDirectoryName(path)!);
        }
        if (!File.Exists(path)) throw new FileNotFoundException("The wallpaper file could not be found.");
        return path;
    }
}
