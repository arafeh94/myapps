using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;

namespace MyApps;

/// <summary>The program that asks for a key. For one that runs from a Windows package also which package, as Windows itself says.</summary>
sealed class Caller(string program, string? family = null, string? folder = null)
{
    public readonly string Program = program; public readonly string? Family = family, Folder = folder;

    public static Caller Of(SafeHandle process, string program)
    {
#if TEST
        if (PackageApp.Pretend(x => x[0] == program) is { } p) return new Caller(program, p[1], p[2]);
#endif
        return PackageApp.NameOf(process, GetPackageFamilyName) is not { } family || PackageApp.NameOf(process, GetPackageFullName) is not { } full ? new Caller(program) : new Caller(program, family, PackageApp.FolderOf(full));
    }

    /// <summary>
    /// Only the store's own copy of an app is that app. A packaged app gets a new folder with every version, so there it is the program the
    /// release names, in the folder of a package of the family it names. The family alone is not enough: Windows also gives it to programs
    /// of others that the app starts, such as WebView2.
    /// </summary>
    public bool Is(SignedRelease r) => r.Mode == InstallMode.Package
        ? Family == r.Family && Folder != null && Places.Same(Path.Combine(Folder, r.Path), Program)
        : Places.Same(r.Path, Program);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetPackageFamilyName(SafeHandle process, ref int length, StringBuilder? name);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetPackageFullName(SafeHandle process, ref int length, StringBuilder? name);
}

/// <summary>
/// An app in a Windows package (MSIX). The store lists it, sees and opens it, and knows it when it signs in, however it was installed. With a package in
/// the release the store installs it and updates the copies it installed; a copy from the app's own page is left to that page. Without one it only
/// opens that page. Windows removes it.
/// </summary>
static class PackageApp
{
    const int TooSmall = 122;
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetPackagePathByFullName(string name, ref int length, StringBuilder? path);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetPackagesByPackageFamily(string family, ref int count, [Out] IntPtr[]? names, ref int length, IntPtr text);

    public delegate int Ask(SafeHandle process, ref int length, StringBuilder? name);
    /// <summary>Null when the process is not from a package.</summary>
    public static string? NameOf(SafeHandle process, Ask ask) { var n = 0; if (ask(process, ref n, null) != TooSmall) return null; var name = new StringBuilder(n); return ask(process, ref n, name) == 0 ? name.ToString() : null; }
    public static string? FolderOf(string full) { var n = 0; if (GetPackagePathByFullName(full, ref n, null) != TooSmall) return null; var path = new StringBuilder(n); return GetPackagePathByFullName(full, ref n, path) == 0 ? path.ToString() : null; }

    /// <summary>
    /// The version this person has. Windows doesn't tell its size. A package has four numbers and a new one can differ only in the last, so for one
    /// that the store installs the full versions are compared, and the code says only whether it is as new as the store's.
    /// </summary>
    public static Installed? Read(StoreApp a)
    {
        var p = a.Latest.Proof!; var v = Newest(p.Family); if (v.Major + v.Minor == 0) return null;
        if (p.Version != null) return new Installed(v >= p.Version ? a.Latest.Code : a.Latest.Code - 1, v.ToString(), 0, IsOurs(p.Family, v));
        return new Installed(Model.CodeOf(v.Major, v.Minor, Math.Max(0, v.Build)), Model.NameOf(v.Major, v.Minor, Math.Max(0, v.Build)), 0);
    }
    public static bool Has(string family) => Versions(family).Count > 0;
    static Version Newest(string family) => Versions(family).DefaultIfEmpty(new Version(0, 0)).Max();
    static List<Version> Versions(string family) => Packages(family).Select(n => n.Split('_')).Where(n => n.Length == 5).Select(n => Version.TryParse(n[1], out var v) ? v : new Version(0, 0)).ToList(); // Crew_1.0.360.0_x64__mapw9x6gtp3hc
    static List<string> Packages(string family)
    {
#if TEST
        if (Pretend(x => x[1] == family) is { } p) return [$"{family.Split('_')[0]}_{p[3]}_x64__{family.Split('_')[1]}"];
#endif
        int count = 0, length = 0; if (GetPackagesByPackageFamily(family, ref count, null, ref length, IntPtr.Zero) != TooSmall || count == 0) return [];
        var text = Marshal.AllocHGlobal(length * 2);
        try
        {
            var names = new IntPtr[count]; if (GetPackagesByPackageFamily(family, ref count, names, ref length, text) != 0) return []; // one came or went in between: seen the next time
            return names.Take(count).Select(n => Marshal.PtrToStringUni(n)!).ToList();
        }
        finally { Marshal.FreeHGlobal(text); }
    }

