using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace MyApps;

/// <summary>
/// Apps ask, the AI on this PC answers: docs/ai.md. This decides before every question whether the app declared it, whether the person allowed it and
/// whether it may ask more today, wherever the question comes from. Used from the window's thread only.
/// Questions and answers are never written anywhere: not to the log, the settings or a file.
/// </summary>
sealed class AiForApps
{
    public const string Ready = "ready", NeedsAllow = "needs-allow", Off = "off", NoAi = "no-ai", NotDeclared = "not-declared", Limit = "limit", Failed = "failed";
    /// <summary>In bytes of JSON, and seconds from asking to the answer.</summary>
    public const int MostQuestion = 64 * 1024, MostAnswer = 256 * 1024, Seconds = 120;
    const string Usual = "claude-haiku-5-5";
    internal static Func<DateTime> Now = () => DateTime.Now;

    readonly Store store; readonly Account account; readonly IRelay relay; readonly AiLine line; readonly List<(AiApp App, CancellationTokenSource Stop)> running = []; readonly HashSet<string> wanting = [];
    Task<RelayLook>? looking; DateTime lookedAt; AiKey? key; Task? making;

    /// <summary>Something on the page changed.</summary>
    public event Action? Changed;
    /// <summary>Set by the program: asks the person whether an app may. The second is where it asks from, for people.</summary>
    public Func<StoreApp, string, CancellationToken, Task<bool>> Ask = (_, _, _) => Task.FromResult(false);

    public AiForApps(Store store, Account account, IRelay relay)
    {
        this.store = store; this.account = account; this.relay = relay; line = new AiLine(this, account);
        store.Changed += line.Update; account.Changed += line.Update;
    }

    public Settings Settings => store.Settings;
    public bool On => Settings.Ai;
    public RelayLook Relay { get; private set; } = new(RelayState.Unknown);
    public AiKey? Key => key;
    /// <summary>What the person picked, also while it is not there. Null as long as nobody picked.</summary>
    public AiModel? Chosen => Settings.AiModel.Split(['/'], 2) is { Length: 2 } c ? new(c[0], c[1]) : null;
    /// <summary>
    /// The model that answers. Whoever picked one gets that one or no answer, because it says who may read the text. Only before that it is the usual one,
    /// and only on Claude's main account.
    /// </summary>
    public AiModel? Model => Chosen is { } c ? Relay.Models.Find(m => m.Key == c.Key) : Relay.Models.Where(m => m.Provider == "claude").OrderBy(m => m.Id != Usual).FirstOrDefault();
    public string Maker => Chosen?.Maker ?? "Claude";

    void Say() { line.Update(); Changed?.Invoke(); }
    internal void Tell() => Changed?.Invoke();

    // ---- on and off

    public void Start() { if (On) { _ = Look(); if (store.Apps == null) _ = store.Refresh(); } }
    public void Turn(bool on)
    {
        if (on == On) return; Settings.Ai = on; if (on && !Settings.StartWithWindows) { Settings.StartWithWindows = true; Settings.ApplyStartup(); } // or phones would find this PC off after a restart; only now, so it can be switched off again
        Settings.Save(); if (on) line.Again(); else Stop(_ => true); Say(); if (on) Start();
    }
    /// <summary>Every minute: a new day, what Relay has now, a new list.</summary>
    public async void Tick()
    {
        if (!On) return; Say(); if (DateTime.UtcNow - lookedAt > TimeSpan.FromMinutes(Able ? 15 : 1)) await Look();
        if (store.Apps == null || DateTime.UtcNow - Settings.CheckedAt > TimeSpan.FromHours(1)) await store.Refresh(); // an app that is new on the phone should not wait a day
    }
    /// <summary>Windows is about to sleep, or My Apps closes: who waits is told at once.</summary>
    public void Sleep() { Stop(_ => true); line.Sleep(); Task.WhenAny(relay.Stopped, Task.Delay(1500)).Wait(); }
    public void Wake() { line.Wake(); if (On) _ = Look(); }
    void Stop(Func<AiApp, bool> which) { foreach (var r in running.Where(r => which(r.App)).ToList()) r.Stop.Cancel(); }

