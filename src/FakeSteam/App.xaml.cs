using System.Windows;

using System.Windows.Interop;
using FakeSteam.Windows;

namespace FakeSteam;

public partial class App : Application
{
    [System.Runtime.InteropServices.DllImport("shell32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);
    private RegisteredWaitHandle? showListener;
    private System.Windows.Forms.NotifyIcon? tray;
    private System.Drawing.Icon? trayIcon;
    private bool revealing;
    private CrashDiagnostics? diagnostics;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        SetCurrentProcessExplicitAppUserModelID("SteamBoy.Launcher");
        if (e.Args is ["--guide-listener"])
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            try { await FakeSteam.Windows.GuideLauncher.Listen(); }
            finally { Shutdown(); }
            return;
        }
        if (!FakeSteam.Windows.GuideLauncher.ClaimMain())
        {
            FakeSteam.Windows.GuideLauncher.RequestShow();
            Shutdown();
            return;
        }
        var resident = e.Args is ["--resident"];
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        diagnostics = new CrashDiagnostics(AppContext.BaseDirectory, Dispatcher);
        DispatcherUnhandledException += (_, args) => diagnostics.RecordFailure("Unhandled launcher UI exception", args.Exception);
        Presentation.BootWindow? boot = null;
        LauncherLog? startupLog = null;
        try
        {
            if (e.Args.Length > 0 && e.Args is not ["--config", _] && !resident)
                throw new ArgumentException("Usage: SteamBoy.exe [--config path]");
            CrashDiagnostics.Stage("Resolving settings and update recovery");
            var config = e.Args is ["--config", var supplied] ? Path.GetFullPath(supplied) : DefaultConfig(Environment.ProcessPath!);
            var runtime = Path.GetDirectoryName(config)!;
            var setupMarker = Path.Combine(runtime, "setup-completed");
            var log = startupLog = new LauncherLog(Path.Combine(runtime, "launcher.log"));
            diagnostics.UseLauncherLog(log.Path);
            var preparation = await Task.Run(() =>
            {
                var offerSetup = e.Args.Length == 0 && !File.Exists(setupMarker) &&
                    !File.Exists(config) && !File.Exists(Path.Combine(runtime, "theme.json"));
                PortableStorage.Configure(runtime);
                var recovering = UpdateRecovery.RecoverInterrupted(Environment.ProcessPath!, config);
                return (OfferSetup: offerSetup, Settings: recovering ? null : Settings.Load(config));
            });
            if (preparation.Settings is not { } settings) { Shutdown(); return; }
            if (e.Args.Length == 0 || resident)
            {
                CrashDiagnostics.Stage("Applying Home-button listener preference");
                try { await Task.Run(GuideLauncher.ApplyPreference); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or System.Security.SecurityException)
                { log.Write($"Could not apply Home-button listener preference: {ex.Message}"); }
            }
            log.Write($"SteamBoy {typeof(App).Assembly.GetName().Version} started. Settings: {config}. WPF rendering tier {System.Windows.Media.RenderCapability.Tier >> 16}.");
            CrashDiagnostics.Stage("Constructing launcher window and reading preferences");
            MainWindow = new Presentation.LauncherWindow(settings, log);
            var launcher = (Presentation.LauncherWindow)MainWindow;
            launcher.ReclaimWallpaperWindows();
            launcher.Topmost = false;
            launcher.ShowActivated = false;
            if (resident) { launcher.Opacity = 0; launcher.ShowInTaskbar = false; }
            else
            {
                new WindowInteropHelper(launcher).EnsureHandle();
                CrashDiagnostics.Stage("Opening the startup splash");
                boot = await TryStartBoot(Desktop.ClientWindowBounds(launcher), log);
            }
            var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            launcher.StartupReady += async (_, _) =>
            {
                _ = Task.Run(()=>{try{FakeSteam.Windows.UpdateRecovery.MarkWorking(Environment.ProcessPath!);}catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){log.Write("Could not retain recovery copy: "+ex.Message);}});
                if (resident)
                {
                    launcher.HideResident();
                    launcher.Opacity = 1;
                    CrashDiagnostics.Stage("Ready in the background");
                    loaded.TrySetResult();
                    return;
                }
                await WaitForBoot(boot, log);
                try { await launcher.TakeForeground(); }
                finally { await CloseBoot(boot, log); }
                loaded.TrySetResult();
                if (preparation.OfferSetup && launcher.IsVisible)
                {
                    launcher.OpenFirstRunSetup();
                    try { await Task.Run(() => File.WriteAllText(setupMarker, "")); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    { log.Write($"Could not remember that setup was shown: {ex.Message}"); }
                }
            };
            showListener = FakeSteam.Windows.GuideLauncher.OnShow(() => Dispatcher.BeginInvoke(async () =>
            {
                await loaded.Task;
                if (revealing) return;
                if (launcher.IsVisible)
                {
                    launcher.RestoreFromAppSwitch();
                    return;
                }
                revealing = true;
                Presentation.BootWindow? animation=null;
                try
                {
                    // Use an independent UI thread on resident launches too, so rebuilding
                    // the home screen cannot stop the letters halfway through their motion.
                    animation = await TryStartBoot(Desktop.ClientWindowBounds(launcher), log);
                    launcher.ResetToHome();
                    launcher.ShowInTaskbar = true;
                    launcher.ShowActivated = false;
                    launcher.Show();
                    launcher.PrepareForegroundMedia();
                    await WaitForBoot(animation, log);
                    await launcher.TakeForeground();
                }
                finally { await CloseBoot(animation, log); revealing = false; }
            }));
            var menu = new System.Windows.Forms.ContextMenuStrip();
            menu.Items.Add("Open SteamBoy", null, (_, _) => FakeSteam.Windows.GuideLauncher.RequestShow());
            menu.Items.Add("Quit SteamBoy completely", null, (_, _) => launcher.QuitCompletely());
            using (var stream = GetResourceStream(new Uri("pack://application:,,,/SteamBoy;component/Branding/SteamBoy.ico"))!.Stream)
            using (var icon = new System.Drawing.Icon(stream)) trayIcon = (System.Drawing.Icon)icon.Clone();
            tray = new System.Windows.Forms.NotifyIcon {
                Text = "SteamBoy", Icon = trayIcon, ContextMenuStrip = menu, Visible = true
            };
            tray.DoubleClick += (_, _) => FakeSteam.Windows.GuideLauncher.RequestShow();
            CrashDiagnostics.Stage("Showing launcher window");
            MainWindow.Show();
            if (!resident) launcher.PrepareForegroundMedia();
        }
        catch (Exception ex)
        {
            diagnostics.RecordFailure("Launcher startup failed", ex);
            if (startupLog is not null) await CloseBoot(boot, startupLog);
            startupLog?.Write(ex.ToString());
            MessageBox.Show(ex.Message, "Launcher could not start", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private static async Task<Presentation.BootWindow?> TryStartBoot(System.Drawing.Rectangle bounds, LauncherLog log)
    {
        var opening = StartBoot(true, bounds);
        try { return await opening.WaitAsync(TimeSpan.FromSeconds(5)); }
        catch (Exception ex)
        {
            log.Write($"Startup splash unavailable: {ex.Message}");
            _ = CloseLateSplash();
            return null;
        }

        async Task CloseLateSplash()
        {
            try { await CloseBoot(await opening.ConfigureAwait(false), log).ConfigureAwait(false); }
            catch (Exception failure) { log.Write($"Startup splash failed: {failure.Message}"); }
        }
    }

    private static async Task WaitForBoot(Presentation.BootWindow? boot, LauncherLog log)
    {
        if (boot is null) return;
        try { await boot.AnimationCompleted.WaitAsync(TimeSpan.FromSeconds(6)); }
        catch (TimeoutException) { log.Write("Startup splash animation exceeded six seconds."); }
    }

    private static async Task CloseBoot(Presentation.BootWindow? boot, LauncherLog log)
    {
        if (boot is null || boot.Dispatcher.HasShutdownStarted) return;
        try { await boot.Dispatcher.InvokeAsync(boot.Close).Task.WaitAsync(TimeSpan.FromSeconds(2)); }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
        { log.Write($"Startup splash close: {ex.Message}"); }
    }

    private static Task<Presentation.BootWindow> StartBoot(bool visible, System.Drawing.Rectangle bounds)
    {
        var ready=new TaskCompletionSource<Presentation.BootWindow>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread=new Thread(()=>{
            try{
                var window=new Presentation.BootWindow(bounds);
                window.Closed+=(_,_)=>window.Dispatcher.BeginInvokeShutdown(System.Windows.Threading.DispatcherPriority.Background);
                window.ContentRendered+=(_,_)=>ready.TrySetResult(window);
                if(visible)window.Show();else ready.TrySetResult(window);
                System.Windows.Threading.Dispatcher.Run();
            }catch(Exception ex){ready.TrySetException(ex);}
        }){IsBackground=true,Name="SteamBoy startup animation"};
        thread.SetApartmentState(ApartmentState.STA);thread.Start();return ready.Task;
    }

    internal static string DefaultConfig(string executablePath)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(executablePath))!;
        var root = Path.GetFileName(directory).Equals("dist",StringComparison.OrdinalIgnoreCase)
            ? Path.GetDirectoryName(directory)! : directory;
        return Path.Combine(root,"library-data","runtime","launcher.json");
    }

    protected override void OnExit(ExitEventArgs e)
    {
        diagnostics?.Dispose();
        showListener?.Unregister(null);
        tray?.Dispose();
        trayIcon?.Dispose();
        base.OnExit(e);
    }
}
