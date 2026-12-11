using System.Text.Json;

using System.Windows;

using System.Windows.Controls;

using System.Windows.Media;

using System.Windows.Media.Animation;

using System.Windows.Media.Imaging;

using System.Windows.Shapes;

using FakeSteam.Steam;



namespace FakeSteam.Presentation;



internal static class CartridgeVisual

{

    private const int InsertionDelay = 420, ImpactFrame = 474;

    private const double ImpactDrop = 28, ImpactScale = 1.05;

    private const double Lift = -20, LiftScale = 1.08;

    private const double DiscApproachScale = 1.16, DiscApproachLift = -14;

    private const double StageWidth = 270, StageHeight = 302;

    public const double StageAspect = StageWidth / StageHeight;



    private sealed record Layout(string File, double[] Bounds, double[][] Points, double[] Ellipse,

        double[] Hole, double[] Pivot, bool Disc, bool Tall, double Scale, double DiscDiameter,bool AutoDiscGeometry=false,double[]? CenterOffset=null,double DiameterScale=1,double[]? LabelOffset=null,double LabelScale=1,
        bool GreenLabel = false, double? DepthToHeight = null);

    internal static string PlatformTemplate(Game game, ThemeAssets theme, IReadOnlyList<SteamCollection> collections)
    {
        if (game.EpicAppId is not null || collections.Any(collection =>
            (theme.Roles.Platform(collection) == EpicLibrary.Key || ConsoleCollections.Key(collection.Name) == EpicLibrary.Key) &&
            collection.Games.Any(member => member.Key == game.Key))) return EpicLibrary.Key;
        var key = ConsolePriority.FirstOrDefault(console => collections.Any(collection =>
            theme.Roles.Platform(collection) == console && collection.Games.Any(member => member.Key == game.Key)));
        if (key is null && theme.CasePlatform(game, collections) is ("ps3" or "ps4" or "psp" or "psvita" or "gb" or "nes" or "wii" or "wiiu") and var platform)
            key = platform;
        if (key is not ("ps1" or "ps2" or "ps3" or "ps4" or "ps5" or "psp" or "psvita" or "gb" or "nes" or "wii" or "wiiu") && collections.Any(collection =>
            ThemeAssets.CollectionFileKey(collection.Name) == "NONSTEAM" && collection.Games.Any(member => member.Key == game.Key)))
            return "nonsteam";
        return key ?? "default";
    }

    internal static string MediaTemplate(Game game, ThemeAssets theme, IReadOnlyList<SteamCollection> collections) =>
        theme.CartridgeOverride(game) ?? AutomaticMediaTemplate(game, theme, collections);

    internal static string AutomaticMediaTemplate(Game game, ThemeAssets theme, IReadOnlyList<SteamCollection> collections)
    {
        var key = PlatformTemplate(game, theme, collections);
        if (game.IsShortcut && key is "gb" or "gbc" or "gba" or "default" or "nonsteam")
        {
            var pokemon = LaunchBoxMedia.ShortcutTitleKey(game.Name) switch
            {
                "pokemonred" => "Pokemon Red",
                "pokemonblue" => "Pokemon Blue",
                "pokemonyellow" => "Pokemon Yellow",
                "pokemonsilver" => "Pokemon Silver",
                "pokemongold" => "Pokemon Gold",
                "pokemoncrystal" => "Pokemon Crystal",
                "pokemonsapphire" => "Pokemon Sapphire",
                "pokemonleafgreen" => "Pokemon LeafGreen",
                "pokemonfirered" => "FireRed",
                "pokemonruby" => "Ruby",
                "pokemonemerald" => "Emerald",
                _ => null
            };
            if (pokemon is not null) return pokemon;
        }
        return (key, game.ArtworkId) switch
        {
            ("gba", 2633050965) => "Ruby",
            ("gba", 2799784268) => "Emerald",
            ("gba", 3504504340) => "FireRed",
            ("n64", 2299291453 or 3547474079 or 3705690863) => "n64 zelda",
            ("n64", _) when ThemeAssets.CollectionFileKey(game.Name) is "THELEGENDOFZELDAMAJORASMASK" or "MAJORASMASK" => "n64 zelda",
            ("switch2", _) => "switch 2",
            _ => key
        };
    }
    internal static string[] MediaTemplates => Layouts.Value.Keys.ToArray();
    internal static bool IsMediaTemplate(string key) => Layouts.Value.ContainsKey(key);

    internal static BitmapSource? TemplateImage(ThemeAssets theme, string key) =>
        ReadLayout(theme, key) is { } layout ? ReadShell(theme, layout.File) : null;
    private sealed record WaterRipple(LiquidEffect Effect);



    private static readonly Lazy<Dictionary<string, Layout>> Layouts = new(() =>

    {

        using var stream = Application.GetResourceStream(Resource("layout.json")).Stream;

        return JsonSerializer.Deserialize<Dictionary<string, Layout>>(stream)!;

    });



    private static readonly string[] ConsolePriority = ["ps5", "ps4", "ps3", "ps2", "ps1", "psvita", "psp", "gbc", "gba", "gb", "snes", "n64", "xbox360", "xbox", "gamecube", "3ds", "ds", "switch2", "switch", "nes", "wiiu", "wii"];

