using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace MyApps;

sealed class Device(string id, string platform, string name, string os, DateTime seen, bool thisOne)
{
    public readonly string Id = id, Platform = platform, Name = name, Os = os; public readonly DateTime Seen = seen; public readonly bool ThisOne = thisOne;
}
/// <summary>Limit: what it may save in the account, or 0 when the server is from before that.</summary>
sealed class AccountApp(string id, long used, long limit = 0) { public readonly string Id = id; public readonly long Used = used, Limit = limit; }
/// <summary>The server or Google said no. Code is for the program, the message for the person.</summary>
sealed class Refusal(string code, string text) : Exception(text) { public readonly string Code = code; }

/// <summary>
/// The person who is signed in on this PC. Only My Apps knows Google; other apps get their own keys from here (see Broker).
/// Used from the window's thread only.
/// </summary>
sealed class Account
{
    const string GoogleClient = "106179346401-ubme1mokgu1ht0ffi5ob9ttlhtrhsfq7.apps.googleusercontent.com";
    static readonly HttpClient web = new() { BaseAddress = new Uri(Places.Cloud), Timeout = Timeout.InfiniteTimeSpan };
    static string FilePath => Path.Combine(Places.Data, "account.dat");

    string? key; List<string> known = []; CancellationTokenSource listening = new(); bool loading;
    public bool SignedIn => key != null;
    public string Name { get; private set; } = "";
    public string Email { get; private set; } = "";
    /// <summary>Tells accounts apart in the settings, without saying whose they are. Empty while nobody is signed in.</summary>
    public string Tag { get { if (key == null) return ""; if (tagOf != Email) { using var sha = SHA256.Create(); tag = Url64(sha.ComputeHash(Encoding.UTF8.GetBytes("myapps|" + Email.ToLowerInvariant()))).Substring(0, 22); tagOf = Email; } return tag; } }
    string? tagOf; string tag = "";
    public string Initial => (Name != "" ? Name : Email).Trim() is { Length: > 0 } n ? new StringInfo(n).SubstringByTextElements(0, 1).ToUpperInvariant() : "?";
    public List<Device>? Devices { get; private set; }
    public List<AccountApp> Apps { get; private set; } = [];
    public long Used { get; private set; }
    public long Limit { get; private set; }
    public bool Offline { get; private set; }

    public event Action? Changed;
    /// <summary>Somebody signed in on a device this PC has not seen before.</summary>
    public event Action<Device>? DeviceAdded;

