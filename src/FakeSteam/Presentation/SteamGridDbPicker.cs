using System.Diagnostics;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using FakeSteam.Windows;
using Microsoft.Web.WebView2.Core;

namespace FakeSteam.Presentation;

internal sealed class SteamGridDbPicker
{
    private readonly Settings settings;
    private readonly Game game;
    private readonly SteamArtworkSlot slot;
    private readonly int theme;
    private readonly ControllerSheet sheet;
    private readonly LauncherLog log;
    private readonly ItemsPanelTemplate listPanel;
    private readonly ItemsPanelTemplate coverPanel;
    private readonly int columns;
    private SteamGridDb? client;
    private SteamGridDb.Match[] matches = [];
    private SteamGridDb.Cover[] covers = [];
    private CancellationTokenSource? thumbnails;
    private Task<CoreWebView2Environment>? thumbnailBrowser;
    private readonly SemaphoreSlim matchPosterSlots = new(3);
    private readonly Dictionary<int, ImageSource> matchPosters = [];
    private CancellationTokenSource? request;
    private Func<Task>? retry;
    private int? pendingPage;
    private bool browsing, native, hasMore;
    private uint gameId;
    private string matchTitle;
    private int matchIndex, page;
    private SteamGridDb.Artwork? result;
    private string ArtworkLabel => slot switch
    {
        SteamArtworkSlot.Poster => "Vertical covers",
        SteamArtworkSlot.Wide => "Horizontal covers",
        SteamArtworkSlot.Square => "Square covers",
        SteamArtworkSlot.Logo => "Game logos",
        SteamArtworkSlot.Icon => "Game icons",
        _ => "Hero backgrounds"
    };

    internal SteamGridDbPicker(Window owner, Settings settings, Game game, SteamArtworkSlot slot, int theme, LauncherLog log,
        Func<Window, SteamGridDb.Artwork, CancellationToken, Task<bool>> confirm, string? searchTitle = null)
    {
        this.settings = settings;
        this.game = game;
        this.slot = slot;
        this.theme = theme;
        this.log = log;
        matchTitle = string.IsNullOrWhiteSpace(searchTitle) ? game.Name : searchTitle;
        sheet = new ControllerSheet(owner, "SteamGridDB", theme, search: true);
        WidenLandscapeViewer(sheet, owner, slot);
        sheet.Query.MaxLength = 160;
        sheet.Query.Text = matchTitle.Length > 160 ? matchTitle[..160] : matchTitle;
        AutomationProperties.SetName(sheet.Query, "Search SteamGridDB by game title");
        sheet.Heading.TextTrimming = TextTrimming.CharacterEllipsis;
        sheet.Status.MinHeight = 44;
        listPanel = sheet.Rows.ItemsPanel;
        var minimumFourColumnWidth = slot is SteamArtworkSlot.Wide or SteamArtworkSlot.Hero ? 1100 : 660;
        columns = sheet.Width < minimumFourColumnWidth ? 2 : 4;
        var panel = new FrameworkElementFactory(typeof(UniformGrid));
        panel.SetValue(UniformGrid.ColumnsProperty, columns);
        panel.SetValue(UniformGrid.RowsProperty, SteamGridDb.PageSize / columns);
        coverPanel = new ItemsPanelTemplate(panel);
        sheet.HandleNavigation = Navigate;
        sheet.Command += action => { if (sheet.Working) Navigate(action); };
        sheet.Chosen += index => _ = Choose(index, confirm);
        sheet.Loaded += (_, _) => _ = Start();
        sheet.Closed += (_, _) => StopThumbnails();
        Prompt("Menu", null);
    }

    internal static void WidenLandscapeViewer(Window viewer, Window owner, SteamArtworkSlot slot)
    {
        if (slot is not (SteamArtworkSlot.Wide or SteamArtworkSlot.Hero)) return;
        while (owner.Owner is { } parent) owner = parent;
        viewer.Width = Math.Max(viewer.Width, Math.Min(1600, owner.ActualWidth - 48));
    }

