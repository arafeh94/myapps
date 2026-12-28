using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace MyApps;

/// <summary>An app of this PC, as the Start menu has it.</summary>
[DataContract]
sealed class LocalApp
{
    /// <summary>The name Windows knows it by. It opens the app, for programs and packaged apps alike.</summary>
    [DataMember] public string Id = "";
    [DataMember] public string Name = "";
    /// <summary>The program, or empty for a packaged app.</summary>
    [DataMember] public string Target = "";
    [DataMember] public string Arguments = "";
    /// <summary>Where a packaged app is, or empty.</summary>
    [DataMember] public string Folder = "";
    [DataMember] public string Group = "";
    [DataMember] public string Version = "";
    [DataMember] public string Maker = "";
    [DataMember] public long Size;
    /// <summary>It is on Windows' own list of apps, which can remove it.</summary>
    [DataMember] public bool Listed;
    /// <summary>Its name there, which can be another one: Word is in Microsoft 365.</summary>
    [DataMember] public string ListedAs = "";
    /// <summary>How long it was in front, in seconds, as Windows counts it.</summary>
    [DataMember] public long Used;
    /// <summary>When it was opened last, as Windows notes it, or the first day there is.</summary>
    [DataMember] public DateTime Last;
    /// <summary>A command window with something set up, such as the many prompts of Visual Studio. The search finds it; the lists leave it out.</summary>
    public bool Prompt => Arguments != "" && Regex.IsMatch(Target, @"\\(cmd|powershell|pwsh)\.exe$", RegexOptions.IgnoreCase);
    /// <summary>The file with its icon, or empty.</summary>
    [DataMember] public string Icon = "";
    public string Family => Folder != "" && Id.IndexOf('!') is > 0 and var i ? Id.Substring(0, i) : "";
}

/// <summary>What Windows says of one app, before it is sorted.</summary>
sealed class StartItem(string id, string name, string target = "", string arguments = "", string folder = "") { public readonly string Id = id, Name = name, Target = target, Arguments = arguments, Folder = folder; }
sealed class ListedApp(string name, string place, string icon, string version, long size) { public readonly string Name = name, Place = place, Icon = icon, Version = version; public readonly long Size = size; }

