using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MyApps;

static partial class Hooks
{
    [StructLayout(LayoutKind.Sequential)] struct LastInput { public uint Size, Time; }
    [StructLayout(LayoutKind.Sequential)] struct Dot { public int X, Y; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput l);
    [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint how, UIntPtr more);
    [DllImport("user32.dll")] static extern bool GetWindowBand(IntPtr w, out uint band);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string kind, string? name);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr w, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr w, uint which);
    [DllImport("user32.dll", EntryPoint = "SetWindowPos")] static extern bool PutWindow(IntPtr w, IntPtr after, int x, int y, int cx, int cy, uint how);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Dot at);
    static uint IdleFor() { var l = new LastInput { Size = 8 }; GetLastInputInfo(ref l); return (uint)Environment.TickCount - l.Time; }
    static string Band(IntPtr w) => GetWindowBand(w, out var b) ? b.ToString() : "?";
    static void Tap(byte key) { keybd_event(key, 0, 0, UIntPtr.Zero); keybd_event(key, 0, 2, UIntPtr.Zero); }

    /// <summary>The one thing that shows on the screen: the button on the real taskbar for some seconds, beside the one that may be there, and pictures of the left end of the taskbar. Only while nobody is at the PC, and the mouse is never moved.</summary>
    static async Task OnTaskbar(Store s, string folder, StringBuilder text)
    {
        var end = DateTime.UtcNow.AddSeconds(300); while (IdleFor() < 5000) { if (DateTime.UtcNow > end) throw new Exception("somebody was at the PC the whole time"); await Task.Delay(200); }
        TaskButton.Aside = 70; using var b = new TaskButton(new Door(() => false, () => null, () => { }, () => { })); await Until("a place", () => b.Where != null); await Task.Delay(500); var at = b.Where!.Value; var bar = FindWindow("Shell_TrayWnd", null); var whole = Monitors.Window(bar)!.Value;
        void Picture(string name) { using var p = new System.Drawing.Bitmap(420, (int)whole.Height); using (var g = System.Drawing.Graphics.FromImage(p)) g.CopyFromScreen((int)whole.Left, (int)whole.Top, 0, 0, p.Size); p.Save(Path.Combine(folder, name + ".png")); }
        string Front() { var c = new StringBuilder(200); GetClassName(GetForegroundWindow(), c, 200); return c.ToString(); }
        void Say(string what) { var h = b.Handles; var over = WindowFromPoint(new Dot { X = (int)(at.Left + at.Width / 2), Y = (int)(at.Top + at.Height / 2) }); text.AppendLine($"{what}: front {Front()}, band of the taskbar {Band(bar)}, of the button {Band(h.Window)}, owned by the taskbar {h.Owner == bar}, on top there: {(over == h.Window ? "the button" : "something else")}, at {b.Where}"); }
        Say("closed"); Picture("bar"); b.Hover(true); await Task.Delay(250); Picture("bar-pointer"); b.Hover(false); b.Open = true; await Task.Delay(250); Picture("bar-open"); b.Open = false; await Task.Delay(200);
        for (var i = 0; i < 2; i++)
        {
            for (end = DateTime.UtcNow.AddSeconds(400); IdleFor() < 5000 && DateTime.UtcNow < end;) await Task.Delay(100); if (IdleFor() < 5000) { text.AppendLine("somebody was at the PC"); return; } // Start only opens while nobody is there
            Tap(0x5B); await Task.Delay(1100); Say("Start open"); Picture("bar-start-" + i); if (Front().Contains("CoreWindow")) Tap(0x1B); await Task.Delay(900); Say("closed again"); Picture("bar-after-" + i); await Task.Delay(3200);
        }
        await Task.Delay(4000); Say("later"); using var me = System.Diagnostics.Process.GetCurrentProcess(); var cpu = me.TotalProcessorTime; await Task.Delay(5000); me.Refresh(); text.AppendLine($"processor {(me.TotalProcessorTime - cpu).TotalMilliseconds / 50:0.00}% of one core");
    }

    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr w, IntPtr dc, uint how);
    /// <summary>What Windows itself has of a window far beside the screen: every pixel that the app gave it, at the scale of this PC.</summary>
    static System.Drawing.Bitmap Printed(IntPtr h) { var r = Monitors.Window(h)!.Value; var p = new System.Drawing.Bitmap((int)r.Width, (int)r.Height); using var g = System.Drawing.Graphics.FromImage(p); var dc = g.GetHdc(); PrintWindow(h, dc, 2); g.ReleaseHdc(dc); return p; }
    /// <summary>As when the pointer is over it.</summary>
    static void Under(UIElement e, bool on) { var key = (DependencyPropertyKey)typeof(UIElement).GetField("IsMouseOverPropertyKey", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null); if (on) e.SetValue(key, true); else e.ClearValue(key); }
    static async Task Edges(Store s, string folder, StringBuilder text)
    {
        var me = new Account(); var w = new MainWindow(s, me, new AiForApps(s, me, new RelayLink()), new Launcher(s, new LocalApps())); w.Show(); await Task.Delay(800); var close = All(w).OfType<System.Windows.Controls.Button>().First(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Close"); Under(close, true); await Task.Delay(400);
        using var p = Printed(new WindowInteropHelper(w).Handle); p.Save(Path.Combine(folder, "edge.png")); text.AppendLine($"{p.Width} x {p.Height}, {w.ActualWidth} x {w.ActualHeight}"); for (var y = 0; y < 5; y++) text.AppendLine(string.Join(" ", Enumerable.Range(p.Width - 12, 12).Select(x => p.GetPixel(x, y).ToArgb().ToString("X8")))); w.Close();
    }

    /// <summary>What needs no place on the screen: the sign in whole pixels, the button that lives as long as the taskbar, and a menu that stays under it.</summary>
    static async Task BarUnit(Store s, Launcher list, StringBuilder text)
    {
        foreach (var scale in new[] { 1, 1.25, 1.5, 1.75, 2 })
        {
            var (a, b, c) = TaskIcon.Straight(24, scale); Is(new[] { a, b, c }.SelectMany(r => new[] { r.X, r.Y, r.Width }).All(v => v == Math.Round(v)), true, $"whole pixels at {scale}"); Is((b.Y - a.Bottom, a.Width, b.Width), (c.X - b.Right, c.Width, c.Width), "even");
            var n = (int)(24 * scale); var v = new DrawingVisual(); using (var d = v.RenderOpen()) TaskIcon.Draw(d, 24, scale); var p = new RenderTargetBitmap(n, n, 96 * scale, 96 * scale, PixelFormats.Pbgra32); p.Render(v); var o = new byte[n * n * 4]; p.CopyPixels(o, n * 4, 0);
            // The middle of each straight edge: full colour inside, nothing outside.
            byte Clear(double x, double y) => o[((int)y * n + (int)x) * 4 + 3]; Is((Clear(a.X, a.Y + a.Height / 2), Clear(a.X - 1, a.Y + a.Height / 2), Clear(c.Right - 1, c.Y + c.Height / 2), Clear(b.X + b.Width / 2, b.Bottom - 1)), ((byte)255, (byte)0, (byte)255, (byte)255), $"sharp at {scale}");
            // No fringe: every pixel is one of the four colours or less of it, never lighter and never darker.
            var colours = new[] { (0xA4, 0x8F, 0xFF), (0x62, 0xA8, 0xFF), (0x52, 0xD9, 0xAE), (0xFF, 0xB6, 0x5E) };
            for (var i = 0; i < o.Length; i += 4) { double k = o[i + 3]; if (k > 0 && !colours.Any(q => Math.Abs(o[i + 2] - q.Item1 * k / 255) <= 3 && Math.Abs(o[i + 1] - q.Item2 * k / 255) <= 3 && Math.Abs(o[i] - q.Item3 * k / 255) <= 3)) throw new Exception($"a fringe at {i / 4 % n},{i / 4 / n} at {scale}: {o[i + 2]} {o[i + 1]} {o[i]} of {k}"); }
        }
        // The icons of the menu: the pixels of the taskbar's at every scale, made from the nearest larger picture.
        var icons = Path.Combine(Places.Data, "icons"); Directory.CreateDirectory(icons); foreach (var (size, grey) in new[] { (32, (byte)10), (48, (byte)20), (96, (byte)30) }) { var p = new PngBitmapEncoder(); p.Frames.Add(BitmapFrame.Create(BitmapSource.Create(size, size, 96, 96, PixelFormats.Gray8, null, Enumerable.Repeat(grey, size * size).ToArray(), size))); using var f = File.Create(Path.Combine(icons, size == 96 ? "size.png" : $"size-{size}.png")); p.Save(f); }
        foreach (var (scale, wide, from) in new[] { (1d, 24, 10), (1.5, 36, 20), (1.75, 42, 20), (3d, 72, 30) }) { BitmapSource? got = null; LocalApps.Show(new LocalApp { Id = "size", Name = "Size", Icon = "size.png" }, (int)Math.Round(LauncherMenu.TaskbarIcon * scale), i => got = i); await Until("an icon", () => got != null); var grey = new byte[4]; new FormatConvertedBitmap(got!, PixelFormats.Bgr32, null, 0).CopyPixels(new Int32Rect(5, 5, 1, 1), grey, 4, 0); Is((got!.PixelWidth, Math.Abs(grey[0] - from) < 3), (wide, true), $"an icon at {scale}, from {grey[0]}"); }
        Is(PersonWindow.Letter("", " ", "mara"), "M", "the first name that there is"); Is(PersonWindow.Letter("Zoe Q", "x"), "Z", "the display name first");
        { var p = new PersonWindow(); string Seen() => All(p).OfType<System.Windows.Controls.TextBlock>().Single().Text; p.Show(); PersonWindow.Account = () => "Q"; p.Greet(); Is(Seen(), "Q", "the letter of the My Apps account"); PersonWindow.Account = () => null; p.Greet(); Is(Seen(), "M", "signed out: the name in Windows"); PersonWindow.Account = null; p.Close(); }
        text.AppendLine("ok the sign on the taskbar");

        Is((Slide.Curve(true, 0), Slide.Curve(true, 1), Slide.Curve(false, 0), Slide.Curve(false, 1)), (0d, 1d, 0d, 1d), "from one end to the other"); Is(Enumerable.Range(0, 100).All(i => Slide.Curve(true, i / 100d) < Slide.Curve(true, (i + 1) / 100d) && Slide.Curve(false, i / 100d) < Slide.Curve(false, (i + 1) / 100d)), true, "never back"); Is(Slide.Curve(true, .5) > .85 && Slide.Curve(false, .5) < .15, true, "fast up, slow at first down");

        // Another window plays the taskbar. When it goes, Windows takes the button away with it, and that is no reason to end.
        Window Other() { var o = new Window { Width = 300, Height = 48, Left = -20000, Top = 500, WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false }; o.Show(); return o; } IntPtr Of(Window x) => new WindowInteropHelper(x).Handle;
        var one = Other(); var first = Of(one); TaskButton.OtherBar = first; using (var b = new TaskButton(new Door(() => false, () => null, () => { }, () => { })))
        {
            await Until("a button for this taskbar", () => b.Handles.Window != IntPtr.Zero); var was = b.Handles.Window; Is((GetWindow(was, 4), b.Handles.Owner), (first, first), "the taskbar owns it"); one.Close(); TaskButton.OtherBar = IntPtr.Zero; await Until("gone with it", () => b.Handles.Window == IntPtr.Zero); await Task.Delay(200); Is(b.Where == null, true, "not there without a taskbar");
            var two = Other(); TaskButton.OtherBar = Of(two); await Until("a new one", () => b.Handles.Window != IntPtr.Zero); Is((GetWindow(b.Handles.Window, 4) == Of(two), b.Handles.Window != was), (true, true), "for the new taskbar"); b.Dispose(); await Task.Delay(300); two.Close();
        }
        TaskButton.OtherBar = null; text.AppendLine("ok the button goes and comes with the taskbar");

        await MenuOrder(s, list, text);
    }
    /// <summary>On the real taskbar, with the windows far beside the screen: --test order out.txt runs it alone.</summary>
    static async Task MenuOrder(Store s, Launcher list, StringBuilder text)
    {
        static IntPtr Of(Window w) => new WindowInteropHelper(w).Handle;
        // Under the taskbar, whatever Windows or somebody else wants. It is far beside the screen here.
        var bar = FindWindow("Shell_TrayWnd", null); if (bar == IntPtr.Zero) { text.AppendLine("ok the menu stays under the taskbar (no taskbar here)"); return; }
        var m = new LauncherMenu(s, list, null); m.Open(); await Task.Delay(400); var mine = Of(m); bool Under() { for (var w = GetWindow(bar, 2); w != IntPtr.Zero; w = GetWindow(w, 2)) if (w == mine) return true; return false; }
        // The circle stands on the edge of the menu: the taskbar, then the circle, then the menu.
        var person = Of(m.OwnedWindows.Cast<Window>().Single()); string Order() { var o = ""; for (var w = GetWindow(bar, 2); w != IntPtr.Zero; w = GetWindow(w, 2)) o += w == person ? "circle " : w == mine ? "menu " : ""; return o.Trim(); }
        Is(Order(), "circle menu", "open"); m.Leave(); await Task.Delay(400); m.Open(); await Task.Delay(400); Is(Order(), "circle menu", "open again");
        foreach (var to in new[] { (IntPtr)(-1), IntPtr.Zero }) { PutWindow(mine, to, 0, 0, 0, 0, 0x13); Is(Under(), true, $"after it was put on top ({to})"); Is(Order(), "circle menu", $"the circle too ({to})"); PutWindow(person, to, 0, 0, 0, 0, 0x13); Is(Order(), "circle menu", $"the circle on top ({to})"); }
        m.Leave(); await Task.Delay(100); m.End(); text.AppendLine("ok the menu stays under the taskbar");
    }
}
