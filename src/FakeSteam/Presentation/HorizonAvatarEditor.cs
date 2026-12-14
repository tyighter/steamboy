using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Net.Http;
using System.Net.Sockets;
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
    private const string PngPrefix = "data:image/png;base64,";
    private readonly WebView2 browser = new();
    private readonly CancellationTokenSource lifetime = new();
    private readonly DispatcherTimer input = new() { Interval = TimeSpan.FromMilliseconds(30) };
    private bool saving;

    internal HorizonAvatarEditor(Window owner, Settings settings, LauncherLog log, Gamepad pad, string? manifest,
        Func<byte[], string, CancellationToken, Task> save, bool openAccount = false, bool exportModel = false)
    {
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
        keys.EditRequested = EditSearchField;
        keys.Accepted += () => CloseKeyboard(submit: true);
        var loading = new TextBlock
        {
            Foreground = Brushes.White, FontSize = 17, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(24), Text = "Connecting to the 360sona preview…"
        };
        browser.Visibility = Visibility.Hidden;
        root.Children.Add(loading);
        root.Children.Add(browser);
        Content = root;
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
                var dataPath = Path.Combine(settings.BaseDirectory, "webview", "avatar-editor");
                var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: dataPath).WaitAsync(token);
                await browser.EnsureCoreWebView2Async(environment).WaitAsync(token);
                var web = browser.CoreWebView2;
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
                var modelRuntime = exportModel
                    ? SonaModelRuntime.PreparePlainModelExport(web, environment, log, token)
                    : Task.FromResult<string?>(null);
                web.WebResourceRequested += (_, args) =>
                {
                    if (args.Request.Uri != Location) return;
                    var stream = typeof(HorizonAvatarEditor).Assembly.GetManifestResourceStream("SteamBoy.HorizonAvatarEditor.html")!;
                    args.Response = environment.CreateWebResourceResponse(stream, 200, "OK", "Content-Type: text/html; charset=utf-8");
                };
                web.WebMessageReceived += async (_, args) =>
                {
                    if (args.Source != Location || token.IsCancellationRequested || saving) return;
                    try
                    {
                        var json = args.WebMessageAsJson;
                        if (json.Length > SteamGridDb.MaxImageBytes * 2L) throw new IOException("The avatar preview is too large.");
                        using var message = JsonDocument.Parse(json);
                        var root = message.RootElement;
                        switch (root.GetProperty("action").GetString())
                        {
                            case "ready":
                                var runtimePage = await modelRuntime;
                                if (!token.IsCancellationRequested)
                                    web.PostWebMessageAsJson(JsonSerializer.Serialize(new { kind = "start", manifest, openAccount, runtimePage, exportModel }));
                                break;
                            case "preview-bounds":
                                previewRegion = new Rect(root.GetProperty("x").GetDouble(), root.GetProperty("y").GetDouble(),
                                    root.GetProperty("width").GetDouble(), root.GetProperty("height").GetDouble());
                                break;
                            case "search-keyboard" when keyboardField is null:
                                var field = root.GetProperty("field").GetString();
                                if (field is not ("query" or "collection-query")) break;
                                keyboardField = field;
                                keys.Width = Math.Min(850, Math.Max(1, ActualWidth - 32));
                                keys.MaxHeight = Math.Clamp(ActualHeight * .42, 115, 300);
                                keyboard.IsOpen = true;
                                break;
                            case "close-keyboard":
                                var saveAvatar = root.TryGetProperty("saveAvatar", out var submitSave) && submitSave.GetBoolean();
                                CloseKeyboard(submit: !saveAvatar, saveAvatar: saveAvatar);
                                break;
                            case "cancel":
                                Close();
                                break;
                            case "save":
                                saving = true;
                                try
                                {
                                    var (png, savedManifest) = ReadAvatar(root);
                                    await save(png, savedManifest, token);
                                    if (exportModel) await ExportSavedAvatar(root);
                                    if (!token.IsCancellationRequested) DialogResult = true;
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
                                    web.PostWebMessageAsJson(JsonSerializer.Serialize(new { kind = "avatar", chosen.Idx, chosen.Manifest },
                                        JsonSerializerOptions.Web));
                                break;
                        }
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or JsonException
                        or InvalidOperationException or ArgumentException or KeyNotFoundException or NotSupportedException or System.Runtime.InteropServices.COMException)
                    {
                        log.Write($"360sona avatar editor: {ex.Message}");
                        if (!token.IsCancellationRequested)
                            web.PostWebMessageAsJson(JsonSerializer.Serialize(new { kind = "save-error", error = "SteamBoy could not save that avatar. Try again." }));
                    }
                };
                browser.Visibility = Visibility.Visible;
                web.Navigate(Location);
                browser.Focus();

                async Task ExportSavedAvatar(JsonElement message)
                {
                    try
                    {
                        var size = message.TryGetProperty("modelSize", out var bytes) ? bytes.GetInt32() : 0;
                        if (size == 0)
                            throw new IOException(message.TryGetProperty("modelError", out var error)
                                ? error.GetString() : "360sona did not return a model.");
                        await ExportModel(web, size, settings.BaseDirectory, token);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException
                        or InvalidOperationException or FormatException or JsonException or System.Runtime.InteropServices.COMException)
                    {
                        log.Write($"360sona model export: {ex.Message}");
                        await Dispatcher.Yield(DispatcherPriority.Background);
                        if (!token.IsCancellationRequested)
                            MessageBox.Show(this, "Your avatar was saved. SteamBoy could not update horizon-avatar.glb.",
                                "Avatar model export", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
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
                            web.PostWebMessageAsJson(JsonSerializer.Serialize(new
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
                        if (!token.IsCancellationRequested && restore is not null)
                        {
                            Desktop.Activate(this);
                            browser.Focus();
                        }
                    }
                }

                void PostAccountError(string error)
                {
                    if (!token.IsCancellationRequested)
                        web.PostWebMessageAsJson(JsonSerializer.Serialize(new { kind = "account-error", error }));
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or IOException
                or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
            {
                loading.Text = "The avatar editor could not start. Close this window and check the Microsoft Edge WebView2 Runtime.";
                log.Write($"360sona avatar editor: {ex.Message}");
            }
        };
        var leftHeld = true;
        var rightHeld = true;
        Activated += (_, _) => { leftHeld = rightHeld = true; };
        Deactivated += (_, _) =>
        {
            if (browser.CoreWebView2 is { } web) _ = TurnPreview(web, 0);
        };
        input.Tick += (_, _) =>
        {
            if (!IsActive || saving)
            {
                if (dragging && browser.CoreWebView2 is { } inactive) _ = TurnPreview(inactive, 0);
                return;
            }
            var action = keyboard.IsOpen ? pad.PollKeyboard() : pad.Poll();
            if (keyboard.IsOpen)
            {
                if (action is PadAction.Exit or PadAction.X) CloseKeyboard(submit: true);
                else if (action == PadAction.Search) CloseKeyboard(submit: false, saveAvatar: true);
                else if (action == PadAction.AddTrailer) EditSearchField("caret-left");
                else if (action == PadAction.Details) EditSearchField("caret-right");
                else if (action is { } keyAction) keys.Navigate(keyAction);
                return;
            }
            var controller = pad.Snapshots.FirstOrDefault(item => item.Id == pad.ActiveControllerId);
            bool left = TriggerPressed(controller?.LeftTrigger ?? 0, ref leftHeld);
            bool right = TriggerPressed(controller?.RightTrigger ?? 0, ref rightHeld);
            if (browser.CoreWebView2 is not { } web || browser.Visibility != Visibility.Visible)
            {
                if (action == PadAction.Exit) Close();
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
                PadAction.AddTrailer => "tab-left",
                PadAction.Details => "tab-right",
                PadAction.Steam => "favourite",
                _ => left == right ? null : left ? "page-left" : "page-right"
            };
            _ = TurnPreview(web, controller?.RightX ?? 0);
            if (command is null) return;
            try { web.PostWebMessageAsJson(JsonSerializer.Serialize(new { pad = command })); }
            catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
            { log.Write($"360sona controller input: {ex.Message}"); }
        };
        Closing += (_, args) => args.Cancel = saving && DialogResult != true;
        Closed += (_, _) => { keyboard.IsOpen = false; input.Stop(); lifetime.Cancel(); lifetime.Dispose(); browser.Dispose(); pad.Reset(); };
        pad.Reset();

        void EditSearchField(string key)
        {
            if (keyboardField is { } field && browser.CoreWebView2 is { } web)
                web.PostWebMessageAsJson(JsonSerializer.Serialize(new { kind = "keyboard-key", field, key }));
        }

        void CloseKeyboard(bool submit, bool saveAvatar = false)
        {
            if (keyboardField is not { } field) return;
            keyboardField = null;
            keyboard.IsOpen = false;
            pad.Reset();
            if (browser.CoreWebView2 is not { } web) return;
            web.PostWebMessageAsJson(JsonSerializer.Serialize(new { kind = "keyboard-close", field, submit, saveAvatar }));
            browser.Focus();
        }

        async Task TurnPreview(CoreWebView2 web, short stick)
        {
            if (turnPending || previewRegion.IsEmpty || previewRegion.Width < 32 || previewRegion.Height < 24) return;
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
                if (strength == 0 || !IsActive) return;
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

    private static async Task ExportModel(CoreWebView2 web, int size, string directory, CancellationToken token)
    {
        const int chunkSize = 512 * 1024, maximumSize = 256 * 1024 * 1024;
        if (size < 20 || size > maximumSize) throw new IOException("The avatar model size is invalid.");

        var destination = Path.Combine(directory, "horizon-avatar.glb");
        var temporary = destination + $".{Guid.NewGuid():N}.pending";
        try
        {
            await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                bufferSize: 65536, FileOptions.Asynchronous))
            {
                for (var offset = 0; offset < size; offset += chunkSize)
                {
                    var length = Math.Min(chunkSize, size - offset);
                    var script = FormattableString.Invariant($"window.steamboyModelChunk({offset}, {length})");
                    var result = await web.ExecuteScriptAsync(script).WaitAsync(TimeSpan.FromSeconds(10), token);
                    if (result.Length > chunkSize * 4 || JsonSerializer.Deserialize<string>(result) is not { } encoded)
                        throw new IOException("The avatar model transfer returned an invalid chunk.");
                    var bytes = Convert.FromBase64String(encoded);
                    if (bytes.Length != length) throw new IOException("The avatar model transfer was incomplete.");
                    if (offset == 0) VerifyModelHeader(bytes, size);
                    await file.WriteAsync(bytes, token);
                }
            }
            token.ThrowIfCancellationRequested();
            await VerifyModelMaterials(temporary, token);
            File.Move(temporary, destination, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    private static void VerifyModelHeader(ReadOnlySpan<byte> bytes, int size)
    {
        var jsonLength = BinaryPrimitives.ReadUInt32LittleEndian(bytes[12..]);
        if (!bytes[..4].SequenceEqual("glTF"u8) || BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]) != 2 ||
            BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..]) != size || !bytes[16..20].SequenceEqual("JSON"u8) ||
            jsonLength == 0 || jsonLength > size - 20)
            throw new IOException("360sona returned an invalid GLB file.");
    }

    private static async Task VerifyModelMaterials(string path, CancellationToken token)
    {
        await using var file = File.OpenRead(path);
        var header = new byte[20];
        await file.ReadExactlyAsync(header, token);
        var size = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(12));
        if (size > 16 * 1024 * 1024) throw new IOException("The avatar model metadata is too large.");
        var json = new byte[size];
        await file.ReadExactlyAsync(json, token);
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.TryGetProperty("extensionsUsed", out var extensions) &&
            extensions.EnumerateArray().Any(extension => extension.GetString() == "KHR_materials_unlit"))
            throw new IOException("360sona returned a model with baked lighting instead of plain colour textures.");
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

    private static (byte[] Png, string Manifest) ReadAvatar(JsonElement message)
    {
        var manifest = message.GetProperty("manifest").GetString();
        var image = message.GetProperty("image").GetString();
        if (manifest is null || !SonaAccount.ValidManifest(manifest) ||
            image is null || !image.StartsWith(PngPrefix, StringComparison.Ordinal))
            throw new IOException("360sona did not supply a valid snapshot and avatar description.");
        var png = Convert.FromBase64String(image[PngPrefix.Length..]);
        if (png.Length > SteamGridDb.MaxImageBytes) throw new IOException("The avatar preview is too large.");
        return (png, manifest);
    }
}
