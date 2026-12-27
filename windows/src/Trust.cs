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

enum InstallMode { Self, Copy }

/// <summary>What tools/publish.py signed: which file this is, and where and how it may be installed.</summary>
sealed class SignedRelease(InstallMode mode, string path) { public readonly InstallMode Mode = mode; public readonly string Path = path; }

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
        if (lines.Length != 8 || lines[0] != "myapps-release 1" || lines[7] != "") throw new Problem("unknown kind of signature");
        string Value(int i, string name) => lines[i].StartsWith(name + "=", StringComparison.Ordinal) ? lines[i].Substring(name.Length + 1) : throw new Problem($"{name} is not signed");
        if (Value(1, "package") != a.Id || Value(2, "platform") != "windows" || Value(3, "versionCode") != r.Code.ToString() || Value(4, "sha256") != r.Sha256)
            throw new Problem("signed for something else");
        var mode = Value(5, "install") switch { "self" => InstallMode.Self, "copy" => InstallMode.Copy, _ => throw new Problem("unknown way to install") };
        return new SignedRelease(mode, FullPath(Value(6, "path")));
    }

    /// <summary>"App/App.exe" inside the user's Programs folder, and nothing that can point anywhere else.</summary>
    static string FullPath(string path)
    {
        if (!Regex.IsMatch(path, @"\A[A-Za-z0-9_-]([A-Za-z0-9_ .-]*[A-Za-z0-9_-])?/[A-Za-z0-9_-]([A-Za-z0-9_ .-]*[A-Za-z0-9_-])?\.exe\z")) throw new Problem("the install path is not allowed");
        var full = Path.GetFullPath(Path.Combine(Places.Programs, path.Replace('/', '\\')));
        if (!Places.Same(Path.GetDirectoryName(Path.GetDirectoryName(full)!)!, Places.Programs)) throw new Problem("the install path leaves the Programs folder");
        return full;
    }
}