    internal SteamGridDb.Artwork? Show()
    {
        sheet.ShowDialog();
        return result;
    }

    private async Task Start()
    {
        var token = sheet.Lifetime.Token;
        sheet.Working = true;
        sheet.Status.Text = "Opening SteamGridDB…";
        string? keyError = null;
        try
        {
            var key = await Task.Run(() => SteamGridDb.ReadKey(settings), token).WaitAsync(token);
            if (key is { Length: > 0 }) client = new SteamGridDb(key);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            keyError = "The saved API key could not be opened. Choose API key to replace it.";
        }
        finally { sheet.Working = false; }
        if (token.IsCancellationRequested) return;
        if (client is null && !SetKey())
        {
            ShowMatches(keyError);
            return;
        }
        ShowMatches();
        await OpenGame();
    }

    private Task OpenGame() => game.IsShortcut
        ? Search()
        : Browse(game.ArtworkId, true, game.Name);

    private bool SetKey()
    {
        var key = PromptForKey(sheet, settings, theme);
        if (key is null) return false;
        client = new SteamGridDb(key);
        return true;
    }

    internal static string? PromptForKey(Window owner, Settings settings, int theme)
    {
        var setup = new ControllerSheet(owner, "SteamGridDB API key", theme);
        var password = new PasswordBox { FontSize = 24, MaxLength = 128, Margin = new Thickness(0, 10, 0, 8) };
        AutomationProperties.SetName(password, "SteamGridDB API key");
        setup.SetPreview(password, 52);
        setup.SetRows(["Save API key", "Paste from clipboard", "Open SteamGridDB API key page"]);
        setup.PromptButtons["LB"].Visibility = setup.PromptButtons["RB"].Visibility = Visibility.Collapsed;
        setup.Status.Text = "Generate a key in your SteamGridDB account, then paste it here. SteamBoy saves it for your Windows user.";
        string? saved = null;
        var topmost = new Dictionary<Window, bool>();
        for (Window? window = owner; window is not null; window = window.Owner)
            topmost.Add(window, window.Topmost);
        setup.Chosen += index =>
        {
            try
            {
                if (index == 2)
                {
                    setup.Topmost = false;
                    foreach (var window in topmost.Keys) window.Topmost = false;
                    using var process = Process.Start(new ProcessStartInfo(SteamGridDb.KeyPage) { UseShellExecute = true });
                    return;
                }
                if (index == 1)
                {
                    password.Password = Clipboard.GetText().Trim();
                    setup.Rows.SelectedIndex = 0;
                    setup.Status.Text = password.Password.Length > 0 ? "Clipboard pasted. Choose Save API key." : "The clipboard has no text.";
                    return;
                }
                var key = password.Password.Trim();
                if (key.Length != 32 || !key.All(char.IsAsciiLetterOrDigit))
                {
                    setup.Status.Text = "Paste the 32-character key from your SteamGridDB account.";
                    return;
                }
                SteamGridDb.SaveKey(settings, key);
                saved = key;
                setup.Close();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or ExternalException)
            {
                setup.Status.Text = "That action could not be completed. Try again.";
            }
        };
        setup.Activated += (_, _) => setup.Topmost = true;
        try { setup.ShowDialog(); }
        finally
        {
            password.Clear();
            foreach (var (window, wasTopmost) in topmost) window.Topmost = wasTopmost;
        }
        return saved;
    }

