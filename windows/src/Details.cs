using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MyApps;

/// <summary>The page of one app. It begins with its picture, and Back returns to the list where it was.</summary>
sealed partial class MainWindow
{
    UIElement AppPage() { var a = Current(); var e = Here(); a ??= e!.Own; return a != null ? PageOf(a, e) : PageOf(e!); }

    /// <summary>The large picture: Back, the icon with the name, what can be done, and the art at the right while there is room.</summary>
    Border Cover(FrameworkElement icon, string name, string text, UIElement actions, Border? art, out Border ground)
    {
        var back = new Button { Content = Ui.Line("back", 2.2), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(20) }.Named("Back"); back.SetResourceReference(StyleProperty, "Round"); back.Click += (_, _) => CloseDetails();
        var h = Ui.Heading(name, 34); h.TextWrapping = TextWrapping.Wrap; h.TextTrimming = TextTrimming.None; var texts = Ui.Stack(h, Ui.Words(text, 16, wrap: true)).At(20); texts.VerticalAlignment = VerticalAlignment.Center;
        var all = Ui.Stack(Ui.Columns("auto *", icon, texts), new Border { Child = actions, HorizontalAlignment = HorizontalAlignment.Left }.At(0, 20)).At(36, 76, 24, 18); all.VerticalAlignment = VerticalAlignment.Bottom; ground = new Border { CornerRadius = new CornerRadius(18) };
        var g = new Grid { Children = { ground } }; if (art != null) { art.HorizontalAlignment = HorizontalAlignment.Right; art.Width = 534; art.Height = 300; art.CornerRadius = new CornerRadius(0, 18, 18, 0); g.Children.Add(art); } g.Children.Add(all); g.Children.Add(back); var cover = new Border { MinHeight = 300, Child = g };
        cover.SizeChanged += (_, e) => { var room = art != null && e.NewSize.Width >= 860; if (art != null) art.Visibility = room ? Visibility.Visible : Visibility.Collapsed; all.Margin = new Thickness(36, 76, room ? 440 : 24, 18); }; return cover;
    }
    static Tiles Facts(params (string Name, string? Value)[] facts)
    {
        var shown = facts.Count(f => !string.IsNullOrEmpty(f.Value)); var t = new Tiles(170, 14, most: shown); foreach (var (name, value) in facts) if (!string.IsNullOrEmpty(value)) t.Children.Add(new Border { Height = 88, CornerRadius = new CornerRadius(12), Padding = new Thickness(22, 0, 16, 2), Child = Low(Ui.Stack(Ui.Words(name, 13.5, Theme.Muted), Ui.Words(value!, 18, bold: true).At(0, 3))) }.Colour(Border.BackgroundProperty, Theme.Side)); return t;
        static StackPanel Low(StackPanel s) { s.VerticalAlignment = VerticalAlignment.Center; return s; }
    }
    /// <summary>What is seldom done with an app. The right-click menu has it too.</summary>
    static WrapPanel Seldom(params Button?[] all) { var w = new WrapPanel(); foreach (var b in all) if (b != null) w.Children.Add(b.At(0, 0, 10, 10)); return w; }
    Button HideButton(Entry e) => Ui.Button("Hide", "Outline", () => Hide(e), $"Hide {e.Name}", 38);
    void Hide(Entry e) { if (place == Place.Home) openApp = null; apps.Hide(e); Say($"{e.Name} is hidden. Settings can show it again.", () => apps.Unhide(e)); }
    Button PinButton(Entry e) { var on = apps.IsPinned(e); return Ui.Button(on ? "Unpin" : "Pin", "Outline", () => apps.Pin(e, !on), on ? $"Unpin {e.Name}" : $"Pin {e.Name}", 38); }

    /// <summary>An app that did not come from the store.</summary>
    UIElement PageOf(Entry e)
    {
        var h = e.Here!; var open = Ui.Button("Open", "Strong", () => apps.Open(e), $"Open {e.Name}", 42); open.MinWidth = 132; var cover = Cover(Ui.Icon(h, 72), e.Name, h.Maker != "" ? h.Maker : h.Group, open, null, out var ground); ground.Colour(Border.BackgroundProperty, Theme.Card); grow = null; growArt = null;
        var s = Ui.Stack(cover, Seldom(PinButton(e), HideButton(e), h.Listed ? Ui.Button("Uninstall", "Red", () => apps.Remove(e), $"Uninstall {e.Name}", 38) : null).At(4, 22, 0, 12), Facts(("Group", h.Group), ("Version", h.Version), ("Size", h.Size > 0 ? Model.Size(h.Size) : null))); s.Margin = inside; return s;
    }

