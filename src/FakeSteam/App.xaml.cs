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
        var config = e.Args is ["--config", var supplied] ? Path.GetFullPath(supplied) : DefaultConfig(Environment.ProcessPath!);
        var runtime = Path.GetDirectoryName(config)!;
        var setupMarker = Path.Combine(runtime, "setup-completed");
        var offerSetup = e.Args.Length == 0 && !File.Exists(setupMarker) &&
            !File.Exists(config) && !File.Exists(Path.Combine(runtime, "theme.json"));
        PortableStorage.Configure(Path.GetDirectoryName(config)!);
        Presentation.BootWindow? boot = null;
        var log = new LauncherLog(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(config))!, "launcher.log"));
        DispatcherUnhandledException += (_, args) => log.Write($"Unhandled launcher UI exception: {args.Exception}");
        try
        {
            if (e.Args.Length > 0 && e.Args is not ["--config", _] && !resident)
                throw new ArgumentException("Usage: SteamBoy.exe [--config path]");
            if(FakeSteam.Windows.UpdateRecovery.RecoverInterrupted(Environment.ProcessPath!,config)){Shutdown();return;}
            var settings = Settings.Load(config);
            if (e.Args.Length == 0 || resident)
            {
                try { FakeSteam.Windows.GuideLauncher.ApplyPreference(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or System.Security.SecurityException)
                { log.Write($"Could not apply Home-button listener preference: {ex.Message}"); }
            }
            log.Write($"SteamBoy {typeof(App).Assembly.GetName().Version} started. Settings: {config}. WPF rendering tier {System.Windows.Media.RenderCapability.Tier >> 16}.");
            MainWindow = new Presentation.LauncherWindow(settings, log);
            var launcher = (Presentation.LauncherWindow)MainWindow;
            launcher.Topmost = false;
            launcher.ShowActivated = false;
            if (resident) { launcher.Opacity = 0; launcher.ShowInTaskbar = false; }
            else
            {
                new WindowInteropHelper(launcher).EnsureHandle();
                boot = await StartBoot(true, Desktop.ClientWindowBounds(launcher));
            }
            var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            launcher.StartupReady += async (_, _) =>
            {
                _ = Task.Run(()=>{try{FakeSteam.Windows.UpdateRecovery.MarkWorking(Environment.ProcessPath!);}catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){log.Write("Could not retain recovery copy: "+ex.Message);}});
                if (resident)
                {
                    launcher.HideResident();
                    launcher.Opacity = 1;
                    loaded.TrySetResult();
                    return;
                }
                await boot!.AnimationCompleted;
                await launcher.Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.ContextIdle);
                await launcher.TakeForeground();
                await boot.Dispatcher.InvokeAsync(boot.Close);
                loaded.TrySetResult();
                if (offerSetup && launcher.IsVisible)
                {
                    launcher.OpenFirstRunSetup();
                    try { File.WriteAllText(setupMarker, ""); }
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
                    animation = await StartBoot(true, Desktop.ClientWindowBounds(launcher));
                    launcher.ResetToHome();
                    launcher.ShowInTaskbar = true;
                    launcher.ShowActivated = false;
                    launcher.Show();
                    await launcher.Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.ContextIdle);
                    await animation.AnimationCompleted;
                    await launcher.TakeForeground();
                }
                finally { if(animation is not null)await animation.Dispatcher.InvokeAsync(animation.Close);revealing = false; }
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
            MainWindow.Show();
        }
        catch (Exception ex)
        {
            if (boot is not null) await boot.Dispatcher.InvokeAsync(boot.Close);
            log.Write(ex.ToString());
            MessageBox.Show(ex.Message, "Launcher could not start", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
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
        showListener?.Unregister(null);
        tray?.Dispose();
        trayIcon?.Dispose();
        base.OnExit(e);
    }
}
