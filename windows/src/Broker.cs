using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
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
    public delegate Task<Dictionary<string, object>> Handler(string want, string package, string program, CancellationToken left);

    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetNamedPipeClientProcessId(IntPtr pipe, out uint process);

    [DllImport("kernel32.dll", SetLastError = true)] static extern SafeProcessHandle OpenProcess(uint access, bool inherit, uint process);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, StringBuilder name, ref int size);
    /// <summary>The program at the other end, also when it runs as administrator and My Apps does not.</summary>
    static string Program(NamedPipeServerStream p)
    {
        var name = new StringBuilder(1024); var size = name.Capacity; if (!GetNamedPipeClientProcessId(p.SafePipeHandle.DangerousGetHandle(), out var id)) throw new IOException("Who is asking?");
        using var who = OpenProcess(0x1000, false, id); if (who.IsInvalid || !QueryFullProcessImageName(who, 0, name, ref size)) throw new IOException("Who is asking?"); return name.ToString();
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

    async void Serve(NamedPipeServerStream p)
    {
        using (p) using (var left = new CancellationTokenSource())
            try
            {
                var line = new List<byte>(); var one = new byte[1]; using (var slow = new CancellationTokenSource(5000)) using (slow.Token.Register(p.Dispose))
                    while (line.Count < 4000 && await p.ReadAsync(one, 0, 1) == 1 && one[0] != '\n') line.Add(one[0]);
                Dictionary<string, object> said;
                try
                {
                    var ask = Account.Parse(Encoding.UTF8.GetString(line.ToArray())); var program = Program(p);
                    _ = p.ReadAsync(new byte[1], 0, 1).ContinueWith(t => { _ = t.Exception; try { left.Cancel(); } catch (ObjectDisposedException) { } }); // says nothing more: this ends when it hangs up
                    said = await answer(ask["want"] as string ?? "", ask.TryGetValue("app", out var a) ? a as string ?? "" : "", program, left.Token);
                }
                catch (Refusal e) { said = new() { ["error"] = e.Code, ["message"] = e.Message }; }
                catch (OperationCanceledException) { said = new() { ["error"] = "cancelled", ["message"] = "You did not sign in." }; }
                catch (Exception e) when (Account.Expected(e)) { Log.Write(e); said = new() { ["error"] = "offline", ["message"] = Account.Say(e) }; }
                catch (Exception e) when (e is ArgumentException or KeyNotFoundException or InvalidOperationException) { Log.Write(e); said = new() { ["error"] = "not-understood", ["message"] = "My Apps did not understand that. Update it, then try again." }; }
                if (left.IsCancellationRequested) return;
                var b = Encoding.UTF8.GetBytes(Account.Text(said) + "\n"); await p.WriteAsync(b, 0, b.Length); await p.FlushAsync(); await Task.WhenAny(Task.Delay(3000), Task.Run(() => { try { p.WaitForPipeDrain(); } catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { } }));
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { if (!left.IsCancellationRequested) Log.Write(e); }
    }
}
