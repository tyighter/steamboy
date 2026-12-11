using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using FakeSteam.Windows;
namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private bool pointerGesture,pointerDragged,pointerHorizontal,pointerBladeChanged;
    private Point pointerStart,pointerLast;
    private double pointerDistance;
    private DependencyObject? pointerSource;
    private ScrollViewer? pointerScroll;
    private TouchDevice? gestureTouch;
    private Vector touchMovement;
    private static bool touchPanningInstalled;
    private static DependencyObject? PointerParent(DependencyObject value)=>value is Visual or Visual3D?VisualTreeHelper.GetParent(value):LogicalTreeHelper.GetParent(value);
    private static IEnumerable<DependencyObject> PointerParents(DependencyObject? source){for(var p=source;p is not null;p=PointerParent(p))yield return p;}
    private void SetupTouchNavigation()
    {
        if(!touchPanningInstalled){
            touchPanningInstalled=true;
            EventManager.RegisterClassHandler(typeof(ScrollViewer),LoadedEvent,new RoutedEventHandler((sender,_)=>{
                var scroll=(ScrollViewer)sender;if(scroll.PanningMode==PanningMode.None)scroll.PanningMode=PanningMode.Both;
            }));
        }
        PreviewTouchDown+=(_,e)=>{
            if(gestureTouch is not null){CancelPointerGesture();e.Handled=true;return;}
            if(!BeginPointerGesture(e.GetTouchPoint(this).Position,e.OriginalSource as DependencyObject,true))return;
            gestureTouch=e.TouchDevice;e.TouchDevice.Capture(this,CaptureMode.SubTree);e.Handled=true;
        };
        PreviewTouchMove+=(_,e)=>{if(e.TouchDevice!=gestureTouch)return;MovePointerGesture(e.GetTouchPoint(this).Position);e.Handled=true;};
        PreviewTouchUp+=(_,e)=>{if(e.TouchDevice!=gestureTouch)return;MovePointerGesture(e.GetTouchPoint(this).Position);EndPointerGesture();e.Handled=true;};
        LostTouchCapture+=(_,e)=>{if(e.TouchDevice==gestureTouch)CancelPointerGesture();};
        PreviewMouseLeftButtonDown+=(_,e)=>{
            if(e.StylusDevice is not null||gestureTouch is not null)return;
            if(!BeginPointerGesture(e.GetPosition(this),e.OriginalSource as DependencyObject,false))return;
            Mouse.Capture(this,CaptureMode.SubTree);e.Handled=true;
        };
        PreviewMouseMove+=(_,e)=>{if(pointerGesture&&gestureTouch is null){MovePointerGesture(e.GetPosition(this));e.Handled=true;}};
        PreviewMouseLeftButtonUp+=(_,e)=>{if(!pointerGesture||gestureTouch is not null)return;MovePointerGesture(e.GetPosition(this));EndPointerGesture();e.Handled=true;};
        LostMouseCapture+=(_,_)=>{if(gestureTouch is null)CancelPointerGesture();};
        Deactivated+=(_,_)=>CancelPointerGesture();
    }
    private bool BeginPointerGesture(Point point,DependencyObject? source,bool nativeTouch)
    {
        if(busy||!startupComplete||managementOpen||source is null||pointerGesture)return false;
        var parents=PointerParents(source).ToArray();
        if(parents.Any(p=>p is TextBoxBase or PasswordBox or Slider or ScrollBar or ComboBox or ButtonBase))return false;
        if (parents.Contains(DesktopLibrary)) return false;
        var scroll=parents.OfType<ScrollViewer>().FirstOrDefault();
        if(nativeTouch&&scroll is not null&&scroll!=HomeScroll)return false; // Native scrolling retains control interaction and inertia.
        var navigation=parents.Any(p=>ReferenceEquals(p,HomeScroll)||ReferenceEquals(p,XmbView)||ReferenceEquals(p,BladesView)||ReferenceEquals(p,HorizonView)||ReferenceEquals(p,AdventureHost));
        var media=detailsOpen&&parents.Any(p=>ReferenceEquals(p,GalleryStage)||ReferenceEquals(p,GallerySlot));
        if(scroll is null&&!navigation&&!media)return false;
        pointerSource=source;pointerScroll=scroll==HomeScroll?null:scroll;
        pointerStart=pointerLast=point;pointerDistance=0;pointerDragged=pointerBladeChanged=false;pointerGesture=true;
        CancelHover();HidePointer();return true;
    }
    private void MovePointerGesture(Point point)
    {
        if(!pointerGesture)return;
        var total=point-pointerStart;var delta=point-pointerLast;pointerLast=point;
        if(!pointerDragged){if(total.Length<14)return;pointerDragged=true;pointerHorizontal=Math.Abs(total.X)>Math.Abs(total.Y);delta=total;}
        HidePointer();
        if(pointerScroll is not null){
            if(pointerHorizontal&&pointerScroll.ScrollableWidth>0)pointerScroll.ScrollToHorizontalOffset(pointerScroll.HorizontalOffset-delta.X);
            else pointerScroll.ScrollToVerticalOffset(pointerScroll.VerticalOffset-delta.Y);
            return;
        }
        if(adventureEnabled&&!settingsOpen&&!detailsOpen&&adventure?.CanWalk==true){touchMovement=total.Length>18?total/Math.Max(72,total.Length):default;return;}
        pointerDistance+=pointerHorizontal?delta.X:delta.Y;
        var threshold=pointerHorizontal?64d:86d;
        var steps=0;
        while(Math.Abs(pointerDistance)>=threshold&&steps++<4){
            var forward=pointerDistance<0;pointerDistance+=forward?threshold:-threshold;
            if(bladesEnabled&&!detailsOpen&&pointerHorizontal){if(!pointerBladeChanged){pointerBladeChanged=true;ChangeBlade(bladesPage+(forward?1:-1));}return;}
            if(detailsOpen&&pointerHorizontal){if(gallery.Count>0){SetDetailFocus(DetailFocus.Media);ShowMedia(Math.Clamp(galleryIndex+(forward?1:-1),0,gallery.Count-1),mediaExpanded);}continue;}
            Execute(pointerHorizontal?(forward?PadAction.Next:PadAction.Previous):(forward?PadAction.Down:PadAction.Up));
        }
    }
    private void EndPointerGesture()
    {
        var tap=pointerGesture&&!pointerDragged;var source=pointerSource;CancelPointerGesture();
        if(!tap||source is null)return;
        if(adventureEnabled&&!settingsOpen&&!detailsOpen){Execute(PadAction.Play);return;}
        if(detailsOpen&&PointerParents(source).Any(p=>ReferenceEquals(p,GalleryStage)||ReferenceEquals(p,GallerySlot))){SetDetailFocus(DetailFocus.Media);SetMediaExpanded(!mediaExpanded,true);return;}
        // Existing artwork click handlers are deferred until release, so a drag never opens a game.
        foreach(var node in PointerParents(source).OfType<UIElement>()){
            var click=new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){RoutedEvent=MouseLeftButtonDownEvent};
            node.RaiseEvent(click);if(click.Handled)break;
        }
    }
    private void CancelPointerGesture()
    {
        pointerGesture=false;pointerSource=null;pointerScroll=null;touchMovement=default;
        var touch=gestureTouch;gestureTouch=null;if(touch?.Captured==this)touch.Capture(null);
        if(Mouse.Captured==this)Mouse.Capture(null);
    }
}
