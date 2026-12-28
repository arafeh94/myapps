using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;

namespace MyApps;

/// <summary>
/// The way of the menu up from behind the taskbar and down again, as Start moves: 0 is behind it, 1 is up. Only the window moves, a step for
/// each picture of the screen. Another direction in the middle goes on from where it is.
/// </summary>
/// <param name="move">Puts the windows there.</param>
sealed class Slide(Action<double> move)
{
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
    public const int Up = 250, Down = 170;
    readonly Dispatcher ui = Dispatcher.CurrentDispatcher; readonly Stopwatch since = new(); double from; bool up; int turn, time; volatile bool running; int waiting; Action? done;

    public double At { get; private set; }
#if TEST
    internal static Action<double>? Stepped;
#endif
    /// <summary>The curves of Start: it comes fast and settles, and it leaves slowly at first. Both are cubic: (0,0,0,1) and (1,0,1,1).</summary>
    internal static double Curve(bool up, double t)
    {
        if (t <= 0) return 0; if (t >= 1) return 1; if (up) { var r = Math.Pow(t, 1 / 3d); return 3 * r * r - 2 * t; }
        var s = 1 - Math.Pow(1 - t, 1 / 3d); return s * s * s;
    }
    /// <summary>At once.</summary>
    public void Put(double at) { turn++; running = false; done = null; At = at; move(at); }
    public void Go(bool up, Action done)
    {
        this.up = up; this.done = done; from = At; var left = up ? 1 - from : from; time = (int)((up ? Up : Down) * Math.Max(.35, left)); var mine = ++turn; since.Restart(); if (left <= 0) { Put(up ? 1 : 0); done(); return; }
        if (running) return; running = true; new Thread(Beat) { IsBackground = true, Name = "Menu", Priority = ThreadPriority.AboveNormal }.Start();
    }
    /// <summary>In its own thread, because it waits for the screen: each time a picture was shown, the next step is due.</summary>
    void Beat()
    {
        var t = new Stopwatch(); while (running && !ui.HasShutdownStarted)
        {
            t.Restart(); if (DwmFlush() != 0 || t.ElapsedMilliseconds < 1) Thread.Sleep(6); // no screen to wait for
            if (Interlocked.Exchange(ref waiting, 1) == 0) ui.BeginInvoke(DispatcherPriority.Send, new Action(Step));
        }
    }
    void Step()
    {
        waiting = 0; if (!running) return; var t = Curve(up, since.Elapsed.TotalMilliseconds / time); At = up ? from + (1 - from) * t : from * (1 - t); move(At);
#if TEST
        Stepped?.Invoke(At);
#endif
        if (t < 1) return;
        running = false; var d = done; done = null; d?.Invoke();
    }
}
