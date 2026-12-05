using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace FakeSteam.Windows;

internal static class GuideLauncher
{
    private const string MainName = @"Local\SteamBoy.Main";
    private const string ListenerName = @"Local\SteamBoy.GuideListener.V2";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "SteamBoy Home Button";
    private const string PreferencesKey = @"Software\SteamBoy";
    private const string EnabledValue = "HomeButtonListener";
    private static Mutex? main;
    private static readonly EventWaitHandle ShowRequest = new(false, EventResetMode.AutoReset, @"Local\SteamBoy.Show");
    private static readonly EventWaitHandle Visible = new(false, EventResetMode.ManualReset, @"Local\SteamBoy.Visible");
    private static readonly EventWaitHandle ListenerPreferenceChanged = new(false, EventResetMode.AutoReset, @"Local\SteamBoy.GuideListener.PreferenceChanged");
    public static void RequestShow() => ShowRequest.Set();
    public static void SetVisible(bool visible) { if (visible) Visible.Set(); else Visible.Reset(); }
    public static RegisteredWaitHandle OnShow(Action action) => ThreadPool.RegisterWaitForSingleObject(
        ShowRequest, (_, _) => action(), null, Timeout.Infinite, false);
    private static readonly IntPtr XInput = NativeLibrary.Load("xinput1_4.dll");
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate uint ReadState(uint slot, out PadState state);
    [StructLayout(LayoutKind.Sequential)]
    private struct PadState
    {
        public uint Packet;
        public ushort Buttons;
        public byte LeftTrigger, RightTrigger;
        public short LeftX, LeftY, RightX, RightY;
    }
    [DllImport("kernel32.dll", EntryPoint = "GetProcAddress")]
    private static extern IntPtr GetOrdinal(IntPtr library, IntPtr ordinal);

    public static bool ClaimMain()
    {
        main = new Mutex(false, MainName, out var created);
        return created;
    }

    public static bool IsEnabled => !Equals(Registry.GetValue($@"HKEY_CURRENT_USER\{PreferencesKey}", EnabledValue, 1), 0);

    public static void ApplyPreference() => WithListenerLock(() => ApplyPreference(IsEnabled));

    public static void SetEnabled(bool enabled) => WithListenerLock(() =>
    {
        var previous = IsEnabled;
        using var preferences = Registry.CurrentUser.CreateSubKey(PreferencesKey);
        preferences.SetValue(EnabledValue, enabled ? 1 : 0, RegistryValueKind.DWord);
        try { ApplyPreference(enabled); }
        catch
        {
            preferences.SetValue(EnabledValue, previous ? 1 : 0, RegistryValueKind.DWord);
            throw;
        }
    });

    private static void ApplyPreference(bool enabled)
    {
        using var run = Registry.CurrentUser.CreateSubKey(RunKey);
        if (!enabled)
        {
            run.DeleteValue(RunValue, throwOnMissingValue: false);
            ListenerPreferenceChanged.Set();
            return;
        }

        var executable = Environment.ProcessPath!;
        if (Mutex.TryOpenExisting(ListenerName, out var running)) running.Dispose();
        else
            Process.Start(new ProcessStartInfo(executable, "--guide-listener") {
                UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden
            })?.Dispose();
        run.SetValue(RunValue, $"\"{executable}\" --resident");
    }

    // Coordinate starting and stopping so turning the listener back on cannot race its exit.
    private static void WithListenerLock(Action action)
    {
        using var gate = new Mutex(false, @"Local\SteamBoy.GuideListener.Settings");
        try { gate.WaitOne(); }
        catch (AbandonedMutexException) { }
        try { action(); }
        finally { gate.ReleaseMutex(); }
    }

    public static async Task Listen()
    {
        Mutex? singleton = null;
        WithListenerLock(() =>
        {
            if (!IsEnabled) return;
            var listener = new Mutex(false, ListenerName, out var created);
            if (created) singleton = listener;
            else listener.Dispose();
        });
        using var listenerLifetime = singleton;
        if (singleton is null) return;
        var address = GetOrdinal(XInput, new IntPtr(100));
        if (address == IntPtr.Zero) return;
        var read = Marshal.GetDelegateForFunctionPointer<ReadState>(address);
        var held = new bool[4];
        while (true)
        {
            if (ListenerPreferenceChanged.WaitOne(0))
            {
                WithListenerLock(() =>
                {
                    if (IsEnabled) return;
                    singleton.Dispose();
                    singleton = null;
                });
                if (singleton is null) return;
            }
            for (uint slot = 0; slot < 4; slot++)
            {
                var down = read(slot, out var state) == 0 && (state.Buttons & 0x0400) != 0;
                var pressed = down && !held[slot];
                held[slot] = down;
                if (!pressed) continue;
                if (Mutex.TryOpenExisting(MainName, out var running))
                {
                    running.Dispose();
                    if (!Visible.WaitOne(0)) RequestShow();
                    continue;
                }
                Process.Start(new ProcessStartInfo(Environment.ProcessPath!) {
                    UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden
                })?.Dispose();
            }
            await Task.Delay(50);
        }
    }
}
