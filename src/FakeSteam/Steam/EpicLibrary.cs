using System.Text.Json;
using FakeSteam.Presentation;
using Microsoft.Win32;

namespace FakeSteam.Steam;

internal sealed record EpicGame(string Id, string Name, string Directory, string Executable, string LaunchUri,
    string? InstalledVersion = null, string? ProductSlug = null)
{
    internal string LibraryUri => ProductSlug is null ? "com.epicgames.launcher://store/library"
        : $"com.epicgames.launcher://store/product/{Uri.EscapeDataString(ProductSlug)}";

    internal string UpdateUri => new UriBuilder(LaunchUri) { Query = "action=updatecheck" }.Uri.AbsoluteUri;

    internal bool Matches(Game game)
    {
        if (!game.IsShortcut) return false;
        if (game.EpicAppId is not null)
            return Id.Equals(game.EpicAppId, StringComparison.OrdinalIgnoreCase);

        var command = ShortcutArguments.ExecutableTokens(game.Executable);
        var target = command.FirstOrDefault();
        if (string.Equals(target, Executable, StringComparison.OrdinalIgnoreCase)) return true;

        return LaunchAppIds(command, game.LaunchOptions).Contains(Id, StringComparer.OrdinalIgnoreCase);
    }

    internal static IEnumerable<string> LaunchAppIds(IEnumerable<string> command, string? options)
    {
        foreach (var argument in command.Concat(ShortcutArguments.Tokens(options ?? "")))
        {
            if (!Uri.TryCreate(argument.TrimStart('-'), UriKind.Absolute, out var uri) ||
                uri.Scheme != "com.epicgames.launcher" || uri.Host != "apps") continue;
            yield return Uri.UnescapeDataString(uri.AbsolutePath.Trim('/')).Split(':').Last();
        }
    }

    internal Game Mark(Game game) => game with { EpicAppId = Id, EpicInstallDirectory = Directory };
}

