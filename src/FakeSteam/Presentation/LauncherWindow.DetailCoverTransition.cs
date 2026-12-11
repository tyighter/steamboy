using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FakeSteam.Steam;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private CarouselVisual? detailCase;
    private (Game Game, ThemeAssets Assets, BitmapSource? Cover, bool Box, double Angle, CollectionBoxType Type, bool CoverColoredSides, int SpineWidth)? detailCaseKey;
    private FrameworkElement? transitionDestination;
    private EventHandler? renderCoverTransition;
    private TaskCompletionSource<bool>? coverTransitionCompletion;
    private DispatcherTimer? coverTransitionDeadline;
    private bool CoverTransitionActive => transitionDestination is not null;
    private bool SupportsCoverTransition => !desktopMode && (ThemeIndex == 0 || xmbEnabled);
    private FrameworkElement DetailArtworkElement => detailCase is null ? DetailPoster : DetailCaseHost;

    private void UpdateDetailCase()
    {
        var angle = StandardAnglesCheck.IsChecked == true ? GameCase.SelectedArtworkYaw : 0;
        var box = xmbEnabled ? XmbBoxesCheck.IsChecked == true : standardBoxes;
        if (!detailsOpen || !SupportsCoverTransition || detailGame is not { } game || theme is not { } assets || (!box && angle == 0))
        {
            if (detailCase is null) return;
            detailCaseKey = null;
            detailCase = null;
            DetailCaseHost.Children.Clear();
            DetailCaseHost.Visibility = Visibility.Collapsed;
            DetailPoster.Visibility = Visibility.Visible;
            return;
        }

        var cover = DetailPoster.Source as BitmapSource;
        var (type, coverColoredSides) = assets.BoxStyle(game, ArtworkCollectionContext);
        var key = (game, assets, cover, box, angle, type, coverColoredSides, assets.SpineWidthPixels);
        if (detailCaseKey == key) return;

        var art = assets.Get(game);
        detailCase = GameCase.CreateFromKey(new(MatchedTitle(game), cover, box ? assets.SpineImage(art.Spine) : null,
            box ? assets.SpineDepth(art.Depth) : 0, false, art.SpineRotation, art.SpineLogo, assets.HasSharpBoxCorners(game, type),
            assets.CasePlatform(game, library.Collections), box ? assets.BoxImage(assets.SteamArt(game, SteamArtworkSlot.Logo), 900) : null,
            false, box ? assets.BoxImage(art.RightSide, 0) : null, box ? assets.BoxImage(art.TopSide, 0) : null,
            art.CustomSpine, art.Alignment, art.RightSideRotation, assets.HasDefaultCoverFrame(game, art.Cover), type, coverColoredSides, art.SideEdits));
        detailCaseKey = key;
        detailCase.Pose(angle, false, false);
        detailCase.SetPitch?.Invoke(0);
        detailCase.HideFloor?.Invoke();
        var element = detailCase.Element;
        element.Loaded += (_, _) => FitDetailCase();
        element.SizeChanged += (_, _) => FitDetailCase();
        DetailCaseHost.Children.Clear();
        DetailCaseHost.Children.Add(element);
        DetailCaseHost.Visibility = ReferenceEquals(transitionDestination, DetailCaseHost) ? Visibility.Hidden : Visibility.Visible;
        DetailPoster.Visibility = Visibility.Hidden;
    }

    private void FitDetailCase()
    {
        if (detailCase is not { } item || !item.Element.IsVisible) return;
        var bounds = item.CoverBounds?.Invoke(item.Element, false) ?? Rect.Empty;
        if (bounds.IsEmpty || bounds.Height <= 0 || bounds.Width <= 0) return;
        var scale = Math.Min(DetailCaseHost.ActualWidth / bounds.Width, DetailCaseHost.ActualHeight / bounds.Height);
        var center = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
        item.Element.RenderTransform = new TransformGroup
        {
            Children =
            {
                new ScaleTransform(scale, scale, center.X, center.Y),
                new TranslateTransform(DetailCaseHost.ActualWidth / 2 - center.X, DetailCaseHost.ActualHeight / 2 - center.Y)
            }
        };
    }

    private readonly record struct CoverFrame(FrameworkElement Element, Rect Bounds, BitmapSource Bitmap);

    private CoverFrame? CaptureHomeCover(Game game)
    {
        if (!SupportsCoverTransition || settingsOpen) return null;
        if (xmbEnabled)
        {
            if (XmbGames.ElementAtOrDefault(xmbGameIndex)?.Key != game.Key ||
                XmbView.ArtworkElement(xmbGameIndex) is not { IsVisible: true } artwork) return null;
            return CaptureCover(artwork, artwork.TransformToVisual(DetailCoverTransition).TransformBounds(new Rect(artwork.RenderSize)));
        }

        var members = shelf == Shelf.Members;
        if (shelf == Shelf.Collections) return null;
        var index = members ? memberIndex : recentIndex;
        if ((members ? openCollection?.Games : recent)?.ElementAtOrDefault(index)?.Key != game.Key) return null;
        var row = members ? MembersRow : Cases;
        if (row.ArtworkElement(index) is not { IsVisible: true } element) return null;
        return CaptureCover(element, row.SelectionBounds(index, DetailCoverTransition));
    }

    private Rect DetailArtworkBounds(Visual target)
    {
        var element = DetailArtworkElement;
        var bounds = element.TransformToVisual(target).TransformBounds(new Rect(element.RenderSize));
        if (detailCase?.CoverBounds?.Invoke(target, false) is { IsEmpty: false } cover) bounds.Union(cover);
        return bounds;
    }

    private CoverFrame? CaptureCover(FrameworkElement element, Rect bounds)
    {
        bounds.Intersect(new Rect(RenderSize));
        if (!element.IsVisible || bounds.IsEmpty || bounds.Width < 1 || bounds.Height < 1) return null;

        var dpi = VisualTreeHelper.GetDpi(this);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(bounds.Width * dpi.DpiScaleX),
            (int)Math.Ceiling(bounds.Height * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var toLayer = element.TransformToVisual(DetailCoverTransition);
        var origin = toLayer.Transform(new Point());
        var basisX = toLayer.Transform(new Point(1, 0)) - origin;
        var basisY = toLayer.Transform(new Point(0, 1)) - origin;
        var offset = VisualTreeHelper.GetOffset(element);
        var transform = element.RenderTransform;
        var transformOrigin = element.RenderTransformOrigin;
        var cache = element.CacheMode;
        try
        {
            element.CacheMode = null;
            element.RenderTransformOrigin = new Point();
            element.RenderTransform = new MatrixTransform(basisX.X, basisX.Y, basisY.X, basisY.Y,
                origin.X - offset.X - bounds.X, origin.Y - offset.Y - bounds.Y);
            element.UpdateLayout();
            bitmap.Render(element);
        }
        finally
        {
            element.RenderTransform = transform;
            element.RenderTransformOrigin = transformOrigin;
            element.CacheMode = cache;
            element.UpdateLayout();
        }
        bitmap.Freeze();
        // Align the painted art at both ends. Viewports can reserve different
        // amounts of transparent space for the selector, spine and reflection.
        var stride = bitmap.PixelWidth * 4;
        var pixels = new byte[stride * bitmap.PixelHeight];
        bitmap.CopyPixels(pixels, stride, 0);
        var left = bitmap.PixelWidth;
        var top = bitmap.PixelHeight;
        var right = -1;
        var bottom = -1;
        for (var y = 0; y < bitmap.PixelHeight; y++)
        for (var x = 0; x < bitmap.PixelWidth; x++)
        {
            if (pixels[y * stride + x * 4 + 3] < 12) continue;
            left = Math.Min(left, x);
            right = Math.Max(right, x);
            top = Math.Min(top, y);
            bottom = y;
        }
        if (right < left) return null;
        var crop = new Int32Rect(left, top, right - left + 1, bottom - top + 1);
        var painted = new CroppedBitmap(bitmap, crop);
        painted.Freeze();
        return new CoverFrame(element, new Rect(bounds.X + left / dpi.DpiScaleX, bounds.Y + top / dpi.DpiScaleY,
            crop.Width / dpi.DpiScaleX, crop.Height / dpi.DpiScaleY), painted);
    }

    private Task<bool> AnimateCover(CoverFrame from, CoverFrame to)
    {
        var scale = new ScaleTransform(1, 1);
        var position = new TranslateTransform(from.Bounds.X, from.Bounds.Y);
        var transforms = new TransformGroup { Children = { scale, position } };
        var departing = new Image { Source = from.Bitmap, Stretch = Stretch.Fill };
        var arriving = new Image { Source = to.Bitmap, Stretch = Stretch.Fill, Opacity = 0 };
        var moving = new Grid
        {
            Width = from.Bounds.Width, Height = from.Bounds.Height, RenderTransform = transforms,
            IsHitTestVisible = false,
            Children = { departing, arriving }
        };
        transitionDestination = to.Element;
        to.Element.Visibility = Visibility.Hidden;
        DetailCoverTransition.Children.Add(moving);
        DetailCoverTransition.Visibility = Visibility.Visible;
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        coverTransitionCompletion = completion;
        coverTransitionDeadline = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        coverTransitionDeadline.Tick += (_, _) => ClearCoverTransition(completed: true);
        coverTransitionDeadline.Start();
        TimeSpan? previousFrame = null;
        double elapsed = 0;
        renderCoverTransition = (_, args) =>
        {
            var frame = ((RenderingEventArgs)args).RenderingTime;
            if (previousFrame is { } previous) elapsed += Math.Clamp((frame - previous).TotalMilliseconds, 0, 34);
            previousFrame = frame;
            var progress = Math.Min(1, elapsed / 420);
            var travel = Smooth(progress);
            position.X = from.Bounds.X + (to.Bounds.X - from.Bounds.X) * travel;
            position.Y = from.Bounds.Y + (to.Bounds.Y - from.Bounds.Y) * travel;
            scale.ScaleX = 1 + (to.Bounds.Width / from.Bounds.Width - 1) * travel;
            scale.ScaleY = 1 + (to.Bounds.Height / from.Bounds.Height - 1) * travel;
            arriving.Opacity = Smooth(Math.Clamp((progress - .35) / .24, 0, 1));
            departing.Opacity = 1 - Smooth(Math.Clamp((progress - .45) / .24, 0, 1));
            if (progress < 1) return;
            ClearCoverTransition(completed: true);
        };
        CompositionTarget.Rendering += renderCoverTransition;
        return completion.Task;

        static double Smooth(double t) => t * t * (3 - 2 * t);
    }

    private void ClearCoverTransition(bool completed = false)
    {
        coverTransitionDeadline?.Stop();
        coverTransitionDeadline = null;
        if (renderCoverTransition is not null) CompositionTarget.Rendering -= renderCoverTransition;
        renderCoverTransition = null;
        if (transitionDestination is { } destination) destination.Visibility = Visibility.Visible;
        transitionDestination = null;
        DetailCoverTransition.Children.Clear();
        DetailCoverTransition.Visibility = Visibility.Collapsed;
        coverTransitionCompletion?.TrySetResult(completed);
        coverTransitionCompletion = null;
    }

    private void LeaveDetailsWithCover()
    {
        var game = detailGame;
        var from = CarouselMotion.Enabled && !libraryRefreshing && !statusMedia && SupportsCoverTransition && game is not null
            ? CaptureCover(DetailArtworkElement, DetailArtworkBounds(DetailCoverTransition)) : null;
        CloseDetails();
        Render(from is null);
        ScrollToShelf();
        if (from is not { } start || game is null) return;
        UpdateLayout();
        if (CaptureHomeCover(game) is { } end) _ = AnimateCover(start, end);
    }
}
