using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private CancellationTokenSource? galleryImageRequest;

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
            button.Content = new TextBlock
            {
                Text = "Play trailer", Margin = new Thickness(8, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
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
