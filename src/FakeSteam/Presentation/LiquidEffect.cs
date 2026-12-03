using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace FakeSteam.Presentation;

internal sealed class LiquidEffect : ShaderEffect
{
    private static readonly PixelShader Shader = new() {
        ShaderRenderMode = ShaderRenderMode.Auto, UriSource = new Uri("pack://application:,,,/SteamBoy;component/Effects/Liquid.ps")
    };
    public static readonly DependencyProperty InputProperty = RegisterPixelShaderSamplerProperty("Input", typeof(LiquidEffect), 0);
    public static readonly DependencyProperty ProtectionProperty = RegisterPixelShaderSamplerProperty("Protection", typeof(LiquidEffect), 1);
    public Brush Protection { get => (Brush)GetValue(ProtectionProperty); set=>SetValue(ProtectionProperty,value); }
    public static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(nameof(Progress), typeof(double),
        typeof(LiquidEffect), new UIPropertyMetadata(0d, PixelShaderConstantCallback(0)));
    public static readonly DependencyProperty StrengthProperty = DependencyProperty.Register(nameof(Strength), typeof(double),
        typeof(LiquidEffect), new UIPropertyMetadata(0d, PixelShaderConstantCallback(1)));
    public static readonly DependencyProperty CenterProperty = DependencyProperty.Register(nameof(Center), typeof(Point),
        typeof(LiquidEffect), new UIPropertyMetadata(new Point(.5,.5), PixelShaderConstantCallback(2)));
    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(nameof(Size), typeof(Point),
        typeof(LiquidEffect), new UIPropertyMetadata(new Point(.2,.2), PixelShaderConstantCallback(3)));
    public static readonly DependencyProperty DiscProperty = DependencyProperty.Register(nameof(Disc), typeof(double),
        typeof(LiquidEffect), new UIPropertyMetadata(0d, PixelShaderConstantCallback(4)));
    public static readonly DependencyProperty CartridgeBoundsProperty = DependencyProperty.Register(nameof(CartridgeBounds), typeof(System.Windows.Media.Media3D.Point4D),
        typeof(LiquidEffect), new UIPropertyMetadata(new System.Windows.Media.Media3D.Point4D(), PixelShaderConstantCallback(5)));
    public static readonly DependencyProperty SelectionBoundsProperty = DependencyProperty.Register(nameof(SelectionBounds), typeof(System.Windows.Media.Media3D.Point4D),
        typeof(LiquidEffect), new UIPropertyMetadata(new System.Windows.Media.Media3D.Point4D(), PixelShaderConstantCallback(6)));
    public static readonly DependencyProperty DiscOutlineRadiusProperty = DependencyProperty.Register(nameof(DiscOutlineRadius), typeof(double),
        typeof(LiquidEffect), new UIPropertyMetadata(1.12d, PixelShaderConstantCallback(7)));
    public System.Windows.Media.Media3D.Point4D SelectionBounds {
        get => (System.Windows.Media.Media3D.Point4D)GetValue(SelectionBoundsProperty);
        set => SetValue(SelectionBoundsProperty, value);
    }
    public double DiscOutlineRadius { get => (double)GetValue(DiscOutlineRadiusProperty); set => SetValue(DiscOutlineRadiusProperty,value); }
    public static readonly DependencyProperty MultiplierProperty = DependencyProperty.Register(nameof(Multiplier), typeof(double),
        typeof(LiquidEffect), new UIPropertyMetadata(1d, PixelShaderConstantCallback(8)));
    public double Multiplier { get => (double)GetValue(MultiplierProperty); set => SetValue(MultiplierProperty,value); }
    public System.Windows.Media.Media3D.Point4D CartridgeBounds {
        get => (System.Windows.Media.Media3D.Point4D)GetValue(CartridgeBoundsProperty);
        set => SetValue(CartridgeBoundsProperty, value);
    }
    public Point Center { get => (Point)GetValue(CenterProperty); set => SetValue(CenterProperty,value); }
    public Point Size { get => (Point)GetValue(SizeProperty); set => SetValue(SizeProperty,value); }
    public double Disc { get => (double)GetValue(DiscProperty); set => SetValue(DiscProperty,value); }
    public Brush Input { get => (Brush)GetValue(InputProperty); set => SetValue(InputProperty, value); }
    public double Progress { get => (double)GetValue(ProgressProperty); set => SetValue(ProgressProperty, value); }
    public double Strength { get => (double)GetValue(StrengthProperty); set => SetValue(StrengthProperty, value); }
    public LiquidEffect()
    {
        PixelShader = Shader;
        UpdateShaderValue(InputProperty);
        Protection=new ImageBrush(System.Windows.Media.Imaging.BitmapSource.Create(1,1,96,96,PixelFormats.Pbgra32,null,new byte[4],4));
        UpdateShaderValue(ProtectionProperty);
        UpdateShaderValue(ProgressProperty);
        UpdateShaderValue(StrengthProperty);
        UpdateShaderValue(CenterProperty);
        UpdateShaderValue(SizeProperty);
        UpdateShaderValue(DiscProperty);
        UpdateShaderValue(CartridgeBoundsProperty);
        UpdateShaderValue(SelectionBoundsProperty);
        UpdateShaderValue(DiscOutlineRadiusProperty);
        UpdateShaderValue(MultiplierProperty);
    }
}
