#!/usr/bin/env python3
"""Publish an Android app to My Apps, the private store on ocivm0.

    python publish.py <project folder> --notes "What changed"        build, sign, send
    python publish.py <project folder> --notes "..." --check         everything except sending
    python publish.py --list                                         what the store has now

The app is sent over SSH and nowhere else: the store's web address can only list and download.
The project needs store/store.json (name, tagline, description, category Games|Tools, color),
store/icon.png, and optionally store/banner.png and store/shot-0.png ... shot-9.png.
"""
import argparse, hashlib, io, json, os, re, secrets, subprocess, sys, tarfile, tempfile
from pathlib import Path

sys.stdout.reconfigure(encoding="utf-8"); sys.stderr.reconfigure(encoding="utf-8")
HOST = "ocivm0"
IN_POD = "sudo -n k3s kubectl exec {flags} -n myapps deploy/myapps -c server -- "
RECEIVE = "'d=$(mktemp -d /data/incoming-XXXXXX) && tar -x -C $d && node publish.js $d; r=$?; rm -rf $d; exit $r'"
SDK = Path(os.environ.get("ANDROID_HOME") or Path.home() / "AppData/Local/Android/Sdk")
JAVA = Path(os.environ.get("JAVA_HOME") or r"C:\Program Files\Android\Android Studio\jbr")
KEYS = Path.home() / ".android"
KEYSTORE, SECRET, ALIAS = KEYS / "myapps-release.jks", KEYS / "myapps-release.password", "myapps"


def fail(text): sys.exit(f"Not published: {text}")

def run(args, **kw):
    env = {**os.environ, "JAVA_HOME": str(JAVA), **kw.pop("env", {})}
    r = subprocess.run([str(a) for a in args], capture_output=True, text=True, encoding="utf-8", errors="replace", env=env, **kw)
    if r.returncode: fail(f"{Path(str(args[0])).name} failed\n{(r.stdout + r.stderr)[-3000:]}")
    return r.stdout

def tool(name):
    found = sorted((SDK / "build-tools").glob("*"), key=lambda p: [int(x) for x in re.findall(r"\d+", p.name)])
    if not found: fail(f"no Android build tools in {SDK}")
    for f in (name + ".exe", name + ".bat", name):
        if (found[-1] / f).exists(): return found[-1] / f
    fail(f"{name} is missing from {found[-1]}")

def ensure_key(create):
    if KEYSTORE.exists() and SECRET.exists(): return
    if KEYSTORE.exists() or SECRET.exists(): fail(f"{KEYSTORE} and {SECRET} must both be there; restore the missing one from the backup")
    if not create: fail(f"the signing key {KEYSTORE} is missing. Restore it from the backup. Only for a brand-new store: --new-key")
    KEYS.mkdir(exist_ok=True); SECRET.write_text(secrets.token_urlsafe(32), encoding="ascii")
    run([JAVA / "bin/keytool", "-genkeypair", "-keystore", KEYSTORE, "-storetype", "PKCS12", "-alias", ALIAS, "-keyalg", "RSA", "-keysize", "4096",
         "-validity", "18250", "-dname", "CN=My Apps", "-storepass:file", SECRET])
    print(f"Made the signing key {KEYSTORE}. Back it up: without it, no app can be updated.")

def build(project):
    print("Building the release")
    out = project / "app/build/outputs/apk/release"
    for old in out.glob("*.apk"): old.unlink()
    wrapper = project / ("gradlew.bat" if os.name == "nt" else "gradlew")
    if not wrapper.exists(): fail(f"{project} has no Gradle wrapper")
    run([wrapper, "testDebugUnitTest", "assembleRelease", "--console=plain"], cwd=project)
    apks = list(out.glob("*.apk"))
    if len(apks) != 1: fail(f"expected one APK in {out}, found {len(apks)}")
    return apks[0]

def sign(apk, work):
    aligned, signed = work / "aligned.apk", work / "app.apk"
    run([tool("zipalign"), "-f", "-P", "16", "4", apk, aligned])
    run([tool("apksigner"), "sign", "--ks", KEYSTORE, "--ks-key-alias", ALIAS, "--ks-pass", f"file:{SECRET}", "--out", signed, aligned])
    m = re.search(r"certificate SHA-256 digest: ([0-9a-f]{64})", run([tool("apksigner"), "verify", "--print-certs", signed]))
    if not m: fail("can't read the APK's signature")
    return signed, m[1]

def read_apk(apk):
    t = run([tool("aapt2"), "dump", "badging", apk])
    if "application-debuggable" in t: fail("this is a debug build")
    p = re.search(r"package: name='([^']+)' versionCode='(\d+)' versionName='([^']*)'", t)
    s = re.search(r"(?:minSdkVersion|sdkVersion):'(\d+)'", t)
    if not p or not s: fail("can't read the APK's name and version")
    return dict(package=p[1], versionCode=int(p[2]), versionName=p[3], minOs=int(s[1]), platform="android", ext="apk")

