using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using FakeSteam.Windows;

namespace FakeSteam.Presentation;

internal sealed class WallpaperImport(Settings settings, LauncherLog log)
{
    internal const string RendererTitle = "SteamBoy live wallpaper";
    internal static string NewRendererTitle() => RendererTitle + " " + Guid.NewGuid().ToString("N")[..10];

    internal async Task<string> ImportVideo(string source, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!Path.GetExtension(source).Equals(".mp4", StringComparison.OrdinalIgnoreCase))
            throw new IOException("Choose a wallpaper with an existing MP4.");

        var directory = Path.Combine(settings.BaseDirectory, "imported-wallpapers");
        Directory.CreateDirectory(directory);
        // Reuse files previously imported directly from the same MP4.
        var identity = $"{source}|{File.GetLastWriteTimeUtc(source).Ticks}|0";
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))[..20];
        var destination = Path.Combine(directory, hash + ".mp4");
        if (File.Exists(destination)) return destination;

        var partial = Path.Combine(directory, $"{hash}.{Guid.NewGuid():N}.pending");
        try
        {
            await using (var input = File.OpenRead(source))
            {
                if (input.Length == 0) throw new IOException("The wallpaper MP4 is empty.");
                await using var output = File.Create(partial);
                await input.CopyToAsync(output, token).ConfigureAwait(false);
            }
            token.ThrowIfCancellationRequested();
            File.Move(partial, destination, overwrite: true);
            return destination;
        }
        finally
        {
            try { File.Delete(partial); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { log.Write($"Could not remove incomplete wallpaper import: {ex.Message}"); }
        }
    }

    internal static async Task EnsureRendererRunning(string executable, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!Running("wallpaper32") && !Running("wallpaper64"))
        {
            using var process = Start(executable);
            await Task.Delay(2000, token).ConfigureAwait(false);
        }
    }

    internal static Task OpenRendererWindow(string executable, string project, string title, System.Drawing.Rectangle bounds) =>
        Control(executable, "-control", "openWallpaper", "-file", project, "-playInWindow", title,
            "-width", bounds.Width.ToString(CultureInfo.InvariantCulture), "-height", bounds.Height.ToString(CultureInfo.InvariantCulture),
            "-borderless", "-x", bounds.X.ToString(CultureInfo.InvariantCulture), "-y", bounds.Y.ToString(CultureInfo.InvariantCulture));

    internal static async Task<IntPtr> FindRendererWindow(string title, CancellationToken token)
    {
        var deadline = Environment.TickCount64 + 15000;
        while (Environment.TickCount64 < deadline)
        {
            token.ThrowIfCancellationRequested();
            if (FindOwnedRenderer(title) is var window && window != IntPtr.Zero) return window;
            await Task.Delay(25, token).ConfigureAwait(false);
        }
        throw new IOException("Wallpaper Engine did not open the wallpaper. Start Wallpaper Engine and try again.");
    }

    internal static async Task ApplyProperties(string executable, string title, Dictionary<string, object> properties,
        CancellationToken token)
    {
        // Wallpaper Engine reads RAW~(...)~END from the raw command line.
        using var apply = Process.Start(PropertyCommand(executable, title, properties))
            ?? throw new IOException("Wallpaper Engine could not receive the selected options.");
        await apply.WaitForExitAsync(token).WaitAsync(TimeSpan.FromSeconds(8), token).ConfigureAwait(false);
        if (apply.ExitCode != 0) throw new IOException("Wallpaper Engine rejected the selected options.");
    }

    internal static async Task CloseRendererWindow(string executable, string title, LauncherLog log, bool opening = false)
    {
        // The open command can exit before the engine creates its window. A cancelled
        // request still owns that pending window, even when another scene is queued.
        if (opening)
        {
            for (var attempt = 0; attempt < 60 && FindOwnedRenderer(title) == IntPtr.Zero; attempt++)
                await Task.Delay(50).ConfigureAwait(false);
        }
        // Do not relaunch Wallpaper Engine just to close a window the user already quit.
        if (FindOwnedRenderer(title) == IntPtr.Zero && (!opening || !Running("wallpaper32") && !Running("wallpaper64"))) return;
        try
        {
            await Control(executable, "-control", "closeWallpaper", "-location", title).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException or TimeoutException)
        { log.Write($"Could not close Wallpaper Engine window {title} using its command: {ex.Message}"); }

        // The command is forwarded to the running renderer, which may close the window after the command exits.
        for (var attempt = 0; attempt < 10; attempt++)
        {
            if (FindOwnedRenderer(title) == IntPtr.Zero) return;
            await Task.Delay(100).ConfigureAwait(false);
        }
        var window = FindOwnedRenderer(title);
        if (window == IntPtr.Zero) return;
        PostMessage(window, 0x0010, IntPtr.Zero, IntPtr.Zero); // WM_CLOSE
        for (var attempt = 0; attempt < 10; attempt++)
        {
            if (FindOwnedRenderer(title) == IntPtr.Zero) return;
            await Task.Delay(100).ConfigureAwait(false);
        }
        log.Write($"Wallpaper Engine still has an open renderer window named {title}.");
    }

    internal static async Task CloseAbandonedRenderers(LauncherLog log)
    {
        var abandoned = new Dictionary<string, string>(StringComparer.Ordinal);
        var caption = new StringBuilder(128);
        EnumWindows((window, _) =>
        {
            if (Desktop.WindowProcessId(window) == Environment.ProcessId) return true;
            if (GetWindowText(window, caption, caption.Capacity) == 0) return true;
            var title = caption.ToString();
            if (!IsRendererTitle(title) || RendererExecutable(window) is not { } executable) return true;
            abandoned.TryAdd(title, executable);
            return true;
        }, IntPtr.Zero);
        foreach (var (title, executable) in abandoned)
            await CloseRendererWindow(executable, title, log).ConfigureAwait(false);
        if (abandoned.Count > 0) log.Write($"Checked {abandoned.Count} leftover SteamBoy wallpaper renderer windows.");
    }

    internal static bool IsRendererTitle(string title) => title == RendererTitle ||
        (title.Length == RendererTitle.Length + 11 && title.StartsWith(RendererTitle + " ", StringComparison.Ordinal) &&
            title[(RendererTitle.Length + 1)..].All(Uri.IsHexDigit));

    internal static bool IsRendererWindow(IntPtr window, string title) =>
        window != IntPtr.Zero && window == FindOwnedRenderer(title);

    private static IntPtr FindOwnedRenderer(string title)
    {
        var window = FindWindow(null, title);
        return window != IntPtr.Zero && RendererExecutable(window) is not null ? window : IntPtr.Zero;
    }

    private static string? RendererExecutable(IntPtr window)
    {
        try
        {
            using var process = Process.GetProcessById(Desktop.WindowProcessId(window));
            var name = process.ProcessName.ToLowerInvariant();
            if (name is "wallpaper32" or "wallpaper64") return process.MainModule?.FileName;
            if (name is not ("webwallpaper32" or "webwallpaper64") ||
                process.MainModule?.FileName is not { } webRenderer) return null;
            var bin = Path.GetDirectoryName(webRenderer);
            if (!string.Equals(Path.GetFileName(bin), "bin", StringComparison.OrdinalIgnoreCase)) return null;
            var engine = Path.GetDirectoryName(bin)!;
            return new[] { Path.Combine(engine, "wallpaper64.exe"), Path.Combine(engine, "wallpaper32.exe") }
                .FirstOrDefault(File.Exists);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception or NotSupportedException)
        { return null; }
    }

    internal static ProcessStartInfo PropertyCommand(string executable,string title,Dictionary<string,object> properties)
    {
        if(title.Contains('"'))throw new ArgumentException("Invalid wallpaper window name.",nameof(title));
        var json=System.Text.Json.JsonSerializer.Serialize(properties);
        return new ProcessStartInfo(executable){WorkingDirectory=Path.GetDirectoryName(executable)!,UseShellExecute=false,CreateNoWindow=true,
            Arguments=$"-control applyProperties -location \"{title}\" -properties RAW~({json})~END"};
    }

    private static async Task Control(string executable, params string[] args)
    {
        using var command = Start(executable, args);
        await command.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        if (command.ExitCode != 0) throw new IOException($"Wallpaper Engine exited with code {command.ExitCode}.");
    }

    private static Process Start(string executable, params string[] args)
    {
        var start = new ProcessStartInfo(executable) {
            WorkingDirectory = Path.GetDirectoryName(executable)!,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        return Process.Start(start) ?? throw new IOException("Wallpaper Engine could not receive the command.");
    }

    private static bool Running(string name)
    {
        var matches = Process.GetProcessesByName(name);
        foreach (var match in matches) match.Dispose();
        return matches.Length > 0;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? className, string title);

    private delegate bool WindowVisitor(IntPtr window, IntPtr parameter);
    [DllImport("user32.dll")]
    private static extern bool EnumWindows(WindowVisitor visitor, IntPtr parameter);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr window, StringBuilder text, int capacity);
    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
}