    private static Uri Resource(string file) => new($"pack://application:,,,/SteamBoy;component/Cartridges/{Uri.EscapeDataString(file)}");



    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ThemeAssets,Dictionary<string,PhysicalArtwork>> PreparedArtwork=new();
    private sealed class LiveLayoutFile
    {
        internal (string Path, long Stamp, long Length) Version;
        internal Dictionary<string, Layout>? Layouts;
    }
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ThemeAssets, LiveLayoutFile> LiveLayouts = new();

    public static CarouselVisual? Create(Game game,ThemeAssets theme,IReadOnlyList<SteamCollection> collections)=>CreateWithSurface(game,theme,collections,null);

    internal readonly record struct MediaPreview(MediaCrop Crop, string? ImagePath);

    internal static CarouselVisual? CreateWithSurface(Game game, ThemeAssets theme, IReadOnlyList<SteamCollection> collections, FrameworkElement? effectSurface, MediaPreview? preview = null)

    {

        if (!theme.CartridgeMediaEnabled && preview is null) return null;
        var key = MediaTemplate(game, theme, collections);
        var layout=ReadLayout(theme,key);

        if(layout is null){key="default";layout=ReadLayout(theme,key);}

        if(layout is null)return null;

        var shell=ReadShell(theme,layout.File,layout.AutoDiscGeometry || !layout.Disc);

        if(shell is null){key="default";layout=ReadLayout(theme,key);shell=layout is null?null:ReadShell(theme,layout.File,layout.AutoDiscGeometry);}

        if(shell is null||layout is null)return null;

        var greenLabel = layout.GreenLabel || key is "default" or "ps1" or "ps2" or "ps5" or EpicLibrary.Key;
        if(layout.Disc&&layout.AutoDiscGeometry&&DiscTemplate.Measure(shell) is {} discGeometry)
            layout=layout with{Pivot=[discGeometry.CenterX,discGeometry.CenterY],DiscDiameter=discGeometry.Diameter,Bounds=greenLabel?DetectLabel(shell)??layout.Bounds:layout.Bounds};

        if(layout.Bounds.Length!=4){

            var bounds=DetectLabel(shell);

            if(bounds is null)return null;

            layout=layout with{Bounds=bounds};

        }

        if(layout.CenterOffset is {Length:2} offset)layout=layout with{Pivot=[layout.Pivot[0]+offset[0],layout.Pivot[1]+offset[1]]};
        layout=layout with{DiscDiameter=layout.DiscDiameter*Math.Clamp(layout.DiameterScale,.6,1.4)};
        var crop = preview?.Crop ?? theme.MediaCropFor(game);
        var customPath = preview?.ImagePath ?? theme.MediaImageFor(game);
        var sourcePath = customPath ?? theme.SteamArt(game, SteamArtworkSlot.Wide);
        var sourceImage = theme.BoxImage(sourcePath, 900);
        var label = sourceImage ?? (key == "nonsteam" ? HandwrittenTitle(game.Name) : null);
        if (label is null && (layout.GreenLabel || key is "default" or EpicLibrary.Key)) label = DefaultTitle(game.Name);

        const double naturalWidth = 244;

        var width = naturalWidth * layout.Scale;

        var height = width * shell.PixelHeight / shell.PixelWidth;
        var artworkBounds = new Rect(0, 0, width, height);
        var cartridgeOutline = layout.Disc ? null : VectorOutline(shell, width, height, out artworkBounds);
        var cartridgeDepth = layout.DepthToHeight is > 0 and < double.PositiveInfinity
            ? artworkBounds.Height * layout.DepthToHeight.Value : Math.Clamp(width * .038, 4, 9);

        var fixedDisc = key == "gamecube";

        // Match the center hole in the original 920 × 755 GameCube artwork.

        var center = fixedDisc ? new Point(width * 459 / 920, height * 493 / 755)

            : new Point(width * layout.Pivot[0], height * layout.Pivot[1]);

        if(fixedDisc&&layout.CenterOffset is {Length:2} fixedOffset)center+=new Vector(fixedOffset[0]*width,fixedOffset[1]*height);
        var spin = new RotateTransform(0, center.X, center.Y);

        var slot=layout.Bounds;var labelBounds=new Rect(slot[0]*width,slot[1]*height,slot[2]*width,slot[3]*height);

        var printableRadius=width*layout.DiscDiameter/2;
        if(key=="nonsteam")labelBounds=layout.AutoDiscGeometry?new Rect(center.X-printableRadius*.66,center.Y+printableRadius*.42,printableRadius*1.32,printableRadius*1.32*225/600):new Rect(width*.25,height*.68,width*.50,width*.50*225/600);
        var labelScale=Math.Clamp(layout.LabelScale,.5,1.5);var labelOffset=layout.LabelOffset is {Length:2} shift?new Vector(shift[0]*width,shift[1]*height):default;
        labelBounds=new Rect(labelBounds.X+labelBounds.Width*(1-labelScale)/2+labelOffset.X,labelBounds.Y+labelBounds.Height*(1-labelScale)/2+labelOffset.Y,labelBounds.Width*labelScale,labelBounds.Height*labelScale);
        var labelClip=label is null?null:Clip(layout,labelBounds.Width,labelBounds.Height,new RectangleGeometry(new Rect(0,0,labelBounds.Width,labelBounds.Height),2,2));

        var physicalRadius=width*(fixedDisc?512d/920*Math.Clamp(layout.DiameterScale,.6,1.4):layout.DiscDiameter)/2;

        var artworkCache=PreparedArtwork.GetOrCreateValue(theme);
        var shellPath=ResolveTemplatePath(theme,layout.File);
        long Stamp(string? path)=>path is not null&&File.Exists(path)?File.GetLastWriteTimeUtc(path).Ticks:0;
        var artworkKey=game.Key+"|"+game.Name+"|"+key+"|"+JsonSerializer.Serialize(layout)+"|"+crop+"|"+sourcePath+"|"+Stamp(sourcePath)+"|"+Stamp(shellPath);
        var animatedTextures = ReferenceEquals(label, sourceImage) && AnimatedArtwork.HasAnimation(sourceImage)
            ? new List<ImageBrush>() : null;
        if(!artworkCache.TryGetValue(artworkKey,out var physical)){
            if (label is not null && ReferenceEquals(label, sourceImage) && crop != MediaCrop.Centered && labelBounds.Width > 0 && labelBounds.Height > 0)
                label = crop.Apply(label, labelBounds.Width / labelBounds.Height);
            physical=new PhysicalArtwork(shell,label,width,height,labelBounds,labelClip,layout.Disc,center,physicalRadius,greenLabel,layout.AutoDiscGeometry,cartridgeDepth);
            if(artworkCache.Count>=16)artworkCache.Remove(artworkCache.Keys.First());
            artworkCache[artworkKey]=physical;
        }

        var front = physical.CreateView(spin, out var setFrontYaw, animatedTextures);

        FrameworkElement stroke;

        double halfWidth;

        var contactBottom = height;

        if (layout.Disc)

        {

            var diameter = width * (fixedDisc ? 512.0 / 920*Math.Clamp(layout.DiameterScale,.6,1.4) : layout.DiscDiameter) + 17;

            stroke = new Ellipse { Width = diameter, Height = diameter, Stroke = Brushes.White, StrokeThickness = 3 };

            Place(stroke, center.X - diameter * .5, center.Y - diameter * .5);

            halfWidth = diameter * .5;

        }

        else

        {

            var shellBounds = artworkBounds;

            center.X = shellBounds.Left + shellBounds.Width / 2;

            halfWidth = shellBounds.Width / 2 + 7;

            contactBottom = shellBounds.Bottom;

            stroke = new System.Windows.Shapes.Path {

                Data = cartridgeOutline, Stroke = Brushes.White, StrokeThickness = 3,

                StrokeLineJoin = PenLineJoin.Round, Width = width + 16, Height = height + 16

            };

            Place(stroke, -8, -8);

        }

        stroke.IsHitTestVisible = false;

        stroke.Opacity = 0;

        front.Children.Insert(0, stroke);
        var yawPivot = layout.Disc ? center.X : width / 2;
        var selectorYaw = new ScaleTransform(1, 1, yawPivot - Canvas.GetLeft(stroke), 0);
        stroke.RenderTransform = selectorYaw;



        var transform = new TransformGroup();

        var grow = new ScaleTransform(1, 1, center.X, layout.Disc ? center.Y : height * .52);

        var drop = new TranslateTransform();

        if (!layout.Disc) transform.Children.Add(spin);

        transform.Children.Add(grow);

        transform.Children.Add(drop);

        front.RenderTransform = transform;



        var stage = new Canvas { Width = StageWidth, Height = StageHeight, IsHitTestVisible = false };

        if (fixedDisc) stage.UseLayoutRounding = false;

        var top = layout.Tall || layout.Disc ? 128 - height * .62 : 121 - height * .52;

        var left = (stage.Width - width) * .5;

        Place(front, left, top);

        var mirror = physical.CreateView(spin, out var setMirrorYaw, animatedTextures);
        if (animatedTextures is { Count: > 0 }) AnimatedArtwork.Bind(stage, sourceImage!, frame =>
        {
            if (crop != MediaCrop.Centered && labelBounds.Width > 0 && labelBounds.Height > 0)
                frame = crop.Apply(frame, labelBounds.Width / labelBounds.Height);
            var texture = PhysicalArtwork.Composite(shell, frame, width, height, labelBounds, labelClip, greenLabel, scale: 1.5);
            foreach (var brush in animatedTextures) brush.ImageSource = texture;
        });

        mirror.RenderTransform = new TransformGroup { Children = { transform, new ScaleTransform(1, -1, 0, height + 3) } };

        mirror.Opacity = .20;

        mirror.OpacityMask = new LinearGradientBrush(Colors.Transparent, Colors.Black, 90);

        Place(mirror, left, top);

        stage.Children.Add(mirror);

        var ground=layout.Disc?top+center.Y+physicalRadius+4:top+grow.CenterY+(contactBottom-grow.CenterY)*ImpactScale+ImpactDrop;

        var contactShadow=new Ellipse{Width=halfWidth*1.9,Height=10+halfWidth*.08,Opacity=.4,

            Fill=new RadialGradientBrush{GradientStops={new GradientStop(Color.FromArgb(125,0,0,0),0),new GradientStop(Colors.Transparent,1)}}};

        Place(contactShadow,left+center.X-contactShadow.Width/2,ground-contactShadow.Height/2);stage.Children.Add(contactShadow);

        LiquidEffect? sceneLiquid = null;

        var wake = layout.Disc ? CreateDiscWake(center, halfWidth - 8.5, spin) : null;

        if (wake is not null)

        {

            Place(wake, left, top);

            stage.Children.Add(wake);

            var liquid = new LiquidEffect();

            sceneLiquid = liquid;

            System.Windows.Data.BindingOperations.SetBinding(liquid, LiquidEffect.StrengthProperty,

                new System.Windows.Data.Binding("Opacity") { Source = wake });

            System.Windows.Data.BindingOperations.SetBinding(liquid, LiquidEffect.ProgressProperty,

                new System.Windows.Data.Binding("Angle") { Source = spin });

        }

        var ripple = layout.Disc ? null : CreateRipple(stage, left + center.X,

            top + grow.CenterY + (contactBottom - grow.CenterY) * ImpactScale + ImpactDrop, halfWidth);

        stage.Children.Add(front);

        var view = new Viewbox { Child = stage, Stretch = Stretch.Uniform };

        sceneLiquid ??= ripple?.Effect;

        if (sceneLiquid is not null)

        {

            sceneLiquid.Disc = layout.Disc ? 1 : 0;

            var protection=layout.Disc ? null : CartridgeProtection(physical.Mask,null,layout,width,height,(System.Windows.Shapes.Path)stroke);

            if(protection is not null)sceneLiquid.Protection=protection.Value.Brush;

            EventHandler updateLiquidBounds = (_, _) =>

            {

                var scene=effectSurface??Window.GetWindow(view)?.FindName("SceneSurface") as FrameworkElement;
                if (scene is null ||

                    scene.ActualWidth <= 0 || scene.ActualHeight <= 0 || !front.IsVisible) return;

                if (stroke is System.Windows.Shapes.Shape outlineShape) SelectionStroke.MatchGba(outlineShape);

                var currentBottom=top+grow.CenterY+(contactBottom-grow.CenterY)*grow.ScaleY+drop.Y;

                contactShadow.Opacity=.75/(1+Math.Max(0,ground-currentBottom)*.06);
                if(!ReferenceEquals(scene.Effect,sceneLiquid))return;

                if (Window.GetWindow(view) is LauncherWindow launcher) sceneLiquid.Multiplier = launcher.EffectStrength(layout.Disc);

                var bounds = front.TransformToVisual(scene).TransformBounds(artworkBounds);

                var floor = stage.TransformToVisual(scene).Transform(new Point(left + center.X,

                    top + grow.CenterY + (contactBottom - grow.CenterY) * ImpactScale + ImpactDrop));

                var discCenter = front.TransformToVisual(scene).Transform(center);

                var discRadius = (stroke.Width - 17) / 2;

                var discEdge = front.TransformToVisual(scene).Transform(new Point(center.X + discRadius, center.Y));

                var visibleRadius = (discEdge - discCenter).Length;

                var origin = layout.Disc ? discCenter : floor;

                sceneLiquid.Center = new Point(origin.X / scene.ActualWidth, origin.Y / scene.ActualHeight);

                if(protection is { } mask){

                    var mapping=front.TransformToVisual(scene);var zero=mapping.Transform(new Point());

                    var x=mapping.Transform(new Point(1,0))-zero;var y=mapping.Transform(new Point(0,1))-zero;

                    mask.Transform.Matrix=new Matrix(x.X/scene.ActualWidth,x.Y/scene.ActualHeight,y.X/scene.ActualWidth,y.Y/scene.ActualHeight,zero.X/scene.ActualWidth,zero.Y/scene.ActualHeight);

                    mask.Stroke.Thickness=stroke is System.Windows.Shapes.Shape shape ? shape.StrokeThickness : 3;

                    mask.Color.Opacity=stroke.Opacity>0 ? 1 : 0;

                }

                sceneLiquid.CartridgeBounds = new System.Windows.Media.Media3D.Point4D(

                    bounds.Left / scene.ActualWidth, bounds.Top / scene.ActualHeight,

                    bounds.Right / scene.ActualWidth, bounds.Bottom / scene.ActualHeight);

                sceneLiquid.DiscOutlineRadius = stroke.Opacity>.001?(stroke.Width/2+3)/Math.Max(1,discRadius):1;

                var selectedOutline=effectSurface is not null?Rect.Empty:(Window.GetWindow(view) as LauncherWindow)?.LiquidSelectionBounds(scene)??Rect.Empty;

                sceneLiquid.SelectionBounds=selectedOutline.IsEmpty ? new System.Windows.Media.Media3D.Point4D(-1,-1,-1,-1) :

                    new System.Windows.Media.Media3D.Point4D(selectedOutline.Left/scene.ActualWidth,selectedOutline.Top/scene.ActualHeight,

                        selectedOutline.Right/scene.ActualWidth,selectedOutline.Bottom/scene.ActualHeight);

                sceneLiquid.Size = new Point(Math.Max(.001,(layout.Disc ? visibleRadius : bounds.Width / 2) / scene.ActualWidth),

                    Math.Max(.001,(layout.Disc ? visibleRadius : bounds.Width * .12) / scene.ActualHeight));

            };

            view.Loaded += (_, _) => CompositionTarget.Rendering += updateLiquidBounds;

            view.Unloaded += (_, _) => CompositionTarget.Rendering -= updateLiquidBounds;

        }

        var featuredCenter = (left + center.X) / stage.Width;

        // Include the selection stroke and the maximum expansion during cartridge insertion.

        var featuredRadius = halfWidth * (layout.Disc ? DiscApproachScale : LiftScale) / stage.Width;

        var strokeTop = Canvas.GetTop(stroke);

        var highestStroke = grow.CenterY + (strokeTop - grow.CenterY) * (layout.Disc ? DiscApproachScale : LiftScale)

            + (layout.Disc ? DiscApproachLift : Lift);

        var featuredTop = (top + highestStroke) / stage.Height;

        var motionReady=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var wasSelected = false;

        var placement = 0;

        var spinning = false;



        return new CarouselVisual(view, (ignoredAngle, selected, animate) =>

        {

            if (selected == wasSelected) return;

            wasSelected = selected;
            if(selected)motionReady=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);else motionReady.TrySetCanceled();

            if (selected && sceneLiquid is not null && (effectSurface??Window.GetWindow(view)?.FindName("SceneSurface")) is FrameworkElement surface)

                surface.Effect = sceneLiquid;

            CarouselMotion.Fade(stroke, 0, false);

            if (selected && CarouselMotion.Enabled)

            {

                stroke.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1,

                    TimeSpan.FromMilliseconds(100)) {

                    BeginTime = TimeSpan.FromMilliseconds(layout.Disc ? 535 : InsertionDelay + 640)

                });

            }

