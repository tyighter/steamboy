using System.Windows;
using System.Windows.Threading;
using Slot = FakeSteam.Presentation.HorizonAvatarProfiles.Slot;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private readonly DispatcherTimer avatarSyncTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(30) };
    private readonly SemaphoreSlim avatarExchange = new(1, 1);
    private readonly HashSet<Guid> pendingAvatarShares = [];
    private readonly Dictionary<Guid, string> avatarHashes = [];
    private bool sharingOpen;

    private void StartAvatarSync()
    {
        avatarSyncTimer.Tick += (_, _) =>
        {
            if (!sharingOpen && !avatarEditorOpen && !avatarModsExporting && avatarExchange.CurrentCount != 0 &&
                (pendingAvatarShares.Count > 0 || AvatarProfiles.PendingRemovals.Length > 0 || AvatarProfiles.Slots.Any(s => s.ReadOnly)))
                _ = SyncAvatars();
        };
        try
        {
            if (!File.Exists(Path.Combine(settings.BaseDirectory, HorizonAvatarProfiles.IndexFile)) ||
                AvatarProfiles.SyncFolder is null) return;
            avatarSyncTimer.Start();
            _ = SyncAvatars(publishAll: true);
        }
        catch (Exception ex) when (IsAvatarFileError(ex)) { log.Write($"Avatar sharing: {ex.Message}"); }
    }

    private void QueueAvatarShare(Slot slot)
    {
        if (slot.ReadOnly || AvatarProfiles.SyncFolder is null) return;
        pendingAvatarShares.Add(slot.Id);
        _ = SyncAvatars();
    }

    private void AvatarLinksChanged()
    {
        horizonAvatarLoaded = false;
        RefreshAdventurePlayer();
        if (startupComplete) Render(false);
        if (avatarModsVisible) _ = ReadAvatarModOutfits();
    }

    private async Task<AvatarSync.Result?> SyncAvatars(bool discover = false, bool publishAll = false)
    {
        var profiles = AvatarProfiles;
        if (profiles.SyncFolder is not { } folder) return null;
        var token = closing.Token;
        await avatarExchange.WaitAsync();
        try
        {
            if (token.IsCancellationRequested || profiles.SyncFolder != folder) return null;
            var slots = profiles.Slots.ToArray();
            var publish = new HashSet<Guid>(pendingAvatarShares);
            if (publishAll) publish.UnionWith(slots.Where(s => !s.ReadOnly).Select(s => s.Id));
            pendingAvatarShares.Clear();
            var hashes = new Dictionary<Guid, string>(avatarHashes);
            var removals = profiles.PendingRemovals;
            var result = await Task.Run(() => AvatarSync.Exchange(folder, profiles, slots, publish, hashes, discover, token, removals), token);
            if (token.IsCancellationRequested || profiles.SyncFolder != folder) return null;
            profiles.CompleteRemovals(result.Removed);
            pendingAvatarShares.UnionWith(result.Retry);
            var refresh = false;
            foreach (var offer in result.Offers)
            {
                if (profiles.Linked(offer.Id) is not { } slot || !slots.Contains(slot) || avatarModsExporting) continue;
                try
                {
                    if (offer.Update is not null)
                    {
                        profiles.Link(offer.Id, slot.Position, offer.Update);
                        refresh |= profiles.Main == slot;
                    }
                    avatarHashes[offer.Id] = offer.Hash;
                }
                catch (Exception ex) when (IsAvatarFileError(ex)) { result.Errors.Add(ex.Message); }
            }
            if (refresh) AvatarLinksChanged();
            foreach (var error in result.Errors) log.Write($"Avatar sharing: {error}");
            AvatarSharingStatus.Text = profiles.PendingRemovals.Length > 0 ? "Shared file deletion pending. SteamBoy will retry."
                : result.Errors.Count == 0 ? folder : "Some avatars unavailable. Open to review.";
            return result;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return null; }
        catch (Exception ex) when (AvatarSync.FileError(ex))
        {
            log.Write($"Avatar sharing: {ex.Message}");
            AvatarSharingStatus.Text = "Sync failed. Open to retry.";
            return null;
        }
        finally { avatarExchange.Release(); }
    }

    private void AvatarSharingClicked(object sender, RoutedEventArgs e) => OpenAvatarSharing();

    private void OpenAvatarSharing()
    {
        try
        {
            sharingOpen = true;
            ShowAvatarSharing(AvatarProfiles);
        }
        catch (Exception ex) when (IsAvatarFileError(ex))
        {
            log.Write($"Avatar sharing: {ex.Message}");
            AvatarSharingStatus.Text = "Could not open avatar profiles.";
        }
        finally { sharingOpen = false; pad.Reset(); }
    }

    private void ShowAvatarSharing(HorizonAvatarProfiles profiles)
    {
        var sheet = new ControllerSheet(this, "Avatar sharing", ThemeIndex);
        var actions = new List<Func<Task>>();
        var offers = new List<AvatarSync.Offer>();
        var notice = "";
        sheet.Loaded += async (_, _) => await Run(() => Scan(false));
        sheet.Chosen += async i => await Run(actions[i]);
        avatarSyncTimer.Tick += CheckFolder;
        try { sheet.ShowDialog(); }
        finally { avatarSyncTimer.Tick -= CheckFolder; }

        async void CheckFolder(object? sender, EventArgs e)
        {
            if (!sheet.Working && sheet.IsActive && profiles.SyncFolder is not null)
                await Run(() => Scan(false));
        }

        async Task Run(Func<Task> action)
        {
            sheet.Working = true;
            sheet.ShowActivity(true);
            try { await action(); }
            catch (Exception ex) when (AvatarSync.FileError(ex))
            {
                log.Write($"Avatar sharing: {ex.Message}");
                notice = "Could not update sharing. Check the folder and try again.";
            }
            finally
            {
                sheet.Working = false;
                sheet.ShowActivity(false);
                if (!sheet.Lifetime.IsCancellationRequested) Draw();
            }
        }

        async Task Scan(bool publish)
        {
            sheet.Status.Text = "Checking the shared folder…";
            var result = await SyncAvatars(discover: true, publishAll: publish);
            offers = result?.Offers ?? [];
            notice = profiles.SyncFolder is null ? "" : result is null ? "Sync failed. Try again."
                : profiles.PendingRemovals.Length > 0 ? "Shared file deletion pending. SteamBoy will retry."
                : result.Retry.Count > 0 ? "Could not write all avatars. SteamBoy will retry."
                : result.Errors.Count > 0 ? "Some files are unavailable or invalid. Last good copies are kept."
                : offers.Count == 0 ? "No avatars from other PCs yet." : "Select an avatar to turn sync on, move it, or turn sync off.";
        }

        void Draw()
        {
            actions.Clear();
            var labels = new List<string>();
            void Add(string label, Func<Task> action) { labels.Add(label); actions.Add(action); }
            var folder = profiles.SyncFolder;
            Add(folder is null ? "Choose shared folder" : "Change shared folder", ChooseFolder);
            if (folder is not null)
            {
                Add("Sync now", () => Scan(true));
                foreach (var link in profiles.Slots.Where(s => s.ReadOnly))
                {
                    var id = link.SharedId!.Value;
                    if (offers.All(o => o.Id != id))
                    {
                        var name = link.DefaultName;
                        try { name = ProfileName(link, profiles.Read(link)); }
                        catch (Exception ex) when (IsAvatarFileError(ex)) { log.Write(ex.Message); }
                        offers.Add(new(id, name + " (offline)", "", null));
                    }
                }
                foreach (var offer in offers.OrderBy(o => o.Name).ThenBy(o => o.Id))
                {
                    var state = profiles.Linked(offer.Id) is { } linked ? $"On  ·  Slot {linked.Position + 1}" : "Off";
                    var label = offers.Count(o => o.Name == offer.Name) > 1 ? $"{offer.Name} ({offer.Id.ToString("N")[..6]})" : offer.Name;
                    Add($"{state}     {label}", () => Configure(offer));
                }
                Add("Disconnect folder", async () =>
                {
                    if (ChooseToolAction(sheet, "Stop sharing and free all synced slots?", ["Cancel", "Disconnect"]) == 1)
                        await ChangeFolder(null);
                });
            }
            sheet.SetRows(labels);
            sheet.Status.Text = folder is null
                ? "Choose the same shared or cloud-synced folder on both PCs. All saved local avatars will be shared. Imported avatars are read-only."
                : folder + Environment.NewLine + notice;
        }

        async Task ChooseFolder()
        {
            var picker = new Microsoft.Win32.OpenFolderDialog { Title = "Choose a shared avatar folder" };
            if (picker.ShowDialog(sheet) != true) return;
            var path = picker.FolderName;
            if (!string.Equals(path, profiles.SyncFolder, StringComparison.OrdinalIgnoreCase) &&
                ChooseToolAction(sheet, "Share all local avatars here?", ["Cancel", profiles.SyncFolder is null
                    ? "Share avatars" : "Free synced slots and switch folders"]) != 1) return;
            await ChangeFolder(path);
        }

        async Task ChangeFolder(string? path)
        {
            var oldMain = profiles.Main;
            profiles.SetSyncFolder(path);
            avatarHashes.Clear();
            pendingAvatarShares.Clear();
            avatarSyncTimer.IsEnabled = path is not null;
            AvatarSharingStatus.Text = path ?? "Off";
            if (oldMain != profiles.Main) AvatarLinksChanged();
            await Scan(true);
        }

        async Task Configure(AvatarSync.Offer offer)
        {
            var link = profiles.Linked(offer.Id);
            var positions = Enumerable.Range(0, HorizonAvatarProfiles.Capacity).Where(profiles.Available).ToList();
            var choices = positions.Select(i => $"{(link is null ? "Sync to" : "Move to")} slot {i + 1}").ToList();
            if (link is not null) choices.Insert(0, $"Turn off sync and free slot {link.Position + 1}");
            if (choices.Count == 0) { notice = "All eight slots are in use. Free a slot first."; return; }
            var selected = ChooseToolAction(sheet, offer.Name, choices);
            if (selected < 0) return;
            var oldMain = profiles.Main;
            if (link is not null && selected == 0)
            {
                profiles.Unlink(offer.Id);
                avatarHashes.Remove(offer.Id);
                if (offer.Hash == "") offers.Remove(offer);
            }
            else
            {
                var position = positions[selected - (link is null ? 0 : 1)];
                if (link is not null) profiles.Link(offer.Id, position, null);
                else
                {
                    var folder = profiles.SyncFolder!;
                    var current = await Task.Run(() => AvatarSync.Read(folder, offer.Id, true));
                    if (sheet.Lifetime.IsCancellationRequested || profiles.SyncFolder != folder) return;
                    profiles.Link(offer.Id, position, current.Update);
                    avatarHashes[offer.Id] = current.Hash;
                }
            }
            if (profiles.Main != oldMain) AvatarLinksChanged();
            notice = profiles.Linked(offer.Id) is { } active
                ? $"Syncing to slot {active.Position + 1} (read-only)." : "Sync off. The shared file is unchanged.";
        }
    }
}
