using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Forms;

namespace FakeSteam.Windows;

internal static class Desktop
{
    private const uint SwpNoZOrder = 0x0004, SwpNoActivate = 0x0010;
    public const int DisplayChange = 0x007E;
    public const int DpiChange = 0x02E0;
    internal const int AppActivation = 0x001C;

    internal static void StyleCaption(Window window, bool desktopMode)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;

        // COLORREF stores colors as 0x00BBGGRR. Windows 10 can use the dark
        // caption attribute even when it lacks explicit caption colors.
        Set(20, desktopMode ? 1 : 0);
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            Set(35, desktopMode ? 0x392B22 : -1);
            Set(36, desktopMode ? 0xF7F2ED : -1);
        }

        void Set(int attribute, int value) => DwmSetWindowAttribute(handle, attribute, ref value, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    public static void Fit(Window window, string? display, bool fullscreen = true)
    {
        var handle = new WindowInteropHelper(window).Handle;
        var screen = Screen.AllScreens.FirstOrDefault(candidate =>
            string.Equals(candidate.DeviceName, display, StringComparison.OrdinalIgnoreCase))
            ?? Screen.FromHandle(handle);
        var bounds = screen.Bounds;
        if (!fullscreen)
        {
            var work = screen.WorkingArea;
            var insetX = work.Width / 12;
            var insetY = work.Height / 12;
            bounds = System.Drawing.Rectangle.Inflate(work, -insetX, -insetY);
        }
        PlaceWindow(window, bounds);
    }

    internal static void PlaceWindow(Window window, System.Drawing.Rectangle bounds) =>
        SetWindowPos(new WindowInteropHelper(window).Handle, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height,
            SwpNoZOrder | SwpNoActivate);

    internal static void QueueWindowLayer(IntPtr window, bool topmost, bool sendToBack)
    {
        if (WindowProcessId(window) != Environment.ProcessId) return;
        const uint keepBounds = 0x0001 | 0x0002, noChangingMessage = 0x0400, asyncWindowPos = 0x4000;
        var layer = sendToBack ? 1 : topmost ? -1 : -2; // HWND_BOTTOM, HWND_TOPMOST, HWND_NOTOPMOST
        SetWindowPos(window, new IntPtr(layer), 0, 0, 0, 0,
            keepBounds | SwpNoActivate | noChangingMessage | asyncWindowPos);
    }

    public static bool Activate(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return false;
        if (GetForegroundWindow() == handle) return true;
        // Joining another application's input queue can block the WPF dispatcher.
        return window.Activate();
    }

    public static bool ActivateGame(Window launcher,IntPtr game)
    {
        PlaceBehindGame(launcher, game);
        return Activate(game);
    }

    internal static void PlaceBehindGame(Window launcher, IntPtr game)
    {
        var handle=new WindowInteropHelper(launcher).Handle;
        const uint placement=0x0001|0x0002|SwpNoActivate; // keep bounds and keyboard focus
        SetWindowPos(handle,new IntPtr(-2),0,0,0,0,placement); // HWND_NOTOPMOST
        SetWindowPos(handle,game,0,0,0,0,placement);
    }

    public static bool Activate(IntPtr handle) => Activate(handle, null);

    internal static bool Activate(IntPtr handle, IntPtr? expectedForeground, uint? expectedInput = null,
        Action<string>? trace = null)
    {
        bool Interrupted() => expectedForeground.HasValue && (GetForegroundWindow() != expectedForeground ||
            AltDown() || expectedInput.HasValue && LastInputTime() != expectedInput);
        if (Interrupted()) return false;
        if(IsIconic(handle)) ShowWindowAsync(handle,9); // SW_RESTORE
        if (GetForegroundWindow() == handle) return true;
        if (TryActivate()) return true;

        var foreground = GetForegroundWindow();
        if (Interrupted()) return false;
        var foregroundThread = GetWindowThreadProcessId(foreground, out _);
        var currentThread = GetCurrentThreadId();
        // A pool thread need not have a message queue yet.
        if (expectedForeground.HasValue) PeekMessage(out _, IntPtr.Zero, 0, 0, 0);
        var attached = foregroundThread != 0 && currentThread != foregroundThread &&
            AttachThreadInput(currentThread, foregroundThread, true);
        try
        {
            if (!attached)
            {
                trace?.Invoke($"Game return: input queue unavailable (Win32 {Marshal.GetLastWin32Error()}).");
                return false;
            }
            if (Interrupted()) return false;
            return TryActivate();
        }
        finally
        {
            if (attached) AttachThreadInput(currentThread, foregroundThread, false);
        }

        bool TryActivate()
        {
            var accepted = SetForegroundWindow(handle);
            if (expectedForeground.HasValue && accepted && GetForegroundWindow() != handle)
            {
                // Activation on the launcher dispatcher is asynchronous. Wait for
                // that queue to process it before releasing the worker's attachment.
                SendMessageTimeout(handle, 0, IntPtr.Zero, IntPtr.Zero, 0x0002, 150, out _);
            }
            return GetForegroundWindow() == handle;
        }
    }

    public static void Signal(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        FlashWindow(handle, true);
    }

    internal static System.Drawing.Rectangle ClientWindowBounds(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (!GetClientRect(handle, out var rect)) return System.Drawing.Rectangle.Empty;
        var origin = new ClientPoint();
        if (!ClientToScreen(handle, ref origin) || rect.Right <= 0 || rect.Bottom <= 0)
            return System.Drawing.Rectangle.Empty;

        return new System.Drawing.Rectangle(origin.X, origin.Y, rect.Right, rect.Bottom);
    }

    internal static System.Drawing.Rectangle BackgroundWindowBounds(Window launcher)
    {
        var bounds = ClientWindowBounds(launcher);
        if (bounds.IsEmpty) return bounds;
        var scale = Math.Min(1, Math.Min(1920.0 / bounds.Width, 1080.0 / bounds.Height));
        bounds.Size = new System.Drawing.Size(Math.Max(1, (int)(bounds.Width * scale)),
            Math.Max(1, (int)(bounds.Height * scale)));
        // Use physical pixels here and in SetWindowPos, including on mixed-DPI desktops.
        bounds.X = SystemInformation.VirtualScreen.Left - bounds.Width - 256;
        return bounds;
    }

    private const int ExtendedStyle = -20, AppWindow = 0x40000, ToolWindow = 0x80, NoActivate = 0x08000000;
    private const int BackgroundStyle = ToolWindow | NoActivate;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr window, int index, int value);

    internal static bool IsBackgroundWindow(IntPtr window) =>
        (GetWindowLong(window, ExtendedStyle) & (AppWindow | BackgroundStyle)) == BackgroundStyle &&
        GetWindowRect(window, out var rect) && rect.Right <= SystemInformation.VirtualScreen.Left &&
        IsWindowVisible(window) && GetForegroundWindow() != window;

    internal static async Task PlaceBackgroundWindow(IntPtr window, System.Drawing.Rectangle bounds, CancellationToken token)
    {
        // Hide before changing shell styles so Explorer drops an existing taskbar button.
        // Capture needs a shown, non-minimized window, so show it offscreen without activation.
        const uint asyncWindowPos = 0x4000, frameChanged = 0x20, showWindow = 0x40;
        bounds.X = Math.Min(bounds.X, SystemInformation.VirtualScreen.Left - bounds.Width - 256);
        var deadline = Environment.TickCount64 + 5000;
        do
        {
            token.ThrowIfCancellationRequested();
            if (!GetWindowRect(window, out _)) throw new IOException("The Wallpaper Engine window closed during setup.");
            var style = GetWindowLong(window, ExtendedStyle);
            var desired = (style & ~AppWindow) | BackgroundStyle;
            if ((style != desired || GetForegroundWindow() == window) && IsWindowVisible(window))
            {
                if (!ShowWindowAsync(window, 0)) throw new IOException("Could not hide the wallpaper window.");
                await Task.Delay(25, token).ConfigureAwait(false);
                continue;
            }
            if (style != desired && SetWindowLong(window, ExtendedStyle, desired) == 0 && Marshal.GetLastWin32Error() != 0)
                throw new IOException("Could not keep the wallpaper window out of the task switcher.");
            if (!SetWindowPos(window, new IntPtr(1), bounds.X, bounds.Y, bounds.Width, bounds.Height,
                SwpNoActivate | asyncWindowPos | frameChanged | showWindow)) // HWND_BOTTOM
                throw new IOException("Could not move the Wallpaper Engine window off the display.");
            await Task.Delay(50, token).ConfigureAwait(false);
            if (IsBackgroundWindow(window)) return;
        } while (Environment.TickCount64 < deadline);
        throw new TimeoutException("Wallpaper Engine did not move its window off the display.");
    }

    public static bool SteamBigPictureOpen() => FindBigPicture() != IntPtr.Zero;
    internal static bool SteamBigPictureVisible() => IsReadyWindow(FindBigPicture(),true);
    public static bool ShowBigPicture()
    {
        var handle=FindBigPicture();if(handle==IntPtr.Zero)return false;
        ShowWindowAsync(handle,9);return Activate(handle);
    }

    public static void MinimizeBigPicture()
    {
        var handle = FindBigPicture();
        if (handle != IntPtr.Zero && IsWindowVisible(handle) && !IsIconic(handle))
            ShowWindowAsync(handle, 7); // SW_SHOWMINNOACTIVE
    }

    public static bool SteamHasFocus() => IsSteamWindow(GetForegroundWindow());

    internal static bool IsDesktopWindow(IntPtr foreground)
    {
        if (foreground == IntPtr.Zero) return true;
        var name = new StringBuilder(64);
        GetClassName(foreground, name, name.Capacity);
        return name.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
    }

    // Steam can create its regular SDL window after the Big Picture window has gone.
    // Never minimize a chat, sign-in prompt, overlay or another application's SDL window.
    internal static bool IsSteamReturnSurface(string windowClass, string title) =>
        windowClass == "SDL_app" && title is "Steam" or "Steam Big Picture Mode" or "Steam Big Picture";

    internal static bool IsSteamReturnWindow(IntPtr window)
    {
        if (window == IntPtr.Zero || !IsSteamWindow(window)) return false;
        var name = new StringBuilder(96);
        var title = new StringBuilder(128);
        GetClassName(window, name, name.Capacity);
        GetWindowText(window, title, title.Capacity);
        return IsSteamReturnSurface(name.ToString(), title.ToString());
    }

    // GetForegroundWindow is global to the input desktop. On a background desktop
    // the launcher can own its own keyboard queue while another app owns the screen.
    // An activation request must never affect that other desktop.
    internal static bool OnInputDesktop()
    {
        const int UoiIo = 6;
        return GetUserObjectInformation(GetThreadDesktop(GetCurrentThreadId()), UoiIo,
            out var active, sizeof(int), out _) && active != 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo { public uint Size, Time; }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LastInputInfo input);

    internal static uint? LastInputTime()
    {
        var input = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        return GetLastInputInfo(ref input) ? input.Time : null;
    }

    internal static bool IsCloaked(Window window) =>
        DwmGetWindowAttribute(new WindowInteropHelper(window).Handle, 14, out var cloaked, sizeof(int)) == 0 && cloaked != 0;

    [DllImport("user32.dll")]
    private static extern bool LockSetForegroundWindow(uint command);

    // Closing Big Picture can activate the regular Steam client several hundred
    // milliseconds later. Protect only the foreground we already own. Windows
    // also releases this protection on Alt or a click into another window.
    internal static async Task ProtectGameReturn(Window launcher, CancellationToken closing)
    {
        const uint lockForeground = 1, unlockForeground = 2;
        if (closing.IsCancellationRequested || AltDown() || !OnInputDesktop() || IsCloaked(launcher) ||
            !ForegroundIs(launcher) || !LockSetForegroundWindow(lockForeground)) return;
        try { await Task.Delay(1250, closing).ConfigureAwait(false); }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
        finally { LockSetForegroundWindow(unlockForeground); }
    }

    internal static bool ReleaseSteamForeground(Window launcher, IntPtr window)
    {
        if (!OnInputDesktop() || IsCloaked(launcher) || !IsSteamReturnWindow(window) || !IsWindowVisible(window) ||
            IsIconic(window) || AltDown() || !ForegroundIs(window)) return false;
        // Put the launcher first in Z order before SW_MINIMIZE transfers activation.
        // SW_SHOWMINNOACTIVE would leave the minimized Steam window active.
        var handle = new WindowInteropHelper(launcher).Handle;
        const uint keepBounds = 0x0001 | 0x0002;
        return SetWindowPos(handle, launcher.Topmost ? new IntPtr(-1) : IntPtr.Zero, 0, 0, 0, 0,
                   keepBounds | SwpNoActivate) && ForegroundIs(window) && ShowWindowAsync(window, 6);
    }

    internal static string ForegroundStatus()
    {
        var foreground = GetForegroundWindow();
        if (foreground == IntPtr.Zero) return "no foreground window";
        var pid = WindowProcessId(foreground);
        var name = new StringBuilder(96);
        GetClassName(foreground, name, name.Capacity);
        try
        {
            using var process = Process.GetProcessById(pid);
            return $"{process.ProcessName} (PID {pid}, class {name}, visible={IsWindowVisible(foreground)}, minimized={IsIconic(foreground)})";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        { return $"PID {pid}, class {name}"; }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetFocus();

    // Called on the launcher dispatcher. GetFocus describes this input queue,
    // whereas GetForegroundWindow may describe a different desktop.
    internal static bool HasKeyboardFocus(Window window) =>
        GetFocus() == new WindowInteropHelper(window).Handle;

    internal static bool ForegroundIs(IntPtr handle) => handle != IntPtr.Zero && handle == GetForegroundWindow();

    public static bool ForegroundIs(Window window) => GetForegroundWindow()==new WindowInteropHelper(window).Handle;

    internal static bool IsScreenCaptureProcess(string name)=>Path.GetFileNameWithoutExtension(name).ToLowerInvariant() is "snippingtool" or "screenclippinghost" or "screensketch" or "snipandsketch";
    internal static bool ScreenCaptureHasFocus(){
        var foreground=GetForegroundWindow();if(foreground==IntPtr.Zero)return false;
        try{using var process=Process.GetProcessById(WindowProcessId(foreground));if(IsScreenCaptureProcess(process.ProcessName))return true;
            if(process.ProcessName.Equals("ApplicationFrameHost",StringComparison.OrdinalIgnoreCase)){var title=new StringBuilder(256);GetWindowText(foreground,title,title.Capacity);return title.ToString().Contains("Snip & Sketch",StringComparison.OrdinalIgnoreCase)||title.ToString().Contains("Snipping Tool",StringComparison.OrdinalIgnoreCase);}
        }catch(Exception ex)when(ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception){}
        return false;
    }
    internal static bool ScreenCaptureShortcutDown()=> (GetAsyncKeyState(0x2C)&0x8000)!=0 || ((GetAsyncKeyState(0x5B)|GetAsyncKeyState(0x5C))&0x8000)!=0&&(GetAsyncKeyState(0x10)&0x8000)!=0&&(GetAsyncKeyState(0x53)&0x8000)!=0;
    internal static bool AltDown() => (GetAsyncKeyState(0x12) & 0x8000) != 0;
    [DllImport("user32.dll")]private static extern short GetAsyncKeyState(int key);

    public static bool ForegroundOwnedBy(Window window)
    {
        var owner = new WindowInteropHelper(window).Handle;
        for (var foreground = GetForegroundWindow(); foreground != IntPtr.Zero; foreground = GetWindow(foreground, 4))
            if (foreground == owner) return true;
        return false;
    }

    public static bool IsForegroundGameWindow(IntPtr window) => IsReadyWindow(window) && GetForegroundWindow() == window;

    public static System.Drawing.Size ForegroundGameSize(IntPtr window) =>
        IsForegroundGameWindow(window) && GetClientRect(window, out var rect)
            ? new(rect.Right, rect.Bottom) : System.Drawing.Size.Empty;

    private static IntPtr FindBigPicture()
    {
        var found = IntPtr.Zero;
        var title = new StringBuilder(128);
        EnumWindows((handle, _) =>
        {
            // GetWindowText sends a synchronous message to windows in this process.
            // Skip our own windows, and only open a process for a matching caption.
            if (WindowProcessId(handle) == Environment.ProcessId) return true;
            // Steam can hide the Big Picture window without leaving Big Picture mode.
            if (GetWindowText(handle, title, title.Capacity) == 0 ||
                !title.ToString().StartsWith("Steam Big Picture", StringComparison.OrdinalIgnoreCase) ||
                !IsSteamWindow(handle))
                return true;

            found = handle;
            return false;
        }, IntPtr.Zero);
        return found;
    }

    private static bool IsSteamWindow(IntPtr handle)
    {
        var pid = WindowProcessId(handle);
        if (pid == 0 || pid == Environment.ProcessId) return false;
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.ProcessName.ToLowerInvariant() is "steamwebhelper" or "steam";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        { return false; }
    }

    public static IReadOnlyList<(IntPtr Handle,string Title)> GameWindows(){
        var windows=new List<(IntPtr,string)>();var title=new StringBuilder(512);
        EnumWindows((handle,_)=>{var id=WindowProcessId(handle);if(id==Environment.ProcessId||!IsPlayableWindow(handle,true)||IsSteamWindow(handle)||IsLaunchHelper(id))return true;
            if(GetWindowText(handle,title,title.Capacity)>0)windows.Add((handle,title.ToString()));return true;},IntPtr.Zero);return windows;
    }
    public static int WindowProcessId(IntPtr window)
    {
        GetWindowThreadProcessId(window, out var pid);
        return (int)pid;
    }

    internal static bool IsGameWindowMinimized(IntPtr window)=>window!=IntPtr.Zero&&IsIconic(window);

    public static bool GameWindowOpen(IntPtr window, int owner) =>
        owner != 0 && IsWindowVisible(window) && WindowProcessId(window) == owner;

    public static IntPtr GameWindow(HashSet<int> processIds, Action<IntPtr>? loadingWindow = null)
    {
        if (processIds.Count == 0) return IntPtr.Zero;
        var foreground = GetForegroundWindow();
        GetWindowThreadProcessId(foreground, out var foregroundPid);
        if (processIds.Contains((int)foregroundPid) && IsPlayableWindow(foreground, true, loadingWindow) && !IsLaunchHelper((int)foregroundPid)) return foreground;

        var bestWindow = IntPtr.Zero;
        long bestArea = 0;
        EnumWindows((handle, _) =>
        {
            GetWindowThreadProcessId(handle, out var pid);
            if (!processIds.Contains((int)pid) || !IsPlayableWindow(handle, true, loadingWindow) || IsLaunchHelper((int)pid) || !GetClientRect(handle, out var rect))
                return true;
            var area = (long)rect.Right * rect.Bottom;
            if (area > bestArea) (bestWindow, bestArea) = (handle, area);
            return true;
        }, IntPtr.Zero);
        return bestWindow;
    }

    public static IntPtr NewGameWindow(DateTime since)
    {
        var foreground = GetForegroundWindow();
        if (IsCandidate(foreground)) return foreground;
        var match = IntPtr.Zero;
        const uint ownerCommand = 4;
        EnumWindows((window, _) =>
        {
            if (GetWindow(window, ownerCommand) != IntPtr.Zero || !IsCandidate(window)) return true;
            match = window;
            return false;
        }, IntPtr.Zero);
        return match;

        bool IsCandidate(IntPtr window)
        {
            if (!IsPlayableWindow(window)) return false;
            var pid = WindowProcessId(window);
            if (pid == 0 || pid == Environment.ProcessId || IsLaunchHelper(pid)) return false;
            try
            {
                using var process = Process.GetProcessById(pid);
                return process.StartTime.ToUniversalTime() >= since &&
                    process.ProcessName.ToLowerInvariant() is not
                        ("steam" or "steamwebhelper" or "explorer" or "gameoverlayui" or "gameoverlayui64");
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
            { return false; }
        }
    }

    private static bool IsLaunchHelper(int id)
    {
        try { using var process=Process.GetProcessById(id); return IsLaunchHelperName(process.ProcessName); }
        catch(Exception ex) when(ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return true; }
    }

    private static bool IsLaunchHelperName(string name) => name.ToLowerInvariant() is
        "cmd" or "powershell" or "pwsh" or "conhost" or "openconsole" or "windowsterminal" or
        "steam" or "steamwebhelper" or "gameoverlayui" or "gameoverlayui64" or "explorer" or "werfault";

    private static bool IsPlayableWindow(IntPtr window, bool allowMinimized = false, Action<IntPtr>? loadingWindow = null)
    {
        if (!IsReadyWindow(window, allowMinimized)) return false;
        var windowClass = new StringBuilder(128);
        GetClassName(window, windowClass, windowClass.Capacity);
        // TOTK uses the same process and a similar title for its shader loader and game.
        if (!windowClass.ToString().Equals("TotKRecompLoading", StringComparison.OrdinalIgnoreCase)) return true;
        loadingWindow?.Invoke(window);
        return false;
    }

    private static bool IsReadyWindow(IntPtr window,bool allowMinimized=false) =>
        window != IntPtr.Zero && IsWindowVisible(window) && (allowMinimized || !IsIconic(window)) &&
        GetClientRect(window, out var rect) && rect.Right >= 320 && rect.Bottom >= 180 &&
        (DwmGetWindowAttribute(window, 14, out var cloaked, sizeof(int)) != 0 || cloaked == 0);

    [StructLayout(LayoutKind.Sequential)]
    private struct ClientRect { public int Left, Top, Right, Bottom; }

    private delegate bool WindowEnumerator(IntPtr handle, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(WindowEnumerator callback, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool ShowWindowAsync(IntPtr window, int command);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr window, out ClientRect rect);

    [StructLayout(LayoutKind.Sequential)]
    private struct ClientPoint { public int X, Y; }

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(IntPtr window, ref ClientPoint point);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr window, out ClientRect rect);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr window, uint command);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr window, StringBuilder text, int maxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, StringBuilder className, int maxCount);

    [DllImport("user32.dll")]
    internal static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AttachThreadInput(uint fromThread, uint toThread, bool attach);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool PeekMessage(out MSG message, IntPtr window, uint min, uint max, uint remove);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr wParam, IntPtr lParam,
        uint flags, uint timeout, out IntPtr result);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern IntPtr GetThreadDesktop(uint thread);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetUserObjectInformation(IntPtr handle, int index,
        out int information, int length, out int needed);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    private static extern bool FlashWindow(IntPtr window, bool invert);
}
