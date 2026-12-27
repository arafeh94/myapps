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
