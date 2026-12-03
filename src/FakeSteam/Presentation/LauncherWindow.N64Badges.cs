using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FakeSteam.Windows;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private async Task OpenN64BadgeEditor(Game game)
    {
        if (theme is not { } assets || !assets.HasN64Cover(game)) return;
        log.Write($"N64 badges [{game.Key}]: editor opened.");
        var sheet = new ControllerSheet(this, "N64 cover badges", ThemeIndex);
        var preview = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(0, 8, 0, 12) };
        sheet.SetPreview(preview, Math.Min((sheet.Width - 50) * (149.0 / 600) + 20, sheet.Height * .42));
        sheet.Rows.ItemTemplate = null;
        sheet.PromptButtons["A"].Content = "Select";
        sheet.PromptButtons["B"].Content = "Discard";
        sheet.PromptButtons["LB"].Content = "Move earlier";
        sheet.PromptButtons["RB"].Content = "Move later";
        var automatic = assets.AutomaticN64Badges(game);
        var custom = assets.N64BadgeOverride(game);
        var available = assets.N64BadgeIds;
        var draft = new HashSet<string>(custom ?? automatic, StringComparer.OrdinalIgnoreCase);
        var order = custom is null ? available.ToList()
            : custom.Concat(available).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var useAutomatic = custom is null;
        var saved = false;
        var previewVersion = 0;
        var lifetime = sheet.Lifetime.Token;
        var previewTimer = new DispatcherTimer(DispatcherPriority.Background, sheet.Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(75)
        };
        previewTimer.Tick += RenderPreview;
        sheet.Closing += (_, _) =>
        {
            log.Write($"N64 badges [{game.Key}]: closing editor ({(saved ? "saved" : "discarded")}).");
            previewTimer.Stop();
            previewTimer.Tick -= RenderPreview;
        };

        void Paint(int selected)
        {
            sheet.Rows.ItemsSource = order.Select((id, index) =>
            {
                var toggle = new CheckBox
                {
                    Content = BadgeLabel(id),
                    IsChecked = draft.Contains(id),
                    Style = (Style)FindResource("ToggleSwitch"),
                    Foreground = sheet.Foreground,
                    HorizontalContentAlignment = HorizontalAlignment.Right,
                    Focusable = false
                };
                toggle.Click += (_, e) =>
                {
                    e.Handled = true;
                    ToggleBadge(index);
                    sheet.Rows.Focus();
                };
                return (object)toggle;
            }).Concat(new object[] { "Use automatic badges", "Save badges" }).ToArray();
            sheet.Rows.SelectedIndex = Math.Clamp(selected, 0, sheet.Rows.Items.Count - 1);
            sheet.Rows.ScrollIntoView(sheet.Rows.SelectedItem);
            var overlayNote = automaticCoverOverlays ? "" : "\nEnable Automatic cover overlays in Settings to show the result in the library.";
            sheet.Status.Text = (useAutomatic ? "Automatic" : "Custom") +
                (draft.Count == 0 ? " · No badges selected" : "") +
                " · A Toggle · LB / RB Reorder enabled badges" + overlayNote;
            previewTimer.Stop();
            previewVersion++;
            previewTimer.Start();
        }

        void ToggleBadge(int index)
        {
            if (!draft.Add(order[index])) draft.Remove(order[index]);
            useAutomatic = false;
            Paint(index);
        }

        async void RenderPreview(object? sender, EventArgs e)
        {
            previewTimer.Stop();
            var version = previewVersion;
            var enabled = order.Where(draft.Contains).ToArray();
            var automaticPreview = useAutomatic;
            try
            {
                var cropped = await Task.Run(() =>
                {
                    var cover = assets.BoxImage(assets.PreviewN64Cover(game, enabled, automaticPreview), 0);
                    if (cover is null) return null;
                    var top = (int)Math.Round(cover.PixelHeight * CoverOverlays.N64BadgeBarStart);
                    var image = new CroppedBitmap(cover, new Int32Rect(0, top, cover.PixelWidth, cover.PixelHeight - top));
                    image.Freeze();
                    return image;
                }, lifetime).WaitAsync(lifetime);
                if (!lifetime.IsCancellationRequested && version == previewVersion) preview.Source = cropped;
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or
                System.Runtime.InteropServices.ExternalException)
            {
                log.Write($"Could not preview N64 cover badges: {ex.Message}");
                if (!lifetime.IsCancellationRequested && version == previewVersion)
                    sheet.Status.Text += "\nPreview unavailable.";
            }
        }

        sheet.Command += action =>
        {
            var step = action switch
            {
                PadAction.Previous or PadAction.AddTrailer => -1,
                PadAction.Next or PadAction.Details => 1,
                _ => 0
            };
            var index = sheet.Rows.SelectedIndex;
            if (step == 0 || index < 0 || index >= order.Count || !draft.Contains(order[index])) return;
            var next = index + step;
            while (next >= 0 && next < order.Count && !draft.Contains(order[next])) next += step;
            if (next < 0 || next >= order.Count) return;
            (order[index], order[next]) = (order[next], order[index]);
            useAutomatic = false;
            Paint(next);
        };
        sheet.Chosen += index =>
        {
            if (index == sheet.Rows.Items.Count - 1)
            {
                try
                {
                    log.Write($"N64 badges [{game.Key}]: saving {(useAutomatic ? "automatic" : "custom")} badges.");
                    assets.SaveN64BadgeOverride(game, useAutomatic ? null : order.Where(draft.Contains).ToArray());
                    log.Write($"N64 badges [{game.Key}]: choices written.");
                    saved = true;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    log.Write($"N64 badges [{game.Key}]: save failed. {ex}");
                    sheet.Status.Text = "Could not save badges. Choose Save to retry.";
                    return;
                }
                sheet.Close();
                return;
            }
            if (index == sheet.Rows.Items.Count - 2)
            {
                draft = new HashSet<string>(automatic, StringComparer.OrdinalIgnoreCase);
                order = available.ToList();
                useAutomatic = true;
                Paint(index);
            }
            else ToggleBadge(index);
        };

        Paint(0);
        var previousEffect = DetailsPanel.Effect;
        var blur = new BlurEffect { Radius = 18, RenderingBias = RenderingBias.Performance };
        if (detailsOpen) DetailsPanel.SetCurrentValue(EffectProperty, blur);
        try { sheet.ShowDialog(); }
        finally
        {
            if (ReferenceEquals(DetailsPanel.Effect, blur))
                DetailsPanel.SetCurrentValue(EffectProperty, previousEffect);
            previewTimer.Stop();
            pad.Reset();
        }
        log.Write($"N64 badges [{game.Key}]: editor closed ({(saved ? "saved" : "discarded")}).");
        if (saved && automaticCoverOverlays)
            await RefreshSavedN64Cover(game);
    }

    private async Task RefreshSavedN64Cover(Game game)
    {
        if (theme is not { } assets) return;
        var order = assets.N64BadgeOverride(game);
        try
        {
            log.Write($"N64 badges [{game.Key}]: preparing saved cover.");
            var poster = await Task.Run(() => assets.BoxImage(assets.CoverArt(game), 450), closing.Token).ConfigureAwait(false);
            await Dispatcher.InvokeAsync(() =>
            {
                if (!automaticCoverOverlays || !ReferenceEquals(theme, assets)) return;
                var currentOrder = assets.N64BadgeOverride(game);
                if (order is null ? currentOrder is not null : currentOrder is null || !order.SequenceEqual(currentOrder))
                    return;
                log.Write($"N64 badges [{game.Key}]: applying saved cover.");
                if (detailsOpen && detailGame?.Key == game.Key) DetailPoster.Source = poster;
                assets.CoverRevision++;
                if (ThemeIndex == 0)
                {
                    for (var index = 0; index < recent.Count; index++)
                        if (recent[index].Key == game.Key) Cases.InvalidateCover(index);
                    if (openCollection is { } collection)
                        for (var index = 0; index < collection.Games.Count; index++)
                            if (collection.Games[index].Key == game.Key) MembersRow.InvalidateCover(index);
                }
                if (!detailsOpen) Render(false);
                log.Write($"N64 badges [{game.Key}]: cover updated.");
            }, DispatcherPriority.Background, closing.Token).Task.ConfigureAwait(false);
            var checkpoint = Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle, closing.Token).Task;
            try
            {
                await checkpoint.WaitAsync(TimeSpan.FromSeconds(3), closing.Token).ConfigureAwait(false);
                log.Write($"N64 badges [{game.Key}]: UI responsive after cover refresh.");
            }
            catch (TimeoutException)
            {
                log.Write($"N64 badges [{game.Key}]: UI did not reach idle within 3 seconds after cover refresh.");
            }
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or
            System.Runtime.InteropServices.ExternalException)
        {
            log.Write($"N64 badges [{game.Key}]: choices saved but cover refresh failed. {ex}");
        }
    }

    private static string BadgeLabel(string id) => id.ToLowerInvariant() switch
    {
        "1 player" => "1 Player",
        "multiplayer" => "Multiplayer",
        "rumble pack" => "Rumble Pak",
        "save pack" => "Save Pak",
        "transfer pack" => "Transfer Pak",
        "expansion pack" => "Expansion Pak Required",
        _ => id
    };
}
