"""Tests the Windows store for real, away from the person at this PC.

    python test/run.py                           everything
    python test/run.py --only menu,taskbar       only these groups; --list says which there are
    python test/run.py --changed                 the groups of the files changed since the last commit, or in it
    python test/run.py --shots folder            draws the screens too, with --only just those of the group

A group is made of parts. Each part runs by itself with its own folder, registry key, servers and copy of the store, so they run
side by side (--jobs) and in any order. The programs and a throwaway signing key are made once for all of them. The real
publish.py and server code are used, small sample apps, and a test build of the store that knows only those places. Windows open
far off the screen. Needs the .NET SDK, Node, Pillow and Android Studio's Java.
"""
import argparse, base64, ctypes, hashlib, json, os, re, shutil, subprocess, sys, tempfile, time, urllib.parse, urllib.request, winreg
from concurrent.futures import ThreadPoolExecutor, as_completed
from pathlib import Path
from PIL import Image

sys.stdout.reconfigure(encoding="utf-8")
HERE = Path(__file__).resolve().parent; WIN = HERE.parent; REPO = WIN.parent
CSC = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
JBR = Path(os.environ.get("JAVA_HOME") or r"C:\Program Files\Android\Android Studio\jbr")
ART = Path.home() / "Designs/my-apps/export"  # nicer pictures when they are there
SDK = Path(os.environ.get("MYAPPS_SDK") or Path.home() / "Projects/myapps-sdk") / "windows/MyAppsCloud.cs"

# The groups: what they are about, their parts, and the screens that --shots draws for them.
GROUPS = {
    "menu": ("the menu next to Start", ["rules", "menu", "move"], ["menu"]),
    "taskbar": ("the button on the taskbar", ["rules", "bar"], []),
    "launcher": ("the window with every app: pins, search, order, hiding", ["rules", "launcher", "move"], ["launcher"]),
    "store": ("the list, signatures, quiet updates, apps in a Windows package", ["unit", "copy", "quiet", "package", "msix"], ["store"]),
    "install": ("every way an app is installed, updated and removed", ["copy", "close", "quiet", "folder", "zips", "setup", "uninstall"], ["ring"]),
    "account": ("the account screens, and apps that sign in through My Apps", ["account", "signin"], []),
    "links": ("other apps that open a page of My Apps", ["links", "openpage"], []),
    "itself": ("My Apps installs, updates and removes itself", ["itself"], []),
    "settings": ("settings, versions, signed texts, scan codes", ["unit"], ["settings"]),
    "look": ("colours, and with --shots every screen", ["rules"], ["launcher", "store", "settings", "menu", "ring"]),
}
# Longest first, so that nothing long is left for the end.
PARTS = ["links", "account", "signin", "folder", "menu", "close", "setup", "zips", "copy", "itself", "quiet", "launcher", "msix", "package", "uninstall", "bar", "move", "openpage", "unit", "rules"]
SCREENS = ["launcher", "store", "ring", "settings", "menu"]

# --changed: which groups a file belongs to. A file that is not here means everything.
FILES = [
    (r"windows/src/(LauncherMenu|Slide|LongList)\.cs|windows/test/(GlassHooks|SpeedHooks|ReelHooks)\.cs", "menu"),
    (r"windows/src/Shuffle\.cs", "menu launcher"),
    (r"windows/src/(TaskButton|TaskIcon|Door)\.cs", "taskbar menu"),
    (r"windows/test/BarHooks\.cs", "taskbar menu"),
    (r"windows/src/Monitors\.cs", "taskbar menu launcher"),
    (r"windows/src/(Launcher|LocalApps|AppMenu)\.cs", "launcher menu"),
    (r"windows/test/LauncherHooks\.cs", "launcher taskbar settings"),
    (r"windows/src/(Home|Details|ShowsPage)\.cs", "launcher menu store"),
    (r"windows/src/(MainWindow|Pages)\.cs", "launcher menu store settings links look"),
    (r"windows/src/(Theme|Glass|Ui|Motion)\.cs", "look menu taskbar launcher account"),
    (r"windows/src/(Ring|Toast)\.cs", "store install account"),
    (r"windows/src/(Model|Trust|Store|PackageApp|WindowsPart)\.cs", "launcher menu store install account links itself"),
    (r"windows/src/(Installer|Installing|FolderApp|SetupApp)\.cs|windows/test/Sample\.cs", "install itself links"),
    (r"windows/src/(Account|AccountPage|AskWindow)\.cs|windows/test/Client\.cs|cloud/.*", "account links"),
    (r"windows/src/Broker\.cs", "account links"),
    (r"windows/src/Qr\.cs", "settings store"),
    (r"windows/src/(AiForApps|AiLine|AiLock|AiPage|Relay)\.cs", "account settings"),
    (r"windows/test/(ai\.py|AiHooks\.cs|AiClient\.cs|FakeRelay\.cs)", "settings"),
    (r"server/.*|tools/(publish\.py|Sign\.java)", "store install itself"),
    (r"app/.*|docs/.*|store/.*|skill/.*|.*\.md|LICENSE|gradle.*|settings\.gradle\.kts|build\.gradle\.kts|deploy/.*|windows/build\.py|\.gitignore|\.gitattributes", ""),  # nothing here tests these
]
AI = r"windows/src/(Ai\w+|Relay|Broker)\.cs|windows/test/(ai\.py|AiHooks\.cs|AiClient\.cs|FakeRelay\.cs)"

