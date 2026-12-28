using System;
using System.Runtime.InteropServices;
using System.Windows;

namespace MyApps;

/// <summary>Where windows and screens are, in pixels.</summary>
static class Monitors
{
    [StructLayout(LayoutKind.Sequential)] struct Box { public int Left, Top, Right, Bottom; public readonly Rect Rect => new(Left, Top, Math.Max(0, Right - Left), Math.Max(0, Bottom - Top)); }
    [StructLayout(LayoutKind.Sequential)] struct Info { public int Size; public Box All, Work; public int Flags; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr w, out Box b);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr w, int how);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref Info i);

    delegate bool Each(IntPtr m, IntPtr dc, IntPtr box, IntPtr more);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, Each f, IntPtr more);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr m, int kind, out uint x, out uint y);
    static double most; static DateTime asked;
    /// <summary>How many pixels something needs on the sharpest screen of this PC.</summary>
    public static int Pixels(double size)
    {
        if (most == 0 || DateTime.UtcNow - asked > TimeSpan.FromSeconds(10)) { var n = 96u; EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (m, _, _, _) => { if (GetDpiForMonitor(m, 0, out var x, out _) == 0) n = Math.Max(n, x); return true; }, IntPtr.Zero); most = n / 96d; asked = DateTime.UtcNow; }
        return (int)Math.Round(size * most);
    }

    public static Rect? Window(IntPtr w) => GetWindowRect(w, out var b) ? b.Rect : null;
    /// <summary>The screen of a window, and the part of it that the taskbar leaves free.</summary>
    public static (Rect All, Rect Work)? Of(IntPtr w) { var i = new Info { Size = Marshal.SizeOf(typeof(Info)) }; return GetMonitorInfo(MonitorFromWindow(w, 2), ref i) ? (i.All.Rect, i.Work.Rect) : null; }
    [StructLayout(LayoutKind.Sequential)] struct Dot { public int X, Y; }
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Dot at, int how);
    /// <summary>Whether a screen shows this point.</summary>
    public static bool Shows(double x, double y) => MonitorFromPoint(new Dot { X = (int)x, Y = (int)y }, 0) != IntPtr.Zero;
    /// <summary>Windows pushes a maximised window past the edges of the screen: by how much, in the units of the window.</summary>
    public static Thickness Past(Rect window, Rect work, double scale) => new(Math.Max(0, work.Left - window.Left) / scale, Math.Max(0, work.Top - window.Top) / scale, Math.Max(0, window.Right - work.Right) / scale, Math.Max(0, window.Bottom - work.Bottom) / scale);
}
