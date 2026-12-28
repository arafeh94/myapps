using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace MyApps;

static class Program
{
    /// <summary>`--app com.arafeh.karo`: the app whose page is wanted. Any program can write this, so anything that isn't a plain package name counts as not said.</summary>
    internal static string? PageIn(string[] args) { var i = Array.IndexOf(args, "--app") + 1; return i > 0 && i < args.Length && Regex.IsMatch(args[i], @"\A[A-Za-z0-9._]{1,100}\z") ? args[i] : null; }
    /// <summary>"MyApps-for-com.arafeh.crew (1).exe": the website names the download after the app that someone wanted. The number is the browser's.</summary>
    internal static string? PageOf(string file) => Regex.Match(Path.GetFileName(file), @"-for-([A-Za-z0-9._]{1,100}?) ?(\(\d+\))?\.exe\z", RegexOptions.IgnoreCase) is { Success: true } m ? m.Groups[1].Value : null;

    [STAThread]
    static int Main(string[] args)
    {
        System.Net.ServicePointManager.DefaultConnectionLimit = 24; // two stay open, to hear about new devices and questions, and four answers may each wait for a place at the server
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write(e.ExceptionObject);
        try
        {
#if TEST
            if (Hooks.Run(args) is { } code) return code;
#endif
            if (args.Contains("--uninstall")) { Installer.Uninstall(); return 0; }
            if (!Installer.IsInstalledCopy) { Installer.Install(args); return 0; }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Log.Write(e);
#if !TEST
            if (!args.Contains("--background")) MessageBox.Show("My Apps could not be installed.\n\n" + e.Message, "My Apps", MessageBoxButton.OK, MessageBoxImage.Warning);
#endif
            return 1;
        }
        var background = args.Contains("--background"); var page = background ? null : PageIn(args);
        using var one = new Mutex(true, Places.Instance + "One", out var first);
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, Places.Instance + "Show"); using var quit = new EventWaitHandle(false, EventResetMode.AutoReset, Places.Instance + "Quit");
        if (!first) { if (!background && (page == null || !Broker.OpenPage(page))) show.Set(); return 0; }
        quit.Reset();
        new StoreProgram(background, show, quit, page).Run();
        return 0;
    }
}

/// <summary>Stays in memory without a window when "Start with Windows" is on, to look for updates once a day.</summary>
sealed class StoreProgram : Application
{
    readonly Store store; readonly Account account = new(); readonly AiForApps ai; readonly CancellationTokenSource closing = new(); MainWindow? window; Window? toast; readonly Launcher apps; TaskButton? button; LauncherMenu? menu; Card? asking; int answering;

    public StoreProgram(bool background, EventWaitHandle show, EventWaitHandle quit, string? page)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        DispatcherUnhandledException += (_, e) => { Log.Write(e.Exception); e.Handled = true; };
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Write(e.Exception); e.SetObserved(); };
        Theme.Start(this);
        store = new Store(Trust.BuiltIn(), Settings.Load()); store.Hidden = () => window == null; ai = new AiForApps(store, account, new RelayLink()) { Ask = AskAi }; apps = new Launcher(store, new LocalApps()); store.Settings.Saved += Button;
        ThreadPool.RegisterWaitForSingleObject(show, (_, _) => Dispatcher.BeginInvoke(new Action(() => Show())), null, -1, false);
        ThreadPool.RegisterWaitForSingleObject(quit, (_, _) => Dispatcher.BeginInvoke(new Action(() => Shutdown())), null, -1, true);
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = Minute }; timer.Tick += (_, _) => Tick();
        account.DeviceAdded += Added; Exit += (_, _) => { button?.Dispose(); ai.Sleep(); closing.Cancel(); };
        Startup += (_, _) => { new Broker(Answer).Start(closing.Token); account.Listen(); ai.Start(); timer.Start(); Button(); if (!background) Show(); else Rested(); if (page != null) window!.GoApp(page, true); };
        SessionEnding += (_, _) => Shutdown();
        SystemEvents.PowerModeChanged += (_, e) => { if (e.Mode == PowerModes.StatusChange) return; var sleeps = e.Mode == PowerModes.Suspend; Dispatcher.Invoke(() => { if (sleeps) ai.Sleep(); else ai.Wake(); }); };
    }

    /// <summary>Without a window. While apps may ask the AI somebody has to answer them, also when My Apps doesn't start with Windows.</summary>
    bool Stays => store.Settings.StartWithWindows || ai.On || button != null;

    /// <summary>The button in the corner comes and goes with its switch in Settings.</summary>
    void Button()
    {
        var want = store.Settings.TaskButton && TaskButton.Possible;
#if TEST
        want &= Environment.GetEnvironmentVariable("MYAPPS_TEST_TASKBAR") == "1"; // it would show on the real taskbar
#endif
        if (want == (button != null)) return; if (want)
        {
            button = new TaskButton(new Door(() => menu?.IsOpen == true, () => menu?.LostAt, OpenMenu, () => menu?.Leave())); apps.Look(); if (store.Apps == null) _ = store.Refresh();
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => { if (button != null) Menu().Warm(); })); // ready before the first click
        }
        else { menu?.End(); menu = null; button!.Dispose(); button = null; }
    }
    /// <summary>One menu for as long as the button is there: it is only shown and hidden.</summary>
    LauncherMenu Menu() { if (menu != null) return menu; PersonWindow.Account = () => account.SignedIn ? account.Initial : null; menu = new LauncherMenu(store, apps, null) { OpenWindow = then => { Show(); then(window!); } }; menu.Going += () => { if (button != null) button.Open = false; }; return menu; }
    void OpenMenu() { var m = Menu(); m.At = button?.Anchor; button!.Open = true; m.Open(); }
    /// <summary>Gives back what is not needed now. With the button there the menu stays ready: brought back from the disk it would open slowly.</summary>
    void Rested() { if (button == null) Native.GiveBackMemory(); }

