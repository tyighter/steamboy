using System.Windows;
using FakeSteam.Steam;
using FakeSteam.Windows;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private int xmbColumn, xmbGameIndex;
    private readonly Dictionary<string, int> xmbPositions = [];
    private bool xmbWired;
    private SteamCollection? xmbGridCollection;
    private SteamCollection[] XmbConsoles => theme is null ? [] : GroupedCollections().Consoles;
    private SteamCollection[] XmbCollections => theme is null ? library.Collections.ToArray() : GroupedCollections().General;
    private int XmbCollectionsColumn => XmbConsoles.Length + 1;
    private int XmbSettingsColumn => XmbCollectionsColumn + 1;
    private IReadOnlyList<Game> XmbGames => xmbGridCollection?.Games ?? (xmbColumn == 0 ? recent :
        XmbConsoles.ElementAtOrDefault(xmbColumn - 1)?.Games ?? []);
    private string XmbColumnKey => xmbColumn == 0 ? "recents" : xmbColumn == XmbCollectionsColumn ? "collections"
        : XmbConsoles.ElementAtOrDefault(xmbColumn - 1)?.Id ?? "settings";
    private int XmbItemCount => xmbGridCollection is null && xmbColumn == XmbCollectionsColumn ? XmbCollections.Length : XmbGames.Count;

    private void RenderXmb(bool animate)
    {
        var visible = xmbEnabled && !detailsOpen;
        XmbView.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (!visible || theme is null) return;
        xmbColumn = Math.Clamp(xmbColumn, 0, XmbSettingsColumn);
        if (xmbGridCollection is { } grid)
            xmbGridCollection = XmbCollections.FirstOrDefault(collection => collection.Id == grid.Id);
        xmbGameIndex = Math.Clamp(xmbGameIndex, 0, Math.Max(0, XmbItemCount - 1));
        if (!xmbWired)
        {
            xmbWired = true;
            XmbView.ColumnChosen += SelectXmbColumn;
            XmbView.GameChosen += index => { xmbGameIndex = index; SelectXmbItem(); };
            XmbView.VerticalStep += MoveXmbGame;
            XmbView.SettingsChosen += () => Execute(PadAction.Settings);
        }
        HomeScroll.Visibility = HomeTitleHost.Visibility = HoverLayer.Visibility = Visibility.Hidden;
        if (settingsOpen) return;
        PromptInput.SetKeyLabel(XmbAvatarButton, "X");
        XmbAvatarButton.IsEnabled = !busy;
        SceneSurface.Effect = null;
        var gridOpen = xmbGridCollection is not null;
        PreviousCollectionButton.Visibility = NextCollectionButton.Visibility = gridOpen ? Visibility.Collapsed : Visibility.Visible;
        PreviousCollectionButton.Content = "Previous category";
        NextCollectionButton.Content = "Next category";
        PreviousCollectionButton.IsEnabled = !busy && xmbColumn > 0;
        NextCollectionButton.IsEnabled = !busy && xmbColumn < XmbSettingsColumn;
        BackButton.Visibility = gridOpen ? Visibility.Visible : Visibility.Collapsed;
        PlayButton.Content = xmbColumn == XmbSettingsColumn ? "Settings" : "Open";
        PlayButton.IsEnabled = !busy && (XmbItemCount > 0 || xmbColumn == XmbSettingsColumn);
        var canEditCollection = CollectionToEdit is not null;
        SteamButton.Content = canEditCollection ? "Edit collection" : "Next initial";
        SteamButton.IsEnabled = canEditCollection || XmbGames.Count > 1;
        XmbView.ShowBoxes = XmbBoxesCheck.IsChecked == true;
        XmbView.ShowFeaturedMedia = cartridgeMediaEnabled && xmbColumn == 0 && !gridOpen;
        XmbView.AngledFeaturedMedia = StandardAnglesCheck.IsChecked == true;
        XmbView.VerticalSpacing = XmbSpacingSlider.Value / 100;
        XmbView.Update(theme, XmbConsoles, XmbGames, xmbColumn, xmbGameIndex,
            xmbColumn == XmbCollectionsColumn ? XmbCollections : null, xmbGridCollection, animate, DisplayMetadata, MatchedTitle);
    }

    private void SelectXmbColumn(int column)
    {
        if (xmbGridCollection is not null) return;
        column = Math.Clamp(column, 0, XmbSettingsColumn);
        if (column == xmbColumn) return;
        xmbPositions[XmbColumnKey] = xmbGameIndex;
        xmbColumn = column;
        xmbGameIndex = Math.Clamp(xmbPositions.GetValueOrDefault(XmbColumnKey), 0, Math.Max(0, XmbItemCount - 1));
        CancelHover();
        Render(true);
    }

    private void OpenXmbCollection(SteamCollection collection)
    {
        var console = Array.FindIndex(XmbConsoles, candidate => candidate.Id == collection.Id);
        xmbGridCollection = console < 0 ? collection : null;
        xmbColumn = console < 0 ? XmbCollectionsColumn : console + 1;
        xmbGameIndex = 0;
        Render(true);
    }

    private void SelectXmbItem()
    {
        if (xmbColumn == XmbSettingsColumn) Execute(PadAction.Settings);
        else if (xmbGridCollection is null && xmbColumn == XmbCollectionsColumn)
        {
            if (XmbCollections.ElementAtOrDefault(xmbGameIndex) is not { } collection) return;
            xmbPositions["collections"] = xmbGameIndex;
            OpenXmbCollection(collection);
        }
        else if (Selected is not null) OpenGameDetails();
    }

    private void MoveXmbGame(int step)
    {
        if (XmbItemCount == 0) return;
        xmbGameIndex = Math.Clamp(xmbGameIndex + step, 0, XmbItemCount - 1);
        if (xmbGridCollection is null) xmbPositions[XmbColumnKey] = xmbGameIndex;
        XmbView.ScrollDirection = Math.Sign(step);
        Render(true);
    }

    internal static int NextAlphabeticIndex(IReadOnlyList<Game> games,int selected,int step){if(games.Count<2)return selected;char Initial(Game game){var name=game.Name.TrimStart();return name.Length>0?char.ToUpperInvariant(name[0]):'#';}var letters=games.Select(Initial).Distinct().Order().ToArray();var current=Initial(games[Math.Clamp(selected,0,games.Count-1)]);var next=letters[(Array.IndexOf(letters,current)+step+letters.Length)%letters.Length];for(int i=0;i<games.Count;i++)if(Initial(games[i])==next)return i;return selected;}
    private void JumpXmbLetter(int step)
    {
        if (XmbGames.Count < 2) return;
        xmbGameIndex = NextAlphabeticIndex(XmbGames, xmbGameIndex, step);
        if (xmbGridCollection is null) xmbPositions[XmbColumnKey] = xmbGameIndex;
        Render(true);
    }

    private bool NavigateXmb(PadAction action)
    {
        var inGrid = xmbGridCollection is not null;
        switch (action)
        {
            case PadAction.X:
                if (EditHorizonAvatar(this)) Render(false);
                return true;
            case PadAction.Steam: JumpXmbLetter(1); return true;
            case PadAction.Refresh: JumpXmbLetter(-1); return true;
            case PadAction.Previous: if (inGrid) MoveXmbGame(-1); else SelectXmbColumn(xmbColumn - 1); return true;
            case PadAction.Next: if (inGrid) MoveXmbGame(1); else SelectXmbColumn(xmbColumn + 1); return true;
            case PadAction.Up: MoveXmbGame(inGrid ? -XmbView.GridColumns : -1); return true;
            case PadAction.Down: MoveXmbGame(inGrid ? XmbView.GridColumns : 1); return true;
            case PadAction.Play: SelectXmbItem(); return true;
            case PadAction.Exit:
                if (inGrid)
                {
                    xmbGridCollection = null;
                    xmbGameIndex = xmbPositions.GetValueOrDefault("collections");
                    Render(true);
                }
                return true;
            case PadAction.Details: SelectXmbColumn(xmbColumn + 1); return true;
            case PadAction.AddTrailer: SelectXmbColumn(xmbColumn - 1); return true;
            default: return false;
        }
    }

    private void XmbAvatarClicked(object sender, RoutedEventArgs e) => Execute(PadAction.X);
}
