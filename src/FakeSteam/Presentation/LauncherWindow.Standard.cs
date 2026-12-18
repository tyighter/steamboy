using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using FakeSteam.Steam;
namespace FakeSteam.Presentation;
public partial class LauncherWindow
{
    private const double StandardHomeLift = 20;
    private bool upperCollections;
    private bool standardBoxes = true;
    private bool standardSelector;
    private DispatcherTimer? memberCoverRefreshTimer;
    private ThemeAssets? pendingMemberCoverRefresh;

    private sealed record TitleTransition(Rect From)
    {
        public TimeSpan? Started { get; set; }
    }

    private TitleTransition? titleTransition;
    private Shelf? displayedTitleShelf;

    private Rect TitleBounds() => new(.5, .5, Math.Max(0, HomeTitleGlass.ActualWidth - 1),
        Math.Max(0, HomeTitleGlass.ActualHeight - 1));

    private void PrepareTitleTransition(bool changed)
    {
        var sameShelf = displayedTitleShelf == shelf;
        displayedTitleShelf = shelf;
        if (!sameShelf || ThemeIndex != 0 || !startupComplete || settingsOpen || detailsOpen ||
            desktopMode || !HomeTitleHost.IsVisible || !CarouselMotion.Enabled || HomeTitleShape.Rect.IsEmpty)
        {
            if (titleTransition is not null) FinishTitleTransition();
            return;
        }
        if (!changed) return;

        // Retain only one outgoing set of glyphs, including the Viewbox scale.
        // Rapid repeats can replace the incoming title before it becomes visible.
        if (HomeTitleGlass.Opacity >= .5 && HomeTitleGlass.IsArrangeValid)
        {
            var drawing = new DrawingGroup();
            using (var context = drawing.Open())
            {
                context.DrawRectangle(Brushes.Transparent, null, new Rect(HomeTitleGlass.RenderSize));
                foreach (var line in new[] { GameTitle, Details, Description })
                {
                    if (!line.IsVisible || VisualTreeHelper.GetDrawing(line) is not { } glyphs) continue;
                    context.PushTransform((Transform)line.TransformToAncestor(HomeTitleGlass));
                    context.DrawDrawing(glyphs);
                    context.Pop();
                }
            }
            PreviousHomeTitle.Source = new DrawingImage(drawing);
        }
        if (PreviousHomeTitle.Source is null) return;
        titleTransition = new(HomeTitleShape.Rect);
        PreviousHomeTitle.Clip = HomeTitleGlass.Clip = HomeTitleShape;
        PreviousHomeTitle.Opacity = 1;
        HomeTitleGlass.Opacity = 0;
    }

    private void RenderTitleTransition(TimeSpan frame)
    {
        if (titleTransition is not { } transition) return;
        transition.Started ??= frame;
        var elapsed = (frame - transition.Started.Value).TotalMilliseconds;
        if (elapsed >= 240 || !CarouselMotion.Enabled || !HomeTitleHost.IsVisible)
            FinishTitleTransition();
        else
        {
            var from = transition.From;
            var to = TitleBounds();
            // Expand early for incoming text, contract later as the old line fades.
            var progress = elapsed / 240;
            var expand = CarouselMotion.Ease.Ease(progress);
            var shrink = progress * progress * (3 - 2 * progress);
            double Resize(double a, double b) => a + (b - a) * (b > a ? expand : shrink);
            HomeTitleShape.Rect = new Rect(.5, .5, Resize(from.Width, to.Width), Resize(from.Height, to.Height));
            var fade = Math.Min(1, elapsed / 150);
            HomeTitleGlass.Opacity = fade * fade * (3 - 2 * fade);
            PreviousHomeTitle.Opacity = 1 - HomeTitleGlass.Opacity;
        }
        PositionHomeTitle();
    }

    private void FinishTitleTransition()
    {
        titleTransition = null;
        HomeTitleShape.Rect = TitleBounds();
        HomeTitleGlass.Opacity = 1;
        PreviousHomeTitle.Source = null;
        PreviousHomeTitle.Clip = HomeTitleGlass.Clip = null;
    }

    private void RenderStandardGameSelection(Game game, CarouselRow row, int index)
    {
        using var timing = performance.Measure("Standard game selection");
        performance.BeginInteraction();
        if (row == MembersRow && CarouselMotion.Enabled && !collectionOpening) DelayMemberCoverRefresh();
        row.Select(index, true, animate: true);
        if (ExpansiveWallpaper) FrameWallpaper();
        ShowMetadata(game, null);
        PositionHomeTitle();
        UpdateSelectionPreview();
        UpdatePrimaryActionLabels();
        QueueArtworkPrediction();
        _ = RefreshPrimaryAction();
    }

