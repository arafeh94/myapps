using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace MyApps;

/// <summary>The lists, what is installed, and the work in progress. Used from the window's thread only.</summary>
sealed class Store
{
    static readonly HttpClient web = new(new Address()) { BaseAddress = new Uri(Places.Server), Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 20 * 1024 * 1024 };
    static readonly HttpClient files = new(new Address()) { BaseAddress = new Uri(Places.Server), Timeout = Timeout.InfiniteTimeSpan };
    readonly Trust trust; readonly SemaphoreSlim oneAtATime = new(1);
    readonly Dictionary<string, CancellationTokenSource> jobs = []; readonly Dictionary<string, Work> work = []; Dictionary<string, Installed> installed = [];

    public readonly Settings Settings;
    public List<StoreApp>? Apps { get; private set; }
    public List<StoreApp> PhoneApps { get; private set; } = [];
    public bool Loading { get; private set; }
    public bool Offline { get; private set; }
    /// <summary>The list or what is installed changed: draw the page again.</summary>
    public event Action? Changed;
    /// <summary>Only how far one app's work is changed.</summary>
    public event Action<string>? Progress;
    public event Action<string>? Said;
    /// <summary>True when the store itself should come back without its window after it replaced itself.</summary>
    public Func<bool> Hidden = () => true;
    public static int WindowsBuild => Environment.OSVersion.Version.Build;

    public Store(Trust trust, Settings settings)
    {
        this.trust = trust; Settings = settings;
        try { if (Directory.Exists(Places.Downloads)) Directory.Delete(Places.Downloads, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write(e); }
        FolderApp.Recover(); Remember();
    }

    static string Kept(string platform) => Path.Combine(Places.Data, $"list-{platform}.json");
    /// <summary>The lists of the last time, so the person's own apps are there at once and without a connection. They go through the same checks.</summary>
    void Remember()
    {
        try { if (File.Exists(Kept("windows")) && File.Exists(Kept("android"))) { (Apps, PhoneApps) = Read(File.ReadAllText(Kept("windows")), File.ReadAllText(Kept("android"))); FindInstalled(); } }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SerializationException or FormatException) { Log.Write(e); Apps = null; PhoneApps = []; }
    }
    static void Keep(string windows, string android)
    {
        try { Directory.CreateDirectory(Places.Data); foreach (var (p, t) in new[] { ("windows", windows), ("android", android) }) File.WriteAllText(Kept(p), t); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write(e); }
    }
    (List<StoreApp>, List<StoreApp>) Read(string windows, string android) => (trust.Declared(trust.Keep(Model.Parse(windows, false))), trust.Declared(Model.Parse(android, true).Where(a => !a.IsStore).ToList()));

    public bool Busy => jobs.Count > 0;
    public Installed? InstalledOf(StoreApp a) => installed.TryGetValue(a.Id, out var i) ? i : null;
    public Status StatusOf(StoreApp a) => Model.StatusOf(a, InstalledOf(a), WindowsBuild);
    public Work? WorkOf(StoreApp a) => work.TryGetValue(a.Id, out var w) ? w : null;
    public List<StoreApp> Updates => (Apps ?? []).Where(a => StatusOf(a) == Status.UpdateReady).ToList();

    public static Task<byte[]> Picture(string path) => web.GetByteArrayAsync(Local(path));
    /// <summary>The server may only send us to itself.</summary>
    static string Local(string path) => path.StartsWith("/files/", StringComparison.Ordinal) ? path : throw new HttpRequestException("Not a file of the store");

    public async Task<bool> Refresh()
    {
        if (Loading) return !Offline;
        Loading = true; if (Offline || Apps == null) Changed?.Invoke();
        try
        {
            var windows = web.GetStringAsync("/api/apps?platform=windows"); var phone = web.GetStringAsync("/api/apps?platform=android");
            await Task.WhenAll(windows, phone);
            (Apps, PhoneApps) = await Task.Run(() => { var l = Read(windows.Result, phone.Result); Keep(windows.Result, phone.Result); return l; });
            Offline = false; Settings.CheckedAt = DateTime.UtcNow; Settings.Save(); return true;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or SerializationException or FormatException) { Log.Write(e); Offline = true; return false; }
        finally { Loading = false; ReadInstalled(); }
    }

    public void ReadInstalled()
    {
        FindInstalled(); Changed?.Invoke();
    }
    void FindInstalled() => installed = (Apps ?? []).Select(a => (a.Id, Found: Installing.Read(a))).Where(x => x.Found != null).ToDictionary(x => x.Id, x => x.Found!);

    void Set(StoreApp a, Work? w)
    {
        var restructure = w == null || !work.ContainsKey(a.Id);
        if (w == null) work.Remove(a.Id); else work[a.Id] = w;
        if (restructure) Changed?.Invoke(); else Progress?.Invoke(a.Id);
    }

