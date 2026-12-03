using System.IO;
using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FakeSteam;
using FakeSteam.Presentation;

internal static class UiSmoke
{
    public static void Run(string output)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var app = new Application();
            var fixture = Directory.CreateTempSubdirectory("fakesteam-home-");
            var config = Settings.Load(Path.Combine(fixture.FullName, "launcher.json"))
                with { AnimateWallpaper = false, Input = "keyboard" };
            var wallpaper = Path.Combine(fixture.FullName, "test-wallpaper.png");
            var wallpaperPreference = Path.Combine(fixture.FullName, "wallpaper-preference.json");
            using (var stream = File.Create(wallpaper))
            {
                var encoder = new PngBitmapEncoder();
                var bitmap = BitmapSource.Create(2, 3, 96, 96, PixelFormats.Bgra32, null, new byte[24], 8);
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                encoder.Save(stream);
            }
            File.WriteAllText(wallpaperPreference, JsonSerializer.Serialize(wallpaper));
            var log = new LauncherLog(Path.GetFullPath("probe.log"));
            var scan = new FakeSteam.Steam.SteamClient(config, log).Scan();
            var target = scan.Recent.ElementAtOrDefault(3);
            if (target is not null)
            {
                config.Games[target.Key] = new GameSettings { Screenshots = [wallpaper] };
                var theme = new ThemeAssets(config, scan, log);
                var platform = theme.GetMetadata(target).Platform;
                using var archive = System.IO.Compression.ZipFile.Open(Path.Combine(fixture.FullName, "launchbox-catalog.zip"),
                    System.IO.Compression.ZipArchiveMode.Create);
                using var catalog = archive.CreateEntry("Metadata.xml").Open();
                var xml = new System.Xml.Linq.XElement("LaunchBox",
                    new System.Xml.Linq.XElement("Game", new System.Xml.Linq.XElement("DatabaseID", 1),
                        new System.Xml.Linq.XElement("Name", target.Name), new System.Xml.Linq.XElement("Platform", platform)),
                    new System.Xml.Linq.XElement("GameImage", new System.Xml.Linq.XElement("DatabaseID", 1),
                        new System.Xml.Linq.XElement("FileName", "1961a87e-6fbb-467c-b17a-22ad11251c60.jpg"),
                        new System.Xml.Linq.XElement("Type", "Screenshot - Gameplay")));
                xml.Save(catalog);
            }
            var window = new LauncherWindow(config, log) { ShowActivated = false };
            var timeout = DateTime.UtcNow.AddSeconds(12);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            timer.Tick += async (_, _) =>
            {
                var status = (TextBlock)window.FindName("Status");
                if (status.Text != "D-pad or left stick to browse" && DateTime.UtcNow < timeout) return;
                timer.Stop();
                try
                {
                    Require(status.Text == "D-pad or left stick to browse", "Library ready");
                    Require(window.WindowStyle == WindowStyle.None && window.ActualWidth > 0, "Borderless window");
                    var settingsPrompt = (Button)window.FindName("SettingsButton");
                    settingsPrompt.ApplyTemplate();
                    var prompt = (Border)settingsPrompt.Template.FindName("Prompt", settingsPrompt);
                    var viewGlyph = ((StackPanel)prompt.Child).Children.OfType<Image>().Single();
                    Require(viewGlyph.Source is BitmapSource view && view.PixelWidth > 0,
                        "Xbox View artwork loads in the Settings prompt");
                    KeyDown(Key.F2);
                    var wallpaperField = (TextBox)window.FindName("WallpaperPathField");
                    var poster = (Image)window.FindName("WallpaperPoster");
                    Require(wallpaperField.Text == wallpaper && poster.Source is BitmapSource image && image.Height > image.Width,
                        "Saved custom wallpaper loads and appears in Settings");
                    KeyDown(Key.Down);
                    KeyDown(Key.F5);
                    Require(File.ReadAllText(wallpaperPreference) == "null" && wallpaperField.Text != wallpaper,
                        "Reset restores the theme wallpaper");
                    KeyDown(Key.Escape);
                    var scroll = (ScrollViewer)window.FindName("HomeScroll");
                    var wallpaperLayer = (Canvas)window.FindName("WallpaperLayer");
                    Require(Canvas.GetTop(poster) < 0 && Canvas.GetTop(poster) + poster.Height >= wallpaperLayer.ActualHeight - .5,
                        "Raised wallpaper covers the window from top to bottom");
                    var recentRow = (FrameworkElement)window.FindName("Cases");
                    Require(Math.Abs(recentRow.TranslatePoint(new Point(), window).X) < .5 &&
                        Math.Abs(recentRow.ActualWidth - window.ActualWidth) < .5,
                        "Recents uses the physical screen edges");
                    Point WallpaperOrigin() => poster.TranslatePoint(new Point(), window);
                    var collectionsPage = (FrameworkElement)window.FindName("CollectionsPage");
                    double CollectionsTop() => collectionsPage.TranslatePoint(new Point(), scroll).Y;
                    Require(CollectionsTop() >= scroll.ViewportHeight - .5, "Collections start entirely below the fold");
                    var original = ((TextBlock)window.FindName("Counter")).Text;
                    Require(original == "1 of 10", "Recently played defaults to ten titles");
                    Snapshot(window, Suffix(output, "-initial"));
                    await Task.Delay(300);
                    Snapshot(window, Suffix(output, "-spin"));
                    KeyDown(Key.Right);
                    Require(((TextBlock)window.FindName("Counter")).Text != original, "Keyboard moved the selection");
                    KeyDown(Key.Right);
                    KeyDown(Key.Right);
                    var title = ((TextBlock)window.FindName("GameTitle")).Text;
                    await Task.Delay(430);
                    Snapshot(window, output);
                    KeyDown(Key.Enter);
                    var detailsPage = (FrameworkElement)window.FindName("DetailsPanel");
                    Require(detailsPage.Visibility == Visibility.Visible, "Enter on a cover opens game details");
                    window.UpdateLayout();
                    Require(detailsPage.TranslatePoint(new Point(), window) == new Point() &&
                        Math.Abs(detailsPage.ActualWidth - window.ActualWidth) < .5 &&
                        Math.Abs(detailsPage.ActualHeight - window.ActualHeight) < .5, "Game details fill the window");
                    Require(window.ForceCursor && window.Cursor == Cursors.None, "Keyboard navigation hides the mouse cursor");
                    var detailPlay = (Button)window.FindName("DetailPlayButton");
                    Require(detailPlay.IsEnabled && Math.Abs(detailPlay.ActualWidth - detailPlay.ActualHeight) < .5,
                        "Details page has a square Play tile");
                    var media = (StackPanel)window.FindName("MediaStrip");
                    var mediaDeadline = DateTime.UtcNow.AddSeconds(14);
                    while (media.Children.Count == 0 && DateTime.UtcNow < mediaDeadline) await Task.Delay(100);
                    Require(media.Children.OfType<Button>().Any(button => Equals(button.ToolTip, "test-wallpaper")),
                        "Game details loads configured screenshots");
                    if (target?.IsShortcut == true)
                        Require(media.Children.OfType<Button>().Any(button => Equals(button.ToolTip, "Gameplay screenshot")),
                            "Shortcut galleries import LaunchBox gameplay screenshots");
                    Snapshot(window, Suffix(output, "-details"));
                    KeyDown(Key.Escape);
                    Require(((FrameworkElement)window.FindName("DetailsPanel")).Visibility == Visibility.Collapsed &&
                        ((TextBlock)window.FindName("GameTitle")).Text == title, "Returned to the previous selection");
                    await Task.Delay(500);
                    var wallpaperOrigin = WallpaperOrigin();
                    scroll.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120) {
                        RoutedEvent = UIElement.PreviewMouseWheelEvent
                    });
                    await Task.Delay(500);
                    Require(scroll.VerticalOffset > 0 && CollectionsTop() < scroll.ViewportHeight, "Mouse wheel reveals Collections");
                    Require(WallpaperOrigin() == wallpaperOrigin, "Wallpaper stays fixed while scrolling");
                    KeyDown(Key.Down);
                    var collection = ((TextBlock)window.FindName("GameTitle")).Text;
                    Require(collection != title, "Down focuses Steam collections");
                    await Task.Delay(550);
                    Require(CollectionsTop() >= -.5 && CollectionsTop() < 5, "Down scrolls to the Collections heading");
                    for (var attempt = 0; attempt < 15 && collection != "GBA"; attempt++)
                    {
                        KeyDown(Key.Right);
                        collection = ((TextBlock)window.FindName("GameTitle")).Text;
                    }
                    Require(collection == "GBA", "Selected the GBA collection for timing");
                    await Task.Delay(400);
                    Snapshot(window, Suffix(output, "-focused"));
                    var opening = Stopwatch.StartNew();
                    var drawn = new List<double>();
                    EventHandler onFrame = (_, _) => drawn.Add(opening.Elapsed.TotalMilliseconds);
                    CompositionTarget.Rendering += onFrame;
                    double inputMs;
                    try
                    {
                        KeyDown(Key.Enter);
                        inputMs = opening.Elapsed.TotalMilliseconds;
                        await Task.Delay(850);
                    }
                    finally { CompositionTarget.Rendering -= onFrame; }
                    var gaps = drawn.Zip(drawn.Prepend(0), (frame, last) => frame - last).ToArray();
                    Console.WriteLine($"{collection} open: input {inputMs:F1} ms, first frame {drawn.FirstOrDefault():F1} ms, worst frame gap {gaps.DefaultIfEmpty().Max():F1} ms.");
                    Require(((FrameworkElement)window.FindName("CollectionSection")).Visibility == Visibility.Visible &&
                        ((TextBlock)window.FindName("CollectionHeading")).Text == collection, "Opened a collection's game row");
                    Require(scroll.VerticalOffset > 0,
                        $"Scrolled to the expanded game row ({scroll.VerticalOffset:0} of {scroll.ScrollableHeight:0})");
                    var members = (FrameworkElement)window.FindName("MembersRow");
                    Require(members.ActualHeight >= Math.Clamp(scroll.ViewportHeight * .53, 180, 500), "Collection member row uses taller cases");
                    Snapshot(window, Suffix(output, "-collection"));
                    KeyDown(Key.Up);
                    KeyDown(Key.Up);
                    Require(((TextBlock)window.FindName("GameTitle")).Text == title, "Returning up preserves recent selection");
                    await Task.Delay(550);
                    Require(CollectionsTop() >= scroll.ViewportHeight - .5, "Returning to Recents puts Collections below the fold again");
                    KeyDown(Key.F2);
                    KeyDown(Key.Right);
                    Require(((TextBlock)window.FindName("RecentCountLabel")).Text == "11" &&
                        File.ReadAllText(Path.Combine(fixture.FullName, "home-preferences.json")) == "11", "Settings saves the recent row size");
                    KeyDown(Key.Escape);
                    Require(((TextBlock)window.FindName("Counter")).Text.EndsWith("of 11"), "Recent row uses the updated setting");
                }
                catch (Exception ex) { failure = ex; }
                finally { window.Close(); }
            };

            void KeyDown(Key key) => window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(window), Environment.TickCount, key) {
                RoutedEvent = Keyboard.PreviewKeyDownEvent
            });
            timer.Start();
            try { app.Run(window); }
            finally { fixture.Delete(recursive: true); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) throw new InvalidOperationException("Window smoke check failed.", failure);
    }

    private static string Suffix(string path, string suffix) =>
        Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path) + suffix + ".png");

    private static void Snapshot(Window window, string path)
    {
        var content = (FrameworkElement)window.Content;
        content.UpdateLayout();
        const double scale = .5;
        var bitmap = new RenderTargetBitmap((int)(content.ActualWidth * scale),
            (int)(content.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(content);
        using var stream = File.Create(path);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        encoder.Save(stream);
    }

    private static void Require(bool result, string description)
    {
        if (!result) throw new InvalidOperationException(description);
        Console.WriteLine($"PASS {description}");
    }
}
