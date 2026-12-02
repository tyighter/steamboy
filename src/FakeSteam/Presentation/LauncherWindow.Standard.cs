using System.Windows;
using System.Windows.Threading;
using FakeSteam.Steam;
namespace FakeSteam.Presentation;
public partial class LauncherWindow
{
    private bool upperCollections;
    private bool standardBoxes = true;
    private bool standardSelector;
    private DispatcherTimer? memberCarouselFitTimer;
    private ThemeAssets? pendingMemberCoverRefresh;

    private void RenderStandardGameSelection(Game game, CarouselRow row, int index)
    {
        using var timing = performance.Measure("Standard game selection");
        performance.BeginInteraction();
        if (row == MembersRow && CarouselMotion.Enabled && !collectionOpening) DelayMemberCarouselFit();
        row.Select(index, true, animate: true);
        ShowMetadata(game, null);
        PositionHomeTitle();
        UpdateSelectionPreview();
        UpdatePrimaryActionLabels();
        QueueArtworkPrediction();
        _ = RefreshPrimaryAction();
    }

    private void DelayMemberCarouselFit()
    {
        if (memberCarouselFitTimer is null)
        {
            var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = CarouselMotion.Duration };
            timer.Tick += (_, _) =>
            {
                if (ThemeIndex == 0 && shelf == Shelf.Members && (collectionOpening || collectionClosing)) return;
                timer.Stop();
                var artwork = pendingMemberCoverRefresh;
                pendingMemberCoverRefresh = null;
                if (artwork is not null && ReferenceEquals(artwork, theme)) RefreshCoverArtwork();
                if (ThemeIndex == 0 && shelf == Shelf.Members && !settingsOpen && !detailsOpen) FitRows();
            };
            Closed += (_, _) => timer.Stop();
            memberCarouselFitTimer = timer;
        }
        // Keep the track steady while titles and descriptions with different heights cycle by.
        memberCarouselFitTimer.Stop();
        memberCarouselFitTimer.Start();
    }

    private void RefreshBackgroundCoverArtwork()
    {
        // Catalog matching and downloaded artwork can finish while the row is moving.
        if (ThemeIndex == 0 && shelf == Shelf.Members && (memberCarouselFitTimer?.IsEnabled == true || collectionOpening || collectionClosing))
        {
            pendingMemberCoverRefresh = theme;
            if (memberCarouselFitTimer?.IsEnabled != true) DelayMemberCarouselFit();
        }
        else
            RefreshCoverArtwork();
    }

    private Func<int, Task> PrepareStandardCovers(IReadOnlyList<Game> games, ThemeAssets assets)
    {
        var groups = library.Collections;
        var boxes = standardBoxes;
        return async index =>
        {
            var game = games[index];
            var title = MatchedTitle(game);
            try
            {
                await Task.Run(() => PrepareGameArtwork(game, assets, groups, boxes, title), closing.Token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.Write("Could not prepare carousel cover: " + ex.Message);
            }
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
    private int[] StandardCollectionIndices=>Enumerable.Range(0,library.Collections.Count).Where(i=>(theme?.Roles.IsConsole(library.Collections[i])??ConsoleCollections.IsConsole(library.Collections[i].Name))!=upperCollections).OrderBy(i=>library.Collections[i].Name,StringComparer.CurrentCultureIgnoreCase).ToArray();
    private int StandardCollectionPosition=>Array.IndexOf(StandardCollectionIndices,collectionIndex);
    private void ResetStandardCollections(){
        if(theme is null)return;
        var indices=StandardCollectionIndices;
        if(indices.Length>0&&!indices.Contains(collectionIndex))collectionIndex=indices[0];
        CollectionsRow.SetItems(indices.Length,true,i=>{var c=library.Collections[indices[i]];return GameCase.Create(c.Name,theme.CollectionImage(c),null,standardBoxes ? .14 : 0,square:true);},i=>library.Collections[indices[i]].Name,i=>OpenCollection(indices[i]));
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
