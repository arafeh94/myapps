"""Tests AI for apps in the Windows store: docs/ai.md, away from the person at this PC like run.py, and never with a real AI.

    python test/ai.py [--shots folder] [--relay folder]

The real publish.py, store server and account server, a phone in Node, a stand-in for Relay, and a test build of the store.
--relay: a folder with a built relay.exe and fake-cli.exe (Relay's target/release); that Relay then runs here too, with its own
folder and port and a pretended AI.
--real: with --relay, asks a real Claude four short questions as well, with the sign-in of this PC, and says how long they took.
"""
import argparse, hashlib, json, os, shutil, socket, subprocess, sys, tempfile, time, urllib.error, urllib.parse, urllib.request, winreg
from pathlib import Path
from PIL import Image

sys.stdout.reconfigure(encoding="utf-8")
HERE = Path(__file__).resolve().parent; WIN = HERE.parent; REPO = WIN.parent
CSC = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
JBR = Path(os.environ.get("JAVA_HOME") or r"C:\Program Files\Android\Android Studio\jbr"); ART = Path.home() / "Designs/my-apps/export"
o = argparse.ArgumentParser(); o.add_argument("--shots", type=Path); o.add_argument("--relay", type=Path); o.add_argument("--real", action="store_true"); o = o.parse_args()

work = Path(tempfile.mkdtemp(prefix="myapps-ai-")); root = work / work.name; local = root / "Local"; bin_ = local / "Relay/bin"; bin_.mkdir(parents=True); programs = local / "Programs"
KEY = rf"Software\MyAppsTest\{root.name}"
env = {**os.environ, "MYAPPS_TEST_ROOT": str(root), "MYAPPS_KEYS": str(work / "keys"), "MYAPPS_TEST_CERT": str(work / "test.pem"), "MYAPPS_TEST_MINUTE": "1.5"}
passed = n = 0; mine = []

def run(args, **kw):
    r = subprocess.run([str(a) for a in args], capture_output=True, text=True, encoding="utf-8", errors="replace", env=env, **kw)
    if r.returncode: raise SystemExit(f"{args}\n{r.stdout}{r.stderr}")
    return r.stdout
def check(what, ok, more=""):
    global passed
    if not ok: raise AssertionError(f"{what}: {more}")
    passed += 1; print("ok", what)
def wait(what, f, seconds=15):
    end = time.time() + seconds
    while not f():
        if time.time() > end: raise AssertionError(f"Waited for: {what}")
        time.sleep(.1)
    check(what, True)
def serve(*args):
    p = subprocess.Popen(["node", *map(str, args)], stdout=subprocess.PIPE, text=True); mine.append(p); return p, json.loads(p.stdout.readline())
def get(url): return urllib.request.urlopen(url, timeout=60).read().decode()
def cloud(what, **q): return get(f"{env['MYAPPS_TEST_CLOUD_CONTROL']}/{what}?{urllib.parse.urlencode(q)}")
def tell(what, **q): return urllib.request.urlopen(urllib.request.Request(f"{env['MYAPPS_TEST_CONTROL']}/{what}?{urllib.parse.urlencode(q)}", method="POST")).read().decode()
def store(what, *args, seconds=240):
    out = work / "out.txt"; out.unlink(missing_ok=True); subprocess.run([str(tests), "--test", what, str(out), *map(str, args)], env=env, timeout=seconds); t = out.read_text(encoding="utf-8") if out.exists() else "no answer"
    if "FAILED" in t or t == "no answer": raise AssertionError(t)
    return t
def pictures(d, art, color):
    for f, size in (("icon", (512, 512)), ("banner", (876, 492))):
        src = ART / f"{f}-{art}.png"; (Image.open(src).resize(size, Image.LANCZOS) if src.exists() else Image.new("RGB", size, color)).save(d / f"{f}.png")
