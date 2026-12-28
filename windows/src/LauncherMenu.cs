using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace MyApps;

/// <summary>What the button next to Start opens: search, the person's own apps, the pinned ones, and the way to the rest.</summary>
sealed class LauncherMenu : Window
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr w, int what, ref int value, int size);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr w, IntPtr after, int x, int y, int cx, int cy, uint how);
    readonly Store store; readonly Launcher apps; readonly TextBox search; readonly StackPanel body = new(); readonly ScrollViewer scroll; readonly (double Middle, double Top)? anchor; bool closing;
    /// <summary>Set by the program: opens the window at a place.</summary>
    public Action<Action<MainWindow>> OpenWindow = _ => { };

    public LauncherMenu(Store store, Launcher apps, (double Middle, double Top)? anchor)
    {
        this.store = store; this.apps = apps; this.anchor = anchor; Title = "My Apps menu"; Width = 920; SizeToContent = SizeToContent.Height; MaxHeight = Math.Max(420, SystemParameters.WorkArea.Height - 24); WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true; UseLayoutRounding = true; WindowStartupLocation = WindowStartupLocation.Manual; Left = -20000; Top = 0; FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"); TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        this.Colour(BackgroundProperty, Theme.Background); search = MainWindow.Field("Search apps", out var box, 20, 40); search.TextChanged += (_, _) => Draw(); scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false }; scroll.SetResourceReference(StyleProperty, "Over");
        var g = new Grid(); foreach (var h in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto }) g.RowDefinitions.Add(new RowDefinition { Height = h }); g.Children.Add(box.At(32, 27, 32, 0)); g.Children.Add(scroll.Cell(0, 1)); g.Children.Add(Foot().Cell(0, 2)); Content = g;
        SourceInitialized += (_, _) => { var round = 2; DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 33, ref round, 4); }; SizeChanged += (_, _) => Stand();
        Closing += (_, _) => closing = true; Deactivated += (_, _) =>
        {
#if TEST
            if (!Hooks.OnScreen) return; // somebody works on this PC while the tests run
#endif
            Leave();
        }; PreviewKeyDown += Keys; Loaded += (_, _) => search.Focus(); store.Changed += Draw; apps.Changed += Draw; Theme.Changed += Draw; Closed += (_, _) => { store.Changed -= Draw; apps.Changed -= Draw; Theme.Changed -= Draw; };
        apps.Look(); Draw();
#if TEST
        if (Hooks.OnScreen) ShowActivated = false; else Hooks.Hide(this);
