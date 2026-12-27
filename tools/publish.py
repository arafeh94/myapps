#!/usr/bin/env python3
"""Publish an Android or Windows app to My Apps, the store on ocivm0.

    python publish.py <project folder> --notes "What changed"        build, sign, send
    python publish.py <project folder> --notes "..." --check         everything except sending
    python publish.py --list                                         what the store has now

The app is sent over SSH and nowhere else: the store's web address can only list and download.
The project needs store/store.json (name, tagline, description, category Games|Tools, color),
store/icon.png, and optionally store/banner.png and store/shot-0.png ... shot-9.png
(store/windows-shot-0.png ... for Windows).

A Windows app is one .exe with a file version. Its store.json also has "package" and
  "windows": {"build": "command, optional", "exe": "bin/App.exe", "install": "self" or "copy", "path": "App/App.exe", "minOs": 18362}
install: "self" when running the .exe installs or updates it, "copy" when the store should put it in place.
path: where it ends up, inside %LOCALAPPDATA%\\Programs. With both platforms in one project, add --platform.
"""
import argparse, hashlib, io, json, os, re, secrets, subprocess, sys, tarfile, tempfile
from pathlib import Path

sys.stdout.reconfigure(encoding="utf-8"); sys.stderr.reconfigure(encoding="utf-8")
HOST = "ocivm0"
IN_POD = "sudo -n k3s kubectl exec {flags} -n myapps deploy/myapps -c server -- "
RECEIVE = "'d=$(mktemp -d /data/incoming-XXXXXX) && tar -x -C $d && node publish.js $d; r=$?; rm -rf $d; exit $r'"
SDK = Path(os.environ.get("ANDROID_HOME") or Path.home() / "AppData/Local/Android/Sdk")
JAVA = Path(os.environ.get("JAVA_HOME") or r"C:\Program Files\Android\Android Studio\jbr")
KEYS = Path(os.environ.get("MYAPPS_KEYS") or Path.home() / ".android")  # the variable is for tests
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

def read_exe(exe):
    """The file version of an .exe, from its own resources: what the store on the PC reads too."""
    b = exe.read_bytes(); i = b.find(bytes.fromhex("bd04effe00000100"))
    if b[:2] != b"MZ": fail(f"{exe} is not a Windows program")
    if i < 0: fail(f"{exe} has no file version")
    ms, ls = int.from_bytes(b[i + 8:i + 12], "little"), int.from_bytes(b[i + 12:i + 16], "little")
    major, minor, patch = ms >> 16, ms & 0xFFFF, ls >> 16
    if minor > 999 or patch > 999 or major > 2000: fail("the file version is too high: the store counts minor and patch up to 999")
    code = major * 1000000 + minor * 1000 + patch
    if not code: fail(f"{exe} has file version 0")
    return code, f"{major}.{minor}" + (f".{patch}" if patch else "")

SIGNER = Path(__file__).with_name("Sign.java")

def windows_app(project, info, work):
    w = info["windows"]
    if not re.fullmatch(r"[a-zA-Z][a-zA-Z0-9_]*(\.[a-zA-Z][a-zA-Z0-9_]*)+", info.get("package") or ""): fail('store.json needs "package"')
    if w.get("install") not in ("self", "copy"): fail('windows.install must be "self" or "copy"')
    if not re.fullmatch(r"[\w-]([\w .-]*[\w-])?/[\w-]([\w .-]*[\w-])?\.exe", w.get("path") or "", re.A): fail('windows.path must look like "App/App.exe"')
    if not isinstance(w.get("minOs"), int): fail("windows.minOs must be a Windows build number, such as 18362")
    exe = project / (w.get("exe") or fail("windows.exe is missing"))
    if w.get("build"):
        print("Building the release"); run(["cmd", "/d", "/c", w["build"]], cwd=project)
    if not exe.is_file(): fail(f"{exe} is missing")
    code, name = read_exe(exe); body = exe.read_bytes(); sha = hashlib.sha256(body).hexdigest()
    signed = f"myapps-release 1\npackage={info['package']}\nplatform=windows\nversionCode={code}\nsha256={sha}\ninstall={w['install']}\npath={w['path']}\n"
    text = work / "signed.txt"; text.write_text(signed, encoding="utf-8", newline="\n")
    cert, signature = run([JAVA / "bin/java", SIGNER, KEYSTORE, SECRET, ALIAS, text]).split()
    return body, dict(package=info["package"], versionCode=code, versionName=name, minOs=w["minOs"], platform="windows", ext="exe", cert=cert, sha256=sha, signed=signed, signature=signature)

