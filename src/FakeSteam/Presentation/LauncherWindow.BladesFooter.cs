using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
namespace FakeSteam.Presentation;
public partial class LauncherWindow
{
    private readonly WrapPanel bladeSecondaryPrompts=new(){HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
    private BladePromptLayout? bladeHomePrompts,bladeDetailPrompts;
    private readonly (Grid Root, (Button Source, Button Copy)[] Buttons)?[] bladeFooterCopies = new (Grid, (Button, Button)[])?[3];
    private int liveBladeFooter = -1;

    private static Grid BuildBladePromptGrid(WrapPanel center)
    {
        var root = new Grid { Height = 68 };
        root.ColumnDefinitions.Add(new ColumnDefinition());
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        root.ColumnDefinitions.Add(new ColumnDefinition());
        foreach (var alignment in new[] { HorizontalAlignment.Left, HorizontalAlignment.Right })
        {
            var side = new Grid { HorizontalAlignment = alignment };
            side.RowDefinitions.Add(new RowDefinition());
            side.RowDefinitions.Add(new RowDefinition());
            Grid.SetColumn(side, alignment == HorizontalAlignment.Left ? 0 : 2);
            root.Children.Add(side);
        }
        var middle = new Viewbox { Child = center, StretchDirection = StretchDirection.DownOnly, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(middle, 1);
        root.Children.Add(middle);
        return root;
    }

    private static void PutBladePrompt(Grid root, WrapPanel center, Button button)
    {
        var tag = button.Tag as string;
        if (tag is not ("A" or "B" or "X" or "Y"))
        {
            center.Children.Add(button);
            return;
        }
        var right = tag is "A" or "B";
        var side = (Grid)root.Children[right ? 1 : 0];
        side.Children.Add(button);
        Grid.SetRow(button, tag is "Y" or "B" ? 0 : 1);
        button.HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        button.Margin = tag == "Y" ? new Thickness(22,0,0,0) : tag == "B" ? new Thickness(0,0,22,0) : new Thickness();
    }

    private sealed class BladePromptLayout
    {
        internal readonly Grid Root;
        internal readonly Viewbox View;
        internal IEnumerable<Button> Buttons => buttons.Select(entry => entry.Button);
        private readonly DockPanel owner;
        private readonly (Button Button,Panel Parent,int Index,object Margin,object Align)[] buttons;
        private readonly (UIElement Node,Dock Dock)[] docks;
        private readonly Panel commands;
        private bool active;
        internal BladePromptLayout(DockPanel footer,Panel original,WrapPanel center){
            owner=footer;commands=original;
            buttons=original.Children.OfType<Button>().Select((b,i)=>(b,original,i,b.ReadLocalValue(MarginProperty),b.ReadLocalValue(HorizontalAlignmentProperty))).ToArray();
            docks=footer.Children.Cast<UIElement>().Select(n=>(n,DockPanel.GetDock(n))).ToArray();
            Root=BuildBladePromptGrid(center);
            View=new Viewbox{Child=Root,Stretch=Stretch.Uniform,StretchDirection=StretchDirection.DownOnly,HorizontalAlignment=HorizontalAlignment.Stretch};
            Attach=()=>{foreach(var (button,parent,_,_,_) in buttons){parent.Children.Remove(button);PutBladePrompt(Root,center,button);}};
        }
        private readonly Action Attach;
        internal void Apply(bool enabled,double width,double scale){
            if(enabled&&!active){Attach();commands.Visibility=Visibility.Collapsed;foreach(var (node,_) in docks)DockPanel.SetDock(node,Dock.Top);owner.Children.Add(View);active=true;}
            if(!enabled&&active){
                foreach(var (button,parent,index,margin,align) in buttons){if(button.Parent is Panel old)old.Children.Remove(button);parent.Children.Insert(Math.Min(index,parent.Children.Count),button);Restore(button,MarginProperty,margin);Restore(button,HorizontalAlignmentProperty,align);}
                owner.Children.Remove(View);commands.Visibility=Visibility.Visible;foreach(var (node,dock) in docks)DockPanel.SetDock(node,dock);active=false;
            }
            if(enabled){Root.Width=Math.Max(1,width/scale);((Viewbox)Root.Children[2]).MaxWidth=Root.Width*.58;View.Height=68*scale;}
        }
        private static void Restore(DependencyObject node,DependencyProperty property,object value){if(value==DependencyProperty.UnsetValue)node.ClearValue(property);else node.SetValue(property,value);}
    }

    private void UpdateBladeFooterCopy(int page)
    {
        if (bladeHomePrompts is null) return;
        if (liveBladeFooter != page) FreezeBladeFooterCopy();
        if (bladeFooterCopies[page] is null)
        {
            var center = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
            var root = BuildBladePromptGrid(center);
            var buttons = bladeHomePrompts.Buttons.Select(source =>
            {
                var copy = new Button { Style = (Style)FindResource("BladesPrompt"), Tag = source.Tag,
                    Focusable = false, Effect = BladesMenu.LetterHalo(true) };
                copy.SetBinding(PromptInput.KeyLabelProperty, new Binding { Path = new PropertyPath("(0)", PromptInput.KeyLabelProperty), Source = source });
                copy.Click += (_, _) => source.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, source));
                PutBladePrompt(root, center, copy);
                return (Source: source, Copy: copy);
            }).ToArray();
            bladeFooterCopies[page] = (root, buttons);
        }
        var (guide, copies) = bladeFooterCopies[page]!.Value;
        if (liveBladeFooter != page)
        {
            foreach (var (source, copy) in copies)
            {
                copy.Focusable = source.Focusable;
                copy.SetBinding(ContentControl.ContentProperty, new Binding(nameof(Button.Content)) { Source = source });
                copy.SetBinding(VisibilityProperty, new Binding(nameof(Button.Visibility)) { Source = source });
                copy.SetBinding(IsEnabledProperty, new Binding(nameof(Button.IsEnabled)) { Source = source });
            }
            liveBladeFooter = page;
        }
        BladesView.SetFooterGuide(page, guide);
    }

