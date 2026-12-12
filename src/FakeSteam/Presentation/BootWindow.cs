using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using FakeSteam.Windows;


namespace FakeSteam.Presentation;

internal sealed class BootWindow : Window
{
    private readonly TaskCompletionSource animationCompleted = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly DispatcherTimer animationTimer = new();
    private bool playingStartupAudio;
    internal Task AnimationCompleted => animationCompleted.Task;

    private const uint Async = 0x0001, NoDefaultSound = 0x0002, FileName = 0x00020000;

    [DllImport("winmm.dll", EntryPoint = "PlaySoundW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PlaySound(string? sound, IntPtr module, uint flags);

    public BootWindow(System.Drawing.Rectangle bounds)
    {
        Title = "SteamBoy";
        Cursor = System.Windows.Input.Cursors.None;
        ForceCursor = true;
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/SteamBoy;component/Branding/SteamBoy.ico"));
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        if (bounds.IsEmpty) WindowState = WindowState.Maximized;
        else SourceInitialized += (_, _) => Desktop.PlaceWindow(this, bounds);
        Background = new SolidColorBrush(Color.FromRgb(54, 62, 142));
        Topmost = true;
        ShowInTaskbar = false;
        Content = new Grid();
        ContentRendered += StartAnimation;
        animationTimer.Tick += (_, _) =>
        {
            animationTimer.Stop();
            animationCompleted.TrySetResult();
        };
        Closed += (_, _) =>
        {
            animationTimer.Stop();
            if (playingStartupAudio) PlaySound(null, IntPtr.Zero, NoDefaultSound);
            animationCompleted.TrySetResult();
        };
    }

    private void StartAnimation(object? sender, EventArgs e)
    {
        ContentRendered -= StartAnimation;
        var file = System.IO.Path.Combine(AppContext.BaseDirectory, "startup.wav");
        if (LauncherWindow.StartupSoundEnabled() && File.Exists(file))
            playingStartupAudio = PlaySound(file, IntPtr.Zero, FileName | Async | NoDefaultSound);
        // The supplied recording lasts 4.19 seconds, including the last chime decay.
        animationTimer.Interval = TimeSpan.FromMilliseconds(playingStartupAudio ? 4300 : 3850);
        animationTimer.Start();

        var letters = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center };
        var screen = new Grid();
        var logo = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        logo.Children.Add(letters);
        logo.Children.Add(CreateShine(letters));
        screen.Children.Add(new Viewbox
        {
            StretchDirection = StretchDirection.DownOnly,
            Margin = new Thickness(24),
            Child = new Border { Padding = new Thickness(0, 75, 0, 75), Child = logo }
        });
        Content = screen;
        var i = 0;
        foreach (var letter in "SteamBoy")
        {
            var offset = new TranslateTransform(0, -75);
            var glyph = new TextBlock { Text = letter.ToString(), FontFamily = new FontFamily("Segoe UI"),
                FontWeight = FontWeights.Bold, FontStyle = FontStyles.Italic, FontSize = 86,
                Foreground = new SolidColorBrush(Colors.White), Opacity = 0, RenderTransform = offset };
            letters.Children.Add(glyph);
            var index = i++;
            var delay = TimeSpan.FromMilliseconds(315 + index * 45);
            glyph.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { BeginTime = delay });
            var motion = new DoubleAnimationUsingKeyFrames { BeginTime = delay, FillBehavior = FillBehavior.Stop };
            motion.KeyFrames.Add(new LinearDoubleKeyFrame(-75, TimeSpan.Zero));
            motion.KeyFrames.Add(new SplineDoubleKeyFrame(0, TimeSpan.FromMilliseconds(570), new KeySpline(.18,.75,.3,1)));
            motion.KeyFrames.Add(new SplineDoubleKeyFrame(-16, TimeSpan.FromMilliseconds(790), new KeySpline(.4,0,.6,1)));
            motion.KeyFrames.Add(new SplineDoubleKeyFrame(5, TimeSpan.FromMilliseconds(1040), new KeySpline(.4,0,.6,1)));
            motion.KeyFrames.Add(new SplineDoubleKeyFrame(0, TimeSpan.FromMilliseconds(1330), new KeySpline(.4,0,.6,1)));
            offset.Y = 0;
            offset.BeginAnimation(TranslateTransform.YProperty, motion);
            var color = (SolidColorBrush)glyph.Foreground;
            var rainbow = new ColorAnimationUsingKeyFrames { BeginTime = delay + TimeSpan.FromMilliseconds(270) };
            Color[] spectrum = [
                Colors.White, Color.FromRgb(214,54,100), Color.FromRgb(245,137,58),
                Color.FromRgb(239,206,64), Color.FromRgb(66,181,115), Color.FromRgb(53,172,220),
                Color.FromRgb(108,81,190), Color.FromRgb(200,214,247)
            ];
            for (var step = 0; step < spectrum.Length; step++)
                rainbow.KeyFrames.Add(new SplineColorKeyFrame(spectrum[step], TimeSpan.FromMilliseconds(step * 105), new KeySpline(.42,0,.58,1)));
            color.BeginAnimation(SolidColorBrush.ColorProperty, rainbow);
        }
    }

    private static Rectangle CreateShine(Visual letters)
    {
        // The final chimes start at 2.75 seconds in startup.mp3.
        var sweep = new TranslateTransform(-.8, 0);
        var light = new LinearGradientBrush(new GradientStopCollection
        {
            new(Colors.Transparent, .36), new(Color.FromArgb(50, 190, 225, 255), .46),
            new(Colors.White, .5), new(Color.FromArgb(70, 190, 225, 255), .55), new(Colors.Transparent, .66)
        }, new Point(0, .75), new Point(1, .25)) { RelativeTransform = sweep };
        var shine = new Rectangle { Fill = light, OpacityMask = new VisualBrush(letters), IsHitTestVisible = false };
        sweep.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-.8, .8, TimeSpan.FromMilliseconds(540))
        {
            BeginTime = TimeSpan.FromMilliseconds(2750)
        });
        return shine;
    }
}
