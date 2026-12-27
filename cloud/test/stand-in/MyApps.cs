using System;
using System.IO;
using System.IO.Pipes;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

/// <summary>
/// Stands in for My Apps on a PC, for trying an app with the test server (docs/files.md, section 6): whoever asks gets a key for the person it was started with.
///     MyApps.exe who machine app [http://127.0.0.1:8097]
/// </summary>
static class StandIn
{
    static int Main(string[] a)
    {
        if (a.Length < 3 || a[0].StartsWith("-")) { Console.Error.WriteLine("Start it yourself first: MyApps.exe who machine app [control]"); return 2; } // the SDK starts My Apps with --background
        var control = a.Length > 3 ? a[3] : "http://127.0.0.1:8097"; Console.WriteLine("Listening at MyApps.stand-in for " + a[0]);
        while (true)
            using (var p = new NamedPipeServerStream("MyApps.stand-in", PipeDirection.InOut, 1))
                try
                {
                    p.WaitForConnection(); var line = new StreamReader(p, new UTF8Encoding(false)).ReadLine(); if (line == null) continue; Console.WriteLine(line); string said;
                    if (!Regex.IsMatch(line, "\"want\":\"key\"")) said = "{\"error\":\"not-understood\",\"message\":\"The stand-in only gives keys.\"}";
                    else using (var w = new WebClient { Encoding = Encoding.UTF8 }) said = w.DownloadString(control + "/key?who=" + Uri.EscapeDataString(a[0]) + "&machine=" + Uri.EscapeDataString(a[1]) + "&app=" + Uri.EscapeDataString(a[2]));
                    var b = Encoding.UTF8.GetBytes(said + "\n"); p.Write(b, 0, b.Length); p.WaitForPipeDrain();
                }
                catch (IOException) { }
                catch (WebException e) { Console.Error.WriteLine("The test server doesn't answer: " + e.Message); }
    }
}
