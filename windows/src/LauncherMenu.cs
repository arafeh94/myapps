using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.Win32;

namespace MyApps;

/// <summary>
/// What the button in the corner opens. Left: the person's own apps and the pinned ones, or one long list of all apps. Right: their folders, and the way to the store and the settings.
/// It is made once and then only shown and hidden, so it is there at once. What changes meanwhile is drawn while nobody looks, and never while it moves. It comes up from behind the taskbar in one piece, and goes down behind it.
/// </summary>
sealed class LauncherMenu : Window
{
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr w, IntPtr after, int x, int y, int cx, int cy, uint how);
    [DllImport("user32.dll")] static extern IntPtr BeginDeferWindowPos(int many);
    [DllImport("user32.dll")] static extern IntPtr DeferWindowPos(IntPtr all, IntPtr w, IntPtr after, int x, int y, int cx, int cy, uint how);
    [DllImport("user32.dll")] static extern bool EndDeferWindowPos(IntPtr all);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string kind, string? name);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetLong(IntPtr w, int which);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetLong(IntPtr w, int which, IntPtr to);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr w, int what, ref int value, int size);
    /// <summary>As large as the icons on the taskbar: the rows of the long list.</summary>
    internal const double TaskbarIcon = 24;
    /// <summary>In the grid, as large as in Windows' Start.</summary>
    internal const double StartIcon = 32;
    const double Wide = 490, Column = 288, Low = 68, Over = 36;
    readonly Store store; readonly Launcher apps; readonly TextBox search; readonly StackPanel body = new() { Margin = new Thickness(9, 22, 9, 12) }; readonly ContentControl side = new() { IsTabStop = false }; readonly ScrollViewer scroll, letters; readonly LongList rows = new(270) { Margin = new Thickness(9, 12, 0, 6) }; readonly Grid all = new(), left = new(); readonly Border right; readonly PersonWindow face; readonly Slide slide; (int X, int Up, int Down, int FaceX, int FaceUp) place; IntPtr self, other;
    bool open, leaving, moving, stale = true, waiting, ended, putting; int turn; string? drawn, ways, listed; TextBlock? hello; List<(string? Letter, Entry? App)> items = []; readonly List<(Button Tile, Entry App, bool Ready)> last = [];
    /// <summary>Set by the program: opens the window at a place.</summary>
    public Action<Action<MainWindow>> OpenWindow = _ => { };
    /// <summary>It starts to go away, and it is away.</summary>
    public event Action? Going, Hidden;
    /// <summary>The left of the button and the top of the taskbar.</summary>
    public (double Left, double Top)? At;
    /// <summary>True from the first moment, false as soon as it starts to go.</summary>
    public bool IsOpen => open;
    /// <summary>When it went because another window took the keyboard, in the time of the system's messages.</summary>
    public int? LostAt { get; private set; }
    internal FrameworkElement Face => (FrameworkElement)face.Content;

    public LauncherMenu(Store store, Launcher apps, (double Left, double Top)? at)
    {
        this.store = store; this.apps = apps; At = at; Title = "My Apps menu"; Width = Wide; Height = 400; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ShowActivated = false; Topmost = true; UseLayoutRounding = true; WindowStartupLocation = WindowStartupLocation.Manual; Left = -20000; Top = 0; FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"); TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 0, ResizeBorderThickness = default, GlassFrameThickness = new Thickness(-1), CornerRadius = default, UseAeroCaptionButtons = false }); Glass.Under(this, Theme.Menu, moves: false);
        ScrollViewer Pane(object? content) { var p = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false }; p.SetResourceReference(StyleProperty, "Pane"); return p; }
        search = MainWindow.Field("Search apps", out var box, 20, 40); search.TextChanged += (_, _) => Draw(); scroll = Pane(body); letters = Pane(null); letters.Visibility = rows.Visibility = Visibility.Collapsed; rows.SetResourceReference(StyleProperty, "Pane"); rows.Above += () => search.Focus(); foreach (var e in new UIElement[] { scroll, rows, letters }) left.Children.Add(e);
        all.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Column) }); all.ColumnDefinitions.Add(new ColumnDefinition()); all.RowDefinitions.Add(new RowDefinition()); all.RowDefinitions.Add(new RowDefinition { Height = new GridLength(Low) });
        right = new Border { Child = Pane(side) }.Colour(Border.BackgroundProperty, Theme.Side); all.Children.Add(left); all.Children.Add(right.Cell(1)); all.Children.Add(new Border { Child = Foot(box) }.Colour(Border.BackgroundProperty, Theme.Foot).Cell(0, 1, 2)); Content = all; face = new PersonWindow(); slide = new Slide(Move); SourceInitialized += (_, _) => self = Behind(this, () => other); face.SourceInitialized += (_, _) => other = Behind(face, () => IntPtr.Zero);
        SizeChanged += (_, _) => Stand(); Deactivated += (_, _) =>
        {
#if TEST
            if (!Hooks.OnScreen) return; // somebody works on this PC while the tests run
#endif
            if (open) { LostAt = Environment.TickCount; Leave(); }
        };
        PreviewKeyDown += Keys; void Look() { drawn = ways = listed = null; Stale(); }
        store.Changed += Stale; store.Settings.Saved += Stale; apps.Changed += Stale; Theme.Changed += Look; Closing += (_, e) => { if (!ended && open) { e.Cancel = true; Leave(); } }; Closed += (_, _) => { ended = true; open = false; turn++; store.Changed -= Stale; store.Settings.Saved -= Stale; apps.Changed -= Stale; Theme.Changed -= Look; face.Close(); };
    }

    /// <summary>Drawn once, far off the screen and without the keyboard, so that the first click finds it ready.</summary>
    public void Warm()
    {
        if (IsLoaded || ended) return; Draw(); Show(); face.Owner = this; face.Show(); UpdateLayout(); Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => { if (!open && !leaving && !ended) Rest(); }));
    }
    void Rest() { slide.Put(0); face.Hide(); Hide(); letters.Visibility = Visibility.Collapsed; if (search.Text != "") search.Text = ""; scroll.ScrollToTop(); rows.ScrollToTop(); if (stale) Draw(); }
    public void End() { if (ended) return; ended = true; Close(); }

    public void Open()
    {
        if (open || ended) return; Warm(); open = true; var mine = ++turn; var back = leaving; leaving = false; moving = true; IsHitTestVisible = true; LostAt = null;
        if (!back) { if (stale) Draw(); Now(); Fit(); Stand(); Unseen(true); slide.Put(1); face.Greet(); Show(); face.Show(); }
#if !TEST
        Activate();
#endif
        search.Focus(); if (back) Up(); else Drawn(() => { if (turn == mine) { if (Slides) slide.Put(0); Unseen(false); Up(); } });
        void Up() { if (Slides) slide.Go(true, Come); else { slide.Put(1); Come(); } }
        void Come() { moving = false; if (stale) Draw(); apps.Look(); }
    }
    public void Leave()
    {
        if (!open) return; Shuffle.Stop(this); open = moving = false; leaving = true; IsHitTestVisible = false; var mine = ++turn; Going?.Invoke(); void Away() { if (turn != mine) return; leaving = false; Rest(); Hidden?.Invoke(); } if (Slides) slide.Go(false, Away); else Away();
    }
    /// <summary>With another screen under the taskbar it would come up through that one.</summary>
    bool Slides => Motion.On && (At is not { } a || !Monitors.Shows(place.X, place.Down + 80));
    /// <summary>When its picture is ready. Until then Windows does not show the window, or it would be empty for a moment. It is drawn where it ends: WPF leaves out what is past the edge of the screen, and that part would come up empty.</summary>
    void Drawn(Action then) { var n = 0; void Frame(object? o, EventArgs e) { if (++n < 2) return; CompositionTarget.Rendering -= Frame; then(); } CompositionTarget.Rendering += Frame; InvalidateVisual(); }
    /// <summary>Windows draws it, and nobody sees it.</summary>
    void Unseen(bool on) { var v = on ? 1 : 0; foreach (var w in new[] { self, other }) DwmSetWindowAttribute(w, 13, ref v, 4); }
    /// <summary>Under the taskbar for good, and the menu under the picture of the person that stands on its edge, also when Windows brings the window to the front. Without the effect that Windows shows for new windows, and not in Alt + Tab. It stays when the pointer is on a preview above the taskbar, where Windows hides every other window.</summary>
    static IntPtr Behind(Window w, Func<IntPtr> above)
    {
        var h = new WindowInteropHelper(w).Handle; var yes = 1; DwmSetWindowAttribute(h, 3, ref yes, 4); DwmSetWindowAttribute(h, 12, ref yes, 4); SetLong(h, -20, (IntPtr)((long)GetLong(h, -20) | 0x80));
        HwndSource.FromHwnd(h).AddHook((IntPtr _, int m, IntPtr _, IntPtr l, ref bool _) =>
        {
            if (m == 0x46 && (Marshal.ReadInt32(l, 32) & 4) == 0 && FindWindow("Shell_TrayWnd", null) is var bar && bar != IntPtr.Zero) Marshal.WriteIntPtr(l, 8, above() is var a && a != IntPtr.Zero ? a : bar); return IntPtr.Zero; // WM_WINDOWPOSCHANGING: what it stands behind
        });
        return h;
    }
    void Move(double up)
    {
        var y = (int)Math.Round(place.Down + (place.Up - place.Down) * up); var all = BeginDeferWindowPos(2); void To(IntPtr w, int x, int top) { if (all != IntPtr.Zero && w != IntPtr.Zero) all = DeferWindowPos(all, w, IntPtr.Zero, x, top, 0, 0, 0x215); }
        To(self, place.X, y); To(other, place.FaceX, y + place.FaceUp); if (all != IntPtr.Zero) EndDeferWindowPos(all); // both in one picture
    }
    /// <summary>Something changed. Open, it shows at once; hidden, when there is time; while it moves or an app is held, right after.</summary>
    void Stale()
    {
        stale = true; if (ended || moving || leaving || putting) return; if (open) { Draw(); return; } if (waiting || !IsLoaded) return; waiting = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => { waiting = false; if (stale && !open && !ended) { Draw(); } }));
    }

    /// <summary>Above the button, and never past the edge of the screen. Down, it is as far below that the taskbar covers it with the picture of the person.</summary>
    void Stand()
    {
        if (PresentationSource.FromVisual(this)?.CompositionTarget is not { } t) return; var scale = t.TransformToDevice.M11; double w = Width * scale, h = Height * scale, gap = 12 * scale, over = (face.Height / 2 - 2) * scale; (int X, int Up, int Down) p = (-20000, 0, (int)(gap + h + over));
#if TEST
        if (Hooks.OnScreen)
#endif
        if (At is { } a) { var area = SystemParameters.WorkArea; p = ((int)Math.Max(area.Left * scale + gap, Math.Min(area.Right * scale - gap - w, a.Left)), (int)(a.Top - gap - h), (int)(a.Top + over + 2)); }
        place = (p.X, p.Up, p.Down, (int)(p.X + ((Column + Wide) / 2 - face.Width / 2) * scale), -(int)over); Move(slide.At);
    }

    void Keys(object sender, KeyEventArgs e)
    {
        if (Shuffle.Takes(this, e)) return; if (e.OriginalSource is TextBox t && t != search) return; // a new name for an app
        if (e.Key == Key.Escape) { if (letters.IsVisible) Choose(false); else if (search.Text != "") search.Text = ""; else Leave(); e.Handled = true; }
        else if (e.Key == Key.Enter && search.IsKeyboardFocused) { if (search.Text.Trim() != "" && apps.Search(search.Text).FirstOrDefault() is { } a) Go(a); e.Handled = true; }
        else if (e.Key == Key.Down && search.IsKeyboardFocused) { if (rows.IsVisible) rows.To(items.FindIndex(i => i.App != null), false, true); else body.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)); e.Handled = true; }
    }
    void Go(Entry e) { apps.Open(e); Leave(); }
    void ToWindow(Action<MainWindow> then) { Leave(); OpenWindow(then); }

    UIElement Foot(Border box)
    {
        RadioButton View(string name, UIElement art, bool list) { var b = new RadioButton { Content = art, GroupName = "view", Width = 38, IsChecked = store.Settings.MenuList == list, VerticalAlignment = VerticalAlignment.Center }.Named(name); b.SetResourceReference(StyleProperty, "View"); b.Checked += (_, _) => { if (store.Settings.MenuList == list) return; store.Settings.MenuList = list; store.Settings.Save(); }; return b; }
        var way = new Button { Content = "My Apps", Padding = new Thickness(0, 0, 20, 0) }.Named("Open My Apps"); way.SetResourceReference(StyleProperty, "Quiet"); way.Click += (_, _) => ToWindow(_ => { }); var line = new Border { Width = 1, Height = 28 }.Colour(Border.BackgroundProperty, Theme.Edge);
        box.VerticalAlignment = VerticalAlignment.Center; box.Width = 256; return Ui.Columns("auto auto auto auto *", box.At(16, 0, 28), View("Icons", Ui.AppsArt(16), false), View("List", Ui.Line("list", 1.8), true).At(4), line.At(5), way);
    }

    FrameworkElement Head(string text, Action<MainWindow>? to)
    {
        var h = Ui.Heading(text, 14); if (to == null) return h.At(15, 0, 0, 4);
        var b = Ui.Plain(h, text, () => ToWindow(to)).At(15, 0, 0, 4); b.HorizontalAlignment = HorizontalAlignment.Left; return b;
    }
    // What is shown, as text: when it is the same as before, nothing is drawn again.
    string Of(IEnumerable<Entry> l) => string.Join("|", l.Select(e => $"{e.Key} {e.Name} {(e.Own is { } a ? $"{store.StatusOf(a)} {a.Latest.Code} {a.Icon}" : e.Here!.Icon)}"));
    void Draw()
    {
        if (ended) return; stale = true; if (Shuffle.In(this)) return; /* when the app is let go */ stale = false; var words = search.Text.Trim(); var v = store.Settings; var list = v.MenuList;
        var w = $"{v.MenuStore} {store.Updates.Count}"; if (w != ways) { ways = w; side.Content = Ways(); }
        if (words == "" || !list) Icons(words);
        if (list) List(words); if (!list || words != "") letters.Visibility = Visibility.Collapsed;
        rows.Visibility = list && !letters.IsVisible ? Visibility.Visible : Visibility.Collapsed; scroll.Visibility = list ? Visibility.Collapsed : Visibility.Visible;
        if (words == "" || !IsLoaded) Fit(); // the menu does not jump while somebody types
    }
    void Icons(string words)
    {
        var v = store.Settings; void Section(UIElement e) => body.Children.Add(e); void Gap() { if (body.Children.Count == 0) return; var l = (FrameworkElement)body.Children[body.Children.Count - 1]; l.Margin = new Thickness(0, 0, l.Margin.Right, 16); }
        if (words != "")
        {
            var l = apps.Search(words).Take(16).ToList(); if (!New(ref drawn, $"search {words} {Of(l)}")) return; Back(); last.Clear(); body.Children.Clear(); Section(l.Count == 0 ? None(words).At(15, 0, 6) : Board(l)); return;
        }
        var (mine, pinned, recent, all) = Sections(); if (!New(ref drawn, all)) return; Back(); last.Clear(); body.Children.Clear();
        if (mine.Count > 0) { Section(Head(Launcher.Mine, w => w.GoGroup(Launcher.Mine))); Section(Movable(mine, false)); Gap(); }
        Section(Head("Pinned", w => w.GoShows()));
        if (!apps.PinsReady) { var t = new WrapPanel { Margin = new Thickness(0, 0, -6, 0) }; for (var i = 0; i < v.Pins.Count; i++) t.Children.Add(Ui.Waiting(78, 52).At(6, 6, 6, 6)); Section(t); }
        else if (pinned.Count > 0) Section(Movable(pinned, true));
        else
        {
            var b = new Button { Content = "All apps", Width = 132, Height = 38, HorizontalAlignment = HorizontalAlignment.Center }.Named("All apps").At(0, 12, 0, 12); b.SetResourceReference(StyleProperty, "Wide"); b.Click += (_, _) => ToWindow(w => w.GoGroup(Launcher.Everything));
            var hint = Ui.Words("Right click an app there\nand choose Pin.", 13, Theme.Muted); hint.TextAlignment = TextAlignment.Center; hint.HorizontalAlignment = HorizontalAlignment.Center; Section(Ui.Stack(b, hint));
        }
        if (recent.Count > 0) { Gap(); Section(Head("Recent", null)); Section(Board(recent, true)); Now(); }
    }
    (List<Entry> Mine, List<Entry> Pinned, List<Entry> Recent, string All) Sections()
    {
        var v = store.Settings; var mine = v.MenuMine ? apps.In(Launcher.Mine) : []; var pinned = apps.PinnedApps.Where(e => !v.MenuMine || e.Own == null).ToList(); var recent = v.MenuRecent ? apps.Recent : []; return (mine, pinned, recent, $"{Of(mine)}\n{apps.PinsReady} {v.Pins.Count} {Of(pinned)}\n{Of(recent)}");
    }
    /// <summary>A section whose apps can change places. The tiles are there already when the new order is kept, so it is not drawn again.</summary>
    WrapPanel Movable(List<Entry> l, bool pins)
    {
        var t = Board(l); _ = new Shuffle(t, (from, to) => { var same = drawn == Sections().All; var e = l[from]; l.RemoveAt(from); l.Insert(to, e); putting = true; apps.Move(pins, l, e); putting = false; if (same) drawn = Sections().All; }, () => { if (stale) Draw(); }); return t;
    }
    static bool New(ref string? was, string now) { if (was == now) return false; was = now; return true; }
    static TextBlock None(string words) => Ui.Words($"No app matches \"{words}\".", 14.5, Theme.Muted, wrap: true);
    /// <summary>All apps from A to Z under their letters, or what was searched for.</summary>
    void List(string words)
    {
        var l = words != "" ? apps.Search(words) : apps.In(Launcher.Everything); if (!New(ref listed, $"{words} {Of(l)}")) return; Back(); items = [];
        if (words != "") foreach (var e in l) items.Add((null, e)); else foreach (var g in l.GroupBy(e => LongList.Letter(e.Name)).OrderBy(g => g.Key != "#")) { items.Add((g.Key, null)); foreach (var e in g) items.Add((null, e)); }
        var now = items; rows.Set(Math.Max(l.Count == 0 && words != "" ? 1 : 0, now.Count), i => now.Count > 0 && now[i].Letter != null ? 32 : 40, i => now.Count == 0 ? None(words).At(15) : now[i].App is { } e ? Row(e) : LetterRow(now[i].Letter!), words != ""); if (letters.IsVisible) Choose(true);
    }
    Button Row(Entry e)
    {
        var ready = Ready(e); var name = Ui.Words(e.Name, 14).At(14, 0, 8); name.VerticalAlignment = VerticalAlignment.Center; var b = new Button { Padding = new Thickness(14, 0, 8, 0), Content = Ui.Columns("auto * auto", Sign(e), name, ready ? new Border { Width = 9, Height = 9, CornerRadius = new CornerRadius(4.5), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center }.Colour(Border.BackgroundProperty, Theme.Accent) : null) }.Named(e.Name + (ready ? ", update ready" : "")); b.SetResourceReference(StyleProperty, "App"); b.Click += (_, _) => Go(e); Right(b, e, null); return b;
    }
    Button LetterRow(string letter)
    {
        var t = Ui.Words(letter, 13, Theme.Accent, true).At(4); t.VerticalAlignment = VerticalAlignment.Center; var b = new Button { Padding = new Thickness(11, 0, 8, 0), Content = t }.Named($"{letter}, choose a letter"); b.SetResourceReference(StyleProperty, "App"); b.Click += (_, _) => Choose(true); return b;
    }
    /// <summary>All letters at once, to jump to one.</summary>
    void Choose(bool on)
    {
        if (on)
        {
            var have = items.Where(i => i.Letter != null).Select(i => i.Letter!).ToList(); var t = new WrapPanel { Width = 260, Margin = new Thickness(14, 20, 0, 12) };
            foreach (var c in new[] { "#" }.Concat(Enumerable.Range('A', 26).Select(c => ((char)c).ToString())).Concat(have).Distinct()) { var name = Ui.Words(c, 16, have.Contains(c) ? Theme.Text : Theme.Muted, true); name.HorizontalAlignment = HorizontalAlignment.Center; if (!have.Contains(c)) name.Opacity = .45; var b = new Button { Width = 52, Height = 48, Content = name, IsEnabled = have.Contains(c) }.Named("Go to " + c); b.SetResourceReference(StyleProperty, "App"); b.Click += (_, _) => { Choose(false); rows.To(items.FindIndex(i => i.Letter == c), true, true); }; t.Children.Add(b); }
            letters.Content = t;
        }
        letters.Visibility = on ? Visibility.Visible : Visibility.Collapsed; rows.Visibility = on ? Visibility.Collapsed : Visibility.Visible; UpdateLayout(); if (on) ((UIElement)letters.Content).MoveFocus(new TraversalRequest(FocusNavigationDirection.First)); else Back();
    }
    /// <summary>What depends on the time of the day.</summary>
    void Now()
    {
        if (hello != null) hello.Text = Hello(DateTime.Now.Hour); foreach (var (b, e, ready) in last) b.Named(e.Name + (ready ? ", update ready" : "") + ", " + Launcher.Ago(apps.LastOf(e), DateTime.UtcNow));
    }
    /// <summary>A fifth higher than the higher side needs, so there is room for more pins, and the same in both views.</summary>
    void Fit()
    {
        body.Measure(new Size(Column, double.PositiveInfinity)); side.Measure(new Size(Wide - Column, double.PositiveInfinity)); var high = Math.Min(Math.Max(320, Room - 24 - Over), Math.Ceiling((Math.Max(body.DesiredSize.Height, side.DesiredSize.Height) + Low) * 1.2)); if (high != Height) Height = high;
    }
    /// <summary>How high the free part of the screen is. When more is in the menu, its left side scrolls.</summary>
