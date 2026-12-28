using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace MyApps;

/// <summary>Apps: every app of this PC, and one click opens it. The person's own apps are coloured cards, the others are icons.</summary>
sealed partial class MainWindow
{
    readonly ScrollViewer home = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
    readonly Tiles own = new(250, 12), board = new(130, 0, 6), rows = new(250, 12), found = new(250, 12); readonly TextBlock nothing = Ui.Words("", 15, Theme.Muted, wrap: true), hint = Ui.Words("Point at an app to take it off this list. It stays off.", 14, Theme.Muted, wrap: true), more = Ui.Heading("In the store", 18), rest = Ui.Heading("All apps", 18), count = Ui.Words("", 13.5, Theme.Muted); Grid? restLine; StackPanel? homeBody; List<Entry> ownShown = [];
    /// <summary>Tiles stay as they are until something about their app changes, so nothing flickers and a long list is quick.</summary>
    readonly Dictionary<string, (string State, FrameworkElement Tile)> tiles = [];
    /// <summary>Room for a card that comes up under the pointer, and the right edge of every page.</summary>
    static readonly Thickness inside = new(0, 10, 28, 28);

    /// <summary>What this is and what there is to do, above the page. The store and the page of an app begin with their own picture instead.</summary>
    void DrawHead()
    {
        void See(UIElement e, bool yes) => e.Visibility = yes ? Visibility.Visible : Visibility.Collapsed; var list = place == Place.Home && openApp == null; aside.Text = ""; commands.Content = null;
        title.Text = place switch { Place.Store => "Store", Place.Updates => "Updates", Place.Settings => aiPage != null ? "AI for apps" : choosing ? "What shows" : "Settings", Place.Account => "Account", _ => Searching ? "Search" : group == Launcher.Everything ? "Apps" : group };
        See(head, openApp == null && (place != Place.Store || store.Apps == null || store.Offline)); See(line, list); See(field, list); var sorted = list && !Searching && group != Launcher.Often && !(group == Launcher.Mine && apps.HasOrder); See(sort, sorted); if (sorted) { var o = apps.Order; sort.Show(o.Key, o.Name); sort.Named("Sort, " + o.Name); }
        if (place == Place.Updates && openApp == null)
        {
            var waiting = store.Updates.Where(a => store.WorkOf(a) == null).ToList(); var check = Ui.Button(store.Loading ? "Checking" : "Check now", "Soft", () => _ = store.Refresh(), "Check now", 38); check.IsEnabled = !store.Loading;
            commands.Content = Ui.Row(waiting.Count > 0 ? Ui.Button("Update all", "Strong", () => _ = store.InstallAll(waiting), "Update all", 38).At(0, 0, 10) : null, check); aside.Text = store.Offline ? "Can't reach the store" : Checked();
        }
    }
    static string Many(int n) => n == 1 ? "1 app" : $"{n} apps";

    void DrawHome(bool fresh)
    {
        if (homeBody == null) { count.VerticalAlignment = VerticalAlignment.Center; restLine = Ui.Columns("* auto", rest, count.At(12, 0, 4)); homeBody = Ui.Stack(nothing.At(4, 6), hint.At(4, 0, 0, 14), own.At(0, 0, 0, 22), restLine.At(4, 0, 0, 10), board, rows, more.At(4, 26, 0, 12), found); homeBody.Margin = inside; home.Content = homeBody; home.SetResourceReference(StyleProperty, "Over"); _ = new Shuffle(own, (from, to) => { var e = ownShown[from]; ownShown.RemoveAt(from); ownShown.Insert(to, e); apps.Move(false, ownShown, e); }, Held, () => !Searching); }
        var words = search.Text.Trim(); var here = Searching ? apps.Search(words) : apps.Sorted(group); var there = Searching ? InStore(words) : []; var often = !Searching && group == Launcher.Often;
        void See(UIElement e, bool yes) => e.Visibility = yes ? Visibility.Visible : Visibility.Collapsed; var mine = often ? [] : here.Where(e => e.Own != null).ToList(); var others = often ? [] : here.Where(e => e.Own == null).ToList();
        var waiting = !apps.Ready && here.Count == 0; See(more, there.Count > 0); See(found, there.Count > 0); See(hint, often && here.Count > 0); See(own, mine.Count > 0); See(restLine!, mine.Count > 0 && others.Count > 0); See(rows, often); See(board, !often || waiting); count.Text = Many(others.Count);
        if (waiting)
        {
            See(nothing, false); if (board.Children.Count == 0 || board.Children[0] is not Border) { board.Children.Clear(); for (var i = 0; i < 24; i++) board.Children.Add(Ui.Waiting(78).At(12, 8, 12, 16)); board.Named("Loading"); } return;
        }
        nothing.Text = Searching ? $"No app matches \"{words}\"." : often ? "Apps you use show here." : "No apps here."; See(nothing, here.Count + there.Count == 0);
        ownShown = mine; Fill(own, mine.Select(e => Tile(e, false))); Fill(board, others.Select(e => Tile(e, false))); Fill(rows, often ? here.Select(e => Tile(e, true)) : []); Fill(found, there.Select(StoreTile)); if (fresh) home.ScrollToTop();
        foreach (var gone in tiles.Keys.Where(k => apps.Find(k.StartsWith(InOften, StringComparison.Ordinal) ? k.Substring(InOften.Length) : k) == null).ToList()) tiles.Remove(gone);
    }
    void RiseHome() { foreach (var p in new[] { own, rows, board }) if (p.Visibility == Visibility.Visible) Motion.Rise(p, p == board && own.Visibility == Visibility.Visible ? 60 : 0); }
    static void Fill(Panel p, IEnumerable<FrameworkElement> want)
    {
        var l = want.ToList(); if (p.Children.Count == l.Count && !l.Where((e, i) => p.Children[i] != e).Any()) return; p.Children.Clear(); foreach (var e in l) { (e.Parent as Panel)?.Children.Remove(e); p.Children.Add(e); }
    }
    /// <summary>What the store has and this PC does not.</summary>
    List<StoreApp> InStore(string words) => (store.Apps ?? []).Where(a => !a.IsStore && store.InstalledOf(a) == null && !apps.IsHidden(a)).Concat(store.PhoneApps.Where(p => store.Apps?.Any(a => a.Id == p.Id) != true)).Where(a => Model.Matches(a, words)).ToList();
    void OpenFirst() { var w = search.Text.Trim(); if (apps.Search(w).FirstOrDefault() is { } e) apps.Open(e); else if (InStore(w).FirstOrDefault() is { } a) OpenApp(a); }