    private bool Navigate(PadAction action)
    {
        if (action == PadAction.Exit && request is { } active)
        {
            active.Cancel();
            return true;
        }
        if (action == PadAction.Exit && browsing && !native && !sheet.Working)
        {
            ShowMatches();
            return true;
        }
        if (browsing && action is PadAction.AddTrailer or PadAction.Details)
        {
            if (!sheet.Working || pendingPage.HasValue)
            {
                var target = (pendingPage ?? page) + (action == PadAction.Details ? 1 : -1);
                if (target == page) request?.Cancel();
                else if (target >= 0 && (target < page || hasMore || pendingPage.HasValue))
                    _ = LoadPage(target);
            }
            return true;
        }
        if (sheet.Working) return false;
        switch (action)
        {
            case PadAction.Settings:
                if (SetKey()) _ = OpenGame();
                return true;
            case PadAction.Steam:
                _ = Search();
                return true;
            case PadAction.Refresh or PadAction.Search when retry is { } retryRequest:
                _ = retryRequest();
                return true;
            case PadAction.Refresh or PadAction.Search when browsing:
                _ = LoadPage(page);
                return true;
            case PadAction.Up or PadAction.Down or PadAction.Previous or PadAction.Next when browsing:
                MoveSelection(action);
                return true;
            default:
                return false;
        }
    }

    private void MoveSelection(PadAction action)
    {
        int index = sheet.Rows.SelectedIndex;
        if (index < 0) return;
        int column = index % columns;
        int next = action switch
        {
            PadAction.Previous when column > 0 => index - 1,
            PadAction.Next when column < columns - 1 && index + 1 < covers.Length => index + 1,
            PadAction.Up when index >= columns => index - columns,
            PadAction.Down when index / columns < (covers.Length - 1) / columns => Math.Min(index + columns, covers.Length - 1),
            _ => index
        };
        sheet.Rows.SelectedIndex = next;
    }

    private async Task Choose(int index, Func<Window, SteamGridDb.Artwork, CancellationToken, Task<bool>> confirm, string? searchTitle = null)
    {
        if (!browsing)
        {
            if (index == 0) await Search();
            else if (matches.ElementAtOrDefault(index - 1) is { } match)
            {
                matchIndex = index;
                await Browse((uint)match.Id, false, match.Name);
            }
            return;
        }
        if (client is not { } connection || covers.ElementAtOrDefault(index) is not { } cover) return;
        await Work("Downloading full-size artwork.", async token =>
        {
            var artwork = await connection.DownloadCover(cover, slot, token);
            token.ThrowIfCancellationRequested();
            var accepted = await confirm(sheet, artwork, token);
            token.ThrowIfCancellationRequested();
            if (accepted)
            {
                result = artwork;
                sheet.Close();
            }
            else sheet.Status.Text = PageStatus();
        });
    }

    private async Task Search()
    {
        if (sheet.Working) return;
        var title = sheet.Query.Text.Trim();
        if (string.IsNullOrEmpty(title))
        {
            sheet.Status.Text = "Enter a game title to search.";
            return;
        }
        if (client is not { } connection) { ShowMatches(); return; }
        await Work("Searching SteamGridDB…", async token =>
        {
            var found = await connection.Search(title, token);
            token.ThrowIfCancellationRequested();
            matches = found.Where(m => m is not null && m.Id > 0 && !string.IsNullOrWhiteSpace(m.Name)).ToArray();
            matchIndex = 0;
            ShowMatches(matches.Length == 0 ? "No matching games. Try a different title." : null);
        });
    }

    private void ShowMatches(string? message = null)
    {
        StopThumbnails();
        retry = null;
        covers = [];
        browsing = false;
        sheet.Heading.Text = "SteamGridDB · Find a game";
        sheet.Query.Visibility = Visibility.Visible;
        sheet.Rows.ItemsPanel = listPanel;
        sheet.Rows.ItemTemplate = null;
        ScrollViewer.SetVerticalScrollBarVisibility(sheet.Rows, ScrollBarVisibility.Auto);
        ScrollViewer.SetHorizontalScrollBarVisibility(sheet.Rows, ScrollBarVisibility.Disabled);
        thumbnails = CancellationTokenSource.CreateLinkedTokenSource(sheet.Lifetime.Token);
        var token = thumbnails.Token;
        sheet.Rows.ItemsSource = matches.Select(match => MatchCard(match, token))
            .Prepend(new TextBlock { Text = "Search by title", TextWrapping = TextWrapping.Wrap }).ToArray();
        sheet.Rows.SelectedIndex = Math.Clamp(matchIndex, 0, matches.Length);
        sheet.Rows.Focus();
        sheet.Status.Text = message ?? (client is null ? "Choose API key to connect to SteamGridDB." : "Choose a game to browse its artwork.");
        Prompt("A", "Select");
        Prompt("X", "Keyboard");
        Prompt("Y", "Search");
        Prompt("View", "API key");
        UpdatePrompts();
    }

