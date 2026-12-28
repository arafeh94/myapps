using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MyApps;

/// <summary>One thing that can be opened: an app from the store, one that was here already, or both in one.</summary>
sealed class Entry(StoreApp? own, LocalApp? here, IEnumerable<LocalApp>? same = null)
{
    public readonly StoreApp? Own = own; public readonly LocalApp? Here = here;
    /// <summary>Stays the same as long as the app does.</summary>
    public readonly string Key = own != null ? "store " + own.Id : "pc " + here!.Id;
    /// <summary>As it is shown: the name the person gave it, or its own.</summary>
    public string Name = own?.Name ?? here!.Name;
    public readonly string Real = own?.Name ?? here!.Name;
    /// <summary>Every key this app can have, also the ones of its other shortcuts.</summary>
    public readonly List<string> Keys = (own != null ? new[] { "store " + own.Id } : []).Concat((same ?? (here != null ? [here] : [])).Select(x => "pc " + x.Id)).ToList();
    public string Group => Own != null ? Launcher.Mine : Here!.Group;
}

/// <summary>All apps of this PC in one list, with those from the store known as the person's own.</summary>
sealed class Launcher
{
    public const string Mine = "My apps", Often = "Often used", Everything = "All apps"; const int Most = 12;
    readonly Store store; readonly LocalApps list; List<Entry>? all; readonly Dictionary<string, DateTime> opened = [];
    /// <summary>Apps came, went or changed.</summary>
    public event Action? Changed;
    public event Action<string>? Said;

    public Launcher(Store store, LocalApps list) { this.store = store; this.list = list; store.Changed += Again; list.Changed += Again; }
    void Again() { all = null; Changed?.Invoke(); }
    public void Look(double seconds = 10) => list.Look(seconds);
    /// <summary>False until the first look is done.</summary>
    public bool Ready => list.Apps != null;

