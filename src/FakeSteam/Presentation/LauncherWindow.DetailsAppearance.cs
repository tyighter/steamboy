using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
namespace FakeSteam.Presentation;
public partial class LauncherWindow
{
    private readonly Dictionary<(DependencyObject, DependencyProperty), object> detailOriginals = [];
    private Brush detailFocusInk = Brushes.White;
    private bool DetailHasHeader => !desktopMode && (bladesEnabled || switchEnabled || horizonEnabled);
    private bool SeparateActivity => !desktopMode && (ThemeIndex == 0 || bladesEnabled || horizonEnabled || switchEnabled);

    private void SetDetail(DependencyObject node, DependencyProperty property, object value)
    {
        var key = (node, property);
        if (!detailOriginals.ContainsKey(key))
            detailOriginals[key] = BindingOperations.GetBindingBase(node, property) ?? node.ReadLocalValue(property);
        node.SetValue(property, value);
    }

    private static LinearGradientBrush Gradient(string top, string bottom) =>
        new(SettingsBrush(top).Color, SettingsBrush(bottom).Color, 90);

    private void ApplyDetailsAppearance()
    {
        foreach (var ((node, property), value) in detailOriginals)
        {
            if (value == DependencyProperty.UnsetValue) node.ClearValue(property);
            else if (value is BindingBase binding) BindingOperations.SetBinding(node, property, binding);
            else node.SetValue(property, value);
        }
        detailOriginals.Clear();
        detailFocusInk = Brushes.White;
        DetailPlayButton.Resources["DetailPlayHover"] = FindResource("StandardPrimaryHover");

        static void Move(FrameworkElement child, Panel host)
        {
            if (child.Parent == host) return;
            ((Panel)child.Parent).Children.Remove(child);
            host.Children.Add(child);
        }
        foreach (var label in new[] { Credits, DetailsSubtitle, GameFacts })
            Move(label, DetailHasHeader ? DetailBladeMetadata : DetailTitleText);
        Move(TitleBlock, DetailHasHeader ? DetailsHero : DetailMetadataRow);
        Move(DetailArtwork, xmbEnabled && !desktopMode ? DetailsBody : DetailsHero);
        Move(DetailActionCluster, bladesEnabled && !desktopMode ? DetailsHero : DetailInformation);

        StyleDetailsPage();
        if (!mediaExpanded) Panel.SetZIndex(GalleryLayer, InlineGalleryLayer);
        SizeDetailLayout(DetailsHero.RenderSize);
        if (detailsOpen)
        {
            UpdateDetailFocus();
            if (DetailMediaArtwork.Visibility == Visibility.Visible) UpdateMediaArtwork();
        }
    }

