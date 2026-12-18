using System.Windows;
using System.Windows.Automation;
using System.Windows.Threading;
using FakeSteam.Steam;
using FakeSteam.Windows;

namespace FakeSteam.Presentation;

public partial class LauncherWindow
{
    private sealed record PrimaryAction(string Key,string Label,IntPtr Window,SteamInstallation Installation);
    private PrimaryAction? primaryAction;
    private CancellationTokenSource? launchWatch;
    private readonly Dictionary<string,(IntPtr Window,int Pid)> manualGameWindows=[];
    private Game? activeGame;
    private IntPtr activeGameWindow;
    private bool checkingPrimaryAction,steamUiHandoff;
    private string DetailActionPrompt(string playLabel) => detailFocus switch
    {
        DetailFocus.Controller => "Controller settings",
        DetailFocus.Manage => "Manage",
        _ => playLabel
    };
    private readonly DispatcherTimer gameActionTimer=new(){Interval=TimeSpan.FromSeconds(2)};
    private readonly Dictionary<ulong,SteamGameProcesses> existingProcesses=[];
    private readonly object gameStatusLock=new();
    private readonly SteamLiveDownloads liveDownloads=new();

    private bool sessionWork;private IntPtr workGameWindow;private int workGamePid;
    private void UpdateGameWorkBudget()
    {
        var running = sessionWork || workGameWindow != IntPtr.Zero && Desktop.GameWindowOpen(workGameWindow, workGamePid);
        if (!running) { workGameWindow = IntPtr.Zero; workGamePid = 0; }
        if (gameMedia.GameSuspended != running)
        {
            gameMedia.SetGameSuspended(running);
            if (!running) ResumeWallpaperAfterGame();
        }
        if (adventure is not null) adventure.Paused = gameSearch is not null || running || !IsActive || WindowState != WindowState.Normal;
    }
    private GameUsage? usage;private Game? usageGame;private System.Diagnostics.Stopwatch? usageWatch;
    private void BeginUsage(Game game){if(usageGame is not null)return;usageGame=game;usageWatch=System.Diagnostics.Stopwatch.StartNew();}
    private void EndUsage(){if(usageGame is not {} game||usageWatch is null)return;try{(usage??=new(settings)).Record(game,usageWatch.Elapsed.TotalMinutes);}catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){log.Write("Playtime could not save: "+ex.Message);}finally{usageGame=null;usageWatch=null;}}
    private void UpdateGameFacts()
    {
        if (!detailsOpen || Selected is not { } game) return;
        var activity = (usage ??= new(settings)).ActivityFor(game, GameActionLabel switch
        {
            "Play" => "Installed", "Resume" => "Running", "Install" => "Not installed", var other => other
        });
        GameFacts.Text = bladesEnabled && !desktopMode
            ? $"{activity.State}  ·  {activity.Duration}\nLast played: {activity.LastPlayed}"
            : activity.Summary;
        DetailInstallState.Text = activity.State;
        DetailPlaytime.Text = activity.Duration == "Playtime unavailable" ? "Unavailable" : activity.Duration;
        DetailLastPlayed.Text = activity.LastPlayed;
    }
    private void SetupGameActions()
    {
        gameMedia.LaunchBox.WorkSuspended=()=>gameMedia.GameSuspended;
        gameMedia.LaunchBox.BackgroundCheckpoint=token=>gameMedia.BackgroundAllowed.Wait(token);
        gameActionTimer.Tick+=async(_,_)=>{UpdateGameWorkBudget();await RefreshPrimaryAction();};gameActionTimer.Start();
        Closed+=(_,_)=>gameActionTimer.Stop();
    }
    private PrimaryAction ReadPrimaryAction(Game game)
    {
      lock(gameStatusLock){
        var installation=SteamInstallation.Read(game,library.Libraries);
        var window=session.TrackedWindow(game);
        if(window==IntPtr.Zero&&manualGameWindows.TryGetValue(game.Key,out var manual)&&Desktop.GameWindowOpen(manual.Window,manual.Pid))window=manual.Window;
        if(window==IntPtr.Zero){
            SteamGameProcesses? processes=null;
            if(library.Root is { } root){
                if(!existingProcesses.TryGetValue(game.LaunchId,out processes))existingProcesses[game.LaunchId]=processes=new SteamGameProcesses(root,game.LaunchId,true);
            }
            window=session.FindRunningWindow(game,processes);
        }
        return new(game.Key,window!=IntPtr.Zero?"Resume":installation.Installed?"Play":installation.Installing?"Installing":"Install",window,installation);
      }
    }
    private async Task RefreshPrimaryAction()
    {
        if(checkingPrimaryAction||managementWorking||closing.IsCancellationRequested||!IsVisible||WindowState!=WindowState.Normal||Selected is not { } game)return;
        checkingPrimaryAction=true;
        try{
            var state=await Task.Run(()=>ReadPrimaryAction(game));
            if(detailsOpen)await (usage??=new(settings)).Refresh(game,library.UserDirectory);
            if(!game.IsShortcut&&!state.Installation.Installed){
                var live=await liveDownloads.Read(game.LaunchId,closing.Token);
                // ACF byte counts are saved checkpoints, not a live progress feed.
                var installing=state.Installation.Installing||live?.Started==true;
                state=state with{Label=state.Window!=IntPtr.Zero?"Resume":installing?"Installing":"Install",
                    Installation=state.Installation with{Installing=installing,Progress=live?.Progress,Paused=live?.Paused??state.Installation.Paused}};
            }
            if(closing.IsCancellationRequested||managementWorking||Selected?.Key!=game.Key)return;
            if (detailsOpen && detailGame?.Key == game.Key && !game.IsShortcut)
                ShowSteamDetailLauncher(game, state.Installation);
            primaryAction=state;if(state.Window!=IntPtr.Zero){workGameWindow=state.Window;workGamePid=Desktop.WindowProcessId(state.Window);}UpdateGameWorkBudget();UpdatePrimaryActionLabels();
        }catch(Exception ex)when(ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception){log.Write($"Game status unavailable: {ex.Message}");}
        finally{checkingPrimaryAction=false;}
    }
    private string GameActionLabel=>Selected is { } selected&&primaryAction?.Key==selected.Key&&primaryAction.Label=="Resume"?"Resume":
        AvatarModUpdating(Selected)?"Updating mods":
        Selected is { } game&&primaryAction?.Key==game.Key?primaryAction.Label:
        Selected is {IsShortcut:false,InstallDirectory:null}?"Install":"Play";
    private void UpdatePrimaryActionLabels()
    {
        var label=GameActionLabel;UpdateGameFacts();UpdateRunningArtwork();
        DetailPlayButton.Content=label;DetailPlayButton.Tag=label is "Install" or "Installing"?"↓":"▶";
        AutomationProperties.SetName(DetailPlayButton,label);
        DetailConfirmPlayPrompt.Content=DetailActionPrompt(label);DetailShortcutPlayPrompt.Content=label;
        DetailManageButton.IsEnabled=!busy;
        if(bladesEnabled&&!detailsOpen&&!settingsOpen)RenderBlades(false);
        if (!settingsOpen) XButton.Content = label;
        var resume=label=="Resume";
        var modUpdating=AvatarModUpdating(Selected);
        if(!settingsOpen){DetailPlayButton.IsEnabled=Selected is not null&&(resume||!busy&&!modUpdating);XButton.IsEnabled=DetailPlayButton.IsEnabled;}
        if (HorizonHome && !settingsOpen) HorizonView.UpdatePlayPrompt(label, Selected is not null, XButton.IsEnabled);
        UpdateAvatarModStatus();
        if(resume&&busy&&!settingsOpen&&!detailsOpen){PlayButton.Content="Resume";PlayButton.IsEnabled=true;}
        InstallProgress.Visibility=Visibility.Collapsed;
        if(detailsOpen&&primaryAction is { } state&&state.Key==Selected?.Key&&state.Installation is {Installing:true} install){
            DetailStatus.Text=install.Paused?"Installation paused in Steam":install.Progress is { } progress?$"Installing in Steam · {progress:P0}":"Installing in Steam";
            InstallProgress.Visibility=Visibility.Visible;InstallProgress.IsIndeterminate=install.Progress is null;InstallProgress.Value=install.Progress??0;
        }
        else if(DetailStatus.Text.StartsWith("Installing in Steam",StringComparison.Ordinal)||DetailStatus.Text=="Installation paused in Steam")DetailStatus.Text="";
    }
    private bool ResumeRunningGame()
    {
        if(Selected is not { } game||primaryAction is not {Window:var window} state||state.Key!=game.Key||window==IntPtr.Zero||!Desktop.GameWindowOpen(window,Desktop.WindowProcessId(window)))return false;
        CancelHover();StopGalleryMovie();
        if(!HandoffToGameWindow(window,closing.Token))return false;
        log.Write($"Resuming {game.Key} in its existing game window.");
        if(!busy){homeLaunchPromoted=false;if(!detailsOpen&&!adventureEnabled)PromoteHomeLaunch(game);activeGame=game;activeGameWindow=window;workGameWindow=window;workGamePid=Desktop.WindowProcessId(window);sessionWork=true;UpdateGameWorkBudget();BeginUsage(game);busy=true;_=FollowResumedGame(game,window);}
        return true;
    }
    private async Task FollowResumedGame(Game game,IntPtr window)
    {
        try{
            void Follow(IntPtr current)=>Dispatcher.Invoke(()=>{activeGameWindow=current;workGameWindow=current;workGamePid=Desktop.WindowProcessId(current);primaryAction=primaryAction is {} state?state with{Window=current}:null;});
            await Task.Run(()=>session.RunAsync(game,()=>{},message=>Dispatcher.BeginInvoke(()=>Status.Text=message),closing.Token,Follow,library.Root,Follow,attachExisting:true,attachedWindow:window));
        }catch(OperationCanceledException)when(closing.IsCancellationRequested){}
        finally{
            if(!closing.IsCancellationRequested){ReadyAfterGame();await Restore(true);await FinishDetailsReturn();await RefreshLibrary(detailsOpen);await RefreshPrimaryAction();}
            else{EndUsage();session.Detach();}
        }
    }

    private async Task OpenSteamInstall(Game game,SteamInstallation installation)
    {
        if(game.IsShortcut||busy)return;
        busy=true;steamUiHandoff=true;focusReturnTimer.Stop();CancelHover();StopGalleryMovie();
        ShowLaunchPoster(game);LaunchMessage.Text="Opening installation in Steam Big Picture…";LaunchShield.Visibility=Visibility.Visible;
        try{
            if(!await steam.PrepareBigPicture(closing.Token))throw new IOException("Steam Big Picture did not open.");
            Topmost=false;WindowState=WindowState.Minimized;
            Desktop.ShowBigPicture();
            steam.OpenGamePage(game);
            if(!installation.Installing)steam.Install(game);
            if(!installation.Installing)_=WatchInstallHandoff(game);
        }catch(OperationCanceledException)when(closing.IsCancellationRequested){
        }catch(Exception ex)when(ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception){
            log.Write($"Install handoff failed: {ex.Message}");steamUiHandoff=false;await Restore();DetailStatus.Text="Steam installation could not open. Try again.";
        }finally{busy=false;ClearLaunchPresentation();}
    }
    private async Task WatchInstallHandoff(Game game)
    {
        var watch=new SteamInstallHandoff(DateTime.UtcNow);var deadline=DateTime.UtcNow.AddMinutes(15);
        try{
            while(steamUiHandoff&&!closing.IsCancellationRequested&&WindowState==WindowState.Minimized&&DateTime.UtcNow<deadline){
                await Task.Delay(500,closing.Token);
                var live=await liveDownloads.Read(game.LaunchId,closing.Token);
                var manifest=await Task.Run(()=>SteamInstallation.Read(game,library.Libraries));
                if(closing.IsCancellationRequested)return;
                if(!watch.ShouldReturn(live,manifest,DateTime.UtcNow))continue;
                if(!steamUiHandoff||WindowState!=WindowState.Minimized)return;
                steamUiHandoff=false;
                log.Write($"{game.Key}: Steam install dialog finished; returning to SteamBoy.");
                await Restore(true);await RefreshPrimaryAction();return;
            }
        }catch(OperationCanceledException)when(closing.IsCancellationRequested){}
        catch(Exception ex)when(ex is IOException or InvalidOperationException){log.Write($"Install return detection failed: {ex.Message}");}
    }
}
