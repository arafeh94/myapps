// A small app that signs in through My Apps, built by run.py with the real SDK. It writes what happened to a file.
using System; using System.IO; using System.Threading; using MyAppsSdk;
[assembly: System.Reflection.AssemblyFileVersion("1.0.0.0")]
static class Client {
    static int Main(string[] a) {
        if (a.Length < 3) return 0; // the store starts an app again after an update
        using (var c = new Cloud(new CloudOptions { Package = a[1], Folder = Path.Combine(Path.GetDirectoryName(a[0]), "client"), Server = Environment.GetEnvironmentVariable("MYAPPS_TEST_CLOUD"),
            MyApps = Path.Combine(Environment.GetEnvironmentVariable("MYAPPS_TEST_ROOT"), @"Local\Programs\MyApps\MyApps.exe"), MyAppsPipe = Environment.GetEnvironmentVariable("MYAPPS_TEST_PIPE") })) {
            string said;
            try {
                if (a[2] == "open") { c.OpenMyApps().Wait(); said = "opened"; }
                else if (a[2].StartsWith("page ")) { c.OpenMyApps(a[2].Substring(5)).Wait(); said = "opened"; }
                else {
                    c.Start(); var stop = new CancellationTokenSource(); if (a[2] == "stop") stop.CancelAfter(4000); c.SignIn(stop.Token).Wait(); c.Save("one", "1");
                    for (var i = 0; i < 200 && (c.Status != CloudStatus.UpToDate || c.NotSent > 0); i++) Thread.Sleep(50); said = c.Name + " " + c.Email + " " + c.Status + " " + c.NotSent;
                }
            } catch (AggregateException e) { var x = e.InnerException as CloudException; said = x == null ? e.InnerException.GetType().Name : x.Code + ": " + x.Message; }
            File.WriteAllText(a[0], said);
        }
        return 0;
    }
}
