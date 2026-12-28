using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace MyApps;

/// <summary>
/// Apps in a panel that the person puts in another order: dragged to another place, or with Alt and an arrow key. The others make room, as on the home screen of a phone.
/// While an app is held, only what is seen moves; the panel gets its new order when it is let go, in place, so nothing is drawn again and the keyboard stays where it is.
/// </summary>
sealed class Shuffle
{
    /// <summary>How far past the edge of its section an app may be let go, and where a long list begins to scroll.</summary>
    const double Beside = 12, Edge = 28;
    static readonly DependencyProperty Mark = DependencyProperty.RegisterAttached("Shuffle", typeof(Shuffle), typeof(Shuffle)); static Shuffle? now;
    readonly Panel panel; readonly Action<int, int> moved; readonly Action ended; readonly Func<bool> can; readonly DispatcherTimer roll = new() { Interval = TimeSpan.FromMilliseconds(20) }, landed = new() { Interval = TimeSpan.FromMilliseconds(Motion.Lifting + 40) };
    FrameworkElement? held; Point grip, last; int from, to; List<Rect> places = []; ScrollViewer? scroll;
#if TEST
    /// <summary>Where the pointer is in a test, from the corner of the panel. The real one belongs to the person at this PC.</summary>
    internal static Point Pointer;
    static Point Where(MouseEventArgs e, Panel p) => Pointer; static bool Down(MouseEventArgs e) => true; static bool Real => Hooks.OnScreen;
#else
    static Point Where(MouseEventArgs e, Panel p) => e.GetPosition(p); static bool Down(MouseEventArgs e) => e.LeftButton == MouseButtonState.Pressed; const bool Real = true;
#endif

    /// <param name="moved">The app at the first place is at the second one now, also in the panel.</param>
    /// <param name="ended">After every drag, also one that changed nothing: what had to wait can be drawn.</param>
    public Shuffle(Panel panel, Action<int, int> moved, Action ended, Func<bool>? can = null)
    {
        this.panel = panel; this.moved = moved; this.ended = ended; this.can = can ?? (() => true); panel.SetValue(Mark, this); roll.Tick += (_, _) => Roll(); landed.Tick += (_, _) => Lift(null);
        panel.PreviewMouseLeftButtonDown += (_, e) => { if (now == this) return; held = this.can() && !Typing(e.OriginalSource) ? ChildOf(e.OriginalSource as DependencyObject) : null; grip = Where(e, panel); };
        panel.PreviewMouseMove += (_, e) => { if (held == null) return; if (!Down(e)) { Cancel(); held = null; } else To(Where(e, panel)); };
        panel.PreviewMouseLeftButtonUp += (_, e) => { if (now == this) { e.Handled = true; Drop(); } held = null; };
        panel.LostMouseCapture += (_, e) => { if (e.OriginalSource == panel) Cancel(); }; panel.Unloaded += (_, _) => Cancel(); panel.PreviewKeyDown += Keys;
    }

    /// <summary>An app of this window is held right now: nothing may be drawn again under it.</summary>
    public static bool In(Window w) => now != null && Window.GetWindow(now.panel) == w;
    /// <summary>Alt and an arrow key belong to the app here, not to the window.</summary>
    public static bool Has(object at) { for (var o = at as DependencyObject; o is Visual; o = VisualTreeHelper.GetParent(o)) if (o.GetValue(Mark) is Shuffle s) return s.can(); return false; }
    /// <summary>What is held goes back to where it was.</summary>
    public static void Stop(Window w) { if (In(w)) now!.Cancel(); }
    /// <summary>For the keys of a window: while an app is held there is only Escape, which puts it back.</summary>
    public static bool Takes(Window w, KeyEventArgs e) { if (!In(w)) return false; if (e.Key == Key.Escape) now!.Cancel(); e.Handled = true; return true; }

    static bool Typing(object source) { for (var o = source as DependencyObject; o is Visual; o = VisualTreeHelper.GetParent(o)) if (o is TextBox) return true; return false; }
    FrameworkElement? ChildOf(DependencyObject? o) { while (o is Visual && VisualTreeHelper.GetParent(o) is var up && up != panel) o = up; return o as FrameworkElement; }
    static Rect Place(UIElement e) => new((Point)VisualTreeHelper.GetOffset(e), e.RenderSize);
    static Point Middle(Rect r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);