    public Account()
    {
        try
        {
            if (!File.Exists(FilePath)) return;
            var d = Parse(Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(FilePath), null, DataProtectionScope.CurrentUser)));
            Name = (string)d["name"]; Email = (string)d["email"]; known = ((IEnumerable)d["known"]).Cast<string>().ToList(); key = (string)d["key"];
        }
        catch (Exception e) when (e is IOException or CryptographicException or ArgumentException or InvalidOperationException or KeyNotFoundException or InvalidCastException or UnauthorizedAccessException) { Log.Write(e); key = null; } // damaged: sign in again
    }

    void Save()
    {
        try
        {
            if (key == null) { File.Delete(FilePath); return; }
            Directory.CreateDirectory(Places.Data); var part = FilePath + ".part";
            File.WriteAllBytes(part, ProtectedData.Protect(Encoding.UTF8.GetBytes(Json().Serialize(new Dictionary<string, object> { ["key"] = key, ["name"] = Name, ["email"] = Email, ["known"] = known })), null, DataProtectionScope.CurrentUser));
            if (File.Exists(FilePath)) File.Replace(part, FilePath, null); else File.Move(part, FilePath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write(e); }
    }

    // ---- signing in

    public async Task SignIn(CancellationToken stop)
    {
        var proof = await AskGoogle(stop);
        proof["app"] = Places.StorePackage; proof["device"] = new Dictionary<string, object> { ["platform"] = "windows", ["name"] = Environment.MachineName, ["os"] = Model.WindowsName(Store.WindowsBuild) == "11" ? "Windows 11" : "Windows 10", ["machine"] = MachineId() };
        var a = await Send(HttpMethod.Post, "/v1/sign-in", proof, null, stop);
        key = (string)a["key"]; Name = (string)a["name"]; Email = (string)a["email"]; known = []; Devices = null; Offline = false; Save(); Changed?.Invoke(); Listen();
    }

    /// <summary>Opens the browser at Google and waits until the person is back with a code. The server checks the code with Google.</summary>
    static async Task<Dictionary<string, object>> AskGoogle(CancellationToken stop)
    {
        var verifier = Url64(Random(32)); var state = Url64(Random(16)); string challenge; using (var sha = SHA256.Create()) challenge = Url64(sha.ComputeHash(Encoding.ASCII.GetBytes(verifier)));
        var door = new TcpListener(IPAddress.Loopback, 0); door.Start();
        try
        {
            var back = $"http://127.0.0.1:{((IPEndPoint)door.LocalEndpoint).Port}/"; var s = Uri.EscapeDataString("openid email profile");
            OpenBrowser($"https://accounts.google.com/o/oauth2/v2/auth?response_type=code&prompt=select_account&scope={s}&client_id={GoogleClient}&redirect_uri={Uri.EscapeDataString(back)}&code_challenge_method=S256&code_challenge={challenge}&state={state}");
            var code = await Task.Run(() => WaitForCode(door, state, stop), stop); return new() { ["code"] = code, ["verifier"] = verifier, ["redirectUri"] = back };
        }
        finally { door.Stop(); }
    }
    internal static void OpenBrowser(string url)
    {
#if TEST
        if (Hooks.Browser != null) { Hooks.Browser(url); return; }
#endif
        using (Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })) { }
    }

    static string WaitForCode(TcpListener door, string state, CancellationToken stop)
    {
        for (var until = DateTime.UtcNow.AddMinutes(10); ;)
        {
            stop.ThrowIfCancellationRequested(); if (DateTime.UtcNow > until) throw new Refusal("too-long", "Signing in took too long. Try again.");
            if (!door.Pending()) { Thread.Sleep(50); continue; }
            try
            {
                using var c = door.AcceptTcpClient(); c.ReceiveTimeout = c.SendTimeout = 3000; var s = c.GetStream(); var m = Regex.Match(FirstLine(s), @"\AGET /\?(\S*) HTTP/1\.[01]\z");
                var q = m.Groups[1].Value.Split('&').Select(p => p.Split(['='], 2)).Where(p => p.Length == 2).GroupBy(p => p[0]).ToDictionary(g => g.Key, g => Uri.UnescapeDataString(g.First()[1].Replace('+', ' ')));
                var ours = q.TryGetValue("state", out var given) && given == state; q.TryGetValue("code", out var code); // anything else on this PC can knock here too
                Reply(s, ours ? "200 OK" : "404 Not Found", !ours ? "Nothing here." : code != null ? "You are signed in. You can close this tab." : "You did not sign in. You can close this tab.");
                if (ours) return code ?? throw new Refusal("cancelled", "You did not sign in.");
            }
            catch (Exception e) when (e is IOException or SocketException) { } // a browser that knocks and leaves
        }
    }
    /// <summary>Reads the whole request: closing with something unread would cut the browser off before it gets the answer.</summary>
    static string FirstLine(Stream s)
    {
        var b = new StringBuilder(); int c; while (b.Length < 32000 && (c = s.ReadByte()) >= 0) { b.Append((char)c); if (c == '\n' && b.Length > 3 && b.ToString(b.Length - 4, 4) == "\r\n\r\n") break; }
        var all = b.ToString(); var end = all.IndexOf('\r'); return end < 0 ? "" : all.Substring(0, end);
    }
    static void Reply(Stream s, string status, string text)
    {
        var page = Encoding.UTF8.GetBytes($"<!doctype html><meta charset=utf-8><meta name=color-scheme content='light dark'><title>My Apps</title><body style='font:18px Segoe UI,sans-serif;display:grid;place-items:center;height:90vh'>{text}");
        var head = Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\ncontent-type: text/html; charset=utf-8\r\ncontent-security-policy: default-src 'none'; style-src 'unsafe-inline'\r\ncontent-length: {page.Length}\r\nconnection: close\r\n\r\n");
        s.Write(head, 0, head.Length); s.Write(page, 0, page.Length); s.Flush();
    }

    // ---- what the account page does

    public async Task Refresh()
    {
        if (key == null || loading) return; loading = true;
        try
        {
            var asked = key; var a = await Send(HttpMethod.Get, "/v1/account", null, asked, default); if (key != asked) return;
            Name = (string)a["name"]; Email = (string)a["email"]; Used = Number(a["used"]); Limit = Number(a["limit"]);
            Devices = Each(a["devices"]).Select(d => new Device((string)d["id"], (string)d["platform"], (string)d["name"], (string)d["os"], DateTime.Parse((string)d["seen"], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal), (bool)d["thisOne"])).OrderByDescending(d => d.ThisOne).ToList();
            Apps = Each(a["apps"]).Select(x => new AccountApp((string)x["package"], Number(x["used"]), x.TryGetValue("limit", out var most) ? Number(most) : 0)).ToList(); Offline = false;
            // The first list after signing in is what already was; after that, one that was not there is news.
            var news = known.Count == 0 ? [] : Devices.Where(d => !d.ThisOne && !known.Contains(d.Id)).ToList(); known = Devices.Select(d => d.Id).ToList(); Save(); Changed?.Invoke(); foreach (var d in news) DeviceAdded?.Invoke(d);
        }
        catch (Refusal e) when (e.Code == "signed-out") { Forget(); }
        catch (Exception e) when (Expected(e)) { Log.Write(e.Message); if (!Offline) { Offline = true; Changed?.Invoke(); } }
        finally { loading = false; }
    }

    public async Task SignOut() { try { await Send(HttpMethod.Post, "/v1/sign-out", [], key, default); } catch (Exception e) when (Expected(e)) { Log.Write(e.Message); } Forget(); }
    public async Task SignOutAll() { await Do(HttpMethod.Post, "/v1/sign-out-all", []); Forget(); }
    public async Task SignOut(Device d) { await Do(HttpMethod.Delete, "/v1/devices/" + d.Id, null); await Refresh(); }
    public async Task Remove(AccountApp a) { await Do(HttpMethod.Delete, "/v1/apps/" + a.Id, null); await Refresh(); }
    /// <summary>Google asks again who it is, so an unlocked PC is not enough to delete everything.</summary>
    public async Task Delete(CancellationToken stop) { await Do(HttpMethod.Post, "/v1/delete-account", await AskGoogle(stop)); Forget(); }
    public async Task<string> KeyFor(string package) { var k = (string)(await Do(HttpMethod.Post, "/v1/apps", new() { ["app"] = package }))["key"]; _ = Refresh(); return k; }

    // ---- for AI for apps: see AiLine

    /// <summary>What the server calls this PC. Null until the list of devices was here once.</summary>
    public string? PcId => Devices?.Find(d => d.ThisOne)?.Id;
    /// <param name="patience">In milliseconds, when the server may take longer than usual.</param>
    internal Task<Dictionary<string, object>> Ai(HttpMethod m, string path, Dictionary<string, object>? body, int patience = Usual) => Do(m, "/v1/ai" + path, body, patience);
    /// <summary>The same without the window's thread, for the moment before Windows sleeps or My Apps closes.</summary>
    internal Task LastWords(IEnumerable<string> paths, Dictionary<string, object> body)
    {
        var k = key; return Task.WhenAll(paths.Select(p => Task.Run(async () => { try { await Send(HttpMethod.Post, "/v1/ai" + p, body, k, default); } catch (Exception e) when (Expected(e)) { } })));
    }
    /// <summary>An answer that stays open.</summary>
    internal async Task<HttpResponseMessage> AiLine(Dictionary<string, object> body, CancellationToken stop)
    {
        using var ask = new HttpRequestMessage(HttpMethod.Post, "/v1/ai/work") { Content = new StringContent(Json().Serialize(body), Encoding.UTF8, "application/json") }; ask.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        var a = await web.SendAsync(ask, HttpCompletionOption.ResponseHeadersRead, stop); if (a.IsSuccessStatusCode) return a;
        using (a) { if (a.StatusCode == HttpStatusCode.Unauthorized) _ = Refresh(); throw new HttpRequestException($"/v1/ai/work: {(int)a.StatusCode}"); }
    }

    async Task<Dictionary<string, object>> Do(HttpMethod m, string path, Dictionary<string, object>? body, int patience = Usual)
    {
        try { return await Send(m, path, body, key, default, patience); } catch (Refusal e) when (e.Code == "signed-out") { Forget(); throw; }
    }
    void Forget() { if (key == null) return; key = null; Name = Email = ""; Devices = null; Apps = []; known = []; listening.Cancel(); Save(); Changed?.Invoke(); }

    // ---- hearing about new devices, and about being signed out from elsewhere

    /// <summary>Keeps one connection open while somebody is signed in. Whatever is missed while it is away shows in the list when it is back.</summary>
    public async void Listen()
    {
        listening.Cancel(); if (key == null) return; var stop = (listening = new()).Token; var wait = 2;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var ask = new HttpRequestMessage(HttpMethod.Get, "/v1/listen"); ask.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
                using var a = await web.SendAsync(ask, HttpCompletionOption.ResponseHeadersRead, stop); if (a.StatusCode == HttpStatusCode.Unauthorized) { Forget(); return; } a.EnsureSuccessStatusCode();
                using var end = stop.Register(() => a.Dispose()); using var s = new StreamReader(await a.Content.ReadAsStreamAsync(), Encoding.UTF8);
                while (true)
                {
                    var read = s.ReadLineAsync(); _ = read.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted); if (await Task.WhenAny(read, Task.Delay(70000, stop)) != read) break; // the server says something every 25 seconds
                    if (await read is not { } line) break; if (line is "event: signed-out") { await Refresh(); break; }
                    if (line is "event: ready" or "event: device-added") { wait = 2; await Refresh(); }
                }
            }
            catch (Exception e) when (Expected(e)) { if (!stop.IsCancellationRequested) Log.Write("Listening: " + e.Message); }
            try { await Task.Delay(TimeSpan.FromSeconds(wait), stop); } catch (OperationCanceledException) { return; } wait = Math.Min(300, wait * 2);
        }
    }

    // ---- talking to the server

    public static bool Expected(Exception e) => e is HttpRequestException or Refusal or OperationCanceledException or IOException or ObjectDisposedException or System.ComponentModel.Win32Exception;
    /// <summary>What to tell the person when something did not work.</summary>
    public static string Say(Exception e) => e switch { Refusal r => r.Message, System.ComponentModel.Win32Exception => "The browser did not open.", _ => "Can't reach My Apps. Check your connection, then try again." };

    internal const int Usual = 20000;
    static async Task<Dictionary<string, object>> Send(HttpMethod m, string path, Dictionary<string, object>? body, string? key, CancellationToken stop, int patience = Usual)
    {
        using var ask = new HttpRequestMessage(m, path); if (body != null) ask.Content = new StringContent(Json().Serialize(body), Encoding.UTF8, "application/json"); if (key != null) ask.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        using var time = CancellationTokenSource.CreateLinkedTokenSource(stop); time.CancelAfter(patience);
        using var a = await web.SendAsync(ask, time.Token); var text = await a.Content.ReadAsStringAsync(); Dictionary<string, object>? said = null;
        try { said = Parse(text); } catch (Exception e) when (e is ArgumentException or InvalidOperationException) { }
        if (a.IsSuccessStatusCode && said != null) return said;
        if (said != null && said.TryGetValue("code", out var c) && c is string code) throw new Refusal(code, code switch { "closed" => "My Apps takes no new accounts right now.", "too-many-devices" => "Too many devices. Sign one out first.", "other-account" => "That is a different Google account.", "slow-down" => "Too many tries. Wait a moment, then try again.", _ => "You were signed out. Sign in again." });
        if (a.StatusCode == HttpStatusCode.Unauthorized) throw new Refusal("google", "Google did not accept the sign-in. Try again.");
        throw new HttpRequestException($"{path}: {(int)a.StatusCode}");
    }
    static JavaScriptSerializer Json() => new() { MaxJsonLength = 8 * 1024 * 1024 };
    internal static Dictionary<string, object> Parse(string text) => Json().Deserialize<Dictionary<string, object>>(text) ?? throw new ArgumentException("Empty answer");
    internal static string Text(Dictionary<string, object> d) => Json().Serialize(d);
    static IEnumerable<Dictionary<string, object>> Each(object list) => ((IEnumerable)list).Cast<Dictionary<string, object>>();
    static long Number(object n) => Convert.ToInt64(n, CultureInfo.InvariantCulture);
    static byte[] Random(int n) { var b = new byte[n]; using var r = RandomNumberGenerator.Create(); r.GetBytes(b); return b; }
    static string Url64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    /// <summary>The same for every sign-in of this person on this PC, so it is one device in the list. The server keeps only a hash of it.</summary>
    static string MachineId()
    {
#if TEST
        if (Environment.GetEnvironmentVariable("MYAPPS_TEST_MACHINE") is { } t) return t;
#endif
        using var h = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64); using var k = h.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography"); using var me = WindowsIdentity.GetCurrent(); using var sha = SHA256.Create();
        return Url64(sha.ComputeHash(Encoding.UTF8.GetBytes($"myapps|{k?.GetValue("MachineGuid") ?? Environment.MachineName}|{me.User}")));
    }
}
