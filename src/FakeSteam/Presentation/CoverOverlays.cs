using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FakeSteam.Presentation;

internal sealed partial class CoverOverlays(string root, string cacheDirectory, LauncherLog log)
{
    private sealed record Era(int Start, int End, IReadOnlyDictionary<string, string> Badges);
    private readonly Lazy<Era[]> eras = new(() => ReadEras(Path.Combine(root, "ESRB LOGOS")));
    private readonly record struct OverlayKey(string Poster, string Template, string? Badge, string? N64Order,
        bool PreserveBaked, string? Corner);
    private readonly ConcurrentDictionary<OverlayKey, Lazy<string?>> generated = new();
    private readonly ConcurrentDictionary<string, (OverlayKey Key, string[]? Badges)> animated = new(StringComparer.OrdinalIgnoreCase);

    internal void AttachAnimation(string path, BitmapSource firstFrame)
    {
        if (animated.TryGetValue(path, out var overlay))
            AnimatedArtwork.RegisterComposition(firstFrame, overlay.Key.Poster, (width, height) =>
            {
                var compose = PrepareOverlay(overlay.Key, overlay.Badges, width, height)
                    ?? throw new IOException("Could not prepare the animated cover overlay.");
                return frame => compose(frame) ?? frame;
            });
    }

    public string Apply(string poster, string templateKey, GameMetadata metadata) =>
        ApplyTemplate(poster, templateKey, metadata, templateKey == "n64" ? [] : null, preserveBaked: true);

    internal string ApplyN64(string poster, GameMetadata metadata, IReadOnlyList<string> badges, bool preserveBaked) =>
        ApplyTemplate(poster, "n64", metadata, badges, preserveBaked,
            corner: metadata.N64Exclusive ? Asset("N64 exclusive.png") : null);

    internal string ApplyGameCubeExclusive(string poster, GameMetadata metadata) =>
        ApplyTemplate(poster, "gamecube", metadata, null, preserveBaked: false,
            corner: Asset("Gamcube Exclusive.png"));

    private string Asset(string relative) => PackagedArtwork.FindOverride(Path.Combine("overlays", relative)) ?? Path.Combine(root, relative);
    private string Replacement(string path) => Asset(Path.GetRelativePath(root, path));

    private string TemplatePath(string key) => Asset(Path.Combine("Game Covers", (key switch
    {
        "gb" => "Gameboy",
        "nes" => "NES",
        "ds" => "DS",
        "psvita" => "vita",
        _ => key
    }) + ".png"));
    internal bool UsesDefaultFrame(string key) => key == "default" || !File.Exists(TemplatePath(key));

    internal double? ArtworkAspect(string key)
    {
        var template = TemplatePath(key);
        if (!File.Exists(template)) template = TemplatePath("default");
        if (ThemeAssets.Image(template, 0) is not { } frame) return null;
        if (template == TemplatePath("n64")) return (double)frame.PixelWidth / frame.PixelHeight;
        var pixels = ReadPixels(frame, PixelFormats.Bgra32);
        var badge = FindBadgeSlot(pixels, frame.PixelWidth, frame.PixelHeight);
        var opening = FindCoverSlot(pixels, frame.PixelWidth, frame.PixelHeight, badge);
        return opening.IsEmpty ? null : (double)opening.Width / opening.Height;
    }

