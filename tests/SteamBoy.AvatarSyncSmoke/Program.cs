using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using FakeSteam;
using FakeSteam.Presentation;
using Microsoft.Web.WebView2.Wpf;
using Avatar = FakeSteam.Presentation.HorizonAvatarProfiles.Avatar;
using Profiles = FakeSteam.Presentation.HorizonAvatarProfiles;

internal static class Program
{
    private static void Check(bool condition, string description)
    {
        if (!condition) throw new Exception(description);
        Console.WriteLine("PASS " + description);
    }

    private static void Blocked(Action action, string description)
    {
        try { action(); }
        catch (IOException) { Check(true, description); return; }
        throw new Exception(description);
    }

    private static void Save(Profiles profiles, Avatar avatar) =>
        File.WriteAllBytes(Path.Combine(profiles.DirectoryFor(profiles.Main), Profiles.AvatarFile),
            JsonSerializer.SerializeToUtf8Bytes(avatar));

    private static AvatarSync.Result Exchange(Profiles profiles, bool publish = false, bool discover = true,
        Dictionary<Guid, string>? hashes = null) =>
        AvatarSync.Exchange(profiles.SyncFolder!, profiles, profiles.Slots.ToArray(),
            publish ? profiles.Slots.Select(s => s.Id).ToHashSet() : [], hashes ?? [], discover, default, profiles.PendingRemovals);

    [STAThread]
    private static void Main(string[] args)
    {
        var root = Directory.CreateTempSubdirectory("steamboy-sync-");
        try { Test(root.FullName, args); }
        finally { root.Delete(true); }
    }

