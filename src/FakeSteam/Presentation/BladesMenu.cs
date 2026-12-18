using FakeSteam.Steam;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
namespace FakeSteam.Presentation;

internal sealed record BladeTile(string Title,string? Artwork,string? Subtitle=null,string? Description=null,string? Preview=null)
{
    internal Game? Game { get; init; }
}
public sealed partial class BladesMenu : Grid
{
    private readonly Canvas stage=new(){Width=1920,Height=1080,ClipToBounds=true};
    private readonly Rectangle backdrop=new(){Fill=Brushes.Transparent,IsHitTestVisible=false};
    private readonly Rectangle footer=new(){Height=74,Fill=Brushes.Transparent,IsHitTestVisible=false};
    private readonly Canvas[] bladeCanvases=new Canvas[3];
    private readonly Border?[] paneSurfaces=new Border?[3];
    private readonly List<FrameworkElement>[] paneGems=[[],[],[]];
    private bool gemShading=true;
    public bool GemShading {get=>gemShading;set{if(gemShading==value)return;gemShading=value;foreach(var chrome in chromeViews)if(chrome is not null){chrome.GemShading=value;chrome.InvalidateVisual();}signature="";repaint?.Invoke();}}
    private double paneOpacity=.8;
    public double PaneOpacity {get=>paneOpacity;set{paneOpacity=double.IsFinite(value)?Math.Clamp(value,0,1):.8;foreach(var pane in paneSurfaces)if(pane?.Background is {} brush)brush.Opacity=paneOpacity;foreach(var group in paneGems)foreach(var gem in group)gem.Opacity=paneOpacity;}}
    private bool opaqueSides=true,whiteText;
    public bool OpaqueSides {get=>opaqueSides;set{opaqueSides=value;UpdateSideBackdrop();}}
    public bool WhiteText {get=>whiteText;set{if(whiteText==value)return;whiteText=value;homeGrid.TextInk=collectionGrid.TextInk=value?Brushes.White:Brushes.Black;signature="";repaint?.Invoke();}}
    private void RefreshOcclusion(){
        if(blades.Any(b=>b is null))return;
        for(var i=2;i>=0;i--){
            var own=chromeViews[i].Silhouette;Geometry? cover=null;
            var origin=40+i*84+((TranslateTransform)blades[i].RenderTransform).X;
            for(var j=i+1;j<3;j++){
                var shape=chromeViews[j].Silhouette.CloneCurrentValue();shape.Transform=new TranslateTransform(40+j*84+((TranslateTransform)blades[j].RenderTransform).X-origin,0);
                cover=cover is null?shape:Geometry.Combine(cover,shape,GeometryCombineMode.Union,null);
            }
            // Clip the sheet before its parent casts a shadow outside the silhouette.
            bladeCanvases[i].Clip=cover is null?own:Geometry.Combine(own,cover,GeometryCombineMode.Exclude,null);
        }
        UpdateSideBackdrop();
    }
    private void UpdateSideBackdrop(){
        backdrop.Fill=OpaqueSides?new SolidColorBrush(Color.FromRgb(174,180,182)):Brushes.Transparent;
        if(!OpaqueSides||previousBlade<0){backdrop.Clip=null;return;}
        var body=bodies[previousBlade];var viewport=bladeCanvases[previousBlade];
        if(body.Clip is null||viewport.Clip is null)return;
        Geometry World(FrameworkElement node,Geometry source){
            var transform=node.TransformToAncestor(stage);var origin=transform.Transform(new Point());var x=transform.Transform(new Point(1,0));var y=transform.Transform(new Point(0,1));
            var geometry=source.CloneCurrentValue();geometry.Transform=new MatrixTransform(x.X-origin.X,x.Y-origin.Y,y.X-origin.X,y.Y-origin.Y,origin.X,origin.Y);return geometry;
        }
        Geometry opening=Geometry.Empty;
        for(var i=0;i<3;i++)if(chromeViews[i].GlassOpening is {} bc&&bladeCanvases[i].Clip is {} vc){
            var visible=Geometry.Combine(World(bladeCanvases[i],bc),World(bladeCanvases[i],vc),GeometryCombineMode.Intersect,null);
            opening=Geometry.Combine(opening,visible,GeometryCombineMode.Union,null);
        }
        backdrop.Clip=Geometry.Combine(new RectangleGeometry(new Rect(0,0,stage.Width,stage.Height)),opening,GeometryCombineMode.Exclude,null);
    }
    private Action? repaint;
    private bool resizing;
    private double BodyWidth=>stage.Width-356;
    private const double RecentColumnPitch = 185;
    private const double RecentTileSize = 166;
    private const double RecentRowPitch = 198;
    private const double CenterPaneBrightness = .875;
    internal int GridColumns=>homeGrid.Columns;
    internal int CollectionColumns=>Math.Max(1,(int)Math.Floor((BodyWidth-212)/185));
    private readonly Border[] blades=new Border[3];
    private readonly Canvas[] bodies=new Canvas[3];
    private readonly Grid?[] footerGuides = new Grid?[3];
    internal void SetFooterGuide(int blade, Grid guide)
    {
        footerGuides[blade] = guide;
        if (!bodies[blade].Children.Contains(guide)) bodies[blade].Children.Add(guide);
        const double inset = 44;
        guide.Width = Math.Max(1, BodyWidth - inset * 2);
        ((Viewbox)guide.Children[2]).MaxWidth = guide.Width * .58;
        Place(guide, inset, stage.Height - 78);
    }
    private readonly string[] names=["games","home","settings"];
    private static readonly Color GamesGlassColor = Color.FromRgb(93,139,43);
    private static readonly Color HomeGlassColor = Color.FromRgb(230,149,38);
    private static readonly Color SettingsGlassColor = Color.FromRgb(72,110,151);
    private static readonly Color[] colors=[GamesGlassColor,HomeGlassColor,SettingsGlassColor];
    internal static Color PageGlassColor(int blade) => colors[blade];
    internal SteamAccountStatistics AccountStatistics {get;set;}=new();
    internal int InstalledGames {get;set;}
    private string signature="";
    internal ImageSource? ProfilePortrait
    {
        get;
        set
        {
            if (ReferenceEquals(field, value)) return;
            field = value;
            signature = "";
        }
    }
    private int previousBlade=-1;
    private Button? homePlayButton, homeDetailsButton;
    private TextBlock? homeCaption;
    private IReadOnlyList<BladeTile> homeItems=[];
    private int homeFocus;
    private readonly Action[] refreshBlade=new Action[3];
    private readonly Action<Geometry>[] resizeBladeOpening=new Action<Geometry>[3];
    private readonly BladeChrome[] chromeViews=new BladeChrome[3];
    private ThemeAssets? assets;
    private readonly BladePosterGrid homeGrid=new(){Height=540,ColumnPitch=RecentColumnPitch,CenterGrid=true},collectionGrid=new(){Height=780,ColumnPitch=185};
    private readonly Grid settingsHost=new(){Width=1350,Height=850};
    internal void AttachSettings(FrameworkElement panel){if(settingsHost.Children.Contains(panel))return;settingsHost.Children.Add(panel);}
    internal void DetachSettings(FrameworkElement panel)=>settingsHost.Children.Remove(panel);
    public event Action<int>? BladeChosen,ItemChosen;
    internal event Action<int>? ManageRequested;
    public event Action? PlayRequested,DetailsRequested;
    public BladesMenu(){
        homeGrid.ManageRequested += i => ManageRequested?.Invoke(i + 2);
        collectionGrid.ManageRequested += i => ManageRequested?.Invoke(i);
        homeGrid.Chosen+=i=>ItemChosen?.Invoke(i);collectionGrid.Chosen+=i=>ItemChosen?.Invoke(i);
        Children.Add(new Viewbox{Stretch=Stretch.Uniform,Child=stage});
        backdrop.Width=1920;backdrop.Height=1080;stage.Children.Add(backdrop);
        SizeChanged+=(_,_)=>FitScreen();
        Loaded+=(_,_)=>CompositionTarget.Rendering+=TrackTravel;Unloaded+=(_,_)=>CompositionTarget.Rendering-=TrackTravel;
        for(var i=0;i<3;i++){
            var index=i;var canvas=new Canvas{Width=1750,Height=1080};bladeCanvases[i]=canvas;
            var chrome=new BladeChrome{Width=1750,Height=1080,Label=names[i]};
            Panel.SetZIndex(chrome,1);
            canvas.Children.Add(chrome);chromeViews[index]=chrome;
            var label=Text(names[i],26,Brushes.Black);label.Visibility=Visibility.Hidden;label.LayoutTransform=new RotateTransform(90);Place(label,54,216);canvas.Children.Add(label);
            var body=new Canvas{Width=1564,Height=1080,ClipToBounds=false};
            var restingOpening=Geometry.Parse("M 0,0 L 1564,0 C 1516,360 1516,720 1564,1080 L 0,1080 C 72,720 72,360 0,0 Z");
            void SetRestingOpening(Geometry opening){restingOpening=opening;refreshBlade[index]();}
            Place(body,84,0);canvas.Children.Add(body);bodies[i]=body;
            var viewport=new Border{Width=84,Height=1080,Child=canvas,ClipToBounds=false,RenderTransform=new TranslateTransform(),Effect=new System.Windows.Media.Effects.DropShadowEffect{Color=Colors.Black,ShadowDepth=5,Direction=0,BlurRadius=13,Opacity=.32}};
            void ApplyProfile(){
                Canvas.SetLeft(label,chrome.LabelLeft);
                body.Opacity=Math.Clamp((viewport.ActualWidth-84)/60,0,1);
                if (chrome.GlassOpening is { } opening)
                {
                    var clip = opening.CloneCurrentValue();
                    var origin = opening.Transform.Value;
                    origin.Translate(-84, 0);
                    clip.Transform = new MatrixTransform(origin);
                    body.Clip = clip;
                }
                if(IsLoaded)occlusionDirty=true;
                else RefreshOcclusion();
            }
            void RefreshShape(){var opening=restingOpening.CloneCurrentValue();opening.Transform=new TranslateTransform(84,0);chrome.SetPaneOpening(opening);chrome.Update(viewport.ActualWidth>0?viewport.ActualWidth:viewport.Width,stage.Height);ApplyProfile();}
            chrome.ProfileChanged+=ApplyProfile;refreshBlade[index]=RefreshShape;resizeBladeOpening[index]=SetRestingOpening;viewport.SizeChanged+=(_,_)=>RefreshShape();
            Place(viewport,40+i*84,0);stage.Children.Add(viewport);blades[i]=viewport;
            viewport.MouseLeftButtonDown+=(_,e)=>{BladeChosen?.Invoke(index);e.Handled=true;};
        }
        footer.Width=1920;Place(footer,0,1006);stage.Children.Add(footer);
    }
    private bool occlusionDirty;
    private readonly double[] lastTravel=new double[3];
    private void TrackTravel(object? sender,EventArgs e)
    {
        if (!IsVisible) return;
        for (var i=0;i<blades.Length;i++)
        {
            var x=((TranslateTransform)blades[i].RenderTransform).X;
            occlusionDirty|=x!=lastTravel[i];
            lastTravel[i]=x;
        }
        if (!occlusionDirty) return;
        occlusionDirty=false;
        RefreshOcclusion();
    }
    private void FitScreen(){
        if(resizing||ActualWidth<1||ActualHeight<1)return;
        var scale=Math.Min(ActualWidth/1920,ActualHeight/1080);var width=ActualWidth/scale;var height=ActualHeight/scale;
        if(Math.Abs(stage.Width-width)<.1&&Math.Abs(stage.Height-height)<.1)return;
        resizing=true;
        try{
            stage.Width=backdrop.Width=footer.Width=width;stage.Height=backdrop.Height=height;Canvas.SetTop(footer,height-74);
            for(var i=0;i<3;i++){
                bladeCanvases[i].Width=chromeViews[i].Width=width;bladeCanvases[i].Height=chromeViews[i].Height=blades[i].Height=height;
                bodies[i].Width=BodyWidth;bodies[i].Height=height;
                var geometry=new StreamGeometry();using(var g=geometry.Open()){
                    g.BeginFigure(new Point(0,0),true,true);g.LineTo(new Point(BodyWidth,0),true,false);
                    g.BezierTo(new Point(BodyWidth-48,height/3),new Point(BodyWidth-48,height*2/3),new Point(BodyWidth,height),true,true);
                    g.LineTo(new Point(0,height),true,false);g.BezierTo(new Point(72,height*2/3),new Point(72,height/3),new Point(0,0),true,true);
                }geometry.Freeze();resizeBladeOpening[i](geometry);
            }
            signature="";repaint?.Invoke();
        }finally{resizing=false;}
    }
    internal void Update(ThemeAssets theme,int blade,int focus,string heading,IReadOnlyList<BladeTile> items,BladeTile? featured,string account,string? avatar,string action,bool animate,bool collections=false) =>
        UpdateCore(theme,blade,focus,heading,items,featured,account,avatar,action,animate,collections,false);

