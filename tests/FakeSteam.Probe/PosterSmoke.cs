using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FakeSteam;
using FakeSteam.Presentation;
using FakeSteam.Steam;

internal static class PosterSmoke
{
    public static void Run(LauncherLog log)
    {
        var fixture = Directory.CreateTempSubdirectory("fakesteam-posters-");
        try
        {
            var root = fixture.FullName;
            var account = Path.Combine(root, "account");
            var grid = Path.Combine(account, "config", "grid");
            var custom = WriteImage(Path.Combine(grid, "620p.png"), 2, 3);
            WriteImage(Path.Combine(grid, "620.png"), 3, 2);
            WriteImage(Path.Combine(root, "appcache", "librarycache", "620", "library_capsule.png"), 2, 3);
            var stock = WriteImage(Path.Combine(root, "appcache", "librarycache", "621", "hash", "library_600x900.png"), 2, 3);
            WriteImage(Path.Combine(grid, "621p.png"), 3, 2);
            const uint appId = 4000000000;
            var shortcut = SteamClient.ShortcutGameId(appId);
            WriteImage(Path.Combine(grid, $"{shortcut}.png"), 3, 2);
            const uint posterAppId = 4000000001;
            var posterShortcut = SteamClient.ShortcutGameId(posterAppId);
            var shortcutPoster = WriteImage(Path.Combine(grid, $"{posterAppId}p.png"), 2, 3);
            WriteImage(Path.Combine(grid, $"{posterShortcut}.png"), 3, 2);
            var spine = WriteImage(Path.Combine(root, "spines", "title.png"), 3, 2);
            var largeSpine = WriteImage(Path.Combine(root, "spines", "large.png"), 1200, 240);
            File.WriteAllText(Path.Combine(root, "spines.css"), """
                [data-id="620"] {
                    --game-box-spine-image: url("/theme/spines/title.png");
                    --game-box-print-turn: 90deg;
                    --game-box-print-size: contain;
                }
                """);
            var theme = new ThemeAssets(new Settings { ThemePath = root }, new SteamLibrary(root, [], [], account), log);

            Check(theme.Get(new Game("steam:620", "Custom", 620, 620, false)).Cover == custom,
                "Steam custom portrait takes precedence over cached and wide artwork");
            var spineArt = theme.Get(new Game("steam:620", "Custom", 620, 620, false));
            Check(spineArt.Spine == spine && spineArt.SpineRotation == 90 && spineArt.SpineLogo,
                "Theme spine logos retain rotation and contain sizing");
            Check(theme.BoxImage(largeSpine, 0) is { PixelWidth: 1024, PixelHeight: >= 204 and <= 205 },
                "Oversized spine artwork is decoded at display resolution");
            Check(theme.Get(new Game("steam:621", "Stock", 621, 621, false)).Cover == stock,
                "Nested Steam poster replaces an invalid wide image in the portrait slot");
            Check(theme.Get(new Game($"shortcut:{shortcut}", "Shortcut", shortcut, appId, true)).Cover is null,
                "A wide-only shortcut uses the title plate");
            Check(theme.Get(new Game($"shortcut:{posterShortcut}", "Poster shortcut", posterShortcut, posterAppId, true)).Cover == shortcutPoster,
                "Steam shortcut posters resolve under the 32-bit artwork ID");
        }
        finally { fixture.Delete(recursive: true); }
    }

    private static string WriteImage(string path, int width, int height)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32,
            null, new byte[width * height * 4], width * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(path);
        encoder.Save(output);
        return path;
    }

    private static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
        Console.WriteLine($"PASS {description}");
    }
}
