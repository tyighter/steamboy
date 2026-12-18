using System.ComponentModel;
using System.Diagnostics;

using System.Windows;

using System.Windows.Controls;

using System.Text.Json;

using System.Windows.Input;

using System.Windows.Interop;

using System.Windows.Media;

using System.Windows.Threading;

using FakeSteam.Steam;

using FakeSteam.Windows;



namespace FakeSteam.Presentation;



public partial class LauncherWindow : Window

{

    internal event EventHandler? StartupReady;

    private bool startupComplete;
    private const string LibraryBrowseHint = "D-pad or left stick to browse";

    internal bool ExitResident;

    private bool initialized;

    private readonly Settings settings;
    private readonly LibraryVisibility libraryVisibility;

    private readonly LauncherLog log;

    private readonly SteamClient steam;

    private readonly GameSession session;

    private readonly DispatcherTimer inputTimer = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(16) };

    private readonly DispatcherTimer focusReturnTimer = new() { Interval = TimeSpan.FromMilliseconds(125) };



    private readonly Gamepad pad = new();

    private readonly NavigationSound navigationSound = new();

    private readonly NavigationSound dialogueSound = new(tink: true);

    private readonly CancellationTokenSource closing = new();

    private SteamLibrary library = new(null, [], []);

    private ThemeAssets? theme;

    private enum Shelf { Recent, Collections, Members }

    private enum SettingsRow { Theme, DesktopMode, StandardBoxes, StandardAngles, StandardSelector, CoverSpacing, XmbBoxes, XmbSpacing, BladesGem, BladesOpacity, BladesOpaqueSides, BladesWhiteText, AdventureHD2D, AdventurePixelDetail, RecentCount, CoverOverlays, CartridgeMedia, PcCoverOverlays, MergePcCollections, SpineWidth, StaticWallpaper, Wallpaper, WallpaperMode, WallpaperAlignment, WallpaperRandomStart, WallpaperAudio, HomeTrailers, TrailerCache, TrailerDelay, DiscStrength, CartridgeStrength, CartridgeTilt, ThemeSounds, AdventureAmbience, ScreenshotInterval, ScreenshotCleanup, ControllerSetup, LibraryTools, HiddenGames, SyncLibraryArtwork, ScanSpines, ShortcutFolder, ScanShortcuts, AddShortcut, RecompGames, EpicGames, NoSteamLogos, ConsoleNames, FirstRunSetup, HomeButtonListener, Fullscreen, UpdateRecovery, DiscordPresence, SwitchDark, SwitchCovers, HorizonAvatar, AvatarSharing, AvatarPortrait, HorizonAvatarExport, HomeScreenAvatar, AvatarMods, AvatarModsUpdate, AvatarModsTotk, AvatarModsDiamond, AvatarModsSm64, AvatarModsSmash, AvatarModsFireRed, AdventureSprite, AvatarModsStarter, AvatarModsClimb, AvatarModsMid, AvatarModsCold, AvatarModsHot, AvatarModsWet }
    private bool SettingsAvailable(SettingsRow row)=>row switch{
        SettingsRow.AdventureHD2D or SettingsRow.AdventurePixelDetail or SettingsRow.AdventureAmbience=>adventureEnabled,
        SettingsRow.BladesGem or SettingsRow.BladesOpacity or SettingsRow.BladesOpaqueSides or SettingsRow.BladesWhiteText=>bladesEnabled,
        SettingsRow.XmbBoxes or SettingsRow.XmbSpacing => xmbEnabled,
        SettingsRow.SwitchDark or SettingsRow.SwitchCovers => switchEnabled,
        SettingsRow.AvatarSharing or SettingsRow.AvatarPortrait => !avatarModsVisible,
        SettingsRow.HomeScreenAvatar => !avatarModsVisible && !desktopMode && ThemeIndex is 0 or 2,
        SettingsRow.HorizonAvatar => !avatarModsVisible && !desktopMode,
        SettingsRow.HorizonAvatarExport => !avatarModsVisible && !desktopMode && ThemeIndex is 0 or 2 or 4,
        _ when avatarModActions.ContainsKey(row) => avatarModsVisible,
        SettingsRow.HomeTrailers or SettingsRow.TrailerDelay=>ThemeIndex==0,
        SettingsRow.StandardAngles => ThemeIndex == 0 || xmbEnabled,
        SettingsRow.StandardBoxes or SettingsRow.StandardSelector or SettingsRow.CoverSpacing => ThemeIndex == 0,
        SettingsRow.WallpaperMode => SupportsExpansiveWallpaper,
        SettingsRow.Fullscreen => !desktopMode,
        SettingsRow.WallpaperAlignment => !adventureEnabled && !ExpansiveWallpaper,
        SettingsRow.StaticWallpaper or SettingsRow.Wallpaper or SettingsRow.WallpaperRandomStart or SettingsRow.WallpaperAudio=>!adventureEnabled,
        _=>true
    };
    private SettingsRow[] SettingsNavigation =>
        settingsGroups[settingsCategory].Rows.Select(item => item.Row).Where(SettingsAvailable).ToArray();

    private Shelf shelf;

    private IReadOnlyList<Game> recent = [];

    private SteamCollection? openCollection;

    private SteamCollection? preparedCollection;
    private int preparedCollectionSelection=-1;

    private bool collectionClosing;private bool collectionOpening;private int collectionOpenSequence;
    private readonly Dictionary<int, Task<PreparedCover?>> preparedMembers = [];

    private CancellationTokenSource? collectionPreparationCancellation;

    private int recentIndex, collectionIndex, memberIndex;

    private int recentCount;

    private bool settingsOpen;

    private SettingsRow settingsRow;

    private string? settingsDetailKey;

    private readonly string preferencesPath;

    private bool busy;
    private long returnFocusUntil;

    private bool detailsOpen;

    private long lastConfirmAt;

    private int confirmSources;



    public LauncherWindow(Settings settings, LauncherLog log)

    {
        ControllerProfiles.Configure(settings.BaseDirectory);

        this.settings = settings;
        libraryVisibility = new(settings, log);

        this.log = log;

        steam = new SteamClient(settings, log);

        session = new GameSession(settings, log);

        gameMedia = new GameMedia(settings, log, closing.Token);

        preferencesPath = Path.Combine(settings.BaseDirectory, "home-preferences.json");

        recentCount = LoadRecentCount();

        screenshotPreferences = LoadScreenshotPreferences();

        LoadHomeTrailerPreference();
        LoadCoverOverlayPreference();
        LoadHomeScreenAvatarPreference();
        LoadPcArtworkSettings();

        LoadTrailerDelay();

        LoadAdventureMode();

        LoadAudioOptions();

        wallpaperOverride = LoadWallpaperPreference();

        wallpaperPlayback=LoadWallpaperPlayback();

        InitializeComponent();
        LoadSwitchDark();
        LoadHorizonAvatarExport();
        SwitchCoverPicker.Template = ThemePicker.Template;
        SwitchCoverPicker.ItemContainerStyle = ThemePicker.ItemContainerStyle;
        LoadSwitchCoverMode();
        SetupDesktopLibrary();
        SetupWallpaperPositionControls();
        SpineWidthField.Text = spineWidthPixels.ToString(System.Globalization.CultureInfo.InvariantCulture);
        SettingsVersionText.Text = $"v{ReleaseUpdates.InstalledVersion.ToString(3)}";
        PromptInput.Configure(this, button => (string?)button.Tag switch
        {
            "LB" => "PgUp", "RB" => "PgDn", "View" => "F2", "Menu" => "F3", _ => null
        });
        Activated += (_, _) => PromptInput.Sync(this);

        Cases.DeferRendering=CollectionsRow.DeferRendering=adventureEnabled||xmbEnabled||bladesEnabled||horizonEnabled||switchEnabled;
        MembersRow.DeferRendering=Cases.DeferRendering||(collectionOpening&&!MembersRow.Progressive);

        CreateSetupRows();
        SetupSettingsCategories();
        SetupEffectSettings();
        LoadDiscordPresence();

        SetupGameMedia();
        SetupTouchNavigation();SetupArtworkPrediction();
        SetupHomeManagement();

        SetupGameActions();
        newMediaTimer.Tick+=(_,_)=>CheckNewMedia();newMediaTimer.Start();

        CompositionTarget.Rendering+=MonitorPerformance;

        focusReturnTimer.Tick += (_, _) => KeepReturnFocus();

        HomeTitleBlock.SizeChanged += (_, _) =>
        {
            // Reflowing the shelf here cancels its horizontal animation when a
            // description appears or a long title needs a smaller font.
            if (titleTransition is null) FitRows();
            PositionHomeTitle();
        };
        HomeTitleGlass.SizeChanged += (_, _) =>
        {
            if (titleTransition is null) HomeTitleShape.Rect = TitleBounds();
            PositionHomeTitle();
        };

        Cases.SizeChanged += (_, _) => PositionHomeTitle();

        MembersRow.SizeChanged += (_, _) => PositionHomeTitle();

        CollectionsRow.SizeChanged += (_, _) => PositionHomeTitle();
        CollectionHeading.SizeChanged += (_, _) => PositionHomeTitle();

        WallpaperLayer.SizeChanged += (_, _) => FrameWallpaper();
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible || startupComplete) UpdateWallpaperPlayback();
        };

        HomeScroll.SizeChanged += (_, _) => FitRows();
        HomeScroll.ScrollChanged += OnHomeScrollChanged;

        HomeScroll.PreviewMouseWheel += (_, wheel) =>

        {

            CancelHover();

            Execute(wheel.Delta>0?PadAction.Up:PadAction.Down);

            wheel.Handled = true;

        };

        SourceInitialized += (_, _) =>

        {

            var handle = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(handle)?.AddHook(DisplayMessage);

            LoadWindowMode();

        };

        Loaded += async (_, _) =>

        {

            if (initialized) return;

            initialized = true;

            CrashDiagnostics.Stage("Loading library and preparing artwork");
            await Refresh();

            performance.Record("Startup ready",startupWatch.Elapsed.TotalMilliseconds);

            StartupReady?.Invoke(this, EventArgs.Empty);
            StartAvatarSync();
            _ = ScanShortcutFolder(startup: true);
            releaseCheck ??= CheckForSteamBoyUpdate();

            log.Write($"Launcher window initialized at {ActualWidth:0} × {ActualHeight:0} DIPs. Rendered {Cases.Children.Count} carousel slots.");

        };

        Closed += (_, _) =>

        {
            EndUsage();
            pad.Dispose();


            CompositionTarget.Rendering-=MonitorPerformance;

            libraryTools?.Close();newMediaTimer.Stop();CancelMediaQueue();

            DisposeThemeAudio();

            navigationSound.Dispose();

            dialogueSound.Dispose();

            closing.Cancel();
            avatarSyncTimer.Stop();
            homeAvatarFigure?.Stop();
            wallpaperAudioFade?.Stop();
            StopWallpaperPan();
            StopLiveWallpaper();

            focusReturnTimer.Stop();

            CancelHover();

            pointerTimer.Stop();

            CloseDetails();

            CloseScreenshotReview();

            CancelCollectionPreparation();

            inputTimer.Stop();

            StopViewportScroll();

            WallpaperMovie.Close();

        };

        Closing += (_, e) =>

        {

            if (ExitResident) return;

            e.Cancel = true;

            HideResident();

        };

        Activated += async (_, _) =>
        {
            if (CheckScreenSnip()) return;
            ResumeAfterAppSwitch();
            UpdateHorizonAvatarActivity();
            if (startupComplete && fullscreen && WindowState == WindowState.Normal &&
                !sessionWork && !steamUiHandoff && !screenSnipYielding)
                Topmost = true;
            if (returningToRecompProject is { } project)
            {
                returningToRecompProject = null;
                _ = RefreshRecompAfterReturn(project, null, showList: true);
            }
            else if (returningFromGameLauncher && detailsOpen && detailGame is { } launcherGame)
            {
                returningFromGameLauncher = false;
                if (detailLauncher?.RecompProject is { } detailProject)
                    _ = RefreshRecompAfterReturn(detailProject, launcherGame, showList: false);
                else
                    _ = LoadDetailLauncher(launcherGame);
            }
            var returningFromManagement = managementWorking;
            var returningFromAvatar = avatarEditorOpen;
            HidePointer();
            UpdateGameWorkBudget();
            await pad.SetGameInput(sessionWork && activeGameWindow == IntPtr.Zero);
            pad.Reset();
            steamUiHandoff = false;
            if (returningFromManagement || managementWorking || !IsActive) return;
            // An internal editor cannot change the running game or Steam UI mode.
            // The game status timer still reconciles external changes.
            if (returningFromAvatar)
            {
                UpdateSelectionPreview();
                return;
            }
            await RefreshPrimaryAction();
            // RestoreLauncher owns the Big Picture exit during game return.
            // Reactivation here can race Steam's transition to its desktop UI.
            if (Environment.TickCount64 > returnFocusUntil && IsActive && !managementWorking &&
                startupComplete && !busy && GameActionLabel != "Resume")
                steam.ExitBigPicture();
            UpdateSelectionPreview();
        };

        Deactivated += (_, _) =>

        {
            foregroundLostAt=Environment.TickCount64;
            if (CheckScreenSnip()) return;
            UpdateHorizonAvatarActivity();
            UpdateGameWorkBudget();
            _ = pad.SetGameInput(true);
            pad.Reset();

            CancelHover();

            StopGalleryMovie();

        };

        StateChanged += (_, _) =>

        {
            UpdateHorizonAvatarActivity();
            UpdateGameWorkBudget();

            pad.Reset();

            if (WindowState == WindowState.Normal)

            {
                if (fullscreen) Desktop.Fit(this, settings.Monitor);


                UpdateSelectionPreview();

            }

            else

            {

                CancelHover();


            }

            UpdateWallpaperPlayback();
        };



        inputTimer.Tick += (_, _) =>

        {

            if (screenSnipYielding || (!IsActive&&!Desktop.ForegroundIs(this)) || WindowState != WindowState.Normal || settings.Input == "keyboard") return;

            var inAdventure = AdventureInput;

            var action = gameSearch is not null ? pad.PollKeyboard() : pad.Poll(inAdventure && adventure?.CanWalk != false,

                inAdventure && adventure?.ChoiceMenu == true);

            if (action is not null) ExecuteInput(action.Value, fromPad: true);

        };

        PreviewKeyDown += KeyboardNavigation;

        Activated+=(_,_)=>{RestoreDetailsInput();UpdateThemeAudio();};Deactivated+=(_,_)=>{performance.Pause();UpdateThemeAudio();};StateChanged+=(_,_)=>{performance.Pause();UpdateThemeAudio();};

    }



    private SteamCollection? SelectedCollection => BrowseCollections.ElementAtOrDefault(collectionIndex);

    private Game? Selected => detailGame ?? toolGame ?? (desktopMode ? DesktopLibrary.SelectedGame : ThemedSelection);

    private Game? ThemedSelection => adventureGame ?? (adventureEnabled ? adventure?.CurrentGame : switchEnabled ? SwitchSelected : horizonEnabled ? HorizonSelectedGame : bladesEnabled ? BladesSelected : xmbEnabled ? XmbGames.ElementAtOrDefault(xmbGameIndex) : shelf switch

    {

        Shelf.Recent => recent.ElementAtOrDefault(recentIndex),

        Shelf.Members => openCollection?.Games.ElementAtOrDefault(memberIndex),

        _ => null

    });



    private IntPtr DisplayMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)

    {

        if (message is Desktop.DisplayChange or Desktop.DpiChange)

            Dispatcher.BeginInvoke(() => { if (fullscreen && WindowState == WindowState.Normal) Desktop.Fit(this, settings.Monitor); });
        else if (message == Desktop.AppActivation && wParam == IntPtr.Zero)
            // Windows sends this before the next application's window has activated.
            Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(YieldToOtherApp));

        return IntPtr.Zero;

    }



    private Task Refresh()=>RefreshLibrary(false);

    private void SetThemeAssets(ThemeAssets assets)
    {
        theme = assets;
        assets.CoverOverlaysEnabled = automaticCoverOverlays;
        assets.CartridgeMediaEnabled = cartridgeMediaEnabled;
        assets.PcCoverOverlaysEnabled = pcCoverOverlays;
        assets.SpineWidthPixels = spineWidthPixels;
        if (mergePcCollections)
            assets.UpdateArtworkCollections(library.Collections, new CollectionEdits(settings, library.UserDirectory),
                pcCollection: BrowseCollections.FirstOrDefault(collection => collection.Id == SteamCollection.PcGamesId));
        assets.MatchedArtwork = FindMatchedArtwork;
        assets.MatchedSpine = FindMatchedSpine;
        assets.CoverMetadata = game =>
        {
            var metadata = gameMedia.LaunchBox.Get(game)?.Metadata;
            return gameMedia.LaunchBox.HasManualMatch(game) && metadata is not null
                ? metadata : assets.DisplayMetadata(game, metadata);
        };
    }

    private async Task RefreshLibrary(bool preserveDetails)

    {

        if (busy||libraryRefreshing) return;
        libraryInputContext=InputContext();libraryRefreshing=true;

        CancelHover();

        collectionOpenSequence++;collectionOpening=false;
        MembersRow.Progressive = CollectionsRow.Progressive = false;
        var reopenDetails = detailsOpen;
        var keepDetails=preserveDetails&&detailsOpen;
        var retainedArtwork = keepDetails ? theme : null;
        var detailRestore=detailsOpen?Selected:null;
        var bladeRestore=bladesEnabled?Selected?.Key:null;
        var xmbRecentRestore = xmbEnabled && xmbColumn == 0 ? XmbGames.ElementAtOrDefault(xmbGameIndex)?.Key : null;
        var horizonRestore = horizonEnabled ? HorizonSelectedGame?.Key : null;
        var switchRestore = switchEnabled ? SwitchSelected?.Key : null;

        if(!keepDetails)CloseDetails();

        CancelCollectionPreparation();

        busy = true;

        var refreshWatch=System.Diagnostics.Stopwatch.StartNew();

        long scanMilliseconds=0;

        Status.Text = "Reading Steam library…";

        var recentKey = recent.ElementAtOrDefault(recentIndex)?.Key;

        var collectionKey = SelectedCollection?.Id;

        var memberKey = openCollection?.Games.ElementAtOrDefault(memberIndex)?.Key;

        var openedKey = openCollection?.Id;

        try

        {

            var scanned = await Task.Run(() =>

            {

                var raw = ApplyCollectionEdits(ShortcutImport.Apply(steam.Scan()));
                var snapshot = ProjectCollectionLabels(libraryVisibility.Apply(raw), new CollectionRoles(settings));
                return (Snapshot: snapshot, Assets: new ThemeAssets(settings, snapshot, log, retainedArtwork),
                    Labels: raw.Collections.DistinctBy(collection => collection.Id).ToDictionary(collection => collection.Id));

            });

            if (closing.IsCancellationRequested) return;

            var firstAssets = theme is null;
            var changeWallpaper = firstAssets || theme!.Wallpaper != scanned.Assets.Wallpaper || theme.Poster != scanned.Assets.Poster;
            if (firstAssets) CrashDiagnostics.Stage("Applying the library snapshot and recording first-seen dates");
            library = scanned.Snapshot;
            steamCollectionLabels = scanned.Labels;
            SetThemeAssets(scanned.Assets);

            TrackLibraryAdditions();
            library = ApplyRecentLaunches(library);
            adventure?.UseCollections(BrowseCollections);

            scanMilliseconds=refreshWatch.ElapsedMilliseconds;

            var catalogGames = library.Games.Concat(library.Recent).Concat(library.Collections.SelectMany(item => item.Games))

                .DistinctBy(game => game.Key);

            _ = RefreshCatalog(gameMedia.LaunchBox.Prepare(catalogGames, scanned.Assets), scanned.Assets);

            ResetRecent(recentKey);
            if (xmbGridCollection is { } folder)
                xmbGridCollection = BrowseCollections.FirstOrDefault(item => item.Id == folder.Id);
            if (xmbRecentRestore is not null)
            {
                var xmbIndex = recent.ToList().FindIndex(game => game.Key == xmbRecentRestore);
                if (xmbIndex >= 0) xmbGameIndex = xmbIndex;
            }
            if(bladesEnabled&&bladeRestore is not null)RestoreBladesSelection(bladeRestore,reopenDetails);
            RestoreHorizonSelection(horizonRestore);
            RestoreSwitchSelection(switchRestore);

            collectionIndex = Math.Max(0, BrowseCollections.ToList().FindIndex(item => item.Id == collectionKey));

            ResetStandardCollections();

            openCollection = BrowseCollections.FirstOrDefault(item => item.Id == openedKey);

            memberIndex = Math.Max(0, openCollection?.Games.ToList().FindIndex(game => game.Key == memberKey) ?? 0);

            ResetMembers(false);

            if (shelf == Shelf.Members && openCollection?.Games.Count is not > 0) shelf = Shelf.Collections;

            if (shelf == Shelf.Collections && library.Collections.Count == 0) shelf = Shelf.Recent;

            if (firstAssets) _ = LoadStartupWallpaper(scanned.Assets);
            else if (changeWallpaper) ChangeWallpaper();

            Status.Text = library.Root is null ? "Steam installation was not found." :

                library.Games.Count == 0 ? "No installed games or shortcuts found." : desktopMode ? "" : LibraryBrowseHint;

        }

        catch (Exception ex)

        {

            log.Write(ex.ToString());

            Status.Text = $"Library refresh failed. Details in {log.Path}";

        }

        finally

        {

            busy = false;libraryRefreshing=false;

            if (!closing.IsCancellationRequested)

            {

                if (!startupComplete) CrashDiagnostics.Stage("Rendering the first library view");
                Render();

                log.Write($"Library ready in {refreshWatch.ElapsedMilliseconds} ms (scan/assets {scanMilliseconds} ms, presentation {refreshWatch.ElapsedMilliseconds-scanMilliseconds} ms; theme {ThemeName}).");

                if (reopenDetails && detailRestore is { } pinned)
                {
                    var restored = AllGames().FirstOrDefault(g => g.Key == pinned.Key) ?? pinned;
                    if (keepDetails && detailsOpen && detailGame?.Key == pinned.Key)
                    {
                        detailGame = restored;
                        DetailPoster.Source = theme?.BoxImage(theme.CoverArt(restored), 450);
                        ApplyDetailsMetadata(restored, DisplayMetadata(restored));
                        UpdateDetailFocus();
                    }
                    else if (!keepDetails) { toolGame = restored; OpenGameDetails(); }
                }
                DrainLibraryInput();

            }

        }

    }



    private void FitRows()

    {

        var height = HomeScroll.ViewportHeight;

        if (height <= 0) return;

        // Reserve one full viewport for Recents so neither the collection heading nor its tiles peek through.

        RecentPage.MinHeight = UpperCollectionsHost.MinHeight = LowerCollectionsHost.MinHeight = Math.Ceiling(height);

        CollectionsPage.Height = UpperCollectionsHost.Height = LowerCollectionsHost.Height = Math.Ceiling(height);

        // Leave room for the title on both game shelves without resizing the viewport.

        var gameViewport = height - 135;

        var desired=Math.Clamp(gameViewport*1.13,130,1000);

        var ratio=GameCase.LowestOutlineBottom(.71,1,1.28,.738)-GameCase.HighestOutlineTop(.71,1,1.28,.738);

        var available=ActualHeight-72-ActualHeight*.12-HomeTitleBlock.ActualHeight-24;
        var memberReserve=upperCollections?Math.Clamp(ActualHeight*.20-84,90,200)+30:0;

        Cases.Height = Math.Min(desired,Math.Max(130,available/ratio));
        MembersRow.Height = Math.Min(desired,Math.Max(130,(available-memberReserve)/ratio));

        var viewportTop=HomeScroll.TranslatePoint(new Point(),this).Y;

        var rowTop=ActualHeight-72-viewportTop-Cases.LowestSelectionBottom();

        RecentCaseOffset.Y=rowTop-Cases.Margin.Top-StandardHomeLift;

        MemberCaseOffset.Y=ActualHeight-72-viewportTop-MembersRow.LowestSelectionBottom()-memberReserve;

        LayoutCollections(false);

        PositionHomeTitle();

    }



    private void ResetRecent(string? previous)

    {

        recent = library.Recent.Take(recentCount).ToArray();

        recentIndex = Math.Max(0, recent.ToList().FindIndex(game => game.Key == previous));
        SetRecentCovers(refresh: false);
    }

    private void SetRecentCovers(bool refresh)
    {
        recentCoversDirty = false;
        var featured = !cartridgeMediaEnabled || recent.Count == 0 || ThemeIndex != 0 ? null : nextRecentFeatured??CartridgeVisual.Create(recent[0], theme!, library.Collections);
        nextRecentFeatured=null;

        var firstCaseDepth = standardBoxes && featured is not null && recent.Count > 1 ? theme!.SpineDepth(theme.Get(recent[1]).Depth) : 0;

        Cases.PrepareEnteringTile=ThemeIndex==0&&theme is { } assets?PrepareStandardCovers(recent,assets):null;

        if (refresh)
        {
            Cases.RefreshCovers(featured, firstCaseDepth);
            return;
        }
        Cases.SetItems(recent.Count, false, index => Box(recent[index]), index => MatchedTitle(recent[index]),

            index => SelectGame(Shelf.Recent, index), firstFeatured: featured, firstCaseDepth: firstCaseDepth);

    }



    private ThemeAssets? memberRowAssets;
    private string memberRowIdentity="";
    private void ResetMembers(bool unfold)
    {
        if(openCollection is null){MembersRow.CancelPrime();return;}
        var collection = openCollection;
        var members=collection.Games;
        var identity = MemberRowIdentity(collection);
        if(ReferenceEquals(memberRowAssets,theme)&&identity==memberRowIdentity)return;
        memberRowAssets=theme;memberRowIdentity=identity;
        MembersRow.PrepareEnteringTile=theme is { } assets?PrepareStandardCovers(members,assets,collection):null;
        MembersRow.SetItems(members.Count,false,index=>CreateGameBox(members[index],collection),index=>MatchedTitle(members[index]),index=>SelectGame(Shelf.Members,index),unfold);
    }

    private CarouselVisual Box(Game game) => CreateGameBox(game, null);

    private CarouselVisual CreateGameBox(Game game, SteamCollection? collection) =>
        GameCase.CreateFromKey(GameBoxKey(game, theme!, library.Collections, standardBoxes, MatchedTitle(game), collection));

    private bool HasSharpCorners(Game game) => theme is { } assets &&
        assets.HasSharpBoxCorners(game, assets.BoxStyle(game, ArtworkCollectionContext).Type);



    private static string MemberRowIdentity(SteamCollection collection) =>
        collection.Id + "|" + string.Join('|', collection.Games.Select(g => g.Key));

    private void PrepareCollection(SteamCollection? collection)
    {
        var selection = collection is null ? 0 : Math.Clamp(standardMembers.GetValueOrDefault(collection.Id),
            0, Math.Max(0, collection.Games.Count - 1));
        if (collection == preparedCollection && selection == preparedCollectionSelection) return;
        CancelCollectionPreparation();
        if (collection is null || theme is not { } assets) return;

        preparedCollection = collection;
        preparedCollectionSelection = selection;
        collectionPreparationCancellation = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
        var prepare = PrepareStandardCovers(collection.Games, assets, collection, collectionPreparationCancellation.Token);
        var retained = ReferenceEquals(memberRowAssets, assets) && memberRowIdentity == MemberRowIdentity(collection);
        // Browse and Open share one selected-first batch, limited to the visible row and overscan.
        foreach (var i in MembersRow.VisibleIndices(collection.Games.Count, selection, HomeScroll.ActualWidth, MembersRow.Height))
            if (!retained || !MembersRow.HasTile(i)) preparedMembers[i] = prepare(i);
    }

    private void CancelCollectionPreparation()

    {

        if (collectionPreparationCancellation is null) return;

        collectionPreparationCancellation.Cancel();

        collectionPreparationCancellation.Dispose();

        collectionPreparationCancellation = null;

        preparedCollection = null;preparedCollectionSelection=-1;

        preparedMembers.Clear();

    }



    private void SelectGame(Shelf row, int index)

    {

        if (busy) return;

        FocusGame(row, index);
        OpenGameDetails();
    }

    private void FocusGame(Shelf row, int index)
    {
        shelf = row;
        if (row == Shelf.Recent) recentIndex = index;
        else memberIndex = index;
    }



    private async void OpenCollection(int index)
    {
        using var timing=performance.Measure("Collection open");
        if(busy||collectionClosing||theme is null)return;
        if(openCollection is {} previousCollection)standardMembers[previousCollection.Id]=memberIndex;
        artworkIdle.Stop();artworkPrediction?.Cancel();
        CancelHover();collectionIndex=Math.Clamp(index,0,Math.Max(0,BrowseCollections.Count-1));
        if (SelectedCollection is not { } collection) return;
        var assets=theme;var sequence=++collectionOpenSequence;
        var isUpper=!assets.Roles.IsConsole(collection);
        if(upperCollections!=isUpper){upperCollections=isUpper;ResetStandardCollections();}
        PrepareCollection(collection);
        var token = collectionPreparationCancellation!.Token;
        collectionOpening = true;
        var boxes = standardBoxes;
        openCollection = collection;
        memberIndex = preparedCollectionSelection;
        ResetMembers(false);MembersRow.Progressive=CollectionsRow.Progressive=true;
        MembersRow.DeferRendering=false;MembersRow.Opacity=1;
        shelf=collection.Games.Count>0?Shelf.Members:Shelf.Collections;
        // Move the existing collection covers immediately; individual games arrive
        // as their model and GPU resources become ready rather than gating entry.
        Render(true);FitRows();ScrollToShelf();
        try
        {
            await Dispatcher.InvokeAsync(() => {}, DispatcherPriority.Render, token);
            var prepare = PrepareStandardCovers(collection.Games, assets, collection, token);
            var compactHeight = Math.Clamp(ActualHeight * .20 - 84, 90, 200);
            var indices = StandardCollectionIndices;
            var visibleCollections = BrowseCollections;
            var selected = -1;
            do
            {
                token.ThrowIfCancellationRequested();
                if (sequence != collectionOpenSequence) return;
                selected = memberIndex;
                await MembersRow.PrimeAsync(selected, MembersRow.Height, false,
                    i => preparedMembers.GetValueOrDefault(i) ?? prepare(i), token, upperCollections ? 45 : -45);
                await CollectionsRow.PrimeAsync(Math.Max(0, StandardCollectionPosition), compactHeight, true,
                    i => PrepareCollectionCover(visibleCollections[indices[i]], assets, boxes, token), token);
            } while (selected != memberIndex);
        }catch(OperationCanceledException){return;}
        catch(Exception ex){log.Write("Could not stage collection visuals: "+ex.Message);if(sequence==collectionOpenSequence){ReturnToCollections();Render(false);}return;}
        finally{
            if (sequence == collectionOpenSequence)
            {
                collectionOpening = false;
                MembersRow.Progressive = CollectionsRow.Progressive = false;
                if (collectionPreparationCancellation?.Token == token) CancelCollectionPreparation();
            }
        }
        if(sequence==collectionOpenSequence&&!closing.IsCancellationRequested)Render(false);

    }

    private void Render(bool animate = false)

    {
        if (!settingsOpen) DismissWallpaperLibraryRead();
        if(statusMedia&&launchMediaGameKey!=Selected?.Key)ClearLaunchVisuals();

        if (theme is null) return;

        using var renderTiming=performance.Measure("Render "+ThemeName);
        if(animate&&startupComplete)performance.BeginInteraction();

        Cases.DeferRendering=CollectionsRow.DeferRendering=adventureEnabled||xmbEnabled||bladesEnabled||horizonEnabled||switchEnabled;
        MembersRow.DeferRendering=Cases.DeferRendering||(collectionOpening&&!MembersRow.Progressive);

        using(performance.Measure("Collection row presentation"))LayoutCollections(animate);

        CarouselMotion.Fade(Cases, shelf == Shelf.Recent ? 1 : 0, animate);

        var selected = Selected;

        if (selected is null) CloseDetails();
        if (!detailsOpen && coverShelvesNeedRefresh) ResetCoverShelves();
        if (recentCoversDirty && ThemeIndex == 0 && shelf == Shelf.Recent && !detailsOpen)
            SetRecentCovers(refresh: true);

        var collection = shelf == Shelf.Collections ? SelectedCollection : null;

        if (collection is not null) PrepareCollection(collection);

        else if (shelf == Shelf.Recent) CancelCollectionPreparation();

        ShowMetadata(selected, collection);

        DetailsPanel.Visibility = detailsOpen ? Visibility.Visible : Visibility.Collapsed;
        if (detailsOpen) UpdateDetailCase();

        HomeLayout.Visibility = detailsOpen ? Visibility.Hidden : Visibility.Visible;

        HomeTitleHost.Visibility = Visibility.Visible;

        SettingsPanel.Visibility = settingsOpen ? Visibility.Visible : Visibility.Collapsed;

        HomeScroll.Visibility = detailsOpen ? Visibility.Hidden : Visibility.Visible;

        HoverLayer.Visibility = settingsOpen ? Visibility.Hidden : HomeScroll.Visibility;

        BackButton.Content = settingsOpen && consoleNameEditor is not null ? "Cancel"
            : settingsOpen && avatarModsVisible ? "Avatar"
            : settingsOpen && !settingsRailFocused ? "Categories" : "Back";

        BackButton.Visibility = settingsOpen || shelf != Shelf.Recent ? Visibility.Visible : Visibility.Collapsed;

        var wallpaperControls = settingsOpen && settingsRow == SettingsRow.Wallpaper;


        var railAction = settingsOpen && settingsRailFocused ? settingsRailAction : SettingsRailAction.None;


        var cleanupControls = settingsOpen && settingsRow is SettingsRow.AdventureHD2D or SettingsRow.ScreenshotCleanup or SettingsRow.HomeTrailers or SettingsRow.TrailerCache or SettingsRow.Theme or SettingsRow.AdventurePixelDetail or SettingsRow.WallpaperRandomStart or SettingsRow.WallpaperAudio or SettingsRow.CoverOverlays
            or SettingsRow.StandardBoxes or SettingsRow.StandardAngles or SettingsRow.StandardSelector or SettingsRow.DesktopMode or SettingsRow.DiscordPresence or SettingsRow.SwitchDark or SettingsRow.HorizonAvatarExport or SettingsRow.HomeScreenAvatar or SettingsRow.AvatarPortrait;

        PlayButton.Content = settingsOpen && consoleNameEditor is not null ? "Save"
            : settingsOpen && avatarModsVisible && settingsRow == SettingsRow.AvatarMods ? "Back"
            : settingsOpen && !settingsRailFocused && settingsRow == SettingsRow.ConsoleNames ? "Rename"
            : railAction == SettingsRailAction.Update ? "Open updates" : railAction == SettingsRailAction.Quit ? "Quit"
            : settingsOpen && settingsRailFocused ? "Open category" : settingsOpen && settingsRow is SettingsRow.Theme or SettingsRow.WallpaperMode or SettingsRow.SwitchCovers ? "Choose" : settingsOpen && settingsRow is SettingsRow.AdventurePixelDetail or SettingsRow.WallpaperAlignment ? "Change" : wallpaperControls ? "Browse" : cleanupControls ? "Toggle" : "Open";

        PlayButton.IsEnabled = !busy && (settingsOpen || selected is not null || collection is not null);

        DetailPlayButton.IsEnabled = !busy && selected is not null;

        var collectionPaging=!settingsOpen && !detailsOpen && shelf is Shelf.Collections or Shelf.Members;

        NextCollectionButton.Visibility=PreviousCollectionButton.Visibility=collectionPaging ? Visibility.Visible : Visibility.Collapsed;

        NextCollectionButton.Content="Next collection";PreviousCollectionButton.Content="Previous collection";

        NextCollectionButton.IsEnabled=PreviousCollectionButton.IsEnabled=!busy && StandardCollectionIndices.Length>1;

        XButton.Content = wallpaperControls ? "Reset" : consoleNameEditor is not null && settingsOpen ? "Keyboard"
            : "Play";
        PromptInput.SetKeyLabel(XButton, consoleNameEditor is not null && settingsOpen ? "F4" : "X");

        XButton.IsEnabled = !busy && (!settingsOpen || wallpaperControls || consoleNameEditor is not null);

        SteamButton.Content = wallpaperControls ? "Wallpaper Engine" : "Edit avatar";
        SteamButton.Visibility = !settingsOpen || wallpaperControls ? Visibility.Visible : Visibility.Collapsed;
        SteamButton.IsEnabled = !busy;

        Status.Visibility = settingsOpen ? Visibility.Visible : Visibility.Collapsed;



        Cases.Visibility = recent.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        NoRecent.Visibility = recent.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        UpdateCollectionsPageVisibility();
        CollectionsRow.Visibility = StandardCollectionIndices.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        NoCollections.Visibility = StandardCollectionIndices.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

        CollectionSection.Visibility = openCollection is null ? Visibility.Collapsed : Visibility.Visible;

        CollectionHeading.Text = (shelf == Shelf.Members ? openCollection : SelectedCollection)?.Name ?? "";

        CollectionHeading.Visibility = shelf == Shelf.Members ? Visibility.Visible : Visibility.Collapsed;

        NoMembers.Visibility = openCollection?.Games.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        MembersRow.Visibility = openCollection?.Games.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        RecentCountLabel.Text = recentCount.ToString();

        RecentSettingsRow.BorderBrush = settingsRow == SettingsRow.RecentCount ? Brushes.White : Brushes.Transparent;

        WallpaperSettingsRow.BorderBrush = settingsRow == SettingsRow.Wallpaper ? Brushes.White : Brushes.Transparent;

        ScreenshotIntervalRow.BorderBrush = settingsRow == SettingsRow.ScreenshotInterval ? Brushes.White : Brushes.Transparent;

        ScreenshotCleanupRow.BorderBrush = settingsRow == SettingsRow.ScreenshotCleanup ? Brushes.White : Brushes.Transparent;

        HomeTrailersRow.BorderBrush = settingsRow == SettingsRow.HomeTrailers ? Brushes.White : Brushes.Transparent;

        HomeTrailersButton.IsChecked = homeTrailersEnabled;
        TrailerCacheRow.BorderBrush = settingsRow == SettingsRow.TrailerCache ? Brushes.White : Brushes.Transparent;
        TrailerCacheButton.IsChecked = gameMedia.TrailerCacheEnabled;
        CoverOverlaysRow.BorderBrush = settingsRow == SettingsRow.CoverOverlays ? Brushes.White : Brushes.Transparent;
        CoverOverlaysButton.IsChecked = automaticCoverOverlays;
        CartridgeMediaRow.BorderBrush = settingsRow == SettingsRow.CartridgeMedia ? Brushes.White : Brushes.Transparent;
        CartridgeMediaCheck.IsChecked = cartridgeMediaEnabled;
        HomeScreenAvatarCheck.IsChecked = homeScreenAvatarEnabled;
        AvatarPortraitCheck.IsChecked = useAvatarPortrait;
        PcCoverOverlaysCheck.IsChecked = pcCoverOverlays;
        MergePcCollectionsCheck.IsChecked = mergePcCollections;
        StandardBoxesRow.BorderBrush = settingsRow == SettingsRow.StandardBoxes ? Brushes.White : Brushes.Transparent;
        StandardAnglesRow.BorderBrush = settingsRow == SettingsRow.StandardAngles ? Brushes.White : Brushes.Transparent;
        StandardSelectorRow.BorderBrush = settingsRow == SettingsRow.StandardSelector ? Brushes.White : Brushes.Transparent;

        TrailerDelayRow.BorderBrush = settingsRow == SettingsRow.TrailerDelay ? Brushes.White : Brushes.Transparent;

        TrailerDelayLabel.Text = $"{trailerDelaySeconds} sec";

        BladesGemRow.BorderBrush=settingsRow==SettingsRow.BladesGem?Brushes.White:Brushes.Transparent;
        BladesOpaqueSidesRow.BorderBrush=settingsRow==SettingsRow.BladesOpaqueSides?Brushes.White:Brushes.Transparent;
        BladesWhiteTextRow.BorderBrush=settingsRow==SettingsRow.BladesWhiteText?Brushes.White:Brushes.Transparent;
        BladesOpacityRow.BorderBrush=settingsRow==SettingsRow.BladesOpacity?Brushes.White:Brushes.Transparent;
        DiscStrengthRow.BorderBrush = settingsRow == SettingsRow.DiscStrength ? Brushes.White : Brushes.Transparent;

        CartridgeStrengthRow.BorderBrush = settingsRow == SettingsRow.CartridgeStrength ? Brushes.White : Brushes.Transparent;

        ScreenshotIntervalLabel.Text = $"{screenshotPreferences.IntervalMinutes} min";

        ScreenshotCleanupButton.IsChecked = screenshotPreferences.DeleteUnused;

        UpdateScreenshotterPrompt();

        ThemeSoundsRow.BorderBrush=settingsRow==SettingsRow.ThemeSounds?Brushes.White:Brushes.Transparent;ThemeSoundsButton.IsChecked = themeSounds;
        AdventureAmbienceRow.BorderBrush=settingsRow==SettingsRow.AdventureAmbience?Brushes.White:Brushes.Transparent;AdventureAmbienceButton.IsChecked = adventureAmbience;
        ControllerSetupRow.BorderBrush=settingsRow==SettingsRow.ControllerSetup?Brushes.White:Brushes.Transparent;
        LibraryToolsRow.BorderBrush=settingsRow==SettingsRow.LibraryTools?Brushes.White:Brushes.Transparent;
        UpdateShortcutSettings();
        FullscreenRow.BorderBrush = settingsRow == SettingsRow.Fullscreen ? Brushes.White : Brushes.Transparent;
        HomeButtonListenerRow.BorderBrush = settingsRow == SettingsRow.HomeButtonListener ? Brushes.White : Brushes.Transparent;
        DiscordPresenceRow.BorderBrush = settingsRow == SettingsRow.DiscordPresence ? Brushes.White : Brushes.Transparent;
        UpdateRecoveryRow.BorderBrush=settingsRow==SettingsRow.UpdateRecovery?Brushes.White:Brushes.Transparent;


        UpdateWallpaperField();

        UpdateWallpaperPlaybackControls();
        FrameWallpaper();

        UpdateOtherThemeAvatar();
        XButton.Visibility = settingsOpen || selected is not null ? Visibility.Visible : Visibility.Collapsed;
        using(performance.Measure("Recent row layout"))Cases.Select(recentIndex, startupComplete && shelf == Shelf.Recent && !detailsOpen && !settingsOpen, animate);

        using(performance.Measure("Collection row layout"))CollectionsRow.Select(Math.Max(0,StandardCollectionPosition), shelf == Shelf.Collections && !detailsOpen && !settingsOpen, animate);

        using(performance.Measure("Member row layout"))MembersRow.Select(memberIndex, shelf == Shelf.Members && !detailsOpen && !settingsOpen, animate);

        PositionHomeTitle();

        UpdateSelectionPreview();

        RenderAdventure();

        RenderXmb(animate);

        RenderBlades(animate);

        RenderHorizon(animate);

        RenderSwitch(animate);

        FooterLayer.Visibility=settingsOpen || (!adventureEnabled && !detailsOpen && !HorizonHome) ? Visibility.Visible : Visibility.Hidden;
        DetailFooter.Visibility = settingsOpen ? Visibility.Hidden : Visibility.Visible;
        RenderDesktopLibrary();
        UpdateHomeFlag();

        UpdatePrimaryActionLabels();

        XmbBoxesRow.BorderBrush = settingsRow == SettingsRow.XmbBoxes ? Brushes.White : Brushes.Transparent;
        UpdateSettingsCategories();
        ApplySettingsAppearance();
        UpdateSwitchFooter();
        UpdateSettingsFocus();

        UpdateThemeAudio();QueueArtworkPrediction();

        if (selected is not null && primaryAction?.Key != selected.Key) _ = RefreshPrimaryAction();



    }



    private async Task RefreshCatalog(Task ready, ThemeAssets source)

    {

        try

        {

            await ready.WaitAsync(closing.Token);

        if (ReferenceEquals(theme, source))
        {
            if (detailsOpen && detailGame is { } selected) ApplyDetailsMetadata(selected, DisplayMetadata(selected));
            RefreshBackgroundCoverArtwork();
        }

        }

        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }

    }



    private GameMetadata? DisplayMetadata(Game game)

    {

        var metadata = gameMedia.LaunchBox.Get(game)?.Metadata;

        return gameMedia.LaunchBox.HasManualMatch(game) && metadata is not null

            ? metadata : theme?.DisplayMetadata(game, metadata);

    }



    private void ShowMetadata(Game? game, SteamCollection? collection)

    {

        if (shelf != Shelf.Collections) collection = null;

        var metadata = game is null ? null : DisplayMetadata(game);

        var title = game is null ? collection?.Name ?? "Game library" : MatchedTitle(game);
        var summary = metadata?.Summary ?? (collection is null ? "" : $"{collection.Games.Count} games");
        var description = detailsOpen ? "" : metadata?.Description ?? "";
        if (ThemeIndex == 0 && description.Length > 0)
        {
            // WPF measures hidden paragraphs too, stretching the glass beyond the visible preview.
            description = description.Trim();
            var gap = System.Text.RegularExpressions.Regex.Match(description, @"\n\s*\n");
            if (gap.Success) description = description[..gap.Index].TrimEnd();
        }
        PrepareTitleTransition(title != GameTitle.Text || summary != Details.Text || description != Description.Text);
        GameTitle.Text = title;
        Details.Text = summary;
        Description.Text = description;

        Details.Visibility = string.IsNullOrWhiteSpace(Details.Text) ? Visibility.Collapsed : Visibility.Visible;
        Description.Visibility = string.IsNullOrWhiteSpace(Description.Text) ? Visibility.Collapsed : Visibility.Visible;

        if (detailsOpen && game is not null) ApplyDetailsMetadata(game, metadata);

    }



    private bool trackingHomeTitleMotion;

    private void UpdateHomeTitleDuringMotion()
    {
        var moving = ThemeIndex == 0 && HomeTitleHost.IsVisible && (scrollingViewport || (shelf switch
        {
            Shelf.Recent => Cases.IsMovingVertically,
            Shelf.Collections => CollectionsRow.IsMovingVertically,
            _ => CollectionsRow.IsMovingVertically || MembersRow.IsMovingVertically
        }));
        if (moving || trackingHomeTitleMotion) PositionHomeTitle();
        trackingHomeTitleMotion = moving;
    }

    private void PositionHomeTitle()

    {

        var row = shelf == Shelf.Collections ? CollectionsRow : shelf == Shelf.Members ? MembersRow : Cases;

        if (detailsOpen || row.ActualHeight <= 0)

        {

            HomeTitleScale.ScaleX = HomeTitleScale.ScaleY = 1;
            HomeTitleOffset.Y = 0;

            return;

        }

        const double coverGap = 26;
        const double headingGap = 12;
        var rowTop = row.TranslatePoint(new Point(), HomeTitleHost).Y;
        var coverTop = rowTop + row.HighestSelectionTop();
        var index = shelf switch { Shelf.Recent => recentIndex, Shelf.Members => memberIndex, _ => StandardCollectionPosition };
        var selectedBounds = row.SelectionBounds(index, HomeTitleHost);
        if (!selectedBounds.IsEmpty) coverTop = Math.Min(coverTop, selectedBounds.Top);
        var blockHeight = titleTransition is null ? HomeTitleBlock.ActualHeight : HomeTitleShape.Rect.Height + 1;
        if (blockHeight <= 0) return;

        var page = shelf == Shelf.Recent ? (FrameworkElement)RecentPage : CollectionsPage;
        var pageOffset = page.TranslatePoint(new Point(), HomeRows).Y - DisplayedViewportOffset;
        var top = Math.Min(0, pageOffset);
        if (shelf == Shelf.Members)
        {
            if (CollectionHeading.IsVisible && CollectionHeading.ActualHeight > 0)
                top = Math.Max(top, CollectionHeading.TranslatePoint(new Point(0, CollectionHeading.ActualHeight), HomeTitleHost).Y + headingGap);
            if (CollectionsRow.IsVisible && CollectionsRow.ActualHeight > 0)
            {
                if (upperCollections)
                    coverTop = Math.Min(coverTop, CollectionsRow.TranslatePoint(new Point(), HomeTitleHost).Y + CollectionsRow.HighestSelectionTop());
                else
                    top = Math.Max(top, CollectionsRow.TranslatePoint(new Point(0, CollectionsRow.ActualHeight), HomeTitleHost).Y + headingGap);
            }
        }

        var bottom = coverTop - (shelf == Shelf.Members && !upperCollections ? headingGap : coverGap);
        var scale = Math.Clamp((bottom - top) / blockHeight, 0, 1);
        var offset = bottom - blockHeight * scale;
        if (shelf == Shelf.Recent || shelf == Shelf.Members && upperCollections)
            offset = Math.Min(offset, Math.Max(0, ActualHeight * .16 - HomeLayout.Margin.Top) + pageOffset -
                (ThemeIndex == 0 && shelf == Shelf.Recent ? StandardHomeLift : 0));

        HomeTitleScale.ScaleX = HomeTitleScale.ScaleY = scale;
        HomeTitleOffset.Y = Math.Max(top, offset);
    }



    private async void ReturnToCollections()

    {

        if(collectionClosing)return;
        var sequence=++collectionOpenSequence;collectionOpening=false;
        CancelCollectionPreparation();MembersRow.Progressive=CollectionsRow.Progressive=false;
        collectionClosing=true;
        try{if(ThemeIndex==0&&shelf==Shelf.Members)await MembersRow.FoldAsync(upperCollections?90:-90);}finally{collectionClosing=false;MembersRow.EndFold();}
        if(sequence!=collectionOpenSequence||closing.IsCancellationRequested)return;
        shelf = Shelf.Collections;
        if(openCollection is {} opened)standardMembers[opened.Id]=memberIndex;
        openCollection = null;

        collectionOpenSequence++;collectionOpening=false;
        ResetMembers(false);
        Render(true);ScrollToShelf();

    }



    private void LayoutCollections(bool animate)

    {

        var height = HomeScroll.ViewportHeight;

        if (height <= 0) return;

        var compact = shelf == Shelf.Members;
        CollectionsRow.FillWidth=compact;

        var targetHeight = compact ? Math.Clamp(ActualHeight*.20-84,90,200) : Math.Clamp(height * .65, 180, 570);

        var targetTop = compact ? upperCollections?Math.Max(0,height-targetHeight-88):0 : height * .23 + ActualHeight * .20;

        if (Math.Abs((double)CollectionsRow.GetAnimationBaseValue(HeightProperty) - targetHeight) < .5 &&

            Math.Abs(((Thickness)CollectionsRow.GetAnimationBaseValue(MarginProperty)).Top - targetTop) < .5) return;

        CollectionsRow.SetPresentation(targetHeight,targetTop,animate,Math.Max(0,StandardCollectionPosition),shelf==Shelf.Collections&&!detailsOpen&&!settingsOpen);
        if(upperCollections&&compact)CollectionHeading.RenderTransform=new TranslateTransform(0,-targetTop-targetHeight+ActualHeight*.07);
        else CollectionHeading.RenderTransform=Transform.Identity;

    }



    private int LoadRecentCount()

    {

        try

        {

            if (File.Exists(preferencesPath))

                return Math.Clamp(JsonSerializer.Deserialize<int>(File.ReadAllText(preferencesPath)), 1, 30);

        }

        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)

        { log.Write($"Could not read home preferences: {ex.Message}"); }

        return Math.Clamp(settings.RecentCount, 1, 30);

    }



    private void ChangeRecentCount(int amount)

    {

        var next = Math.Clamp(recentCount + amount, 1, 30);

        if (next == recentCount) return;

        recentCount = next;

        ResetRecent(recent.ElementAtOrDefault(recentIndex)?.Key);

        try

        {

            Directory.CreateDirectory(settings.BaseDirectory);

            File.WriteAllText(preferencesPath, JsonSerializer.Serialize(recentCount));

        }

        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)

        { log.Write($"Could not save home preferences: {ex.Message}"); Status.Text = "Settings could not be saved."; }

        Render();

    }



    private async void KeyboardNavigation(object sender, KeyEventArgs e)

    {

        if(e.Key==Key.Snapshot || e.Key==Key.S && (Keyboard.Modifiers&(ModifierKeys.Windows|ModifierKeys.Shift))==(ModifierKeys.Windows|ModifierKeys.Shift)){BeginScreenSnipYield();return;}
        PromptInput.Use(this, keyboard: true);
        if (ReleaseNotesPanel.IsVisible)
        {
            if (e.Key != Key.Tab)
            {
                e.Handled = true;
                if (!e.IsRepeat && e.Key is Key.Escape or Key.Enter or Key.Space) DismissReleaseNotes();
                else if (e.Key == Key.Up) ReleaseNotesScroll.LineUp();
                else if (e.Key == Key.Down) ReleaseNotesScroll.LineDown();
                else if (e.Key == Key.PageUp) ReleaseNotesScroll.PageUp();
                else if (e.Key == Key.PageDown) ReleaseNotesScroll.PageDown();
            }
            return;
        }
        if (gameSearch is not null) { gameSearch.HandleKey(e); return; }
        if (HandleDesktopKeyboard(e)) return;
        var adventureKeys = AdventureInput;

        var key = adventureKeys ? e.Key switch { Key.W => Key.Up, Key.A => Key.Left, Key.S => Key.Down, Key.D => Key.Right, _ => e.Key } : e.Key;
        if (settingsOpen && SpineWidthField.IsKeyboardFocusWithin)
        {
            if (key == Key.Enter)
            {
                e.Handled = true;
                if (!e.IsRepeat && await SaveSpineWidth(SpineWidthField.Text) is { } error) SettingsError.Text = error;
            }
            else if (key == Key.Escape)
            {
                e.Handled = true;
                SpineWidthField.Text = spineWidthPixels.ToString(System.Globalization.CultureInfo.InvariantCulture);
                Focus();
            }
            return;
        }
        if (consoleNameEditor is { } consoleEditor && consoleEditor.Field.IsKeyboardFocusWithin)
        {
            if (key is Key.Enter or Key.Escape or Key.F4)
            {
                e.Handled = true;
                if (!e.IsRepeat) NavigateConsoleNames(key == Key.Enter ? PadAction.Play : key == Key.F4 ? PadAction.X : PadAction.Exit);
            }
            return;
        }

        if (adventureKeys && key is Key.Left or Key.Right or Key.Up or Key.Down)

        {

            var left = Keyboard.IsKeyDown(Key.Left);

            var right = Keyboard.IsKeyDown(Key.Right);

            var up = Keyboard.IsKeyDown(Key.Up);

            var down = Keyboard.IsKeyDown(Key.Down);

            PadAction? diagonal = up && right ? PadAction.NorthEast : down && right ? PadAction.SouthEast :

                down && left ? PadAction.SouthWest : up && left ? PadAction.NorthWest : null;

            if (diagonal is { } direction)

            {

                e.Handled = true;

                ExecuteInput(direction,fromPad:false);

                return;

            }

        }

        if (matchRequest is not null && key == Key.F4)
        {
            e.Handled = true;
            if (!e.IsRepeat) OpenMatchKeyboard();
            return;
        }

        if (matchRequest is not null && MatchSearch.IsKeyboardFocusWithin)

        {

            if (key is Key.Enter or Key.Down)

            {

                MatchCandidates.Focus();

                e.Handled = true;

                return;

            }

            if (key is not (Key.Escape or Key.F2 or Key.F8)) return;

        }

        if (desktopMode && settingsOpen && SettingsPanel.IsKeyboardFocusWithin &&
            !ThemePicker.IsDropDownOpen && !WallpaperModePicker.IsDropDownOpen && !SwitchCoverPicker.IsDropDownOpen &&
            WallpaperAnchorGrid.Visibility != Visibility.Visible &&
            consoleNameEditor is null && key is not (Key.F2 or Key.Escape))
            return;

        PadAction? action = key switch

        {

            Key.Left => PadAction.Previous,

            Key.Up => PadAction.Up,

            Key.Right => PadAction.Next,

            Key.Down => PadAction.Down,

            Key.Space when adventureEnabled && !settingsOpen && !detailsOpen => PadAction.Play,
            Key.Enter => PadAction.Play,

            Key.F1 when detailsOpen => PadAction.Exit,

        Key.PageUp => PadAction.AddTrailer,

        Key.PageDown => PadAction.Details,

            Key.Escape when !desktopMode && xmbEnabled && xmbGridCollection is not null => PadAction.Exit,
            Key.Escape when busy||screenshotReview is not null||managementOpen||matchRequest is not null => PadAction.Exit,
        Key.Escape when desktopMode && settingsOpen => avatarModsVisible ? PadAction.Exit : PadAction.Settings,
        Key.Escape when DesktopInput => PadAction.Exit,
            Key.Escape => !detailsOpen && !settingsOpen && !horizonEnabled && !switchEnabled && (xmbEnabled || bladesEnabled || shelf == Shelf.Recent) ? PadAction.Settings : PadAction.Exit,

            Key.F3 => PadAction.Search,

            Key.F5 when !detailsOpen || desktopMode => PadAction.Refresh,

            Key.X => PadAction.X,
            Key.Y => PadAction.Steam,

            Key.F6 when detailsOpen => PadAction.Details,

            Key.F8 when settingsOpen || matchRequest is not null => PadAction.Steam,
            Key.F8 => PadAction.ContextShortcut,
            Key.F9 when HorizonHome && !settingsOpen => PadAction.Options,

            Key.F2 => PadAction.Settings,

            _ => null

        };

        if (action is null) return;

        e.Handled = true;

        if (e.IsRepeat && action is not (PadAction.Previous or PadAction.Next or PadAction.Up or PadAction.Down)) return;

        ExecuteInput(action.Value, fromPad: false, keyboardRepeat: e.IsRepeat);

    }



    private bool IsConfirmEcho(bool fromPad)
    {
        var now=Environment.TickCount64;var source=fromPad?1:2;
        if(now-lastConfirmAt<220&&(confirmSources&source)==0){confirmSources|=source;return true;}
        lastConfirmAt=now;confirmSources=source;return false;
    }

    private void ExecuteInput(PadAction action, bool fromPad, bool keyboardRepeat = false)

    {

        var walking = AdventureInput && adventure?.CanWalk != false;
        if (!walking && pad.IsNavigationEcho(action, fromPad, keyboardRepeat)) return;
        PromptInput.Use(this, keyboard: !fromPad);
        if(action==PadAction.Play&&IsConfirmEcho(fromPad))return;

        if(action is PadAction.Previous or PadAction.Next or PadAction.Up or PadAction.Down)performance.BeginInteraction();
        HidePointer();

        if (!adventureEnabled && !busy && action is PadAction.Previous or PadAction.Next or PadAction.Up or PadAction.Down)

            PlayThemeNavigation();

        Execute(action);

    }



    private void Execute(PadAction action)

    {

        if (!startupComplete || collectionClosing) return;
        if (ReleaseNotesPanel.IsVisible)
        {
            if (action is PadAction.Play or PadAction.Exit) DismissReleaseNotes();
            else if (action == PadAction.Up) ReleaseNotesScroll.LineUp();
            else if (action == PadAction.Down) ReleaseNotesScroll.LineDown();
            else if (action == PadAction.AddTrailer) ReleaseNotesScroll.PageUp();
            else if (action == PadAction.Details) ReleaseNotesScroll.PageDown();
            return;
        }

        if (gameSearch is not null) { gameSearch.Navigate(action); return; }

        if (CoverTransitionActive)
        {
            if (action != PadAction.Exit || !detailsOpen) return;
            ClearCoverTransition(completed: true);
        }

        if (action == PadAction.ManageGame) { ManageHomeGame(); return; }

        if(managementOpen){NavigateManagement(action);return;}

        if (action == PadAction.Search && matchRequest is null && screenshotReview is null) { OpenGameSearch(); return; }

        if (busy && !(libraryRefreshing && detailsOpen && action == PadAction.Exit))
        {
            if (libraryRefreshing) DeferLibraryInput(action);
            else if (action == PadAction.Exit && launchWatch is not null && activeGameWindow == IntPtr.Zero) launchWatch.Cancel();
            else if (action is PadAction.Play or PadAction.X) ResumeRunningGame();
            return;
        }

        if (screenshotReview is not null) { NavigateScreenshotReview(action); return; }

        if (matchRequest is not null && NavigateMatchPicker(action)) return;

        if (!desktopMode && bladesEnabled && !settingsOpen && action == PadAction.Settings)
        {
            if (detailsOpen) CloseDetails();
            ChangeBlade(2);
            return;
        }

        if (settingsOpen)

        {

            if (WallpaperAnchorGrid.Visibility == Visibility.Visible) { NavigateWallpaperAnchorGrid(action); return; }
            if (WallpaperModePicker.IsDropDownOpen) { NavigateWallpaperMode(action); return; }
            if (SwitchCoverPicker.IsDropDownOpen) { NavigateSwitchCoverPicker(action); return; }

            if(!desktopMode && bladesEnabled && !ThemePicker.IsDropDownOpen && action is PadAction.AddTrailer or PadAction.Details){ChangeBlade(bladesPage+(action==PadAction.Details?1:-1));return;}

            if(ThemePicker.IsDropDownOpen) { NavigateThemePicker(action); return; }
            if (consoleNameEditor is not null && NavigateConsoleNames(action)) return;
            if (NavigateSettingsCategories(action)) return;
            if (settingsRow == SettingsRow.RecompGames && NavigateRecompGames(action)) return;
            if (settingsRow == SettingsRow.ConsoleNames && NavigateConsoleNames(action)) return;

            if (action is PadAction.Up or PadAction.Down)

            {

                var step = action == PadAction.Down ? 1 : -1;

                var navigation=SettingsNavigation;
                settingsRow=navigation[Math.Clamp(Array.IndexOf(navigation,settingsRow)+step,0,navigation.Length-1)];

                Render();

                var row = settingsGroups[settingsCategory].Rows.First(item => item.Row == settingsRow).Control;

                if (settingsRow == SettingsRow.ConsoleNames && consoleNameRows.ElementAtOrDefault(consoleNameIndex) is { } consoleRow)
                    consoleRow.Row.BringIntoView();
                else row.BringIntoView();

            }

            else if (settingsRow == SettingsRow.WallpaperAlignment && action is PadAction.Play or PadAction.Previous or PadAction.Next)
            {
                if (horizonEnabled) ChangeHorizonWallpaperAlignment(action == PadAction.Previous ? -1 : 1);
                else if (action == PadAction.Play) OpenWallpaperAnchorGrid();
            }

            else if (settingsRow == SettingsRow.WallpaperMode && action == PadAction.Play)
                WallpaperModePicker.IsDropDownOpen = true;

            else if (settingsRow is SettingsRow.WallpaperRandomStart or SettingsRow.WallpaperAudio && action is PadAction.Previous or PadAction.Next)

            {

                settingsRow=action==PadAction.Next?SettingsRow.WallpaperAudio:SettingsRow.WallpaperRandomStart;

                Render();

            }

            else if (settingsRow == SettingsRow.Theme && action is PadAction.Play or PadAction.Previous or PadAction.Next)

            {

                if(action==PadAction.Play) ThemePicker.IsDropDownOpen=true;

                else ApplyTheme((ThemeIndex + (action == PadAction.Next ? 1 : ThemeKeys.Length - 1)) % ThemeKeys.Length);

            }

            else if (settingsRow == SettingsRow.AdventurePixelDetail && action is PadAction.Play or PadAction.Previous or PadAction.Next)

                ChangeAdventurePixelDetail(action == PadAction.Previous ? -1 : 1);

            else if (settingsRow == SettingsRow.StandardBoxes && action == PadAction.Play) { if (StandardBoxesCheck.IsEnabled) StandardBoxesCheck.IsChecked = StandardBoxesCheck.IsChecked != true; }
            else if (ActivateAvatarModRow(settingsRow, action)) { }
            else if (settingsRow == SettingsRow.AvatarMods && action == PadAction.Play) ToggleAvatarModMenu();
            else if (settingsRow == SettingsRow.HorizonAvatar && action == PadAction.Play) OpenHorizonAvatar();
            else if (settingsRow == SettingsRow.AvatarSharing && action == PadAction.Play) OpenAvatarSharing();
            else if (settingsRow == SettingsRow.HomeScreenAvatar && action == PadAction.Play) SetHomeScreenAvatar(!homeScreenAvatarEnabled);
            else if (settingsRow == SettingsRow.AvatarPortrait && action == PadAction.Play) SetAvatarPortrait(!useAvatarPortrait);
            else if (settingsRow == SettingsRow.HorizonAvatarExport && action == PadAction.Play) SetHorizonAvatarExport(!exportHorizonAvatar);
            else if (settingsRow == SettingsRow.SwitchDark && action == PadAction.Play) SetSwitchDark(!switchDark);
            else if (settingsRow == SettingsRow.SwitchCovers && action == PadAction.Play) SwitchCoverPicker.IsDropDownOpen = true;
            else if (settingsRow == SettingsRow.XmbBoxes && action == PadAction.Play) XmbBoxesCheck.IsChecked = XmbBoxesCheck.IsChecked != true;
            else if (settingsRow == SettingsRow.StandardAngles && action == PadAction.Play) StandardAnglesCheck.IsChecked = StandardAnglesCheck.IsChecked != true;
            else if (settingsRow == SettingsRow.StandardSelector && action == PadAction.Play) StandardSelectorCheck.IsChecked = StandardSelectorCheck.IsChecked != true;
            else if(settingsRow==SettingsRow.BladesGem&&action==PadAction.Play)BladesGemCheck.IsChecked=BladesGemCheck.IsChecked!=true;
            else if(settingsRow==SettingsRow.BladesOpaqueSides&&action==PadAction.Play)BladesOpaqueSidesCheck.IsChecked=BladesOpaqueSidesCheck.IsChecked!=true;
            else if(settingsRow==SettingsRow.BladesWhiteText&&action==PadAction.Play)BladesWhiteTextCheck.IsChecked=BladesWhiteTextCheck.IsChecked!=true;
            else if(settingsRow==SettingsRow.AdventureHD2D&&action==PadAction.Play)AdventureHD2DCheck.IsChecked=AdventureHD2DCheck.IsChecked!=true;
            else if (settingsRow == SettingsRow.StaticWallpaper && action == PadAction.Play) BrowseStaticWallpaper();
            else if (settingsRow == SettingsRow.Wallpaper && action == PadAction.Play) BrowseWallpaper();

            else if(settingsRow==SettingsRow.WallpaperRandomStart&&action==PadAction.Play)WallpaperRandomStartCheck.IsChecked=WallpaperRandomStartCheck.IsChecked!=true;

            else if(settingsRow==SettingsRow.WallpaperAudio&&action==PadAction.Play)WallpaperAudioCheck.IsChecked=WallpaperAudioCheck.IsChecked!=true;

            else if (settingsRow == SettingsRow.Wallpaper && action is PadAction.X or PadAction.Refresh) ResetWallpaper();

            else if (settingsRow == SettingsRow.Wallpaper && action == PadAction.Steam) BrowseWallpaperEngine();

            else if (settingsRow == SettingsRow.ScreenshotInterval && action is PadAction.Previous or PadAction.Next)

                ChangeScreenshotInterval(action == PadAction.Previous ? -1 : 1);

            else if(settingsRow==SettingsRow.BladesOpacity&&action is PadAction.Previous or PadAction.Next)
                BladesOpacitySlider.Value=Math.Clamp(BladesOpacitySlider.Value+(action==PadAction.Next?5:-5),0,100);

            else if (settingsRow is SettingsRow.DiscStrength or SettingsRow.CartridgeStrength or SettingsRow.CartridgeTilt or SettingsRow.CoverSpacing or SettingsRow.XmbSpacing && action is PadAction.Previous or PadAction.Next)

            {

                var slider = settingsRow switch
                {
                    SettingsRow.DiscStrength => DiscStrengthSlider,
                    SettingsRow.CartridgeTilt => CartridgeTiltSlider,
                    SettingsRow.CoverSpacing => CoverSpacingSlider,
                    SettingsRow.XmbSpacing => XmbSpacingSlider,
                    _ => CartridgeStrengthSlider
                };

                slider.Value = Math.Clamp(slider.Value + (action == PadAction.Next ? 5 : -5), slider.Minimum, slider.Maximum);

            }

            else if (settingsRow == SettingsRow.TrailerDelay && action is PadAction.Previous or PadAction.Next)

                ChangeTrailerDelay(action == PadAction.Previous ? -1 : 1);

            else if (settingsRow == SettingsRow.HomeTrailers && action is PadAction.Play or PadAction.Previous or PadAction.Next)

                ToggleHomeTrailers();

            else if (settingsRow == SettingsRow.TrailerCache && action is PadAction.Play or PadAction.Previous or PadAction.Next)
                ToggleTrailerCache();

            else if (settingsRow == SettingsRow.CoverOverlays && action is PadAction.Play or PadAction.Previous or PadAction.Next)
                _ = ToggleCoverOverlays();
            else if (settingsRow == SettingsRow.CartridgeMedia && action == PadAction.Play)
                ToggleCartridgeMedia();
            else if (settingsRow == SettingsRow.PcCoverOverlays && action == PadAction.Play)
                _ = TogglePcOverlays();
            else if (settingsRow == SettingsRow.MergePcCollections && action == PadAction.Play)
                TogglePcCollections();
            else if (settingsRow == SettingsRow.SpineWidth && action == PadAction.Play)
                EditSpineWidth();

            else if (settingsRow == SettingsRow.ScreenshotCleanup && action is PadAction.Play or PadAction.Previous or PadAction.Next)

                ToggleScreenshotCleanup();

            else if (settingsRow == SettingsRow.DesktopMode && action == PadAction.Play) SetDesktopMode(!desktopMode);
            else if(settingsRow==SettingsRow.ThemeSounds&&action==PadAction.Play){themeSounds=!themeSounds;SaveAudioOptions();Render();}
            else if(settingsRow==SettingsRow.AdventureAmbience&&action==PadAction.Play){adventureAmbience=!adventureAmbience;SaveAudioOptions();Render();}
            else if(settingsRow==SettingsRow.ControllerSetup&&action==PadAction.Play)OpenControllerSetup();
            else if (settingsRow == SettingsRow.LibraryTools && action == PadAction.Play) OpenLibraryTools();
            else if (settingsRow == SettingsRow.HiddenGames && action == PadAction.Play) OpenHiddenGames();
            else if (settingsRow == SettingsRow.SyncLibraryArtwork && action == PadAction.Play) OpenLibraryArtworkSync();
            else if (settingsRow == SettingsRow.ShortcutFolder && action == PadAction.Play) ChooseShortcutFolder();
            else if (settingsRow == SettingsRow.ScanSpines && action == PadAction.Play) OpenSpineScan();
            else if (settingsRow == SettingsRow.ScanShortcuts && action == PadAction.Play) _ = ScanShortcutFolder();
            else if (settingsRow == SettingsRow.AddShortcut && action == PadAction.Play) _ = PickGameShortcut();
            else if (settingsRow == SettingsRow.NoSteamLogos && action is PadAction.Play or PadAction.Previous or PadAction.Next)
            {
                noSteamLogosCheck.IsChecked = noSteamLogosCheck.IsChecked != true;
                _ = SaveLogoPreference();
            }
            else if (settingsRow == SettingsRow.EpicGames && action == PadAction.Play) OpenEpicGames();
            else if (settingsRow == SettingsRow.FirstRunSetup && action == PadAction.Play) OpenFirstRunSetup();
            else if (settingsRow == SettingsRow.Fullscreen && action == PadAction.Play) SetFullscreen(!fullscreen);
            else if (settingsRow == SettingsRow.HomeButtonListener && action == PadAction.Play)
                SetHomeButtonListener(HomeButtonListenerCheck.IsChecked != true);
            else if (settingsRow == SettingsRow.DiscordPresence && action == PadAction.Play)
                SetDiscordPresence(discordApplicationId is null);
            else if(settingsRow==SettingsRow.UpdateRecovery&&action==PadAction.Play)OpenSteamBoyUpdates();


            else if (settingsRow == SettingsRow.RecentCount && action is PadAction.Previous or PadAction.Next)

                ChangeRecentCount(action == PadAction.Previous ? -1 : 1);

            if (action is PadAction.Exit or PadAction.Settings)

            {

                settingsOpen = false;

                if(bladesEnabled&&!detailsOpen&&bladesPage==2){bladesPage=1;bladesFocus=0;}

                var reopen = detailsOpen && Selected?.Key != settingsDetailKey;

                settingsDetailKey = null;

                if (reopen)

                {

                    CloseDetails();

                    OpenGameDetails();

                }

                Render(true);

                RestoreDetailsInput();
                if (detailsOpen && !reopen) ResumeDetailTrailer();

            }

            return;

        }

        if (action == PadAction.Exit && detailsOpen && !mediaExpanded && SupportsCoverTransition)
        {
            LeaveDetailsWithCover();
            return;
        }
        // Handle library shortcuts before theme-specific navigation. Dialogs above
        // keep their own bindings. The gamepad reports Y as PadAction.Steam.
        if (action == PadAction.X)
        {
            if (detailsOpen) SetMediaExpanded(false);
            if (Selected is not null) _ = Play();
            return;
        }
        if (action == PadAction.Steam)
        {
            if (EditHorizonAvatar(this)) Render(false);
            return;
        }
        if (action == PadAction.ContextShortcut && !HorizonHome && CollectionToEdit is { } collectionToEdit)
        {
            EditCollection(this, collectionToEdit);
            return;
        }
        if (NavigateDesktopHome(action)) return;
        if (action != PadAction.Settings && !desktopMode && NavigateActiveTheme(action)) return;

        switch (action)

        {

            case PadAction.Previous:

            case PadAction.Next:

                StepHorizontal(action == PadAction.Next ? 1 : -1);

                break;

            case PadAction.Up:

                if (shelf == Shelf.Recent) EnterStandardCollections(true);
                else if(shelf==Shelf.Members&&!upperCollections)ReturnToCollections();
                else if(shelf==Shelf.Collections&&!upperCollections)shelf=Shelf.Recent;
                else if(shelf==Shelf.Collections&&upperCollections&&!collectionOpening&&SelectedCollection is not null){OpenCollection(collectionIndex);return;}

                Render(true);

                ScrollToShelf();

                break;

            case PadAction.Down:

                if (shelf == Shelf.Recent) EnterStandardCollections(false);
                else if(shelf==Shelf.Members&&upperCollections)ReturnToCollections();
                else if(shelf==Shelf.Collections&&upperCollections)shelf=Shelf.Recent;

                else if(shelf==Shelf.Collections&&!upperCollections&&!collectionOpening&&SelectedCollection is not null){OpenCollection(collectionIndex);return;}

                Render(true);

                ScrollToShelf();

                break;

            case PadAction.Play:

                if (shelf == Shelf.Collections && SelectedCollection is not null) OpenCollection(collectionIndex);

                else OpenGameDetails();

                break;

            case PadAction.Details:

            case PadAction.AddTrailer:

                if(shelf is Shelf.Collections or Shelf.Members && library.Collections.Count>0)

                    StepStandardCollection(action==PadAction.Details?1:-1);

                break;

            case PadAction.Exit:

                if (collectionOpening && !detailsOpen) { ReturnToCollections(); break; }
                if (detailsOpen) CloseDetails();

                else if (shelf == Shelf.Members) ReturnToCollections();

                else if (shelf == Shelf.Collections && openCollection is not null)

                {

                    openCollection = null;

                    ResetMembers(false);

                }

                else if (shelf == Shelf.Collections) shelf = Shelf.Recent;

                else return;

                Render(true);

                ScrollToShelf();

                break;

            case PadAction.Settings:

                settingsDetailKey = detailsOpen ? Selected?.Key : null;

                if (detailsOpen) { StopGalleryMovie(); CancelTrailerPreparation(); }

                settingsOpen = true;
                settingsRailFocused = true;
                settingsCategory = 0;
                settingsRailAction = SettingsRailAction.None;


                settingsRow = SettingsRow.Theme;

                Render(true);

                SettingsScroll.ScrollToTop();
                if (desktopMode) DesktopSettingsClose.Focus();

                break;

            case PadAction.Refresh: _ = Refresh(); break;

            case PadAction.ContextShortcut: OpenSteamFromLauncher(); break;

        }

    }



    private void OpenSteamFromLauncher()
    {
        focusReturnTimer.Stop();
        try { steam.OpenSteam(); }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        { Status.Text = "Steam could not open."; log.Write(ex.ToString()); }
    }

    private void StepHorizontal(int step)

    {

        static int Move(int index, int amount, int length) => Math.Clamp(index + amount, 0, Math.Max(0, length - 1));

        switch (shelf)

        {

            case Shelf.Recent:
                var next = Move(recentIndex, step, recent.Count);
                if (next == recentIndex) return;
                recentIndex = next;
                if (ThemeIndex == 0 && !statusMedia && Selected is { } game)
                {
                    RenderStandardGameSelection(game,Cases,recentIndex);
                    return;
                }
                break;

            case Shelf.Collections: collectionOpenSequence++;var indices=StandardCollectionIndices;if(indices.Length>0)collectionIndex=indices[Move(Math.Max(0,StandardCollectionPosition),step,indices.Length)];break;

            case Shelf.Members:
                var nextMember = Move(memberIndex, step, openCollection?.Games.Count ?? 0);
                if (nextMember == memberIndex) return;
                memberIndex = nextMember;
                if (ThemeIndex == 0 && !statusMedia && Selected is { } member)
                {
                    RenderStandardGameSelection(member,MembersRow,memberIndex);
                    return;
                }
                break;

        }

        Render(true);

    }



    private async Task Play()

    {

        if (Selected is not { } game) return;

        var launchedFromHome=!detailsOpen&&!adventureEnabled;
        if(detailsOpen)SetDetailFocus(DetailFocus.Play);
        while(checkingPrimaryAction)await Task.Delay(25,closing.Token);

        await RefreshPrimaryAction();

        if(Selected?.Key!=game.Key)return;

        if(ResumeRunningGame())return;

        if(BlockAvatarModLaunch(game))return;

        if(busy)return;

        var installation=primaryAction?.Key==game.Key?primaryAction.Installation:SteamInstallation.Read(game,library.Libraries);

        if(!installation.Installed){await OpenSteamInstall(game,installation);return;}

        if(!game.IsShortcut&&game.InstallDirectory is null&&installation.Directory is { } installed)game=game with{InstallDirectory=installed};

        focusReturnTimer.Stop();returnFocusUntil=0;

        CancelHover();

        StopGalleryMovie();

        homeLaunchPromoted=false;
        busy = true;sessionWork=true;UpdateGameWorkBudget();

        PlayButton.IsEnabled = false;

        DetailPlayButton.IsEnabled = false;

        LaunchMessage.Text = DetailStatus.Text = Status.Text = "Opening Steam Big Picture…";

        LaunchShield.Visibility = Visibility.Visible;

        Topmost = fullscreen;

        var refreshHistory = false;

        var screenshots = Array.Empty<string>();

        var capture = screenshotterGame == game.Key ? NewScreenshotSession(game) : null;

        using var captureCancellation = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);

        using var launchCancellation=CancellationTokenSource.CreateLinkedTokenSource(closing.Token);launchWatch=launchCancellation;

        var launchIntro=BeginLaunchPresentation(game,launchCancellation.Token);
        var handoffWatch=System.Diagnostics.Stopwatch.StartNew();

        Task<string[]>? captureTask = null;
        using var presenceCancellation = CancellationTokenSource.CreateLinkedTokenSource(launchCancellation.Token);
        Task? presenceTask = null;

        pad.Reset();

        try

        {

            await pad.SetGameInput(true);
            log.Write("Released SteamBoy DirectInput devices before game startup.");
            if (!await steam.PrepareBigPicture(launchCancellation.Token))

            {

                DetailStatus.Text = Status.Text = "Steam Big Picture did not open. Open it in Steam, then try again.";

                await Restore();

                return;

            }

            if (BlockAvatarModLaunch(game)) return;
            LaunchMessage.Text = DetailStatus.Text = Status.Text = $"Launching {game.Name}…";
            if (SmashAvatarMiis.ImportDirectory(game) is { } miiDirectory)
            {
                try
                {
                    await SmashAvatarMiis.Export(miiDirectory, AvatarProfiles, launchCancellation.Token);
                }
                catch (Exception ex) when (IsAvatarFileError(ex))
                { log.Write($"OpenSmash avatar profiles: {ex.Message}"); }
            }

            if (FullDexFireRed.Matches(game))
            {
                var model = Path.Combine(AvatarProfiles.DirectoryFor(AvatarProfiles.Main), HorizonAvatarProfiles.ModelFile);
                var options = await Task.Run(() => FullDexFireRed.Prepare(game, settings.BaseDirectory, model), launchCancellation.Token);
                if (options is not null && !string.Equals(game.LaunchOptions, options, StringComparison.OrdinalIgnoreCase))
                {
                    if (!await ShortcutImport.SetLaunchOptions(game, options, launchCancellation.Token))
                    {
                        log.Write("Steam did not confirm the FireRed shortcut update. Launch cancelled to avoid opening a different save.");
                        await Restore();
                        DetailStatus.Text = Status.Text = "Steam could not update FireRed. Check the active Steam account and try again.";
                        return;
                    }
                    log.Write($"Updated Steam shortcut {game.ArtworkId} for the FullDex FireRed avatar copy.");
                    library = ShortcutImport.Apply(library, reconcile: false);
                }
            }
            var dispatched=false;var attached=IntPtr.Zero;SessionOutcome outcome;

            void Handoff(IntPtr window){launchIntro.GetAwaiter().GetResult();Dispatcher.Invoke(()=>{
                    launchCancellation.Token.ThrowIfCancellationRequested();
                    if(!HandoffToGameWindow(window,launchCancellation.Token))return;
                    var firstHandoff=activeGameWindow==IntPtr.Zero;

                    BeginUsage(game);activeGame=game;activeGameWindow=window;workGameWindow=window;workGamePid=Desktop.WindowProcessId(window);

                    if(firstHandoff){performance.Record("Game handoff",handoffWatch.Elapsed.TotalMilliseconds);if(launchedFromHome)PromoteHomeLaunch(game);}

                    if(attached!=IntPtr.Zero)lock(gameStatusLock)manualGameWindows[game.Key]=(window,Desktop.WindowProcessId(window));

                    primaryAction=new(game.Key,"Resume",window,installation);UpdatePrimaryActionLabels();

                    LaunchCancelHint.Visibility=Visibility.Collapsed;LaunchMessage.Text=$"Playing {game.Name}";

                    if (capture is not null)

                    {

                        capture.Follow(window);

                        captureTask ??= capture.Capture(captureCancellation.Token);

                    }

            });}

            while(true){

            outcome = await Task.Run(() => session.RunAsync(game, () => Dispatcher.Invoke(() =>

            {

                closing.Token.ThrowIfCancellationRequested();

                if (!dispatched)
                {
                    steam.Launch(game);
                    dispatched = true;
                    if (discordApplicationId is { } applicationId)
                        presenceTask = DiscordPresence.Run(applicationId, MatchedTitle(game), DiscordArtwork(game), log,
                            presenceCancellation.Token);
                }

            }), message => Dispatcher.BeginInvoke(() => DetailStatus.Text = Status.Text = message), launchCancellation.Token,

                Handoff, library.Root, Handoff,attachExisting:dispatched,attachedWindow:attached,
                loadingWindow: window => Dispatcher.Invoke(() =>
                {
                    if (launchCancellation.IsCancellationRequested || activeGameWindow != IntPtr.Zero) return;
                    Topmost = false;
                    Desktop.MinimizeBigPicture();
                    Desktop.PlaceBehindGame(this, window);
                    LaunchMessage.Text = DetailStatus.Text = Status.Text = "Loading shaders…";
                    log.Write($"{game.Key}: waiting for the playable window while shaders load.");
                })));

            if(outcome.Result!=SessionResult.StartupTimedOut)break;

            var recovery=ChooseToolAction(this,"Still waiting for "+game.Name,new[]{"Keep looking (does not launch again)","Choose the game window","Return to SteamBoy"});

            if(recovery==0)continue;

            if(recovery==1){var windows=Desktop.GameWindows();var selection=ChooseToolAction(this,"Choose the game window",windows.Select(w=>w.Title));if(selection>=0&&selection<windows.Count){attached=windows[selection].Handle;continue;}}

            break;

            }

            presenceCancellation.Cancel();
            if (presenceTask is not null) await presenceTask;
            captureCancellation.Cancel();

            if (captureTask is not null)

            {

                SetScreenshotterGame(null);

                screenshots = await captureTask;

            }

            if (closing.IsCancellationRequested) return;

            DetailStatus.Text = Status.Text = outcome.Result switch

            {

                SessionResult.Exited => $"Returned from {game.Name}",

                SessionResult.StartupTimedOut => "Game window not detected. Check the log or set TrackPaths.",

                _ => "Steam launch requested. Set TrackPaths to restore automatically for this shortcut."

            };

            refreshHistory = outcome.Result == SessionResult.Exited;

            if(refreshHistory)ReadyAfterGame();
            if (outcome.Result != SessionResult.Untracked) await Restore(refreshHistory);


        }

        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }

        catch (OperationCanceledException) when (launchCancellation.IsCancellationRequested){session.Detach();Status.Text=DetailStatus.Text="Returned to SteamBoy. The game was not closed.";await Restore();}

        catch (Exception ex)

        {

            if (captureTask is not null)

            {

                captureCancellation.Cancel();

                SetScreenshotterGame(null);

            }

            log.Write(ex.ToString());

            DetailStatus.Text = Status.Text = $"Launch failed. Details in {log.Path}";

            if (!closing.IsCancellationRequested) await Restore();

        }

        finally

        {

            launchCancellation.Cancel();if(!detailsReturning)ClearLaunchPresentation();
            if (presenceTask is not null) await presenceTask;
            EndUsage();sessionWork=false;UpdateGameWorkBudget();
            captureCancellation.Cancel();launchWatch=null;if(capture is not null)SetScreenshotterGame(null);

            busy = false;

            activeGame=null;activeGameWindow=IntPtr.Zero;primaryAction=null;

            if (!closing.IsCancellationRequested)

            {

                Topmost = fullscreen;

                if(!detailsReturning)LaunchShield.Visibility = Visibility.Collapsed;

                PlayButton.IsEnabled = DetailPlayButton.IsEnabled = true;

                focusReturnTimer.Start();

            }

        }

        if (refreshHistory && !closing.IsCancellationRequested)

        {

            await FinishDetailsReturn();
            if (screenshots.Length > 0) await ReviewScreenshots(game, screenshots);

            if (!closing.IsCancellationRequested){await RefreshLibrary(detailsOpen);await RefreshPrimaryAction();}

        }

    }



    private void ReadyAfterGame()
    {
        activeGame=null;activeGameWindow=IntPtr.Zero;primaryAction=null;
        if (homeLaunchPromoted)
        {
            homeLaunchPromoted = false;
            returningDiscMotion = Cases.StopFeaturedMotion();
            Cases.FeaturedLaunching = false;
            Render(false);
            if (Cases.VisibleFeatured is { IsDisc: false }) Cases.RestoreFeaturedPose();
            CancelDetailsReturn();
        }
        else BeginDetailsReturn();
        gameHandoffTimer?.Stop();
        handoffWindow = IntPtr.Zero;
        if (!detailsReturning) ClearLaunchPresentation();
        EndUsage();
        sessionWork = busy = steamUiHandoff = false;
        PlayButton.IsEnabled = DetailPlayButton.IsEnabled = true;
        _ = pad.SetGameInput(false);
        pad.Reset();
    }

    private Task Restore(bool afterGame = false)
    {
        if (afterGame) Desktop.MinimizeBigPicture();
        return RestoreLauncher(afterGame ? steam.ExitBigPicture : null);
    }

    private async Task RestoreLauncher(Action? closeBigPicture)
    {
        var afterGame = closeBigPicture != null;
        if (afterGame)
        {
            returnFocusUntil = Environment.TickCount64 + 6000;
            lastReturnWindow = IntPtr.Zero;
            lastReturnInput = null;
            nextReturnAttempt = 0;
        }

        Topmost = fullscreen;
        WindowState = WindowState.Normal;
        steamUiHandoff = false;
        inputTimer.Start();
        focusReturnTimer.Start();
        if (closeBigPicture != null)
        {
            // Request activation before restarting Wallpaper Engine. The return timer
            // also checks for late focus changes after the renderer starts.
            Desktop.Activate(this);
            var protection = Desktop.ProtectGameReturn(this, closing.Token);
            log.Write($"Game return: protecting foreground during Big Picture exit={!protection.IsCompleted}.");
            closeBigPicture();
            UpdateGameWorkBudget();
        }

        var consecutive = 0;
        var attempts = afterGame ? 20 : 8;
        for (var attempt = 0; attempt < attempts && !closing.IsCancellationRequested && !yieldedForAppSwitch; attempt++)
        {
            if (!Desktop.ForegroundIs(this))
            {
                if (!afterGame) Desktop.Activate(this);
                else if (!RequestReturnFocus() && attempt >= 3) break;
            }
            consecutive = Desktop.ForegroundIs(this) ? consecutive + 1 : 0;
            if (consecutive == 3)
            {
                pad.Reset();
                Topmost = fullscreen;
                Focus();
                System.Windows.Input.Keyboard.Focus(this);
                log.Write(afterGame ? "Game return verified SteamBoy foreground and controller polling." :
                    "Launcher restored and activated.");
                return;
            }
            if (attempt + 1 < attempts) await Task.Delay(afterGame ? 60 : 150);
        }

        if (closing.IsCancellationRequested || yieldedForAppSwitch) return;
        Desktop.Signal(this);
        log.Write($"Launcher restored. Windows left {Desktop.ForegroundStatus()} in the foreground.");
    }

    private bool preparingForegroundMedia;

    internal void PrepareForegroundMedia()
    {
        preparingForegroundMedia = true;
        if (HorizonHome && !settingsOpen) HorizonView.WarmAvatar();
        UpdateOtherThemeAvatarActivity();
        if (theme is not null) UpdateWallpaperPlayback();
    }

    internal async Task TakeForeground()

    {

        CrashDiagnostics.Stage("Rendering the foreground view and enabling input");
        FakeSteam.Windows.GuideLauncher.SetVisible(true);

        startupComplete = true;
        preparingForegroundMedia = false;

        Render(false);
        UpdateLayout();
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);

        ShowActivated = true;

        Topmost = fullscreen;

        Desktop.Activate(this);
        ShowReleaseNotesIfNew();

        inputTimer.Start();

        focusReturnTimer.Start();

        CrashDiagnostics.Stage("Ready");
        UpdateWallpaperPlayback();

    }



    internal void HideResident()

    {

        FakeSteam.Windows.GuideLauncher.SetVisible(false);

        startupComplete = false;
        preparingForegroundMedia = false;
        yieldedForAppSwitch = false;

        inputTimer.Stop();

        focusReturnTimer.Stop();

        CancelHover();

        StopGalleryMovie();


        Topmost = false;

        Hide();

    }



    internal void ResetToHome()

    {

        HidePointer();
        ResetVideoChoiceForLaunch();

        adventure?.ResetHome();

        xmbColumn=0;xmbGameIndex=0;xmbGridCollection=null;bladesPage=1;bladesFocus=0;bladesInCollection=false;
        horizonSection = horizonIndex = 0;
        horizonShelf = HorizonShelf.Sections;
        horizonFolderId = null;

        settingsOpen = false;

        settingsDetailKey = null;

        CloseDetails();

        CloseScreenshotReview();

        openCollection = null;

        ResetMembers(false);

        shelf = Shelf.Recent;

        JumpViewportTo(RecentPage);

        Render(false);

        ScrollToShelf();

    }



    private void KeepReturnFocus()

    {
        if(!IsVisible||closing.IsCancellationRequested)return;
        if(YieldToScreenSnip()||managementWorking)return;

        if (WindowState != WindowState.Normal || Environment.TickCount64 > returnFocusUntil || steamUiHandoff)

        {

            return;

        }

        if (Desktop.ForegroundOwnedBy(this)) return;
        if (!RequestReturnFocus()) return;
        if (Desktop.ForegroundIs(this))

        {

            pad.Reset();

            log.Write("Reclaimed SteamBoy focus from another window.");

        }

    }



    private void PlayClicked(object sender, RoutedEventArgs e) => Execute(PadAction.Play);

    private void DetailPlayClicked(object sender, RoutedEventArgs e) { if (!ResumeRunningGame()&&!busy) _ = Play(); }

    private void NextCollectionClicked(object sender, RoutedEventArgs e) => Execute(PadAction.Details);

    private void PreviousCollectionClicked(object sender, RoutedEventArgs e) => Execute(PadAction.AddTrailer);

    private void XClicked(object sender, RoutedEventArgs e) => Execute(PadAction.X);

    private void YClicked(object sender, RoutedEventArgs e) => Execute(PadAction.Steam);

    private void SettingsClicked(object sender, RoutedEventArgs e) => Execute(PadAction.Settings);

    private void FewerRecent(object sender, RoutedEventArgs e) => ChangeRecentCount(-1);

    private void MoreRecent(object sender, RoutedEventArgs e) => ChangeRecentCount(1);

    private void ExitClicked(object sender, RoutedEventArgs e) => Execute(PadAction.Exit);



    private void QuitMenuClicked(object sender, RoutedEventArgs e) { if(settingsOpen&&!busy)OpenQuitMenu(); }

    internal async void QuitCompletely()

    {

        if (ExitResident) return;
        ExitResident = true;
        if (liveWallpaperRequest is { } wallpaper)
        {
            StopLiveWallpaper(clearFrame: false);
            await wallpaper.Closed.Task;
        }

        Close();

        Application.Current.Shutdown();

    }

}







