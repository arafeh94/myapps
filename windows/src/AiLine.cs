using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MyApps;

/// <summary>
/// Questions from the person's phones: docs/ai.md, "The PC". While AI for apps is on, one connection to the server stays open and brings them; each is
/// taken at once, opened, asked and answered with a lock that only the phone opens. Used from the window's thread only.
/// </summary>
sealed class AiLine(AiForApps ai, Account account)
{
    /// <summary>In milliseconds. Tests don't wait that long.</summary>
    internal static int Beat = 10000, Silent = 70000, Second = 1000, Often = 300000, Patience = 60000, Remember = 600000, Keep = 120000;

    /// <summary>A question this PC has or had. It is never asked twice: after a restart of the server the phone may send it again.</summary>
    sealed class Job { public DateTime At = DateTime.UtcNow, DoneAt; public DateTime Until; public readonly CancellationTokenSource Stop = new(); public Dictionary<string, object>? Reply; public bool Done, Taken; }
    readonly Dictionary<string, Job> jobs = [];
    CancellationTokenSource? line; bool asleep, replaced, sending; string sent = ""; DateTime sentAt;

    /// <summary>The server knows that this PC is ready.</summary>
    public bool Open { get; private set; }

    static Dictionary<string, object> Just(string name, object value) => new() { [name] = value };
    Dictionary<string, object> Apps() => ai.Phone.Where(a => a.Latest.AsksAi).Take(100).ToDictionary(a => a.Id, a => (object)ai.OwnState(a));
    /// <summary>What the server passes on: each app's own state, and whether this PC's AI can answer at all.</summary>
    Dictionary<string, object> News(params (string Name, object Value)[] more) { var d = new Dictionary<string, object> { ["apps"] = Apps(), ["ai"] = ai.Able }; foreach (var (n, v) in more) d[n] = v; return d; }
    bool Wanted => ai.On && ai.Relay.State != RelayState.Unknown && ai.Key != null && account.PcId != null && !asleep && !replaced;

    /// <summary>Opens or closes the line, and says what changed. To be called after anything did.</summary>
    public void Update()
    {
        if (!Wanted) { if (line != null) _ = Leave(); return; }
        if (line == null) Run(line = new()); else if (Open) SendApps();
    }
    /// <summary>The person turned it on again, so this one is the one to answer.</summary>
    public void Again() => replaced = false;
    public void Sleep() { asleep = true; Leave().Wait(1500); } // Windows and closing don't wait longer
    public void Wake() { asleep = false; Update(); }

    /// <summary>Tells who waits that this PC is off, then hangs up.</summary>
    Task Leave()
    {
        var had = jobs.Where(j => !j.Value.Done).ToList(); foreach (var j in had) { j.Value.Reply = Just("failed", AiForApps.Off); End(j.Value); j.Value.Stop.Cancel(); }
        var l = line; line = null; Open = false; if (had.Count == 0) { l?.Cancel(); return Task.CompletedTask; }
        return account.LastWords(had.Select(j => $"/questions/{j.Key}/answer"), Just("failed", AiForApps.Off)).ContinueWith(_ => l?.Cancel(), TaskScheduler.Default);
    }
    static void End(Job j) { j.Done = true; j.DoneAt = DateTime.UtcNow; }

