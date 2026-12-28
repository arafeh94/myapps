using System;
using System.IO;
using Microsoft.Win32;

namespace MyApps;

/// <summary>Every folder, registry key and address the app uses. Test builds move all of them somewhere harmless.</summary>
static class Places
{
#if TEST
    static readonly string Root = Environment.GetEnvironmentVariable("MYAPPS_TEST_ROOT") ?? throw new InvalidOperationException("Set MYAPPS_TEST_ROOT");
    public static readonly string Server = Environment.GetEnvironmentVariable("MYAPPS_TEST_SERVER") ?? "http://127.0.0.1:9", SecondServer = Environment.GetEnvironmentVariable("MYAPPS_TEST_SECOND") ?? Server;
    public static readonly string Cloud = Environment.GetEnvironmentVariable("MYAPPS_TEST_CLOUD") ?? "http://127.0.0.1:9";
    public static readonly string Relay = Environment.GetEnvironmentVariable("MYAPPS_TEST_RELAY") ?? "http://127.0.0.1:9";
    public static readonly string PipeEnd = ".test." + Path.GetFileName(Root);
    public static readonly string RegistryRoot = @"Software\MyAppsTest\" + Path.GetFileName(Root);
    public static readonly string Instance = @"Local\MyApps.Test." + Path.GetFileName(Root) + ".";
    public static readonly string Local = Path.Combine(Root, "Local"), ProgramFiles = Path.Combine(Root, "ProgramFiles"), ProgramFiles32 = Path.Combine(Root, "ProgramFiles32");
    public static readonly (RegistryHive, RegistryView)[] UninstallLists = [(RegistryHive.CurrentUser, RegistryView.Default)];
    public static readonly string StartMenu = Path.Combine(Root, "StartMenu");
#else
    public const string Server = "https://apps.ngrol.de", SecondServer = "https://ocivm0.tail663633.ts.net:10000";
    public const string Cloud = SecondServer; // accounts and sync, under /v1; the SDK uses this address too
    public const string Relay = "http://127.0.0.1:4791"; // on this PC only
    public const string PipeEnd = "";
    public const string RegistryRoot = @"Software\Microsoft\Windows\CurrentVersion";
    public const string Instance = @"Local\MyApps.Store.";
    public static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    public static readonly string ProgramFiles = Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), ProgramFiles32 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
    /// <summary>Where Windows keeps its list of apps: this person's, and the PC's two.</summary>
    public static readonly (RegistryHive, RegistryView)[] UninstallLists = [(RegistryHive.CurrentUser, RegistryView.Default), (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32)];
    public static readonly string StartMenu = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
#endif
    public const string ShareLink = "https://apps.ngrol.de";
    public const string StorePackage = "com.arafeh.myapps";
    public static readonly string Programs = Path.Combine(Local, "Programs");
    public static readonly string Home = Path.Combine(Programs, "MyApps");
    public static readonly string Exe = Path.Combine(Home, "MyApps.exe");
    public static readonly string Data = Path.Combine(Local, "MyApps");
    public static readonly string Downloads = Path.Combine(Data, "downloads");
    public static readonly string RunKey = RegistryRoot + @"\Run";
    public static readonly string UninstallKey = RegistryRoot + @"\Uninstall";

    public static bool Same(string a, string b) => string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
}

static class Log
{
    static readonly object gate = new();
    public static void Write(object what)
    {
        try
        {
            lock (gate)
            {
                Directory.CreateDirectory(Places.Data);
                var f = new FileInfo(Path.Combine(Places.Data, "log.txt"));
                if (f.Exists && f.Length > 512 * 1024) f.Delete();
                File.AppendAllText(f.FullName, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {what}{Environment.NewLine}");
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

/// <summary>Something went wrong that the person can understand: the message is shown as it is.</summary>
sealed class Problem(string text) : Exception(text);
