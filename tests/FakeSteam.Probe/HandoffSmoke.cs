using System.Diagnostics;
using System.IO;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using FakeSteam;
using FakeSteam.Windows;

internal static class HandoffSmoke
{
    public static async Task Run()
    {
        var root=Directory.CreateTempSubdirectory("steamboy-handoff-").FullName;
        Directory.CreateDirectory(Path.Combine(root,"logs"));
        var settings=Settings.Load(Path.Combine(root,"launcher.json")) with { StartupTimeoutSeconds=12 };
        var game=new Game("shortcut:1234","Script-launched game",1234,0,true,
            Executable:"\"C:\\Windows\\System32\\WindowsPowerShell\\v1.0\\powershell.exe\" -File test.ps1");
        var desktop=typeof(GameSession).Assembly.GetType("FakeSteam.Windows.Desktop")!;
        var pid=desktop.GetMethod("WindowProcessId",BindingFlags.Static|BindingFlags.Public)!;
        var helper=desktop.GetMethod("IsLaunchHelperName",BindingFlags.Static|BindingFlags.NonPublic)!;
        foreach(var name in new[]{"powershell","conhost","OpenConsole","cmd","SteamWebHelper"})
            Require((bool)helper.Invoke(null,[name])!,"Rejected launcher window "+name);
        Require(!(bool)helper.Invoke(null,["mk8d-engine"])!,"Accepted Mario Kart engine");

        using var cancellation=new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var log=new LauncherLog(Path.Combine(root,"check.log"));
        Process? transient=null,engine=null;
        Task? startEngine=null;
        try
        {
            var session=new GameSession(settings,log);
            var handoffPid=0;
            var outcome=await session.RunAsync(game,() => {
                Track(Environment.ProcessId);
                transient=Start("transient");
                startEngine=Task.Run(async () => {
                    await Task.Delay(1800,cancellation.Token);
                    engine=Start("game");
                    Track(engine.Id);
                });
            },_=>{},cancellation.Token,window=>handoffPid=(int)pid.Invoke(null,[window])!,root);
            if(startEngine is not null) await startEngine;
            Require(engine is not null && handoffPid==engine.Id,"Ignored transient untracked window and handed off to delayed Steam-tracked engine");
            Require(outcome.Result==SessionResult.Exited,"Detected engine exit");

            // Reproduce AstroHybrid: its launcher remains visible as a separately
            // named Steam-tracked engine appears, and stays alive after engine exit.
            var engineHost=Path.Combine(Path.GetDirectoryName(Environment.ProcessPath!)!,"SteamBoy.EngineFixture.exe");
            File.Copy(Environment.ProcessPath!,engineHost,true);
            Process? launcher=null,hosted=null;Task? spawnHosted=null;
            try {
                var hostedGame=game with {Executable="\""+Environment.ProcessPath+"\""};
                var hostedSession=new GameSession(settings,log);var handed=new List<int>();var engineWhileLauncherOpen=false;
                var hostedResult=await hostedSession.RunAsync(hostedGame,()=>{
                    launcher=Start("persistent");Track(launcher.Id);
                    spawnHosted=Task.Run(async()=>{await Task.Delay(1000);hosted=Start("game",engineHost);Track(hosted.Id);});
                },_=>{},cancellation.Token,window=>handed.Add((int)pid.Invoke(null,[window])!),root,window=>{
                    var owner=(int)pid.Invoke(null,[window])!;handed.Add(owner);
                    if(hosted is not null&&owner==hosted.Id)engineWhileLauncherOpen=launcher is not null&&!launcher.HasExited;
                });
                if(spawnHosted is not null)await spawnHosted;
                Require(hosted is not null&&handed.Contains(hosted.Id)&&engineWhileLauncherOpen,"Promoted Steam-tracked game engine while its launcher window stayed open");
                Require(hostedResult.Result==SessionResult.Exited&&launcher is not null&&!launcher.HasExited,"Engine exit ends session even while launcher stays alive");
                Require(handed.Last()==hosted!.Id,"Never handed focus back to the launcher after engine exit");
                var trackingType=typeof(GameSession).Assembly.GetType("FakeSteam.Windows.SteamGameProcesses")!;
                var tracking=Activator.CreateInstance(trackingType,[root,(ulong)1234,true]);
                var running=(IntPtr)typeof(GameSession).GetMethod("FindRunningWindow",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(hostedSession,[hostedGame,tracking])!;
                Require(running==IntPtr.Zero,"Resume does not mistake the surviving launcher for the closed game");
            } finally {if(spawnHosted is not null)await spawnHosted;Stop(hosted);Stop(launcher);File.Delete(engineHost);}

            using var replacement=Start("replacement");
            // Use Steam tracking to include an already started synthetic engine.
            var changes=0;
            var second=new GameSession(settings,log);
            var result=await second.RunAsync(game,()=>Track(replacement.Id),_=>{},cancellation.Token,
                _=>{},root,_=>changes++);
            Require(changes>0,"Followed replacement window after a gap longer than 900 ms");
            Require(result.Result==SessionResult.Exited,"Completed replacement-window session");

            using var shaderLoader = Start("shader");
            var shaderHandoffs = new List<string>();
            var gameWindows = desktop.GetMethod("GameWindows", BindingFlags.Static | BindingFlags.Public)!;
            void RecordShaderHandoff(IntPtr window)
            {
                var windows = (IReadOnlyList<(IntPtr Handle, string Title)>)gameWindows.Invoke(null, null)!;
                shaderHandoffs.Add(windows.SingleOrDefault(item => item.Handle == window).Title ?? "(unlisted window)");
            }
            var shaderNotices = 0;
            var shaderResult = await new GameSession(settings, log).RunAsync(game, () => Track(shaderLoader.Id),
                _ => { }, cancellation.Token, RecordShaderHandoff, root, RecordShaderHandoff, loadingWindow: _ => shaderNotices++);
            Require(shaderNotices == 1 && shaderHandoffs.SequenceEqual(["Recompiled game fixture"]),
                "Shader progress windows are skipped before and after the playable Recompiled window");
            Require(shaderResult.Result == SessionResult.Exited, "Closing the playable Recompiled window returns to SteamBoy");

            using var manual=Start("game");var ready=Stopwatch.StartNew();while(ready.Elapsed<TimeSpan.FromSeconds(3)){manual.Refresh();if(manual.MainWindowHandle!=IntPtr.Zero)break;await Task.Delay(50);}
            Require(manual.MainWindowHandle!=IntPtr.Zero,"Manual recovery candidate is ready");var attachedPid=0;var attachedSession=new GameSession(settings,log);
            var attachedResult=await attachedSession.RunAsync(game,()=>{},_=>{},cancellation.Token,window=>attachedPid=(int)pid.Invoke(null,[window])!,root,attachExisting:true,attachedWindow:manual.MainWindowHandle);
            Require(attachedPid==manual.Id&&attachedResult.Result==SessionResult.Exited&&attachedSession.Phase==SessionPhase.Returned,"Manual recovery attaches to an existing game and follows its exit");
            using var retryWindow=Start("game");Track(retryWindow.Id);var retrySession=new GameSession(settings,log);var retryPid=0;
            var retryResult=await retrySession.RunAsync(game,()=>{},_=>{},cancellation.Token,window=>retryPid=(int)pid.Invoke(null,[window])!,root,attachExisting:true);
            Require(retryPid==retryWindow.Id&&retryResult.Result==SessionResult.Exited,"Retry finds an already Steam-tracked game without dispatching another launch");
            using var stillRunning=Start("game");using var stopWaiting=new CancellationTokenSource(150);var cancelled=false;var watcher=new GameSession(settings,log);
            try{await watcher.RunAsync(game with{Executable="C:\\does-not-exist\\test-game.exe"},()=>{},_=>{},stopWaiting.Token,_=>{});}catch(OperationCanceledException){cancelled=true;watcher.Detach();}
            Require(cancelled&&!stillRunning.HasExited&&watcher.Phase==SessionPhase.Detached,"Cancelling launch monitoring leaves the game process running");Stop(stillRunning);

        }
        finally
        {
            if(startEngine is not null) try { await startEngine; } catch(OperationCanceledException) {}
            Stop(transient);Stop(engine);
        }

        void Track(int process) => File.AppendAllText(Path.Combine(root,"logs","gameprocess_log.txt"),
            $"[{DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture)}] AppID 1234 adding PID {process} as a tracked process \"test\"\n");
    }

    private static Process Start(string mode,string? executable=null)
    {
        var info=new ProcessStartInfo(executable??Environment.ProcessPath!) {UseShellExecute=false,CreateNoWindow=true};
        info.ArgumentList.Add("--handoff-window");info.ArgumentList.Add(mode);
        return Process.Start(info) ?? throw new InvalidOperationException("Test window could not start.");
    }
    private static void Stop(Process? process)
    {
        if(process is null) return;
        try {if(!process.HasExited){process.Kill();process.WaitForExit(3000);}} catch(InvalidOperationException) {}
        process.Dispose();
    }
    private static void Require(bool condition,string message)
    {
        if(!condition) throw new InvalidOperationException(message);
        Console.WriteLine("PASS "+message);
    }
    public static void ShowWindow(string mode)
    {
        var thread=new Thread(()=> {
            var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
            if (mode == "shader")
            {
                ShowShaderLoader(app);
                return;
            }
            var first=new Window {Width=700,Height=450,Title="SteamBoy handoff fixture",ShowActivated=false};
            first.Loaded+=async (_,_)=> {
                if(mode=="replacement")
                {
                    await Task.Delay(700);first.Close();await Task.Delay(1400);
                    var second=new Window {Width=850,Height=550,Title="Replacement game window",ShowActivated=false};
                    second.Show();await Task.Delay(1800);second.Close();app.Shutdown();
                }
                else {await Task.Delay(mode=="persistent" ? 15000 : mode=="transient" ? 650 : 2200);first.Close();app.Shutdown();}
            };
            first.Show();app.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();
    }

    private static void ShowShaderLoader(Application app)
    {
        var windowClass = new NativeWindowClass
        {
            Name = "TotKRecompLoading",
            Instance = GetModuleHandle(null),
            Procedure = DefWindowProc
        };
        if (RegisterClass(ref windowClass) == 0) throw new InvalidOperationException("Could not register the shader fixture.");
        var loading = CreateWindowEx(0, windowClass.Name, "TotK Recomp", 0x10cf0000,
            50, 50, 700, 450, IntPtr.Zero, IntPtr.Zero, windowClass.Instance, IntPtr.Zero);
        if (loading == IntPtr.Zero) throw new InvalidOperationException("Could not open the shader fixture.");
        _ = app.Dispatcher.InvokeAsync(async () =>
        {
            await Task.Delay(1500);
            var game = new Window { Width = 850, Height = 550, Title = "Recompiled game fixture", ShowActivated = false };
            game.Show();
            await Task.Delay(1700);
            game.Close();
            await Task.Delay(1250);
            DestroyWindow(loading);
            app.Shutdown();
        });
        app.Run();
        GC.KeepAlive(windowClass.Procedure);
    }

    private delegate IntPtr WindowProcedure(IntPtr handle, uint message, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NativeWindowClass
    {
        public uint Style;
        public WindowProcedure Procedure;
        public int ClassExtra, WindowExtra;
        public IntPtr Instance, Icon, Cursor, Background;
        public string? MenuName;
        public string Name;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClass(ref NativeWindowClass windowClass);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(uint extendedStyle, string className, string title, uint style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameter);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DefWindowProc(IntPtr handle, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr handle);
}