    async void Run(CancellationTokenSource mine)
    {
        var stop = mine.Token; var wait = 1;
        while (!stop.IsCancellationRequested)
        {
            using var one = CancellationTokenSource.CreateLinkedTokenSource(stop); var pc = account.PcId;
            try
            {
                sent = Account.Text(News()); sentAt = DateTime.UtcNow; hangUp = one;
                using var a = await account.AiLine(News(("v", 1), ("key", ai.Key!.Public)), one.Token); using var end = one.Token.Register(() => a.Dispose());
                using var s = new StreamReader(await a.Content.ReadAsStreamAsync(), Encoding.UTF8); var what = "";
                while (true)
                {
                    var read = s.ReadLineAsync(); _ = read.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted); if (await Task.WhenAny(read, Task.Delay(Silent, one.Token)) != read) break;
                    if (await read is not { } text || one.IsCancellationRequested || line != mine || account.PcId != pc) break;
                    if (text.StartsWith("event: ", StringComparison.Ordinal)) { what = text.Substring(7); continue; }
                    if (!text.StartsWith("data: ", StringComparison.Ordinal)) continue; if (what == "ready") { wait = 1; Open = true; SendApps(); ai.Tell(); continue; }
                    if (what == "replaced") { replaced = true; Log.Write("Another My Apps of this PC answers now"); line = null; mine.Cancel(); break; } if (what == "signed-out") { _ = account.Refresh(); break; }
                    Hear(what, Account.Parse(text.Substring(6)), pc!);
                }
            }
            catch (Exception e) when (Account.Expected(e) || e is ArgumentException or InvalidOperationException) { if (!stop.IsCancellationRequested) Log.Write("The line for questions: " + (e is HttpRequestException ? e.Message : e.GetType().Name)); }
            if (hangUp == one) hangUp = null; if (line == mine || replaced) { if (Open) { Open = false; ai.Tell(); } } // otherwise a newer one is there already
            try { await Task.Delay(wait * Second, stop); } catch (OperationCanceledException) { return; } wait = Math.Min(60, wait * 2);
        }
    }
    CancellationTokenSource? hangUp;

    /// <summary>What each app may, when that changed, and every five minutes so that the server knows this PC is still there.</summary>
    async void SendApps()
    {
        if (sending) return; sending = true;
        try
        {
            while (Open)
            {
                var news = News(); var text = Account.Text(news); if (text == sent && (DateTime.UtcNow - sentAt).TotalMilliseconds < Often) return;
                await account.Ai(HttpMethod.Post, "/apps", news); sent = text; sentAt = DateTime.UtcNow;
            }
        }
        catch (Refusal e) when (e.Code == AiForApps.Off) { hangUp?.Cancel(); } // the server doesn't know this line any more
        catch (Exception e) when (Account.Expected(e)) { Log.Write("The apps that may ask: " + e.Message); } // again with the next minute
        finally { sending = false; }
    }

    void Hear(string what, Dictionary<string, object> d, string pc)
    {
        string Text(string name) => d.TryGetValue(name, out var v) ? v as string ?? "" : "";
        switch (what)
        {
            case "answering": ai.Answering = Text("pc") is { Length: > 0 } p ? p : null; ai.Tell(); break;
            case "wants": ai.WantsFromPhone(Text("app"), Text("from") is { Length: > 0 } f ? f : null); break;
            case "cancelled": if (jobs.TryGetValue(Text("id"), out var j) && !j.Done) { End(j); j.Stop.Cancel(); } break;
            case "question": Take(Text("id"), Text("app"), d.TryGetValue("left", out var left) && left is int ms ? Math.Max(1000, Math.Min(ms, AiForApps.Seconds * 1000)) : AiForApps.Seconds * 1000, Text("box"), pc); break;
        }
    }

    // ---- one question

    async void Take(string id, string app, int left, string box, string pc)
    {
        foreach (var old in jobs.Where(x => x.Value.Done).ToList()) { var age = (DateTime.UtcNow - old.Value.DoneAt).TotalMilliseconds; if (age > Keep) old.Value.Reply = null; if (age > Remember) jobs.Remove(old.Key); }
        if (jobs.TryGetValue(id, out var j))
        {
            // The server sends it again when it did not hear the first "take", or forgot everything.
            j.Until = DateTime.UtcNow.AddMilliseconds(left); if (!j.Done) j.Stop.CancelAfter(left); if (await Say(id, j, "take") != "") return; j.Taken = true;
            if (j.Done) await Send(id, j, j.Reply ?? Just("failed", AiForApps.Failed)); return;
        }
        jobs[id] = j = new Job { Until = DateTime.UtcNow.AddMilliseconds(left) }; j.Stop.CancelAfter(left);
        if (await Say(id, j, "take") != "") { jobs.Remove(id); return; } if (j.Done) return; j.Taken = true; Working(id, j, j.Stop.Token); // not asked yet, so it may come again
        Dictionary<string, object> reply;
        try
        {
            var a = ai.Find(app, true); ai.Check(a); var inside = Account.Parse(ai.Key!.Open(id, app, pc, box, out var k)); if (inside["v"] is not 1 || AiForApps.Read(inside) is not { } q) throw AiForApps.No(AiForApps.Failed);
            var answer = await ai.Answer(a!, q.Text, q.Instructions, q.Parts, j.Stop.Token); reply = Just("box", AiKey.Lock(k, id, app, pc, AiForApps.Reply(answer)));
        }
        catch (Refusal e) { reply = Just("failed", e.Code is AiForApps.Off or AiForApps.NoAi or AiForApps.NeedsAllow or AiForApps.NotDeclared or AiForApps.Limit or "unreadable" or "answer-too-big" ? e.Code : AiForApps.Failed); }
        catch (OperationCanceledException) { if (!j.Done) End(j); return; } // nobody waits for it any more
        catch (Exception e) { Log.Write("A question: " + e.GetType().Name); reply = Just("failed", AiForApps.Failed); } // without its message, which could have a piece of the question
        if (j.Done) return; j.Reply = reply; End(j); await Send(id, j, reply);
    }

    /// <summary>Says every ten seconds that this PC still works on it, or still has its answer to give. After a restart the server doesn't know the question; the phone may bring it back, so the AI goes on.</summary>
    async void Working(string id, Job j, CancellationToken until, bool sending = false)
    {
        while (true)
        {
            try { await Task.Delay(Beat, until); } catch (OperationCanceledException) { return; }
            if (j.Done != sending) return; var over = await Say(id, j, "take"); if (j.Done != sending || until.IsCancellationRequested) return; if (over is not ("" or "gone")) { if (!sending) { End(j); j.Stop.Cancel(); } return; }
        }
    }
    /// <summary>"" when the server heard it, or why it did not want it. Without a connection it is tried again until the question's time is over.</summary>
    async Task<string> Say(string id, Job j, string what, Dictionary<string, object>? body = null)
    {
        for (var wait = 1; ; wait = Math.Min(8, wait * 2))
        {
            try { await account.Ai(HttpMethod.Post, $"/questions/{id}/{what}", body ?? [], what == "answer" ? Patience : Account.Usual); return ""; }
            catch (Refusal e) when (e.Code != "busy") { return e.Code; }
            catch (Refusal) { wait = 1; }
            catch (Exception e) when (Account.Expected(e)) { Log.Write("A question: " + (e is HttpRequestException ? "can't say " + what : e.GetType().Name)); }
            if (DateTime.UtcNow.AddMilliseconds(wait * Second) > j.Until || what == "take" && j.Done && j.Reply == null) return "expired"; await Task.Delay(wait * Second);
        }
    }
    /// <summary>A full server lets the answer wait up to 25 seconds before it reads it, so this one gets a minute and the server goes on hearing that this PC is there.</summary>
    async Task Send(string id, Job j, Dictionary<string, object> reply) { using var sent = new CancellationTokenSource(); Working(id, j, sent.Token, true); var said = await Say(id, j, "answer", reply); sent.Cancel(); if (said is not ("" or "answered")) Log.Write("An answer was not wanted: " + said); }
}
