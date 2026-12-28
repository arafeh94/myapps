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

/// <summary>Self: the download installs itself. Copy: one file, put in place. Folder: a zip, unpacked in place. Setup and Msi: the app's own installer. Package: an MSIX, which the store installs, or which comes from its own page and updates itself.</summary>
enum InstallMode { Self, Copy, Folder, Setup, Msi, Package }

/// <summary>What tools/publish.py signed: which file this is, and where and how it may be installed.</summary>
sealed class SignedRelease(InstallMode mode, string path, string arguments = "", string uninstall = "", bool perUser = true, string family = "", string app = "", string get = "", Version? version = null, string[]? needs = null, byte[]? cert = null)
{
    public readonly InstallMode Mode = mode;
    /// <summary>The program that Open starts. For a package: which program inside it is the app.</summary>
    public readonly string Path = path;
    /// <summary>Only for an installer: what makes it work without questions, and its key in Windows' list of apps.</summary>
    public readonly string Arguments = arguments, Uninstall = uninstall;
    /// <summary>Only for a package: its family, the name of the app in its manifest, and the page to get it from.</summary>
    public readonly string Family = family, App = app, Get = get;
    /// <summary>Only for a package that the store installs: its full version, the parts of Windows it needs, and the certificate Windows has to trust for it.</summary>
    public readonly Version? Version = version; public readonly string[] Needs = needs ?? []; public readonly byte[]? Cert = cert;
    /// <summary>The store has nothing to install: only the page to get it from.</summary>
    public bool OwnPage => Mode == InstallMode.Package && Version == null;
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

    bool Signed(string text, string signature)
    {
        using var rsa = key.GetRSAPublicKey(); return rsa.VerifyData(Encoding.UTF8.GetBytes(text), Convert.FromBase64String(signature), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    }

    /// <summary>Which apps declared that they ask the AI: docs/ai.md, "Permission". One that did not, or not well, stays in the store as it is.</summary>
    public List<StoreApp> Declared(List<StoreApp> apps)
    {
        foreach (var a in apps)
            try { a.Latest.AsksAi = MayAsk(a, a.Latest); } catch (Exception e) when (e is Problem or FormatException or CryptographicException) { Log.Write($"{a.Id} {a.Latest.Name} may not ask the AI: {e.Message}"); }
        return apps;
    }
    public bool MayAsk(StoreApp a, Release r)
    {
        if (r.May == null && r.MaySignature == null) return false;
        if (r.May == null || r.MaySignature == null || !Signed(r.May, r.MaySignature)) throw new Problem("the signature is wrong");
        var l = r.May.Split('\n'); if (l.Length != 7 || l[0] != "myapps-may 1" || !l[5].StartsWith("ai=", StringComparison.Ordinal) || l[6] != "") throw new Problem("unknown kind of declaration");
        if (l[1] != "package=" + a.Id || l[2] != "platform=" + (a.IsPhone ? "android" : "windows") || l[3] != $"versionCode={r.Code}" || l[4] != "sha256=" + r.Sha256) throw new Problem("declared for something else");
        return l[5].Substring(3).Split(',').Contains("ask");
    }

    public SignedRelease Check(StoreApp a, Release r)
    {
        if (r.Signed == null || r.Signature == null) throw new Problem("not signed"); if (!Signed(r.Signed, r.Signature)) throw new Problem("the signature is wrong");
        var lines = r.Signed.Split('\n');
        bool second = lines[0] == "myapps-release 2", third = lines[0] == "myapps-release 3", fourth = lines[0] == "myapps-release 4"; // with an installer, a package from its own page, and a package
        if (lines[0] != "myapps-release 1" && !second && !third && !fourth || lines.Length != (second ? 10 : third ? 11 : fourth ? 13 : 8) || lines[lines.Length - 1] != "") throw new Problem("unknown kind of signature");
        string Value(int i, string name) => lines[i].StartsWith(name + "=", StringComparison.Ordinal) ? lines[i].Substring(name.Length + 1) : throw new Problem($"{name} is not signed");
        if (Value(1, "package") != a.Id || Value(2, "platform") != "windows" || Value(3, "versionCode") != r.Code.ToString() || Value(4, "sha256") != r.Sha256)
            throw new Problem("signed for something else");
        var mode = Value(5, "install") switch { "self" => InstallMode.Self, "copy" => InstallMode.Copy, "folder" => InstallMode.Folder, "setup" => InstallMode.Setup, "msi" => InstallMode.Msi, "package" => InstallMode.Package, _ => throw new Problem("unknown way to install") };
        if (second != mode is InstallMode.Setup or InstallMode.Msi) throw new Problem("unknown way to install");
        if ((third || fourth) != (mode == InstallMode.Package)) throw new Problem("unknown way to install");
        if (third || fourth)
        {
            var program = Like(Value(6, "path"), @"([A-Za-z0-9_-]([A-Za-z0-9_ .+-]*[A-Za-z0-9_+-])?/){0,5}[A-Za-z0-9_-]([A-Za-z0-9_ .+-]*[A-Za-z0-9_+-])?\.exe").Replace('/', '\\');
            string family = Like(Value(7, "family"), "[A-Za-z0-9][A-Za-z0-9.-]{2,49}_[a-hjkmnp-tv-z0-9]{13}"), id = Like(Value(8, "app"), "[A-Za-z][A-Za-z0-9.]{0,63}");
            if (third) return new SignedRelease(mode, program, family: family, app: id, get: Like(Value(9, "get"), "https://[a-z0-9-]+(\\.[a-z0-9-]+)+(/[A-Za-z0-9._~#/-]*)?"));
            var needs = Like(Value(10, "needs"), "([a-z0-9.-]+(,[a-z0-9.-]+)*)?").Split([','], StringSplitOptions.RemoveEmptyEntries); if (needs.FirstOrDefault(n => !WindowsPart.All.ContainsKey(n)) is { } odd) throw new Problem($"it needs {odd}, which this My Apps does not know");
            var cert = Convert.FromBase64String(Value(11, "cert")); if (cert.Length == 0) throw new Problem("no certificate"); using (new X509Certificate2(cert)) { } // a broken one throws
            return new SignedRelease(mode, program, family: family, app: id, version: new Version(Like(Value(9, "version"), @"\d{1,5}(\.\d{1,5}){3}")), needs: needs, cert: cert);
        }
        if (!second) return new SignedRelease(mode, FullPath(Value(6, "path")));
        var path = SetupPath(Value(6, "path"), out var perUser); return new SignedRelease(mode, path, Value(7, "arguments"), Value(8, "uninstall"), perUser);
    }

    static string Like(string value, string what) => Regex.IsMatch(value, @"\A(" + what + @")\z") ? value : throw new Problem($"\"{value}\" is not allowed");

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