    void To(Point p)
    {
        if (now != this) { if (Math.Abs(p.X - grip.X) <= SystemParameters.MinimumHorizontalDragDistance && Math.Abs(p.Y - grip.Y) <= SystemParameters.MinimumVerticalDragDistance || !Begin()) return; }
        last = p; Motion.Shift(held!, p - grip, now: true); var t = Inside(p) ? Nearest(Middle(places[from]) + (p - grip)) : from; if (t == to) return; to = t;
        for (var i = 0; i < places.Count; i++) if (i != from) Motion.Shift((FrameworkElement)panel.Children[i], places[i < from && i >= to ? i + 1 : i > from && i <= to ? i - 1 : i].TopLeft - places[i].TopLeft);
    }
    bool Begin()
    {
        from = to = panel.Children.IndexOf(held); if (from < 0 || now != null) { held = null; return false; } now = this; places = panel.Children.Cast<UIElement>().Select(Place).ToList();
        DependencyObject? up = panel; while (up != null && up is not ScrollViewer) up = VisualTreeHelper.GetParent(up); scroll = up as ScrollViewer;
        Lift(held); Look(true); roll.Start();
        if (Real && !Mouse.Capture(panel)) { Cancel(); return false; } return true; // the button loses the mouse to the panel, so letting go does not open the app
    }
    /// <summary>Over the others and the other section, until it stands in its place: the Tab key and a screen reader go by this order too.</summary>
    void Lift(UIElement? up) { landed.Stop(); foreach (UIElement c in panel.Children) if (c == up) Panel.SetZIndex(c, 1); else c.ClearValue(Panel.ZIndexProperty); if (up != null) Panel.SetZIndex(panel, 1); else panel.ClearValue(Panel.ZIndexProperty); }
    /// <summary>The tile stands out a little while it is held.</summary>
    void Look(bool on) { if (held is Button b) { if (on) b.Tag = "on"; else b.ClearValue(FrameworkElement.TagProperty); } }
    bool Inside(Point p)
    {
        var r = new Rect(panel.RenderSize); r.Inflate(Beside, Beside); if (!r.Contains(p)) return false; if (scroll == null) return true; var v = panel.TranslatePoint(p, scroll); return v.X >= 0 && v.Y >= 0 && v.X <= scroll.ViewportWidth && v.Y <= scroll.ViewportHeight;
    }
    /// <summary>The row first, then the place in it: beside the last app of a short row is its end, not the row above.</summary>
    int Nearest(Point p) { double Off(int i, bool row) => row ? Math.Abs(Middle(places[i]).Y - p.Y) : Math.Abs(Middle(places[i]).X - p.X); var row = places.Min(r => Math.Abs(Middle(r).Y - p.Y)); return Enumerable.Range(0, places.Count).Where(i => Off(i, true) < row + 1).OrderBy(i => Off(i, false)).First(); }
    /// <summary>More apps than there is room for: at the upper or lower edge the list goes on.</summary>
    void Roll()
    {
        if (scroll is not { ScrollableHeight: > 0 } s) return; var v = panel.TranslatePoint(last, s); if (v.X < 0 || v.X > s.ViewportWidth) return; var by = v.Y < Edge ? v.Y - Edge : Math.Max(0, v.Y - s.ViewportHeight + Edge); if (by == 0) return;
        var was = s.VerticalOffset; s.ScrollToVerticalOffset(was + Math.Max(-10, Math.Min(10, by / 3))); s.UpdateLayout(); if (s.VerticalOffset != was) To(last + new Vector(0, s.VerticalOffset - was));
    }

    void Drop() { int a = from, b = to; if (a == b) { Cancel(); return; } End(); Put(a, b, false); ended(); }
    void Cancel() { if (now != this) return; End(); foreach (FrameworkElement c in panel.Children) Motion.Shift(c, default); ended(); }
    void End() { now = null; roll.Stop(); Look(false); held = null; if (panel.IsMouseCaptured) panel.ReleaseMouseCapture(); if (Motion.On) landed.Start(); else Lift(null); }

    /// <summary>The others change places around it. It is never taken out, or it would lose the keyboard.</summary>
    void Put(int a, int b, bool see)
    {
        var l = panel.Children; var was = l.Cast<FrameworkElement>().ToDictionary(c => c, c => Place(c).TopLeft + Motion.Of(c)); var way = Math.Sign(b - a);
        for (var i = a; i != b; i += way) { var other = l[i + way]; l.RemoveAt(i + way); l.Insert(i, other); }
        panel.UpdateLayout(); if (see) { var c = (FrameworkElement)l[b]; c.BringIntoView(new Rect((Point)(-Motion.Of(c)), c.RenderSize)); } foreach (var c in was) Motion.Shift(c.Key, default, c.Value - Place(c.Key).TopLeft); moved(a, b);
    }

    void Keys(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.System || (Keyboard.Modifiers & ~ModifierKeys.Alt) != 0 || e.SystemKey is not (Key.Left or Key.Right or Key.Up or Key.Down) || now != null || !can() || Typing(e.OriginalSource)) return;
        var l = panel.Children.Cast<FrameworkElement>().ToList(); var at = l.FindIndex(c => c.IsKeyboardFocusWithin); if (at < 0) return; e.Handled = true; var first = Place(l[0]).Y; var wide = l.TakeWhile(c => Math.Abs(Place(c).Y - first) < 1).Count(); var end = l.Count - 1;
        var t = e.SystemKey switch { Key.Left => at - 1, Key.Right => at + 1, Key.Up => at - wide, _ => at + wide > end && at / wide < end / wide ? end : at + wide }; if (t < 0 || t > end) return;
        Put(at, t, true); ended();
    }
}
