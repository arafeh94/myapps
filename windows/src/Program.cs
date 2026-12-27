using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace MyApps;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        System.Net.ServicePointManager.DefaultConnectionLimit = 12; // one of them stays open to hear about new devices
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
        var background = args.Contains("--background");
        using var one = new Mutex(true, Places.Instance + "One", out var first);
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, Places.Instance + "Show"); using var quit = new EventWaitHandle(false, EventResetMode.AutoReset, Places.Instance + "Quit");
        if (!first) { if (!background) show.Set(); return 0; }
        quit.Reset();
        new StoreProgram(background, show, quit).Run();
        return 0;
    }
}

/// <summary>Stays in memory without a window when "Start with Windows" is on, to look for updates once a day.</summary>
sealed class StoreProgram : Application
{
    readonly Store store; readonly Account account = new(); readonly CancellationTokenSource closing = new(); MainWindow? window; Window? toast; AskWindow? asking; int answering;

    public StoreProgram(bool background, EventWaitHandle show, EventWaitHandle quit)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        DispatcherUnhandledException += (_, e) => { Log.Write(e.Exception); e.Handled = true; };
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Write(e.Exception); e.SetObserved(); };
        Theme.Start(this);
        store = new Store(Trust.BuiltIn(), Settings.Load()); store.Hidden = () => window == null;
        ThreadPool.RegisterWaitForSingleObject(show, (_, _) => Dispatcher.BeginInvoke(new Action(() => Show())), null, -1, false);
        ThreadPool.RegisterWaitForSingleObject(quit, (_, _) => Dispatcher.BeginInvoke(new Action(() => Shutdown())), null, -1, true);
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(1) }; timer.Tick += (_, _) => Tick();
        account.DeviceAdded += Added; Exit += (_, _) => closing.Cancel();
        Startup += (_, _) => { new Broker(Answer).Start(closing.Token); account.Listen(); timer.Start(); if (!background) Show(); else Native.GiveBackMemory(); };
        SessionEnding += (_, _) => Shutdown();
    }

    async void Tick()
    {
        try { if (window == null && asking == null && answering == 0 && !store.Busy && !store.Settings.StartWithWindows) { Shutdown(); return; } // an app started it, and it does not stay
            await store.Tick(Native.Idle()); Tell(); if (window == null && toast == null) Native.GiveBackMemory(); }
        catch (Exception e) { Log.Write(e); }
    }

    void Show()
    {
        if (window == null)
        {
            window = new MainWindow(store, account) { AskSignIn = () => _ = SignIn() };
            window.Closed += async (_, _) =>
            {
                window = null; while (store.Busy) await Task.Delay(200); // never stops in the middle of putting an app in place
                if (window != null) return; await Rest();
                if (window != null) return; if (store.Settings.StartWithWindows) _ = Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(Native.GiveBackMemory)); else Shutdown();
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

    async Task<bool> Asked(StoreApp? app, CancellationToken left = default)
    {
        if (asking != null) { Front(asking); throw new Refusal("busy", "My Apps is already asking you something. Answer that first."); }
        asking = new AskWindow(account, app, left); asking.Closed += (_, _) => asking = null; asking.Show(); Front(asking); return await asking.Answer;
    }
    static void Front(Window w)
    {
#if !TEST
        w.Activate(); w.Topmost = true; w.Topmost = false; // Windows may keep the app that asked in front
#endif
    }
    async Task SignIn() { try { if (await Asked(null)) window?.GoAccount(); } catch (Refusal) { } }

    /// <summary>What other apps on this PC may ask. Only the store's own copy of an app is believed to be that app.</summary>
    async Task<Dictionary<string, object>> Answer(string want, string package, Caller who, CancellationToken left)
    {
        if (want == "open") { Show(); if (account.SignedIn) window!.GoAccount(); return new() { ["ok"] = true }; }
        if (want != "key") throw new Refusal("not-understood", "My Apps does not know that yet. Update it, then try again.");
        if (store.Apps?.Any(a => a.Id == package) != true && !await store.Refresh()) throw new Refusal("offline", "Can't reach My Apps. Check your connection, then try again.");
        var app = store.Apps!.Find(a => a.Id == package); if (app == null || app.IsStore || !who.Is(app.Latest.Proof!)) { Log.Write($"{who.Program} {who.Family} says it is {package}"); throw new Refusal("unknown-app", app?.Latest.Proof!.Mode == InstallMode.Package ? $"My Apps does not know this copy of {app.Name}." : "My Apps does not know this app. Install it from My Apps."); }
        answering++;
        try { if (!await Asked(app, left)) throw new Refusal("cancelled", "You did not sign in."); left.ThrowIfCancellationRequested(); return new() { ["key"] = await account.KeyFor(package), ["name"] = account.Name, ["email"] = account.Email }; }
        finally { answering--; }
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