    /// <summary>Gives what went wrong, which is also said in the window. Null: it is there, or somebody stopped it.</summary>
    public async Task<string?> Install(StoreApp a)
    {
        if (jobs.ContainsKey(a.Id) || a.OwnPage) return null;
        var stop = jobs[a.Id] = new CancellationTokenSource(); string? problem = null;
        try
        {
            Set(a, new Work(Stage.Waiting));
            await oneAtATime.WaitAsync(stop.Token);
            try
            {
                var file = await Download(a, stop.Token);
                Set(a, new Work(Stage.Installing));
                var arguments = a.IsStore && Hidden() ? "--background" : null;
                try { await Task.Run(() => Installing.Install(a, file, arguments)); }
                finally { try { Directory.Delete(Path.GetDirectoryName(file)!, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write(e); } }
            }
            finally { oneAtATime.Release(); }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Problem e) { Log.Write(e.Message); problem = e.Message; }
        catch (HttpRequestException e) { Log.Write(e); problem = "The download stopped. Check your connection, then try again."; }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or OperationCanceledException) { Log.Write(e); problem = $"{a.Name} was not installed. Try again."; }
        finally { jobs.Remove(a.Id); stop.Dispose(); work.Remove(a.Id); ReadInstalled(); }
        if (problem != null) Said?.Invoke(problem); return problem;
    }

    /// <summary>The store itself goes last, because it closes to replace itself.</summary>
    public Task InstallAll(IEnumerable<StoreApp> apps) => Task.WhenAll(apps.OrderBy(a => a.IsStore).ToList().Select(Install));
    public void Cancel(StoreApp a) { if (jobs.TryGetValue(a.Id, out var c)) c.Cancel(); }

    async Task<string> Download(StoreApp a, CancellationToken stop)
    {
        var r = a.Latest; Directory.CreateDirectory(Places.Downloads);
        var folder = Path.Combine(Places.Downloads, Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, r.Proof!.Mode switch { InstallMode.Folder => "app.zip", InstallMode.Setup => "Setup.exe", InstallMode.Msi => "Setup.msi", InstallMode.Package => "app.msix", _ => Path.GetFileName(r.Proof.Path) }); var good = false;
        try
        {
            Set(a, new Work(Stage.Downloading));
            using var answer = await files.GetAsync(Local(r.File), HttpCompletionOption.ResponseHeadersRead, stop); answer.EnsureSuccessStatusCode();
            using var sha = SHA256.Create();
            using (var input = await answer.Content.ReadAsStreamAsync()) using (var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
            using (stop.Register(() => answer.Dispose())) // .NET Framework does not stop a read by itself
            {
                var part = new byte[81920]; long done = 0; var shown = 0;
                while (true)
                {
                    var read = input.ReadAsync(part, 0, part.Length, stop);
                    if (await Task.WhenAny(read, Task.Delay(30000, stop)) != read) { stop.ThrowIfCancellationRequested(); throw new HttpRequestException("The server stopped sending"); }
                    int n; try { n = await read; } catch (Exception e) when (e is IOException or ObjectDisposedException) { stop.ThrowIfCancellationRequested(); throw new HttpRequestException("The connection was lost", e); }
                    if (n == 0) break;
                    if ((done += n) > r.Size) throw new Problem("The download was damaged. Try again.");
                    await output.WriteAsync(part, 0, n, stop); sha.TransformBlock(part, 0, n, null, 0);
                    var percent = (int)(done * 100 / Math.Max(1, r.Size)); if (percent != shown) Set(a, new Work(Stage.Downloading, shown = percent));
                }
                sha.TransformFinalBlock([], 0, 0);
            }
            if (BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant() != r.Sha256) throw new Problem("The download was damaged. Try again.");
            stop.ThrowIfCancellationRequested(); good = true; return file;
        }
        finally { if (!good) try { Directory.Delete(folder, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write(e); } }
    }

    public async Task Uninstall(StoreApp a)
    {
        if (jobs.ContainsKey(a.Id) || a.IsPackage) return;
        string? problem = null;
        try { await Task.Run(() => Installing.Uninstall(a)); }
        catch (Problem e) { problem = e.Message; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write(e); problem = $"{a.Name} could not be removed. Close it, then try again."; }
        ReadInstalled(); if (problem != null) Said?.Invoke(problem);
    }

    public void Open(StoreApp a)
    {
        try { Installing.Open(a.Latest.Proof!); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException) { Log.Write(e); Said?.Invoke($"{a.Name} did not open."); ReadInstalled(); }
    }

    /// <summary>For an app that comes from its own page.</summary>
    public void Get(StoreApp a)
    {
        try { PackageApp.Get(a.Latest.Proof!); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException) { Log.Write(e); Said?.Invoke("The page did not open."); }
    }

    DateTime lastTry; readonly HashSet<string> tried = [];
    public static string Mark(StoreApp a) => $"{a.Id} {a.Latest.Code}";

    /// <summary>Called every minute: looks once a day, and updates while nobody is at the PC.</summary>
    public async Task Tick(TimeSpan idle)
    {
        var age = DateTime.UtcNow - Settings.CheckedAt;
        if (Apps == null || Offline || age > TimeSpan.FromDays(1) || age < TimeSpan.Zero)
        {
            if (DateTime.UtcNow - lastTry < TimeSpan.FromMinutes(10)) return;
            lastTry = DateTime.UtcNow; if (!await Refresh()) return;
        }
        if (!Settings.AutoUpdate || idle < TimeSpan.FromMinutes(5) || jobs.Count > 0) return;
        // Not an app whose window is open, nor a package that runs, and one try for each version: a second would most likely fail the same way.
        var now = Updates.Where(a => !tried.Contains(Mark(a)) && a.Latest.Proof!.MayRunAlone && PackageApp.Ready(a.Latest.Proof) && (a.IsStore || !Installing.InUse(a.Latest.Proof))).ToList();
        foreach (var a in now) tried.Add(Mark(a));
        await InstallAll(now);
    }
}