o = argparse.ArgumentParser(); o.add_argument("--shots", type=Path); o.add_argument("--only"); o.add_argument("--changed", action="store_true"); o.add_argument("--list", action="store_true")
o.add_argument("--jobs", type=int, default=max(2, min(10, (os.cpu_count() or 4) // 2))); o.add_argument("--part", help=argparse.SUPPRESS); o.add_argument("--shared", type=Path, help=argparse.SUPPRESS); o = o.parse_args()

def quiet_run(args, env=None, **kw):
    r = subprocess.run([str(a) for a in args], capture_output=True, text=True, encoding="utf-8", errors="replace", env=env, **kw)
    if r.returncode: raise SystemExit(f"{args}\n{r.stdout}{r.stderr}")
    return r.stdout

def picked():
    """The groups asked for, or None for everything."""
    if o.only:
        names = [g.strip() for g in o.only.split(",") if g.strip()]; wrong = [g for g in names if g not in GROUPS]
        if wrong or not names: sys.exit(f"No group {', '.join(wrong) or 'given'}. There are: {', '.join(GROUPS)}")
        return names
    if not o.changed: return None
    git = lambda *a: quiet_run(["git", "-C", REPO, "-c", "core.quotepath=off", *a]).splitlines()
    now = sorted({*git("diff", "--name-only", "HEAD"), *git("ls-files", "--others", "--exclude-standard")}); where = "since the last commit"; span = ["HEAD"]
    if not now: now, where, span = git("diff", "--name-only", "HEAD~1", "HEAD"), "in the last commit", ["HEAD~1", "HEAD"]
    groups = set(); print(f"Changed {where}:")
    for f in now:
        if f == "windows/MyApps.csproj" and all("<Version>" in l for l in git("diff", "-U0", *span, "--", f) if re.match(r"[+-](?![+-])", l)): of = ""  # only a new number
        else: of = next((g for p, g in FILES if re.fullmatch(p, f)), None)
        print(f"  {f}: {'everything' if of is None else of or 'nothing to test here'}"); groups |= set(GROUPS if of is None else of.split())
    if any(re.fullmatch(AI, f) for f in now): print("  Also run test/ai.py: it tests the AI for apps.")
    if groups == set(GROUPS): return None
    return [g for g in GROUPS if g in groups]

if o.list and not o.changed and not o.only:
    for g, (about, parts, screens) in GROUPS.items(): print(f"{g:9} {about}\n{'':9} parts: {', '.join(parts)}{'; screens: ' + ', '.join(screens) if screens else ''}")
    sys.exit()

# ---------------------------------------------------------------- All parts, side by side
def make_shared(shared):
    """What every part needs, once: the store in three versions, a signing key, wallpapers."""
    (shared / "keys").mkdir(); (shared / "keys/myapps-release.password").write_text("only-for-this-test"); jks = shared / "keys/myapps-release.jks"; kt = JBR / "bin/keytool.exe"
    def key():
        quiet_run([kt, "-genkeypair", "-keystore", jks, "-storetype", "PKCS12", "-alias", "myapps", "-keyalg", "RSA", "-keysize", "2048", "-validity", "10", "-dname", "CN=Test", "-storepass", "only-for-this-test"])
        quiet_run([kt, "-exportcert", "-rfc", "-keystore", jks, "-alias", "myapps", "-storepass", "only-for-this-test", "-file", shared / "test.pem"])
    def build(version):  # each in its own folder, also what is left between the steps: another build may run at the same time
        quiet_run(["dotnet", "build", WIN, "-c", "Test", "-v", "q", "--nologo", f"-p:Version={version}", f"-p:OutputPath={shared / ('store-' + version)}/", f"-p:IntermediateOutputPath={shared / ('obj-' + version)}/"])
    def paper(name, own, top, low):  # Two wallpapers, a dark and a light one; the blur stands in for the one Windows makes on a real screen.
        from PIL import ImageFilter; walls = shared / "walls"; p = Path.home() / "Designs/calm-wallpapers/png" / own
        if p.exists(): i = Image.open(p).convert("RGB").resize((1600, 900), Image.LANCZOS)
        else: i = Image.new("RGB", (1, 2)); i.putpixel((0, 0), top); i.putpixel((0, 1), low); i = i.resize((1600, 900), Image.BICUBIC)
        i.save(walls / f"{name}.png"); i.filter(ImageFilter.GaussianBlur(46)).save(walls / f"{name}-blur.png")
    (shared / "walls").mkdir(); versions = ["1.0.0"] + (["1.1.0", "1.2.0"] if "itself" in parts else [])
    with ThreadPoolExecutor() as pool:
        for f in [pool.submit(key), *(pool.submit(build, v) for v in versions), pool.submit(paper, "dark", "01 Lavender night.png", (43, 29, 87), (150, 120, 170)), pool.submit(paper, "light", "04 Sage morning.png", (250, 246, 235), (150, 190, 225))]: f.result()

def remove(folder):
    for _ in range(20):  # a program that was just ended holds its file for a moment
        shutil.rmtree(folder, ignore_errors=True)
        if not folder.exists(): return
        time.sleep(.25)

if not o.part:
    groups = picked(); begin = time.time()
    if o.changed and groups == []: print("Nothing to test."); sys.exit()
    parts = [p for p in PARTS if groups is None or any(p in GROUPS[g][1] for g in groups)]
    if "menu" in parts: parts = [p for p in parts if p != "bar"]  # the menu's part does the same checks
    screens = [s for s in SCREENS if o.shots and (groups is None or any(s in GROUPS[g][2] for g in groups))]
    if o.list: print("Would run:", ", ".join(groups or ["everything"]), "| parts:", ", ".join(parts)); sys.exit()
    if o.shots: o.shots.mkdir(parents=True, exist_ok=True)
    shared = Path(tempfile.mkdtemp(prefix="myapps-test-")); passed, failed, times = 0, [], {}
    def one(part):
        t = time.time(); r = subprocess.run([sys.executable, str(Path(__file__).resolve()), "--part", part, "--shared", str(shared), *(["--shots", str(o.shots.resolve())] if o.shots else [])], stdin=subprocess.DEVNULL, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, encoding="utf-8", errors="replace"); return part, r, time.time() - t
    try:
        make_shared(shared); print(f"Built in {time.time() - begin:.0f} s", flush=True); drawn = 0
        with ThreadPoolExecutor(o.jobs) as pool:
            for f in as_completed([pool.submit(one, p) for p in ["shots-" + s for s in screens] + parts]):
                part, r, took = f.result(); times[part] = took; said = r.stdout.strip().split("\n"); good = r.returncode == 0 and re.fullmatch(r"= \d+", said[-1])
                if good: passed += int(said.pop()[2:]); drawn += part.startswith("shots-")
                else: failed.append(part)
                print(f"\n{part}, {took:.0f} s{'' if good else ': FAILED'}\n" + "\n".join(said), flush=True)
        if screens and drawn == len(screens): passed += 1; print("\nok every screen was drawn, and every control has a name")
    finally: remove(shared)
    print("\n" + ", ".join(f"{p} {t:.0f}" for p, t in sorted(times.items(), key=lambda x: -x[1])) + " seconds")
    if failed: sys.exit(f"{passed} checks passed. FAILED: {', '.join(failed)}. Alone: --only {','.join(next((g for g in GROUPS if p in GROUPS[g][1] or p[6:] in GROUPS[g][2]), '') for p in failed)}")
    print(f"{passed} checks passed in {time.time() - begin:.0f} s"); sys.exit()

# ---------------------------------------------------------------- One part, with a world of its own
work = o.shared / o.part; work.mkdir(); root = work / f"{o.shared.name[12:]}-{o.part}"; root.mkdir(); programs = root / "Local/Programs"
KEY = rf"Software\MyAppsTest\{root.name}"; EVENTS = rf"Local\MyApps.Test.{root.name}."  # the store takes these names from the folder
env = {**os.environ, "MYAPPS_TEST_ROOT": str(root), "MYAPPS_KEYS": str(o.shared / "keys"), "MYAPPS_TEST_CERT": str(o.shared / "test.pem"), "MYAPPS_TEST_WALLS": str(o.shared / "walls")}
passed = n = 0; server = cloud = None
store_of = lambda version: o.shared / f"store-{version}/MyApps.exe"; tests, newer = store_of("1.0.0"), store_of("1.1.0")
A, B, S, F, C, M = "com.test.alpha", "com.test.beta", "com.test.selfie", "com.test.folda", "com.arafeh.clipvault", "com.arafeh.myapps"
alpha, beta, clip, me = (programs / p for p in ("Alpha/Alpha.exe", "Beta/Beta.exe", "ClipVault/ClipVault.exe", "MyApps/MyApps.exe"))

def run(args, **kw): return quiet_run(args, env, **kw)
def start(*args): subprocess.run([str(a) for a in args], env=env, timeout=60, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, check=True)  # no pipe: what it leaves running would hold it
def open_app(exe): subprocess.Popen([str(exe)], env=env, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
def check(what, ok, more=""):
    global passed
    if not ok: raise AssertionError(f"{what}: {more}")
    passed += 1; print("ok", what)
def until(what, f, seconds=15):
    end = time.time() + seconds
    while not f():
        if time.time() > end: raise AssertionError(f"Waited for: {what}")
        time.sleep(.05)
def wait(what, f, seconds=15): until(what, f, seconds); check(what, True)

def sample(name, version, kind=""):
    d = work / "samples" / f"{name}-{version}"; d.mkdir(parents=True); (d / "v.cs").write_text(f'static class V {{ public const string Is = "{version}.0"; }}')
    run([CSC, "/nologo", "/target:winexe", f"/out:{d / (name + '.exe')}", *(["/define:" + kind] if kind else []), HERE / "Sample.cs", d / "v.cs"]); return d / f"{name}.exe"

def publish(package, name, exe, install, path, notes="Small fixes.", color="#2B2F47", tagline="A sample", category="Tools", art=None, minOs=18362, day=0, description=None, only_pack=False, **more):
    """Through the real publish.py, up to the point where it would send."""
    global n; n += 1; p = work / f"project-{n}"; (p / "store").mkdir(parents=True); (shutil.copytree if exe.is_dir() else shutil.copy)(exe, p / exe.name)
    (p / "store/store.json").write_text(json.dumps({"name": name, "tagline": tagline, "description": description or f"{name} is a sample.", "category": category, "color": color, "package": package,
        "windows": {"folder" if exe.is_dir() else "exe": exe.name, **more, "install": install, "path": path, "minOs": minOs}}), encoding="utf-8")
    pictures(p / "store", art, color)
    if art == "clipvault": [Image.new("RGB", (1200, 780), c).save(p / f"store/windows-shot-{i}.png") for i, c in enumerate(("#BACDEB", "#9CCBB4"))]
    keep = work / f"sent-{n}"
    run([sys.executable, REPO / "tools/publish.py", p, "--notes", notes, "--check", "--keep", keep])
    if only_pack: return keep
    return tell("publish", **{"from": keep, "day": day})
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

k32, u32 = ctypes.WinDLL("kernel32"), ctypes.WinDLL("user32"); k32.OpenProcess.restype = ctypes.c_void_p
def started(exe):
    """The ids of the running copies of this very file."""
    ids = (ctypes.c_uint32 * 8192)(); size = ctypes.c_uint32(); k32.K32EnumProcesses(ids, ctypes.sizeof(ids), ctypes.byref(size)); found = []; name = ctypes.create_unicode_buffer(1024)
    for i in ids[:size.value // 4]:
        h = k32.OpenProcess(0x1000, False, i)
        if not h: continue
        long = ctypes.c_uint32(1024)
        if k32.QueryFullProcessImageNameW(ctypes.c_void_p(h), 0, name, ctypes.byref(long)) and name.value.lower() == str(exe).lower(): found.append(i)
        k32.CloseHandle(ctypes.c_void_p(h))
    return sorted(found)
def has_window(exe):
    ids = started(exe); found = []
    def look(w, _):
        i = ctypes.c_uint32(); u32.GetWindowThreadProcessId(ctypes.c_void_p(w), ctypes.byref(i))
        if i.value in ids and u32.IsWindowVisible(ctypes.c_void_p(w)): found.append(w)
        return True
    u32.EnumWindows(ctypes.WINFUNCTYPE(ctypes.c_bool, ctypes.c_void_p, ctypes.c_void_p)(look), None); return bool(found)
def value(sub, name):
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, KEY + sub) as k: return winreg.QueryValueEx(k, name)[0]
    except OSError: return None
def signal(name):
    import ctypes; k = ctypes.windll.kernel32; k.OpenEventW.restype = ctypes.c_void_p; h = k.OpenEventW(2, False, EVENTS + name)
    if h: k.SetEvent(ctypes.c_void_p(h)); k.CloseHandle(ctypes.c_void_p(h))
    return bool(h)

beside = lambda: [f.name for f in programs.glob("~*")]
def folder(version, **files):
    d = work / "folders" / version; (d / "lib/deep").mkdir(parents=True); shutil.copy(sample("Folda", version), d); shutil.copy(sample("Helper", version), d / "lib"); (d / "lib/deep/größe.txt").write_text(version, encoding="utf-8")
    for name, text in files.items(): (d / name.replace("__", ".")).write_text(text)
    return d
home = programs / "Folda"; folda = home / "Folda.exe"; tree = lambda: sorted(f.relative_to(home).as_posix() for f in home.rglob("*") if f.is_file())

def three_apps():
    """Alpha is up to date, Beta has an update, Selfie installed itself."""
    publish(A, "Alpha: one?", sample("Alpha", "1.3.0"), "copy", "Alpha/Alpha.exe"); publish(B, "Beta", sample("Beta", "1.0.0", "WINDOW"), "copy", "Beta/Beta.exe"); publish(S, "Selfie", sample("Selfie", "1.2.3", "SELF"), "self", "Selfie/Selfie.exe")
    for a in (A, B, S): t = do("install", a); assert "UpToDate" in t, t
    publish(B, "Beta", sample("Beta", "2.0.0", "WINDOW"), "copy", "Beta/Beta.exe")
def make_client():
    client = work / "ClipVault.exe"; run([CSC, "-nologo", "-langversion:5", f"-out:{client}", "-r:System.Security.dll", "-r:System.Web.Extensions.dll", SDK, HERE / "Client.cs"]); return client
def start_cloud():
    global cloud
    cloud = subprocess.Popen(["node", str(REPO / "cloud/test/sdk-windows/serve.js")], stdout=subprocess.PIPE, text=True); at = json.loads(cloud.stdout.readline()); env["MYAPPS_TEST_CLOUD"], env["MYAPPS_TEST_CLOUD_CONTROL"] = at["server"], at["control"]
def clipvault():
    """The account server, and ClipVault from the store: a small app with the real SDK."""
    start_cloud(); client = make_client(); publish(C, "ClipVault", client, "copy", "ClipVault/ClipVault.exe", color="#2B2F47", art="clipvault"); t = do("install", C); assert "UpToDate" in t, t; return client
def my_apps_runs():
    start(tests, "--background"); until("My Apps runs", lambda: started(me)); until("it is ready", lambda: signal("Show"))
    sid = subprocess.run(["powershell", "-NoProfile", "-Command", "[Security.Principal.WindowsIdentity]::GetCurrent().User.Value"], capture_output=True, text=True).stdout.strip(); env["MYAPPS_TEST_PIPE"] = f"MyApps.{sid}.test.{root.name}"
def ask(exe, how, *play, package=C):
    """ClipVault asks My Apps for something; play is who is at the PC and what they press."""
    (root / "play.txt").write_text("\n".join(play)); out = work / "client.txt"; out.unlink(missing_ok=True); subprocess.run([str(exe), str(out), package, how], env=env, timeout=60); return out.read_text() if out.exists() else "no answer"

K, family = "com.arafeh.crew", "Packed_mapw9x6gtp3hc"; shown = lambda: (root / "shown.txt").read_text().split("\n") if (root / "shown.txt").exists() else []
def packed_app():
    """An app in a Windows package, from its own page. Making a real one here needs admin rights: packaged.txt stands in for what Windows would say."""
    global n
    n += 1; p = work / f"project-{n}"; (p / "store").mkdir(parents=True); pictures(p / "store", None, "#2B2F47")
    about = dict(name="Packed", tagline="A sample", description="Packed is a sample.", category="Tools", color="#2B2F47", package=K, windows=dict(install="package", path="ClipVault.exe", family=family, app="App", get="https://github.com/me/packed#get", version="1.2.360", minOs=18362))
    (p / "store/store.json").write_text(json.dumps(about), encoding="utf-8"); keep = work / f"sent-{n}"; run([sys.executable, REPO / "tools/publish.py", p, "--notes", "First.", "--check", "--keep", keep]); tell("publish", **{"from": keep, "day": 0})
    return p, about, keep
def packed_here(client):
    packed = work / "WindowsApps/Packed_1.0.5.7_x64__mapw9x6gtp3hc"; (packed / "sub").mkdir(parents=True); [shutil.copy(client, d) for d in (packed, packed / "sub")]; helper = work / "Helper.exe"; shutil.copy(client, helper)
    (root / "packaged.txt").write_text("\n".join(f"{f}|{family}|{packed}|1.0.5.7" for f in (packed / "ClipVault.exe", packed / "sub/ClipVault.exe", helper)).replace("/", "\\"))
    return packed, helper

# ---- The parts
def unit():
    codes = work / "codes"; codes.mkdir(); t = store("unit", codes); check("unit tests", t.count("ok") == 5, t); print("  ", [l for l in t.splitlines() if "packages" in l][0])
    if (jsqr := os.environ.get("JSQR")): # the folder of the npm package jsqr
        print(run(["node", HERE / "read-codes.cjs", jsqr, codes]).strip()); check("scan codes", True)
    else: print("-- scan codes not decoded: set JSQR to the folder of the npm package jsqr")

def copy():
    # the store puts the program in place
    a10, a11 = sample("Alpha", "1.0.0"), sample("Alpha", "1.1.0")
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
    publish(A, "Alpha: one?", (lambda d: (d.mkdir(), shutil.copy(sample("Alpha", "1.2.0"), d), d)[2])(work / "alpha-folder"), "folder", "Alpha/Alpha.exe")
    t = do("install", A); check("an app that was one file becomes a folder", "UpToDate 1002000" in t and (alpha.parent / "mine.txt").read_text() == "keep" and not beside(), t)

def close():
    # A window that stays open is never forced to close
    publish(B, "Beta", sample("Beta", "1.0.0", "WINDOW"), "copy", "Beta/Beta.exe"); do("install", B)
    subprocess.Popen([str(beta)], env=env); until("its window", lambda: has_window(beta)); (beta.parent / "stubborn").write_text(""); publish(B, "Beta", sample("Beta", "2.0.0", "WINDOW"), "copy", "Beta/Beta.exe"); was = started(beta)
    t = do("install", B); check("an app that will not close is left alone", "said Close Beta, then try again." in t and "UpdateReady 1000000" in t and started(beta) == was and was, t)

def quiet():
    # self: the download installs itself
    selfie = programs / "Selfie/Selfie.exe"; publish(S, "Selfie", sample("Selfie", "1.0.0", "SELF"), "self", "Selfie/Selfie.exe")
    t = do("install", S); check("an app that installs itself", "UpToDate 1000000" in t and (root / "selfie.txt").read_text() == "1.0.0.0\n", t)
    publish(S, "Selfie", sample("Selfie", "1.2.3", "SELF"), "self", "Selfie/Selfie.exe")
    tell("file", p=S, how="change"); t = do("install", S); check("a tampered installer never runs", "damaged" in t and (root / "selfie.txt").read_text() == "1.0.0.0\n", t); tell("file", p=S, how="restore")

    G = "com.test.gone"; publish(G, "Gone", sample("Gone", "1.0.0"), "self", "Gone/Gone.exe", minOs=99999); t = do("list", G); check("an app for a newer Windows is not offered", "NeedsNewerWindows" in t, t); tell("drop", p=G)
    tell("slow"); G = "com.test.slow"; publish(G, "Slow", sample("Slow", "1.0.0"), "copy", "Slow/Slow.exe"); t = do("cancel", G); check("cancel stops the download", "NotInstalled" in t and "left 0" in t and "said" not in t and not (programs / "Slow").exists(), t); tell("fast"); tell("drop", p=G)

    publish(B, "Beta", sample("Beta", "1.0.0", "WINDOW"), "copy", "Beta/Beta.exe"); do("install", B); open_app(beta); until("its window", lambda: has_window(beta)); publish(B, "Beta", sample("Beta", "2.0.0", "WINDOW"), "copy", "Beta/Beta.exe"); do("list", B)  # the store reads its list again
    # Quiet updates: Selfie is ready and not running, Beta has its window open
    t = store("tick"); check("no updates while someone is at the PC", f"busy {B},{S}" in t, t); check("no updates when switched off", f"off {B},{S}" in t, t); check("updates while nobody is there, but not an open app", f"idle {B}\n" in t and "said" not in t, t)

def folder_app():
    # the store unpacks a whole folder and swaps it
    f1 = folder("1.0.0", old__dll="gone later", readonly__txt="1"); os.chmod(f1 / "readonly.txt", 0o444); publish(F, "Folda", f1, "folder", "Folda/Folda.exe")
    t = do("install", F); base = [".myapps", "Folda.exe", "lib/Helper.exe", "lib/deep/größe.txt"]
    check("a folder app", "UpToDate 1000000" in t and tree() == sorted(base + ["old.dll", "readonly.txt"]) and "left 0" in t and not beside() and (root / "StartMenu/Folda.lnk").exists(), (t, tree()))
    (home / "saves").mkdir(); (home / "saves/one.sav").write_text("mine"); (home / "lib/mine.cfg").write_text("mine"); (home / "new.txt").write_text("mine"); outside = work / "outside"; outside.mkdir(); (outside / "far.txt").write_text("far")
    subprocess.run(["cmd", "/c", "mklink", "/J", str(home / "link"), str(outside)], capture_output=True, check=True)
    subprocess.Popen([str(folda)], env=env); subprocess.Popen([str(home / "lib/Helper.exe")], env=env); wait("it and its helper run", lambda: started(folda) and started(home / "lib/Helper.exe")); was = started(folda)
    publish(F, "Folda", folder("1.1.0", new__txt="the app's"), "folder", "Folda/Folda.exe"); same = tree()
    tell("file", p=F, how="change"); t = do("install", F); check("a tampered zip is refused, and nothing changed", "damaged" in t and tree() == same and started(folda) == was and not beside(), t); tell("file", p=F, how="restore")
    t = do("install", F); check("a folder app updates, and files the new version dropped are gone", "UpToDate 1001000" in t and "said" not in t and not (home / "old.dll").exists() and not (home / "readonly.txt").exists() and (home / "lib/deep/größe.txt").read_text() == "1.1.0" and not beside(), (t, tree(), beside()))
    check("what the person made is still there", (home / "saves/one.sav").read_text() == (home / "lib/mine.cfg").read_text() == (home / "new.txt.mine").read_text() == "mine" and (home / "new.txt").read_text() == "the app's" and (home / "link/far.txt").read_text() == "far", tree())
    check("it runs again, the old helper does not", len(started(folda)) == 1 and started(folda) != was and not started(home / "lib/Helper.exe"))
    os.rename(home / "lib/Helper.exe", work / "taken.exe"); t = do("list", F); check("a missing program file: Install is offered", "NotInstalled" in t, t); t = do("install", F); check("and it repairs the app", "UpToDate 1001000" in t and (home / "lib/Helper.exe").exists() and (home / "saves/one.sav").exists(), t)
    publish(F, "Folda", folder("1.2.0"), "folder", "Folda/Folda.exe"); held = open(home / "lib/deep/größe.txt"); t = do("install", F); check("a file held open by another program: the old version stays whole", "said Close Folda, then try again." in t and "UpdateReady 1001000" in t and (home / "saves/one.sav").exists() and not beside(), (t, beside())); held.close()
    # The PC was switched off in the middle: first before the new folder was in place, then before the person's files were moved.
    os.rename(home, programs / "~Folda.myapps-old"); (programs / "~Folda.myapps-new").mkdir(); (programs / "~Folda.myapps-new/half.txt").write_text(""); t = do("list", F); check("after a stop in the middle the old version is back", "UpdateReady 1001000" in t and (home / "saves/one.sav").exists() and not beside(), (t, beside()))
    os.rename(home, programs / "~Folda.myapps-old"); shutil.copytree(work / "folders/1.2.0", home); (home / ".myapps").write_text("myapps 1\n1001500\n1.1.500\n9\nFolda.exe\nlib\\Helper.exe\nlib\\deep\\größe.txt\n", encoding="utf-8"); t = do("list", F); check("a stop at the end is finished", (home / "saves/one.sav").exists() and (home / "lib/mine.cfg").exists() and not beside() and (outside / "far.txt").exists(), (t, tree(), beside()))
    t = do("install", F); check("and it still updates", "UpToDate 1002000" in t, t)
    t = do("uninstall", F); check("uninstall leaves only what the person made", "NotInstalled" in t and set(tree()) >= {"saves/one.sav", "lib/mine.cfg"} and not folda.exists() and not (home / "lib/deep").exists() and not (home / ".myapps").exists() and (outside / "far.txt").exists() and not (root / "StartMenu/Folda.lnk").exists(), (t, tree()))

def zips():
    for bad in ("../escaped.txt", "a/../../escaped.txt", "C:/escaped.txt", "/escaped.txt", "a:b.txt", ".myapps"): # signed, so only the publisher could do this; refused all the same
        import zipfile
        k = publish(F, "Folda", folder(f"9.{n}.0"), "folder", "Folda/Folda.exe", only_pack=True); z = k / "app.zip"
        with zipfile.ZipFile(z, "a") as q: q.writestr(bad, "x")
        m = json.loads((k / "manifest.json").read_text(encoding="utf-8")); import hashlib; sha = hashlib.sha256(z.read_bytes()).hexdigest(); m["signed"] = m["signed"].replace(m["sha256"], sha); m["sha256"] = sha; (work / "s.txt").write_text(m["signed"], encoding="utf-8", newline="\n")
        m["signature"] = run([JBR / "bin/java", REPO / "tools/Sign.java", o.shared / "keys/myapps-release.jks", o.shared / "keys/myapps-release.password", "myapps", work / "s.txt"]).split()[1]; (k / "manifest.json").write_text(json.dumps(m), encoding="utf-8"); tell("publish", **{"from": k, "day": 0})
        t = do("install", F); check(f"a zip with {bad} is refused", "damaged" in t and not list(work.rglob("escaped.txt")) and not beside() and not folda.exists(), t)
        tell("drop", p=F)
    secret = work / "secret"; secret.mkdir(); shutil.copy(sample("Folda", "8.0.0"), secret); (secret / ".env").write_text("x")
    try: publish(F, "Folda", secret, "folder", "Folda/Folda.exe"); private = "it was sent"
    except SystemExit as e: private = str(e)
    check("a private file stops the publish", ".env looks private" in private, private)

def setup():
    # setup: the app's own installer
    T = "com.test.tool"; tool = root / "ProgramFiles/Tool/bin/Tool.exe"; kw = dict(uninstall="Tool_is1", arguments="/quiet"); said = lambda: (root / "tool.txt").read_text().split("\n")
    publish(T, "Tool", sample("Tool", "1.0.0", "SETUP"), "setup", "ProgramFiles/Tool/bin/Tool.exe", version="1.0", **kw); t = do("install", T); check("an app with an installer", "UpToDate 1000000" in t and "said" not in t and tool.exists() and "left 0" in t, t)
    subprocess.Popen([str(tool)], env=env); wait("it runs", lambda: started(tool)); was = started(tool); publish(T, "Tool", sample("Tool", "1.1.0", "SETUP"), "setup", "ProgramFiles/Tool/bin/Tool.exe", version="1.1", **kw)
    tell("file", p=T, how="change"); k = len(said()); t = do("install", T); check("a tampered setup never runs", "damaged" in t and len(said()) == k and started(tool) == was, t); tell("file", p=T, how="restore")
    t = do("install", T); check("its update closes it and starts it again", "UpToDate 1001000" in t and len(started(tool)) == 1 and started(tool) != was, t)
    publish(T, "Tool", sample("Tool", "1.2.0", "SETUP"), "setup", "ProgramFiles/Tool/bin/Tool.exe", version="1.2", uninstall="Tool_is1", arguments="/no"); t = do("install", T); check("an installer that gives up is reported", "said Tool was not installed." in t and "UpdateReady 1001000" in t, t); tell("drop", p=T)
    t = do("uninstall", T); check("its own uninstaller removes it", "NotInstalled" in t and "said" not in t and not tool.exists(), t); wait("and takes itself off Windows' list", lambda: value(r"\Uninstall\Tool_is1", "DisplayVersion") is None)
    msis = sorted((Path(os.environ["WINDIR"]) / "Installer").glob("*.msi"), key=lambda f: f.stat().st_size)[:1]
    if msis: # only read, never run
        import importlib.util; spec = importlib.util.spec_from_file_location("publish_tool", REPO / "tools/publish.py"); tool_py = importlib.util.module_from_spec(spec); spec.loader.exec_module(tool_py); v, c = tool_py.read_msi(msis[0]); check("the version and code of an .msi", v[0].isdigit() and c.startswith("{") and len(c) == 38, (v, c))

def rules():
    t = store("launcher-unit", work); check("which entries are apps, and where the button goes", t.count("ok ") == 9, t); print("  ", [l for l in t.splitlines() if "contrast" in l][0])

def launcher():
    # Every app of the PC, pins and the menu. The list is made up, and what would be opened is only written down.
    three_apps()
    (root / "start.txt").write_text("\n".join([f"alpha|Alpha one|{alpha}||", r"word|Word|C:\W\word.exe|||900", r"chrome|Chrome|C:\C\chrome.exe|||300", r"Paint_mapw9x6gtp3hc!App|Paint|||C:\Program Files\WindowsApps\Paint_1.2.0.0_x64__mapw9x6gtp3hc", r"zorb|Zorb|C:\Z\zorb.exe||", r"prompt|Prompt for X|C:\Windows\System32\cmd.exe|/k x.bat|", r"un|Uninstall Zorb|C:\Z\unins000.exe||"]))
    t = store("launcher"); check("one click, pins, hiding, details, search and the menu", t.count("ok ") == 13 and "keyboard True" in t, t)

def menu():
    three_apps()
    t = store("recent"); check("the last opened apps, removed for good, without games, and nobody waits for a movement", t.count("ok ") == 14 and "keys True" in t and "list True" in t, t)

def move():
    three_apps()
    (root / "start.txt").write_text("\n".join([rf"{n.lower()}|{n}|C:\{n}\{n}.exe|||{900 - i}" for i, n in enumerate(["Word", "Chrome", "Paint", "Zorb", "Notes", "Excel", "Fox"])]))
    t = store("move"); check("apps put in another order: dragged, with the keys, kept, and an old settings file", t.count("ok ") == 8 and "keys True" in t, t)

def bar():
    # A part of "menu" too: only without that one is it a check of its own.
    t = store("bar"); check("the sign on the taskbar, its button, and the menu under it", t.count("ok ") >= 3 and "ok the menu stays under the taskbar" in t, t)

def uninstall():
    publish(A, "Alpha: one?", sample("Alpha", "1.3.0"), "copy", "Alpha/Alpha.exe"); publish(B, "Beta", sample("Beta", "1.0.0", "WINDOW"), "copy", "Beta/Beta.exe"); do("install", A); do("install", B); (alpha.parent / "mine.txt").write_text("keep"); open_app(beta); until("its window", lambda: has_window(beta))
    # Uninstall
    with winreg.CreateKey(winreg.HKEY_CURRENT_USER, KEY + r"\Run") as k: winreg.SetValueEx(k, "Alpha", 0, 1, f'"{alpha}" --background'); winreg.SetValueEx(k, "Other", 0, 1, '"C:\\Other\\Other.exe"')
    with winreg.CreateKey(winreg.HKEY_CURRENT_USER, KEY + r"\Uninstall\Alpha") as k: winreg.SetValueEx(k, "UninstallString", 0, 1, f'"{alpha}" --uninstall')
    t = do("uninstall", A); check("uninstall", "NotInstalled" in t and not alpha.exists() and not started(alpha), t); check("what the person made stays", (alpha.parent / "mine.txt").exists())
    check("its shortcut, start entry and list entry are gone, others stay", not (root / "StartMenu/Alpha one.lnk").exists() and value(r"\Run", "Alpha") is None and value(r"\Uninstall\Alpha", "UninstallString") is None and value(r"\Run", "Other"))
    t = do("uninstall", B); check("uninstall closes the window first and removes the empty folder", "NotInstalled" in t and not beta.parent.exists(), t)

def account():
    # every screen, against the real account server
    clipvault()
    pictures_to = work / "account"; pictures_to.mkdir()
    try: t = store("account", pictures_to)
    finally:
        if o.shots: o.shots.mkdir(parents=True, exist_ok=True); [shutil.copy(f, o.shots) for f in pictures_to.iterdir()]
    check("the account screens", t.count("ok") == 5, t)

def package():
    p, about, keep = packed_app()
    check("nothing but a link is sent", (keep / "app.url").read_text() == "[InternetShortcut]\nURL=https://github.com/me/packed#get\n", (keep / "app.url").read_text())
    for k, bad in (("family", "Packed"), ("get", "http://x.y"), ("path", "../x.exe"), ("app", "a b"), ("version", None)):
        (p / "store/store.json").write_text(json.dumps({**about, "windows": {**about["windows"], k: bad}}), encoding="utf-8"); r = subprocess.run([sys.executable, REPO / "tools/publish.py", p, "--notes", "x", "--check"], capture_output=True, text=True, env=env); check(f"a wrong {k} stops the publish", r.returncode and f"windows.{k}" in r.stderr, r.stderr)
    t = do("list", K); check("a package that is not here", "NotInstalled" in t, t); t = do("install", K); check("the store never installs one", "NotInstalled" in t and "said" not in t and not shown(), t); do("get", K); check("Get opens its signed page", shown()[-2:] == ["https://github.com/me/packed#get", ""], shown())
    packed_here(make_client())
    t = do("list", K); check("installed from its own page, an older version: known, and never an update", "UpToDate 1000005" in t, t); do("open", K); check("Open starts it by its family", shown()[-2] == rf"shell:AppsFolder\{family}!App", shown()); t = do("uninstall", K); check("and the store never removes one", "UpToDate 1000005" in t, t)

def make_msix(version, name="Packed", subject="CN=Tester"):
    """A real package, signed by a throwaway certificate. Nothing here installs it for real: the test build only notes what it would do."""
    d = work / f"msix-{version}-{name}"; d.mkdir(); shutil.copy(make_client(), d / "ClipVault.exe"); shutil.copy(REPO / "server/web/icon.png", d / "logo.png")
    (d / "AppxManifest.xml").write_text(f'''<?xml version="1.0" encoding="utf-8"?><Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10" xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10" xmlns:rescap="http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities"><Identity Name="{name}" Publisher="{subject}" Version="{version}" ProcessorArchitecture="x64"/><Properties><DisplayName>Packed</DisplayName><PublisherDisplayName>Tester</PublisherDisplayName><Logo>logo.png</Logo></Properties><Dependencies><TargetDeviceFamily Name="Windows.Desktop" MinVersion="10.0.18362.0" MaxVersionTested="10.0.26100.0"/></Dependencies><Resources><Resource Language="en-us"/></Resources><Applications><Application Id="App" Executable="ClipVault.exe" EntryPoint="Windows.FullTrustApplication"><uap:VisualElements DisplayName="Packed" Description="A sample" BackgroundColor="transparent" Square150x150Logo="logo.png" Square44x44Logo="logo.png"/></Application></Applications><Capabilities><rescap:Capability Name="runFullTrust"/></Capabilities></Package>''', encoding="utf-8")
    out = work / f"{d.name}.msix"; run([sdk_tool("makeappx"), "pack", "/o", "/d", d, "/p", out]); run([sdk_tool("signtool"), "sign", "/fd", "SHA256", "/f", work / "msix.pfx", "/p", "x", out]); return out
def sdk_tool(name): return sorted((Path.home() / ".nuget/packages/microsoft.windows.sdk.buildtools").glob(f"*/bin/*/x64/{name}.exe"))[-1]

def msix():
    """An app in a Windows package that the store installs and updates."""
    if not (work / "msix.pfx").exists():
        run(["powershell", "-NoProfile", "-Command", f"$k=[Security.Cryptography.RSA]::Create(2048); $r=[Security.Cryptography.X509Certificates.CertificateRequest]::new('CN=Tester',$k,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pkcs1); $e=New-Object Security.Cryptography.OidCollection; [void]$e.Add((New-Object Security.Cryptography.Oid '1.3.6.1.5.5.7.3.3')); $r.CertificateExtensions.Add([Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension]::new($e,$false)); $c=$r.CreateSelfSigned([DateTimeOffset]::Now.AddDays(-1),[DateTimeOffset]::Now.AddDays(9)); [IO.File]::WriteAllBytes('{work / 'msix.pfx'}',$c.Export('Pfx','x')); [IO.File]::WriteAllBytes('{work / 'app.cer'}',$c.Export('Cert'))"])
    sys.path.insert(0, str(REPO / "tools")); import publish as tool; own = f"Packed_{tool.publisher_id('CN=Tester')}"; check("the family is made as Windows makes it", tool.publisher_id("CN=Crew") == "mapw9x6gtp3hc", tool.publisher_id("CN=Crew"))
    p = work / "project-msix"; (p / "store").mkdir(parents=True); pictures(p / "store", None, "#2B2F47"); needs = ["dotnet-desktop-8", "windows-app-runtime-1.8"]
    about = dict(name="Packed", tagline="A sample", description="Packed is a sample.", category="Tools", color="#2B2F47", package=K, windows=dict(install="package", exe="app.msix", cert="app.cer", path="ClipVault.exe", app="App", needs=needs, minOs=18362)); shutil.copy(work / "app.cer", p)
    def send(file, keep=None, **w):
        shutil.copy(file, p / "app.msix"); (p / "store/store.json").write_text(json.dumps({**about, "windows": {**about["windows"], **w}}), encoding="utf-8")
        return subprocess.run([sys.executable, REPO / "tools/publish.py", p, "--notes", "News.", "--check", *(["--keep", keep] if keep else [])], capture_output=True, text=True, env=env)
    v1, v2, v3 = make_msix("1.2.361.100"), make_msix("1.2.361.101"), make_msix("1.2.362.1")
    for k, bad in (("needs", ["java"]), ("app", "Other"), ("path", "Other.exe"), ("cert", "none.cer")): r = send(v1, **{k: bad}); check(f"a wrong {k} stops the publish", r.returncode and (f"windows.{k}" in r.stderr or "none.cer is missing" in r.stderr), r.stderr)
    (p / "other.cer").write_bytes((REPO / "windows/art/release.pem").read_bytes()); r = send(v1, cert="other.cer"); check("a certificate that did not sign it stops the publish", r.returncode and "not signed with" in r.stderr, r.stderr)
    def out(file): keep = work / f"sent-{file.stem}"; r = send(file, keep); assert not r.returncode, r.stderr; tell("publish", **{"from": keep, "day": 0})
    packed_app(); out(v1); (root / "says-no").write_text(""); (root / "shown.txt").unlink(missing_ok=True)
    t = do("install", K); check("without what it needs it is not installed, and says why", "NotInstalled" in t and "It needs .NET 8 from Microsoft" in t and "left 0" in t, t); [(root / n).write_text("") for n in ("Microsoft.DotNet.DesktopRuntime.8", "Microsoft.WindowsAppRuntime.1.8")]
    t = do("install", K); check("nor without permission", "NotInstalled" in t and "Windows asks for permission" in t and not any(l.startswith("put") for l in shown()), t); (root / "says-no").unlink(); (root / "Microsoft.DotNet.DesktopRuntime.8").unlink()
    code = lambda c, d: c * 65536 + d; (root / "shown.txt").unlink(); t = do("install", K); check("installed: the missing part, the certificate, the package", f"UpToDate {code(361, 100)}" in t and "left 0" in t and [l.split(" ")[0] + " " + l.split(" ")[1] for l in shown() if l] == ["run winget.exe", "run certutil.exe", "put 1.2.361.100"], (t, shown()))
    folder = work / f"WindowsApps/{own}"; folder.mkdir(parents=True); app = folder / "ClipVault.exe"; shutil.copy(sample("Packed", "1.0.0"), app); here = lambda v: (root / "packaged.txt").write_text(f"{app}|{own}|{folder}|{v}".replace("/", "\\")); here("1.2.361.100")
    out(v2); (root / "shown.txt").unlink(); t = do("install", K); check("an update that differs only in the last number, without a question", f"UpToDate {code(361, 101)}" in t and shown()[0] == "put 1.2.361.101" and len(shown()) == 2, (t, shown()))
    here("1.2.361.90"); t = do("list", K); check("a copy from somewhere else is left to that place", f"UpToDate {code(361, 101) - 1}" in t, t); here("1.2.361.101")
    out(v3); subprocess.Popen([str(app)], env=env); wait("it runs", lambda: started(app)); do("list", K); t = store("tick"); check("one that runs is not updated by itself", K in t.split("idle ")[1], t)
    my_apps_runs(); (root / "shown.txt").unlink(missing_ok=True)
    held = subprocess.Popen(["powershell", "-NoProfile", "-Command", f"$e=New-Object Threading.EventWaitHandle $false,'ManualReset','Local\\MyApps.Busy.{K}'; 'ready'; Start-Sleep 60"], stdout=subprocess.PIPE, text=True); held.stdout.readline()
    t = say({"v": 1, "want": "update", "app": K}); check("while it is working it is not closed", t.get("error") == "failed" and "still working" in t["message"] and started(app), t); held.kill(); held.wait()
    t = say({"v": 1, "want": "update", "app": K}); check("an app asks for its update", t.get("ok") and t["version"] == "1.2.362.1" and not started(app) and "put 1.2.362.1" in shown() and any("shell:AppsFolder" in l for l in shown()), (t, shown()))
    t = say({"v": 1, "want": "update", "app": K}); check("again: nothing to do", t.get("ok"), t); t = say({"v": 1, "want": "update", "app": "com.no.such"}); check("an app that is not here", t.get("error") == "unknown-app", t)
def say(what):
    """One line to the running My Apps, as another program says it."""
    with open(rf"\\.\pipe\{env['MYAPPS_TEST_PIPE']}", "r+b", buffering=0) as f:
        f.write((json.dumps(what) + "\n").encode()); got = b""
        while not got.endswith(b"\n"): got += f.read(65536)
    return json.loads(got)

def signin():
    # Another app signs in through the running My Apps
    client = clipvault(); packed_app(); packed, helper = packed_here(client); my_apps_runs()
    t = ask(client, "sign-in", "cat", "Continue with Google", "Allow"); check("a copy from somewhere else gets no key", t.startswith("unknown-app"), t); t = ask(clip, "sign-in", "cat", "Continue with Google", "Allow", package="com.stackfall.game"); check("an app can't say it is another one", t.startswith("unknown-app"), t)
    t = ask(clip, "sign-in", "cat", "Continue with Google", "Don't allow"); check("not allowed", t.startswith("cancelled"), t); t = ask(clip, "stop", "cat"); check("the app can give up", "Cancel" in t, t)
    t = ask(helper, "sign-in", "cat", "Allow", package=K); check("a program with the identity of the package but from elsewhere gets no key", t.startswith("unknown-app: My Apps does not know this copy of Packed"), t); t = ask(packed / "sub/ClipVault.exe", "sign-in", "cat", "Allow", package=K); check("nor does another program inside it", t.startswith("unknown-app"), t); t = ask(client, "sign-in", "cat", "Allow", package=K); check("nor one from no package", t.startswith("unknown-app"), t); t = ask(packed / "ClipVault.exe", "sign-in", "cat", "Allow", package=C); check("and it can't say it is another app", t.startswith("unknown-app"), t)
    t = ask(clip, "sign-in", "cat", "Allow"); check("allowed: it has the account and syncs", t == "cat Lee cat@example.com UpToDate 0", t); shutil.rmtree(work / "client", ignore_errors=True)
    t = ask(packed / "ClipVault.exe", "sign-in", "cat", "Allow", package=K); check("a packaged app signs in, though the store did not install it", t == "cat Lee cat@example.com UpToDate 0", t); shutil.rmtree(work / "client", ignore_errors=True)
    (root / "play.txt").write_text("cat\nSign it out"); urllib.request.urlopen(env["MYAPPS_TEST_CLOUD_CONTROL"] + "/phone?who=cat&name=Laptop").read(); time.sleep(.2)
    def out():
        try: return "devices" not in json.loads(urllib.request.urlopen(f"{env['MYAPPS_TEST_CLOUD_CONTROL']}/account?who=cat").read())
        except Exception as e: return False
    wait("a new device is told, and can be signed out from there", out)
    (root / "play.txt").unlink(); signal("Quit"); wait("My Apps is closed", lambda: not started(me)); t = ask(clip, "sign-in", "cat", "Allow"); check("the app starts My Apps when it is not running", t == "cat Lee cat@example.com UpToDate 0" and started(me), t); check("and can open it", ask(clip, "open") == "opened")

def links():
    clipvault(); publish(S, "Selfie", sample("Selfie", "1.2.3", "SELF"), "self", "Selfie/Selfie.exe"); my_apps_runs(); t = ask(clip, "sign-in", "cat", "Continue with Google", "Allow"); assert t.startswith("cat Lee"), t; (root / "play.txt").unlink()
    # Another app opens the page of one app, also when My Apps has to start for it
    here = root / "page.txt"; on = lambda: here.read_text() if here.exists() else ""; X = "com.test.wanted"; signal("Quit"); wait("My Apps is closed again", lambda: not started(me)); here.unlink(missing_ok=True)
    check("an app asks for a page while My Apps is closed", ask(clip, f"page {S}") == "opened"); wait("My Apps starts on that page", lambda: on() == f"store {S}")
    check("the page of an app nobody has", ask(clip, "page com.test.nobody") == "opened"); wait("shows the store", lambda: on() == "Store")
    publish(X, "Wanted", sample("Wanted", "1.0.0"), "copy", "Wanted/Wanted.exe"); ask(clip, f"page {X}"); wait("an app newer than the list is found", lambda: on() == f"store {X}"); ask(clip, f"page {S}"); wait("and another page from there", lambda: on() == f"store {S}")
    ask(clip, "open"); wait("without an app it is the account, as before", lambda: on() == "Account"); signal("Quit"); wait("closed", lambda: not started(me)); here.unlink(); tell("offline")
    ask(clip, f"page {X}"); wait("without a connection the last list still has it", lambda: on() == f"store {X}"); signal("Quit"); wait("closed once more", lambda: not started(me)); here.unlink(); [f.unlink() for f in (root / "Local/MyApps").glob("list-*.json")]
    ask(clip, f"page {X}"); wait("without a connection it says so", lambda: on() == "no list"); time.sleep(1); tell("online"); ask(clip, f"page {X}"); wait("and the page comes with the connection", lambda: on() == f"store {X}"); tell("drop", p=X)
    # ClipVault opens the page of Retouch, a folder app that is not here: from closed, from the launcher, and from another app's page
    R = "com.arafeh.retouch"; d = work / "retouch"; d.mkdir(); shutil.copy(sample("Retouch", "1.0.0"), d); (d / "lib").mkdir(); (d / "lib/a.dll").write_text("x"); publish(R, "Retouch", d, "folder", "Retouch/Retouch.exe"); signal("Quit"); wait("closed before the link to Retouch", lambda: not started(me)); here.unlink(missing_ok=True)
    ask(clip, f"page {R}"); wait("the link to Retouch opens its page while My Apps is closed", lambda: on() == f"store {R}"); signal("Quit"); wait("closed again", lambda: not started(me)); here.unlink(); subprocess.Popen([str(me)], env=env); wait("the launcher shows", lambda: on() == "Home"); ask(clip, f"page {R}"); wait("the link opens its page from the launcher", lambda: on() == f"store {R}")
    ask(clip, f"page {S}"); wait("another page", lambda: on() == f"store {S}"); ask(clip, f"page {R}"); wait("and from another page", lambda: on() == f"store {R}"); tell("drop", p=R)

def openpage():
    # MyApps.exe --app <package>, from any program
    here = root / "page.txt"; on = lambda: here.read_text() if here.exists() else ""; is_ = lambda page: lambda: on() == page
    def closed(): signal("Quit"); until("My Apps is closed", lambda: not started(me)); here.unlink(missing_ok=True)
    def stays(page): until(page, is_(page)); time.sleep(1.5); return on() == page
    publish(A, "Alpha", sample("Alpha", "1.0.0"), "copy", "Alpha/Alpha.exe"); publish(B, "Beta", sample("Beta", "1.0.0"), "copy", "Beta/Beta.exe")
    start(tests, "--app", A); wait("a download that installs itself first still opens the page", is_(f"store {A}")); closed()
    start_only = lambda *a: subprocess.Popen([str(me), *a], env=env, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    [f.unlink() for f in (root / "Local/MyApps").glob("list-*.json")]; start_only("--app", A); wait("not running: it starts on the page once the list is there", is_(f"store {A}")); first = started(me)
    start(me, "--app", B); wait("running: the same copy shows the other page", is_(f"store {B}")); check("and the second one ended", started(me) == first, (first, started(me)))
    start(me, "--app", "com.arafeh.nobody"); check("running: an app the store doesn't have shows Home", stays("Home"))
    start(me, "--app", A); until("back on a page", is_(f"store {A}")); bad = ["com.test.beta;x", "../Beta", "com.test.beta\n", "a" * 101, "", "bêta"]
    for name in bad: start(me, "--app", name)
    start(me, "--app"); time.sleep(1); check("running: a wrong name changes nothing", on() == f"store {A}" and started(me) == first, on()); closed()
    start_only("--app", "com.arafeh.nobody"); check("not running: an app the store doesn't have shows Home", stays("Home")); closed()
    start_only("--app", "../Beta"); check("not running: a wrong name shows Home", stays("Home")); closed()
    start_only("--background", "--app", A); time.sleep(3); check("in the background it stays without a window", started(me) and not has_window(me) and not on()); first = started(me)
    start(me, "--app", A); wait("hidden: the running copy opens its window on the page", lambda: on() == f"store {A}" and has_window(me)); check("still the same copy", started(me) == first); closed()
    tell("offline"); [f.unlink() for f in (root / "Local/MyApps").glob("list-*.json")]; start_only("--app", A); check("without a connection it opens as usual", stays("no list") and has_window(me))
    tell("online"); start(me, "--app", A); wait("and on the page when the store is back", is_(f"store {A}")); closed()
    # The first address is gone: everything comes from the second.
    [f.unlink() for f in (root / "Local/MyApps").glob("list-*.json")]; subprocess.Popen([str(me), "--app", A], env={**env, "MYAPPS_TEST_SERVER": "http://127.0.0.1:9", "MYAPPS_TEST_SECOND": env["MYAPPS_TEST_SERVER"]}, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    wait("with the first address gone the second is used", is_(f"store {A}")); closed()
    check("nothing was installed or started", not alpha.exists() and not beta.exists())

def itself():
    # My Apps installs, updates and removes itself
    with winreg.CreateKey(winreg.HKEY_CURRENT_USER, KEY + r"\Run") as k: winreg.SetValueEx(k, "Other", 0, 1, '"C:\\Other\\Other.exe"')
    start(tests, "--background"); wait("My Apps installs itself and starts", lambda: started(me)); first = started(me)
    check("it starts with Windows", value(r"\Run", "MyApps") == f'"{me}" --background'); check("it is in the list of apps", value(r"\Uninstall\MyApps", "DisplayVersion") == "1.0"); check("it has a shortcut", (root / "StartMenu/My Apps.lnk").exists())
    wait("it is ready", lambda: signal("Show")); start(me); time.sleep(2); check("a second start uses the running one", started(me) == first, (first, started(me)))
    start(newer, "--background"); wait("a newer download replaces it", lambda: value(r"\Uninstall\MyApps", "DisplayVersion") == "1.1" and me.read_bytes() == newer.read_bytes() and started(me) and started(me) != first)
    time.sleep(1); now = started(me); start(tests, "--background"); time.sleep(2); check("an older download does not replace it", me.read_bytes() == newer.read_bytes() and started(me) == now, (now, started(me)))
    top = store_of("1.2.0"); publish(M, "My Apps", top, "self", "MyApps/MyApps.exe", "Faster.")
    t = store("do", "install", M, exe=tests); check("the store updates itself", "UpToDate 1002000" in t, t); wait("and runs again", lambda: started(me) and started(me) != now)
    time.sleep(1); start(me, "--uninstall"); wait("it removes itself", lambda: not me.parent.exists() and not (root / "Local/MyApps").exists() and not started(me)); check("with its entries", value(r"\Run", "MyApps") is None and value(r"\Uninstall\MyApps", "DisplayName") is None and not (root / "StartMenu/My Apps.lnk").exists() and value(r"\Run", "Other"))

def shots(which):
    c = lambda v: sample("ClipVault", v); clip.parent.mkdir(parents=True); pad = lambda f, mb: (f.write_bytes(f.read_bytes() + os.urandom(int(mb * 1e6))), f)[1]
    old, new = pad(c("1.3.0"), .4), pad(c("1.4.0"), .42); kw = dict(color="#2B2F47", tagline="Keeps everything you copy", art="clipvault", description="A private copy history for Windows. Find anything you copied, pin what you use often, and paste it again.")
    publish("com.arafeh.clipvault", "ClipVault", c("1.2.0"), "copy", "ClipVault/ClipVault.exe", "First version in the store.", day=40, **kw); publish("com.arafeh.clipvault", "ClipVault", old, "copy", "ClipVault/ClipVault.exe", "Pin the things you use often.", day=20, **kw)
    publish("com.arafeh.clipvault", "ClipVault", new, "copy", "ClipVault/ClipVault.exe", "Search finds text inside pictures.\nOpens faster when the history is long.", day=1, **kw); shutil.copy(old, clip)
    g = pad(sample("GameManager", "1.0.0"), 3); gm = programs / "GameManager/GameManager.exe"; gm.parent.mkdir(); shutil.copy(g, gm); publish("com.arafeh.gamemanager", "Game Manager", g, "copy", "GameManager/GameManager.exe", "First version.", "#3A2A20", "Starts your games and keeps their saves", day=12)
    me.parent.mkdir(parents=True); shutil.copy(tests, me); publish(M, "My Apps", tests, "self", "MyApps/MyApps.exe", "First version for Windows.", "#2F5E56", "All your own apps in one place", art="myapps", day=9)
    phone("com.arafeh.stackfall", "Stackfall", "Stack the falling tiles", "stackfall", "#1D2B4F", 2, "New colours and a faster start."); phone("com.arafeh.webviewtest", "WebViewTest", "Try a page in an app", "webviewtest", "#23404A", 20)
    for f in (root / "Local/MyApps").glob("*.json"): f.unlink()
    env["MYAPPS_TEST_APPS"] = "real"; t = store("shots", o.shots.resolve(), which, seconds=300)  # the real list, only read
    assert "ok every control" in t, t

try:
    print(end="")
    if o.part not in ("unit", "rules", "bar"):
        server = subprocess.Popen(["node", str(HERE / "server.mjs"), str(work)], stdout=subprocess.PIPE, text=True); at = json.loads(server.stdout.readline()); env["MYAPPS_TEST_SERVER"], env["MYAPPS_TEST_CONTROL"] = at["server"], at["control"]
    shots(o.part[6:]) if o.part.startswith("shots-") else {**globals(), "folder": folder_app}[o.part](); print(f"= {passed}")
except (Exception, SystemExit) as e:
    import traceback; traceback.print_exc(file=sys.stdout); log = root / "Local/MyApps/log.txt"; print(log.read_text(encoding="utf-8")[-3000:] if log.exists() else "no log"); sys.exit(1)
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
    clear(KEY)
