using System.Diagnostics;
using System.Windows;
using FakeSteam.Steam;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private enum HideGameAction { Hide, RemoveShortcut, UninstallSteam, OpenEpic }

    private async Task ManageGameVisibility(Game game)
    {
        var choices = new List<(ManagementItem Tile, HideGameAction Action)>
        {
            (new("Hide from SteamBoy", "hide"), HideGameAction.Hide)
        };
        var running = GameActionLabel == "Resume";
        if (game.IsShortcut)
        {
            if (game.UserDirectory is not null || library.UserDirectory is not null)
                choices.Add((new("Hide and delete Steam shortcut", "uninstall"), HideGameAction.RemoveShortcut));
            if (!running && game.EpicInstallDirectory is not null)
                choices.Add((new("Hide and open Epic Games Launcher to uninstall", "uninstall"), HideGameAction.OpenEpic));
        }
        else if (!running && SteamInstallation.Read(game, library.Libraries) is { } state &&
            (state.Installed || state.Installing))
            choices.Add((new("Hide and uninstall from Steam", "uninstall"), HideGameAction.UninstallSteam));

        var index = ChooseManagementTile(this, $"Hide {game.Name}", choices.Select(choice => choice.Tile).ToArray(),
            "Restore visibility later under Settings → Library → Hidden games.");
        if (index < 0) return;
        var action = choices[index].Action;

        if (action == HideGameAction.RemoveShortcut && !ConfirmShortcutDeletion(game)) return;

        try
        {
            libraryVisibility.Hide(game);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Write($"Could not hide {game.Key}: {ex.Message}");
            DetailStatus.Text = "SteamBoy could not save the hidden game.";
            return;
        }

        CloseDetails();
        string? error = null;
        if (action == HideGameAction.RemoveShortcut)
        {
            var accountDirectory = game.UserDirectory ?? library.UserDirectory;
            if (!uint.TryParse(Path.GetFileName(accountDirectory), out var account) ||
                !SteamShortcutCommands.Succeeded(await SteamUiBridge.Evaluate(
                    SteamShortcutCommands.Remove(account, game.ArtworkId), closing.Token)))
                error = "The game is hidden in SteamBoy. Steam could not delete the shortcut.";
        }

        await Refresh();
        if (closing.IsCancellationRequested) return;
        if (error is not null)
            MessageBox.Show(this, error, "Hide game", MessageBoxButton.OK, MessageBoxImage.Information);
        else if (action == HideGameAction.UninstallSteam)
            await UninstallFromSteam(game);
        else if (action == HideGameAction.OpenEpic)
        {
            try
            {
                using var launcher = Process.Start(new ProcessStartInfo("com.epicgames.launcher://store/library")
                    { UseShellExecute = true });
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                log.Write($"Could not open Epic Games Launcher: {ex.Message}");
                MessageBox.Show(this, "The game is hidden in SteamBoy. Epic Games Launcher could not open.",
                    "Hide game", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
    }

    private bool ConfirmShortcutDeletion(Game game)
    {
        var sheet = new ControllerSheet(this, "Delete Steam shortcut?", ThemeIndex);
        sheet.PromptButtons["LB"].Visibility = sheet.PromptButtons["RB"].Visibility = Visibility.Collapsed;
        sheet.SetRows(["Cancel", "Delete shortcut and hide game"]);
        sheet.Status.Text = $"Delete the Steam shortcut for {game.Name}? Game files and Windows shortcuts stay on disk.";
        var confirmed = false;
        sheet.Chosen += index => { confirmed = index == 1; sheet.Close(); };
        sheet.ShowDialog();
        pad.Reset();
        return confirmed;
    }

    private void HiddenGamesClicked(object sender, RoutedEventArgs e) => OpenHiddenGames();

    private void OpenHiddenGames()
    {
        var sheet = new ControllerSheet(this, "Hidden games", ThemeIndex, search: true);
        foreach (var key in new[] { "Y", "View", "Menu", "LB", "RB" })
        {
            sheet.PromptButtons[key].ClearValue(VisibilityProperty);
            sheet.PromptButtons[key].Visibility = Visibility.Collapsed;
        }
        sheet.PromptButtons["A"].Content = "Restore";
        HiddenGame[] shown = [];
        void Paint()
        {
            var saved = libraryVisibility.Entries;
            shown = saved.Where(game => LibrarySearch.Matches(game.Name, sheet.Query.Text))
                .OrderBy(game => game.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
            sheet.SetRows(saved.Count == 0 ? [] : new[] { "Restore all" }.Concat(shown.Select(game => game.Name)));
            sheet.Status.Text = saved.Count == 0 ? "No hidden games." :
                "Select a game to restore it. Deleted shortcuts and uninstalled games may need to be added again.";
        }

        Paint();
        if (shown.Length > 0) sheet.Rows.SelectedIndex = 1;
        sheet.RefreshOnQueryChange(Paint);
        sheet.Chosen += async index =>
        {
            if (sheet.Working || libraryVisibility.Entries.Count == 0 || index < 0) return;
            var game = index == 0 ? null : shown.ElementAtOrDefault(index - 1);
            if (index != 0 && game is null) return;
            try
            {
                libraryVisibility.Restore(game);
                sheet.Working = true;
                sheet.ShowActivity(true);
                await Refresh();
                if (!sheet.Lifetime.IsCancellationRequested) Paint();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.Write($"Could not restore hidden games: {ex.Message}");
                sheet.Status.Text = "SteamBoy could not save the visibility changes.";
            }
            finally
            {
                sheet.Working = false;
                sheet.ShowActivity(false);
            }
        };
        sheet.ShowDialog();
        pad.Reset();
    }
}
