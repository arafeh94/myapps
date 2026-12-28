using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace MyApps;

static partial class Hooks
{
    // ---- Wallpapers: run.py makes a dark and a light one, never the one of this PC.
    static string? WallFile(bool dark, string end = "") => Environment.GetEnvironmentVariable("MYAPPS_TEST_WALLS") is { } d ? Path.Combine(d, (dark ? "dark" : "light") + end + ".png") : null; static bool onDark = true;
    static BitmapImage Picture(string file) { var i = new BitmapImage(); i.BeginInit(); i.CacheOption = BitmapCacheOption.OnLoad; i.UriSource = new Uri(file); i.EndInit(); return i; }
    static void Wall(bool dark) { onDark = dark; Theme.Use(WallFile(dark) is { } f ? Look.From(Picture(f)) : dark ? Look.Calm : new Look(205, .4, 40, Colors.White), true); }

    /// <summary>The window as it would look over the wallpaper. The blur is made by run.py here; on a real screen Windows makes it.</summary>
    static void Behind(DrawingContext d, double wide, double high, double x = 0, double y = 0)
    {
        if (WallFile(onDark, "-blur") is not { } f) return; var i = Picture(f); d.DrawImage(i, new Rect(-x, -y, Math.Max(1600, wide + x), Math.Max(900, high + y)));
    }
    static void Scene(LauncherMenu m, string file)
    {
        m.UpdateLayout(); double w = m.ActualWidth, h = m.ActualHeight; const double x = 12, over = 60, bar = 48; double wide = w + 60, high = h + over + 12 + bar; var b = new RenderTargetBitmap((int)(wide * 1.5), (int)(high * 1.5), 144, 144, PixelFormats.Pbgra32); var v = new DrawingVisual();
        using (var d = v.RenderOpen())
        {
            if (WallFile(onDark) is { } f) d.DrawImage(Picture(f), new Rect(0, high - 900, 1600, 900)); d.DrawRectangle(new SolidColorBrush(Color.FromArgb(0xD8, 0x14, 0x14, 0x20)), null, new Rect(0, high - bar, wide, bar)); var pane = new RectangleGeometry(new Rect(x, over, w, h), 8, 8); d.PushClip(pane); d.PushTransform(new TranslateTransform(x, over)); Behind(d, w, h, x, 900 - high + over); d.Pop();
            d.DrawRectangle(new VisualBrush((Visual)VisualTreeHelper.GetChild(m, 0)) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(x, over, w, h)); d.Pop(); d.DrawGeometry(null, new Pen(new SolidColorBrush(Theme.Of(Theme.PickEdge)), 1), pane);
            var a = m.Face; d.DrawRectangle(new VisualBrush(a), null, new Rect(x + 522 - a.ActualWidth / 2, over + 2 - a.ActualHeight / 2, a.ActualWidth, a.ActualHeight)); d.DrawImage(new BitmapImage(new Uri("pack://application:,,,/art/icon.png")), new Rect(x + 10, high - 38, 26, 26));
        }
        b.Render(v); var p = new PngBitmapEncoder(); p.Frames.Add(BitmapFrame.Create(b)); using var s = File.Create(file); p.Save(s);
    }

