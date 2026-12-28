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

/// <summary>What the button in the corner opens. Left: the person's own apps, the pinned ones and the last opened ones. Right: their folders, and the way to the store and the settings.</summary>
sealed class LauncherMenu : Window
{
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr w, IntPtr after, int x, int y, int cx, int cy, uint how);
    const double Wide = 640, Column = 404, Low = 72, Over = 38;
    readonly Store store; readonly Launcher apps; readonly TextBox search; readonly StackPanel body = new() { Margin = new Thickness(22, 24, 18, 16) }; readonly ContentControl side = new() { IsTabStop = false }; readonly ScrollViewer scroll; readonly Grid all = new(); readonly PersonWindow face; readonly (double Left, double Top)? anchor; bool closing;
    /// <summary>Set by the program: opens the window at a place.</summary>
    public Action<Action<MainWindow>> OpenWindow = _ => { };
    /// <summary>It is going away. From now on the button opens a new one.</summary>
    public event Action? Going;
    internal FrameworkElement Face => (FrameworkElement)face.Content;

    public LauncherMenu(Store store, Launcher apps, (double Left, double Top)? anchor)
    {
        this.store = store; this.apps = apps; this.anchor = anchor; Title = "My Apps menu"; Width = Wide; Height = 400; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true; UseLayoutRounding = true; WindowStartupLocation = WindowStartupLocation.Manual; Left = -20000; Top = 0; FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"); TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 0, ResizeBorderThickness = default, GlassFrameThickness = new Thickness(-1), CornerRadius = default, UseAeroCaptionButtons = false }); Glass.Under(this, Theme.Menu, moves: false);
        search = MainWindow.Field("Search apps", out var box, 20, 40); search.TextChanged += (_, _) => Draw(); scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false }; scroll.SetResourceReference(StyleProperty, "Over");
        all.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Column) }); all.ColumnDefinitions.Add(new ColumnDefinition()); all.RowDefinitions.Add(new RowDefinition()); all.RowDefinitions.Add(new RowDefinition { Height = new GridLength(Low) });
        all.Children.Add(scroll); all.Children.Add(new Border { Child = side }.Colour(Border.BackgroundProperty, Theme.Side).Cell(1)); all.Children.Add(new Border { Child = Foot(box) }.Colour(Border.BackgroundProperty, Theme.Foot).Cell(0, 1, 2)); Content = all; face = new PersonWindow();
        SizeChanged += (_, _) => Stand();
        Closing += (_, _) => Gone(); Deactivated += (_, _) =>
        {
#if TEST
            if (!Hooks.OnScreen) return; // somebody works on this PC while the tests run
#endif
            Leave();
        };
        PreviewKeyDown += Keys; Loaded += (_, _) => { search.Focus(); face.Owner = this; face.Show(); Stand(); Enter(); }; store.Changed += Draw; apps.Changed += Draw; Theme.Changed += Draw; Closed += (_, _) => { store.Changed -= Draw; apps.Changed -= Draw; Theme.Changed -= Draw; };
        apps.Look(); Draw();
#if TEST
        if (Hooks.OnScreen) ShowActivated = false; else Hooks.Hide(this);
