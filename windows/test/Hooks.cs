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
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace MyApps;

/// <summary>
/// Only in test builds, driven by test/run.py. Windows stay far off the screen and never take the keyboard, and buttons are
/// pressed through the same interface a screen reader uses, so the person at this PC is not disturbed.
/// </summary>
static class Hooks
{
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
                case "do": Drive(async (_, s) => await Do(s, args[3], args[4], text)); break;
                case "tick": Drive(async (_, s) => await Ticks(s, text)); break;
                case "shots": Drive(async (a, s) => await Shots(a, s, args[3], text)); break;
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
        else if (what == "uninstall") await s.Uninstall(a);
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
        Refused("unknown mode", () => Try(mode: "run")); Refused("no signature", () => trust.Check(a, new Release { Code = 1004000, Sha256 = sha }));
        Refused("an extra line", () => Try(textIs: $"myapps-release 1\npackage=a.b\nplatform=windows\nversionCode=1004000\nsha256={sha}\ninstall=self\npath=A/A.exe\nmore=1\n"));
        foreach (var p in new[] { "../A.exe", "../../A/A.exe", "A.exe", "A/B/C.exe", "A/../../B.exe", @"A\..\..\B.exe", "C:/A.exe", "/A.exe", "//server/A.exe", "A/A.bat", "A/A.exe:x.exe", "A/ .exe", "./A.exe", "A/A.exe\n", ".../A.exe", "A./A.exe", "A /A.exe", "" }) Refused("path " + p.Replace("\n", "\\n"), () => Try(p));
        var changed = Try; var good = new Release { Code = 1004000, Sha256 = sha, Signed = "x", Signature = Convert.ToBase64String(key.SignData([1], HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)) }; Refused("changed text", () => trust.Check(a, good));
        a.Releases[0].Signed = "x"; a.Releases[0].Signature = "!!"; Is(trust.Keep([a]).Count, 0, "an app without a good signature is not shown"); text.AppendLine("ok trust");

