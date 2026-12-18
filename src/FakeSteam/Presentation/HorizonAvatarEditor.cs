using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using FakeSteam.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace FakeSteam.Presentation;

internal sealed class HorizonAvatarEditor : Window
{
    internal const string Location = "https://steamboy-avatar.invalid/editor.html";
    private const string CreditUrl = "https://360sona.com/";
    // The public /games response has names and counts, but no Xbox title IDs for the banner art.
    private static readonly Lazy<JsonElement> CollectionTitles = new(() => ReadCatalog("Titles"));
    private static readonly Lazy<JsonElement> CollectionGroups = new(() => ReadCatalog("Groups"));
    private static JsonElement ReadCatalog(string name)
    {
        using var stream = typeof(HorizonAvatarEditor).Assembly.GetManifestResourceStream($"SteamBoy.AvatarCollection{name}.json")!;
        return JsonSerializer.Deserialize<JsonElement>(stream);
    }
    private const string PngPrefix = "data:image/png;base64,";
    private const string OutfitDesignations = "horizon-outfit-designations.json";
    private static readonly string[] OutfitSlots = HorizonAvatarProfiles.OutfitSlots.Select(slot => slot.Key).ToArray();
    internal sealed record OutfitDesignation(string? Id, string? Name, string[] Items);
    private const string AvatarModel = "horizon-avatar";
    private static Task pendingBrowserRelease = Task.CompletedTask;
    private readonly WebView2CompositionControl browser = new();
    private readonly CancellationTokenSource lifetime = new();
    private readonly DispatcherTimer input = new() { Interval = TimeSpan.FromMilliseconds(30) };
    private bool saving, closingEditor;
    internal HorizonAvatarProfiles.Slot? NextProfile { get; private set; }
    internal string? ExportError { get; private set; }

