using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FakeSteam.Presentation;

internal sealed partial class CoverOverlays
{
    internal const double N64BadgeBarStart = 751.0 / 900;
    private static readonly string[] DefaultN64BadgeOrder =
        ["1 player", "multiplayer", "save pack", "rumble pack", "transfer pack", "expansion pack"];
    private readonly Lazy<Dictionary<string, string>> n64BadgeFiles = new(() =>
    {
        var folder = Path.Combine(root, "Game Covers", "N64 Badges");
        return Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder, "*.png").ToDictionary(
                path => Path.GetFileNameWithoutExtension(path), StringComparer.OrdinalIgnoreCase)
            : new(StringComparer.OrdinalIgnoreCase);
    });

    internal IReadOnlyList<string> N64BadgeIds => DefaultN64BadgeOrder.Where(n64BadgeFiles.Value.ContainsKey)
        .Concat(n64BadgeFiles.Value.Keys.Order(StringComparer.OrdinalIgnoreCase))
        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    private static Func<BitmapSource, BitmapSource?> PrepareN64(BitmapSource frame, BitmapSource? rating,
        string[] badgePaths, bool preserveBaked)
    {
        var width = frame.PixelWidth;
        var height = frame.PixelHeight;
        var pixels = ReadPixels(frame, PixelFormats.Bgra32);
        var barTop = (int)Math.Round(height * N64BadgeBarStart);
        var original = (byte[])pixels.Clone();

        // This template's orange placeholder is composited over the translucent red strip.
        var slot = FindBadgeSlot(pixels, width, height, 0xf57e00);
        if (!slot.IsEmpty)
        {
            for (var y = Math.Max(0, slot.Y - 1); y < Math.Min(height, slot.Y + slot.Height + 1); y++)
            {
                var red = pixels.AsSpan(y * width * 4, 4);
                for (var x = Math.Max(0, slot.X - 1); x < Math.Min(width, slot.X + slot.Width + 1); x++)
                    red.CopyTo(pixels.AsSpan((y * width + x) * 4, 4));
            }
        }
        var badges = badgePaths.Select(path => TrimBadge(ThemeAssets.Image(path, 0, 600))).OfType<BitmapSource>().ToArray();
        return cover =>
        {
            var background = ReadPixels(CropToFrame(cover, width, height), PixelFormats.Bgra32);
            var baked = HasBakedN64Frame(background, original, width, height);
            if (baked && preserveBaked) return null;
            if (baked)
            {
                var stride = width * 4;
                for (var y = barTop; y < height; y++)
                    background.AsSpan((2 * barTop - y - 1) * stride, stride).CopyTo(background.AsSpan(y * stride, stride));
            }
            BlendN64(background, width, pixels, width, height, 0, 0, baked ? barTop : 0);
            if (rating is not null && !slot.IsEmpty)
            {
                var scale = Math.Min((double)slot.Width / rating.PixelWidth, (double)slot.Height / rating.PixelHeight);
                var badgeWidth = Math.Max(1, (int)Math.Round(rating.PixelWidth * scale));
                var badgeHeight = Math.Max(1, (int)Math.Round(rating.PixelHeight * scale));
                DrawN64Image(background, width, rating, slot.X + (slot.Width - badgeWidth) / 2,
                    slot.Y + (slot.Height - badgeHeight) / 2, badgeWidth, badgeHeight);
            }
            DrawN64Badges(background, badges, width, height);
            return BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, background, width * 4);
        };
    }

    private static BitmapSource CropToFrame(BitmapSource cover, int width, int height)
    {
        var scale = Math.Max((double)width / cover.PixelWidth, (double)height / cover.PixelHeight);
        var cropWidth = Math.Clamp((int)Math.Round(width / scale), 1, cover.PixelWidth);
        var cropHeight = Math.Clamp((int)Math.Round(height / scale), 1, cover.PixelHeight);
        if (cropWidth != cover.PixelWidth || cropHeight != cover.PixelHeight)
            cover = new CroppedBitmap(cover, new Int32Rect((cover.PixelWidth - cropWidth) / 2, 0, cropWidth, cropHeight));
        return ResizeN64(cover, width, height);
    }

    private static BitmapSource ResizeN64(BitmapSource bitmap, int width, int height) =>
        bitmap.PixelWidth == width && bitmap.PixelHeight == height ? bitmap :
            new TransformedBitmap(bitmap, new ScaleTransform((double)width / bitmap.PixelWidth, (double)height / bitmap.PixelHeight));

    private static bool HasBakedN64Frame(byte[] art, byte[] frame, int width, int height)
    {
        // Match the Nintendo seal and, for older templates, the original corner if one is present.
        return MatchesArea(122, 785, 231, 867) && MatchesArea(467, 6, 593, 111, optional: true);

        bool MatchesArea(int left, int top, int right, int bottom, bool optional = false)
        {
            var count = 0;
            var matched = 0;
            for (var y = top; y < bottom; y += 3)
                for (var x = left; x < right; x += 3)
                {
                    var position = (y * height / 900 * width + x * width / 600) * 4;
                    if (frame[position + 3] != 255) continue;
                    count++;
                    if (Math.Abs(art[position] - frame[position]) <= 12 &&
                        Math.Abs(art[position + 1] - frame[position + 1]) <= 12 &&
                        Math.Abs(art[position + 2] - frame[position + 2]) <= 12)
                        matched++;
                }
            return count > 20 ? matched >= count * .92 : optional;
        }
    }

    private static void DrawN64Badges(byte[] background, BitmapSource[] badges, int width, int height)
    {
        if (badges.Length == 0) return;

        // The template already contains the ESRB area and Nintendo seal.
        var row = new Rect(width * (244.0 / 600), height * N64BadgeBarStart, width * (344.0 / 600), height * (1 - N64BadgeBarStart));
        var gaps = Math.Min(width * .015, row.Width / (badges.Length + 1) * .2);
        var aspects = badges.Select(image => (double)image.PixelWidth / image.PixelHeight).ToArray();
        var totalAspect = aspects.Sum();
        var badgeHeight = Math.Min(row.Height * .70, (row.Width - gaps * (badges.Length + 1)) / totalAspect);
        gaps = (row.Width - badgeHeight * totalAspect) / (badges.Length + 1);
        var x = row.X + gaps;
        for (var index = 0; index < badges.Length; index++)
        {
            var badgeWidth = badgeHeight * aspects[index];
            DrawN64Image(background, width, badges[index], (int)Math.Round(x),
                (int)Math.Round(row.Y + (row.Height - badgeHeight) / 2),
                Math.Max(1, (int)Math.Round(badgeWidth)), Math.Max(1, (int)Math.Round(badgeHeight)));
            x += badgeWidth + gaps;
        }
    }

    private static void DrawN64Image(byte[] output, int outputWidth, BitmapSource image, int left, int top, int width, int height)
    {
        var resized = ResizeN64(image, width, height);
        BlendN64(output, outputWidth, ReadPixels(resized, PixelFormats.Bgra32), resized.PixelWidth, resized.PixelHeight, left, top);
    }

    private static void BlendN64(byte[] output, int outputWidth, byte[] input, int width, int height,
        int left, int top, int firstRow = 0)
    {
        for (var y = firstRow; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var source = (y * width + x) * 4;
                var alpha = input[source + 3];
                if (alpha == 0) continue;
                var target = ((top + y) * outputWidth + left + x) * 4;
                var retained = output[target + 3] * (255 - alpha);
                var combined = alpha * 255 + retained;
                for (var channel = 0; channel < 3; channel++)
                    output[target + channel] = (byte)((input[source + channel] * alpha * 255 +
                        output[target + channel] * retained + combined / 2) / combined);
                output[target + 3] = (byte)((combined + 127) / 255);
            }
    }

    private static BitmapSource? TrimBadge(BitmapSource? image)
    {
        if (image is null) return null;
        var pixels = ReadPixels(image, PixelFormats.Bgra32);
        var bounds = Int32Rect.Empty;
        for (var y = 0; y < image.PixelHeight; y++)
            for (var x = 0; x < image.PixelWidth; x++)
                if (pixels[(y * image.PixelWidth + x) * 4 + 3] > 8)
                    bounds = Include(bounds, x, y);
        if (bounds.IsEmpty) return null;
        var badge = new CroppedBitmap(image, bounds);
        badge.Freeze();
        return badge;
    }
}
