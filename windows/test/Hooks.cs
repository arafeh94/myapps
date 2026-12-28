using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace MyApps;

/// <summary>
/// Only in test builds, driven by test/run.py. Windows stay far off the screen and never take the keyboard, and buttons are
/// pressed through the same interface a screen reader uses, so the person at this PC is not disturbed.
/// </summary>
static partial class Hooks
{
    /// <summary>Only for the look at the real taskbar.</summary>
    public static bool OnScreen;
    /// <summary>What the window shows, for run.py: page.txt in the test's folder.</summary>
    public static string Page { set => File.WriteAllText(Path.Combine(Environment.GetEnvironmentVariable("MYAPPS_TEST_ROOT")!, "page.txt"), value); }
    public static Action<string>? Browser = url => _ = At("browser", url);
    static string Person => File.ReadAllLines(PlayFile)[0]; static string PlayFile => Path.Combine(Environment.GetEnvironmentVariable("MYAPPS_TEST_ROOT")!, "play.txt");
    static async Task At(string what, string? url = null, string? who = null) { using var c = new System.Net.Http.HttpClient(); (await c.GetAsync($"{Environment.GetEnvironmentVariable("MYAPPS_TEST_CLOUD_CONTROL")}/{what}?who={who ?? Person}&url={Uri.EscapeDataString(url ?? "")}")).EnsureSuccessStatusCode(); }
    /// <summary>In the running program: presses what play.txt says, a person on the first line and then the buttons, as soon as each is there.</summary>
    public static void Play(Window w)
    {
        if (!File.Exists(PlayFile)) return; var steps = new Queue<string>(File.ReadAllLines(PlayFile).Skip(1)); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) }; w.Closed += (_, _) => t.Stop();
        t.Tick += async (_, _) => { if (steps.Count > 0 && All(w).OfType<ButtonBase>().Any(b => AutomationProperties.GetName(b) == steps.Peek() && b.IsVisible)) await Press(w, steps.Dequeue()); }; t.Start();
    }
    public static void Hide(Window w) { w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = -20000; w.Top = 0; w.ShowActivated = false; w.ShowInTaskbar = false; }

    public static int? Run(string[] args)
    {
        if (args.Length < 2 || args[0] != "--test") return null;
        var text = new StringBuilder(); var code = 0;
        try
        {
            switch (args[1])
            {
                case "unit": Unit(args[3], text); break;
                case "launcher-unit": LauncherUnit(args[3], text); GlassUnit(text); break;
                case "rename": Drive(async (_, s) => await Renames(s, args[3], text)); break;
                case "reel": Drive(async (_, s) => await Reel(s, args[3], text)); break;
                case "order": Drive(async (_, s) => { await MenuOrder(s, new Launcher(s, new LocalApps()), text); }); break;
                case "speed": Drive(async (a, s) => await Speed(a, s, text)); break;
                case "recent": Drive(async (a, s) => await RecentPages(a, s, text)); break;
                case "move": Drive(async (a, s) => await MoveApps(a, s, text)); break;
                case "launcher": Drive(async (a, s) => await LauncherPages(a, s, text)); break;
                case "do": Drive(async (_, s) => await Do(s, args[3], args[4], text)); break;
                case "tick": Drive(async (_, s) => await Ticks(s, text)); break;
                case "account": Drive(async (a, s) => await AccountPages(a, s, args[3], text)); break;
                case "bar": Drive(async (_, s) => await BarUnit(s, new Launcher(s, new LocalApps()), text)); break;
                case "shots": Drive(async (a, s) => await Shots(a, s, args[3], args[4], text)); break;
                case "apps": Drive(async (_, _) => { var l = new LocalApps(); var t = System.Diagnostics.Stopwatch.StartNew(); await l.Renew(); text.AppendLine($"{l.Apps!.Count} apps in {t.ElapsedMilliseconds} ms"); foreach (var a in l.Apps) text.AppendLine($"{a.Group}|{a.Name}|{a.Target}|{a.Arguments}|{a.Id}|{a.Version}|{a.Listed}|{a.Used}|{a.Prompt}|{a.Size}|{a.Maker}"); }); break;
                case "taskbar": Drive(async (_, s) => await OnTaskbar(s, args[3], text)); break;
                case "edges": Drive(async (_, s) => await Edges(s, args[3], text)); break;
                case "ai-unit": AiUnit(args[3], text); break;
                case "ai": Drive(async (a, s) => await Ai(a, s, args[3], text)); break;
                case "ai-relay": Drive(async (_, _) => await AiRelay(text)); break;
                case "ai-real": Drive(async (_, _) => await AiReal(text)); break;
                case "ai-ready": Drive(async (_, s) => await AiReady(s)); break;
                case "ai-joint": Drive(async (_, s) => await AiJoint(s, args[3])); break;
                default: throw new ArgumentException(args[1]);
            }
        }
        catch (Exception e) { text.AppendLine("FAILED " + e); code = 1; }
        File.WriteAllText(args[2], text.ToString()); return code;
    }

    static void Drive(Func<Application, Store, Task> work)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; Theme.Start(app); Exception? problem = null; AppDomain.CurrentDomain.FirstChanceException += (_, e) => { if (e.Exception is not (OperationCanceledException or IOException)) Log.Write(e.Exception.GetType() + " " + e.Exception.Message + e.Exception.StackTrace); };
        app.Startup += async (_, _) => { try { await work(app, new Store(Trust.BuiltIn(), Settings.Load())); } catch (Exception e) { problem = e; } app.Shutdown(); };
        app.Run(); if (problem != null) throw new Exception("In the scenario", problem);
    }

    static async Task Do(Store s, string what, string package, StringBuilder text)
    {
        s.Said += m => text.AppendLine("said " + m); var ok = await s.Refresh(); text.AppendLine("list " + (ok ? string.Join(",", s.Apps!.Select(a => $"{a.Id}@{a.Latest.Code}")) : "offline"));
        var a = s.Apps?.Find(x => x.Id == package); if (a == null) { text.AppendLine("missing"); return; }
        if (what == "cancel") { var t = s.Install(a); while (s.WorkOf(a) is not { Stage: Stage.Downloading, Percent: > 0 }) await Task.Delay(20); s.Cancel(a); await t; }
        else if (what == "install") await s.Install(a);
        else if (what == "uninstall") await s.Uninstall(a); else if (what == "get") s.Get(a); else if (what == "open") s.Open(a);
        text.AppendLine($"{s.StatusOf(a)} {s.InstalledOf(a)?.Code}"); text.AppendLine("left " + (Directory.Exists(Places.Downloads) ? Directory.GetFileSystemEntries(Places.Downloads).Length : 0));
    }

    /// <summary>The quiet updates: nothing while someone is at the PC, everything but apps with an open window when nobody is.</summary>
    static async Task Ticks(Store s, StringBuilder text)
    {
        string Now() => string.Join(",", s.Updates.Select(a => a.Id).OrderBy(x => x));
        s.Said += m => text.AppendLine("said " + m);
        await s.Tick(TimeSpan.FromMinutes(1)); text.AppendLine("busy " + Now());
        s.Settings.AutoUpdate = false; await s.Tick(TimeSpan.FromMinutes(9)); text.AppendLine("off " + Now());
        s.Settings.AutoUpdate = true; await s.Tick(TimeSpan.FromMinutes(9)); text.AppendLine("idle " + Now());
    }

    static void Is(object? got, object? want, string what) { if (!Equals(got, want)) throw new Exception($"{what}: got {got}, want {want}"); }

    static void Unit(string folder, StringBuilder text)
    {
        Is(Model.CodeOf(1, 7, 2), 1007002, "code"); Is(Model.NameOf(1, 4, 0), "1.4", "name"); Is(Model.NameOf(1, 4, 3), "1.4.3", "name");
        Is(Model.Size(345088), "0.3 MB", "size"); Is(Model.Size(22_400_000), "22 MB", "size"); Is(Model.Size(9000), "9 KB", "size"); Is(Model.AndroidName(26), "8+", "Android"); Is(Model.AndroidName(36), "16+", "Android");
        var apps = Model.Parse("{\"apps\":[{\"package\":\"a.b\",\"name\":\"Clip Vault\",\"tagline\":\"Copies\",\"category\":\"Tools\",\"color\":\"#112233\",\"releases\":[{\"versionCode\":1004000,\"versionName\":\"1.4\",\"minOs\":18362,\"date\":\"2026-12-26T10:00:00.000Z\"}]},{\"package\":\"c.d\",\"releases\":[]}]}", false);
        Is(apps.Count, 1, "apps without releases are left out"); var a = apps[0]; Is(a.Latest.Date, new DateTime(2026, 12, 26, 10, 0, 0, DateTimeKind.Utc), "date"); Is(a.Screenshots.Count, 0, "no screenshots");
        Is(Model.Matches(a, "clip tools"), true, "search"); Is(Model.Matches(a, "clip games"), false, "search");
        Is(Model.StatusOf(a, null, 19045), Status.NotInstalled, "status"); Is(Model.StatusOf(a, null, 17000), Status.NeedsNewerWindows, "status");
        Is(Model.StatusOf(a, new Installed(1003000, "1.3", 1), 19045), Status.UpdateReady, "status"); Is(Model.StatusOf(a, new Installed(1005000, "1.5", 1), 19045), Status.UpToDate, "a newer one is never taken back");
        Is(Model.StatusOf(a, new Installed(1003000, "1.3", 1), 17000), Status.UpToDate, "an update that can't run here is not offered");
        text.AppendLine("ok model");

        using var key = RSA.Create(2048); using var other = RSA.Create(2048);
        X509Certificate2 Cert(RSA k) => new CertificateRequest("CN=Test", k, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1).CreateSelfSigned(DateTimeOffset.Now, DateTimeOffset.Now.AddDays(1));
        var trust = new Trust(Cert(key)); var sha = new string('a', 64);
        SignedRelease Try(string path = "Clip Vault/ClipVault.exe", string mode = "self", string? textIs = null, RSA? by = null, string app = "a.b", int code = 1004000, string? listed = null, string platform = "windows")
        {
            var signed = textIs ?? $"myapps-release 1\npackage={app}\nplatform={platform}\nversionCode={code}\nsha256={sha}\ninstall={mode}\npath={path}\n";
            return trust.Check(a, new Release { Code = 1004000, Sha256 = listed ?? sha, Signed = signed, Signature = Convert.ToBase64String((by ?? key).SignData(Encoding.UTF8.GetBytes(signed), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)) });
        }
        void Refused(string what, Func<object> f) { try { f(); } catch (Exception e) when (e is Problem or FormatException or CryptographicException) { return; } throw new Exception("Accepted: " + what); }
        Is(Try().Path, Path.Combine(Places.Programs, @"Clip Vault\ClipVault.exe"), "path"); Is(Try(mode: "copy").Mode, InstallMode.Copy, "mode");
        Refused("another key", () => Try(by: other)); Refused("another app", () => Try(app: "x.y")); Refused("another version", () => Try(code: 1005000)); Refused("another file", () => Try(listed: new string('b', 64))); Refused("Android", () => Try(platform: "android"));
        Is(Try(mode: "folder").Mode, InstallMode.Folder, "mode");
        Refused("unknown mode", () => Try(mode: "run")); Refused("no signature", () => trust.Check(a, new Release { Code = 1004000, Sha256 = sha }));
        Refused("an extra line", () => Try(textIs: $"myapps-release 1\npackage=a.b\nplatform=windows\nversionCode=1004000\nsha256={sha}\ninstall=self\npath=A/A.exe\nmore=1\n"));
        foreach (var p in new[] { "../A.exe", "../../A/A.exe", "A.exe", "A/B/C.exe", "A/../../B.exe", @"A\..\..\B.exe", "C:/A.exe", "/A.exe", "//server/A.exe", "A/A.bat", "A/A.exe:x.exe", "A/ .exe", "./A.exe", "A/A.exe\n", ".../A.exe", "A./A.exe", "A /A.exe", "" }) Refused("path " + p.Replace("\n", "\\n"), () => Try(p));
        string Second(string path, string mode = "setup", string first = "myapps-release 2") => $"{first}\npackage=a.b\nplatform=windows\nversionCode=1004000\nsha256={sha}\ninstall={mode}\npath={path}\narguments=/S /D=x\nuninstall=Tool_is1\n";
        var tool = Try(textIs: Second("ProgramFiles/My Tool (x)/bin/Tool.exe")); Is((tool.Mode, tool.Path, tool.Arguments, tool.Uninstall, tool.MayRunAlone), (InstallMode.Setup, Path.Combine(Places.ProgramFiles, @"My Tool (x)\bin\Tool.exe"), "/S /D=x", "Tool_is1", false), "installer");
        Is(Try(textIs: Second("LocalAppData/Tool/Tool.exe", "msi")).MayRunAlone, true, "for one person, without questions");
        foreach (var p in new[] { "Windows/A/A.exe", "ProgramFiles/../A.exe", "ProgramFiles/A/../../B.exe", "ProgramFiles/A.exe/", "C:/A/A.exe", "/A/A.exe", "ProgramFiles//A.exe", "ProgramFiles/A./A.exe", "ProgramFiles/A/A.exe\nx=1", "ProgramFiles.exe", @"ProgramFiles/A\..\B.exe" }) Refused("installer path " + p, () => Try(textIs: Second(p)));
        Refused("an installer in the old form", () => Try(mode: "setup")); Refused("a copy in the new form", () => Try(textIs: Second("Programs/A/A.exe", "copy"))); Refused("a mix", () => Try(textIs: Second("ProgramFiles/A/A.exe", first: "myapps-release 1")));
        Is(SetupApp.Split("\"C:\\A b\\un.exe\" /S"), (@"C:\A b\un.exe", "/S"), "quoted"); Is(SetupApp.Split("MsiExec.exe /X{1}"), ("MsiExec.exe", "/X{1}"), "plain");
        var spaced = Path.Combine(folder, "a b.exe"); File.WriteAllText(spaced, ""); Is(SetupApp.Split(spaced + " /S /x"), (spaced, "/S /x"), "spaces without quotes"); File.Delete(spaced);
        var changed = Try; var good = new Release { Code = 1004000, Sha256 = sha, Signed = "x", Signature = Convert.ToBase64String(key.SignData([1], HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)) }; Refused("changed text", () => trust.Check(a, good));
        a.Releases[0].Signed = "x"; a.Releases[0].Signature = "!!"; Is(trust.Keep([a]).Count, 0, "an app without a good signature is not shown"); text.AppendLine("ok trust");

        // An app in a Windows package: signed the same way, and only its own program is that app.
        const string family = "Tool.App_mapw9x6gtp3hc"; string Third(string path = "Tool.exe", string fam = family, string id = "App", string get = "https://github.com/me/tool#get", string mode = "package", string first = "myapps-release 3") => $"{first}\npackage=a.b\nplatform=windows\nversionCode=1004000\nsha256={sha}\ninstall={mode}\npath={path}\nfamily={fam}\napp={id}\nget={get}\n";
        var pack = Try(textIs: Third()); Is((pack.Mode, pack.Path, pack.Family, pack.App, pack.Get, pack.HasInstaller), (InstallMode.Package, "Tool.exe", family, "App", "https://github.com/me/tool#get", false), "package"); Is(Try(textIs: Third("bin/x64/My Tool.exe")).Path, @"bin\x64\My Tool.exe", "deeper");
        foreach (var p in new[] { "", "../Tool.exe", "a/../Tool.exe", "/Tool.exe", "C:/Tool.exe", "a//Tool.exe", @"a\Tool.exe", "Tool.bat", "Tool.exe:x.exe", "a./Tool.exe", "Tool.exe " }) Refused("program " + p, () => Try(textIs: Third(p)));
        foreach (var f in new[] { "", "Tool", "Tool_short", "Tool_mapw9x6gtp3hcx", "Tool_MAPW9X6GTP3HC", "Tool_mapw9x6gtp3hu", @"To\ol_mapw9x6gtp3hc", "_mapw9x6gtp3hc" }) Refused("family " + f, () => Try(textIs: Third(fam: f)));
        foreach (var i in new[] { "", "App!x", "1App", "App x", "App\nget=https://x.y" }) Refused("app id " + i, () => Try(textIs: Third(id: i)));
        foreach (var g in new[] { "", "http://github.com/me", "https://github.com/me?x=1", "https://me@github.com/", "file:///C:/x.exe", "https://github.com/a b", "shell:x", "https://localhost/" }) Refused("page " + g, () => Try(textIs: Third(get: g)));
        Refused("a package in the old form", () => Try(mode: "package")); Refused("a package as an installer", () => Try(textIs: Second("ProgramFiles/A/A.exe", "package"))); Refused("a copy as a package", () => Try(textIs: Third(mode: "copy"))); Refused("a mix", () => Try(textIs: Third(first: "myapps-release 2")));
        const string home = @"C:\Program Files\WindowsApps\Tool.App_1.2.3.0_x64__mapw9x6gtp3hc";
        Is(new Caller(home + @"\Tool.exe", family, home).Is(pack), true, "the app"); Is(new Caller(home + @"\tool.EXE", family, home).Is(pack), true, "capitals do not matter");
        Is(new Caller(@"C:\Other\Tool.exe", family, home).Is(pack), false, "a program outside, with the app's identity"); Is(new Caller(home + @"\lib\Tool.exe", family, home).Is(pack), false, "another program inside"); Is(new Caller(home + @"\Tool.exe", "Tool.App_8wekyb3d8bbwe", home).Is(pack), false, "another family");
        Is(new Caller(home + @"\Tool.exe").Is(pack), false, "no package at all"); Is(new Caller(home + @"\Tool.exe", family).Is(pack), false, "a folder Windows does not know"); Is(new Caller(home + @"\Tool.exe", family, home).Is(Try()), false, "a package is no other kind of app"); Is(new Caller(Try().Path, family, home).Is(Try()), true, "what the store installed itself is known as before"); Is(new Caller(Try().Path).Is(Try()), true, "as before");
        var own = new StoreApp { Id = "a.b", Releases = [new Release { Code = 1004000, Proof = pack }] }; Is(Model.StatusOf(own, new Installed(1003000, "1.3", 0), 19045), Status.UpToDate, "a package updates itself"); Is(Model.StatusOf(own, null, 19045), Status.NotInstalled, "not here");
        var signer = Convert.ToBase64String(Cert(other).Export(X509ContentType.Cert)); string Fourth(string version = "1.0.361.7", string needs = "dotnet-desktop-8,windows-app-runtime-1.8", string? cert = null, string first = "myapps-release 4", string mode = "package") => $"{first}\npackage=a.b\nplatform=windows\nversionCode=1004000\nsha256={sha}\ninstall={mode}\npath=Tool.exe\nfamily={family}\napp=App\nversion={version}\nneeds={needs}\ncert={cert ?? signer}\n";
        var sent = Try(textIs: Fourth()); Is((sent.Mode, sent.Family, sent.Version, sent.Needs.Length, sent.OwnPage, pack.OwnPage), (InstallMode.Package, family, new Version(1, 0, 361, 7), 2, false, true), "a package from the store"); Is(Try(textIs: Fourth(needs: "")).Needs.Length, 0, "needs nothing");
        foreach (var number in new[] { "", "1.0", "1.0.361", "1.0.361.7.8", "1.0.361.x", "1.0.361.7\nx=1" }) Refused("version " + number, () => Try(textIs: Fourth(number))); foreach (var need in new[] { "java", "../x", "dotnet-desktop-8,", "dotnet-desktop-8 & calc" }) Refused("needs " + need, () => Try(textIs: Fourth(needs: need)));
        Refused("a broken certificate", () => Try(textIs: Fourth(cert: "AAAA"))); Refused("no certificate", () => Try(textIs: Fourth(cert: ""))); Refused("a package under another number", () => Try(textIs: Fourth(first: "myapps-release 3"))); Refused("a copy with a certificate", () => Try(textIs: Fourth(mode: "copy")));
        own.Releases[0].Proof = sent; Is(Model.StatusOf(own, new Installed(1003999, "1.0.361.6", 0), 19045), Status.UpdateReady, "the store updates its own copy"); Is(Model.StatusOf(own, new Installed(1003999, "1.0.361.6", 0, ours: false), 19045), Status.UpToDate, "and no other");
        // What Windows really says, about the packages on this PC. It only looks at them.
        int inside = 0, outside = 0; foreach (var p in System.Diagnostics.Process.GetProcesses()) using (p) if (Native.ProgramOf(p.Id) is { } f) try
        {
            var c = Caller.Of(p.SafeHandle, f); if (c.Family == null) continue; if (c.Folder == null) throw new Exception("no folder for " + c.Family); var there = f.StartsWith(c.Folder + "\\", StringComparison.OrdinalIgnoreCase);
            Is(c.Is(new SignedRelease(InstallMode.Package, there ? f.Substring(c.Folder.Length + 1) : Path.GetFileName(f), family: c.Family)), there, f); if (there) { inside++; Is(PackageApp.Has(c.Family), true, "installed: " + c.Family); } else outside++;
        } catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { } // not ours to open, or gone
        Is(PackageApp.Has("Nothing.Here_mapw9x6gtp3hc"), false, "not installed"); text.AppendLine($"ok packages ({inside} programs of packages here, {outside} others with the identity of one)");

        foreach (var (s, i) in new[] { Places.ShareLink, "https://ocivm0.tail663633.ts.net:10000/app/com.arafeh.stackfall", "a", new string('m', 60), new string('n', 100), new string('o', 121), new string('p', 150), new string('q', 180), new string('r', 213), "Café ✓" }.Select((s, i) => (s, i)))
        {
            var m = Qr.Encode(s); var n = m.GetLength(0); File.WriteAllText(Path.Combine(folder, $"qr-{i}.txt"), s + "\n" + string.Join("\n", Enumerable.Range(0, n).Select(y => string.Concat(Enumerable.Range(0, n).Select(x => m[y, x] ? '1' : '0')))));
        }
        text.AppendLine("ok codes");
        var v = Settings.Load(); Is((v.AutoUpdate, v.StartWithWindows, v.Tell), (true, true, false), "defaults"); v.Tell = true; v.Told.Add("a 1"); v.Save(); v.Save(); v = Settings.Load(); Is((v.Tell, v.Told.Count), (true, 1), "saved");
        File.WriteAllText(Path.Combine(Places.Data, "settings.json"), "{broken"); Is(Settings.Load().AutoUpdate, true, "a broken file means the defaults"); File.Delete(Path.Combine(Places.Data, "settings.json")); OldSettings(); text.AppendLine("ok settings");
    }

    static void Save(FrameworkElement e, string file, double scale = 1)
    {
        e.UpdateLayout(); var b = new RenderTargetBitmap((int)Math.Ceiling(e.ActualWidth * scale), (int)Math.Ceiling(e.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32); if (e is Window and not Toast and not DeviceToast) { var v = new DrawingVisual(); using (var d = v.RenderOpen()) Behind(d, e.ActualWidth, e.ActualHeight, 150, 46); b.Render(v); } b.Render(e);
        var p = new PngBitmapEncoder(); p.Frames.Add(BitmapFrame.Create(b)); using var s = File.Create(file); p.Save(s);
    }
    static IEnumerable<DependencyObject> All(DependencyObject o) { yield return o; for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) foreach (var c in All(VisualTreeHelper.GetChild(o, i))) yield return c; }
    static async Task Press(DependencyObject w, string name)
    {
        await w.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        var c = All(w).OfType<ButtonBase>().FirstOrDefault(b => AutomationProperties.GetName(b) == name && b.IsVisible && b.IsEnabled) ?? throw new Exception($"No button \"{name}\". There are: " + string.Join(", ", All(w).OfType<ButtonBase>().Select(b => AutomationProperties.GetName(b))));
        if (c is Button) ((IInvokeProvider)UIElementAutomationPeer.CreatePeerForElement(c)).Invoke();
        else { if (c is RadioButton r) r.IsChecked = true; else ((IToggleProvider)UIElementAutomationPeer.CreatePeerForElement(c)).Toggle(); if (c is RadioButton) c.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
        await w.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
    }

    /// <summary>A right click on an app. Windows tells which element was meant in the same way; the menu then opens as it does for a person.</summary>
    static async Task<ContextMenu> Right(DependencyObject w, string name)
    {
        await w.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); var b = All(w).OfType<Button>().First(x => AutomationProperties.GetName(x) == name && x.IsVisible); var m = b.ContextMenu ?? throw new Exception(name + " has no menu");
        var e = (ContextMenuEventArgs)Activator.CreateInstance(typeof(ContextMenuEventArgs), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, null, [b, true, 5d, 5d], null); b.RaiseEvent(e); m.PlacementTarget = b; m.IsOpen = true; await w.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); return m;
    }
    static List<string> Lines(ContextMenu m) => m.Items.OfType<MenuItem>().Select(AutomationProperties.GetName).ToList();
    static async Task Pick(ContextMenu m, string name)
    {
        var i = m.Items.OfType<MenuItem>().FirstOrDefault(x => AutomationProperties.GetName(x) == name) ?? throw new Exception($"No \"{name}\" in the menu. There are: " + string.Join(", ", Lines(m)));
        ((IInvokeProvider)UIElementAutomationPeer.CreatePeerForElement(i)).Invoke(); m.IsOpen = false; await m.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
    }
    /// <summary>A group: its buttons are on the page of the apps.</summary>
    static async Task To(DependencyObject w, string name) { await Press(w, "Apps"); await Press(w, name); }
    static async Task Details(DependencyObject w, string app) { if (All(w).OfType<Button>().Any(b => b.IsVisible && AutomationProperties.GetName(b) == "Back")) await Press(w, "Back"); await Pick(await Right(w, app), "Details of " + app); }

    /// <summary>The screens of one part of the program: launcher, store, settings, menu or ring. run.py starts one of these for each, side by side.</summary>
    static async Task Shots(Application app, Store s, string folder, string which, StringBuilder text)
    {
        var me = new Account(); var w = new MainWindow(s, me, new AiForApps(s, me, new RelayLink())); w.Show(); var view = (FrameworkElement)w; var names = new HashSet<string>();
        async Task Shot(string name) { await Task.Delay(350); await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); Save(view, Path.Combine(folder, name + ".png")); foreach (var c in All(w).OfType<Control>().Where(c => c.Focusable && c.IsVisible && c is ButtonBase or TextBox && string.IsNullOrEmpty(AutomationProperties.GetName(c)))) names.Add($"{name}: {c}"); }
        string Starts(string with) => All(w).OfType<RadioButton>().Select(AutomationProperties.GetName).First(n => n.StartsWith(with));
        bool launcher = which == "launcher", store = which == "store", settings = which == "settings", ring = which == "ring"; if (!(launcher || store || settings || ring || which == "menu")) throw new ArgumentException(which);
        Wall(false); await Slow(true); var loading = s.Refresh(); await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded); if (store) Save(view, Path.Combine(folder, "loading-home.png")); await Press(w, "Store"); if (store) Save(view, Path.Combine(folder, "loading-light.png")); await loading; await Slow(false); await Task.Delay(2500); w.Width = 1600; w.Height = 900;
        if (!ring) foreach (var dark in new[] { false, true })
        {
            var t = dark ? "-dark" : "-light"; Wall(dark); if (launcher)
            {
            await To(w, Starts("All apps")); await Shot("home" + t); await Details(w, "ClipVault"); await Shot("details" + t); await Press(w, "Uninstall ClipVault"); await Shot("uninstall" + t); await Press(w, "Keep"); await Press(w, "Back");
            var local = w.Apps.Sorted(Launcher.Everything).First(e => e.Own == null && e.Here!.Listed).Name; foreach (var n in new[] { "ClipVault", local }) { var m = await Right(w, n); await Task.Delay(300); Save((FrameworkElement)VisualTreeHelper.GetChild(m, 0), Path.Combine(folder, $"right-{(n == local ? "other" : "own")}{t}.png"), 2); m.IsOpen = false; } await Press(w, "Sort, " + w.Apps.Order.Name); await Shot("sort" + t); await Press(w, w.Apps.Order.Name); await Details(w, local); await Shot("details-other" + t); await Press(w, "Back"); await To(w, Starts("My apps")); await Shot("group" + t);
            }
            if (store) { await Press(w, "Store"); await Shot("store" + t); await Press(w, "ClipVault"); await Shot("store-app" + t); await Press(w, "Older versions"); await Shot("store-older" + t); await Press(w, "Back"); await Press(w, "Stackfall"); await Shot("phone-app" + t); await Press(w, "Back"); await Press(w, "Get on phone"); await Shot("scan" + t); await Press(w, "Close");
            await To(w, Starts("Updates")); await Shot("updates" + t); }
            if (settings) { await Press(w, "Settings"); await Shot("settings" + t); var x = All(w).OfType<Button>().First(b => AutomationProperties.GetName(b) == "Close"); var key = (DependencyPropertyKey)typeof(UIElement).GetField("IsMouseOverPropertyKey", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null); x.SetValue(key, true); await Task.Delay(300); foreach (var z in new[] { 1, 1.5, 1.75 }) Corner(w, z, Path.Combine(folder, $"corner-{z * 100:0}{t}.png")); x.ClearValue(key); }
            if (launcher)
            {
            await To(w, Starts("Often used")); var used = w.Apps.In(Launcher.Often); Pointer(CardOf(w, $"Remove {used[1].Name} from Often used"), true); await Shot("often" + t); Pointer(CardOf(w, $"Remove {used[1].Name} from Often used"), false); await Press(w, $"Remove {used[1].Name} from Often used"); await Shot("often-removed" + t);
            await Press(w, "Settings"); await Press(w, "What shows"); await Shot("shows-empty" + t); await Press(w, "Show Games"); foreach (var e in used.Skip(2).Where(e => e.Own == null).Take(2)) w.Apps.Hide(e); foreach (var e in w.Apps.In("Code").Take(3)) w.Apps.Pin(e, true); await Shot("shows" + t); All(w).OfType<ScrollViewer>().First(v => v.ScrollableHeight > 0 && All(v).OfType<ButtonBase>().Any(b => AutomationProperties.GetName(b) == "Show Games")).ScrollToBottom(); await Shot("shows-end" + t); await Press(w, "Hide an app"); await Shot("choose" + t); await Press(w, "Cancel"); await To(w, Starts("All apps")); await Shot("home-hidden" + t);
            s.Settings.Hidden.Clear(); s.Settings.HiddenGroups.Clear(); w.Apps.OftenAgain(); await Until("the message is gone", () => !All(w).OfType<Button>().Any(b => b.IsVisible && AutomationProperties.GetName(b) == "Undo"));
            }
            if (which == "menu")
            {
            foreach (var e in w.Apps.In("Code").Take(3)) w.Apps.Pin(e, true); await Until("the list", () => w.Apps.Ready); foreach (var e in w.Apps.In(Launcher.Everything).Where(e => e.Own == null).Take(5)) if (w.Apps.PinnedApps.Count(p => p.Own == null) < 5) w.Apps.Pin(e, true); var menu = new LauncherMenu(s, w.Apps, null); async Task Seen(string name) { await Task.Delay(400); Scene(menu, Path.Combine(folder, $"{name}{t}.png")); } menu.Open(); await Seen("menu"); foreach (var i in new[] { 0, 1 }) { var p = All(menu).OfType<WrapPanel>().Where(x => x.IsVisible).ElementAt(i); var n = p.Children.Count - 1; Hold(p, n); MoveTo(p, MiddleOf(p, n) + new Vector(9, 0)); MoveTo(p, MiddleOf(p, 0) + new Vector(12, 15)); await Seen(i == 0 ? "menu-drag-mine" : "menu-drag-pinned"); LetGo(p, n); await Seen(i == 0 ? "menu-drop-mine" : "menu-drop-pinned"); } { var m = await Right(menu, AutomationProperties.GetName(All(menu).OfType<Button>().Last(b => b.IsVisible && b.Width == 90))); await Task.Delay(300); Save((FrameworkElement)VisualTreeHelper.GetChild(m, 0), Path.Combine(folder, $"menu-right{t}.png"), 2); m.IsOpen = false; } var pins = s.Settings.Pins; s.Settings.Pins = []; s.Settings.Save(); await Seen("menu-empty"); s.Settings.Pins = pins; s.Settings.MenuRecent = true; s.Settings.Save(); await Seen("menu-recent"); s.Settings.MenuRecent = false; s.Settings.Save(); await Press(menu, "List"); await Seen("menu-list"); await Press(menu, All(menu).OfType<Button>().Select(AutomationProperties.GetName).First(n => n.EndsWith(", choose a letter"))); await Seen("menu-letters"); await Press(menu, "Icons"); All(menu).OfType<TextBox>().First().Text = "c"; await Seen("menu-search"); menu.Leave(); menu.End();
            }
            if (store) { var toast = new Toast(s.Apps!.First(a => a.Name == "ClipVault"), () => { }); toast.Show(); await Task.Delay(300); Save(toast, Path.Combine(folder, $"message{t}.png")); toast.Close(); }
        }
        if (settings)
        {
        // The places on the left: each one selected, with the pointer over another one.
        var tabs = All(w).OfType<RadioButton>().Where(r => r.GroupName == "places" && AutomationProperties.GetName(r) is var n && (n is "Store" or "Settings" || n.StartsWith("Updates"))).ToArray(); var over = (DependencyPropertyKey)typeof(UIElement).GetField("IsMouseOverPropertyKey", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).GetValue(null);
        foreach (var dark in new[] { false, true }) for (var i = 0; i < 3; i++)
        {
            Wall(dark); await Press(w, AutomationProperties.GetName(tabs[i])); var other = tabs[i == 0 ? 1 : 0]; other.SetValue(over, true); await Shot($"tab-{i + 1}" + (dark ? "-dark" : "-light")); other.ClearValue(over);
            Is(string.Join(",", tabs.Select(r => ((ISelectionItemProvider)UIElementAutomationPeer.CreatePeerForElement(r).GetPattern(PatternInterface.SelectionItem)).IsSelected)), string.Join(",", tabs.Select((_, j) => j == i)), "what a screen reader hears");
        }
        Wall(false); text.AppendLine("ok the places");
        // The outline shows for the keyboard only.
        var nav = All(w).OfType<RadioButton>().First(n => AutomationProperties.GetName(n) == "Settings"); double Ring() { w.UpdateLayout(); return ((Border)nav.Template.FindName("f", nav)).Opacity; }
        var source = PresentationSource.FromVisual(w)!; Keyboard.Focus(nav); text.AppendLine($"focused {nav.IsKeyboardFocused}"); Is(Ring(), 0d, "no outline after a click");
        w.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Tab) { RoutedEvent = Keyboard.PreviewKeyDownEvent }); if (nav.IsKeyboardFocused) Is(Ring(), 1d, "an outline with the keyboard"); await Shot("keyboard");
        w.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent }); Is(Ring(), 0d, "and gone with the next click"); text.AppendLine("ok the outline is only for the keyboard");
        }
        Wall(false);
        if (launcher)
        {
        w.Width = 740; w.Height = 520; await To(w, Starts("All apps")); await Shot("small-home"); await Details(w, "ClipVault"); await Shot("small-app"); await Press(w, "Store"); await Shot("small-store"); await Press(w, "Settings"); await Shot("small-settings"); w.Width = 1120; w.Height = 760;
        var box = All(w).OfType<TextBox>().First(); box.Text = "c"; await Shot("search"); box.Text = "stack"; await Shot("search-store"); box.Text = "zzz"; await Shot("search-none"); box.Text = "";
        }
        if (ring)
        {
        // While it downloads: the test server sends slowly now.
        w.Width = 1120; w.Height = 760; await Slow(true); await Press(w, "Updates, " + s.Updates.Count + " ready"); await Shot("ring-0"); var clip = s.Apps!.First(a => a.Name == "ClipVault");
        async Task Frames(string name, int n) { for (var i = 1; i <= n; i++) { await Task.Delay(45); await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render); Save(view, Path.Combine(folder, $"{name}-{i}.png")); } }
        async Task Stop() { await Press(w, "Stop ClipVault"); await Until("stopped", () => s.WorkOf(clip) == null); Is(s.StatusOf(clip), Status.UpdateReady, "still an update"); }
        async Task Again(string shot) { await Task.Delay(400); await Press(w, "Update ClipVault"); await Task.Delay(600); await Shot(shot); await Stop(); }
        await Press(w, "Update all"); await Press(w, "Stop ClipVault"); await Frames("ring", 9); Is(s.WorkOf(clip) != null, true, "a double click does not stop it"); await Task.Delay(200); await Shot("updating"); await Stop(); await Frames("ring-back", 7);
        Wall(true); await Again("updating-dark"); Wall(false); await Press(w, "Store"); await Again("updating-store"); await To(w, Starts("All apps")); await Details(w, "ClipVault"); await Again("updating-app"); await Task.Delay(400);
        await Press(w, "Update ClipVault"); await Frames("ring-app", 8); await Until("installed", () => s.WorkOf(clip) == null); await Frames("ring-done", 7); Is(s.StatusOf(clip), Status.UpToDate, "updated"); await Shot("updated"); text.AppendLine("ok the ring"); while (s.Updates.Any(a => s.WorkOf(a) != null)) await Task.Delay(50); await Slow(false); w.Say("Close ClipVault, then try again."); await Shot("message-below");
        text.AppendLine("offline"); await Control("offline"); await s.Refresh(); await Shot("home-offline"); await Press(w, "Updates"); await Shot("updates-offline"); await Press(w, "Store"); await Shot("offline-light"); Wall(true); await Shot("offline-dark"); await Control("online"); await Press(w, "Try again"); while (s.Loading) await Task.Delay(50); Is(s.Offline, false, "back online"); Wall(false); await Shot("back-online");
        }
        text.AppendLine(names.Count == 0 ? "ok every control has a name" : "NO NAME " + string.Join("; ", names)); w.Close();
    }
    static async Task Until(string what, Func<bool> f) { for (var i = 0; i < 200; i++) { if (f()) return; await Task.Delay(50); } throw new Exception("Waited for: " + what); }
    static async Task AccountPages(Application app, Store s, string folder, StringBuilder text)
    {
        async Task Shot(FrameworkElement e, string name) { await Task.Delay(300); await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); Save(e, Path.Combine(folder, name + ".png")); foreach (var c in All(e).OfType<ButtonBase>().Where(c => c.Focusable && c.IsVisible && string.IsNullOrEmpty(AutomationProperties.GetName(c)) && c.Name == "")) throw new Exception($"{name}: a button without a name"); }
        async Task Both(FrameworkElement e, string name) { Wall(false); await Shot(e, name + "-light"); Wall(true); await Shot(e, name + "-dark"); Wall(false); await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); }
        await s.Refresh(); var clip = s.Apps!.First(a => a.Name == "ClipVault"); var me = new Account(); Is(me.SignedIn, false, "nobody at first"); var asked = 0; var w = new MainWindow(s, me, new AiForApps(s, me, new RelayLink())); w.AskSignIn = () => asked++; w.Show(); await Shot(w, "signed-out"); await Press(w, "Sign in"); Is(asked, 1, "sign in"); 

        var who = "nobody"; Browser = null; Action<string> go = url => _ = At("browser", url, who); Browser = _ => { };
        var own = new AskWindow(me, null); own.Show(); await Both(own, "sign-in-store"); await Press(own, "Not now"); Is(await own.Answer, false, "not now");
        var ask = new AskWindow(me, clip); ask.Show(); await Both(ask, "sign-in"); await Press(ask, "Continue with Google"); await Both(ask, "browser"); await Press(ask, "Cancel"); await Until("the button again", () => All(ask).OfType<Button>().Any(b => AutomationProperties.GetName(b) == "Continue with Google")); Is(me.SignedIn, false, "cancelled");
        Browser = go; await Press(ask, "Continue with Google"); await Until("the problem", () => All(ask).OfType<TextBlock>().Any(t => t.Text == "You did not sign in.")); await Both(ask, "sign-in-problem");
        who = "ann"; await Press(ask, "Continue with Google"); await Until("the question", () => All(ask).OfType<Button>().Any(b => AutomationProperties.GetName(b) == "Allow")); await Both(ask, "allow"); await Press(ask, "Allow"); Is(await ask.Answer, true, "allowed"); Is((me.Name, me.Email), ("ann Lee", "ann@example.com"), "who"); text.AppendLine("ok sign in");
        var no = new AskWindow(me, clip); no.Show(); await Press(no, "Don't allow"); Is(await no.Answer, false, "not allowed"); using (var left = new CancellationTokenSource()) { var gone = new AskWindow(me, clip, left.Token); gone.Show(); left.Cancel(); Is(await gone.Answer, false, "the app gave up"); } text.AppendLine("ok answers");

        w.GoAccount(); await Until("the devices", () => me.Devices != null); await Both(w, "account-first"); Is((await me.KeyFor(clip.Id)).StartsWith("ma_"), true, "a key"); await Until("the app in the list", () => me.Apps.Count == 1);
        Device? added = null; me.DeviceAdded += d => added = d; await Task.Delay(500); await At("phone", null, "ann"); await Until("the phone is news", () => added != null); Is(added!.Name, "Pixel 9", "its name"); Is(Math.Abs((added.Seen - DateTime.UtcNow).TotalMinutes) < 5, true, "just now"); var toast = new DeviceToast(added, () => { }); toast.Show(); await Both(toast, "added"); toast.Close();
        await Both(w, "account"); w.Width = 740; w.Height = 520; await Shot(w, "account-small"); w.Width = 1120; w.Height = 760; Is(new Account().Devices, null, "only loaded when asked"); Is(new Account().Email, "ann@example.com", "still signed in after a restart");
        var raw = File.ReadAllText(Path.Combine(Places.Data, "account.dat"), Encoding.GetEncoding(28591)); Is(raw.Contains("ann@") || raw.Contains("ma_"), false, "the file is encrypted"); text.AppendLine("ok account page");

        await Press(w, "Sign out Pixel 9"); await Shot(w, "ask-sign-out"); await Press(w, "Sign out"); await Until("the phone is gone", () => me.Devices!.Count == 1); await Press(w, "Remove ClipVault"); await Shot(w, "ask-remove"); await Press(w, "Remove"); await Until("the app is gone", () => me.Apps.Count == 0);
        who = "bob"; await Press(w, "Delete account"); await Shot(w, "ask-delete"); await Press(w, "Delete"); await Until("another person can't delete it", () => All(w).OfType<TextBlock>().Any(t => t.Text == "That is a different Google account.")); Is(me.SignedIn, true, "still there"); Is(All(w).OfType<Button>().Any(b => AutomationProperties.GetName(b) == "Cancel" && b.IsVisible), false, "the question is closed");
        Browser = _ => { }; await Press(w, "Delete account"); await Press(w, "Delete"); await Press(w, "Cancel"); await Task.Delay(300); Is(me.SignedIn, true, "delete stopped"); Browser = go; who = "ann"; await Press(w, "Delete account"); await Press(w, "Delete"); await Until("deleted", () => !me.SignedIn); await Shot(w, "deleted"); Is(File.Exists(Path.Combine(Places.Data, "account.dat")), false, "nothing stays"); text.AppendLine("ok devices, apps, delete");

        var again = me.SignIn(default); await again; await Press(w, "Account"); await Until("in again", () => me.Devices != null); await Press(w, "Sign out all"); await Press(w, "Sign out all"); await Until("out everywhere", () => !me.SignedIn);
        await me.SignIn(default); await At("phone", null, "ann"); await me.Refresh(); await At("sign-out-others", null, "ann"); await Until("signed out from the phone", () => !me.SignedIn); await me.SignIn(default); w.GoAccount(); await me.SignOut(); Is(me.SignedIn, false, "out"); text.AppendLine("ok signing out"); w.Close(); s.Settings.Save();
    }
    static Task Slow(bool on) => Control(on ? "slow" : "fast");
    static async Task Control(string what) { using var c = new System.Net.Http.HttpClient(); (await c.PostAsync(Environment.GetEnvironmentVariable("MYAPPS_TEST_CONTROL") + "/" + what, null)).EnsureSuccessStatusCode(); }
}
