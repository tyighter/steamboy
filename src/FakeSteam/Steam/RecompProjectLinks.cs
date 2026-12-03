using System.Text.Json;

namespace FakeSteam.Steam;

internal sealed record RecompProjectLink(string ProjectId, string? LastExecutable);

internal static class RecompProjectLinks
{
    private static readonly object Gate = new();

    internal static Dictionary<string, RecompProjectLink> Snapshot(string runtime, string? user,
        IReadOnlyList<RecompGame> projects, IReadOnlyList<Game> games)
    {
        if (user is null) return [];
        lock (Gate)
        {
            var file = FileFor(runtime, user);
            var links = Read(file);
            var changed = false;
            var byId = projects.ToDictionary(project => project.Id, StringComparer.OrdinalIgnoreCase);
            foreach (var game in games)
            {
                if (!game.IsShortcut || game.UserDirectory != user ||
                    links.GetValueOrDefault(game.Key) is not { } link ||
                    byId.GetValueOrDefault(link.ProjectId)?.Executable is not { } current ||
                    !RecompLibrary.SamePath(DirectTarget(game), current) ||
                    RecompLibrary.SamePath(link.LastExecutable, current)) continue;
                links[game.Key] = link with { LastExecutable = current };
                changed = true;
            }
            var unmatched = games.Where(game => game.IsShortcut && game.UserDirectory == user && !links.ContainsKey(game.Key))
                .GroupBy(RecompLibrary.ResolvedLaunchTarget, StringComparer.OrdinalIgnoreCase).Where(group => group.Key is not null)
                .ToDictionary(group => group.Key!, group => group.ToArray(), StringComparer.OrdinalIgnoreCase);
            // An executable claimed by exactly one project is strong evidence even when the titles differ.
            foreach (var owners in projects.Where(project => project.RecordedExecutable is not null)
                .GroupBy(project => project.RecordedExecutable!, StringComparer.OrdinalIgnoreCase))
            {
                if (owners.Count() != 1 || !unmatched.TryGetValue(owners.Key, out var candidates)) continue;
                var project = owners.First();
                foreach (var game in candidates)
                    changed |= links.TryAdd(game.Key, new(project.Id,
                        RecompLibrary.SamePath(DirectTarget(game), project.Executable) ? project.Executable : null));
            }
            if (changed) Save(file, links);
            return links;
        }
    }

    internal static void Set(string runtime, Game game, RecompGame project)
    {
        if (game.UserDirectory is not { } user) return;
        lock (Gate)
        {
            var file = FileFor(runtime, user);
            var links = Read(file);
            var current = DirectTarget(game);
            links[game.Key] = new(project.Id, RecompLibrary.SamePath(current, project.Executable)
                ? current : links.TryGetValue(game.Key, out var old) &&
                    old.ProjectId.Equals(project.Id, StringComparison.OrdinalIgnoreCase) ? old.LastExecutable : null);
            Save(file, links);
        }
    }

    internal static void Repaired(string runtime, Game game, string projectId, string replacement)
    {
        if (game.UserDirectory is not { } user) return;
        lock (Gate)
        {
            var file = FileFor(runtime, user);
            var links = Read(file);
            if (links.GetValueOrDefault(game.Key) is { } current &&
                !current.ProjectId.Equals(projectId, StringComparison.OrdinalIgnoreCase)) return;
            links[game.Key] = new(projectId, replacement);
            Save(file, links);
        }
    }

    internal static string? DirectTarget(Game game)
    {
        var value = game.Executable?.Trim();
        var target = value is not null && Path.IsPathFullyQualified(value) && value.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? value : ShortcutArguments.ExecutableTokens(value).FirstOrDefault();
        return target is not null && Path.IsPathFullyQualified(target) && Path.GetExtension(target).Equals(".exe",
            StringComparison.OrdinalIgnoreCase) ? target : null;
    }

    internal static bool NeedsRepair(Game game, RecompProjectLink? link) =>
        DirectTarget(game) is { } target && RecompLibrary.SamePath(target, link?.LastExecutable) && !File.Exists(target);

    internal static Game Retarget(Game game, string oldTarget, string replacement)
    {
        var command = game.Executable!.Trim();
        var suffixStart = command[0] == '"' ? command.IndexOf('"', 1) + 1 : oldTarget.Length;
        var executable = "\"" + replacement + "\"" + command[suffixStart..];
        return game with { Executable = executable, StartDirectory = RetargetDirectory(game.StartDirectory ?? "", oldTarget, replacement) };
    }

    internal static string RetargetDirectory(string oldDirectory, string oldTarget, string replacement)
    {
        var working = oldDirectory.Trim().Trim('"');
        return working.Length == 0 ||
            RecompLibrary.SamePath(Path.TrimEndingDirectorySeparator(working), Path.GetDirectoryName(oldTarget)) ||
            !Directory.Exists(working) ? Path.GetDirectoryName(replacement)! : oldDirectory;
    }

    private static string FileFor(string runtime, string user) =>
        Path.Combine(runtime, $"recomp-project-links-{Path.GetFileName(user)}.json");

    private static Dictionary<string, RecompProjectLink> Read(string path) => File.Exists(path)
        ? JsonSerializer.Deserialize<Dictionary<string, RecompProjectLink>>(File.ReadAllText(path)) ?? []
        : [];

    private static void Save(string path, Dictionary<string, RecompProjectLink> links)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path + ".pending", JsonSerializer.Serialize(links));
        File.Move(path + ".pending", path, overwrite: true);
    }
}
