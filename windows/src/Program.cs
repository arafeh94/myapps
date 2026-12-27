using System;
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
    readonly Store store; MainWindow? window; Toast? toast;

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
        Startup += (_, _) => { timer.Start(); if (!background) Show(); else Native.GiveBackMemory(); };
        SessionEnding += (_, _) => Shutdown();
    }

    async void Tick()
    {
        try { await store.Tick(Native.Idle()); Tell(); if (window == null && toast == null) Native.GiveBackMemory(); }
        catch (Exception e) { Log.Write(e); }
    }

    void Show()
    {
        if (window == null)
        {
            window = new MainWindow(store);
            window.Closed += async (_, _) =>
            {
                window = null; while (store.Busy) await Task.Delay(200); // never stops in the middle of putting an app in place
                if (window != null) return;
                if (store.Settings.StartWithWindows) _ = Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(Native.GiveBackMemory)); else Shutdown();
            };
            window.Show();
        }
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
#if !TEST
        window.Activate();
#endif
        _ = store.Refresh();
    }

    void Tell()
    {
        if (!store.Settings.Tell || toast != null || window != null || !Native.MayInterrupt()) return;
        var a = store.Updates.FirstOrDefault(x => !store.Settings.Told.Contains(Store.Mark(x))); if (a == null) return;
        store.Settings.Told.RemoveAll(t => t.StartsWith(a.Id + " ", StringComparison.Ordinal)); store.Settings.Told.Add(Store.Mark(a)); store.Settings.Save();
        toast = new Toast(a, () => _ = store.Install(a)); toast.Closed += (_, _) => toast = null; toast.Show();
    }
}
