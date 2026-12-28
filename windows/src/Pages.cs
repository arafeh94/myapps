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
    static StackPanel Body(params UIElement?[] children) { var s = Ui.Stack(children); s.Margin = inside; return s; }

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
    FrameworkElement? Act(StoreApp a, double height = 36, string update = "Strong", double least = 88, double space = 18, bool own = false)
    {
        var since = changed.TryGetValue(a.Id, out var when) ? DateTime.UtcNow - when : TimeSpan.MaxValue; var size = $"{a.Id} {least}"; if (since < TimeSpan.Zero) since = TimeSpan.MaxValue;
        string Fill(string style) => style == "Strong" ? Theme.Accent : Theme.Soft; var status = store.StatusOf(a); var other = own ? "Strong" : "Soft";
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

    /// <summary>What the store has. An app for both is there once, as the one for this PC. The store itself is no app to look for; its update is on the page Updates.</summary>
    List<StoreApp> Offered() => (store.Apps ?? []).Where(a => !a.IsStore).Concat(store.PhoneApps.Where(p => store.Apps?.All(a => a.Id != p.Id) != false)).OrderBy(a => a.IsPhone || store.StatusOf(a) != Status.UpdateReady).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    int turn;
    UIElement StorePage()
    {
        var all = Offered(); var s = new StackPanel { Margin = inside }; grow = growArt = null; cards = null; var side = Ui.Row(Ui.Words(Many(all.Count), 13.5, Theme.Muted), Ui.Button("Get on phone", "Outline", ScanStore, "Get on phone", 34).At(18), Ui.Button("Store page", "Outline", () => Browse(Places.ShareLink), "Store page", 34).At(10)); ((TextBlock)side.Children[0]).VerticalAlignment = VerticalAlignment.Center;
        var news = all.OrderByDescending(a => a.Latest.Date).Take(4).ToList(); if (news.Count > 0) { if (turn >= news.Count) turn = 0; s.Children.Add(Hero(news)); }
        var h = Ui.Heading("All apps", 18); h.VerticalAlignment = VerticalAlignment.Center; s.Children.Add(Ui.Columns("* auto", h, side).At(4, news.Count > 0 ? 24 : 6, 0, 14)); if (all.Count == 0) { s.Children.Add(Ui.Words("No apps here yet.", 15, Theme.Muted, wrap: true).At(4, 8)); return s; }
        var t = new Tiles(200, 14); foreach (var a in all) t.Children.Add(Tile(a)); cards = t; s.Children.Add(t); return s;
    }
    /// <summary>The newest apps, one at a time. It stays until the person chooses another one.</summary>
    FrameworkElement Hero(List<StoreApp> news)
    {
        var a = news[turn]; var ground = new Border { CornerRadius = new CornerRadius(18), Height = 276 }; var art = Ui.Art(a, AlignmentX.Center, c => { ground.Background = new SolidColorBrush(c); Theme.Own(ground.Resources, c); }).At(0, 14, 20, 14); art.HorizontalAlignment = HorizontalAlignment.Right; art.Width = 440; art.Cursor = System.Windows.Input.Cursors.Hand; art.IsHitTestVisible = true;
        var name = Ui.Plain(Ui.Heading(a.Name, 42), a.Name, () => OpenApp(a, art)).Colour(ForegroundProperty, Theme.Text); name.HorizontalAlignment = HorizontalAlignment.Left; art.MouseLeftButtonUp += (_, _) => OpenApp(a, art); FrameworkElement act; if (a.IsPhone) { act = Ui.Button("Get", "Strong", () => OpenApp(a, art), $"Get {a.Name}", 44); act.MinWidth = 120; } else act = Act(a, 44, least: 120, own: true) ?? State(a, 15);
        act.HorizontalAlignment = HorizontalAlignment.Left; var texts = Ui.Stack(Ui.Words(a.Releases.Count == 1 ? "New in the store" : $"New in {a.Latest.Name}", 14, bold: true), name.At(0, 6, 0, 0), Ui.Words(a.Tagline, 17).At(0, 2, 0, 24), act); texts.VerticalAlignment = VerticalAlignment.Center;
        var dots = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 4) };
        for (var i = 0; news.Count > 1 && i < news.Count; i++) { var n = i; var d = new RadioButton { IsChecked = i == turn, GroupName = "news" }.Named("Show " + news[i].Name); d.SetResourceReference(StyleProperty, "Dot"); d.Click += (_, _) => { if (turn == n) return; turn = n; Draw(); if (scroll?.Content is StackPanel { Children.Count: > 0 } p) Motion.Rise((FrameworkElement)p.Children[0], 0, Motion.Growing); }; dots.Children.Add(d); }
        var g = new Grid { Children = { art, texts, dots } }; ground.Child = g; ground.SizeChanged += (_, e) => { var room = e.NewSize.Width >= 720; art.Visibility = room ? Visibility.Visible : Visibility.Collapsed; texts.Margin = new Thickness(38, 0, room ? 470 : 24, 14); }; return ground;
    }
    static StackPanel Lines(IEnumerable<UIElement> rows, double left = 18) { var s = new StackPanel(); foreach (var r in rows) { if (s.Children.Count > 0) s.Children.Add(Ui.Rule().At(left, 0, left == 18 ? 18 : 0)); s.Children.Add(r); } return s; }

    FrameworkElement Tile(StoreApp a)
    {
        var cover = new Border { CornerRadius = new CornerRadius(12), Height = 150 }; cover.Child = Ui.Art(a, AlignmentX.Center, c => cover.Background = new SolidColorBrush(c)).At(0, 10, 0, 10); var ready = !a.IsPhone && store.StatusOf(a) == Status.UpdateReady;
        var name = Ui.Plain(Ui.Words(a.Name, 15, bold: true), a.Name, () => OpenApp(a, cover)); name.Colour(ForegroundProperty, Theme.Text); var state = a.IsPhone ? Ui.Words("For your phone", 12.5, Theme.Muted) : State(a, 12.5); if (ready) state.Colour(TextBlock.ForegroundProperty, Theme.Accent); var texts = Ui.Stack(name, state.At(0, 1)).At(12); texts.VerticalAlignment = VerticalAlignment.Center;
        var act = a.IsPhone ? Ui.Button("Get", "Soft", () => OpenApp(a, cover), $"Get {a.Name}", 42) : Act(a, 42, least: 120); if (act is Button b && act.Style != (Style)FindResource("Ring")) b.HorizontalAlignment = HorizontalAlignment.Stretch;
        var icon = Ui.Icon(a, 48); foreach (var p in new FrameworkElement[] { cover, icon }) { p.Cursor = System.Windows.Input.Cursors.Hand; p.MouseLeftButtonUp += (_, _) => OpenApp(a, cover); }
        return Motion.Lift(Ui.Box(Ui.Stack(cover, Ui.Columns("auto *", icon, texts).At(10, 18, 6, 0), new Grid { Height = 42, Children = { act ?? new Grid() } }.At(10, 30, 10, 16)), 8));
    }
    /// <summary>A picture that opens the app too, for the mouse. The name beside it is the same for the keyboard.</summary>
    UIElement Cover(FrameworkElement e, StoreApp a) { e.Cursor = System.Windows.Input.Cursors.Hand; e.MouseLeftButtonUp += (_, _) => OpenApp(a); return e; }

    static T Middle<T>(T e) where T : FrameworkElement { e.HorizontalAlignment = HorizontalAlignment.Center; return e; }
    internal void AskUninstall(StoreApp a)
    {
        var keep = Ui.Button("Keep", "Soft", Dismiss, "Keep"); var text = Ui.Words($"{a.Name} is removed from this PC. What you made with it stays.", 15, Theme.Muted, wrap: true).At(0, 8, 0, 22); text.MaxWidth = 340; text.HorizontalAlignment = HorizontalAlignment.Left;
        Ask(Ui.Stack(Ui.Heading($"Uninstall {a.Name}?", 20), text, Ui.Row(Ui.Button("Uninstall", "Strong", () => { Dismiss(); _ = store.Uninstall(a); }, "Uninstall"), keep.At(12))), keep);
    }

    UIElement UpdatesPage()
    {
        var ready = store.Updates; var busy = store.Apps!.Where(a => store.WorkOf(a) != null && !ready.Contains(a)).ToList(); var wanted = ready.Concat(busy).ToList(); var s = Body();
        if (wanted.Count > 0) { s.Children.Add(Ui.Heading("Ready", 18).At(4, 0, 0, 12)); foreach (var a in wanted) s.Children.Add(Wanted(a)); } else s.Children.Add(Ui.Words("Everything is up to date.", 15, Theme.Muted).At(4, 6, 0, 6));
        var done = store.Apps!.Where(a => store.StatusOf(a) == Status.UpToDate && store.WorkOf(a) == null).OrderBy(a => a.IsStore).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        if (done.Count > 0) { s.Children.Add(Ui.Heading("Up to date", 18).At(4, 20, 0, 12)); s.Children.Add(Ui.Box(Lines(done.Select(a => Row(a, 40, null, Ui.Words($"Version {store.InstalledOf(a)!.Name}" + (a.IsPackage ? "" : $", {Model.Size(store.InstalledOf(a)!.Size)}"), 14, Theme.Muted), null).At(18, 12, 18, 12)), 84), 0)); }
        s.Children.Add(Ui.Box(Choice("Update apps by themselves", "They update when you are not using them", store.Settings.AutoUpdate, x => store.Settings.AutoUpdate = x), 0).At(0, 24)); return s;
    }
    string Checked()
    {
        var t = store.Settings.CheckedAt.ToLocalTime(); if (store.Settings.CheckedAt == default) return "Not checked yet";
        var days = (DateTime.Now.Date - t.Date).Days; return $"Last checked {(days == 0 ? "today" : days == 1 ? "yesterday" : Model.Day(store.Settings.CheckedAt))}, {t.ToString("H:mm", CultureInfo.InvariantCulture)}";
    }
    /// <summary>One app in a line: its name with something under it, then a text, then what can be done.</summary>
    FrameworkElement Row(StoreApp a, double icon, UIElement? under, TextBlock text, FrameworkElement? act)
    {
        var name = Ui.Plain(Ui.Words(a.Name, 15.5, bold: under != null), a.Name, () => OpenApp(a)); name.Colour(ForegroundProperty, Theme.Text); var names = Ui.Stack(name, under).At(18, 0, 18); names.VerticalAlignment = text.VerticalAlignment = VerticalAlignment.Center; names.Width = 200; if (act != null) act.VerticalAlignment = VerticalAlignment.Center;
        return Ui.Columns("auto auto * auto", Cover(Ui.Icon(a, icon), a), names, text, act?.At(16));
    }
    UIElement Wanted(StoreApp a)
    {
        // The same row before and during the update, so nothing moves.
        var from = store.InstalledOf(a) is { } i ? $"{i.Name} to {a.Latest.Name}, {Model.Size(a.Latest.Size)}" : Model.Size(a.Latest.Size); var second = Ui.Words("", 13, Theme.Muted);
        Live(a, () => second.Text = store.WorkOf(a) switch { { Stage: Stage.Waiting } => "Waiting", { Stage: Stage.Installing } => "Installing", { } w => $"{w.Percent}% of {Model.Size(a.Latest.Size)}", _ => from });
        var b = Ui.Box(Row(a, 48, second, Ui.Words(a.Latest.Notes, 14.5, wrap: true), Act(a, 40, least: 104)), 18).At(0, 0, 0, 10); return b;
    }

    /// <summary>One thing to switch on or off.</summary>
    ToggleButton Choice(string title, string text, bool on, Action<bool> set, double height = 70)
    {
        var b = new ToggleButton { IsChecked = on, Height = height, Margin = new Thickness(22, 0, 22, 0), Content = text == "" ? Ui.Words(title, 14.5) : Ui.Stack(Ui.Words(title, 15), Ui.Words(text, 13, Theme.Muted).At(0, 2)) }.Named(title); System.Windows.Automation.AutomationProperties.SetHelpText(b, text); b.SetResourceReference(StyleProperty, "Switch");
        b.Checked += (_, _) => { set(true); store.Settings.Save(); }; b.Unchecked += (_, _) => { set(false); store.Settings.Save(); }; return b; // also when a screen reader does it, which is no click
    }

    UIElement SettingsPage()
    {
        var v = store.Settings; var s = Body(); Border Card(UIElement e) => Ui.Box(e, 0).At(0, 0, 0, 6);
        s.Children.Add(Ui.Heading("Apps", 16).At(4, 0, 0, 10)); s.Children.Add(Card(ShowsRow()));
        if (TaskButton.Possible)
        {
            s.Children.Add(Ui.Heading("Menu on the taskbar", 16).At(4, 22, 0, 10)); s.Children.Add(Card(Choice("Show My Apps in the corner of the taskbar", "One click opens the menu, a second click closes it", v.TaskButton, x => { v.TaskButton = x; v.ApplyStartup(); })));
            ToggleButton Part(string name, bool on, Action<bool> set) { var b = Choice(name, "", on, set, 54); b.Tag = "bare"; return b; }
            var parts = Ui.Stack(Ui.Words("What the menu shows", 15).At(22, 20, 22, 6), Lines([Part("My apps first", v.MenuMine, x => v.MenuMine = x), Part("Pinned apps", v.MenuPinned, x => v.MenuPinned = x), Part("Recent apps", v.MenuRecent, x => v.MenuRecent = x), Part("Store and updates", v.MenuStore, x => v.MenuStore = x)], 22)).At(0, 0, 0, 10);
            s.Children.Add(Card(parts));
        }
        s.Children.Add(Ui.Heading("General", 16).At(4, 22, 0, 10));
        foreach (var c in new[] { Choice("Start with Windows", TaskButton.Possible ? "The menu is ready as soon as you sign in" : "Looks for updates once a day", v.StartWithWindows, x => { v.StartWithWindows = x; v.ApplyStartup(); }), Choice("Update apps by themselves", "They update when you are not using them", v.AutoUpdate, x => v.AutoUpdate = x), Choice("Tell me about updates", "A small message, once for each version", v.Tell, x => v.Tell = x), AiRow() }) s.Children.Add(Card(c));
        Button? copy = null; copy = Ui.Button("Copy link", "Soft", () => { try { Clipboard.SetText(Places.ShareLink); copy!.Content = "Copied"; } catch (COMException e) { Log.Write(e); Say("The link was not copied. Try again."); } }, "Copy link", 36); copy.HorizontalAlignment = HorizontalAlignment.Left; copy.MinWidth = 120;
        var texts = Ui.Stack(Ui.Words(Places.ShareLink.Replace("https://", ""), 20, bold: true), Ui.Words("Scan the code, or type this in any browser.", 14, Theme.Muted, wrap: true).At(0, 2, 0, 14), copy).At(26); texts.VerticalAlignment = VerticalAlignment.Center;
        var version = FileVersionInfo.GetVersionInfo(System.Reflection.Assembly.GetExecutingAssembly().Location);
        s.Children.Add(Ui.Heading("On another device", 16).At(4, 22, 0, 10)); s.Children.Add(Ui.Box(Ui.Columns("auto *", Ui.Code(Places.ShareLink, 150), texts), 20)); s.Children.Add(Ui.Words("My Apps " + Model.NameOf(version.FileMajorPart, version.FileMinorPart, version.FileBuildPart), 14, Theme.Muted).At(0, 22)); return s;
    }
    UIElement OfflinePage()
    {
        var art = Ui.Art("tower-dark", 250); var again = Ui.Button("Try again", "Strong", () => _ = store.Refresh(), "Try again", 44); again.MinWidth = 140;
        return Body(Middle(art).At(0, 40, 0, 4), Middle(Ui.Heading("Can't reach the store", 24)), Middle(Ui.Words("Check your connection, then try again.", 15, Theme.Muted, wrap: true)).At(0, 4, 0, 18), Middle(again));
    }
    UIElement WaitingPage()
    {
        var t = new Tiles(200, 14); for (var i = 0; i < 5; i++) t.Children.Add(Ui.Waiting(320));
        return place == Place.Store ? Body(Ui.Waiting(276), Ui.Waiting(24, 160).At(4, 26, 0, 16), t).Named("Loading") : Body(Ui.Waiting(84), Ui.Waiting(84).At(0, 10), Ui.Waiting(84).At(0, 10)).Named("Loading");
    }
}
