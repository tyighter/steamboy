using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
namespace FakeSteam.Presentation;

// A small moving window of posters keeps large collections responsive while scrolling in pixels.
internal sealed class BladePosterGrid : Grid
{
    private static readonly DependencyProperty OffsetProperty=DependencyProperty.Register(nameof(Offset),typeof(double),typeof(BladePosterGrid),new PropertyMetadata(0d,(o,_)=>((BladePosterGrid)o).UpdateOffset()));
    internal double Offset {get=>(double)GetValue(OffsetProperty);private set=>SetValue(OffsetProperty,value);}
    private readonly Canvas viewport=new(){ClipToBounds=true};
    private readonly TranslateTransform rowOffset=new();
    private readonly Canvas rows;
    private readonly TranslateTransform selectorOffset=new();
    private readonly Border selector;
    private readonly ScrollBar bar=new(){Orientation=Orientation.Vertical,Foreground=new SolidColorBrush(Color.FromRgb(66,87,37)),Width=18,Margin=new Thickness(0,4,0,4)};
    private readonly Button upArrow=Arrow(false),downArrow=Arrow(true);
    private readonly Dictionary<int,FrameworkElement> views=[];
    private IReadOnlyList<BladeTile> items=[];
    private Func<BladeTile,bool,FrameworkElement>? make;
    private string context="";
    private int selected=-1;
    private double pitch=300,cardHeight=240,target;
    private int firstVisible=-1,lastVisible=-1;
    private bool labels,syncing;
    internal Brush TextInk {get;set;}=Brushes.Black;
    internal bool ListMode {get;set;}
    internal Action<double>? ListOffsetChanged {get;set;}
    internal bool CenterGrid {get;init;}
    internal double ColumnPitch {get;set;}=195;
    internal const double ListVerticalInset = 6;
    private double ViewHeight=>Math.Max(0,Height-(ListMode?2*ListVerticalInset:0));
    internal int Columns=>ListMode?1:Math.Max(1,(int)Math.Floor((Width-24)/ColumnPitch));
    internal event Action<int>? Chosen, ManageRequested;
    internal FrameworkElement? ArtworkElement(int index) =>
        views.GetValueOrDefault(index) is Canvas cell ? cell.Children[0] as FrameworkElement : null;
    internal BladePosterGrid(){
        Width=1400;Height=780;ColumnDefinitions.Add(new ColumnDefinition());ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(24)});
        rows=new Canvas{RenderTransform=rowOffset};viewport.Children.Add(rows);
        selector=new Border{Visibility=Visibility.Collapsed,IsHitTestVisible=false,RenderTransform=selectorOffset,
            CornerRadius=new CornerRadius(4),BorderThickness=new Thickness(4),BorderBrush=Brushes.White,
            Child=new Border{BorderThickness=new Thickness(3),BorderBrush=new SolidColorBrush(Color.FromRgb(104,148,29))}};
        SetZIndex(selector,3);rows.Children.Add(selector);
        Children.Add(viewport);SetColumn(bar,1);Children.Add(bar);
        SetColumnSpan(upArrow,2);SetColumnSpan(downArrow,2);Children.Add(upArrow);Children.Add(downArrow);
        upArrow.Click+=(_,e)=>{Scroll(target-pitch,true);e.Handled=true;};downArrow.Click+=(_,e)=>{Scroll(target+pitch,true);e.Handled=true;};
        bar.ValueChanged+=(_,e)=>{if(syncing)return;BeginAnimation(OffsetProperty,null);target=e.NewValue;Offset=target;};
        MouseWheel+=(_,e)=>{Scroll(target-e.Delta/120d*pitch*.65,true);e.Handled=true;};
    }
    internal void Configure(string key,IReadOnlyList<BladeTile> source,int focus,double rowPitch,double artworkHeight,bool showLabels,Func<BladeTile,bool,FrameworkElement> factory,bool animate){
        if(context!=key){context=key;make=null;foreach(var view in views.Values)rows.Children.Remove(view);views.Clear();BeginAnimation(OffsetProperty,null);target=0;Offset=0;selected=-1;selector.Visibility=Visibility.Collapsed;}
        ColumnDefinitions[1].Width=new GridLength(ListMode?0:24);viewport.Margin=new Thickness(0,ListMode?ListVerticalInset:0,0,ListMode?ListVerticalInset:0);viewport.ClipToBounds=!ListMode;viewport.Clip=ListMode?new RectangleGeometry(new Rect(-16,0,Width+40,ViewHeight)):null;
        items=source;pitch=rowPitch;cardHeight=artworkHeight+14;labels=showLabels;make=factory;
        firstVisible=lastVisible=-1;
        var extent=Math.Max(0,Math.Ceiling(items.Count/(double)Columns)*pitch-ViewHeight);
        syncing=true;bar.Maximum=extent;bar.ViewportSize=ViewHeight;bar.Visibility=!ListMode&&extent>0?Visibility.Visible:Visibility.Collapsed;syncing=false;
        UpdateSelection(focus,animate);
    }
    internal void Select(int focus,bool animate)
    {
        if(focus!=selected)UpdateSelection(focus,animate);
    }
    internal void RefreshSquareArtwork(Game game)
    {
        var affected = views.Keys.Where(index => items.ElementAtOrDefault(index)?.Game?.Key == game.Key).ToArray();
        if (affected.Length == 0 || make is null) return;
        foreach (var index in affected) Remove(index);
        RenderRows(firstVisible, lastVisible);
        if (CenterGrid) PositionSelector(false);
    }
    private void UpdateSelection(int focus,bool animate)
    {
        var old=selected;selected=focus;
        if(!CenterGrid&&old!=selected){Remove(old);Remove(selected);firstVisible=lastVisible=-1;}
        var edge=ListMode?0:20;var leading=ListMode?0:12;var position=focus<0?0:Math.Clamp(target,0,bar.Maximum);
        if(focus>=0&&focus<items.Count){var top=focus/Columns*pitch;var bottom=top+cardHeight+(labels?30:0);if(top<position+leading)position=Math.Max(0,top-leading);else if(bottom>position+ViewHeight-edge)position=bottom-ViewHeight+edge;}
        Scroll(position,animate);UpdateOffset();
        if(CenterGrid)PositionSelector(animate);
    }
    private void PositionSelector(bool animate)
    {
        if(!views.TryGetValue(selected,out var view)){selector.Visibility=Visibility.Collapsed;return;}
        animate&=selector.Visibility==Visibility.Visible;
        selector.Width=view.Width;selector.Height=cardHeight;
        CarouselMotion.To(selectorOffset,TranslateTransform.XProperty,Canvas.GetLeft(view),animate);
        CarouselMotion.To(selectorOffset,TranslateTransform.YProperty,Canvas.GetTop(view),animate);
        selector.Visibility=Visibility.Visible;
    }
    private void Scroll(double value,bool animate){
        var destination=Math.Clamp(value,0,bar.Maximum);
        if(destination==target)return;
        target=destination;
        var current=Offset;
        if(animate&&CarouselMotion.Enabled&&Math.Abs(current-target)>.5)
        {
            BeginAnimation(OffsetProperty,new DoubleAnimation(current,target,TimeSpan.FromMilliseconds(230))
                {EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop});
            Offset=target;
        }
        else {BeginAnimation(OffsetProperty,null);Offset=target;}
    }
    private void UpdateOffset(){
        if(make is null)return;
        var offset=Offset;
        rowOffset.Y=-offset;
        if(ListMode)ListOffsetChanged?.Invoke(offset);
        var first=Math.Max(0,((int)Math.Floor(offset/pitch)-1)*Columns);var last=Math.Min(items.Count,((int)Math.Ceiling((offset+ViewHeight)/pitch)+1)*Columns);
        if(first!=firstVisible||last!=lastVisible){firstVisible=first;lastVisible=last;RenderRows(first,last);}
        upArrow.Visibility=ListMode&&offset>.5?Visibility.Visible:Visibility.Collapsed;
        downArrow.Visibility=ListMode&&offset<bar.Maximum-.5?Visibility.Visible:Visibility.Collapsed;
        syncing=true;bar.Value=Math.Clamp(offset,0,bar.Maximum);syncing=false;
    }
    private void RenderRows(int first,int last){
        foreach(var index in views.Keys.Where(i=>i<first||i>=last).ToArray())Remove(index);
        for(var i=first;i<last;i++){
            if(!views.TryGetValue(i,out var view)){
                var index=i;var poster=make!(items[i],!CenterGrid&&i==selected);
                var cell=new Canvas{Width=CenterGrid?poster.Width:ListMode?Width:190,Height=pitch};
                cell.Children.Add(poster);
                if(labels){var title=new TextBlock{Text=items[i].Title,Width=185,FontSize=18,Foreground=TextInk,Effect=BladesMenu.LetterHalo(TextInk==Brushes.White),TextTrimming=TextTrimming.CharacterEllipsis};Canvas.SetTop(title,cardHeight+5);cell.Children.Add(title);}
                if (items[i].Game is not null)
                    cell.MouseRightButtonDown += (_, e) => { e.Handled = true; ManageRequested?.Invoke(index); };
                cell.MouseLeftButtonDown+=(_,e)=>{Chosen?.Invoke(index);e.Handled=true;};view=cell;views[i]=view;rows.Children.Add(view);
            }
            var column = i % Columns;
            var left = column * ColumnPitch;
            if (CenterGrid)
            {
                var gridColumns = Math.Min(Columns, items.Count);
                var gridWidth = (gridColumns - 1) * ColumnPitch + view.Width;
                left += (Width - ColumnDefinitions[1].Width.Value - gridWidth) / 2;
            }
            Panel.SetZIndex(view,!CenterGrid&&i==selected?2:0);Canvas.SetLeft(view,left);Canvas.SetTop(view,i/Columns*pitch);
        }
    }
    private static Button Arrow(bool down){
        var shape=new System.Windows.Shapes.Path{Data=Geometry.Parse(down?"M 0,0 L 12,0 6,7 Z":"M 0,7 L 12,7 6,0 Z"),Fill=new SolidColorBrush(Color.FromArgb(185,224,250,194)),Stroke=new SolidColorBrush(Color.FromArgb(115,23,55,12)),StrokeThickness=.7,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        var root=new FrameworkElementFactory(typeof(ContentPresenter));root.SetValue(HorizontalAlignmentProperty,HorizontalAlignment.Center);root.SetValue(VerticalAlignmentProperty,VerticalAlignment.Center);
        return new Button{Content=shape,Width=38,Height=16,HorizontalAlignment=HorizontalAlignment.Right,
            VerticalAlignment=down?VerticalAlignment.Bottom:VerticalAlignment.Top,Margin=new Thickness(0,0,6,0),
            RenderTransform=new TranslateTransform(0,down?24:-21),
            Background=Brushes.Transparent,Template=new ControlTemplate(typeof(Button)){VisualTree=root},Focusable=false,Visibility=Visibility.Collapsed,Cursor=Cursors.Hand,ToolTip=down?"Scroll down":"Scroll up"};
    }
    private void Remove(int index){if(views.Remove(index,out var view))rows.Children.Remove(view);}
}