    public static List<Process> Running(SignedRelease r)
    {
#if TEST
        return Pretend(x => x[1] == r.Family) is { } p ? Installing.Running(Path.Combine(p[2], r.Path)) : [];
#else
        return Packages(r.Family).Select(FolderOf).Where(f => f != null).SelectMany(f => Installing.Running(Path.Combine(f!, r.Path))).ToList();
#endif
    }

    // Which copies the store installed: "family version" in packages.txt. A copy from the app's own page replaces ours under the same name, and then its version is another one.
    static string Ours => Path.Combine(Places.Data, "packages.txt");
    static bool IsOurs(string family, Version v) { try { return File.Exists(Ours) && File.ReadAllLines(Ours).Contains($"{family} {v}"); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write(e); return false; } }
    static void Note(string family, Version v)
    {
        var all = File.Exists(Ours) ? File.ReadAllLines(Ours).Where(l => !l.StartsWith(family + " ", StringComparison.Ordinal)).ToList() : []; all.Add($"{family} {v}"); Directory.CreateDirectory(Places.Data); File.WriteAllLines(Ours, all);
    }

    /// <summary>True when nothing would be asked: what it needs is here and its certificate is trusted.</summary>
    public static bool Ready(SignedRelease r) => r.Mode != InstallMode.Package || r.Needs.All(WindowsPart.IsHere) && Trusted(r);