#if TEST
    public static double Room = 1000;
#else
    static double Room => SystemParameters.WorkArea.Height;
#endif
    /// <summary>The list was drawn again under the keyboard: typing goes on in the search.</summary>
    void Back() => Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => { if (open && !IsKeyboardFocusWithin) search.Focus(); }));

    WrapPanel Board(IEnumerable<Entry> l, bool last = false) { var t = new WrapPanel { Margin = new Thickness(0, 0, -6, 0) }; /* whole pixels at 175% make three tiles a little wider than 270 */ foreach (var e in l) t.Children.Add(Tile(e, last)); return t; }
    FrameworkElement Sign(Entry e, double size = TaskbarIcon) => Ui.Icon(e, size, VisualTreeHelper.GetDpi(this).DpiScaleX);
    /// <summary>On a screen with another scale the icons are made again for its pixels.</summary>
    protected override void OnDpiChanged(DpiScale was, DpiScale now) { base.OnDpiChanged(was, now); drawn = listed = null; Stand(); Stale(); }
    bool Ready(Entry e) => e.Own != null && store.StatusOf(e.Own) == Status.UpdateReady;
    static Grid Marked(FrameworkElement icon, bool ready) { var g = new Grid { HorizontalAlignment = HorizontalAlignment.Center, Children = { icon } }; if (ready) g.Children.Add(new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -4, -4, 0) }.Colour(Border.BackgroundProperty, Theme.Accent)); return g; }
    FrameworkElement Tile(Entry e, bool recent)
    {
        var ready = Ready(e); var name = Ui.Words(e.Name, 12); name.HorizontalAlignment = HorizontalAlignment.Center;
        var b = new Button { Width = 90, Height = 72, Padding = new Thickness(1, 10, 1, 0), Content = Ui.Stack(Marked(Sign(e, StartIcon), ready), name.At(0, 5)) }.Named(e.Name + (ready ? ", update ready" : "")); b.SetResourceReference(StyleProperty, "Tile"); b.Click += (_, _) => Go(e); Right(b, e, recent ? () => apps.NotRecent(e) : null); if (recent) last.Add((b, e, ready)); return b;
    }
    void Right(Button b, Entry e, Action? forget) => AppMenu.On(b, e.Name, () => AppMenu.Of(store, apps, e, () => Go(e), a => ToWindow(w => { w.Go(Place.Updates); _ = store.Install(a); }), a => ToWindow(w => w.AskUninstall(a)), () => { apps.Remove(e); Leave(); }, () => apps.Hide(e), () => AppMenu.Rename(b, apps, e), forget, list: "Recent"));

    static readonly (string Name, string Shape, string Folder)[] folders = [("Desktop", "desk", "shell:Desktop"), ("Documents", "doc", "shell:Personal"), ("Downloads", "folder", "shell:Downloads"), ("Pictures", "picture", "shell:My Pictures"), ("Terminal", "terminal", ""), ("Videos", "video", "shell:My Video"), ("This PC", "pc", "shell:MyComputerFolder")];
    StackPanel Ways()
    {
        Button Way(string name, UIElement art, Action go, string? say = null, UIElement? end = null)
        {
            var text = Ui.Words(name, 14).At(16); text.VerticalAlignment = VerticalAlignment.Center; var b = new Button { Height = 38, Padding = new Thickness(10, 0, 9, 0), Content = Ui.Columns("auto * auto", new Grid { Width = 20, Height = 20, Children = { art } }, text, end) }.Named(say ?? name); b.SetResourceReference(StyleProperty, "App"); b.Click += (_, _) => go(); return b;
        }
        hello = Ui.Heading(Hello(DateTime.Now.Hour), 14).At(0, 48, 0, 8); hello.HorizontalAlignment = HorizontalAlignment.Center; var s = Ui.Stack(hello); s.Margin = new Thickness(12, 0, 12, 12);
        foreach (var f in folders) s.Children.Add(Way(f.Name, Ui.Line(f.Shape, 1.6), () => { if (f.Folder == "") Terminal(); else Folder(f.Folder); Leave(); })); s.Children.Add(Ui.Rule().At(8, 7, 8, 8));
        if (store.Settings.MenuStore)
        {
            s.Children.Add(Way("Store", Ui.Line("bag", 1.8), () => ToWindow(w => w.Go(Place.Store)))); var n = store.Updates.Count; s.Children.Add(Way("Updates", Ui.Line("updates", 2), () => ToWindow(w => w.Go(Place.Updates)), n > 0 ? $"Updates, {n} ready" : null, n > 0 ? Ui.Count(n) : null));
        }
        s.Children.Add(Way("Settings", Ui.SettingsArt(), () => ToWindow(w => w.Go(Place.Settings)))); return s;
    }
    public static string Hello(int hour) => hour is >= 5 and < 12 ? "Good morning" : hour is >= 12 and < 18 ? "Good afternoon" : "Good evening";
    /// <summary>Windows Terminal with the person's own profile, in their folder; PowerShell where it is not installed. Never as administrator.</summary>
    static void Terminal()
    {
#if TEST
        File.AppendAllText(Path.Combine(Environment.GetEnvironmentVariable("MYAPPS_TEST_ROOT")!, "shown.txt"), "terminal\n");
#else
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        System.Threading.Tasks.Task.Run(() =>
        {
            foreach (var (exe, more) in new[] { ("wt.exe", $"-d \"{home}\""), ("powershell.exe", "") }) try { using (Process.Start(new ProcessStartInfo(exe, more) { UseShellExecute = true, WorkingDirectory = home })) { } return; } catch (System.ComponentModel.Win32Exception e) { Log.Write(e); }
        });
#endif
    }
    /// <summary>By its name and not through explorer.exe, so that it opens at once in the program Windows opens folders with, such as Atlas.</summary>
    static void Folder(string name)
    {
#if TEST
        File.AppendAllText(Path.Combine(Environment.GetEnvironmentVariable("MYAPPS_TEST_ROOT")!, "shown.txt"), name + "\n");
#else
        System.Threading.Tasks.Task.Run(() => { try { using (Process.Start(new ProcessStartInfo(name) { UseShellExecute = true })) { } } catch (System.ComponentModel.Win32Exception e) { Log.Write(e); } });
#endif
    }
}