    /// <summary>Looks at Relay again. Several who want that at once get the same answer.</summary>
    public Task<RelayLook> Look() => looking ??= Looked();
    /// <summary>How it is now, and not how it was when a look began that still runs.</summary>
    async Task<RelayLook> LookNow() { if (looking is { } before) await before; return await Look(); }
    async Task<RelayLook> Looked()
    {
        await Task.Yield(); // so `looking` is set before this can end
        try
        {
            var had = Relay; Relay = await relay.Look(); lookedAt = DateTime.UtcNow; if (!had.Models.Any(m => m.Provider == unfit.Provider)) unfit = default; if (key == null && On) await (making ??= Make());
            if (had.State != Relay.State || !had.Models.Select(m => m.Key).SequenceEqual(Relay.Models.Select(m => m.Key))) { if (had.State != Relay.State) Log.Write($"AI for apps: Relay is {Relay.State}"); Say(); } else line.Update();
            return Relay;
        }
        finally { looking = null; }
    }
    async Task Make() { key = await Task.Run(AiKey.Get); Changed?.Invoke(); }

    /// <summary>A terminal with the sign-in of the chosen AI, already running.</summary>
    public void SignIn()
    {
        var all = Relay.Logins; var chosen = Settings.AiModel.Split('/')[0]; var folder = all.TryGetValue(chosen, out var f) || all.TryGetValue("claude", out f) ? f : all.Values.FirstOrDefault() ?? ""; var how = RelayLink.Terminal(folder);
#if TEST
        if (Hooks.Terminal != null) { Hooks.Terminal(how); return; }
#endif
        using (Process.Start(how)) { }
    }
    /// <summary>From the store when it has Relay, otherwise from its own page.</summary>
    public void GetRelay()
    {
        if (store.Apps?.Find(a => a.Id == "com.arafeh.relay") is { } a) _ = store.Install(a); else Account.OpenBrowser("https://github.com/arafeh94/relay#readme");
    }

    // ---- who may

    public IEnumerable<StoreApp> Phone => store.PhoneApps;
    public StoreApp? Find(string id, bool phone) => (phone ? store.PhoneApps : store.Apps ?? []).Find(a => a.Id == id);
    public AiApp? EntryOf(StoreApp a) => Apps.FirstOrDefault(x => x.Id == a.Id && x.Phone == a.IsPhone);
    /// <summary>Those on this PC, and those on the phones of the account that is signed in.</summary>
    public IEnumerable<AiApp> Apps => Settings.AiApps.Where(x => !x.Phone || (x.Account ?? "") == account.Tag);
    /// <summary>The person allowed it, and the text still goes to whom they were told.</summary>
    public bool Allowed(AiApp e) => e.Allowed && e.Maker == Maker;
    static string Today => Now().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    public static int CountOf(AiApp a) => a.Day == Today ? a.Count : 0;

    /// <summary>A question showed that the AI of the model is signed out or not fit, whatever Relay says of it. After five minutes a question may try it again, or as soon as Relay saw it go and come back.</summary>
    public bool Unfit => Model is { } m && m.Provider == unfit.Provider && Now() < unfit.Until;
    (string Provider, DateTime Until) unfit;
    /// <summary>Relay is there, and the model that has to answer.</summary>
    public bool Able => Relay.State == RelayState.Ready && Model != null && !Unfit;
    public string StateOf(StoreApp a) => !On ? Off : !a.Latest.AsksAi ? NotDeclared : !Able ? NoAi : OwnState(a);
    /// <summary>What counts for the app itself while this PC can answer.</summary>
    public string OwnState(StoreApp a) => EntryOf(a) is not { } e || !Allowed(e) ? NeedsAllow : CountOf(e) >= Settings.AiLimit ? Limit : Ready;

    AiApp Entry(StoreApp a)
    {
        var e = EntryOf(a); if (e == null) Settings.AiApps.Add(e = new AiApp { Id = a.Id, Phone = a.IsPhone, Account = a.IsPhone ? account.Tag : null }); e.Name = a.Name; return e;
    }
    /// <summary>An app shows on the page from the first time it asks.</summary>
    void Seen(StoreApp a) { if (EntryOf(a) != null) return; Entry(a); Settings.Save(); Changed?.Invoke(); }
    public void Allow(AiApp e, bool yes) { if (Allowed(e) == yes) return; e.Allowed = yes; if (yes) e.Maker = Maker; Settings.Save(); if (!yes) Stop(x => x == e); Say(); }