#if TEST
    static TimeSpan Minute => TimeSpan.FromSeconds(double.TryParse(Environment.GetEnvironmentVariable("MYAPPS_TEST_MINUTE"), out var s) ? s : 60);
#else
    static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);
#endif

    async void Tick()
    {
        try { if (window == null && asking == null && answering == 0 && !store.Busy && !Stays) { Shutdown(); return; } // an app started it, and it does not stay
            ai.Tick();
            await store.Tick(Native.Idle()); Tell(); if (window == null && toast == null) Rested(); }
        catch (Exception e) { Log.Write(e); }
    }

    void Show()
    {
        if (window == null)
        {
            window = new MainWindow(store, account, ai, apps) { AskSignIn = () => _ = SignIn() };
            window.Closed += async (_, _) =>
            {
                window = null; while (store.Busy) await Task.Delay(200); // never stops in the middle of putting an app in place
                if (window != null) return; await Rest();
                if (window != null) return; if (Stays) _ = Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(Rested)); else Shutdown();
            };
            window.Show();
        }
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
#if !TEST
        window.Activate();
#endif
        _ = store.Refresh();
    }

    /// <summary>Waits until nobody is being asked anything.</summary>
    async Task Rest() { while (asking != null) await Task.Delay(200); }

    Task<bool> Asked(StoreApp? app, CancellationToken left = default) => Asked(() => new AskWindow(account, app, left), true);
    async Task<bool> Asked(Func<Card> make, bool here)
    {
        if (asking != null) { Front(asking); throw new Refusal("busy", "My Apps is already asking you something. Answer that first."); }
        asking = make(); asking.Closed += (_, _) => asking = null; asking.Show(); Front(asking, here); return await asking.Answer;
    }
    async Task<bool> AskAi(StoreApp app, string from, CancellationToken left)
    {
        if (app.IsPhone) for (var i = 0; asking != null && i < 600; i++) await Task.Delay(200); // nobody at the phone could say "answer that first"
        return await Asked(() => new AiAskWindow(app, ai, from, left), !app.IsPhone);
    }
    static void Front(Window w, bool keyboard = true)
    {
#if !TEST
        if (keyboard) w.Activate(); w.Topmost = true; w.Topmost = false; // Windows may keep the app that asked in front
#endif
    }
    async Task SignIn() { try { if (await Asked(null) && window is { InAi: false } w) w.GoAccount(); } catch (Refusal) { } }

    /// <summary>What other apps on this PC may ask. Only the store's own copy of an app is believed to be that app.</summary>
    async Task<Dictionary<string, object>> Answer(string want, string package, Dictionary<string, object> ask, Caller who, CancellationToken left)
    {
        if (want == "open") { Show(); if (package != "") window!.GoApp(package, ask.TryGetValue("else", out var other) && other as string == "home"); else if (account.SignedIn) window!.GoAccount(); return new() { ["ok"] = true }; }
        if (want == "update") return await Update(package);
        var forAi = want is "ai-state" or "ai-allow" or "ai-ask"; if (want != "key" && !forAi) throw new Refusal("not-understood", "My Apps does not know that yet. Update it, then try again.");
        if (store.Apps?.Any(a => a.Id == package) != true && !await store.Refresh()) throw new Refusal("offline", "Can't reach My Apps. Check your connection, then try again.");
        var app = store.Apps!.Find(a => a.Id == package); if (app == null || app.IsStore || !who.Is(app.Latest.Proof!)) { Log.Write($"{who.Program} {who.Family} says it is {package}"); throw new Refusal("unknown-app", app?.Latest.Proof!.Mode == InstallMode.Package ? $"My Apps does not know this copy of {app.Name}." : "My Apps does not know this app. Install it from My Apps."); }
        if (forAi) return await AnswerAi(want, app, ask, left);
        answering++;
        try { if (!await Asked(app, left)) throw new Refusal("cancelled", "You did not sign in."); left.ThrowIfCancellationRequested(); return new() { ["key"] = await account.KeyFor(package), ["name"] = account.Name, ["email"] = account.Email }; }
        finally { answering--; }
    }

    /// <summary>
    /// An app that the store installed asks to be updated now. Any program of this person may ask: it only ever gets the newest signed version of an app
    /// that is already here, as the store does by itself. When the app itself asked, it is closed on the way and never hears the answer.
    /// </summary>
    async Task<Dictionary<string, object>> Update(string package)
    {
        answering++;
        try
        {
            if (!await store.Refresh()) throw new Refusal("offline", "Can't reach My Apps. Check your connection, then try again.");
            var app = store.Apps!.Find(a => a.Id == package); if (app == null || app.OwnPage || app.IsStore || store.InstalledOf(app) is not { } here) throw new Refusal("unknown-app", "My Apps does not have this app. Install it from My Apps.");
            if (store.WorkOf(app) != null) throw new Refusal("busy", $"My Apps is already updating {app.Name}.");
            if (here.Code < app.Latest.Code && app.Latest.MinOs > Store.WindowsBuild) throw new Refusal("failed", $"The new {app.Name} needs a newer Windows.");
            if (here.Code < app.Latest.Code && await store.Install(app) is { } problem) throw new Refusal("failed", problem);
            return new() { ["ok"] = true, ["version"] = store.InstalledOf(app)?.Name ?? "" };
        }
        finally { answering--; }
    }

    /// <summary>docs/ai.md, "On the PC". It never opens a window by itself, only when the app says that the person pressed Allow there.</summary>
    async Task<Dictionary<string, object>> AnswerAi(string want, StoreApp app, Dictionary<string, object> ask, CancellationToken left)
    {
        if (ai.On && ai.Relay.State == RelayState.Unknown) await Task.WhenAny(ai.Look(), Task.Delay(8000, left)); // My Apps just started
        if (!app.Latest.AsksAi && DateTime.UtcNow - store.Settings.CheckedAt > TimeSpan.FromMinutes(10) && await store.Refresh()) app = store.Apps!.Find(a => a.Id == app.Id) ?? app; // it may be newer than the list
        try
        {
            if (want == "ai-ask")
            {
                if (AiForApps.Read(ask) is not { } q) throw new ArgumentException("Not a question"); using var time = CancellationTokenSource.CreateLinkedTokenSource(left); time.CancelAfter(AiForApps.Seconds * 1000);
                try { var a = await ai.Answer(app, q.Text, q.Instructions, q.Parts, time.Token); return a.Parts == null ? new() { ["answer"] = a.Text } : new() { ["parts"] = a.Parts.ToDictionary(p => p.Key, p => p.Value) }; } catch (OperationCanceledException) when (!left.IsCancellationRequested) { throw AiForApps.No("expired"); }
            }
            var state = want == "ai-allow" ? await ai.Wants(app, left) : ai.StateOf(app);
            return new() { ["state"] = state, ["limits"] = new Dictionary<string, object> { ["question"] = AiForApps.MostQuestion, ["answer"] = AiForApps.MostAnswer, ["seconds"] = AiForApps.Seconds } };
        }
        catch (OperationCanceledException) { throw AiForApps.No("cancelled"); }
    }

    void Added(Device d)
    {
        if (toast is DeviceToast) return; toast?.Close();
        toast = new DeviceToast(d, async () => { try { await account.SignOut(d); } catch (Exception e) when (Account.Expected(e)) { Log.Write(e); Show(); window!.GoAccount(); window.Say(Account.Say(e)); } }); toast.Closed += (_, _) => toast = null; toast.Show();
    }

    void Tell()
    {
        if (!store.Settings.Tell || toast != null || window != null || !Native.MayInterrupt()) return;
        var a = store.Updates.FirstOrDefault(x => !store.Settings.Told.Contains(Store.Mark(x))); if (a == null) return;
        store.Settings.Told.RemoveAll(t => t.StartsWith(a.Id + " ", StringComparison.Ordinal)); store.Settings.Told.Add(Store.Mark(a)); store.Settings.Save();
        toast = new Toast(a, () => _ = store.Install(a)); toast.Closed += (_, _) => toast = null; toast.Show();
    }
}
