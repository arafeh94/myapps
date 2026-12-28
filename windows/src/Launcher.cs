using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MyApps;

/// <summary>One thing that can be opened: an app from the store, one that was here already, or both in one.</summary>
sealed class Entry(StoreApp? own, LocalApp? here)
{
    public readonly StoreApp? Own = own; public readonly LocalApp? Here = here;
    /// <summary>Stays the same as long as the app does.</summary>
    public readonly string Key = own != null ? "store " + own.Id : "pc " + here!.Id;
    public readonly string Name = own?.Name ?? here!.Name;
    public string Group => Own != null ? Launcher.Mine : Here!.Group;
}

/// <summary>All apps of this PC in one list, with those from the store known as the person's own.</summary>
sealed class Launcher
{
    public const string Mine = "My apps", Often = "Often used", Everything = "All apps"; const int Most = 12, Pinned = 16;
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
        foreach (var a in store.Apps ?? []) { var found = here.Where(x => Same(a, x)).ToList(); taken.UnionWith(found); if (!a.IsStore && store.InstalledOf(a) != null) l.Add(new Entry(a, found.FirstOrDefault())); }
        l.AddRange(here.Where(x => !taken.Contains(x) && !(x.Target != "" && Is(x.Target, Places.Exe))).Select(x => new Entry(null, x)));
        return l.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
    static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    static bool Same(StoreApp a, LocalApp x) { var p = a.Latest.Proof; return p != null && (p.Mode == InstallMode.Package ? Is(x.Family, p.Family) : x.Target != "" && Is(x.Target, p.Path)); }

    public List<string> Groups => new[] { Often, Everything, Mine }.Concat(Sorting.Groups).Where(g => g is Often or Everything || In(g).Count > 0).ToList();
    public List<Entry> In(string group) => group == Everything ? All.Where(Shown).ToList() : group == Often ? All.Where(e => Shown(e) && e.Here?.Used >= 60).OrderByDescending(e => e.Here!.Used).Take(Most).ToList() : All.Where(e => e.Group == group && Shown(e)).ToList();
    static bool Shown(Entry e) => e.Own != null || !e.Here!.Prompt;
    public Entry? Find(string key) => All.Find(e => e.Key == key);

    /// <summary>All the words somewhere in the name; the person's own apps first, then names that begin with what was typed, then the most used.</summary>
    public List<Entry> Search(string text)
    {
        var words = text.Split([' '], StringSplitOptions.RemoveEmptyEntries); if (words.Length == 0) return []; bool In(string s, string w) => s.IndexOf(w, StringComparison.CurrentCultureIgnoreCase) >= 0;
        bool Fits(Entry e) => words.All(w => In(e.Name, w)) || e.Own != null && Model.Matches(e.Own, text) || Is(string.Concat(e.Name.Split(' ').Where(x => x != "").Select(x => x[0])), text.Trim());
        bool Begins(string name) => name.StartsWith(text.Trim(), StringComparison.CurrentCultureIgnoreCase) || name.IndexOf(" " + text.Trim(), StringComparison.CurrentCultureIgnoreCase) >= 0;
        return All.Where(Fits).OrderBy(e => e.Own == null).ThenBy(e => !Begins(e.Name)).ThenByDescending(e => e.Here?.Used ?? 0).ToList();
    }

    // Pins are for the menu, and stay on this PC. Until the person changes one, the most used apps are there.
    List<string> Pins()
    {
        if (store.Settings.Pins is { } p) return p; if (!PinsReady) return [];
        store.Settings.Pins = All.Where(e => e.Own == null && Shown(e) && e.Here!.Used > 0).OrderByDescending(e => e.Here!.Used).Take(Pinned).Select(e => e.Key).ToList(); store.Settings.Save(); return store.Settings.Pins;
    }
    public List<Entry> PinnedApps => Pins().Select(Find).Where(e => e != null).Select(e => e!).ToList();
    /// <summary>False while the first ones are still to be chosen.</summary>
    public bool PinsReady => Ready && (store.Settings.Pins != null || store.Apps != null || store.Offline);
    public bool IsPinned(Entry e) => Pins().Contains(e.Key);
    public void Pin(Entry e, bool on) { var p = Pins(); p.Remove(e.Key); if (on) p.Add(e.Key); store.Settings.Pins = p; store.Settings.Save(); Changed?.Invoke(); }

    /// <summary>One click opens. The second click of a double click does not open it twice.</summary>
    public async void Open(Entry e)
    {
        if (opened.TryGetValue(e.Key, out var t) && DateTime.UtcNow - t < TimeSpan.FromMilliseconds(900)) return; opened[e.Key] = DateTime.UtcNow;
        if (e.Own != null) { store.Open(e.Own); return; }
        if (!await LocalApps.Open(e.Here!)) { Said?.Invoke($"{e.Name} did not open."); list.Look(0); }
    }
    public void Remove(Entry e) => Said?.Invoke(!LocalApps.Remove(e.Here!) ? "Windows' list of apps did not open." : e.Here!.Family != "" ? $"Windows asks before it removes {e.Name}." : $"Choose {(e.Here.ListedAs != "" ? e.Here.ListedAs : e.Name)} in Windows' list of apps.");
}
