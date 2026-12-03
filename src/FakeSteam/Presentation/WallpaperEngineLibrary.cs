using System.Text.Json;

namespace FakeSteam.Presentation;

internal enum WallpaperKind { Video, Scene, Web }

internal sealed record InstalledWallpaper(string Title, WallpaperKind Kind, string Project, string? Video, string? Thumbnail,
    string? AnimatedPreview = null)
{
    public string Format => Video is not { } file ? Kind == WallpaperKind.Web ? "Web wallpaper" : "Live scene" :
        Path.GetExtension(file).TrimStart('.').ToUpperInvariant();
}

internal sealed record WallpaperEngineLibrary(string? Executable, IReadOnlyList<InstalledWallpaper> Wallpapers)
{
    public static WallpaperEngineLibrary Read(IEnumerable<string> steamLibraries, LauncherLog log)
    {
        var installed = new Dictionary<string, InstalledWallpaper>(StringComparer.OrdinalIgnoreCase);
        string? executable = null;
        foreach (var library in steamLibraries)
        {
            var engine = Path.Combine(library, "steamapps", "common", "wallpaper_engine");
            var workshop = Path.Combine(library, "steamapps", "workshop", "content", "431960");
            executable ??= new[] { "wallpaper64.exe", "wallpaper32.exe" }.Select(name => Path.Combine(engine, name))
                .FirstOrDefault(File.Exists);
            foreach (var root in new[] { workshop, Path.Combine(engine, "projects") })
            {
                if (!Directory.Exists(root)) continue;
                var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2 };
                foreach (var project in Directory.EnumerateFiles(root, "project.json", options))
                {
                    try
                    {
                        if (Path.GetFileName(Path.GetDirectoryName(project)) is "temp" or "templates") continue;
                        var entry = ReadProject(project);
                        if (entry is not null) installed.TryAdd(project, entry);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
                    { log.Write($"Could not read Wallpaper Engine project {project}: {ex.Message}"); }
                }
            }
        }
        return new(executable, installed.Values.OrderBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase).ToArray());
    }

    private static InstalledWallpaper? ReadProject(string project)
    {
        using var json = JsonDocument.Parse(File.ReadAllText(project));
        var item = json.RootElement;
        var directory = Path.GetDirectoryName(project)!;
        var type = Value("type")?.ToLowerInvariant();
        var media = ProjectFile(Value("file"));
        var kind = type switch
        {
            "video" => WallpaperKind.Video,
            "scene" => WallpaperKind.Scene,
            "web" => WallpaperKind.Web,
            _ => (WallpaperKind?)null
        };
        if (kind is null || kind == WallpaperKind.Video && !File.Exists(media)) return null;
        var preview = ProjectFile(Value("preview"));
        var animation = IsAnimatedPreview(preview) ? preview : new[] { ".gif", ".mp4", ".webm", ".wmv", ".m4v" }
            .Select(extension => ProjectFile("preview" + extension)).FirstOrDefault(path => path is not null);
        var thumbnail = IsVideoPreview(preview)
            ? new[] { ".jpg", ".png", ".jpeg", ".gif" }.Select(extension => ProjectFile("preview" + extension))
                .FirstOrDefault(path => path is not null)
            : preview ?? (IsAnimatedPreview(animation) && !IsVideoPreview(animation) ? animation : null);
        return new(Value("title") ?? Path.GetFileName(directory), kind.Value, project,
            kind == WallpaperKind.Video ? media : null, thumbnail, animation);

        string? Value(string key) => item.ValueKind == JsonValueKind.Object && item.TryGetProperty(key, out var value) &&
            value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString()) ? value.GetString() : null;

        string? ProjectFile(string? name)
        {
            if (name is null || Path.IsPathRooted(name)) return null;
            var path = Path.GetFullPath(name, directory);
            return path.StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
                File.Exists(path) ? path : null;
        }
    }

    private static bool IsAnimatedPreview(string? path) =>
        IsVideoPreview(path) || string.Equals(Path.GetExtension(path), ".gif", StringComparison.OrdinalIgnoreCase);

    private static bool IsVideoPreview(string? path) =>
        Path.GetExtension(path)?.ToLowerInvariant() is ".mp4" or ".webm" or ".wmv" or ".m4v" or ".mov";
}