    private static void Test(string root, string[] args)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, "Shared folder")).FullName;
        var a = new Profiles(Path.Combine(root, "a"));
        var bRoot = Path.Combine(root, "b");
        var b = new Profiles(bRoot);
        var avatar = args.FirstOrDefault(arg => !arg.StartsWith("--")) is { } path ? JsonSerializer.Deserialize<Avatar>(File.ReadAllBytes(path))!
            : new Avatar(File.ReadAllBytes("assets/Collection Covers/GBA.png"), Convert.ToBase64String(new byte[1000]));
        var source = a.Main.Id;
        Save(a, avatar with { Name = "One" });
        Save(b, new Avatar(avatar.Png, Name: "Two"));
        a.SetSyncFolder(folder);
        b.SetSyncFolder(folder);
        Check(Exchange(a, true).Offers.Count == 0, "local files are excluded");
        Check(Exchange(b, true).Offers.Single().Id == source, "two-way discovery");
        var other = Exchange(a).Offers.Single();
        var photo = AvatarSync.Read(folder, other.Id, true);
        a.Link(other.Id, 1, photo.Update);
        Check(a.Read(a.At(1)!) is { Manifest: null, Png.Length: > 0, Name: "Two" }, "static PNG fallback");
        var file = Directory.GetFiles(folder, $"{source:N}.*").Single();
        var first = File.ReadAllBytes(file);
        Check(first.Length < 200000 && Directory.GetFiles(folder).Length == 2, $"compact JSON only ({first.Length:N0} bytes)");
        var item = AvatarSync.Read(folder, source, true);
        Blocked(() => b.Link(source, 0, item.Update), "occupied slot protected");
        Blocked(() => b.Link(source, 8, item.Update), "ninth slot rejected");
        b.Link(source, 7, item.Update);
        b = new Profiles(bRoot);
        var slot = b.At(7)!;
        var restored = b.Read(slot)!;
        Check(slot.ReadOnly && b.SyncFolder == folder && restored.Manifest == avatar.Manifest &&
            restored.Name == "One" && restored.Png?.Length > 0 && (avatar.Portrait is null || restored.Portrait?.Length > 0),
            "restart retains exact 360sona manifest, previews and mapping");
        Blocked(() => b.ForEditing(7), "editor blocked");
        Blocked(() => b.Duplicate(slot), "duplicate blocked");
        Blocked(() => b.Remove(slot), "ordinary deletion blocked");
        Blocked(() => b.Register(slot), "normal save blocked");
        Exchange(b, true);
        Check(Directory.GetFiles(folder).Length == 2 && File.ReadAllBytes(file).SequenceEqual(first), "no re-sharing imported slots");
        b.SetMain(slot);
        b.Link(source, 3, null);
        Check(b.At(7) is null && b.Main.Position == 3 && b.Main.Id == slot.Id, "move keeps identity and Main");
        Save(a, avatar with { Name = "Renamed" });
        Exchange(a, true);
        var changed = Exchange(b, discover: false, hashes: new() { [source] = item.Hash }).Offers.Single();
        b.Link(source, 3, changed.Update);
        Check(b.Read(b.Main)!.Name == "Renamed", "polling follows changed file");
        Check(Exchange(b, discover: false, hashes: new() { [source] = changed.Hash }).Offers.Single().Update is null,
            "unchanged poll skips conversion");
        Check(Exchange(b, discover: false).Offers.Single().Update is null, "restart avoids rewriting unchanged import");
        File.WriteAllText(file, "{");
        Check(Exchange(b).Errors.Count == 1 && b.Read(b.Main)!.Name == "Renamed", "partial file retains last good copy");
        var invalid = System.Text.Json.Nodes.JsonNode.Parse(first)!;
        invalid["Manifest"] = "not a manifest";
        File.WriteAllText(file, invalid.ToJsonString());
        Check(Exchange(b).Errors.Count == 1 && b.Read(b.Main)!.Name == "Renamed", "invalid manifest rejected");
        File.WriteAllBytes(file, new byte[1024 * 1024 + 1]);
        Check(Exchange(b).Errors.Count == 1 && b.Read(b.Main)!.Name == "Renamed", "oversized share rejected");
        File.Delete(file);
        Check(Exchange(b).Errors.Count == 1 && b.Read(b.Main)!.Name == "Renamed", "missing file retains last good copy");
        b.Unlink(source);
        Check(b.At(3) is null && b.Main.Position == 0 && b.Read(b.Main)!.Name == "Two", "unlink restores local Main");
        Exchange(a, true);
        var blank = new Profiles(Path.Combine(root, "new"));
        blank.SetSyncFolder(folder);
        blank.Link(source, 0, item.Update);
        Check(blank.Main.ReadOnly && blank.Slots.Count == 1, "empty initial slot usable");
        blank.SetSyncFolder(null);
        Check(!blank.Main.ReadOnly && blank.SyncFolder is null && File.Exists(file), "disconnect leaves source intact");
        TestOfflineDeletion(root, avatar);
        if (args.Contains("--ui")) TestDialog(bRoot, source, args.Contains("--editor"));
    }

    private static void TestOfflineDeletion(string root, Avatar avatar)
    {
        var local = Path.Combine(root, "offline");
        var folder = Directory.CreateDirectory(Path.Combine(root, "sync")).FullName;
        var profiles = new Profiles(local);
        Save(profiles, avatar);
        profiles.SetSyncFolder(folder);
        var main = profiles.Main;
        profiles.Duplicate(main);
        var second = profiles.At(1)!;
        Exchange(profiles, true);
        var mainFile = Path.Combine(folder, $"{main.Id:N}.steamboy-avatar.json");
        var secondFile = Path.Combine(folder, $"{second.Id:N}.steamboy-avatar.json");
        var first = File.ReadAllBytes(mainFile);
        Directory.Move(folder, folder + "-offline");
        profiles.Remove(main);
        var failed = Exchange(profiles);
        Check(failed.Removed.Count == 0 && failed.Errors.Count > 0 && profiles.Main == second,
            "offline deletion promotes the other local avatar");
        profiles = new Profiles(local);
        Check(profiles.PendingRemovals.SequenceEqual([main.Id]), "pending removal survives restart");
        var other = Directory.CreateDirectory(Path.Combine(root, "other")).FullName;
        var unrelated = Path.Combine(other, Path.GetFileName(mainFile));
        File.WriteAllBytes(unrelated, first);
        profiles.SetSyncFolder(other);
        Check(Exchange(profiles).Removed.Count == 0 && File.Exists(unrelated), "pending deletion stays with its original folder");
        Directory.Move(folder + "-offline", folder);
        profiles.SetSyncFolder(folder);
        using (File.OpenRead(mainFile))
        {
            var locked = Exchange(profiles);
            Check(locked.Removed.Count == 0 && locked.Offers.Count == 0, "locked file retained for retry and excluded from discovery");
        }
        var retried = Exchange(profiles, true);
        profiles.CompleteRemovals(retried.Removed);
        Check(!File.Exists(mainFile) && File.Exists(secondFile) && new Profiles(local).PendingRemovals.Length == 0,
            "retry deletes only the original share and persists completion");
        profiles.Remove(second);
        File.Delete(secondFile);
        profiles.CompleteRemovals(Exchange(profiles).Removed);
        Check(profiles.PendingRemovals.Length == 0 && profiles.Available(0) && profiles.Read(profiles.Main) is null,
            "last deletion resets to an empty slot and handles an already missing share");
    }

    private static void TestDialog(string root, Guid source, bool editor)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
        var settings = Settings.Load(Path.Combine(root, "launcher.json")) with { Input = "keyboard", AnimateWallpaper = false };
        var window = new LauncherWindow(settings, new LauncherLog(Path.Combine(root, "test.log")))
            { ShowActivated = false, ShowInTaskbar = false, Width = 1280, Height = 720, Opacity = 0 };
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(LauncherWindow).GetField("initialized", flags)!.SetValue(window, true);
        typeof(LauncherWindow).GetField("ExitResident", flags)!.SetValue(window, true);
        window.Show();
        var profiles = (Profiles)typeof(LauncherWindow).GetProperty("AvatarProfiles", flags)!.GetValue(window)!;
        var current = profiles.Read(profiles.Main)!;
        var local = current with { Name = "Local save", Portrait = current.Png, CustomPortrait = true };
        var save = typeof(LauncherWindow).GetMethod("SaveHorizonAvatar", flags)!;
        var frame = new DispatcherFrame();
        var saveTask = (Task)save.Invoke(window, [profiles.Main, local, CancellationToken.None])!;
        var wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        var timeout = DateTime.UtcNow.AddSeconds(15);
        wait.Tick += (_, _) =>
        {
            if (saveTask.IsFaulted || DateTime.UtcNow > timeout || saveTask.IsCompleted &&
                AvatarSync.Read(profiles.SyncFolder!, profiles.Main.Id, false).Name == local.Name)
                frame.Continue = false;
        };
        wait.Start();
        Dispatcher.PushFrame(frame);
        wait.Stop();
        saveTask.GetAwaiter().GetResult();
        Check(AvatarSync.Read(profiles.SyncFolder!, profiles.Main.Id, false).Name == local.Name, "actual launcher save updates shared JSON");
        var saved = new Profiles(root);
        Check(saved.Read(saved.Main) is { CustomPortrait: true } photo && photo.Portrait!.SequenceEqual(local.Portrait!),
            "custom portrait persists in the face thumbnail field");
        var toggle = typeof(LauncherWindow).GetMethod("SetAvatarPortrait", flags)!;
        object? DisplayPhoto() => typeof(LauncherWindow).GetProperty("ProfilePortrait", flags)!.GetValue(window);
        Check(DisplayPhoto() is null, "profile override defaults off");
        toggle.Invoke(window, [true]);
        Check(DisplayPhoto() is System.Windows.Media.Imaging.BitmapSource &&
            File.ReadAllText(Path.Combine(root, "avatar-profile-picture.json")) == "true", "local display toggle uses Main");
        toggle.Invoke(window, [false]);
        Check(DisplayPhoto() is null && saved.Read(saved.Main)!.CustomPortrait, "turning off keeps the slot portrait");
        var step = 0;
        Exception? error = null;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        var deadline = DateTime.UtcNow.AddSeconds(15);
        timer.Tick += (_, _) =>
        {
            var sheet = app.Windows.OfType<ControllerSheet>().LastOrDefault(s => s.IsVisible);
            try
            {
                if (DateTime.UtcNow > deadline) throw new TimeoutException($"Dialog step {step}");
                if (sheet is null || sheet.Working || sheet.Rows.Items.Count == 0) return;
                var labels = sheet.Rows.Items.Cast<string>().ToList();
                var row = step switch
                {
                    0 => labels.FindIndex(x => x.Contains("Off") && x.Contains("Renamed")),
                    1 => labels.FindIndex(x => x.Contains("Sync to slot 8")),
                    2 => labels.FindIndex(x => x.Contains("Slot 8") && x.Contains("Renamed")),
                    3 => labels.FindIndex(x => x.Contains("Turn off sync")),
                    _ => -1
                };
                if (step == 4) { timer.Stop(); sheet.Close(); return; }
                if (step == 2)
                {
                    var shared = profiles.At(7)!;
                    Blocked(() => ((Task)save.Invoke(window, [shared, local, CancellationToken.None])!).GetAwaiter().GetResult(),
                        "actual launcher save cannot overwrite import");
                }
                if (row < 0) throw new Exception(string.Join(", ", labels));
                step++;
                // Allow the next tick to drive the nested slot chooser.
                sheet.Dispatcher.BeginInvoke(() => sheet.ChooseRow(row));
            }
            catch (Exception ex)
            {
                error = ex;
                foreach (var modal in app.Windows.OfType<ControllerSheet>().Reverse().ToList()) modal.Close();
                timer.Stop();
            }
        };
        timer.Start();
        typeof(LauncherWindow).GetMethod("OpenAvatarSharing", flags)!.Invoke(window, null);
        if (error is not null) throw error;
        Check(step == 4 && new Profiles(root).Linked(source) is null, "settings dialog discovers, assigns, and unlinks");
        if (editor)
        {
            try { TestEditorDelete(window, profiles, source); }
            catch
            {
                var log = Path.Combine(root, "test.log");
                if (File.Exists(log)) Console.Error.WriteLine(File.ReadAllText(log));
                throw;
            }
        }
        window.Close();
        app.Shutdown();
    }

    private static void TestEditorDelete(LauncherWindow window, Profiles profiles, Guid other)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var original = profiles.Main;
        var file = Path.Combine(profiles.SyncFolder!, $"{original.Id:N}.steamboy-avatar.json");
        var deadline = DateTime.UtcNow.AddSeconds(40);
        var step = 0;
        string? lastState = null;
        Exception? failure = null;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += async (_, _) =>
        {
            var editor = window.OwnedWindows.OfType<HorizonAvatarEditor>().FirstOrDefault();
            if (editor is null) return;
            try
            {
                if (DateTime.UtcNow > deadline) throw new TimeoutException($"Delete editor step {step}");
                if (step is 0 or 2)
                {
                    var panel = ((Grid)editor.Content).Children.OfType<StackPanel>().First();
                    var fallback = panel.Children.OfType<Button>().FirstOrDefault(b =>
                        b.IsVisible && b.Content.ToString()!.Contains("Delete avatar"));
                    if (fallback is not null)
                    {
                        if (step == 0) Console.WriteLine("Using editor's local controls because the preview is unavailable.");
                        step++;
                        _ = fallback.Dispatcher.BeginInvoke(() => fallback.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
                        return;
                    }
                    var browser = (WebView2CompositionControl)typeof(HorizonAvatarEditor).GetField("browser", flags)!.GetValue(editor)!;
                    if (browser.CoreWebView2 is not { } web) return;
                    timer.Stop();
                    var status = await web.ExecuteScriptAsync("""
                        (() => {
                            const button = document.getElementById('delete-profile');
                            if (!button || button.hidden || button.disabled || !button.getClientRects().length)
                                return [document.readyState, button?.hidden, button?.disabled, document.getElementById('status')?.textContent];
                            button.focus();
                            window.steamboyPad('select');
                            return true;
                        })()
                        """).WaitAsync(TimeSpan.FromSeconds(5));
                    if (status == "true") step++;
                    else if (status != lastState) Console.WriteLine($"Waiting for editor {lastState = status}");
                    timer.Start();
                }
                else if (editor.OwnedWindows.OfType<ControllerSheet>().FirstOrDefault() is { } confirm)
                {
                    if (step == 1)
                        Check(confirm.Rows.SelectedIndex == 0 && confirm.Rows.Items[1].ToString()!.Contains("shared file"),
                            "editor confirmation defaults to Cancel and states shared file impact");
                    else Check(profiles.Main == original && File.Exists(file), "cancel preserves profile and JSON");
                    confirm.ChooseRow(step++ == 1 ? 0 : 1);
                }
            }
            catch (Exception ex) { failure = ex; timer.Stop(); editor.Close(); }
        };
        timer.Start();
        var deleted = (bool)typeof(LauncherWindow).GetMethod("EditHorizonAvatar", flags)!
            .Invoke(window, [window, false, original, null])!;
        timer.Stop();
        if (failure is not null) throw failure;
        var frame = new DispatcherFrame();
        var finish = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        var until = DateTime.UtcNow.AddSeconds(5);
        finish.Tick += (_, _) =>
        {
            if (DateTime.UtcNow > until || (profiles.PendingRemovals.Length == 0 && !File.Exists(file)))
                frame.Continue = false;
        };
        finish.Start();
        Dispatcher.PushFrame(frame);
        finish.Stop();
        Check(step == 4 && deleted && profiles.Available(0) && !File.Exists(file) && profiles.PendingRemovals.Length == 0 &&
            File.Exists(Path.Combine(profiles.SyncFolder!, $"{other:N}.steamboy-avatar.json")),
            "editor closes and removes only the confirmed avatar and its JSON");
    }
}