    UIElement PageOf(StoreApp a, Entry? e)
    {
        var here = a.IsPhone ? null : store.InstalledOf(a); var r = a.Latest; var status = a.IsPhone ? Status.NotInstalled : store.StatusOf(a); var busy = !a.IsPhone && store.WorkOf(a) != null; var update = status == Status.UpdateReady; UIElement actions; Border? ground = null, cover = null;
        if (a.IsPhone) actions = Ui.Words("For your phone", 15);
        else if (busy)
        {
            var ring = Act(a, 42, own: true, least: 132); var t = Ui.Words("", 15); t.VerticalAlignment = VerticalAlignment.Center; actions = Ui.Columns("auto *", ring, t.At(14));
            Live(a, () => { if (store.WorkOf(a) is { } w) t.Text = w.Stage == Stage.Downloading ? $"{w.Percent}% of {Model.Size(r.Size)}" : Doing(a, w); });
        }
        else
        {
            var act = Act(a, 42, least: 132, own: true); var open = update && !a.IsStore ? Ui.Button("Open", "Soft", () => { if (e != null) apps.Open(e); else store.Open(a); }, $"Open {a.Name}", 42) : null; if (open != null) open.MinWidth = 110;
            if (act != null) actions = Ui.Row(act, open?.At(12)); else { var t = Ui.Words("", 15); Live(a, () => t.Text = Say(a)); actions = t; }
        }
        Color? was = null; void Known(Color c) { was = c; if (cover == null) return; ground!.Background = new SolidColorBrush(c); Theme.Own(cover.Resources, c); }
        var art = Ui.Art(a, AlignmentX.Center, Known); cover = Cover(Ui.Icon(a, 72), a.Name, a.Tagline, actions, art, out ground); Known(was ?? Theme.ColorOf(a)); grow = ground; growArt = art; var s = Ui.Stack(cover); s.Margin = inside;
        if (a.IsPhone)
        {
            var words = Ui.Stack(Ui.Words("Scan with your phone", 18, bold: true), Ui.Words("It opens the store, where you install it.", 14.5, Theme.Muted, wrap: true).At(0, 4)).At(26); words.VerticalAlignment = VerticalAlignment.Center; s.Children.Add(Ui.Box(Ui.Columns("auto *", Ui.Code($"{Places.Server}/app/{a.Id}", 170), words), 20).At(0, 18));
        }
        var news = Ui.Stack(Ui.Heading(update ? $"New in {r.Name}" : "What's new", 18), Ui.Words(r.Notes, 15, Theme.Muted, wrap: true).At(0, 6), Ui.Words(Model.Day(r.Date), 13, Theme.Muted).At(0, 6)); s.Children.Add(news.At(4, 28, 0, 22));
        if (a.Releases.Count > 1)
        {
            var old = Ui.Stack(a.Releases.Skip(1).Select(o => (UIElement)Ui.Stack(Ui.Row(Ui.Words(o.Name, 14.5, bold: true), Ui.Words(Model.Day(o.Date), 13, Theme.Muted).At(12, 1)), Ui.Words(o.Notes, 14.5, Theme.Muted, wrap: true)).At(0, 12)).ToArray()); old.Visibility = older == a.Id ? Visibility.Visible : Visibility.Collapsed;
            var b = Ui.Link("Older versions", () => { var show = old.Visibility != Visibility.Visible; older = show ? a.Id : null; old.Visibility = show ? Visibility.Visible : Visibility.Collapsed; }).Named("Older versions").At(0, 12); b.HorizontalAlignment = HorizontalAlignment.Left; news.Children.Add(b); news.Children.Add(old);
        }
        var both = (store.Apps ?? []).Any(x => x.Id == a.Id) && store.PhoneApps.Any(x => x.Id == a.Id);
        s.Children.Add(Facts(("Version", here != null ? here.Name : r.Name), ("Size", a.IsPackage ? null : Model.Size(r.Size)), ("Works on", both ? "PC, phone" : a.IsPhone ? "Phone" : "PC")));
        if (a.Description != "") s.Children.Add(Ui.Stack(Ui.Heading("About", 18), Ui.Words(a.Description, 15, Theme.Muted, wrap: true).At(0, 6)).At(4, 26));
        if (a.Screenshots.Count > 0)
        {
            var strip = new ScrollViewer { Content = Ui.Row(a.Screenshots.Select((p, i) => (UIElement)Ui.Shot(p, $"{a.Name}, screenshot {i + 1}", a.IsPhone ? 340 : 240).At(i == 0 ? 0 : 12)).ToArray()), HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, FocusVisualStyle = null }.Named("Screenshots").At(4, 22);
            strip.PreviewMouseWheel += (_, w) => { w.Handled = true; scroll?.ScrollToVerticalOffset(scroll.VerticalOffset - w.Delta); }; s.Children.Add(strip);
        }
        var shown = !busy && e != null && !apps.IsHidden(e); var remove = busy || here == null || a.IsStore ? null : !a.IsPackage ? Ui.Button("Uninstall", "Red", () => AskUninstall(a), $"Uninstall {a.Name}", 38) : e?.Here is { Listed: true } ? Ui.Button("Uninstall", "Red", () => apps.Remove(e), $"Uninstall {a.Name}", 38) : null;
        if (shown || remove != null) s.Children.Add(Seldom(shown && !store.Settings.MenuMine ? PinButton(e!) : null, shown ? HideButton(e!) : null, remove).At(4, 24));
        var others = Offered().Where(x => x.Id != a.Id).Take(4).ToList(); if (others.Count == 0) return s; var t2 = new Tiles(220, 12); foreach (var o in others) t2.Children.Add(Other(o)); s.Children.Add(Ui.Heading("More of your apps", 16).At(4, 20, 0, 10)); s.Children.Add(t2.At(-6)); return s;
    }
    FrameworkElement? growArt; string? older;
    Button Other(StoreApp a)
    {
        var texts = Ui.Stack(Ui.Words(a.Name, 14.5, bold: true), Ui.Words(a.IsPhone ? "For your phone" : Say(a), 13, Theme.Muted).At(0, 1)).At(14); texts.VerticalAlignment = VerticalAlignment.Center;
        var b = new Button { Height = 64, Padding = new Thickness(6, 0, 6, 0), Content = Ui.Columns("auto *", Ui.Icon(a, 52), texts) }.Named(a.Name); b.SetResourceReference(StyleProperty, "App"); b.Click += (_, _) => { left = 0; OpenApp(a); }; return b;
    }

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
