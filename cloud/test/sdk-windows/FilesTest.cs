using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MyAppsSdk;

/// <summary>Files, with the real server and the stand-in for My Apps that apps use too. Run by run.py: folder, server, control, stand-in.</summary>
static class FilesTest
{
    static string root, server, control, standIn; static int passed; static readonly List<Exception> problems = new List<Exception>();
    static string Control(string path) { using (var w = new WebClient { Encoding = Encoding.UTF8 }) return w.DownloadString(control + path); }
    static void Check(string what, bool ok) { if (!ok) throw new Exception("FAILED: " + what); passed++; Console.WriteLine("ok " + what); }
    static string Code(Task t) { try { if (!t.Wait(120000)) return "hangs"; return "none"; } catch (AggregateException e) { var c = e.InnerException as CloudException; return c == null ? e.InnerException.GetType().Name : c.Code; } }
    static T Get<T>(Task<T> t) { if (!t.Wait(120000)) throw new Exception("it hangs"); return t.Result; }
    static string Make(string name, int size) { var p = Path.Combine(root, name); var b = new byte[size]; new Random(size).NextBytes(b); File.WriteAllBytes(p, b); return p; }
    static bool Same(string a, string b) { return File.ReadAllBytes(a).SequenceEqual(File.ReadAllBytes(b)); }
    static Cloud Pc(string who, string machine, bool signIn = true)
    {
        var c = new Cloud(new CloudOptions { Package = "com.arafeh.downloader", Folder = Path.Combine(root, who + "-" + machine), Server = server, MyApps = standIn, MyAppsPipe = "MyApps.stand-in", Log = e => { lock (problems) problems.Add(e); } }); if (!signIn) return c;
        using (var p = Process.Start(new ProcessStartInfo(standIn, who + " " + machine + " com.arafeh.downloader " + control) { UseShellExecute = false, CreateNoWindow = true }))
            try { if (!c.SignIn().Wait(20000)) throw new Exception("signing in hangs"); } finally { p.Kill(); p.WaitForExit(); }
        c.Start(); return c;
    }

