using System;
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
