using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using Microsoft.Win32;

namespace MyApps;

[DataContract]
sealed class Settings
{
    [DataMember] public bool AutoUpdate = true;
    [DataMember] public bool StartWithWindows = true;
    [DataMember] public bool Tell;
    [DataMember] public DateTime CheckedAt;
    /// <summary>The updates the person was already told about, as "package versionCode".</summary>
    [DataMember] public List<string> Told = [];

    static string FilePath => Path.Combine(Places.Data, "settings.json");
    [OnDeserializing] void Defaults(StreamingContext c) { AutoUpdate = StartWithWindows = true; Told = []; }

    public static Settings Load()
    {
        try { using var s = File.OpenRead(FilePath); var v = (Settings)new DataContractJsonSerializer(typeof(Settings)).ReadObject(s); v.Told ??= []; return v; }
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
