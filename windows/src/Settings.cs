using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using Microsoft.Win32;

namespace MyApps;

/// <summary>
/// An app that asked the AI, or wanted to. The Allow counts for one platform: the same app on a phone is another one. It also counts only for who got the
/// text then, and from a phone only for the account that was signed in.
/// </summary>
[DataContract]
sealed class AiApp
{
    [DataMember] public string Id = "";
    [DataMember] public bool Phone;
    [DataMember] public string Name = "";
    [DataMember] public bool Allowed;
    /// <summary>Who the text goes to, as the person was told: "Claude".</summary>
    [DataMember] public string? Maker;
    /// <summary>For a phone: <see cref="Account.Tag"/>.</summary>
    [DataMember] public string? Account;
    /// <summary>How many questions, and on which day that was.</summary>
    [DataMember] public string Day = "";
    [DataMember] public int Count;
}

[DataContract]
sealed class Settings
{
    [DataMember] public bool AutoUpdate = true;
    [DataMember] public bool StartWithWindows = true;
    [DataMember] public bool Tell;
    [DataMember] public DateTime CheckedAt;
    /// <summary>The updates the person was already told about, as "package versionCode".</summary>
    [DataMember] public List<string> Told = [];

    /// <summary>AI for apps. The model is "provider/model" in Relay, or empty for the usual one; the limit is for each app and day.</summary>
    [DataMember] public bool Ai;
    [DataMember] public string AiModel = "";
    [DataMember] public int AiLimit = 200;
    [DataMember] public List<AiApp> AiApps = [];

    static string FilePath => Path.Combine(Places.Data, "settings.json");
    [OnDeserializing] void Defaults(StreamingContext c) { AutoUpdate = StartWithWindows = true; Told = []; AiModel = ""; AiLimit = 200; AiApps = []; }

    public static Settings Load()
    {
        try { using var s = File.OpenRead(FilePath); var v = (Settings)new DataContractJsonSerializer(typeof(Settings)).ReadObject(s); v.Told ??= []; v.AiModel ??= ""; v.AiApps ??= []; return v; }
        catch (Exception e) when (e is IOException or SerializationException or UnauthorizedAccessException) { return new Settings(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Places.Data); var part = FilePath + ".part";
            using (var s = File.Create(part)) new DataContractJsonSerializer(typeof(Settings)).WriteObject(s, this);
            if (File.Exists(FilePath)) File.Replace(part, FilePath, null); else File.Move(part, FilePath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write(e); }
    }

    public void ApplyStartup()
    {
        using var run = Registry.CurrentUser.CreateSubKey(Places.RunKey);
        if (StartWithWindows) run.SetValue("MyApps", $"\"{Places.Exe}\" --background"); else run.DeleteValue("MyApps", false);
    }
}
