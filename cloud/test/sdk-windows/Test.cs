using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MyAppsSdk;

/// <summary>Stands in for My Apps at its pipe. The real one is tested in windows/test/run.py.</summary>
sealed class PretendStore
{
    public readonly string Pipe = "MyApps.sdk-test." + Guid.NewGuid().ToString("N"); public string Who; public readonly List<string> Asked = new List<string>(); readonly string machine;
    public PretendStore(string machine, string who) { this.machine = machine; Who = who; new Thread(Serve) { IsBackground = true }.Start(); }
    void Serve()
    {
        while (true)
            using (var p = new NamedPipeServerStream(Pipe, PipeDirection.InOut, 1))
                try
                {
                    p.WaitForConnection(); var r = new StreamReader(p, new UTF8Encoding(false)); var line = r.ReadLine(); if (line == null) continue; lock (Asked) Asked.Add(line); if (Who == "asleep") { r.ReadLine(); continue; } if (Who == "crash") continue;
                    var b = Encoding.UTF8.GetBytes(T.Control("/key?who=" + Who + "&machine=" + machine) + "\n"); p.Write(b, 0, b.Length); p.WaitForPipeDrain();
                }
                catch (IOException) { }
    }
}

/// <summary>Stands in for "AI for apps" in My Apps, at its pipe: docs/ai.md, section 6. The real one is tested in windows/test/run.py.</summary>
sealed class PretendAi : IDisposable
{
    /// <summary>State is what it says. How: echo, wait (until the app hangs up), crash, silent, old (a My Apps from before, which reads 4000 bytes and knows no questions), or the code it refuses with.</summary>
    public readonly string Pipe = "MyApps.sdk-test." + Guid.NewGuid().ToString("N"); public volatile string State = "ready", How = "echo"; public readonly List<string> Asked = new List<string>(); public int Left; volatile bool over;
    public PretendAi() { for (var i = 0; i < 6; i++) new Thread(Serve) { IsBackground = true }.Start(); }
    public string Last { get { lock (Asked) return Asked.Last(); } } public int Count { get { lock (Asked) return Asked.Count; } }
    public void Dispose() { over = true; }
    void Serve()
    {
        while (!over)
            using (var p = new NamedPipeServerStream(Pipe, PipeDirection.InOut, 6, PipeTransmissionMode.Byte, PipeOptions.Asynchronous))
                try
                {
                    p.WaitForConnection(); var how = How; var all = new List<byte>(); int b; while (all.Count < (how == "old" ? 4000 : 400000) && (b = p.ReadByte()) >= 0 && b != '\n') all.Add((byte)b); var line = Encoding.UTF8.GetString(all.ToArray()); lock (Asked) Asked.Add(line);
                    var asks = line.Contains("\"want\":\"ai-ask\""); string said = "{\"state\":\"" + State + "\",\"limits\":{\"question\":65536,\"answer\":262144,\"seconds\":120}}"; if (line.Contains("ai-allow")) { State = "ready"; said = "{\"state\":\"ready\"}"; }
                    if (how == "old") said = "{\"error\":\"not-understood\",\"message\":\"My Apps did not understand that.\"}";
                    else if (how == "unknown-app" || asks && how != "echo") { if (how == "crash") continue; if (how == "wait") { p.ReadByte(); Interlocked.Increment(ref Left); continue; } said = "{\"error\":\"" + how + "\",\"message\":\"No: " + how + "\"}"; }
                    else if (asks) { var parts = System.Text.RegularExpressions.Regex.Match(line, "\"parts\":\\[(.*?)\\]").Groups[1].Value; var text = System.Text.RegularExpressions.Regex.Match(line, "\"text\":(\"(?:[^\"\\\\]|\\\\.)*\")").Groups[1].Value; said = parts == "" ? "{\"answer\":" + text + "}" : "{\"parts\":{" + string.Join(",", parts.Split(',').Select(n => n + ":" + text)) + "}}"; }
                    var o = Encoding.UTF8.GetBytes(said + "\n"); p.Write(o, 0, o.Length); p.WaitForPipeDrain();
                }
                catch (IOException) { }
    }
}