/// <summary>The person's picture from Windows. It stands over the edge of the menu, where a window with glass can't draw, so it is a small window of its own.</summary>
sealed class PersonWindow : Window
{
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetLong(IntPtr w, int which);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetLong(IntPtr w, int which, IntPtr to);
    [DllImport("secur32.dll", CharSet = CharSet.Unicode)] static extern bool GetUserNameEx(int kind, StringBuilder name, ref uint size);
    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)] static extern int NetUserGetInfo(string? server, string user, int level, out IntPtr info);
    [DllImport("netapi32.dll")] static extern int NetApiBufferFree(IntPtr info);
    /// <summary>"Full name" of an account of this PC. Windows only gives the other one for accounts of a company.</summary>
    static string FullName()
    {
        if (NetUserGetInfo(null, Environment.UserName, 10, out var p) != 0 || p == IntPtr.Zero) return ""; try { return Marshal.PtrToStringUni(Marshal.ReadIntPtr(p, 3 * IntPtr.Size)) ?? ""; } finally { NetApiBufferFree(p); }
    }
    /// <summary>The first letter of the first name that there is.</summary>
    internal static string Letter(params string[] names) => names.Select(n => n.Trim()).FirstOrDefault(n => n != "") is { } n ? n.Substring(0, char.IsSurrogatePair(n, 0) ? 2 : 1).ToUpper(System.Globalization.CultureInfo.CurrentCulture) : "";

    readonly TextBlock? letter; readonly string own = "";
    /// <summary>The first letter of the name in the My Apps account, while signed in: the same as in the title bar. Windows may know another name.</summary>
    public static Func<string?>? Account;
    public void Greet() { if (letter != null) letter.Text = Account?.Invoke() is { Length: > 0 } a ? a : own; }

    public PersonWindow()
    {
        Title = "My Apps person"; Width = Height = 74; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; AllowsTransparency = true; Background = Brushes.Transparent; ShowActivated = false; ShowInTaskbar = false; Topmost = true; IsHitTestVisible = false; Focusable = false; WindowStartupLocation = WindowStartupLocation.Manual; Left = -20000; Top = 0; FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        var (name, picture) = Person(); var inner = new Border { CornerRadius = new CornerRadius(32), Margin = new Thickness(3) }; if (picture != null) inner.Background = new ImageBrush(picture) { Stretch = Stretch.UniformToFill };
        else { inner.Background = new SolidColorBrush(Color.FromRgb(0x72, 0x62, 0xCA)); inner.Child = letter = new TextBlock { Text = own = name, FontSize = 25, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; }
        Content = new Border { Width = 70, Height = 70, CornerRadius = new CornerRadius(35), Background = new SolidColorBrush(Color.FromArgb(0xE6, 255, 255, 255)), Child = inner };
        SourceInitialized += (_, _) => { var h = new WindowInteropHelper(this).Handle; SetLong(h, -20, (IntPtr)((long)GetLong(h, -20) | 0x08000000 | 0x80 | 0x20)); }; // it never takes the keyboard or a click
    }
    /// <summary>The grey person that Windows shows for somebody without a picture. Windows also saves copies of it for an account, in other sizes, so the pictures are compared and not the names.</summary>
    static IEnumerable<BitmapSource> Defaults()
    {
        foreach (var n in new[] { "user.png", "user-192.png", "guest.png" })
        {
            var f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Microsoft\User Account Pictures", n); BitmapImage? i = null;
            try { if (File.Exists(f)) { i = new BitmapImage(); i.BeginInit(); i.CacheOption = BitmapCacheOption.OnLoad; i.UriSource = new Uri(f); i.EndInit(); } } catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException) { Log.Write(e); i = null; }
            if (i != null) yield return i;
        }
    }
    internal static bool Nobody(BitmapSource picture, IEnumerable<BitmapSource> defaults)
    {
        const int n = 24; static byte[] Small(BitmapSource s) { var c = new FormatConvertedBitmap(new TransformedBitmap(s, new ScaleTransform((double)n / s.PixelWidth, (double)n / s.PixelHeight)), PixelFormats.Gray8, null, 0); var p = new byte[n * n]; c.CopyPixels(new Int32Rect(0, 0, Math.Min(n, c.PixelWidth), Math.Min(n, c.PixelHeight)), p, n, 0); return p; }
        var mine = Small(picture); return defaults.Any(d => Small(d).Zip(mine, (a, b) => Math.Abs(a - b)).Average() < 10);
    }
    static (string Letter, BitmapSource? Picture) Person()
    {
#if TEST
        return ("M", null); // nothing of the person at this PC belongs in a test
#else
        uint size = 256; var b = new StringBuilder((int)size); var letter = Letter(GetUserNameEx(3, b, ref size) ? b.ToString() : "", FullName(), Environment.UserName);
        try
        {
            using var me = System.Security.Principal.WindowsIdentity.GetCurrent(); using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64); using var k = root.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\AccountPicture\Users\{me.User}");
            var file = new[] { "Image192", "Image240", "Image208", "Image96" }.Select(x => k?.GetValue(x) as string).FirstOrDefault(f => f != null && File.Exists(f)); if (file == null) return (letter, null);
            var i = new BitmapImage(); i.BeginInit(); i.CacheOption = BitmapCacheOption.OnLoad; i.DecodePixelWidth = 192; i.UriSource = new Uri(file); i.EndInit(); i.Freeze(); return (letter, Nobody(i, Defaults()) ? null : i);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException) { Log.Write(e); return (letter, null); }
#endif
    }
}
