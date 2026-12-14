using System.Diagnostics;

using System.Text.Json;

using System.Windows;

using System.Windows.Controls;

using System.Windows.Media;

using FakeSteam.Steam;

using FakeSteam.Windows;

namespace FakeSteam.Presentation;

public partial class LauncherWindow

{

    private bool NavigateActiveTheme(PadAction action){if(detailsOpen)return NavigateDetails(action);if(adventureEnabled){adventure?.Navigate(action);return true;}if(xmbEnabled)return NavigateXmb(action);if(bladesEnabled)return NavigateBlades(action);if(horizonEnabled)return NavigateHorizon(action);if(switchEnabled)return NavigateSwitch(action);return false;}

    private Game? toolGame;private ControllerSheet? libraryTools;

    private readonly PerformanceJournal performance=new();private readonly Stopwatch startupWatch=Stopwatch.StartNew();

    private static readonly string[] ThemeNames = ["Standard", "Adventure", "XMB", "Blades", "Horizon", "Switch"];
    private string ThemeName => ThemeNames[ThemeIndex];

    private void MonitorPerformance(object? sender, EventArgs e)
    {
        if (e is RenderingEventArgs frame)
        {
            performance.Frame(IsActive && IsVisible && WindowState == WindowState.Normal && !busy,
                frame.RenderingTime, ThemeName, adventureEnabled ? null : CarouselMotion.TargetFramesPerSecond);
            RenderViewportScroll(frame.RenderingTime);
        }
        UpdateHomeTitleDuringMotion();
    }

    private void LibraryToolsClicked(object sender,RoutedEventArgs e)=>OpenLibraryTools();

    private IReadOnlyList<Game> AllGames()=>library.Games.Concat(library.Recent).Concat(library.Collections.SelectMany(c=>c.Games)).DistinctBy(g=>g.Key).OrderBy(g=>g.Name,StringComparer.CurrentCultureIgnoreCase).ToArray();

    private HashSet<string> FavouriteKeys(){try{return File.Exists(Path.Combine(settings.BaseDirectory,"favourites.json"))?JsonSerializer.Deserialize<HashSet<string>>(File.ReadAllText(Path.Combine(settings.BaseDirectory,"favourites.json")))??[]:[];}catch(Exception ex)when(ex is IOException or JsonException){return [];}}

    private void ToggleFavourite(Game game){var keys=FavouriteKeys();if(!keys.Add(game.Key))keys.Remove(game.Key);File.WriteAllText(Path.Combine(settings.BaseDirectory,"favourites.json"),JsonSerializer.Serialize(keys));}

