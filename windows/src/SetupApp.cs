using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace MyApps;

/// <summary>
/// An app with its own installer: a setup .exe or an .msi. It decides where its files go and may ask for admin rights, so the store
/// only starts it, sees whether the app is there afterwards, and starts the app's own uninstaller to remove it.
/// </summary>
static class SetupApp
{
    sealed class Entry(string key, string version, string remove, string quiet, string about) { public readonly string Key = key, Version = version, Remove = remove, Quiet = quiet, About = about; }

    /// <summary>The app's line in Windows' own list of installed apps.</summary>
    static Entry? Find(StoreApp a)
    {
        var folder = Path.GetDirectoryName(a.Latest.Proof!.Path)! + "\\"; var keys = a.Releases.Select(r => r.Proof!.Uninstall).Where(k => k != "").ToList();
        var all = Entries().ToList();
        return all.Find(e => keys.Contains(e.Key, StringComparer.OrdinalIgnoreCase)) ?? all.Find(e => e.About.IndexOf(folder, StringComparison.OrdinalIgnoreCase) >= 0);
    }
    static IEnumerable<Entry> Entries()
    {
        foreach (var (hive, view) in Places.UninstallLists)
        {
            using var root = RegistryKey.OpenBaseKey(hive, view); using var list = root.OpenSubKey(Places.UninstallKey); if (list == null) continue;
            foreach (var n in list.GetSubKeyNames())
            {
                using var k = list.OpenSubKey(n); string Text(string v) => k?.GetValue(v) as string ?? "";
                yield return new Entry(n, Text("DisplayVersion"), Text("UninstallString"), Text("QuietUninstallString"), string.Join("\n", Text("InstallLocation").Trim('"').TrimEnd('\\') + "\\", Text("UninstallString"), Text("DisplayIcon")));
            }
        }
    }

    /// <summary>Some programs carry their version in the file and some only in Windows' list, so the one that says the store's version counts.</summary>
    public static Installed? Read(StoreApp a)
    {
        var file = Installing.Read(a.Latest.Proof!.Path); if (file == null || file.Code >= a.Latest.Code) return file;
        var m = Regex.Match(Find(a)?.Version ?? "", @"\A\s*(\d{1,4})(?:\.(\d{1,3}))?(?:\.(\d{1,3}))?(?![\d])"); if (!m.Success) return file;
        int N(int i) => m.Groups[i].Success ? int.Parse(m.Groups[i].Value) : 0; int major = N(1), minor = N(2), patch = N(3);
        return major <= 2000 && (file.Code == 0 || Model.CodeOf(major, minor, patch) == a.Latest.Code) ? new Installed(Model.CodeOf(major, minor, patch), Model.NameOf(major, minor, patch), file.Size) : file;
    }

    public static void Install(StoreApp a, string download)
    {
        var p = a.Latest.Proof!; var wasRunning = Installing.Close(a, Installing.Running(p.Path));
        // It may run as admin, so nothing may change the file between the check and the start: while it is open like this, nothing can.
        using (var hold = new FileStream(download, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            using var sha = SHA256.Create(); if (BitConverter.ToString(sha.ComputeHash(hold)).Replace("-", "").ToLowerInvariant() != a.Latest.Sha256) throw new Problem("The download was damaged. Try again.");
            var code = p.Mode == InstallMode.Msi ? Run(a, Msi, $"/i \"{download}\" /passive /norestart {p.Arguments}".TrimEnd(), "installed") : Run(a, download, p.Arguments, "installed");
            if (p.Mode == InstallMode.Msi && code == 1618) throw new Problem("Windows is installing something else. Try again when it is done.");
            if (code != 0) Log.Write($"{a.Name}: its installer ended with {code}");
            Until(() => Read(a) is { } i && i.Code >= a.Latest.Code, code == 0 ? 60 : 3); // some hand over to another program and end first
        }
        if (Read(a) is { } there && there.Code >= a.Latest.Code && wasRunning && !Installing.Any(Installing.Running(p.Path))) Installing.Open(p.Path);
    }

    public static void Uninstall(StoreApp a)
    {
        var exe = a.Latest.Proof!.Path; var e = Find(a) ?? throw new Problem($"Remove {a.Name} in Windows Settings, under Apps."); Installing.Close(a, Installing.Running(exe));
        int code;
        if (Regex.IsMatch(e.Key, @"\A\{[0-9A-Fa-f-]{36}\}\z") && e.Remove.IndexOf("msiexec", StringComparison.OrdinalIgnoreCase) >= 0) code = Run(a, Msi, $"/x {e.Key} /passive /norestart", "removed");
        else { var (file, arguments) = Split(e.Quiet != "" ? e.Quiet : e.Remove); code = Run(a, file, arguments, "removed"); }
        Until(() => !File.Exists(exe), code == 0 ? 60 : 3); if (File.Exists(exe)) throw new Problem($"{a.Name} was not removed.");
    }

    static string Msi => Path.Combine(Environment.SystemDirectory, "msiexec.exe");

    /// <summary>Through the shell, because only that shows Windows' question when a program needs admin rights. Not from the app's own folder: an uninstaller could not delete that.</summary>
    static int Run(StoreApp a, string file, string arguments, string what)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(file, arguments) { UseShellExecute = true, WorkingDirectory = Path.GetTempPath() }) ?? throw new Problem($"{a.Name} was not {what}.");
            if (!p.WaitForExit(30 * 60 * 1000)) throw new Problem($"{a.Name} was not {what}. Its installer is still open."); return p.ExitCode;
        }
        catch (Win32Exception e) { Log.Write(e); throw new Problem($"{a.Name} was not {what}."); } // most often: "No" to Windows' question
    }
    static void Until(Func<bool> done, int seconds) { for (var i = 0; i < seconds * 4 && !done(); i++) Thread.Sleep(250); }

    /// <summary>"C:\A b\un.exe" /S, or the same without quotes.</summary>
    public static (string File, string Arguments) Split(string command)
    {
        var c = command.Trim(); var m = Regex.Match(c, "\\A\"([^\"]+)\"\\s*(.*)\\z", RegexOptions.Singleline); if (m.Success) return (m.Groups[1].Value, m.Groups[2].Value);
        foreach (Match x in Regex.Matches(c, @"\.exe(?=\s|\z)", RegexOptions.IgnoreCase)) if (File.Exists(c.Substring(0, x.Index + 4))) return (c.Substring(0, x.Index + 4), c.Substring(x.Index + 4).Trim());
        var s = c.IndexOf(' '); return s < 0 ? (c, "") : (c.Substring(0, s), c.Substring(s + 1).Trim());
    }
}
