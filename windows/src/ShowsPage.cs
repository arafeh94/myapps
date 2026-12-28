using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace MyApps;

/// <summary>Settings, What shows: the person decides what other people at this screen can see. Only this page names what is hidden.</summary>
sealed partial class MainWindow
{
    bool choosing;

    FrameworkElement ShowsRow()
    {
        var texts = Ui.Stack(Ui.Words("What shows", 15), Ui.Words("Hide apps or whole groups, and choose what is pinned", 13, Theme.Muted).At(0, 2));
        var b = new Button { Content = Ui.Columns("* auto", texts, Ui.Line("more", 2)), Height = 70 }.Named("What shows").At(22, 0, 22); b.HorizontalContentAlignment = HorizontalAlignment.Stretch; b.SetResourceReference(StyleProperty, "Row"); b.Click += (_, _) => { choosing = true; Draw(true); }; return b;
    }

    UIElement ShowsPage()
    {
        var s = Body(); var back = Ui.Plain(Ui.Row(Ui.Line("back", 2.4), Ui.Words("Settings", 15, Theme.Accent, true).At(10)), "Back to Settings", () => Go(Place.Settings)).At(2, 4); back.HorizontalAlignment = HorizontalAlignment.Left; s.Children.Add(back);
        void Head(string text, string? button = null, Action? click = null) { var h = Ui.Heading(text, 16); h.VerticalAlignment = VerticalAlignment.Center; var row = Ui.Columns("* auto", h, button == null ? null : Ui.Button(button, "Soft", click!, button, 32)); row.MinHeight = 32; s.Children.Add(row.At(4, 20, 0, 8)); }
        static string Apps(int n) => n == 0 ? "No apps" : n == 1 ? "1 app" : $"{n} apps";

        Head("Groups"); var board = new Tiles(300, 6); var all = Sorting.Groups;
        for (var i = 0; i < all.Length; i++)
        {
            var g = all[i]; var hidden = apps.IsHidden(g); var b = new ToggleButton { IsChecked = !hidden, Height = 62, Margin = new Thickness(22, 0, 22, 0), Content = Ui.Stack(Ui.Words(g, 15), Ui.Words(Apps(apps.CountOf(g)) + (hidden ? ", hidden" : ""), 13, Theme.Muted).At(0, 1)) }.Named("Show " + g); b.SetResourceReference(StyleProperty, "Switch");
            b.Checked += (_, _) => apps.HideGroup(g, false); b.Unchecked += (_, _) => apps.HideGroup(g, true); board.Children.Add(b); // also when a screen reader does it, which is no click
        }
        s.Children.Add(Ui.Box(board.At(0, 6, 0, 6), 0)); s.Children.Add(Ui.Words("Off hides the whole group in the window, the menu and the search, with apps you install later.", 13, Theme.Muted, wrap: true).At(2, 8));

        Head("Hidden apps", "Hide an app", () => Choose("Hide an app", "Hide", apps.In(Launcher.Everything), Hide)); var rows = new StackPanel();
        foreach (var (mark, app) in apps.Hidden)
        {
            if (rows.Children.Count > 0) rows.Children.Add(Ui.Rule().At(76, 0, 22)); var show = Ui.Button("Show", "Soft", () => apps.Unhide(mark), "Show " + mark.Name, 34); show.MinWidth = 84; show.VerticalAlignment = VerticalAlignment.Center;
            var texts = Ui.Stack(Ui.Words(mark.Name, 15), app == null || apps.IsHidden(app.Group) ? Ui.Words(app == null ? "Not on this PC now" : $"{app.Group} is off too", 13, Theme.Muted) : null).At(18, 0, 18); texts.VerticalAlignment = VerticalAlignment.Center;
            var row = Ui.Columns("auto * auto", app != null ? Ui.Icon(app, 36) : Ui.Icon(new LocalApp { Name = mark.Name }, 36), texts, show).At(22, 0, 22); row.Height = 62; rows.Children.Add(row);
        }
        s.Children.Add(rows.Children.Count > 0 ? Ui.Box(rows, 0) : Ui.Box(Ui.Words("No app is hidden on its own.", 14, Theme.Muted)));

        var mine = store.Settings.MenuMine; bool Free(Entry e) => !mine || e.Own == null; // the menu has their own apps anyway
        Head("Pinned in the menu", "Pin an app", () => Choose("Pin an app", "Pin", apps.In(Launcher.Everything).Where(e => Free(e) && !apps.IsPinned(e)).ToList(), e => apps.Pin(e, true)));
        var pins = new Tiles(104, 6); var pinned = apps.PinnedApps.Where(Free).ToList(); foreach (var e in pinned) pins.Children.Add(PinTile(e)); _ = new Shuffle(pins, (from, to) => { var e = pinned[from]; pinned.RemoveAt(from); pinned.Insert(to, e); putting = true; apps.Move(true, pinned, e); putting = false; }, Held); var note = Ui.Words("Only the apps you pin yourself. New apps are never added here.", 13, Theme.Muted, wrap: true);
        s.Children.Add(Ui.Box(Ui.Stack(pins.Children.Count > 0 ? pins.At(0, 0, 0, 10) : null, note)));

        if (store.Settings.MenuRecent)
        {
            Head("Recent in the menu"); var away = new StackPanel();
            foreach (var m in store.Settings.NotRecent)
            {
                if (away.Children.Count > 0) away.Children.Add(Ui.Rule().At(76, 0, 22)); var app = apps.In(Launcher.Everything).Find(e => e.Keys.Any(k => m.Keys.Contains(k))); var show = Ui.Button("Bring back", "Soft", () => apps.RecentAgain(m), $"Bring {m.Name} back to Recent", 34); show.VerticalAlignment = VerticalAlignment.Center; var name = Ui.Words(m.Name, 15).At(18, 0, 18); name.VerticalAlignment = VerticalAlignment.Center;
                var row = Ui.Columns("auto * auto", app != null ? Ui.Icon(app, 36) : Ui.Icon(new LocalApp { Name = m.Name }, 36), name, show).At(22, 0, 22); row.Height = 62; away.Children.Add(row);
            }
            s.Children.Add(away.Children.Count > 0 ? Ui.Box(away, 0) : Ui.Box(Ui.Words("No app was removed. Games are left out.", 14, Theme.Muted, wrap: true)));
        }

        Head("Often used"); var gone = store.Settings.NotOften; var again = gone.Count == 0 ? null : Ui.Button("Bring back", "Soft", () => apps.OftenAgain(), "Bring back to Often used", 34); if (again != null) again.VerticalAlignment = VerticalAlignment.Center;
        var words = Ui.Words(gone.Count == 0 ? "No app was removed." : "Removed: " + string.Join(", ", gone.Select(m => m.Name)), 14, gone.Count == 0 ? Theme.Muted : Theme.Text, wrap: true); words.VerticalAlignment = VerticalAlignment.Center; s.Children.Add(Ui.Box(Ui.Columns("* auto", words, again?.At(18))));
        return s;
    }