    internal HorizonAvatarEditor(Window owner, Settings settings, LauncherLog log, Gamepad pad,
        HorizonAvatarProfiles.Slot slot, string dataDirectory, HorizonAvatarProfiles.Avatar? avatar,
        Func<HorizonAvatarProfiles.Avatar, CancellationToken, Task> save, Action modelsSaved,
        Func<Window, bool, HorizonAvatarProfiles.Slot?> chooseProfile,
        bool openAccount = false, bool exportModel = false, string? outfitSlot = null, bool exportOnly = false,
        Func<Window, bool>? deleteProfile = null)
    {
        if (slot.ReadOnly && !exportOnly) throw new IOException("Shared avatars are read-only.");
        var canDelete = avatar is not null && !slot.ReadOnly && !exportOnly && deleteProfile is not null;
        Owner = owner;
        Title = "SteamBoy · Avatar editor";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Width = Math.Max(owner.ActualWidth, 400);
        Height = Math.Max(owner.ActualHeight, 300);
        Topmost = owner.Topmost;
        SourceInitialized += (_, _) =>
            Desktop.PlaceWindow(this, System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(owner).Handle).Bounds);
        const string ConnectError = "Could not reach 360sona. Check your connection and try again.";
        CancellationTokenSource? signIn = null;
        SonaAccount.AvatarSlot[] slots = [];
        string? keyboardField = null;
        Rect previewRegion = Rect.Empty;
        double dragX = 0, dragY = 0;
        bool dragging = false, turnPending = false;
        bool windowActionPending = false;
        var previousBrowserRelease = pendingBrowserRelease;
        CoreWebView2? editorWeb = null;
        var previewFailed = false;
        Background = new SolidColorBrush(Color.FromRgb(23, 32, 27));
        var root = new Grid();
        var keys = new OnScreenKeyboard();
        var keyboard = new Popup
        {
            Child = keys, AllowsTransparency = true, PlacementTarget = root, Placement = PlacementMode.Custom,
            CustomPopupPlacementCallback = (size, target, _) =>
                [new CustomPopupPlacement(new Point((target.Width - size.Width) / 2,
                    target.Height - size.Height - 16), PopupPrimaryAxis.None)]
        };
        var loading = new TextBlock
        {
            Foreground = Brushes.White, FontSize = 17, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(24), Text = "Connecting to the 360sona preview…"
        };
        var closePreview = new Button { Content = "Close", HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(24, 0, 24, 24), Padding = new Thickness(16, 6, 16, 6) };
        closePreview.Click += (_, _) => Close();
        var deletePreview = new Button { Content = "Delete avatar", HorizontalAlignment = HorizontalAlignment.Left,
            Visibility = Visibility.Collapsed, Margin = closePreview.Margin, Padding = closePreview.Padding };
        deletePreview.Click += (_, _) =>
        {
            if (!previewFailed || !canDelete || saving || closingEditor) return;
            try { if (deleteProfile!(this)) DialogResult = true; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                log.Write($"Avatar deletion: {ex.Message}");
                loading.Text = "SteamBoy could not delete the avatar. Try again.";
            }
        };
        browser.Visibility = Visibility.Hidden;
        root.Children.Add(new StackPanel { Children = { loading, closePreview, deletePreview } });
        root.Children.Add(browser);
        Content = root;
        keys.EditRequested = EditSearchField;
        keys.Accepted += () => CloseKeyboard(submit: true);
        keys.Dismissed += () => CloseKeyboard(submit: false);
        PreviewKeyDown += (_, args) =>
        {
            if (args.Key != Key.Escape || browser.Visibility == Visibility.Visible) return;
            args.Handled = true;
            Close();
        };
        if (settings.Input != "keyboard") input.Start();
        Loaded += async (_, _) =>
        {
            var token = lifetime.Token;
            try
            {
                await previousBrowserRelease.WaitAsync(token);
                await Dispatcher.Yield(DispatcherPriority.Background);
                token.ThrowIfCancellationRequested();
                var dataPath = Path.Combine(settings.BaseDirectory, "webview", "avatar-editor");
                var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: dataPath).WaitAsync(token);
                token.ThrowIfCancellationRequested();
                await browser.EnsureCoreWebView2Async(environment).WaitAsync(token);
                var web = editorWeb = browser.CoreWebView2;
                web.ProcessFailed += (_, args) =>
                {
                    if (args.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited or
                        CoreWebView2ProcessFailedKind.RenderProcessExited or CoreWebView2ProcessFailedKind.FrameRenderProcessExited
                        or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
                        PreviewUnavailable($"{args.ProcessFailedKind} ({args.Reason})");
                };
                web.Settings.AreDevToolsEnabled = false;
                web.Settings.AreDefaultContextMenusEnabled = false;
                web.Settings.AreBrowserAcceleratorKeysEnabled = false;
                web.Settings.IsStatusBarEnabled = false;
                web.NavigationStarting += (_, args) => args.Cancel = args.Uri != Location;
                web.NewWindowRequested += (_, args) =>
                {
                    args.Handled = true;
                    if (args.IsUserInitiated && args.Uri == CreditUrl)
                    {
                        try
                        {
                            var restore = OpenInBrowser(new Uri(args.Uri));
                            Activated += RestoreOnReturn;
                            Closed += RestoreOnReturn;
                            void RestoreOnReturn(object? sender, EventArgs e)
                            {
                                Activated -= RestoreOnReturn;
                                Closed -= RestoreOnReturn;
                                restore();
                            }
                        }
                        catch (Win32Exception ex) { log.Write($"360sona browser link: {ex.Message}"); }
                    }
                };
                web.AddWebResourceRequestedFilter(Location, CoreWebView2WebResourceContext.Document,
                    CoreWebView2WebResourceRequestSourceKinds.Document);
                var modelRuntime = SonaModelRuntime.PreparePlainModelExport(web, environment, log, token);
                web.WebResourceRequested += (_, args) =>
                {
                    if (args.Request.Uri != Location) return;
                    var stream = typeof(HorizonAvatarEditor).Assembly.GetManifestResourceStream("SteamBoy.HorizonAvatarEditor.html")!;
                    args.Response = environment.CreateWebResourceResponse(stream, 200, "OK", "Content-Type: text/html; charset=utf-8");
                };
                web.WebMessageReceived += async (_, args) =>
                {
                    if (args.Source != Location || token.IsCancellationRequested || closingEditor || previewFailed ||
                        saving || windowActionPending) return;
                    var changesWindow = false;
                    try
                    {
                        var json = args.WebMessageAsJson;
                        if (json.Length > SteamGridDb.MaxImageBytes * 2L) throw new IOException("The avatar preview is too large.");
                        using var message = json.Length > 65536
                            ? await Task.Run(() => JsonDocument.Parse(json), token)
                            : JsonDocument.Parse(json);
                        if (token.IsCancellationRequested || closingEditor || saving || windowActionPending) return;
                        var root = message.RootElement;
                        var action = root.GetProperty("action").GetString();
                        changesWindow = action is "select-profile" or "delete-profile" or "cancel" or "save" or "check-save";
                        if (changesWindow)
                        {
                            // Closing the host or opening a modal dialog must run after the WebView callback returns.
                            windowActionPending = true;
                            await Dispatcher.Yield(DispatcherPriority.Normal);
                            if (token.IsCancellationRequested || closingEditor) return;
                        }
                        switch (action)
                        {
                            case "ready":
                                var runtimePage = (await modelRuntime).Page;
                                var assignedOutfits = await ReadAssignedOutfits(dataDirectory, log, token);
                                if (!token.IsCancellationRequested)
                                    PostToEditor(JsonSerializer.Serialize(new
                                        {
                                            kind = "start", manifest = avatar?.Manifest, name = avatar?.Name, slot.DefaultName,
                                            photo = !exportOnly && avatar?.CustomPortrait == true ? avatar.Portrait : null,
                                            storageKey = slot.Legacy ? "" : slot.Id.ToString("N") + "-",
                                            collectionTitles = exportOnly ? (JsonElement?)null : CollectionTitles.Value,
                                            collectionGroups = exportOnly ? (JsonElement?)null : CollectionGroups.Value,
                                            openAccount, runtimePage, exportModel, assignedOutfits, outfitSlot, exportOnly, canDelete,
                                            keyboard = settings.Input == "keyboard" || PromptInput.GetKeyboard(owner)
                                        },
                                        JsonSerializerOptions.Web));
                                break;
                            case "preview-bounds":
                                previewRegion = new Rect(root.GetProperty("x").GetDouble(), root.GetProperty("y").GetDouble(),
                                    root.GetProperty("width").GetDouble(), root.GetProperty("height").GetDouble());
                                break;
                            case "search-keyboard" when keyboardField is null:
                                var field = root.GetProperty("field").GetString();
                                if (field is not ("query" or "collection-query" or "outfit-name" or "avatar-name")) break;
                                keyboardField = field;
                                keys.Width = Math.Min(850, Math.Max(1, ActualWidth - 32));
                                keys.MaxHeight = Math.Clamp(ActualHeight * .42, 115, 300);
                                keyboard.IsOpen = true;
                                break;
                            case "close-keyboard":
                                var saveAvatar = root.TryGetProperty("saveAvatar", out var submitSave) && submitSave.GetBoolean();
                                CloseKeyboard(submit: !saveAvatar, saveAvatar: saveAvatar);
                                break;
                            case "delete-profile" when canDelete && !keyboard.IsOpen:
                            case "select-profile" when !exportOnly && !keyboard.IsOpen:
                                string? profileError = null;
                                try
                                {
                                    if (action == "delete-profile")
                                    {
                                        if (deleteProfile!(this)) { DialogResult = true; break; }
                                    }
                                    else NextProfile = chooseProfile(this, root.GetProperty("unsaved").GetBoolean());
                                }
                                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
                                {
                                    log.Write($"Avatar profiles: {ex.Message}");
                                    profileError = "SteamBoy could not update the avatar profiles.";
                                }
                                if (NextProfile is not null) Close();
                                else if (!token.IsCancellationRequested)
                                {
                                    PostToEditor(JsonSerializer.Serialize(new { kind = "profile-picker-closed", error = profileError }));
                                    browser.Focus();
                                }
                                break;
                            case "cancel":
                                Close();
                                break;
                            case "export-models" when exportOnly:
                                saving = true;
                                try
                                {
                                    await WriteExport(root);
                                    if (!token.IsCancellationRequested) DialogResult = true;
                                }
                                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException
                                    or InvalidOperationException or FormatException or JsonException or System.Runtime.InteropServices.COMException)
                                {
                                    log.Write($"360sona mod export: {ex.Message}");
                                    ExportError = ex.Message;
                                    if (!token.IsCancellationRequested) DialogResult = false;
                                }
                                finally { saving = false; }
                                break;
                            case "check-save" when exportModel && !exportOnly:
                                var runtimeHash = (await modelRuntime).Hash;
                                if (runtimeHash != null && avatar is { Png.Length: > 0, Portrait.Length: > 0 } &&
                                    avatar.Manifest == root.GetProperty("manifest").GetString() &&
                                    avatar.Name == root.GetProperty("name").GetString() &&
                                    await Task.Run(() => CheckExport(dataDirectory, runtimeHash, root, false), token))
                                {
                                    if (token.IsCancellationRequested) return;
                                    if (root.TryGetProperty("photo", out var photo) && photo.ValueKind == JsonValueKind.String)
                                    {
                                        // The pose and framing affect only the photo. Keep the verified standing image and GLBs.
                                        saving = true;
                                        try
                                        {
                                            await save(avatar with { Portrait = ReadPortrait(photo), CustomPortrait = true }, token);
                                            await Task.Run(() => CheckExport(dataDirectory, runtimeHash, root, true), token);
                                        }
                                        finally { saving = false; }
                                    }
                                    else log.Write("Avatar unchanged. Verified saved portraits, model and outfit exports.");
                                    // The mod updater can still repair a missing or failed installation.
                                    modelsSaved();
                                    DialogResult = true;
                                }
                                else PostToEditor("""{"kind":"export-required"}""");
                                break;
                            case "save" when !exportOnly:
                                saving = true;
                                try
                                {
                                    await save(await Task.Run(() => ReadAvatar(root), token), token);
                                    if (exportModel) await ExportSavedAvatar(root);
                                    if (!token.IsCancellationRequested) DialogResult = true;
                                }
                                finally { saving = false; }
                                break;
                            case "designate-outfits" when !exportOnly:
                                saving = true;
                                try
                                {
                                    var assignments = ReadDesignations(root.GetProperty("assignments"));
                                    var directory = dataDirectory;
                                    Directory.CreateDirectory(directory);
                                    var temporary = Path.Combine(directory, $"outfits-{Guid.NewGuid():N}.tmp");
                                    try
                                    {
                                        await File.WriteAllTextAsync(temporary,
                                            JsonSerializer.Serialize(assignments, JsonSerializerOptions.Web), token);
                                        File.Move(temporary, Path.Combine(directory, OutfitDesignations), overwrite: true);
                                    }
                                    finally { File.Delete(temporary); }
                                    PostToEditor(JsonSerializer.Serialize(new { kind = "outfits-designated" }));
                                }
                                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
                                {
                                    log.Write($"360sona outfit designations: {ex.Message}");
                                    if (!token.IsCancellationRequested)
                                        PostToEditor(JsonSerializer.Serialize(new
                                            { kind = "outfits-designated", error = "SteamBoy could not save the outfit designations." }));
                                }
                                finally { saving = false; }
                                break;
                            case "connect" when signIn is null:
                                await Connect();
                                break;
                            case "cancel-connect":
                                signIn?.Cancel();
                                break;
                            case "load-slot":
                                var index = root.GetProperty("slot").GetInt32();
                                if (slots.FirstOrDefault(slot => slot.Idx == index) is { } chosen)
                                    PostToEditor(JsonSerializer.Serialize(new { kind = "avatar", chosen.Idx, chosen.Manifest },
                                        JsonSerializerOptions.Web));
                                break;
                        }
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or JsonException
                        or InvalidOperationException or ArgumentException or KeyNotFoundException or NotSupportedException or System.Runtime.InteropServices.COMException)
                    {
                        log.Write($"360sona avatar editor: {ex.Message}");
                        if (!token.IsCancellationRequested && !previewFailed)
                            PostToEditor(JsonSerializer.Serialize(new { kind = "save-error", error = "SteamBoy could not save that avatar. Try again." }));
                    }
                    finally
                    {
                        if (changesWindow) windowActionPending = false;
                    }
                };
                browser.Visibility = Visibility.Visible;
                web.Navigate(Location);
                browser.Focus();

                async Task ExportSavedAvatar(JsonElement message)
                {
                    try
                    {
                        await WriteExport(message);
                        modelsSaved();
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException
                        or InvalidOperationException or FormatException or JsonException or System.Runtime.InteropServices.COMException)
                    {
                        log.Write($"360sona model export: {ex.Message}");
                        await Dispatcher.Yield(DispatcherPriority.Background);
                        if (!token.IsCancellationRequested)
                            MessageBox.Show(this, $"Your Horizon avatar was saved. SteamBoy could not refresh the avatar and outfit models.\n\n{ex.Message}",
                                "Avatar model export", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                }

                async Task WriteExport(JsonElement message)
                {
                    if (!message.TryGetProperty("modelSizes", out var models) ||
                        !models.TryGetProperty(AvatarModel, out _))
                        throw new IOException(message.TryGetProperty("modelError", out var error)
                            ? error.GetString() : "360sona did not return a model.");
                    var sizes = models.EnumerateObject().ToDictionary(model => model.Name, model => model.Value.GetInt32());
                    var hash = (await modelRuntime).Hash;
                    await ExportModels(web, dataDirectory, sizes, token, () =>
                    {
                        if (!exportOnly && hash != null) CheckExport(dataDirectory, hash, message, true);
                    });
                }

                async Task Connect()
                {
                    using var request = CancellationTokenSource.CreateLinkedTokenSource(token);
                    signIn = request;
                    Action? restore = null;
                    slots = [];
                    try
                    {
                        slots = await SonaAccount.Import(uri => restore = OpenInBrowser(uri), request.Token);
                        if (!token.IsCancellationRequested)
                            PostToEditor(JsonSerializer.Serialize(new
                            {
                                kind = "slots", slots = slots.Select(slot => new { slot.Idx, slot.Name })
                            }, JsonSerializerOptions.Web));
                    }
                    catch (OperationCanceledException) when (request.IsCancellationRequested)
                    { PostAccountError("Sign-in was canceled."); }
                    catch (IOException ex) { PostAccountError(ex.Message); }
                    catch (Win32Exception) { PostAccountError("SteamBoy could not open your default browser."); }
                    catch (Exception ex) when (ex is HttpRequestException or JsonException or SocketException or OperationCanceledException)
                    { PostAccountError(ConnectError); }
                    finally
                    {
                        signIn = null;
                        restore?.Invoke();
                        if (!token.IsCancellationRequested && !previewFailed && restore is not null)
                        {
                            Desktop.Activate(this);
                            browser.Focus();
                        }
                    }
                }

                void PostAccountError(string error)
                {
                    if (!token.IsCancellationRequested && !previewFailed)
                        PostToEditor(JsonSerializer.Serialize(new { kind = "account-error", error }));
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or IOException
                or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
            {
                if (!token.IsCancellationRequested) PreviewUnavailable(ex.Message);
            }
        };
        var leftHeld = true;
        var rightHeld = true;
        var stickHeld = true;
        Activated += (_, _) => { leftHeld = rightHeld = stickHeld = true; };
        Deactivated += (_, _) =>
        {
            if (!closingEditor && editorWeb is { } web) _ = TurnPreview(web, 0);
        };
        input.Tick += (_, _) =>
        {
            if (!IsActive || saving)
            {
                if (dragging && editorWeb is { } inactive) _ = TurnPreview(inactive, 0);
                return;
            }
            var action = keyboard.IsOpen ? pad.PollKeyboard() : pad.Poll();
            if (keyboard.IsOpen)
            {
                if (action == PadAction.AddTrailer) EditSearchField("caret-left");
                else if (action == PadAction.Details) EditSearchField("caret-right");
                else if (action is { } keyAction) keys.Navigate(keyAction);
                return;
            }
            var controller = pad.Snapshots.FirstOrDefault(item => item.Id == pad.ActiveControllerId);
            bool left = TriggerPressed(controller?.LeftTrigger ?? 0, ref leftHeld);
            bool right = TriggerPressed(controller?.RightTrigger ?? 0, ref rightHeld);
            bool stickDown = (controller?.Buttons & 0x0080) is 0x0080;
            bool random = stickDown && !stickHeld;
            stickHeld = stickDown;
            if (editorWeb is not { } web || browser.Visibility != Visibility.Visible)
            {
                if (action == PadAction.Exit) Close();
                else if (action == PadAction.Steam && deletePreview.IsVisible)
                    deletePreview.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                return;
            }
            var command = action switch
            {
                PadAction.Up => "up",
                PadAction.Down => "down",
                PadAction.Previous => "left",
                PadAction.Next => "right",
                PadAction.Play => "select",
                PadAction.Exit => "back",
                PadAction.X => "keyboard",
                PadAction.Search => "save",
                PadAction.Settings => "select-profile",
                PadAction.AddTrailer => "tab-left",
                PadAction.Details => "tab-right",
                PadAction.Steam => "favourite",
                PadAction.ManageGame => "undo",
                _ when random => "random",
                _ => left == right ? null : left ? "page-left" : "page-right"
            };
            _ = TurnPreview(web, controller?.RightX ?? 0);
            if (command is null) return;
            PostToEditor(JsonSerializer.Serialize(new { pad = command }));
        };
        Closing += (_, args) =>
        {
            args.Cancel = saving && DialogResult != true;
            if (args.Cancel) return;
            closingEditor = true;
            editorWeb = null;
            input.Stop();
            keyboard.IsOpen = false;
            CrashDiagnostics.Note("Avatar editor · closing window");
        };
        Closed += (_, _) =>
        {
            CrashDiagnostics.Note("Avatar editor · window closed");
            var cancelled = lifetime.CancelAsync();
            pad.Reset();
            // Let the modal loop unwind before entering WebView2's synchronous controller shutdown.
            pendingBrowserRelease = Dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    await previousBrowserRelease;
                    await cancelled;
                }
                catch (AggregateException ex) { log.Write($"Avatar editor cancellation failed: {ex.Message}"); }
                catch (OperationCanceledException) when (Dispatcher.HasShutdownStarted) { }
                finally
                {
                    lifetime.Dispose();
                    try
                    {
                        CrashDiagnostics.Note("Avatar editor · releasing browser");
                        browser.Dispose();
                        CrashDiagnostics.Note("Avatar editor · browser released");
                    }
                    catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
                    { log.Write($"Avatar editor browser close failed: {ex.Message}"); }
                }
            }, DispatcherPriority.ContextIdle).Task.Unwrap();
        };
        pad.Reset();