    // ---- Colours, the fallback and the times: no window needed.
    static void GlassUnit(StringBuilder text)
    {
        Color Of(Dictionary<string, Color> c, string n) => c[n]; Color On(Color under, Color over) => Hue.Mix(under, Color.FromRgb(over.R, over.G, over.B), over.A / 255d); var least = 21d;
        void Read(Color a, Color on, string what, double want = 4.5) { var c = Hue.Contrast(a, on); least = Math.Min(least, want == 4.5 ? c : least); if (c < want) throw new Exception($"{what}: {a} on {on} is only {c:0.00}"); }
        void All(Look l, Color behind, bool clear, string name)
        {
            var c = Theme.Colours(l, clear, behind);
            foreach (var pane in new[] { Theme.Window, Theme.Menu }) foreach (var spot in new[] { behind, Colors.Black }) // the brightest place, and a black one
            {
                var ground = On(spot, Of(c, pane)); foreach (var over in new[] { null, Theme.Side, Theme.Foot, Theme.Field, Theme.Selected, Theme.Tonal }) { var g = over == null ? ground : On(ground, Of(c, over)); foreach (var t in new[] { Theme.Text, Theme.Muted }) Read(Of(c, t), g, $"{name}, {t} on {over ?? pane}"); }
                Read(Of(c, Theme.Text), On(On(ground, Of(c, Theme.Foot)), Of(c, Theme.Field)), $"{name}, the search of the menu");
            }
            foreach (var on in new[] { Theme.Background, Theme.Card, Theme.Popup, Theme.Raised }) foreach (var t in new[] { Theme.Text, Theme.Muted, Theme.Accent, Theme.Danger }) Read(Of(c, t), Of(c, on), $"{name}, {t} on {on}");
            Read(Of(c, Theme.OnAccent), Of(c, Theme.Accent), name + ", on the accent"); Read(Of(c, Theme.Text), Of(c, Theme.Soft), name + ", a soft button"); Read(Of(c, Theme.OnNote), Of(c, Theme.Note), name + ", a message"); Read(Of(c, Theme.NoteLink), Of(c, Theme.Note), name + ", its button");
            Is(Of(c, Theme.Window).A == 255 && Of(c, Theme.Menu).A == 255, !clear || Of(c, Theme.Window).A == 255 && Of(c, Theme.Menu).A == 255, name + ": solid when one can't see through"); if (!clear) Is((Of(c, Theme.Window).A, Of(c, Theme.Menu).A), ((byte)255, (byte)255), name + ": solid");
        }
        Look Made(Func<int, int, Color> at) { var p = new byte[64 * 36 * 4]; for (var y = 0; y < 36; y++) for (var x = 0; x < 64; x++) { var c = at(x, y); var i = (y * 64 + x) * 4; p[i] = c.B; p[i + 1] = c.G; p[i + 2] = c.R; } return Look.From(p, 64, 36); }
        var odd = new Random(7); var walls = new Dictionary<string, Look> { ["white"] = Made((_, _) => Colors.White), ["black"] = Made((_, _) => Colors.Black), ["grey"] = Made((_, _) => Colors.Gray), ["checks"] = Made((x, y) => (x / 8 + y / 8) % 2 == 0 ? Colors.White : Colors.Black), ["noise"] = Made((_, _) => Color.FromRgb((byte)odd.Next(256), (byte)odd.Next(256), (byte)odd.Next(256))), ["yellow"] = Made((_, _) => Colors.Yellow), ["stripes"] = Made((x, _) => Hue.From(x / 16 * 90, 1, .6)), ["calm"] = Look.Calm };
        for (var h = 0; h < 360; h += 15) { walls[$"dark {h}"] = Made((_, y) => Hue.From(h, .6, .1 + y / 200d)); walls[$"light {h}"] = Made((_, y) => Hue.From(h, .7, .75 + y / 180d)); }
        foreach (var f in new[] { true, false }.Select(d => WallFile(d)).Where(f => f != null)) { var l = walls[Path.GetFileName(f!)] = Look.From(Picture(f!)); var b = new FormatConvertedBitmap(Picture(f!.Replace(".png", "-blur.png")), PixelFormats.Bgr32, null, 0); var p = new byte[b.PixelWidth * b.PixelHeight * 4]; b.CopyPixels(p, b.PixelWidth * 4, 0); var most = 0d; for (var i = 0; i < p.Length; i += 4 * 97) most = Math.Max(most, Hue.Light(Color.FromRgb(p[i + 2], p[i + 1], p[i]))); Is(most <= Hue.Light(l.Bright) + .01, true, $"no place behind the glass is brighter than expected: {most:0.00}, {Hue.Light(l.Bright):0.00}"); }
        foreach (var w in walls) { All(w.Value, w.Value.Bright, true, w.Key); All(w.Value, Colors.White, true, w.Key + " before 22H2"); All(w.Value, w.Value.Bright, false, w.Key + " without glass"); }
        Is(walls["white"].Bright, Colors.White, "the brightest place"); Is(walls["black"].Bright, Colors.Black, "a black one"); Is(Math.Abs(walls["dark 210"].Hue - 210) < 12, true, "its own colour: " + walls["dark 210"].Hue); Is(Math.Abs(walls["light 30"].AccentHue - 30) < 12, true, "and its accent: " + walls["light 30"].AccentHue); Is(walls["grey"].Strength < .2, true, "a grey one gives no colour");
        var plain = Theme.Colours(walls["black"], true, Colors.Black)[Theme.Window].A; Is(plain < 180, true, "over a dark one it stays glass"); Is(Theme.Colours(walls["white"], true, Colors.White)[Theme.Window].A > plain, true, "over a white one the tint is stronger"); text.AppendLine($"ok contrast on {walls.Count} wallpapers, never below {least:0.00}");

        for (var h = 0; h < 360; h += 15) foreach (var s in new[] { 0, .4, .9 }) for (var l = .05; l < 1; l += .1)
        {
            var c = Hue.From(h, s, l); var r = new ResourceDictionary(); Theme.Own(r, c); Color R(string n) => ((SolidColorBrush)r[n]).Color; foreach (var t in new[] { Theme.Text, Theme.Muted }) Read(R(t), c, "on the picture of an app"); Read(R(Theme.OnAccent), R(Theme.Accent), "its main button"); Read(R(Theme.Text), R(Theme.Soft), $"its other button, {h} {s} {l}");
        }
        text.AppendLine("ok the colours of the apps");

        Is(Glass.Possible(26100, false, true, false), true, "Windows 11"); Is(Glass.Possible(19045, false, true, false), true, "Windows 10"); Is(Glass.Possible(26100, true, true, false), false, "high contrast"); Is(Glass.Possible(26100, false, false, false), false, "transparency effects are off"); Is(Glass.Possible(26100, false, true, true), false, "battery saver"); Is(Glass.Possible(16299, false, true, false), false, "an old Windows"); text.AppendLine("ok when there is no glass");

        var now = new DateTime(2026, 12, 27, 18, 0, 0, DateTimeKind.Local).ToUniversalTime(); string Ago(double minutes) => Launcher.Ago(now.AddMinutes(-minutes), now); Is(string.Join("|", new[] { .5, 12, 61, 185, 60 * 20, 60 * 24 * 3 }.Select(Ago)), "Just now|12 min ago|1 hour ago|3 hours ago|Yesterday|3 days ago", "how long ago");
        Is(string.Join("|", new[] { 4, 5, 11, 12, 17, 18, 0 }.Select(LauncherMenu.Hello)), "Good evening|Good morning|Good morning|Good afternoon|Good afternoon|Good evening|Good evening", "the greeting"); text.AppendLine("ok the times");
    }

