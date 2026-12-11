using System.Windows;
using System.Windows.Media.Animation;

namespace FakeSteam.Presentation;

internal static class CarouselMotion
{
    internal const int DurationMilliseconds=380;
    internal const int TargetFramesPerSecond = 60;
    internal static TimeSpan Duration=>TimeSpan.FromMilliseconds(DurationMilliseconds);
    public static bool Enabled => SystemParameters.ClientAreaAnimation;
    public static IEasingFunction Ease { get; } = new BezierEase();

    internal static T AtTargetFrameRate<T>(T animation) where T : AnimationTimeline
    {
        Timeline.SetDesiredFrameRate(animation, TargetFramesPerSecond);
        return animation;
    }

    public static void To(Animatable target, DependencyProperty property, double value, bool animate)
    {
        if (animate && Math.Abs((double)target.GetAnimationBaseValue(property) - value) <= .001) return;
        var previous = (double)target.GetValue(property);
        target.SetValue(property, value);
        target.BeginAnimation(property, animate && Enabled && Math.Abs(previous - value) > .001
            ? AtTargetFrameRate(new DoubleAnimation(previous, value, Duration) {
                EasingFunction = Ease, FillBehavior = FillBehavior.Stop
            }) : null);
    }

    public static void Fade(UIElement target, double value, bool animate)
    {
        if(animate&&Math.Abs((double)target.GetAnimationBaseValue(UIElement.OpacityProperty)-value)<=.001)return;
        var previous = target.Opacity;
        target.Opacity = value;
        target.BeginAnimation(UIElement.OpacityProperty, animate && Enabled && Math.Abs(previous - value) > .001
            ? AtTargetFrameRate(new DoubleAnimation(previous, value, Duration) { EasingFunction=Ease, FillBehavior = FillBehavior.Stop }) : null);
    }

    private sealed class BezierEase : IEasingFunction
    {
        public double Ease(double normalizedTime)
        {
            // The theme uses cubic-bezier(.22, 1, .36, 1).
            var low = 0.0;
            var high = 1.0;
            for (var i = 0; i < 14; i++)
            {
                var t = (low + high) * .5;
                var remaining = 1 - t;
                var x = 3 * remaining * remaining * t * .22 + 3 * remaining * t * t * .36 + t * t * t;
                if (x < normalizedTime) low = t;
                else high = t;
            }
            return 1 - Math.Pow(1 - (low + high) * .5, 3);
        }
    }
}
