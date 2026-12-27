using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace MyApps;

sealed partial class MainWindow
{
    static StackPanel Body(params UIElement?[] children) { var s = Ui.Stack(children); s.Margin = new Thickness(24, 20, 20, 24); return s; }

    string Say(StoreApp a) => store.WorkOf(a) is { } w ? Doing(a, w) : store.StatusOf(a) switch
    {
        Status.UpdateReady => $"{a.Latest.Name} is ready", Status.UpToDate => a.IsStore ? "This store, up to date" : "Installed",
        Status.NeedsNewerWindows => $"Needs Windows {Model.WindowsName(a.Latest.MinOs).TrimEnd('+')}", _ => a.IsPackage ? One(a.Category) : $"{One(a.Category)}, {Model.Size(a.Latest.Size)}",
    };
    string Doing(StoreApp a, Work w) => w.Stage == Stage.Waiting ? "Waiting" : store.InstalledOf(a) == null || w.Stage == Stage.Installing ? "Installing" : "Updating";
    static string One(string category) => category.EndsWith("s", StringComparison.Ordinal) ? category.Substring(0, category.Length - 1) : category;

    /// <summary>
    /// The one thing to do with an app now. While it is worked on that is the ring, which stops it; putting it in place can't be stopped.
    /// </summary>
    /// <param name="own">On the app's own page, where the button stands at the left.</param>
    FrameworkElement? Act(StoreApp a, double height = 40, string update = "Strong", double least = 88, double space = 22, bool own = false)
    {
        var since = changed.TryGetValue(a.Id, out var when) ? DateTime.UtcNow - when : TimeSpan.MaxValue; var size = $"{a.Id} {least}"; if (since < TimeSpan.Zero) since = TimeSpan.MaxValue;
        string Fill(string style) => style == "Strong" ? Theme.Accent : Theme.Tonal; var status = store.StatusOf(a); var other = own ? "Strong" : "Soft";
        if (store.WorkOf(a) != null)
        {
            var ring = new Ring(Fill(status == Status.NotInstalled ? other : update), wide.TryGetValue(size, out var was) ? was : least, height, own); if (since < Ring.Change.TimeSpan) ring.Become(1, since);
            // Not at once: the second click of a double click on Update would stop it.
            var stop = new Button { Content = ring }.Named($"Stop {a.Name}"); stop.SetResourceReference(StyleProperty, "Ring"); stop.Click += (_, _) => { if (!changed.TryGetValue(a.Id, out var t) || DateTime.UtcNow - t > TimeSpan.FromMilliseconds(500)) store.Cancel(a); };
            Live(a, () => { if (store.WorkOf(a) is not { } w) return; stop.IsEnabled = w.Stage != Stage.Installing; ring.Show(w.Stage == Stage.Downloading ? w.Percent / 100d : null, stop.IsEnabled); System.Windows.Automation.AutomationProperties.SetItemStatus(stop, w.Stage == Stage.Downloading ? $"{w.Percent}%" : Doing(a, w)); });
            return stop;
        }
        var (text, style, click) = status switch
        {
            Status.UpdateReady => ("Update", update, () => _ = store.Install(a)), Status.NotInstalled when a.IsPackage => ("Get", other, () => store.Get(a)), Status.NotInstalled => ("Install", other, () => _ = store.Install(a)),
            Status.UpToDate when !a.IsStore => ("Open", other, () => store.Open(a)), _ => ("", "", (Action?)null),
        };
        if (click == null) return null;
        var b = Ui.Button(text, style, click, $"{text} {a.Name}", height); b.MinWidth = least; b.Padding = new Thickness(space, 0, space, 0); b.SizeChanged += (_, e) => wide[size] = e.NewSize.Width;
        if (since >= Ring.Change.TimeSpan || !SystemParameters.ClientAreaAnimation) return b;
        // It was a ring a moment ago, and grows back.
        b.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); var back = new Ring(Fill(style), Math.Max(least, b.DesiredSize.Width), height, own) { HorizontalAlignment = own ? HorizontalAlignment.Left : HorizontalAlignment.Center };
        var both = new Grid(); both.Children.Add(b); both.Children.Add(back); b.Opacity = 0; back.Show(status == Status.UpToDate ? 1 : 0, false); back.Become(0, since, () => { both.Children.Remove(back); b.Opacity = 1; }); return both;
    }
    TextBlock State(StoreApp a, double size) { var t = Ui.Words("", size, Theme.Muted); Live(a, () => t.Text = Say(a)); return t; }

    UIElement AppsPage()
    {
        var words = search.Text.Trim(); bool Fits(StoreApp a) => (category == "All" || a.Category == category) && (words == "" || Model.Matches(a, words));
        var tabs = Ui.Row(new[] { "All", "Games", "Tools" }.Select(c => { var b = new RadioButton { Content = c, IsChecked = c == category, GroupName = "kind" }.Named(c); b.SetResourceReference(StyleProperty, "Tab"); b.Click += (_, _) => { category = c; Draw(); }; return (UIElement)b.At(0, 0, 32); }).ToArray()).At(0, -10, 0, 0);
        var pc = store.Apps!.Where(Fits).OrderBy(a => a.IsStore).ThenBy(a => store.StatusOf(a) != Status.UpdateReady).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        var phone = store.PhoneApps.Where(Fits).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList(); var s = Body(tabs);
        if (pc.Count > 0) { s.Children.Add(Ui.Heading("For this PC").At(0, 16, 0, 10)); var t = new Tiles(284, 13); foreach (var a in pc) t.Children.Add(Tile(a)); s.Children.Add(t); }
        if (phone.Count > 0) { s.Children.Add(Ui.Heading("For your phone").At(0, 24, 0, 10)); var t = new Tiles(400, 14); foreach (var a in phone) t.Children.Add(PhoneRow(a)); s.Children.Add(t); }
        if (pc.Count + phone.Count == 0) s.Children.Add(Ui.Words(words == "" ? "No apps here yet." : $"No app matches \"{words}\".", 15, Theme.Muted, wrap: true).At(0, 28));
        var news = store.Apps!.Concat(store.PhoneApps).Where(a => DateTime.UtcNow - a.Latest.Date < TimeSpan.FromDays(7)).OrderByDescending(a => a.Latest.Date).Take(5).ToList();
        if (words == "" && category == "All" && news.Count > 0) { s.Children.Add(Ui.Heading("New this week").At(0, 26, 0, 10)); s.Children.Add(Ui.Box(Lines(news.Select(News)), 0)); }
        return s;
    }
    static StackPanel Lines(IEnumerable<UIElement> rows) { var s = new StackPanel(); foreach (var r in rows) { if (s.Children.Count > 0) s.Children.Add(Ui.Rule().At(18, 0, 18)); s.Children.Add(r); } return s; }

    Border Tile(StoreApp a)
    {
        var own = new SolidColorBrush(Theme.ColorOf(a)); var banner = Ui.Picture(a.Banner, own, new CornerRadius(20, 20, 0, 0), 760); banner.SizeChanged += (_, e) => { if (e.WidthChanged) banner.Height = Math.Round(e.NewSize.Width * .45); }; banner.Height = 143;
        var name = Ui.Plain(Ui.Words(a.Name, 16, bold: true), a.Name, () => OpenApp(a)); var act = Act(a, 36, least: 80, space: 15); if (act != null) act.VerticalAlignment = VerticalAlignment.Center;
        var texts = Ui.Stack(name, State(a, 13)).At(12, 0, 8); texts.VerticalAlignment = VerticalAlignment.Center;
        var all = Ui.Stack(Cover(banner, a), Ui.Columns("auto * auto", Ui.Icon(a, 48), texts, act).At(14, 14, 14, 14)); return Ui.Box(all, 0);
    }
    /// <summary>A picture that opens the app too, for the mouse. The name beside it is the same for the keyboard.</summary>
    UIElement Cover(FrameworkElement e, StoreApp a) { e.Cursor = System.Windows.Input.Cursors.Hand; e.MouseLeftButtonUp += (_, _) => OpenApp(a); return e; }

    Border PhoneRow(StoreApp a)
    {
        var texts = Ui.Stack(Ui.Plain(Ui.Words(a.Name, 16, bold: true), a.Name, () => OpenApp(a)), Ui.Words(a.Tagline, 14, Theme.Muted).At(0, 2)).At(16, 0, 12); texts.VerticalAlignment = VerticalAlignment.Center;
        return Ui.Box(Ui.Columns("auto * auto", Cover(Ui.Icon(a, 64), a), texts, Ui.Button("Scan", "Soft", () => Scan(a), $"Scan {a.Name}", 40)), 16);
    }
    UIElement News(StoreApp a)
    {
        var name = Ui.Plain(Ui.Words($"{a.Name} {a.Latest.Name}", 15, bold: true), $"{a.Name} {a.Latest.Name}, new", () => OpenApp(a)).At(14, 0, 14); name.MinWidth = 116;
        var text = Ui.Words(a.Latest.Notes.Replace("\r", "").Replace('\n', ' '), 15, Theme.Muted); var day = Ui.Words(Model.Day(a.Latest.Date), 14, Theme.Muted).At(16); text.VerticalAlignment = day.VerticalAlignment = VerticalAlignment.Center;
        return Ui.Columns("auto auto * auto", Ui.Icon(a, 40), name, text, day).At(16, 9, 16, 9);
    }

    void Scan(StoreApp a)
    {
        var close = Ui.Button("Close", "Strong", Dismiss, "Close"); var code = Ui.Code($"{Places.Server}/app/{a.Id}", 220).At(0, 18, 0, 14);
        Ask(Ui.Stack(Middle(Ui.Heading(a.Name, 22)), code, Middle(Ui.Words("Scan with your phone", 15, Theme.Muted)), close.At(0, 20)), close);
    }
    static T Middle<T>(T e) where T : FrameworkElement { e.HorizontalAlignment = HorizontalAlignment.Center; return e; }
    void AskUninstall(StoreApp a)
    {
        var keep = Ui.Button("Keep", "Soft", Dismiss, "Keep"); var text = Ui.Words($"{a.Name} is removed from this PC. What you made with it stays.", 15, Theme.Muted, wrap: true).At(0, 8, 0, 22); text.MaxWidth = 340; text.HorizontalAlignment = HorizontalAlignment.Left;
        Ask(Ui.Stack(Ui.Heading($"Uninstall {a.Name}?", 20), text, Ui.Row(Ui.Button("Uninstall", "Strong", () => { Dismiss(); _ = store.Uninstall(a); }, "Uninstall"), keep.At(12))), keep);
    }

    UIElement AppPage(StoreApp a)
    {
        var here = store.InstalledOf(a); var r = a.Latest; var status = a.IsPhone ? Status.NotInstalled : store.StatusOf(a);
        UIElement Fact(string value, string name, bool first = false) { var s = Ui.Stack(Ui.Words(value, 15, bold: true), Ui.Words(name, 13, Theme.Muted)); return new Border { Child = s, Padding = new Thickness(first ? 0 : 22, 0, 26, 0), BorderThickness = new Thickness(first ? 0 : 1, 0, 0, 0) }.Colour(Border.BorderBrushProperty, Theme.Line); }
        var facts = Ui.Row(Fact(status == Status.UpdateReady ? $"{here!.Name} to {r.Name}" : a.IsPackage && here != null ? here.Name : r.Name, "Version", true), a.IsPackage ? null : Fact(Model.Size(r.Size), "Size"), Fact(a.IsPhone ? Model.AndroidName(r.MinOs) : Model.WindowsName(r.MinOs), a.IsPhone ? "Android" : "Windows")).At(0, 12);
        var tag = Ui.Words(a.Tagline, 16, Theme.Accent, true).At(0, 2); var who = Ui.Columns("auto *", Ui.Icon(a, 112), Ui.Stack(Ui.Heading(a.Name, 34), tag, facts).At(24)); 
        WrapPanel buttons = new() { Margin = new Thickness(0, 16, 0, 0) }; void Add(FrameworkElement? b) { if (b != null) buttons.Children.Add(b.At(0, 4, 13, 0)); }
        if (a.IsPhone) Add(Ui.Button("Scan", "Strong", () => Scan(a), $"Scan {a.Name}"));
        else if (store.WorkOf(a) != null)
        {
            Add(Act(a, least: 136, own: true)); var t = Ui.Words("", 15, Theme.Muted); t.VerticalAlignment = VerticalAlignment.Center; buttons.Children.Add(t);
            Live(a, () => { if (store.WorkOf(a) is { } w) t.Text = w.Stage == Stage.Downloading ? $"{w.Percent}% of {Model.Size(r.Size)}" : Doing(a, w); });
            if (changed.TryGetValue(a.Id, out var when) && DateTime.UtcNow - when < Ring.Change.TimeSpan && SystemParameters.ClientAreaAnimation) { t.Opacity = 0; t.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(1, TimeSpan.FromMilliseconds(150)) { BeginTime = TimeSpan.FromMilliseconds(250) }); }
        }
        else
        {
            var act = Act(a, least: 136, own: true); Add(act);
            if (here != null && !a.IsStore) { if (status == Status.UpdateReady) Add(Ui.Button("Open", "Outline", () => store.Open(a), $"Open {a.Name}")); if (!a.IsPackage) Add(Ui.Button("Uninstall", "Outline", () => AskUninstall(a), $"Uninstall {a.Name}")); }
            if (act == null) { var t = State(a, 15); t.VerticalAlignment = VerticalAlignment.Center; buttons.Children.Add(t); }
        }
        var back = Ui.Row(Ui.Line("back", 2.4), Ui.Words("Apps", 15, bold: true).At(10)); var header = new Border { Padding = new Thickness(30, 14, 24, 20) }; Theme.Own(header.Resources, Theme.ColorOf(a));
        var backButton = Ui.Plain(back, "Back to Apps", Back); backButton.HorizontalAlignment = HorizontalAlignment.Left; backButton.Colour(ForegroundProperty, Theme.Text);
        header.Colour(Border.BackgroundProperty, Theme.Header).Child = Ui.Stack(backButton.At(0, 0, 0, 14), who, buttons);

        var news = Ui.Stack(Ui.Heading("What's new", 18), Ui.Words($"Version {r.Name}, {Model.Day(r.Date)}", 13, Theme.Muted).At(0, 2, 0, 10), Ui.Words(r.Notes, 15, wrap: true));
        if (a.Releases.Count > 1)
        {
            var old = Ui.Stack(a.Releases.Skip(1).Select(o => { var day = Ui.Words(Model.Day(o.Date), 14, Theme.Muted); return (UIElement)Ui.Stack(Ui.Columns("* auto", Ui.Words(o.Name, 14, bold: true), day), Ui.Words(o.Notes, 14, Theme.Muted, wrap: true)).At(0, 10); }).ToArray()); old.Visibility = Visibility.Collapsed;
            news.Children.Add(Ui.Rule().At(0, 16, 0, 14)); var more = Ui.Link("Older versions", () => old.Visibility = old.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible).Named("Older versions"); more.HorizontalAlignment = HorizontalAlignment.Left; news.Children.Add(more); news.Children.Add(old);
        }
        var chip = new Border { CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Padding = new Thickness(14, 4, 14, 5), HorizontalAlignment = HorizontalAlignment.Left, Child = Ui.Words(One(a.Category), 13, Theme.Muted, true) }.Colour(Border.BorderBrushProperty, Theme.Line).At(0, 16);
        var about = Ui.Box(Ui.Stack(Ui.Heading("About this app", 18), Ui.Words(a.Description, 15, wrap: true).At(0, 10), chip), 22); var whatsNew = Ui.Box(news, 22);
        FrameworkElement lower;
        if (a.Screenshots.Count == 0) { var t = new Tiles(340, 14); t.Children.Add(whatsNew); t.Children.Add(about); lower = t; }
        else
        {
            var shots = Ui.Row(a.Screenshots.Select((p, i) => (UIElement)new Border { Child = Ui.Shot(p, $"{a.Name}, screenshot {i + 1}", 396), Margin = new Thickness(i == 0 ? 0 : 14, 0, 0, 0) }).ToArray());
            var strip = new ScrollViewer { Content = shots, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, FocusVisualStyle = null }.Named("Screenshots");
            strip.PreviewMouseWheel += (_, e) => { e.Handled = true; scroll?.ScrollToVerticalOffset(scroll.VerticalOffset - e.Delta); };
            lower = new Beside(352, 14, 860); ((Beside)lower).Children.Add(strip); ((Beside)lower).Children.Add(whatsNew); ((Beside)lower).Children.Add(about);
        }
        return Ui.Stack(header, lower.At(24, 24, 20, 24));
    }

    UIElement UpdatesPage()
    {
        var ready = store.Updates; var busy = store.Apps!.Where(a => store.WorkOf(a) != null && !ready.Contains(a)).ToList(); var waiting = ready.Where(a => store.WorkOf(a) == null).ToList();
        var working = store.Apps!.Where(a => store.WorkOf(a) != null).ToList(); var sum = working.Count > 0 ? $"Updating {working.Count} app{(working.Count == 1 ? "" : "s")}, {Model.Size(working.Sum(a => a.Latest.Size))}" : ready.Count == 0 ? "Everything is up to date" : $"{ready.Count} update{(ready.Count == 1 ? "" : "s")} ready, {Model.Size(ready.Sum(a => a.Latest.Size))}";
        var all = waiting.Count > 0 ? Ui.Button("Update all", "Strong", () => _ = store.InstallAll(waiting), "Update all") : null; if (all != null) { all.VerticalAlignment = VerticalAlignment.Center; all.MinWidth = 128; }
        var s = Body(Ui.Columns("* auto", Ui.Stack(Ui.Heading("Updates", 28), Ui.Words(sum, 15, Theme.Muted)), all));
        if (ready.Count + busy.Count > 0) s.Children.Add(Ui.Box(Lines(ready.Concat(busy).Select(Wanted)), 0).At(0, 18));
        var done = store.Apps!.Where(a => store.StatusOf(a) == Status.UpToDate && store.WorkOf(a) == null).OrderBy(a => a.IsStore).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        if (done.Count > 0) { s.Children.Add(Ui.Heading("Up to date").At(0, 26, 0, 10)); s.Children.Add(Ui.Box(Lines(done.Select(a => AppRow(a, Ui.Words($"Version {store.InstalledOf(a)!.Name}" + (a.IsPackage ? "" : $", {Model.Size(store.InstalledOf(a)!.Size)}"), 14, Theme.Muted), null, Act(a)))), 0)); }
        var check = store.Loading ? (UIElement)Ui.Words("Checking", 14, Theme.Muted) : Ui.Link("Check now", () => _ = store.Refresh()).Named("Check now"); s.Children.Add(Ui.Columns("* auto", Ui.Words(store.Offline ? "Can't reach the store. " + Checked() : Checked(), 14, Theme.Muted), check).At(0, 20)); return s;
    }
    string Checked()
    {
        var t = store.Settings.CheckedAt.ToLocalTime(); if (store.Settings.CheckedAt == default) return "Not checked yet";
        var days = (DateTime.Now.Date - t.Date).Days; return $"Last checked {(days == 0 ? "today" : days == 1 ? "yesterday" : Model.Day(store.Settings.CheckedAt))}, {t.ToString("H:mm", CultureInfo.InvariantCulture)}";
    }
    UIElement AppRow(StoreApp a, UIElement second, UIElement? third, FrameworkElement? act)
    {
        var name = Ui.Plain(Ui.Words(a.Name, 17, bold: true), a.Name, () => OpenApp(a)); var texts = Ui.Stack(name, second, third).At(20, 0, 20); texts.VerticalAlignment = VerticalAlignment.Center; if (act != null) act.VerticalAlignment = VerticalAlignment.Center;
        return Ui.Columns("auto * auto", Cover(Ui.Icon(a, 64), a), texts, act).At(18, 16, 16, 16);
    }
    UIElement Wanted(StoreApp a)
    {
        // The same row before and during the update, so nothing moves.
        var from = store.InstalledOf(a) is { } i ? $"{i.Name} to {a.Latest.Name}" : Model.Size(a.Latest.Size); var second = Ui.Words("", 14, Theme.Muted);
        Live(a, () => second.Text = store.WorkOf(a)?.Stage switch { Stage.Waiting => from + ", waiting", Stage.Installing => "Installing", _ => from });
        return AppRow(a, second, Ui.Words(a.Latest.Notes, 15, wrap: true).At(0, 4), Act(a, 40, "Soft"));
    }

    UIElement SettingsPage()
    {
        var v = store.Settings;
        ToggleButton Choice(string title, string text, bool on, Action<bool> set)
        {
            var b = new ToggleButton { IsChecked = on, Height = 76, Margin = new Thickness(22, 0, 22, 0), Content = Ui.Stack(Ui.Words(title, 16, bold: true), Ui.Words(text, 14, Theme.Muted)) }.Named(title); System.Windows.Automation.AutomationProperties.SetHelpText(b, text); b.SetResourceReference(StyleProperty, "Switch");
            b.Checked += (_, _) => { set(true); v.Save(); }; b.Unchecked += (_, _) => { set(false); v.Save(); }; return b; // also when a screen reader does it, which is no click
        }
        var choices = Ui.Box(Lines([Choice("Update apps by themselves", "They update when you are not using them", v.AutoUpdate, x => v.AutoUpdate = x), Choice("Start with Windows", "Looks for updates once a day", v.StartWithWindows, x => { v.StartWithWindows = x; v.ApplyStartup(); }), Choice("Tell me about updates", "A small message, once for each version", v.Tell, x => v.Tell = x), AiRow()]), 0);
        Button? copy = null; copy = Ui.Button("Copy link", "Soft", () => { try { Clipboard.SetText(Places.ShareLink); copy!.Content = "Copied"; } catch (COMException e) { Log.Write(e); Say("The link was not copied. Try again."); } }, "Copy link"); copy.HorizontalAlignment = HorizontalAlignment.Left; copy.MinWidth = 120;
        var texts = Ui.Stack(Ui.Words(Places.ShareLink.Replace("https://", ""), 22, bold: true), Ui.Words("Scan the code, or type this in any browser.", 15, Theme.Muted, wrap: true).At(0, 2, 0, 14), copy).At(26); texts.VerticalAlignment = VerticalAlignment.Center;
        var version = FileVersionInfo.GetVersionInfo(System.Reflection.Assembly.GetExecutingAssembly().Location);
        return Body(Ui.Heading("Settings", 28), choices.At(0, 14), Ui.Heading("On another device").At(0, 26, 0, 10), Ui.Box(Ui.Columns("auto *", Ui.Code(Places.ShareLink, 160), texts), 20), Ui.Words("My Apps " + Model.NameOf(version.FileMajorPart, version.FileMinorPart, version.FileBuildPart), 14, Theme.Muted).At(0, 22));
    }

    UIElement OfflinePage()
    {
        var art = Ui.Art(Theme.IsDark ? "tower-dark" : "tower-light", 250); var again = Ui.Button("Try again", "Strong", () => _ = store.Refresh(), "Try again", 44); again.MinWidth = 140;
        return Body(Middle(art).At(0, 40, 0, 4), Middle(Ui.Heading("Can't reach the store", 24)), Middle(Ui.Words("Check your connection, then try again.", 15, Theme.Muted, wrap: true)).At(0, 4, 0, 18), Middle(again));
    }
    UIElement WaitingPage()
    {
        var t = new Tiles(284, 13); for (var i = 0; i < 3; i++) t.Children.Add(Ui.Waiting(219)); var p = new Tiles(400, 14); for (var i = 0; i < 2; i++) p.Children.Add(Ui.Waiting(96));
        return Body(Ui.Waiting(26, 180), t.At(0, 32), Ui.Waiting(24, 160).At(0, 26, 0, 12), p, Ui.Waiting(130).At(0, 26)).Named("Loading");
    }
}
