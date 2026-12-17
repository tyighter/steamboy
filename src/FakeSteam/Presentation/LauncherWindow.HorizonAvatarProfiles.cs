using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using FakeSteam.Windows;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private bool SelectHorizonAvatar(Window owner, HorizonAvatarProfiles.Slot? editing = null,
        bool unsaved = false, Action<HorizonAvatarProfiles.Slot>? choose = null, bool selectMain = false)
    {
        var profiles = AvatarProfiles;
        var sheet = new ControllerSheet(owner, "Select Avatar", ThemeIndex);
        sheet.Width = Math.Min(sheet.Width, 820);
        sheet.Height = Math.Min(sheet.Height, 480);
        ConfigureManagementTiles(sheet, [], useTilePalette: true);
        sheet.Rows.ItemsPanel = (ItemsPanelTemplate)ManagementItems.Resources["AvatarProfileGrid"];
        sheet.Rows.ItemTemplate = (DataTemplate)ManagementItems.Resources["CollectionManagementTile"];
        sheet.HandleNavigation = action =>
        {
            if (action is not (PadAction.Up or PadAction.Down or PadAction.Previous or PadAction.Next)) return false;
            sheet.Rows.SelectedIndex = MoveTileSelection(action, sheet.Rows.SelectedIndex, HorizonAvatarProfiles.Capacity, 4);
            return true;
        };
        sheet.PromptButtons["X"].Content = "Set as Main";
        if (selectMain) sheet.PromptButtons["A"].Content = "Choose Main";
        sheet.PromptButtons["Y"].Content = "Options";
        sheet.PromptButtons["X"].Visibility = sheet.PromptButtons["Y"].Visibility = Visibility.Visible;
        var changed = false;
        var editingWasSaved = editing is not null && profiles.At(editing.Position) == editing;
        var selectedProfile = editing;
        Draw(editing?.Position ?? profiles.Main.Position);
        sheet.Chosen += index => Run(() =>
        {
            if (editing is not null)
            {
                if (index != editing.Position || (editingWasSaved && profiles.At(index) != editing))
                {
                    if (unsaved && ChooseToolAction(sheet, "Switch avatars and discard unsaved edits?",
                        ["Keep editing", "Switch avatar"]) != 1) return;
                    selectedProfile = profiles.ForEditing(index);
                }
                sheet.Close();
                return;
            }
            if (selectMain && profiles.At(index) is { } existing)
            {
                MakeMain(existing);
                sheet.Close();
                return;
            }
            if (EditHorizonAvatar(sheet, profile: profiles.ForEditing(index)))
            {
                changed = true;
                if (selectMain && profiles.At(index) is { } created)
                {
                    MakeMain(created);
                    sheet.Close();
                    return;
                }
            }
            Draw(index);
        });
        sheet.Command += action => Run(() =>
        {
            var index = sheet.Rows.SelectedIndex;
            if (profiles.At(index) is not { } slot) return;
            if (action == PadAction.X)
            {
                MakeMain(slot);
                Draw(index);
                return;
            }
            if (action != PadAction.Steam) return;
            var name = ProfileName(slot, profiles.Read(slot));
            var selected = ChooseToolAction(sheet, name, ["Duplicate avatar", "Delete avatar"]);
            if (selected == 0)
            {
                if (profiles.Duplicate(slot)) Draw(index);
                else sheet.Status.Text = "All eight avatar slots are in use.";
            }
            else if (selected == 1 && ChooseToolAction(sheet, $"Delete {name}?", ["Cancel", "Delete avatar"]) == 1)
            {
                var wasMain = profiles.Main == slot;
                profiles.Remove(slot);
                if (wasMain) RefreshMain();
                Draw(index);
            }
        });
        sheet.ShowDialog();
        pad.Reset();
        if (editing is not null && selectedProfile == editing && editingWasSaved &&
            profiles.At(editing.Position) != editing) selectedProfile = profiles.Main;
        if (selectedProfile is not null && selectedProfile != editing) choose?.Invoke(selectedProfile);
        return changed;

        void Draw(int selected)
        {
            sheet.Rows.ItemsSource = Enumerable.Range(0, HorizonAvatarProfiles.Capacity).Select(index =>
            {
                if (profiles.At(index) is not { } slot) return new ManagementItem("Create New Avatar", "avatar-edit");
                var suffix = slot == profiles.Main ? "  ·  Main" : "";
                try
                {
                    var avatar = profiles.Read(slot);
                    BitmapSource? portrait = null;
                    if (avatar?.Portrait is { } face) portrait = PrepareHorizonAvatar(face);
                    else if (avatar?.Png is { } png)
                    {
                        portrait = PrepareHorizonAvatar(png);
                        if (avatar.Manifest is not null)
                        {
                            var side = Math.Min(portrait.PixelWidth, Math.Max(1, portrait.PixelHeight * 2 / 5));
                            portrait = new CroppedBitmap(portrait, new Int32Rect((portrait.PixelWidth - side) / 2, 0, side, side));
                            portrait.Freeze();
                        }
                    }
                    return new ManagementItem(ProfileName(slot, avatar) + suffix, "avatar-edit", Cover: portrait);
                }
                catch (Exception ex) when (IsAvatarFileError(ex))
                {
                    log.Write($"Avatar slot {index + 1}: {ex.Message}");
                    return new ManagementItem(slot.DefaultName + suffix, "avatar-edit");
                }
            }).ToArray();
            sheet.Rows.SelectedIndex = selected;
            sheet.Status.Text = "";
        }

        void Run(Action work)
        {
            try { work(); }
            catch (Exception ex) when (IsAvatarFileError(ex))
            {
                log.Write($"Avatar profiles: {ex.Message}");
                sheet.Status.Text = "SteamBoy could not update the avatar profiles.";
            }
        }

        void RefreshMain()
        {
            changed = true;
            horizonAvatarLoaded = false;
            Render(false);
            if (File.Exists(Path.Combine(profiles.DirectoryFor(profiles.Main), HorizonAvatarProfiles.ModelFile)))
                QueueAvatarMods();
        }

        void MakeMain(HorizonAvatarProfiles.Slot slot)
        {
            if (profiles.Main == slot) return;
            profiles.SetMain(slot);
            RefreshMain();
        }
    }

    private static string ProfileName(HorizonAvatarProfiles.Slot slot, HorizonAvatarProfiles.Avatar? avatar) =>
        string.IsNullOrWhiteSpace(avatar?.Name) ? slot.DefaultName : avatar.Name;
}