    /// <summary>The app offers "Allow" and the person pressed it there. Answers with the state afterwards.</summary>
    /// <param name="phone">The device that asks, by its id. The server may not know to say it.</param>
    public async Task<string> Wants(StoreApp a, CancellationToken left = default, string? phone = null)
    {
        if (StateOf(a) != NeedsAllow) return StateOf(a); Seen(a); var tag = account.Tag; List<Device> Phones() => account.Devices?.Where(d => d.Platform == "android").ToList() ?? [];
        if (phone != null && Phones().All(d => d.Id != phone)) await account.Refresh(); // signed in a moment ago
        var from = phone != null ? Phones().Find(d => d.Id == phone) : Phones() is { Count: 1 } one ? one[0] : null;
        while (true)
        {
            var maker = Maker; if (!await Ask(a, !a.IsPhone ? "On this PC" : from != null ? $"From your {from.Name}" : "From your phone", left) || a.IsPhone && account.Tag != tag) return StateOf(a); // the last: somebody else signed in meanwhile
            if (Maker == maker) { Allow(Entry(a), true); return StateOf(a); } // otherwise the window named somebody else
        }
    }
    /// <summary>The same from a phone, which hears of the answer by itself.</summary>
    internal async void WantsFromPhone(string id, string? phone)
    {
        if (Find(id, true) is not { } a || !wanting.Add(id)) return;
        try { await Wants(a, default, phone); } catch (Refusal e) { Log.Write("Allow from a phone: " + e.Code); } catch (OperationCanceledException) { } finally { wanting.Remove(id); }
    }

    public void SetModel(string key) { Settings.AiModel = key; unfit = default; Settings.Save(); Say(); }
    public void SetLimit(int n) { Settings.AiLimit = n; Settings.Save(); Say(); }

    // ---- asking

    public static string Words(string code) => code switch
    {
        Off => "AI for apps is off. Open My Apps.", NoAi => "Set up AI in My Apps first.", NeedsAllow => "Allow it in My Apps first.", NotDeclared => "This app may not ask the AI.", Limit => "That was enough for today. Try again tomorrow.", "too-many" => "Too many questions at once. Wait for one of them.",
        "question-too-big" => "That is too long to ask.", "answer-too-big" => "The answer is too long.", "expired" => "The AI took too long. Try again.", "cancelled" => "It was stopped.", _ => "The AI did not answer. Try again.",
    };
    public static Refusal No(string code) => new(code, Words(code));
    public void Check(StoreApp? a) { var s = a == null ? NotDeclared : StateOf(a); if (s == NeedsAllow) Seen(a!); if (s != Ready) throw No(s); }

    /// <summary>The answer of the AI, or a <see cref="Refusal"/>. When `stop` ends it, OperationCanceledException.</summary>
    public async Task<AiAnswer> Answer(StoreApp a, string text, string? instructions, string[]? parts, CancellationToken stop)
    {
        Check(a); if (Size(Question(text, instructions, parts)) > MostQuestion) throw No("question-too-big");
        var e = Entry(a); if (e.Day != Today) { e.Day = Today; e.Count = 0; } e.Count++; Settings.Save(); Say(); // before it is asked, so many at once can't pass the limit
        using var own = CancellationTokenSource.CreateLinkedTokenSource(stop); var me = (e, own); running.Add(me);
        try
        {
            async Task<AiAnswer> Once()
            {
                var m = Model!; try { return await relay.Ask(m, text, instructions, parts, own.Token); } catch (RelayProblem p) when (p.Unfit) { Log.Write("Relay: " + p.Message); unfit = (m.Provider, Now().AddMinutes(5)); Say(); _ = LookNow(); throw No(NoAi); }
            }
            AiAnswer answer;
            try { answer = await Once(); }
            catch (RelayProblem p)
            {
                Log.Write("Relay: " + p.Message); await LookNow(); own.Token.ThrowIfCancellationRequested(); if (!Able) throw No(NoAi); if (!p.Again) throw No(Failed); if (!Allowed(e)) throw No(NeedsAllow); // another model was picked
                try { answer = await Once(); } catch (RelayProblem again) { Log.Write("Relay, once more: " + again.Message); await LookNow(); own.Token.ThrowIfCancellationRequested(); throw No(Able ? Failed : NoAi); }
            }
            own.Token.ThrowIfCancellationRequested(); return Size(Reply(answer)) > MostAnswer ? throw No("answer-too-big") : answer;
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested) { throw No(On && !e.Allowed ? NeedsAllow : Off); } // the person changed something
        finally { running.Remove(me); }
    }

