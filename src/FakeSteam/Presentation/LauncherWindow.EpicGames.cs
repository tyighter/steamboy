using System.Windows;
using FakeSteam.Steam;
using FakeSteam.Windows;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private bool epicBrowserOpen;

    private void OpenEpicGames()
    {
        if (epicBrowserOpen || closing.IsCancellationRequested) return;
        epicBrowserOpen = true;
        var sheet = new ControllerSheet(this, "Epic Games", ThemeIndex, search: true);
        sheet.PromptButtons["Y"].Visibility = Visibility.Collapsed;
        sheet.PromptButtons["View"].Visibility = Visibility.Collapsed;
        sheet.PromptButtons["Menu"].Content = "Rescan";
        var installed = Array.Empty<EpicGame>();
        var visible = Array.Empty<(EpicGame Game, bool InCollection, bool HasShortcut)>();
        var message = "";
        var token = sheet.Lifetime.Token;

        void Paint()
        {
            var games = AllGames().Where(game => game.IsShortcut).ToArray();
            var preferences = ConsolePreferences.Load(settings, library.UserDirectory);
            var roles = theme?.Roles ?? new CollectionRoles(settings);
            var members = library.Collections.Where(collection => preferences.Platform(collection, roles) == EpicLibrary.Key)
                .SelectMany(collection => collection.Games).Select(game => game.Key).ToHashSet();
            visible = installed.Where(game => !libraryVisibility.IsHidden(game) && LibrarySearch.Matches(game.Name, sheet.Query.Text)).Select(game =>
            {
                var matches = games.Where(game.Matches).ToArray();
                return (game, matches.Any(match => members.Contains(match.Key)), matches.Length > 0);
            }).ToArray();
            sheet.SetRows(visible.Select(row => row.Game.Name + (row.InCollection ? "  ·  In SteamBoy"
                : row.HasShortcut ? "  ·  Add to Epic collection" : "  ·  Import to Steam")));
            sheet.Status.Text = message.Length != 0 ? message : installed.Length == 0
                ? "No complete game installs found in Epic Games Launcher."
                : $"{installed.Length} installed in Epic. Select a game to import it.";
        }

        async Task Scan()
        {
            if (sheet.Working) return;
            sheet.Working = true;
            sheet.ShowActivity(true);
            sheet.Status.Text = "Reading Epic Games Launcher installs.";
            try { installed = await Task.Run(() => EpicLibrary.Read(EpicLibrary.ManifestDirectory, log), token); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            finally { sheet.Working = false; sheet.ShowActivity(false); }
            if (!token.IsCancellationRequested) Paint();
        }

        sheet.RefreshOnQueryChange(() => { if (!sheet.Working) Paint(); });
        sheet.HandleNavigation = action =>
        {
            if (action is not (PadAction.Search or PadAction.Refresh)) return false;
            message = "";
            _ = Scan();
            return true;
        };
        sheet.Loaded += (_, _) => _ = Scan();
        sheet.Chosen += async index =>
        {
            if (shortcutWork || visible.ElementAtOrDefault(index) is not { Game: { } selected, InCollection: false }) return;
            if (ShortcutFolder is null) ChooseShortcutFolder(scan: false, owner: sheet);
            if (ShortcutFolder is not { } root) return;

            sheet.Working = true;
            sheet.ShowActivity(true);
            sheet.Status.Text = $"Importing {selected.Name}.";
            try
            {
                await RunShortcutImport(async importToken =>
                {
                    var result = await ShortcutImport.AddEpic(selected, root, importToken);
                    message = result.Failed == 0 ? $"{selected.Name} is in SteamBoy. Artwork sync runs in the background."
                        : result.Message;
                    return result;
                });
            }
            finally { sheet.Working = false; sheet.ShowActivity(false); }
            if (!token.IsCancellationRequested) Paint();
        };
        try { sheet.ShowDialog(); }
        finally { epicBrowserOpen = false; pad.Reset(); }
    }
}
