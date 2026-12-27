"""Tests the Windows store for real, away from the person at this PC.

    python test/run.py [--shots folder]

Everything happens in one temporary folder and one test registry key: a throwaway signing key, the real publish.py and server
code, small sample apps, and a test build of the store that knows only those places. Windows open far off the screen.
Needs the .NET SDK, Node, Pillow and Android Studio's Java.
"""
import argparse, base64, json, os, shutil, subprocess, sys, tempfile, time, urllib.parse, urllib.request, winreg
from pathlib import Path
from PIL import Image

sys.stdout.reconfigure(encoding="utf-8")
HERE = Path(__file__).resolve().parent; WIN = HERE.parent; REPO = WIN.parent
CSC = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
JBR = Path(os.environ.get("JAVA_HOME") or r"C:\Program Files\Android\Android Studio\jbr")
ART = Path.home() / "Designs/my-apps/export"  # nicer pictures when they are there
o = argparse.ArgumentParser(); o.add_argument("--shots", type=Path); o = o.parse_args()

work = Path(tempfile.mkdtemp(prefix="myapps-test-")); root = work / "root"; root.mkdir(); programs = root / "Local/Programs"
KEY = rf"Software\MyAppsTest\{root.name}"; EVENTS = rf"Local\MyApps.Test.{root.name}."
env = {**os.environ, "MYAPPS_TEST_ROOT": str(root), "MYAPPS_KEYS": str(work / "keys"), "MYAPPS_TEST_CERT": str(work / "test.pem")}
passed = 0

def run(args, **kw):
    r = subprocess.run([str(a) for a in args], capture_output=True, text=True, encoding="utf-8", errors="replace", env=env, **kw)
    if r.returncode: raise SystemExit(f"{args}\n{r.stdout}{r.stderr}")
    return r.stdout
def start(*args): subprocess.run([str(a) for a in args], env=env, timeout=60, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, check=True)  # no pipe: what it leaves running would hold it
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

def store_build(version):
    out = work / f"store-{version}"
    run(["dotnet", "build", WIN, "-c", "Test", "-v", "q", "--nologo", f"-p:Version={version}", f"-p:OutputPath={out}/"]); return out / "MyApps.exe"
def sample(name, version, kind=""):
    d = work / "samples" / f"{name}-{version}"; d.mkdir(parents=True); (d / "v.cs").write_text(f'static class V {{ public const string Is = "{version}.0"; }}')
    run([CSC, "/nologo", "/target:winexe", f"/out:{d / (name + '.exe')}", *(["/define:" + kind] if kind else []), HERE / "Sample.cs", d / "v.cs"]); return d / f"{name}.exe"

n = 0
def publish(package, name, exe, install, path, notes="Small fixes.", color="#2B2F47", tagline="A sample", category="Tools", art=None, minOs=18362, day=0, description=None):
    """Through the real publish.py, up to the point where it would send."""
    global n; n += 1; p = work / f"project-{n}"; (p / "store").mkdir(parents=True); shutil.copy(exe, p / exe.name)
    (p / "store/store.json").write_text(json.dumps({"name": name, "tagline": tagline, "description": description or f"{name} is a sample.", "category": category, "color": color, "package": package,
        "windows": {"exe": exe.name, "install": install, "path": path, "minOs": minOs}}), encoding="utf-8")
    pictures(p / "store", art, color)
    if art == "clipvault": [Image.new("RGB", (1200, 780), c).save(p / f"store/windows-shot-{i}.png") for i, c in enumerate(("#BACDEB", "#9CCBB4"))]
    keep = work / f"sent-{n}"
    run([sys.executable, REPO / "tools/publish.py", p, "--notes", notes, "--check", "--keep", keep]); return tell("publish", **{"from": keep, "day": day})
def pictures(d, art, color):
    for f, size in (("icon", (512, 512)), ("banner", (876, 492))):
        src = ART / f"{f}-{art}.png"
        (Image.open(src).resize(size, Image.LANCZOS) if art and src.exists() else Image.new("RGB", size, color)).save(d / f"{f}.png")
def phone(package, name, tagline, art, color, day=0, notes="First version."):
    import hashlib
    global n; n += 1; d = work / f"sent-{n}"; d.mkdir(); (d / "app.apk").write_bytes(b"apk" * 700000); pictures(d, art, color)
    [Image.new("RGB", (540, 1200), c).save(d / f"shot-{i}.png") for i, c in enumerate((color, "#47534D", "#9CCBB4"))]
    (d / "manifest.json").write_text(json.dumps(dict(package=package, name=name, tagline=tagline, description=f"{tagline}.", category="Games" if "tile" in tagline else "Tools", color=color, versionCode=1, versionName="1.1", notes=notes, platform="android", ext="apk", minOs=26, cert="a" * 64,
        sha256=hashlib.sha256((d / "app.apk").read_bytes()).hexdigest())), encoding="utf-8"); tell("publish", **{"from": d, "day": day})
