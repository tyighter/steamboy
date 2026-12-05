using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using FakeSteam.Steam;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private Border NoSteamLogosRow = null!, ConsoleNamesRow = null!, FirstRunSetupRow = null!, EpicGamesRow = null!;
    private CheckBox noSteamLogosCheck = null!;
    private bool setupOpen;

    private void CreateSetupRows()
    {
        noSteamLogosCheck = new CheckBox
        {
            Content = "No Steam logos on console covers",
            FontSize = 18,
            IsChecked = ConsolePreferences.Load(settings, null).NoSteamLogos
        };
        noSteamLogosCheck.Click += async (_, _) => await SaveLogoPreference();
        NoSteamLogosRow = new Border { Child = noSteamLogosCheck, BorderThickness = new Thickness(2) };
        ConsoleNamesRow = new Border { Child = consoleNamesPanel };
        FirstRunSetupRow = SetupAction("Steam and artwork setup", "Open", OpenFirstRunSetup);
        EpicGamesRow = SetupAction("Installed Epic games", "Browse", OpenEpicGames);
    }

    private static Border SetupAction(string label, string action, Action run)
    {
        var button = new Button { Content = action, MinWidth = 105 };
        button.Click += (_, _) => run();
        var header = new DockPanel();
        DockPanel.SetDock(button, Dock.Right);
        header.Children.Add(button);
        header.Children.Add(new TextBlock { Text = label, FontSize = 18, VerticalAlignment = VerticalAlignment.Center });
        return new Border { Child = header, BorderThickness = new Thickness(2) };
    }

    private async Task SaveLogoPreference()
    {
        if (!noSteamLogosCheck.IsEnabled) return;
        var enabled = noSteamLogosCheck.IsChecked == true;
        noSteamLogosCheck.IsEnabled = false;
        try
        {
            await Task.Run(() => ConsolePreferences.SaveLogos(settings, enabled), closing.Token);
            if (closing.IsCancellationRequested) return;
            if (theme is { } assets) assets.NoSteamLogos = enabled;
            RefreshCollectionArtwork();
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            noSteamLogosCheck.IsChecked = ConsolePreferences.Load(settings, null).NoSteamLogos;
            MessageBox.Show(this, ex.Message, "Could not save console artwork preference");
        }
        finally { noSteamLogosCheck.IsEnabled = true; }
    }

    internal void OpenFirstRunSetup()
    {
        if (setupOpen) return;
        setupOpen = true;
        var sheet = new ControllerSheet(this, "Set up SteamBoy", ThemeIndex);
        void Paint()
        {
            string keyStatus;
            try { keyStatus = SteamGridDb.ReadKey(settings) is { Length: > 0 } ? "configured" : "optional"; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
            { keyStatus = "replace key"; }
            sheet.SetRows([
                library.UserDirectory is not null ? "Steam account detected · Refresh library" : "Sign in to desktop Steam · Refresh library",
                "SteamGridDB API key · " + keyStatus,
                ShortcutFolder is null ? "Shortcut import folder · optional" : "Shortcut import folder · configured",
                "Finish setup"
            ]);
            sheet.Status.Text = "Steam supplies your games, collections, and cached artwork. SteamGridDB adds an optional artwork browser.";
        }
        sheet.Chosen += async index =>
        {
            if (index == 3) { sheet.Close(); return; }
            if (index == 0)
            {
                sheet.Working = true;
                try { await RefreshLibrary(true); }
                finally { sheet.Working = false; }
            }
            else if (index == 1) SteamGridDbPicker.PromptForKey(sheet, settings, ThemeIndex);
            else ChooseShortcutFolder(owner: sheet);
            if (!sheet.Lifetime.IsCancellationRequested) Paint();
        };
        try { Paint(); sheet.ShowDialog(); }
        finally { setupOpen = false; pad.Reset(); }
    }
}
