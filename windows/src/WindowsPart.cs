using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace MyApps;

/// <summary>What an app in a Windows package can need from Microsoft before Windows installs or starts it. A release only names them: where they come from is here, and it is always Microsoft's own list (winget).</summary>
sealed class WindowsPart(string name, string id, Func<bool> here)
{
    public static readonly Dictionary<string, WindowsPart> All = new()
    {
        ["dotnet-desktop-8"] = new(".NET 8", "Microsoft.DotNet.DesktopRuntime.8", () => Directory.Exists(Net) && Directory.GetDirectories(Net, "8.*").Length > 0),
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

    /// <summary>Windows may ask for an administrator.</summary>
    public static void Add(StoreApp a, string need)
    {
        var part = All[need]; var missing = $"{a.Name} was not installed. It needs {part.name} from Microsoft, and Windows could not add it.";
        try { var code = Run("winget.exe", $"install --id {part.id} --exact --source winget --silent --disable-interactivity --accept-source-agreements --accept-package-agreements", false); if (code != 0) Log.Write($"winget ended with {code} for {part.id}"); }
        catch (System.ComponentModel.Win32Exception e) { Log.Write(e); throw new Problem(missing); } // an old Windows without winget
        if (!part.Here()) throw new Problem(missing);
    }
    readonly string name = name, id = id; readonly Func<bool> here = here;

    /// <summary>Without a window of its own. As administrator Windows asks first; "No" throws a Win32Exception.</summary>
    public static int Run(string file, string arguments, bool admin)
    {
#if TEST
        PackageApp.Show($"run {Path.GetFileName(file)} {arguments.Replace(Environment.GetEnvironmentVariable("MYAPPS_TEST_ROOT")!, "~")}"); var root = Environment.GetEnvironmentVariable("MYAPPS_TEST_ROOT")!;
        if (File.Exists(Path.Combine(root, "says-no"))) { if (admin) throw new System.ComponentModel.Win32Exception(1223); return 1; }
        File.WriteAllText(Path.Combine(root, admin ? "trusted" : All.Values.First(p => arguments.Contains(p.id + " ")).id), ""); return 0;
#else
        using var p = Process.Start(new ProcessStartInfo(file, arguments) { UseShellExecute = admin, Verb = admin ? "runas" : "", CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = Path.GetTempPath() })!;
        return p.WaitForExit(20 * 60 * 1000) ? p.ExitCode : -1;
#endif
    }
}
