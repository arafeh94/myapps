using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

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
/// An app in a Windows package (MSIX) that comes from its own page and updates itself. The store lists it, sees and opens it, and knows it
/// when it signs in, however it was installed. It never installs, updates or removes it.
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

    /// <summary>The version this person has. Windows doesn't tell its size.</summary>
    public static Installed? Read(string family)
    {
        var v = Versions(family).DefaultIfEmpty(new Version(0, 0)).Max(); return v.Major + v.Minor == 0 ? null : new Installed(Model.CodeOf(v.Major, v.Minor, Math.Max(0, v.Build)), Model.NameOf(v.Major, v.Minor, Math.Max(0, v.Build)), 0);
    }
    static List<Version> Versions(string family)
    {
#if TEST
        if (Pretend(x => x[1] == family) is { } p) return [new Version(p[3])];
#endif
        int count = 0, length = 0; if (GetPackagesByPackageFamily(family, ref count, null, ref length, IntPtr.Zero) != TooSmall || count == 0) return [];
        var text = Marshal.AllocHGlobal(length * 2);
        try
        {
            var names = new IntPtr[count]; if (GetPackagesByPackageFamily(family, ref count, names, ref length, text) != 0) return []; // one came or went in between: seen the next time
            return names.Take(count).Select(n => Marshal.PtrToStringUni(n)!.Split('_')).Where(n => n.Length == 5).Select(n => Version.TryParse(n[1], out var v) ? v : new Version(0, 0)).ToList(); // Crew_1.0.360.0_x64__mapw9x6gtp3hc
        }
        finally { Marshal.FreeHGlobal(text); }
    }

    public static void Open(SignedRelease r) => Show($@"shell:AppsFolder\{r.Family}!{r.App}");
    /// <summary>The page to get it from. It is signed, so the server can't send anyone elsewhere.</summary>
    public static void Get(SignedRelease r) => Show(r.Get);
    static void Show(string what)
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