#endif
    }

    /// <summary>Above the taskbar, in the middle over Start, and never past the edge of the screen.</summary>
    void Stand()
    {
#if TEST
        if (!Hooks.OnScreen) return;
#endif
        if (anchor is not { } a || PresentationSource.FromVisual(this)?.CompositionTarget is not { } t) return; var scale = t.TransformToDevice.M11; var area = SystemParameters.WorkArea; double w = ActualWidth * scale, h = ActualHeight * scale, gap = 12 * scale;
        SetWindowPos(new WindowInteropHelper(this).Handle, IntPtr.Zero, (int)Math.Max(area.Left * scale + gap, Math.Min(area.Right * scale - gap - w, a.Middle - w / 2)), (int)(a.Top - gap - h), 0, 0, 0x15);
    }
    public void Leave() { if (closing) return; closing = true; Close(); }

    void Keys(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { if (search.Text != "") search.Text = ""; else Leave(); e.Handled = true; }
        else if (e.Key == Key.Enter && search.IsKeyboardFocused) { if (apps.Search(search.Text).FirstOrDefault() is { } a) Go(a); e.Handled = true; }
        else if (e.Key == Key.Down && search.IsKeyboardFocused) { body.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)); e.Handled = true; }
    }
    void Go(Entry e) { apps.Open(e); Leave(); }
    void ToWindow(Action<MainWindow> then) { Leave(); OpenWindow(then); }

    UIElement Foot()
    {
        Button Flat(string text, string name, string colour, Action click) { var b = Ui.Button(text, "Plain", click, name); b.FontSize = 14; b.VerticalAlignment = VerticalAlignment.Center; return b.Colour(ForegroundProperty, colour); }
        var open = Flat("Open My Apps", "Open My Apps", Theme.Text, () => ToWindow(_ => { })); open.FontWeight = FontWeights.SemiBold; open.HorizontalAlignment = HorizontalAlignment.Left; var n = store.Updates.Count; var updates = n == 0 ? null : Flat(n == 1 ? "1 update" : $"{n} updates", "Updates", Theme.Accent, () => ToWindow(w => w.Go(Place.Updates))); if (updates != null) updates.FontWeight = FontWeights.SemiBold;
        var right = store.Settings.MenuStore ? Ui.Row(updates?.At(0, 0, 26), Flat("Store", "Store", Theme.Text, () => ToWindow(w => w.Go(Place.Store))).At(0, 0, 26), Flat("Settings", "Settings", Theme.Text, () => ToWindow(w => w.Go(Place.Settings)))) : Ui.Row(Flat("Settings", "Settings", Theme.Text, () => ToWindow(w => w.Go(Place.Settings))));
        return new Border { Height = 60, BorderThickness = new Thickness(0, 1, 0, 0), Child = Ui.Columns("* auto", open, right).At(48, 0, 48) }.Colour(Border.BorderBrushProperty, Theme.Line);
    }

    void Draw()
    {
        if (closing) return; Back(); body.Children.Clear(); body.Margin = new Thickness(32, 20, 32, 14); var words = search.Text.Trim(); var v = store.Settings; if (Content is Grid { Children.Count: 3 } g) { g.Children.RemoveAt(2); g.Children.Add(Foot().Cell(0, 2)); }
        body.MinHeight = words != "" ? Math.Max(body.MinHeight, body.ActualHeight) : 0; // the menu does not jump while somebody types
        if (words != "") { var l = apps.Search(words); if (l.Count == 0) body.Children.Add(Ui.Words($"No app matches \"{words}\".", 14.5, Theme.Muted, wrap: true).At(16, 8)); else body.Children.Add(Board(l.Take(24))); return; }
        var some = false; var mine = v.MenuMine ? apps.In(Launcher.Mine) : []; var pinned = v.MenuPinned ? apps.PinnedApps.Where(e => !v.MenuMine || e.Own == null).ToList() : [];
        FrameworkElement Head(string text, bool first) { var h = Ui.Heading(text, 15).At(16); h.VerticalAlignment = VerticalAlignment.Center; var row = Ui.Columns("* auto", h, first ? Ui.Button("All apps", "Soft", () => ToWindow(w => w.GoGroup(Launcher.Everything)), "All apps", 28) : null); row.Height = 30; return row.At(0, 0, 0, 8); }
        if (mine.Count > 0) { body.Children.Add(Head("My apps", true)); body.Children.Add(Board(mine)); }
        some = v.MenuPinned && (pinned.Count > 0 || !apps.PinsReady); if (mine.Count > 0 && some) body.Children.Add(Ui.Rule().At(16, 10, 16, 12));
        if (some || mine.Count == 0) body.Children.Add(Head(some ? "Pinned" : "", mine.Count == 0));
        if (!apps.PinsReady && some) { var t = new Tiles(98, 9); for (var i = 0; i < v.Pins.Count; i++) t.Children.Add(Ui.Waiting(80)); body.Children.Add(t); }
        else if (pinned.Count > 0) body.Children.Add(Board(pinned)); else if (v.MenuPinned && mine.Count == 0) body.Children.Add(Ui.Words("Right-click an app and pin it, and it shows here.", 14, Theme.Muted, wrap: true).At(16, 4, 0, 8));
    }
    /// <summary>The list was drawn again under the keyboard: typing goes on in the search.</summary>
    void Back() => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, new Action(() => { if (!closing && !IsKeyboardFocusWithin) search.Focus(); }));
    Tiles Board(IEnumerable<Entry> l) { var t = new Tiles(98, 9, 4); foreach (var e in l) t.Children.Add(Tile(e)); return t; }
    FrameworkElement Tile(Entry e)
    {
        var name = Ui.Words(e.Name, 12.5).At(2, 7, 2); name.HorizontalAlignment = HorizontalAlignment.Center; var icon = Ui.Icon(e, 44); icon.HorizontalAlignment = HorizontalAlignment.Center; var picture = new Grid(); picture.Children.Add(icon); var ready = e.Own != null && store.StatusOf(e.Own) == Status.UpdateReady;
        if (ready) picture.Children.Add(new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(56, -2, 0, 0) }.Colour(Border.BackgroundProperty, Theme.Accent));
        var b = new Button { Height = 86, Padding = new Thickness(2, 0, 2, 0), Content = Ui.Stack(picture, name) }.Named(ready ? $"{e.Name}, update ready" : e.Name); b.SetResourceReference(StyleProperty, "App"); b.Click += (_, _) => Go(e);
        AppMenu.On(b, e.Name, () => AppMenu.Of(store, apps, e, () => Go(e), a => ToWindow(w => { w.Go(Place.Updates); _ = store.Install(a); }), a => ToWindow(w => w.AskUninstall(a)), () => { apps.Remove(e); Leave(); }, () => apps.Hide(e))); return b;
    }
}
