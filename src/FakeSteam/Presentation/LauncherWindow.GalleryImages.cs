using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private CancellationTokenSource? galleryImageRequest;

    private void PrepareFallbackArt()
    {
        if (DetailFallbackArt.Source != null || detailGame is not { } game) return;
        DetailFallbackArt.Source = theme?.BoxImage(theme.SteamArt(game, SteamArtworkSlot.Wide), 960)
            ?? DetailBackdrop.Source ?? DetailPoster.Source;
    }

    private void UpdateMediaArtwork()
    {
        if (desktopMode || adventureEnabled || gallery.Count != 0 || MediaStatus.Visibility != Visibility.Visible) return;
        PrepareFallbackArt();
        DetailMediaArtwork.Visibility = Visibility.Visible;
        SetDetail(MediaStatus, TextBlock.ForegroundProperty, System.Windows.Media.Brushes.White);
        SetDetail(MediaStatus, VerticalAlignmentProperty, VerticalAlignment.Bottom);
        SetDetail(MediaStatus, MarginProperty, new Thickness(36, 0, 20, 20));
        SetDetail(MediaStatus, TextBlock.FontSizeProperty, 20d);
    }

    private async Task LoadThumbnail(MediaItem item, Button button, Image target, CancellationToken token)
    {
        var bitmap = await ReadGalleryImage(item, thumbnail: true, token);
        if (token.IsCancellationRequested || !MediaStrip.Children.Contains(button)) return;
        if (bitmap is not null)
        {
            target.Source = bitmap;
        }
        else if (item.IsTrailer)
        {
            if (desktopMode || adventureEnabled)
            {
                button.Content = new TextBlock { Text = "Play trailer", Margin = new Thickness(8, 0, 8, 0),
                    VerticalAlignment = VerticalAlignment.Center };
                return;
            }
            // Keep the same size and play glyph when a remote preview is unavailable.
            PrepareFallbackArt();
            target.Source = DetailFallbackArt.Source;
        }
        else
        {
            button.Visibility = Visibility.Collapsed;
            UpdateGalleryNavigation();
        }
    }

    private void LoadSelectedGalleryImage(MediaItem item)
    {
        Cancel(ref galleryImageRequest);
        GalleryImage.Source = null;
        GalleryFallback.Visibility = Visibility.Collapsed;
        if (item.IsTrailer) SizeMediaViewer(animate: false);
        if (detailsRequest is not { } details) return;
        var request = CancellationTokenSource.CreateLinkedTokenSource(details.Token);
        galleryImageRequest = request;
        _ = Load();

        async Task Load()
        {
            try
            {
                var bitmap = await ReadGalleryImage(item, thumbnail: false, request.Token);
                if (!ReferenceEquals(galleryImageRequest, request)) return;
                GalleryImage.Source = bitmap;
                if (bitmap is null && !desktopMode && !adventureEnabled)
                {
                    PrepareFallbackArt();
                    GalleryFallbackText.Text = item.IsTrailer ? "Trailer preview unavailable" : "Screenshot unavailable";
                    GalleryFallback.Visibility = Visibility.Visible;
                }
                SizeMediaViewer(animate: false);
                if (!item.IsTrailer)
                    MediaCaption.Text = $"{galleryIndex + 1} / {gallery.Count}   " +
                        (bitmap is null ? "Screenshot unavailable. Select it again to retry." : item.Title);
            }
            finally
            {
                if (ReferenceEquals(galleryImageRequest, request))
                {
                    galleryImageRequest = null;
                    request.Dispose();
                }
            }
        }
    }

    private async Task<BitmapSource?> ReadGalleryImage(MediaItem item, bool thumbnail, CancellationToken token)
    {
        try { return await gameMedia.GalleryImage(item, thumbnail, token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or
            ArgumentException or InvalidOperationException or System.Runtime.InteropServices.ExternalException)
        {
            log.Write($"Gallery image could not load: {ex.Message}");
            return null;
        }
    }
}
