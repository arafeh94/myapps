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

/// <summary>An app somebody hid, or took out of a list. It is known by more than its key, because the same app can come back under another one: before the store's list is here, or after it was installed again.</summary>
[DataContract]
sealed class AppMark
{
    [DataMember] public string Name = "";
    [DataMember] public List<string> Keys = [];
    /// <summary>The name the person gave it, only in <see cref="Settings.Names"/>.</summary>
    [DataMember] public string As = "";
}

[DataContract]
sealed class Opening
{
    [DataMember] public string Key = "";
    [DataMember] public DateTime At;
}

[DataContract]
sealed class Settings
{
    [DataMember] public bool AutoUpdate = true;
    [DataMember] public bool StartWithWindows = true;
    [DataMember] public bool Tell;
    [DataMember] public DateTime CheckedAt;
    /// <summary>The button in the corner of the taskbar, and what its menu shows.</summary>
    [DataMember] public bool TaskButton;
    [DataMember] public bool MenuMine = true;
    [DataMember] public bool MenuStore = true;
    /// <summary>What the person pinned to that menu, as <see cref="Entry.Key"/>. Nothing is ever pinned by itself.</summary>
    [DataMember] public List<string> Pins = [];
    /// <summary>The person's own apps in the order they gave them, as <see cref="Entry.Key"/>. Empty while they never moved one: then it is by name.</summary>
    [DataMember] public List<string> MineOrder = [];
    /// <summary>1.6 pinned the most used apps by itself and did not note which. Pins from a file without this are left out, once.</summary>
    [DataMember] public bool PinsChosen = true;
    /// <summary>What does not show on this PC: single apps, and whole groups with everything that comes into them later.</summary>
    [DataMember] public List<AppMark> Hidden = [];
    [DataMember] public List<string> HiddenGroups = [];
    /// <summary>Apps with a name of the person's own, only here in My Apps.</summary>
    [DataMember] public List<AppMark> Names = [];
    /// <summary>Taken out of "Recent" for good, also when it is used again.</summary>
    [DataMember] public List<AppMark> NotRecent = [];
    /// <summary>When My Apps opened something itself. Windows notes the others, not these.</summary>
    [DataMember] public List<Opening> Opened = [];
    /// <summary>The last opened apps in the menu: only for who switches it on. 1.7 kept something else as "MenuRecent", on for everybody.</summary>
    [DataMember(Name = "ShowRecent")] public bool MenuRecent;
    /// <summary>The menu shows one long list of all apps, not the icons.</summary>
    [DataMember(Name = "ShowList")] public bool MenuList;
    /// <summary>The key of <see cref="Launcher.Orders"/>, or empty while nobody chose.</summary>
    [DataMember] public string Sort = "";
    /// <summary>Taken out of "Often used" only.</summary>
    [DataMember] public List<AppMark> NotOften = [];
    public event Action? Saved;
    /// <summary>The updates the person was already told about, as "package versionCode".</summary>
    [DataMember] public List<string> Told = [];

    /// <summary>AI for apps. The model is "provider/model" in Relay, or empty for the usual one; the limit is for each app and day.</summary>
    [DataMember] public bool Ai;
    [DataMember] public string AiModel = "";
    [DataMember] public int AiLimit = 200;
    [DataMember] public List<AiApp> AiApps = [];

    static string FilePath => Path.Combine(Places.Data, "settings.json");
    [OnDeserializing] void Defaults(StreamingContext c) { AutoUpdate = StartWithWindows = MenuMine = MenuStore = true; Told = []; Pins = []; MineOrder = []; Hidden = []; HiddenGroups = []; Names = []; NotOften = []; NotRecent = []; Opened = []; Sort = ""; AiModel = ""; AiLimit = 200; AiApps = []; }

    public static Settings Load()
    {
        try { using var s = File.OpenRead(FilePath); var v = (Settings)new DataContractJsonSerializer(typeof(Settings)).ReadObject(s); v.Told ??= []; v.AiModel ??= ""; v.AiApps ??= []; v.Pins ??= []; v.MineOrder ??= []; v.Hidden ??= []; v.HiddenGroups ??= []; v.NotOften ??= []; v.NotRecent ??= []; v.Opened ??= []; v.Sort ??= ""; if (!v.PinsChosen) { v.Pins = []; v.PinsChosen = true; } return v; }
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
        Saved?.Invoke();
    }

    /// <summary>With the button on the taskbar too, or it would be gone after every restart.</summary>
    public void ApplyStartup()
    {
        using var run = Registry.CurrentUser.CreateSubKey(Places.RunKey);
        if (StartWithWindows || TaskButton) run.SetValue("MyApps", $"\"{Places.Exe}\" --background"); else run.DeleteValue("MyApps", false);
    }
}