    public List<Entry> All => all ??= Build();
    List<Entry> Build()
    {
        var here = list.Apps ?? []; var taken = new HashSet<LocalApp>(); var l = new List<Entry>();
        foreach (var a in store.Apps ?? []) { var found = here.Where(x => Same(a, x)).ToList(); taken.UnionWith(found); if (!a.IsStore && store.InstalledOf(a) != null) l.Add(new Entry(a, found.FirstOrDefault(), found)); }
        l.AddRange(here.Where(x => !taken.Contains(x) && !(x.Target != "" && Is(x.Target, Places.Exe))).Select(x => new Entry(null, x)));
        foreach (var m in store.Settings.Names) { var by = l.Where(e => m.Keys.Any(e.Keys.Contains)).ToList(); foreach (var e in by.Count > 0 ? by : l.Where(e => Is(m.Name, e.Real)).ToList()) e.Name = m.As; }
        return l.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
    static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    static bool Same(StoreApp a, LocalApp x) { var p = a.Latest.Proof; return p != null && (p.Mode == InstallMode.Package ? Is(x.Family, p.Family) : x.Target != "" && Is(x.Target, p.Path)); }

    public List<string> Groups => new[] { Often, Everything, Mine }.Concat(Sorting.Groups).Where(g => g is Often or Everything || In(g).Count > 0).ToList();
    public List<Entry> In(string group) => group == Everything ? All.Where(Shown).ToList() : group == Often ? All.Where(e => !Setup(e) && e.Here?.Used >= 60).OrderByDescending(e => e.Here!.Used).Take(Most).Where(e => Shown(e) && !Marked(store.Settings.NotOften, e)).ToList() /* the next app never takes a free place */ : Arranged(All.Where(e => e.Group == group && Shown(e)));
    /// <summary>Their own apps as they put them; one without a place yet comes after those, by name.</summary>
    List<Entry> Arranged(IEnumerable<Entry> l) => l.OrderBy(e => store.Settings.MineOrder.IndexOf(e.Key) is >= 0 and var i ? i : int.MaxValue).ToList();
    public bool HasOrder => store.Settings.MineOrder.Count > 0;
    /// <summary>How the window sorts its lists. The first one is what everybody has who never chose: put another one first to change that.</summary>
    public static readonly Option[] Orders = [new("most", "Most used"), new("least", "Least used"), new("az", "A to Z"), new("za", "Z to A")];
    public Option Order => Orders.FirstOrDefault(o => o.Key == store.Settings.Sort) ?? Orders[0];
    public void SortBy(string key) { store.Settings.Sort = key; Keep(); }
    /// <summary>A group in the order the person picked; equal ones, such as all that were never used, go from A to Z. "Often used" has its own order, and so have their own apps as soon as one was moved.</summary>
    public List<Entry> Sorted(string group)
    {
        var l = In(group); if (group == Often) return l; long Used(Entry e) => e.Here?.Used ?? 0;
        l = Order.Key switch { "least" => l.OrderBy(Used).ToList(), "most" => l.OrderByDescending(Used).ToList(), "za" => l.AsEnumerable().Reverse().ToList(), _ => l }; // these keep the A to Z of the list
        return HasOrder ? Arranged(l.Where(e => e.Own != null)).Concat(l.Where(e => e.Own == null)).ToList() : l; // their own apps are as they put them, here and in the menu
    }
    static bool Setup(Entry e) => e.Own == null && e.Here!.Prompt;
    bool Shown(Entry e) => !Setup(e) && !IsHidden(e);

    // What the person hid is left out wherever apps are asked for, so nothing has to be taken away after it was drawn.
    static bool Marked(List<AppMark> l, Entry e) => l.Any(m => Fits(m, e));
    static bool Fits(AppMark m, Entry e) => m.Keys.Any(e.Keys.Contains) || Is(m.Name, e.Real) || e.Here != null && Is(m.Name, e.Here.Name);
    static AppMark Mark(Entry e) => new() { Name = e.Real, Keys = e.Keys.ToList() };
    void Keep() { store.Settings.Save(); Changed?.Invoke(); }
    /// <summary>Nothing, or its own name, gives it its own name back.</summary>
    public void Rename(Entry e, string name)
    {
        name = name.Trim(); if (name == e.Name) return; store.Settings.Names.RemoveAll(m => m.Keys.Any(e.Keys.Contains) || Is(m.Name, e.Real)); if (name != "" && name != e.Real) { var m = Mark(e); m.As = name; store.Settings.Names.Add(m); } all = null; Keep();
    }
    public bool IsHidden(Entry e) => store.Settings.HiddenGroups.Contains(e.Group) || Marked(store.Settings.Hidden, e);
    public bool IsHidden(StoreApp a) => store.Settings.Hidden.Any(m => m.Keys.Contains("store " + a.Id));
    public bool IsHidden(string group) => store.Settings.HiddenGroups.Contains(group);
    public void Hide(Entry e) { if (!Marked(store.Settings.Hidden, e)) store.Settings.Hidden.Add(Mark(e)); Keep(); }
    public void Unhide(Entry e) { store.Settings.Hidden.RemoveAll(m => Fits(m, e)); Keep(); }
    public void Unhide(AppMark m) { store.Settings.Hidden.Remove(m); Keep(); }
    public void HideGroup(string group, bool hide) { store.Settings.HiddenGroups.Remove(group); if (hide) store.Settings.HiddenGroups.Add(group); Keep(); }
    /// <summary>The apps somebody hid one by one, with the app when it is still here.</summary>
    public List<(AppMark Mark, Entry? App)> Hidden => store.Settings.Hidden.OrderBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase).Select(m => (m, (Entry?)All.Find(e => Fits(m, e)))).ToList();
    /// <summary>How many a group has, hidden or not.</summary>
    public int CountOf(string group) => All.Count(e => e.Group == group && !Setup(e));
    public void NotOften(Entry e) { if (!Marked(store.Settings.NotOften, e)) store.Settings.NotOften.Add(Mark(e)); Keep(); }
    public void OftenAgain(Entry? e = null) { if (e == null) store.Settings.NotOften.Clear(); else store.Settings.NotOften.RemoveAll(m => Fits(m, e)); Keep(); }
    public Entry? Find(string key) => All.Find(e => e.Key == key);

    /// <summary>All the words somewhere in the name; the person's own apps first, then names that begin with what was typed, then the most used.</summary>
    public List<Entry> Search(string text)
    {
        var words = text.Split([' '], StringSplitOptions.RemoveEmptyEntries); if (words.Length == 0) return []; bool In(string s, string w) => s.IndexOf(w, StringComparison.CurrentCultureIgnoreCase) >= 0;
        bool Has(Entry e) => words.All(w => In(e.Name, w)) || words.All(w => In(e.Real, w)) || e.Own != null && Model.Matches(e.Own, text) || Is(string.Concat(e.Name.Split(' ').Where(x => x != "").Select(x => x[0])), text.Trim());
        bool Begins(string name) => name.StartsWith(text.Trim(), StringComparison.CurrentCultureIgnoreCase) || name.IndexOf(" " + text.Trim(), StringComparison.CurrentCultureIgnoreCase) >= 0;
        return All.Where(e => !IsHidden(e) && Has(e)).OrderBy(e => e.Own == null).ThenBy(e => !Begins(e.Name)).ThenByDescending(e => e.Here?.Used ?? 0).ToList();
    }

