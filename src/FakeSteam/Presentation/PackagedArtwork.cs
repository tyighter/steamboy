using System.Windows.Media.Imaging;

namespace FakeSteam.Presentation;

internal static class PackagedArtwork
{
    internal static string Root { get; } = Path.Combine(AppContext.BaseDirectory, "assets");
    internal static string Overrides { get; } = Path.Combine(Root, "overrides");

    internal static string? FindOverride(string relative)
    {
        var path = Path.Combine(Overrides, relative);
        return File.Exists(path) ? path : null;
    }

    internal static BitmapSource Image(string relative)
    {
        var file = FindOverride(relative) ?? Path.Combine(Root, relative);
        if (ThemeAssets.Image(file, 0) is { } image) return image;
        var bundled = new BitmapImage(new Uri("pack://application:,,,/SteamBoy;component/" + relative));
        bundled.Freeze();
        return bundled;
    }
}