    private void StyleDetailsPage()
    {
        if (desktopMode)
        {
            SetDetail(DetailsPanel, Panel.BackgroundProperty, SettingsBrush("#171E28"));
            SetDetail(DetailsBody, MarginProperty, new Thickness(16, 16, 16, 10));
            SetDetail(DetailsBackdropSurface, MarginProperty, new Thickness(-16, -16, -16, 0));
            SetDetail(DetailBackdrop, EffectProperty, null!);
            SetDetail(DetailActionCluster, HeightProperty, 42d);
            SetDetail(DetailBackPrompt, ContentControl.ContentProperty, "Games");
            SetDetail(DetailDescriptionDivider, MarginProperty, new Thickness(0, 8, 0, 0));
            SetDetail(DescriptionOutline, MarginProperty, new Thickness(0, 12, 0, 0));
            return;
        }
        if (adventureEnabled) return;

        SetDetail(DetailTitleBackdrop, VisibilityProperty, Visibility.Collapsed);
        SetDetail(DetailTitleFit, MarginProperty, new Thickness(0));
        SetDetail(DescriptionOutline, HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
        SetDetail(DetailPlayButton, Control.PaddingProperty, new Thickness(16, 6, 16, 6));
        SetDetail(DetailPlayButton, Control.FontFamilyProperty, new FontFamily("Segoe UI"));
        SetDetail(DetailMetadataRow, MarginProperty, new Thickness(0, 0, 0, 18));
        SetDetail(DetailsSubtitle, TextBlock.FontStyleProperty, FontStyles.Normal);
        SetDetail(DetailsSubtitle, MarginProperty, new Thickness(0, 3, 0, 0));
        SetDetail(FullDescription, TextBlock.FontFamilyProperty, new FontFamily("Segoe UI"));
        if (SeparateActivity)
        {
            SetDetail(GameFacts, VisibilityProperty, Visibility.Collapsed);
            SetDetail(DetailActivity, VisibilityProperty, Visibility.Visible);
            SetDetail(DescriptionOutline, MarginProperty, new Thickness(0));
            SetDetail(DetailPlayButton, Control.FontWeightProperty, FontWeights.SemiBold);
        }
        if (DetailHasHeader)
        {
            SetDetail(TitleBlock, Grid.ColumnSpanProperty, 4);
            SetDetail(TitleBlock, HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
            SetDetail(TitleBlock, VerticalAlignmentProperty, VerticalAlignment.Stretch);
            SetDetail(DetailTitleFit, VerticalAlignmentProperty, VerticalAlignment.Center);
            SetDetail(DetailBladeMetadataGlass, VisibilityProperty, Visibility.Visible);
            SetDetail(DetailBladeMetadataGlass, Border.PaddingProperty, new Thickness(0));
            SetDetail(DetailBladeMetadataGlass, Border.BorderThicknessProperty, new Thickness(0));
            if (!bladesEnabled)
            {
                SetDetail(MediaStrip, HorizontalAlignmentProperty, HorizontalAlignment.Center);
                SetDetail(MediaThumbnails, Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Center);
            }
        }

        if (bladesEnabled) ApplyBladeDetails();
        else if (switchEnabled) ApplySwitchDetails();
        else if (horizonEnabled) ApplyHorizonDetails();
        else if (xmbEnabled) ApplyXmbDetails();
        else
        {
            StyleDetailActions(StandardControls.Radius, StandardControls.Primary, StandardControls.Secondary, Brushes.White);
            SetDetail(DetailsPanel, Panel.BackgroundProperty, SettingsBrush("#111B26"));
            SetDetail(DetailBackdrop, EffectProperty, null!);
            SetDetail(DetailHeroTint, Border.BackgroundProperty, HorizonLandscape.Gradient("#4108101A", "#C20B1422", "#FF111B26"));
            SetDetail(DetailActivity, Border.BorderBrushProperty, SettingsBrush("#75CFFF"));
            SetDetail(DetailActivity, Border.BackgroundProperty, Gradient("#182F45", "#122233"));
            SetDetail(DetailActivity, Border.CornerRadiusProperty, StandardControls.Radius);
            SetDetail(DetailsTitle, TextBlock.FontFamilyProperty, new FontFamily("Segoe UI Semibold"));
            SetDetail(DetailsTitle, MarginProperty, new Thickness(0, 0, 0, 7));
            SetDetail(DetailDescriptionDivider, Border.BackgroundProperty, SettingsBrush("#5471C8FF"));
            SetDetail(DetailsSubtitle, TextBlock.ForegroundProperty, SettingsBrush("#A4DAFF"));
            SetDetail(FullDescription, TextBlock.ForegroundProperty, SettingsBrush("#DFEAF4"));
            SetDetail(DetailHeroRow, RowDefinition.HeightProperty, new GridLength(70, GridUnitType.Star));
        }
    }

    private void StyleDetailActions(CornerRadius radius, Brush play, Brush secondary, Brush ink)
    {
        SetDetail(DetailControllerButton, TagProperty, switchEnabled ? "SwitchController" : "Controller");
        SetDetail(DetailControllerButton, ContentControl.ContentProperty, "Controller");
        SetDetail(DetailManageButton, TagProperty, "Manage");
        SetDetail(DetailManageButton, ContentControl.ContentProperty, "Manage");
        foreach (var outline in new[] { DetailPlayOutline, DetailControllerOutline, DetailManageOutline })
        {
            SetDetail(outline, Border.CornerRadiusProperty, radius);
            if (xmbEnabled) SetDetail(outline, VisibilityProperty, Visibility.Collapsed);
            if (horizonEnabled)
            {
                SetDetail(outline, Border.BorderThicknessProperty, new Thickness(3));
                SetDetail(outline, MarginProperty, new Thickness(-4));
            }
        }
        foreach (var button in new[] { DetailPlayButton, DetailControllerButton, DetailManageButton })
        {
            var template = xmbEnabled ? "XmbDetailAction" : horizonEnabled ? "HorizonDetailAction" :
                bladesEnabled ? "BladeDetailAction" :
                button == DetailPlayButton ? "DetailLaunchAction" : "DetailIconAction";
            SetDetail(button, Control.TemplateProperty, FindResource(template));
            SetDetail(button, Control.BackgroundProperty, button == DetailPlayButton ? play : secondary);
            SetDetail(button, Control.ForegroundProperty, ink);
            button.ApplyTemplate();
            if (VisualTreeHelper.GetChildrenCount(button) > 0 && VisualTreeHelper.GetChild(button, 0) is Border surface)
                SetDetail(surface, Border.CornerRadiusProperty, radius);
        }
    }

    private void ApplyXmbDetails()
    {
        StyleDetailActions(StandardControls.XmbRadius, StandardControls.XmbPrimary, StandardControls.XmbSecondary, Brushes.White);
        SetDetail(DetailsPanel, Panel.BackgroundProperty, Gradient("#184674", "#051128"));
        SetDetail(DetailsBackdropSurface, Grid.RowSpanProperty, 3);
        SetDetail(DetailsBackdropSurface, MarginProperty, new Thickness(-54, -42, -54, -21));
        SetDetail(DetailsBackdropSurface, Panel.BackgroundProperty, Brushes.Transparent);
        SetDetail(DetailBackdrop, OpacityProperty, .32);
        SetDetail(DetailHeroTint, Border.BackgroundProperty, Gradient("#15164272", "#DB041027"));
        SetDetail(DetailWaves, VisibilityProperty, Visibility.Visible);
        SetDetail(DetailArtwork, Grid.RowProperty, 0);
        SetDetail(DetailArtwork, Grid.RowSpanProperty, 2);
        SetDetail(DetailArtwork, VerticalAlignmentProperty, VerticalAlignment.Center);
        SetDetail(DetailInformation, MarginProperty, new Thickness(0, 0, 12, 8));
        SetDetail(FullDescription, TextBlock.FontFamilyProperty, new FontFamily("Segoe UI Light"));
        SetDetail(DetailActionCluster, WidthProperty, 370d);
        SetDetail(DetailActionCluster, HeightProperty, 108d);
        SetDetail(DetailMetadataRow, MarginProperty, new Thickness(0, 0, 0, 22));
        SetDetail(DetailsTitle, MarginProperty, new Thickness(0, 0, 0, 6));
        SetDetail(Credits, TextBlock.ForegroundProperty, SettingsBrush("#D4E8FF"));
        SetDetail(DetailDescriptionDivider, VisibilityProperty, Visibility.Collapsed);
        SetDetail(DescriptionOutline, MarginProperty, new Thickness(0));
        SetDetail(DescriptionOutline, Border.BorderThicknessProperty, new Thickness(3, 0, 0, 0));
        SetDetail(DetailsTitle, EffectProperty, new System.Windows.Media.Effects.DropShadowEffect
            { Color = SettingsBrush("#99D9FF").Color, ShadowDepth = 0, BlurRadius = 14, Opacity = .65 });
        SetDetail(DetailsSubtitle, TextBlock.ForegroundProperty, SettingsBrush("#BDDFFF"));
        SetDetail(FullDescription, TextBlock.ForegroundProperty, SettingsBrush("#E6F2FF"));
        SetDetail(GalleryStage, Panel.BackgroundProperty, SettingsBrush("#101D30"));
    }

    private void ApplySwitchDetails()
    {
        var ink = SettingsBrush(switchDark ? "#F4F4F5" : "#232529");
        var muted = SettingsBrush(switchDark ? "#BFC0C3" : "#55585E");
        var line = SettingsBrush(switchDark ? "#5C5E61" : "#B9BABD");
        var blue = SettingsBrush(switchDark ? "#8CDEFF" : "#0075A8");
        SetDetail(DetailActivity, Border.BorderBrushProperty, blue);
        SetDetail(DetailActivity, System.Windows.Documents.TextElement.ForegroundProperty, ink);
        SetDetail(DetailActivity, Border.PaddingProperty, new Thickness(8, 6, 8, 6));
        SetDetail(DetailActionCluster, WidthProperty, 396d);
        SetDetail(DetailActionCluster, HeightProperty, 60d);
        foreach (var outline in new[] { DetailPlayOutline, DetailControllerOutline, DetailManageOutline })
            SetDetail(outline, MarginProperty, new Thickness(-6));
        SetDetail(DetailPlayButton, Control.PaddingProperty, new Thickness(22, 6, 22, 6));
        detailFocusInk = SettingsBrush(switchDark ? "#7DDCFF" : "#009CC4");
        SetDetail(DetailsPanel, Panel.BackgroundProperty, SettingsBrush(switchDark ? "#252628" : "#EEEEEF"));
        SetDetail(DetailsBody, MarginProperty, new Thickness(48, 8, 48, 16));
        SetDetail(DetailsBackdropSurface, VisibilityProperty, Visibility.Collapsed);
        SetDetail(DetailHeaderRule, VisibilityProperty, Visibility.Visible);
        SetDetail(DetailFooterRule, VisibilityProperty, Visibility.Visible);
        foreach (var rule in new[] { DetailHeaderRule, DetailFooterRule, DetailDescriptionDivider })
            SetDetail(rule, Border.BackgroundProperty, line);
        SetDetail(DetailDescriptionDivider, MarginProperty, new Thickness(0, 18, 0, 0));
        SetDetail(DescriptionOutline, MarginProperty, new Thickness(0, 24, 0, 10));
        SetDetail(DetailFooter, MarginProperty, new Thickness(0, 14, 0, 0));
        SetDetail(DetailHeroRow, RowDefinition.HeightProperty, new GridLength(78, GridUnitType.Star));
        SetDetail(DetailTile, VisibilityProperty, Visibility.Visible);
        SetDetail(DetailTile, Grid.RowSpanProperty, 1);
        SetDetail(DetailInformation, MarginProperty, new Thickness(22, 18, 0, 0));
        SetDetail(DetailTile, MarginProperty, new Thickness(0, 0, 0, 12));
        SetDetail(DetailTile, Panel.BackgroundProperty, SettingsBrush(switchDark ? "#353940" : "#D7DCE1"));
        SetDetail(DetailTileShade, Border.BackgroundProperty, Gradient("#10101622", "#46091422"));
        SetDetail(GallerySlot, Border.BackgroundProperty, SettingsBrush(switchDark ? "#18191A" : "#DADBDD"));
        SetDetail(DetailLogo, HorizontalAlignmentProperty, HorizontalAlignment.Center);
        SetDetail(DetailLogo, VerticalAlignmentProperty, VerticalAlignment.Center);
        SetDetail(DetailsTitle, TextBlock.ForegroundProperty, blue);
        SetDetail(DetailsTitle, TextBlock.FontFamilyProperty, new FontFamily("Segoe UI"));
        SetDetail(FullDescription, TextBlock.FontFamilyProperty, new FontFamily("Segoe UI"));
        foreach (var label in new[] { FullDescription, Credits, DetailStatus, MediaStatus }) SetDetail(label, TextBlock.ForegroundProperty, ink);
        foreach (var label in new[] { DetailsSubtitle, GameFacts }) SetDetail(label, TextBlock.ForegroundProperty, muted);
        foreach (var label in new[] { DetailLauncherUpdate, AvatarModStatusText }) SetDetail(label, TextBlock.ForegroundProperty, blue);
        var circle = SettingsBrush(switchDark ? "#343A44" : "#FFFFFF");
        StyleDetailActions(new CornerRadius(40), circle, circle, ink);
        SetDetail(DetailPlayButton, Control.ForegroundProperty, blue);
        SetDetail(DetailControllerButton, Control.ForegroundProperty, SettingsBrush(switchDark ? "#FF8894" : "#D71943"));
        SetDetail(DetailManageButton, Control.ForegroundProperty, SettingsBrush(switchDark ? "#BFC7D0" : "#5D646D"));
        DetailPlayButton.Resources["DetailPlayHover"] = SettingsBrush(switchDark ? "#454F5E" : "#DBF6FF");
    }

    private void ApplyHorizonDetails()
    {
        detailFocusInk = SettingsBrush("#DCF89F");
        SetDetail(DetailLandscape, VisibilityProperty, Visibility.Visible);
        SetDetail(DetailActivity, Border.BorderBrushProperty, SettingsBrush("#D1F59A"));
        SetDetail(DetailActivity, Border.BackgroundProperty, Gradient("#8A162D19", "#41101B17"));
        SetDetail(DetailActivity, System.Windows.Documents.TextElement.ForegroundProperty, HorizonLandscape.Ink);
        SetDetail(DetailActionCluster, HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
        SetDetail(DetailActionCluster, WidthProperty, double.NaN);
        SetDetail(DetailActionCluster, HeightProperty, 116d);
        SetDetail(DetailReflection, VisibilityProperty, Visibility.Visible);
        SetDetail(DetailReflectionSurface, OpacityMaskProperty, HorizonMenu.ReflectionFade);
        SetDetail(GallerySlot, Border.BackgroundProperty, SettingsBrush("#0C1B12"));
        SetDetail(MediaGallery, Panel.BackgroundProperty, HorizonMenu.PanelFill);
        SetDetail(DetailsBackdropSurface, VisibilityProperty, Visibility.Collapsed);
        SetDetail(DetailsBody, MarginProperty, new Thickness(64, 12, 64, 26));
        SetDetail(DetailHeroRow, RowDefinition.HeightProperty, new GridLength(82, GridUnitType.Star));
        SetDetail(DetailTile, VisibilityProperty, Visibility.Visible);
        SetDetail(DetailTile, Panel.BackgroundProperty, HorizonMenu.PanelFill);
        SetDetail(DetailTileHighlight, Border.BackgroundProperty, HorizonMenu.PanelHighlight);
        SetDetail(DetailTileShade, Border.BackgroundProperty, Gradient("#10335512", "#F0082111"));
        SetDetail(DetailInformation, MarginProperty, new Thickness(24, 34, 20, 16));
        SetDetail(DetailDescriptionDivider, VisibilityProperty, Visibility.Collapsed);
        SetDetail(DescriptionOutline, MarginProperty, new Thickness(0, 22, 0, 8));
        SetDetail(DescriptionOutline, Border.BackgroundProperty, Gradient("#B21F3927", "#BE102218"));
        SetDetail(DescriptionOutline, Border.PaddingProperty, new Thickness(18, 10, 18, 10));
        foreach (var label in new[] { DetailsTitle, Credits, FullDescription, GameFacts, DetailsSubtitle })
            SetDetail(label, TextBlock.ForegroundProperty, HorizonLandscape.Ink);
        StyleDetailActions(new CornerRadius(0), HorizonMenu.PanelFill, HorizonMenu.PanelFill, Brushes.White);
    }

    private void ApplyBladeDetails()
    {
        var B = SettingsBrush;
        var whiteText = BladesWhiteTextCheck.IsChecked == true;
        var gem = BladesGemCheck.IsChecked == true;
        var color = BladesMenu.PageGlassColor(0);
        Brush Tone(double brightness, byte alpha = 255) => new SolidColorBrush(BladesMenu.GlassTone(color, brightness, alpha));
        Brush glass = gem
            ? Gradient(whiteText ? "#F53F602A" : "#F2E2F2C4", whiteText ? "#F41A3010" : "#EDB2D37F")
            : B(whiteText ? "#F029441B" : "#F0CDE7A3");
        Brush bevel = gem ? Gradient("#CCF6FFDF", "#AC32461B") : Tone(.55, 172);
        SetDetail(DetailBladesFrame, VisibilityProperty, Visibility.Visible);
        if (theme is { } assets)
        {
            DetailBladesFrame.WhiteText = whiteText;
            DetailBladesFrame.GemShading = gem;
            DetailBladesFrame.OpaqueSides = BladesOpaqueSidesCheck.IsChecked == true;
            DetailBladesFrame.PaneOpacity = BladesOpacitySlider.Value / 100;
            DetailBladesFrame.ShowGamesFrame(assets);
        }
        var ink = whiteText ? Brushes.White : Brushes.Black;
        detailFocusInk = Brushes.White;
        foreach (var label in new[] { DetailsTitle, Credits, DetailsSubtitle, FullDescription, MediaStatus })
        {
            SetDetail(label, TextBlock.ForegroundProperty, ink);
            SetDetail(label, EffectProperty, label == DetailsTitle ? BladesMenu.LetterHalo(whiteText) : null!);
        }
        SetDetail(DetailsTitle, TextBlock.FontFamilyProperty, new FontFamily("Segoe UI"));
        SetDetail(GalleryFrame, Border.CornerRadiusProperty, new CornerRadius(8));
        SetDetail(GalleryFrame, Border.BorderBrushProperty, bevel);
        SetDetail(GalleryFrame, Border.BorderThicknessProperty, new Thickness(3));
        SetDetail(DetailsPanel, Panel.BackgroundProperty, Brushes.Transparent);
        SetDetail(DetailsBody, MarginProperty, new Thickness(192, 12, 278, 10));
        SetDetail(DetailsBody, WidthProperty, double.NaN);
        SetDetail(DetailsBody, ClipToBoundsProperty, true);
        SetDetail(DetailsBackdropSurface, VisibilityProperty, Visibility.Collapsed);
        SetDetail(DetailHeroRow, RowDefinition.HeightProperty, new GridLength(69, GridUnitType.Star));
        SetDetail(DetailDescriptionRow, RowDefinition.HeightProperty, new GridLength(31, GridUnitType.Star));
        SetDetail(DetailHeaderRow, RowDefinition.HeightProperty, new GridLength(102));
        SetDetail(TitleBlock, MarginProperty, new Thickness(0, 0, 0, 4));
        SetDetail(DetailTitleFit, MarginProperty, new Thickness(20, 3, 20, 3));
        SetDetail(DetailsTitle, TextBlock.FontWeightProperty, FontWeights.SemiBold);
        SetDetail(BladeGameCard, VisibilityProperty, Visibility.Visible);
        BladeGameCard.Background = glass;
        BladeGameCard.BorderBrush = bevel;
        BladeCardTint.Background = gem
            ? Gradient(whiteText ? "#60315219" : "#68E5FFAF", whiteText ? "#FA182B0C" : "#FAD5EBAB")
            : B(whiteText ? "#C6203B13" : "#CED5EBAB");
        SetDetail(DetailArtwork, HorizontalAlignmentProperty, HorizontalAlignment.Center);
        SetDetail(DetailArtwork, VerticalAlignmentProperty, VerticalAlignment.Center);
        SetDetail(DetailLogo, HorizontalAlignmentProperty, HorizontalAlignment.Center);
        SetDetail(DetailLogo, VerticalAlignmentProperty, VerticalAlignment.Center);
        SetDetail(DetailLogo, EffectProperty, BladesMenu.LetterHalo(whiteText));
        SetDetail(DetailBladeMetadataGlass, HorizontalAlignmentProperty, HorizontalAlignment.Center);
        SetDetail(DetailMetadataRow, MarginProperty, new Thickness(0));
        foreach (var label in new[] { Credits, DetailsSubtitle })
            SetDetail(label, TextBlock.TextAlignmentProperty, TextAlignment.Center);
        SetDetail(DetailsSubtitle, TextBlock.FontWeightProperty, FontWeights.SemiBold);

        // The action row spans the cover and credits. Keep the same buttons and focus order.
        SetDetail(DetailActionCluster, Grid.RowProperty, 1);
        SetDetail(DetailActionCluster, Grid.ColumnSpanProperty, 2);
        SetDetail(DetailActionCluster, WidthProperty, double.NaN);
        SetDetail(DetailActionCluster, HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
        foreach (var outline in new[] { DetailControllerOutline, DetailManageOutline })
        {
            var cell = (Grid)outline.Parent;
            SetDetail(cell, WidthProperty, double.NaN);
            SetDetail(DetailActionCluster.ColumnDefinitions[Grid.GetColumn(cell)], ColumnDefinition.WidthProperty,
                new GridLength(1, GridUnitType.Star));
        }
        SetDetail(MediaGallery, VerticalAlignmentProperty, VerticalAlignment.Bottom);
        SetDetail(MediaStrip, HorizontalAlignmentProperty, HorizontalAlignment.Center);
        SetDetail(MediaThumbnails, Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Center);
        SetDetail(BladeSummary, VisibilityProperty, Visibility.Visible);
        BladeSummary.Background = glass;
        BladeSummary.BorderBrush = bevel;
        SetDetail(DetailActivity, Border.BackgroundProperty, Tone(whiteText ? .35 : 1.55, 150));
        SetDetail(DetailActivity, Border.BorderBrushProperty, whiteText ? B("#DDF8A2") : B("#324E0B"));
        SetDetail(DetailActivity, Border.CornerRadiusProperty, new CornerRadius(16, 0, 0, 16));
        SetDetail(DetailActivity, Border.BorderThicknessProperty, new Thickness(0, 0, 1, 0));
        SetDetail(DetailActivity, System.Windows.Documents.TextElement.ForegroundProperty, ink);
        SetDetail(DetailDescriptionDivider, VisibilityProperty, Visibility.Collapsed);
        SetDetail(DescriptionOutline, VerticalAlignmentProperty, VerticalAlignment.Stretch);
        SetDetail(DescriptionOutline, Border.BackgroundProperty, Brushes.Transparent);
        SetDetail(DescriptionOutline, Border.CornerRadiusProperty, new CornerRadius(14));
        SetDetail(FullDescription, TextBlock.FontFamilyProperty, new FontFamily("Segoe UI"));
        SetDetail(DetailStatus, TextBlock.ForegroundProperty, ink);
        SetDetail(DetailStatus, EffectProperty, BladesMenu.LetterHalo(whiteText));
        SetDetail(GalleryStage, Panel.BackgroundProperty, B("#10170E"));
        bladeSelectedAction = DialogPalette.BladeAction(DialogPalette.BladeSurface.Games, true, whiteText, gem);
        bladeIdleAction = DialogPalette.BladeAction(DialogPalette.BladeSurface.Games, false, whiteText, gem);
        StyleDetailActions(new CornerRadius(14), bladeSelectedAction, bladeIdleAction, ink);
        foreach (var outline in new[] { DetailPlayOutline, DetailControllerOutline, DetailManageOutline })
        {
            SetDetail(outline, Border.CornerRadiusProperty, new CornerRadius(18));
            SetDetail(outline, Border.BorderThicknessProperty, new Thickness(3));
            SetDetail(outline, MarginProperty, new Thickness(-4));
        }
        SetDetail(TrailerButton, Control.TemplateProperty, StandardControls.ButtonTemplate);
        SetDetail(TrailerButton, Control.BackgroundProperty, bladeIdleAction);
        SetDetail(TrailerButton, Control.ForegroundProperty, ink);
        SetDetail(TrailerButton, Control.BorderBrushProperty, bevel);
        SetDetail(DetailActionCluster, MarginProperty, new Thickness(5, 0, 5, 5));
        foreach (var button in new[] { DetailPlayButton, DetailManageButton, DetailControllerButton })
            button.Resources["DetailPlayHover"] = bladeSelectedAction;
        SizeDetailsGamesFrame(DetailsPanel.IsVisible ? DetailsPanel.RenderSize : RenderSize);
    }

    private void SizeConsoleDetails(double width, double height)
    {
        // Keep the title and gallery in separate rows when a full-width heading is used.
        var header = DetailHasHeader ? Math.Clamp(height * .18, 36, 124) : 0;
        var available = Math.Max(1, height - header - (DetailHasHeader ? 18 : 0));
        var galleryWidth = width * (switchEnabled ? .45 : .41);
        var cover = Math.Floor(Math.Min(width * (xmbEnabled ? .23 : .2), available / (xmbEnabled ? 1.22 : 1.5)));
        var left = cover + (xmbEnabled ? Math.Min(width * .034, 70) : 0);
        var column = Math.Max(1, width - left - galleryWidth);
        var inset = DetailInformation.Margin;
        var innerWidth = Math.Max(1, column - inset.Left - inset.Right);
        var innerHeight = Math.Max(1, height - header - inset.Top - inset.Bottom);

        DetailHeaderRow.Height = new GridLength(header);
        DetailPoster.Width = cover;
        DetailPoster.Height = cover * 1.5;
        DetailPosterColumn.Width = new GridLength(left);
        // Star columns let the hero shrink again after leaving a wider screen.
        DetailInformationColumn.Width = new GridLength(column, GridUnitType.Star);
        DetailSpacerColumn.Width = new GridLength(0);
        DetailsMediaColumn.Width = new GridLength(galleryWidth, GridUnitType.Star);
        DetailInformation.MaxHeight = double.PositiveInfinity;
        DetailBladeMetadataGlass.MaxWidth = innerWidth;
        MediaGallery.Height = double.NaN;
        MediaGallery.Margin = new Thickness(horizonEnabled ? 4 : 18, DetailHasHeader ? 18 : 0, 0, 0);
        DetailActionCluster.MaxWidth = innerWidth;
        DetailActionCluster.MaxHeight = switchEnabled
            ? Math.Min(innerWidth / 4.6, innerHeight * .23)
            : Math.Max(1, Math.Min((innerWidth - 16) / 3.2, innerHeight * .28));
        DetailTitleText.MaxWidth = DetailHasHeader ? width : innerWidth;
        DetailTitleFit.MaxHeight = Math.Max(1, DetailHasHeader ? header - 8 : innerHeight * .53);
        DetailBladeMetadata.MaxWidth = innerWidth;
        DetailMetadataFit.MaxHeight = Math.Max(1, innerHeight * .39);
        DetailLogo.MaxWidth = Math.Max(1, innerWidth - 20);
        DetailLogo.MaxHeight = innerHeight * (xmbEnabled ? .39 : .52);
        DetailsTitle.FontSize = Math.Clamp(Math.Min(width * (horizonEnabled ? .037 : .029), height * .1), 21, 70);
        Credits.FontSize = DetailsSubtitle.FontSize = Math.Clamp(width * .015, 14, 30);
        GameFacts.FontSize = Math.Clamp(width * .011, 13, 21);
        FullDescription.FontSize = Math.Clamp(Math.Min(width * .015, height * .054), 16, 30);
        if (xmbEnabled)
            DescriptionOutline.Margin = new Thickness(Math.Max(0, left - 12), 24, 0, 0);
    }

    private void SizeDetailsGamesFrame(Size size)
    {
        if (!bladesEnabled || desktopMode || DetailBladesFrame.Visibility != Visibility.Visible || size.Width <= 0 || size.Height <= 0) return;
        var scale = Math.Min(size.Width / 1920, size.Height / 1080);
        var inset = new Thickness(192 * scale, 12 * scale, 278 * scale, 10 * scale);
        DetailsBody.Margin = inset;
        DetailsBody.Width = Math.Max(1, size.Width - inset.Left - inset.Right);
        DetailHeaderRow.Height = new GridLength(102 * scale);
        bladeDetailPrompts?.Apply(true, DetailsBody.Width, Math.Max(.1, scale));
        SizeDetailLayout(DetailsHero.RenderSize);
    }
}