            else if (selected) CarouselMotion.Fade(stroke, 1, false);

            if (!CarouselMotion.Enabled){motionReady.TrySetResult();return;}

            if (layout.Disc)

            {

                var sequence = ++placement;

                if (selected)

                {

                    var angle = spin.Angle;

                    spin.BeginAnimation(RotateTransform.AngleProperty, null);

                    spin.Angle = angle;

                    if (wake is not null) CarouselMotion.Fade(wake, 0, animate);

                    AnimateDiscPlacement(grow, drop, true, () =>

                    {

                        if (!wasSelected || placement != sequence) return;

                        spinning = true;

                        Spin(true);
                        _ = ReadyAfterSpinRamp(sequence);

                    });

                }

                else

                {

                    AnimateDiscPlacement(grow, drop, false);

                    if (spinning) Spin(false);

                    spinning = false;

                }

                return;

            }

            if (selected)

            {

                Insert(drop, TranslateTransform.YProperty, 21, 0, Lift, ImpactDrop, ()=>motionReady.TrySetResult());

                Insert(grow, ScaleTransform.ScaleXProperty, 1.035, 1, LiftScale, ImpactScale);

                Insert(grow, ScaleTransform.ScaleYProperty, 1.035, 1, LiftScale, ImpactScale);

                if (ripple is not null) PlayRipple(ripple);

            }