    const string InOften = "often ";
    /// <param name="often">As a row with the button that takes it out of "Often used".</param>
    FrameworkElement Tile(Entry e, bool often)
    {
        var key = often ? InOften + e.Key : e.Key; var a = e.Own; var busy = a != null && store.WorkOf(a) != null; var ready = a != null && store.StatusOf(a) == Status.UpdateReady; var state = $"{e.Name}|{e.Group}|{e.Here?.Icon}|{a?.Icon}|{a?.Banner}|{ready}|{busy}";
        if (tiles.TryGetValue(key, out var had) && had.State == state && !busy) return had.Tile;
        Action? forget = often ? () => { apps.NotOften(e); Say($"{e.Name} is off the list", () => apps.OftenAgain(e)); } : null; Button b; FrameworkElement t;
        if (often) (t, b) = Line(e.Name, Ui.Icon(e, 50), Ui.Words(e.Group, 12.5, Theme.Muted), () => apps.Open(e), forget, $"Remove {e.Name} from Often used");
        else if (a != null) { var under = Ui.Words(ready ? "Update ready" : "Up to date", 13, Theme.Muted); if (busy) Live(a, () => under.Text = store.WorkOf(a) is { } w ? Doing(a, w) : "Up to date"); (t, b) = Card(e, a, under); }
        else
        {
            var name = Ui.Words(e.Name, 13).At(0, 10); var icon = Ui.Icon(e, 50); icon.HorizontalAlignment = name.HorizontalAlignment = HorizontalAlignment.Center; b = new Button { Height = 98, Padding = new Thickness(6, 0, 6, 0), Content = Ui.Stack(icon, name) }.Named(e.Name); b.SetResourceReference(StyleProperty, "App"); b.Click += (_, _) => apps.Open(e); t = new Grid { Children = { b } };
        }
        AppMenu.On(b, e.Name, () => AppMenu.Of(store, apps, e, () => apps.Open(e), x => _ = store.Install(x), AskUninstall, () => apps.Remove(e), () => Hide(e), () => AppMenu.Rename(b, apps, e), forget, () => OpenDetails(e))); tiles[key] = (state, t); return t;
    }
    /// <summary>One of the person's own apps, in the colour of its picture.</summary>
    (FrameworkElement, Button) Card(Entry e, StoreApp a, TextBlock under)
    {
        var card = new Border { CornerRadius = new CornerRadius(16) }; var art = Ui.Art(a, AlignmentX.Center, c => { card.Background = new SolidColorBrush(c); Theme.Own(card.Resources, c); }).At(0, 8, 8, 8); art.HorizontalAlignment = HorizontalAlignment.Right; art.Width = 140;
        var texts = Ui.Stack(Ui.Words(e.Name, 17, bold: true), under.At(0, 2, 0, 9), Ui.Icon(a, 34)).At(20, 0, 112); ((FrameworkElement)texts.Children[2]).HorizontalAlignment = HorizontalAlignment.Left; texts.VerticalAlignment = VerticalAlignment.Center; card.Child = new Grid { Children = { art, texts } };
        var b = new Button { Height = 118, Content = card }.Named(e.Name); b.SetResourceReference(StyleProperty, "Cover"); b.Click += (_, _) => apps.Open(e); return (Motion.Lift(b), b);
    }
    /// <summary>An app that is not here yet: there is nothing to open, so a click shows its page.</summary>
    FrameworkElement StoreTile(StoreApp a) => Line(a.Name, Ui.Icon(a, 50), Ui.Words(a.IsPhone ? "For your phone" : a.Tagline, 12.5, Theme.Muted), () => OpenApp(a)).Item1;

    static (FrameworkElement, Button) Line(string name, FrameworkElement icon, TextBlock under, Action open, Action? remove = null, string? removeName = null)
    {
        var texts = Ui.Stack(Ui.Words(name, 14.5, bold: true), under.At(0, 2)).At(16); texts.VerticalAlignment = VerticalAlignment.Center; var card = new Border { CornerRadius = new CornerRadius(16), Padding = new Thickness(18, 0, remove == null ? 16 : 52, 0), Child = Ui.Columns("auto *", icon, texts) }.Colour(Border.BackgroundProperty, Theme.Card);
        var b = new Button { Height = 92, Content = card }.Named(name); b.SetResourceReference(StyleProperty, "Cover"); b.Click += (_, _) => open(); var g = new Grid { Children = { b } };
        if (remove != null) { var glow = new Border { CornerRadius = new CornerRadius(16) }.Colour(Border.BackgroundProperty, Theme.Side); g.Children.Add(glow); g.Children.Add(Ui.Off(g, glow, removeName!, remove)); }
        return (Motion.Lift(g), b);
    }
}
