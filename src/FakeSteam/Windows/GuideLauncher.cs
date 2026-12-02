using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace FakeSteam.Windows;

internal static class GuideLauncher
{
    private const string MainName = @"Local\SteamBoy.Main";
    private static Mutex? main;
    private static readonly EventWaitHandle ShowRequest = new(false, EventResetMode.AutoReset, @"Local\SteamBoy.Show");
    private static readonly EventWaitHandle Visible = new(false, EventResetMode.ManualReset, @"Local\SteamBoy.Visible");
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

    public static void Enable()
    {
        var executable = Environment.ProcessPath!;
        using var run = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        run.SetValue("SteamBoy Home Button", $"\"{executable}\" --resident");
        Process.Start(new ProcessStartInfo(executable, "--guide-listener") {
            UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden
        })?.Dispose();
    }

    public static async Task Listen()
    {
        using var singleton = new Mutex(false, @"Local\SteamBoy.GuideListener.V2", out var created);
        if (!created) return;
        var address = GetOrdinal(XInput, new IntPtr(100));
        if (address == IntPtr.Zero) return;
        var read = Marshal.GetDelegateForFunctionPointer<ReadState>(address);
        var held = new bool[4];
        while (true)
        {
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
