using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Media.Imaging;
using FakeSteam.Steam;
namespace FakeSteam.Presentation;
internal static partial class GameCase
{
    internal sealed record CaseKey(string Title,BitmapSource? Cover,BitmapSource? Spine,double Depth,bool Square,int SpineRotation,bool SpineLogo,bool SharpCorners,string Platform,BitmapSource? SteamLogo,bool Pokemon,BitmapSource? RightArt,BitmapSource? TopArt,bool CustomSpine,SpineAlignment Alignment,int RightRotation,bool DefaultCoverFrame = false, CollectionBoxType BoxType = CollectionBoxType.Default, bool CoverColoredSides = false, CaseSideEdits SideEdits = default);
    private sealed record PreparedCase(Model3DGroup Main,Model3DGroup Reflection,double HalfWidth,double Radius,CollectionShape? Shape,Brush Front,Brush Spine,Brush Right,Brush Top);
    private static readonly BoundedCache<CaseKey,Lazy<PreparedCase>> models=new(48);
    internal static int CachedModelCount=>models.Count;
    internal static void Prepare(string title,BitmapSource? cover,BitmapSource? spine,double depth,bool square=false,int spineRotation=0,bool spineLogo=false,bool sharpCorners=false,string platform="",BitmapSource? steamLogo=null,bool pokemon=false,BitmapSource? rightArt=null,BitmapSource? topArt=null,bool customSpine=false,SpineAlignment alignment=default,int rightRotation=0,bool defaultCoverFrame=false)=>_ = Prepared(new(title,cover,spine,depth,square,spineRotation,spineLogo,sharpCorners,platform,steamLogo,pokemon,rightArt,topArt,customSpine,alignment,rightRotation,defaultCoverFrame));
    private static PreparedCase Prepared(CaseKey key)
    {
        var value = models.GetOrAdd(key, k => new Lazy<PreparedCase>(() => BuildPrepared(k), LazyThreadSafetyMode.PublicationOnly));
        try { return value.Value; }
        catch { if (!value.IsValueCreated) models.Remove(key, value); throw; }
    }
    internal static int UiBuildCount;
    private static PreparedCase BuildPrepared(CaseKey data)
    {
        if(Thread.CurrentThread.GetApartmentState()==ApartmentState.STA)Interlocked.Increment(ref UiBuildCount);
        var (title,cover,spine,depth,square,spineRotation,spineLogo,sharpCorners,platform,steamLogo,pokemon,rightArt,topArt,customSpine,alignment,rightRotation,defaultCoverFrame,boxType,coverColoredSides,sideEdits)=data;
        var colorSides = (pokemon || coverColoredSides) && cover is not null;
        Brush front = cover is null
            ? TextTexture(title, rotate: false)
            : new ImageBrush(cover) { Stretch = Stretch.Fill };
        var halfWidth = square ? 1.2 : HalfWidth;
        var collectionShape = square && cover is not null ? CollectionShape.From(cover,title) : null;
        var finish = boxType switch
        {
            CollectionBoxType.Cardboard => ObjectFinish.Cardboard,
            CollectionBoxType.Clamshell => ObjectFinish.Plastic,
            _ => pokemon ? ObjectFinish.Cardboard : ObjectLighting.Finish(platform)
        };
        var key = FakeSteam.Steam.ConsoleCollections.Key(platform);
        var gbc = key == "gbc";
        var radius = square ? .18 : boxType == CollectionBoxType.Clamshell ? CornerRadius :
            gbc ? 0 : finish == ObjectFinish.Cardboard ? .010 : sharpCorners ? 0 : CornerRadius;
        if (depth <= 0)
        {
            var frontOnly = collectionShape is null
                ? Mesh(front, Brushes.Transparent, 0, halfWidth, radius, 1, Brushes.Transparent, Brushes.Transparent, finish: finish)
                : CollectionMesh(collectionShape, 0, 1, false);
            return Freeze(frontOnly, Brushes.Transparent, Brushes.Transparent, Brushes.Transparent);
        }
        var printDepth = depth - (finish == ObjectFinish.Cardboard ? 0 : Math.Min(.018, depth * .12));
        var side = spine is null && steamLogo is not null
            ? LogoSpine(Color.FromRgb(24, 24, 24), steamLogo, depth, 90)
            : SpineTexture(title, spine, printDepth, spineRotation, spineLogo);

        Brush shell = new SolidColorBrush((Color)ColorConverter.ConvertFromString(key switch {
            "ds" => "#303033", "3ds" or "wii" or "wiiu" or "switch" => "#FFFFFF",
            "switch2" => "#E60012", "gamecube" or "nintendogamecube" => "#5852A8",
            "ps5" => "#0272E0", "xbox360" => "#A6FF58", _ => "#181818" }));
        Brush right = shell, top = shell;
        var switchCase = finish != ObjectFinish.Cardboard && key is ("switch" or "switch2");
        var switchRed = Color.FromRgb(230, 0, 18);
        var generatedSwitchSpine = switchCase && (spine is null || spineLogo) && !customSpine;
        if (generatedSwitchSpine)
            side = spine is not null
                ? LogoSpine(switchRed, spine, printDepth, spineRotation)
                : steamLogo is not null ? LogoSpine(switchRed, steamLogo, depth, 90)
                : TextTexture(title, rotate: true, background: new SolidColorBrush(switchRed));
        if (finish == ObjectFinish.Cardboard && key is ("snes" or "gba" or "n64")) {
            right = side.Clone(); right.RelativeTransform = new RotateTransform(180, .5, .5);
            top = side.Clone(); top.RelativeTransform = new RotateTransform(90, .5, .5);
        }
        Brush spineMatte = switchCase ? new SolidColorBrush(switchRed) : shell;
        var gradientEdges = defaultCoverFrame && !square && !colorSides && key is not ("ds" or "3ds" or "wii" or "wiiu");
        if (gradientEdges)
        {
            // Match the outside edge of the default cover template, including its solid ends.
            var dark = Color.FromRgb(22, 29, 60);
            var light = Color.FromRgb(7, 93, 144);
            shell = new LinearGradientBrush(new GradientStopCollection
            {
                new(dark, 0), new(dark, .18), new(light, .74), new(light, 1)
            }, new Point(.5, 0), new Point(.5, 1));
            right = spineMatte = shell;
            top = new SolidColorBrush(dark);
            if (spine is null && !customSpine)
                side = steamLogo is null ? TextTexture(title, rotate: true, background: shell)
                    : LogoSpine(shell, steamLogo, depth, 90);
        }
        if (colorSides && cover is not null)
        {
            var leftBackground = PosterEdge(cover, false);
            var rightBackground = PosterEdge(cover, true);
            side = LogoSpine(leftBackground, steamLogo, depth, 90);
            right = LogoSpine(rightBackground, steamLogo, depth, 270);
            top = new SolidColorBrush(rightBackground);
        }
        else
        {
            if (rightArt is not null) right = new ImageBrush(rightArt) { Stretch = Stretch.Fill };
            if (topArt is not null) top = new ImageBrush(topArt) { Stretch = Stretch.Fill };
        }
        if(square) side=right=top=new SolidColorBrush(Color.FromRgb(32,32,32));
        var bottom = top;
        var meshRotation = colorSides || (rightArt is null && gradientEdges) ? 0 : rightRotation;
        var rightPreview = RotateFace(right, meshRotation);
        if (!square && !colorSides)
        {
            if (alignment != default) side = AlignedFace(side, spineMatte, alignment);
            if (sideEdits.Right != default)
            {
                right = rightPreview = AlignedFace(rightPreview, shell, sideEdits.Right);
                meshRotation = 0;
            }
            top = RotateFace(top, sideEdits.TopRotation);
            if (sideEdits.Top != default) top = AlignedFace(top, shell, sideEdits.Top);
        }
        var main = collectionShape is null ? Mesh(front, side, depth, halfWidth, radius, 1, right, top,
            finish:finish,bevelShell:shell,rightRotation:meshRotation,bottomSide:bottom) : CollectionMesh(collectionShape,depth,1,false);
        return Freeze(main, side, rightPreview, top);

        PreparedCase Freeze(Model3DGroup model, Brush sideBrush, Brush rightBrush, Brush topBrush)
        {
            model.Freeze();
            var reflection = Reflection(model, .20);
            reflection.Freeze();
            front.Freeze();
            sideBrush.Freeze();
            rightBrush.Freeze();
            topBrush.Freeze();
            return new(model, reflection, halfWidth, radius, collectionShape, front, sideBrush, rightBrush, topBrush);
        }
    }
}
