using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace FakeSteam.Presentation;

internal static class PointerToolTips
{
    private static readonly ConditionalWeakTable<Window, ToolTip> OpenToolTips = new();

    static PointerToolTips()
    {
        // ToolTipOpening is direct. Register on the owner types so dynamically added controls are covered too.
        EventManager.RegisterClassHandler(typeof(UIElement), ToolTipService.ToolTipOpeningEvent,
            new ToolTipEventHandler(OnToolTipOpening), handledEventsToo: true);
        EventManager.RegisterClassHandler(typeof(ContentElement), ToolTipService.ToolTipOpeningEvent,
            new ToolTipEventHandler(OnToolTipOpening), handledEventsToo: true);
        EventManager.RegisterClassHandler(typeof(ToolTip), ToolTip.OpenedEvent, new RoutedEventHandler(OnToolTipOpened));
        EventManager.RegisterClassHandler(typeof(ToolTip), ToolTip.ClosedEvent, new RoutedEventHandler(OnToolTipClosed));
    }

    internal static void HidePointer(Window window)
    {
        window.Cursor = Cursors.None;
        window.ForceCursor = true;
        if (OpenToolTips.TryGetValue(window, out var tip))
            tip.SetCurrentValue(ToolTip.IsOpenProperty, false);
        if (window.IsMouseOver) Mouse.UpdateCursor();
    }

    private static bool IsPointerHidden(Window window) => window.ForceCursor && window.Cursor == Cursors.None;

    private static void OnToolTipOpening(object sender, ToolTipEventArgs args)
    {
        if (sender is DependencyObject owner && Window.GetWindow(owner) is { } window && IsPointerHidden(window))
            args.Handled = true;
    }

    private static void OnToolTipOpened(object sender, RoutedEventArgs args)
    {
        var tip = (ToolTip)sender;
        if (tip.PlacementTarget is not { } target || Window.GetWindow(target) is not { } window) return;
        OpenToolTips.AddOrUpdate(window, tip);
        if (IsPointerHidden(window))
            window.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                if (IsPointerHidden(window)) tip.SetCurrentValue(ToolTip.IsOpenProperty, false);
            }));
    }

    private static void OnToolTipClosed(object sender, RoutedEventArgs args)
    {
        var tip = (ToolTip)sender;
        if (tip.PlacementTarget is { } target && Window.GetWindow(target) is { } window &&
            OpenToolTips.TryGetValue(window, out var current) && ReferenceEquals(tip, current))
            OpenToolTips.Remove(window);
    }
}
