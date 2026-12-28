using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace MyApps;

/// <summary>A long list. Only the rows that can be seen are there, so it opens and scrolls the same with ten apps and with a thousand.</summary>
sealed class LongList : ScrollViewer
{
    const int Spare = 4; double[] tops = [0];
    readonly Canvas rows = new() { Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Left }; readonly Dictionary<int, FrameworkElement> shown = []; int count; Func<int, FrameworkElement> make = _ => new FrameworkElement();
    /// <summary>The keyboard wants to go up from the first row.</summary>
    public event Action? Above;

    public LongList(double width)
    {
        rows.Width = width; Content = rows; Focusable = false; VerticalScrollBarVisibility = ScrollBarVisibility.Auto; HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled; KeyboardNavigation.SetTabNavigation(rows, KeyboardNavigationMode.Once); ScrollChanged += (_, _) => Fill(); PreviewKeyDown += Keys;
    }
    internal int Made => shown.Count;

    public void Set(int count, Func<int, double> high, Func<int, FrameworkElement> make, bool top)
    {
        var name = IsKeyboardFocusWithin && Keyboard.FocusedElement is DependencyObject f ? AutomationProperties.GetName(f) : null; shown.Clear(); rows.Children.Clear(); this.count = count; this.make = make; tops = new double[count + 1]; for (var i = 0; i < count; i++) tops[i + 1] = tops[i] + high(i); rows.Height = tops[count]; if (top) ScrollToTop(); Fill();
        if (name != null) shown.Values.FirstOrDefault(r => AutomationProperties.GetName(r) == name)?.Focus();
    }

    /// <summary>The row at this height.</summary>
    int Row(double y) { var i = Array.BinarySearch(tops, y); return Math.Max(0, Math.Min(count - 1, i < 0 ? ~i - 1 : i)); }
    void Fill()
    {
        var view = ViewportHeight > 0 ? ViewportHeight : 640; int first = Math.Max(0, Row(VerticalOffset) - Spare), last = Math.Min(count - 1, Row(VerticalOffset + view) + Spare);
        foreach (var i in shown.Keys.Where(i => (i < first || i > last) && !shown[i].IsKeyboardFocusWithin).ToList()) { rows.Children.Remove(shown[i]); shown.Remove(i); } // the row with the keyboard stays, or the keys would go nowhere
        for (var i = first; i <= last; i++) if (!shown.ContainsKey(i)) Add(i);
    }
    void Add(int i) { var r = make(i); r.Height = tops[i + 1] - tops[i]; r.Width = rows.Width; Canvas.SetTop(r, tops[i]); AutomationProperties.SetPositionInSet(r, i + 1); AutomationProperties.SetSizeOfSet(r, count); shown[i] = r; rows.Children.Add(r); }

    /// <summary>Brings a row into view, at the top or just far enough.</summary>
    public void To(int i, bool top, bool focus)
    {
        if (count == 0) return; i = Math.Max(0, Math.Min(count - 1, i)); double y = tops[i], end = tops[i + 1]; if (top) ScrollToVerticalOffset(y); else if (y < VerticalOffset) ScrollToVerticalOffset(y); else if (end > VerticalOffset + ViewportHeight) ScrollToVerticalOffset(end - ViewportHeight);
        UpdateLayout(); if (!shown.ContainsKey(i)) Add(i); if (focus) { UpdateLayout(); shown[i].Focus(); }
    }

    void Keys(object sender, KeyEventArgs e)
    {
        var at = shown.Where(r => r.Value.IsKeyboardFocusWithin).Select(r => r.Key).DefaultIfEmpty(-1).First(); if (at < 0) return; int Page(int way) { var t = Row(tops[at] + way * (ViewportHeight - 40)); return t == at ? at + way : t; }
        int? to = e.Key switch { Key.Down => at + 1, Key.Up => at - 1, Key.PageDown => Page(1), Key.PageUp => Math.Max(0, Page(-1)), Key.Home => 0, Key.End => count - 1, _ => null }; if (to is not { } t) return; e.Handled = true; if (t < 0) Above?.Invoke(); else To(t, false, true);
    }

    /// <summary>The letter a name stands under; "#" for digits and signs.</summary>
    public static string Letter(string name)
    {
        var c = name.Trim().Normalize(NormalizationForm.FormD).FirstOrDefault(); return char.IsLetter(c) ? char.ToUpper(c, CultureInfo.CurrentCulture).ToString() : "#";
    }
}
