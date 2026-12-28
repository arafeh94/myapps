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
    static StackPanel Body(params UIElement?[] children) { var s = Ui.Stack(children); s.Margin = new Thickness(20, 14, 20, 24); return s; }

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
        string Fill(string style) => style == "Strong" ? Theme.Accent : Theme.Card; var status = store.StatusOf(a); var other = own ? "Strong" : "Soft";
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

    UIElement StorePage()
    {
        var kinds = new[] { "All", "Games", "Tools", "On your phone" }; bool Fits(StoreApp a) => category == "All" || (category == "On your phone" ? a.IsPhone || store.PhoneApps.Any(p => p.Id == a.Id) : a.Category == category);
        var tabs = Ui.Row(kinds.Select(c => { var b = new RadioButton { Content = c, IsChecked = c == category, GroupName = "kind" }.Named(c); b.SetResourceReference(StyleProperty, "Tab"); b.Click += (_, _) => { category = c; Draw(); }; return (UIElement)b.At(0, 0, 8); }).ToArray());
        // An app for both is there once, as the one for this PC. The store itself is no app to look for; its update is on the page Updates.
        var all = store.Apps!.Where(a => !a.IsStore).Concat(store.PhoneApps.Where(p => store.Apps!.All(a => a.Id != p.Id))).Where(Fits).OrderBy(a => a.IsPhone || store.StatusOf(a) != Status.UpdateReady).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList(); var s = Body(tabs);
        if (all.Count > 0) { var t = new Tiles(284, 12); foreach (var a in all) t.Children.Add(Tile(a)); s.Children.Add(t.At(0, 16)); } else s.Children.Add(Ui.Words("No apps here yet.", 15, Theme.Muted, wrap: true).At(0, 28));
        var news = store.Apps!.Concat(store.PhoneApps).Where(a => DateTime.UtcNow - a.Latest.Date < TimeSpan.FromDays(7)).OrderByDescending(a => a.Latest.Date).Take(5).ToList();
        if (category == "All" && news.Count > 0) { s.Children.Add(Ui.Heading("New this week", 16).At(0, 26, 0, 6)); s.Children.Add(Lines(news.Select(News), 54)); }
        return s;
    }
    static StackPanel Lines(IEnumerable<UIElement> rows, double left = 18) { var s = new StackPanel(); foreach (var r in rows) { if (s.Children.Count > 0) s.Children.Add(Ui.Rule().At(left, 0, left == 18 ? 18 : 0)); s.Children.Add(r); } return s; }

    Border Tile(StoreApp a)
    {
        var own = new SolidColorBrush(Theme.ColorOf(a)); var banner = Ui.Picture(a.Banner, own, new CornerRadius(6), 760); banner.SizeChanged += (_, e) => { if (e.WidthChanged) banner.Height = Math.Round(e.NewSize.Width * .45); }; banner.Height = 136;
        var name = Ui.Plain(Ui.Words(a.Name, 15.5, bold: true), a.Name, () => OpenApp(a)); name.Colour(ForegroundProperty, Theme.Text); var act = a.IsPhone ? null : Act(a, 34, least: 80, space: 14); if (act != null) act.VerticalAlignment = VerticalAlignment.Center;
        var state = a.IsPhone ? Ui.Words("For your phone", 13, Theme.Muted) : State(a, 13); if (!a.IsPhone && store.StatusOf(a) == Status.UpdateReady) state.Colour(TextBlock.ForegroundProperty, Theme.Accent); var texts = Ui.Stack(name, state).At(12, 0, 8); texts.VerticalAlignment = VerticalAlignment.Center;
        var b = Ui.Box(Ui.Stack(Cover(banner, a), Ui.Columns("auto * auto", Cover(Ui.Icon(a, 44), a), texts, act).At(6, 12, 6, 6)), 8); if (openApp == (a.IsPhone ? "phone " : "store ") + a.Id) b.Colour(Border.BackgroundProperty, Theme.Tonal).Colour(Border.BorderBrushProperty, Theme.PickEdge); return b;
    }
    /// <summary>A picture that opens the app too, for the mouse. The name beside it is the same for the keyboard.</summary>
    UIElement Cover(FrameworkElement e, StoreApp a) { e.Cursor = System.Windows.Input.Cursors.Hand; e.MouseLeftButtonUp += (_, _) => OpenApp(a); return e; }

    UIElement News(StoreApp a)
    {
        var name = Ui.Plain(Ui.Words($"{a.Name} {a.Latest.Name}", 14.5, bold: true), $"{a.Name} {a.Latest.Name}, new", () => OpenApp(a)).At(14, 0, 14); name.MinWidth = 116; name.Colour(ForegroundProperty, Theme.Text);
        var text = Ui.Words(a.Latest.Notes.Replace("\r", "").Replace('\n', ' '), 14, Theme.Muted); var day = Ui.Words(a.IsPhone ? "Phone" : "PC", 13, Theme.Muted).At(16); text.VerticalAlignment = day.VerticalAlignment = VerticalAlignment.Center;
        return Ui.Columns("auto auto * auto", Ui.Icon(a, 34), name, text, day).At(6, 9, 6, 9);
    }

    static T Middle<T>(T e) where T : FrameworkElement { e.HorizontalAlignment = HorizontalAlignment.Center; return e; }
    internal void AskUninstall(StoreApp a)
    {
        var keep = Ui.Button("Keep", "Soft", Dismiss, "Keep"); var text = Ui.Words($"{a.Name} is removed from this PC. What you made with it stays.", 15, Theme.Muted, wrap: true).At(0, 8, 0, 22); text.MaxWidth = 340; text.HorizontalAlignment = HorizontalAlignment.Left;
        Ask(Ui.Stack(Ui.Heading($"Uninstall {a.Name}?", 20), text, Ui.Row(Ui.Button("Uninstall", "Strong", () => { Dismiss(); _ = store.Uninstall(a); }, "Uninstall"), keep.At(12))), keep);
    }

    UIElement UpdatesPage()
    {
        var ready = store.Updates; var busy = store.Apps!.Where(a => store.WorkOf(a) != null && !ready.Contains(a)).ToList(); var wanted = ready.Concat(busy).ToList(); var s = Body();
        if (wanted.Count > 0) { s.Children.Add(Ui.Heading("Ready", 16).At(4, 4, 0, 10)); foreach (var a in wanted) s.Children.Add(Wanted(a)); } else s.Children.Add(Ui.Words("Everything is up to date.", 15, Theme.Muted).At(4, 6, 0, 6));
        var done = store.Apps!.Where(a => store.StatusOf(a) == Status.UpToDate && store.WorkOf(a) == null).OrderBy(a => a.IsStore).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        if (done.Count > 0) { s.Children.Add(Ui.Heading("Up to date", 16).At(4, 22, 0, 6)); s.Children.Add(Lines(done.Select(a => Row(a, 40, null, Ui.Words($"Version {store.InstalledOf(a)!.Name}" + (a.IsPackage ? "" : $", {Model.Size(store.InstalledOf(a)!.Size)}"), 14, Theme.Muted), null).At(18, 12, 18, 12)), 84)); }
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
        var b = Ui.Box(Row(a, 48, second, Ui.Words(a.Latest.Notes, 14.5, wrap: true), Act(a, 36, least: 92)), 17).At(0, 0, 0, 8); if (openApp == "store " + a.Id) b.Colour(Border.BackgroundProperty, Theme.Tonal).Colour(Border.BorderBrushProperty, Theme.PickEdge); return b;
    }

    /// <summary>One thing to switch on or off.</summary>
    ToggleButton Choice(string title, string text, bool on, Action<bool> set, double height = 70)
    {
        var b = new ToggleButton { IsChecked = on, Height = height, Margin = new Thickness(22, 0, 22, 0), Content = text == "" ? Ui.Words(title, 14.5) : Ui.Stack(Ui.Words(title, 15), Ui.Words(text, 13, Theme.Muted).At(0, 2)) }.Named(title); System.Windows.Automation.AutomationProperties.SetHelpText(b, text); b.SetResourceReference(StyleProperty, "Switch");
        b.Checked += (_, _) => { set(true); store.Settings.Save(); }; b.Unchecked += (_, _) => { set(false); store.Settings.Save(); }; return b; // also when a screen reader does it, which is no click
    }

    UIElement SettingsPage()
    {
        var v = store.Settings; var s = Body(); s.Margin = new Thickness(32, 14, 32, 24); Border Card(UIElement e) => Ui.Box(e, 0).At(0, 0, 0, 6);
        s.Children.Add(Ui.Heading("Apps", 15).At(0, 10, 0, 10)); s.Children.Add(Card(ShowsRow()));
        if (TaskButton.Possible)
        {
            s.Children.Add(Ui.Heading("Menu next to Start", 15).At(0, 24, 0, 10)); s.Children.Add(Card(Choice("Show My Apps next to Start", "One click opens the menu, a second click closes it", v.TaskButton, x => { v.TaskButton = x; v.ApplyStartup(); })));
            Border? picture = null; var pictureAt = new Grid(); void Picture() { pictureAt.Children.Clear(); pictureAt.Children.Add(picture = MenuPicture()); }
            ToggleButton Part(string name, bool on, Action<bool> set) { var b = Choice(name, "", on, x => { set(x); Picture(); }, 57); b.Tag = "bare"; return b; }
            var parts = Ui.Stack(Ui.Words("What the menu shows", 15).At(22, 20, 22, 6), Lines([Part("My apps first", v.MenuMine, x => v.MenuMine = x), Part("Pinned apps", v.MenuPinned, x => v.MenuPinned = x), Part("Store and updates", v.MenuStore, x => v.MenuStore = x)], 22)).At(0, 0, 0, 10);
            Picture(); var both = Ui.Columns("* auto", parts, pictureAt.At(20, 17, 22, 17)); var card = Card(both); card.SizeChanged += (_, e) => pictureAt.Visibility = e.NewSize.Width < 860 ? Visibility.Collapsed : Visibility.Visible; s.Children.Add(card);
        }
        s.Children.Add(Ui.Heading("General", 15).At(0, 24, 0, 10));
        foreach (var c in new[] { Choice("Start with Windows", TaskButton.Possible ? "The menu is ready as soon as you sign in" : "Looks for updates once a day", v.StartWithWindows, x => { v.StartWithWindows = x; v.ApplyStartup(); }), Choice("Update apps by themselves", "They update when you are not using them", v.AutoUpdate, x => v.AutoUpdate = x), Choice("Tell me about updates", "A small message, once for each version", v.Tell, x => v.Tell = x), AiRow() }) s.Children.Add(Card(c));
        Button? copy = null; copy = Ui.Button("Copy link", "Soft", () => { try { Clipboard.SetText(Places.ShareLink); copy!.Content = "Copied"; } catch (COMException e) { Log.Write(e); Say("The link was not copied. Try again."); } }, "Copy link", 36); copy.HorizontalAlignment = HorizontalAlignment.Left; copy.MinWidth = 120;
        var texts = Ui.Stack(Ui.Words(Places.ShareLink.Replace("https://", ""), 20, bold: true), Ui.Words("Scan the code, or type this in any browser.", 14, Theme.Muted, wrap: true).At(0, 2, 0, 14), copy).At(26); texts.VerticalAlignment = VerticalAlignment.Center;
        var version = FileVersionInfo.GetVersionInfo(System.Reflection.Assembly.GetExecutingAssembly().Location);
        s.Children.Add(Ui.Heading("On another device", 15).At(0, 24, 0, 10)); s.Children.Add(Ui.Box(Ui.Columns("auto *", Ui.Code(Places.ShareLink, 150), texts), 20)); s.Children.Add(Ui.Words("My Apps " + Model.NameOf(version.FileMajorPart, version.FileMinorPart, version.FileBuildPart), 14, Theme.Muted).At(0, 22)); return s;
    }
    /// <summary>What the switches do, with the person's own apps, and the button where it really is.</summary>
    Border MenuPicture()
    {
        var v = store.Settings; var mine = v.MenuMine ? apps.In(Launcher.Mine).Take(8).ToList() : []; var pinned = v.MenuPinned ? apps.PinnedApps.Where(e => !v.MenuMine || e.Own == null).Take(16).ToList() : []; UIElement Icons(List<Entry> l) { var w = new WrapPanel { Width = 256, Margin = new Thickness(0, 10, 0, 0) }; foreach (var e in l) w.Children.Add(Ui.Icon(e, 20).At(6, 4, 6, 4)); return w; }
        Border Bar(double width, double height, string colour, double round) => new Border { Width = width, Height = height, CornerRadius = new CornerRadius(round) }.Colour(Border.BackgroundProperty, colour);
        var rows = Ui.Stack(Bar(252, 14, Theme.Selected, 7), mine.Count > 0 ? Icons(mine) : null, pinned.Count > 0 ? Icons(pinned) : null, v.MenuStore ? Ui.Rule().At(0, 12) : null, v.MenuStore ? Bar(50, 6, Theme.Accent, 3).At(0, 9, 2) : null); if (v.MenuStore) ((Border)rows.Children[rows.Children.Count - 1]).HorizontalAlignment = HorizontalAlignment.Right;
        var menu = new Border { Width = 284, CornerRadius = new CornerRadius(8), Padding = new Thickness(13, 11, 13, 11), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 10, 0, 7), Child = rows }.Colour(Border.BackgroundProperty, Theme.Card);
        var start = new Tiles(6, 2) { Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center }; for (var i = 0; i < 4; i++) start.Children.Add(Bar(double.NaN, 7, Theme.Accent, 1.5)); var button = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(4), VerticalAlignment = VerticalAlignment.Center, Child = Ui.Art("icon", 18) }.Colour(Border.BackgroundProperty, Theme.Tonal);
        var bar = Ui.Row(button.At(0, 0, 8), start); foreach (var e in apps.In(Launcher.Often).Take(5)) bar.Children.Add(Ui.Icon(e, 18).At(14)); bar.HorizontalAlignment = HorizontalAlignment.Center; var under = new Border { Height = 30, Child = bar, CornerRadius = new CornerRadius(0, 0, 8, 8) }.Colour(Border.BackgroundProperty, Theme.Header);
        var g = new Grid(); g.RowDefinitions.Add(new RowDefinition()); g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); g.Children.Add(menu); g.Children.Add(under.Cell(0, 1)); return new Border { Width = 440, MinHeight = 214, CornerRadius = new CornerRadius(8), Background = new SolidColorBrush(Color.FromRgb(0x84, 0x94, 0xB4)), Child = g };
    }

    UIElement OfflinePage()
    {
        var art = Ui.Art(Theme.IsDark ? "tower-dark" : "tower-light", 250); var again = Ui.Button("Try again", "Strong", () => _ = store.Refresh(), "Try again", 44); again.MinWidth = 140;
        return Body(Middle(art).At(0, 40, 0, 4), Middle(Ui.Heading("Can't reach the store", 24)), Middle(Ui.Words("Check your connection, then try again.", 15, Theme.Muted, wrap: true)).At(0, 4, 0, 18), Middle(again));
    }
    UIElement WaitingPage()
    {
        var t = new Tiles(284, 12); for (var i = 0; i < 6; i++) t.Children.Add(Ui.Waiting(212));
        return Body(Ui.Waiting(32, 320), t.At(0, 16), Ui.Waiting(24, 160).At(0, 26, 0, 12), Ui.Waiting(130)).Named("Loading");
    }
}