    FrameworkElement PinTile(Entry e)
    {
        var icon = Ui.Icon(e, 36); icon.HorizontalAlignment = HorizontalAlignment.Center; var name = Ui.Words(e.Name, 12.5).At(4, 6, 4); name.HorizontalAlignment = HorizontalAlignment.Center;
        var x = new Button { Content = Ui.Line("close", 1.4), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top }.Named("Unpin " + e.Name); x.SetResourceReference(StyleProperty, "Dots"); x.Click += (_, _) => apps.Pin(e, false);
        var g = new Grid { Background = Brushes.Transparent }; g.Children.Add(Ui.Stack(icon, name).At(0, 8, 0, 4)); g.Children.Add(x); return g;
    }

    /// <summary>One app out of a list, with a search.</summary>
    void Choose(string title, string verb, List<Entry> from, Action<Entry> then)
    {
        var search = Field("Search apps", out var box); var list = new StackPanel(); var scroller = new ScrollViewer { Content = list, Height = 372, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false }; scroller.SetResourceReference(StyleProperty, "Over");
        foreach (var e in from)
        {
            var name = Ui.Words(e.Name, 14.5).At(14); name.VerticalAlignment = VerticalAlignment.Center; var b = new Button { Content = Ui.Columns("auto *", Ui.Icon(e, 28), name), Height = 44, Tag = null }.Named($"{verb} {e.Name}"); b.SetResourceReference(StyleProperty, "Option"); b.Click += (_, _) => { Dismiss(); then(e); }; list.Children.Add(b);
        }
        var none = Ui.Words("No app matches.", 14, Theme.Muted).At(12, 12); none.Visibility = Visibility.Collapsed; list.Children.Add(none);
        search.TextChanged += (_, _) => { var t = search.Text.Trim(); var any = false; for (var i = 0; i < from.Count; i++) { var yes = from[i].Name.IndexOf(t, StringComparison.CurrentCultureIgnoreCase) >= 0; any |= yes; list.Children[i].Visibility = yes ? Visibility.Visible : Visibility.Collapsed; } none.Visibility = any ? Visibility.Collapsed : Visibility.Visible; scroller.ScrollToTop(); };
        var close = Ui.Button("Cancel", "Soft", Dismiss, "Cancel", 36); close.HorizontalAlignment = HorizontalAlignment.Right; var card = Ui.Stack(Ui.Heading(title, 20), box.At(0, 14, 0, 10), scroller, close.At(0, 14)); card.Width = 380; Ask(card, search);
    }
}
