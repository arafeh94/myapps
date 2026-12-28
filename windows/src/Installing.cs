using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace MyApps;

/// <summary>Puts apps on this PC and takes them off. Everything is per user, so nothing here needs admin rights.</summary>
static class Installing
{
    public static Installed? Read(string exe)
    {
        try
        {
            if (!File.Exists(exe)) return null;
            var v = FileVersionInfo.GetVersionInfo(exe);
            return new Installed(Model.CodeOf(v.FileMajorPart, v.FileMinorPart, v.FileBuildPart), Model.NameOf(v.FileMajorPart, v.FileMinorPart, v.FileBuildPart), new FileInfo(exe).Length);
        }
        catch (IOException) { return null; }
    }

    public static List<Process> Running(string exe) => Those(Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)), f => Places.Same(f, exe));
    /// <summary>Every program inside the folder: many apps start helpers of their own.</summary>
    public static List<Process> RunningIn(string folder) => Those(Process.GetProcesses(), f => f.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase));
    static List<Process> Those(Process[] all, Func<string, bool> wanted)
    {
        var found = new List<Process>();
        foreach (var p in all) if (Native.ProgramOf(p.Id) is { } f && wanted(f)) found.Add(p); else p.Dispose();
        return found;
    }
    public static bool Any(List<Process> l) { l.ForEach(p => p.Dispose()); return l.Count > 0; }
    static List<Process> RunningOf(SignedRelease p) => p.Mode == InstallMode.Folder ? RunningIn(Path.GetDirectoryName(p.Path)!) : Running(p.Path);

    public static Installed? Read(StoreApp a) => a.Latest.Proof! switch { { Mode: InstallMode.Folder } p => FolderApp.Read(p.Path), { HasInstaller: true } => SetupApp.Read(a), { Mode: InstallMode.Package } => PackageApp.Read(a), var p => Read(p.Path) };

    /// <summary>A package counts as soon as it runs: Windows ends all of it to update it, and it may be at work without a window.</summary>
    public static bool InUse(SignedRelease a) { if (a.Mode == InstallMode.Package) return Any(PackageApp.Running(a)); var l = RunningOf(a); try { return l.Any(p => p.MainWindowHandle != IntPtr.Zero); } finally { l.ForEach(p => p.Dispose()); } }

    /// <summary>Asks the app to close. One that keeps its window open may be asking to save something, so it is left alone.</summary>
    public static bool Close(StoreApp a, List<Process> all)
    {
        try
        {
            foreach (var p in all) if (p.MainWindowHandle != IntPtr.Zero) p.CloseMainWindow();
            var until = DateTime.UtcNow.AddSeconds(10);
            foreach (var p in all)
            {
                bool Window() { p.Refresh(); return !p.HasExited && p.MainWindowHandle != IntPtr.Zero; }
                while (Window() && DateTime.UtcNow < until) Thread.Sleep(100);
                if (Window()) throw new Problem($"Close {a.Name}, then try again.");
                if (p.WaitForExit(1500)) continue;
                p.Kill(); if (!p.WaitForExit(5000)) throw new Problem($"{a.Name} is still running. Close it, then try again.");
            }
            return all.Count > 0;
        }
        catch (InvalidOperationException) { return true; } // it ended by itself in between
        catch (System.ComponentModel.Win32Exception) { throw new Problem($"Close {a.Name}, then try again."); }
        finally { all.ForEach(p => p.Dispose()); }
    }

    public static void Install(StoreApp a, string download, string? arguments)
    {
        var proof = a.Latest.Proof!;
        switch (proof.Mode)
        {
            case InstallMode.Self: RunItself(a, download, proof.Path, arguments); break;
            case InstallMode.Copy: CopyInPlace(a, download, proof.Path); break;
            case InstallMode.Folder: FolderApp.Install(a, download, proof.Path); break;
            case InstallMode.Package: PackageApp.Install(a, download); break;
            default: SetupApp.Install(a, download); break;
        }
        var now = Read(a)?.Code; if (proof.HasInstaller ? !(now >= a.Latest.Code) : now != a.Latest.Code) throw new Problem($"{a.Name} was not installed.");
    }

    static void RunItself(StoreApp a, string download, string target, string? arguments)
    {
        using var p = Process.Start(new ProcessStartInfo(download, arguments ?? "") { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(download)! })
            ?? throw new Problem($"{a.Name} did not start.");
        for (var i = 0; i < 600; i++) // up to a minute
        {
            var done = Read(target)?.Code == a.Latest.Code;
            if (done && p.HasExited) return;
            if (p.HasExited && !done) { Thread.Sleep(500); if (Read(target)?.Code == a.Latest.Code) return; break; }
            Thread.Sleep(100);
        }
    }

    static void CopyInPlace(StoreApp a, string download, string target)
    {
        var wasRunning = Close(a, Running(target));
        string next = target + ".new", old = target + ".old";
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(download, next, true);
        File.Delete(old);
        if (File.Exists(target)) File.Move(target, old);
        try { File.Move(next, target); }
        catch { if (File.Exists(old) && !File.Exists(target)) File.Move(old, target); throw; }
        try { File.Delete(old); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write(e); }
        Shortcut.Create(a.Name, target);
        if (wasRunning) Open(target);
    }

    public static void Open(SignedRelease a) { if (a.Mode == InstallMode.Package) PackageApp.Open(a); else Open(a.Path); }
    public static void Open(string exe) { using (Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! })) { } }

    /// <summary>Takes the program away and everything that would start it. What the person made with it stays.</summary>
    public static void Uninstall(StoreApp a)
    {
        var proof = a.Latest.Proof!; var exe = proof.Path; if (proof.HasInstaller) { SetupApp.Uninstall(a); return; }
        if (proof.Mode == InstallMode.Folder) FolderApp.Uninstall(a, exe);
        else
        {
            Close(a, Running(exe)); var folder = Path.GetDirectoryName(exe)!; if (Directory.Exists(folder)) Patiently(() => File.Delete(exe));
            if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        }
        Shortcut.RemoveAll(exe);
        using (var run = Registry.CurrentUser.OpenSubKey(Places.RunKey, true))
            if (run != null) foreach (var n in run.GetValueNames()) if (Mentions(run.GetValue(n), exe)) run.DeleteValue(n, false);
        using var list = Registry.CurrentUser.OpenSubKey(Places.UninstallKey, true);
        if (list != null) foreach (var n in list.GetSubKeyNames()) { bool ours; using (var k = list.OpenSubKey(n)) ours = Mentions(k?.GetValue("UninstallString"), exe); if (ours) list.DeleteSubKeyTree(n, false); }
    }
    /// <summary>Windows lets go of a closed program a moment later.</summary>
    public static void Patiently(Action delete) { for (var i = 0; ; i++) try { delete(); return; } catch (Exception e) when (i < 20 && e is (IOException or UnauthorizedAccessException)) { Thread.Sleep(100); } }
    static bool Mentions(object? value, string exe) => value is string s && s.IndexOf(exe, StringComparison.OrdinalIgnoreCase) >= 0;
}

