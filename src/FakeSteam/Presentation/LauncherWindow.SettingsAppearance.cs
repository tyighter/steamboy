using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
namespace FakeSteam.Presentation;
public partial class LauncherWindow
{
    private int settingsAppearance=-1;
    private Brush settingsRowFill = Brushes.Transparent, settingsFocusFill = Brushes.Transparent;
    private (Brush Control, Brush Hover, Brush Line, Brush Accent) settingsColors;
    private readonly Dictionary<(DependencyObject,DependencyProperty),object> settingsOriginals=[];
    private static SolidColorBrush SettingsBrush(string color)=>(SolidColorBrush)new BrushConverter().ConvertFromString(color)!;
    private void SetSettingsValue(DependencyObject target,DependencyProperty property,object value){
        var key=(target,property);if(!settingsOriginals.ContainsKey(key))settingsOriginals[key]=target.ReadLocalValue(property);target.SetValue(property,value);
    }
    private static IEnumerable<DependencyObject> SettingsDescendants(DependencyObject parent){
        yield return parent;foreach(var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())foreach(var node in SettingsDescendants(child))yield return node;
    }
    private void ApplySettingsAppearance(){
        var index = desktopMode ? 0 : ThemeIndex;
        var switchSettings = index == 5;
        var appearance = desktopMode ? -2 : switchSettings && switchDark ? 6 : index;
        if(settingsAppearance!=appearance){
            var darkBlades=index==3&&BladesWhiteTextCheck.IsChecked==true;
            var palette = index == 0 ? DialogPalette.For(0) : MenuPalette;
            var ink = index == 3 && !darkBlades ? Brushes.Black : palette.Ink;
            var muted = index == 3 ? ink : palette.Muted;
            var accent = palette.Accent;
            var control = palette.Tile;
            var hover = palette.Selection;
            var line = palette.Line;
            settingsColors = (control, hover, line, accent);
            settingsRowFill = index switch { 0 => SettingsBrush("#162738"), 4 => SettingsBrush("#DE0D2418"), _ => Brushes.Transparent };
            settingsFocusFill = index switch { 0 => SettingsBrush("#204561"), 2 => SettingsBrush("#2144AAFF"), _ => hover };
            foreach(var ((node,property),value) in settingsOriginals){if(value==DependencyProperty.UnsetValue)node.ClearValue(property);else node.SetValue(property,value);}
            settingsOriginals.Clear();
            settingsAppearance=appearance;
            PromptInput.SetSolidGlyphs(this, index == 5);
            Resources[typeof(Button)] = FindResource(index switch { 0 => "LauncherStandardButton", 2 => "LauncherXmbButton", _ => "LauncherLegacyButton" });
            palette.Apply(Resources);
            // Leave the Switch clock and the Blades branding clear.
            HomeUpdateHost.HorizontalAlignment = index is 3 or 5 ? HorizontalAlignment.Center : HorizontalAlignment.Right;
            HomeUpdateHost.Margin = index is 3 or 5 ? new Thickness(0) : new Thickness(0, 0, 24, 0);
            HomeUpdateFlag.FontFamily = new FontFamily(index == 1 ? "Consolas" : "Segoe UI");
            StandardControls.ApplyPalette(Resources, index);
            SettingsPanel.Resources["SettingsFocusTheme"] = index;
            if (index is 3 or 4 or 5) SettingsPanel.Resources[typeof(Button)] = StandardControls.MenuButton;
            else SettingsPanel.Resources.Remove(typeof(Button));
            foreach (var overlay in new[] { MatchPicker, ScreenshotReview })
                overlay.Resources["PromptInk"] = palette.Ink;
            Resources["ToggleRadius"] = new CornerRadius(index == 4 ? 0 : 10);
            Resources["ToggleOn"] = index == 1 ? SettingsBrush("#67B4C3") : hover;
            Resources["ToggleThumb"] = index == 1 || index == 3 && !darkBlades ? Brushes.Black : Brushes.White;
            Resources["SettingsPickerRadius"] = index is 1 or 2 or 4 ? new CornerRadius(0) : palette.Radius;
            Resources["CategoryRadius"] = index is 2 or 5 ? new CornerRadius(0) : palette.Radius;
            Resources["SettingsCapsuleRadius"] = index == 1 ? new CornerRadius(17) : palette.Radius;
            Resources["SettingsTextBrush"]=index==0?Brushes.White:ink;Resources["SettingsControlBrush"]=control;Resources["SettingsHoverBrush"]=hover;Resources["SettingsAccentBrush"]=index==0?Brushes.White:accent;
            if (index == 0)
            {
                SetSettingsValue(SettingsUpdateFlag, Control.BackgroundProperty, StandardControls.Primary);
                SetSettingsValue(SettingsUpdateFlag, Control.BorderBrushProperty, Brushes.Transparent);
                SetSettingsValue(SettingsUpdateText, TextBlock.ForegroundProperty, Brushes.White);
            }
            if(!desktopMode){
                var inlineNames = SettingsDescendants(consoleNamesPanel).ToHashSet();
                var buttonTemplate = SettingsButtonTemplate(index,hover,accent);
                var sliderTemplate = SettingsSliderTemplate(accent,line);
                var font = new FontFamily(index switch { 1 => "Consolas", 2 => "Segoe UI Semilight", _ => "Segoe UI" });
                foreach(var node in SettingsDescendants(SettingsPanel).ToArray()){
                    if (inlineNames.Contains(node)) continue;
                    if(node is TextBlock text){var secondary=text.ReadLocalValue(TextBlock.ForegroundProperty) is SolidColorBrush brush&&brush.Color.R<220;SetSettingsValue(text,TextBlock.ForegroundProperty,secondary?muted:ink);SetSettingsValue(text,TextBlock.FontFamilyProperty,font);SetSettingsValue(text,EffectProperty,index==3?BladesMenu.LetterHalo(darkBlades):null!);}
                    if(node is Control c){SetSettingsValue(c,Control.ForegroundProperty,ink);SetSettingsValue(c,Control.FontFamilyProperty,font);}
                    if (node is Button button)
                    {
                        SetSettingsValue(button, Control.BackgroundProperty, button == SettingsUpdateFlag ? hover : control);
                        SetSettingsValue(button, Control.BorderBrushProperty, index is 0 or 2 or 5 ? Brushes.Transparent : line);
                        SetSettingsValue(button, Control.TemplateProperty, buttonTemplate);
                        if (index == 5) SetSettingsValue(button, Control.ForegroundProperty, accent);
                    }
                    if (node is CheckBox && index is 2 or 5)
                        SetSettingsValue(node, Control.TemplateProperty, FindResource("SettingsValueToggle"));
                    if(node is TextBox textField)SetSettingsValue(textField,TextBox.CaretBrushProperty,ink);
                    if(node is TextBox or ComboBox){SetSettingsValue(node,Control.BackgroundProperty,index == 3 ? palette.Inset : control);SetSettingsValue(node,Control.BorderBrushProperty,line);}
                    if(node is Slider slider){SetSettingsValue(slider,Control.ForegroundProperty,accent);SetSettingsValue(slider,Control.TemplateProperty,sliderTemplate);}
                    if(node is Border border&&border!=SettingsPanel&&border.Background is SolidColorBrush filled&&filled.Color.A>0)SetSettingsValue(border,Border.BackgroundProperty,index==3?SettingsBrush(darkBlades?"#7022374A":"#508ED0F5"):index==1?SettingsBrush("#30000000"):SettingsBrush("#182A4155"));
                }
            }
            foreach(var footer in new DependencyObject[]{HomeFooter,DetailFooter}){
                foreach(var button in SettingsDescendants(footer).OfType<Button>()){button.Foreground=switchSettings && footer == DetailFooter ? ink : Brushes.White;button.Effect=bladesEnabled?BladesMenu.LetterHalo(true):null;button.Style=(Style)FindResource(bladesEnabled?"BladesPrompt":"XboxPrompt");}
                if(footer is Panel panel)panel.Background=Brushes.Transparent;
                if(bladesEnabled)foreach(var text in SettingsDescendants(footer).OfType<TextBlock>()){
                    SetSettingsValue(text,TextBlock.ForegroundProperty,ink);
                    SetSettingsValue(text,EffectProperty,BladesMenu.LetterHalo(darkBlades));
                }
            }
            HomeFooterSurface.Background=bladesEnabled?null:Brushes.Transparent;
            SettingsHeading.Visibility=bladesEnabled&&!desktopMode?Visibility.Collapsed:Visibility.Visible;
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
                2=>Gradient("#DF122F52","#EA06162F"),
                4=>Brushes.Transparent,
                0=>palette.Surface,
                _=>SettingsBrush("#F2101010")};
            if(index==3){if(!BladesView.GemShading)SettingsPanel.Background=SettingsBrush(darkBlades?"#243E52":"#9EC9E6");SettingsPanel.Background.Opacity=BladesView.PaneOpacity;}
            if (!desktopMode && index != 1) StyleMenuSettings(index, palette);
            if (switchSettings) ApplySwitchSettingsLayout(ink, line);
            TextOptions.SetTextRenderingMode(SettingsPanel,index==1?TextRenderingMode.Aliased:TextRenderingMode.Auto);
            if (desktopMode) ApplyDesktopSettingsAppearance();
        }
        LayoutBladeFooter();
        if (!settingsOpen) return;
        if (desktopMode || index is 0 or 2 or 4 or 5)
            DesktopSettingsCategoryTitle.Text = avatarModsVisible ? "Avatar > Avatar mods" : settingsGroups[settingsCategory].Name;
        var focus = (Brush)Resources["DialogFocus"];
        for (var i = 0; i < settingsCategoryButtons.Count; i++)
        {
            var tab = settingsCategoryButtons[i];
            var selected = i == settingsCategory;
            var focused = selected && settingsRailFocused && settingsRailAction == SettingsRailAction.None;
            tab.Background = selected ? settingsColors.Hover : settingsColors.Control;
            tab.BorderBrush = focused ? focus : index is 0 or 2 or 5 ? Brushes.Transparent : settingsColors.Line;
            if (desktopMode || index == 1) continue;
            tab.BorderThickness = new Thickness(2);
            if (index == 2)
            {
                tab.Background = tab.BorderBrush = Brushes.Transparent;
                SetSettingsValue(tab, OpacityProperty, selected ? 1d : .68d);
                SetSettingsValue(tab, EffectProperty, focused ? XmbMenu.ColumnSelectionGlow : null!);
                SetSettingsValue(tab, Control.FontSizeProperty, focused ? 22d : 20d);
            }
            if (index == 5)
            {
                if (!selected) tab.Background = Brushes.Transparent;
                tab.Foreground = selected ? settingsColors.Accent : (Brush)Resources["DialogInk"];
                tab.BorderThickness = new Thickness(4, 0, 0, 0);
            }
        }
        if (desktopMode || index == 1) return;
        foreach (var (key, row) in settingsGroups[settingsCategory].Rows)
        {
            if (row.Visibility != Visibility.Visible || key is SettingsRow.ConsoleNames or SettingsRow.RecompGames) continue;
            var selected = !settingsRailFocused && key == settingsRow;
            SetSettingsValue(row, Border.BackgroundProperty, selected ? settingsFocusFill : settingsRowFill);
            var edge = index switch
            {
                2 => new Thickness(3,0,0,0),
                5 => selected ? new Thickness(2) : new Thickness(0,0,0,1),
                _ => new Thickness(2)
            };
            SetSettingsValue(row, Border.BorderThicknessProperty, edge);
            row.BorderBrush = selected ? focus : switchSettings ? settingsColors.Line : Brushes.Transparent;
        }
    }

    private void StyleMenuSettings(int index, DialogPalette palette)
    {
        // Use the category labels as keys so adding or rearranging a section keeps its icon.
        foreach (var tab in settingsCategoryButtons)
        {
            var icon = tab.Content switch
            {
                "Appearance" => "\uE790", "Wallpaper & trailers" => "\uE91B", "Sound" => "\uE767",
                "Screenshots" => "\uE722", "Library" => "\uE8F1", "Recomp Launcher" => "\uE768",
                "Console collections" => "\uE8B7", "Avatar" => "\uE77B", _ => "\uE713"
            };
            SetSettingsValue(tab, TagProperty, icon);
            SetSettingsValue(tab, Control.TemplateProperty, FindResource("SettingsCategory"));
            SetSettingsValue(tab, Control.PaddingProperty, new Thickness(14,8,12,8));
            SetSettingsValue(tab, Control.ForegroundProperty, palette.Ink);
        }
        SetSettingsValue(SettingsCategoryLayout.ColumnDefinitions[0], ColumnDefinition.WidthProperty, new GridLength(304));
        if (index != 3)
        {
            SetSettingsValue(DesktopSettingsCategoryTitle, VisibilityProperty, Visibility.Visible);
            SetSettingsValue(DesktopSettingsCategoryTitle, TextBlock.FontSizeProperty, index == 2 ? 28d : 23d);
            SetSettingsValue(DesktopSettingsCategoryTitle, TextBlock.ForegroundProperty, palette.Accent);
            SetSettingsValue(DesktopSettingsCategoryTitle, TextBlock.FontWeightProperty, index is 2 or 4 ? FontWeights.Light : FontWeights.SemiBold);
        }
        if (index is 0 or 2 or 4)
        {
            SetSettingsValue(SettingsOverlay, MarginProperty, new Thickness(40,24,40,78));
            SetSettingsValue(SettingsPanel, Border.PaddingProperty, new Thickness(24,16,24,18));
            SetSettingsValue(SettingsHeading, TextBlock.FontSizeProperty, index == 4 ? 42d : 34d);
        }
        if (index == 2)
        {
            SettingsPanel.BorderThickness = new Thickness(0);
            SettingsPanel.CornerRadius = new CornerRadius(0);
            SetSettingsValue(SettingsOverlay, MarginProperty, new Thickness(0,0,0,70));
            SetSettingsValue(SettingsPanel, Border.PaddingProperty, new Thickness(52,32,52,16));
            SetSettingsValue(SettingsShade, Border.BackgroundProperty, SettingsBrush("#A306152D"));
            SetSettingsValue(SettingsHeading, EffectProperty, XmbMenu.ColumnSelectionGlow);
        }
        if (index == 4)
        {
            SetSettingsValue(SettingsLandscape, VisibilityProperty, Visibility.Visible);
            SettingsPanel.BorderThickness = new Thickness(0);
            SetSettingsValue(SettingsCategoryLayout, Panel.BackgroundProperty, SettingsBrush("#8F101C13"));
            SetSettingsValue(SettingsNavigationPane, MarginProperty, new Thickness(6,6,5,6));
            SetSettingsValue(DesktopSettingsCategoryTitle, MarginProperty, new Thickness(14,6,0,8));
        }
        foreach (var (_, row) in settingsGroups.SelectMany(group => group.Rows))
        {
            SetSettingsValue(row, Border.CornerRadiusProperty, index is 2 or 5 ? new CornerRadius(0) : palette.Radius);
            SetSettingsValue(row, Border.PaddingProperty, new Thickness(14,7,14,7));
        }
    }

    private void ApplySwitchSettingsLayout(Brush ink, Brush line)
    {
        var surface = SettingsBrush(switchDark ? "#252628" : "#EEEEEF");
        SetSettingsValue(Status, TextBlock.ForegroundProperty, ink);
        SetSettingsValue(SettingsShade, Border.BackgroundProperty, surface);
        SetSettingsValue(SettingsOverlay, MarginProperty, new Thickness(32, 0, 32, 72));
        SettingsPanel.Background = surface;
        SettingsPanel.BorderBrush = line;
        SettingsPanel.BorderThickness = new Thickness(0, 0, 0, 1);
        SettingsPanel.CornerRadius = new CornerRadius(0);
        SetSettingsValue(SettingsPanel, Border.PaddingProperty, new Thickness(16, 22, 16, 0));
        SetSettingsValue(SwitchSettingsHeaderRule, Border.BorderBrushProperty, line);
        SetSettingsValue(SwitchSettingsHeaderRule, Border.BorderThicknessProperty, new Thickness(0, 0, 0, 1));
        SetSettingsValue(SwitchSettingsHeaderRule, MarginProperty, new Thickness(0, 0, 0, 16));
        SetSettingsValue(SwitchSettingsIcon, VisibilityProperty, Visibility.Visible);
        SetSettingsValue(SwitchSettingsIcon, TextBlock.FontFamilyProperty, new FontFamily("Segoe MDL2 Assets"));
        SetSettingsValue(SwitchSettingsIcon, TextBlock.ForegroundProperty, ink);
        SetSettingsValue(SettingsVersionText, VisibilityProperty, Visibility.Collapsed);
        SetSettingsValue(SettingsHeading, TextBlock.FontWeightProperty, FontWeights.Normal);
        SetSettingsValue(SwitchCoverPicker, Control.FontSizeProperty, 18d);
        SetSettingsValue(DesktopSettingsCategoryTitle, VisibilityProperty, Visibility.Visible);
        SetSettingsValue(DesktopSettingsCategoryTitle, TextBlock.FontSizeProperty, 22d);
        var railWidth = ActualWidth > 0 ? Math.Clamp(ActualWidth * .25, 280, 330) : 304;
        SetSettingsValue(SettingsCategoryLayout.ColumnDefinitions[0], ColumnDefinition.WidthProperty, new GridLength(railWidth));
    }
    private void ApplyDesktopSettingsAppearance()
    {
        var control = SettingsBrush("#344257");
        var hover = SettingsBrush("#405B73");
        var line = SettingsBrush("#52647B");
        var accent = SettingsBrush("#A7CDE7");
        settingsColors = (SettingsBrush("#263345"), hover, line, accent);
        SetSettingsValue(SettingsOverlay, MarginProperty, new Thickness(20));
        SetSettingsValue(SettingsOverlay, MaxWidthProperty, 980d);
        SetSettingsValue(SettingsPanel, Border.BackgroundProperty, SettingsBrush("#202A38"));
        SetSettingsValue(SettingsPanel, Border.BorderBrushProperty, line);
        SetSettingsValue(SettingsPanel, Border.CornerRadiusProperty, new CornerRadius(8));
        SetSettingsValue(SettingsPanel, Border.PaddingProperty, new Thickness(20));
        SetSettingsValue(SettingsPanel, System.Windows.Input.KeyboardNavigation.TabNavigationProperty, KeyboardNavigationMode.Cycle);
        SetSettingsValue(SettingsCategoryLayout.ColumnDefinitions[0], ColumnDefinition.WidthProperty, new GridLength(178));
        SetSettingsValue(SettingsHeading, TextBlock.FontSizeProperty, 23d);
        SetSettingsValue(SettingsHeading, TextBlock.FontWeightProperty, FontWeights.SemiBold);
        SetSettingsValue(DesktopSettingsClose, VisibilityProperty, Visibility.Visible);
        SetSettingsValue(DesktopSettingsCategoryTitle, VisibilityProperty, Visibility.Visible);

        foreach (var (_, row) in settingsGroups.SelectMany(group => group.Rows))
            SetSettingsValue(row, Border.PaddingProperty, new Thickness(10, 6, 10, 6));

        var buttonTemplate = SettingsButtonTemplate(-2, hover, accent);
        foreach (var node in SettingsDescendants(SettingsPanel).ToArray())
        {
            if (node is TextBlock text && text != SettingsHeading && text != DesktopSettingsCategoryTitle && text.FontSize >= 18)
                SetSettingsValue(text, TextBlock.FontSizeProperty, 15d);
            if (node is CheckBox or ComboBox)
            {
                SetSettingsValue(node, Control.FontSizeProperty, 15d);
                SetSettingsValue(node, MinHeightProperty, 32d);
            }
            if (node is not Button button) continue;
            SetSettingsValue(button, Control.FontSizeProperty, 14d);
            SetSettingsValue(button, MinHeightProperty, 32d);
            SetSettingsValue(button, Control.PaddingProperty, new Thickness(10, 5, 10, 5));
            SetSettingsValue(button, Control.BackgroundProperty, control);
            SetSettingsValue(button, Control.TemplateProperty, buttonTemplate);
        }
    }

    private static ControlTemplate SettingsButtonTemplate(int theme,Brush hover,Brush accent){
        if (theme is 0 or 2 or 3 or 4 or 5) return StandardControls.ButtonTemplate;
        var border=new FrameworkElementFactory(typeof(Border));border.Name="Surface";border.SetValue(Border.CornerRadiusProperty,new CornerRadius(theme is 1 or 5?0:theme==3?12:8));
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
}