def publish(package, name, exe, art, color, **more):
    global n; n += 1; p = work / f"project-{n}"; (p / "store").mkdir(parents=True); shutil.copy(exe, p / exe.name); pictures(p / "store", art, color)
    (p / "store/store.json").write_text(json.dumps(dict(name=name, tagline="A sample", description=f"{name} is a sample.", category="Tools", color=color, package=package, windows=dict(exe=exe.name, install="copy", path=f"{exe.stem}/{exe.name}", minOs=18362), **more)), encoding="utf-8")
    keep = work / f"sent-{n}"; run([sys.executable, REPO / "tools/publish.py", p, "--notes", "First.", "--check", "--keep", keep]); tell("publish", **{"from": keep}); f = programs / exe.stem / exe.name; f.parent.mkdir(parents=True, exist_ok=True); shutil.copy(exe, f); return f
def phone(package, name, art, color, ai):
    global n; n += 1; d = work / f"sent-{n}"; d.mkdir(); (d / "app.apk").write_bytes(name.encode() * 700); pictures(d, art, color); [Image.new("RGB", (540, 1200), color).save(d / f"shot-{i}.png") for i in range(3)]
    m = dict(package=package, name=name, tagline="A sample", description=f"{name}.", category="Tools", color=color, versionCode=1, versionName="1.1", notes="First.", platform="android", ext="apk", minOs=26, cert="a" * 64, sha256=hashlib.sha256((d / "app.apk").read_bytes()).hexdigest())
    if ai:
        m["may"] = f"myapps-may 1\npackage={package}\nplatform=android\nversionCode=1\nsha256={m['sha256']}\nai=ask\n"; (work / "s.txt").write_text(m["may"], encoding="utf-8", newline="\n")
        m["maySignature"] = run([JBR / "bin/java", REPO / "tools/Sign.java", work / "keys/myapps-release.jks", work / "keys/myapps-release.password", "myapps", work / "s.txt"]).split()[1]
    (d / "manifest.json").write_text(json.dumps(m), encoding="utf-8"); tell("publish", **{"from": d})
def processes(where): return [int(x) for x in subprocess.run(["powershell", "-NoProfile", "-Command", f"Get-Process | Where-Object {{ $_.Path -like '{where}' }} | ForEach-Object Id"], capture_output=True, text=True).stdout.split()]