    private void DelayMemberCoverRefresh()
    {
        if (memberCoverRefreshTimer is null)
        {
            var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = CarouselMotion.Duration };
            timer.Tick += (_, _) =>
            {
                if (ThemeIndex == 0 && shelf == Shelf.Members && (collectionOpening || collectionClosing)) return;
                timer.Stop();
                var artwork = pendingMemberCoverRefresh;
                pendingMemberCoverRefresh = null;
                if (artwork is not null && ReferenceEquals(artwork, theme)) RefreshCoverArtwork();
            };
            Closed += (_, _) => timer.Stop();
            memberCoverRefreshTimer = timer;
        }
        memberCoverRefreshTimer.Stop();
        memberCoverRefreshTimer.Start();
    }

    private void RefreshBackgroundCoverArtwork()
    {
        // Catalog matching and downloaded artwork can finish while the row is moving.
        if (ThemeIndex == 0 && shelf == Shelf.Members && (memberCoverRefreshTimer?.IsEnabled == true || collectionOpening || collectionClosing))
        {
            pendingMemberCoverRefresh = theme;
            if (memberCoverRefreshTimer?.IsEnabled != true) DelayMemberCoverRefresh();
        }
        else
            RefreshCoverArtwork();
    }

    // Leave capacity for WPF composition and video while decoding large case textures.
    private readonly SemaphoreSlim coverWorkers = new(2, 2);

    private Task<PreparedCover?> PrepareCollectionCover(SteamCollection collection, ThemeAssets assets,
        bool boxes, CancellationToken token) => PrepareCover(() => new(collection.Name, assets.CollectionImage(collection),
            null, boxes ? .14 : 0, true, 0, false, false, "", null, false, null, null, false, default, 0), token);

    private async Task<PreparedCover?> PrepareCover(Func<GameCase.CaseKey> key, CancellationToken token)
    {
        await coverWorkers.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                gameMedia.BackgroundAllowed.Wait(token);
                return GameCase.PrepareVisual(key());
            }, token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.Write("Could not prepare carousel cover: " + ex.Message);
            return null;
        }
        finally { coverWorkers.Release(); }
    }

    private Func<int, Task<PreparedCover?>> PrepareStandardCovers(IReadOnlyList<Game> games, ThemeAssets assets,
        SteamCollection? collection = null, CancellationToken? cancellation = null)
    {
        var groups = library.Collections;
        var boxes = standardBoxes;
        var token = cancellation ?? closing.Token;
        return index =>
        {
            var game = games[index];
            var title = MatchedTitle(game);
            return PrepareCover(() => GameBoxKey(game, assets, groups, boxes, title, collection), token);
        };
    }

    private void ApplyStandardCarouselOptions()
    {
        var angles = StandardAnglesCheck.IsChecked == true;
        StandardBoxesCheck.IsEnabled = angles;
        standardBoxes = angles && StandardBoxesCheck.IsChecked == true;
        standardSelector = StandardSelectorCheck.IsChecked == true;
        var spacing = CoverSpacingSlider.Value / 100;
        Cases.SetAppearance(angles, standardSelector, spacing);
        CollectionsRow.SetAppearance(angles, standardSelector, spacing);
        MembersRow.SetAppearance(angles, standardSelector, spacing);
    }

    private void StandardAppearanceChanged(object sender, RoutedEventArgs e)
    {
        if (!effectSettingsReady) return;
        if (StandardAnglesCheck.IsChecked != true && StandardBoxesCheck.IsChecked == true)
        {
            StandardBoxesCheck.IsChecked = false;
            return;
        }
        var previous = standardBoxes;
        ApplyStandardCarouselOptions();
        var rebuild = previous != standardBoxes;
        if (rebuild && theme is not null)
        {
            CancelHover();
            artworkIdle.Stop();
            artworkPrediction?.Cancel();
            CancelCollectionPreparation();
            collectionOpenSequence++;
            collectionOpening = false;
            MembersRow.Progressive = CollectionsRow.Progressive = false;
            ResetRecent(recent.ElementAtOrDefault(recentIndex)?.Key);
            ResetStandardCollections();
            memberRowAssets = null;
            ResetMembers(false);
        }
        Render(false);
        effectSaveTimer.Stop();
        effectSaveTimer.Start();
    }
    private readonly Dictionary<bool,int> standardGroups=[];
    private readonly Dictionary<string,int> standardMembers=[];
    private int[] StandardCollectionIndices => upperCollections ? GroupedCollections().SortedGeneralIndices : GroupedCollections().SortedConsoleIndices;
    private int StandardCollectionPosition=>Array.IndexOf(StandardCollectionIndices,collectionIndex);
    private void ResetStandardCollections(){
        if(theme is null)return;
        var indices=StandardCollectionIndices;
        if(indices.Length>0&&!indices.Contains(collectionIndex))collectionIndex=indices[0];
        var assets = theme;
        var collections = BrowseCollections;
        CollectionsRow.PrepareEnteringTile = i => PrepareCollectionCover(collections[indices[i]], assets, standardBoxes, closing.Token);
        CollectionsRow.SetItems(indices.Length,true,i=>{var c=BrowseCollections[indices[i]];return GameCase.Create(c.Name,theme.CollectionImage(c),null,standardBoxes ? .14 : 0,square:true);},i=>BrowseCollections[indices[i]].Name,i=>OpenCollection(indices[i]));
        var parent=CollectionsPage.Parent as System.Windows.Controls.Panel;
        var host=upperCollections?UpperCollectionsHost:LowerCollectionsHost;
        if(parent!=host){parent?.Children.Remove(CollectionsPage);host.Children.Add(CollectionsPage);}
    }
    private void EnterStandardCollections(bool upper){
        standardGroups[upperCollections]=collectionIndex;
        if(openCollection is {} opened)standardMembers[opened.Id]=memberIndex;
        MembersRow.Progressive=CollectionsRow.Progressive=false;
        upperCollections=upper;collectionIndex=standardGroups.GetValueOrDefault(upper,0);openCollection=null;collectionOpenSequence++;collectionOpening=false;ResetMembers(false);
        var indices=StandardCollectionIndices;
        if(indices.Length==0){shelf=Shelf.Recent;return;}
        if(!indices.Contains(collectionIndex))collectionIndex=indices[0];
        ResetStandardCollections();shelf=Shelf.Collections;
    }
    private void StepStandardCollection(int step){
        var indices=StandardCollectionIndices;if(indices.Length==0)return;
        var current=Math.Max(0,Array.IndexOf(indices,collectionIndex));
        OpenCollection(indices[(current+step+indices.Length)%indices.Length]);
    }
}
