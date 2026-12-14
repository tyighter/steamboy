using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private sealed record HorizonAvatarFile(byte[]? Png, string? Manifest = null);
    private bool horizonAvatarLoaded;
    private bool exportHorizonAvatar = true;
    private BitmapSource? horizonAvatar;
    private string? horizonAvatarManifest;
    private string HorizonAvatarPath => Path.Combine(settings.BaseDirectory, "horizon-avatar.json");
    private string HorizonAvatarExportPath => Path.Combine(settings.BaseDirectory, "horizon-avatar-export.json");

    private void LoadHorizonAvatarExport()
    {
        try
        {
            if (File.Exists(HorizonAvatarExportPath))
                exportHorizonAvatar = JsonSerializer.Deserialize<bool>(File.ReadAllText(HorizonAvatarExportPath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { log.Write($"Could not load Horizon avatar export preference: {ex.Message}"); }
        HorizonAvatarExportCheck.IsChecked = exportHorizonAvatar;
    }

    private void HorizonAvatarExportClicked(object sender, RoutedEventArgs e) =>
        SetHorizonAvatarExport(HorizonAvatarExportCheck.IsChecked == true);

    private void SetHorizonAvatarExport(bool enabled)
    {
        try
        {
            Directory.CreateDirectory(settings.BaseDirectory);
            var temporary = HorizonAvatarExportPath + ".pending";
            File.WriteAllText(temporary, JsonSerializer.Serialize(enabled));
            File.Move(temporary, HorizonAvatarExportPath, overwrite: true);
            exportHorizonAvatar = enabled;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Write($"Could not save Horizon avatar export preference: {ex.Message}");
            Status.Text = "The avatar export setting could not be saved.";
        }
        HorizonAvatarExportCheck.IsChecked = exportHorizonAvatar;
    }

    private BitmapSource? ReadHorizonAvatar()
    {
        if (horizonAvatarLoaded) return horizonAvatar;
        horizonAvatarLoaded = true;
        horizonAvatar = null;
        horizonAvatarManifest = null;
        try
        {
            if (File.Exists(HorizonAvatarPath))
            {
                using var stream = File.OpenRead(HorizonAvatarPath);
                if (stream.Length > SteamGridDb.MaxImageBytes * 2L) throw new IOException("Avatar file is too large.");
                var saved = JsonSerializer.Deserialize<HorizonAvatarFile>(stream);
                if (saved?.Png is { } png)
                {
                    horizonAvatar = PrepareHorizonAvatar(png);
                    horizonAvatarManifest = saved.Manifest;
                }
            }
            else horizonAvatar = ThemeAssets.Image(Path.Combine(settings.BaseDirectory, "horizon-avatar.png"), 0, maxDimension: 1024);
        }
        catch (Exception ex) when (IsAvatarFileError(ex)) { log.Write($"Horizon avatar: {ex.Message}"); }
        return horizonAvatar;
    }

    private static bool IsAvatarFileError(Exception ex) => ex is IOException or UnauthorizedAccessException or FormatException
        or ArgumentException or NotSupportedException or JsonException or System.Runtime.InteropServices.COMException;

    private void HorizonAvatarClicked(object sender, RoutedEventArgs e) => OpenHorizonAvatar();

    private bool EditHorizonAvatar(Window owner, bool openAccount = false)
    {
        ReadHorizonAvatar();
        var editor = new HorizonAvatarEditor(owner, settings, log, pad, horizonAvatarManifest, SaveSonaAvatar, openAccount, exportHorizonAvatar);
        return editor.ShowDialog() == true;
    }

    private void OpenHorizonAvatar()
    {
        var sheet = new ControllerSheet(this, "Horizon avatar", ThemeIndex);
        var current = ReadHorizonAvatar();
        var actions = new List<ManagementItem>
        {
            new(horizonAvatarManifest is null ? "Create with 360sona" : "Edit avatar", "avatar-edit"),
            new("Import from 360sona", "avatar-account"),
            new(current is null ? "Import PNG" : "Replace with PNG", "images")
        };
        if (current is not null) actions.Add(new("Remove avatar", "uninstall"));
        sheet.Height = Math.Min(sheet.Height, 464);
        sheet.Width = Math.Min(sheet.Width, current is null ? 560 : 720);
        ConfigureManagementTiles(sheet, [.. actions], useTilePalette: true);
        ScrollViewer.SetHorizontalScrollBarVisibility(sheet.Rows, ScrollBarVisibility.Disabled);
        if (current is not null)
        {
            sheet.SetSidePreview(new Image
            {
                Source = current,
                Stretch = Stretch.Uniform,
                Margin = new Thickness(12)
            }, minimumControlsWidth: 380);
        }
        sheet.Chosen += async choice =>
        {
            if (sheet.Working) return;
            sheet.Working = true;
            try
            {
                if (actions[choice].Action is "avatar-edit" or "avatar-account")
                {
                    if (!EditHorizonAvatar(sheet, openAccount: actions[choice].Action == "avatar-account")) return;
                }
                else if (actions[choice].Action == "images")
                {
                    var picker = new ImageFilePicker(settings, log, pad, "Choose an avatar PNG", FilePickerKind.AvatarPng)
                        { Owner = sheet, Topmost = true };
                    if (picker.ShowDialog() != true || picker.ResultPath is not { } path) return;
                    await ImportHorizonAvatar(path, sheet.Lifetime.Token);
                }
                else await SaveHorizonAvatar(null, null, sheet.Lifetime.Token);
                sheet.Close();
                ResetToHome();
            }
            catch (OperationCanceledException) when (sheet.Lifetime.IsCancellationRequested) { }
            catch (Exception ex) when (IsAvatarFileError(ex))
            {
                log.Write($"Horizon avatar: {ex.Message}");
                sheet.Status.Text = ex is IOException ? ex.Message : "That avatar image could not be opened.";
            }
            finally { sheet.Working = false; pad.Reset(); }
        };
        sheet.ShowDialog();
        pad.Reset();
    }

    private async Task ImportHorizonAvatar(string path, CancellationToken token)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > SteamGridDb.MaxImageBytes) throw new IOException("Choose a PNG smaller than 32 MB.");
        var png = new byte[stream.Length];
        await stream.ReadExactlyAsync(png, token);
        await SaveHorizonAvatar(png, null, token);
    }

    private Task SaveSonaAvatar(byte[] png, string manifest, CancellationToken token) =>
        SaveHorizonAvatar(png, manifest, token);

    private async Task SaveHorizonAvatar(byte[]? png, string? manifest, CancellationToken token)
    {
        var image = png is null ? null : await Task.Run(() => PrepareHorizonAvatar(png), token);
        await WriteLocalArtwork(JsonSerializer.SerializeToUtf8Bytes(new HorizonAvatarFile(png, manifest)), HorizonAvatarPath, token);
        await Dispatcher.InvokeAsync(() =>
        {
            horizonAvatarLoaded = true;
            horizonAvatar = image;
            horizonAvatarManifest = manifest;
        }, DispatcherPriority.Normal, token);
    }

    private static BitmapSource PrepareHorizonAvatar(byte[] png)
    {
        using var stream = new MemoryStream(png, writable: false);
        if (stream.Length > SteamGridDb.MaxImageBytes) throw new IOException("Choose a PNG smaller than 32 MB.");
        if (BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.OnLoad) is not PngBitmapDecoder decoder)
            throw new IOException("Choose a PNG image.");
        var frame = decoder.Frames[0];
        var width = frame.PixelWidth;
        var height = frame.PixelHeight;
        if (width > 4096 || height > 4096) throw new IOException("Choose a PNG no larger than 4096 pixels on either side.");

        var bitmap = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        var pixels = new byte[width * height * 4];
        bitmap.CopyPixels(pixels, width * 4, 0);
        var left = width;
        var top = height;
        var right = -1;
        var bottom = -1;
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            if (pixels[(y * width + x) * 4 + 3] <= 8) continue;
            left = Math.Min(left, x);
            top = Math.Min(top, y);
            right = Math.Max(right, x);
            bottom = Math.Max(bottom, y);
        }
        if (right < 0) throw new IOException("The PNG is fully transparent.");
        BitmapSource result = new CroppedBitmap(bitmap, new Int32Rect(left, top, right - left + 1, bottom - top + 1));
        var size = Math.Max(result.PixelWidth, result.PixelHeight);
        if (size > 1024) result = new TransformedBitmap(result, new ScaleTransform(1024d / size, 1024d / size));
        result.Freeze();
        return result;
    }
}
