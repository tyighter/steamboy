using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FakeSteam.Windows;

namespace FakeSteam.Presentation;

internal sealed class WallpaperColorButton : Button
{
    public Color Value {get;private set;}
    public string SerializedValue=>string.Create(CultureInfo.InvariantCulture,$"{Value.R/255d:0.######} {Value.G/255d:0.######} {Value.B/255d:0.######}");
    public WallpaperColorButton(string value){SetColor(Parse(value));HorizontalContentAlignment=HorizontalAlignment.Left;Padding=new Thickness(12);Background=new SolidColorBrush(Color.FromRgb(35,49,61));Foreground=Brushes.White;}
    public void SetColor(Color value){
        Value=value;
        var content=new StackPanel{Orientation=Orientation.Horizontal};
        content.Children.Add(new Border{Width=58,Height=32,Background=new SolidColorBrush(value),BorderBrush=Brushes.White,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(4)});
        content.Children.Add(new TextBlock{Text=$"#{value.R:X2}{value.G:X2}{value.B:X2}   ·   Choose color",Margin=new Thickness(16,0,0,0),VerticalAlignment=VerticalAlignment.Center});Content=content;
    }
    internal static Color Parse(string text){
        if(text.Trim().StartsWith('#')){try{return (Color)ColorConverter.ConvertFromString(text.Trim());}catch(FormatException){return Colors.White;}}
        var parts=text.Split(' ',StringSplitOptions.RemoveEmptyEntries);
        if(parts.Length>=3&&double.TryParse(parts[0],NumberStyles.Float,CultureInfo.InvariantCulture,out var r)&&double.TryParse(parts[1],NumberStyles.Float,CultureInfo.InvariantCulture,out var g)&&double.TryParse(parts[2],NumberStyles.Float,CultureInfo.InvariantCulture,out var b)&&double.IsFinite(r)&&double.IsFinite(g)&&double.IsFinite(b))
            return Color.FromRgb((byte)Math.Round(Math.Clamp(r,0,1)*255),(byte)Math.Round(Math.Clamp(g,0,1)*255),(byte)Math.Round(Math.Clamp(b,0,1)*255));
        return Colors.White;
    }
}

internal sealed class WallpaperColorPicker : Border
{
    private static readonly Color[] Presets=[Colors.White,Colors.Black,Color.FromRgb(230,50,60),Color.FromRgb(255,128,40),Color.FromRgb(255,220,50),Color.FromRgb(70,210,110),Color.FromRgb(40,210,215),Color.FromRgb(60,130,250),Color.FromRgb(145,90,240),Color.FromRgb(235,90,180)];
    private readonly Color original;
    private readonly Border preview=new(){Height=90,CornerRadius=new CornerRadius(8),BorderBrush=Brushes.White,BorderThickness=new Thickness(1)};
    private readonly TextBox hex=new(){FontSize=22,Width=180,Padding=new Thickness(10,6,10,6),HorizontalAlignment=HorizontalAlignment.Left};
    private readonly TextBlock hint=new(){FontSize=17,Foreground=Brushes.LightBlue,Margin=new Thickness(0,14,0,0)};
    private readonly Slider[] sliders=new Slider[3];
    private readonly List<Border> rows=[];
    private readonly List<Border> swatches=[];
    private bool updating;
    private int row,preset;
    public Color Value {get;private set;}
    public bool HexFocused=>hex.IsKeyboardFocusWithin;
    public event Action<Color>? Applied;
    public event Action? Cancelled;