/// <summary>A pretend app on a pretend PC: a list of things, kept the way ClipVault keeps its own.</summary>
sealed class Pc : IDisposable
{
    public readonly Dictionary<string, KeyValuePair<DateTime, string>> Things = new Dictionary<string, KeyValuePair<DateTime, string>>(); public readonly string Folder; public Cloud Cloud; public int SentAll, Out, Got, LimitThen; public bool Trip; public readonly PretendStore Store;
    public readonly List<Exception> Problems = new List<Exception>();
    public Pc(string name, string who) { Store = new PretendStore(name, who); Folder = Path.Combine(T.Root, name); Open(); }
    public void Open()
    {
        Cloud = new Cloud(new CloudOptions { Package = "com.arafeh.clipvault", Folder = Folder, Server = T.Server, MyApps = T.Me, MyAppsPipe = Store.Pipe, Log = e => { lock (Problems) Problems.Add(e); } });
        Cloud.SendEverything += () => { SentAll++; LimitThen = Cloud.ItemLimit; List<CloudChange> all; lock (Things) all = Things.Select(t => new CloudChange { Id = t.Key, Text = t.Value.Value, ChangedAt = t.Value.Key }).ToList(); Cloud.Save(all); };
        Cloud.Changed += list => { if (Trip) { Trip = false; throw new InvalidOperationException("the app tripped"); } lock (Things) foreach (var c in list) { Got++; if (c.Deleted) Things.Remove(c.Id); else Things[c.Id] = new KeyValuePair<DateTime, string>(c.ChangedAt, c.Text); } };
        Cloud.SignedOut += () => Out++; Cloud.Start();
    }
    public void Put(string id, string text) { lock (Things) Things[id] = new KeyValuePair<DateTime, string>(DateTime.UtcNow, text); Cloud.Save(id, text); }
    public void Drop(string id) { lock (Things) Things.Remove(id); Cloud.Delete(id); }
    public string this[string id] { get { lock (Things) return Things.ContainsKey(id) ? Things[id].Value : null; } }
    public int Count { get { lock (Things) return Things.Count; } }
    public void SignIn() { if (!Cloud.SignIn().Wait(20000)) throw new Exception("signing in hangs"); }
    public bool Settled { get { return Cloud.Status == CloudStatus.UpToDate && Cloud.NotSent == 0; } }
    public void Dispose() { Cloud.Dispose(); }
}

static class T
{
    public static readonly string Me = System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName; public static string Root, Server, control; static int passed;
    public static string Control(string path) { using (var w = new WebClient { Encoding = Encoding.UTF8 }) return w.DownloadString(control + path); }
    static void Check(string what, bool ok) { if (!ok) throw new Exception("FAILED: " + what); passed++; Console.WriteLine("ok " + what); }
    static void Until(string what, Func<bool> f, int seconds = 20) { var end = DateTime.UtcNow.AddSeconds(seconds); while (!f()) { if (DateTime.UtcNow > end) throw new Exception("Waited for: " + what); Thread.Sleep(20); } Check(what, true); }
    static string Code(Task t) { try { t.Wait(20000); return "none"; } catch (AggregateException e) { var c = e.InnerException as CloudException; return c == null ? e.InnerException.GetType().Name : c.Code; } }

