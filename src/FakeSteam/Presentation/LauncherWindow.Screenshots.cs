using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using FakeSteam.Windows;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private sealed record ScreenshotPreferences(int IntervalMinutes = 5, bool DeleteUnused = true);
    private sealed record ScreenshotBatch(Game Game, string[] Files, TaskCompletionSource Finished)
    {
        public HashSet<string> Selected { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private ScreenshotPreferences screenshotPreferences;
    private string? screenshotterGame;
    private ScreenshotBatch? screenshotReview;
    private int screenshotIndex;
    private bool savingScreenshots;
    private string ScreenshotPreferencesPath => Path.Combine(settings.BaseDirectory, "screenshot-preferences.json");

    private ScreenshotPreferences LoadScreenshotPreferences()
    {
        try
        {
            if (File.Exists(ScreenshotPreferencesPath) &&
                JsonSerializer.Deserialize<ScreenshotPreferences>(File.ReadAllText(ScreenshotPreferencesPath)) is { } saved)
                return saved with { IntervalMinutes = Math.Clamp(saved.IntervalMinutes, 1, 60) };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { log.Write($"Could not read screenshot preferences: {ex.Message}"); }
        return new();
    }

    private void SetScreenshotPreferences(ScreenshotPreferences next)
    {
        if (next == screenshotPreferences) return;
        try
        {
            Directory.CreateDirectory(settings.BaseDirectory);
            var temporary = ScreenshotPreferencesPath + ".pending";
            File.WriteAllText(temporary, JsonSerializer.Serialize(next));
            File.Move(temporary, ScreenshotPreferencesPath, overwrite: true);
            screenshotPreferences = next;
            Render();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Write($"Could not save screenshot preferences: {ex.Message}");
            Status.Text = "Screenshot settings could not be saved.";
        }
    }

    private void ChangeScreenshotInterval(int step) => SetScreenshotPreferences(screenshotPreferences with {
        IntervalMinutes = Math.Clamp(screenshotPreferences.IntervalMinutes + step, 1, 60)
    });

    private void ToggleScreenshotCleanup() => SetScreenshotPreferences(screenshotPreferences with {
        DeleteUnused = !screenshotPreferences.DeleteUnused
    });

    private void FewerScreenshotMinutes(object sender, RoutedEventArgs e) => ChangeScreenshotInterval(-1);
    private void MoreScreenshotMinutes(object sender, RoutedEventArgs e) => ChangeScreenshotInterval(1);
    private void ToggleScreenshotCleanupClicked(object sender, RoutedEventArgs e) => ToggleScreenshotCleanup();
    private void ScreenshotterClicked(object sender, RoutedEventArgs e) => Execute(PadAction.Details);

    private void ToggleScreenshotter()
    {
        if (Selected is not { } game) return;
        var enabled = screenshotterGame != game.Key;
        SetScreenshotterGame(enabled ? game.Key : null);
        var interval = screenshotPreferences.IntervalMinutes;
        DetailStatus.Text = enabled ? $"Screenshotter armed for the next play session. One shot every {interval} min." :
            "Screenshotter off.";
    }

    private void SetScreenshotterGame(string? gameKey)
    {
        screenshotterGame = gameKey;
        UpdateScreenshotterPrompt();
    }

    private void UpdateScreenshotterPrompt()
    {
        var active = screenshotterGame is not null && Selected?.Key == screenshotterGame;
        ScreenshotterPrompt.Content = active ? "Screenshotter ON" : "Screenshotter";
        ScreenshotterPrompt.Foreground = switchEnabled && !desktopMode && !switchDark
            ? active ? Brushes.DarkGreen : DetailBackPrompt.Foreground
            : active ? Brushes.LightGreen : Brushes.White;
    }

    private GameScreenshots NewScreenshotSession(Game game)
    {
        var path = Path.Combine(settings.BaseDirectory, "screenshot-captures", game.ArtworkId.ToString(),
            $"{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}");
        return new(path, TimeSpan.FromMinutes(screenshotPreferences.IntervalMinutes), log);
    }

    private Task ReviewScreenshots(Game game, string[] files)
    {
        var complete = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        screenshotReview = new(game, files, complete);
        screenshotIndex = 0;
        ScreenshotReviewGame.Text = game.Name;
        ScreenshotReview.Visibility = Visibility.Visible;
        DetailsPanel.IsEnabled = HomeLayout.IsEnabled = false;
        ScreenshotReviewStatus.Text = screenshotPreferences.DeleteUnused
            ? "Unselected screenshots will be deleted." : "Unselected screenshots will stay in the capture folder.";
        UpdateScreenshotReview();
        ScreenshotReview.Focus();
        return complete.Task;
    }

    private void NavigateScreenshotReview(PadAction action)
    {
        if (savingScreenshots) return;
        switch (action)
        {
            case PadAction.Previous: StepScreenshot(-1); break;
            case PadAction.Next: StepScreenshot(1); break;
            case PadAction.Play: ToggleScreenshotSelection(); break;
            case PadAction.X: _ = FinishScreenshotReview(skip: false); break;
            case PadAction.Exit when screenshotReview?.Selected.Count == 0: _ = FinishScreenshotReview(skip: true); break;
        }
    }

    private void StepScreenshot(int step)
    {
        if (savingScreenshots || screenshotReview is not { } review) return;
        screenshotIndex = Math.Clamp(screenshotIndex + step, 0, review.Files.Length - 1);
        UpdateScreenshotReview();
    }

    private void ToggleScreenshotSelection()
    {
        if (savingScreenshots || screenshotReview is not { } review) return;
        var file = review.Files[screenshotIndex];
        if (!review.Selected.Add(file)) review.Selected.Remove(file);
        UpdateScreenshotReview(loadImage: false);
    }

    private void UpdateScreenshotReview(bool loadImage = true)
    {
        if (screenshotReview is not { } review) return;
        var file = review.Files[screenshotIndex];
        var selected = review.Selected.Contains(file);
        if (loadImage) ScreenshotPreview.Source = ThemeAssets.Image(file, 0, 1920);
        ScreenshotCount.Text = $"{screenshotIndex + 1} / {review.Files.Length}    ·    {review.Selected.Count} selected";
        ScreenshotSelectPrompt.Content = selected ? "Deselect" : "Select";
        ScreenshotSkipPrompt.IsEnabled = review.Selected.Count == 0;
        ScreenshotPreviewFrame.BorderBrush = selected ? Brushes.LightGreen : Brushes.White;
    }

    private async Task FinishScreenshotReview(bool skip)
    {
        if (savingScreenshots || screenshotReview is not { } review || skip && review.Selected.Count > 0) return;
        savingScreenshots = true;
        var policy = screenshotPreferences.DeleteUnused;
        try
        {
            await Task.Run(() => GameScreenshots.CompleteReview(review.Files, review.Selected,
                gameMedia.LocalMediaDirectory(review.Game), policy));
            CloseScreenshotReview();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Write($"Could not finish screenshot review: {ex.Message}");
            if (!closing.IsCancellationRequested) ScreenshotReviewStatus.Text = "Some files could not be saved or removed. Try Done again.";
        }
        finally { savingScreenshots = false; }
    }

    private void CloseScreenshotReview()
    {
        if (screenshotReview is not { } review) return;
        screenshotReview = null;
        ScreenshotReview.Visibility = Visibility.Collapsed;
        ScreenshotPreview.Source = null;
        DetailsPanel.IsEnabled = HomeLayout.IsEnabled = true;
        RestoreDetailsInput();
        review.Finished.TrySetResult();
    }

    private void PreviousScreenshotClicked(object sender, RoutedEventArgs e) => StepScreenshot(-1);
    private void NextScreenshotClicked(object sender, RoutedEventArgs e) => StepScreenshot(1);
    private void SelectScreenshotClicked(object sender, RoutedEventArgs e) => ToggleScreenshotSelection();
    private void FinishScreenshotsClicked(object sender, RoutedEventArgs e) => _ = FinishScreenshotReview(skip: false);
    private void SkipScreenshotsClicked(object sender, RoutedEventArgs e) => _ = FinishScreenshotReview(skip: true);
}