    /// <summary>Recent, with its removal for good, the games that stay out, and that nobody has to wait for a movement.</summary>
    static async Task RecentPages(Application app, Store s, StringBuilder text)
    {
        var root = Environment.GetEnvironmentVariable("MYAPPS_TEST_ROOT")!; var said = Path.Combine(root, "shown.txt"); File.Delete(said); string[] Opened() => File.Exists(said) ? File.ReadAllLines(said) : []; Task Settle() => app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle).Task;
        void Start(int word) => File.WriteAllLines(Path.Combine(root, "start.txt"), [$@"word|Word|C:\W\word.exe|||900|{word}", @"chrome|Chrome|C:\C\chrome.exe|||300|185", @"forty|Forty|D:\Games\Forty\f.exe||||1", @"paint|Paint|C:\P\paint.exe||||20", @"zorb|Zorb|C:\Z\zorb.exe||||3000", @"notepad|Notes|C:\N\notes.exe||||500", @"prompt|Prompt for X|C:\Windows\System32\cmd.exe|/k x.bat|||2", @"mine|My Apps|C:\Programs\MyApps\MyApps.exe||||1"]);
        s.Settings.MenuRecent = s.Settings.MenuMine = s.Settings.MenuPinned = s.Settings.MenuStore = true; s.Settings.Opened.Clear(); s.Settings.Pins.Clear(); s.Settings.Hidden.Clear(); s.Settings.HiddenGroups.Clear(); s.Settings.NotOften.Clear(); s.Settings.Save(); Start(5); await s.Refresh(); var pc = new LocalApps(); var list = new Launcher(s, pc); await pc.Renew(); await Until("the list", () => list.Ready && list.Find("pc forty") != null); var me = new Account(); var w = new MainWindow(s, me, new AiForApps(s, me, new RelayLink()), list); w.Show(); await Settle();
        LauncherMenu Menu() { var m = new LauncherMenu(s, list, null) { OpenWindow = then => then(w) }; m.Show(); return m; } string Now() => string.Join(",", list.Recent.Select(e => e.Name)); List<string> Names(DependencyObject o) => All(o).OfType<ButtonBase>().Where(b => b.IsVisible).Select(AutomationProperties.GetName).ToList();
        Is(Now(), "Word,Paint,Chrome,Notes", "the last four, without the game and the prompt"); var menu = Menu(); await Settle(); Is(string.Join("|", Names(menu).Where(n => n.Contains(" ago") || n.StartsWith("Remove "))), "Word, 5 min ago|Remove Word from Recent|Paint, 20 min ago|Remove Paint from Recent|Chrome, 3 hours ago|Remove Chrome from Recent|" + string.Join("|", Names(menu).Where(n => n.StartsWith("Notes") || n == "Remove Notes from Recent")), "with the time and a cross"); text.AppendLine("ok the last opened apps");

