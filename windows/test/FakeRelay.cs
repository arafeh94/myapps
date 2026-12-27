// Stands in for Relay's program, built by ai.py. state.txt beside it says how it is: ready, old, no-mode, signed-out, silent or several.
using System; using System.IO; using System.Reflection;
static class FakeRelay {
    static int Main(string[] a) {
        string here = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), how = File.ReadAllText(Path.Combine(here, "state.txt")).Trim(), said = string.Join(" ", a), key = Path.Combine(here, "key.txt");
        lock (typeof(FakeRelay)) File.AppendAllText(Path.Combine(here, "calls.txt"), said + "\n"); if (how == "silent") return 1;
        if (said == "key add --help") { Console.WriteLine("Usage: relay key add <NAME>\n" + (how == "old" ? "" : "      --answer-only")); return 0; }
        if (said == "key remove my-apps") { File.Delete(key); return 0; }
        if (said == "key add my-apps --answer-only" && how != "old") { string k = Guid.NewGuid().ToString("N"); File.WriteAllText(key, k); Console.WriteLine(k); return 0; }
        string features = how == "no-mode" ? "\"model\"" : "\"model\",\"answer\"", auth = how == "signed-out" ? "{\"state\":\"signed_out\",\"login_hint\":\"claude auth login\"}" : "{\"state\":\"signed_in\"}";
        if (said == "--json providers") { Console.WriteLine("{\"providers\":[{\"name\":\"claude\",\"reachable\":true,\"auth\":" + auth + ",\"features\":[" + features + "]}" + (how == "several" || how == "signed-out" ? ",{\"name\":\"claude-work\",\"reachable\":true,\"auth\":" + auth.Replace("claude auth login", "cmd /c \\\"set CLAUDE_CONFIG_DIR=C:\\\\Users\\\\a b\\\\.claude-work&& claude auth login\\\"") + ",\"features\":[" + features + "]}" : "") + ",{\"name\":\"codex\",\"reachable\":true,\"auth\":{\"state\":\"signed_in\"},\"features\":[\"model\"]}]}"); return 0; }
        string models = "\"models\":[{\"model\":\"claude-opus-5-6\"},{\"model\":\"claude-sonnet-5-6\"},{\"model\":\"claude-haiku-5-5\"}]";
        if (said == "--json models") { Console.WriteLine("[{\"provider\":\"claude\"," + models + "},{\"provider\":\"claude-work\"," + models + "},{\"provider\":\"codex\",\"models\":[{\"model\":\"gpt-6-luna\"}]}]"); return 0; }
        return 2;
    }
}
