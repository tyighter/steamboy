using System.ComponentModel;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using FakeSteam.Windows;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private Task<ReleaseUpdate?>? releaseCheck;
    private ReleaseUpdate? availableUpdate;
    private string? updateCheckError;

    private async Task<ReleaseUpdate?> CheckForSteamBoyUpdate()
    {
        updateCheckError = null;
        try
        {
            SetAvailableUpdate(await ReleaseUpdates.CheckAsync(closing.Token));
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or OperationCanceledException or InvalidOperationException or KeyNotFoundException)
        {
            if (!closing.IsCancellationRequested)
            {
                log.Write($"SteamBoy release check failed: {ex}");
                SetAvailableUpdate(null);
                updateCheckError = "Could not check for updates. Try again or visit GitHub Releases.";
                if (ex is InvalidDataException)
                    updateCheckError = ex.Message;
            }
        }
        return availableUpdate;
    }

    private void SetAvailableUpdate(ReleaseUpdate? update)
    {
        availableUpdate = update;
        UpdateRecoveryButton.ToolTip = HomeUpdateFlag.ToolTip = DesktopLibrary.UpdateFlag.ToolTip =
            update is null ? null : $"SteamBoy {update.Version} available";
        SettingsUpdateText.Text = update is null ? "" : $"Update available\nSteamBoy {update.Version}";
        SettingsUpdateFlag.Visibility = update is null ? Visibility.Collapsed : Visibility.Visible;
        DesktopLibrary.UpdateFlag.Visibility = SettingsUpdateFlag.Visibility;
        UpdateHomeFlag();
        if (update is null && settingsRailAction == SettingsRailAction.Update)
        {
            settingsRailAction = SettingsRailAction.Quit;
            if (settingsOpen) Render();
        }
    }

    private void UpdateHomeFlag()
    {
        HomeUpdateLayer.Visibility = availableUpdate is not null && !desktopMode && !settingsOpen && !detailsOpen
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OpenSteamBoyUpdates()
    {
        CancelHover();
        StopGalleryMovie();
        var sheet = new ControllerSheet(this, $"SteamBoy {ReleaseUpdates.InstalledVersion.ToString(3)} / Updates", ThemeIndex);
        var actions = new List<Func<Task>>();
        CancellationTokenSource? download = null;
        void Paint()
        {
            var rows = new List<string>();
            actions.Clear();
            if (availableUpdate is { } update)
            {
                rows.Add($"Download and install SteamBoy {update.Version}");
                actions.Add(() => Install(update));
            }
            rows.Add("Check for updates");
            actions.Add(async () =>
            {
                sheet.Status.Text = "Checking GitHub for updates…";
                await (releaseCheck is { IsCompleted: false } pending ? pending : releaseCheck = CheckForSteamBoyUpdate());
                if (!sheet.Lifetime.IsCancellationRequested)
                    Paint();
            });
            rows.Add("Restore previous version");
            actions.Add(() =>
            {
                sheet.Working = false;
                OpenUpdateRecovery(sheet);
                return Task.CompletedTask;
            });
            sheet.SetRows(rows);
            sheet.Status.Text = releaseCheck is { IsCompleted: false } ? "Checking GitHub for updates…" :
                updateCheckError ?? (availableUpdate is null ? "No newer release found." : "SteamBoy will restart after installing the update.");
        }

        async Task Install(ReleaseUpdate update)
        {
            if (ChooseToolAction(sheet, $"Install SteamBoy {update.Version} and restart?", ["Cancel", "Install and restart"]) != 1)
                return;

            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(sheet.Lifetime.Token);
            download = cancellation;
            sheet.Status.Text = "Downloading and verifying the update… B or Escape to cancel.";
            try
            {
                await ReleaseUpdates.StartInstallAsync(update, AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar),
                    Environment.GetCommandLineArgs() is [_, "--config", var config] ? Path.GetFullPath(config) : App.DefaultConfig(Environment.ProcessPath!),
                    cancellation.Token);
                sheet.Working = false;
                sheet.Close();
                QuitCompletely();
            }
            catch (Exception ex) when (ex is IOException or HttpRequestException or UnauthorizedAccessException or Win32Exception or BadImageFormatException or OperationCanceledException)
            {
                if (sheet.Lifetime.IsCancellationRequested)
                    return;
                if (ex is OperationCanceledException && cancellation.IsCancellationRequested)
                {
                    sheet.Status.Text = "Update canceled.";
                    return;
                }
                log.Write($"SteamBoy update could not start: {ex}");
                sheet.Status.Text = ex is OperationCanceledException ? "The update download timed out." : $"Could not install the update. {ex.Message}";
            }
            finally { download = null; }
        }

        sheet.Chosen += async index =>
        {
            if (sheet.Working || index < 0 || index >= actions.Count)
                return;
            sheet.Working = true;
            sheet.ShowActivity(true);
            try { await actions[index](); }
            finally
            {
                sheet.Working = false;
                sheet.ShowActivity(false);
            }
        };
        sheet.Closing += (_, args) =>
        {
            args.Cancel = sheet.Working;
            if (args.Cancel)
                download?.Cancel();
        };
        sheet.Loaded += async (_, _) =>
        {
            await (releaseCheck ??= CheckForSteamBoyUpdate());
            if (!sheet.Lifetime.IsCancellationRequested && !sheet.Working)
                Paint();
        };
        Paint();
        sheet.ShowDialog();
        pad.Reset();
        if (detailsOpen) ResumeDetailTrailer(); else UpdateSelectionPreview();
    }
}