def tell(what, **q):
    r = urllib.request.Request(env["MYAPPS_TEST_CONTROL"] + "/" + what + "?" + urllib.parse.urlencode(q), method="POST")
    try: return urllib.request.urlopen(r).read().decode()
    except urllib.error.HTTPError as e: raise AssertionError(f"{what}: {e.read().decode()}")

def store(*args, seconds=120, exe=None):
    out = work / "out.txt"; out.unlink(missing_ok=True)
    subprocess.run([str(exe or tests), "--test", args[0], str(out), *map(str, args[1:])], env=env, timeout=seconds); t = out.read_text(encoding="utf-8") if out.exists() else "no answer"
    if "FAILED" in t or t == "no answer": raise AssertionError(t)
    return t
def do(what, package): return store("do", what, package)
def started(exe): return [int(x) for x in subprocess.run(["powershell", "-NoProfile", "-Command", f"Get-Process | Where-Object {{ $_.Path -eq '{exe}' }} | ForEach-Object Id"], capture_output=True, text=True).stdout.split()]
def value(sub, name):
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, KEY + sub) as k: return winreg.QueryValueEx(k, name)[0]
    except OSError: return None
def signal(name):
    import ctypes; k = ctypes.windll.kernel32; k.OpenEventW.restype = ctypes.c_void_p; h = k.OpenEventW(2, False, EVENTS + name)
    if h: k.SetEvent(ctypes.c_void_p(h)); k.CloseHandle(ctypes.c_void_p(h))
    return bool(h)

