using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Text.Json;
using FakeSteam.Steam;
using FakeSteam.Windows;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private sealed record AvatarModGame(string Key, string Name, string Folder, string Required, string[] Outputs);
    private static readonly AvatarModGame[] AvatarModGames =
    [
        new("totk", "Tears of the Kingdom", TotkFolder, "game/romfs/index.json",
            ["game/mods/Steamboy Link/RomFS/Model/Link.Link_RaulSkin.bfres.mc",
             "game/mods/Steamboy Link Total/RomFS/Model/Link.Link_RaulSkin.bfres.mc",
             "game/mods/Steamboy Transmog/RomFS/Model/Link.Link_RaulSkin.bfres.mc"]),
        new("diamond", "Pokémon Diamond (uDPRE)", DiamondFolder, "udpre/state/config.json",
            ["mods/Steamboy - Stock Proportions/udpre_mod.json", "mods/Steamboy - Dechibified/udpre_mod.json"]),
        new("sm64", "Super Mario 64 (Ghostship)", Sm64Folder, "sm64.o2r", ["mods/SteamBoy Avatar.o2r"]),
        new("smash", "Super Smash Bros. Ultimate (OpenSmash)", SmashFolder + "/OpenSmash", "build/ssbu.exe",
            ["mods/SteamBoy Mii Baseline/native/AvatarHeadgear.dll"]),
        new(FullDexFireRed.Key, "Pok\u00e9mon FireRed (FullDex)", "Early Pokemon", FullDexFireRed.Exe, [])
    ];

    private readonly Dictionary<SettingsRow, Button> avatarModActions = [];
    private readonly Dictionary<string, (TextBlock Status, Button Button)> avatarGameRows = [];
    private readonly Dictionary<string, (TextBlock Status, Button Button)> avatarOutfitRows = [];
    private Dictionary<string, HorizonAvatarEditor.OutfitDesignation?> avatarModOutfits = [];
    private TextBlock? adventureSpriteState;
    private TextBlock? avatarModUpdateState;
    private Button? avatarModUpdate;
    private bool avatarModsVisible;
    private bool avatarModsExporting;
    private string? avatarModNotice;
    private Dictionary<string, string>? modLocations;
    private string ModLocationsFile => Path.Combine(settings.BaseDirectory, "avatar-mod-folders.json");

    private Dictionary<string, string> ModLocations
    {
        get
        {
            if (modLocations is not null) return modLocations;
            try
            {
                if (File.Exists(ModLocationsFile))
                    modLocations = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllBytes(ModLocationsFile));
            }
            catch (Exception ex) when (IsAvatarFileError(ex) || ex is JsonException)
            { log.Write($"Avatar mod folders: {ex.Message}"); }
            return modLocations ??= [];
        }
    }

    private string ModDirectory(AvatarModGame game) =>
        ModLocations.GetValueOrDefault(game.Key) ?? Path.Combine(RecompRoot, game.Folder);

    private static bool SupportsMod(AvatarModGame game, string folder)
    {
        if (!Path.IsPathFullyQualified(folder) || !File.Exists(Path.Combine(folder, game.Required))) return false;
        string[] extra = game.Key switch
        {
            "totk" => ["game/romfs/romfs.bin", "Textures2K_Patcher/txtg.py"],
            "diamond" => ["uDPRE.exe"],
            FullDexFireRed.Key => [],
            "smash" => ["tools/mods.py", "ssbu-recomp/fighter_sdk/tools/build_mod.py",
                        "deps/venv/Scripts/python.exe", "dump/modules/romfs_vanilla.cfg"],
            _ => ["Ghostship.exe"]
        };
        return extra.All(item => File.Exists(Path.Combine(folder, item)));
    }

    private string? FindModFolder(AvatarModGame game, string? selected = null)
    {
        if (selected is null && SupportsMod(game, ModDirectory(game))) return ModDirectory(game);
        IEnumerable<string?> paths = selected is not null ? [selected] :
            library.Games.Where(g => AvatarModTarget(g) == game.Key)
                .SelectMany(g => new[] { g.InstallDirectory, g.StartDirectory, Path.GetDirectoryName(RecompLibrary.ResolvedLaunchTarget(g)) });
        foreach (var path in paths)
        {
            var candidate = path?.Trim('"');
            if (string.IsNullOrEmpty(candidate) || !Path.IsPathFullyQualified(candidate) || !Directory.Exists(candidate)) continue;
            for (var level = 0; level < 3 && candidate is not null; level++, candidate = Path.GetDirectoryName(candidate))
            {
                var nested = Path.Combine(candidate, "OpenSmash");
                if (game.Key == "smash" && SupportsMod(game, nested)) return nested;
                if (SupportsMod(game, candidate)) return candidate;
            }
        }
        return null;
    }

    private void InstallAvatarMod(AvatarModGame game)
    {
        var folder = FindModFolder(game);
        if (folder is not null)
        {
            var choice = ChooseToolAction(this, game.Name,
                [$"Install in {folder}", "Browse for another folder", "Cancel"]);
            if (choice == 1) folder = null;
            else if (choice != 0) return;
        }

        var initial = Path.GetDirectoryName(ModDirectory(game));
        if (!Directory.Exists(initial)) initial = null;
        while (folder is null)
        {
            var picker = new ImageFilePicker(settings, log, pad, $"Browse for the {game.Name} game folder",
                FilePickerKind.ShortcutFolder, initial) { Owner = this, Topmost = true };
            if (picker.ShowDialog() != true || picker.ResultPath is not { } selected) return;
            folder = FindModFolder(game, selected);
            if (folder is null)
            {
                initial = selected;
                if (ChooseToolAction(this, $"Missing {game.Required} or other required game files",
                    ["Browse again", "Cancel"]) != 0) return;
            }
        }
        if (ChooseToolAction(this, "Set up avatar tools?",
            ["Set up SteamBoy’s tools and install the mod", "Cancel"]) != 0) return;
        ExportAndUpdateAvatarMods([game.Key], folder);
    }

    private int AvatarModInstallCount(AvatarModGame game) =>
        game.Key == FullDexFireRed.Key ? (File.Exists(FullDexFireRed.Receipt(settings.BaseDirectory)) ? 1 : 0) :
        game.Outputs.Count(path => File.Exists(Path.Combine(ModDirectory(game), path)));

    private (SettingsRow, Border)[] CreateAvatarModRows()
    {
        var settingsRows = new List<(SettingsRow, Border)>();
        (TextBlock, Button) Row(SettingsRow row, string name, string action, Action invoke)
        {
            var detail = new TextBlock { FontSize = 15, Foreground = Brushes.LightGray, TextWrapping = TextWrapping.Wrap };
            var button = new Button { Content = action, Margin = new Thickness(12, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center };
            button.Click += (_, _) => invoke();
            DockPanel.SetDock(button, Dock.Right);
            var layout = new DockPanel
            {
                Children =
                {
                    button,
                    new StackPanel
                    {
                        Children =
                        {
                            new TextBlock { Text = name, FontSize = 18, TextWrapping = TextWrapping.Wrap },
                            detail
                        }
                    }
                }
            };
            settingsRows.Add((row, new Border { Name = $"{row}Row", BorderThickness = new Thickness(1), Child = layout }));
            avatarModActions[row] = button;
            return (detail, button);
        }

        (avatarModUpdateState, avatarModUpdate) = Row(SettingsRow.AvatarModsUpdate, "Avatar mod updates", "Update mods",
            () => ExportAndUpdateAvatarMods(InstalledAvatarMods().ToArray()));
        var games = new[] { SettingsRow.AvatarModsTotk, SettingsRow.AvatarModsDiamond, SettingsRow.AvatarModsSm64, SettingsRow.AvatarModsSmash, SettingsRow.AvatarModsFireRed };
        for (var i = 0; i < AvatarModGames.Length; i++)
        {
            var game = AvatarModGames[i];
            avatarGameRows[game.Key] = Row(games[i], game.Name, "Install mod",
                () => InstallAvatarMod(game));
        }
        (adventureSpriteState, _) = Row(SettingsRow.AdventureSprite, "Adventure player", "Build sprite",
            () => ExportAndUpdateAvatarMods([], spriteOnly: true));
        var outfits = new[] { SettingsRow.AvatarModsStarter, SettingsRow.AvatarModsClimb, SettingsRow.AvatarModsMid,
            SettingsRow.AvatarModsCold, SettingsRow.AvatarModsHot, SettingsRow.AvatarModsWet };
        for (var i = 0; i < HorizonAvatarProfiles.OutfitSlots.Length; i++)
        {
            var (key, label) = HorizonAvatarProfiles.OutfitSlots[i];
            avatarOutfitRows[key] = Row(outfits[i], $"Link Total · {label}", "Create outfit", () =>
            {
                EditHorizonAvatar(this, outfitSlot: key);
                _ = ReadAvatarModOutfits();
            });
        }
        return [.. settingsRows];
    }

    private void AvatarModsClicked(object sender, RoutedEventArgs e) => ToggleAvatarModMenu();

    private void ToggleAvatarModMenu()
    {
        settingsRailFocused = false;
        ShowAvatarModSettings(!avatarModsVisible);
        settingsRow = avatarModsVisible ? SettingsRow.AvatarModsUpdate : SettingsRow.AvatarMods;
        Render();
        if (avatarModsVisible) SettingsScroll.ScrollToTop();
        else AvatarModsRow.BringIntoView();
    }

    private bool ActivateAvatarModRow(SettingsRow row, PadAction action)
    {
        if (action != PadAction.Play || !avatarModActions.TryGetValue(row, out var button)) return false;
        if (button.IsEnabled && button.Visibility == Visibility.Visible) button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        return true;
    }

    private void ShowAvatarModSettings(bool visible)
    {
        if (visible == avatarModsVisible) return;
        avatarModsVisible = visible;
        AvatarModsButton.Content = visible ? "Back" : "Open";
        if (visible)
        {
            RefreshAvatarModButtons();
            _ = ReadAvatarModOutfits();
        }
    }

    private async Task ReadAvatarModOutfits()
    {
        try
        {
            var profile = AvatarProfiles.Main;
            var outfits = await HorizonAvatarEditor.ReadAssignedOutfits(AvatarProfiles.DirectoryFor(profile), log, closing.Token);
            if (profile == AvatarProfiles.Main) avatarModOutfits = outfits;
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
        catch (Exception ex) when (IsAvatarFileError(ex))
        {
            log.Write($"Avatar mod outfits: {ex.Message}");
            avatarModNotice = "SteamBoy could not read the saved outfit assignments.";
        }
        if (!closing.IsCancellationRequested) RefreshAvatarModButtons();
    }

    private void RefreshAvatarModButtons()
    {
        if (!avatarModsVisible || avatarModUpdate is null || avatarModUpdateState is null) return;
        var script = AvatarModScript();
        var updating = avatarModJobs.Values.Any(job => job.Running);
        if (adventureSpriteState is not null)
        {
            avatarModActions[SettingsRow.AdventureSprite].IsEnabled = script is not null && !avatarModsExporting && !updating;
            var spriteJob = avatarProfiles is null ? null : avatarModJobs.GetValueOrDefault($"sprites-{avatarProfiles.Main.Id:N}");
            adventureSpriteState.Text = script is null ? "Avatar tools missing. Extract the full SteamBoy ZIP."
                : spriteJob?.Running == true ? spriteJob.Message
                : spriteJob?.Message ?? "Uses your Main Avatar. SteamBoy sets up the included sprite tools offline on first use.";
        }
        avatarModUpdate.IsEnabled = !avatarModsExporting && !updating &&
            InstalledAvatarMods().Any();
        avatarModUpdateState.Text = avatarModsExporting ? "Exporting the Main Avatar and designated outfits…"
            : updating ? "Updating installed avatar mods…" : avatarModNotice ?? "Export the Main Avatar and designated outfits.";
        foreach (var game in AvatarModGames)
        {
            var (status, button) = avatarGameRows[game.Key];
            var installed = AvatarModInstallCount(game);
            var folder = ModDirectory(game);
            var available = SupportsMod(game, folder);
            var enabled = game.Key != "smash" || SmashAvatarModEnabled();
            status.Text = avatarModJobs.GetValueOrDefault(game.Key)?.Message ??
                (script is null ? "Avatar tools missing. Extract the full SteamBoy ZIP."
                : installed > 0 && enabled && available ? $"Installed in {folder}"
                : available ? $"Game folder found: {folder}" : "No saved or default game folder. Browse to locate it.");
            button.Content = !available ? "Browse…" : installed > 0 && enabled ? "Reinstall" : "Install mod";
            button.IsEnabled = script is not null && !avatarModsExporting && !updating;
        }
        var readOnly = avatarProfiles?.Main.ReadOnly == true;
        foreach (var (key, row) in avatarOutfitRows)
        {
            var outfit = avatarModOutfits.GetValueOrDefault(key);
            row.Status.Text = readOnly ? "Shared avatars are read-only." :
                outfit is null ? "Not set in the editor" : outfit.Name ?? "Set in the editor";
            row.Button.Content = outfit is null ? "Create outfit" : "Edit outfit";
            row.Button.IsEnabled = !avatarModsExporting && !readOnly;
        }
    }

    private async void ExportAndUpdateAvatarMods(string[] targets, string? installFolder = null, bool spriteOnly = false)
    {
        if ((!spriteOnly && targets.Length == 0) ||
            avatarModsExporting || avatarModJobs.Values.Any(job => job.Running)) return;
        avatarModsExporting = true;
        avatarModNotice = null;
        RefreshAvatarModButtons();
        try
        {
            var profile = AvatarProfiles.Main;
            if (AvatarProfiles.Read(profile) is not { Manifest: { Length: > 0 } } avatar)
            {
                avatarModNotice = "Create or import a 360sona avatar in the Main Avatar slot first.";
                return;
            }
            var editor = new HorizonAvatarEditor(this, settings, log, pad, profile, AvatarProfiles.DirectoryFor(profile),
                avatar, (_, _) => Task.CompletedTask, () => { }, (_, _) => null, exportModel: true, exportOnly: true);
            if (editor.ShowDialog() == true)
            {
                if (spriteOnly)
                {
                    QueueSprites(profile, install: true);
                    return;
                }
                if (installFolder is not null)
                {
                    var updated = new Dictionary<string, string>(ModLocations) { [targets.Single()] = installFolder };
                    if (!SaveArtworkPreference(ModLocationsFile, updated))
                    {
                        avatarModNotice = "Could not save the game folder.";
                        return;
                    }
                    modLocations = updated;
                }
                if (!targets.Contains(FullDexFireRed.Key)) QueueSprites(profile);
                QueueAvatarMods(targets, force: true, install: installFolder is not null);
            }
            else avatarModNotice = editor.ExportError ?? "Avatar export canceled.";
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
        catch (Exception ex) when (IsAvatarFileError(ex))
        {
            log.Write($"Avatar mod export: {ex.Message}");
            avatarModNotice = "SteamBoy could not export the Main Avatar.";
        }
        finally
        {
            avatarModsExporting = false;
            RefreshAvatarModButtons();
            pad.Reset();
        }
    }
}
