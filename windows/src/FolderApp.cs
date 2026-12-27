using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;

namespace MyApps;

/// <summary>
/// An app that is a whole folder, sent as one zip. A new version is unpacked beside the old one and the two change places in one step,
/// so there is always a whole version. A list in the folder says which files are the app's: every other file is the person's and stays.
/// </summary>
static class FolderApp
{
    public const string ListName = ".myapps"; const string New = ".myapps-new", Old = ".myapps-old";
    // The ~ can't be in a signed path, so these are never another app's folder.
    static string Beside(string folder, string end) => Path.Combine(Path.GetDirectoryName(folder)!, "~" + Path.GetFileName(folder) + end);
    static bool Expected(Exception e) => e is IOException or UnauthorizedAccessException;

    static bool Program(string f) => f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);

    sealed class Contents(int code, string name, long size, List<string> files) { public readonly int Code = code; public readonly string Name = name; public readonly long Size = size; public readonly List<string> Files = files; }
    static Contents? ReadList(string folder)
    {
        try
        {
            var f = Path.Combine(folder, ListName); if (!File.Exists(f)) return null;
            var l = File.ReadAllLines(f); return l.Length > 4 && l[0] == "myapps 1" && int.TryParse(l[1], out var code) && long.TryParse(l[3], out var size) ? new Contents(code, l[2], size, l.Skip(4).ToList()) : null;
        }
        catch (Exception e) when (Expected(e)) { Log.Write(e); return null; }
    }

    /// <summary>When a program file is gone, the app counts as not installed: Install puts it back and keeps the person's files.</summary>
    public static Installed? Read(string exe)
    {
        var folder = Path.GetDirectoryName(exe)!; if (!File.Exists(exe)) return null;
        if (ReadList(folder) is not { } c) return Installing.Read(exe); // from when this app was a single file
        return c.Files.Where(Program).All(f => File.Exists(Path.Combine(folder, f))) ? new Installed(c.Code, c.Name, c.Size) : null;
    }

    public static void Install(StoreApp a, string zip, string exe)
    {
        string folder = Path.GetDirectoryName(exe)!, next = Beside(folder, New), old = Beside(folder, Old);
        if (Directory.Exists(old) && !Directory.Exists(folder)) Move(old, folder, a);
        Finish(folder); if (Directory.Exists(old)) throw new Problem($"Close {a.Name}, then try again."); // still held from last time
        if (Directory.Exists(next)) Wipe(next);
        try
        {
            Unpack(a, zip, next, exe);
            var wasRunning = Installing.Any(Installing.Running(exe)); Installing.Close(a, Installing.RunningIn(folder));
            if (Directory.Exists(folder)) Move(folder, old, a);
            try { Move(next, folder, a); }
            catch { if (Directory.Exists(old) && !Directory.Exists(folder)) Directory.Move(old, folder); throw; }
            try { Finish(folder); } catch (Exception e) when (Expected(e)) { Log.Write(e); } // the new version is in place; the rest is done at the next start
            Shortcut.Create(a.Name, exe); if (wasRunning) Installing.Open(exe);
        }
        finally { try { if (Directory.Exists(next)) Wipe(next); } catch (Exception e) when (Expected(e)) { Log.Write(e); } }
    }

    static void Unpack(StoreApp a, string zip, string next, string exe)
    {
        using var z = ZipFile.OpenRead(zip); var size = z.Entries.Sum(e => e.Length); var free = new DriveInfo(Path.GetPathRoot(next)!).AvailableFreeSpace;
        if (size + 50_000_000 > free) throw new Problem($"There is not enough space. {a.Name} needs {Model.Size(size)}.");
        var root = Path.GetFullPath(next) + "\\"; var files = new List<string>(); Directory.CreateDirectory(next);
        foreach (var e in z.Entries)
        {
            var name = e.FullName.Replace('/', '\\'); if (name.EndsWith("\\", StringComparison.Ordinal)) continue;
            if (name.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || name.IndexOf(':') >= 0 || Path.IsPathRooted(name)) throw new Problem("The download was damaged. Try again.");
            var to = Path.GetFullPath(root + name);
            if (to != root + name || string.Equals(name, ListName, StringComparison.OrdinalIgnoreCase)) throw new Problem("The download was damaged. Try again."); // ".." and the like
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            using (var from = e.Open()) using (var f = new FileStream(to, FileMode.CreateNew)) { from.CopyTo(f, 1 << 17); if (f.Length != e.Length) throw new Problem("The download was damaged. Try again."); }
            files.Add(name);
        }
        if (!files.Contains(Path.GetFileName(exe), StringComparer.OrdinalIgnoreCase)) throw new Problem($"{a.Name} was not installed.");
        File.WriteAllLines(Path.Combine(next, ListName), new[] { "myapps 1", a.Latest.Code.ToString(), a.Latest.Name.Replace('\n', ' '), size.ToString() }.Concat(files), new UTF8Encoding(false));
    }

    /// <summary>A folder can't be moved while anything in it is open, and Windows lets go of a closed program a moment later.</summary>
    static void Move(string from, string to, StoreApp a)
    {
        for (var i = 0; ; i++)
            try { Directory.Move(from, to); return; }
            catch (Exception e) when (Expected(e)) { if (i < 40) { Thread.Sleep(100); continue; } Log.Write(e); throw new Problem($"Close {a.Name}, then try again."); }
    }

    /// <summary>After a stop in the middle (the PC was switched off, say): puts the old version back, or ends the change. Runs when the store starts, before anything else.</summary>
    public static void Recover()
    {
        if (!Directory.Exists(Places.Programs)) return;
        foreach (var d in Directory.GetDirectories(Places.Programs, "~*"))
            try
            {
                var n = Path.GetFileName(d); if (n.EndsWith(New, StringComparison.Ordinal)) { Wipe(d); continue; }
                if (!n.EndsWith(Old, StringComparison.Ordinal)) continue;
                var folder = Path.Combine(Places.Programs, n.Substring(1, n.Length - 1 - Old.Length)); if (Directory.Exists(folder)) Finish(folder); else Directory.Move(d, folder);
            }
            catch (Exception e) when (Expected(e)) { Log.Write(e); }
    }

    /// <summary>The new version is in place: brings the person's files over from the old one, then deletes that. Can be done again at any time.</summary>
    static void Finish(string folder)
    {
        var old = Beside(folder, Old); if (!Directory.Exists(old)) return;
        var list = ReadList(old)?.Files; var app = new HashSet<string>(list ?? [], StringComparer.OrdinalIgnoreCase);
        foreach (var f in Theirs(old, "", app).ToList())
        {
            string from = Path.Combine(old, f), to = Path.Combine(folder, f);
            // Without a list (it was a single file before), a program the new version brings too is the app's own old one.
            if (File.Exists(to) || Directory.Exists(to)) { if (list == null && Program(f)) Drop(from); else Keep(from, to); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(to)!); Directory.Move(from, to); // moves files too
        }
        Remove(old, list ?? []);
    }
    /// <summary>The new version has a file with the name of one the person made: theirs stays beside it.</summary>
    static void Keep(string from, string to)
    {
        for (var i = 1; ; i++) { var t = $"{to}.mine{(i == 1 ? "" : i.ToString())}"; if (File.Exists(t) || Directory.Exists(t)) continue; Directory.Move(from, t); return; }
    }

    /// <summary>What is not the app's. A linked folder is one thing: nothing behind it is touched.</summary>
    static IEnumerable<string> Theirs(string root, string sub, HashSet<string> app)
    {
        foreach (var p in Directory.GetFiles(Path.Combine(root, sub))) { var f = Path.Combine(sub, Path.GetFileName(p)); if (!app.Contains(f) && !string.Equals(f, ListName, StringComparison.OrdinalIgnoreCase)) yield return f; }
        foreach (var p in Directory.GetDirectories(Path.Combine(root, sub)))
        {
            var d = Path.Combine(sub, Path.GetFileName(p));
            if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0) yield return d; else foreach (var f in Theirs(root, d, app)) yield return f;
        }
    }

    static void Drop(string f) { if (Directory.Exists(f)) { Directory.Delete(f); return; } if (!File.Exists(f)) return; File.SetAttributes(f, FileAttributes.Normal); File.Delete(f); }

    /// <summary>Deletes the app's files, its list, and the folders that are empty after that.</summary>
    static void Remove(string folder, IEnumerable<string> files)
    {
        foreach (var f in files) Installing.Patiently(() => Drop(Path.Combine(folder, f)));
        void Empty(string d)
        {
            foreach (var s in Directory.GetDirectories(d)) if ((File.GetAttributes(s) & FileAttributes.ReparsePoint) == 0) Empty(s);
            if (!Directory.EnumerateFileSystemEntries(d).Any()) Installing.Patiently(() => Directory.Delete(d));
        }
        Drop(Path.Combine(folder, ListName)); Empty(folder);
    }
    /// <summary>Only for a folder this class made and nobody has used.</summary>
    static void Wipe(string folder) { foreach (var f in Directory.GetFiles(folder, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal); Directory.Delete(folder, true); }

    public static void Uninstall(StoreApp a, string exe)
    {
        var folder = Path.GetDirectoryName(exe)!; Installing.Close(a, Installing.RunningIn(folder)); if (!Directory.Exists(folder)) return;
        Remove(folder, ReadList(folder)?.Files ?? [Path.GetFileName(exe)]);
    }
}
