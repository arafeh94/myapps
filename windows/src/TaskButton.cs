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
/// The My Apps button in the corner of the taskbar. Windows has no way to put a button there, so this is a small window of our own that lies over an
/// empty place of the taskbar and follows it. The taskbar owns it: when Start opens, Windows lifts the taskbar above everything, and the button goes with it. Nothing of Windows is changed: it only asks, as a screen reader does, where the buttons
/// are. It stands in the left corner. When Start, Widgets or apps are there, it stands beside them. It is there as long as the taskbar is: only a full-screen app, a taskbar that slid away, or no room at all take it away.
/// </summary>
sealed class TaskButton : IDisposable
{
    [StructLayout(LayoutKind.Sequential)] struct Dot { public int X, Y; }
    delegate void Happened(IntPtr hook, uint what, IntPtr window, int thing, int child, uint thread, uint time);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string kind, string? name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string kind, string? name);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr w, int what, ref int value, int size);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Dot at);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr w, uint which);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr w);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr w);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr w, out int process);
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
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
        var x = bar.Left; foreach (var t in taken.Concat([start]).Where(t => !t.IsEmpty && t.Left < end).OrderBy(t => t.Left)) if (t.Left < x + width - 1 && t.Right > x + 1) x = t.Right; // beside what Windows has in the corner, never over it
        return x + width <= end - (x > bar.Left ? width / 2 : 0) ? new Rect(x, bar.Top, width, bar.Height) : null; // a little air before the clock, or the next app would jump over it
    }

    // Windows' own surfaces. They may lie over the whole screen, and the taskbar is still there: Start, the search, Widgets, quick settings, a screenshot.
    static readonly HashSet<string> shell = new(StringComparer.OrdinalIgnoreCase) { "explorer", "StartMenuExperienceHost", "SearchHost", "SearchApp", "ShellExperienceHost", "ShellHost", "Widgets", "WidgetBoard", "WidgetService", "SnippingTool", "ScreenClippingHost", "ScreenSketch", "TextInputHost", "LockApp", "MyApps" };

    /// <summary>A real full-screen app: it covers the whole screen, it is not Windows itself, and Windows says so too, by putting the taskbar under it or by keeping messages back.</summary>
    internal static bool FullScreen(Rect screen, bool barOnTop, bool quiet, params (Rect Where, string Program)[] windows) => (!barOnTop || quiet) && windows.Any(w => !w.Where.IsEmpty && w.Where.Contains(screen) && !shell.Contains(w.Program));

    /// <summary>
    /// Where the button is now. It stays while the taskbar is there: that something lies over it, such as Start, is no reason to go.
    /// Without an answer about the buttons of the taskbar, as while Start opens, it keeps its last place.
    /// </summary>
    /// <param name="bar">The taskbar, or null when Explorer is not there.</param>
    /// <param name="place">What <see cref="Place"/> said, when there was an answer.</param>
    internal static Rect? Decide(Rect? bar, Rect screen, bool full, bool answered, Rect? place, (Rect Bar, Rect? At, TimeSpan Ago)? last)
    {
        if (bar is not { } b || b.IsEmpty || full) return null;
        var seen = Rect.Intersect(b, screen); if (seen.IsEmpty || seen.Width * seen.Height < b.Width * b.Height / 4) return null; // it slid away
        return answered ? place : last is { } l && (l.Bar == b || l.Ago < TimeSpan.FromSeconds(2)) ? l.At : null;
    }

    // A window that another program's window owns shares its line of keys and clicks. So the button has its own thread, which does nothing else: however busy My Apps is, the taskbar never waits for it.
    readonly Dispatcher main = Dispatcher.CurrentDispatcher; Dispatcher? ui; readonly Door door; readonly AutoResetEvent wake = new(false); Happened? hear; IntPtr hook;
    Window? window; Border? back, line; volatile bool stopped; volatile Tuple<Rect?, (double, double)?> now = new(null, null); IntPtr mine, owner; bool over, down, open; Color accent;

    /// <summary>The place of the button on the screen in pixels, or null while it is not there.</summary>
    public Rect? Where => now.Item1;
    /// <summary>The left of the button and the top of the taskbar: where the menu belongs.</summary>
    public (double Left, double Top)? Anchor => now.Item2;

    /// <param name="door">Is asked in the thread that makes the button.</param>
    public TaskButton(Door door)
    {
        this.door = door; accent = Theme.Of(Theme.Accent); Theme.Changed += Colours; using var ready = new ManualResetEventSlim();
        var t = new Thread(() =>
        {
            ui = Dispatcher.CurrentDispatcher; ui.UnhandledException += (_, e) => { Log.Write(e.Exception); e.Handled = true; }; // nothing here may stop the app
            SystemEvents.UserPreferenceChanged += Repaint; hear = (_, _, _, _, _, _, _) => wake.Set(); hook = SetWinEventHook(3, 3, IntPtr.Zero, hear, 0, 0, 0); // another window came to the front
            ready.Set(); Dispatcher.Run(); UnhookWinEvent(hook); SystemEvents.UserPreferenceChanged -= Repaint; GC.KeepAlive(hear);
        }) { IsBackground = true, Name = "Taskbar button" }; t.SetApartmentState(ApartmentState.STA); t.Start(); ready.Wait();
        new Thread(Watch) { IsBackground = true, Name = "Taskbar" }.Start();
    }

    /// <summary>A new window for this taskbar. Windows takes it away together with the taskbar, when Explorer ends.</summary>
    void Make(IntPtr bar)
    {
        if (stopped || owner == bar && window != null) return; Drop(); owner = bar;
        line = new Border { Width = 16, Height = 3, CornerRadius = new CornerRadius(1.5), VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 1) }; back = new Border { CornerRadius = new CornerRadius(5), Margin = new Thickness(2, 4, 2, 4), Child = new Grid { Children = { new TaskIcon(24), line } } };
        // Not quite transparent, or a click beside the picture would go to the taskbar.
        var all = new Spot(() => Tell(() => door.Invoke(Environment.TickCount))) { Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)), Child = back }.Named("My Apps"); AutomationProperties.SetAutomationId(all, Mark);
        var w = new Window { Title = "My Apps button", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, AllowsTransparency = true, Background = Brushes.Transparent, ShowActivated = false, ShowInTaskbar = false, Topmost = true, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, Width = 44, Height = 48, UseLayoutRounding = true, Content = all };
        all.MouseEnter += (_, _) => { over = true; Paint(); }; all.MouseLeave += (_, _) => { over = down = false; Tell(door.Cancel); Paint(); };
        all.MouseLeftButtonDown += (_, e) => { down = true; var at = e.Timestamp; Tell(() => door.Down(at)); Paint(); }; all.MouseLeftButtonUp += (_, _) => { if (!down) return; down = false; Paint(); Tell(door.Up); };
        w.SourceInitialized += (_, _) => { mine = new WindowInteropHelper(w).Handle; SetLong(mine, -20, (IntPtr)((long)GetLong(mine, -20) | 0x08000000 | 0x80)); var yes = 1; DwmSetWindowAttribute(mine, 12, ref yes, 4); }; // it never takes the keyboard, is not in Alt + Tab, and stays while a preview above the taskbar hides the other windows
        new WindowInteropHelper(w).Owner = bar; window = w; w.Show(); Paint();
    }
    /// <summary>Its taskbar is gone, or there is another one.</summary>
    void Drop() { var w = window; window = null; back = line = null; over = down = false; mine = owner = IntPtr.Zero; now = new(null, null); try { w?.Close(); } catch (InvalidOperationException) { } } // Windows may have taken it away already
    void Tell(Action a) => main.BeginInvoke(DispatcherPriority.Normal, a);
    void Here(Action a) => ui!.BeginInvoke(DispatcherPriority.Send, a);
    /// <summary>What a screen reader knows our button by. The taskbar lists the windows that it owns among its buttons, and the button must not make room for itself.</summary>
    const string Mark = "MyAppsCornerButton";

    public bool Open { set => Here(() => { open = value; Paint(); }); }
