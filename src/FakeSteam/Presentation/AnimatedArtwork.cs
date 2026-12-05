using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using SkiaSharp;

namespace FakeSteam.Presentation;

internal static class AnimatedArtwork
{
    private sealed record Source(Func<Stream> Open, int Width, int Height, int FrameBudget,
        Func<int, int, Func<BitmapSource, BitmapSource>>? PrepareComposition = null);
    private sealed record Frame(BitmapSource Bitmap, int Milliseconds);
    private static readonly ConditionalWeakTable<BitmapSource, Source> Sources = new();
    private static readonly BoundedCache<(string Path, long Stamp), bool> Flags = new(1024);
    private static readonly SemaphoreSlim DecodeSlots = new(2);
    private const int DefaultFrameBudget = 20 * 1024 * 1024;
    private static readonly DependencyPropertyDescriptor ImageSource =
        DependencyPropertyDescriptor.FromProperty(Image.SourceProperty, typeof(Image));

    internal static bool IsWebP(ReadOnlySpan<byte> bytes) => bytes.Length >= 12 &&
        bytes[..4].SequenceEqual("RIFF"u8) && bytes[8..12].SequenceEqual("WEBP"u8);

    internal static bool IsAnimatedWebP(ReadOnlySpan<byte> bytes) => bytes.Length >= 21 && IsWebP(bytes) &&
        bytes[12..16].SequenceEqual("VP8X"u8) && (bytes[20] & 2) != 0;

    internal static Stream OpenFile(string path) => File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    internal static int ReadHeader(Stream stream, Span<byte> header)
    {
        var count = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
        stream.Position = 0;
        return count;
    }