    private void FreezeBladeFooterCopy()
    {
        if (liveBladeFooter < 0) return;
        foreach (var (_, copy) in bladeFooterCopies[liveBladeFooter]!.Value.Buttons)
        {
            copy.Focusable = false;
            var content = copy.Content;
            var visibility = copy.Visibility;
            var enabled = copy.IsEnabled;
            copy.Content = content;
            copy.Visibility = visibility;
            copy.IsEnabled = enabled;
        }
        liveBladeFooter = -1;
    }

    private void LayoutBladeFooter(){
        var scale=Math.Max(.1,Math.Min(ActualWidth/1920,ActualHeight/1080));
        var useBlades = bladesEnabled && !desktopMode;
        if(useBlades){
            bladeHomePrompts??=new BladePromptLayout(HomeFooter,HomePrompts,bladeSecondaryPrompts);
            bladeDetailPrompts??=new BladePromptLayout(DetailFooter,DetailPrompts,new WrapPanel{HorizontalAlignment=HorizontalAlignment.Center});
            HomeFooterSurface.Margin=new Thickness((224+bladesPage*84)*scale,0,(350-bladesPage*84)*scale,-16*scale);
            HomeFooterSurface.CornerRadius=new CornerRadius(22,22,0,0);HomeFooterSurface.Padding=new Thickness(16*scale,12*scale,16*scale,24*scale);
            HomeFooter.Height=double.NaN;HomeFooter.MinHeight=68*scale;HomeFooter.Clip=null;
        }else{
            HomeFooterSurface.Margin=new Thickness(38,0,38,28);HomeFooterSurface.CornerRadius=new CornerRadius(0);HomeFooterSurface.Padding=new Thickness(0);HomeFooter.Height=double.NaN;HomeFooter.MinHeight=0;HomeFooter.Clip=null;
        }
        HomeFooterSurface.Clip=null;
        HomeFooterSurface.IsHitTestVisible=!useBlades;
        var width=Math.Max(1,ActualWidth-HomeFooterSurface.Margin.Left-HomeFooterSurface.Margin.Right-HomeFooterSurface.Padding.Left-HomeFooterSurface.Padding.Right);
        bladeHomePrompts?.Apply(useBlades,width,scale);
        if(bladeHomePrompts is not null)bladeHomePrompts.View.Visibility=useBlades?Visibility.Collapsed:Visibility.Visible;
        if(useBlades)UpdateBladeFooterCopy(bladesPage);
        else FreezeBladeFooterCopy();
        bladeDetailPrompts?.Apply(useBlades,DetailFooter.ActualWidth>1?DetailFooter.ActualWidth:ActualWidth-80,scale);
    }
}