#if TEST
    /// <summary>For tests: another taskbar, a place more to the right, and the pointer over it.</summary>
    internal static IntPtr? OtherBar; internal static double Aside; internal void Hover(bool on) => Here(() => { over = on; Paint(); }); internal (IntPtr Window, IntPtr Owner) Handles => (mine, owner);
    static IntPtr Bar() => OtherBar ?? FindWindow("Shell_TrayWnd", null);
#else
    static IntPtr Bar() => FindWindow("Shell_TrayWnd", null);
#endif
    /// <summary>A border that a screen reader knows as a button, and can press.</summary>
    internal sealed class Spot(Action press) : Border
    {
        protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new Peer(this);
        sealed class Peer(Spot s) : System.Windows.Automation.Peers.FrameworkElementAutomationPeer(s), System.Windows.Automation.Provider.IInvokeProvider
        {
            protected override System.Windows.Automation.Peers.AutomationControlType GetAutomationControlTypeCore() => System.Windows.Automation.Peers.AutomationControlType.Button;
            protected override string GetClassNameCore() => "Button";
            protected override bool IsControlElementCore() => true;
            public override object GetPattern(System.Windows.Automation.Peers.PatternInterface p) => p == System.Windows.Automation.Peers.PatternInterface.Invoke ? this : base.GetPattern(p);
            public void Invoke() => ((Spot)Owner).Press();
        }
        void Press() => press();
    }
    void Colours() { var c = Theme.Of(Theme.Accent); Here(() => { accent = c; Paint(); }); }
    void Repaint(object sender, UserPreferenceChangedEventArgs e) => Here(Paint);
    static bool LightBar { get { using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"); return k?.GetValue("SystemUsesLightTheme") is 1; } }
    void Paint()
    {
        if (back == null || line == null) return; var light = LightBar; var strength = down ? .5 : open || over ? 1 : 0; back.Background = new SolidColorBrush(Color.FromArgb((byte)((light ? 0xB0 : 0x18) * strength), 255, 255, 255));
        line.Background = open ? new SolidColorBrush(light ? Color.FromRgb(0x0F, 0x6C, 0xBD) : accent) : null;
    }

    public void Dispose()
    {
        if (stopped) return; stopped = true; wake.Set(); Theme.Changed -= Colours; now = new(null, null); Here(() => { Drop(); ui!.BeginInvokeShutdown(DispatcherPriority.Background); });
    }

    // From here on in its own thread: a taskbar that answers slowly must not hold up the window.
    IntPtr bar; AutomationElement? start; Rect startAt; List<Rect> taken = []; DateTime looked; (Rect Bar, Rect? At, DateTime When)? last; string? problem; (IntPtr Window, string Program) named;
    static readonly System.Windows.Automation.Condition buttons = new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button), new NotCondition(new PropertyCondition(AutomationElement.ProcessIdProperty, System.Diagnostics.Process.GetCurrentProcess().Id)), new NotCondition(new PropertyCondition(AutomationElement.AutomationIdProperty, Mark))), isStart = new PropertyCondition(AutomationElement.AutomationIdProperty, "StartButton");
    static IntPtr RootAt(double x, double y) => GetAncestor(WindowFromPoint(new Dot { X = (int)x, Y = (int)y }), 2);

    void Watch()
    {
        Rect? shown = null; (double, double)? anchor = null;
        while (!stopped)
        {
            Rect? to = null; try { to = Look(); } catch (Exception e) { Note(e); } // nothing here may stop the app
            if (owner != IntPtr.Zero && (!IsWindow(owner) || !IsWindow(mine))) Here(Drop);
            var b = bar; if (b != IntPtr.Zero && (owner != b || mine == IntPtr.Zero)) { Here(() => Make(b)); shown = null; anchor = (0, 0); if (wake.WaitOne(20)) { } continue; } // the first time, and after Explorer started again
            var a = to is { } p ? (p.Left, p.Top) : ((double, double)?)null;
            if (to != shown || a != anchor) { shown = to; anchor = a; Here(() => Put(to, a)); }
            else if (to is { } r && RootAt(r.Left + r.Width / 2, r.Top + r.Height / 2) is var at && at != mine && at == bar) Here(() => { if (!stopped && mine != IntPtr.Zero) SetWindowPos(mine, (IntPtr)(-1), 0, 0, 0, 0, 0x13); });
            wake.WaitOne(100);
        }
    }
    void Note(Exception e) { if (e.Message != problem) Log.Write(problem = e.Message); }

    Rect? Look()
    {
        var b = Bar(); if (b == IntPtr.Zero || Monitors.Window(b) is not { } whole || Monitors.Of(b) is not { } screen) { bar = IntPtr.Zero; start = null; last = null; return null; }
        if (b != bar) { bar = b; start = null; last = null; }
        var full = Full(screen.All); var answered = false; Rect? place = null; var before = last is { } l ? (l.Bar, l.At, DateTime.UtcNow - l.When) : ((Rect, Rect?, TimeSpan)?)null;
        if (!full) try { answered = Ask(whole, out place); } catch (Exception e) { start = null; Note(e); } // Explorer is busy, or Start is just opening
        var to = Decide(whole, screen.All, full, answered, place, before); if (answered) last = (whole, place, DateTime.UtcNow); return to;
    }

    bool Full(Rect screen)
    {
        var onTop = ((long)GetLong(bar, -20) & 8) != 0; var quiet = SHQueryUserNotificationState(out var state) == 0 && state is 2 or 3; if (onTop && !quiet) return false;
        // With two screens the app at the front can be on the other one: what lies in the middle of this one counts too.
        (Rect, string) Seen(IntPtr w) => w != IntPtr.Zero && Monitors.Window(w) is { } r && r.Contains(screen) ? (r, Program(w)) : (Rect.Empty, "");
        return FullScreen(screen, onTop, quiet, Seen(GetForegroundWindow()), Seen(RootAt(screen.Left + screen.Width / 2, screen.Top + screen.Height / 2)));
    }
    string Program(IntPtr w)
    {
        if (named.Window == w) return named.Program; GetWindowThreadProcessId(w, out var id); var name = ""; try { using var p = System.Diagnostics.Process.GetProcessById(id); name = p.ProcessName; } catch (Exception e) when (e is ArgumentException or InvalidOperationException) { } // it has just closed
        named = (w, name); return name;
    }

    /// <summary>Asks the taskbar where its buttons are. False: it gave no answer that makes sense.</summary>
    bool Ask(Rect whole, out Rect? place)
    {
        place = null; if (start == null) { start = AutomationElement.FromHandle(bar).FindFirst(TreeScope.Descendants, isStart); looked = default; if (start == null) return false; }
        var at = start.Current.BoundingRectangle; if (at.IsEmpty || at.Width < 1) return false;
        var width = Math.Round(44 * GetDpiForWindow(bar) / 96d); var middle = at.Left > whole.Left + width;
        if (at != startAt || DateTime.UtcNow - looked > TimeSpan.FromSeconds(middle ? 3 : 1))
        {
            var ask = new CacheRequest(); ask.Add(AutomationElement.BoundingRectangleProperty); ask.AutomationElementMode = AutomationElementMode.None;
            var tray = AutomationElement.FromHandle(bar); List<Rect> found; using (ask.Activate()) found = tray.FindAll(TreeScope.Descendants, buttons).Cast<AutomationElement>().Select(e => e.Cached.BoundingRectangle).ToList();
            if (found.Count == 0) return false; taken = found; startAt = at; looked = DateTime.UtcNow; // Start itself is always among them
        }
        var clock = FindWindowEx(bar, IntPtr.Zero, "TrayNotifyWnd", null); var end = clock != IntPtr.Zero && Monitors.Window(clock) is { } c && c.Left > whole.Left ? c.Left : whole.Right;
        place = Place(whole, at, taken, end, width); return true;
    }

    void Put(Rect? to, (double, double)? anchor)
    {
        if (stopped || mine == IntPtr.Zero) return;
#if TEST
        if (to is { } was) to = Rect.Offset(was, Aside, 0);
#endif
        now = new(to, anchor);
        if (to is { } r) SetWindowPos(mine, (IntPtr)(-1), (int)r.Left, (int)r.Top, (int)r.Width, (int)r.Height, 0x50); else SetWindowPos(mine, IntPtr.Zero, 0, 0, 0, 0, 0x97); // shown without taking the keyboard, or hidden
    }
}