    private string ApplyTemplate(string poster, string templateKey, GameMetadata metadata,
        IReadOnlyList<string>? n64Badges, bool preserveBaked, string? corner = null)
    {
        var template = TemplatePath(templateKey);
        if (!File.Exists(template))
        {
            template = TemplatePath("default");
            n64Badges = null;
            corner = null;
        }
        if (!File.Exists(template)) return poster;
        try
        {
            var badge = FindBadge(metadata.ReleaseDate, metadata.Esrb) is { } badgeFile ? Replacement(badgeFile) : null;
            var paths = n64Badges?.Select(id => n64BadgeFiles.Value.GetValueOrDefault(id)).OfType<string>().Select(Replacement).ToArray();
            var key = new OverlayKey(poster, template, badge, paths is null ? null : string.Join('\n', paths),
                paths is not null && preserveBaked, File.Exists(corner) ? corner : null);
            var result = generated.GetOrAdd(key, entry => new Lazy<string?>(() => Generate(entry, paths)));
            try { return result.Value ?? poster; }
            catch
            {
                generated.TryRemove(new KeyValuePair<OverlayKey, Lazy<string?>>(key, result));
                throw;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or FormatException)
        {
            log.Write($"Could not apply cover overlay to {Path.GetFileName(poster)}: {ex.Message}");
            return poster;
        }
    }

    private static Era[] ReadEras(string root)
    {
        if (!Directory.Exists(root)) return [];
        var folders = new List<Era>();
        foreach (var directory in Directory.EnumerateDirectories(root))
        {
            var range = Regex.Match(Path.GetFileName(directory), @"^(\d{4})\s*[-–]\s*(\d{4}|pres(?:ent)?)$", RegexOptions.IgnoreCase);
            if (!range.Success) continue;
            var start = int.Parse(range.Groups[1].Value);
            var end = int.TryParse(range.Groups[2].Value, out var year) ? year : int.MaxValue;
            if (end < start) continue;
            var badges = new Dictionary<string, string>();
            foreach (var path in Directory.EnumerateFiles(directory, "*.png").Order(StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileNameWithoutExtension(path).Replace('_', ' ');
                name = Regex.Replace(name, @"\bESRB\b|\bRATING\b|\b\d{4}\b", "", RegexOptions.IgnoreCase);
                if (RatingCode(name) is { } code) badges.TryAdd(code, path);
            }
            folders.Add(new(start, end, badges));
        }
        return folders.OrderByDescending(folder => folder.Start).ToArray();
    }

    private static string? RatingCode(string? rating)
    {
        var code = Regex.Replace(rating?.Trim().ToUpperInvariant() ?? "", @"[^A-Z0-9+]", "");
        return code switch
        {
            "EC" or "EARLYCHILDHOOD" or "ECEARLYCHILDHOOD" => "EC",
            "KA" or "KIDSTOADULTS" or "KAKIDSTOADULTS" => "KA",
            "E" or "EVERYONE" or "EEVERYONE" => "E",
            "E10+" or "E10" or "EVERYONE10+" or "EVERYONE10" or "E10+EVERYONE10+" => "E10+",
            "T" or "TEEN" or "TTEEN" => "T",
            "M" or "MATURE" or "MATURE17+" or "MMATURE" or "MMATURE17+" => "M",
            "AO" or "ADULTSONLY" or "ADULTSONLY18+" or "AOADULTSONLY" or "AOADULTSONLY18+" => "AO",
            "RP" or "RATINGPENDING" or "RPRATINGPENDING" => "RP",
            _ => null
        };
    }

    private string? FindBadge(string? releaseDate, string? rating)
    {
        var code = RatingCode(rating);
        if (code is null) return null;
        var match = Regex.Match(releaseDate ?? "", @"\b(?:18|19|20)\d{2}\b");
        if (!match.Success) return null;
        var year = Math.Max(1994, int.Parse(match.Value));
        foreach (var era in eras.Value.Where(era => year >= era.Start && year <= era.End))
        {
            if (era.Badges.TryGetValue(code, out var exact)) return exact;
            var equivalent = code switch { "E" => "KA", "KA" => "E", _ => null };
            if (equivalent is not null && era.Badges.TryGetValue(equivalent, out var badge))
                return badge;
        }
        return null;
    }

    private string? Generate(OverlayKey key, string[]? n64Badges)
    {
        static string Stamp(string? path) => path is null ? "" : path + ":" + File.GetLastWriteTimeUtc(path).Ticks;
        var stamps = $"6\n{Stamp(key.Poster)}\n{Stamp(key.Template)}\n{Stamp(key.Badge)}";
        if (n64Badges is not null) stamps += $"\nN64-4\n{key.PreserveBaked}\n" + string.Join('\n', n64Badges.Select(Stamp));
        if (key.Corner is not null) stamps += $"\n{Stamp(key.Corner)}";
        var signature = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(stamps)));
        var output = Path.Combine(cacheDirectory, signature + ".png");
        if (File.Exists(output)) return RememberAnimation();
        if (ThemeAssets.Image(key.Poster, 0, 1600) is not { } cover || PrepareOverlay(key, n64Badges) is not { } compose)
            return null;
        if (compose(cover) is not { } result) return null;
        Directory.CreateDirectory(cacheDirectory);
        var partial = output + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            using (var stream = File.Create(partial))
            {
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(result));
                png.Save(stream);
            }
            File.Move(partial, output, overwrite: true);
        }
        finally { File.Delete(partial); }
        return RememberAnimation();

        string RememberAnimation()
        {
            if (AnimatedArtwork.IsAnimatedFile(key.Poster)) animated.TryAdd(output, (key, n64Badges));
            return output;
        }
    }

    private static Func<BitmapSource, BitmapSource?>? PrepareOverlay(OverlayKey key, string[]? n64Badges,
        int outputWidth = 0, int outputHeight = 0)
    {
        if (ThemeAssets.Image(key.Template, 0) is not { } frame) return null;
        var rating = ThemeAssets.Image(key.Badge, 0);
        var corner = ThemeAssets.Image(key.Corner, 0);
        var resizing = outputWidth > 0 && outputHeight > 0;
        Func<BitmapSource, BitmapSource?>? composite = n64Badges is null
            ? PrepareComposite(frame, rating, resizing ? outputWidth : frame.PixelWidth, resizing ? outputHeight : frame.PixelHeight)
            : PrepareN64(frame, rating, n64Badges, key.PreserveBaked);
        if (composite is null) return null;

        return cover =>
        {
            var result = composite(cover);
            if (n64Badges is not null)
            {
                // A baked N64 cover can retain its badges and still receive the exclusive corner.
                if (result is null && (corner is not null || resizing)) result = CropToFrame(cover, frame.PixelWidth, frame.PixelHeight);
                if (result is not null && corner is not null)
                {
                    var width = result.PixelWidth;
                    var height = result.PixelHeight;
                    var pixels = ReadPixels(result, PixelFormats.Bgra32);
                    DrawN64Image(pixels, width, corner, 0, 0, width, height);
                    result = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
                }
                if (result is not null && resizing && (result.PixelWidth != outputWidth || result.PixelHeight != outputHeight))
                {
                    var resized = ResizeN64(result, outputWidth, outputHeight);
                    result = BitmapSource.Create(resized.PixelWidth, resized.PixelHeight, 96, 96, PixelFormats.Bgra32, null,
                        ReadPixels(resized, PixelFormats.Bgra32), resized.PixelWidth * 4);
                }
            }
            else if (result is not null && corner is not null)
            {
                var bounds = new Rect(0, 0, result.PixelWidth, result.PixelHeight);
                var visual = new DrawingVisual();
                using (var context = visual.RenderOpen())
                {
                    context.DrawImage(result, bounds);
                    context.DrawImage(corner, bounds);
                }
                var surface = new RenderTargetBitmap(result.PixelWidth, result.PixelHeight, 96, 96, PixelFormats.Pbgra32);
                surface.Render(visual);
                result = surface;
            }
            if (result is { IsFrozen: false }) result.Freeze();
            return result;
        };
    }

    private static Func<BitmapSource, BitmapSource?>? PrepareComposite(BitmapSource frame, BitmapSource? badge, int width, int height)
    {
        var templateWidth = frame.PixelWidth;
        var templateHeight = frame.PixelHeight;
        var template = ReadPixels(frame, PixelFormats.Bgra32);
        var marks = new byte[templateWidth * templateHeight];
        var badgeBounds = FindBadgeSlot(template, templateWidth, templateHeight);
        var coverBounds = FindCoverSlot(template, templateWidth, templateHeight, badgeBounds, marks);
        if (coverBounds.IsEmpty) return null;

        if (width != templateWidth || height != templateHeight)
        {
            var scaledTemplate = new byte[width * height * 4];
            var scaledMarks = new byte[width * height];
            for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var at = y * width + x;
                var source = (y * templateHeight / height) * templateWidth + x * templateWidth / width;
                template.AsSpan(source * 4, 4).CopyTo(scaledTemplate.AsSpan(at * 4, 4));
                scaledMarks[at] = marks[source];
            }
            template = scaledTemplate;
            marks = scaledMarks;
        }

        return cover =>
        {
            var drawn = new DrawingVisual();
            using (var context = drawn.RenderOpen())
            {
                context.PushTransform(new ScaleTransform((double)width / templateWidth, (double)height / templateHeight));
                Draw(context, cover, coverBounds, fill: true);
                if (badge is not null && !badgeBounds.IsEmpty) Draw(context, badge, badgeBounds, fill: false);
                context.Pop();
            }
            var surface = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            surface.Render(drawn);
            var replacement = ReadPixels(surface, PixelFormats.Bgra32);
            var pixels = (byte[])template.Clone();
            for (var i = 0; i < marks.Length; i++)
            {
                if (marks[i] == 0) continue;
                var offset = i * 4;
                pixels[offset] = (byte)(replacement[offset] * marks[i] / 255);
                pixels[offset + 1] = (byte)(replacement[offset + 1] * marks[i] / 255);
                pixels[offset + 2] = (byte)(replacement[offset + 2] * marks[i] / 255);
                pixels[offset + 3] = (byte)(pixels[offset + 3] * replacement[offset + 3] / 255);
            }
            return BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        };
    }

    private static Int32Rect FindCoverSlot(byte[] pixels, int width, int height, Int32Rect badgeBounds, byte[]? marks = null)
    {
        var coverBounds = Int32Rect.Empty;
        ReadOnlySpan<int> pink = [0xfec3f6, 0xeb76d3, 0xe0afdf, 0xf37fff];
        Span<int> counts = stackalloc int[pink.Length];
        counts.Clear();
        for (var i = 0; i < pixels.Length; i += 4)
            for (var color = 0; color < pink.Length; color++)
                if (Matches(pixels, i, pink[color], 4)) counts[color]++;
        var key = 0;
        for (var i = 1; i < counts.Length; i++)
            if (counts[i] > counts[key]) key = i;
        if (counts[key] == 0) return Int32Rect.Empty;
        for (var pixel = 0; pixel < width * height; pixel++)
        {
            var offset = pixel * 4;
            var x = pixel % width;
            var y = pixel / width;
            var nearBadgeSlot = !badgeBounds.IsEmpty &&
                x >= badgeBounds.X - 1 && x <= badgeBounds.X + badgeBounds.Width &&
                y >= badgeBounds.Y - 1 && y <= badgeBounds.Y + badgeBounds.Height;
            var shade = nearBadgeSlot && IsBadgeEdge(pixels, offset, pink[key])
                ? (byte)255 : CoverShade(pixels, offset, pink[key]);
            if (shade == 0) continue;
            if (marks is not null) marks[pixel] = shade;
            coverBounds = Include(coverBounds, x, y);
        }

        return coverBounds;
    }

    private static bool Matches(byte[] pixels, int offset, int rgb, int tolerance) =>
        pixels[offset + 3] != 0 && Math.Abs(pixels[offset + 2] - (rgb >> 16)) <= tolerance &&
        Math.Abs(pixels[offset + 1] - ((rgb >> 8) & 255)) <= tolerance &&
        Math.Abs(pixels[offset] - (rgb & 255)) <= tolerance;

    private static bool IsBadgeOrange(byte[] pixels, int offset) => Matches(pixels, offset, 0xf5af00, 20);

    private static bool IsBadgeEdge(byte[] pixels, int offset, int pink)
    {
        if (IsBadgeOrange(pixels, offset)) return true;
        // The slot edge blends orange with the pink cover key. Some templates darken that edge.
        if (pixels[offset + 3] == 0) return false;
        var pinkFraction = (double)pixels[offset] / (pink & 255);
        var orangeFraction = (pixels[offset + 2] - (pink >> 16) * pinkFraction) / 245;
        var total = orangeFraction + pinkFraction;
        return orangeFraction >= 0 && total is >= .55 and <= 1.025 &&
            Math.Abs(pixels[offset + 1] - (175 * orangeFraction + ((pink >> 8) & 255) * pinkFraction)) <= 6;
    }

    private static Int32Rect FindBadgeSlot(byte[] pixels, int width, int height, int orange = 0xf5af00)
    {
        // The template branding can contain orange too. Only the largest connected patch
        // of key-colored pixels can define the badge slot.
        var visited = new bool[width * height];
        var pending = new Queue<int>();
        var largest = Int32Rect.Empty;
        var largestArea = Math.Max(1, visited.Length / 1000);
        for (var pixel = 0; pixel < visited.Length; pixel++)
        {
            if (!EnqueueOrange(pixel)) continue;
            var bounds = Int32Rect.Empty;
            var area = 0;
            while (pending.TryDequeue(out var current))
            {
                var x = current % width;
                var y = current / width;
                bounds = Include(bounds, x, y);
                area++;
                if (x > 0) EnqueueOrange(current - 1);
                if (x + 1 < width) EnqueueOrange(current + 1);
                if (y > 0) EnqueueOrange(current - width);
                if (y + 1 < height) EnqueueOrange(current + width);
            }
            if (area <= largestArea) continue;
            largestArea = area;
            largest = bounds;
        }
        return largest;

        bool EnqueueOrange(int pixel)
        {
            if (visited[pixel]) return false;
            visited[pixel] = true;
            if (!Matches(pixels, pixel * 4, orange, 20)) return false;
            pending.Enqueue(pixel);
            return true;
        }
    }

    private static byte CoverShade(byte[] pixels, int offset, int pink)
    {
        if (Matches(pixels, offset, pink, 8)) return 255;
        if (pixels[offset + 3] == 0) return 0;
        // Some templates cast a black shadow over the key. Keep its intensity on the new cover.
        var shade = (double)pixels[offset + 2] / (pink >> 16);
        if (shade is >= .12 and < 1 &&
            Math.Abs(pixels[offset + 1] - shade * ((pink >> 8) & 255)) <= 5 &&
            Math.Abs(pixels[offset] - shade * (pink & 255)) <= 5)
            return (byte)(shade * 255);
        return Matches(pixels, offset, pink, 20) ? (byte)255 : (byte)0;
    }

    private static Int32Rect Include(Int32Rect bounds, int x, int y)
    {
        if (bounds.IsEmpty) return new(x, y, 1, 1);
        var left = Math.Min(bounds.X, x);
        var top = Math.Min(bounds.Y, y);
        return new(left, top, Math.Max(bounds.X + bounds.Width, x + 1) - left,
            Math.Max(bounds.Y + bounds.Height, y + 1) - top);
    }

    private static byte[] ReadPixels(BitmapSource image, PixelFormat format)
    {
        if (image.Format != format) image = new FormatConvertedBitmap(image, format, null, 0);
        var stride = image.PixelWidth * 4;
        var pixels = new byte[stride * image.PixelHeight];
        image.CopyPixels(pixels, stride, 0);
        return pixels;
    }

    private static void Draw(DrawingContext context, BitmapSource image, Int32Rect bounds, bool fill)
    {
        var sx = (double)bounds.Width / image.PixelWidth;
        var sy = (double)bounds.Height / image.PixelHeight;
        var scale = fill ? Math.Max(sx, sy) : Math.Min(sx, sy);
        var width = image.PixelWidth * scale;
        var height = image.PixelHeight * scale;
        context.PushClip(new RectangleGeometry(new Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height)));
        var top = fill ? bounds.Y : bounds.Y + (bounds.Height - height) / 2;
        context.DrawImage(image, new Rect(bounds.X + (bounds.Width - width) / 2, top, width, height));
        context.Pop();
    }
}