    // What is inside a box. Written here and not by the serializer, which makes six letters of every ' and so more than what the limits count.
    public static string Question(string text, string? instructions, string[]? parts = null) => $"{{\"v\":1,\"text\":{Quoted(text)}{(string.IsNullOrEmpty(instructions) ? "" : $",\"instructions\":{Quoted(instructions!)}")}{(parts == null ? "" : $",\"parts\":[{string.Join(",", parts.Select(Quoted))}]")}}}";
    public static string Reply(AiAnswer a) => a.Parts == null ? $"{{\"v\":1,\"text\":{Quoted(a.Text)}}}" : "{\"v\":1,\"parts\":{" + string.Join(",", a.Parts.Select(p => Quoted(p.Key) + ":" + Quoted(p.Value))) + "}}";
    /// <summary>What an app asks, out of its JSON: null when that is not as the contract says.</summary>
    public static (string Text, string? Instructions, string[]? Parts)? Read(Dictionary<string, object> d)
    {
        if (!d.TryGetValue("text", out var t) || t is not string text) return null; d.TryGetValue("instructions", out var i); if (i is not (null or string)) return null;
        if (!d.TryGetValue("parts", out var p) || p == null) return (text, i as string, null); if (p is string or IDictionary || p is not IEnumerable list) return null;
        var names = list.Cast<object>().Select(n => n as string ?? "").ToArray(); return names.Length is >= 1 and <= 8 && names.All(n => Regex.IsMatch(n, @"\A[a-z][a-z0-9_]{0,31}\z")) && names.Distinct().Count() == names.Length ? (text, i as string, names) : null;
    }
    static int Size(string s) => Encoding.UTF8.GetByteCount(s);
    static string Quoted(string s)
    {
        var b = new StringBuilder(s.Length + 16).Append('"');
        foreach (var c in s) _ = c switch { '"' => b.Append("\\\""), '\\' => b.Append("\\\\"), '\n' => b.Append("\\n"), '\r' => b.Append("\\r"), '\t' => b.Append("\\t"), < ' ' => b.Append("\\u").Append(((int)c).ToString("x4")), _ => b.Append(c) };
        return b.Append('"').ToString();
    }

    // ---- the PC that answers phones

    /// <summary>The PC the person picked, by its id; null when nobody picked yet.</summary>
    public string? Answering { get; internal set; }
    HashSet<string> open = [];
    public List<Device> Pcs => account.Devices?.Where(d => d.Platform == "windows").ToList() ?? [];
    public bool IsOpen(Device d) => d.ThisOne ? line.Open : open.Contains(d.Id);
    /// <summary>The picked one; before that, the one that is alone.</summary>
    public Device? AnsweringPc => Pcs.Find(d => d.Id == Answering) ?? (Answering == null && Pcs.Where(IsOpen).ToList() is { Count: 1 } alone ? alone[0] : null);
    /// <summary>Which PCs are ready now, for the page.</summary>
    public async Task LoadPcs()
    {
        if (!account.SignedIn || Pcs.Count < 2) return;
        try
        {
            var a = await account.Ai(HttpMethod.Get, "", null); if (!a.TryGetValue("pcs", out var l) || l is not IEnumerable list) return;
            open = new HashSet<string>(list.OfType<Dictionary<string, object>>().Select(p => p["id"] as string ?? "")); Answering = a.TryGetValue("answering", out var pc) ? pc as string : null; Changed?.Invoke();
        }
        catch (Exception e) when (Account.Expected(e)) { Log.Write("The PCs: " + e.Message); }
    }
    public async Task Pick(Device d)
    {
        try { var a = await account.Ai(HttpMethod.Post, "/answering", new() { ["pc"] = d.Id }); Answering = a["answering"] as string; }
        catch (Refusal e) when (e.Code == "no-such-pc") { await account.Refresh(); throw new Refusal(e.Code, "That PC was signed out."); }
        finally { Changed?.Invoke(); }
    }
}