            else

            {

                if (ripple is not null)

                {

                    ripple.Effect.BeginAnimation(LiquidEffect.ProgressProperty, null);

                    ripple.Effect.BeginAnimation(LiquidEffect.StrengthProperty, null);

                }

                CarouselMotion.To(drop, TranslateTransform.YProperty, 0, animate);

                CarouselMotion.To(grow, ScaleTransform.ScaleXProperty, 1, animate);

                CarouselMotion.To(grow, ScaleTransform.ScaleYProperty, 1, animate);

            }

        }, (target, outline) =>

        {

            if (!front.IsVisible || front.ActualWidth <= 0) return Rect.Empty;

            if (outline)

                return stroke.TransformToVisual(target).TransformBounds(new Rect(0, 0, stroke.Width, stroke.Height));

            var bounds = layout.Disc

                ? new Rect(center.X - (stroke.Width - 17) / 2, center.Y - (stroke.Height - 17) / 2,

                    stroke.Width - 17, stroke.Height - 17)

                : new Rect(0, 0, width, height);

            return ProjectBounds(target, bounds);

        }, visible => CarouselMotion.Fade(stroke, visible ? 1 : 0, false), featuredCenter, featuredRadius, featuredTop,
            layout.Disc ? 2000 : 650, () => motionReady.Task, layout.Disc ? StopDiscMotion : null,
            () => { mirror.Visibility = contactShadow.Visibility = Visibility.Collapsed; })
        {
            IsDisc = layout.Disc,
            VisibleMediaBounds = target => layout.Disc
                ? ProjectBounds(target, new Rect(center.X - physicalRadius, center.Y - physicalRadius, physicalRadius * 2, physicalRadius * 2))
                : ProjectBounds(target, artworkBounds),
            SetMediaYaw = (angle, animate) =>
            {
                setFrontYaw(angle, animate);
                if (mirror.Visibility == Visibility.Visible) setMirrorYaw(angle, animate);
                CarouselMotion.To(selectorYaw, ScaleTransform.ScaleXProperty, Math.Cos((angle ?? 0) * Math.PI / 180), animate);
            }
        };

        Rect ProjectBounds(Visual target, Rect bounds)
        {
            var projected = new Rect(yawPivot + (bounds.X - yawPivot) * selectorYaw.ScaleX,
                bounds.Y, bounds.Width * selectorYaw.ScaleX, bounds.Height);
            return front.TransformToVisual(target).TransformBounds(projected);
        }


        async Task ReadyAfterSpinRamp(int sequence)
        {
            await Task.Delay(180);
            if(wasSelected&&placement==sequence)motionReady.TrySetResult();
        }

        Task StopDiscMotion(){
            wasSelected=false;placement++;motionReady.TrySetCanceled();
            if(!spinning||!CarouselMotion.Enabled)return Task.CompletedTask;
            spinning=false;var stopped=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);Spin(false,()=>stopped.TrySetResult());
            return Task.WhenAny(stopped.Task,Task.Delay(2300));
        }

        void Spin(bool selected,Action? stopped=null)

        {

            var start = spin.Angle;

            // Two-second quadratic braking travels one turn: initial velocity stays 360 degrees/sec.
            var end = start + 360;

            var seconds = selected ? 1 : 2;

            spin.Angle = selected ? start : end;

            var animation=new DoubleAnimation(start, end, TimeSpan.FromSeconds(seconds)) {

                RepeatBehavior = selected ? RepeatBehavior.Forever : new RepeatBehavior(1),

                EasingFunction = selected ? null : new QuadraticEase { EasingMode = EasingMode.EaseOut },

                FillBehavior = FillBehavior.Stop

            };
            if(stopped is not null)animation.Completed+=(_,_)=>stopped();
            spin.BeginAnimation(RotateTransform.AngleProperty,animation);

            if (wake is not null) AnimateDiscWake(wake, selected, end - start, seconds);

        }




    }



    private static BitmapSource DefaultTitle(string title){
        var visual=new DrawingVisual();using(var dc=visual.RenderOpen()){dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(35,46,57)),null,new Rect(0,0,600,400));var text=new FormattedText(title,System.Globalization.CultureInfo.CurrentCulture,FlowDirection.LeftToRight,new Typeface("Segoe UI"),42,Brushes.White,1){MaxTextWidth=540,TextAlignment=TextAlignment.Center};for(var font=40;text.Height>290&&font>=20;font-=2)text.SetFontSize(font);dc.DrawText(text,new Point(30,Math.Max(20,(400-text.Height)/2)));}var bitmap=new RenderTargetBitmap(600,400,96,96,PixelFormats.Pbgra32);bitmap.Render(visual);bitmap.Freeze();return bitmap;
    }
    internal static BitmapSource HandwrittenTitle(string title){

        var visual=new DrawingVisual();using(var dc=visual.RenderOpen()){

            var text=new FormattedText(title,System.Globalization.CultureInfo.CurrentCulture,FlowDirection.LeftToRight,new Typeface(new FontFamily("Segoe Print, Ink Free, Comic Sans MS"),FontStyles.Normal,FontWeights.Bold,FontStretches.Normal),90,Brushes.Black,1){MaxTextWidth=510,TextAlignment=TextAlignment.Center,Trimming=TextTrimming.None};

            for(var font=89;(text.Height>185||text.WidthIncludingTrailingWhitespace>510)&&font>=9;font-=1)text.SetFontSize(font);
            dc.PushTransform(new RotateTransform(-2,300,112.5));dc.DrawText(text,new Point(45,(225-text.Height)/2));dc.Pop();

        }

        var bitmap=new RenderTargetBitmap(600,225,96,96,PixelFormats.Pbgra32);bitmap.Render(visual);bitmap.Freeze();return bitmap;

    }

    private static Layout? ReadLayout(ThemeAssets theme,string key){

        var path=ResolveTemplatePath(theme,"layout.json");
        var bundled = Layouts.Value.GetValueOrDefault(key);

        try
        {
            var file = new FileInfo(path);
            if (!file.Exists) return bundled;
            var version = (path, file.LastWriteTimeUtc.Ticks, file.Length);
            var cache = LiveLayouts.GetValue(theme, static _ => new());
            lock (cache)
            {
                if (cache.Version != version)
                {
                    cache.Layouts = JsonSerializer.Deserialize<Dictionary<string, Layout>>(File.ReadAllText(path));
                    cache.Version = version;
                }
                if (cache.Layouts?.GetValueOrDefault(key) is { } live)
                    return live with { DepthToHeight = live.DepthToHeight ?? bundled?.DepthToHeight };
            }
        }

        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or JsonException){}

        return bundled;

    }

    private static BitmapSource? ReadShell(ThemeAssets theme,string file,bool fullResolution=false){

        if(System.IO.Path.GetFileName(file)!=file)return null;

        var live=ResolveTemplatePath(theme,file);

        if(File.Exists(live))return theme.BoxImage(live,fullResolution?-1:440);

        try{

            var image=new BitmapImage();image.BeginInit();image.UriSource=Resource(file);image.DecodePixelWidth=fullResolution?0:440;image.CacheOption=BitmapCacheOption.OnLoad;image.EndInit();image.Freeze();return image;

        }catch(Exception ex)when(ex is IOException or InvalidOperationException or NotSupportedException){return null;}

    }

    private static string ResolveTemplatePath(ThemeAssets theme, string file)
    {
        if (System.IO.Path.GetExtension(file).Equals(".png", StringComparison.OrdinalIgnoreCase) &&
            PackagedArtwork.FindOverride(System.IO.Path.Combine("Cartridges", file)) is { } custom) return custom;
        var local = System.IO.Path.Combine(theme.CartridgeDirectory, file);
        return File.Exists(local) ? local : System.IO.Path.Combine(ThemeAssets.PackagedCartridgeDirectory, file);
    }

    // New cartridge templates can mark the artwork opening in green, just like the supplied 3DS asset.

    private static double[]? DetectLabel(BitmapSource shell){

        var source=new FormatConvertedBitmap(shell,PixelFormats.Bgra32,null,0);var w=source.PixelWidth;var h=source.PixelHeight;

        var pixels=new byte[w*h*4];source.CopyPixels(pixels,w*4,0);var left=w;var top=h;var right=-1;var bottom=-1;var count=0;

        for(var y=0;y<h;y++)for(var x=0;x<w;x++){

            var i=(y*w+x)*4;var b=pixels[i];var g=pixels[i+1];var r=pixels[i+2];

            if(pixels[i+3]<200||g<130||g>235||g<=r*1.13||g<=b*1.13)continue;

            left=Math.Min(left,x);top=Math.Min(top,y);right=Math.Max(right,x);bottom=Math.Max(bottom,y);count++;

        }

        return count<w*h*.01||right<=left||bottom<=top?null:[(double)left/w,(double)top/h,(double)(right-left+1)/w,(double)(bottom-top+1)/h];

    }



    private static (VisualBrush Brush,MatrixTransform Transform,Pen Stroke,SolidColorBrush Color)? CartridgeProtection(

        BitmapSource shell,BitmapSource? label,Layout layout,double width,double height,System.Windows.Shapes.Path outline)

    {

        var transform=new MatrixTransform();var artwork=new DrawingGroup{Transform=transform};

        artwork.Children.Add(new ImageDrawing(shell,new Rect(0,0,width,height)));

        if(label is not null){

            var slot=layout.Bounds;var w=slot[2]*width;var h=slot[3]*height;

            var shape=Clip(layout,w,h,new RectangleGeometry(new Rect(0,0,w,h),2,2)).Clone();

            shape.Transform=new TranslateTransform(slot[0]*width,slot[1]*height);

            artwork.Children.Add(new GeometryDrawing(Brushes.White,null,shape));

        }

        var color=new SolidColorBrush(Colors.White){Opacity=0};

        var pen=new Pen(color,outline.StrokeThickness){LineJoin=PenLineJoin.Round};

        var selector=outline.Data.Clone();selector.Transform=new TranslateTransform(Canvas.GetLeft(outline),Canvas.GetTop(outline));

        artwork.Children.Add(new GeometryDrawing(null,pen,selector));

        var drawing=new DrawingGroup();

        drawing.Children.Add(new GeometryDrawing(Brushes.Transparent,null,new RectangleGeometry(new Rect(0,0,1,1))));

        drawing.Children.Add(artwork);

        var visual=new DrawingVisual();using(var dc=visual.RenderOpen())dc.DrawDrawing(drawing);

        var brush=new VisualBrush(visual){ViewboxUnits=BrushMappingMode.Absolute,Viewbox=new Rect(0,0,1,1),Stretch=Stretch.Fill};

        return (brush,transform,pen,color);

    }



    private static Geometry Clip(Layout layout, double width, double height, Geometry bounds)

    {

        Geometry edge = bounds;

        if (layout.Points.Length > 0)

        {

            var path = new StreamGeometry();

            using (var context = path.Open())

            {

                Point PointAt(double[] point) => new(point[0] * width, point[1] * height);

                context.BeginFigure(PointAt(layout.Points[0]), true, true);

                context.PolyLineTo(layout.Points.Skip(1).Select(PointAt).ToArray(), true, false);

            }

            edge = path;

        }

        if (layout.Ellipse.Length == 4)

            edge = new CombinedGeometry(GeometryCombineMode.Intersect, edge, Ellipse(layout.Ellipse));

        if (layout.Hole.Length == 4)

            edge = new CombinedGeometry(GeometryCombineMode.Exclude, edge, Ellipse(layout.Hole));

        return edge;



        EllipseGeometry Ellipse(double[] size) =>

            new(new Point(size[2] * width, size[3] * height), size[0] * width, size[1] * height);

    }



    private static void Place(UIElement visual, double x, double y)

    {

        Canvas.SetLeft(visual, x);

        Canvas.SetTop(visual, y);

    }



    private static WaterRipple CreateRipple(Canvas stage, double x, double y, double halfWidth)

    {

        var effect = new LiquidEffect();

        // The reflection itself is refracted, so the liquid inherits the game's artwork.



        return new WaterRipple(effect);

    }

    private static Canvas CreateDiscWake(Point center, double radius, RotateTransform spin)

    {

        return new Canvas { Opacity = 0, IsHitTestVisible = false };

    }

    private static void AnimateDiscWake(Canvas wake, bool selected, double travel, double seconds)

    {

        const double fullSpeed = 360, fullIntensity = .92;

        var from = wake.Opacity;

        var to = selected ? fullIntensity : 0;

        // The quadratic slowdown starts at twice its average speed, then loses speed linearly.

        var slowStart = fullIntensity * Math.Min(1, 2 * travel / (seconds * fullSpeed));

        wake.Opacity = to;

        wake.BeginAnimation(UIElement.OpacityProperty,

            new DoubleAnimation(selected ? from : Math.Min(from, slowStart), to,

                TimeSpan.FromSeconds(selected ? .18 : seconds)) { FillBehavior = FillBehavior.Stop });

    }



    private static void AnimateDiscPlacement(ScaleTransform grow, TranslateTransform drop, bool selected, Action? seated = null)

    {

        Animate(grow, ScaleTransform.ScaleXProperty, 1, DiscApproachScale, .98, seated);

        Animate(grow, ScaleTransform.ScaleYProperty, 1, DiscApproachScale, .98);

        Animate(drop, TranslateTransform.YProperty, 0, DiscApproachLift, 4);



        void Animate(Animatable target, DependencyProperty property, double rest, double toward, double contact,

            Action? completed = null)

        {

            var from = (double)target.GetValue(property);

            target.SetValue(property, rest);

            if (!selected)

            {

                target.BeginAnimation(property, new DoubleAnimation(from, rest, TimeSpan.FromMilliseconds(220)) {

                    EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop

                });

                return;

            }

            var keys = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };

            keys.KeyFrames.Add(new LinearDoubleKeyFrame(from, TimeSpan.Zero));

            keys.KeyFrames.Add(new SplineDoubleKeyFrame(toward, TimeSpan.FromMilliseconds(175), new KeySpline(.2, .65, .42, 1)));

            keys.KeyFrames.Add(new SplineDoubleKeyFrame(contact, TimeSpan.FromMilliseconds(410), new KeySpline(.42, 0, .8, .5)));

            keys.KeyFrames.Add(new SplineDoubleKeyFrame(rest, TimeSpan.FromMilliseconds(535), new KeySpline(.15, .8, .3, 1)));

            if (completed is not null) keys.Completed += (_, _) => completed();

            target.BeginAnimation(property, keys);

        }

    }



    private static void PlayRipple(WaterRipple ripple)

    {

        var delay = TimeSpan.FromMilliseconds(InsertionDelay + ImpactFrame);

        ripple.Effect.BeginAnimation(LiquidEffect.ProgressProperty, new DoubleAnimation(0, 1.5, TimeSpan.FromMilliseconds(2400)) {

            BeginTime = delay, FillBehavior = FillBehavior.Stop });

        var strength = new DoubleAnimationUsingKeyFrames { BeginTime = delay, FillBehavior = FillBehavior.Stop };

        strength.KeyFrames.Add(new LinearDoubleKeyFrame(0, TimeSpan.Zero));

        strength.KeyFrames.Add(new LinearDoubleKeyFrame(1.35, TimeSpan.FromMilliseconds(22)));

        strength.KeyFrames.Add(new LinearDoubleKeyFrame(.9, TimeSpan.FromMilliseconds(800)));

        strength.KeyFrames.Add(new SplineDoubleKeyFrame(0, TimeSpan.FromMilliseconds(2400), new KeySpline(.2,.7,.4,1)));

        ripple.Effect.BeginAnimation(LiquidEffect.StrengthProperty, strength);

    }

    private static void Insert(Animatable target, DependencyProperty property, double end, double start, double lift, double push,Action? completed=null)

    {

        var keys = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromMilliseconds(InsertionDelay),

            Duration = TimeSpan.FromMilliseconds(640), FillBehavior = FillBehavior.Stop };

        keys.KeyFrames.Add(new LinearDoubleKeyFrame(start, TimeSpan.Zero));

        keys.KeyFrames.Add(new SplineDoubleKeyFrame(lift, TimeSpan.FromMilliseconds(205), new KeySpline(.2, .65, .44, 1)));

        keys.KeyFrames.Add(new SplineDoubleKeyFrame(push, TimeSpan.FromMilliseconds(ImpactFrame), new KeySpline(.45, 0, .83, .44)));

        keys.KeyFrames.Add(new SplineDoubleKeyFrame(end, TimeSpan.FromMilliseconds(640), new KeySpline(.15, .8, .2, 1)));

        // Hold the resting position until the insertion animation starts.

        target.SetValue(property, start);

        keys.Completed += (_, _) => {target.SetValue(property, end);completed?.Invoke();};

        target.BeginAnimation(property, keys);

    }



    private static Geometry VectorOutline(BitmapSource shell, double width, double height, out Rect bounds)

    {

        var image = new FormatConvertedBitmap(shell, PixelFormats.Bgra32, null, 0);

        var w = image.PixelWidth;

        var h = image.PixelHeight;

        var pixels = new byte[w * h * 4];

        image.CopyPixels(pixels,w * 4,0);

        var left = w; var right = 0; var top = h; var bottom = 0;

        for (var y = 0; y < h; y++)

        for (var x = 0; x < w; x++)

        {

            if (pixels[(y * w + x) * 4 + 3] < 128) continue;

            left = Math.Min(left,x); right = Math.Max(right,x+1);

            top = Math.Min(top,y); bottom = Math.Max(bottom,y+1);

        }

        bounds = new Rect(left * width / w, top * height / h,

            Math.Max(1,right-left) * width / w, Math.Max(1,bottom-top) * height / h);

        var outline = bounds;

        outline.Offset(8,8);

        outline.Inflate(6,6);

        var geometry = new RectangleGeometry(outline, 8, 8);

        geometry.Freeze();

        return geometry;

    }

}