static class Shortcut
{
    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLink { }
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    interface IShellLink
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder file, int max, IntPtr data, uint flags);
        void GetIDList(out IntPtr id); void SetIDList(IntPtr id);
        void GetDescription(IntPtr s, int max); void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string s);
        void GetWorkingDirectory(IntPtr s, int max); void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string s);
        void GetArguments(IntPtr s, int max); void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string s);
        void GetHotkey(out short k); void SetHotkey(short k); void GetShowCmd(out int c); void SetShowCmd(int c);
        void GetIconLocation(IntPtr s, int max, out int i); void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string s, int i);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string s, uint r); void Resolve(IntPtr w, uint f);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string s);
    }

    public static void Create(string name, string exe, string? icon = null)
    {
        var link = (IShellLink)new ShellLink(); link.SetPath(exe); link.SetWorkingDirectory(Path.GetDirectoryName(exe)!); if (icon != null) link.SetIconLocation(icon, 0);
        Directory.CreateDirectory(Places.StartMenu);
        var clean = string.Concat(name.Split(Path.GetInvalidFileNameChars())).Trim(' ', '.');
        ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Save(Path.Combine(Places.StartMenu, (clean == "" ? Path.GetFileNameWithoutExtension(exe) : clean) + ".lnk"), true);
    }

    public static void RemoveAll(string exe)
    {
        if (!Directory.Exists(Places.StartMenu)) return;
        foreach (var f in Directory.GetFiles(Places.StartMenu, "*.lnk"))
            try
            {
                var link = (IShellLink)new ShellLink(); ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Load(f, 0);
                var path = new System.Text.StringBuilder(1024); link.GetPath(path, path.Capacity, IntPtr.Zero, 4); // 4: the path as it was written
                if (path.Length > 0 && Places.Same(path.ToString(), exe)) File.Delete(f);
            }
            catch (Exception e) when (e is COMException or IOException or ArgumentException or UnauthorizedAccessException or NotSupportedException) { Log.Write(e); }
    }
}