    internal void ShowGamesFrame(ThemeAssets theme) =>
        UpdateCore(theme,0,0,"games",[],null,"",null,"",false,false,true);

    private void UpdateCore(ThemeAssets theme,int blade,int focus,string heading,IReadOnlyList<BladeTile> items,BladeTile? featured,string account,string? avatar,string action,bool animate,bool collections,bool frameOnly){
        animate&=CarouselMotion.Enabled;
        repaint=()=>UpdateCore(theme,blade,blade==1?homeFocus:focus,heading,items,featured,account,avatar,action,false,collections,frameOnly);
        if(!ReferenceEquals(assets,theme)){assets=theme;signature="";}
        var artworkRevision = collections ? theme.CollectionRevision : theme.CoverRevision;
        var key=$"{artworkRevision}/{AccountStatistics}/{InstalledGames}/{GemShading}/{WhiteText}/{blade}/{(blade==1?0:focus)}/{collections}/{frameOnly}/{heading}/{account}/{avatar}/{featured}/"+string.Join('|',items.Select(i=>i.Title+":"+i.Artwork+":"+i.Game?.Key+":"+i.Subtitle+":"+i.Description+":"+i.Preview));
        if(key==signature)
        {
            if(blade==1)
            {
                if(homePlayButton?.Content is TextBlock caption&&caption.Text!=action)
                {
                    caption.Text=action;
                    System.Windows.Automation.AutomationProperties.SetName(homePlayButton,action);
                }
                SelectHome(focus,animate);
            }
            return;
        }
        signature=key;
        var oldBlade=previousBlade;var bladeChanged=oldBlade>=0&&oldBlade!=blade;var movingBlade=Math.Max(oldBlade,blade);previousBlade=blade;
        if(bladeChanged||oldBlade<0||resizing)for(var i=0;i<3;i++){
            var x=i>blade?stage.Width-332:0;
            var move=animate&&bladeChanged&&i==movingBlade;
            var motion=(TranslateTransform)blades[i].RenderTransform;
            Move(motion,TranslateTransform.XProperty,x,move);
            Move(blades[i],WidthProperty,i>blade?84:stage.Width-248,move);
            bodies[i].IsHitTestVisible=i==blade;
            chromeViews[i].Aim(i>blade?-1:1,move);chromeViews[i].PageFace=i>=blade;chromeViews[i].SetTab(colors[i],i==blade);
            var adjacent=Math.Abs(i-blade)<=1;blades[i].Effect=new System.Windows.Media.Effects.DropShadowEffect{Color=Colors.Black,ShadowDepth=adjacent?0:9,Direction=i<blade?180:0,BlurRadius=adjacent?27:20,Opacity=adjacent?.48:.34};
            refreshBlade[i]();
        }
        collectionGrid.Width=BodyWidth-188;collectionGrid.Height=stage.Height-300;settingsHost.Width=BodyWidth-132;settingsHost.Height=stage.Height-260;
        homeGrid.Width=collectionGrid.Width;
        homeGrid.Height=RecentRowPitch*2;
        var content=bodies[blade];content.Children.Clear();paneGems[blade].Clear();
        content.RenderTransform=Transform.Identity;content.BeginAnimation(OpacityProperty,null);content.Opacity=1;
        var color=colors[blade];
        // The opening can bow left of the page origin as the blade turns.
        const double leftBleed = 56;
        var surface=new Border{Width=BodyWidth+24+leftBleed,Height=stage.Height,Background=GemShading?GemPane(color):new SolidColorBrush(GlassTone(color,CenterPaneBrightness))};
        surface.Background.Opacity=PaneOpacity;
        paneSurfaces[blade]=surface;
        Place(surface,-leftBleed,0);
        content.Children.Add(surface);
        if (GemShading)
        {
            var glow = new RadialGradientBrush
            {
                Center = new Point(.55, .58),
                GradientOrigin = new Point(.61, .58),
                RadiusX = .57,
                RadiusY = .53
            };
            glow.GradientStops.Add(new GradientStop(GlassTone(color, 1.64, 73), 0));
            glow.GradientStops.Add(new GradientStop(GlassTone(color, 1.46, 43), .43));
            glow.GradientStops.Add(new GradientStop(GlassTone(color, 1.24, 0), 1));
            var reflection = new Border
            {
                Width = surface.Width,
                Height = surface.Height,
                Background = glow,
                Opacity = PaneOpacity,
                IsHitTestVisible = false
            };
            Place(reflection, -leftBleed, 0);
            paneGems[blade].Add(reflection);
            content.Children.Add(reflection);
        }
        content.Children.Add(EdgePanel(false,color));
        content.Children.Add(EdgePanel(true,color,blade == 0 ? 88 : 114));
        if (frameOnly)
        {
            RefreshOcclusion();
            return;
        }
        var header=Text(heading,38,Brushes.Black);Place(header,116,38);content.Children.Add(header);
        var brand=Text("SteamBoy",23,new SolidColorBrush(Color.FromArgb(170,0,0,0)));Place(brand,BodyWidth-248,47);content.Children.Add(brand);
        var rule=new Rectangle{Width=BodyWidth-208,Height=2,Fill=new SolidColorBrush(Color.FromArgb(70,70,48,12))};Place(rule,100,100);if(!GemShading)content.Children.Add(rule);
        if(blade==1)Home(content,focus,items,featured,account,avatar,action,animate&&!bladeChanged);
        else if(blade==0){if(collections)GridItems(content,focus,items,heading,true,animate&&!bladeChanged);else GameList(content,focus,items,animate&&!bladeChanged);}
        else{if(settingsHost.Parent is Panel parent)parent.Children.Remove(settingsHost);Place(settingsHost,88,130);content.Children.Add(settingsHost);}
        if (footerGuides[blade] is { } guide) SetFooterGuide(blade, guide);
        RefreshOcclusion();
    }
    private void Home(Canvas content,int focus,IReadOnlyList<BladeTile> items,BladeTile? featured,string account,string? avatar,string action,bool animate){
        homeItems=items.Take(homeGrid.Columns*2).ToArray();
        homePlayButton=homeDetailsButton=null;
        var profile=Card(490,225);Place(profile,100,130);content.Children.Add(profile);
        var profileContent = new StackPanel { Margin = new Thickness(18, 12, 18, 16) };
        profile.Child = profileContent;
        var name = Text(account, 28, Brushes.Black);
        name.TextWrapping = TextWrapping.Wrap;
        profileContent.Children.Add(name);
        var profileFacts = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        profileContent.Children.Add(profileFacts);
        var portrait = Picture(ProfilePortrait is null ? avatar : null, 100, 100);
        if (ProfilePortrait is { } photo) portrait.Child = new Image { Source = photo, Stretch = Stretch.Uniform };
        portrait.Margin = new Thickness(0, 0, 16, 0);
        portrait.VerticalAlignment = VerticalAlignment.Top;
        DockPanel.SetDock(portrait, Dock.Left);
        profileFacts.Children.Add(portrait);
        var stats = new StackPanel();
        profileFacts.Children.Add(stats);
        var values=new[]{("Games installed",InstalledGames.ToString("N0")),("Steam Level",AccountStatistics.Level?.ToString("N0")??"—"),("Achievements",AccountStatistics.Achievements?.ToString("N0")??"—")};
        foreach (var (label, value) in values)
        {
            var stat = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };
            var number = Text(value, 22, Brushes.Black);
            number.Margin = new Thickness(12, 0, 0, 0);
            DockPanel.SetDock(number, Dock.Right);
            var caption = Text(label, 22, Brushes.Black);
            caption.TextWrapping = TextWrapping.Wrap;
            stat.Children.Add(number);
            stat.Children.Add(caption);
            stats.Children.Add(stat);
        }
        var featuredCard = RaisedRecentGlass(BodyWidth - 738);
        Place(featuredCard, 620, 130);
        content.Children.Add(featuredCard);
        if(featured is not null){
            featuredCard.MouseRightButtonDown += (_, e) => { e.Handled = true; ManageRequested?.Invoke(0); };
            var featuredBody = new DockPanel { Margin = new Thickness(12) };
            var poster = Picture(featured.Artwork, 130, 195);
            poster.VerticalAlignment = VerticalAlignment.Top;
            poster.Margin = new Thickness(0, 0, 18, 0);
            DockPanel.SetDock(poster, Dock.Left);
            featuredBody.Children.Add(poster);
            var text = new StackPanel { Margin = new Thickness(0, 3, 0, 0) };
            featuredBody.Children.Add(text);
            featuredCard.Child = featuredBody;
            var title=Text(featured.Title,29,Brushes.Black);
            title.MaxHeight=70;title.TextWrapping=TextWrapping.Wrap;title.TextTrimming=TextTrimming.CharacterEllipsis;
            text.Children.Add(title);
            if (!string.IsNullOrWhiteSpace(featured.Subtitle))
            {
                var facts = Text(featured.Subtitle, 19, Brushes.Black);
                facts.TextWrapping = TextWrapping.Wrap;
                text.Children.Add(facts);
            }
            if (!string.IsNullOrWhiteSpace(featured.Description))
            {
                var summary = Text(featured.Description, 17, Brushes.Black);
                summary.Margin = new Thickness(0, 3, 0, 0);
                summary.TextWrapping = TextWrapping.Wrap;
                summary.TextTrimming = TextTrimming.WordEllipsis;
                summary.MaxHeight = 68;
                text.Children.Add(summary);
            }
            var commands = new WrapPanel { Margin = new Thickness(0, 9, 0, 0) };
            homePlayButton=Button(action,()=>PlayRequested?.Invoke(),180);
            homePlayButton.Margin = new Thickness(0, 0, 10, 0);
            homeDetailsButton=Button("Details",()=>DetailsRequested?.Invoke(),180);
            commands.Children.Add(homePlayButton);
            commands.Children.Add(homeDetailsButton);
            text.Children.Add(commands);
        }else {
            var empty = Text("Your recently played games will appear here.", 26, Brushes.Black);
            empty.Margin = new Thickness(16);
            empty.TextWrapping = TextWrapping.Wrap;
            empty.VerticalAlignment = VerticalAlignment.Center;
            featuredCard.Child = empty;
        }
        featuredCard.Measure(new Size(featuredCard.Width, double.PositiveInfinity));
        profile.Measure(new Size(profile.Width, double.PositiveInfinity));
        var shelfTop = Math.Max(377, 152 + Math.Max(profile.DesiredSize.Height, featuredCard.DesiredSize.Height));
        content.Children.Add(At(Text("Recently played",24,Brushes.Black),110,shelfTop));
        var key=WhiteText+"/home/"+CoverKey+"/"+string.Join('|',homeItems.Select(i=>i.Title+i.Artwork+i.Game?.Key));
        homeGrid.Configure(key,homeItems,focus>=2&&focus-2<homeItems.Count?focus-2:-1,RecentRowPitch,RecentTileSize,false,
            (tile,on)=>Poster(tile,RecentTileSize,RecentTileSize,on,Stretch.UniformToFill),animate);
        Place(homeGrid,(BodyWidth-homeGrid.Width+24)/2,shelfTop+43);content.Children.Add(homeGrid);
        homeCaption=Text("",17,Brushes.Black);homeCaption.Width=BodyWidth-188;homeCaption.TextTrimming=TextTrimming.CharacterEllipsis;
        Place(homeCaption,100,stage.Height-105);content.Children.Add(homeCaption);
        SelectHome(focus,animate);
    }
    internal bool SelectHome(int focus,bool animate)
    {
        if(previousBlade!=1||homeCaption is null||signature.Length==0)return false;
        homeFocus=focus;
        if(homePlayButton is not null) StyleHomeButton(homePlayButton,focus==0);
        if(homeDetailsButton is not null) StyleHomeButton(homeDetailsButton,focus==1);
        var selected=focus>=2&&focus-2<homeItems.Count?focus-2:-1;
        homeGrid.Select(selected,animate);
        homeCaption.Text=selected>=0?homeItems[selected].Title:"";
        homeCaption.Visibility=selected>=0?Visibility.Visible:Visibility.Collapsed;
        return true;
    }
    private void GridItems(Canvas content,int focus,IReadOnlyList<BladeTile> items,string heading,bool collections,bool animate){
        collectionGrid.ListMode=false;collectionGrid.ListOffsetChanged=null;collectionGrid.Width=BodyWidth-188;
        var key=WhiteText+"/"+heading+"/"+collections+"/"+CoverKey+"/"+assets?.CollectionRevision+"/"+string.Join('|',items.Select(i=>i.Title+i.Artwork+i.Game?.Key));
        collectionGrid.Configure(key,items,focus,collections?250:300,collections?170:240,true,(tile,on)=>Poster(tile,collections?170:160,collections?170:240,on),animate);
        Place(collectionGrid,100,150);content.Children.Add(collectionGrid);
        if(items.Count==0)content.Children.Add(At(Text("Nothing here yet",28,Brushes.Black),100,180));
        else content.Children.Add(At(Text($"{focus+1} / {items.Count}   ·   {items[focus].Title}",21,Brushes.Black),100,stage.Height-125));
    }
    internal static Brush GemPane(Color color){
        var brush=new RadialGradientBrush{Center=new Point(.52,.53),GradientOrigin=new Point(.45,.41),RadiusX=.67,RadiusY=.77};
        foreach(var (offset,brightness) in new[]{(0d,1.69),(.31,1.58),(.63,1.38),(.85,1.17),(1d,1.02)})
            brush.GradientStops.Add(new GradientStop(GlassTone(GlassTone(color,brightness),CenterPaneBrightness),offset));
        return brush;
    }
    internal static Brush FrostTint(bool dark)=>new SolidColorBrush(Color.FromArgb(92,245,250,249));
    private Border FrostPanel(double w,double h)=>new(){Tag="BladeFrost",Width=w,MinHeight=h,CornerRadius=new CornerRadius(14),Background=FrostTint(WhiteText),BorderBrush=new SolidColorBrush(Color.FromArgb(95,245,255,246)),BorderThickness=new Thickness(1)};
    private Border Card(double w,double h){var panel=FrostPanel(w,h);panel.Effect=new System.Windows.Media.Effects.DropShadowEffect{BlurRadius=8,ShadowDepth=2,Opacity=.16};return panel;}
    private static Border RaisedRecentGlass(double width)
    {
        var face = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(148, 255, 250, 224), 0),
                new GradientStop(Color.FromArgb(67, 255, 238, 199), .035),
                new GradientStop(Color.FromArgb(18, 255, 238, 199), .12),
                new GradientStop(Colors.Transparent, .31),
                new GradientStop(Colors.Transparent, .82),
                new GradientStop(Color.FromArgb(48, 64, 39, 10), .99),
                new GradientStop(Color.FromArgb(22, 255, 234, 184), 1)
            }
        };
        var bevel = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(.13, 1),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(232, 255, 249, 223), 0),
                new GradientStop(Color.FromArgb(112, 255, 234, 182), .23),
                new GradientStop(Color.FromArgb(85, 118, 75, 27), .64),
                new GradientStop(Color.FromArgb(163, 101, 59, 16), 1)
            }
        };
        return new Border
        {
            Tag = "RaisedRecentGlass",
            Width = width,
            MinHeight = 225,
            CornerRadius = new CornerRadius(20),
            BorderThickness = new Thickness(2),
            BorderBrush = bevel,
            Background = face,
            Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                Color = Color.FromRgb(79, 44, 12),
                BlurRadius = 13,
                ShadowDepth = 4,
                Direction = 270,
                Opacity = .27
            }
        };
    }
    private Border Picture(string? art,double w,double h,Stretch stretch=Stretch.Uniform){var bitmap=string.IsNullOrEmpty(art)?null:assets?.BoxImage(art,(int)Math.Ceiling(w*2));return new Border{Width=w,Height=h,ClipToBounds=stretch==Stretch.UniformToFill,Background=new SolidColorBrush(Color.FromArgb(70,22,27,30)),Child=bitmap is null?null:AnimatedArtwork.View(bitmap,stretch)};}
    private string CoverKey => $"{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(assets!)}/{assets?.CoverRevision}";
    private string? TileArtwork(BladeTile tile) => tile.Game is { } game
        ? assets?.SteamArt(game, SteamArtworkSlot.Square) ?? assets?.CoverArt(game) : tile.Artwork;
    internal void RefreshSquareArtwork(Game game)
    {
        homeGrid.RefreshSquareArtwork(game);
        collectionGrid.RefreshSquareArtwork(game);
    }
    private Border Poster(BladeTile tile,double w,double h,bool selected,Stretch stretch=Stretch.Uniform){var art=TileArtwork(tile);var image=Picture(art,w,h,stretch);if(art is null){var label=Text(tile.Title,26,Brushes.Black);label.TextAlignment=TextAlignment.Center;label.TextWrapping=TextWrapping.Wrap;label.VerticalAlignment=VerticalAlignment.Center;image.Child=label;}return new Border{Width=w+14,Height=h+14,Padding=new Thickness(3),CornerRadius=new CornerRadius(4),BorderBrush=selected?Brushes.White:new SolidColorBrush(Color.FromArgb(100,70,50,20)),BorderThickness=new Thickness(selected?4:1),Background=selected?new SolidColorBrush(Color.FromRgb(104,148,29)):Brushes.Transparent,Child=image,ToolTip=tile.Title,Cursor=Cursors.Hand};}
    private Button Button(string caption, Action click, double width)
    {
        var button = new Button
        {
            Content = Text(caption, 23, Brushes.Black),
            Template = StandardControls.ButtonTemplate,
            Width = width,
            Height = 54,
            Cursor = Cursors.Hand,
            Margin = new Thickness(0)
        };
        System.Windows.Automation.AutomationProperties.SetName(button, caption);
        button.Click += (_, e) => { click(); e.Handled = true; };
        return button;
    }
    private void StyleHomeButton(Button button,bool selected)
    {
        if (button.Tag is bool prior && prior==selected) return;
        button.Tag=selected;
        button.Background=DialogPalette.BladeAction(DialogPalette.BladeSurface.Home,selected,WhiteText,GemShading);
        button.BorderBrush=selected?Brushes.White:new SolidColorBrush(Color.FromRgb(133,100,46));
        button.BorderThickness=new Thickness(selected?4:1);
    }
    internal static System.Windows.Media.Effects.DropShadowEffect LetterHalo(bool whiteText) => new()
    {
        Color = whiteText ? Colors.Black : Color.FromRgb(255, 248, 224),
        Opacity = whiteText ? 1 : .95,
        BlurRadius = whiteText ? 4 : 5,
        ShadowDepth = 0
    };
    private TextBlock Text(string text,double size,Brush color)=>new(){Text=text,FontSize=size,Foreground=WhiteText?Brushes.White:Brushes.Black,FontFamily=new FontFamily("Segoe UI"),FontWeight=WhiteText?FontWeights.SemiBold:FontWeights.Medium,Effect=LetterHalo(WhiteText)};
    private static T At<T>(T view,double x,double y)where T:UIElement{Place(view,x,y);return view;}
    private static void Place(UIElement view,double x,double y){Canvas.SetLeft(view,x);Canvas.SetTop(view,y);}
    private static void Move(Animatable target,DependencyProperty property,double value,bool animate){var current=(double)target.GetValue(property);target.BeginAnimation(property,null);target.SetValue(property,value);if(animate&&Math.Abs(current-value)>.1)target.BeginAnimation(property,Travel(current,value));}
    private static void Move(UIElement target,DependencyProperty property,double value,bool animate){var current=(double)target.GetValue(property);target.BeginAnimation(property,null);target.SetValue(property,value);if(animate&&Math.Abs(current-value)>.1)target.BeginAnimation(property,Travel(current,value));}
    private static DoubleAnimation Travel(double from, double to) =>
        CarouselMotion.AtTargetFrameRate(new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(480))
        { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
}