        foreach (var (s, i) in new[] { Places.ShareLink, "https://ocivm0.tail663633.ts.net:10000/app/com.arafeh.stackfall", "a", new string('m', 60), new string('n', 100), new string('o', 121), new string('p', 150), new string('q', 180), new string('r', 213), "Café ✓" }.Select((s, i) => (s, i)))
        {
            var m = Qr.Encode(s); var n = m.GetLength(0); File.WriteAllText(Path.Combine(folder, $"qr-{i}.txt"), s + "\n" + string.Join("\n", Enumerable.Range(0, n).Select(y => string.Concat(Enumerable.Range(0, n).Select(x => m[y, x] ? '1' : '0')))));
        }
        text.AppendLine("ok codes");
        var v = Settings.Load(); Is((v.AutoUpdate, v.StartWithWindows, v.Tell), (true, true, false), "defaults"); v.Tell = true; v.Told.Add("a 1"); v.Save(); v.Save(); v = Settings.Load(); Is((v.Tell, v.Told.Count), (true, 1), "saved");
        File.WriteAllText(Path.Combine(Places.Data, "settings.json"), "{broken"); Is(Settings.Load().AutoUpdate, true, "a broken file means the defaults"); File.Delete(Path.Combine(Places.Data, "settings.json")); text.AppendLine("ok settings");
    }

    static void Save(FrameworkElement e, string file, double scale = 1)
    {
        e.UpdateLayout(); var b = new RenderTargetBitmap((int)Math.Ceiling(e.ActualWidth * scale), (int)Math.Ceiling(e.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32); b.Render(e);
        var p = new PngBitmapEncoder(); p.Frames.Add(BitmapFrame.Create(b)); using var s = File.Create(file); p.Save(s);
    }
    static IEnumerable<DependencyObject> All(DependencyObject o) { yield return o; for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) foreach (var c in All(VisualTreeHelper.GetChild(o, i))) yield return c; }
    static async Task Press(DependencyObject w, string name)
    {
        var c = All(w).OfType<ButtonBase>().FirstOrDefault(b => AutomationProperties.GetName(b) == name && b.IsVisible && b.IsEnabled) ?? throw new Exception($"No button \"{name}\". There are: " + string.Join(", ", All(w).OfType<ButtonBase>().Select(b => AutomationProperties.GetName(b))));
        if (c is Button) ((IInvokeProvider)UIElementAutomationPeer.CreatePeerForElement(c)).Invoke();
        else { if (c is RadioButton r) r.IsChecked = true; else ((IToggleProvider)UIElementAutomationPeer.CreatePeerForElement(c)).Toggle(); if (c is RadioButton) c.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
        await w.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
    }

    static async Task Shots(Application app, Store s, string folder, StringBuilder text)
    {
        var w = new MainWindow(s); w.Show(); var view = (FrameworkElement)w; var names = new HashSet<string>();
        async Task Shot(string name) { await Task.Delay(350); await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); Save(view, Path.Combine(folder, name + ".png")); foreach (var c in All(w).OfType<Control>().Where(c => c.Focusable && c.IsVisible && c is ButtonBase or TextBox && string.IsNullOrEmpty(AutomationProperties.GetName(c)))) names.Add($"{name}: {c}"); }
        Theme.Use(false); await Slow(true); var loading = s.Refresh(); await Task.Delay(250); await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded); Save(view, Path.Combine(folder, "loading-light.png")); await loading; await Slow(false); await Task.Delay(1200);
        foreach (var dark in new[] { false, true })
        {
            var t = dark ? "-dark" : "-light"; Theme.Use(dark);
            await Shot("apps" + t); await Press(w, "ClipVault"); await Shot("app" + t); await Press(w, "Older versions"); await Shot("app-older" + t); await Press(w, "Uninstall ClipVault"); await Shot("uninstall" + t); await Press(w, "Keep"); await Press(w, "Back to Apps");
            await Press(w, "Stackfall"); await Shot("phone-app" + t); await Press(w, "Back to Apps"); await Press(w, "Scan Stackfall"); await Shot("scan" + t); await Press(w, "Close"); 
            await Press(w, All(w).OfType<RadioButton>().Select(AutomationProperties.GetName).First(n => n.StartsWith("Updates"))); await Shot("updates" + t); await Press(w, "Settings"); await Shot("settings" + t); await Press(w, "Apps");
            var toast = new Toast(s.Apps!.First(a => a.Name == "ClipVault"), () => { }); toast.Show(); await Task.Delay(300); Save(toast, Path.Combine(folder, $"message{t}.png")); toast.Close();
        }
        Theme.Use(false);
        w.Width = 740; w.Height = 520; await Shot("small-apps"); await Press(w, "ClipVault"); await Shot("small-app"); await Press(w, "Settings"); await Shot("small-settings"); w.Width = 1600; w.Height = 900; await Press(w, "Apps"); await Shot("wide-apps"); w.Width = 1120; w.Height = 760;
        var box = All(w).OfType<TextBox>().First(); box.Text = "stack"; await Shot("search"); box.Text = "zzz"; await Shot("search-none"); box.Text = "";
        // While it downloads: the test server sends slowly now.
        await Slow(true); await Press(w, "Updates, " + s.Updates.Count + " ready"); await Press(w, "Update all"); await Task.Delay(900); await Shot("updating"); await Press(w, "Cancel ClipVault"); while (s.Updates.Any(a => s.WorkOf(a) != null)) await Task.Delay(50); await Slow(false); w.Say("Close ClipVault, then try again."); await Shot("message-below");
        text.AppendLine("offline"); await Control("offline"); await s.Refresh(); await Shot("updates-offline"); await Press(w, "Apps"); await Shot("offline-light"); Theme.Use(true); await Shot("offline-dark"); await Control("online"); await Press(w, "Try again"); while (s.Loading) await Task.Delay(50); Is(s.Offline, false, "back online"); Theme.Use(false); await Shot("back-online");
        text.AppendLine(names.Count == 0 ? "ok every control has a name" : "NO NAME " + string.Join("; ", names)); w.Close();
    }
    static Task Slow(bool on) => Control(on ? "slow" : "fast");
    static async Task Control(string what) { using var c = new System.Net.Http.HttpClient(); (await c.PostAsync(Environment.GetEnvironmentVariable("MYAPPS_TEST_CONTROL") + "/" + what, null)).EnsureSuccessStatusCode(); }
}
