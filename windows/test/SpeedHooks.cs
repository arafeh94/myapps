using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace MyApps;

static partial class Hooks
{
    /// <summary>How long something takes until its first picture is drawn, and the time between the pictures while it moves. The windows are far off the screen.</summary>
    static async Task<(double First, List<double> Gaps)> Timed(Application app, Action open, int moves)
    {
        var frames = new List<double>(); var last = TimeSpan.Zero; var t = Stopwatch.StartNew(); void Frame(object? o, EventArgs e) { var at = ((RenderingEventArgs)e).RenderingTime; if (at == last) return; last = at; frames.Add(t.Elapsed.TotalMilliseconds); }
        CompositionTarget.Rendering += Frame; open(); await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded); var first = t.Elapsed.TotalMilliseconds; await Task.Delay(moves + 150); CompositionTarget.Rendering -= Frame;
        var stop = t.Elapsed.TotalMilliseconds; var after = frames.Where(f => f > first + moves).DefaultIfEmpty(stop).First(); var seen = frames.Where(f => f <= first + moves).Concat([after]).ToList(); /* a wait over the end counts too */ var gaps = new List<double>(); for (var i = 1; i < seen.Count; i++) if (seen[i] > first) gaps.Add(seen[i] - Math.Max(first, seen[i - 1])); return (first, gaps);
    }
    static string Line(string what, (double First, List<double> Gaps) r) => $"{what}: first picture {r.First:0} ms, {r.Gaps.Count} pictures, longest {r.Gaps.DefaultIfEmpty(0).Max():0} ms, over 25 ms: {r.Gaps.Count(g => g > 25)}";

    /// <summary>With the real apps of this PC, which are only read.</summary>
    static async Task Speed(Application app, Store s, StringBuilder text)
    {
        var pc = new LocalApps(); var list = new Launcher(s, pc); await pc.Renew(); foreach (var e in list.In(Launcher.Often).Take(8)) list.Pin(e, true); s.Settings.MenuRecent = true; Motion.On = true; text.AppendLine($"{list.All.Count} apps, {list.PinnedApps.Count} pinned, drawn by {(RenderCapability.Tier >> 16 == 2 ? "the graphics card" : "the processor")}");
        var m = new LauncherMenu(s, list, null); m.Warm(); await Task.Delay(1500); for (var i = 0; i < 6; i++) { var r = await Timed(app, m.Open, Slide.Up); text.AppendLine(Line(i == 0 ? "menu, first time" : "menu, again", r)); m.Leave(); await Task.Delay(500); }
        for (var i = 0; i < 6; i++)
        {
            var clock = Stopwatch.StartNew(); var steps = new List<double>(); Slide.Stepped = _ => steps.Add(clock.Elapsed.TotalMilliseconds); void Say(string what) { var gaps = steps.Zip(steps.Skip(1), (a, b) => b - a).ToList(); text.AppendLine($"{what}: first step after {steps[0]:0} ms, there after {steps.Last():0} ms, {steps.Count} steps, longest wait {gaps.Max():0} ms, over 25 ms: {gaps.Count(g => g > 25)}"); }
            m.Open(); await Task.Delay(600); Say("menu slides up"); steps.Clear(); clock.Restart(); m.Leave(); await Task.Delay(500); Say("menu slides down"); Slide.Stepped = null;
        }
        m.Open(); await Task.Delay(600); text.AppendLine(Line("to the long list, first time", await Timed(app, () => _ = Press(m, "List"), 300))); text.AppendLine(Line("to the icons", await Timed(app, () => _ = Press(m, "Icons"), 300))); text.AppendLine(Line("to the long list, again", await Timed(app, () => _ = Press(m, "List"), 300)));
        var rows = All(m).OfType<LongList>().Single(); async void Down() { for (var i = 0; i < 90; i++) { rows.ScrollToVerticalOffset(rows.VerticalOffset + 60); await Task.Delay(10); } } text.AppendLine(Line("scrolling the long list", await Timed(app, Down, 1400))); m.Leave(); await Task.Delay(500); for (var i = 0; i < 2; i++) { text.AppendLine(Line("menu with the long list", await Timed(app, m.Open, Slide.Up))); m.Leave(); await Task.Delay(500); } m.End(); s.Settings.MenuList = false;
        var me = new Account(); var w = new MainWindow(s, me, new AiForApps(s, me, new RelayLink()), list); text.AppendLine(Line("window, first time", await Timed(app, w.Show, Motion.Page)));
        foreach (var n in new[] { "Settings", "Apps", "Store", "Apps" }) text.AppendLine(Line("to " + n, await Timed(app, () => _ = Press(w, n), Motion.Page))); w.Close(); Motion.On = false;
    }
}
