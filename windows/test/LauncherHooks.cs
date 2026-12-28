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
using System.Windows.Input;
using System.Windows.Threading;

namespace MyApps;

static partial class Hooks
{
    /// <summary>The rules of the list and the place of the button: nothing of this PC is read.</summary>
    static void LauncherUnit(string folder, StringBuilder text)
    {
        StartItem I(string name, string target = @"C:\Program Files\A\a.exe", string arguments = "", string at = "", string? id = null) => new(id ?? "id." + name, name, target, arguments, at);
        foreach (var n in new[] { "Uninstall Tool", "Tool Uninstaller", "Remove Tool", "Tool Help", "Tool Documentation", "Release Notes", "Tool on the Web", "Git FAQs (Frequently Asked Questions)", "Python 3.13 Manuals", "Tool website", "" }) Is(Sorting.IsApp(I(n)), false, "not an app: " + n);
        foreach (var n in new[] { "Word", "Get Help Desk Pro", "Uninstalled Games Manager", "Helper", "Remover's Tale" }) Is(Sorting.IsApp(I(n)), true, "an app: " + n);
        Is(Sorting.IsApp(I("Tool", @"C:\A\unins000.exe")), false, "an uninstaller by its program"); Is(Sorting.IsApp(I("Tool", @"C:\A\readme.txt")), false, "a text"); Is(Sorting.IsApp(I("Tool", "https://a.b/c")), false, "a page"); Is(Sorting.IsApp(I("Tool", @"C:\Windows\System32\msiexec.exe", "/x {1}")), false, "an uninstall command");
        Is(Sorting.IsApp(I("A game", "steam://rungameid/1")), true, "a game of Steam"); Is(Sorting.GroupOf(I("A game", "steam://rungameid/1")), "Games", "group"); Is(Sorting.GroupOf(I("Forty", @"D:\Games\Forty\f.exe")), "Games", "group"); Is(Sorting.GroupOf(I("Word")), "Work", "group"); Is(Sorting.GroupOf(I("Google Chrome")), "Internet", "group"); Is(Sorting.GroupOf(I("Visual Studio Code")), "Code", "group"); Is(Sorting.GroupOf(I("Calculator", "", "", @"C:\Program Files\WindowsApps\x", "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App")), "Windows", "group"); Is(Sorting.GroupOf(I("Zorb")), "Other", "group");
        var l = Sorting.Sort([I("beta", @"C:\B\b.exe"), I("Alpha", @"C:\A\a.exe", id: "one"), I("alpha", @"C:\A2\a.exe", id: "two"), I("Uninstall Alpha")], new Dictionary<string, long> { [@"C:\A2\a.exe"] = 90 }, [new ListedApp("Beta suite", @"C:\B\", "", "4.8.0.0", 5)]);
        Is(string.Join(",", l.Select(a => $"{a.Id} {a.Listed} {a.Used}")), "two False 90,id.beta True 0", "sorted, without doubles: the used one stays"); var tabs = Sorting.Sort([I("Fox", @"C:\F\f.exe"), I("Chat", @"C:\F\f.exe", "-tab 1")], new Dictionary<string, long>(), [new ListedApp("The Fox", @"C:\F", "", "1", 5)]); Is(string.Join(",", tabs.Select(a => $"{a.Name} {a.Listed} {a.ListedAs}")), "Chat False ,Fox True The Fox", "a page shown by a browser is not the browser"); Is(Sorting.Short("4.8.0.0"), "4.8", "version"); Is(Sorting.Short("10.0"), "10.0", "version"); Is(new LocalApp { Target = @"C:\Windows\System32\cmd.exe", Arguments = "/k x.bat" }.Prompt, true, "a prompt with something set up"); Is(new LocalApp { Target = @"C:\Windows\System32\cmd.exe" }.Prompt, false, "the command prompt"); text.AppendLine("ok the list");

        var bar = new Rect(0, 2076, 3840, 84); Rect At(double x) => new(x, 2076, 77, 84);
        Is(TaskButton.Place(bar, At(1534), [At(1611), At(1688)], 3300, 77), new Rect(1457, 2076, 77, 84), "Start in the middle: left of it"); Is(TaskButton.Place(bar, At(0), [At(77), At(154)], 3300, 77), new Rect(231, 2076, 77, 84), "Start at the left: after the last app");
        Is(TaskButton.Place(bar, At(1534), [At(1450), At(1611)], 3300, 77), new Rect(1688, 2076, 77, 84), "something is left of Start"); Is(TaskButton.Place(bar, At(0), Enumerable.Range(1, 42).Select(i => At(i * 77)).ToList(), 3300, 77), null, "a full taskbar: nothing is covered"); Is(TaskButton.Place(bar, Rect.Empty, [], 3300, 77), null, "no Start"); text.AppendLine("ok the place of the button");
    }

    /// <summary>Pins, one click, details, search and the menu, with a list of apps that does not exist.</summary>
    static async Task LauncherPages(Application app, Store s, StringBuilder text)
    {
        var said = Path.Combine(Environment.GetEnvironmentVariable("MYAPPS_TEST_ROOT")!, "shown.txt"); File.Delete(said); string[] Opened() => File.Exists(said) ? File.ReadAllLines(said) : [];
        List<string> Names(DependencyObject o) => All(o).OfType<ButtonBase>().Where(b => b.IsVisible).Select(AutomationProperties.GetName).ToList(); Task Settle() => app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle).Task;
        await s.Refresh(); var me = new Account(); var list = new Launcher(s, new LocalApps()); var w = new MainWindow(s, me, new AiForApps(s, me, new RelayLink()), list); w.Show(); await Until("the list", () => list.Ready); await Settle();
        Is(string.Join(",", list.All.Select(e => e.Name)), "Alpha: one?,Beta,Chrome,Paint,Prompt for X,Selfie,Word,Zorb", "one entry for the store's app and its shortcut, no uninstaller"); Is(string.Join(",", list.Groups), "Often used,All apps,My apps,Work,Internet,Design,Other", "groups"); Is(string.Join(",", list.In(Launcher.Often).Select(e => e.Name)), "Word,Chrome", "often used");
        await Press(w, "Word"); await Press(w, "Word"); await Until("opened", () => Opened().Length > 0); Is(string.Join(",", Opened()), "open word", "one click opens it, a double click only once"); text.AppendLine("ok one click opens");
        await Press(w, "Details of Word"); Is(Opened().Length, 1, "the dots open nothing"); Is(Names(w).Contains("Unpin Word"), true, "the used ones are pinned at first"); await Press(w, "Unpin Word"); Is(Names(w).Contains("Pin Word"), true, "unpinned"); await Press(w, "Close details"); Is(Names(w).Contains("Close details"), false, "closed"); await Press(w, "Details of Zorb"); Is(Names(w).Contains("Uninstall Zorb"), false, "nothing Windows can't remove"); await Press(w, "Pin Zorb"); Is(string.Join(",", list.PinnedApps.Select(e => e.Name)), "Chrome,Zorb", "pins"); Is(string.Join(",", Settings.Load().Pins!), "pc chrome,pc zorb", "and they are kept"); text.AppendLine("ok pins");
        await Press(w, "Details of Paint"); await Press(w, "Uninstall Paint"); Is(Opened().Last(), "ms-settings:appsfeatures-app?Paint_mapw9x6gtp3hc", "Windows asks before it goes"); await Press(w, "Details of Alpha: one?"); await Press(w, "Uninstall Alpha: one?"); await Press(w, "Keep"); Is(list.Find("store com.test.alpha") != null, true, "kept"); await Press(w, "Close details"); text.AppendLine("ok uninstall is asked elsewhere");
        var box = All(w).OfType<TextBox>().First(); box.Text = "a"; await Settle(); Is(list.Search("a").First().Name, "Alpha: one?", "the person's own apps come first"); Is(string.Join(",", list.Search("wo").Select(e => e.Name)), "Word", "search"); Is(list.Search("prompt").Count, 1, "a set up prompt is found"); Is(list.In(Launcher.Everything).Any(e => e.Name.StartsWith("Prompt")), false, "and not in the lists"); box.Text = ""; await Settle(); text.AppendLine("ok search");
        w.OpenApp(s.Apps!.First(a => a.Id == "com.test.alpha")); await Settle(); Is(Names(w).Contains("Close details"), true, "another program can show an app"); await Press(w, "Settings"); w.OpenApp(s.Apps!.First(a => a.Id == "com.test.alpha")); await Settle(); Is(Names(w).Contains("Close details"), true, "from Settings too");

        string? went = null; LauncherMenu Menu() { var m = new LauncherMenu(s, list, null) { OpenWindow = then => { went = "window"; then(w); } }; m.Show(); return m; } var gone = false; var menu = Menu(); menu.Closed += (_, _) => gone = true; await Settle();
        Is(string.Join(",", Names(menu)), "All apps,Alpha: one?,Beta, update ready,Selfie,Chrome,Zorb,Open My Apps,Updates,Store,Settings", "their own apps, the pinned ones, the way to the rest"); await Press(menu, "Zorb"); await Until("closed", () => gone); Is(Opened().Last(), "open zorb", "a click opens and the menu goes");
        s.Settings.MenuMine = false; s.Settings.MenuStore = false; menu = Menu(); await Settle(); Is(string.Join(",", Names(menu)), "All apps,Chrome,Zorb,Open My Apps,Settings", "without two of its parts"); await Press(menu, "Open My Apps"); Is(went, "window", "the window"); s.Settings.MenuMine = s.Settings.MenuStore = true; s.Settings.MenuPinned = false; menu = Menu(); await Settle(); Is(Names(menu).Contains("Zorb"), false, "without the pinned ones"); s.Settings.MenuPinned = true;
        gone = false; menu.Closed += (_, _) => gone = true; menu.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(menu)!, 0, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent }); Is(gone, true, "Esc closes it"); text.AppendLine("ok the menu"); w.Close(); s.Settings.Pins = null; s.Settings.Save();
        var second = new LocalApps(); Is(second.Apps!.Count, 6, "the next start has the list at once"); text.AppendLine("ok the kept list");
    }
}