    private static string MatchLabel(SteamGridDb.Match match) =>
        match.ReleaseDate is > 0 and <= 253402300799
            ? $"{match.Name}  ({DateTimeOffset.FromUnixTimeSeconds(match.ReleaseDate.Value).Year})"
            : match.Name;

    private FrameworkElement MatchCard(SteamGridDb.Match match, CancellationToken token)
    {
        var label = MatchLabel(match);
        var poster = new Image { Width = 52, Height = 78, Stretch = Stretch.Uniform };
        var frame = new Border { Child = poster, Background = sheet.Palette.Inset, CornerRadius = new CornerRadius(3),
            Margin = new Thickness(0, 0, 12, 0) };
        var row = new DockPanel();
        DockPanel.SetDock(frame, Dock.Left);
        row.Children.Add(frame);
        row.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
        AutomationProperties.SetName(row, label);
        poster.Loaded += LoadPoster;
        return row;

        async void LoadPoster(object sender, RoutedEventArgs args)
        {
            poster.Loaded -= LoadPoster;
            if (client is not { } connection || token.IsCancellationRequested) return;
            if (matchPosters.TryGetValue(match.Id, out var cached)) { poster.Source = cached; return; }
            try
            {
                await matchPosterSlots.WaitAsync(token);
                try
                {
                    var result = await connection.Covers((uint)match.Id, false, SteamArtworkSlot.Poster, 0, token);
                    foreach (var cover in result.Covers.Take(3))
                    {
                        if (await connection.Thumbnail(cover, token) is not { } image) continue;
                        if (!token.IsCancellationRequested) poster.Source = matchPosters[match.Id] = image;
                        break;
                    }
                }
                finally { matchPosterSlots.Release(); }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (ex is IOException or HttpRequestException or JsonException) { }
        }
    }

    private Task Browse(uint id, bool fromSteam, string title)
    {
        if (client is not { } connection) return Task.CompletedTask;
        return Work("Loading artwork.", async token =>
        {
            var loaded = await connection.Covers(id, fromSteam, slot, 0, token);
            token.ThrowIfCancellationRequested();
            gameId = id;
            StopThumbnails();
            native = fromSteam;
            matchTitle = title;
            page = 0;
            hasMore = loaded.HasMore;
            browsing = true;
            sheet.Heading.Text = $"SteamGridDB · {ArtworkLabel} · {title}";
            sheet.Query.Visibility = Visibility.Collapsed;
            sheet.Rows.ItemsSource = null;
            sheet.Rows.ItemsPanel = coverPanel;
            sheet.Rows.ItemTemplate = null;
            ScrollViewer.SetVerticalScrollBarVisibility(sheet.Rows, ScrollBarVisibility.Disabled);
            ScrollViewer.SetHorizontalScrollBarVisibility(sheet.Rows, ScrollBarVisibility.Disabled);
            sheet.Rows.Focus();
            Prompt("A", "Preview");
            Prompt("X", null);
            Prompt("Y", "Find game");
            ShowCovers(loaded.Covers);
        });
    }

    private Task LoadPage(int target)
    {
        if (client is not { } connection) return Task.CompletedTask;
        var id = gameId;
        var fromSteam = native;
        return Work($"Loading artwork page {target + 1}.", async token =>
        {
            var loaded = await connection.Covers(id, fromSteam, slot, target, token);
            token.ThrowIfCancellationRequested();
            if (loaded.Covers.Length == 0 && !loaded.HasMore && target > page)
            {
                if (target == page + 1) hasMore = false;
                sheet.Status.Text = $"Page {page + 1} · No images on page {target + 1}.";
                return;
            }
            var selectedUrl = target == page && covers.ElementAtOrDefault(sheet.Rows.SelectedIndex) is { } selected
                ? selected.Url : null;
            page = target;
            hasMore = loaded.HasMore;
            ShowCovers(loaded.Covers, selectedUrl);
        }, target);
    }

    private void ShowCovers(SteamGridDb.Cover[] items, string? selectedUrl = null)
    {
        StopThumbnails();
        covers = items;
        thumbnails = CancellationTokenSource.CreateLinkedTokenSource(sheet.Lifetime.Token);
        sheet.Rows.ItemsSource = covers.Select(ThumbnailCard).ToArray();
        sheet.Rows.SelectedIndex = covers.Length > 0 ? Math.Max(0, Array.FindIndex(covers, cover => cover.Url == selectedUrl)) : -1;
        sheet.Status.Text = PageStatus();
    }

    private string PageStatus() => covers.Length > 0
        ? $"Page {page + 1} · D-pad or left stick to browse"
        : $"No images on page {page + 1} for {matchTitle}.";

    private FrameworkElement ThumbnailCard(SteamGridDb.Cover cover)
    {
        var art = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 0, 3) };
        var captionText = cover.Author?.Name ?? $"{cover.Width} × {cover.Height}";
        var caption = new TextBlock
        {
            Text = cover.MayAnimate ? $"Animated · {captionText}" : captionText,
            TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            FontSize = 13
        };
        var placeholder = new TextBlock
        {
            Text = "Loading…", FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center
        };
        var card = new DockPanel { Background = new SolidColorBrush(Color.FromArgb(54, 80, 100, 115)), ClipToBounds = true };
        AutomationProperties.SetName(card, $"Image by {caption.Text}, {cover.Width} by {cover.Height}");
        DockPanel.SetDock(caption, Dock.Bottom);
        card.Children.Add(caption);
        var media = new Grid { Children = { art, placeholder } };
        card.Children.Add(media);
        if (client is { } connection)
        {
            var token = thumbnails!.Token;
            if (cover.VideoThumbnail is { } video)
            {
                RoutedEventHandler? loaded = null;
                loaded = (_, _) =>
                {
                    media.Loaded -= loaded;
                    _ = LoadVideoThumbnail(connection, cover, video, media, art, placeholder, token);
                };
                media.Loaded += loaded;
            }
            else _ = LoadThumbnail(connection, cover, art, placeholder, token);
        }
        return card;
    }

    private async Task LoadVideoThumbnail(SteamGridDb connection, SteamGridDb.Cover cover, Uri video, Grid media,
        Image art, TextBlock placeholder, CancellationToken token)
    {
        if (token.IsCancellationRequested) return;
        if (await SteamGridVideoPreview.Play(media, video, PrepareThumbnailBrowser, token))
        {
            if (!token.IsCancellationRequested) placeholder.Visibility = Visibility.Collapsed;
            return;
        }
        if (!token.IsCancellationRequested) await LoadThumbnail(connection, cover, art, placeholder, token);
    }

    private Task<CoreWebView2Environment> PrepareThumbnailBrowser()
    {
        for (var owner = sheet.Owner; owner is not null; owner = owner.Owner)
            if (owner is LauncherWindow launcher) return launcher.PrepareVideoBrowser();

        if (thumbnailBrowser is null || thumbnailBrowser.IsFaulted)
            thumbnailBrowser = LauncherWindow.CreateVideoBrowser(settings);
        return thumbnailBrowser;
    }

    private static async Task LoadThumbnail(SteamGridDb connection, SteamGridDb.Cover cover, Image art, TextBlock placeholder, CancellationToken token)
    {
        try
        {
            var image = cover.MayAnimate && cover.Thumb == cover.Url
                ? null : await connection.Thumbnail(cover, token, animate: cover.MayAnimate);
            token.ThrowIfCancellationRequested();
            if (image is not null) Show(image);

            if (cover.MayAnimate && !AnimatedArtwork.HasAnimation(image))
            {
                var animated = await connection.AnimatedThumbnail(cover, token);
                token.ThrowIfCancellationRequested();
                if (animated is not null) Show(animated);
            }

            if (art.Source is null) placeholder.Text = "Preview unavailable";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }

        void Show(System.Windows.Media.Imaging.BitmapSource image)
        {
            if (AnimatedArtwork.HasAnimation(image)) AnimatedArtwork.Watch(art);
            art.Source = image;
            placeholder.Visibility = Visibility.Collapsed;
        }
    }

    private void StopThumbnails()
    {
        thumbnails?.Cancel();
        thumbnails?.Dispose();
        thumbnails = null;
    }

    private async Task Work(string message, Func<CancellationToken, Task> operation, int? targetPage = null)
    {
        if (sheet.Lifetime.IsCancellationRequested || sheet.Working && !(pendingPage.HasValue && targetPage.HasValue)) return;
        request?.Cancel();
        using var active = CancellationTokenSource.CreateLinkedTokenSource(sheet.Lifetime.Token);
        request = active;
        pendingPage = targetPage;
        retry = null;
        sheet.Working = true;
        sheet.Status.Text = message;
        sheet.ShowActivity(true);
        Prompt("B", "Cancel");
        UpdatePrompts();
        var token = active.Token;
        try { await operation(token).WaitAsync(token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            Fail("Request cancelled.");
        }
        catch (OperationCanceledException)
        {
            log.Write($"SteamGridDB timed out while {message.TrimEnd('.').ToLowerInvariant()}.");
            Fail("SteamGridDB timed out.");
        }
        catch (HttpRequestException ex)
        {
            var failure = SteamGridDb.RequestFailure(ex);
            log.Write($"SteamGridDB request failed ({ex.HttpRequestError}): {failure}");
            Fail(failure);
        }
        catch (JsonException)
        {
            log.Write("SteamGridDB returned an unreadable API response.");
            Fail("SteamGridDB returned an unreadable response.");
        }
        catch (SteamGridDb.InvalidKeyException ex)
        {
            if (IsCurrent()) sheet.Status.Text = ex.Message;
        }
        catch (IOException ex)
        {
            Fail(ex.Message);
        }
        catch (Exception ex) when (ex is NotSupportedException or FormatException or ArgumentException or InvalidOperationException or COMException)
        {
            Fail("SteamGridDB returned an image that could not be opened.");
        }
        finally
        {
            if (ReferenceEquals(request, active))
            {
                request = null;
                pendingPage = null;
                sheet.Working = false;
                sheet.ShowActivity(false);
                if (!sheet.Lifetime.IsCancellationRequested)
                {
                    Prompt("B", "Back");
                    UpdatePrompts();
                }
            }
        }

        bool IsCurrent() => ReferenceEquals(request, active) && !sheet.Lifetime.IsCancellationRequested;
        void Fail(string error)
        {
            if (!IsCurrent()) return;
            retry = () => Work(message, operation, targetPage);
            sheet.Status.Text = error + " Use Retry to try again.";
        }
    }

    private void UpdatePrompts()
    {
        var ready = !sheet.Working;
        foreach (var key in new[] { "A", "X", "Y", "View" }) sheet.PromptButtons[key].IsEnabled = ready;
        Prompt("Menu", retry is not null ? "Retry" : browsing ? "Reload" : null, ready);
        var paging = ready || pendingPage.HasValue;
        Prompt("LB", browsing ? "Previous page" : null, paging && (pendingPage ?? page) > 0);
        Prompt("RB", browsing ? "Next page" : null, paging && (hasMore || pendingPage.HasValue));
    }

    private void Prompt(string key, string? label, bool enabled = true)
    {
        var button = sheet.PromptButtons[key];
        button.Visibility = label is null ? Visibility.Collapsed : Visibility.Visible;
        button.Content = label;
        button.IsEnabled = enabled;
    }
}
