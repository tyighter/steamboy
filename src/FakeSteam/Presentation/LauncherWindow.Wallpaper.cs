using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private string? wallpaperOverride;
    private string? pendingVideoWallpaper;
    private string WallpaperPreferencePath => Path.Combine(settings.BaseDirectory, "wallpaper-preference.json");
    private Point? wallpaperPanTarget;
    private Point wallpaperPanPosition;
    private Vector wallpaperPanVelocity;
    private long wallpaperPanTick;

    private void FrameWallpaper(bool animate = true)
    {
        UpdateHorizonWallpaper();
        var expansive = ExpansiveWallpaper;
        var horizonHome = HorizonHome;
        var width = WallpaperLayer.ActualWidth;
        var height = WallpaperLayer.ActualHeight * (horizonHome ? HorizonLandscape.SkyFraction : 1);
        if (width <= 0 || height <= 0) return;

        if (expansive) MoveWallpaperPan(ExpansiveWallpaperPosition(), animate);
        else
        {
            StopWallpaperPan();
            wallpaperPanTarget = null;
        }

        var anchor = WallpaperAnchorIndex;
        var position = new Point(horizonEnabled ? .5 : (anchor % 3) / 2d, (anchor / 3) / 2d);
        if (WallpaperPoster.Source is BitmapSource poster)
            Frame(WallpaperPoster, poster.PixelWidth, poster.PixelHeight);
        if (WallpaperScene.Source is BitmapSource scene)
            Frame(WallpaperScene, scene.PixelWidth, scene.PixelHeight);
        Frame(WallpaperMovie, WallpaperMovie.NaturalVideoWidth, WallpaperMovie.NaturalVideoHeight);

        void Frame(FrameworkElement element, int mediaWidth, int mediaHeight)
        {
            if (mediaWidth <= 0 || mediaHeight <= 0) return;

            const double bleed = 1.32;
            // Overscan leaves room to pan even when the media matches the screen.
            var scale = Math.Max(width * (expansive ? bleed : 1) / mediaWidth,
                height * (horizonHome ? 1 : bleed) / mediaHeight);
            element.Width = mediaWidth * scale;
            element.Height = mediaHeight * scale;
            if (!expansive)
            {
                if (element.RenderTransform is TranslateTransform) element.ClearValue(RenderTransformProperty);
                Canvas.SetLeft(element, (width - element.Width) * position.X);
                Canvas.SetTop(element, (height - element.Height) * position.Y);
                return;
            }

            if (element.RenderTransform is not TranslateTransform)
            {
                Canvas.SetLeft(element, 0);
                Canvas.SetTop(element, 0);
                element.RenderTransform = new TranslateTransform();
            }
            ApplyWallpaperPan(element);
        }
    }

    private void ApplyWallpaperPan(FrameworkElement element)
    {
        if (element.RenderTransform is not TranslateTransform offset) return;
        offset.X = (WallpaperLayer.ActualWidth - element.Width) * wallpaperPanPosition.X;
        offset.Y = (WallpaperLayer.ActualHeight - element.Height) * wallpaperPanPosition.Y;
    }

    private void MoveWallpaperPan(Point target, bool animate)
    {
        var previous = wallpaperPanTarget;
        wallpaperPanTarget = target;
        if (xmbEnabled)
        {
            wallpaperPanPosition.Y = target.Y;
            wallpaperPanVelocity.Y = 0;
        }
        if (previous is null || !animate || !CarouselMotion.Enabled)
        {
            StopWallpaperPan();
            wallpaperPanPosition = target;
        }
        else if (wallpaperPanTick == 0 && wallpaperPanPosition != target)
        {
            wallpaperPanTick = Stopwatch.GetTimestamp();
            CompositionTarget.Rendering += RenderWallpaperPan;
        }
    }

    private void RenderWallpaperPan(object? sender, EventArgs e)
    {
        var now = Stopwatch.GetTimestamp();
        var seconds = Stopwatch.GetElapsedTime(wallpaperPanTick, now).TotalSeconds;
        wallpaperPanTick = now;
        StepWallpaperPan(seconds);
    }

    private void StepWallpaperPan(double seconds)
    {
        var target = wallpaperPanTarget!.Value;
        // Preserve velocity when navigation changes the target mid-pan.
        const double damping = 13;
        var decay = Math.Exp(-damping * seconds);
        var distance = wallpaperPanPosition - target;
        var slope = wallpaperPanVelocity + damping * distance;
        var next = target + (distance + seconds * slope) * decay;
        wallpaperPanPosition = new Point(Math.Clamp(next.X, 0, 1), Math.Clamp(next.Y, 0, 1));
        wallpaperPanVelocity = (wallpaperPanVelocity - damping * seconds * slope) * decay;
        if (next.X != wallpaperPanPosition.X) wallpaperPanVelocity.X = 0;
        if (next.Y != wallpaperPanPosition.Y) wallpaperPanVelocity.Y = 0;

        if ((wallpaperPanPosition - target).LengthSquared < .00000001 && wallpaperPanVelocity.LengthSquared < .000004)
        {
            wallpaperPanPosition = target;
            StopWallpaperPan();
        }

        ApplyWallpaperPan(WallpaperPoster);
        ApplyWallpaperPan(WallpaperScene);
        ApplyWallpaperPan(WallpaperMovie);
    }

    private void StopWallpaperPan()
    {
        if (wallpaperPanTick != 0) CompositionTarget.Rendering -= RenderWallpaperPan;
        wallpaperPanTick = 0;
        wallpaperPanVelocity = default;
    }

    private Point ExpansiveWallpaperPosition()
    {
        if (xmbEnabled)
            return new Point(Math.Clamp(xmbColumn / (double)XmbSettingsColumn, 0, 1), .5);

        var (index, count) = shelf switch
        {
            Shelf.Collections => (StandardCollectionPosition, StandardCollectionIndices.Length),
            Shelf.Members => (memberIndex, openCollection?.Games.Count ?? 0),
            _ => (recentIndex, recent.Count)
        };
        var horizontal = count > 1 ? Math.Clamp(index, 0, count - 1) / (double)(count - 1) : 0;
        return new Point(horizontal, shelf == Shelf.Recent ? .5 : upperCollections ? 0 : 1);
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

    private async Task LoadStartupWallpaper(ThemeAssets assets)
    {
        var scene = liveWallpaper;
        var folder = wallpaperPlayback.VideoFolder;
        var saved = wallpaperOverride;
        var animate = settings.AnimateWallpaper || saved is not null || folder is not null;
        var token = closing.Token;
        try
        {
            var wallpaper = await Task.Run(() =>
            {
                CrashDiagnostics.Note("Resolving the saved wallpaper and decoding its poster on a background thread.");
                string? folderVideo = null;
                string? status = null;
                if (folder is not null)
                {
                    try
                    {
                        var videos = Directory.EnumerateFiles(folder).Where(IsWallpaperVideo).ToArray();
                        folderVideo = videos.Length > 0 ? videos[Random.Shared.Next(videos.Length)] : null;
                        if (folderVideo is null) status = "The selected folder has no MP4 files.";
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        log.Write($"Startup wallpaper folder: {ex.Message}");
                        status = "The video folder is unavailable.";
                    }
                }
                token.ThrowIfCancellationRequested();
                var path = folderVideo ?? saved ?? assets.Wallpaper;
                var live = scene is not null && folder is null;
                var video = !live && animate && path is not null && IsWallpaperVideo(path) && File.Exists(path) ? path : null;
                var poster = ReadWallpaperImage(live ? scene?.Thumbnail : path is not null && !IsWallpaperVideo(path) ? path : null)
                    ?? ThemeAssets.Image(assets.Poster, 1920);
                return (Poster: poster, Video: video, FolderVideo: folderVideo, Status: status, Live: live);
            }, token);
            if (token.IsCancellationRequested || !ReferenceEquals(theme, assets) || pendingScene is not null ||
                pendingVideoWallpaper is not null || !ReferenceEquals(liveWallpaper, scene) ||
                wallpaperOverride != saved || wallpaperPlayback.VideoFolder != folder) return;
            sessionFolderVideo = wallpaper.FolderVideo;
            SetWallpaperPoster(wallpaper.Poster);
            if (wallpaper.Status is not null) WallpaperStatus.Text = wallpaper.Status;
            if (wallpaper.Live) UpdateLiveWallpaper();
            else if (wallpaper.Video is { } video) StartWallpaperVideo(video);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { log.Write($"Startup wallpaper could not be loaded: {ex}"); }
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
        UpdateWallpaperPlayback();
    }

    private void StopWallpaperVideo()
    {
        WallpaperMovie.Visibility = Visibility.Hidden;
        CarouselMotion.Fade(WallpaperMovie, 0, animate: false);
        if (WallpaperMovie.Source is null) return;
        WallpaperMovie.Close();
        WallpaperMovie.Source = null;
    }

    private void LoopWallpaper(object sender, RoutedEventArgs e)
    {
        if (WallpaperMovie.Source is null) return;
        WallpaperMovie.Position = TimeSpan.Zero;
        if (wallpaperAudioFade is not null || WallpaperPlaybackVisible && !wallpaperGameHandoff) WallpaperMovie.Play();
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
        CarouselMotion.Fade(WallpaperMovie, 1, animate: true);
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

    private bool readingWallpaperLibrary;
    private bool discardWallpaperLibraryResult;

    private void DismissWallpaperLibraryRead()
    {
        if (!readingWallpaperLibrary || discardWallpaperLibraryResult) return;
        discardWallpaperLibraryResult = true;
        WallpaperStatus.Text = "";
    }

    private async void BrowseWallpaperEngine()
    {
        if (busy || readingWallpaperLibrary || wallpaperPickerOpen) return;
        readingWallpaperLibrary = true;
        discardWallpaperLibraryResult = false;
        WallpaperStatus.Text = "Reading installed Wallpaper Engine wallpapers…";
        try
        {
            var sources = library.Libraries;
            var installed = await Task.Run(() => WallpaperEngineLibrary.Read(sources, log));
            if (discardWallpaperLibraryResult || closing.IsCancellationRequested) return;
            WallpaperStatus.Text = "";
            if (busy) return;
            var picker = new WallpaperEnginePicker(installed, settings, log, pad) { Owner = this };
            bool? selectedWallpaper;
            wallpaperPickerOpen = true;
            try { selectedWallpaper = picker.ShowDialog(); }
            finally { wallpaperPickerOpen = false; }
            log.Write("Wallpaper Engine picker closed.");
            if (selectedWallpaper == true)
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
            if (!discardWallpaperLibraryResult)
                WallpaperStatus.Text = "The Wallpaper Engine library could not open.";
        }
        finally { readingWallpaperLibrary = false; }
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
