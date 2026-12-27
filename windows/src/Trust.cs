using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;

namespace MyApps;

/// <summary>Self: the download installs itself. Copy: one file, put in place. Folder: a zip, unpacked in place. Setup and Msi: the app's own installer.</summary>
enum InstallMode { Self, Copy, Folder, Setup, Msi }

/// <summary>What tools/publish.py signed: which file this is, and where and how it may be installed.</summary>
sealed class SignedRelease(InstallMode mode, string path, string arguments = "", string uninstall = "", bool perUser = true)
{
    public readonly InstallMode Mode = mode;
    /// <summary>The program that Open starts.</summary>
    public readonly string Path = path;
    /// <summary>Only for an installer: what makes it work without questions, and its key in Windows' list of apps.</summary>
    public readonly string Arguments = arguments, Uninstall = uninstall;
    public bool HasInstaller => Mode is InstallMode.Setup or InstallMode.Msi;
    /// <summary>An installer that could open a window or ask for admin rights waits for the person.</summary>
    public bool MayRunAlone => !HasInstaller || perUser && (Mode == InstallMode.Msi || Arguments != "");
}

/// <summary>
/// Windows apps have no signing certificate, so the store signs each release with its own key, which only the publisher's PC has.
/// Without this, anyone who got into the server could run programs on every PC that has the store.
/// </summary>
sealed class Trust(X509Certificate2 key)
{
    public static Trust BuiltIn()
    {
#if TEST
        if (Environment.GetEnvironmentVariable("MYAPPS_TEST_CERT") is { } f) return new Trust(new X509Certificate2(f));
#endif
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("release.pem"); using var r = new StreamReader(s);
        return new Trust(new X509Certificate2(Encoding.ASCII.GetBytes(r.ReadToEnd())));
    }

    /// <summary>Leaves only the releases that are really signed for this app.</summary>
    public List<StoreApp> Keep(List<StoreApp> apps)
    {
        foreach (var a in apps)
            a.Releases = a.Releases.Where(r =>
            {
                try { r.Proof = Check(a, r); return true; }
                catch (Exception e) when (e is Problem or FormatException or CryptographicException) { Log.Write($"{a.Id} {r.Name} is left out: {e.Message}"); return false; }
            }).ToList();
        return apps.Where(a => a.Releases.Count > 0).ToList();
    }

    public SignedRelease Check(StoreApp a, Release r)
    {
        if (r.Signed == null || r.Signature == null) throw new Problem("not signed");
        using (var rsa = key.GetRSAPublicKey())
            if (!rsa.VerifyData(Encoding.UTF8.GetBytes(r.Signed), Convert.FromBase64String(r.Signature), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)) throw new Problem("the signature is wrong");
        var lines = r.Signed.Split('\n');
        var second = lines[0] == "myapps-release 2"; // with an installer
        if (lines[0] != "myapps-release 1" && !second || lines.Length != (second ? 10 : 8) || lines[lines.Length - 1] != "") throw new Problem("unknown kind of signature");
        string Value(int i, string name) => lines[i].StartsWith(name + "=", StringComparison.Ordinal) ? lines[i].Substring(name.Length + 1) : throw new Problem($"{name} is not signed");
        if (Value(1, "package") != a.Id || Value(2, "platform") != "windows" || Value(3, "versionCode") != r.Code.ToString() || Value(4, "sha256") != r.Sha256)
            throw new Problem("signed for something else");
        var mode = Value(5, "install") switch { "self" => InstallMode.Self, "copy" => InstallMode.Copy, "folder" => InstallMode.Folder, "setup" => InstallMode.Setup, "msi" => InstallMode.Msi, _ => throw new Problem("unknown way to install") };
        if (second != mode is InstallMode.Setup or InstallMode.Msi) throw new Problem("unknown way to install");
        if (!second) return new SignedRelease(mode, FullPath(Value(6, "path")));
        var path = SetupPath(Value(6, "path"), out var perUser); return new SignedRelease(mode, path, Value(7, "arguments"), Value(8, "uninstall"), perUser);
    }

    /// <summary>"App/App.exe" inside the user's Programs folder, and nothing that can point anywhere else.</summary>
    static string FullPath(string path)
    {
        if (!Regex.IsMatch(path, @"\A[A-Za-z0-9_-]([A-Za-z0-9_ .-]*[A-Za-z0-9_-])?/[A-Za-z0-9_-]([A-Za-z0-9_ .-]*[A-Za-z0-9_-])?\.exe\z")) throw new Problem("the install path is not allowed");
        var full = Path.GetFullPath(Path.Combine(Places.Programs, path.Replace('/', '\\')));
        if (!Places.Same(Path.GetDirectoryName(Path.GetDirectoryName(full)!)!, Places.Programs)) throw new Problem("the install path leaves the Programs folder");
        return full;
    }

    /// <summary>An installer chooses its own place, so the first part names one of the few folders programs live in.</summary>
    static string SetupPath(string path, out bool perUser)
    {
        if (!Regex.IsMatch(path, @"\A[A-Za-z0-9]+(/[A-Za-z0-9_-]([A-Za-z0-9_ .+()-]*[A-Za-z0-9_)+-])?){1,6}\.exe\z")) throw new Problem("the install path is not allowed");
        var at = path.IndexOf('/'); var name = path.Substring(0, at); perUser = name is "Programs" or "LocalAppData";
        var root = name switch { "Programs" => Places.Programs, "LocalAppData" => Places.Local, "ProgramFiles" => Places.ProgramFiles, "ProgramFiles32" => Places.ProgramFiles32, _ => throw new Problem("the install path is not allowed") };
        return Path.GetFullPath(Path.Combine(root, path.Substring(at + 1).Replace('/', '\\')));
    }
}
