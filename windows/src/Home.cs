using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace MyApps;

/// <summary>Home: every app of this PC, and one click opens it.</summary>
sealed partial class MainWindow
{
    readonly ScrollViewer home = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
    readonly Tiles board = new(238, 8, 14), found = new(238, 8, 14); readonly TextBlock nothing = Ui.Words("", 15, Theme.Muted, wrap: true), more = Ui.Heading("In the store", 16); StackPanel? homeBody;
    /// <summary>Tiles stay as they are until something about their app changes, so nothing flickers and a long list is quick.</summary>
    readonly Dictionary<string, (string State, FrameworkElement Tile)> tiles = [];

    /// <summary>What there is to do, or where this is, in the line above the page.</summary>
    void DrawHead()
    {
        var name = place switch { Place.Store => "Store", Place.Updates => "Updates", Place.Settings => aiPage != null ? "Settings / AI for apps" : "Settings", Place.Account => "Account", _ => Searching ? "Search" : group }; crumb.Text = name;
        UIElement Title(string text) => Ui.Heading(text, 20).At(10); aside.Text = "";
        if (place == Place.Store) { commands.Content = Ui.Row(Ui.Button("Get on phone", "Strong", ScanStore, "Get on phone", 34), Ui.Button("Store page", "Bare", () => Browse(Places.ShareLink), "Store page", 34).At(6)); if (store.Apps != null) { var n = store.Apps.Count(a => !a.IsStore) + store.PhoneApps.Count(p => store.Apps.All(a => a.Id != p.Id)); aside.Text = n == 1 ? "1 app" : $"{n} apps"; } }
        else if (place == Place.Updates)
        {
            var waiting = store.Updates.Where(a => store.WorkOf(a) == null).ToList(); var check = Ui.Button(store.Loading ? "Checking" : "Check now", waiting.Count > 0 ? "Bare" : "Soft", () => _ = store.Refresh(), "Check now", 34); check.IsEnabled = !store.Loading;
            commands.Content = Ui.Row(waiting.Count > 0 ? Ui.Button("Update all", "Strong", () => _ = store.InstallAll(waiting), "Update all", 34).At(0, 0, 6) : null, check); aside.Text = store.Offline ? "Can't reach the store" : Checked();
        }
        else { commands.Content = Title(place == Place.Home ? name : place == Place.Account ? "Account" : "Settings"); if (place == Place.Home && !Searching) aside.Text = group == Launcher.Often ? "Sort: Most used" : "Sort: A to Z"; }
    }

    void DrawHome(bool fresh)
    {
        if (homeBody == null) { homeBody = Ui.Stack(nothing.At(12, 12), board, more.At(12, 26, 0, 12), found).At(12, 14, 12, 20); home.Content = homeBody; home.SetResourceReference(StyleProperty, "Over"); }
        var words = search.Text.Trim(); var here = Searching ? apps.Search(words) : apps.In(group); var there = Searching ? InStore(words) : [];
        void See(UIElement e, bool yes) => e.Visibility = yes ? Visibility.Visible : Visibility.Collapsed;
        See(more, there.Count > 0); See(found, there.Count > 0);
        if (!apps.Ready && here.Count == 0)
        {
            See(nothing, false); if (board.Children.Count == 0 || board.Children[0] is not Border) { board.Children.Clear(); for (var i = 0; i < 20; i++) board.Children.Add(Ui.Waiting(52)); board.Named("Loading"); } return;
        }
        nothing.Text = Searching ? $"No app matches \"{words}\"." : group == Launcher.Often ? "Apps you use show here." : "No apps here."; See(nothing, here.Count + there.Count == 0);
        Fill(board, here.Select(Tile)); Fill(found, there.Select(StoreTile)); if (fresh) home.ScrollToTop();
        foreach (var gone in tiles.Keys.Where(k => k.StartsWith("pc ", StringComparison.Ordinal) && apps.Find(k) == null).ToList()) tiles.Remove(gone);
    }
    static void Fill(Panel p, IEnumerable<FrameworkElement> want)
    {
        var l = want.ToList(); if (p.Children.Count == l.Count && !l.Where((e, i) => p.Children[i] != e).Any()) return; p.Children.Clear(); foreach (var e in l) { (e.Parent as Panel)?.Children.Remove(e); p.Children.Add(e); }
    }
    /// <summary>What the store has and this PC does not.</summary>
    List<StoreApp> InStore(string words) => (store.Apps ?? []).Where(a => !a.IsStore && store.InstalledOf(a) == null).Concat(store.PhoneApps.Where(p => store.Apps?.Any(a => a.Id == p.Id) != true)).Where(a => Model.Matches(a, words)).ToList();
    void OpenFirst() { var w = search.Text.Trim(); if (apps.Search(w).FirstOrDefault() is { } e) apps.Open(e); else if (InStore(w).FirstOrDefault() is { } a) OpenApp(a); }

    FrameworkElement Tile(Entry e)
    {
        var a = e.Own; var on = openApp == e.Key; var ready = a != null && (store.StatusOf(a) == Status.UpdateReady || store.WorkOf(a) != null); var state = $"{e.Name}|{e.Group}|{on}|{e.Here?.Icon}|{a?.Icon}|{(ready ? Say(a!) : "")}|{(a != null && store.WorkOf(a) != null)}";
        if (tiles.TryGetValue(e.Key, out var had) && had.State == state && !(a != null && store.WorkOf(a) != null)) return had.Tile;
        var under = Ui.Words(e.Group, 12, ready ? Theme.Accent : Theme.Muted); if (ready) Live(a!, () => under.Text = Say(a!));
        var t = Tile(e.Name, Ui.Icon(e, 36), under, on, () => apps.Open(e), () => { if (openApp == e.Key) CloseDetails(); else OpenDetails(e); }); tiles[e.Key] = (state, t); return t;
    }
    /// <summary>An app that is not here yet: there is nothing to open, so a click shows its details.</summary>
    FrameworkElement StoreTile(StoreApp a) => Tile(a.Name, Ui.Icon(a, 36), Ui.Words(a.IsPhone ? "For your phone" : a.Tagline, 12, Theme.Muted), openApp == (a.IsPhone ? "phone " : "store ") + a.Id, () => OpenApp(a), null);

    static FrameworkElement Tile(string name, FrameworkElement icon, TextBlock under, bool on, Action open, Action? details)
    {
        var texts = Ui.Stack(Ui.Words(name, 14.5), under.At(0, 1)).At(12); texts.VerticalAlignment = VerticalAlignment.Center;
        var b = new Button { Height = 54, Content = Ui.Columns("auto *", icon, texts), Padding = new Thickness(11, 0, details == null ? 10 : 42, 0), Tag = on ? "on" : null }.Named(name); b.SetResourceReference(StyleProperty, "App"); b.Click += (_, _) => open(); var g = new Grid(); g.Children.Add(b); if (details == null) return g;
        var d = new Button { Content = Ui.Line("dots", 3), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), Tag = on ? "on" : null }.Named("Details of " + name); d.SetResourceReference(StyleProperty, "Dots"); d.Click += (_, _) => details(); g.Children.Add(d); return g;
    }
}
