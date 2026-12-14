using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using FakeSteam.Steam;
using FakeSteam.Windows;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private SwitchCoverMode switchCoverMode = SwitchCoverMode.UnselectedSquares;
    private bool cancelSwitchCoverMode;
    private readonly HashSet<string> pendingSquareArtwork = [];
    private readonly Dictionary<string, long> squareArtworkRetries = [];
    private SteamLibrary? scannedSquareArtworkLibrary;
    private Task? squareArtworkScan;
    private long squareArtworkNextScan;
    private string SwitchCoverModePath => Path.Combine(settings.BaseDirectory, "switch-covers.json");

    private void LoadSwitchCoverMode()
    {
        try
        {
            if (File.Exists(SwitchCoverModePath))
            {
                var mode = JsonSerializer.Deserialize<SwitchCoverMode>(File.ReadAllText(SwitchCoverModePath));
                if (Enum.IsDefined(mode)) switchCoverMode = mode;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            log.Write($"Could not load Switch cover layout: {ex.Message}");
        }
        SwitchCoverPicker.SelectedIndex = (int)switchCoverMode;
    }

    private void SwitchCoverPickerOpened(object sender, EventArgs e)
    {
        cancelSwitchCoverMode = false;
        settingsRow = SettingsRow.SwitchCovers;
        settingsRailFocused = false;
    }

    private void SwitchCoverPickerClosed(object sender, EventArgs e)
    {
        if (!cancelSwitchCoverMode) ApplySwitchCoverMode();
        SwitchCoverPicker.SelectedIndex = (int)switchCoverMode;
        cancelSwitchCoverMode = false;
    }

    private void SwitchCoverPickerChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!cancelSwitchCoverMode && !SwitchCoverPicker.IsDropDownOpen && settingsOpen) ApplySwitchCoverMode();
    }

    private void ApplySwitchCoverMode()
    {
        var mode = (SwitchCoverMode)SwitchCoverPicker.SelectedIndex;
        if (!settingsOpen || !switchEnabled || !Enum.IsDefined(mode) || switchCoverMode == mode) return;
        try
        {
            Directory.CreateDirectory(settings.BaseDirectory);
            File.WriteAllText(SwitchCoverModePath + ".pending", JsonSerializer.Serialize(mode));
            File.Move(SwitchCoverModePath + ".pending", SwitchCoverModePath, overwrite: true);
            switchCoverMode = mode;
            Render();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Write($"Could not save Switch cover layout: {ex.Message}");
            Status.Text = "Cover layout could not be saved.";
            SwitchCoverPicker.SelectedIndex = (int)switchCoverMode;
        }
    }

    private void NavigateSwitchCoverPicker(PadAction action)
    {
        if (action is PadAction.Previous or PadAction.Next or PadAction.Up or PadAction.Down)
        {
            var step = action is PadAction.Previous or PadAction.Up ? -1 : 1;
            SwitchCoverPicker.SelectedIndex = Math.Clamp(SwitchCoverPicker.SelectedIndex + step, 0, SwitchCoverPicker.Items.Count - 1);
        }
        else if (action is PadAction.Play or PadAction.Exit or PadAction.Settings)
        {
            cancelSwitchCoverMode = action != PadAction.Play;
            if (action == PadAction.Play) ApplySwitchCoverMode();
            SwitchCoverPicker.IsDropDownOpen = false;
        }
    }

    private void QueueSquareArtwork(Game[] games)
    {
        if (!startupComplete || busy || settingsOpen || detailsOpen || !CanScanSquareArtwork ||
            !SteamGridDb.HasKey(settings)) return;

        foreach (var game in games)
            _ = RequestSquareArtwork(game);
        if (squareArtworkScan is { IsCompleted: false } ||
            ReferenceEquals(library, scannedSquareArtworkLibrary) && Environment.TickCount64 < squareArtworkNextScan) return;
        scannedSquareArtworkLibrary = library;
        squareArtworkNextScan = Environment.TickCount64 + RetryDelay;
        var snapshot = library;
        squareArtworkScan = Dispatcher.InvokeAsync(() => ScanMissingSquareArtwork(snapshot, closing.Token),
            DispatcherPriority.Background).Task.Unwrap();
    }

    private static readonly long RetryDelay = (long)TimeSpan.FromMinutes(15).TotalMilliseconds;
    private bool CanScanSquareArtwork =>
        !desktopMode && !closing.IsCancellationRequested &&
        (bladesEnabled || switchEnabled && switchCoverMode != SwitchCoverMode.NoSquares);

    private async Task ScanMissingSquareArtwork(SteamLibrary snapshot, CancellationToken token)
    {
        try
        {
            var missing = await Task.Run(() => snapshot.Games.Concat(snapshot.Recent)
                .Concat(snapshot.Collections.SelectMany(collection => collection.Games))
                .DistinctBy(game => game.Key)
                .Where(game => !File.Exists(ThemeAssets.SquareArtworkPath(settings, game)))
                .ToArray(), token);
            foreach (var game in missing)
            {
                while (busy && CanScanSquareArtwork) await Task.Delay(500, token);
                if (!CanScanSquareArtwork) { scannedSquareArtworkLibrary = null; break; }
                await RequestSquareArtwork(game);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private Task RequestSquareArtwork(Game game)
    {
        if (squareArtworkRetries.GetValueOrDefault(game.Key) > Environment.TickCount64 ||
            File.Exists(ThemeAssets.SquareArtworkPath(settings, game)) ||
            !pendingSquareArtwork.Add(game.Key)) return Task.CompletedTask;
        var title = gameMedia.LaunchBox.Get(game)?.Title ?? game.Name;
        return Dispatcher.InvokeAsync(() => FetchSquareArtwork(game, title), DispatcherPriority.Background).Task.Unwrap();
    }

    private async Task FetchSquareArtwork(Game game, string title)
    {
        var token = closing.Token;
        try
        {
            await matchedArtDownloads.WaitAsync(token);
            try
            {
                var path = ThemeAssets.SquareArtworkPath(settings, game);
                if (!CanScanSquareArtwork || File.Exists(path)) return;

                squareArtworkRetries[game.Key] = Environment.TickCount64 + RetryDelay;
                var bytes = await Task.Run(() => FindFirstSteamGridArtwork(game, title, SteamArtworkSlot.Square, token), token);
                if (bytes is null || File.Exists(path)) return;
                // A manual image can win the race while the download is in progress.
                try { await WriteLocalArtwork(bytes, path, token, overwrite: false); }
                catch (IOException) when (File.Exists(path)) { return; }
                RefreshSquareArtwork(game);
            }
            finally { matchedArtDownloads.Release(); }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        { log.Write($"Could not fill square artwork for {game.Key}: {ex.Message}"); }
        finally { pendingSquareArtwork.Remove(game.Key); }
    }

    private async Task SaveSquareArtwork(Game game, byte[] png, CancellationToken token)
    {
        await WriteLocalArtwork(png, ThemeAssets.SquareArtworkPath(settings, game), token);
        await Dispatcher.InvokeAsync(() => RefreshSquareArtwork(game), DispatcherPriority.Background, token);
    }

    private void RefreshSquareArtwork(Game game)
    {
        SwitchView.RefreshSquareArtwork(game);
        BladesView.RefreshSquareArtwork(game);
    }
}
