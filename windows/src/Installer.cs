using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using Microsoft.Win32;

namespace MyApps;

/// <summary>
/// The downloaded MyApps.exe is its own installer: opened from anywhere, it copies itself to the user's Programs folder and starts
/// from there. Opening a newer download replaces the installed copy. No admin rights needed.
/// </summary>
static class Installer
{
    static string Me => Assembly.GetExecutingAssembly().Location;
    public static bool IsInstalledCopy => Places.Same(Me, Places.Exe);

    public static void Install(string[] args)
    {
        var mine = Installing.Read(Me); var there = Installing.Read(Places.Exe);
        if (mine != null && (there == null || mine.Code >= there.Code)) // an old download only opens the newer store that is already here
        {
            StopRunningCopy();
            Directory.CreateDirectory(Places.Home); var next = Places.Exe + ".new";
            File.Copy(Me, next, true); Native.Unmark(next);
            for (var i = 0; ; i++)
                try { File.Delete(Places.Exe); File.Move(next, Places.Exe); break; }
                catch (Exception e) when (i < 30 && e is (IOException or UnauthorizedAccessException)) { Thread.Sleep(100); }
            Shortcut.Create("My Apps", Places.Exe, Picture()); Register(); Settings.Load().ApplyStartup();
        }
        using (Process.Start(new ProcessStartInfo(Places.Exe, args.Contains("--background") ? "--background" : (Program.PageIn(args) ?? Program.PageOf(Me)) is { } page ? "--app " + page : "") { UseShellExecute = false, WorkingDirectory = Places.Home })) { }
    }

    /// <summary>The taskbar keeps the picture of a program that it has seen, also after the program has another one. It is asked for by its file, so another picture needs a file with another name.</summary>
    static string? Picture()
    {
        var file = Path.Combine(Places.Home, "tiles.ico"); try { using var from = Assembly.GetExecutingAssembly().GetManifestResourceStream("tiles.ico")!; using var to = File.Create(file); from.CopyTo(to); return file; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write(e); return File.Exists(file) ? file : null; }
    }
    static void Register()
    {
        var v = Installing.Read(Places.Exe); using var k = Registry.CurrentUser.CreateSubKey(Places.UninstallKey + @"\MyApps");
        k.SetValue("DisplayName", "My Apps"); k.SetValue("DisplayVersion", v?.Name ?? ""); k.SetValue("Publisher", "My Apps");
        k.SetValue("DisplayIcon", Places.Exe); k.SetValue("InstallLocation", Places.Home); k.SetValue("UninstallString", $"\"{Places.Exe}\" --uninstall");
        k.SetValue("EstimatedSize", (int)((v?.Size ?? 0) / 1024), RegistryValueKind.DWord); k.SetValue("NoModify", 1, RegistryValueKind.DWord); k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    static void StopRunningCopy()
    {
        // The name exists exactly while a copy runs, so wait for it to go.
        bool Running() { if (!Mutex.TryOpenExisting(Places.Instance + "One", out var m)) return false; m.Dispose(); return true; }
        if (EventWaitHandle.TryOpenExisting(Places.Instance + "Quit", out var quit)) using (quit) quit.Set();
        for (var i = 0; i < 80 && Running(); i++) Thread.Sleep(100);
        foreach (var p in Installing.Running(Places.Exe))
            using (p) try { if (!p.WaitForExit(2000)) { p.Kill(); p.WaitForExit(3000); } } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { Log.Write(e); }
    }

    /// <summary>Started by Windows Settings, which already asked. The apps installed from the store stay.</summary>
    public static void Uninstall()
    {
        StopOthers();
        using (var run = Registry.CurrentUser.OpenSubKey(Places.RunKey, true)) run?.DeleteValue("MyApps", false);
        using (var list = Registry.CurrentUser.OpenSubKey(Places.UninstallKey, true)) list?.DeleteSubKeyTree("MyApps", false);
        Shortcut.RemoveAll(Places.Exe);
        // A program can't delete its own file while it runs, so Windows' own command line does it a moment later.
        var c = $"/d /c ping -n 3 127.0.0.1 >nul & rmdir /s /q \"{Places.Home}\" & rmdir /s /q \"{Places.Data}\"";
        using (Process.Start(new ProcessStartInfo("cmd.exe", c) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath() })) { }
    }
    static void StopOthers()
    {
        if (EventWaitHandle.TryOpenExisting(Places.Instance + "Quit", out var quit)) using (quit) quit.Set();
        using var me = Process.GetCurrentProcess();
        foreach (var p in Installing.Running(Places.Exe)) using (p) if (p.Id != me.Id) try { if (!p.WaitForExit(5000)) p.Kill(); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { Log.Write(e); }
    }
}
