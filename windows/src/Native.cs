using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace MyApps;

static class Native
{
    [StructLayout(LayoutKind.Sequential)] struct LastInput { public uint Size, Time; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput i);
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool DeleteFile(string path);
    [DllImport("kernel32.dll")] static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr min, IntPtr max);

    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, int process);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr process, uint flags, System.Text.StringBuilder name, ref int size);

    /// <summary>The file a process runs, also when it runs as admin. Null when Windows does not tell.</summary>
    public static string? ProgramOf(int process)
    {
        var h = OpenProcess(0x1000, false, process); if (h == IntPtr.Zero) return null;
        try { var name = new System.Text.StringBuilder(1024); var size = name.Capacity; return QueryFullProcessImageName(h, 0, name, ref size) ? name.ToString() : null; } finally { CloseHandle(h); }
    }

    [DllImport("advapi32.dll")] static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("iphlpapi.dll")] static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool sorted, int family, int kind, uint reserved);

    /// <summary>False when the process belongs to somebody else. Of one that runs as admin Windows does not tell, so then true: its program has to say it.</summary>
    public static bool MayBeMine(int process)
    {
        var h = OpenProcess(0x1000, false, process); if (h == IntPtr.Zero) return false;
        try
        {
            if (!OpenProcessToken(h, 8, out var t)) return true;
            try { using var its = new System.Security.Principal.WindowsIdentity(t); using var me = System.Security.Principal.WindowsIdentity.GetCurrent(); return its.User == me.User; } finally { CloseHandle(t); }
        }
        finally { CloseHandle(h); }
    }

    /// <summary>The processes that a connection to 127.0.0.1:`port` can reach: those at that very address, or else those at all addresses. Null when Windows does not tell.</summary>
    public static List<int>? Listeners(int port) => Listeners(port, Table(2, 24), Table(23, 56));
    /// <param name="four">Windows' rows for IPv4 (MIB_TCPROW_OWNER_PID), and `six` those for IPv6.</param>
    internal static List<int>? Listeners(int port, List<byte[]>? four, List<byte[]>? six)
    {
        static int Port(byte[] b, int at) => b[at] << 8 | b[at + 1]; // as on the wire
        if (four == null) return null; var here = four.Where(r => Port(r, 8) == port).ToList(); var exact = here.Where(r => new System.Net.IPAddress(r.Skip(4).Take(4).ToArray()).Equals(System.Net.IPAddress.Loopback)).ToList();
        if (exact.Count == 0) exact = here.Where(r => BitConverter.ToInt32(r, 4) == 0).ToList(); if (exact.Count > 0) return exact.Select(r => BitConverter.ToInt32(r, 20)).ToList();
        return six?.Where(r => Port(r, 20) == port && r.Take(10).All(b => b == 0) && !(r[10] == 0 && r[15] == 1)).Select(r => BitConverter.ToInt32(r, 52)).ToList(); // one for IPv6 can take IPv4 too, but not at ::1
    }
    static List<byte[]>? Table(int family, int row)
    {
        var size = 0; GetExtendedTcpTable(IntPtr.Zero, ref size, false, family, 3, 0);
        for (var i = 0; i < 5; i++) // it can grow between two calls
        {
            size += 4096; var p = Marshal.AllocHGlobal(size);
            try { if (GetExtendedTcpTable(p, ref size, false, family, 3, 0) == 0) return Enumerable.Range(0, Marshal.ReadInt32(p)).Select(n => { var b = new byte[row]; Marshal.Copy(p + 4 + n * row, b, 0, row); return b; }).ToList(); } finally { Marshal.FreeHGlobal(p); }
        }
        return null;
    }

    /// <summary>How long nobody has touched the keyboard or mouse.</summary>
    public static TimeSpan Idle()
    {
        var i = new LastInput { Size = 8 };
        return GetLastInputInfo(ref i) ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - i.Time)) : TimeSpan.Zero;
    }

    /// <summary>False while a full-screen game, a presentation or the lock screen is up.</summary>
    public static bool MayInterrupt() => SHQueryUserNotificationState(out var s) != 0 || s == 5;

    /// <summary>Drops the "from the internet" mark, so Windows warns once, at the first opening, and not at every start.</summary>
    public static void Unmark(string file) => DeleteFile(file + ":Zone.Identifier");

    public static void GiveBackMemory() { GC.Collect(); GC.WaitForPendingFinalizers(); SetProcessWorkingSetSize((IntPtr)(-1), (IntPtr)(-1), (IntPtr)(-1)); }
}
