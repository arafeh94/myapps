using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace MyApps;

/// <summary>
/// The My Apps button next to Start. Windows has no way to put a button there, so this is a small window of our own that lies over an
/// empty place of the taskbar and follows it. Nothing of Windows is changed: it only asks, as a screen reader does, where the buttons
/// are. With Start in the middle it stands left of Start, where nothing else is. With Start at the left there is no room beside it, so
/// it stands after the last app. When there is no room at all, or the taskbar is hidden or covered, it is not there.
/// </summary>
sealed class TaskButton : IDisposable
{
    [StructLayout(LayoutKind.Sequential)] struct Box { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct Dot { public int X, Y; }
    delegate void Happened(IntPtr hook, uint what, IntPtr window, int thing, int child, uint thread, uint time);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string kind, string? name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string kind, string? name);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr w, out Box b);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Dot at);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr w, uint which);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr w);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr w, IntPtr after, int x, int y, int cx, int cy, uint how);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetLong(IntPtr w, int which);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetLong(IntPtr w, int which, IntPtr to);
    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint from, uint to, IntPtr module, Happened f, uint process, uint thread, uint how);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);

    /// <summary>Windows 10 has another taskbar.</summary>
    public static bool Possible => Store.WindowsBuild >= 22000 && IntPtr.Size == 8;

    /// <summary>Where the button can be, in pixels of the screen. Null when there is no room.</summary>
    /// <param name="taken">The buttons that are on the taskbar.</param>
    /// <param name="end">Where the clock and its neighbours begin.</param>
    internal static Rect? Place(Rect bar, Rect start, IReadOnlyList<Rect> taken, double end, double width)
    {
        if (start.IsEmpty || bar.IsEmpty || start.Width < 1) return null;
        bool Free(Rect r) => r.Left >= bar.Left && r.Right <= end && !taken.Concat([start]).Any(t => !t.IsEmpty && t.Left < r.Right - 1 && t.Right > r.Left + 1);
        var beside = new Rect(start.Left - width, bar.Top, width, bar.Height); if (Free(beside)) return beside;
        var last = taken.Where(t => !t.IsEmpty && t.Left < end).Select(t => t.Right).DefaultIfEmpty(start.Right).Max(); var after = new Rect(Math.Max(last, start.Right), bar.Top, width, bar.Height);
        return after.Right <= end - width / 2 ? after : null; // a little air before the clock, or the next app would jump over it
    }

    readonly Dispatcher ui = Dispatcher.CurrentDispatcher; readonly Action click; readonly AutoResetEvent wake = new(false); readonly Thread watch; readonly Happened hear; readonly IntPtr hook;
    readonly Window window; readonly Border back, line; volatile bool stopped; IntPtr mine; bool over, down, open; Rect? now;

    /// <summary>The place of the button on the screen in pixels, or null while it is not there.</summary>
    public Rect? Where => now;
    /// <summary>The middle of Start or the button, and the top of the taskbar: where the menu belongs.</summary>
    public (double Middle, double Top)? Anchor { get; private set; }

    public TaskButton(Action click)
    {
        this.click = click; var icon = Ui.Art("icon", 24); icon.VerticalAlignment = VerticalAlignment.Center;
        line = new Border { Width = 16, Height = 3, CornerRadius = new CornerRadius(1.5), VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 1) }; back = new Border { CornerRadius = new CornerRadius(5), Margin = new Thickness(2, 4, 2, 4), Child = new Grid { Children = { icon, line } } };
        // Not quite transparent, or a click beside the picture would go to the taskbar.
        var all = new Border { Background = new SolidColorBrush(Color.FromArgb(1, 128, 128, 128)), Child = back }.Named("My Apps");
        window = new Window { Title = "My Apps button", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, AllowsTransparency = true, Background = Brushes.Transparent, ShowActivated = false, ShowInTaskbar = false, Topmost = true, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, Width = 44, Height = 48, UseLayoutRounding = true, Content = all };
        all.MouseEnter += (_, _) => { over = true; Paint(); }; all.MouseLeave += (_, _) => { over = down = false; Paint(); };
        all.MouseLeftButtonDown += (_, _) => { down = true; Paint(); }; all.MouseLeftButtonUp += (_, _) => { if (!down) return; down = false; Paint(); this.click(); };
        window.SourceInitialized += (_, _) => { mine = new WindowInteropHelper(window).Handle; SetLong(mine, -20, (IntPtr)((long)GetLong(mine, -20) | 0x08000000 | 0x80)); }; // it never takes the keyboard, and is not in Alt + Tab
        window.Show(); Paint(); SystemEvents.UserPreferenceChanged += Repaint;
        hear = (_, _, _, _, _, _, _) => wake.Set(); hook = SetWinEventHook(3, 3, IntPtr.Zero, hear, 0, 0, 0); // another window came to the front: the taskbar may be over us now
        watch = new Thread(Watch) { IsBackground = true, Name = "Taskbar" }; watch.Start();
    }

    public bool Open { set { open = value; Paint(); } }
    internal void Press() => click();
    void Repaint(object sender, UserPreferenceChangedEventArgs e) => ui.BeginInvoke(new Action(Paint));
    static bool LightBar { get { using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"); return k?.GetValue("SystemUsesLightTheme") is 1; } }
    void Paint()
    {
        var light = LightBar; var strength = down ? .5 : open || over ? 1 : 0; back.Background = new SolidColorBrush(Color.FromArgb((byte)((light ? 0xB0 : 0x18) * strength), 255, 255, 255));
        line.Background = open ? new SolidColorBrush(light ? Color.FromRgb(0x0F, 0x6C, 0xBD) : Color.FromRgb(0x60, 0xCD, 0xFF)) : null;
    }

    public void Dispose()
    {
        stopped = true; wake.Set(); UnhookWinEvent(hook); SystemEvents.UserPreferenceChanged -= Repaint; window.Close(); GC.KeepAlive(hear);
    }

    // From here on in its own thread: a taskbar that answers slowly must not hold up the window.
    IntPtr bar; AutomationElement? start; Rect startAt; List<Rect> taken = []; DateTime looked;
    static readonly System.Windows.Automation.Condition buttons = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button), isStart = new PropertyCondition(AutomationElement.AutomationIdProperty, "StartButton");
    static IntPtr RootAt(double x, double y) => GetAncestor(WindowFromPoint(new Dot { X = (int)x, Y = (int)y }), 2);

    void Watch()
    {
        Rect? shown = null; (double, double)? anchor = null; string? problem = null;
        while (!stopped)
        {
            Rect? to = null; try { to = Look(); } catch (Exception e) { start = null; if (e.Message != problem) Log.Write(problem = e.Message); } // Explorer started again, or is busy. Nothing here may stop the app.
            var a = to is { } p ? (startAt.Left + startAt.Width / 2, p.Top) : ((double, double)?)null;
            if (to != shown || a != anchor) { shown = to; anchor = a; ui.BeginInvoke(DispatcherPriority.Send, new Action(() => Put(to, a))); }
            else if (to is { } r && RootAt(r.Left + r.Width / 2, r.Top + r.Height / 2) is var at && at != mine && at == bar) ui.BeginInvoke(DispatcherPriority.Send, new Action(() => { if (!stopped) SetWindowPos(mine, (IntPtr)(-1), 0, 0, 0, 0, 0x13); }));
            wake.WaitOne(100);
        }
    }

    Rect? Look()
    {
        var b = FindWindow("Shell_TrayWnd", null); if (b == IntPtr.Zero) { start = null; return null; }
        if (b != bar) { bar = b; start = null; }
        if (start == null) { start = AutomationElement.FromHandle(bar).FindFirst(TreeScope.Descendants, isStart); looked = default; if (start == null) return null; }
        if (!GetWindowRect(bar, out var box)) return null; var whole = new Rect(box.Left, box.Top, Math.Max(0, box.Right - box.Left), Math.Max(0, box.Bottom - box.Top)); var at = start.Current.BoundingRectangle; if (at.IsEmpty) return null;
        // Covered by a full-screen app, or slid away: then something else is where Start is.
        var there = RootAt(at.Left + at.Width / 2, at.Top + at.Height / 2); if (there != bar && there != mine) return null;
        var width = Math.Round(44 * GetDpiForWindow(bar) / 96d); var middle = at.Left > whole.Left + width;
        if (at != startAt || DateTime.UtcNow - looked > TimeSpan.FromSeconds(middle ? 3 : 1))
        {
            var ask = new CacheRequest(); ask.Add(AutomationElement.BoundingRectangleProperty); ask.AutomationElementMode = AutomationElementMode.None;
            var tray = AutomationElement.FromHandle(bar); using (ask.Activate()) taken = tray.FindAll(TreeScope.Descendants, buttons).Cast<AutomationElement>().Select(e => e.Cached.BoundingRectangle).ToList();
            startAt = at; looked = DateTime.UtcNow;
        }
        var clock = FindWindowEx(bar, IntPtr.Zero, "TrayNotifyWnd", null); var end = clock != IntPtr.Zero && GetWindowRect(clock, out var c) && c.Left > box.Left ? c.Left : box.Right;
        return Place(whole, at, taken, end, width);
    }

    void Put(Rect? to, (double, double)? anchor)
    {
        if (stopped) return; now = to; Anchor = anchor;
        if (to is { } r) SetWindowPos(mine, (IntPtr)(-1), (int)r.Left, (int)r.Top, (int)r.Width, (int)r.Height, 0x50); else SetWindowPos(mine, IntPtr.Zero, 0, 0, 0, 0, 0x97); // shown without taking the keyboard, or hidden
    }
}