        await Press(menu, "Remove Word from Recent"); Is(Now(), "Paint,Chrome,Notes,Zorb", "gone, and the next one comes"); Is(Opened().Length, 0, "it did not open"); Is(Names(menu).Any(n => n.StartsWith("Word")), false, "also in the open menu"); Is(Settings.Load().NotRecent.Single().Name, "Word", "kept in the settings");
        list.Open(list.Find("pc word")!); await Until("opened", () => Opened().Contains("open word")); Is(Now().Contains("Word"), false, "opened again by My Apps: still gone"); Start(0); await pc.Renew(); await Settle(); Is(list.Find("pc word")!.Here!.Last > DateTime.UtcNow.AddMinutes(-2), true, "Windows says it was used now"); Is(Now().Contains("Word"), false, "used again elsewhere: still gone");
        var later = new Store(Trust.BuiltIn(), Settings.Load()); await later.Refresh(); Is(new Launcher(later, pc).Recent.Any(e => e.Name == "Word"), false, "after a restart too"); Is(list.In(Launcher.Everything).Any(e => e.Name == "Word") && list.In(Launcher.Often).Any(e => e.Name == "Word"), true, "it is still everywhere else"); text.AppendLine("ok removed for good");

        list.Hide(list.Find("pc chrome")!); Is(Now(), "Paint,Notes,Zorb", "a hidden app is not there"); list.Unhide(list.Find("pc chrome")!); var group = list.Find("pc paint")!.Group; list.HideGroup(group, true); Is(Now().Contains("Paint"), false, "nor a hidden group"); list.HideGroup(group, false);
        list.Pin(list.Find("pc forty")!, true); Is(Now(), "Forty,Paint,Chrome,Notes", "a game that is pinned may show"); list.Pin(list.Find("pc forty")!, false); Is(Now().Contains("Forty"), false, "and not any more"); var own = list.All.First(e => e.Own != null); list.Open(own); await Settle(); Is(list.Recent[0].Name, own.Name, "one of their own, opened here"); own.Own!.Category = "Games"; Is(list.Recent.Any(e => e.Own == own.Own), false, "their own game stays out too"); list.NotRecent(own); text.AppendLine("ok hidden apps and games stay out");

        await Press(w, "Settings"); await Press(w, "What shows"); await Press(w, "Bring Word back to Recent"); Is(Now().StartsWith("Word"), true, "brought back"); Is(Settings.Load().NotRecent.Any(m => m.Name == "Word"), false, "kept"); menu.Leave(); menu = Menu(); await Settle(); var high = menu.Height; s.Settings.MenuRecent = false; menu.Leave(); menu = Menu(); await Settle(); Is(All(menu).OfType<TextBlock>().Any(t => t.Text == "Recent"), false, "switched off: no empty place"); Is(menu.Height <= high, true, "and not higher"); s.Settings.MenuRecent = true;
        menu.Leave(); foreach (var e in list.Recent.Concat(list.All.Where(e => e.Own == null)).ToList()) list.NotRecent(e); menu = Menu(); await Settle(); Is(All(menu).OfType<TextBlock>().Any(t => t.Text == "Recent"), false, "all removed: no empty place"); menu.Leave(); text.AppendLine("ok brought back");

        menu = Menu(); await Settle(); await Press(menu, "List"); Is(Settings.Load().MenuList, true, "as a list, kept"); await Press(menu, "Icons"); await Press(menu, "Downloads"); Is(Opened().Last(), "shell:Downloads", "a folder"); Is(menu.IsLoaded, false, "and the menu goes"); text.AppendLine("ok the folders and the two views");