        void PreviewUnavailable(string reason)
        {
            if (closingEditor || previewFailed) return;
            previewFailed = true;
            editorWeb = null;
            log.Write($"Avatar editor preview stopped: {reason}");
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
            {
                if (closingEditor) return;
                keyboardField = null;
                keyboard.IsOpen = false;
                browser.Visibility = Visibility.Hidden;
                loading.Text = "The avatar preview stopped. Close the editor and open it again to retry.";
                if (canDelete)
                {
                    deletePreview.Visibility = Visibility.Visible;
                    if (settings.Input != "keyboard") deletePreview.Content = "Y   Delete avatar";
                }
                closePreview.Focus();
            }));
        }

        void EditSearchField(string key)
        {
            if (keyboardField is { } field)
                PostToEditor(JsonSerializer.Serialize(new { kind = "keyboard-key", field, key }));
        }

        void CloseKeyboard(bool submit, bool saveAvatar = false)
        {
            if (keyboardField is not { } field) return;
            keyboardField = null;
            keyboard.IsOpen = false;
            pad.Reset();
            if (editorWeb is null) return;
            try
            {
                PostToEditor(JsonSerializer.Serialize(new
                    { kind = "keyboard-close", field, submit, saveAvatar = saveAvatar && field != "outfit-name" }));
                if (editorWeb is not null) browser.Focus();
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
            { PreviewUnavailable(ex.Message); }
        }

        void PostToEditor(string json)
        {
            if (editorWeb is not { } web) return;
            try { web.PostWebMessageAsJson(json); }
            catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
            { PreviewUnavailable(ex.Message); }
        }

        async Task TurnPreview(CoreWebView2 web, short stick)
        {
            if (closingEditor || turnPending || previewRegion.IsEmpty || previewRegion.Width < 32 || previewRegion.Height < 24) return;
            var strength = Math.Clamp((Math.Abs((int)stick) - 8500) / 24267d, 0, 1);
            if (!dragging && strength == 0) return;
            turnPending = true;
            try
            {
                var x = previewRegion.Left + previewRegion.Width / 2;
                var y = previewRegion.Top + previewRegion.Height / 2;
                var proposed = dragX + Math.Sign(stick) * (3 + strength * 9);
                if (dragging && (strength == 0 || Math.Abs(proposed - x) > previewRegion.Width * .37))
                {
                    await Send("mouseReleased", 0);
                    dragging = false;
                }
                if (strength == 0 || !IsActive || closingEditor || previewFailed) return;
                if (!dragging)
                {
                    dragX = x;
                    dragY = y;
                    await Send("mousePressed", 1);
                    dragging = true;
                }
                dragX += Math.Sign(stick) * (3 + strength * 9);
                await Send("mouseMoved", 1);
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
            { dragging = false; }
            finally { turnPending = false; }

            Task<string> Send(string type, int buttons) => web.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",
                JsonSerializer.Serialize(new { type, x = dragX, y = dragY, button = "left", buttons, clickCount = 1 }));
        }
    }

    private static bool TriggerPressed(byte value, ref bool held)
    {
        if (value <= 45) held = false;
        if (value < 100 || held) return false;
        held = true;
        return true;
    }

    private static Dictionary<string, OutfitDesignation?> ReadDesignations(JsonElement json)
    {
        var assignments = json.Deserialize<Dictionary<string, OutfitDesignation?>>(JsonSerializerOptions.Web);
        if (assignments is null || assignments.Any(entry => !OutfitSlots.Contains(entry.Key) ||
            entry.Value is { } outfit && (!Guid.TryParseExact(outfit.Id, "D", out _) ||
                string.IsNullOrWhiteSpace(outfit.Name) || outfit.Name.Length > 48 ||
                outfit.Items is null || outfit.Items.Length > 32 ||
                outfit.Items.Any(id => !Guid.TryParseExact(id, "D", out _)) ||
                outfit.Items.Distinct(StringComparer.OrdinalIgnoreCase).Count() != outfit.Items.Length)))
            throw new IOException("The outfit designations are invalid.");
        return assignments;
    }

    internal static async Task<Dictionary<string, OutfitDesignation?>> ReadAssignedOutfits(string directory, LauncherLog log,
        CancellationToken token)
    {
        var configuration = Path.Combine(directory, OutfitDesignations);
        if (File.Exists(configuration))
        {
            using var saved = JsonDocument.Parse(await File.ReadAllTextAsync(configuration, token));
            return ReadDesignations(saved.RootElement);
        }
        var assignments = new Dictionary<string, OutfitDesignation?>();
        foreach (var slot in OutfitSlots)
        {
            var path = Path.Combine(directory, slot + ".glb");
            if (!File.Exists(path)) continue;
            try
            {
                using var metadata = await ReadModelMetadata(path, token);
                var root = metadata.RootElement;
                IEnumerable<string?> items;
                if (root.TryGetProperty("extras", out var extras) &&
                    extras.TryGetProperty("steamboyOutfitItems", out var recipe))
                    items = recipe.EnumerateArray().Select(item => item.GetString());
                else
                    items = root.GetProperty("materials").EnumerateArray()
                        .Select(material => material.TryGetProperty("extras", out var fields) &&
                            fields.TryGetProperty("item", out var item) ? item.GetString() : null)
                        .OfType<string>();
                var ids = items.Select(item => Guid.ParseExact(item!, "D").ToString("D")).Distinct().ToArray();
                if (ids.Length == 0) throw new IOException("The outfit has no saved item IDs.");
                assignments[slot] = new(null, null, ids);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
                or FormatException or ArgumentException or KeyNotFoundException or InvalidOperationException)
            {
                log.Write($"Could not read the outfit assigned to {slot}: {ex.Message}");
                assignments[slot] = null;
            }
        }
        return assignments;
    }

    // A receipt is valid only for the exporter, actual outfit recipes and exact files
    // committed together. A missing or unreadable receipt always means a full save.
    private static bool CheckExport(string directory, string runtimeHash, JsonElement request, bool record)
    {
        var path = Path.Combine(directory, "horizon-avatar-export.sha256");
        if (!record && !File.Exists(path)) return false;
        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hash.AppendData(JsonSerializer.SerializeToUtf8Bytes(new
            {
                typeof(HorizonAvatarEditor).Module.ModuleVersionId, runtimeHash,
                manifest = request.GetProperty("manifest"), name = request.GetProperty("name"),
                recipes = request.GetProperty("recipes")
            }));
            foreach (var file in OutfitSlots.Select(slot => slot + ".glb")
                .Prepend(AvatarModel + ".glb").Prepend(HorizonAvatarProfiles.AvatarFile))
            {
                var source = Path.Combine(directory, file);
                if (!File.Exists(source))
                {
                    if (file == HorizonAvatarProfiles.AvatarFile || file == AvatarModel + ".glb") return false;
                    hash.AppendData(new byte[32]);
                    continue;
                }
                using var stream = File.OpenRead(source);
                hash.AppendData(SHA256.HashData(stream));
            }
            var digest = Convert.ToHexString(hash.GetHashAndReset());
            if (!record) return File.ReadAllText(path) == digest;
            File.WriteAllText(path, digest);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or KeyNotFoundException)
        { return false; }
    }

    private static async Task ExportModels(CoreWebView2 web, string directory, Dictionary<string, int> sizes,
        CancellationToken token, Action committed)
    {
        if (sizes.Keys.Any(name => name != AvatarModel && !OutfitSlots.Contains(name)))
            throw new IOException("The model export contains an unknown outfit slot.");
        var staging = Path.Combine(directory, $"avatar-export-{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);
        var preserveStaging = false;
        try
        {
            foreach (var (name, size) in sizes)
                await ExportModel(web, name, size, Path.Combine(staging, name + ".glb"), token);

            await Task.Run(() =>
            {
                // The mod updater takes snapshots under the same mutex.
                using var mutex = new Mutex(false, @"Local\SteamBoy.AvatarExports");
                try
                {
                    if (!mutex.WaitOne(TimeSpan.FromSeconds(30)))
                        throw new IOException("The avatar mod updater is busy. Try saving again.");
                }
                catch (AbandonedMutexException) { }
                try
                {
                    token.ThrowIfCancellationRequested();
                    var replaced = new Stack<(string Destination, string? Backup)>();
                    try
                    {
                        foreach (var name in sizes.Keys)
                        {
                            var source = Path.Combine(staging, name + ".glb");
                            var destination = Path.Combine(directory, name + ".glb");
                            var backup = File.Exists(destination) ? source + ".previous" : null;
                            if (backup is null) File.Move(source, destination);
                            else File.Replace(source, destination, backup);
                            replaced.Push((destination, backup));
                        }
                        // A cleared designation takes effect with the next successful avatar export.
                        foreach (var slot in OutfitSlots.Where(slot => !sizes.ContainsKey(slot)))
                        {
                            var destination = Path.Combine(directory, slot + ".glb");
                            if (!File.Exists(destination)) continue;
                            var backup = Path.Combine(staging, slot + ".previous");
                            File.Move(destination, backup);
                            replaced.Push((destination, backup));
                        }
                        committed();
                    }
                    catch
                    {
                        preserveStaging = true;
                        foreach (var (destination, backup) in replaced)
                            if (backup is null) File.Delete(destination);
                            else File.Move(backup, destination, overwrite: true);
                        preserveStaging = false;
                        throw;
                    }
                }
                finally { mutex.ReleaseMutex(); }
            }, token);
        }
        finally
        {
            if (!preserveStaging) Directory.Delete(staging, recursive: true);
        }
    }

    private static async Task ExportModel(CoreWebView2 web, string name, int size, string destination, CancellationToken token)
    {
        const int maximumSize = 256 * 1024 * 1024;
        if (size < 20 || size > maximumSize) throw new IOException("The avatar model size is invalid.");

        // One bounded binary transfer per model avoids serializing each 512 KiB chunk
        // into a base64 JSON string and decoding it on the input dispatcher.
        try
        {
            using var buffer = web.Environment.CreateSharedBuffer((ulong)size);
            var id = Guid.NewGuid().ToString("N");
            var ack = JsonSerializer.Serialize("model-ready:" + id);
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void Received(object? sender, CoreWebView2WebMessageReceivedEventArgs args)
            {
                if (args.Source == Location && args.WebMessageAsJson == ack) ready.TrySetResult();
            }
            web.WebMessageReceived += Received;
            try
            {
                web.PostSharedBufferToScript(buffer, CoreWebView2SharedBufferAccess.ReadWrite,
                    JsonSerializer.Serialize(new { id, name }));
                await ready.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
            }
            finally { web.WebMessageReceived -= Received; }
            using var input = buffer.OpenStream();
            await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                65536, FileOptions.Asynchronous);
            await input.CopyToAsync(output, token);
        }
        catch (NotImplementedException) when (!File.Exists(destination))
        {
            // Older WebView2 runtimes do not support shared buffers.
            await ExportChunks(web, name, size, destination, token);
        }
        using var metadata = await ReadModelMetadata(destination, token);
        if (metadata.RootElement.TryGetProperty("extensionsUsed", out var extensions) &&
            extensions.EnumerateArray().Any(extension => extension.GetString() == "KHR_materials_unlit"))
            throw new IOException("360sona returned a model with baked lighting instead of plain colour textures.");
    }

    private static async Task ExportChunks(CoreWebView2 web, string name, int size, string destination, CancellationToken token)
    {
        const int chunkSize = 512 * 1024;
        var slot = JsonSerializer.Serialize(name);
        await using (var file = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            bufferSize: 65536, FileOptions.Asynchronous))
        {
            for (var offset = 0; offset < size; offset += chunkSize)
            {
                var length = Math.Min(chunkSize, size - offset);
                var script = FormattableString.Invariant($"window.steamboyModelChunk({slot}, {offset}, {length})");
                var result = await web.ExecuteScriptAsync(script).WaitAsync(TimeSpan.FromSeconds(10), token);
                if (result.Length > chunkSize * 4 || JsonSerializer.Deserialize<string>(result) is not { } encoded)
                    throw new IOException("The avatar model transfer returned an invalid chunk.");
                var bytes = Convert.FromBase64String(encoded);
                if (bytes.Length != length) throw new IOException("The avatar model transfer was incomplete.");
                if (offset == 0) VerifyModelHeader(bytes, size);
                await file.WriteAsync(bytes, token);
            }
        }
    }

    private static void VerifyModelHeader(ReadOnlySpan<byte> bytes, int size)
    {
        var jsonLength = BinaryPrimitives.ReadUInt32LittleEndian(bytes[12..]);
        if (!bytes[..4].SequenceEqual("glTF"u8) || BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]) != 2 ||
            BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..]) != size || !bytes[16..20].SequenceEqual("JSON"u8) ||
            jsonLength == 0 || jsonLength > size - 20)
            throw new IOException("360sona returned an invalid GLB file.");
    }

    private static async Task<JsonDocument> ReadModelMetadata(string path, CancellationToken token)
    {
        await using var file = File.OpenRead(path);
        var header = new byte[20];
        await file.ReadExactlyAsync(header, token);
        if (file.Length > int.MaxValue) throw new IOException("The avatar model is too large.");
        VerifyModelHeader(header, (int)file.Length);
        var size = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(12));
        if (size > 16 * 1024 * 1024) throw new IOException("The avatar model metadata is too large.");
        var json = new byte[size];
        await file.ReadExactlyAsync(json, token);
        return JsonDocument.Parse(json);
    }

    private Action OpenInBrowser(Uri uri)
    {
        var windows = new List<Window>();
        for (Window? window = this; window is not null; window = window.Owner)
        {
            if (!window.Topmost) continue;
            windows.Add(window);
            window.Topmost = false;
        }
        void Restore()
        {
            foreach (var window in windows.AsEnumerable().Reverse())
                if (window.IsVisible) window.Topmost = true;
        }
        try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
        catch { Restore(); throw; }
        return Restore;
    }

    private static HorizonAvatarProfiles.Avatar ReadAvatar(JsonElement message)
    {
        var manifest = message.GetProperty("manifest").GetString();
        var image = message.GetProperty("image").GetString();
        if (manifest is null || !SonaAccount.ValidManifest(manifest) ||
            image is null || !image.StartsWith(PngPrefix, StringComparison.Ordinal))
            throw new IOException("360sona did not supply a valid snapshot and avatar description.");
        var png = Convert.FromBase64String(image[PngPrefix.Length..]);
        if (png.Length > SteamGridDb.MaxImageBytes) throw new IOException("The avatar preview is too large.");
        var name = message.GetProperty("name").GetString()?.Trim();
        if (name?.Length > 48) throw new IOException("The avatar name is too long.");
        return new(png, manifest, name, ReadPortrait(message.GetProperty("portrait")),
            message.TryGetProperty("customPortrait", out var custom) && custom.GetBoolean());
    }

    private static byte[] ReadPortrait(JsonElement value)
    {
        var portraitUrl = value.GetString();
        if (portraitUrl is null || !portraitUrl.StartsWith(PngPrefix, StringComparison.Ordinal))
            throw new IOException("360sona did not supply a valid face portrait.");
        var portrait = Convert.FromBase64String(portraitUrl[PngPrefix.Length..]);
        if (portrait.Length > SteamGridDb.MaxImageBytes) throw new IOException("The avatar face portrait is too large.");
        return portrait;
    }
}

