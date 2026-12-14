using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private bool scrollingViewport;
    private bool committingViewportOffset;
    private TimeSpan? scrollStarted;
    private double scrollOrigin;
    private double scrollTarget;
    private DispatcherOperation? shelfScrollRequest;

    private double DisplayedViewportOffset => HomeScroll.VerticalOffset - HomeRowsOffset.Y;

    private void ScrollToShelf()
    {
        if (shelfScrollRequest?.Status == DispatcherOperationStatus.Pending) return;
        shelfScrollRequest = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(MoveViewport));
    }

    private void MoveViewport()
    {
        if (ThemeIndex != 0 || closing.IsCancellationRequested || HomeScroll.ViewportHeight <= 0) return;

        FrameworkElement page = shelf == Shelf.Recent ? RecentPage : CollectionsPage;
        var target = Math.Clamp(page.TranslatePoint(new Point(), HomeRows).Y, 0, HomeScroll.ScrollableHeight);
        if (!CarouselMotion.Enabled)
        {
            JumpViewportTo(page);
            UpdateCollectionsPageVisibility();
            return;
        }

        if ((scrollingViewport || committingViewportOffset) && Math.Abs(target - scrollTarget) < .01) return;

        scrollOrigin = DisplayedViewportOffset;
        scrollTarget = target;
        scrollStarted = null;
        scrollingViewport = Math.Abs(scrollOrigin - target) >= .01;
        if (!scrollingViewport) CommitViewportOffset();
    }

    private void RenderViewportScroll(TimeSpan frameTime)
    {
        if (!scrollingViewport) return;
        if (ThemeIndex != 0 || desktopMode)
        {
            StopViewportScroll();
            return;
        }

        scrollStarted ??= frameTime;
        var progress = CarouselMotion.Enabled
            ? Math.Clamp((frameTime - scrollStarted.Value) / CarouselMotion.Duration, 0, 1)
            : 1;
        var eased = progress * progress * (3 - 2 * progress);
        var offset = scrollOrigin + (scrollTarget - scrollOrigin) * eased;

        // Move the shelves without queuing a new ScrollViewer layout pass for every frame.
        HomeRowsOffset.Y = HomeScroll.VerticalOffset - offset;
        if (progress < 1) return;

        scrollingViewport = false;
        CommitViewportOffset();
        UpdateSelectionPreview();
    }

    private void CommitViewportOffset()
    {
        committingViewportOffset = Math.Abs(HomeScroll.VerticalOffset - scrollTarget) >= .01;
        if (committingViewportOffset)
            HomeScroll.ScrollToVerticalOffset(scrollTarget);
        else
            HomeRowsOffset.Y = 0;
        UpdateCollectionsPageVisibility();
    }

    private void OnHomeScrollChanged(object sender, ScrollChangedEventArgs change)
    {
        if (!ReferenceEquals(change.OriginalSource, HomeScroll)) return;

        if (!scrollingViewport && committingViewportOffset &&
            Math.Abs(HomeScroll.VerticalOffset - Math.Clamp(scrollTarget, 0, HomeScroll.ScrollableHeight)) < .01)
        {
            committingViewportOffset = false;
            HomeRowsOffset.Y = 0;
            UpdateCollectionsPageVisibility();
        }
        else if (scrollingViewport || committingViewportOffset)
        {
            // Keep the displayed position if layout changes the underlying offset mid-transition.
            HomeRowsOffset.Y += change.VerticalChange;
        }

        PositionHomeTitle();
        if (change.ViewportHeightChange != 0) FitRows();
        if (change.ExtentHeightChange != 0 || change.ViewportHeightChange != 0) ScrollToShelf();
    }

    private void UpdateCollectionsPageVisibility()
    {
        var collectionsTop = CollectionsPage.TranslatePoint(new Point(), HomeRows).Y - DisplayedViewportOffset;
        var onScreen = CollectionsPage.ActualHeight > 0 && collectionsTop < HomeScroll.ViewportHeight &&
            collectionsTop + CollectionsPage.ActualHeight > 0;
        CollectionsPage.Visibility = shelf != Shelf.Recent || onScreen ? Visibility.Visible : Visibility.Hidden;
        CollectionsPage.IsHitTestVisible = shelf != Shelf.Recent;
    }

    private void JumpViewportTo(FrameworkElement page)
    {
        StopViewportScroll();
        HomeScroll.ScrollToVerticalOffset(page.TranslatePoint(new Point(), HomeRows).Y);
    }

    private void StopViewportScroll()
    {
        scrollingViewport = false;
        committingViewportOffset = false;
        HomeRowsOffset.Y = 0;
    }
}