try:
    out = work / "store"; run(["dotnet", "build", WIN, "-c", "Test", "-v", "q", "--nologo", "-p:Version=1.0.0", f"-p:OutputPath={out}/"]); tests = out / "MyApps.exe"
    run([CSC, "/nologo", f"/out:{bin_ / 'relay.exe'}", HERE / "FakeRelay.cs"]); (bin_ / "state.txt").write_text("ready"); client = work / "ClipVault.exe"; run([CSC, "/nologo", f"/out:{client}", "/r:System.Web.Extensions.dll", HERE / "AiClient.cs"]); plain = work / "Plain.exe"; shutil.copy(client, plain)
    (work / "keys").mkdir(); kt = JBR / "bin/keytool.exe"; ks = ["-keystore", work / "keys/myapps-release.jks", "-alias", "myapps", "-storepass", "only-for-this-test"]; (work / "keys/myapps-release.password").write_text("only-for-this-test")
    run([kt, "-genkeypair", *ks, "-storetype", "PKCS12", "-keyalg", "RSA", "-keysize", "2048", "-validity", "10", "-dname", "CN=Test"]); run([kt, "-exportcert", "-rfc", *ks, "-file", work / "test.pem"])
    t = store("ai-unit", REPO / "docs/ai-vectors.json"); check("the lock, with the vectors, the declaration and the words", t.count("ok ") == 6, t); shutil.rmtree(local / "MyApps")

    front, at = serve(HERE / "server.mjs", work); env["MYAPPS_TEST_SERVER"], env["MYAPPS_TEST_CONTROL"] = at["server"], at["control"]
    people, at = serve(HERE / "ai.mjs", bin_); env["MYAPPS_TEST_CLOUD"], env["MYAPPS_TEST_CLOUD_CONTROL"], env["MYAPPS_TEST_RELAY"], env["MYAPPS_TEST_RELAY_PROGRAM"] = at["server"], at["control"], at["relay"], at["program"]
    C, P = "com.arafeh.clipvault", "com.test.plain"; clip = publish(C, "ClipVault", client, "clipvault", "#2B2F47", ai=["ask"]); other = publish(P, "Plain", plain, "none", "#3A2A20")
    phone(C, "ClipVault", "clipvault", "#2B2F47", True); phone("com.stackfall.game", "Stackfall", "stackfall", "#1D2B4F", True); phone("com.arafeh.crew", "Crew", "crew", "#23404A", False)
    shots = work / "shots"; shots.mkdir()
    try: t = store("ai", shots)
    finally:
        if o.shots: o.shots.mkdir(parents=True, exist_ok=True); [shutil.copy(f, o.shots) for f in shots.iterdir()]
    for l in t.splitlines(): check(l[3:], l.startswith("ok "), t)

    # Apps on this PC, through the running My Apps
    me = programs / "MyApps/MyApps.exe"; store("ai-ready"); subprocess.run([str(tests), "--background"], env=env, timeout=60, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, check=True); wait("My Apps runs", lambda: processes(me)); first = processes(me); play = root / "play.txt"
    sid = subprocess.run(["powershell", "-NoProfile", "-Command", "[Security.Principal.WindowsIdentity]::GetCurrent().User.Value"], capture_output=True, text=True).stdout.strip(); env["MYAPPS_TEST_PIPE"] = f"MyApps.{sid}.test.{root.name}"
    def begin(want, text=None, exe=clip, package=C, leave=None):
        global n; n += 1; f = work / f"said-{n}.txt"; q = work / f"text-{n}.txt"; q.write_text(text or "", encoding="utf-8"); return subprocess.Popen([str(exe), str(f), want, package, str(q) if text is not None else "-", *([str(leave)] if leave else [])], env=env), f
    def end(p, f): p.wait(60); t = f.read_text(encoding="utf-8"); return json.loads(t) if t[0] == "{" else t
    ask = lambda *a, **k: end(*begin(*a, **k)); asked = lambda: json.loads(cloud("asked"))
    t = ask("ai-state"); check("the state and the limits", t == dict(state="needs-allow", limits=dict(question=65536, answer=262144, seconds=120)), t); t = ask("ai-ask", "hi"); check("no question before Allow", t["error"] == "needs-allow", t)
    t = ask("ai-state", exe=client); check("a copy from somewhere else is not the app", t["error"] == "unknown-app", t); t = ask("ai-ask", "hi", exe=other); check("nor is another app", t["error"] == "unknown-app", t); t = ask("ai-allow", exe=other, package=P); check("an app that did not declare it can't be allowed", t["state"] == "not-declared", t)
    play.write_text("ann\nDon't allow"); t = ask("ai-allow"); check("Don't allow", t["state"] == "needs-allow", t); play.write_text("ann\nAllow"); t = ask("ai-allow"); check("Allow", t["state"] == "ready", t); play.unlink(); before = len(asked()["asked"])
    secret = "a very private question"; t = ask("ai-ask", secret); check("an answer", t == dict(answer="It's from claude-haiku-5-5: مرحبا"), t); p = asked()["asked"][-1]["prompt"]; check("what the app wants and the text are kept apart", p.index("Be short.") < p.index("----- begin") < p.index(secret), p)
    env["PARTS"] = "Bad"; t = ask("ai-ask", "x"); check("wrong names for the parts", t["error"] == "not-understood", t); env["PARTS"] = "formal,casual"; t = ask("ai-ask", "Hello"); del env["PARTS"]; check("answers in parts", t == dict(parts=dict(formal="formal: مرحبا", casual="casual: مرحبا")), t); before += 1
    t = ask("ai-ask", "é" * 33000); check("more than the limit", t["error"] == "question-too-big", t); t = ask("ai-ask", "x" * 900000); check("far more than the limit", t["error"] == "question-too-big", t); t = ask("ai-state", "x" * 9000); check("only a question may be long", "answer" not in t and "state" not in t, t)
    many = [begin("ai-ask", "HOLD:12000") for _ in range(4)]; wait("four at once", lambda: len(asked()["asked"]) == before + 5); t = ask("ai-ask", "five"); check("not a fifth", t["error"] == "too-many", t); t = ask("ai-state"); check("the others still find a place", t["state"] == "ready", t)
    play.write_text("ann\nContinue with Google\nAllow"); t = ask("key"); waiting = json.loads(cloud("asked"))["open"]; check("signing in finds its place while four questions wait", t.get("email") == "ann@example.com" and waiting == 4, (t, waiting)); play.unlink(); check("all four are answered", all("answer" in end(*q) for q in many))
    c = asked()["cancelled"]; p, f = begin("ai-ask", "HOLD:20000", leave=1500); p.wait(20); wait("an app that hangs up stops the AI", lambda: asked()["cancelled"] == c + 1); t = ask("ai-ask", "eight"); check("the last one", "answer" in t, t); t = ask("ai-ask", "nine"); check("the limit of the day", t["error"] == "limit" and ask("ai-state")["state"] == "limit", t)
    time.sleep(4); check("it stays without a window, though it does not start with Windows", processes(me) == first); check("Relay was only used as it should be", asked()["wrong"] == [], asked()["wrong"])
    kept = "".join(f.read_text(encoding="utf-8", errors="replace") for f in (local / "MyApps").glob("*") if f.is_file()); check("no question or answer is in the log, the settings or a file", secret not in kept and "HOLD" not in kept and "PLEASE" not in kept and "It's from" not in kept and "Be short" not in kept)
    subprocess.run(["powershell", "-NoProfile", "-Command", f"(New-Object Threading.EventWaitHandle($false, 'AutoReset', 'Local\\MyApps.Test.{root.name}.Quit')).Set()"], capture_output=True); wait("closed", lambda: not processes(me))
    s = json.loads((local / "MyApps/settings.json").read_text(encoding="utf-8")); [a.update(Count=0) for a in s["AiApps"]]; (local / "MyApps/settings.json").write_text(json.dumps(s), encoding="utf-8"); subprocess.Popen([str(me), "--background"], env=env); wait("My Apps runs once more", lambda: processes(me)); wait("ready", lambda: ask("ai-state").get("state") == "ready", 30); c, before = asked()["cancelled"], len(asked()["asked"]); p, f = begin("ai-ask", "HOLD:20000"); wait("it asks", lambda: len(asked()["asked"]) == before + 1)
    subprocess.run(["powershell", "-NoProfile", "-Command", f"(New-Object Threading.EventWaitHandle($false, 'AutoReset', 'Local\\MyApps.Test.{root.name}.Quit')).Set()"], capture_output=True); wait("closed while the AI works", lambda: not processes(me)); check("and the AI was stopped", asked()["cancelled"] == c + 1, asked()["cancelled"]); end(p, f)
    s = json.loads((local / "MyApps/settings.json").read_text(encoding="utf-8")); s["Ai"] = False; (local / "MyApps/settings.json").write_text(json.dumps(s), encoding="utf-8"); subprocess.Popen([str(me), "--background"], env=env); wait("My Apps runs again", lambda: processes(me)); wait("switched off it does not stay", lambda: not processes(me))

    if o.relay:
        del env["MYAPPS_TEST_RELAY_PROGRAM"]; home = work / "relay-home"; (home / "providers").mkdir(parents=True); [shutil.copy(o.relay / f, bin_ / f) for f in ("relay.exe", "relayw.exe", "fake-cli.exe") if (o.relay / f).exists()]; fake = bin_ / "fake-cli.exe"
        with socket.socket() as s: s.bind(("127.0.0.1", 0)); port = s.getsockname()[1]
        (home / "relay.toml").write_text(f"port = {port}\n"); (home / "routes.toml").write_text(""); (work / "secrets.json").write_text("{}"); env.update(RELAY_HOME=str(home), RELAY_SECRETS_FILE=str(work / "secrets.json"), RELAY_NO_TOAST="1", RELAY_EXE=str(bin_ / "relay.exe"), MYAPPS_TEST_RELAY=f"http://127.0.0.1:{port}")
        answer = f"[answer]\nrun = ['{fake}', \"--format\", \"jsonl\", \"--stdin-jsonl\", \"--mode\", \"answer\"]\n" # fake-cli says at the start that it has no tools; it knows nothing of Relay's check, so only "unfit" is checked
        for name, more in (("claude", answer), ("plain", ""), ("unfit", answer + 'check = { ANTHROPIC_BASE_URL = "{check_url}" }\n')):
            (home / f"providers/{name}.toml").write_text(f"""name = "{name}"
run = ['{fake}', "--format", "jsonl", "--stdin-jsonl", "{{args}}"]
prompt = "stdin-jsonl"
timeout_s = 100
concurrency = 2
[model]
args = ["--model", "{{model}}"]
default = "fake-default"
[models]
run = ['{fake}', "models"]
[output]
format = "jsonl"
done = "type=result"
text = "type=result:result"
session = "session_id"
error = "is_error"
error_text = "type=result:result"
[auth]
run = ['{fake}', "auth"]
ok = "json:loggedIn=true"
login_hint = "claude auth login"
{more}""", encoding="utf-8")
        service = subprocess.Popen([str(bin_ / "relay.exe"), "serve"], env=env, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, creationflags=subprocess.CREATE_NO_WINDOW); mine.append(service)
        def up():
            try: return bool(get(f"http://127.0.0.1:{port}/health"))
            except Exception: return False
        wait("a real Relay with its own folder", up, 30); shutil.rmtree(local / "MyApps", ignore_errors=True); t = store("ai-relay"); print("  ", t.strip().replace("\n", "\n   ")); check("the real Relay answers, refuses and fails as expected", t.count("ok ") == 6, t); wait("and stopped the AI when asked to", lambda: not processes(fake), 10)
        if o.real:
            service.terminate(); service.wait(10); real = work / "relay-real"; (real / "providers").mkdir(parents=True); [shutil.copy(home / f, real) for f in ("relay.toml", "routes.toml")]; shutil.copy(o.relay.parent.parent / "starters/claude.toml", real / "providers"); env["RELAY_HOME"] = str(real); shutil.rmtree(local / "MyApps", ignore_errors=True); service = subprocess.Popen([str(bin_ / "relay.exe"), "serve"], env=env, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, creationflags=subprocess.CREATE_NO_WINDOW); mine.append(service); wait("it runs with a real AI", up, 30); print(store("ai-real", seconds=400))
    print(f"\n{passed} checks passed")
except BaseException:
    log = local / "MyApps/log.txt"; print(log.read_text(encoding="utf-8")[-4000:] if log.exists() else "no log"); raise
finally:
    # Only what this run started: programs inside its own folder, and its own servers.
    subprocess.run(["powershell", "-NoProfile", "-Command", f"Get-Process | Where-Object {{ $_.Path -like '{work}\\*' }} | Stop-Process -Force"], capture_output=True)
    for p in mine:
        try:
            if p is globals().get("people"): cloud("quit"); p.wait(30)
            elif p.poll() is None: p.terminate(); p.wait(10)
        except Exception: p.kill()
    def clear(path):
        try:
            with winreg.OpenKey(winreg.HKEY_CURRENT_USER, path, 0, winreg.KEY_ALL_ACCESS) as k:
                while True:
                    try: clear(path + "\\" + winreg.EnumKey(k, 0))
                    except OSError: break
            winreg.DeleteKey(winreg.HKEY_CURRENT_USER, path)
        except FileNotFoundError: pass
    clear(KEY); time.sleep(.5); shutil.rmtree(work, ignore_errors=True)
