// An app that talks to My Apps through the pipe as docs/ai.md says, without the SDK. AiClient out.txt want package [file with the text | -] [milliseconds until it hangs up]
using System; using System.IO; using System.IO.Pipes; using System.Text; using System.Threading; using System.Web.Script.Serialization;
[assembly: System.Reflection.AssemblyFileVersion("1.0.0.0")]
static class AiClient {
    static int Main(string[] a) {
        if (a.Length < 3) return 0; string said;
        using (var p = new NamedPipeClientStream(".", Environment.GetEnvironmentVariable("MYAPPS_TEST_PIPE"), PipeDirection.InOut, PipeOptions.Asynchronous)) try {
            p.Connect(5000); var ask = new System.Collections.Generic.Dictionary<string, object> { { "v", 1 }, { "want", a[1] }, { "app", a[2] } }; if (a.Length > 3 && a[3] != "-") { ask["text"] = File.ReadAllText(a[3]); ask["instructions"] = "Be short."; string parts = Environment.GetEnvironmentVariable("PARTS"); if (parts != null) ask["parts"] = parts.Split(','); }
            var b = Encoding.UTF8.GetBytes(new JavaScriptSerializer { MaxJsonLength = 9000000 }.Serialize(ask) + "\n"); p.Write(b, 0, b.Length); p.Flush();
            if (a.Length > 4) { Thread.Sleep(int.Parse(a[4])); said = "hung up"; } else using (var r = new StreamReader(p, Encoding.UTF8)) said = r.ReadLine() ?? "nothing";
        } catch (Exception e) { said = e.GetType().Name; }
        File.WriteAllText(a[0], said); return 0;
    }
}