    private async void OpenLibraryTools(){

        if(busy||libraryTools is not null||theme is null)return;CancelHover();StopGalleryMovie();

        var sheet=new ControllerSheet(this,"Library tools",ThemeIndex,true);libraryTools=sheet;Game? chosen=null;SteamCollection? chosenCollection=null;var tab=0;var filter=0;var all=AllGames();var favourites=FavouriteKeys();var recentKeys=library.Recent.Select(g=>g.Key).ToHashSet();var auditRows=new List<(Game Game,string Issue)>();var gameRows=new List<Game>();var collectionRows=new List<SteamCollection>();var running=new HashSet<string>();var recentAdded=new Dictionary<string,DateTimeOffset>();

        try{var p=Path.Combine(settings.BaseDirectory,"library-first-seen.json");if(File.Exists(p))recentAdded=JsonSerializer.Deserialize<Dictionary<string,DateTimeOffset>>(File.ReadAllText(p))??[];}catch(Exception ex)when(ex is IOException or JsonException){log.Write(ex.Message);}

        var names=new[]{"All games","Installed","Favourites","Recently played","Recently added (since tracking began)","Running","Collections"};

        void Paint(){

            sheet.Heading.Text="Library tools / "+new[]{"Search","Maintenance","Backup and recovery","Performance and diagnostics"}[tab];sheet.Query.Visibility=tab==0?Visibility.Visible:Visibility.Collapsed;

            if(tab==0){var query=sheet.Query.Text.Trim();collectionRows=filter==6?BrowseCollections.Where(c=>LibrarySearch.Matches(c.Name,query)).ToList():[];

                var filtered=all.Where(g=>LibrarySearch.Matches(g.Name,query));filtered=filter switch{1=>filtered.Where(g=>SteamInstallation.Read(g,library.Libraries).Installed),2=>filtered.Where(g=>favourites.Contains(g.Key)),3=>filtered.Where(g=>recentKeys.Contains(g.Key)),4=>filtered.OrderByDescending(g=>recentAdded.GetValueOrDefault(g.Key)),5=>filtered.Where(g=>running.Contains(g.Key)),6=>[],_=>filtered};gameRows=filtered.Take(1000).ToList();

                sheet.SetRows(filter==6?collectionRows.Select(c=>$"{c.Name}  /  {c.Games.Count} games"):gameRows.Select(g=>$"{(favourites.Contains(g.Key)?"[Favourite] ":"")}{g.Name}  /  {theme.GetMetadata(g).Platform}"));sheet.Status.Text=$"{names[filter]} · {sheet.Rows.Items.Count} results\nA Open · B Back · X Keyboard · Y Filter · LB / RB Page · View Favourite";

            }else if(tab==1){sheet.SetRows(new[]{"Scan artwork, spines, metadata and trailers","Refresh metadata and media indexes","Download missing trailers in the background",gameMedia.DownloadsPaused?"Resume trailer downloads":"Pause trailer downloads",$"Trailer storage: {gameMedia.CacheBytes()/1073741824d:0.00} / {gameMedia.CacheLimitGiB} GB (A cycles limit)","Remove trailers not played in 90 days","Apply trailer storage limit now","Cancel queued trailer downloads","Asset workbench","Collection roles","Scan for missing left spines","Edit collections"});sheet.Status.Text="Manual images, imported trailers, screenshots and match choices are preserved. B cancels a running batch. LB / RB Page.";}

            else if(tab==2){sheet.SetRows(new[]{"Create backup","Restore a backup","Open backups folder","Restore saved collection memberships in Steam",$"Roll back SteamBoy ({UpdateRecovery.VersionOf(UpdateRecovery.Previous(Environment.ProcessPath!))??"no previous version saved"})"});sheet.Status.Text="Backups include preferences, match choices, manual media, collection memberships, Steam custom artwork and project assets. A rollback backup is created before restoring. Games and automatic trailer downloads are excluded.";}

            else{sheet.SetRows(new[]{"Refresh measurements","Export diagnostic report","Open reports folder","Open visual comparison report"});sheet.Status.Text=performance.Report()+"\n\nA Select · B Back · LB / RB Page";}

        }

        async Task Work(Func<CancellationToken,Task<string>> work){sheet.Working=true;sheet.Status.Text="Working... B cancels and returns.";try{var message=await work(sheet.Lifetime.Token);if(sheet.IsVisible){sheet.Working=false;Paint();sheet.Status.Text=message;}}catch(OperationCanceledException){}catch(Exception ex){log.Write(ex.ToString());if(sheet.IsVisible){sheet.Working=false;sheet.Status.Text="Could not complete: "+ex.Message;}}}

        sheet.RefreshOnQueryChange(() => { if (!sheet.Working && tab == 0) Paint(); });

        sheet.Command+=async action=>{try{

            if(action is PadAction.AddTrailer or PadAction.Details){tab=(tab+(action==PadAction.Details?1:3))%4;Paint();}

            else if(tab==0&&action==PadAction.Steam){filter=(filter+1)%names.Length;if(filter==5){sheet.Working=true;sheet.Status.Text="Finding running games...";try{running=await Task.Run(()=>all.Where(g=>ReadPrimaryAction(g).Window!=IntPtr.Zero).Select(g=>g.Key).ToHashSet(),sheet.Lifetime.Token);}catch(OperationCanceledException){}finally{sheet.Working=false;}}if(sheet.IsVisible)Paint();}

            else if(tab==0&&action is PadAction.Search or PadAction.Refresh&&filter!=6&&gameRows.ElementAtOrDefault(sheet.Rows.SelectedIndex) is {} retry)await Work(async token=>{gameMedia.RetryMedia(retry,theme.MediaIdentity(retry).SteamId);var media=await gameMedia.Read(retry,library.UserDirectory,theme.MediaIdentity(retry).SteamId,token);if(media.Items.FirstOrDefault(m=>m.IsTrailer) is {} trailer)await gameMedia.Playable(trailer,token);return "Media retried for "+retry.Name+". Open the game to view available media or fix its match.";});

            else if(tab==0&&action==PadAction.Settings&&filter!=6&&gameRows.ElementAtOrDefault(sheet.Rows.SelectedIndex) is {} favourite){ToggleFavourite(favourite);favourites=FavouriteKeys();Paint();}

        }catch(OperationCanceledException){}catch(Exception ex){log.Write(ex.ToString());if(sheet.IsVisible){sheet.Working=false;sheet.Status.Text="Could not complete: "+ex.Message;}}
        };

        sheet.Chosen+=async index=>{try{

            if(tab==0){if(filter==6)chosenCollection=collectionRows.ElementAtOrDefault(index);else chosen=gameRows.ElementAtOrDefault(index);sheet.Close();return;}

            if(tab==1){

                if(index==0){await Work(async token=>{

                    auditRows.Clear();await gameMedia.LaunchBox.Prepare(all,theme).WaitAsync(token);

                    for(var i=0;i<all.Count;i++){token.ThrowIfCancellationRequested();var g=all[i];var media=await gameMedia.Read(g,library.UserDirectory,theme.MediaIdentity(g).SteamId,token,background:true);var issues=LibraryIssues(g,theme,media);if(issues.Count>0)auditRows.Add((g,string.Join(", ",issues)));sheet.Status.Text=$"Scanning {i+1} / {all.Count}: {g.Name}";}

                    return $"Scan complete: {auditRows.Count} games need attention.";

                });if(sheet.IsVisible&&auditRows.Count>0){var target=OpenLibraryHealth(sheet,auditRows);if(target is not null){chosen=target;sheet.Close();}}}

                else if(index==1)await Work(async token=>{
                    gameMedia.RefreshMediaIndex();
                    await gameMedia.LaunchBox.RefreshCatalog(all,theme,token);
                    if (automaticCoverOverlays) RefreshCoverArtwork();
                    return "Metadata refreshed. Manual match choices remain in place.";
                });

                else if(index==2){StartMediaQueue(all);sheet.Status.Text=gameMedia.TrailerCacheEnabled?"Trailer downloads queued. You can close Library Tools and keep browsing; selected trailers take priority.":"Trailer caching is off in Wallpaper & trailers.";}

                else if(index==3){gameMedia.SetPolicy(!gameMedia.DownloadsPaused,gameMedia.CacheLimitGiB);Paint();}

                else if(index==4){gameMedia.SetPolicy(gameMedia.DownloadsPaused,gameMedia.CacheLimitGiB>=32?1:gameMedia.CacheLimitGiB*2);Paint();}

                else if(index==7){CancelMediaQueue();sheet.Status.Text="Trailer queue cancelled.";}
                else if(index==8)await ChooseAssetWorkbench(sheet);
                else if(index==9)await OpenCollectionRoles(sheet);
                else if(index==10) await Work(token => ReviewMissingLeftSpines(sheet, token));
                else if(index==11)ChooseCollectionToEdit(sheet);

                else await Work(token=>Task.Run(()=>$"Removed {gameMedia.TrimCache(oldOnly:index==5)} downloaded trailers. Manual media was preserved.",token));

            }else if(tab==2){var project=ImageFilePicker.FindProjectDirectory(settings);var dir=Path.Combine(project,"backups");Directory.CreateDirectory(dir);

                if(index==0){SaveCollectionSnapshot();await Work(token=>Task.Run(()=>"Backup saved: "+LibraryStorage.Backup(settings,project,library.UserDirectory is {} account?Path.Combine(account,"config","grid"):null),token));}

                else if(index==1){var archives=Directory.GetFiles(dir,"SteamBoy-*.zip").OrderDescending().ToArray();var picker=new ControllerSheet(sheet,"Restore backup",ThemeIndex);picker.SetRows(archives.Select(p=>Path.GetFileName(p)??p));picker.Status.Text="A Select backup · B Cancel. Existing customisations are backed up before replacement.";string? restore=null;picker.Chosen+=i=>{restore=archives.ElementAtOrDefault(i);picker.Close();};picker.ShowDialog();if(restore is not null){var confirm=ChooseToolAction(sheet,"Restore "+Path.GetFileName(restore)+"?",new[]{"Cancel","Restore and keep a rollback backup"});if(confirm==1)await Work(token=>Task.Run(()=>{SaveCollectionSnapshot();LibraryStorage.Restore(restore,settings,project,library.UserDirectory is {} account?Path.Combine(account,"config","grid"):null);return "Settings and artwork restored. Use Restore saved collection memberships for Steam groups, then quit SteamBoy completely and reopen.";},token));}}

                else if(index==2)Process.Start(new ProcessStartInfo(dir){UseShellExecute=true});
                else if(index==4){if(UpdateRecovery.VersionOf(UpdateRecovery.Previous(Environment.ProcessPath!)) is null){sheet.Status.Text="A previous working version will be retained when SteamBoy is updated.";return;}if(ChooseToolAction(sheet,"Restore the previous SteamBoy version?",["Cancel","Restart with the previous version (keep settings)"])==1){UpdateRecovery.StartRollback(Environment.ProcessPath!,Path.Combine(settings.BaseDirectory,"launcher.json"));sheet.Close();QuitCompletely();}}
                else if(ChooseToolAction(sheet,"Restore existing Steam collection memberships?",new[]{"Cancel","Restore saved memberships"})==1)await Work(RestoreCollectionMemberships);

            }else{if(index==0)Paint();else if(index==1)await Work(token=>Task.Run(()=>"Report saved: "+ExportDiagnostics(),token));else if(index==3){var report=Path.Combine(ImageFilePicker.FindProjectDirectory(settings),".build","visual-regression","report.html");if(File.Exists(report))Process.Start(new ProcessStartInfo(report){UseShellExecute=true});else sheet.Status.Text="Visual comparison results are not available yet.";}else{var dir=Path.Combine(settings.BaseDirectory,"reports");Directory.CreateDirectory(dir);Process.Start(new ProcessStartInfo(dir){UseShellExecute=true});}}

        }catch(OperationCanceledException){}catch(Exception ex){log.Write(ex.ToString());if(sheet.IsVisible){sheet.Working=false;sheet.Status.Text="Could not complete: "+ex.Message;}}
        };

        var lastQueueStatus=mediaQueueStatus;var progressTimer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};progressTimer.Tick+=(_,_)=>{if(tab==1&&!sheet.Working&&mediaQueueStatus!=lastQueueStatus){lastQueueStatus=mediaQueueStatus;sheet.Status.Text=mediaQueueStatus;}};progressTimer.Start();

