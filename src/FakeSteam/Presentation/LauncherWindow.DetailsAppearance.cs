using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
namespace FakeSteam.Presentation;
public partial class LauncherWindow
{
    private readonly Dictionary<(DependencyObject,DependencyProperty),object> detailOriginals=[];
    private void ApplyDetailsAppearance(){
        foreach(var ((node,property),value) in detailOriginals){
            if(value==DependencyProperty.UnsetValue)node.ClearValue(property);
            else if(value is BindingBase binding)BindingOperations.SetBinding(node,property,binding);
            else node.SetValue(property,value);
        }
        var metadataHost = bladesEnabled && !desktopMode ? DetailBladeMetadata : DetailTitleText;
        foreach (var label in new[] { Credits, DetailsSubtitle, GameFacts })
        {
            if (label.Parent == metadataHost) continue;
            ((Panel)label.Parent).Children.Remove(label);
            metadataHost.Children.Add(label);
        }
        void Set(DependencyObject node,DependencyProperty property,object value){var key=(node,property);if(!detailOriginals.ContainsKey(key))detailOriginals[key]=BindingOperations.GetBindingBase(node,property)??node.ReadLocalValue(property);node.SetValue(property,value);}
        var titleHost = bladesEnabled && !desktopMode ? DetailsHero : DetailMetadataRow;
        if (TitleBlock.Parent != titleHost)
        {
            ((Panel)TitleBlock.Parent).Children.Remove(TitleBlock);
            titleHost.Children.Add(TitleBlock);
        }
        SizeDetailLayout(DetailsHero.RenderSize);
        if (desktopMode)
        {
            Set(DetailsPanel, Panel.BackgroundProperty, SettingsBrush("#171E28"));
            Set(DetailsBody, MarginProperty, new Thickness(16, 16, 16, 10));
            Set(DetailsBackdropSurface, MarginProperty, new Thickness(-16, -16, -16, 0));
            Set(DetailBackdrop, EffectProperty, null!);
            Set(DetailActionCluster, HeightProperty, 42d);
            Set(DetailBackPrompt, ContentControl.ContentProperty, "Games");
            Set(DetailDescriptionDivider, MarginProperty, new Thickness(0, 8, 0, 0));
            Set(DescriptionOutline, MarginProperty, new Thickness(0, 12, 0, 0));
            return;
        }
        if (ThemeIndex == 0)
        {
            foreach (var outline in new[] { DetailPlayOutline, DetailControllerOutline, DetailManageOutline })
                Set(outline, Border.CornerRadiusProperty, StandardControls.Radius);
            foreach (var button in new[] { DetailPlayButton, DetailControllerButton, DetailManageButton })
            {
                button.ApplyTemplate();
                if (VisualTreeHelper.GetChildrenCount(button) > 0 && VisualTreeHelper.GetChild(button, 0) is Border surface)
                    Set(surface, Border.CornerRadiusProperty, StandardControls.Radius);
            }
        }
        if(!bladesEnabled&&!xmbEnabled)return;
        Brush B(string color)=>SettingsBrush(color);
        Brush Gradient(string a,string b)=>new LinearGradientBrush(((SolidColorBrush)B(a)).Color,((SolidColorBrush)B(b)).Color,90);
        Set(DetailFooter,Panel.BackgroundProperty,bladesEnabled?Brushes.Transparent:B("#70203146"));
        var ink=B(bladesEnabled?(BladesWhiteTextCheck.IsChecked==true?"#FFFFFF":"#000000"):"#F5FAFF");
        Set(DetailsPanel,Panel.BackgroundProperty,Gradient(bladesEnabled?"#E9EFF1":"#172E48",bladesEnabled?"#ACBBC4":"#07111F"));
        Set(DetailHeroTint,Border.BackgroundProperty,Gradient(bladesEnabled?"#C5FFD36A":"#401B3C5C",bladesEnabled?"#EFBC831E":"#DD0B192B"));
        Set(DetailBackdrop,OpacityProperty,bladesEnabled?.35:.58);
        Set(DetailTitleTint,Border.BackgroundProperty,Gradient(bladesEnabled?"#E6FFF1C7":"#A548647F",bladesEnabled?"#E6E0BA69":"#C51A3049"));
        Set(DetailThemeRail,VisibilityProperty,Visibility.Visible);
        Set(DetailThemeRail,Border.BackgroundProperty,Gradient(bladesEnabled?"#F7FCFE":"#20FFFFFF",bladesEnabled?"#8B9DA7":"#02FFFFFF"));
        foreach(var text in new[]{DetailsTitle,Credits,DetailsSubtitle,FullDescription,MediaStatus,GameFacts}){Set(text,TextBlock.ForegroundProperty,ink);if(bladesEnabled)Set(text,EffectProperty,BladesMenu.LetterHalo(BladesWhiteTextCheck.IsChecked==true));}
        Set(DetailsTitle,TextBlock.FontFamilyProperty,new FontFamily(bladesEnabled?"Segoe UI":"Segoe UI Light"));
        if(!bladesEnabled)Set(DetailsTitle,TextBlock.FontSizeProperty,54d);
        Set(DescriptionOutline,Border.BackgroundProperty,Gradient(bladesEnabled?"#8CFFFFFF":"#503B536B",bladesEnabled?"#70DAE3E8":"#3015263B"));
        Set(DescriptionOutline,Border.CornerRadiusProperty,new CornerRadius(bladesEnabled?8:18));
        Set(DescriptionOutline,Border.PaddingProperty,new Thickness(18,12,18,12));
        Set(GalleryStage,Panel.BackgroundProperty,B(bladesEnabled?"#39474F":"#101D30"));
        Set(GalleryFrame,Border.CornerRadiusProperty,new CornerRadius(bladesEnabled?6:12));
        Set(DetailPlayButton,Control.BackgroundProperty,bladesEnabled?Gradient("#B9D967","#64882E"):StandardControls.XmbPrimary);
        foreach (var button in new[] { DetailManageButton, DetailControllerButton })
            Set(button,Control.BackgroundProperty,bladesEnabled?Gradient("#8B9DA7","#52646F"):StandardControls.XmbSecondary);
        var buttonRadius = bladesEnabled ? new CornerRadius(7) : StandardControls.XmbRadius;
        foreach(var outline in new[]{DetailPlayOutline,DetailControllerOutline,DetailManageOutline})Set(outline,Border.CornerRadiusProperty,buttonRadius);
        foreach(var button in new[]{DetailPlayButton,DetailControllerButton,DetailManageButton}){
            if(bladesEnabled)Set(button,Control.ForegroundProperty,ink);
            // Keep the existing icon/content templates and controller actions.
            button.ApplyTemplate();
            if(VisualTreeHelper.GetChildrenCount(button)>0&&VisualTreeHelper.GetChild(button,0) is Border surface)Set(surface,Border.CornerRadiusProperty,buttonRadius);
        }
        if (!bladesEnabled) return;

        var whiteText = BladesWhiteTextCheck.IsChecked == true;
        var gem = BladesGemCheck.IsChecked == true;
        Brush Pane(string light, string dark) => gem ? Gradient(light, dark) : B(dark);
        var color = BladesMenu.PageGlassColor(0);
        Brush Tone(double brightness, byte alpha = 255) => new SolidColorBrush(BladesMenu.GlassTone(color, brightness, alpha));
        var descriptionGlass = gem
            ? new LinearGradientBrush(BladesMenu.GlassTone(color, 1.57, 100),
                BladesMenu.GlassTone(color, .69, 78), 90)
            : Tone(1.12, 100);
        var artFade = new RadialGradientBrush
        {
            Center = new Point(.50, .47),
            GradientOrigin = new Point(.43, .46),
            RadiusX = .68,
            RadiusY = .62,
            GradientStops =
            {
                new GradientStop(Colors.White, 0),
                new GradientStop(Colors.White, .43),
                new GradientStop(Colors.Transparent, 1)
            }
        };
        Set(DetailBladesFrame, VisibilityProperty, Visibility.Visible);
        if (theme is { } assets)
        {
            DetailBladesFrame.WhiteText = whiteText;
            DetailBladesFrame.GemShading = gem;
            DetailBladesFrame.OpaqueSides = BladesOpaqueSidesCheck.IsChecked == true;
            DetailBladesFrame.PaneOpacity = BladesOpacitySlider.Value / 100;
            DetailBladesFrame.ShowGamesFrame(assets);
        }
        Set(DetailThemeRail, VisibilityProperty, Visibility.Collapsed);
        Set(DetailsPanel, Panel.BackgroundProperty, Brushes.Transparent);
        Set(DetailsBody, MarginProperty, new Thickness(192, 12, 278, 10));
        Set(DetailsBody, WidthProperty, double.NaN);
        Set(DetailsBody, ClipToBoundsProperty, true);
        Set(DetailsBackdropSurface, MarginProperty, new Thickness(0, 102, 0, 0));
        Set(DetailsBackdropSurface, Panel.BackgroundProperty, Brushes.Transparent);
        Set(DetailHeroTint, Border.BackgroundProperty, Brushes.Transparent);
        Set(DetailBackdrop, OpacityProperty, .58);
        Set(DetailBackdrop, OpacityMaskProperty, artFade);
        Set(DetailBackdrop, EffectProperty, new System.Windows.Media.Effects.BlurEffect { Radius = 3 });
        Set(DetailHeroRow, RowDefinition.HeightProperty, new GridLength(72, GridUnitType.Star));
        Set(DetailDescriptionRow, RowDefinition.HeightProperty, new GridLength(28, GridUnitType.Star));
        Set(DetailHeaderRow, RowDefinition.HeightProperty, new GridLength(102));
        Set(TitleBlock, Grid.RowProperty, 0);
        Set(TitleBlock, Grid.ColumnProperty, 0);
        Set(TitleBlock, Grid.ColumnSpanProperty, 4);
        Set(TitleBlock, HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
        Set(TitleBlock, VerticalAlignmentProperty, VerticalAlignment.Stretch);
        Set(TitleBlock, MarginProperty, new Thickness(0, 0, 0, 4));
        Set(DetailTitleBackdrop, VisibilityProperty, Visibility.Collapsed);
        Set(DetailTitleFit, MarginProperty, new Thickness(20, 3, 20, 3));
        Set(DetailTitleFit, VerticalAlignmentProperty, VerticalAlignment.Center);
        Set(DetailsTitle, TextBlock.FontWeightProperty, FontWeights.SemiBold);
        Set(DetailPoster, HorizontalAlignmentProperty, HorizontalAlignment.Left);
        Set(DetailBladeMetadataGlass, VisibilityProperty, Visibility.Visible);
        var metadataFace = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        metadataFace.GradientStops.Add(new GradientStop(SettingsBrush(whiteText ? "#F06B9147" : "#F0C6E585").Color, 0));
        metadataFace.GradientStops.Add(new GradientStop(SettingsBrush(whiteText ? "#E943652B" : "#E6B7D97F").Color, .16));
        metadataFace.GradientStops.Add(new GradientStop(SettingsBrush(whiteText ? "#E72A491B" : "#E1A5C46A").Color, .71));
        metadataFace.GradientStops.Add(new GradientStop(SettingsBrush(whiteText ? "#EC1F3716" : "#E78EAA56").Color, 1));
        Set(DetailBladeMetadataGlass, Border.BackgroundProperty, gem ? metadataFace : B(whiteText ? "#E72A491B" : "#E6B7D97F"));
        Set(DetailBladeMetadataGlass, Border.BorderBrushProperty, gem ? Gradient("#CAABD972", "#B7496928") : B("#89639337"));
        Set(DetailBladeMetadataGlass, Border.CornerRadiusProperty, new CornerRadius(15));
        Set(DetailBladeMetadataGlass, Border.BorderThicknessProperty, new Thickness(2));
        foreach (var label in new[] { Credits, DetailsSubtitle, GameFacts })
        {
            Set(label, EffectProperty, null!);
            Set(label, TextBlock.TextWrappingProperty, TextWrapping.NoWrap);
            Set(label, TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        }
        Set(GameFacts, TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        Set(GameFacts, MaxHeightProperty, 44d);
        Set(DetailActionCluster, WidthProperty, 320d);
        Set(DetailActionCluster, HeightProperty, 54d);
        Set(DetailActionCluster, HorizontalAlignmentProperty, HorizontalAlignment.Left);
        Set(MediaGallery, VerticalAlignmentProperty, VerticalAlignment.Bottom);
        Set(DescriptionOutline, Border.BackgroundProperty, descriptionGlass);
        Set(DetailDescriptionDivider, MarginProperty, new Thickness(0, 8, 0, 0));
        Set(DetailDescriptionDivider, Border.BackgroundProperty, Tone(.65, 100));
        Set(DescriptionOutline, Border.CornerRadiusProperty, new CornerRadius(14));
        Set(DescriptionOutline, MarginProperty, new Thickness(0, 10, 0, 0));
        Set(FullDescription, TextBlock.FontFamilyProperty, new FontFamily("Segoe UI"));
        Set(DetailStatus, TextBlock.ForegroundProperty, ink);
        Set(DetailStatus, EffectProperty, BladesMenu.LetterHalo(whiteText));
        Set(GalleryStage, Panel.BackgroundProperty, Tone(.35));
        Set(DetailPlayButton, Control.BackgroundProperty, Pane(whiteText ? "#577940" : "#D2EF82", whiteText ? "#365028" : "#8CB23E"));
        Set(DetailManageButton, Control.BackgroundProperty, Pane("#687D70", "#43564B"));
        Set(DetailControllerButton, Control.BackgroundProperty, Pane("#687D70", "#43564B"));
        SizeDetailsGamesFrame(DetailsPanel.RenderSize);
    }

    private void SizeDetailsGamesFrame(Size size)
    {
        if (DetailBladesFrame.Visibility != Visibility.Visible || size.Width <= 0 || size.Height <= 0) return;
        var scale = Math.Min(size.Width / 1920, size.Height / 1080);
        var inset = new Thickness(192 * scale, 12 * scale, 278 * scale, 10 * scale);
        DetailsBody.Margin = inset;
        DetailsBody.Width = Math.Max(1, size.Width - inset.Left - inset.Right);
        DetailHeaderRow.Height = new GridLength(102 * scale);
        DetailsBackdropSurface.Margin = new Thickness(0, DetailHeaderRow.Height.Value, 0, 0);
        SizeDetailLayout(DetailsHero.RenderSize);
    }
}
