using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
namespace FakeSteam.Presentation;
public partial class LauncherWindow
{
    private int settingsAppearance=-1;
    private readonly Dictionary<(DependencyObject,DependencyProperty),object> settingsOriginals=[];
    private static SolidColorBrush SettingsBrush(string color)=>(SolidColorBrush)new BrushConverter().ConvertFromString(color)!;
    private void SetSettingsValue(DependencyObject target,DependencyProperty property,object value){
        var key=(target,property);if(!settingsOriginals.ContainsKey(key))settingsOriginals[key]=target.ReadLocalValue(property);target.SetValue(property,value);
    }
    private static IEnumerable<DependencyObject> SettingsDescendants(DependencyObject parent){
        yield return parent;foreach(var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())foreach(var node in SettingsDescendants(child))yield return node;
    }
    private void ApplySettingsAppearance(){
        var index=ThemeIndex;
        var darkBlades=index==3&&BladesWhiteTextCheck.IsChecked==true;
        var ink=SettingsBrush(index==3?(BladesWhiteTextCheck.IsChecked==true?"#FFFFFF":"#000000"):index==1?"#E5E9F2":"#FFFFFF");
        var muted=SettingsBrush(index==3?(BladesWhiteTextCheck.IsChecked==true?"#FFFFFF":"#000000"):index==1?"#C4D3EA":"#B8CDD8");
        var accent=SettingsBrush(index==3?(darkBlades?"#94CCF5":"#326592"):index==1?"#D9DFEA":"#E7F7FF");
        var control=SettingsBrush(index==3?(darkBlades?"#172C3D":"#D0E7F6"):index==1?"#182B50":index==2?"#343F5268":"#171717");
        var hover=SettingsBrush(index==3?(darkBlades?"#294D69":"#B3D9F1"):index==1?"#2B426C":index==2?"#50677F96":"#363636");
        var line=SettingsBrush(index==3?(darkBlades?"#6594B6":"#527C9B"):index==1?"#8C96AE":"#7095AABD");
        if(settingsAppearance!=index){
            foreach(var ((node,property),value) in settingsOriginals){if(value==DependencyProperty.UnsetValue)node.ClearValue(property);else node.SetValue(property,value);}
            settingsAppearance=index;
            var palette = DialogPalette.For(index);
            palette.Apply(Resources);
            SettingsPanel.Resources["ToggleOffBrush"] = palette.Tile;
            SettingsPanel.Resources["ToggleOnBrush"] = index == 0 ? SettingsBrush("#757575") : palette.Selection;
            Resources["SettingsTextBrush"]=index==0?Brushes.White:ink;Resources["SettingsControlBrush"]=control;Resources["SettingsHoverBrush"]=hover;Resources["SettingsAccentBrush"]=index==0?Brushes.White:accent;
            if(index==0)SettingsScroll.Resources.Remove(typeof(System.Windows.Controls.Primitives.ScrollBar));
            else{
                var scrollStyle=new Style(typeof(System.Windows.Controls.Primitives.ScrollBar),(Style)FindResource(typeof(System.Windows.Controls.Primitives.ScrollBar)));
                scrollStyle.Setters.Add(new Setter(Control.ForegroundProperty,ink));SettingsScroll.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)]=scrollStyle;
            }
            if(index!=0){
                var inlineNames = SettingsDescendants(consoleNamesPanel).ToHashSet();
                foreach(var node in SettingsDescendants(SettingsPanel).ToArray()){
                    if (inlineNames.Contains(node)) continue;
                    if(node is TextBlock text){var secondary=text.ReadLocalValue(TextBlock.ForegroundProperty) is SolidColorBrush brush&&brush.Color.R<220;SetSettingsValue(text,TextBlock.ForegroundProperty,secondary?muted:ink);SetSettingsValue(text,TextBlock.FontFamilyProperty,new FontFamily(index==1?"Consolas":"Segoe UI"));SetSettingsValue(text,EffectProperty,index==3?BladesMenu.LetterHalo(darkBlades):null!);}
                    if(node is Control c){SetSettingsValue(c,Control.ForegroundProperty,ink);SetSettingsValue(c,Control.FontFamilyProperty,new FontFamily(index==1?"Consolas":"Segoe UI"));}
                    if(node is Button button){SetSettingsValue(button,Control.BackgroundProperty,control);SetSettingsValue(button,Control.BorderBrushProperty,line);SetSettingsValue(button,Control.TemplateProperty,SettingsButtonTemplate(index,hover,accent));}
                    if(node is TextBox textField)SetSettingsValue(textField,TextBox.CaretBrushProperty,ink);
                    if(node is TextBox or ComboBox){SetSettingsValue(node,Control.BackgroundProperty,control);SetSettingsValue(node,Control.BorderBrushProperty,line);}
                    if(node is CheckBox check && !ReferenceEquals(check.Template, FindResource("SettingsToggle"))){
                        SetSettingsValue(check,Control.TemplateProperty,SettingsCheckTemplate(ink,control,accent));
                        SetSettingsValue(check,Control.HorizontalContentAlignmentProperty,HorizontalAlignment.Right);
                    }
                    if(node is Slider slider){SetSettingsValue(slider,Control.ForegroundProperty,accent);SetSettingsValue(slider,Control.TemplateProperty,SettingsSliderTemplate(accent,line));}
                    if(node is Border border&&border!=SettingsPanel&&border.Background is SolidColorBrush filled&&filled.Color.A>0)SetSettingsValue(border,Border.BackgroundProperty,index==3?SettingsBrush(darkBlades?"#7022374A":"#508ED0F5"):index==1?SettingsBrush("#30000000"):SettingsBrush("#182A4155"));
                }
            }
        }
        foreach(var footer in new DependencyObject[]{HomeFooter,DetailFooter}){
            foreach(var button in SettingsDescendants(footer).OfType<Button>()){button.Foreground=Brushes.White;button.Effect=bladesEnabled?BladesMenu.LetterHalo(true):null;button.Style=(Style)FindResource(bladesEnabled?"BladesPrompt":"XboxPrompt");}
            if(footer is Panel panel)panel.Background=Brushes.Transparent;
            if(bladesEnabled)foreach(var text in SettingsDescendants(footer).OfType<TextBlock>()){
                SetSettingsValue(text,TextBlock.ForegroundProperty,ink);
                SetSettingsValue(text,EffectProperty,BladesMenu.LetterHalo(darkBlades));
            }
        }
        HomeFooterSurface.Background=bladesEnabled?null:Brushes.Transparent;
        LayoutBladeFooter();
        SettingsHeading.Visibility=bladesEnabled?Visibility.Collapsed:Visibility.Visible;
        System.Windows.Documents.TextElement.SetFontFamily(SettingsPanel,new FontFamily(index==1?"Consolas":"Segoe UI"));
        SettingsPanel.BorderBrush=index==0?SettingsBrush("#373737"):index==1?new LinearGradientBrush(Color.FromRgb(245,247,251),Color.FromRgb(102,111,132),90):index==3&&BladesView.GemShading
            ? new LinearGradientBrush(Color.FromArgb(220,205,241,255),Color.FromArgb(188,29,66,102),90) :line;
        SettingsPanel.BorderThickness=new Thickness(index==1?3:index==3?2:1);
        SettingsPanel.CornerRadius=new CornerRadius(index==1?5:index==3?16:index==2?20:14);
        SettingsPanel.Effect=index==1?new DropShadowEffect{BlurRadius=0,ShadowDepth=5,Opacity=.65,Color=Colors.Black}:index==2||index==3&&BladesView.GemShading?new DropShadowEffect{BlurRadius=18,ShadowDepth=5,Direction=270,Opacity=.28,Color=Colors.Black}:null;
        SettingsPanel.Background=index switch{
            3=>new LinearGradientBrush
            {
                StartPoint = new Point(0,0), EndPoint = new Point(0,1),
                GradientStops =
                {
                    new GradientStop(darkBlades ? Color.FromRgb(49,78,103) : Color.FromRgb(196,230,250),0),
                    new GradientStop(darkBlades ? Color.FromRgb(33,58,80) : Color.FromRgb(155,201,232),.13),
                    new GradientStop(darkBlades ? Color.FromRgb(24,46,65) : Color.FromRgb(110,158,195),1)
                }
            },
            1=>new LinearGradientBrush(Color.FromRgb(11,23,148),Color.FromRgb(0,0,47),90),
            2=>new LinearGradientBrush(Color.FromArgb(170,39,59,77),Color.FromArgb(150,15,27,44),90),
            _=>SettingsBrush("#F2101010")};
        if(index==3){if(!BladesView.GemShading)SettingsPanel.Background=SettingsBrush(darkBlades?"#243E52":"#9EC9E6");SettingsPanel.Background.Opacity=BladesView.PaneOpacity;}
        TextOptions.SetTextRenderingMode(SettingsPanel,index==1?TextRenderingMode.Aliased:TextRenderingMode.Auto);
        for (var i = 0; i < settingsCategoryButtons.Count; i++)
        {
            var tab = settingsCategoryButtons[i];
            tab.Background = i == settingsCategory ? hover : control;
            tab.BorderBrush = i == settingsCategory && settingsRailFocused && settingsRailAction == SettingsRailAction.None ? accent : line;
        }
        if(index!=0&&settingsOpen)foreach(var row in SettingsDescendants(SettingsPanel).OfType<Border>().Where(b=>b.Name.EndsWith("Row",StringComparison.Ordinal))){
            var selected=row.BorderBrush==Brushes.White;SetSettingsValue(row,Border.BackgroundProperty,selected?hover:Brushes.Transparent);if(selected)row.BorderBrush=accent;
        }
    }
    private static ControlTemplate SettingsButtonTemplate(int theme,Brush hover,Brush accent){
        var border=new FrameworkElementFactory(typeof(Border));border.Name="Surface";border.SetValue(Border.CornerRadiusProperty,new CornerRadius(theme==1?0:theme==3?12:8));
        border.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));border.SetValue(Border.BorderBrushProperty,new TemplateBindingExtension(Control.BorderBrushProperty));border.SetValue(Border.BorderThicknessProperty,new TemplateBindingExtension(Control.BorderThicknessProperty));
        var content=new FrameworkElementFactory(typeof(ContentPresenter));content.SetValue(FrameworkElement.HorizontalAlignmentProperty,new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));content.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);content.SetValue(FrameworkElement.MarginProperty,new TemplateBindingExtension(Control.PaddingProperty));border.AppendChild(content);
        var template=new ControlTemplate(typeof(Button)){VisualTree=border};var hot=new Trigger{Property=IsMouseOverProperty,Value=true};hot.Setters.Add(new Setter(Border.BackgroundProperty,hover,"Surface"));template.Triggers.Add(hot);var disabled=new Trigger{Property=IsEnabledProperty,Value=false};disabled.Setters.Add(new Setter(OpacityProperty,.4));template.Triggers.Add(disabled);return template;
    }
    private static ControlTemplate SettingsSliderTemplate(Brush accent,Brush line){
        var xml=$$"""
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="Slider">
          <Grid MinHeight="24">
            <Grid.Resources><Style x:Key="Page" TargetType="RepeatButton"><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="RepeatButton"><Border Background="Transparent"/></ControlTemplate></Setter.Value></Setter></Style></Grid.Resources>
            <Border Height="3" VerticalAlignment="Center" Background="{{line}}" CornerRadius="1"/>
            <Track x:Name="PART_Track" Minimum="{TemplateBinding Minimum}" Maximum="{TemplateBinding Maximum}" Value="{TemplateBinding Value}">
              <Track.DecreaseRepeatButton><RepeatButton Style="{StaticResource Page}" Command="Slider.DecreaseLarge"/></Track.DecreaseRepeatButton>
              <Track.Thumb><Thumb Width="13" Height="22"><Thumb.Template><ControlTemplate TargetType="Thumb"><Border Background="{{accent}}" BorderBrush="{{line}}" BorderThickness="1"/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
              <Track.IncreaseRepeatButton><RepeatButton Style="{StaticResource Page}" Command="Slider.IncreaseLarge"/></Track.IncreaseRepeatButton>
            </Track>
          </Grid>
        </ControlTemplate>
        """;
        return (ControlTemplate)System.Windows.Markup.XamlReader.Parse(xml);
    }
    private ControlTemplate SettingsCheckTemplate(Brush ink,Brush control,Brush accent)=>(ControlTemplate)FindResource("ToggleSwitchTemplate");
}