        Paint();try{sheet.ShowDialog();}finally{progressTimer.Stop();libraryTools=null;pad.Reset();}

        if (chosen is not null && desktopMode) { settingsOpen = false; DesktopLibrary.SelectGame(chosen); Render(); }
        else if(chosen is not null){CloseDetails();settingsOpen=false;toolGame=chosen;OpenGameDetails();}else if(chosenCollection is not null){CloseDetails();settingsOpen=false;if(adventureEnabled)adventure?.VisitCollection(chosenCollection.Id);else if(bladesEnabled){bladesCollection=BrowseCollections.ToList().FindIndex(c=>c.Id==chosenCollection.Id);bladesPage=0;bladesInCollection=true;bladesFocus=0;Render();}else if(xmbEnabled)OpenXmbCollection(chosenCollection);else if(horizonEnabled)OpenHorizonCollectionFromSearch(chosenCollection);else if(switchEnabled)OpenSwitchCollection(chosenCollection);else OpenCollection(BrowseCollections.ToList().FindIndex(c=>c.Id==chosenCollection.Id));}else if(detailsOpen)ResumeDetailTrailer();else UpdateSelectionPreview();

    }

    private int ChooseToolAction(Window owner,string title,IEnumerable<string> actions){var result=-1;var sheet=new ControllerSheet(owner,title,ThemeIndex);sheet.SetRows(actions);sheet.Status.Text="A Select · B Cancel";sheet.Chosen+=i=>{result=i;sheet.Close();};sheet.ShowDialog();pad.Reset();return result;}

    private string ExportDiagnostics(){var dir=Path.Combine(settings.BaseDirectory,"reports");Directory.CreateDirectory(dir);var file=Path.Combine(dir,$"SteamBoy-report-{DateTime.Now:yyyyMMdd-HHmmss}.txt");var logLines=File.Exists(log.Path)?File.ReadLines(log.Path).TakeLast(150):[];File.WriteAllText(file,$"SteamBoy {typeof(LauncherWindow).Assembly.GetName().Version}\nTheme: {ThemeName}\nScreen: {ActualWidth:0} x {ActualHeight:0}\nGames: {AllGames().Count} / Collections: {library.Collections.Count}\nSession: {session.Phase} / {session.Snapshot.GameKey} / PID {session.Snapshot.ProcessId} / window {session.Snapshot.Window}\nLaunch presentation: {launchVisualPhase}\nArtwork: {theme?.CachedArtworkBytes/1048576d:0.0} MB / 128 MB; models: {GameCase.CachedModelCount} / 48\nTrailer limit: {gameMedia.CacheLimitGiB} GB; paused: {gameMedia.DownloadsPaused}\n\n"+performance.Report()+"\n\nRecent events (may include local paths and game names):\n"+string.Join("\n",logLines));return file;}

}