/// <summary>The rules that make a tidy list from what the Start menu has. Nothing here touches the PC.</summary>
static class Sorting
{
    public static readonly string[] Groups = ["Work", "Internet", "Code", "Design", "Games", "Windows", "Other"];
    static readonly string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";
    static readonly Regex notAnApp = new(@"^(un-?install|remove|deinstall)\b|\b(un-?install(er)?|release notes|read ?me|manuals?|documentation|dokumentation|module docs|faqs?|web ?site|home ?page|forums?|on the web|license|changelog|what('s| is) new)\b|\bhelp$|^maintenance tool$|^(sample|tools for) (desktop|uwp) apps$|support cent(er|re)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex remover = new(@"\\(unins\d*|uninst\w*|[\w-]*uninstall\w*)\.exe$", RegexOptions.IgnoreCase);
    static readonly HashSet<string> papers = new(StringComparer.OrdinalIgnoreCase) { ".txt", ".html", ".htm", ".chm", ".pdf", ".url", ".rtf", ".md", ".doc", ".docx", ".hlp", ".xps", ".ini", ".log" };
    static readonly string[] games = ["steam://", "com.epicgames.", "goggalaxy://", "uplay://", "battlenet://"];

    public static bool IsApp(StartItem i)
    {
        if (i.Name.Trim() == "" || i.Id == "") return false; if (IsGameLink(i)) return true;
        if (i.Id == "Microsoft.Windows.Shell.RunDialog" || i.Id.Contains("://") || i.Target.Contains("://")) return false; // a page of a website
        if (i.Folder == "" && papers.Contains(Ending(i.Target))) return false;
        return !notAnApp.IsMatch(i.Name) && !remover.IsMatch(i.Target) && !Regex.IsMatch(i.Arguments, @"^\s*(/x|/uninstall|--?uninstall)\b", RegexOptions.IgnoreCase) && !(i.Arguments != "" && i.Target.EndsWith(@"\explorer.exe", StringComparison.OrdinalIgnoreCase)); // a folder
    }
    static bool IsGameLink(StartItem i) => games.Any(g => i.Id.StartsWith(g, StringComparison.OrdinalIgnoreCase) || i.Target.StartsWith(g, StringComparison.OrdinalIgnoreCase));
    static string Ending(string path) { var dot = path.LastIndexOf('.'); return dot < 0 || dot < path.LastIndexOf('\\') ? "" : path.Substring(dot); }

    static readonly (string Group, Regex Names)[] names = new[]
    {
        ("Games", @"^(steam|epic games|xbox|game bar|gog|battle\.net|ea app|ubisoft connect|minecraft|roblox|dlss swapper|playnite|heroic)|solitaire"),
        ("Code", @"visual studio|vs code|\bfor vs\b|android studio|intellij|pycharm|webstorm|rider|clion|goland|rustrover|datagrip|jetbrains|^git\b|github|node\.js|python|^idle|lazarus|windbg|^terminal$|powershell|command prompt|^wsl|ubuntu|debian|docker|vulkan|gpuview|app cert kit|performance (analyzer|recorder)|cheat engine|unity|unreal|notepad\+\+|sublime|arduino|package manager|cmake|putty|dbeaver|application verifier|dev home"),
        ("Design", @"craft$|craft launcher|craft anything|^paint|^photos$|photoshop|illustrator|indesign|premiere|after effects|lightroom|figma|blender|gimp|inkscape|krita|canva|clipchamp|obs studio|davinci|affinity|autocad|sketchup|audacity"),
        ("Internet", @"chrome|firefox|\bedge\b|opera|brave|vivaldi|discord|whatsapp|telegram|signal|download manager|postman|tailscale|vpn|onedrive|google drive|dropbox|nextcloud|^news$|^weather$|torrent|filezilla|winscp|wallet|anydesk|teamviewer|rustdesk|spotify|netflix|phone link"),
        ("Work", @"^(word|excel|access|publisher|visio|project)$|powerpoint|outlook|onenote|sticky notes|teams|skype|to do|office|acrobat|zoom|slack|notion|obsidian|power automate|copilot|claude|chatgpt|spreadsheet|libreoffice|calendar|^mail$|thunderbird|trello|jira|todoist"),
    }.Select(x => (x.Item1, new Regex(x.Item2, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))).ToArray();

    public static string GroupOf(StartItem i)
    {
        if (IsGameLink(i) || Regex.IsMatch(i.Target + i.Folder, @"\\(steamapps|games|xboxgames|epic games\\(?!launcher))", RegexOptions.IgnoreCase)) return "Games";
        foreach (var (g, n) in names) if (n.IsMatch(i.Name)) return g;
        if (Regex.IsMatch(i.Target, @"\\(ArtCraft|Adobe)\\", RegexOptions.IgnoreCase)) return "Design";
        var place = i.Target + i.Folder; return i.Id.StartsWith("Microsoft", StringComparison.Ordinal) && !i.Id.StartsWith("Microsoft.AutoGenerated", StringComparison.Ordinal) || i.Target.StartsWith("::", StringComparison.Ordinal) || place.StartsWith(windows, StringComparison.OrdinalIgnoreCase) || place.IndexOf(@"\Windows Kits\", StringComparison.OrdinalIgnoreCase) >= 0 || Regex.IsMatch(i.Name, "^(nvidia|realtek|winrar|7-zip|amd |intel)", RegexOptions.IgnoreCase) ? "Windows" : "Other";
    }

    static readonly (string Id, string Folder)[] known = new[] { ("{6D809377-6AF0-444B-8957-A3773F02200E}", Environment.GetEnvironmentVariable("ProgramW6432") ?? ""), ("{7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E}", Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)), ("{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}", Environment.GetFolderPath(Environment.SpecialFolder.System)), ("{D65231B0-B2F1-4857-A4CE-A8E7C6EA7D27}", Environment.GetFolderPath(Environment.SpecialFolder.SystemX86)), ("{F38BF404-1D43-42F2-9305-67DE0B28FC23}", windows.TrimEnd('\\')) };
    static string Whole(string path) { foreach (var (id, folder) in known) if (path.StartsWith(id, StringComparison.OrdinalIgnoreCase)) return folder + path.Substring(id.Length); return path; }

    /// <param name="used">Seconds in front, by the name or program Windows wrote down.</param>
    public static List<LocalApp> Sort(IEnumerable<StartItem> items, IReadOnlyDictionary<string, long> used, IReadOnlyList<ListedApp> listed, IReadOnlyDictionary<string, DateTime>? opened = null)
    {
        var last = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase); foreach (var u in opened ?? new Dictionary<string, DateTime>()) { var k = Whole(u.Key); if (!last.TryGetValue(k, out var t) || u.Value > t) last[k] = u.Value; }
        var times = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase); foreach (var u in used) { var k = Whole(u.Key); times[k] = (times.TryGetValue(k, out var t) ? t : 0) + u.Value; }
        var all = new List<LocalApp>(); var apps = items.Where(IsApp).ToList();
        // A page that a browser shows as an app is not the browser, and must never lead to removing it.
        bool Borrows(StartItem i, ListedApp l) => i.Arguments != "" && l.Name.IndexOf(i.Name, StringComparison.CurrentCultureIgnoreCase) < 0 && apps.Any(o => o != i && string.Equals(o.Target, i.Target, StringComparison.OrdinalIgnoreCase));
        foreach (var i in apps)
        {
            // With arguments it is another door into a program, and the time belongs to the program's own entry.
            long time = 0; if (!times.TryGetValue(Whole(i.Id), out time) && i.Arguments == "" && i.Target != "") times.TryGetValue(i.Target, out time); if (!last.TryGetValue(Whole(i.Id), out var when) && i.Arguments == "" && i.Target != "") last.TryGetValue(i.Target, out when);
            var on = i.Folder != "" ? null : listed.FirstOrDefault(l => Fits(l, i)); if (on != null && Borrows(i, on)) on = null; var package = i.Folder.IndexOf(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) >= 0;
            all.Add(new LocalApp { Id = i.Id, Name = Regex.Replace(i.Name.Trim(), @"\s+", " "), Target = i.Target, Arguments = i.Arguments, Folder = i.Folder, Group = GroupOf(i), Used = time, Last = when, Listed = on != null || package, ListedAs = on?.Name ?? "", Size = on?.Size ?? 0, Version = on?.Version ?? (package ? PackageVersion(i.Folder) : "") });
        }
        // The same name twice looks like a mistake: the one that is used stays.
        return all.GroupBy(a => a.Id, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).GroupBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).Select(g => g.OrderByDescending(a => a.Used).ThenBy(a => a.Arguments.Length).First()).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
    static string PackageVersion(string folder) { var p = Path.GetFileName(folder.TrimEnd('\\')).Split('_'); return p.Length >= 4 ? p[1] : ""; }
    static bool Fits(ListedApp l, StartItem i)
    {
        if (i.Target.StartsWith(windows, StringComparison.OrdinalIgnoreCase)) return false;
        var place = l.Place.Trim('"', ' ').TrimEnd('\\'); if (place.Length > 3 && i.Target.StartsWith(place + "\\", StringComparison.OrdinalIgnoreCase)) return true;
        var icon = l.Icon.Trim('"', ' '); var comma = icon.LastIndexOf(','); if (comma > icon.LastIndexOf('.')) icon = icon.Substring(0, comma).Trim('"', ' ');
        return i.Target != "" && string.Equals(icon, i.Target, StringComparison.OrdinalIgnoreCase) || string.Equals(l.Name, i.Name, StringComparison.CurrentCultureIgnoreCase);
    }

    /// <summary>What a person sees of a version: 4.8.0.0 is 4.8.</summary>
    public static string Short(string version) { var v = version; while (v.EndsWith(".0", StringComparison.Ordinal) && v.IndexOf('.') != v.Length - 2) v = v.Substring(0, v.Length - 2); return v; }
}

