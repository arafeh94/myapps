// Small stand-ins for real apps, built by run.py with a version and one of: SELF (installs itself), WINDOW, or neither (runs unseen).
using System; using System.Diagnostics; using System.IO; using System.Reflection; using System.Threading; using System.Windows.Forms;
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion(V.Is)]
static class Program {
    [STAThread] static void Main(string[] args) {
        string me = Assembly.GetExecutingAssembly().Location;
#if SELF
        string root = Environment.GetEnvironmentVariable("MYAPPS_TEST_ROOT"), home = Path.Combine(root, @"Local\Programs\Selfie\Selfie.exe");
        if (!string.Equals(me, home, StringComparison.OrdinalIgnoreCase)) {
            Directory.CreateDirectory(Path.GetDirectoryName(home)); Thread.Sleep(300); File.Copy(me, home, true); File.AppendAllText(Path.Combine(root, "selfie.txt"), V.Is + "\n");
        }
#elif WINDOW
        Application.Run(new Quiet());
#else
        Thread.Sleep(120000);
#endif
    }
}
class Quiet : Form {
    public Quiet() { FormBorderStyle = FormBorderStyle.FixedToolWindow; StartPosition = FormStartPosition.Manual; Left = -20000; Text = "Sample"; }
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams { get { var c = base.CreateParams; c.ExStyle |= 0x08000080; return c; } }
    protected override void OnFormClosing(FormClosingEventArgs e) { if (File.Exists(Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "stubborn"))) e.Cancel = true; base.OnFormClosing(e); }
}
