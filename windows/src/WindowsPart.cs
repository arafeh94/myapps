using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace MyApps;

/// <summary>What an app in a Windows package can need from Microsoft before Windows installs or starts it. A release only names them: where they come from is here, and it is always Microsoft's own list (winget).</summary>
sealed class WindowsPart(string name, string id, Func<bool> here, string? asAdmin = null)
{
    public static readonly Dictionary<string, WindowsPart> All = new()
    {
        ["dotnet-desktop-8"] = new(".NET 8", "Microsoft.DotNet.DesktopRuntime.8", () => Directory.Exists(Net) && Directory.GetDirectories(Net, "8.*").Length > 0, "/install /quiet /norestart"),
        ["windows-app-runtime-1.8"] = new("Windows App Runtime", "Microsoft.WindowsAppRuntime.1.8", () => PackageApp.Has("Microsoft.WindowsAppRuntime.1.8_8wekyb3d8bbwe")),
    };
    static string Net => Path.Combine(Places.ProgramFiles, @"dotnet\shared\Microsoft.WindowsDesktop.App");

    public static bool IsHere(string need) => All[need].Here();
    bool Here()
    {
#if TEST
        return File.Exists(Path.Combine(Environment.GetEnvironmentVariable("MYAPPS_TEST_ROOT")!, id));
#else
        return here();
#endif
    }

    /// <summary>
    /// Microsoft's installer for a part that needs an administrator, checked by winget and not started yet, so that Windows can ask once for all of it.
    /// Started by winget itself, Windows' question would only blink in the taskbar. Null: do it with <see cref="Add"/>, as with an old winget that can't download.
    /// </summary>
    public static (string File, string Arguments)? Fetch(string need, string folder)
    {
#if TEST
        return null;
#else
        var part = All[need]; if (part.asAdmin == null) return null;
        try
        {
            Directory.CreateDirectory(folder); var code = Run("winget.exe", $"download --id {part.id} --exact --source winget --architecture x64 --download-directory \"{folder}\" --disable-interactivity --accept-source-agreements --accept-package-agreements", false);
            var files = Directory.GetFiles(folder, "*.exe"); if (code == 0 && files.Length == 1) return (files[0], part.asAdmin); Log.Write($"winget download ended with {code} for {part.id}, {files.Length} files");
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException) { Log.Write(e); }
        return null;
#endif
    }

    /// <summary>Windows may ask for an administrator.</summary>
    public static void Add(StoreApp a, string need)
    {
        var part = All[need]; var missing = $"{a.Name} was not installed. It needs {part.name} from Microsoft, and Windows could not add it.";
        try { var code = Run("winget.exe", $"install --id {part.id} --exact --source winget --silent --disable-interactivity --accept-source-agreements --accept-package-agreements", false); if (code != 0) Log.Write($"winget ended with {code} for {part.id}"); }
        catch (System.ComponentModel.Win32Exception e) { Log.Write(e); throw new Problem(missing); } // an old Windows without winget
        if (!part.Here()) throw new Problem(missing);
    }
    readonly string name = name, id = id; readonly string? asAdmin = asAdmin; readonly Func<bool> here = here;
    public static string NameOf(string need) => All[need].name;

    static IntPtr Window() { using var me = Process.GetCurrentProcess(); return me.MainWindowHandle; }

    /// <summary>Without a window of its own. As administrator Windows asks first; "No" throws a Win32Exception.</summary>
    public static int Run(string file, string arguments, bool admin)
    {
#if TEST
        PackageApp.Show($"run {Path.GetFileName(file)} {arguments.Replace(Environment.GetEnvironmentVariable("MYAPPS_TEST_ROOT")!, "~")}"); var root = Environment.GetEnvironmentVariable("MYAPPS_TEST_ROOT")!;
        if (File.Exists(Path.Combine(root, "says-no"))) { if (admin) throw new System.ComponentModel.Win32Exception(1223); return 1; }
        File.WriteAllText(Path.Combine(root, admin ? "trusted" : All.Values.First(p => arguments.Contains(p.id + " ")).id), ""); return 0;
#else
        using var p = Process.Start(new ProcessStartInfo(file, arguments) { UseShellExecute = admin, Verb = admin ? "runas" : "", CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = Path.GetTempPath(),
            ErrorDialog = admin, ErrorDialogParentHandle = admin ? Window() : IntPtr.Zero })!; // the question belongs to the store's window, so it comes in front
        return p.WaitForExit(20 * 60 * 1000) ? p.ExitCode : -1;
#endif
    }
}