/// <summary>
/// The apps of this PC. The last list is there at once; a new one is made in its own thread, because Windows takes about half a second to
/// tell, and longer the first time, when the icons are made.
/// </summary>
sealed class LocalApps
{
    static string FilePath => Path.Combine(Places.Data, "apps.json"); static string IconFolder => Path.Combine(Places.Data, "icons");
    readonly Dispatcher ui = Dispatcher.CurrentDispatcher; bool looking, again; DateTime looked; string shown = "";

    /// <summary>Null until the first list is there.</summary>
    public List<LocalApp>? Apps { get; private set; }
    public event Action? Changed;

    public LocalApps()
    {
        try { using var s = File.OpenRead(FilePath); Apps = (List<LocalApp>)new DataContractJsonSerializer(typeof(List<LocalApp>)).ReadObject(s); shown = Mark(Apps); } catch (Exception e) when (e is IOException or SerializationException or UnauthorizedAccessException or InvalidCastException) { }
    }
    static string Mark(List<LocalApp> l) => string.Join("\n", l.Select(a => $"{a.Id}|{a.Name}|{a.Group}|{a.Version}|{a.Icon}|{a.Listed}|{a.ListedAs}|{a.Used / 600}|{a.Last.Ticks / TimeSpan.TicksPerMinute}"));