    static int Main(string[] a)
    {
        Root = a[0]; Server = a[1]; control = a[2]; ServicePointManager.DefaultConnectionLimit = 20;
        try { RunAi(); Run(); Console.WriteLine(passed + " checks pass"); return 0; } catch (Exception e) { Console.WriteLine(e); return 1; }
    }
    static AiState StateOf(Cloud c) { Thread.Sleep(2100); return c.GetAi().Result.State; }
    static void RunAi()
    {
        using (var my = new PretendAi()) using (var c = new Cloud(new CloudOptions { Package = "com.arafeh.clipvault", Folder = Path.Combine(Root, "ai"), Server = "http://127.0.0.1:1", MyApps = Me, MyAppsPipe = my.Pipe }))
        {
            my.How = "old"; Check("an old My Apps", c.GetAi().Result.State == AiState.OldStore && Code(c.Ask(new string('x', 60000))) == "old-store" && Code(c.AskParts("x", "y", new[] { "a" })) == "old-store"); Check("and it never gets a question", my.Asked.All(x => x.Contains("ai-state"))); my.How = "echo";
            foreach (var s in new Dictionary<string, AiState> { { "ready", AiState.Ready }, { "needs-allow", AiState.NeedsAllow }, { "off", AiState.Off }, { "no-ai", AiState.NoAi }, { "not-declared", AiState.NotDeclared }, { "limit", AiState.Limit }, { "something new", AiState.Off } }) { my.State = s.Key; Check("the state " + s.Key, StateOf(c) == s.Value); }
            my.How = "unknown-app"; using (var c2 = new Cloud(new CloudOptions { Package = "com.arafeh.clipvault", Folder = Path.Combine(Root, "ai4"), Server = "http://127.0.0.1:1", MyApps = Me, MyAppsPipe = my.Pipe })) Check("a copy that is not the store's asks", Code(c2.Ask("x")) == "not-declared"); Check("a copy that is not the store's", StateOf(c) == AiState.NotDeclared); my.How = "echo"; Check("it says which app it is", my.Last == "{\"v\":1,\"want\":\"ai-state\",\"app\":\"com.arafeh.clipvault\"}");
            Thread.Sleep(2100); var n = my.Count; for (var i = 0; i < 5000; i++) c.GetAi().Wait(); Check("the state can be asked often", my.Count - n <= 2);
            my.State = "needs-allow"; Check("before Allow", StateOf(c) == AiState.NeedsAllow); Check("Allow", c.AllowAi().Result.State == AiState.Ready && c.GetAi().Result.State == AiState.Ready);
            var hard = "a \"b\" \\ </script>\r\n \u0645\u0631\u062d\u0628\u0627 \ud83d\ude00"; Check("an answer", c.Ask(hard, "Reply kindly").Result == hard); Check("what the app wants stays apart from the text", my.Last.Contains("\"instructions\":\"Reply kindly\"") && !my.Last.Contains("parts"));
            Check("no instructions", c.Ask("x").Result == "x" && !my.Last.Contains("instructions")); var most = new string('<', 65000); Check("a long one", c.Ask(most).Result == most); n = my.Count; Check("too long", Code(c.Ask(new string('\u0645', 33000))) == "question-too-big" && my.Count == n);
            var parts = c.AskParts(hard, "Two ways", new[] { "formal", "casual_2" }).Result; Check("an answer in parts", parts.Count == 2 && parts["formal"] == hard && parts["casual_2"] == hard && my.Last.Contains("\"parts\":[\"formal\",\"casual_2\"]"));
            n = my.Count; foreach (var bad in new[] { new string[0], new[] { "a", "a" }, new[] { "A" }, new[] { "1a" }, new[] { "a b" }, new[] { "a\n" }, new[] { new string('a', 33) }, new string[] { null }, Enumerable.Range(0, 9).Select(i => "p" + i).ToArray() }) try { c.AskParts("x", "y", bad); Check("wrong names", false); } catch (ArgumentException) { } Check("wrong names are refused here", my.Count == n);
            foreach (var code in new[] { "off", "no-ai", "needs-allow", "not-declared", "limit", "expired", "failed", "cancelled", "answer-too-big", "too-many", "not-understood" }) { my.How = code; var e = (CloudException)c.Ask("x").ContinueWith(t => t.Exception.InnerException).Result; Check("the error " + code, e.Code == code && e.Message == "No: " + code); }
            my.How = "crash"; Check("My Apps closing in the middle", Code(c.Ask("x")) == "off"); my.How = "wait"; var stop = new CancellationTokenSource(); n = my.Count; var going = c.Ask("x", null, stop.Token); Until("it works on it", () => my.Count == n + 1); stop.Cancel(); Check("it can be stopped", Code(going) == "TaskCanceledException"); Until("which My Apps hears", () => my.Left == 1);
            Check("stopped before it began", Code(c.Ask("x", null, stop.Token)) == "TaskCanceledException" && my.Count == n + 1); my.How = "echo";
            // At any moment: an answer after that, or being stopped, but never an answer to somebody who had stopped it while it was still going.
            int late = 0, had = 0; for (var i = 0; i < 300; i++) { var s = new CancellationTokenSource(); var t = c.Ask("y" + i, null, s.Token); if (i % 3 != 0) Thread.SpinWait(i * 400); else Thread.Sleep(i % 5); var done = t.IsCompleted; s.Cancel(); try { t.Wait(20000); if (done) had++; else late++; } catch (AggregateException) { } } Check("no answer after it was stopped (" + had + " were there before, " + late + " after)", late <= 1); // one may end just between the two lines above
        }
        using (var none = new Cloud(new CloudOptions { Package = "com.arafeh.clipvault", Folder = Path.Combine(Root, "ai2"), Server = "http://127.0.0.1:1", MyApps = Path.Combine(Root, "MyApps.exe") })) Check("without My Apps", none.GetAi().Result.State == AiState.OldStore && Code(none.Ask("x")) == "no-store");
        using (var closed = new Cloud(new CloudOptions { Package = "com.arafeh.clipvault", Folder = Path.Combine(Root, "ai3"), Server = "http://127.0.0.1:1", MyApps = Me, MyAppsPipe = "MyApps.nobody" })) Check("looking never starts My Apps", closed.GetAi().Result.State == AiState.Off);
    }
    static void Run()
    {
        // The server's epoch of an account that has nothing for this app is null. Kept as anything else, the next start would begin all over.
        using (var e = new Pc("empty", "quin")) { e.SignIn(); Until("in an empty account", () => e.Settled && !e.Cloud.FirstTime); e.Cloud.Dispose(); e.Open(); Until("again after a restart", () => e.Settled); Thread.Sleep(500); Check("which starts nothing over", e.SentAll == 1 && e.Problems.Count == 0 && e.Settled); }
        var a = new Pc("pc", "ann"); var b = new Pc("laptop", "ann");
        a.Put("early", "made before signing in"); Check("without an account nothing waits to be sent", a.Cloud.NotSent == 0 && !a.Cloud.IsSignedIn);
        var alone = new List<Exception>(); using (var quiet = new Cloud(new CloudOptions { Package = "com.arafeh.clipvault", Folder = Path.Combine(Root, "alone"), Server = "http://127.0.0.1:1", MyApps = Path.Combine(Root, "MyApps.exe"), MyAppsPipe = a.Store.Pipe, Log = e => alone.Add(e) })) { quiet.Start(); quiet.Save("x", "y"); Thread.Sleep(1500); Check("an app nobody signed in to never looks for My Apps or its server", alone.Count == 0 && a.Store.Asked.Count == 0 && quiet.Status == CloudStatus.SignedOut && !quiet.HasMyApps); }
        Check("before anything is known the limit is the small one", a.Cloud.ItemLimit == Cloud.MaxItemBytes);
        a.Store.Who = "nobody"; Check("saying no in My Apps is told", Code(a.Cloud.SignIn()) == "cancelled"); a.Store.Who = "crash"; Check("My Apps closing is told", Code(a.Cloud.SignIn()) == "cancelled");
        Func<string, string, Cloud> odd1 = (exe, pipe) => new Cloud(new CloudOptions { Package = "com.arafeh.clipvault", Folder = Path.Combine(Root, "quiet"), Server = Server, MyApps = exe, MyAppsPipe = pipe });
        using (var none = odd1(Path.Combine(Root, "MyApps.exe"), a.Store.Pipe)) Check("without My Apps nobody can sign in", !none.HasMyApps && Code(none.SignIn()) == "no-store");
        var pages = new List<string>(); Func<string, Cloud> opens = exe => new Cloud(new CloudOptions { Package = "com.arafeh.clipvault", Folder = Path.Combine(Root, "opens"), Server = Server, MyApps = exe, MyAppsPipe = a.Store.Pipe, OpenPage = pages.Add });
        using (var none = opens(Path.Combine(Root, "MyApps.exe"))) { none.OpenMyApps().Wait(); none.OpenMyApps("com.arafeh.retouch").Wait(); Check("without My Apps its pages open on the web", pages.SequenceEqual(new[] { Server + "/", Server + "/app/com.arafeh.retouch" })); var bad = false; try { none.OpenMyApps("../x"); } catch (ArgumentException) { bad = true; } Check("only names of apps are taken", bad && pages.Count == 2); }
        a.Store.Who = "ann"; using (var has = opens(Me)) { has.OpenMyApps().Wait(); has.OpenMyApps("com.arafeh.retouch").Wait(); Check("with My Apps it is asked, and no page opens", pages.Count == 2 && a.Store.Asked.Skip(a.Store.Asked.Count - 2).SequenceEqual(new[] { "{\"v\":1,\"want\":\"open\"}", "{\"v\":1,\"want\":\"open\",\"app\":\"com.arafeh.retouch\"}" })); } lock (a.Store.Asked) a.Store.Asked.RemoveAll(x => x.Contains("\"open\""));
        var asked = a.Store.Asked.Count; using (var other = odd1(Path.Combine(Environment.SystemDirectory, "cmd.exe"), a.Store.Pipe)) Check("a program that is not My Apps gets nothing", Code(other.SignIn()) == "not-my-apps" && a.Store.Asked.Count == asked);
        var stop = new CancellationTokenSource(); a.Store.Who = "asleep"; var going = a.Cloud.SignIn(stop.Token); Thread.Sleep(300); stop.Cancel(); Check("signing in can be stopped", Code(going) == "TaskCanceledException"); a.Store.Who = "ann"; Check("it says which app it is", a.Store.Asked.All(x => x == "{\"v\":1,\"want\":\"key\",\"app\":\"com.arafeh.clipvault\"}"));
        a.SignIn(); Check("signed in, with name and address", a.Cloud.IsSignedIn && a.Cloud.Name == "ann Lee" && a.Cloud.Email == "ann@example.com");
        Until("what was there before is sent", () => a.Settled && a.SentAll == 1); Check("the limit is known when everything is sent", a.LimitThen == 4 * 1024 * 1024 && a.Cloud.ItemLimit == a.LimitThen);
        lock (b.Things) { b.Things["early"] = new KeyValuePair<DateTime, string>(DateTime.UtcNow.AddDays(-2), "older text"); b.Things["only-here"] = new KeyValuePair<DateTime, string>(DateTime.UtcNow.AddDays(-1), "from the laptop"); }
        b.SignIn(); Until("a second PC gets it, and the newer text wins", () => b["early"] == "made before signing in"); Until("and its own things reach the first", () => a["only-here"] == "from the laptop");

        Until("both are quiet", () => a.Settled && b.Settled); Thread.Sleep(1200); var from = DateTime.UtcNow; a.Put("x", "one \u0645\u0631\u062d\u0628\u0627 \ud83d\ude00"); Until("a change arrives by itself", () => b["x"] == "one \u0645\u0631\u062d\u0628\u0627 \ud83d\ude00", 5); Console.WriteLine("   it took " + (int)(DateTime.UtcNow - from).TotalMilliseconds + " ms");
        b.Put("x", "two"); Until("and back", () => a["x"] == "two"); a.Drop("x"); Until("a deletion arrives", () => b["x"] == null);
        for (var i = 0; i < 900; i += 50) { var some = Enumerable.Range(i, 50).Select(n => new CloudChange { Id = "m" + n, Text = new string((char)('a' + n % 26), 3000), ChangedAt = DateTime.UtcNow }).ToList(); lock (a.Things) foreach (var one in some) a.Things[one.Id] = new KeyValuePair<DateTime, string>(one.ChangedAt, one.Text); a.Cloud.Save(some); } /* one by one it is up to the PC's speed whether the server says slow down */ Until("900 things in many pieces", () => b.Count == a.Count && b["m899"] != null, 60);

        Until("quiet again", () => a.Settled && b.Settled); Control("/down"); a.Put("off", "written offline"); b.Put("off2", "also offline"); a.Drop("m0"); Until("it notices the server is away", () => a.Cloud.Status == CloudStatus.Offline);
        a.Dispose(); Check("changes wait on the PC", File.Exists(Path.Combine(a.Folder, "cloud-waiting.dat"))); a.Open(); Check("also after a restart, still signed in", a.Cloud.NotSent == 2 && a.Cloud.Email == "ann@example.com");
        Control("/up"); Until("and are sent when it is back", () => b["off"] == "written offline" && b["m0"] == null && a["off2"] == "also offline", 40); Check("a restart does not send everything again", a.SentAll == 1);

        b.Trip = true; a.Put("trip", "again"); Until("when the app trips over a change it comes again", () => b["trip"] == "again"); Check("and the problem is in the log", b.Problems.Any(e => e.Message == "the app tripped"));
        foreach (var f in Directory.GetFiles(a.Folder)) { var raw = File.ReadAllText(f, Encoding.GetEncoding(28591)); Check("the file " + Path.GetFileName(f) + " is encrypted", !raw.Contains("ann@") && !raw.Contains("ma_")); }
        try { a.Cloud.Save("big", new string('x', a.Cloud.ItemLimit + 1)); Check("too big is refused", false); } catch (ArgumentException) { Check("too big is refused", true); }
        try { a.Cloud.Save("a/b", ""); Check("a wrong id is refused", false); } catch (ArgumentException) { Check("a wrong id is refused", true); }

        // A server that is full: 4 MB is refused, cut off half-way, or saved without anybody hearing it, and the same on its way to the other PC
        Until("quiet before the trouble", () => a.Settled && b.Settled); Control("/trouble"); var full = new StringBuilder(); for (var i = 0; full.Length < 4000000; i++) full.Append(i).Append(' '); var item = full.ToString(); a.Put("full", item); a.Put("small", "s");
        Until("4 MB arrives whole through a server that is full", () => b["full"] == item && b["small"] == "s" && a.Settled && b.Settled, 120); Check("after every kind of trouble", Control("/trouble-left") == "0"); Check("and stays the same on the PC that sent it", a["full"] == item && a.Count == b.Count);
        a.Drop("full"); Until("gone again", () => b["full"] == null && a.Settled); Control("/calm");

        // A server from before the limits, with little space
        Until("quiet before the old server", () => a.Settled && b.Settled); Control("/old"); a.Put("huge", new string('h', 3000000)); a.Put("tiny", "t"); Until("an old server: what is too big for it waits, the rest goes on", () => b["tiny"] == "t" && a.Cloud.NotSent == 1 && a.Cloud.ItemLimit == Cloud.MaxItemBytes, 60);
        try { a.Cloud.Save("huge2", new string('h', 600000)); Check("and the app is told the smaller limit", false); } catch (ArgumentException) { Check("and the app is told the smaller limit", true); }
        a.Put("fill1", new string('1', 400000)); Until("some room is left", () => b["fill1"] != null, 40); a.Put("fill2", new string('2', 400000)); Until("a full account is told", () => a.Cloud.Status == CloudStatus.Full, 40); a.Drop("fill1"); Until("deleting makes room for what waits", () => b["fill2"] != null && b["fill1"] == null && a.Cloud.Status == CloudStatus.UpToDate, 40);
        Control("/new"); a.Put("tiny", "u"); Until("a new server: what was too big goes after all", () => b["huge"] != null && a.Settled && a.Cloud.ItemLimit == 4 * 1024 * 1024, 60);
        a.Drop("huge"); a.Drop("fill2"); var most = a.Cloud.ItemLimit; var kinds = new[] { new string('a', most), string.Concat(Enumerable.Repeat("<a href=\"\\\">", most / 12)), new string('\u0001', most), string.Concat(Enumerable.Repeat("\u0645\ud83d\ude00", most / 6)) };
        for (var i = 0; i < kinds.Length; i++) a.Put("big" + i, kinds[i]); Until("items of 4 MB arrive whole, whatever is in them", () => Enumerable.Range(0, kinds.Length).All(i => b["big" + i] == kinds[i]) && a.Settled, 120); for (var i = 0; i < kinds.Length; i++) a.Drop("big" + i); Until("and go again", () => a.Settled && b["big3"] == null, 60);
        a.Put("half", "a\ud83d"); Until("half a sign does not stop anything", () => b["half"] == "a\ufffd"); a.Drop("half"); Until("gone too", () => a.Settled && b["half"] == null);

        var had = a.Count; Control("/remove-app?who=ann"); Until("removing the app from the account signs it out everywhere", () => a.Out == 1 && b.Out == 1 && !a.Cloud.IsSignedIn); Check("what the app has stays", a.Count == had);
        a.SignIn(); Until("signing in again sends everything", () => a.SentAll == 2 && a.Settled); b.Things.Clear(); b.SignIn(); Until("and an empty PC gets it all", () => b.Count == had, 40);
        Control("/sign-out-others?who=ann"); Until("a lost PC can be signed out from another device", () => a.Out == 2 && b.Out == 2);
        a.SignIn(); Until("in again", () => a.Settled); Control("/down"); a.Put("late", new string('l', 4000000)); Until("away", () => a.Cloud.Status == CloudStatus.Offline); Control("/sign-out-others?who=ann"); Control("/up"); Until("signed out while something big waited", () => a.Out == 3, 40); a.SignIn(); Until("and in", () => a.Settled, 40); a.Cloud.SignOut().Wait(); Check("signing out here", a.Out == 4 && a.Cloud.Status == CloudStatus.SignedOut);
        var c = new Pc("other", "bob"); c.SignIn(); Until("another person sees nothing of it", () => c.Settled && c.Count == 0);
        from = DateTime.UtcNow; a.Dispose(); b.Dispose(); c.Dispose(); Check("closing is quick", (DateTime.UtcNow - from).TotalSeconds < 5);
        Check("no surprises in the server", Control("/errors") == "none");
        var odd = a.Problems.Concat(b.Problems).Concat(c.Problems).Where(e => !(e is CloudException) && e.Message != "the app tripped").ToList(); foreach (var e in odd) Console.WriteLine(e); Check("no surprises in the SDK", odd.Count == 0);
    }
}