    // The last opened apps are for the menu. What was removed stays away, and games never come by themselves: other people see this screen.
    static bool Me(Entry e) => e.Own?.IsStore == true || e.Here is { } h && h.Target.EndsWith(@"\MyApps\MyApps.exe", StringComparison.OrdinalIgnoreCase); // nobody goes back to the menu they are in
    static bool Game(Entry e) => e.Here?.Group == "Games" || e.Own?.Category == "Games";
    public DateTime LastOf(Entry e) { var mine = store.Settings.Opened.Find(o => o.Key == e.Key)?.At ?? default; return e.Here is { } h && h.Last > mine ? h.Last : mine; }
    public List<Entry> Recent => All.Where(e => LastOf(e) != default && !Me(e) && Shown(e) && !Marked(store.Settings.NotRecent, e) && !IsPinned(e) && !Game(e)).OrderByDescending(LastOf).Take(6).ToList();
    public void NotRecent(Entry e) { if (!Marked(store.Settings.NotRecent, e)) store.Settings.NotRecent.Add(Mark(e)); Keep(); }
    public void RecentAgain(AppMark m) { store.Settings.NotRecent.Remove(m); Keep(); }
    void Note(Entry e) { var l = store.Settings.Opened; l.RemoveAll(o => o.Key == e.Key); l.Insert(0, new Opening { Key = e.Key, At = DateTime.UtcNow }); if (l.Count > 20) l.RemoveRange(20, l.Count - 20); Keep(); }
    /// <summary>How long ago, in a few words.</summary>
    public static string Ago(DateTime at, DateTime now)
    {
        var gone = now - at; var days = (now.ToLocalTime().Date - at.ToLocalTime().Date).Days; if (gone < TimeSpan.FromMinutes(1)) return "Just now"; if (gone < TimeSpan.FromHours(1)) return $"{(int)gone.TotalMinutes} min ago";
        if (days == 0 || gone < TimeSpan.FromHours(4)) return (int)gone.TotalHours == 1 ? "1 hour ago" : $"{(int)gone.TotalHours} hours ago"; return days == 1 ? "Yesterday" : days < 14 ? $"{days} days ago" : Model.Day(at);
    }

    // Pins are for the menu, stay on this PC, and are only ever made by the person.
    public List<Entry> PinnedApps => store.Settings.Pins.Select(Find).Where(e => e != null && !IsHidden(e)).Select(e => e!).ToList();
    /// <summary>False while the pinned apps are still to be found.</summary>
    public bool PinsReady => store.Settings.Pins.Count == 0 || Ready;
    public bool IsPinned(Entry e) => store.Settings.Pins.Contains(e.Key);
    public void Pin(Entry e, bool on) { store.Settings.Pins.Remove(e.Key); if (on) store.Settings.Pins.Add(e.Key); Keep(); }

    /// <summary>An app was put somewhere else among the pinned ones or among their own. What is not shown now, such as a hidden app, keeps its place too.</summary>
    /// <param name="shown">All that are shown there, as they are now.</param>
    public void Move(bool pin, List<Entry> shown, Entry e)
    {
        var l = pin ? store.Settings.Pins : store.Settings.MineOrder; l.AddRange(shown.Select(x => x.Key).Where(k => !l.Contains(k)).ToList()); l.Remove(e.Key); var at = shown.IndexOf(e);
        l.Insert(at > 0 ? l.IndexOf(shown[at - 1].Key) + 1 : shown.Count > 1 ? l.IndexOf(shown[1].Key) : 0, e.Key); Keep();
    }

    /// <summary>One click opens. The second click of a double click does not open it twice.</summary>
    public async void Open(Entry e)
    {
        if (opened.TryGetValue(e.Key, out var t) && DateTime.UtcNow - t < TimeSpan.FromMilliseconds(900)) return; opened[e.Key] = DateTime.UtcNow;
        if (e.Own != null) { store.Open(e.Own); Note(e); return; }
        var open = LocalApps.Open(e.Here!); Note(e); if (!await open) { Said?.Invoke($"{e.Name} did not open."); list.Look(0); }
    }
    public void Remove(Entry e) => Said?.Invoke(!LocalApps.Remove(e.Here!) ? "Windows' list of apps did not open." : e.Here!.Family != "" ? $"Windows asks before it removes {e.Name}." : $"Choose {(e.Here.ListedAs != "" ? e.Here.ListedAs : e.Real)} in Windows' list of apps.");
}