    public WallpaperColorPicker(Color value,string label)
    {
        original=value;Width=760;MaxHeight=900;VerticalAlignment=VerticalAlignment.Center;HorizontalAlignment=HorizontalAlignment.Center;
        Focusable=true;Background=new SolidColorBrush(Color.FromRgb(20,31,43));BorderBrush=new SolidColorBrush(Color.FromRgb(110,139,160));BorderThickness=new Thickness(1);CornerRadius=new CornerRadius(16);Padding=new Thickness(32);
        var layout=new Grid();layout.RowDefinitions.Add(new RowDefinition());layout.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});Child=layout;
        var panel=new StackPanel();layout.Children.Add(new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        panel.Children.Add(new TextBlock{Text="Choose color",FontSize=32});
        panel.Children.Add(new TextBlock{Text=label,FontSize=18,TextWrapping=TextWrapping.Wrap,Foreground=Brushes.LightGray,Margin=new Thickness(0,4,0,20)});
        panel.Children.Add(preview);
        var palette=new StackPanel{Orientation=Orientation.Horizontal};
        for(var i=0;i<Presets.Length;i++){
            var index=i;var swatch=new Border{Width=52,Height=42,Margin=new Thickness(3),Padding=new Thickness(3),BorderThickness=new Thickness(2),CornerRadius=new CornerRadius(5)};
            swatch.Child=new Border{Background=new SolidColorBrush(Presets[i]),CornerRadius=new CornerRadius(2)};
            swatch.MouseLeftButtonDown+=(_,e)=>{row=0;preset=index;SetColor(Presets[index]);e.Handled=true;};swatches.Add(swatch);palette.Children.Add(swatch);
        }
        AddRow("Presets",palette,panel);
        string[] names=["Hue","Saturation","Brightness"];
        for(var i=0;i<3;i++){
            var index=i;var content=new DockPanel();
            var number=new TextBlock{Width=65,FontSize=18,TextAlignment=TextAlignment.Right};DockPanel.SetDock(number,Dock.Right);content.Children.Add(number);
            var slider=new Slider{Minimum=0,Maximum=i==0?360:100,SmallChange=i==0?3:2,LargeChange=i==0?15:10,Height=30,VerticalAlignment=VerticalAlignment.Center};sliders[i]=slider;
            slider.SetResourceReference(StyleProperty,"WallpaperColorSlider");
            number.SetBinding(TextBlock.TextProperty,new System.Windows.Data.Binding("Value"){Source=slider,StringFormat=i==0?"{0:0}°":"{0:0}%"});
            slider.ValueChanged+=(_,_)=>{if(updating)return;row=index+1;SetColor(FromHsv(sliders[0].Value,sliders[1].Value/100,sliders[2].Value/100),syncSliders:false);};
            content.Children.Add(slider);AddRow(names[i],content,panel);
        }
        panel.Children.Add(new TextBlock{Text="Hex color (optional)",FontSize=16,Margin=new Thickness(4,15,0,5),Foreground=Brushes.LightGray});panel.Children.Add(hex);
        hex.TextChanged+=(_,_)=>{
            var text=hex.Text.Trim();if(updating||text.Length!=7||text[0]!='#')return;
            if(uint.TryParse(text.AsSpan(1),NumberStyles.HexNumber,CultureInfo.InvariantCulture,out var rgb))SetColor(Color.FromRgb((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb),syncHex:false);
        };
        panel.Children.Add(hint);
        var prompts=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,22,0,0)};
        void Prompt(string label,string tag,Action action){var button=new Button{Content=label,Tag=tag};button.SetResourceReference(StyleProperty,"XboxPrompt");button.Click+=(_,_)=>action();prompts.Children.Add(button);}
        Prompt("Apply","A",Apply);Prompt("Cancel","B",()=>Cancelled?.Invoke());Prompt("Reset","X",()=>SetColor(original));Grid.SetRow(prompts,1);layout.Children.Add(prompts);
        SetColor(value);
    }
    private void AddRow(string label,UIElement content,Panel parent){
        var body=new StackPanel();body.Children.Add(new TextBlock{Text=label,FontSize=18,Margin=new Thickness(0,0,0,8)});body.Children.Add(content);
        var border=new Border{Child=body,BorderThickness=new Thickness(2),CornerRadius=new CornerRadius(8),Padding=new Thickness(12),Margin=new Thickness(0,10,0,0)};
        var index=rows.Count;border.PreviewMouseDown+=(_,_)=>{row=index;UpdateFocus();};rows.Add(border);parent.Children.Add(border);
    }
    public void Navigate(PadAction action){
        if(action==PadAction.Play){Apply();return;}
        if(action is PadAction.Exit or PadAction.Details){Cancelled?.Invoke();return;}
        if(action==PadAction.X){SetColor(original);return;}
        if(action is PadAction.Up or PadAction.Down){Focus();row=Math.Clamp(row+(action==PadAction.Down?1:-1),0,3);}
        if(action is PadAction.Previous or PadAction.Next){
            var step=action==PadAction.Next?1:-1;
            if(row==0){preset=(preset+step+Presets.Length)%Presets.Length;SetColor(Presets[preset]);}
            else {var slider=sliders[row-1];slider.Value=Math.Clamp(slider.Value+step*slider.SmallChange,slider.Minimum,slider.Maximum);}
        }
        UpdateFocus();
    }
    private void Apply(){
        var text=hex.Text.Trim();
        if(text.Length!=7||text[0]!='#'||!uint.TryParse(text.AsSpan(1),NumberStyles.HexNumber,CultureInfo.InvariantCulture,out _)){
            hint.Text="Enter a six-digit color, such as #4080FF, or choose a preset.";hex.Focus();return;
        }
        Applied?.Invoke(Value);
    }
    private void SetColor(Color value,bool syncSliders=true,bool syncHex=true){
        updating=true;Value=value;preview.Background=new SolidColorBrush(value);
        if(syncSliders){var r=value.R/255d;var g=value.G/255d;var b=value.B/255d;var max=Math.Max(r,Math.Max(g,b));var min=Math.Min(r,Math.Min(g,b));var d=max-min;
            var hue=d==0?sliders[0].Value:max==r?60*((g-b)/d%6):max==g?60*((b-r)/d+2):60*((r-g)/d+4);
            sliders[0].Value=(hue+360)%360;sliders[1].Value=max==0?0:d/max*100;sliders[2].Value=max*100;}
        if(syncHex)hex.Text=$"#{value.R:X2}{value.G:X2}{value.B:X2}";
        var hueBar=new LinearGradientBrush();Color[] hues=[Colors.Red,Colors.Yellow,Colors.Lime,Colors.Cyan,Colors.Blue,Colors.Magenta,Colors.Red];
        for(var i=0;i<hues.Length;i++)hueBar.GradientStops.Add(new GradientStop(hues[i],i/6d));sliders[0].Background=hueBar;
        sliders[1].Background=new LinearGradientBrush(FromHsv(sliders[0].Value,0,sliders[2].Value/100),FromHsv(sliders[0].Value,1,sliders[2].Value/100),0);
        sliders[2].Background=new LinearGradientBrush(Colors.Black,FromHsv(sliders[0].Value,sliders[1].Value/100,1),0);
        updating=false;UpdateFocus();
    }
    private void UpdateFocus(){
        for(var i=0;i<rows.Count;i++)rows[i].BorderBrush=i==row?Brushes.White:Brushes.Transparent;
        for(var i=0;i<swatches.Count;i++)swatches[i].BorderBrush=i==preset&&row==0?Brushes.White:Brushes.Transparent;
        hint.Text=row==0?"Left/right: choose preset · Up/down: choose control":"Left/right: adjust color · Up/down: choose control";
        rows[row].BringIntoView();
    }
    private static Color FromHsv(double hue,double saturation,double value){
        var c=value*saturation;var h=(hue%360)/60;var x=c*(1-Math.Abs(h%2-1));var m=value-c;
        var (r,g,b)=h<1?(c,x,0d):h<2?(x,c,0d):h<3?(0d,c,x):h<4?(0d,x,c):h<5?(x,0d,c):(c,0d,x);
        return Color.FromRgb((byte)Math.Round((r+m)*255),(byte)Math.Round((g+m)*255),(byte)Math.Round((b+m)*255));
    }
}
