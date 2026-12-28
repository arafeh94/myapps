using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace MyApps;

[DataContract] sealed class AppList { [DataMember(Name = "apps")] public List<StoreApp>? Apps; }

[DataContract]
sealed class StoreApp
{
    [DataMember(Name = "package")] public string Id = "";
    [DataMember(Name = "name")] public string Name = "";
    [DataMember(Name = "tagline")] public string Tagline = "";
    [DataMember(Name = "description")] public string Description = "";
    [DataMember(Name = "category")] public string Category = "";
    [DataMember(Name = "color")] public string Color = "#2B2F47";
    [DataMember(Name = "icon")] public string? Icon;
    [DataMember(Name = "banner")] public string? Banner;
    [DataMember(Name = "screenshots")] public List<string> Screenshots = [];
    [DataMember(Name = "releases")] public List<Release> Releases = [];
    public bool IsPhone;
    public Release Latest => Releases[0];
    public bool IsStore => Id == Places.StorePackage;
    /// <summary>It is in a Windows package, so Windows removes it, on its own page.</summary>
    public bool IsPackage => Latest.Proof?.Mode == InstallMode.Package;
    /// <summary>It comes from its own page and updates itself.</summary>
    public bool OwnPage => Latest.Proof?.OwnPage == true;
}

[DataContract]
sealed class Release
{
    [DataMember(Name = "versionCode")] public int Code;
    [DataMember(Name = "versionName")] public string Name = "";
    [DataMember(Name = "notes")] public string Notes = "";
    [DataMember(Name = "size")] public long Size;
    [DataMember(Name = "sha256")] public string Sha256 = "";
    [DataMember(Name = "minOs")] public int MinOs;
    [DataMember(Name = "date")] public string DateText = "";
    [DataMember(Name = "file")] public string File = "";
    [DataMember(Name = "signed")] public string? Signed;
    [DataMember(Name = "signature")] public string? Signature;
    [DataMember(Name = "may")] public string? May;
    [DataMember(Name = "maySignature")] public string? MaySignature;
    /// <summary>It declared that it asks the AI. Set by <see cref="Trust"/>, and never without a good signature.</summary>
    public bool AsksAi;
    /// <summary>What the signature vouches for. Set by <see cref="Trust"/>, and never without a good signature.</summary>
    public SignedRelease? Proof;
    public DateTime Date => DateTime.TryParse(DateText, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) ? d : DateTime.MinValue;
}

enum Status { NotInstalled, UpdateReady, UpToDate, NeedsNewerWindows }
enum Stage { Waiting, Downloading, Installing }
sealed class Work(Stage stage, int percent = 0) { public readonly Stage Stage = stage; public readonly int Percent = percent; }
/// <param name="ours">False for a package that came from somewhere else: that place updates it, not the store.</param>
sealed class Installed(int code, string name, long size, bool ours = true) { public readonly int Code = code; public readonly string Name = name; public readonly long Size = size; public readonly bool Ours = ours; }

static class Model
{
    public static List<StoreApp> Parse(string json, bool phone)
    {
        using var s = new MemoryStream(Encoding.UTF8.GetBytes(json));
        var list = ((AppList)new DataContractJsonSerializer(typeof(AppList)).ReadObject(s)).Apps ?? throw new FormatException("The store sent no list");
        foreach (var a in list) { a.IsPhone = phone; a.Releases ??= []; a.Screenshots ??= []; }
        return list.Where(a => a.Releases.Count > 0).ToList();
    }

    public static Status StatusOf(StoreApp a, Installed? i, int build) =>
        i != null && (i.Code >= a.Latest.Code || a.OwnPage || !i.Ours) ? Status.UpToDate
        : a.Latest.MinOs > build ? (i == null ? Status.NeedsNewerWindows : Status.UpToDate)
        : i == null ? Status.NotInstalled : Status.UpdateReady;

    public static bool Matches(StoreApp a, string words)
    {
        var t = $"{a.Name} {a.Tagline} {a.Category}";
        return words.Split([' '], StringSplitOptions.RemoveEmptyEntries).All(w => t.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0);
    }

    /// <summary>1.7.2 is 1007002: publish.py counts the same way.</summary>
    public static int CodeOf(int major, int minor, int patch) => major * 1000000 + minor * 1000 + patch;
    public static string NameOf(int major, int minor, int patch) => patch == 0 ? $"{major}.{minor}" : $"{major}.{minor}.{patch}";

    public static string Size(long bytes)
    {
        if (bytes == 0) return "0 MB"; var mb = bytes / 1e6;
        return mb < 0.05 ? $"{Math.Max(1, bytes / 1000)} KB" : mb < 10 ? mb.ToString("0.0", CultureInfo.InvariantCulture) + " MB" : Math.Round(mb).ToString(CultureInfo.InvariantCulture) + " MB";
    }
    public static string Day(DateTime d) => d.ToLocalTime().ToString("d MMM", CultureInfo.InvariantCulture);
    public static string WindowsName(int build) => build >= 22000 ? "11" : "10+";
    public static string AndroidName(int sdk) => (sdk switch { 26 or 27 => "8", 28 => "9", 29 => "10", 30 => "11", 31 or 32 => "12", _ => (sdk - 20).ToString() }) + "+";
}
