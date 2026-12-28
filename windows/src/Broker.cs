using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace MyApps;

/// <summary>
/// The door for other apps on this PC. The SDK knocks and says which app it is; My Apps checks that it really is that app, asks the
/// person, and gives the app a key that reaches only its own data. One line of JSON each way.
/// </summary>
sealed class Broker(Broker.Handler answer)
{
    /// <summary>Runs on the window's thread. `left` ends when the app that asked gives up.</summary>
    public delegate Task<Dictionary<string, object>> Handler(string want, string package, Dictionary<string, object> ask, Caller who, CancellationToken left);

    /// <summary>In bytes: what anyone may say, and what a question for the AI may. Asks: how many of those may wait at once; the pipe has 8 places, and signing in must always find one.</summary>
    const int Most = 4000, MostQuestion = 400000, Asks = 4;
    int asks;

    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetNamedPipeClientProcessId(IntPtr pipe, out uint process);

    [DllImport("kernel32.dll", SetLastError = true)] static extern SafeProcessHandle OpenProcess(uint access, bool inherit, uint process);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, StringBuilder name, ref int size);
    /// <summary>The program at the other end, also when it runs as administrator and My Apps does not.</summary>
    static Caller Who(NamedPipeServerStream p)
    {
        var name = new StringBuilder(1024); var size = name.Capacity; if (!GetNamedPipeClientProcessId(p.SafePipeHandle.DangerousGetHandle(), out var id)) throw new IOException("Who is asking?");
        using var who = OpenProcess(0x1000, false, id); if (who.IsInvalid || !QueryFullProcessImageName(who, 0, name, ref size)) throw new IOException("Who is asking?"); return Caller.Of(who, name.ToString());
    }

    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetNamedPipeServerProcessId(IntPtr pipe, out uint process);
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(uint process);
    /// <summary>In a second My Apps: the running one shows the page of this app, or Home when the store doesn't have it. False when it did not answer.</summary>
    public static bool OpenPage(string app)
    {
        try
        {
            using var p = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous); p.Connect(10000); // the running one may just be starting
            if (GetNamedPipeServerProcessId(p.SafePipeHandle.DangerousGetHandle(), out var id)) AllowSetForegroundWindow(id); // Windows lets only the program that was just started come to the front
            var b = Encoding.UTF8.GetBytes(Account.Text(new() { ["v"] = 1, ["want"] = "open", ["app"] = app, ["else"] = "home" }) + "\n"); p.Write(b, 0, b.Length);
            var said = p.ReadAsync(new byte[1], 0, 1); return said.Wait(10000) && said.Result > 0; // it looks up who asks, so this one stays until then
        }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException or AggregateException) { Log.Write(e); return false; }
    }

    public static string PipeName { get { using var me = WindowsIdentity.GetCurrent(); return "MyApps." + me.User + Places.PipeEnd; } }

    static NamedPipeServerStream Open()
    {
        // Only this person's programs, on this PC. FirstPipeInstance is not possible with several, so the SDK checks who it talks to.
        using var me = WindowsIdentity.GetCurrent(); var rights = new PipeSecurity();
        rights.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny)); rights.AddAccessRule(new PipeAccessRule(me.User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        return new NamedPipeServerStream(PipeName, PipeDirection.InOut, 8, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, rights);
    }

    public async void Start(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            NamedPipeServerStream? p = null;
            try { p = Open(); await p.WaitForConnectionAsync(stop); Serve(p); }
            catch (Exception e) when (e is IOException or OperationCanceledException or UnauthorizedAccessException) { p?.Dispose(); if (stop.IsCancellationRequested) return; Log.Write(e); try { await Task.Delay(1000, stop); } catch (OperationCanceledException) { return; } }
        }
    }

    /// <summary>One line, in blocks. Only a question for the AI may be long; one that is too long is still read to its end, or the app would never hear why.</summary>
    static async Task<string> Line(NamedPipeServerStream p)
    {
        var all = new MemoryStream(); var part = new byte[8192]; var big = false; var tooBig = false;
        while (true)
        {
            var n = await p.ReadAsync(part, 0, part.Length); var end = Array.IndexOf(part, (byte)'\n', 0, n); if (!tooBig) all.Write(part, 0, end < 0 ? n : end);
            if (!big && all.Length > Most) { if (!Regex.IsMatch(Encoding.UTF8.GetString(all.GetBuffer(), 0, Most), "\"want\"\\s*:\\s*\"ai-ask\"")) throw new ArgumentException("Too long"); big = true; }
            if (all.Length > MostQuestion) { tooBig = true; all.SetLength(0); } if (n == 0 || end >= 0) break;
        }
        return tooBig ? throw AiForApps.No("question-too-big") : Encoding.UTF8.GetString(all.GetBuffer(), 0, (int)all.Length);
    }

    async void Serve(NamedPipeServerStream p)
    {
        using (p) using (var left = new CancellationTokenSource())
        {
            var asking = false;
            try
            {
                Dictionary<string, object> said;
                try
                {
                    string line; using (var slow = new CancellationTokenSource(5000)) using (slow.Token.Register(p.Dispose)) line = await Line(p);
                    var ask = Account.Parse(line); var who = Who(p); var want = ask["want"] as string ?? ""; if (want == "ai-ask") { if (asks >= Asks) throw AiForApps.No("too-many"); asks++; asking = true; }
                    _ = p.ReadAsync(new byte[1], 0, 1).ContinueWith(t => { _ = t.Exception; try { left.Cancel(); } catch (ObjectDisposedException) { } }); // says nothing more: this ends when it hangs up
                    said = await answer(want, ask.TryGetValue("app", out var a) ? a as string ?? "" : "", ask, who, left.Token);
                }
                catch (Refusal e) { said = new() { ["error"] = e.Code, ["message"] = e.Message }; }
                catch (OperationCanceledException) { said = new() { ["error"] = "cancelled", ["message"] = "You did not sign in." }; }
                catch (Exception e) when (Account.Expected(e)) { Log.Write(e); said = new() { ["error"] = "offline", ["message"] = Account.Say(e) }; }
                catch (Exception e) when (e is ArgumentException or KeyNotFoundException or InvalidOperationException) { Log.Write("Another app said something unknown: " + e.GetType().Name); said = new() { ["error"] = "not-understood", ["message"] = "My Apps did not understand that. Update it, then try again." }; }
                if (left.IsCancellationRequested) return;
                var b = Encoding.UTF8.GetBytes(Account.Text(said) + "\n"); using (var slow = new CancellationTokenSource(10000)) using (slow.Token.Register(p.Dispose)) await p.WriteAsync(b, 0, b.Length); // an app that doesn't listen may not keep the place
                 await p.FlushAsync(); await Task.WhenAny(Task.Delay(3000), Task.Run(() => { try { p.WaitForPipeDrain(); } catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { } }));
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { if (!left.IsCancellationRequested) Log.Write(e); }
            finally { if (asking) asks--; }
        }
    }
}