    /// <summary>Looks again, when the last look is not from just now.</summary>
    public void Look(double seconds = 10) { if (looking) again = true; else if (DateTime.UtcNow - looked > TimeSpan.FromSeconds(seconds)) _ = Renew(); }

    public async Task Renew()
    {
        if (looking) { again = true; return; } looking = true;
        try
        {
            do
            {
                again = false; var done = new TaskCompletionSource<List<LocalApp>?>(); var t = new Thread(() => { try { done.SetResult(Read()); } catch (Exception e) { Log.Write(e); done.SetResult(null); } }) { IsBackground = true, Name = "Apps" }; t.SetApartmentState(ApartmentState.STA); t.Start();
                var list = await done.Task; looked = DateTime.UtcNow; if (list == null) { if (Apps == null) { Apps = []; Changed?.Invoke(); } continue; }
                var mark = Mark(list); if (mark == shown && Apps != null) continue; Apps = list; shown = mark; Changed?.Invoke(); await Task.Run(() => Save(list));
            } while (again);
        }
        finally { looking = false; }
    }
    static void Save(List<LocalApp> list)
    {
        try
        {
            Directory.CreateDirectory(Places.Data); using (var s = File.Create(FilePath)) new DataContractJsonSerializer(typeof(List<LocalApp>)).WriteObject(s, list);
            var used = new HashSet<string>(list.Select(a => a.Icon), StringComparer.OrdinalIgnoreCase); if (Directory.Exists(IconFolder)) foreach (var f in Directory.GetFiles(IconFolder)) if (!used.Contains(Path.GetFileNameWithoutExtension(f).Split('-')[0] + ".png")) File.Delete(f);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write(e); }
    }

