using System.Runtime.InteropServices;

namespace FakeSteam.Windows;

internal static class ThreadWaitChain
{
    private const int MaxNodes = 16;
    private const uint FollowOtherProcesses = 1;

    private enum ObjectType
    {
        CriticalSection = 1, SendMessage, Mutex, Alpc, Com, ThreadWait,
        ProcessWait, Thread, ComActivation, Unknown, SocketIo, SmbIo
    }

    private enum ObjectStatus
    {
        NoAccess = 1, Running, Blocked, PidOnly, PidOnlyRpcss, Owned, NotOwned, Abandoned, Unknown, Error
    }

    // WAITCHAIN_NODE_INFO includes a union whose larger member contains a 128-character name.
    [StructLayout(LayoutKind.Explicit, Size = 280)]
    private struct Node
    {
        [FieldOffset(0)] public ObjectType Type;
        [FieldOffset(4)] public ObjectStatus Status;
        [FieldOffset(8)] public uint ProcessId;
        [FieldOffset(12)] public uint ThreadId;

        public override string ToString() => Type == ObjectType.Thread
            ? $"Thread {ProcessId}/{ThreadId} ({Status})" : $"{Type} ({Status})";
    }

    internal static string Read(uint threadId)
    {
        var session = OpenThreadWaitChainSession(0, IntPtr.Zero);
        if (session == IntPtr.Zero) return $"unavailable ({Marshal.GetLastWin32Error()})";
        try
        {
            var nodes = new Node[MaxNodes];
            uint count = MaxNodes;
            if (!GetThreadWaitChain(session, UIntPtr.Zero, FollowOtherProcesses, threadId, ref count, nodes, out var cycle))
                return $"unavailable ({Marshal.GetLastWin32Error()})";
            var chain = string.Join(" -> ", nodes.Take((int)count));
            return cycle ? $"cycle detected: {chain}" : chain;
        }
        finally { CloseThreadWaitChainSession(session); }
    }

    [DllImport("kernel32.dll")]
    internal static extern uint GetCurrentThreadId();

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern IntPtr OpenThreadWaitChainSession(uint flags, IntPtr callback);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetThreadWaitChain(IntPtr session, UIntPtr context, uint flags, uint threadId,
        ref uint count, [Out] Node[] nodes, [MarshalAs(UnmanagedType.Bool)] out bool cycle);

    [DllImport("advapi32.dll")]
    private static extern void CloseThreadWaitChainSession(IntPtr session);
}
