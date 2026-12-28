using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MyApps;

/// <summary>The details of one app, at the right of the page. In a narrow window they take the place of the page.</summary>
sealed partial class MainWindow
{
    string? paneOf; ScrollViewer? paneScroll;
    void Fit()
    {
        var open = pane.Child != null; var narrow = work.ActualWidth < 700; pane.Visibility = open ? Visibility.Visible : Visibility.Collapsed; page.Visibility = open && narrow ? Visibility.Collapsed : Visibility.Visible;
        Grid.SetColumn(pane, narrow ? 0 : 1); Grid.SetColumnSpan(pane, narrow ? 2 : 1); pane.Width = narrow ? double.NaN : Details; pane.BorderThickness = new Thickness(narrow ? 0 : 1, 0, 0, 0);
    }

    void DrawDetails()
    {
        var a = Current(); var e = Here(); if (a == null && e == null) { openApp = paneOf = null; pane.Child = null; Fit(); return; }
        var offset = paneOf == openApp ? paneScroll?.VerticalOffset ?? 0 : 0; paneOf = openApp; a ??= e!.Own;
        paneScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Content = a != null ? DetailsOf(a, e) : DetailsOf(e!) }; paneScroll.SetResourceReference(StyleProperty, "Over"); pane.Child = paneScroll; Fit();
        if (offset > 0) { paneScroll.UpdateLayout(); paneScroll.ScrollToVerticalOffset(offset); }
    }

    FrameworkElement NameRow(string name, string text)
    {
        var x = new Button { Content = Ui.Line("close", 1.4), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8, 3, -8, 0) }.Named("Close details"); x.SetResourceReference(StyleProperty, "Dots"); x.Click += (_, _) => CloseDetails(); var h = Ui.Heading(name, 24); h.TextWrapping = TextWrapping.Wrap; h.TextTrimming = TextTrimming.None;
        return Ui.Columns("* auto", Ui.Stack(h, Ui.Words(text, 14, Theme.Muted, wrap: true).At(0, 2)), x).At(0, 14, 0, 14);
    }
    static StackPanel Facts(params (string Name, string? Value)[] facts)
    {
        var s = new StackPanel(); foreach (var (name, value) in facts) if (!string.IsNullOrEmpty(value)) { var v = Ui.Words(value!, 14).At(16); v.HorizontalAlignment = HorizontalAlignment.Right; var row = Ui.Columns("auto *", Ui.Words(name, 14, Theme.Muted), v); row.Height = 35; ((FrameworkElement)row.Children[0]).VerticalAlignment = v.VerticalAlignment = VerticalAlignment.Center; s.Children.Add(row); s.Children.Add(Ui.Rule()); }
        return s;
    }
    /// <summary>Two in a row; the last one takes a whole row when it would stand alone.</summary>
    static StackPanel Buttons(params FrameworkElement?[] all) { var l = all.Where(b => b != null).Select(b => b!).ToList(); var alone = l.Count > 2 && l.Count % 2 == 1; var t = new Tiles(140, 12, 10); foreach (var b in alone ? l.Take(l.Count - 1) : l) t.Children.Add(b); return Ui.Stack(t, alone ? l.Last().At(0, 10) : null); }
    Button HideButton(Entry e) => Ui.Button("Hide", "Soft", () => Hide(e), $"Hide {e.Name}", 38);
    void Hide(Entry e) { if (place == Place.Home) openApp = null; apps.Hide(e); Say($"{e.Name} is hidden. Settings can show it again.", () => apps.Unhide(e)); }
    Button PinButton(Entry e) { var on = apps.IsPinned(e); return Ui.Button(on ? "Unpin" : "Pin", "Soft", () => apps.Pin(e, !on), on ? $"Unpin {e.Name}" : $"Pin {e.Name}", 38); }

    /// <summary>An app that did not come from the store.</summary>
    UIElement DetailsOf(Entry e)
    {
        var h = e.Here!; var picture = new Border { Height = 176, CornerRadius = new CornerRadius(8), Child = Middle(Ui.Icon(h, 96)) }.Colour(Border.BackgroundProperty, Theme.Selected);
        var buttons = Buttons(Ui.Button("Open", "Strong", () => apps.Open(e), $"Open {e.Name}", 38), PinButton(e), HideButton(e), h.Listed ? Ui.Button("Uninstall", "Red", () => apps.Remove(e), $"Uninstall {e.Name}", 38) : null);
        return Ui.Stack(picture, NameRow(e.Name, h.Maker != "" ? h.Maker : h.Group), buttons, Facts(("Group", h.Group), ("Version", h.Version), ("Size", h.Size > 0 ? Model.Size(h.Size) : null)).At(0, 14)).At(24, 24, 23, 24);
    }

    UIElement DetailsOf(StoreApp a, Entry? e)
    {
        var here = a.IsPhone ? null : store.InstalledOf(a); var r = a.Latest; var status = a.IsPhone ? Status.NotInstalled : store.StatusOf(a); var busy = !a.IsPhone && store.WorkOf(a) != null;
        var picture = Ui.Picture(a.Banner, new SolidColorBrush(Theme.ColorOf(a)), new CornerRadius(8), 760); picture.Height = 176; var s = Ui.Stack(picture, NameRow(a.Name, a.Tagline)).At(24, 24, 23, 24);
        if (a.IsPhone)
        {
            var code = Middle(Ui.Code($"{Places.Server}/app/{a.Id}", 190)); s.Children.Add(Ui.Box(Ui.Stack(code, Middle(Ui.Words("Scan with your phone", 15.5, bold: true)).At(0, 14, 0, 4), Middle(Ui.Words("It opens the store,\nwhere you install it.", 13.5, Theme.Muted)))));
            ((TextBlock)((StackPanel)((Border)s.Children[2]).Child).Children[2]).TextAlignment = TextAlignment.Center;
        }
        else if (busy)
        {
            var ring = Act(a, 38, own: true, least: 150); var t = Ui.Words("", 14, Theme.Muted); t.VerticalAlignment = VerticalAlignment.Center; s.Children.Add(Ui.Columns("auto *", ring, t.At(14)));
            Live(a, () => { if (store.WorkOf(a) is { } w) t.Text = w.Stage == Stage.Downloading ? $"{w.Percent}% of {Model.Size(r.Size)}" : Doing(a, w); });
        }
        else
        {
            var update = status == Status.UpdateReady; var act = update && here != null && !a.IsStore ? Act(a, 38, "Soft", 150) : Act(a, 38, least: 150, own: true); var open = update && !a.IsStore ? Ui.Button("Open", "Strong", () => { if (e != null) apps.Open(e); else store.Open(a); }, $"Open {a.Name}", 38) : null;
            var shown = e != null && !apps.IsHidden(e); var remove = here == null || a.IsStore ? null : !a.IsPackage ? Ui.Button("Uninstall", "Red", () => AskUninstall(a), $"Uninstall {a.Name}", 38) : e?.Here is { Listed: true } ? Ui.Button("Uninstall", "Red", () => apps.Remove(e), $"Uninstall {a.Name}", 38) : null;
            if (open != null || act != null || remove != null) s.Children.Add(Buttons(open, act, shown && !store.Settings.MenuMine ? PinButton(e!) : null, shown ? HideButton(e!) : null, remove)); else s.Children.Add(State(a, 14));
        }
        var both = (store.Apps ?? []).Any(x => x.Id == a.Id) && store.PhoneApps.Any(x => x.Id == a.Id);
        s.Children.Add(Facts(("Group", One(a.Category)), ("Version", status == Status.UpdateReady ? $"{here!.Name} to {r.Name}" : a.IsPackage && here != null ? here.Name : r.Name), ("Size", a.IsPackage ? null : Model.Size(r.Size)), ("Works on", both ? "PC, phone" : a.IsPhone ? "Phone" : "PC"), (a.IsPhone ? "Android" : "Windows", a.IsPhone ? Model.AndroidName(r.MinOs) : Model.WindowsName(r.MinOs))).At(0, 14));

        s.Children.Add(Ui.Heading(status == Status.UpdateReady ? $"New in {r.Name}" : "What's new", 14.5).At(0, 24, 0, 4)); s.Children.Add(Ui.Words(r.Notes, 14, Theme.Muted, wrap: true)); s.Children.Add(Ui.Words(Model.Day(r.Date), 13, Theme.Muted).At(0, 4));
        if (a.Releases.Count > 1)
        {
            var old = Ui.Stack(a.Releases.Skip(1).Select(o => (UIElement)Ui.Stack(Ui.Columns("* auto", Ui.Words(o.Name, 14, bold: true), Ui.Words(Model.Day(o.Date), 13, Theme.Muted)), Ui.Words(o.Notes, 14, Theme.Muted, wrap: true)).At(0, 10)).ToArray()); old.Visibility = older == a.Id ? Visibility.Visible : Visibility.Collapsed;
            var b = Ui.Link("Older versions", () => { var show = old.Visibility != Visibility.Visible; older = show ? a.Id : null; old.Visibility = show ? Visibility.Visible : Visibility.Collapsed; }).Named("Older versions").At(0, 12); b.HorizontalAlignment = HorizontalAlignment.Left; s.Children.Add(b); s.Children.Add(old);
        }
        s.Children.Add(Ui.Heading("About", 14.5).At(0, 24, 0, 4)); s.Children.Add(Ui.Words(a.Description, 14, Theme.Muted, wrap: true));
        if (a.Screenshots.Count > 0)
        {
            var strip = new ScrollViewer { Content = Ui.Row(a.Screenshots.Select((p, i) => (UIElement)Ui.Shot(p, $"{a.Name}, screenshot {i + 1}", a.IsPhone ? 300 : 190).At(i == 0 ? 0 : 10)).ToArray()), HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, FocusVisualStyle = null }.Named("Screenshots").At(0, 20);
            strip.PreviewMouseWheel += (_, w) => { w.Handled = true; paneScroll?.ScrollToVerticalOffset(paneScroll.VerticalOffset - w.Delta); }; s.Children.Add(strip);
        }
        return s;
    }
    string? older;

    void Browse(string page)
    {
#if TEST
        System.IO.File.AppendAllText(System.IO.Path.Combine(Environment.GetEnvironmentVariable("MYAPPS_TEST_ROOT")!, "shown.txt"), page + "\n");
#else
        try { using (Process.Start(new ProcessStartInfo(page) { UseShellExecute = true })) { } } catch (System.ComponentModel.Win32Exception e) { Log.Write(e); Say("The page did not open."); }
#endif
    }
    void ScanStore()
    {
        var close = Ui.Button("Close", "Strong", Dismiss, "Close"); Ask(Ui.Stack(Middle(Ui.Heading("My Apps on your phone", 20)), Ui.Code(Places.ShareLink, 220).At(0, 18, 0, 14), Middle(Ui.Words("Scan with your phone", 15, Theme.Muted)), close.At(0, 20)), close);
    }
}
