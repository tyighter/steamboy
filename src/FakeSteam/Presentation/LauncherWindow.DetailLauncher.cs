using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using FakeSteam.Steam;
using FakeSteam.Windows;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private sealed record DetailLauncherAction(string Name, string? UpdateStatus, Action Open, string? RecompProject = null,
        bool CanRepair = false, bool NeedsUpdate = true);

    private DetailLauncherAction? detailLauncher;
    private CancellationTokenSource? detailLauncherRequest;
    private bool returningFromGameLauncher;
    private bool openingGameLauncher;

    private static void OpenLauncherUri(string link)
    {
        using var process = Process.Start(new ProcessStartInfo(link) { UseShellExecute = true });
    }

    private async Task OpenGameLauncher(string name, Action open, TextBlock status)
    {
        if (openingGameLauncher || closing.IsCancellationRequested) return;
        openingGameLauncher = true;
        var previousState = WindowState;
        returningFromGameLauncher = detailsOpen && ReferenceEquals(status, DetailStatus);
        WindowState = WindowState.Minimized;
        try { await Task.Run(open, closing.Token); }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            returningFromGameLauncher = false;
            returningToRecompProject = null;
            WindowState = previousState;
            log.Write($"Could not open {name}: {ex.Message}");
            status.Text = $"Could not open {name}. Check that it is installed.";
        }
        finally { openingGameLauncher = false; }
    }

    private void ClearDetailLauncher()
    {
        detailLauncherRequest?.Cancel();
        detailLauncherRequest = null;
        detailLauncher = null;
        returningFromGameLauncher = false;
        DetailLauncherPrompt.Visibility = DetailLauncherUpdate.Visibility = Visibility.Collapsed;
    }

    private void ShowDetailLauncher(DetailLauncherAction action)
    {
        detailLauncher = action;
        DetailLauncherPrompt.Content = action.UpdateStatus is not null && action.NeedsUpdate
            ? $"Update in {action.Name}" : $"Open in {action.Name}";
        DetailLauncherPrompt.Visibility = Visibility.Visible;
        DetailLauncherUpdate.Text = action.UpdateStatus;
        DetailLauncherUpdate.Visibility = action.UpdateStatus is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ShowSteamDetailLauncher(Game game, SteamInstallation installation) =>
        ShowDetailLauncher(new("Steam", installation.UpdateAvailable ? "Steam update available" : null,
            () => steam.OpenGamePage(game)));

    private async Task LoadDetailLauncher(Game game)
    {
        ClearDetailLauncher();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
        detailLauncherRequest = request;
        var token = request.Token;
        var libraries = library.Libraries;
        var games = game.IsShortcut ? AllGames() : [];
        var user = library.UserDirectory;
        try
        {
            if (!game.IsShortcut)
            {
                var installation = await Task.Run(() => SteamInstallation.Read(game, libraries), token);
                if (IsCurrent()) ShowSteamDetailLauncher(game, installation);
                return;
            }

            var result = await Task.Run(() =>
            {
                if (EpicLibrary.Read(EpicLibrary.ManifestDirectory, log).FirstOrDefault(candidate => candidate.Matches(game)) is { } epic)
                {
                    var update = EpicLibrary.HasUpdate(epic, EpicLibrary.LogDirectory);
                    return new DetailLauncherAction("Epic Games Launcher", update ? "Epic update available" : null,
                        () => OpenLauncherUri(update ? epic.UpdateUri : epic.LibraryUri));
                }

                var projects = RecompLibrary.ReadWithUpdates(RecompLibrary.DataDirectory);
                var links = RecompProjectLinks.Snapshot(settings.BaseDirectory, user, projects, games);
                var recomp = RecompLibrary.FindLinkedProject(projects, game, games, links);
                if (recomp is { PageLink: { } link })
                {
                    var notices = new List<string>();
                    if (recomp.UpdateTag is { } tag) notices.Add($"Recomp update available · {tag}");
                    if (!recomp.SetupComplete) notices.Add("Recomp Launcher reports setup pending");
                    var canRepair = RecompProjectLinks.DirectTarget(game) is { } target && !File.Exists(target);
                    if (canRepair) notices.Add("Shortcut needs repair · Manage game");
                    return new DetailLauncherAction("Recomp Launcher", notices.Count == 0 ? null : string.Join(" · ", notices),
                        () => OpenLauncherUri(link), recomp.Id, canRepair, NeedsUpdate: recomp.UpdateTag is not null);
                }
                return null;
            }, token);
            if (IsCurrent() && result is not null) ShowDetailLauncher(result);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException)
        {
            log.Write($"Could not read game launcher details ({game.Key}): {ex.Message}");
        }
        finally
        {
            if (ReferenceEquals(detailLauncherRequest, request)) detailLauncherRequest = null;
        }

        bool IsCurrent() => !token.IsCancellationRequested && detailsOpen && detailGame?.Key == game.Key;
    }

    private Task OpenDetailLauncher() => detailLauncher is { } action
        ? OpenGameLauncher(action.Name, action.Open, DetailStatus) : Task.CompletedTask;

    private async void DetailLauncherClicked(object sender, RoutedEventArgs e) => await OpenDetailLauncher();

    private async Task ChooseRecompProject(Game game)
    {
        try
        {
            var projects = await Task.Run(() => RecompLibrary.Read(RecompLibrary.DataDirectory)
                .Where(project => project.PageLink is not null)
                .OrderBy(project => project.ProjectName, StringComparer.CurrentCultureIgnoreCase).ToArray(), closing.Token);
            if (projects.Length == 0)
            {
                DetailStatus.Text = "No installed Recomp projects found.";
                return;
            }

            var sheet = new ControllerSheet(this, $"Link Recomp project / {game.Name}", ThemeIndex);
            sheet.SetRows(projects.Select(project => project.ProjectName == project.Name || project.ProjectName is null
                ? project.Name : $"{project.ProjectName} · {project.Name}"));
            var choice = Array.FindIndex(projects, project => project.Id == detailLauncher?.RecompProject);
            if (choice >= 0) sheet.Rows.SelectedIndex = choice;
            RecompGame? picked = null;
            sheet.Chosen += index => { picked = projects[index]; sheet.Close(); };
            sheet.ShowDialog();
            pad.Reset();
            if (picked is null) return;
            await Task.Run(() => RecompProjectLinks.Set(settings.BaseDirectory, game, picked), closing.Token);
            recompSnapshot = null;
            if (detailsOpen && detailGame?.Key == game.Key) await LoadDetailLauncher(game);
            DetailStatus.Text = $"Linked to {picked.ProjectName ?? picked.Name}.";
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            log.Write($"Could not link Recomp project ({game.Key}): {ex.Message}");
            DetailStatus.Text = "Could not save the Recomp project link.";
        }
    }

    private async Task ChooseRecompReplacement(Game game)
    {
        if (detailLauncher?.RecompProject is not { } projectId ||
            RecompProjectLinks.DirectTarget(game) is not { } oldTarget || File.Exists(oldTarget)) return;
        try
        {
            var token = closing.Token;
            var project = await Task.Run(() => RecompLibrary.Read(RecompLibrary.DataDirectory)
                .FirstOrDefault(project => project.Id == projectId), token);
            var picker = new ImageFilePicker(settings, log, pad, $"Choose the new executable for {game.Name}",
                FilePickerKind.GameShortcut, project?.PickerDirectory) { Owner = this, Topmost = true };
            if (picker.ShowDialog() != true || picker.ResultPath is not { } file) return;
            if (!Path.GetExtension(file).Equals(".exe", StringComparison.OrdinalIgnoreCase))
            {
                DetailStatus.Text = "Choose the game's executable.";
                return;
            }
            DetailStatus.Text = $"Repairing the shortcut for {game.Name}…";
            var repaired = await ShortcutImport.RepairRecompTarget(game, oldTarget, file, token);
            if (repaired is null)
            {
                DetailStatus.Text = "Steam could not repair this shortcut. Check that Steam is running.";
                return;
            }
            await Task.Run(() => RecompProjectLinks.Repaired(settings.BaseDirectory, game, projectId, file), token);
            await RefreshAfterRecompRepair(token);
            if (detailsOpen && detailGame?.Key == game.Key) await LoadDetailLauncher(repaired);
            DetailStatus.Text = "Steam shortcut repaired.";
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or
            InvalidOperationException or Win32Exception)
        {
            log.Write($"Could not repair Recomp shortcut ({game.Key}): {ex.Message}");
            DetailStatus.Text = "Could not repair the Recomp shortcut.";
        }
    }

    private async Task RefreshRecompAfterReturn(string projectId, Game? selected, bool showList)
    {
        var token = closing.Token;
        var status = showList ? RecompStatus : DetailStatus;
        try
        {
            var games = AllGames();
            var user = library.UserDirectory;
            var (project, links) = await Task.Run(() =>
            {
                var projects = RecompLibrary.Read(RecompLibrary.DataDirectory);
                return (projects.FirstOrDefault(project => project.Id == projectId),
                    RecompProjectLinks.Snapshot(settings.BaseDirectory, user, projects, games));
            }, token);
            var repaired = 0;
            if (project?.Executable is { } replacement)
            {
                foreach (var game in games)
                {
                    if (links.GetValueOrDefault(game.Key) is not { LastExecutable: { } oldTarget } link ||
                        link.ProjectId != project.Id || !RecompProjectLinks.NeedsRepair(game, link)) continue;
                    status.Text = $"Repairing the shortcut for {game.Name}…";
                    if (await ShortcutImport.RepairRecompTarget(game, oldTarget, replacement, token) is null) continue;
                    await Task.Run(() => RecompProjectLinks.Repaired(settings.BaseDirectory, game, link.ProjectId, replacement), token);
                    repaired++;
                }
            }
            if (repaired > 0) await RefreshAfterRecompRepair(token);
            var message = repaired == 0 ? "" : $"Repaired {repaired} Steam shortcut{(repaired == 1 ? "" : "s")}.";
            if (showList && settingsOpen && RecompGamesRow.Visibility == Visibility.Visible)
                await LoadRecompGames(RecompLibrary.DataDirectory, message);
            else if (selected is not null && detailsOpen && detailGame?.Key == selected.Key)
            {
                if (repaired > 0) DetailStatus.Text = message;
                await LoadDetailLauncher(detailGame);
                await RefreshPrimaryAction();
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or
            ArgumentException or InvalidOperationException or Win32Exception)
        {
            log.Write($"Could not refresh Recomp project {projectId}: {ex.Message}");
            status.Text = "Could not refresh the Recomp project. Open it again to retry.";
        }
    }

    private async Task RefreshAfterRecompRepair(CancellationToken token)
    {
        while (busy || libraryRefreshing) await Task.Delay(150, token);
        await RefreshLibrary(true);
    }
}