#endif
    }

    /// <summary>Above the button, and never past the edge of the screen.</summary>
    void Stand()
    {
#if TEST
        if (!Hooks.OnScreen) return;
#endif
        if (anchor is not { } a || PresentationSource.FromVisual(this)?.CompositionTarget is not { } t) return; var scale = t.TransformToDevice.M11; var area = SystemParameters.WorkArea; double w = ActualWidth * scale, h = ActualHeight * scale, gap = 12 * scale;
        int x = (int)Math.Max(area.Left * scale + gap, Math.Min(area.Right * scale - gap - w, a.Left)), y = (int)(a.Top - gap - h); SetWindowPos(new WindowInteropHelper(this).Handle, IntPtr.Zero, x, y, 0, 0, 0x15);
        if (face.IsLoaded) SetWindowPos(new WindowInteropHelper(face).Handle, IntPtr.Zero, (int)(x + ((Column + Wide) / 2 - face.Width / 2) * scale), (int)(y + (2 - face.Height / 2) * scale), 0, 0, 0x15);
    }
    /// <summary>The rows come up one after the other. They are there from the first moment.</summary>
    void Enter()
    {
        for (var i = 0; i < body.Children.Count; i++) Motion.Rise((FrameworkElement)body.Children[i], 18 + i * 7, Motion.Menu, Math.Min(i * 24, 140));
        if (side.Content is StackPanel s) for (var i = 0; i < s.Children.Count; i++) Motion.Rise((FrameworkElement)s.Children[i], 14 + i * 2, Motion.Menu, Math.Min(i * 12, 140)); Motion.Rise(Face, 16, Motion.Menu);
    }
    void Gone() { if (closing) return; closing = true; Going?.Invoke(); }
    public void Leave() { if (closing) return; Gone(); IsHitTestVisible = false; Motion.Leave(Face, () => { }); Motion.Leave(all, Close); }

    void Keys(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { if (search.Text != "") search.Text = ""; else Leave(); e.Handled = true; }
        else if (e.Key == Key.Enter && search.IsKeyboardFocused) { if (search.Text.Trim() != "" && apps.Search(search.Text).FirstOrDefault() is { } a) Go(a); e.Handled = true; }
        else if (e.Key == Key.Down && search.IsKeyboardFocused) { body.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)); e.Handled = true; }
    }
    void Go(Entry e) { apps.Open(e); Leave(); }
    void ToWindow(Action<MainWindow> then) { Leave(); OpenWindow(then); }

    UIElement Foot(Border box)
    {
        RadioButton View(string name, UIElement art, bool list)
        {
            var b = new RadioButton { Content = art, GroupName = "view", IsChecked = store.Settings.MenuList == list, VerticalAlignment = VerticalAlignment.Center }.Named(name); b.SetResourceReference(StyleProperty, "View"); b.Checked += (_, _) => { if (store.Settings.MenuList == list) return; store.Settings.MenuList = list; store.Settings.Save(); Draw(); }; return b;
        }
        var line = new Border { Width = 1, Height = 28 }.Colour(Border.BackgroundProperty, Theme.Edge); var open = Ui.Button("My Apps", "Bare", () => ToWindow(_ => { }), "Open My Apps", 40); open.MinWidth = 0; open.Padding = new Thickness(12, 0, 12, 0); open.FontWeight = FontWeights.SemiBold; open.VerticalAlignment = VerticalAlignment.Center;
        box.VerticalAlignment = VerticalAlignment.Center; return Ui.Columns("* auto auto auto auto", box.At(22, 0, 46), View("Icons", Ui.AppsArt(16), false), View("List", Ui.Line("list", 1.8), true).At(6), line.At(12, 0, 10), open).At(0, 0, 18);
    }

    FrameworkElement Head(string text, Action<MainWindow>? to)
    {
        var h = Ui.Heading(text, 15); if (to == null) return h.At(6, 0, 0, 10);
        var b = Ui.Plain(Ui.Row(h, Ui.Line("more", 1.8).At(9, 2)), text, () => ToWindow(to)).At(6, 0, 0, 10); b.HorizontalAlignment = HorizontalAlignment.Left; return b.Colour(ForegroundProperty, Theme.Text);
    }
    void Draw()
    {
        if (closing) return; Back(); body.Children.Clear(); var words = search.Text.Trim(); var v = store.Settings; side.Content = Ways();
        void Section(UIElement e) => body.Children.Add(e); void Gap() { if (body.Children.Count > 0) ((FrameworkElement)body.Children[body.Children.Count - 1]).Margin = new Thickness(0, 0, 0, 20); }
        if (words != "") { var l = apps.Search(words); Section(l.Count == 0 ? Ui.Words($"No app matches \"{words}\".", 14.5, Theme.Muted, wrap: true).At(6) : Board(l.Take(16), v.MenuList)); if (IsLoaded) return; } // the menu does not jump while somebody types
        else
        {
            var mine = v.MenuMine ? apps.In(Launcher.Mine) : []; var pinned = v.MenuPinned ? apps.PinnedApps.Where(e => !v.MenuMine || e.Own == null).ToList() : []; var recent = v.MenuRecent ? apps.Recent : [];
            if (mine.Count > 0) { Section(Head(Launcher.Mine, w => w.GoGroup(Launcher.Mine))); Section(Board(mine, v.MenuList)); }
            if (v.MenuPinned && !apps.PinsReady) { Gap(); Section(Head("Pinned", null)); var t = new WrapPanel(); for (var i = 0; i < v.Pins.Count; i++) t.Children.Add(Ui.Waiting(84, 78).At(6, 4, 6, 8)); Section(t); }
            else if (pinned.Count > 0) { Gap(); Section(Head("Pinned", w => w.GoShows())); Section(Board(pinned, v.MenuList)); }
            if (recent.Count > 0) { Gap(); Section(Head("Recent", null)); var t = new WrapPanel { Margin = new Thickness(0, -4, 0, 0) }; foreach (var e in recent) t.Children.Add(Last(e)); Section(t); }
            if (body.Children.Count == 0) Section(Ui.Words("Right-click an app in My Apps and pin it, and it shows here.", 14.5, Theme.Muted, wrap: true).At(6));
        }
        // As high as it has to be: without pins or recent apps the menu is shorter.
        body.Measure(new Size(Column, double.PositiveInfinity)); side.Measure(new Size(Wide - Column, double.PositiveInfinity)); Height = Math.Min(Math.Max(320, SystemParameters.WorkArea.Height - 24 - Over), Math.Ceiling(Math.Max(body.DesiredSize.Height, side.DesiredSize.Height)) + Low);
    }
    /// <summary>The list was drawn again under the keyboard: typing goes on in the search.</summary>
    void Back() => Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => { if (!closing && !IsKeyboardFocusWithin) search.Focus(); }));

    WrapPanel Board(IEnumerable<Entry> l, bool list) { var t = new WrapPanel(); foreach (var e in l) t.Children.Add(Tile(e, list)); return t; }
    FrameworkElement Tile(Entry e, bool list)
    {
        var ready = e.Own != null && store.StatusOf(e.Own) == Status.UpdateReady; var name = Ui.Words(e.Name, list ? 13.5 : 12.5); var icon = Ui.Icon(e, list ? 30 : 50); var picture = new Grid(); picture.Children.Add(icon);
        if (ready) picture.Children.Add(new Border { Width = 11, Height = 11, CornerRadius = new CornerRadius(5.5), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -3, -9, 0) }.Colour(Border.BackgroundProperty, Theme.Accent));
        picture.HorizontalAlignment = name.HorizontalAlignment = HorizontalAlignment.Center; name.VerticalAlignment = VerticalAlignment.Center; if (list) name.HorizontalAlignment = HorizontalAlignment.Left;
        var b = new Button { Width = list ? 180 : 90, Height = list ? 44 : 100, Padding = list ? new Thickness(7, 0, 6, 0) : new Thickness(2, 0, 2, 0), Content = list ? Ui.Columns("auto *", picture, name.At(12)) : Ui.Stack(picture, name.At(0, 8)) }.Named(ready ? $"{e.Name}, update ready" : e.Name); b.SetResourceReference(StyleProperty, "App"); b.Click += (_, _) => Go(e); Right(b, e); return b;
    }
    FrameworkElement Last(Entry e)
    {
        var ago = Launcher.Ago(apps.LastOf(e), DateTime.UtcNow); var texts = Ui.Stack(Ui.Words(e.Name, 13.5, bold: true), Ui.Words(ago, 12, Theme.Muted)).At(10); texts.VerticalAlignment = VerticalAlignment.Center;
        var b = new Button { Height = 46, Padding = new Thickness(6, 0, 34, 0), Content = Ui.Columns("auto *", Ui.Icon(e, 32), texts) }.Named($"{e.Name}, {ago}"); b.SetResourceReference(StyleProperty, "App"); b.Click += (_, _) => Go(e); Right(b, e);
        var x = new Button { Content = Ui.Line("close", 1.4), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 2, 0) }.Named($"Remove {e.Name} from Recent"); x.SetResourceReference(StyleProperty, "Dots"); x.Click += (_, _) => apps.NotRecent(e);
        return new Grid { Width = 181, Children = { b, x } };
    }
    void Right(Button b, Entry e) => AppMenu.On(b, e.Name, () => AppMenu.Of(store, apps, e, () => Go(e), a => ToWindow(w => { w.Go(Place.Updates); _ = store.Install(a); }), a => ToWindow(w => w.AskUninstall(a)), () => { apps.Remove(e); Leave(); }, () => apps.Hide(e)));

    static readonly (string Name, string Shape, string Folder)[] folders = [("Desktop", "desk", "shell:Desktop"), ("Documents", "doc", "shell:Personal"), ("Downloads", "folder", "shell:Downloads"), ("Pictures", "picture", "shell:My Pictures"), ("Music", "music", "shell:My Music"), ("Videos", "video", "shell:My Video"), ("This PC", "pc", "shell:MyComputerFolder")];
    StackPanel Ways()
    {
        Button Way(string name, UIElement art, Action go, string? say = null, UIElement? end = null)
        {
            var text = Ui.Words(name, 14.5).At(16); text.VerticalAlignment = VerticalAlignment.Center; var b = new Button { Height = 38, Padding = new Thickness(12, 0, 12, 0), Content = Ui.Columns("auto * auto", new Grid { Width = 20, Height = 20, Children = { art } }, text, end) }.Named(say ?? name); b.SetResourceReference(StyleProperty, "App"); b.Click += (_, _) => go(); return b;
        }
        var hello = Ui.Heading(Hello(DateTime.Now.Hour), 16).At(0, 50, 0, 8); hello.HorizontalAlignment = HorizontalAlignment.Center; var s = Ui.Stack(hello); s.Margin = new Thickness(14, 0, 14, 12);
        foreach (var f in folders) s.Children.Add(Way(f.Name, Ui.Line(f.Shape, 1.6), () => { Folder(f.Folder); Leave(); })); s.Children.Add(Ui.Rule().At(8, 7, 8, 8));
        if (store.Settings.MenuStore)
        {
            s.Children.Add(Way("Store", Ui.Line("bag", 1.8), () => ToWindow(w => w.Go(Place.Store)))); var n = store.Updates.Count; s.Children.Add(Way("Updates", Ui.Line("updates", 2), () => ToWindow(w => w.Go(Place.Updates)), n > 0 ? $"Updates, {n} ready" : null, n > 0 ? Ui.Count(n) : null));
        }
        s.Children.Add(Way("Settings", Ui.SettingsArt(), () => ToWindow(w => w.Go(Place.Settings)))); return s;
    }
    public static string Hello(int hour) => hour is >= 5 and < 12 ? "Good morning" : hour is >= 12 and < 18 ? "Good afternoon" : "Good evening";
    static void Folder(string name)
    {
#if TEST
        File.AppendAllText(Path.Combine(Environment.GetEnvironmentVariable("MYAPPS_TEST_ROOT")!, "shown.txt"), name + "\n");
#else
        System.Threading.Tasks.Task.Run(() => { try { using (Process.Start(new ProcessStartInfo("explorer.exe", $"\"{name}\"") { UseShellExecute = false })) { } } catch (System.ComponentModel.Win32Exception e) { Log.Write(e); } });
#endif
    }
}

