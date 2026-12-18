using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private HorizonAvatarProfiles? avatarProfiles;
    private HorizonAvatarProfiles AvatarProfiles => avatarProfiles ??= new(settings.BaseDirectory);
    private bool horizonAvatarLoaded;
    private bool exportHorizonAvatar;
    private BitmapSource? horizonAvatar;
    private BitmapSource? mainPortrait;
    private bool useAvatarPortrait;
    private string AvatarPortraitPreference => Path.Combine(settings.BaseDirectory, "avatar-profile-picture.json");
    private HomeAvatarFigure? homeAvatarFigure;
    private volatile bool avatarEditorOpen;
    private int avatarEditorSession;
    private bool homeScreenAvatarEnabled = true;
    private string HomeScreenAvatarPreference => Path.Combine(settings.BaseDirectory, "home-screen-avatar.json");
    private string? horizonAvatarManifest;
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
        mainPortrait = null;
        horizonAvatarManifest = null;
        try
        {
            if (AvatarProfiles.Read(AvatarProfiles.Main) is { } saved)
            {
                if (saved.Png is { } png) horizonAvatar = PrepareHorizonAvatar(png);
                horizonAvatarManifest = saved.Manifest;
                if (saved.Portrait is { } portrait) mainPortrait = PrepareHorizonAvatar(portrait);
            }
        }
        catch (Exception ex) when (IsAvatarFileError(ex)) { log.Write($"Horizon avatar: {ex.Message}"); }
        return horizonAvatar;
    }

    private static bool IsAvatarFileError(Exception ex) => ex is IOException or UnauthorizedAccessException or FormatException
        or ArgumentException or NotSupportedException or JsonException or System.Runtime.InteropServices.COMException;

    private void HorizonAvatarClicked(object sender, RoutedEventArgs e) => OpenHorizonAvatar();

    private bool EditHorizonAvatar(Window owner, bool openAccount = false, HorizonAvatarProfiles.Slot? profile = null,
        string? outfitSlot = null)
    {
        var session = ++avatarEditorSession;
        avatarEditorOpen = true;
        try
        {
            UpdateHorizonAvatarActivity();
            var slot = profile ?? AvatarProfiles.Main;
            var changed = false;
            while (true)
            {
                if (slot.ReadOnly) return SelectHorizonAvatar(owner, selectMain: true) || changed;
                var saved = false;
                var current = AvatarProfiles.Read(slot);
                var editor = new HorizonAvatarEditor(owner, settings, log, pad, slot, AvatarProfiles.DirectoryFor(slot),
                    current, async (avatar, token) =>
                    {
                        await SaveHorizonAvatar(slot, avatar, token);
                        saved = true;
                    },
                    () =>
                    {
                        if (!saved) QueueAvatarShare(slot); // The editor verified an unchanged save.
                        QueueSavedAvatarMods(slot);
                    },
                    (window, unsaved) =>
                    {
                        HorizonAvatarProfiles.Slot? next = null;
                        changed |= SelectHorizonAvatar(window, slot, unsaved, selected => next = selected);
                        return next;
                    },
                    openAccount, adventureEnabled || exportHorizonAvatar || (AvatarProfiles.Main == slot
                        ? InstalledAvatarMods().Any() : SmashAvatarModEnabled() || File.Exists(FullDexFireRed.Receipt(settings.BaseDirectory))), outfitSlot,
                    deleteProfile: window => DeleteLocalAvatar(window, slot, ProfileName(slot, current)));
                if (editor.ShowDialog() == true) changed = true;
                if (editor.NextProfile is not { } selected) return changed;
                slot = selected;
                openAccount = false;
                outfitSlot = null;
            }
        }
        catch (Exception ex) when (IsAvatarFileError(ex))
        {
            log.Write($"Horizon avatar: {ex.Message}");
            Status.Text = "The avatar profile could not be opened.";
            return false;
        }
        finally
        {
            // Return focus and finish the editor's window transition before resuming Home's live media.
            _ = Dispatcher.InvokeAsync(() =>
            {
                if (session != avatarEditorSession || closing.IsCancellationRequested) return;
                avatarEditorOpen = false;
                CrashDiagnostics.Note("Avatar editor · resuming Home media");
                UpdateHorizonAvatarActivity();
            }, DispatcherPriority.ApplicationIdle);
        }
    }

    private void OpenHorizonAvatar()
    {
        var sheet = new ControllerSheet(this, "Horizon avatar", ThemeIndex);
        var current = ReadHorizonAvatar();
        var actions = new List<ManagementItem>
        {
            new(horizonAvatarManifest is null ? "Create with 360sona" : "Edit avatar", "avatar-edit"),
            new("Import from 360sona", "avatar-account"),
            new(current is null ? "Import PNG" : "Replace with PNG", "images"),
            new("Select Avatar", "avatar-select")
        };
        if (avatarProfiles?.Main.ReadOnly == true)
        {
            actions.RemoveRange(0, 3);
            sheet.Status.Text = "Shared avatar (read-only). Select a local avatar to edit it.";
        }
        sheet.Height = Math.Min(sheet.Height, 464);
        sheet.Width = Math.Min(sheet.Width, current is null ? 560 : 720);
        ConfigureManagementTiles(sheet, [.. actions], useTilePalette: true);
        var navigate = sheet.HandleNavigation;
        sheet.HandleNavigation = action =>
        {
            if (action != FakeSteam.Windows.PadAction.X) return navigate?.Invoke(action) == true;
            sheet.ChooseRow(actions.Count - 1);
            return true;
        };
        sheet.PromptButtons["X"].Content = "Select Avatar";
        sheet.PromptButtons["X"].Visibility = Visibility.Visible;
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
                else if (!SelectHorizonAvatar(sheet)) return;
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
        var slot = AvatarProfiles.Main;
        await SaveHorizonAvatar(slot, new(png, Name: AvatarProfiles.Read(slot)?.Name), token);
    }

    private async Task SaveHorizonAvatar(HorizonAvatarProfiles.Slot slot, HorizonAvatarProfiles.Avatar avatar,
        CancellationToken token)
    {
        AvatarProfiles.RequireEditable(slot);
        var path = Path.Combine(AvatarProfiles.DirectoryFor(slot), HorizonAvatarProfiles.AvatarFile);
        var (image, portrait) = await Task.Run(async () =>
        {
            var prepared = avatar.Png is null ? null : PrepareHorizonAvatar(avatar.Png);
            var face = avatar.Portrait is null ? null : PrepareHorizonAvatar(avatar.Portrait);
            await WriteLocalArtwork(JsonSerializer.SerializeToUtf8Bytes(avatar), path, token);
            return (prepared, face);
        }, token);
        AvatarProfiles.Register(slot);
        QueueAvatarShare(slot);
        if (AvatarProfiles.Main != slot) return;
        horizonAvatarLoaded = true;
        horizonAvatar = image;
        mainPortrait = portrait;
        horizonAvatarManifest = avatar.Manifest;
        RefreshAdventurePlayer(repair: false);
    }

    private void UpdateOtherThemeAvatar()
    {
        var standard = ThemeIndex == 0 && !desktopMode && shelf == Shelf.Recent &&
            recent.Count > 0 && !detailsOpen && !settingsOpen;
        var xmb = xmbEnabled && !desktopMode && !detailsOpen && !settingsOpen;
        var wantsAvatar = homeScreenAvatarEnabled && (standard || xmb);
        var image = wantsAvatar ? ReadHorizonAvatar() : null;
        if (!wantsAvatar || image is null && !SonaAccount.ValidManifest(horizonAvatarManifest))
        {
            Cases.SetStandingAvatar(null);
            XmbAvatarHost.Children.Clear();
            XmbAvatarHost.Visibility = Visibility.Collapsed;
            homeAvatarFigure?.SetActive(false);
            // Keep the renderer available while opening details or Settings in these themes.
            if (!homeScreenAvatarEnabled || wantsAvatar || ThemeIndex != 0 && !xmbEnabled || desktopMode)
            {
                homeAvatarFigure?.Stop();
                homeAvatarFigure = null;
            }
            return;
        }

        var figure = homeAvatarFigure ??= new HomeAvatarFigure();
        figure.MatchCaseHeight = standard;
        if (standard)
        {
            XmbAvatarHost.Children.Clear();
            XmbAvatarHost.Visibility = Visibility.Collapsed;
            Cases.SetStandingAvatar(figure);
        }
        else
        {
            Cases.SetStandingAvatar(null);
            XmbAvatarHost.Visibility = Visibility.Visible;
            if (!XmbAvatarHost.Children.Contains(figure))
            {
                figure.Width = double.NaN;
                figure.Height = double.NaN;
                figure.RenderTransform = Transform.Identity;
                figure.Visibility = Visibility.Visible;
                XmbAvatarHost.Children.Add(figure);
            }
        }
        figure.UpdateProfile(image, horizonAvatarManifest, settings.BaseDirectory, log);
        UpdateOtherThemeAvatarActivity();
    }

    private BitmapSource? ProfilePortrait
    {
        get
        {
            if (!useAvatarPortrait) return null;
            ReadHorizonAvatar();
            return mainPortrait;
        }
    }

    private void LoadHomeScreenAvatarPreference()
    {
        homeScreenAvatarEnabled = ReadArtworkPreference(HomeScreenAvatarPreference, true);
        useAvatarPortrait = ReadArtworkPreference(AvatarPortraitPreference, false);
    }

    private void AvatarPortraitClicked(object sender, RoutedEventArgs e) =>
        SetAvatarPortrait(AvatarPortraitCheck.IsChecked == true);

    private void SetAvatarPortrait(bool enabled)
    {
        if (SaveArtworkPreference(AvatarPortraitPreference, enabled))
        {
            useAvatarPortrait = enabled;
            Render(false);
        }
        AvatarPortraitCheck.IsChecked = useAvatarPortrait;
    }

    private void HomeScreenAvatarClicked(object sender, RoutedEventArgs e) =>
        SetHomeScreenAvatar(HomeScreenAvatarCheck.IsChecked == true);

    private void SetHomeScreenAvatar(bool enabled)
    {
        if (SaveArtworkPreference(HomeScreenAvatarPreference, enabled))
        {
            homeScreenAvatarEnabled = enabled;
            Render();
        }
        HomeScreenAvatarCheck.IsChecked = homeScreenAvatarEnabled;
    }

    private void UpdateOtherThemeAvatarActivity() =>
        homeAvatarFigure?.SetActive(gameSearch is null && (IsVisible || preparingForegroundMedia) && !busy && !settingsOpen && !avatarEditorOpen &&
            !detailsOpen && WindowState != WindowState.Minimized && !closing.IsCancellationRequested);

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