        // With movements: everything can be pressed from the first moment, and nothing waits for the end.
        Is(All(w).OfType<UIElement>().Any(e => e.RenderTransform is TranslateTransform { HasAnimatedProperties: true }), false, "nothing moves without animation effects"); Motion.On = true; await Task.Delay(1000); /* later than a double click */ var before = Opened().Length; list.Pin(list.Find("pc zorb")!, true); menu = Menu(); var gone = false; var closed = false; menu.Going += () => gone = true; menu.Closed += (_, _) => closed = true; await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
        Is(All(menu).OfType<FrameworkElement>().Any(e => e.RenderTransform is TranslateTransform { HasAnimatedProperties: true }), true, "the rows come up"); var t = System.Diagnostics.Stopwatch.StartNew(); await Press(menu, "Zorb"); Is((Opened().Length, gone), (before + 1, true), "opened while the menu still comes up"); Is(t.ElapsedMilliseconds < Motion.Menu, true, $"at once: {t.ElapsedMilliseconds} ms"); await Until("closed", () => closed); Is(t.ElapsedMilliseconds < 2000, true, "and it goes");
        await Press(w, "Store"); await Press(w, list.In(Launcher.Mine)[0].Name); Is(Names(w).Contains("Back"), true, "the page of an app is there at once"); await Press(w, "Back"); Is(Names(w).Contains("Back"), false, "and Back too"); await Task.Delay(900); Is(All(w).OfType<UIElement>().All(e => e.Opacity > 0 || e is Border { Name: "f" } || e is Border { IsHitTestVisible: false } || e is TextBox || !e.IsVisible), true, "everything stands"); Motion.On = false; text.AppendLine("ok nobody waits for a movement");

        // A link of another app (ClipVault asks for Retouch): its page, wherever the window was.
        StoreApp New(string id, string name, int day) => new() { Id = id, Name = name, Tagline = "Something long enough to need more than one line in a narrow card", Category = "Tools", Color = "#3A2A20", Releases = [new Release { Code = 1000000, Name = "1.0", Size = 9_000_000, MinOs = 18362, DateText = $"2026-12-{day:00}T10:00:00Z", Proof = new SignedRelease(InstallMode.Folder, Path.Combine(Places.Programs, name, name + ".exe")) }] };
        var real = s.Apps!.ToList(); s.Apps!.Add(New("com.arafeh.retouch", "Retouch", 27)); void Lands(string from) { w.OpenApp(s.Apps!.First(a => a.Id == "com.arafeh.retouch")); w.UpdateLayout(); Is(Names(w).Contains("Back") && Names(w).Contains("Install Retouch"), true, "the page of Retouch, from " + from); Is(All(w).OfType<TextBlock>().Any(t => t.Text == "Retouch" && t.FontSize == 34 && t.IsVisible), true, "with its name, from " + from); }
        foreach (var from in new[] { "Apps", "Store", "Settings" }) { await Press(w, from); Lands(from); } All(w).OfType<TextBox>().First().Text = "wor"; await Settle(); Lands("the search"); await Press(w, "Back"); await Settle(); text.AppendLine("ok the link of another app");

        // Any number of apps, in any width: whole cards, nothing over another, nothing cut at the side.
        foreach (var n in new[] { 0, 1, 2, 5, 6, 7, 11, 24 }) foreach (var wide in new[] { 740d, 1120, 1300, 1920 })
        {
            s.Apps!.Clear(); for (var i = 0; i < n; i++) s.Apps.Add(New("com.test.n" + i, "App number " + i, 1 + i)); var phones = s.PhoneApps.ToList(); s.PhoneApps.Clear(); w.Width = wide; await Press(w, "Store"); w.UpdateLayout(); var places = All(w).OfType<Tiles>().Where(t => t.IsVisible).SelectMany(t => t.Children.OfType<FrameworkElement>()).Select(c => c.TransformToAncestor(w).TransformBounds(new Rect(c.RenderSize))).ToList();
            Is(places.Count, n, $"{n} cards at {wide}"); if (places.Any(p => p.Left < 116 || p.Right > w.ActualWidth - 27 || p.Width < 199)) throw new Exception($"{n} apps at {wide}: a card is outside"); for (var i = 0; i < n; i++) for (var j = 0; j < i; j++) { var r = Rect.Intersect(places[i], places[j]); if (!r.IsEmpty && r.Width > 1 && r.Height > 1) throw new Exception($"{n} apps at {wide}: {i} lies over {j}"); }
            Is(Names(w).Count(x => x.StartsWith("Show App")), n < 2 ? 0 : Math.Min(4, n), "one mark for each of the newest"); s.PhoneApps.AddRange(phones);
        }
        s.Apps!.Clear(); s.Apps.AddRange(real); text.AppendLine("ok any number of cards"); w.Close();
    }
}