server = cloud = None; SDK = Path(os.environ.get("MYAPPS_SDK") or Path.home() / "Projects/myapps-sdk") / "windows/MyAppsCloud.cs"
try:
    tests = store_build("1.0.0"); newer = store_build("1.1.0"); print("Built")
    (work / "keys").mkdir(); fake = work / "k"; (fake / "store").mkdir(parents=True)
    kt = JBR / "bin/keytool.exe"; (work / "keys/myapps-release.password").write_text("only-for-this-test")
    run([kt, "-genkeypair", "-keystore", work / "keys/myapps-release.jks", "-storetype", "PKCS12", "-alias", "myapps", "-keyalg", "RSA", "-keysize", "2048", "-validity", "10", "-dname", "CN=Test", "-storepass", "only-for-this-test"])
    run([kt, "-exportcert", "-rfc", "-keystore", work / "keys/myapps-release.jks", "-alias", "myapps", "-storepass", "only-for-this-test", "-file", work / "test.pem"])
    server = subprocess.Popen(["node", str(HERE / "server.mjs"), str(work)], stdout=subprocess.PIPE, text=True); at = json.loads(server.stdout.readline())
    env["MYAPPS_TEST_SERVER"], env["MYAPPS_TEST_CONTROL"] = at["server"], at["control"]

    codes = work / "codes"; codes.mkdir(); t = store("unit", codes); check("unit tests", t.count("ok") == 4, t)
    if (jsqr := os.environ.get("JSQR")): # the folder of the npm package jsqr
        print(run(["node", HERE / "read-codes.cjs", jsqr, codes]).strip()); passed += 1
    else: print("-- scan codes not decoded: set JSQR to the folder of the npm package jsqr")

    # copy: the store puts the program in place
    a10, a11 = sample("Alpha", "1.0.0"), sample("Alpha", "1.1.0"); alpha = programs / "Alpha/Alpha.exe"; A = "com.test.alpha"
    publish(A, "Alpha: one?", a10, "copy", "Alpha/Alpha.exe")
    t = do("install", A); check("install", "UpToDate 1000000" in t and alpha.read_bytes() == a10.read_bytes() and "left 0" in t, t)
    check("shortcut has a valid name", (root / "StartMenu/Alpha one.lnk").exists(), list((root / "StartMenu").glob("*")))
    check("no .new or .old stays", [f.name for f in alpha.parent.iterdir()] == ["Alpha.exe"])
    (alpha.parent / "mine.txt").write_text("keep"); subprocess.Popen([str(alpha)], env=env); wait("Alpha runs", lambda: started(alpha)); before = started(alpha)
    publish(A, "Alpha: one?", a11, "copy", "Alpha/Alpha.exe")
    for how in ("change", "longer", "shorter"):
        tell("file", p=A, how=how); t = do("install", A); check(f"a tampered download ({how}) is refused", "damaged" in t or "stopped" in t, t)
        check("and the installed app is untouched", alpha.read_bytes() == a10.read_bytes() and started(alpha) == before and "left 0" in t, t); tell("file", p=A, how="restore")
    t = do("install", A); check("update", "UpToDate 1001000" in t and alpha.read_bytes() == a11.read_bytes(), t); after = started(alpha); check("it was closed and started again", len(after) == 1 and after != before, (before, after))

    # Signatures: anything the server could change makes the release disappear
    good = {k: tell("read", p=A, k=k) for k in ("signed_text", "signature", "sha256")}
    def broken(what, **row):
        for k, v in row.items(): tell("row", p=A, k=k, v=v.replace("\n", "\\n"))
        t = do("list", A); check(f"{what} is not offered", f"{A}@1000000" in t and f"{A}@1001000" not in t, t)
        for k, v in good.items(): tell("row", p=A, k=k, v=v)
    broken("a changed install path", signed_text=good["signed_text"].replace("Alpha/Alpha.exe", "Startup/Alpha.exe")); broken("another file's sum", sha256="c" * 64)
    broken("a release without a signature", signature=""); s = good["signature"]; broken("a broken signature", signature=("A" if s[0] != "A" else "B") + s[1:])

    # A window that stays open is never forced to close
    B = "com.test.beta"; beta = programs / "Beta/Beta.exe"; publish(B, "Beta", sample("Beta", "1.0.0", "WINDOW"), "copy", "Beta/Beta.exe"); do("install", B)
    subprocess.Popen([str(beta)], env=env); time.sleep(2); (beta.parent / "stubborn").write_text(""); publish(B, "Beta", sample("Beta", "2.0.0", "WINDOW"), "copy", "Beta/Beta.exe"); was = started(beta)
    t = do("install", B); check("an app that will not close is left alone", "said Close Beta, then try again." in t and "UpdateReady 1000000" in t and started(beta) == was and was, t)

    # self: the download installs itself
    S = "com.test.selfie"; selfie = programs / "Selfie/Selfie.exe"; publish(S, "Selfie", sample("Selfie", "1.0.0", "SELF"), "self", "Selfie/Selfie.exe")
    t = do("install", S); check("an app that installs itself", "UpToDate 1000000" in t and (root / "selfie.txt").read_text() == "1.0.0.0\n", t)
    publish(S, "Selfie", sample("Selfie", "1.2.3", "SELF"), "self", "Selfie/Selfie.exe")
    tell("file", p=S, how="change"); t = do("install", S); check("a tampered installer never runs", "damaged" in t and (root / "selfie.txt").read_text() == "1.0.0.0\n", t); tell("file", p=S, how="restore")

    G = "com.test.gone"; publish(G, "Gone", sample("Gone", "1.0.0"), "self", "Gone/Gone.exe", minOs=99999); t = do("list", G); check("an app for a newer Windows is not offered", "NeedsNewerWindows" in t, t); tell("drop", p=G)
    tell("slow"); G = "com.test.slow"; publish(G, "Slow", sample("Slow", "1.0.0"), "copy", "Slow/Slow.exe"); t = do("cancel", G); check("cancel stops the download", "NotInstalled" in t and "left 0" in t and "said" not in t and not (programs / "Slow").exists(), t); tell("fast"); tell("drop", p=G)

    # Quiet updates: Selfie is ready and not running, Beta has its window open
    t = store("tick"); check("no updates while someone is at the PC", f"busy {B},{S}" in t, t); check("no updates when switched off", f"off {B},{S}" in t, t); check("updates while nobody is there, but not an open app", f"idle {B}\n" in t and "said" not in t, t)

    # Uninstall
    with winreg.CreateKey(winreg.HKEY_CURRENT_USER, KEY + r"\Run") as k: winreg.SetValueEx(k, "Alpha", 0, 1, f'"{alpha}" --background'); winreg.SetValueEx(k, "Other", 0, 1, '"C:\\Other\\Other.exe"')
    with winreg.CreateKey(winreg.HKEY_CURRENT_USER, KEY + r"\Uninstall\Alpha") as k: winreg.SetValueEx(k, "UninstallString", 0, 1, f'"{alpha}" --uninstall')
    t = do("uninstall", A); check("uninstall", "NotInstalled" in t and not alpha.exists() and not started(alpha), t); check("what the person made stays", (alpha.parent / "mine.txt").exists())
    check("its shortcut, start entry and list entry are gone, others stay", not (root / "StartMenu/Alpha one.lnk").exists() and value(r"\Run", "Alpha") is None and value(r"\Uninstall\Alpha", "UninstallString") is None and value(r"\Run", "Other"))
    (beta.parent / "stubborn").unlink(); t = do("uninstall", B); check("uninstall closes the window first and removes the empty folder", "NotInstalled" in t and not beta.parent.exists(), t); do("uninstall", S)

    # Accounts: every screen, against the real account server
    cloud = subprocess.Popen(["node", str(REPO / "cloud/test/sdk-windows/serve.js")], stdout=subprocess.PIPE, text=True); at = json.loads(cloud.stdout.readline()); env["MYAPPS_TEST_CLOUD"], env["MYAPPS_TEST_CLOUD_CONTROL"] = at["server"], at["control"]
    client = work / "ClipVault.exe"; run([CSC, "-nologo", "-langversion:5", f"-out:{client}", "-r:System.Security.dll", "-r:System.Web.Extensions.dll", SDK, HERE / "Client.cs"]); C = "com.arafeh.clipvault"; clip = programs / "ClipVault/ClipVault.exe"
    publish(C, "ClipVault", client, "copy", "ClipVault/ClipVault.exe", color="#2B2F47", art="clipvault"); do("install", C)
    pictures_to = work / "account"; pictures_to.mkdir()
    try: t = store("account", pictures_to)
    finally:
        if o.shots: o.shots.mkdir(parents=True, exist_ok=True); [shutil.copy(f, o.shots) for f in pictures_to.iterdir()]
    check("the account screens", t.count("ok") == 5, t)

    # My Apps installs, updates and removes itself
    me = programs / "MyApps/MyApps.exe"; M = "com.arafeh.myapps"; start(tests, "--background"); wait("My Apps installs itself and starts", lambda: started(me)); first = started(me)
    check("it starts with Windows", value(r"\Run", "MyApps") == f'"{me}" --background'); check("it is in the list of apps", value(r"\Uninstall\MyApps", "DisplayVersion") == "1.0"); check("it has a shortcut", (root / "StartMenu/My Apps.lnk").exists())
    wait("it is ready", lambda: signal("Show")); start(me); time.sleep(2); check("a second start uses the running one", started(me) == first, (first, started(me)))

    # Another app signs in through the running My Apps
    sid = subprocess.run(["powershell", "-NoProfile", "-Command", "[Security.Principal.WindowsIdentity]::GetCurrent().User.Value"], capture_output=True, text=True).stdout.strip(); env["MYAPPS_TEST_PIPE"] = f"MyApps.{sid}.test.{root.name}"
    def ask(exe, how, *play, package=C):
        (root / "play.txt").write_text("\n".join(play)); out = work / "client.txt"; out.unlink(missing_ok=True); subprocess.run([str(exe), str(out), package, how], env=env, timeout=60); return out.read_text() if out.exists() else "no answer"
    t = ask(client, "sign-in", "cat", "Continue with Google", "Allow"); check("a copy from somewhere else gets no key", t.startswith("unknown-app"), t); t = ask(clip, "sign-in", "cat", "Continue with Google", "Allow", package="com.stackfall.game"); check("an app can't say it is another one", t.startswith("unknown-app"), t)
    t = ask(clip, "sign-in", "cat", "Continue with Google", "Don't allow"); check("not allowed", t.startswith("cancelled"), t); t = ask(clip, "stop", "cat"); check("the app can give up", "Cancel" in t, t)
    t = ask(clip, "sign-in", "cat", "Allow"); check("allowed: it has the account and syncs", t == "cat Lee cat@example.com UpToDate 0", t)
    (root / "play.txt").write_text("cat\nSign it out"); urllib.request.urlopen(env["MYAPPS_TEST_CLOUD_CONTROL"] + "/phone?who=cat&name=Laptop").read(); time.sleep(.2)
    def out():
        try: return "devices" not in json.loads(urllib.request.urlopen(f"{env['MYAPPS_TEST_CLOUD_CONTROL']}/account?who=cat").read())
        except Exception as e: return False
    wait("a new device is told, and can be signed out from there", out)
    (root / "play.txt").unlink(); signal("Quit"); wait("My Apps is closed", lambda: not started(me)); t = ask(clip, "sign-in", "cat", "Allow"); check("the app starts My Apps when it is not running", t == "cat Lee cat@example.com UpToDate 0" and started(me), t); check("and can open it", ask(clip, "open") == "opened"); first = started(me); do("uninstall", C); tell("drop", p=C)

    start(newer, "--background"); wait("a newer download replaces it", lambda: value(r"\Uninstall\MyApps", "DisplayVersion") == "1.1" and me.read_bytes() == newer.read_bytes() and started(me) and started(me) != first)
    time.sleep(1); now = started(me); start(tests, "--background"); time.sleep(2); check("an older download does not replace it", me.read_bytes() == newer.read_bytes() and started(me) == now, (now, started(me)))
    top = store_build("1.2.0"); publish(M, "My Apps", top, "self", "MyApps/MyApps.exe", "Faster.")
    t = store("do", "install", M, exe=tests); check("the store updates itself", "UpToDate 1002000" in t, t); wait("and runs again", lambda: started(me) and started(me) != now)
    time.sleep(1); start(me, "--uninstall"); wait("it removes itself", lambda: not me.parent.exists() and not (root / "Local/MyApps").exists() and not started(me)); check("with its entries", value(r"\Run", "MyApps") is None and value(r"\Uninstall\MyApps", "DisplayName") is None and not (root / "StartMenu/My Apps.lnk").exists() and value(r"\Run", "Other"))
    tell("drop", p=M)

    if o.shots:
        o.shots.mkdir(parents=True, exist_ok=True)
        for p in (A, S, B):
            for _ in range(2): tell("drop", p=p)
        c = lambda v: sample("ClipVault", v); clip = programs / "ClipVault/ClipVault.exe"; clip.parent.mkdir(parents=True); pad = lambda f, mb: (f.write_bytes(f.read_bytes() + os.urandom(int(mb * 1e6))), f)[1]
        old, new = pad(c("1.3.0"), .4), pad(c("1.4.0"), .42); kw = dict(color="#2B2F47", tagline="Keeps everything you copy", art="clipvault", description="A private copy history for Windows. Find anything you copied, pin what you use often, and paste it again.")
        publish("com.arafeh.clipvault", "ClipVault", c("1.2.0"), "copy", "ClipVault/ClipVault.exe", "First version in the store.", day=40, **kw); publish("com.arafeh.clipvault", "ClipVault", old, "copy", "ClipVault/ClipVault.exe", "Pin the things you use often.", day=20, **kw)
        publish("com.arafeh.clipvault", "ClipVault", new, "copy", "ClipVault/ClipVault.exe", "Search finds text inside pictures.\nOpens faster when the history is long.", day=1, **kw); shutil.copy(old, clip)
        g = pad(sample("GameManager", "1.0.0"), 3); gm = programs / "GameManager/GameManager.exe"; gm.parent.mkdir(); shutil.copy(g, gm); publish("com.arafeh.gamemanager", "Game Manager", g, "copy", "GameManager/GameManager.exe", "First version.", "#3A2A20", "Starts your games and keeps their saves", day=12)
        me.parent.mkdir(parents=True); shutil.copy(tests, me); publish(M, "My Apps", tests, "self", "MyApps/MyApps.exe", "First version for Windows.", "#2F5E56", "All your own apps in one place", art="myapps", day=9)
        phone("com.arafeh.stackfall", "Stackfall", "Stack the falling tiles", "stackfall", "#1D2B4F", 2, "New colours and a faster start."); phone("com.arafeh.webviewtest", "WebViewTest", "Try a page in an app", "webviewtest", "#23404A", 20)
        t = store("shots", o.shots.resolve()); check("every screen was drawn, and every control has a name", "ok every control" in t, t)
    print(f"\n{passed} checks passed")
except Exception:
    log = root / "Local/MyApps/log.txt"; print(log.read_text(encoding="utf-8")[-3000:] if log.exists() else "no log"); raise
finally:
    # Only what this run started: programs inside its own folder.
    subprocess.run(["powershell", "-NoProfile", "-Command", f"Get-Process | Where-Object {{ $_.Path -like '{work}\\*' }} | Stop-Process -Force"], capture_output=True)
    if server: server.terminate(); server.wait()
    if cloud:
        try: urllib.request.urlopen(env["MYAPPS_TEST_CLOUD_CONTROL"] + "/quit", timeout=5).read(); cloud.wait(30)
        except Exception: cloud.kill()
    def clear(path):
        try:
            with winreg.OpenKey(winreg.HKEY_CURRENT_USER, path, 0, winreg.KEY_ALL_ACCESS) as k:
                while True:
                    try: clear(path + "\\" + winreg.EnumKey(k, 0))
                    except OSError: break
            winreg.DeleteKey(winreg.HKEY_CURRENT_USER, path)
        except FileNotFoundError: pass
    clear(KEY); time.sleep(.5); shutil.rmtree(work, ignore_errors=True)