    internal static bool IsAnimatedFile(string path)
    {
        try
        {
            return Flags.GetOrAdd((path, File.GetLastWriteTimeUtc(path).Ticks), key =>
            {
                using var stream = OpenFile(key.Path);
                Span<byte> header = stackalloc byte[21];
                return IsAnimatedWebP(header[..ReadHeader(stream, header)]);
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    internal static (int Width, int Height) Dimensions(Stream stream)
    {
        using var codec = OpenCodec(stream);
        return (codec.Info.Width, codec.Info.Height);
    }

    internal static BitmapSource DecodePreview(Stream stream, int width, int maxDimension, Func<Stream>? reopen = null,
        int frameBudget = DefaultFrameBudget)
    {
        using var codec = OpenCodec(stream);
        var scale = width > 0 ? Math.Min(1d, width / (double)codec.Info.Width) : 1;
        if (maxDimension > 0) scale = Math.Min(scale, maxDimension / (double)Math.Max(codec.Info.Width, codec.Info.Height));
        using var bitmap = new SKBitmap(DecodeSize(codec, scale));
        var image = DecodeFrame(codec, bitmap, 0, -1);
        if (reopen is not null && codec.FrameCount > 1) Sources.Add(image, new Source(reopen, image.PixelWidth, image.PixelHeight, frameBudget));
        return image;
    }

    internal static void RegisterComposition(BitmapSource firstFrame, string original,
        Func<int, int, Func<BitmapSource, BitmapSource>> prepare) =>
        Sources.GetValue(firstFrame, image => new Source(() => OpenFile(original), image.PixelWidth, image.PixelHeight,
            DefaultFrameBudget, prepare));

    private static SKCodec OpenCodec(Stream stream)
    {
        var codec = SKCodec.Create(stream);
        if (codec is not null && codec.Info.Width is > 0 and <= 8192 && codec.Info.Height is > 0 and <= 8192) return codec;
        codec?.Dispose();
        throw new IOException("This WebP artwork could not be decoded or exceeds the image size limit.");
    }

    private static SKImageInfo DecodeSize(SKCodec codec, double scale)
    {
        var bounds = codec.GetScaledDimensions((float)scale);
        return new SKImageInfo(bounds.Width, bounds.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
    }

    private static BitmapSource DecodeFrame(SKCodec codec, SKBitmap bitmap, int index, int previous)
    {
        if (codec.GetPixels(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes, new SKCodecOptions(index, previous)) != SKCodecResult.Success)
            throw new IOException("A WebP artwork frame could not be decoded.");
        var source = BitmapSource.Create(bitmap.Width, bitmap.Height, 96, 96, PixelFormats.Pbgra32, null,
            bitmap.GetPixels(), bitmap.ByteCount, bitmap.RowBytes);
        source.Freeze();
        return source;
    }

    private static Frame[] DecodeLoop(Source source, CancellationToken token)
    {
        using var stream = source.Open();
        using var codec = OpenCodec(stream);
        var count = codec.FrameCount;
        if (count is < 2 or > 2400) return [];
        var timings = codec.FrameInfo;
        var step = Math.Max(1, (count + 119) / 120);
        var slots = (count + step - 1) / step;
        var info = codec.Info;
        var scale = Math.Min(1, Math.Sqrt(source.FrameBudget / (4d * slots * source.Width * source.Height)));
        var width = Math.Max(1, (int)(source.Width * scale));
        var height = Math.Max(1, (int)(source.Height * scale));
        var decodeScale = source.PrepareComposition is null ? (double)width / info.Width
            : Math.Max((double)width / info.Width, (double)height / info.Height);
        var size = DecodeSize(codec, Math.Min(1, decodeScale));
        if (source.PrepareComposition is null && (long)size.Width * size.Height * slots * 4 > source.FrameBudget * 2L) return [];
        var compose = source.PrepareComposition?.Invoke(width, height);
        using var canvas = new SKBitmap(size);
        var frames = new List<Frame>(slots);
        var previous = -1;
        for (var i = 0; i < count; i += step)
        {
            token.ThrowIfCancellationRequested();
            var duration = 0;
            for (var j = i; j < Math.Min(count, i + step); j++) duration += Math.Clamp(timings[j].Duration, 20, 10_000);
            var decoded = DecodeFrame(codec, canvas, i, timings[i].RequiredFrame == previous ? previous : -1);
            frames.Add(new(compose?.Invoke(decoded) ?? decoded, duration));
            previous = i;
        }
        return frames.ToArray();
    }

    internal static bool HasAnimation(BitmapSource? image) => image is not null && Sources.TryGetValue(image, out _);

    internal static void Bind(FrameworkElement host, BitmapSource source, Action<BitmapSource> show)
    {
        if (Sources.TryGetValue(source, out var artwork)) _ = new Playback(host, artwork, source, show);
    }

    internal static Image View(BitmapSource? source, Stretch stretch)
    {
        var image = new Image { Source = source, Stretch = stretch };
        if (HasAnimation(source)) Watch(image);
        return image;
    }

    internal static Model3DGroup AnimateTexture(Model3DGroup model, BitmapSource texture, List<ImageBrush> targets)
    {
        var brushes = ImageBrushes(model).ToArray();
        if (!brushes.Any(brush => ReferenceEquals(brush.ImageSource, texture))) return model;
        var clone = model.Clone();
        foreach (var (original, editable) in brushes.Zip(ImageBrushes(clone)))
            if (ReferenceEquals(original.ImageSource, texture)) targets.Add(editable);
        return clone;
    }

    private static IEnumerable<ImageBrush> ImageBrushes(DependencyObject? value) => value switch
    {
        ImageBrush image => [image],
        Model3DGroup group => group.Children.SelectMany(ImageBrushes),
        GeometryModel3D geometry => ImageBrushes(geometry.Material).Concat(ImageBrushes(geometry.BackMaterial)),
        MaterialGroup group => group.Children.SelectMany(ImageBrushes),
        DiffuseMaterial material => ImageBrushes(material.Brush),
        SpecularMaterial material => ImageBrushes(material.Brush),
        EmissiveMaterial material => ImageBrushes(material.Brush),
        DrawingBrush brush => ImageBrushes(brush.Drawing),
        DrawingGroup group => ImageBrushes(group.OpacityMask).Concat(group.Children.SelectMany(ImageBrushes)),
        GeometryDrawing drawing => ImageBrushes(drawing.Brush),
        _ => []
    };

    internal static void Watch(Image image)
    {
        Playback? playback = null;
        var updating = false;
        void SourceChanged(object? _, EventArgs _1)
        {
            if (updating) return;
            playback?.Dispose(restore: false);
            playback = image.Source is BitmapSource frame && Sources.TryGetValue(frame, out var artwork)
                ? new Playback(image, artwork, frame, SetFrame) : null;
        }
        void SetFrame(BitmapSource frame)
        {
            updating = true;
            try { image.SetCurrentValue(Image.SourceProperty, frame); }
            finally { updating = false; }
        }
        void Start()
        {
            ImageSource.AddValueChanged(image, SourceChanged);
            SourceChanged(null, EventArgs.Empty);
        }
        image.Loaded += (_, _) => Start();
        image.Unloaded += (_, _) =>
        {
            ImageSource.RemoveValueChanged(image, SourceChanged);
            playback?.Dispose(restore: true);
            playback = null;
        };
        if (image.IsLoaded) Start();
    }

    private sealed class Playback
    {
        private readonly FrameworkElement host;
        private readonly Source source;
        private readonly BitmapSource first;
        private readonly Action<BitmapSource> show;
        private readonly DispatcherTimer timer = new(DispatcherPriority.Background);
        private CancellationTokenSource? loading;
        private Frame[]? frames;
        private int frame;
        private Window? window;

        internal Playback(FrameworkElement host, Source source, BitmapSource first, Action<BitmapSource> show)
        {
            this.host = host;
            this.source = source;
            this.first = first;
            this.show = show;
            timer.Tick += (_, _) => ShowNextFrame();
            host.Loaded += Loaded;
            host.Unloaded += Unloaded;
            host.IsVisibleChanged += VisibilityChanged;
            if (host.IsLoaded) Loaded(host, new RoutedEventArgs());
        }

        private void Loaded(object sender, RoutedEventArgs e)
        {
            window = Window.GetWindow(host);
            if (window is not null) { window.Activated += ActivityChanged; window.Deactivated += ActivityChanged; }
            Update();
        }
        private void Unloaded(object sender, RoutedEventArgs e)
        {
            if (window is not null) { window.Activated -= ActivityChanged; window.Deactivated -= ActivityChanged; }
            window = null;
            Stop(restore: true);
        }
        private void VisibilityChanged(object sender, DependencyPropertyChangedEventArgs e) => Update();
        private void ActivityChanged(object? sender, EventArgs e) => Update();
        private async void Update()
        {
            if (!host.IsLoaded || !host.IsVisible || window?.IsActive != true) { Stop(restore: true); return; }
            if (loading is not null || frames is not null) return;
            using var request = new CancellationTokenSource();
            loading = request;
            try
            {
                await DecodeSlots.WaitAsync(request.Token);
                Frame[] result;
                try { result = await Task.Run(() => DecodeLoop(source, request.Token), request.Token); }
                finally { DecodeSlots.Release(); }
                if (request.IsCancellationRequested) return;
                frames = result;
                if (frames.Length < 2) return;
                frame = 0;
                timer.Interval = TimeSpan.FromMilliseconds(frames[0].Milliseconds);
                timer.Start();
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or ExternalException or InvalidOperationException)
            { if (!request.IsCancellationRequested) frames = []; }
            finally { if (ReferenceEquals(loading, request)) loading = null; }
        }
        private void ShowNextFrame()
        {
            if (frames is not { Length: > 1 } loop) return;
            frame = (frame + 1) % loop.Length;
            show(loop[frame].Bitmap);
            timer.Interval = TimeSpan.FromMilliseconds(loop[frame].Milliseconds);
        }
        private void Stop(bool restore)
        {
            timer.Stop();
            loading?.Cancel();
            loading = null;
            if (frames is { Length: > 1 } && restore) show(first);
            frames = null;
        }
        internal void Dispose(bool restore)
        {
            host.Loaded -= Loaded;
            host.Unloaded -= Unloaded;
            host.IsVisibleChanged -= VisibilityChanged;
            if (window is not null) { window.Activated -= ActivityChanged; window.Deactivated -= ActivityChanged; }
            window = null;
            Stop(restore);
        }
    }
}
