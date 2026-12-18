using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Text.RegularExpressions;
using Microsoft.Web.WebView2.Wpf;
using FakeSteam.Windows;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private readonly GameMedia gameMedia;
    private bool homeTrailersEnabled = true;
    private int trailerDelaySeconds = 5;

    private void LoadHomeTrailerPreference()
    {
        try
        {
            var file = Path.Combine(settings.BaseDirectory, "home-trailers.json");
            if (File.Exists(file)) homeTrailersEnabled = System.Text.Json.JsonSerializer.Deserialize<bool>(File.ReadAllText(file));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        { log.Write($"Could not read home trailer preference: {ex.Message}"); }
    }

    private void ToggleHomeTrailers()
    {
        try
        {
            Directory.CreateDirectory(settings.BaseDirectory);
            var path = Path.Combine(settings.BaseDirectory, "home-trailers.json");
            File.WriteAllText(path + ".pending", System.Text.Json.JsonSerializer.Serialize(!homeTrailersEnabled));
            File.Move(path + ".pending", path, overwrite: true);
            homeTrailersEnabled = !homeTrailersEnabled;
            CancelHover();
            Render();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { log.Write($"Could not save home trailer preference: {ex.Message}"); Status.Text = "Trailer setting could not be saved."; }
    }

    private void ToggleHomeTrailersClicked(object sender, RoutedEventArgs e) => ToggleHomeTrailers();

    private void ToggleTrailerCache()
    {
        try
        {
            gameMedia.SetTrailerCacheEnabled(!gameMedia.TrailerCacheEnabled);
            if (!gameMedia.TrailerCacheEnabled) CancelMediaQueue();
            CancelTrailerPreparation();
            CancelHover();
            Render();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Write($"Could not save trailer cache preference: {ex.Message}");
            Status.Text = "Trailer cache setting could not be saved.";
            TrailerCacheButton.IsChecked = gameMedia.TrailerCacheEnabled;
        }
    }

    private void ToggleTrailerCacheClicked(object sender, RoutedEventArgs e) => ToggleTrailerCache();

    private void LoadTrailerDelay()
    {
        try
        {
            var path = Path.Combine(settings.BaseDirectory, "trailer-delay.json");
            if (File.Exists(path)) trailerDelaySeconds = Math.Clamp(
                System.Text.Json.JsonSerializer.Deserialize<int>(File.ReadAllText(path)), 1, 60);
            hoverTimer.Interval = TimeSpan.FromSeconds(trailerDelaySeconds);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        { log.Write($"Could not read trailer delay: {ex.Message}"); }
    }

    private void ChangeTrailerDelay(int step)
    {
        var next = Math.Clamp(trailerDelaySeconds + step, 1, 60);
        if (next == trailerDelaySeconds) return;
        try
        {
            Directory.CreateDirectory(settings.BaseDirectory);
            var path = Path.Combine(settings.BaseDirectory, "trailer-delay.json");
            File.WriteAllText(path + ".pending", System.Text.Json.JsonSerializer.Serialize(next));
            File.Move(path + ".pending", path, overwrite: true);
            trailerDelaySeconds = next;
            CancelHover();
            hoverTimer.Interval = TimeSpan.FromSeconds(next);
            Render();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { log.Write($"Could not save trailer delay: {ex.Message}"); Status.Text = "Trailer delay could not be saved."; }
    }

    private void LessTrailerDelay(object sender, RoutedEventArgs e) => ChangeTrailerDelay(-1);
    private void MoreTrailerDelay(object sender, RoutedEventArgs e) => ChangeTrailerDelay(1);
    private readonly DispatcherTimer hoverTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly DispatcherTimer pointerTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private (Shelf Row, string Game)? previewSelection;
    private Point lastPointer = new(double.NaN, double.NaN);
    private CancellationTokenSource? hoverRequest;
    private TaskCompletionSource? hoverPlayback;
    private MediaElement? hoverMovie;
    private (Border Frame, Rect Cover, CarouselRow Row, int Index)? homePreview;
    private CancellationTokenSource? detailsRequest;
    private CancellationTokenSource? galleryRequest;
    private Task<Uri?>? galleryDownload;
    private IReadOnlyList<MediaItem> gallery = [];
    private int galleryIndex = -1;
    private double? galleryTrailerAspect;
    private string? galleryGameKey;
    private Game? detailGame;
    private Dictionary<string,string>? mediaSelections;
    private Dictionary<string,string> MediaSelections {get{if(mediaSelections is not null)return mediaSelections;try{var path=Path.Combine(settings.BaseDirectory,"media-selections.json");return mediaSelections=File.Exists(path)?System.Text.Json.JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllText(path))??[]:[];}catch(Exception ex)when(ex is IOException or System.Text.Json.JsonException){return mediaSelections=[];}}}
    private void SaveMediaSelection(){if(galleryGameKey is null||gallery.ElementAtOrDefault(galleryIndex) is not {} item)return;MediaSelections[galleryGameKey]=item.Source.ToString();try{File.WriteAllText(Path.Combine(settings.BaseDirectory,"media-selections.json"),System.Text.Json.JsonSerializer.Serialize(MediaSelections));}catch(IOException ex){log.Write(ex.Message);}}
    private bool trailerPlaying;
    private enum DetailFocus { Play, Controller, Manage, Media, Description }
    private DetailFocus detailFocus;
    private bool mediaExpanded;
    private MediaItem? preparedTrailer;
    private CancellationTokenSource? trailerPreparation;
    private Task<Uri?>? preparedFile;
    private TaskCompletionSource? preparedWebPlayback;

    private void SetupGameMedia()
    {
        AnimatedArtwork.Watch(DetailPoster);
        AnimatedArtwork.Watch(DetailBackdrop);
        hoverTimer.Tick += (_, _) =>
        {
            hoverTimer.Stop();
            hoverPlayback?.TrySetResult();
        };
        pointerTimer.Tick += (_, _) => HidePointer();
        AddHandler(Mouse.QueryCursorEvent, new QueryCursorEventHandler((_, args) =>
        {
            if (!ForceCursor || Cursor != Cursors.None) return;
            args.Cursor = Cursors.None;
            args.Handled = true;
        }), handledEventsToo: true);
        PreviewMouseMove += (_, e) =>
        {
            var screen = System.Windows.Forms.Cursor.Position;
            var position = new Point(screen.X,screen.Y);
            if (position == lastPointer) return;
            lastPointer = position;
            ForceCursor = false;
            Cursor = null;
            Mouse.UpdateCursor();
            pointerTimer.Stop();
            pointerTimer.Start();
        };
        HidePointer();
        GalleryMovie.MediaOpened += (_, _) =>
        {
            if (!trailerPlaying) return;
            if(galleryGameKey is {} key)gameMedia.ClearMediaFailure(key);
            GalleryMovie.Visibility = Visibility.Visible;
            if (GalleryMovie.NaturalVideoWidth > 0 && GalleryMovie.NaturalVideoHeight > 0)
            {
                galleryTrailerAspect = (double)GalleryMovie.NaturalVideoWidth / GalleryMovie.NaturalVideoHeight;
                SizeMediaViewer(animate: false);
            }
            MediaCaption.Text = gallery[galleryIndex].Title;
        };
        GalleryMovie.MediaEnded += (_, _) => StopGalleryMovie();
        GalleryMovie.MediaFailed += (_, e) =>
        {
            if (!trailerPlaying) return;
            if(galleryGameKey is {} key)gameMedia.RecordMediaFailure(key,e.ErrorException.Message,GalleryMovie.Source);
            log.Write($"Trailer could not play: {e.ErrorException.Message}");
            StopGalleryMovie();
            MediaCaption.Text = "Trailer could not play.";
            DetailStatus.Text = "This file could not play. An H.264 MP4 works with the launcher.";
        };
        DetailsHero.SizeChanged += (_, change) => SizeDetailLayout(change.NewSize);
        DetailsPanel.SizeChanged += (_, change) => SizeDetailsGamesFrame(change.NewSize);
        TitleBlock.SizeChanged += (_, _) =>
        {
            if (detailsWeb is { Player: Microsoft.Web.WebView2.Wpf.WebView2 }) SizeMediaViewer(animate: false);
        };
        GalleryStageHost.SizeChanged += (_, _) => SizeGalleryStage();
        GallerySlot.SizeChanged += (_, _) => SizeMediaViewer(animate: false);
        GallerySlot.LayoutUpdated += (_, _) =>
        {
            if (bladesEnabled && !desktopMode && detailsOpen && !mediaExpanded && GallerySlot.IsVisible)
                PositionBladeGallery();
        };
        DetailsBody.SizeChanged += (_, _) => SizeMediaViewer(animate: false);
        DetailPoster.SizeChanged += (_, _) => SetDetailPosterCorners();
        DetailCaseHost.IsVisibleChanged += (_, _) => FitDetailCase();
        SizeChanged += (_, _) => { if (CoverTransitionActive) ClearCoverTransition(completed: true); };
        var posterSource = System.ComponentModel.DependencyPropertyDescriptor.FromProperty(Image.SourceProperty, typeof(Image));
        EventHandler refreshCase = (_, _) => UpdateDetailCase();
        posterSource.AddValueChanged(DetailPoster, refreshCase);
        Closed += (_, _) => posterSource.RemoveValueChanged(DetailPoster, refreshCase);
    }

    private void SizeDetailLayout(Size size)
    {
        var (width, height) = (size.Width, size.Height);
        if (width < 1 || height < 1) return;

        if (bladesEnabled && !desktopMode)
        {
            if (double.IsFinite(DetailsBody.Width)) width = Math.Min(width, DetailsBody.Width);
            var contentHeight = Math.Max(1, height - DetailHeaderRow.Height.Value);
            var scale = Math.Clamp(Math.Min(width / 1450, contentHeight / 550), .42, 1.5);
            var gap = Math.Round(22 * scale);
            var left = Math.Floor(width * .52);
            var controls = Math.Round(74 * scale);
            var cardHeight = Math.Max(1, contentHeight - gap * 2 - controls);
            var cover = Math.Max(1, Math.Floor(Math.Min(left * .4, (cardHeight - gap * 2) / 1.5)));
            var inset = new Thickness(0, gap, 0, controls + gap);
            BladeGameCard.Margin = inset;
            SetDetail(DetailArtwork, MarginProperty, inset);
            DetailPoster.Width = cover;
            DetailPoster.Height = Math.Round(cover * 1.5);
            DetailPoster.Margin = new Thickness(0);
            DetailPosterColumn.Width = new GridLength(cover + gap * 2);
            DetailInformationColumn.Width = new GridLength(1, GridUnitType.Star);
            DetailSpacerColumn.Width = new GridLength(gap);
            DetailsMediaColumn.Width = new GridLength(width - left - gap);
            var informationWidth = Math.Max(1, left - cover - gap * 3);
            SetDetail(DetailInformation, MarginProperty, new Thickness(0, gap * 2, gap, controls + gap * 2));
            DetailInformation.MaxHeight = contentHeight;
            DetailLogo.MaxHeight = cardHeight * .67;
            DetailLogo.MaxWidth = informationWidth;
            DetailBladeMetadata.MaxWidth = DetailBladeMetadataGlass.MaxWidth = informationWidth;
            DetailMetadataFit.MaxHeight = Math.Max(1, cardHeight * .27);
            SetDetail(DetailActionCluster, HeightProperty, controls - 10);
            DetailActionCluster.MaxWidth = left;
            DetailActionCluster.MaxHeight = controls;
            MediaGallery.Margin = new Thickness(0, gap, 0, 0);
            MediaGallery.Height = Math.Max(1, contentHeight - gap);
            SetDetail(DetailFilmstrip, LayoutTransformProperty, new ScaleTransform(scale, scale));
            DetailGalleryPreviewRow.Height = new GridLength(1, GridUnitType.Star);
            DetailTitleText.MaxWidth = Math.Max(1, width - 40);
            DetailTitleFit.MaxHeight = Math.Max(1, DetailHeaderRow.Height.Value - 10);

            BladeSummary.Margin = new Thickness(0, gap, 0, 0);
            DetailActivity.Width = Math.Min(width * .28, 368 * scale);
            DetailActivity.Margin = new Thickness(2, gap + 2, 0, 2);
            SetDetail(DetailActivity, Border.PaddingProperty, new Thickness(gap, gap * .7, gap, gap * .7));
            SetDetail(DescriptionOutline, Border.PaddingProperty, new Thickness(gap, gap * .55, gap, gap * .55));
            DescriptionOutline.Margin = new Thickness(DetailActivity.Width + 5, gap + 2, 2, 2);
            DetailsTitle.FontSize = Math.Clamp(width * .027, 22, 48);
            Credits.FontSize = DetailsSubtitle.FontSize = Math.Clamp(width * .015, 15, 24);
            GameFacts.FontSize = Math.Clamp(width * .013, 14, 20);
            FullDescription.FontSize = Math.Clamp(width * .015, 15, 25);
        }
        else if (!desktopMode && (switchEnabled || horizonEnabled || xmbEnabled))
        {
            SizeConsoleDetails(width, height);
        }
        else
        {
            DetailHeaderRow.Height = new GridLength(0);
            GameFacts.FontSize = 17;
            DetailPosterColumn.Width = DetailInformationColumn.Width = GridLength.Auto;
            DetailSpacerColumn.Width = new GridLength(1, GridUnitType.Star);
            MediaGallery.Height = double.NaN;
            MediaGallery.Margin = new Thickness(10, 0, 0, 0);
            DetailGalleryPreviewRow.Height = new GridLength(1, GridUnitType.Star);
            DetailPoster.Margin = new Thickness(0);
            DetailInformation.MaxHeight = height;
            DetailsMediaColumn.Width = new GridLength(width * .42);
            DetailPoster.Width = Math.Max(30, Math.Floor(Math.Min(width * (desktopMode ? .15 : .20), height / 1.5)));
            DetailPoster.Height = DetailPoster.Width * 1.5;
            var textAndPlayWidth = Math.Max(1, width * .58 - DetailPoster.Width - (desktopMode ? 16 : 41));
            // Fix the text width independently so a larger Play tile cannot cause more wrapping.
            var playLimit = Math.Min(height * .49, textAndPlayWidth * (desktopMode ? 1 : .46));
            DetailActionCluster.MaxWidth = !desktopMode && ThemeIndex == 0 ? textAndPlayWidth : playLimit;
            DetailActionCluster.MaxHeight = !desktopMode && ThemeIndex == 0 ? Math.Min(playLimit, textAndPlayWidth / 4.6) : playLimit;
            DetailTitleText.MaxWidth = Math.Max(1, textAndPlayWidth - 20);
            DetailTitleFit.MaxHeight = Math.Max(1, height - Math.Min(DetailActionCluster.Height, playLimit) - 28);
            DetailLogo.MaxWidth = Math.Max(0, Math.Min(width * .27, width * .58 - DetailPoster.Width - 44));
            DetailLogo.MaxHeight = Math.Max(0, Math.Min(height * .45, height - playLimit - 24));
            DetailsTitle.FontSize = Math.Clamp(Math.Min(width * .030, height * .15), 20, 60);
            Credits.FontSize = DetailsSubtitle.FontSize = Math.Clamp(width * .016, 13, 30);
            FullDescription.FontSize = Math.Clamp(width * .018, 16, 32);
        }
        if (SeparateActivity && !bladesEnabled)
        {
            var top = horizonEnabled ? 8 : 24;
            var gap = horizonEnabled ? 8 : 22;
            DetailActivity.Width = DetailPoster.Width;
            DetailActivity.Margin = new Thickness(0, top, 0, 8);
            DescriptionOutline.Margin = new Thickness(DetailPoster.Width + gap, top, 0, 8);
            if (ThemeIndex == 0)
            {
                DetailsTitle.FontSize = Math.Clamp(Math.Min(width * .026, height * .12), 20, 52);
                FullDescription.FontSize = Math.Clamp(width * .015, 16, 29);
            }
        }
        if (!desktopMode && !adventureEnabled)
        {
            var promptSize = Math.Clamp(width / 90, 14, 20);
            var prompts = bladesEnabled && bladeDetailPrompts != null
                ? bladeDetailPrompts.Buttons : DetailPrompts.Children.OfType<Button>();
            foreach (var prompt in prompts)
                SetDetail(prompt, Control.FontSizeProperty, bladesEnabled ? 20d : promptSize);
            DetailMediaArtwork.Margin = MediaGallery.Margin;
            DetailMediaArtwork.Height = MediaGallery.Height;
            DetailMediaArtwork.VerticalAlignment = MediaGallery.VerticalAlignment;
        }
        FullDescription.LineHeight = FullDescription.FontSize * 1.35;
    }

    private void HidePointer()
    {
        pointerTimer.Stop();
        var screen = System.Windows.Forms.Cursor.Position;
        lastPointer = new Point(screen.X,screen.Y);
        if (desktopMode)
        {
            ForceCursor = false;
            Cursor = null;
            return;
        }
        PointerToolTips.HidePointer(this);
    }

    private async void OpenGameDetails()
    {
        if (CoverTransitionActive || Selected is not { } game) return;
        using var detailTiming=performance.Measure("Details media "+ThemeName);
        var waitForPreview = !desktopMode && homePreview is not null && CarouselMotion.Enabled && IsActive && HomeScroll.IsVisible;
        CancelHover();
        if (waitForPreview)
        {
            await Task.Delay(PreviewCloseMilliseconds);
            if (closing.IsCancellationRequested || busy || settingsOpen || detailsOpen || managementOpen || matchRequest is not null || Selected?.Key != game.Key) return;
        }
        var from = CarouselMotion.Enabled && !detailsOpen && !statusMedia ? CaptureHomeCover(game) : null;
        CloseDetails();
        detailsOpen = true;detailGame=game;galleryGameKey=game.Key;
        ApplyDetailsAppearance();
        DetailsScroll.ScrollToTop();
        MediaThumbnails.ScrollToLeftEnd();
        MediaStatus.Text = "Loading screenshots and trailers…";
        MediaStatus.Visibility = Visibility.Visible;
        DetailStatus.Text = "";
        if (desktopMode || !adventureEnabled) ApplyDetailsMetadata(game, DisplayMetadata(game));
        DetailPoster.Source = theme?.BoxImage(theme.CoverArt(game), 450);
        UpdateDetailCase();
        SetDetailPosterCorners();
        DetailLogo.Source = theme?.BoxImage(theme.SteamArt(game, SteamArtworkSlot.Logo), 900);
        GalleryImage.Source = null;
        var backdrop = theme?.SteamArt(game, SteamArtworkSlot.Hero);
        if (desktopMode || !adventureEnabled) backdrop ??= theme?.SteamArt(game, SteamArtworkSlot.Wide);
        DetailBackdrop.Source = theme?.BoxImage(backdrop, 1800);
        MediaGallery.Visibility = Visibility.Hidden;
        GalleryFrame.Visibility = Visibility.Hidden;
        SetDetailFocus(DetailFocus.Play);
        TrailerButton.Visibility = Visibility.Collapsed;
        MediaCaption.Text = "";
        Render(true);
        RestoreDetailsInput();
        if (!desktopMode && CarouselMotion.Enabled)
            DetailsPanel.BeginAnimation(OpacityProperty, new DoubleAnimation(.7, 1, TimeSpan.FromMilliseconds(190)) {
                EasingFunction = CarouselMotion.Ease, FillBehavior = FillBehavior.Stop
            });
        UpdateRunningArtwork();
        if (from is { } start && !statusMedia)
        {
            UpdateLayout();
            if (CaptureCover(DetailArtworkElement, DetailArtworkBounds(DetailCoverTransition)) is { } end &&
                !await AnimateCover(start, end)) return;
        }
        if (detailsOpen && detailGame?.Key == game.Key && !closing.IsCancellationRequested)
        {
            UpdateRunningArtwork();
        _ = LoadDetailLauncher(game);
        await LoadDetailsMedia(game, autoplay: !desktopMode);
        }
    }

    private async Task LoadDetailsMedia(Game game, Uri? preferredMedia = null, bool autoplay = true)
    {
        var request = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
        detailsRequest = request;
        var token = request.Token;
        try
        {
            var media = await gameMedia.Read(game, library.UserDirectory, theme?.MediaIdentity(game).SteamId, token);
            if (token.IsCancellationRequested) return;
            ApplyDetailsMetadata(game, DisplayMetadata(game));
            gallery = media.Items;
            MediaStatus.Text = gallery.Count == 0 ? "No screenshots or trailers available." : "";
            MediaStatus.Visibility = gallery.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateMediaArtwork();
            if (DetailStatus.Text.Length == 0 && (!desktopMode || gallery.Count > 0) && !gallery.Any(item => item.IsTrailer))
                DetailStatus.Text = "No trailer listed for this game.";
            for (var i = 0; i < gallery.Count; i++) AddThumbnail(i);
            if (gallery.Count > 0)
            {
                MediaGallery.Visibility = GalleryFrame.Visibility = Visibility.Visible;
                SizeMediaViewer(animate: false);
                if (autoplay) PrepareDetailsTrailer(token);
                var preferred = preferredMedia?.ToString() ?? MediaSelections.GetValueOrDefault(game.Key);
                var remembered = media.Items.ToList().FindIndex(item => item.Source.ToString() == preferred);
                SelectGalleryMedia(Math.Max(0, remembered), revealThumbnail: false, autoplay);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Net.Http.HttpRequestException)
        {
            if (token.IsCancellationRequested) return;
            log.Write($"Could not load details media for {game.Key}: {ex.Message}");
            MediaStatus.Text = "Screenshots and trailers could not be loaded.";
            UpdateMediaArtwork();
        }
    }

    private void ApplyDetailsMetadata(Game game, GameMetadata? metadata)
    {
        DetailsTitle.Text = MatchedTitle(game);
        var year = Regex.Match(metadata?.ReleaseDate ?? "", @"\b(?:18|19|20)\d{2}\b").Value;
        var studio = metadata?.Developer ?? metadata?.Publisher;
        Credits.Inlines.Clear();
        var themed = !desktopMode && !adventureEnabled;
        if (year.Length > 0) Credits.Inlines.Add(new System.Windows.Documents.Run(year) { FontWeight = FontWeights.Bold });
        if (!string.IsNullOrWhiteSpace(studio))
            Credits.Inlines.Add(new System.Windows.Documents.Run((year.Length == 0 ? "" : themed ? "  ·  " : "  ") + studio)
                { FontStyle = themed ? FontStyles.Normal : FontStyles.Italic });
        Credits.Visibility = Credits.Inlines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        DetailsSubtitle.Text = string.Join("  ·  ", (metadata?.Platform ?? "").Split([';', '|', ','],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(3));
        DetailsSubtitle.Visibility = themed && DetailsSubtitle.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        FullDescription.Text = metadata?.Description ?? "";
        FullDescription.Visibility = FullDescription.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AddThumbnail(int index)
    {
        var item = gallery[index];
        var frame = new Grid { Width = 122, Height = 68, Background = Brushes.Black, ClipToBounds = true };
        var thumbnail = new Image { Stretch = Stretch.UniformToFill };
        frame.Children.Add(thumbnail);
        if (item.IsTrailer)
            frame.Children.Add(new TextBlock {
                Text = "▶", Foreground = Brushes.White, FontSize = 26, Background = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)),
                Padding = new Thickness(9, 2, 9, 3), HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            });
        var button = new Button { Content = frame, Padding = new Thickness(1), Margin = new Thickness(6, 0, 0, 4),
            BorderThickness = new Thickness(3), Focusable = false, ToolTip = item.Title };
        if (!desktopMode && !adventureEnabled)
        {
            button.Template = (ControlTemplate)FindResource("DetailThumbnail");
            button.Background = Brushes.Transparent;
        }
        System.Windows.Automation.AutomationProperties.SetName(button, item.Title);
        button.Click += (_, _) =>
        {
            SetDetailFocus(DetailFocus.Media);
            if (index == galleryIndex && item.IsTrailer && !trailerPlaying)
                _ = StartSelectedTrailer(allowBrowser: false);
            else ShowMedia(index, true);
        };
        MediaStrip.Children.Add(button);
        if (detailsRequest is { } request) _ = LoadThumbnail(item, button, thumbnail, request.Token);
    }

    private void ShowMedia(int index, bool revealThumbnail = false) => SelectGalleryMedia(index, revealThumbnail, autoplay: true);

    private void SelectGalleryMedia(int index, bool revealThumbnail, bool autoplay)
    {
        if (index < 0 || index >= gallery.Count) return;
        if (index == galleryIndex)
        {
            if (!gallery[index].IsTrailer && GalleryImage.Source is null && galleryImageRequest is null)
                LoadSelectedGalleryImage(gallery[index]);
            return;
        }
        StopGalleryMovie();
        galleryLinkFallback = false;
        galleryTrailerAspect = null;
        galleryIndex = index;
        var item = gallery[index];
        MediaCaption.Text = $"{index + 1} / {gallery.Count}   {item.Title}";
        LoadSelectedGalleryImage(item);
        var youtube = item.External ? YouTubeId(item.Source) : null;
        if (item is { IsTrailer: true, External: true } && (youtube is null || blockedYouTube.Contains(youtube)) &&
            gameMedia.SavedTrailer(item) is null) OfferBrowser();
        else if (item.IsTrailer && !autoplay)
        {
            TrailerButton.Content = "Play trailer";
            TrailerButton.Visibility = Visibility.Visible;
        }
        else TrailerButton.Visibility = Visibility.Collapsed;
        if (MediaStrip.Children[index] is Button active)
        {
            if (revealThumbnail)
            {
                var offset = active.TranslatePoint(new Point(), MediaStrip).X;
                if (offset < MediaThumbnails.HorizontalOffset) MediaThumbnails.ScrollToHorizontalOffset(offset);
                else if (offset + active.ActualWidth > MediaThumbnails.HorizontalOffset + MediaThumbnails.ViewportWidth)
                    MediaThumbnails.ScrollToHorizontalOffset(offset + active.ActualWidth - MediaThumbnails.ViewportWidth);
            }
        }
        UpdateDetailFocus();
        if (item.IsTrailer && autoplay) _ = StartSelectedTrailer(allowBrowser: false);
    }

    private async void TrailerClicked(object sender, RoutedEventArgs e)
        => await StartSelectedTrailer(allowBrowser: true);

    private async Task StartSelectedTrailer(bool allowBrowser)
    {
        if (gameSearch is not null || detailsReturning || settingsOpen || managementWorking || matchRequest is not null) return;
        if (gallery.ElementAtOrDefault(galleryIndex) is not { IsTrailer: true } item) return;
        var youtube = item.External ? YouTubeId(item.Source) : null;
        var saved = gameMedia.SavedTrailer(item);
        if (saved is null && item.External && (youtube is null || galleryLinkFallback && allowBrowser))
        {
            if (!allowBrowser) return;
            try
            {
                using var browser = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(item.Source.AbsoluteUri)
                    { UseShellExecute = true });
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            { MediaCaption.Text = "Video link could not open."; log.Write(ex.Message); }
            return;
        }
        if (trailerPlaying) return;
        if (preparedTrailer != item) CancelTrailerPreparation();
        var request = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
        galleryRequest = request;
        var token = request.Token;
        trailerPlaying = true;
        TrailerButton.Content = "Stop trailer";
        MediaCaption.Text = "Loading trailer…";
        if (saved is not null)
        {
            CancelTrailerPreparation();
            PlayGalleryFile(saved);
            return;
        }
        if (youtube is not null)
        {
            galleryDownload = gameMedia.Playable(item, token);
            if (blockedYouTube.Contains(youtube))
            {
                await RecoverGalleryVideo();
                return;
            }
            if (preparedWebPlayback is { } gate && detailsWeb is not null)
            {
                gate.TrySetResult();
                return;
            }
            CancelTrailerPreparation();
            await ShowYouTube(youtube, false, token);
            return;
        }
        Uri? source;
        try
        {
            source = preparedFile is { } download ? await download.WaitAsync(token) : await gameMedia.Playable(item, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        if (token.IsCancellationRequested) return;
        if (source is null)
        {
            StopGalleryMovie();
            MediaCaption.Text = "Trailer is unavailable.";
            return;
        }
        PlayGalleryFile(source);
    }

    private void PlayGalleryFile(Uri source)
    {
        galleryLinkFallback = false;
        TrailerButton.Visibility = Visibility.Collapsed;
        GalleryMovie.Source = source;
        GalleryMovie.Play();
    }

    private void OfferBrowser()
    {
        galleryLinkFallback = true;
        TrailerButton.Visibility = Visibility.Visible;
        TrailerButton.Content = "Open in browser";
    }

    private async Task RecoverGalleryVideo()
    {
        var request = galleryRequest;
        if (request is null || galleryDownload is not { } pending) return;
        var token = request.Token;
        CloseWebPlayer(ref detailsWeb, GalleryStage);
        OfferBrowser();
        MediaCaption.Text = "Looking for a local copy…";
        var saved = await pending;
        if (token.IsCancellationRequested) return;
        if (saved is not null) PlayGalleryFile(saved);
        else
        {
            StopGalleryMovie();
            OfferBrowser();
            MediaCaption.Text = "Video unavailable in the launcher.";
        }
    }

    private void PrepareDetailsTrailer(CancellationToken token)
    {
        if (managementWorking) return;
        var item = gallery.FirstOrDefault(item => item.IsTrailer && (!item.External ||
            YouTubeId(item.Source) is { } id && !blockedYouTube.Contains(id)));
        if (item is null) return;
        if (gameMedia.SavedTrailer(item) is not null) return;
        preparedTrailer = item;
        trailerPreparation = CancellationTokenSource.CreateLinkedTokenSource(token);
        var preparationToken = trailerPreparation.Token;
        if (item.External && YouTubeId(item.Source) is { } youtube)
        {
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            preparedWebPlayback = gate;
            _ = ShowYouTube(youtube, false, preparationToken, gate.Task);
        }
        else preparedFile = gameMedia.Playable(item, preparationToken);
    }

    private void CancelTrailerPreparation()
    {
        Cancel(ref trailerPreparation);
        if (preparedWebPlayback is not null) CloseWebPlayer(ref detailsWeb, GalleryStage);
        preparedTrailer = null;
        preparedFile = null;
        preparedWebPlayback = null;
    }

    private void StopGalleryMovie()
    {
        Cancel(ref galleryRequest);
        galleryDownload = null;
        if (!trailerPlaying) return;
        trailerPlaying = false;
        CancelTrailerPreparation();
        CloseWebPlayer(ref detailsWeb, GalleryStage);
        GalleryMovie.Close();
        GalleryMovie.Source = null;
        GalleryMovie.Visibility = Visibility.Collapsed;
        TrailerButton.Content = "Play trailer";
        if (gallery.ElementAtOrDefault(galleryIndex) is { } item)
            MediaCaption.Text = $"{galleryIndex + 1} / {gallery.Count}   {item.Title}";
    }

    private void CloseDetails()
    {
        ClearCoverTransition();
        CancelDetailsReturn();if(statusMedia)ClearLaunchPresentation();
        CloseManagement();
        if (!detailsOpen) return;
        CloseMatchPicker(resumeTrailer: false);
        ClearDetailLauncher();
        SaveMediaSelection();galleryGameKey=null;
        detailsOpen = false;detailGame=null;toolGame=null;
        SetMediaExpanded(false, animate: false);
        ClearDetailsMedia();
        DetailPoster.Source = DetailBackdrop.Source = DetailLogo.Source = null;
        UpdateDetailCase();
    }

    private void RestoreDetailsInput()
    {
        if (gameSearch is not null || desktopMode || !detailsOpen || settingsOpen || managementOpen || matchRequest is not null || screenshotReview is not null ||
            !IsActive || !DetailsPanel.IsVisible || !DetailsPanel.IsEnabled || DetailsPanel.IsKeyboardFocusWithin) return;
        DetailsPanel.Focus();
    }

    private void ClearDetailsMedia()
    {
        Cancel(ref detailsRequest);
        Cancel(ref galleryImageRequest);
        StopGalleryMovie();
        CancelTrailerPreparation();
        gallery = [];
        galleryIndex = -1;
        GalleryFallback.Visibility = DetailMediaArtwork.Visibility = Visibility.Collapsed;
        DetailFallbackArt.Source = null;
        GalleryImage.Source = null;
        MediaStrip.Children.Clear();
    }

    private bool NavigateDetails(PadAction action)
    {
        if (!mediaExpanded && action == PadAction.AddTrailer && detailLauncher is not null)
        {
            _ = OpenDetailLauncher();
            return true;
        }
        if (action == PadAction.Details)
        {
            ToggleScreenshotter();
            return true;
        }
        if (action == PadAction.ContextShortcut)
        {
            _ = OpenMatchPicker();
            return true;
        }
        if (mediaExpanded)
        {
            switch (action)
            {
                case PadAction.Exit: SetMediaExpanded(false); return true;
                case PadAction.Previous: MoveGallery(-1); return true;
                case PadAction.Next: MoveGallery(1); return true;
                case PadAction.Play:
                    if (!trailerPlaying || galleryLinkFallback) _ = StartSelectedTrailer(allowBrowser: galleryLinkFallback);
                    return true;
                case PadAction.Up:
                case PadAction.Down:
                    return true;
            }
        }
        switch (action)
        {
            case PadAction.Play:
                if (detailFocus == DetailFocus.Play) _ = Play();
                else if (detailFocus == DetailFocus.Controller) _ = OpenSteamControllerSettings();
                else if(detailFocus==DetailFocus.Manage)OpenManagement();
                else if (detailFocus == DetailFocus.Media) SetMediaExpanded(true);
                return true;
            case PadAction.Next:
                if(detailFocus==DetailFocus.Play)SetDetailFocus(DetailFocus.Controller);
                else if (detailFocus == DetailFocus.Controller) SetDetailFocus(DetailFocus.Manage);
                else if(detailFocus==DetailFocus.Manage&&AdjacentGalleryIndex(-1,1)>=0)SetDetailFocus(DetailFocus.Media);
                else if (detailFocus == DetailFocus.Media) MoveGallery(1);
                return true;
            case PadAction.Previous:
                if (detailFocus == DetailFocus.Controller) SetDetailFocus(DetailFocus.Play);
                else if(detailFocus==DetailFocus.Manage)SetDetailFocus(DetailFocus.Controller);
                else if (detailFocus == DetailFocus.Media)
                {
                    if (AdjacentGalleryIndex(galleryIndex,-1)>=0) MoveGallery(-1);
                    else SetDetailFocus(DetailFocus.Manage);
                }
                return true;
            case PadAction.Down:
                if (detailFocus == DetailFocus.Description)
                    DetailsScroll.ScrollToVerticalOffset(DetailsScroll.VerticalOffset + 64);
                else if (FullDescription.Text.Length > 0) SetDetailFocus(DetailFocus.Description);
                return true;
            case PadAction.Up:
                if(detailFocus==DetailFocus.Manage)SetDetailFocus(DetailFocus.Play);
                else if (detailFocus == DetailFocus.Description && DetailsScroll.VerticalOffset > .5)
                    DetailsScroll.ScrollToVerticalOffset(Math.Max(0, DetailsScroll.VerticalOffset - 64));
                else SetDetailFocus(DetailFocus.Play);
                return true;
            default:
                return false;
        }
    }

    private void DescriptionClicked(object sender, MouseButtonEventArgs e) => SetDetailFocus(DetailFocus.Description);

    private void ResumeDetailTrailer()
    {
        if (!desktopMode && !galleryLinkFallback) _ = StartSelectedTrailer(allowBrowser: false);
    }

    private async Task ChooseTrailer(Game game)
    {
        var year = Regex.Match(DisplayMetadata(game)?.ReleaseDate ?? "", @"\b(?:18|19|20)\d{2}\b").Value;
        var query = string.Join(" ", new[] { MatchedTitle(game), year, "trailer" }.Where(part => part.Length > 0));
        var picker = new ControllerSheet(this, "Choose trailer", ThemeIndex);
        var searchTerm = new TextBlock { Text = query, FontSize = 18, Foreground = picker.Palette.Muted, TextWrapping = TextWrapping.Wrap };
        var thumbnail = new Image { Stretch = Stretch.Uniform };
        var previewPane = new Grid { Background = picker.Palette.Inset, ClipToBounds = true };
        previewPane.Children.Add(thumbnail);
        var top = new DockPanel { Margin = new Thickness(0, 4, 0, 12) };
        searchTerm.Margin = new Thickness(0, 0, 0, 8);
        DockPanel.SetDock(searchTerm, Dock.Top);
        top.Children.Add(searchTerm);
        top.Children.Add(previewPane);
        picker.SetPreview(top, Math.Min(490, picker.Height * .55));
        ScrollViewer.SetHorizontalScrollBarVisibility(picker.Rows, ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(picker.Rows, ScrollBarVisibility.Auto);
        ScrollViewer.SetCanContentScroll(picker.Rows, false);
        picker.Rows.ItemTemplate = TrailerResultTemplate(picker.Palette.Muted);
        picker.PromptButtons["LB"].Visibility = picker.PromptButtons["RB"].Visibility = Visibility.Collapsed;
        var preview = picker.PromptButtons["X"];
        preview.ClearValue(VisibilityProperty);
        preview.Content = "Preview video";
        preview.IsEnabled = false;
        var openInBrowser = picker.PromptButtons["Y"];
        openInBrowser.ClearValue(VisibilityProperty);
        openInBrowser.Content = "Open in browser";
        openInBrowser.IsEnabled = false;
        var retry = picker.PromptButtons["Menu"];
        retry.ClearValue(VisibilityProperty);
        retry.Visibility = Visibility.Collapsed;
        picker.PromptButtons["A"].Content = "Use trailer";
        picker.PromptButtons["A"].IsEnabled = false;
        GameMedia.TrailerResult[] results = [];
        MediaItem? selected = null;
        CancellationTokenSource? previewLoad = null;
        CancellationTokenSource? playback = null;
        Action? releasePlayer = null;

        void StopPreview()
        {
            if (playback is null) return;
            playback.Cancel();
            playback.Dispose();
            playback = null;
            releasePlayer?.Invoke();
            releasePlayer = null;
            preview.Content = "Preview video";
            picker.Status.Text = "";
        }

        async Task PreviewVideo()
        {
            if (playback is not null) { StopPreview(); return; }
            if (picker.Working || results.ElementAtOrDefault(picker.Rows.SelectedIndex) is not { Video: var video }) return;
            playback = CancellationTokenSource.CreateLinkedTokenSource(picker.Lifetime.Token);
            var token = playback.Token;
            preview.Content = "Stop preview";
            picker.Status.Text = "Starting video preview…";

            try
            {
                var browser = new WebView2CompositionControl { Focusable = false };
                var host = new Border { Child = browser, Opacity = 0 };
                previewPane.Children.Add(host);
                releasePlayer = () => { previewPane.Children.Remove(host); browser.Dispose(); };
                string? previewError = null;
                var loaded = await OpenYouTubePreview(browser, video.Source, token, code =>
                {
                    log.Write($"YouTube trailer picker error {code} for {YouTubeId(video.Source)}.");
                    previewError = code is "101" or "150" ? "The uploader has disabled embedded playback for this trailer."
                        : $"YouTube could not play this trailer in the picker (error {code}).";
                    picker.Status.Text = previewError;
                });
                if (token.IsCancellationRequested) return;
                if (loaded)
                {
                    host.Opacity = 1;
                    picker.Status.Text = previewError ?? "";
                    return;
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                or NotSupportedException or System.Runtime.InteropServices.COMException or DllNotFoundException or TimeoutException)
            {
                log.Write($"Could not open YouTube preview for {video.Title}: {ex.Message}");
            }

            if (token.IsCancellationRequested) return;
            StopPreview();
            picker.Status.Text = "The YouTube player could not load. Try another result.";
        }

        void OpenTrailerInBrowser()
        {
            if (results.ElementAtOrDefault(picker.Rows.SelectedIndex) is not { Video: var video }) return;
            StopPreview();
            try
            {
                using var browser = System.Diagnostics.Process.Start(
                    new System.Diagnostics.ProcessStartInfo(video.Source.AbsoluteUri) { UseShellExecute = true });
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                log.Write($"Could not open trailer in browser: {ex.Message}");
                picker.Status.Text = "Could not open your default browser.";
            }
        }

        picker.Rows.SelectionChanged += async (_, _) =>
        {
            StopPreview();
            previewLoad?.Cancel();
            thumbnail.Source = null;
            openInBrowser.IsEnabled = preview.IsEnabled = picker.PromptButtons["A"].IsEnabled = picker.Rows.SelectedIndex >= 0;
            if (results.ElementAtOrDefault(picker.Rows.SelectedIndex) is not { } result) return;
            using var load = CancellationTokenSource.CreateLinkedTokenSource(picker.Lifetime.Token);
            previewLoad = load;
            try
            {
                var image = await gameMedia.GalleryImage(result.Video, thumbnail: false, load.Token);
                if (!load.IsCancellationRequested) thumbnail.Source = image;
            }
            catch (OperationCanceledException) when (load.IsCancellationRequested) { }
            finally { if (ReferenceEquals(previewLoad, load)) previewLoad = null; }
        };

        async Task Search()
        {
            if (picker.Working) return;
            picker.Working = true;
            picker.ShowActivity(true);
            retry.Visibility = Visibility.Collapsed;
            picker.Status.Text = "Searching YouTube…";
            var token = picker.Lifetime.Token;
            try
            {
                results = await gameMedia.SearchYouTubeTrailers(query, token);
                if (token.IsCancellationRequested) return;
                picker.Rows.ItemsSource = results;
                picker.Rows.SelectedIndex = results.Length > 0 ? 0 : -1;
                picker.Status.Text = results.Length == 0 ? "No trailers found on YouTube." : "";
                if (results.Length == 0) retry.Visibility = Visibility.Visible;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or TimeoutException
                or System.ComponentModel.Win32Exception or System.Text.Json.JsonException or System.Net.Http.HttpRequestException)
            {
                if (token.IsCancellationRequested) return;
                log.Write($"Trailer search for {game.Key}: {ex.Message}");
                picker.Status.Text = "Could not search YouTube. Try again.";
                retry.Visibility = Visibility.Visible;
            }
            finally
            {
                picker.Working = false;
                picker.ShowActivity(false);
            }
        }

        picker.Loaded += async (_, _) => await Search();
        picker.Command += async action =>
        {
            if (action == PadAction.Search) await Search();
            else if (action == PadAction.X) await PreviewVideo();
            else if (action == PadAction.Steam) OpenTrailerInBrowser();
        };
        picker.Chosen += index =>
        {
            if (results.ElementAtOrDefault(index) is not { } result) return;
            try
            {
                gameMedia.SaveChosenTrailer(game, result.Video);
                selected = result.Video;
                picker.Close();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.Write($"Could not save chosen trailer for {game.Key}: {ex.Message}");
                picker.Status.Text = "Could not save the trailer. Try selecting it again.";
            }
        };
        var resumeTrailer = trailerPlaying;
        StopGalleryMovie();
        picker.Closed += (_, _) => StopPreview();
        picker.ShowDialog();
        pad.Reset();
        if (!detailsOpen || detailGame?.Key != game.Key) return;
        if (selected is null)
        {
            if (resumeTrailer) ResumeDetailTrailer();
            return;
        }
        ClearDetailsMedia();
        SetDetailFocus(DetailFocus.Media);
        DetailStatus.Text = "Trailer saved.";
        MediaThumbnails.ScrollToLeftEnd();
        await LoadDetailsMedia(game, selected.Source);
    }

    private static DataTemplate TrailerResultTemplate(Brush muted)
    {
        var row = new FrameworkElementFactory(typeof(StackPanel));
        var title = new FrameworkElementFactory(typeof(TextBlock));
        title.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Video.Title"));
        title.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        title.SetValue(TextBlock.FontSizeProperty, 20d);
        row.AppendChild(title);
        var channel = new FrameworkElementFactory(typeof(TextBlock));
        channel.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Channel"));
        channel.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        channel.SetValue(TextBlock.FontSizeProperty, 15d);
        channel.SetValue(TextBlock.ForegroundProperty, muted);
        row.AppendChild(channel);
        return new DataTemplate { VisualTree = row };
    }

    private void MediaExpandClicked(object sender, RoutedEventArgs e) => SetMediaExpanded(true);
    private void MediaCollapseClicked(object sender, RoutedEventArgs e) => SetMediaExpanded(false);
    private void MediaShadeClicked(object sender, MouseButtonEventArgs e) => SetMediaExpanded(false);
    private void ExpandedPreviousClicked(object sender, RoutedEventArgs e) => MoveGallery(-1);
    private void ExpandedNextClicked(object sender, RoutedEventArgs e) => MoveGallery(1);

    private void MoveGallery(int step) => ShowMedia(AdjacentGalleryIndex(galleryIndex, step), revealThumbnail: true);

    private int AdjacentGalleryIndex(int from, int step)
    {
        for (var index = from + step; index >= 0 && index < MediaStrip.Children.Count; index += step)
            if (MediaStrip.Children[index].Visibility != Visibility.Collapsed) return index;
        return -1;
    }

    private void SetDetailFocus(DetailFocus focus)
    {
        detailFocus = focus;
        UpdateDetailFocus();
    }

    private Brush? bladeSelectedAction, bladeIdleAction;

    private void UpdateActionSelection(Button button, Border outline, DetailFocus focus)
    {
        var selected = detailFocus == focus;
        var wasSelected = System.Windows.Controls.Primitives.Selector.GetIsSelected(button);
        System.Windows.Controls.Primitives.Selector.SetIsSelected(button, selected);
        outline.BorderBrush = selected ? detailFocusInk : Brushes.Transparent;
        if (bladesEnabled && !desktopMode)
        {
            button.Background = selected ? bladeSelectedAction : bladeIdleAction;
            if (button.Template.FindName("Shine", button) is not Border shine) return;
            if (!selected || !CarouselMotion.Enabled || BladesGemCheck.IsChecked != true)
                shine.Background = null;
            else if (!wasSelected)
            {
                // One short reflection on entry. Polling the game state must not restart it.
                var sweep = new TranslateTransform(-1, 0);
                var light = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, .2),
                    RelativeTransform = sweep };
                light.GradientStops.Add(new GradientStop(Colors.Transparent, .22));
                light.GradientStops.Add(new GradientStop(Color.FromArgb(132,255,255,255), .5));
                light.GradientStops.Add(new GradientStop(Colors.Transparent, .78));
                shine.Background = light;
                sweep.BeginAnimation(TranslateTransform.XProperty, CarouselMotion.AtTargetFrameRate(
                    new DoubleAnimation(-1, 1, CarouselMotion.Duration) { FillBehavior = FillBehavior.Stop }));
            }
        }
    }

    private void UpdateDetailFocus()
    {
        var focusInk = detailFocusInk;
        var audible = detailFocus == DetailFocus.Media;
        GalleryMovie.IsMuted = !audible;
        if (detailsWeb?.Player.CoreWebView2 is { } browser) browser.IsMuted = !audible;
        var playFocused = detailFocus == DetailFocus.Play;
        UpdateActionSelection(DetailPlayButton, DetailPlayOutline, DetailFocus.Play);
        UpdateActionSelection(DetailManageButton, DetailManageOutline, DetailFocus.Manage);
        UpdateActionSelection(DetailControllerButton, DetailControllerOutline, DetailFocus.Controller);
        DetailConfirmPlayPrompt.Visibility = playFocused||detailFocus is DetailFocus.Manage or DetailFocus.Controller ? Visibility.Visible : Visibility.Collapsed;
        DetailConfirmPlayPrompt.Content = DetailActionPrompt(GameActionLabel);
        DescriptionOutline.BorderBrush = detailFocus == DetailFocus.Description ? focusInk : Brushes.Transparent;
        for (var i = 0; i < MediaStrip.Children.Count; i++)
            ((Button)MediaStrip.Children[i]).BorderBrush = i != galleryIndex ? Brushes.Transparent :
                detailFocus == DetailFocus.Media ? focusInk : Brushes.Gray;
        UpdateGalleryNavigation();
    }

    private void UpdateGalleryNavigation()
    {
        ExpandedPreviousButton.IsEnabled = AdjacentGalleryIndex(galleryIndex, -1) >= 0;
        ExpandedNextButton.IsEnabled = AdjacentGalleryIndex(galleryIndex, 1) >= 0;
        MediaExpandPrompt.Visibility = detailFocus == DetailFocus.Media && AdjacentGalleryIndex(-1, 1) >= 0 && !mediaExpanded
            ? Visibility.Visible : Visibility.Collapsed;
    }

    // The Switch and Horizon gallery wells are painted inside DetailsHero (z-index 1).
    private int InlineGalleryLayer => !desktopMode && (switchEnabled || horizonEnabled) ? 1 : 0;

    private void SetMediaExpanded(bool open, bool animate = true)
    {
        if (mediaExpanded == open || open && galleryIndex < 0) return;
        mediaExpanded = open;
        Panel.SetZIndex(GalleryLayer, open ? 3 : InlineGalleryLayer);
        ExpandedMediaShade.Visibility = ExpandedMediaControls.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        SizeMediaViewer(animate);
        UpdateDetailFocus();
        if (open && !trailerPlaying && gallery[galleryIndex].IsTrailer)
            _ = StartSelectedTrailer(allowBrowser: false);
    }

    private void SizeMediaViewer(bool animate)
    {
        if (GallerySlot.ActualWidth <= 0 || GallerySlot.ActualHeight <= 0) return;
        var inlineBlades = bladesEnabled && !desktopMode && !mediaExpanded;
        var aspect = SelectedGalleryAspect;
        if (inlineBlades)
        {
            Canvas.SetRight(GalleryFrame, double.NaN);
        }
        else
        {
            Canvas.SetLeft(GalleryFrame, double.NaN);
            Canvas.SetRight(GalleryFrame, 0);
            // A still loading or unavailable screenshot has no aspect ratio yet.
            Canvas.SetTop(GalleryFrame, !mediaExpanded && DetailHasHeader
                ? GallerySlot.TranslatePoint(new Point(), GalleryLayer).Y : 0);
        }
        GalleryImage.HorizontalAlignment = GalleryMovie.HorizontalAlignment =
            mediaExpanded || inlineBlades ? HorizontalAlignment.Center : HorizontalAlignment.Right;
        GalleryImage.Stretch = Stretch.Uniform;
        var width = mediaExpanded ? Math.Max(GallerySlot.ActualWidth, DetailsBody.ActualWidth * .94) : GallerySlot.ActualWidth;
        var height = mediaExpanded ? Math.Clamp(width * 9 / 16 + 44, GallerySlot.ActualHeight,
            Math.Max(GallerySlot.ActualHeight, DetailsBody.ActualHeight)) : GallerySlot.ActualHeight;
        // Blades uses a fixed screen with centred, letterboxed artwork.
        if (!mediaExpanded && !inlineBlades && aspect is { } ratio)
        {
            if (!DetailHasHeader && detailsWeb is { Player: Microsoft.Web.WebView2.Wpf.WebView2 })
            {
                var titleRight = TitleBlock.TranslatePoint(new Point(TitleBlock.ActualWidth, 0), GalleryLayer).X;
                width = Math.Clamp(GalleryLayer.ActualWidth - titleRight, Math.Min(width, YouTubeMinimumSize), width);
            }
            var fit = FitMedia(width, height, ratio);
            width = fit.Width;
            height = fit.Height;
            if (DetailHasHeader)
            {
                Canvas.SetRight(GalleryFrame, (GallerySlot.ActualWidth - width) / 2);
                Canvas.SetTop(GalleryFrame, GallerySlot.TranslatePoint(new Point(), GalleryLayer).Y +
                    (GallerySlot.ActualHeight - height) / 2);
            }
            else
                Canvas.SetTop(GalleryFrame, GallerySlot.TranslatePoint(new Point(), GalleryLayer).Y +
                    GallerySlot.ActualHeight - height);
        }
        Animate(WidthProperty, width);
        Animate(HeightProperty, height);
        if (inlineBlades) PositionBladeGallery();
        SizeGalleryStage();

        void Animate(DependencyProperty property, double value)
        {
            var from = (double)GalleryFrame.GetValue(property);
            GalleryFrame.SetValue(property, value);
            GalleryFrame.BeginAnimation(property, animate && CarouselMotion.Enabled && double.IsFinite(from)
                ? new DoubleAnimation(from, value, TimeSpan.FromMilliseconds(270)) {
                    EasingFunction = CarouselMotion.Ease, FillBehavior = FillBehavior.Stop
                } : null);
        }
    }

    private double? SelectedGalleryAspect => gallery.ElementAtOrDefault(galleryIndex) switch
    {
        { IsTrailer: true } => galleryTrailerAspect ?? 16.0 / 9,
        { IsTrailer: false } when GalleryImage.Source is BitmapSource { PixelWidth: > 0, PixelHeight: > 0 } image
            => (double)image.PixelWidth / image.PixelHeight,
        _ => null
    };

    private static Size FitMedia(double width, double height, double aspect)
    {
        var fittedWidth = Math.Min(width, height * aspect);
        return new Size(fittedWidth, fittedWidth / aspect);
    }

    private void SizeGalleryStage()
    {
        if (mediaExpanded && SelectedGalleryAspect is { } aspect)
        {
            var fit = FitMedia(GalleryStageHost.ActualWidth, GalleryStageHost.ActualHeight, aspect);
            GalleryStage.Width = fit.Width;
            GalleryStage.Height = fit.Height;
        }
        else
        {
            GalleryStage.Width = GalleryStage.Height = double.NaN;
        }
    }

    private void PositionBladeGallery()
    {
        // The canvas viewer can expand past its slot. Keep it synced when only the slot position changes.
        var origin = GallerySlot.TranslatePoint(new Point(), GalleryLayer);
        if (Canvas.GetLeft(GalleryFrame) != origin.X) Canvas.SetLeft(GalleryFrame, origin.X);
        if (Canvas.GetTop(GalleryFrame) != origin.Y) Canvas.SetTop(GalleryFrame, origin.Y);
    }

    private Rect SelectedCoverBounds()
    {
        var cover = shelf switch
        {
            Shelf.Recent => Cases.CoverBounds(recentIndex, HoverLayer),
            Shelf.Members => MembersRow.CoverBounds(memberIndex, HoverLayer),
            _ => Rect.Empty
        };
        if (cover.IsEmpty || !HomeScroll.IsVisible) return Rect.Empty;
        var viewport = HomeScroll.TransformToVisual(HoverLayer).TransformBounds(
            new Rect(0, 0, HomeScroll.ActualWidth, HomeScroll.ActualHeight));
        return viewport.Contains(new Point(cover.Left + cover.Width / 2, cover.Top + cover.Height / 2)) ? cover : Rect.Empty;
    }

    internal Rect LiquidSelectionBounds(Visual target)
    {
        if (!standardSelector) return Rect.Empty;
        var bounds = shelf switch {
            Shelf.Recent when recentIndex != 0 => Cases.SelectionBounds(recentIndex, target),
            Shelf.Collections => CollectionsRow.SelectionBounds(collectionIndex, target),
            Shelf.Members => MembersRow.SelectionBounds(memberIndex, target),
            _ => Rect.Empty
        };
        if (!bounds.IsEmpty) bounds.Inflate(4,4);
        return bounds;
    }

    private Rect PreviewTargetCover(Rect cover)
    {
        var boxHeight = shelf == Shelf.Recent ? Cases.FeaturedPreviewHeight(recentIndex) : null;
        return boxHeight is > 0 ? CenterPreview(cover, cover.Width, boxHeight.Value) : cover;
    }

    private void PositionPreview(FrameworkElement player, Rect cover, double aspect, double minimumHeight = 0)
    {
        var height = Math.Max(cover.Height, minimumHeight);
        var bounds = FitPreview(CenterPreview(cover, height * aspect, height));
        player.Width = bounds.Width;
        player.Height = bounds.Height;
        Canvas.SetLeft(player, bounds.X);
        Canvas.SetTop(player, bounds.Y);
    }

    private static Rect CenterPreview(Rect cover, double width, double height) =>
        new(cover.X + (cover.Width - width) / 2, cover.Y + (cover.Height - height) / 2, width, height);

    private Rect FitPreview(Rect bounds)
    {
        var viewport = HoverLayer.RenderSize;
        if (viewport.Width <= 0 || viewport.Height <= 0) return bounds;
        const double inset = 20;
        var marginX = Math.Min(inset, viewport.Width / 4);
        var marginY = Math.Min(inset, viewport.Height / 4);
        var scale = Math.Min(1, Math.Min((viewport.Width - 2 * marginX) / bounds.Width,
            (viewport.Height - 2 * marginY) / bounds.Height));
        var centered = CenterPreview(bounds, bounds.Width * scale, bounds.Height * scale);
        return new Rect(
            Math.Clamp(centered.X, marginX, Math.Max(marginX, viewport.Width - marginX - centered.Width)),
            Math.Clamp(centered.Y, marginY, Math.Max(marginY, viewport.Height - marginY - centered.Height)),
            centered.Width, centered.Height);
    }

    private void WidenPreview(Border frame, Rect cover, double minimumWidth = 0)
    {
        var row = shelf == Shelf.Recent ? Cases : MembersRow;
        var index = shelf == Shelf.Recent ? recentIndex : memberIndex;
        homePreview = (frame, cover, row, index);
        row.SetPreviewOutline(index, true);
        frame.BorderBrush = Brushes.White;
        frame.BorderThickness = new Thickness(4);
        if (Selected is { } game && !HasSharpCorners(game))
        {
            frame.CornerRadius = new CornerRadius(6);
            if (frame.Child is MediaElement)
            {
                frame.SizeChanged += (_, _) => ApplyArtworkCorners(frame, 6);
                ApplyArtworkCorners(frame, 6);
            }
        }
        frame.RenderTransform = Transform.Identity;
        frame.Opacity = 1;
        if (!CarouselMotion.Enabled) return;
        var target = PreviewBounds(frame);
        var start = FitPreview(CenterPreview(cover, Math.Max(minimumWidth, cover.Width), Math.Max(minimumWidth, cover.Height)));
        AnimatePreviewBounds(frame, start, target, 410);
    }

    private static Rect PreviewBounds(FrameworkElement frame) =>
        new(Canvas.GetLeft(frame), Canvas.GetTop(frame), frame.Width, frame.Height);

    private void SetDetailPosterCorners() =>
        ApplyArtworkCorners(DetailPoster, Selected is { } game && !HasSharpCorners(game) ? 6 : 0);

    private static void ApplyArtworkCorners(FrameworkElement artwork, double radius)
    {
        var size = artwork.RenderSize;
        artwork.Clip = radius > 0 && size.Width > 0 && size.Height > 0
            ? new RectangleGeometry(new Rect(size), radius, radius) : null;
    }

    private void CloseHomePreview(Border frame, Action cleanup, bool animate)
    {
        if (homePreview is not { } preview || preview.Frame != frame)
        {
            cleanup();
            return;
        }
        homePreview = null;
        if (animate && CarouselMotion.Enabled && !closing.IsCancellationRequested && IsActive && HomeScroll.IsVisible)
        {
            AnimatePreviewBounds(frame, PreviewBounds(frame), FitPreview(preview.Cover), PreviewCloseMilliseconds, Restore);
            frame.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(PreviewCloseMilliseconds)) {
                BeginTime = TimeSpan.FromMilliseconds(35)
            });
        }
        else Restore();

        void Restore()
        {
            preview.Row.SetPreviewOutline(preview.Index, false);
            cleanup();
        }
    }

    private const int PreviewCloseMilliseconds = 285;

    private static void AnimatePreviewBounds(FrameworkElement frame, Rect from, Rect to, int milliseconds,
        Action? completed = null)
    {
        // Matching easing on position and size keeps every intermediate rectangle within the fitted endpoints' margins.
        var duration = TimeSpan.FromMilliseconds(milliseconds);
        var easing = new CubicEase { EasingMode = EasingMode.EaseInOut };
        Animate(WidthProperty, from.Width, to.Width, completed);
        Animate(HeightProperty, from.Height, to.Height);
        Animate(Canvas.LeftProperty, from.X, to.X);
        Animate(Canvas.TopProperty, from.Y, to.Y);

        void Animate(DependencyProperty property, double start, double end, Action? done = null)
        {
            frame.SetValue(property, end);
            var animation = new DoubleAnimation(start, end, duration) {
                EasingFunction = easing, FillBehavior = FillBehavior.Stop
            };
            if (done is not null) animation.Completed += (_, _) => done();
            frame.BeginAnimation(property, animation);
        }
    }

    private void UpdateSelectionPreview()
    {
        if (gameSearch is not null || desktopMode || adventureEnabled || xmbEnabled || bladesEnabled || horizonEnabled || switchEnabled || !homeTrailersEnabled || closing.IsCancellationRequested || !IsActive || busy || detailsOpen || settingsOpen ||
            managementOpen || matchRequest is not null ||
            WindowState != WindowState.Normal || Selected is not { } game)
        {
            CancelHover();
            return;
        }
        var selection = (shelf, game.Key);
        if (previewSelection == selection) return;
        CancelHover();
        previewSelection = selection;
        var request = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
        hoverRequest = request;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        hoverPlayback = gate;
        hoverTimer.Start();
        _ = LoadHoverTrailer(game, gate.Task, request.Token);
    }

    private async Task LoadHoverTrailer(Game game, Task playbackRequested, CancellationToken token)
    {
        try
        {
            // A held direction crosses several covers before the carousel settles.
            // The playback timer is already running, so this only delays speculative work.
            var preloadDelay = Math.Clamp(trailerDelaySeconds * 1000 - 1000, 180, 1200);
            await Task.Delay(preloadDelay, token);
            var media = await gameMedia.Read(game, library.UserDirectory, theme?.MediaIdentity(game).SteamId, token, preview: true);
            var trailers = media.Items.Where(item => item.IsTrailer).ToArray();
            var local = trailers.Select(gameMedia.SavedTrailer).FirstOrDefault(uri => uri is not null);
            if (local is not null)
            {
                await ShowFile(local);
                return;
            }
            foreach (var item in trailers.Where(item => !item.External).Take(3))
            {
                if (token.IsCancellationRequested) return;
                if (await gameMedia.Playable(item, token) is not { } uri) continue;
                await ShowFile(uri);
                return;
            }
            foreach (var item in trailers.Where(item => item.External).Take(3))
            {
                if (token.IsCancellationRequested) return;
                if (YouTubeId(item.Source) is not { } id) continue;
                var download = SaveAfterDwell(item);
                if (!blockedYouTube.Contains(id) && await ShowYouTube(id, true, token, playbackRequested)) return;
                if (await download is not { } saved) continue;
                await ShowFile(saved);
                return;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }

        async Task ShowFile(Uri uri)
        {
            await playbackRequested.WaitAsync(token);
            if (!token.IsCancellationRequested && IsActive && !SelectedCoverBounds().IsEmpty)
                StartHoverTrailer(uri);
        }

        async Task<Uri?> SaveAfterDwell(MediaItem item)
        {
            try
            {
                await playbackRequested.WaitAsync(token);
                return await gameMedia.Playable(item, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return null; }
        }
    }

    private void StartHoverTrailer(Uri source)
    {
        var movie = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Close,
            IsMuted = true, Volume = 0, Stretch = Stretch.UniformToFill };
        var frame = new Border { Child = movie, Opacity = 0, ClipToBounds = true };
        hoverMovie = movie;
        movie.MediaOpened += async (_, _) =>
        {
            if (hoverMovie != movie) return;
            if (movie.NaturalVideoHeight <= 0) { RemoveHoverMovie(); return; }
            var cover = SelectedCoverBounds();
            if (cover.IsEmpty) { RemoveHoverMovie(); return; }
            PositionPreview(frame, PreviewTargetCover(cover), (double)movie.NaturalVideoWidth / movie.NaturalVideoHeight);
            var deadline = Environment.TickCount64 + 2500;
            while (hoverMovie == movie && movie.Position == TimeSpan.Zero && Environment.TickCount64 < deadline)
                await Task.Delay(16);
            if (hoverMovie != movie) return;
            if (movie.Position == TimeSpan.Zero) RemoveHoverMovie();
            else WidenPreview(frame, cover);
        };
        movie.MediaEnded += (_, _) => { if (hoverMovie == movie) RemoveHoverMovie(); };
        movie.MediaFailed += (_, e) =>
        {
            if (hoverMovie != movie) return;
            if(previewSelection is {} selection)gameMedia.RecordMediaFailure(selection.Game,e.ErrorException.Message,movie.Source);
            log.Write($"Hover trailer could not play: {e.ErrorException.Message}");
            RemoveHoverMovie();
        };
        HoverLayer.Children.Add(frame);
        movie.Source = source;
        movie.Play();
    }

    private void CancelHover(bool animate = true)
    {
        hoverTimer.Stop();
        hoverPlayback = null;
        Cancel(ref hoverRequest);
        previewSelection = null;
        ClosePreviewWeb(animate);
        RemoveHoverMovie(animate);
    }

    private void RemoveHoverMovie(bool animate = true)
    {
        if (hoverMovie is not { } movie) return;
        hoverMovie = null;
        if (movie.Parent is not Border frame) { movie.Close(); return; }
        if (homePreview?.Frame == frame) movie.Pause();
        CloseHomePreview(frame, () =>
        {
            movie.Close();
            HoverLayer.Children.Remove(frame);
        }, animate);
    }

    private static void Cancel(ref CancellationTokenSource? field)
    {
        var request = field;
        field = null;
        if (request is null) return;
        request.Cancel();
        request.Dispose();
    }

}