def png_size(f):
    b = f.read_bytes()[:24]
    if b[:8] != b"\x89PNG\r\n\x1a\n": fail(f"{f} is not a PNG")
    return int.from_bytes(b[16:20], "big"), int.from_bytes(b[20:24], "big")

def store_files(project):
    d = project / "store"
    if not (d / "store.json").exists(): fail(f"{d / 'store.json'} is missing")
    info = json.loads((d / "store.json").read_text(encoding="utf-8"))
    for k in ("name", "tagline", "description", "category", "color"):
        if not info.get(k): fail(f"store.json needs {k}")
    if info["category"] not in ("Games", "Tools"): fail("category must be Games or Tools")
    if not re.fullmatch(r"#[0-9a-fA-F]{6}", info["color"]): fail("color must look like #2B2F47")
    r, g, b = (int(info["color"][i:i + 2], 16) / 255 for i in (1, 3, 5))
    lin = [c / 12.92 if c <= .03928 else ((c + .055) / 1.055) ** 2.4 for c in (r, g, b)]
    if 1.05 / (.2126 * lin[0] + .7152 * lin[1] + .0722 * lin[2] + .05) < 7: fail("color is too light: the page puts white text on it")
    if not (d / "icon.png").exists(): fail("store/icon.png is missing")
    if png_size(d / "icon.png") != (512, 512): fail("icon.png must be 512x512")
    files = [d / "icon.png"]
    if (d / "banner.png").exists():
        w, h = png_size(d / "banner.png")
        if abs(w / h - 292 / 164) > .02: fail("banner.png must be 876x492")
        files.append(d / "banner.png")
    for i in range(10):
        if not (d / f"shot-{i}.png").exists(): break
        png_size(d / f"shot-{i}.png"); files.append(d / f"shot-{i}.png")
    return {k: info[k] for k in ("name", "tagline", "description", "category", "color")}, files

def show_list():
    code = "import('./db.js').then(async m=>{const d=await m.openDb();for(const r of [...await d.releases('android'),...await d.releases('windows')])console.log(r.package_name,r.platform,r.version_name,'('+r.version_code+')',new Date(r.created_at).toISOString().slice(0,10));await d.close()})"
    r = subprocess.run(["ssh", "-o", "BatchMode=yes", HOST, IN_POD.format(flags="") + f'node -e "{code}"'], text=True, encoding="utf-8")
    sys.exit(r.returncode)

def main():
    a = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    a.add_argument("project", nargs="?", type=Path); a.add_argument("--notes", help="what changed, in one or two plain sentences")
    a.add_argument("--check", action="store_true", help="build, sign and check, but send nothing")
    a.add_argument("--keep", type=Path, help="with --check: put the finished files in this empty folder")
    a.add_argument("--list", action="store_true"); a.add_argument("--new-key", action="store_true", help=argparse.SUPPRESS)
    o = a.parse_args()
    if o.list: show_list()
    if not o.project or not o.notes: a.error("give the project folder and --notes")
    project = o.project.resolve(); info, files = store_files(project); ensure_key(o.new_key)
    with tempfile.TemporaryDirectory() as t:
        apk, cert = sign(build(project), Path(t)); body = apk.read_bytes()
        m = {**info, **read_apk(apk), "notes": o.notes.strip(), "cert": cert, "sha256": hashlib.sha256(body).hexdigest()}
        print(f"{m['name']} {m['versionName']} (version code {m['versionCode']}), {len(body) / 1e6:.1f} MB, {m['package']}")
        parts = {"manifest.json": json.dumps(m, ensure_ascii=False).encode(), "app.apk": body, **{f.name: f.read_bytes() for f in files}}
        if o.check:
            if o.keep:
                o.keep.mkdir(parents=True, exist_ok=True)
                if any(o.keep.iterdir()): fail(f"{o.keep} is not empty")
                for n, b in parts.items(): (o.keep / n).write_bytes(b)
            print("Checked. Nothing was sent."); return
        buf = io.BytesIO()
        with tarfile.open(fileobj=buf, mode="w") as tar:
            for n, b in parts.items(): i = tarfile.TarInfo(n); i.size = len(b); tar.addfile(i, io.BytesIO(b))
        print(f"Sending to {HOST} over SSH")
        r = subprocess.run(["ssh", "-o", "BatchMode=yes", HOST, IN_POD.format(flags="-i") + "sh -c " + RECEIVE], input=buf.getvalue())
        if r.returncode: sys.exit("Not published: see the message above.")

if __name__ == "__main__": main()