    static int Main(string[] a)
    {
        root = a[0]; server = a[1]; control = a[2]; standIn = a[3]; ServicePointManager.DefaultConnectionLimit = 20;
        try { Run(); Console.WriteLine(passed + " checks pass"); return 0; } catch (Exception e) { Console.WriteLine(e); return 1; }
    }
    static void Run()
    {
        const int MB = 1024 * 1024; var none = CancellationToken.None; var a = Pc("ann", "pc"); var b = Pc("ann", "laptop"); Check("signed in through the stand-in", a.Email == "ann@example.com");
        var from = Make("a.mp4", 30 * MB + 5); var id = Cloud.NewFileId(); var broke = 0; long most = 0;
        var f = Get(a.Upload(id, from, "video/mp4", 2, (n, all) => { most = n; if (n > (broke + 1) * 9L * MB && broke < 2) { broke++; Control("/break"); } }));
        Check("a file goes up, though the line broke twice", f.Id == id && f.Done && f.Size == 30 * MB + 5 && f.Type == "video/mp4" && broke == 2 && most == f.Size && f.Removed.Count == 0); Check("and says when it goes", Math.Abs((f.Until - DateTime.UtcNow).TotalDays - 2) < 0.01);
        var to = Path.Combine(root, "b.mp4"); File.WriteAllText(to, "old"); broke = 0; Check("it comes down on another PC, though the line broke", Code(b.Download(id, to, (n, all) => { if (n > 9 * MB && broke == 0) { broke++; Control("/break"); } })) == "none" && Same(from, to) && broke == 1); Check("and leaves no part behind", !File.Exists(to + "." + id + ".part"));
        var s = Get(b.GetSpace()); Check("the space is told", s.Used == f.Size && s.Limit == 10240L * MB && s.Biggest == 4096L * MB && s.Files.Single().Id == id);

        var stop = new CancellationTokenSource(); var id2 = Cloud.NewFileId(); Check("sending can be stopped", Code(a.Upload(id2, from, "video/mp4", 7, (n, all) => { if (n > 9 * MB) stop.Cancel(); }, stop.Token)) == "TaskCanceledException");
        long first = -1; var up = a.Upload(id2, from, "video/mp4", 7, (n, all) => { if (first < 0) first = n; }); Check("the same one twice at once is refused", Code(a.Upload(id2, from, "video/mp4")) == "going"); Check("and goes on where it was", Code(up) == "none" && first >= 8 * MB);
        stop = new CancellationTokenSource(); to = Path.Combine(root, "c.mp4"); Check("getting can be stopped", Code(a.Download(id2, to, (n, all) => { if (n > MB) stop.Cancel(); }, stop.Token)) == "TaskCanceledException" && !File.Exists(to));
        var had = new FileInfo(to + "." + id2 + ".part").Length; first = -1; Check("and goes on too", had > 0 && Code(a.Download(id2, to, (n, all) => { if (first < 0) first = n; })) == "none" && first == had && Same(from, to));

        var small = Make("d.mp4", 100000); Check("another file with the same id is refused", Code(a.Upload(id, small, "video/mp4", 2)) == "id-used"); var other = Pc("bob", "pc"); Check("somebody else gets nothing", Code(other.Download(id, Path.Combine(root, "e"))) == "gone" && Get(other.GetSpace()).Files.Count == 0);
        Check("no such file here", Code(a.Upload(Cloud.NewFileId(), Path.Combine(root, "nothing"), "video/mp4")) == "disk"); Check("nowhere to write", Code(a.Download(id, Path.Combine(root, "no", "such", "x"))) == "disk");
        Control("/files-small?megabytes=1"); Check("too big is said before anything is sent", Code(other.Upload(Cloud.NewFileId(), Make("f.mp4", 2 * MB), "video/mp4")) == "file-too-big"); var id3 = Cloud.NewFileId(); Get(other.Upload(id3, small, "video/mp4"));
        Check("the oldest makes room, and the app is told", Get(other.Upload(Cloud.NewFileId(), Make("g.mp4", 1000000), "video/mp4")).Removed.SequenceEqual(new[] { id3 })); Control("/files-small?megabytes=10240");
        Control("/files-people?list=bob@example.com"); var state = a.Status; Check("an account that isn't chosen is told so, and nothing else changes", Code(a.Upload(Cloud.NewFileId(), small, "video/mp4")) == "no-files" && Code(a.Download(id2, to + "1")) == "no-files" && Code(a.GetSpace()) == "no-files" && a.IsSignedIn && a.Status == state && Get(other.GetSpace()).Limit > 0);
        Control("/files-people?list=*"); Check("and gets in again", Get(a.GetSpace()).Limit > 0);
        Check("deleting", Code(a.DeleteFile(id)) == "none" && Code(a.DeleteFile(id)) == "none" && Code(b.Download(id, to)) == "gone"); Control("/files-end?who=ann"); Check("one that ended is gone", Code(a.Download(id2, to + "2")) == "gone" && Get(a.GetSpace()).Used == 0);

        var id4 = Cloud.NewFileId(); var late = a.Upload(id4, from, "video/mp4", 7, (n, all) => { if (n > MB) Control("/down"); }); Check("without a line it gives up in the end", Code(late) == "offline"); Control("/up"); Check("and goes on later", Code(a.Upload(id4, from, "video/mp4")) == "none");
        using (var nobody = Pc("eve", "pc", false)) Check("nothing without an account", Code(nobody.Upload(Cloud.NewFileId(), small, "video/mp4")) == "signed-out" && Code(nobody.GetSpace()) == "signed-out"); Control("/sign-out-all?who=ann"); Check("signed out everywhere", Code(a.GetSpace()) == "signed-out");
        foreach (var bad in new[] { "x", null, id.ToUpperInvariant() + "0" }) try { a.Download(bad, to); Check("a wrong id", false); } catch (ArgumentException) { }
        foreach (var c in new[] { a, b, other }) c.Dispose(); Check("no surprises in the server", Control("/errors") == "none"); var odd = problems.Where(e => !(e is CloudException)).ToList(); foreach (var e in odd) Console.WriteLine(e); Check("no surprises in the SDK", odd.Count == 0);
    }
}