/// <summary>The person's picture from Windows. It stands over the edge of the menu, where a window with glass can't draw, so it is a small window of its own.</summary>
sealed class PersonWindow : Window
{
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetLong(IntPtr w, int which);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetLong(IntPtr w, int which, IntPtr to);
    [DllImport("secur32.dll", CharSet = CharSet.Unicode)] static extern bool GetUserNameEx(int kind, StringBuilder name, ref uint size);

    public PersonWindow()
    {
        Title = "My Apps person"; Width = Height = 78; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; AllowsTransparency = true; Background = Brushes.Transparent; ShowActivated = false; ShowInTaskbar = false; Topmost = true; IsHitTestVisible = false; Focusable = false; WindowStartupLocation = WindowStartupLocation.Manual; Left = -20000; Top = 0; FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        var (name, picture) = Person(); var inner = new Border { CornerRadius = new CornerRadius(34), Margin = new Thickness(3) }; if (picture != null) inner.Background = new ImageBrush(picture) { Stretch = Stretch.UniformToFill };
        else { inner.Background = new SolidColorBrush(Color.FromRgb(0x6A, 0x5B, 0xC2)); inner.Child = new TextBlock { Text = name, FontSize = 26, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; }
        Content = new Border { Width = 74, Height = 74, CornerRadius = new CornerRadius(37), Background = new SolidColorBrush(Color.FromArgb(0xE6, 255, 255, 255)), Child = inner };
        SourceInitialized += (_, _) => { var h = new WindowInteropHelper(this).Handle; SetLong(h, -20, (IntPtr)((long)GetLong(h, -20) | 0x08000000 | 0x80 | 0x20)); }; // it never takes the keyboard or a click
    }
    static (string Letter, BitmapSource? Picture) Person()
    {
#if TEST
        return ("M", null); // nothing of the person at this PC belongs in a test
#else
        uint size = 256; var b = new StringBuilder((int)size); var name = GetUserNameEx(3, b, ref size) && b.Length > 0 ? b.ToString() : Environment.UserName; var letter = name.Trim() is { Length: > 0 } n ? n.Substring(0, 1).ToUpper(System.Globalization.CultureInfo.CurrentCulture) : "";
        try
        {
            using var me = System.Security.Principal.WindowsIdentity.GetCurrent(); using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64); using var k = root.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\AccountPicture\Users\{me.User}");
            var file = new[] { "Image192", "Image240", "Image208", "Image96" }.Select(x => k?.GetValue(x) as string).FirstOrDefault(f => f != null && File.Exists(f)); if (file == null) return (letter, null);
            var i = new BitmapImage(); i.BeginInit(); i.CacheOption = BitmapCacheOption.OnLoad; i.DecodePixelWidth = 192; i.UriSource = new Uri(file); i.EndInit(); i.Freeze(); return (letter, i);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException) { Log.Write(e); return (letter, null); }
#endif
    }
}
