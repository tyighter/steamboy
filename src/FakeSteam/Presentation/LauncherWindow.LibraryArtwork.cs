using System.Security.Cryptography;
using System.Windows;
using FakeSteam.Steam;
using FakeSteam.Windows;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private enum ArtworkSyncOutcome { Updated, Current, Unavailable, Failed }

    private void SyncLibraryArtworkClicked(object sender, RoutedEventArgs e) => OpenLibraryArtworkSync();

    private void OpenLibraryArtworkSync()
    {
        if (busy || closing.IsCancellationRequested || theme is not { } artwork) return;
        var snapshot = library;
        var signedIn = uint.TryParse(Path.GetFileName(snapshot.UserDirectory), out var account);
        var games = signedIn ? AllGames().Where(game => SteamArtworkAccount(game) == account).ToArray() : [];
        var sheet = new ControllerSheet(this, "Sync artwork to Steam", ThemeIndex);
        var finished = false;
        CancellationTokenSource? run = null;
        sheet.SetRows(games.Length == 0 ? ["Close"] : ["Cancel", "Sync library artwork"]);
        sheet.Status.Text = !signedIn ? "Open Steam and sign in before syncing artwork."
            : games.Length == 0 ? "There are no games to sync for this Steam account."
            : $"Copy SteamBoy artwork for {games.Length} games to Steam. This can replace images in your Steam library.";
        sheet.HandleNavigation = action =>
        {
            if (action != PadAction.Exit || run is null) return false;
            run.Cancel();
            sheet.Status.Text = "Stopping artwork sync…";
            return true;
        };
        sheet.Chosen += async index =>
        {
            if (finished || index == 0 || games.Length == 0) { sheet.Close(); return; }
            using var request = CancellationTokenSource.CreateLinkedTokenSource(closing.Token, sheet.Lifetime.Token);
            run = request;
            sheet.Working = true;
            sheet.PromptButtons["B"].Content = "Stop sync";
            sheet.SetRows(["Syncing artwork…"]);
            sheet.Status.Text = "Checking Steam…";
            var progress = new Progress<string>(text =>
            {
                if (!finished && !request.IsCancellationRequested) sheet.Status.Text = text;
            });
            try
            {
                var results = await Task.Run(() => SyncLibraryArtwork(snapshot, account, artwork, games, progress, request.Token));
                if (!sheet.Lifetime.IsCancellationRequested)
                    sheet.Status.Text = $"{(request.IsCancellationRequested ? "Stopped" : "Sync complete")}. " +
                        $"{results.Count(item => item == ArtworkSyncOutcome.Updated)} updated, " +
                        $"{results.Count(item => item == ArtworkSyncOutcome.Current)} unchanged, " +
                        $"{results.Count(item => item == ArtworkSyncOutcome.Unavailable)} without source art, " +
                        $"{results.Count(item => item == ArtworkSyncOutcome.Failed)} failed.";
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested)
            {
                if (!sheet.Lifetime.IsCancellationRequested) sheet.Status.Text = "Sync stopped before any changes.";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                log.Write($"Library artwork sync: {ex.Message}");
                if (!sheet.Lifetime.IsCancellationRequested) sheet.Status.Text = ex.Message;
            }
            finally
            {
                run = null;
                finished = true;
                if (!sheet.Lifetime.IsCancellationRequested)
                {
                    sheet.Working = false;
                    sheet.PromptButtons["B"].Content = "Back";
                    sheet.SetRows(["Done"]);
                }
            }
        };
        sheet.ShowDialog();
        pad.Reset();
    }

    private async Task<List<ArtworkSyncOutcome>> SyncLibraryArtwork(SteamLibrary snapshot, uint account, ThemeAssets artwork,
        IReadOnlyList<Game> games, IProgress<string> progress, CancellationToken token)
    {
        var check = await SteamUiBridge.Evaluate(SteamManagementCommands.CanWriteArtwork(account), token);
        token.ThrowIfCancellationRequested();
        if (!SteamShortcutCommands.Succeeded(check))
            throw new IOException("Steam is unavailable for this account. Open Steam with the same account and try again.");

        var steam = new SteamPosters(settings, snapshot, log);
        var results = new List<ArtworkSyncOutcome>();
        for (var i = 0; i < games.Count && !token.IsCancellationRequested; i++)
        {
            var game = games[i];
            progress.Report($"Checking game {i + 1} of {games.Count} · {game.Name}");
            results.AddRange((await Task.WhenAll(steamArtworkSlots.Select(slot => SyncLibraryArtworkSlot(artwork, steam, game, slot, token))))
                .OfType<ArtworkSyncOutcome>());
        }
        return results;
    }

    private async Task<ArtworkSyncOutcome?> SyncLibraryArtworkSlot(ThemeAssets artwork, SteamPosters steam, Game game,
        SteamArtworkSlot slot, CancellationToken token)
    {
        var revision = manualArtworkRevisions.GetValueOrDefault((game.Key, slot));
        try
        {
            token.ThrowIfCancellationRequested();
            var source = artwork.SteamArtForExport(game, slot) ?? FindMatchedArtwork(game, slot, requestMissing: false);
            var live = steam.FindInSteam(game, slot);
            if (source is null) return live is null ? ArtworkSyncOutcome.Unavailable : ArtworkSyncOutcome.Current;
            if (SameArtwork(source, live)) return ArtworkSyncOutcome.Current;

            var format = SteamArtworkFormat(source);
            if (format is null || (slot == SteamArtworkSlot.Icon && format != "png"))
            {
                var image = ThemeAssets.Image(source, 0, maxDimension: slot == SteamArtworkSlot.Icon ? 256 : 1800)
                    ?? throw new IOException("The saved image could not be opened.");
                source = await CacheSteamArtwork(EncodeArtwork(image), "png", token);
                if (SameArtwork(source, live)) return ArtworkSyncOutcome.Current;
            }
            if (!await WriteSteamArtwork(game, slot, source, token,
                () => manualArtworkRevisions.GetValueOrDefault((game.Key, slot)) == revision, refresh: false,
                replace: steam.FindCustomInSteam(game, slot)))
                return ArtworkSyncOutcome.Current;
            return ArtworkSyncOutcome.Updated;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or
            NotSupportedException or FormatException or System.Runtime.InteropServices.ExternalException)
        {
            log.Write($"Library artwork sync ({game.Key}, {slot}): {ex.Message}");
            return ArtworkSyncOutcome.Failed;
        }
    }

    private static bool SameArtwork(string source, string? live)
    {
        if (live is null) return false;
        if (string.Equals(source, live, StringComparison.OrdinalIgnoreCase)) return true;
        if (new FileInfo(source).Length != new FileInfo(live).Length) return false;
        using var saved = File.Open(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var current = File.Open(live, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return SHA256.HashData(saved).AsSpan().SequenceEqual(SHA256.HashData(current));
    }
}
