using System.Text.Json;

namespace FakeSteam.Presentation;

internal enum WallpaperKind { Video, Scene, Web }

internal sealed record WallpaperCatalogKey(string Title, WallpaperKind Kind, string File, string Description);

internal sealed record InstalledWallpaper(string Title, WallpaperKind Kind, string Project, string? Video, string? Thumbnail,
    string? AnimatedPreview = null, string? WorkshopId = null, WallpaperCatalogKey? CatalogKey = null)
{
    public bool IsLive => Kind is WallpaperKind.Scene or WallpaperKind.Web;
    public string Format => Kind switch
    {
        WallpaperKind.Scene => "Live scene",
        WallpaperKind.Web => "Web wallpaper",
        _ => "MP4 video"
    };
}

internal sealed record WallpaperEngineLibrary(string? Executable, IReadOnlyList<InstalledWallpaper> Wallpapers)
{
    public static WallpaperEngineLibrary Read(IEnumerable<string> steamLibraries, LauncherLog log)
    {
        var installed = new Dictionary<string, InstalledWallpaper>(StringComparer.OrdinalIgnoreCase);
        var workshopCatalog = new HashSet<WallpaperCatalogKey>();
        var libraries = steamLibraries.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var engines = libraries.Select(library => Path.Combine(library, "steamapps", "common", "wallpaper_engine")).ToArray();
        var executable = FindExecutable(libraries);
        var workshopRoots = libraries.Select(library => Path.Combine(library, "steamapps", "workshop", "content", "431960"));
        foreach (var (root, workshop) in workshopRoots.Select(root => (root, true))
            .Concat(engines.Select(engine => (Path.Combine(engine, "projects"), false))))
        {
            if (!Directory.Exists(root)) continue;
            var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true };
            foreach (var project in Directory.EnumerateFiles(root, "project.json", options))
            {
                try
                {
                    var segments = Path.GetRelativePath(root, project).Split(Path.DirectorySeparatorChar);
                    if (segments.Any(part => part.Equals("temp", StringComparison.OrdinalIgnoreCase) ||
                        part.Equals("templates", StringComparison.OrdinalIgnoreCase))) continue;
                    var folderId = workshop && segments.Length > 1 ? NormalizeWorkshopId(segments[0]) :
                        segments.Length > 2 && (segments[0].Equals("backup", StringComparison.OrdinalIgnoreCase) ||
                            segments[0] == "431960") ? NormalizeWorkshopId(segments[1]) : null;
                    var entry = ReadProject(project);
                    if (entry is null) continue;
                    var id = folderId ?? entry.WorkshopId;
                    if (entry.CatalogKey is { } key)
                    {
                        if (workshop) workshopCatalog.Add(key);
                        // Wallpaper Engine bundles some scenes that it also publishes on Steam.
                        if (segments[0].Equals("defaultprojects", StringComparison.OrdinalIgnoreCase) &&
                            workshopCatalog.Contains(key)) continue;
                    }
                    installed.TryAdd(id is null ? project : "workshop:" + id, entry);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
                { log.Write($"Could not read Wallpaper Engine project {project}: {ex.Message}"); }
            }
        }
        return new(executable, installed.Values.OrderBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase).ToArray());
    }

    internal static string? FindExecutable(IEnumerable<string> libraries) => libraries
        .SelectMany(library => new[] { "wallpaper64.exe", "wallpaper32.exe" }
            .Select(name => Path.Combine(library, "steamapps", "common", "wallpaper_engine", name)))
        .FirstOrDefault(File.Exists);

    private static InstalledWallpaper? ReadProject(string project)
    {
        using var json = JsonDocument.Parse(File.ReadAllText(project));
        var item = json.RootElement;
        var directory = Path.GetDirectoryName(project)!;
        var type = Value("type")?.ToLowerInvariant();
        var file = Value("file");
        var media = ProjectFile(file);
        var kind = type switch
        {
            "video" => WallpaperKind.Video,
            "scene" => WallpaperKind.Scene,
            "web" => WallpaperKind.Web,
            _ => (WallpaperKind?)null
        };
        if (kind is null) return null;
        if (kind == WallpaperKind.Video && (media is null ||
            !Path.GetExtension(media).Equals(".mp4", StringComparison.OrdinalIgnoreCase))) return null;
        var preview = ProjectFile(Value("preview"));
        var animation = IsAnimatedPreview(preview) ? preview : new[] { ".gif", ".mp4", ".webm", ".wmv", ".m4v" }
            .Select(extension => ProjectFile("preview" + extension)).FirstOrDefault(path => path is not null);
        var thumbnail = IsVideoPreview(preview)
            ? new[] { ".jpg", ".png", ".jpeg", ".gif" }.Select(extension => ProjectFile("preview" + extension))
                .FirstOrDefault(path => path is not null)
            : preview ?? (IsAnimatedPreview(animation) && !IsVideoPreview(animation) ? animation : null);
        var workshopId = item.TryGetProperty("workshopid", out var id)
            ? NormalizeWorkshopId(id.ValueKind == JsonValueKind.String ? id.GetString() : id.GetRawText())
            : null;
        var title = Value("title") ?? Path.GetFileName(directory);
        var description = Value("description")?.Trim().Split(['\r', '\n'], 2)[0].Trim();
        var catalogKey = file is not null && description is { Length: > 0 }
            ? new WallpaperCatalogKey(title, kind.Value, file, description) : null;
        return new(title, kind.Value, project, kind == WallpaperKind.Video ? media : null,
            thumbnail, animation, workshopId, catalogKey);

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

    private static string? NormalizeWorkshopId(string? value) =>
        ulong.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture,
            out var id) && id != 0 ? id.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;

    private static bool IsAnimatedPreview(string? path) =>
        IsVideoPreview(path) || string.Equals(Path.GetExtension(path), ".gif", StringComparison.OrdinalIgnoreCase);

    private static bool IsVideoPreview(string? path) =>
        Path.GetExtension(path)?.ToLowerInvariant() is ".mp4" or ".webm" or ".wmv" or ".m4v" or ".mov";
}