internal static class EpicLibrary
{
    internal const string Key = "epic";
    internal static string ManifestDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "Epic", "EpicGamesLauncher", "Data", "Manifests");

    internal static string LogDirectory
    {
        get
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "EpicGamesLauncher", "Saved", "Logs");
            return Directory.Exists(path) ? path : Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "Local", "EpicGamesLauncher", "Saved", "Logs");
        }
    }

    internal static EpicGame[] Read(string directory, LauncherLog log)
    {
        if (!Directory.Exists(directory)) return [];
        var games = new Dictionary<string, EpicGame>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var file in Directory.EnumerateFiles(directory, "*.item").Order(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    using var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var manifest = JsonDocument.Parse(stream);
                    if (ReadGame(manifest.RootElement) is { } game) games.TryAdd(game.Id, game);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
                { log.Write($"Could not read Epic manifest {Path.GetFileName(file)}: {ex.Message}"); }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { log.Write($"Could not list Epic manifests: {ex.Message}"); }
        return games.Values.OrderBy(game => game.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    private static EpicGame? ReadGame(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object ||
            Text(item, "AppName") is not { Length: > 0 } id ||
            Text(item, "DisplayName") is not { Length: > 0 } name ||
            Text(item, "InstallLocation") is not { Length: > 0 } install || !Path.IsPathFullyQualified(install) ||
            Text(item, "LaunchExecutable") is not { Length: > 0 } launch || Path.IsPathRooted(launch) ||
            Flag(item, "bIsIncompleteInstall", JsonValueKind.True) || Flag(item, "bIsExecutable", JsonValueKind.False) ||
            Flag(item, "bIsApplication", JsonValueKind.False) ||
            id.StartsWith("UE_", StringComparison.OrdinalIgnoreCase) ||
            Text(item, "MainGameAppName") is { Length: > 0 } main && !main.Equals(id, StringComparison.OrdinalIgnoreCase))
            return null;
        if (item.TryGetProperty("AppCategories", out var categories) && categories.ValueKind == JsonValueKind.Array &&
            categories.GetArrayLength() != 0 && !categories.EnumerateArray().Any(category =>
                category.ValueKind == JsonValueKind.String && category.GetString() == "games")) return null;

        install = Path.TrimEndingDirectorySeparator(Path.GetFullPath(install));
        var executable = Path.GetFullPath(launch, install);
        if (!Path.GetExtension(executable).Equals(".exe", StringComparison.OrdinalIgnoreCase) ||
            !executable.StartsWith(Path.EndsInDirectorySeparator(install) ? install : install + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase) || !File.Exists(executable)) return null;

        var ns = Text(item, "CatalogNamespace");
        var catalogId = Text(item, "CatalogItemId");
        var route = !string.IsNullOrWhiteSpace(ns) && !string.IsNullOrWhiteSpace(catalogId)
            ? string.Join("%3A", new[] { ns, catalogId, id }.Select(Uri.EscapeDataString))
            : Uri.EscapeDataString(id);
        var cleanName = name.Replace("™", "").Replace("®", "").Trim();
        if (cleanName.Length == 0) return null;
        return new(id, cleanName, install, executable,
            $"com.epicgames.launcher://apps/{route}?action=launch&silent=true",
            Text(item, "AppVersionString") ?? Text(item, "CompleteVersion"),
            Text(item, "ProductSlug") ?? Text(item, "UrlSlug"));
    }

    // Epic's installed-app manifest describes the local build. Its launcher reports
    // availability separately in installed-app responses written to its own log.
    internal static bool HasUpdate(EpicGame game, string directory)
    {
        if (game.InstalledVersion is not { Length: > 0 } version || !Directory.Exists(directory)) return false;
        const string marker = "LogEOSNotificationBridge: Sending response: ";
        try
        {
            foreach (var log in new DirectoryInfo(directory).EnumerateFiles("EpicGamesLauncher*.log")
                         .OrderByDescending(file => file.LastWriteTimeUtc).Take(3))
            {
                using var file = log.Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                const int maxLogBytes = 8 * 1024 * 1024;
                if (file.Length > maxLogBytes) file.Seek(-maxLogBytes, SeekOrigin.End);
                using var reader = new StreamReader(file);
                if (file.Position > 0) reader.ReadLine();
                // The log can contain several snapshots, including a later response clearing an update.
                bool? latest = null;
                while (reader.ReadLine() is { } line)
                {
                    var start = line.IndexOf(marker, StringComparison.Ordinal);
                    if (start < 0 || !line.Contains("\"get-installed-apps-response\"", StringComparison.Ordinal)) continue;
                    try
                    {
                        using var message = JsonDocument.Parse(line[(start + marker.Length)..]);
                        var body = message.RootElement;
                        if (body.ValueKind != JsonValueKind.Object || Text(body, "name") != "get-installed-apps-response" ||
                            !body.TryGetProperty("payload", out var payload) || payload.ValueKind != JsonValueKind.Object ||
                            !payload.TryGetProperty("products", out var products) || products.ValueKind != JsonValueKind.Array)
                            continue;
                        foreach (var product in products.EnumerateArray())
                        {
                            if (product.ValueKind != JsonValueKind.Object ||
                                !game.Id.Equals(Text(product, "appName"), StringComparison.OrdinalIgnoreCase)) continue;
                            latest = Flag(product, "isInstalled", JsonValueKind.True) &&
                                version.Equals(Text(product, "installedVersion"), StringComparison.Ordinal) &&
                                Flag(product, "hasUpdate", JsonValueKind.True);
                        }
                    }
                    catch (JsonException) { } // A response can be truncated while the launcher is writing it.
                }
                if (latest is { } available) return available;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return false;
    }

    internal static string? FindLauncher()
    {
        try
        {
            using var protocol = Registry.ClassesRoot.OpenSubKey(@"com.epicgames.launcher\shell\open\command");
            if (protocol?.GetValue(null) is string command &&
                ShortcutArguments.ExecutableTokens(command).FirstOrDefault() is { } executable &&
                Path.GetFileName(executable).Equals("EpicGamesLauncher.exe", StringComparison.OrdinalIgnoreCase) &&
                File.Exists(executable)) return executable;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }

        return new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles }
            .Select(folder => Environment.GetFolderPath(folder))
            .Where(folder => folder.Length != 0)
            .SelectMany(folder => new[] { "Win64", "Win32" }.Select(architecture =>
                Path.Combine(folder, "Epic Games", "Launcher", "Portal", "Binaries", architecture, "EpicGamesLauncher.exe")))
            .FirstOrDefault(File.Exists);
    }

    private static string? Text(JsonElement item, string key) =>
        item.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool Flag(JsonElement item, string key, JsonValueKind kind) =>
        item.TryGetProperty(key, out var value) && value.ValueKind == kind;
}