    static List<LocalApp> Read()
    {
#if TEST
        // A test must not depend on this PC, and must not open anything of it.
        var given = Path.Combine(Environment.GetEnvironmentVariable("MYAPPS_TEST_ROOT")!, "start.txt"); var real = Environment.GetEnvironmentVariable("MYAPPS_TEST_APPS") == "real";
        if (!real) return File.Exists(given) ? Sorting.Sort(File.ReadAllLines(given).Select(l => l.Split('|')).Where(l => l.Length >= 5).Select(l => new StartItem(l[0], l[1], l[2], l[3], l[4])), File.ReadAllLines(given).Select(l => l.Split('|')).Where(l => l.Length >= 6).ToDictionary(l => l[0], l => long.Parse("0" + l[5])), Listed(), File.ReadAllLines(given).Select(l => l.Split('|')).Where(l => l.Length >= 7).ToDictionary(l => l[0], l => DateTime.UtcNow.AddMinutes(-int.Parse(l[6])))) : [];
#endif
        var items = new List<StartItem>(); var from = new Dictionary<string, IShellItem2>(StringComparer.OrdinalIgnoreCase);
        foreach (var i in Items())
        {
            var id = Say(i, idKey) ?? ""; var parsing = Name(i, 0x80018001) ?? ""; if (parsing != "") id = parsing;
            items.Add(new StartItem(id, Name(i, 0) ?? "", Say(i, targetKey) ?? "", Say(i, argumentsKey) ?? "", Say(i, folderKey) ?? "")); from[id] = i;
        }
        var list = Sorting.Sort(items, Used(out var opened), Listed(), opened); Directory.CreateDirectory(IconFolder);
        foreach (var a in list)
        {
            var file = a.Target.Length > 3 && a.Target[1] == ':' && File.Exists(a.Target); var stamp = file ? File.GetLastWriteTimeUtc(a.Target).Ticks.ToString() : a.Folder;
            if (file && Sorts(a.Target)) try { var v = FileVersionInfo.GetVersionInfo(a.Target); if (a.Version == "" && a.Arguments == "") a.Version = v.FileMajorPart + v.FileMinorPart + v.FileBuildPart == 0 ? "" : $"{v.FileMajorPart}.{v.FileMinorPart}.{v.FileBuildPart}"; a.Maker = v.CompanyName?.Trim() ?? ""; } catch (IOException) { }
            a.Version = Sorting.Short(a.Version);
            string name; using (var h = System.Security.Cryptography.SHA1.Create()) name = BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes($"1|{a.Id}|{stamp}"))).Replace("-", "").Substring(0, 24) + ".png"; var path = Path.Combine(IconFolder, name);
            if (File.Exists(path) || Picture(from[a.Id], path, 96)) a.Icon = name; if (a.Icon != "") foreach (var size in small) if (Sized(path, size) is var f && !File.Exists(f)) Picture(from[a.Id], f, size);
        }
        return list;
    }
    static bool Sorts(string target) => target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>Windows counts for every app how long it was in front and when it was opened last, whoever opened it. It stays on this PC.</summary>
    static Dictionary<string, long> Used(out Dictionary<string, DateTime> opened)
    {
        opened = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        var d = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist\{CEBFF5CD-ACE2-4F4F-9178-9926F41749EA}\Count"); if (k == null) return d;
        foreach (var n in k.GetValueNames()) if (k.GetValue(n) is byte[] { Length: >= 16 } b)
        {
            var name = string.Concat(n.Select(c => c is >= 'a' and <= 'z' ? (char)((c - 'a' + 13) % 26 + 'a') : c is >= 'A' and <= 'Z' ? (char)((c - 'A' + 13) % 26 + 'A') : c)); var t = BitConverter.ToInt32(b, 12) / 1000; if (name.StartsWith("UEME", StringComparison.Ordinal)) continue; if (t > 0) d[name] = t;
            if (b.Length >= 68 && BitConverter.ToInt64(b, 60) is > 0 and var at && at < DateTime.UtcNow.ToFileTimeUtc()) opened[name] = DateTime.FromFileTimeUtc(at);
        }
        return d;
    }
    static List<ListedApp> Listed()
    {
        var l = new List<ListedApp>();
        const string list = @"Software\Microsoft\Windows\CurrentVersion\Uninstall"; var mine = Places.UninstallKey; var where = Places.UninstallLists;
#if TEST
        if (Environment.GetEnvironmentVariable("MYAPPS_TEST_APPS") == "real") { mine = list; where = [(RegistryHive.CurrentUser, RegistryView.Default), (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32)]; } // only read
#endif
        foreach (var (hive, view) in where) try
        {
            using var root = RegistryKey.OpenBaseKey(hive, view); using var k = root.OpenSubKey(hive == RegistryHive.CurrentUser ? mine : list); if (k == null) continue;
            foreach (var n in k.GetSubKeyNames()) { using var a = k.OpenSubKey(n); if (a?.GetValue("DisplayName") is not string name || a.GetValue("SystemComponent") is 1 || a.GetValue("UninstallString") is not string) continue; l.Add(new ListedApp(name, a.GetValue("InstallLocation") as string ?? "", a.GetValue("DisplayIcon") as string ?? "", a.GetValue("DisplayVersion") as string ?? "", a.GetValue("EstimatedSize") is int kb ? kb * 1024L : 0)); }
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { Log.Write(e); }
        return l;
    }

    // An icon is often drawn anew for each size. So the small ones are kept too, and what is shown is made from the nearest larger one, in one step.
    static readonly int[] small = [32, 48];
    static string Sized(string path, int size) => size >= 96 ? path : path.Substring(0, path.Length - 4) + "-" + size + ".png";
    internal static string Nearest(string path, int pixels) { foreach (var size in small) if (size >= pixels && File.Exists(Sized(path, size))) return Sized(path, size); return path; }
    // Pictures are read once and kept while something shows them.
    static readonly Dictionary<string, WeakReference<BitmapSource>> pictures = [];
    public static async void Show(LocalApp a, int pixels, Action<BitmapSource> put)
    {
        if (a.Icon == "") return; var key = a.Icon + pixels; if (pictures.TryGetValue(key, out var r) && r.TryGetTarget(out var had)) { put(had); return; }
        var i = await Task.Run(() => { try { var file = new Uri(Nearest(Path.Combine(IconFolder, a.Icon), pixels)); var wide = BitmapFrame.Create(file, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).PixelWidth; var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; if (wide > pixels) b.DecodePixelWidth = pixels; /* made small here, not again in every picture of the window */ b.UriSource = file; b.EndInit(); b.Freeze(); return b; } catch (Exception e) when (e is IOException or NotSupportedException or UnauthorizedAccessException) { return null; } });
        if (i != null) { pictures[key] = new(i); put(i); }
    }

    /// <summary>Opens it the way the Start menu does. Not on the window's thread: an app can take its time.</summary>
    public static Task<bool> Open(LocalApp a)
    {
#if TEST
        File.AppendAllText(Path.Combine(Environment.GetEnvironmentVariable("MYAPPS_TEST_ROOT")!, "shown.txt"), "open " + a.Id + "\n"); return Task.FromResult(true);
#else
        var done = new TaskCompletionSource<bool>(); var t = new Thread(() => { try { done.SetResult(Start(a)); } catch (Exception e) { Log.Write(e); done.SetResult(false); } }) { IsBackground = true }; t.SetApartmentState(ApartmentState.STA); t.Start(); return done.Task;
#endif
    }
    static bool Start(LocalApp a)
    {
        if (SHParseDisplayName(@"shell:AppsFolder\" + a.Id, IntPtr.Zero, out var id, 0, out _) != 0 || id == IntPtr.Zero)
        {
            var i = Items().FirstOrDefault(x => string.Equals(Name(x, 0x80018001), a.Id, StringComparison.OrdinalIgnoreCase)); if (i == null || SHGetIDListFromObject(i, out id) != 0) return false;
        }
        try { var go = new Execute { Size = Marshal.SizeOf(typeof(Execute)), Mask = 0x4 | 0x400 | 0x100, Show = 1, IdList = id }; return ShellExecuteEx(ref go) || Marshal.GetLastWin32Error() == 1223; } finally { Marshal.FreeCoTaskMem(id); } // 1223: the person said no to admin rights
    }
    /// <summary>Windows' own page with its own question. My Apps never removes an app it did not bring.</summary>
    public static bool Remove(LocalApp a)
    {
        var page = a.Family != "" ? "ms-settings:appsfeatures-app?" + a.Family : "ms-settings:appsfeatures";
#if TEST
        File.AppendAllText(Path.Combine(Environment.GetEnvironmentVariable("MYAPPS_TEST_ROOT")!, "shown.txt"), page + "\n"); return true;
#else
        try { using (Process.Start(new ProcessStartInfo(page) { UseShellExecute = true })) { } return true; } catch (System.ComponentModel.Win32Exception e) { Log.Write(e); return false; }
#endif
    }

    // Windows' folder of all apps.
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("7E9FB0D3-919F-4307-AB2E-9B1860310C93")]
    interface IShellItem2
    {
        [PreserveSig] int BindToHandler(IntPtr context, [In] ref Guid what, [In] ref Guid kind, [MarshalAs(UnmanagedType.IUnknown)] out object found); void GetParent(out IntPtr p); [PreserveSig] int GetDisplayName(uint how, out IntPtr name); void GetAttributes(uint mask, out uint a); void Compare(IntPtr i, uint how, out int order);
        void GetPropertyStore(int f, ref Guid k, out IntPtr p); void GetPropertyStoreWithCreateObject(int f, IntPtr u, ref Guid k, out IntPtr p); void GetPropertyStoreForKeys(IntPtr keys, uint n, int f, ref Guid k, out IntPtr p); void GetPropertyDescriptionList(IntPtr key, ref Guid k, out IntPtr p); void Update(IntPtr c);
        void GetProperty(IntPtr key, IntPtr v); void GetCLSID(IntPtr key, out Guid g); void GetFileTime(IntPtr key, out long t); void GetInt32(IntPtr key, out int v); [PreserveSig] int GetString([In] ref Key key, out IntPtr text);
    }
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("70629033-E363-4A28-A567-0DB78006E6D7")] interface IEnumShellItems { [PreserveSig] int Next(uint n, [MarshalAs(UnmanagedType.Interface)] out IShellItem2 item, out uint got); }
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B")] interface IShellItemImageFactory { [PreserveSig] int GetImage(Extent size, int how, out IntPtr bitmap); }
    [StructLayout(LayoutKind.Sequential)] struct Extent { public int X, Y; }
    [StructLayout(LayoutKind.Sequential, Pack = 4)] struct Key(string set, uint id) { public Guid Set = new(set); public uint Id = id; }
    static Key idKey = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3", 5), folderKey = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3", 15), targetKey = new("B9B4B3FC-2B51-4A42-B5D8-324146AFCF25", 2), argumentsKey = new("436F2667-14E2-4FEB-B30A-146C53B5B674", 100);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)] static extern void SHCreateItemFromParsingName(string name, IntPtr context, [In] ref Guid kind, [MarshalAs(UnmanagedType.Interface)] out IShellItem2 item);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHParseDisplayName(string name, IntPtr context, out IntPtr id, uint ask, out uint said);
    [DllImport("shell32.dll")] static extern int SHGetIDListFromObject([MarshalAs(UnmanagedType.IUnknown)] object o, out IntPtr id);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Execute { public int Size; public uint Mask; public IntPtr Window; public string? Verb, File, Parameters, Directory; public int Show; public IntPtr Instance, IdList; public string? Class; public IntPtr ClassKey; public uint HotKey; public IntPtr Icon, Process; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool ShellExecuteEx(ref Execute e);
    [StructLayout(LayoutKind.Sequential)] struct Head { public int Size, Width, Height; public short Planes, Bits; public int Compression, Length, X, Y, Used, Important; }
    [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr dc, IntPtr bitmap, uint start, uint lines, byte[]? bits, ref Head head, uint use);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr w); [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr w, IntPtr dc);

    static List<IShellItem2> Items()
    {
        var kind = typeof(IShellItem2).GUID; SHCreateItemFromParsingName("shell:AppsFolder", IntPtr.Zero, ref kind, out var folder); Guid each = new("94F60519-2850-4924-AA5A-D15E84868039"), many = typeof(IEnumShellItems).GUID; Marshal.ThrowExceptionForHR(folder.BindToHandler(IntPtr.Zero, ref each, ref many, out var found));
        var e = (IEnumShellItems)found; var l = new List<IShellItem2>(); while (e.Next(1, out var i, out var got) == 0 && got == 1) l.Add(i); return l;
    }
    static string? Text(int ok, IntPtr p) { if (ok != 0 || p == IntPtr.Zero) return null; var s = Marshal.PtrToStringUni(p); Marshal.FreeCoTaskMem(p); return s; }
    static string? Name(IShellItem2 i, uint how) => Text(i.GetDisplayName(how, out var p), p);
    static string? Say(IShellItem2 i, Key k) => Text(i.GetString(ref k, out var p), p);

    static bool Picture(IShellItem2 item, string file, int size)
    {
        if (((IShellItemImageFactory)item).GetImage(new Extent { X = size, Y = size }, 0x4, out var bitmap) != 0) return false; var dc = GetDC(IntPtr.Zero); // 4: the icon, never a preview
        try
        {
            var head = new Head { Size = 40 }; if (GetDIBits(dc, bitmap, 0, 0, null, ref head, 0) == 0 || head.Width <= 0) return false; var h = Math.Abs(head.Height);
            head = new Head { Size = 40, Width = head.Width, Height = -h, Planes = 1, Bits = 32 }; var bits = new byte[head.Width * h * 4]; if (GetDIBits(dc, bitmap, 0, (uint)h, bits, ref head, 0) == 0) return false;
            var clear = true; for (var i = 3; i < bits.Length && clear; i += 4) clear = bits[i] == 0; if (clear) for (var i = 3; i < bits.Length; i += 4) bits[i] = 255; // an old icon without transparency
            var p = new PngBitmapEncoder(); p.Frames.Add(BitmapFrame.Create(BitmapSource.Create(head.Width, h, 96, 96, System.Windows.Media.PixelFormats.Pbgra32, null, bits, head.Width * 4))); using var s = File.Create(file); p.Save(s); return true;
        }
        catch (IOException) { return false; }
        finally { ReleaseDC(IntPtr.Zero, dc); DeleteObject(bitmap); }
    }
}