def android_app(project, info, work):
    apk, cert = sign(build(project), work); body = apk.read_bytes()
    m = {**read_apk(apk), "cert": cert, "sha256": hashlib.sha256(body).hexdigest()}
    if info.get("package") not in (None, m["package"]): fail(f"store.json says {info['package']}, the APK is {m['package']}")
    return body, m

def png_size(f):
    b = f.read_bytes()[:24]
    if b[:8] != b"\x89PNG\r\n\x1a\n": fail(f"{f} is not a PNG")
    return int.from_bytes(b[16:20], "big"), int.from_bytes(b[20:24], "big")

def store_files(project, wanted):
    d = project / "store"
    if not (d / "store.json").exists(): fail(f"{d / 'store.json'} is missing")
    info = json.loads((d / "store.json").read_text(encoding="utf-8"))
    for k in ("name", "tagline", "description", "category", "color"):
        if not info.get(k): fail(f"store.json needs {k}")
    has = [p for p, ok in (("android", (project / "app/build.gradle.kts").exists() or (project / "app/build.gradle").exists()), ("windows", "windows" in info)) if ok]
    if not has: fail("this is neither an Android project nor one with a \"windows\" part in store.json")
    if wanted and wanted not in has: fail(f"this project has no {wanted} app")
    if not wanted and len(has) > 1: fail("this project has an Android and a Windows app: add --platform android or --platform windows")
    platform = wanted or has[0]; shot = "shot" if platform == "android" else "windows-shot"
    if info["category"] not in ("Games", "Tools"): fail("category must be Games or Tools")
    if not re.fullmatch(r"#[0-9a-fA-F]{6}", info["color"]): fail("color must look like #2B2F47")
    r, g, b = (int(info["color"][i:i + 2], 16) / 255 for i in (1, 3, 5))
    lin = [c / 12.92 if c <= .03928 else ((c + .055) / 1.055) ** 2.4 for c in (r, g, b)]
    if 1.05 / (.2126 * lin[0] + .7152 * lin[1] + .0722 * lin[2] + .05) < 7: fail("color is too light: the page puts white text on it")
    if not (d / "icon.png").exists(): fail("store/icon.png is missing")
    if png_size(d / "icon.png") != (512, 512): fail("icon.png must be 512x512")
    files = {"icon.png": d / "icon.png"}
    if (d / "banner.png").exists():
        w, h = png_size(d / "banner.png")
        if abs(w / h - 292 / 164) > .02: fail("banner.png must be 876x492")
        files["banner.png"] = d / "banner.png"
    for i in range(10):
        f = d / f"{shot}-{i}.png"
        if not f.exists(): break
        png_size(f); files[f"shot-{i}.png"] = f
    return platform, info, files

def show_list():
    code = "import('./db.js').then(async m=>{const d=await m.openDb();for(const r of [...await d.releases('android'),...await d.releases('windows')])console.log(r.package_name,r.platform,r.version_name,'('+r.version_code+')',new Date(r.created_at).toISOString().slice(0,10));await d.close()})"
    r = subprocess.run(["ssh", "-o", "BatchMode=yes", HOST, IN_POD.format(flags="") + f'node -e "{code}"'], text=True, encoding="utf-8")
    sys.exit(r.returncode)

def main():
    a = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    a.add_argument("project", nargs="?", type=Path); a.add_argument("--notes", help="what changed, in one or two plain sentences")
    a.add_argument("--platform", choices=("android", "windows"), help="only for a project with both")
    a.add_argument("--check", action="store_true", help="build, sign and check, but send nothing")
    a.add_argument("--keep", type=Path, help="with --check: put the finished files in this empty folder")
    a.add_argument("--list", action="store_true"); a.add_argument("--new-key", action="store_true", help=argparse.SUPPRESS)
    o = a.parse_args()
    if o.list: show_list()
    if not o.project or not o.notes: a.error("give the project folder and --notes")
    project = o.project.resolve(); platform, info, files = store_files(project, o.platform); ensure_key(o.new_key)
    with tempfile.TemporaryDirectory() as t:
        body, about = (android_app if platform == "android" else windows_app)(project, info, Path(t))
        m = {**{k: info[k] for k in ("name", "tagline", "description", "category", "color")}, **about, "notes": o.notes.strip()}
        print(f"{m['name']} {m['versionName']} (version code {m['versionCode']}), {len(body) / 1e6:.1f} MB, {m['package']} for {platform}")
        parts = {"manifest.json": json.dumps(m, ensure_ascii=False).encode(), f"app.{m['ext']}": body, **{n: f.read_bytes() for n, f in files.items()}}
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
