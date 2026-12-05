using FakeSteam.Steam;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private IReadOnlyDictionary<string, SteamCollection> steamCollectionLabels = new Dictionary<string, SteamCollection>();
    private sealed record CollectionGroups(SteamCollection[] Consoles, SteamCollection[] General,
        int[] SortedConsoleIndices, int[] SortedGeneralIndices);
    private CollectionGroups? collectionGroups;
    private IReadOnlyList<SteamCollection>? groupedCollections;
    private CollectionRoles? groupingRoles;
    private SteamLibrary? browseSource;
    private CollectionRoles? browseRoles;
    private IReadOnlyList<SteamCollection> browseProjection = [];
    private IReadOnlyList<SteamCollection> BrowseCollections
    {
        get
        {
            if (!mergePcCollections) return library.Collections;
            var roles = theme?.Roles;
            if (ReferenceEquals(browseSource, library) && ReferenceEquals(browseRoles, roles)) return browseProjection;
            browseSource = library;
            browseRoles = roles;
            return browseProjection = ProjectPcCollections(library, roles);
        }
    }

    private static IReadOnlyList<SteamCollection> ProjectPcCollections(SteamLibrary snapshot, CollectionRoles? roles)
    {
        bool PcGroup(SteamCollection collection) => collection.IsInstalledSteam ||
            (roles?.Platform(collection) ?? ConsoleCollections.Key(collection.SteamName ?? collection.Name)) is "steam" or "nonsteam" or EpicLibrary.Key;
        var pcGames = snapshot.Games.Where(game => !game.IsShortcut || game.EpicAppId is not null)
            .Concat(snapshot.Collections.Where(PcGroup).SelectMany(collection => collection.Games))
            .DistinctBy(game => game.Key).OrderBy(game => game.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        var other = snapshot.Collections.Where(collection => !PcGroup(collection));
        return pcGames.Length == 0 ? other.ToArray() : other.Prepend(new SteamCollection(SteamCollection.PcGamesId, "PC Games", pcGames)
            { ConsolePlatform = "pc" }).ToArray();
    }

    private CollectionGroups GroupedCollections()
    {
        var groups = BrowseCollections;
        var roles = theme?.Roles;
        if (collectionGroups is not null && ReferenceEquals(groupedCollections, groups) && ReferenceEquals(groupingRoles, roles))
            return collectionGroups;

        var consoles = new List<int>();
        var general = new List<int>();
        for (var index = 0; index < groups.Count; index++)
        {
            var isConsole = roles?.IsConsole(groups[index]) ?? ConsoleCollections.IsConsole(groups[index].Name);
            (isConsole ? consoles : general).Add(index);
        }
        groupedCollections = groups;
        groupingRoles = roles;
        return collectionGroups = new(consoles.Select(index => groups[index]).ToArray(), general.Select(index => groups[index]).ToArray(),
            Sort(consoles), Sort(general));

        int[] Sort(IEnumerable<int> indices) => indices.OrderBy(index => groups[index].Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    private SteamLibrary ProjectCollectionLabels(SteamLibrary snapshot, CollectionRoles roles)
    {
        var localNames = ConsolePreferences.Load(settings, snapshot.UserDirectory).ApplyNames(snapshot, roles);
        return new CollectionEdits(settings, snapshot.UserDirectory).ApplyNames(localNames, roles);
    }

    private async Task RefreshCollectionLabels(bool rolesChanged = false)
    {
        while (libraryRefreshing || busy) await Task.Delay(100, closing.Token);
        if (theme is not { } assets) return;

        var snapshot = library;
        var unlabelled = snapshot with
        {
            Collections = snapshot.Collections.Select(collection => steamCollectionLabels.TryGetValue(collection.Id, out var original)
                ? collection with { Name = original.Name, SteamName = original.SteamName, ConsolePlatform = original.ConsolePlatform }
                : collection with { Name = collection.SteamName ?? collection.Name }).ToArray()
        };
        var roles = rolesChanged ? new CollectionRoles(settings) : assets.Roles;
        var projected = ProjectCollectionLabels(unlabelled, roles);
        UpdateCollectionSnapshot(projected.Collections, rolesChanged ? roles : null);
        if (!rolesChanged)
        {
            RefreshCollectionArtwork();
            return;
        }
        assets.CollectionRevision++;
        if (ThemeIndex == 0) ResetStandardCollections();
        await RefreshEditedArtwork();
    }

    private void UpdateCollectionSnapshot(IReadOnlyList<SteamCollection> collections, CollectionRoles? replacementRoles = null, bool? mergePc = null)
    {
        var standardId = SelectedCollection?.Id;
        var openId = openCollection?.Id;
        var memberKey = openCollection?.Games.ElementAtOrDefault(memberIndex)?.Key;
        var xmbGridId = xmbGridCollection?.Id;
        var xmbConsoles = XmbConsoles;
        var xmbConsoleId = xmbConsoles.ElementAtOrDefault(xmbColumn - 1)?.Id;
        var xmbOnCollections = xmbColumn == xmbConsoles.Length + 1;
        var xmbOnSettings = xmbColumn == xmbConsoles.Length + 2;
        var xmbSelectedId = xmbOnCollections && xmbGridId is null ? XmbCollections.ElementAtOrDefault(xmbGameIndex)?.Id : null;
        var bladeId = BrowseCollections.ElementAtOrDefault(bladesInCollection ? bladesCollection : bladesFocus)?.Id;
        var horizonId = HorizonInFolder ? null : HorizonFolders.ElementAtOrDefault(horizonIndex)?.Id;

        library = library with { Collections = collections };
        if (mergePc is { } enabled) mergePcCollections = enabled;
        var pc = mergePcCollections ? ProjectPcCollections(library, replacementRoles ?? theme?.Roles)
            .FirstOrDefault(collection => collection.Id == SteamCollection.PcGamesId) : null;
        theme?.UpdateArtworkCollections(collections, new CollectionEdits(settings, library.UserDirectory), replacementRoles, pc);
        collections = BrowseCollections;
        collectionIndex = IndexOf(collections, standardId, collectionIndex);
        openCollection = Find(openId);
        if (shelf == Shelf.Members && openCollection is null) shelf = Shelf.Collections;
        if (openCollection is { } members)
        {
            var memberPosition = members.Games.ToList().FindIndex(game => game.Key == memberKey);
            memberIndex = memberPosition >= 0 ? memberPosition : Math.Clamp(memberIndex, 0, Math.Max(0, members.Games.Count - 1));
        }
        if (replacementRoles is not null && shelf == Shelf.Members && openCollection is { } open)
        {
            upperCollections = !replacementRoles.IsConsole(open);
            collectionIndex = IndexOf(collections, open.Id, collectionIndex);
        }
        xmbGridCollection = Find(xmbGridId);
        if (xmbOnCollections) xmbColumn = XmbCollectionsColumn;
        if (xmbOnSettings) xmbColumn = XmbSettingsColumn;
        if (xmbConsoleId is not null)
        {
            var consoles = XmbConsoles;
            var index = Array.FindIndex(consoles, collection => collection.Id == xmbConsoleId);
            if (index >= 0) xmbColumn = index + 1;
            else if (Find(xmbConsoleId) is { } formerConsole)
            {
                xmbColumn = consoles.Length + 1;
                xmbGridCollection = formerConsole;
            }
            else xmbColumn = 0;
        }
        if (xmbGridCollection is { } grid && XmbConsoles.Any(collection => collection.Id == grid.Id))
        {
            xmbColumn = Array.FindIndex(XmbConsoles, collection => collection.Id == grid.Id) + 1;
            xmbGridCollection = null;
        }
        if (xmbSelectedId is not null) xmbGameIndex = IndexOf(XmbCollections, xmbSelectedId, xmbGameIndex);
        if (bladesPage == 0)
        {
            if (bladesInCollection && Find(bladeId) is null) bladesInCollection = false;
            if (bladesInCollection) bladesCollection = IndexOf(collections, bladeId, bladesCollection);
            else bladesFocus = IndexOf(collections, bladeId, bladesFocus);
        }
        if (horizonId is not null) horizonIndex = IndexOf(HorizonFolders, horizonId, horizonIndex);
        adventure?.UseCollections(collections);

        SteamCollection? Find(string? id) => id is null ? null : collections.FirstOrDefault(collection => collection.Id == id);
        static int IndexOf(IReadOnlyList<SteamCollection> items, string? id, int fallback)
        {
            for (var index = 0; index < items.Count; index++)
                if (items[index].Id == id) return index;
            return Math.Clamp(fallback, 0, Math.Max(0, items.Count - 1));
        }
    }

    private void RefreshCollectionArtwork()
    {
        if (theme is not { } assets) return;
        using var timing = performance.Measure("Refresh collection artwork");
        assets.CollectionRevision++;
        if (ThemeIndex == 0) ResetStandardCollections();
        Render(false);
    }
}
