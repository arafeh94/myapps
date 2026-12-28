using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace MyApps;

static partial class Hooks
{
    /// <summary>The menu on the real screen, up and down some times, and what the screen showed in each picture. It takes no keyboard and no mouse: --test reel out.txt folder.</summary>
    static async Task Reel(Store s, string folder, StringBuilder text)
    {
        Directory.CreateDirectory(folder); OnScreen = true; Motion.On = true; var pc = new LocalApps(); var list = new Launcher(s, pc); await pc.Renew(); foreach (var e in list.All.Take(6).ToList()) list.Pin(e, true);
        var bar = Monitors.Window(FindWindow("Shell_TrayWnd", null))!.Value; var m = new LauncherMenu(s, list, (bar.Left + 12, bar.Top)); m.Warm(); await Task.Delay(1500);
        for (var round = 0; round < 3; round++)
            foreach (var up in new[] { true, false })
            {
                var shots = new List<(double At, System.Drawing.Bitmap Picture)>(); var stop = false; var t = Stopwatch.StartNew();
                var film = new Thread(() => { while (!stop) { var p = new System.Drawing.Bitmap(900, (int)bar.Bottom - 0 > 1300 ? 1300 : (int)bar.Bottom); var at = t.Elapsed.TotalMilliseconds; using (var g = System.Drawing.Graphics.FromImage(p)) g.CopyFromScreen((int)bar.Left, (int)bar.Bottom - p.Height, 0, 0, p.Size); shots.Add((at, p)); } }); film.Start();
                await Task.Delay(40); var from = t.Elapsed.TotalMilliseconds; if (up) m.Open(); else m.Leave(); await Task.Delay(500); stop = true; film.Join();
                text.AppendLine($"{round} {(up ? "up" : "down")}: asked at {from:0}, pictures at {string.Join(" ", shots.Select(x => x.At.ToString("0")))}");
                for (var i = 0; i < shots.Count; i++) { using var small = new System.Drawing.Bitmap(shots[i].Picture, shots[i].Picture.Width / 3, shots[i].Picture.Height / 3); small.Save(Path.Combine(folder, $"{round}-{(up ? "up" : "down")}-{i:00}.png")); shots[i].Picture.Dispose(); }
                await Task.Delay(500);
            }
        m.End(); OnScreen = false;
    }

    /// <summary>A name of the person's own, in the icons and in the long list, kept, found, and taken back: --test rename out.txt folder.</summary>
    static async Task Renames(Store s, string folder, StringBuilder text)
    {
        Directory.CreateDirectory(folder); s.Settings.Names.Clear(); s.Settings.MenuList = false; var pc = new LocalApps(); var list = new Launcher(s, pc); await pc.Renew(); foreach (var x in list.All.Take(6).ToList()) list.Pin(x, true); var e = list.PinnedApps[1]; var real = e.Real;
        var m = new LauncherMenu(s, list, null); m.Open(); await Task.Delay(600); TextBox? Field() => All(m).OfType<TextBox>().FirstOrDefault(t => AutomationProperties.GetName(t).StartsWith("New name")); void Hit(Key k) => Field()!.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, System.Windows.PresentationSource.FromVisual(m)!, 0, k) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        async Task Start(string name) { await Pick(await Right(m, name), "Rename " + name); await Until("the field", () => Field() != null); } bool Has(string n) => All(m).OfType<Button>().Any(b => b.IsVisible && AutomationProperties.GetName(b) == n);
        await Start(real); Is(Field()!.Text, real, "starts with the name"); Scene(m, Path.Combine(folder, "field.png")); Field()!.Text = "Other"; Hit(Key.Escape); await Task.Delay(200); Is((m.IsOpen, Field() == null, Has(real)), (true, true, true), "Esc keeps the old name, and the menu");
        await Start(real); Field()!.Text = "  My mail "; Hit(Key.Enter); await Until("the new name", () => Has("My mail")); Is((m.IsOpen, Has(real)), (true, false), "only the new one"); Scene(m, Path.Combine(folder, "renamed.png"));
        Is((list.Search("my mail").First().Real, list.Search(real).Any(x => x.Name == "My mail")), (real, true), "found by both names"); var again = new Launcher(new Store(Trust.BuiltIn(), Settings.Load()), pc); Is(again.All.Count(x => x.Name == "My mail"), 1, "after a restart");
        s.Settings.MenuList = true; s.Settings.Save(); await Task.Delay(200); await Until("the list", () => Has(list.All[0].Name)); var top = list.All[0].Name; await Start(top); Scene(m, Path.Combine(folder, "list.png")); Field()!.Text = "Aaa"; Hit(Key.Enter); await Until("in the list", () => Has("Aaa")); await Start("Aaa"); Field()!.Text = ""; Hit(Key.Enter); await Until("its own again", () => Has(top));
        s.Settings.MenuList = false; s.Settings.Save(); await Task.Delay(200); await Start("My mail"); Field()!.Text = ""; Hit(Key.Enter); await Until("its own name", () => Has(real)); Is(s.Settings.Names.Count, 0, "nothing kept"); m.Leave(); m.End(); text.AppendLine("ok an app has the name the person gives it");
        var w = new MainWindow(s, new Account(), new AiForApps(s, new Account(), new RelayLink()), list); w.Show(); await Task.Delay(800); var b0 = All(w).OfType<Button>().First(b => b.IsVisible && b.ContextMenu != null); var n0 = AutomationProperties.GetName(b0); await Pick(await Right(w, n0), "Rename " + n0); await Until("the field in the window", () => All(w).OfType<TextBox>().Any(t => AutomationProperties.GetName(t).StartsWith("New name"))); w.Close(); text.AppendLine("ok in the window too");
    }
}
