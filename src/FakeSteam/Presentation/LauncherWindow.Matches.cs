using FakeSteam.Steam;
﻿using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FakeSteam.Windows;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private sealed record MatchRow(LaunchBoxMedia.MatchCandidate Candidate, string CurrentLabel,
        Task<Dictionary<uint, LaunchBoxMedia.Entry>> Artwork, CancellationToken Token);
    private CancellationTokenSource? matchRequest;
    private CancellationTokenSource? matchPosters;
    private LaunchBoxMedia.MatchCandidate[] matchCatalog = [];
    private Game? matchGame;
    private bool savingMatch;

    private void ChooseMatchClicked(object sender, RoutedEventArgs e) => _ = ChooseMatch();
    private void CancelMatchClicked(object sender, RoutedEventArgs e) => CloseMatchPicker();

    private void MatchDoubleClicked(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement(MatchCandidates, source) is ListBoxItem) _ = ChooseMatch();
    }

    private async Task OpenMatchPicker()
    {
        if (settingsOpen || busy || matchRequest is not null || Selected is not { } game) return;
        var request = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
        matchRequest = request;
        var token = request.Token;
        matchGame = game;
        StopGalleryMovie();
        CancelTrailerPreparation();
        MatchGameTitle.Text = game.Name;
        PromptInput.SetKeyLabel(MatchKeyboardButton, "F4");
        MatchStatus.Text = "Finding matches in LaunchBox…";
        MatchPicker.Visibility = Visibility.Visible;
        DetailsPanel.IsEnabled = false;
        MatchCandidates.Focus();
        try
        {
            var games = await gameMedia.LaunchBox.Candidates(token);
            if (token.IsCancellationRequested) return;
            matchCatalog = games;
            MatchSearch.IsEnabled = true;
            FilterMatches();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Xml.XmlException)
        {
            if (token.IsCancellationRequested) return;
            log.Write($"Could not list LaunchBox matches: {ex.Message}");
            MatchStatus.Text = "The LaunchBox catalog could not be opened.";
        }
    }

    private void MatchSearchChanged(object sender, TextChangedEventArgs e) => FilterMatches();

    private void MatchKeyboardClicked(object sender, RoutedEventArgs e) => OpenMatchKeyboard();

    private void OpenMatchKeyboard()
    {
        if (savingMatch || !MatchSearch.IsEnabled || matchRequest is not { } request) return;
        var sheet = new ControllerSheet(this, "Search LaunchBox titles", ThemeIndex, search: true, argumentKeyboard: true);
        sheet.Query.Text = MatchSearch.Text;
        sheet.SetRows(["Search"]);
        sheet.Loaded += (_, _) => sheet.OpenKeyboard();
        string? query = null;
        sheet.Chosen += _ => AcceptQuery();
        sheet.KeyboardAccepted += AcceptQuery;
        sheet.ShowDialog();
        pad.Reset();
        if (!ReferenceEquals(matchRequest, request)) return;
        if (query is not null) MatchSearch.Text = query;
        MatchCandidates.Focus();

        void AcceptQuery() { query = sheet.Query.Text; sheet.Close(); }
    }

    private void FilterMatches()
    {
        if (matchGame is not { } game || !MatchSearch.IsEnabled) return;
        var query = MatchSearch.Text.Trim();
        var current = gameMedia.LaunchBox.Get(game)?.DatabaseId;
        var matches = LaunchBoxMedia.RankCandidates(matchCatalog, query.Length == 0 ? game.Name : query,
            theme?.CatalogPlatform(game).Platform ?? "", query.Length == 0 ? current : null);
        Cancel(ref matchPosters);
        var posters = matchPosters = CancellationTokenSource.CreateLinkedTokenSource(matchRequest!.Token);
        var artwork = matches.Length == 0 ? Task.FromResult(new Dictionary<uint, LaunchBoxMedia.Entry>())
            : gameMedia.LaunchBox.PreviewMatches(matches.Select(candidate => candidate.Id).ToArray(), posters.Token);
        MatchCandidates.ItemsSource = matches.Select(candidate =>
            new MatchRow(candidate, current == candidate.Id ? "Current match" : "", artwork, posters.Token)).ToArray();
        MatchCandidates.SelectedIndex = matches.Length > 0 ? 0 : -1;
        if (MatchCandidates.SelectedItem is { } selected) MatchCandidates.ScrollIntoView(selected);
        MatchStatus.Text = matches.Length > 0 ? "" : "No matches found. Try another title.";
        ChooseMatchButton.IsEnabled = matches.Length > 0;
    }

    private async void MatchPosterLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Image { DataContext: MatchRow row } image) return;
        image.Source = null;
        try
        {
            var entries = await row.Artwork;
            if (row.Token.IsCancellationRequested ||
                entries.GetValueOrDefault(row.Candidate.Id)?.Artwork?.GetValueOrDefault(SteamArtworkSlot.Poster)
                    ?.FirstOrDefault() is not { } poster) return;
            var bitmap = await gameMedia.GalleryImage(new MediaItem(row.Candidate.Name, poster, poster), true, row.Token);
            if (!row.Token.IsCancellationRequested && ReferenceEquals(image.DataContext, row)) image.Source = bitmap;
        }
        catch (OperationCanceledException) when (row.Token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException or ArgumentException)
        { log.Write($"Could not load LaunchBox poster for {row.Candidate.Id}: {ex.Message}"); }
    }

    private bool NavigateMatchPicker(PadAction action)
    {
        if (savingMatch) return true;
        switch (action)
        {
            case PadAction.Settings:
                CloseMatchPicker(resumeTrailer: false);
                return false;
            case PadAction.Exit:
            case PadAction.Steam:
                CloseMatchPicker();
                break;
            case PadAction.Up:
            case PadAction.Down:
                var count = MatchCandidates.Items.Count;
                if (count == 0) break;
                MatchCandidates.Focus();
                MatchCandidates.SelectedIndex = Math.Clamp(MatchCandidates.SelectedIndex +
                    (action == PadAction.Up ? -1 : 1), 0, count - 1);
                MatchCandidates.ScrollIntoView(MatchCandidates.SelectedItem);
                break;
            case PadAction.Play:
                _ = ChooseMatch();
                break;
            case PadAction.X:
                OpenMatchKeyboard();
                break;
        }
        return true;
    }

    private async Task ChooseMatch()
    {
        if (savingMatch || matchRequest is not { } request || matchGame is not { } game ||
            MatchCandidates.SelectedItem is not MatchRow row) return;
        var token = request.Token;
        savingMatch = true;
        MatchCandidates.IsEnabled = MatchSearch.IsEnabled = ChooseMatchButton.IsEnabled = false;
        MatchStatus.Text = "Applying match…";
        try
        {
            LaunchBoxMedia.Entry? entry;
            using (BeginArtworkActivity("Reading the LaunchBox match…"))
                entry = await gameMedia.LaunchBox.PreviewMatch(row.Candidate.Id, token);
            if(token.IsCancellationRequested)return;
            var confirm=new ControllerSheet(this,"Preview match / "+row.Candidate.Name,ThemeIndex);confirm.SetRows(["Use this match","Keep looking"]);confirm.Status.Text=row.Candidate.Label+"\n\n"+(entry?.Metadata.Description is {} description?description[..Math.Min(750,description.Length)]:"No synopsis available.");var use=false;confirm.Chosen+=i=>{use=i==0;confirm.Close();};confirm.ShowDialog();pad.Reset();if(!use){MatchStatus.Text="Choose another candidate.";return;}
            if (entry is null) throw new InvalidDataException("That match is no longer available in the LaunchBox catalog.");
            using var activity = BeginArtworkActivity("Saving the LaunchBox match…");
            await gameMedia.LaunchBox.SavePreviewedMatch(game, entry, token);
            if (token.IsCancellationRequested) return;
            CloseMatchPicker(resumeTrailer: false);
            if (detailsOpen && detailGame?.Key == game.Key)
            {
                RestoreDetailsInput();
                ApplyDetailsMetadata(game, entry.Metadata);
                DetailStatus.Text = "Match saved. Syncing artwork to Steam…";
                ClearDetailsMedia();
                MediaGallery.Visibility = GalleryFrame.Visibility = Visibility.Hidden;
                TrailerButton.Visibility = Visibility.Collapsed;
                MediaStatus.Text = "Loading screenshots and trailers…";
                MediaStatus.Visibility = Visibility.Visible;
                _ = LoadDetailsMedia(game, autoplay: false);
            }
            else Render(false);
            _ = FinishMatchArtwork(game, entry);
            if (automaticCoverOverlays) QueueMatchedArtworkRefresh();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Xml.XmlException)
        {
            if (token.IsCancellationRequested) return;
            log.Write($"Could not apply LaunchBox match: {ex.Message}");
            MatchStatus.Text = "The match could not be saved. Try again.";
        }
        finally
        {
            savingMatch = false;
            if (!token.IsCancellationRequested)
            {
                MatchCandidates.IsEnabled = MatchSearch.IsEnabled = ChooseMatchButton.IsEnabled = true;
                MatchCandidates.Focus();
            }
        }
    }

    private async Task FinishMatchArtwork(Game game, LaunchBoxMedia.Entry entry)
    {
        try { await StartMatchedArtwork(game, entry, closing.Token); }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException
            or NotSupportedException or FormatException or System.Runtime.InteropServices.ExternalException)
        {
            log.Write($"Could not sync LaunchBox artwork for {game.Key}: {ex.Message}");
            if (!closing.IsCancellationRequested && IsCurrentArtworkMatch(game, entry.DatabaseId) && detailGame?.Key == game.Key &&
                DetailStatus.Text == "Match saved. Syncing artwork to Steam…")
                DetailStatus.Text = "Match saved. Artwork could not sync to Steam.";
        }
    }

    private void CloseMatchPicker(bool resumeTrailer = true)
    {
        if (matchRequest is null || resumeTrailer && savingMatch) return;
        Cancel(ref matchRequest);
        Cancel(ref matchPosters);
        MatchPicker.Visibility = Visibility.Collapsed;
        DetailsPanel.IsEnabled = true;
        matchGame = null;
        matchCatalog = [];
        MatchSearch.IsEnabled = false;
        MatchSearch.Clear();
        MatchCandidates.ItemsSource = null;
        MatchCandidates.IsEnabled = true;
        ChooseMatchButton.IsEnabled = false;
        if (resumeTrailer && !detailsOpen) UpdateSelectionPreview();
        else if (resumeTrailer)
        {
            RestoreDetailsInput();
            ResumeDetailTrailer();
        }
    }
}
