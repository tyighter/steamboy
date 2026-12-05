using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private enum PosterAnchor { Top, Bottom, Center }

    private static double VerticalCropOffset(double overflow, PosterAnchor anchor) =>
        anchor switch { PosterAnchor.Bottom => overflow, PosterAnchor.Center => overflow / 2, _ => 0 };

    private static Int32Rect PosterCropBounds(int width, int height, PosterAnchor anchor, double aspect = 2d / 3)
    {
        var cropWidth = Math.Clamp((int)Math.Round(height * aspect), 1, width);
        var cropHeight = Math.Clamp((int)Math.Round(width / aspect), 1, height);
        var excess = height - cropHeight;
        var top = (int)VerticalCropOffset(excess, anchor);
        return new((width - cropWidth) / 2, top, cropWidth, cropHeight);
    }

    private async Task<(byte[] Bytes, string Format)?> ChoosePosterCrop(Window owner, Game game, byte[] bytes,
        string format, CancellationToken token)
    {
        var aspect = theme?.PosterArtworkAspect(game);
        var targetAspect = aspect ?? 2d / 3;
        (BitmapSource image, int sourceWidth, int sourceHeight, bool originalSupported) decoded;
        using (BeginArtworkActivity("Preparing the poster crop…"))
            decoded = await Task.Run(() => DecodePosterCrop(bytes, format), token);
        token.ThrowIfCancellationRequested();
        var (image, sourceWidth, sourceHeight, originalSupported) = decoded;

        var sheet = new ControllerSheet(owner, $"Poster crop / {game.Name}", ThemeIndex);
        using var cancelSheet = token.Register(() =>
        {
            _ = Dispatcher.InvokeAsync(() => { if (sheet.IsVisible) sheet.Close(); });
        });
        token.ThrowIfCancellationRequested();
        sheet.Width = Math.Min(sheet.Width, 540);
        sheet.Height = Math.Min(sheet.Height, 650);
        sheet.Heading.FontSize = 22;
        sheet.Heading.TextTrimming = TextTrimming.CharacterEllipsis;
        sheet.Preview.Height = Math.Clamp(sheet.Height - 300, 70, 325);
        sheet.Preview.Visibility = Visibility.Visible;
        sheet.PromptButtons["A"].Content = "Use poster";
        sheet.PromptButtons["LB"].Visibility = sheet.PromptButtons["RB"].Visibility = Visibility.Collapsed;
        sheet.SetRows(["Top", "Bottom", "Center"]);
        BitmapSource Crop(int index) => new CroppedBitmap(image,
            PosterCropBounds(image.PixelWidth, image.PixelHeight, (PosterAnchor)index, targetAspect));
        var hasVerticalOverflow = PosterCropBounds(image.PixelWidth, image.PixelHeight, PosterAnchor.Top, targetAspect).Height < image.PixelHeight;
        sheet.Status.Text = hasVerticalOverflow
            ? aspect is null ? "Choose which part of the poster to keep." : "Choose how the artwork fits the cover template opening."
            : "This image fits vertically. All three anchors use the same vertical framing.";
        sheet.Preview.Source = Crop(0);
        sheet.Rows.SelectionChanged += (_, _) =>
        {
            if (sheet.Rows.SelectedIndex >= 0) sheet.Preview.Source = Crop(sheet.Rows.SelectedIndex);
        };
        BitmapSource? selected = null;
        sheet.Chosen += index => { selected = Crop(index); sheet.Close(); };
        sheet.ShowDialog();
        pad.Reset();
        token.ThrowIfCancellationRequested();
        if (selected is null) return null;

        // Keep original image data if its aspect ratio already matches and its format is supported.
        var bounds = PosterCropBounds(sourceWidth, sourceHeight, PosterAnchor.Top, targetAspect);
        if (bounds.Width == sourceWidth && bounds.Height == sourceHeight && originalSupported)
            return (bytes, format);

        selected.Freeze();
        using (BeginArtworkActivity("Encoding the cropped poster…"))
            return (await Task.Run(() => EncodeArtwork(selected), token), "png");
    }

    private static (BitmapSource Image, int Width, int Height, bool OriginalSupported) DecodePosterCrop(byte[] bytes, string format)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        BitmapDecoder decoder;
        try { decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.OnDemand); }
        catch (NotSupportedException ex) { throw new IOException("That image could not be opened.", ex); }
        var width = decoder.Frames[0].PixelWidth;
        var height = decoder.Frames[0].PixelHeight;
        stream.Position = 0;
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        if (width > 1200) image.DecodePixelWidth = 1200;
        if (height > 1800 && height * 1200d / width > 1800)
        {
            image.DecodePixelWidth = 0;
            image.DecodePixelHeight = 1800;
        }
        image.EndInit();
        image.Freeze();
        var originalSupported = decoder is PngBitmapDecoder && format == "png" || decoder is JpegBitmapDecoder && format == "jpg";
        return (image, width, height, originalSupported);
    }
}