    /// <summary>
    /// Windows installs a package only when it trusts the certificate that signed it, for the whole PC, so the first time it asks for an administrator.
    /// The certificate and the list of what else the app needs are in the signed text, so the server can't choose them.
    /// </summary>
    public static void Install(StoreApp a, string download)
    {
        var r = a.Latest.Proof!; using var hold = Held(download); using (var sha = SHA256.Create()) if (BitConverter.ToString(sha.ComputeHash(hold)).Replace("-", "").ToLowerInvariant() != a.Latest.Sha256) throw new Problem("The download was damaged. Try again.");
        var folder = Path.GetDirectoryName(download)!; var parts = new List<(string File, string Arguments)>(); var asked = new List<string>();
        foreach (var n in r.Needs) if (!WindowsPart.IsHere(n)) if (WindowsPart.Fetch(n, Path.Combine(folder, "needs-" + n)) is { } part) { parts.Add(part); asked.Add(n); } else WindowsPart.Add(a, n);
        if (parts.Count > 0 || !Trusted(r)) Trust(a, r, Path.Combine(folder, "app.cer"), parts);
        foreach (var n in asked) { try { Directory.Delete(Path.Combine(folder, "needs-" + n), true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write(e); } if (!WindowsPart.IsHere(n)) throw new Problem($"{a.Name} was not installed. It needs {WindowsPart.NameOf(n)} from Microsoft, and Windows could not add it."); }
        if (EventWaitHandle.TryOpenExisting(Busy(a), out var busy)) { busy.Dispose(); throw new Problem($"{a.Name} is still working. Update it when that is done."); }
        var ran = Installing.Close(a, Running(r)); Put(r, download); var now = Newest(r.Family); if (now < r.Version) throw new Problem($"{a.Name} was not installed. Try again.");
        Note(r.Family, now); if (ran) Open(r);
    }
    /// <summary>An app that would lose work when it is closed keeps this event for that long.</summary>
    static string Busy(StoreApp a) => $@"Local\MyApps.Busy.{a.Id}";
    /// <summary>While it is open like this nobody can change the file between the check and its use.</summary>
    static FileStream Held(string file) => new(file, FileMode.Open, FileAccess.Read, FileShare.Read);

    static bool Trusted(SignedRelease r)
    {
#if TEST
        return File.Exists(Path.Combine(Environment.GetEnvironmentVariable("MYAPPS_TEST_ROOT")!, "trusted"));
#else
        using var c = new X509Certificate2(r.Cert!); using var people = new X509Store(StoreName.TrustedPeople, StoreLocation.LocalMachine); people.Open(OpenFlags.ReadOnly); return people.Certificates.Find(X509FindType.FindByThumbprint, c.Thumbprint, false).Count > 0;
#endif
    }
    /// <summary>Everything that needs an administrator, with one question: Microsoft's installers and the certificate.</summary>
    static void Trust(StoreApp a, SignedRelease r, string file, List<(string File, string Arguments)> parts)
    {
        var holds = parts.Select(p => Held(p.File)).ToList();
        File.WriteAllBytes(file, r.Cert!); using var hold = Held(file); var same = new byte[hold.Length]; if (hold.Read(same, 0, same.Length) != r.Cert!.Length || !same.SequenceEqual(r.Cert)) throw new Problem($"{a.Name} was not installed. Try again.");
        var certutil = Path.Combine(Environment.SystemDirectory, "certutil.exe"); var add = $"-f -addstore TrustedPeople \"{file}\"";
        try
        {
            if (parts.Count == 0) WindowsPart.Run(certutil, add, true);
            else WindowsPart.Run(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/d /s /c \"{string.Concat(parts.Select(p => $"\"{p.File}\" {p.Arguments} & "))}\"{certutil}\" {add}\"", true);
        }
        catch (Win32Exception e) { Log.Write(e); throw new Problem($"{a.Name} was not installed. Windows asks for permission the first time."); } // "No" to Windows' question
        finally { holds.ForEach(h => h.Dispose()); }
        if (!Trusted(r)) throw new Problem($"{a.Name} was not installed. Windows does not trust it yet.");
    }
    /// <summary>Windows closes what is left of the app (by itself it would wait half a minute for it), puts the new version in place and keeps the person's data.</summary>
    static void Put(SignedRelease r, string file)
    {
#if TEST
        var list = Path.Combine(Environment.GetEnvironmentVariable("MYAPPS_TEST_ROOT")!, "packaged.txt"); Show("put " + r.Version); File.WriteAllLines(list, File.Exists(list) ? File.ReadAllLines(list).Select(l => l.Substring(0, l.LastIndexOf('|') + 1) + r.Version) : [$"none|{r.Family}|none|{r.Version}"]); foreach (var p in Running(r)) { p.Kill(); p.WaitForExit(5000); p.Dispose(); }
#else
        var line = $"$ProgressPreference='SilentlyContinue'; try {{ Add-AppxPackage -Path '{file.Replace("'", "''")}' -ForceApplicationShutdown -ErrorAction Stop }} catch {{ [Console]::Error.WriteLine($_.Exception.Message); exit 1 }}";
        using var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"), "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(line))) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true })!;
        var said = p.StandardError.ReadToEndAsync(); if (!p.WaitForExit(10 * 60 * 1000)) { p.Kill(); Log.Write("Windows did not finish installing " + r.Family); } else if (p.ExitCode != 0) Log.Write(said.Result.Trim());
#endif
    }

    public static void Open(SignedRelease r) => Show($@"shell:AppsFolder\{r.Family}!{r.App}");
    /// <summary>The page to get it from. It is signed, so the server can't send anyone elsewhere.</summary>
    public static void Get(SignedRelease r) => Show(r.Get);
    internal static void Show(string what)
    {
#if TEST
        File.AppendAllText(Path.Combine(Environment.GetEnvironmentVariable("MYAPPS_TEST_ROOT")!, "shown.txt"), what + "\n");
#else
        using (Process.Start(new ProcessStartInfo(what) { UseShellExecute = true })) { }
#endif
    }

#if TEST
    /// <summary>Packages can't be made here without admin rights, so packaged.txt says which programs count as one: program|family|folder|version.</summary>
    public static string[]? Pretend(Func<string[], bool> which) { var f = Path.Combine(Environment.GetEnvironmentVariable("MYAPPS_TEST_ROOT")!, "packaged.txt"); return File.Exists(f) ? File.ReadAllLines(f).Select(l => l.Split('|')).FirstOrDefault(which) : null; }
#endif
}
