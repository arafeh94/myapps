#!/usr/bin/env python3
"""Publish an Android or Windows app to My Apps, the store on ocivm0.

    python publish.py <project folder> --notes "What changed"        build, sign, send
    python publish.py <project folder> --notes "..." --check         everything except sending
    python publish.py --list                                         what the store has now

The app is sent over SSH and nowhere else: the store's web address can only list and download.
The project needs store/store.json (name, tagline, description, category Games|Tools, color),
store/icon.png, and optionally store/banner.png and store/shot-0.png ... shot-9.png
(store/windows-shot-0.png ... for Windows).
"ai": ["ask"] in store.json declares that the app asks the AI on the person's PC (docs/ai.md). Without it, it is always refused.

A Windows app's store.json also has "package" and "windows": {"build": "command, optional", "install": ..., "path": ..., "minOs": 18362, ...}
  "install": "copy",   "exe": "bin/App.exe",      "path": "App/App.exe"      one file; the store puts it in place
  "install": "self",   "exe": "bin/App.exe",      "path": "App/App.exe"      one file; running it installs or updates it
  "install": "folder", "folder": "dist/App",      "path": "App/App.exe"      a whole folder with App.exe at its top; the store does everything
  "install": "setup",  "exe": "out/AppSetup.exe", "path": "ProgramFiles/App/App.exe", "version": "1.2", "arguments": "/VERYSILENT", "uninstall": "App_is1"
  "install": "msi",    "exe": "out/App.msi",      "path": "ProgramFiles/App/App.exe"
  "install": "package", "path": "App.exe", "family": "App_mapw9x6gtp3hc", "app": "App", "get": "https://github.com/me/app/releases", "version": "1.2.3"
      an MSIX that people get from that page and that updates itself. Nothing is uploaded: the store lists it, opens it, and lets it sign in
  "install": "package", "exe": "out/App.msix", "cert": "out/app.cer", "path": "App.exe", "app": "App", "needs": ["dotnet-desktop-8", "windows-app-runtime-1.8"]
      an MSIX that the store installs and updates. cert: the certificate it is signed with, which Windows then trusts on that PC. Version and family come from the file
      however it was installed. path is the program inside the package, app the Application Id in its manifest. No need to publish every version.
path: the program Open starts, inside %LOCALAPPDATA%\\Programs. For setup and msi it begins with Programs, LocalAppData, ProgramFiles or ProgramFiles32.
version: only when the .exe has no file version (folder), and always for setup. With both platforms in one project, add --platform.
"""
import argparse, base64, ctypes, hashlib, json, os, re, secrets, shutil, subprocess, sys, tarfile, tempfile, zipfile
import xml.etree.ElementTree as xml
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

def sum_of(f):
    with f.open("rb") as s: return hashlib.file_digest(s, "sha256").hexdigest()

def version_code(major, minor, patch):
    if minor > 999 or patch > 999 or major > 2000: fail("the version is too high: the store counts minor and patch up to 999")
    code = major * 1000000 + minor * 1000 + patch
    if not code: fail("the version is 0")
    return code, f"{major}.{minor}" + (f".{patch}" if patch else "")

def said_version(text):
    m = re.fullmatch(r"(\d{1,4})\.(\d+)(?:\.(\d+))?(?:\.\d+)?", str(text), re.A)
    return version_code(int(m[1]), int(m[2]), int(m[3] or 0)) if m else fail('windows.version must look like "1.2" or "1.2.3"')

def read_exe(exe):
    """The file version of an .exe, from its own resources: what the store on the PC reads too."""
    b = exe.read_bytes(); i = b.find(bytes.fromhex("bd04effe00000100"))
    if b[:2] != b"MZ": fail(f"{exe} is not a Windows program")
    if i < 0: fail(f"{exe} has no file version")
    ms, ls = int.from_bytes(b[i + 8:i + 12], "little"), int.from_bytes(b[i + 12:i + 16], "little")
    return version_code(ms >> 16, ms & 0xFFFF, ls >> 16)

def read_msi(msi):
    """ProductVersion and ProductCode, asked from Windows' own installer library."""
    lib = ctypes.WinDLL("msi"); db, view, row = ctypes.c_ulong(), ctypes.c_ulong(), ctypes.c_ulong(); found = {}
    if lib.MsiOpenDatabaseW(str(msi), None, ctypes.byref(db)): fail(f"{msi} is not a Windows installer file")
    try:
        lib.MsiDatabaseOpenViewW(db, "SELECT `Property`, `Value` FROM `Property`", ctypes.byref(view)); lib.MsiViewExecute(view, 0)
        while not lib.MsiViewFetch(view, ctypes.byref(row)):
            pair = []
            for i in (1, 2):
                n = ctypes.c_ulong(2048); text = ctypes.create_unicode_buffer(2048); lib.MsiRecordGetStringW(row, i, text, ctypes.byref(n)); pair.append(text.value)
            found[pair[0]] = pair[1]; lib.MsiCloseHandle(row)
    finally: lib.MsiCloseHandle(view); lib.MsiCloseHandle(db)
    if not found.get("ProductVersion") or not found.get("ProductCode"): fail(f"{msi} has no version")
    return found["ProductVersion"], found["ProductCode"]

PRIVATE = re.compile(r"(^|/)(\.git|\.env[^/]*|\.ssh|id_rsa|id_ed25519)(/|$)|\.(jks|pfx|p12|keystore|password)$", re.I)

def pack(folder, main, out):
    """One zip of everything in the folder. Anyone can download it, so files that look private stop the publish."""
    files = []
    for d, subs, names in os.walk(folder):
        for n in subs + names:
            if (Path(d) / n).is_symlink() or os.path.isjunction(Path(d) / n): fail(f"{Path(d) / n} is a link: put the real files in the folder")
        files += [Path(d) / n for n in names]
    files = sorted((f.relative_to(folder).as_posix(), f) for f in files)
    if main.lower() not in (n.lower() for n, _ in files): fail(f"{main} must be at the top of {folder}")
    for n, _ in files:
        if PRIVATE.search(n): fail(f"{n} looks private. Take it out of the folder")
        if n.lower() == ".myapps": fail(".myapps is a name the store uses itself")
        if len(n) > 150: fail(f"this name is too long for Windows once it is installed: {n}")
    with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
        for n, f in files: z.write(f, n)
    print(f"Packed {len(files)} files, {sum(f.stat().st_size for _, f in files) / 1e6:.1f} MB")

SIGNER = Path(__file__).with_name("Sign.java")

def windows_app(project, info, work):
    w = info["windows"]
    if not re.fullmatch(r"[a-zA-Z][a-zA-Z0-9_]*(\.[a-zA-Z][a-zA-Z0-9_]*)+", info.get("package") or ""): fail('store.json needs "package"')
    how = w.get("install"); setup = how in ("setup", "msi"); more = ""; ext = {"folder": "zip", "msi": "msi"}.get(how, "exe")
    if how not in ("self", "copy", "folder", "setup", "msi", "package"): fail('windows.install must be "copy", "self", "folder", "setup", "msi" or "package"')
    if how == "package": return msix_app(project, info, w, work) if "exe" in w else package_app(info, w, work)
    if setup:
        if not re.fullmatch(r"(Programs|LocalAppData|ProgramFiles|ProgramFiles32)(/[\w-]([\w .+()-]*[\w)+-])?){1,6}\.exe", w.get("path") or "", re.A): fail('windows.path must look like "ProgramFiles/App/App.exe"')
        for k in ("arguments", "uninstall"):
            if not isinstance(w.get(k, ""), str) or re.search(r"[\r\n]", w.get(k, "")) or len(w.get(k, "")) > 300: fail(f"windows.{k} must be one short line")
    elif not re.fullmatch(r"[\w-]([\w .-]*[\w-])?/[\w-]([\w .-]*[\w-])?\.exe", w.get("path") or "", re.A): fail('windows.path must look like "App/App.exe"')
    if not isinstance(w.get("minOs"), int): fail("windows.minOs must be a Windows build number, such as 18362")
    key = "folder" if how == "folder" else "exe"; exe = project / (w.get(key) or fail(f"windows.{key} is missing"))
    if w.get("build"):
        print("Building the release"); run(["cmd", "/d", "/c", w["build"]], cwd=project)
    if not (exe.is_dir() if how == "folder" else exe.is_file()): fail(f"{exe} is missing")
    if how == "folder":
        main = w["path"].split("/")[1]; body = work / "app.zip"; pack(exe, main, body)
        code, name = said_version(w["version"]) if w.get("version") else read_exe(exe / main)
    elif setup:
        body = exe; uninstall = w.get("uninstall", ""); version = w.get("version")
        if how == "msi": found, product = read_msi(exe); version = version or found; uninstall = uninstall or product
        elif exe.read_bytes()[:2] != b"MZ": fail(f"{exe} is not a Windows program")
        if not version: fail('windows.version is missing: the version the installed app shows, such as "1.2.3"')
        code, name = said_version(version); more = f"arguments={w.get('arguments', '')}\nuninstall={uninstall}\n"
        if how == "setup" and not w.get("arguments"): print('No "arguments": the installer shows its own window, and updates wait until the person starts them')
    else: body = exe; code, name = read_exe(exe)
    return sign_windows(info, w, work, body, ext, code, name, 2 if setup else 1, more)

PARTS = ("dotnet-desktop-8", "windows-app-runtime-1.8")  # windows/src/WindowsPart.cs knows where these come from

def msix_app(project, info, w, work):
    """A package that the store installs. What Windows will check is checked here too: who signed it, and that its family belongs to that name."""
    if not isinstance(w.get("minOs"), int): fail("windows.minOs must be a Windows build number, such as 22000")
    needs = w.get("needs", [])
    if not isinstance(needs, list) or any(n not in PARTS for n in needs): fail(f"windows.needs can only have {json.dumps(list(PARTS))}")
    if w.get("build"): print("Building the release"); run(["cmd", "/d", "/c", w["build"]], cwd=project)
    msix, cer = (project / (w.get(k) or fail(f"windows.{k} is missing")) for k in ("exe", "cert"))
    for f in (msix, cer):
        if not f.is_file(): fail(f"{f} is missing")
    try:
        with zipfile.ZipFile(msix) as z: about = xml.fromstring(z.read("AppxManifest.xml")); inside = {n.lower() for n in z.namelist()}
    except (zipfile.BadZipFile, KeyError): fail(f"{msix} is not a Windows package")
    who = next(e for e in about.iter() if e.tag.endswith("}Identity")); apps = {e.get("Id"): e.get("Executable") for e in about.iter() if e.tag.endswith("}Application")}
    if (apps.get(w.get("app")) or "").replace("\\", "/") != w.get("path") or w["path"].lower() not in inside: fail(f"windows.app and windows.path must name an app of the package: {apps}")
    v = [int(x) for x in who.get("Version").split(".")]
    if v[2] > 32767: fail("the third number of the version is too high for the store")
    family = f"{who.get('Name')}_{publisher_id(who.get('Publisher'))}"
    q = lambda f: "'" + str(f).replace("'", "''") + "'"
    signer = run(["powershell", "-NoProfile", "-Command", f"(Get-AuthenticodeSignature -LiteralPath {q(msix)}).SignerCertificate.Thumbprint; (New-Object Security.Cryptography.X509Certificates.X509Certificate2 {q(cer)}).Thumbprint"]).split()
    if len(signer) != 2 or signer[0] != signer[1]: fail(f"{msix.name} is not signed with {cer.name}")
    version = ".".join(map(str, v)); code = v[2] * 65536 + v[3]  # it has four numbers and can differ only in the last. The first two are not in it: the server refuses a lower code
    return sign_windows(info, w, work, msix, "msix", code, version, 4, f"family={family}\napp={w['app']}\nversion={version}\nneeds={','.join(needs)}\ncert={base64.b64encode(cer.read_bytes()).decode()}\n")

def publisher_id(name):
    """The end of a package's family: Windows makes it from the publisher's name."""
    bits = "".join(f"{b:08b}" for b in hashlib.sha256(name.encode("utf-16-le")).digest()[:8]) + "0"
    return "".join("0123456789abcdefghjkmnpqrstvwxyz"[int(bits[i:i + 5], 2)] for i in range(0, 65, 5))

def package_app(info, w, work):
    """Only what the store on the PC needs to know the app: the same checks are in windows/src/Trust.cs."""
    for k, like, example in (("path", r"([\w-]([\w .+-]*[\w+-])?/){0,5}[\w-]([\w .+-]*[\w+-])?\.exe", "App.exe"), ("family", r"[A-Za-z0-9][A-Za-z0-9.-]{2,49}_[a-hjkmnp-tv-z0-9]{13}", "App_mapw9x6gtp3hc"),
                             ("app", r"[A-Za-z][A-Za-z0-9.]{0,63}", "App"), ("get", r"https://[a-z0-9-]+(\.[a-z0-9-]+)+(/[A-Za-z0-9._~#/-]*)?", "https://github.com/me/app/releases")):
        if not isinstance(w.get(k), str) or not re.fullmatch(like, w[k], re.A): fail(f'windows.{k} must look like "{example}"')
    if not isinstance(w.get("minOs"), int): fail("windows.minOs must be a Windows build number, such as 22000")
    if not w.get("version"): fail('windows.version is missing: the version people get now, such as "1.2.3"')
    # The store keeps a file for each release. Here it is a link to the page.
    body = work / "app.url"; body.write_text(f"[InternetShortcut]\nURL={w['get']}\n", encoding="ascii", newline="\r\n"); code, name = said_version(w["version"])
    return sign_windows(info, w, work, body, "url", code, name, 3, f"family={w['family']}\napp={w['app']}\nget={w['get']}\n")

def sign_text(text, work):
    f = work / "signed.txt"; f.write_text(text, encoding="utf-8", newline="\n")
    return run([JAVA / "bin/java", SIGNER, KEYSTORE, SECRET, ALIAS, f]).split()

MAY = ("ask",)  # what "ai" in store.json can have

def may_text(info, m):
    """A text of its own, for both platforms: installed versions of My Apps drop a release whose own signed text has a line more."""
    return f"myapps-may 1\npackage={m['package']}\nplatform={m['platform']}\nversionCode={m['versionCode']}\nsha256={m['sha256']}\nai={','.join(sorted(info['ai']))}\n"

def declare(info, m, work):
    if not info.get("ai"): return {}
    text = may_text(info, m); return dict(may=text, maySignature=sign_text(text, work)[1])

def sign_windows(info, w, work, body, ext, code, name, kind, more):
    sha = sum_of(body)
    signed = f"myapps-release {kind}\npackage={info['package']}\nplatform=windows\nversionCode={code}\nsha256={sha}\ninstall={w['install']}\npath={w['path']}\n{more}"
    cert, signature = sign_text(signed, work)
    return body, dict(package=info["package"], versionCode=code, versionName=name, minOs=w["minOs"], platform="windows", ext=ext, cert=cert, sha256=sha, signed=signed, signature=signature)

def android_app(project, info, work):
    body, cert = sign(build(project), work)
    m = {**read_apk(body), "cert": cert, "sha256": sum_of(body)}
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
    ai = info.get("ai", [])
    if not isinstance(ai, list) or any(w not in MAY for w in ai) or len(set(ai)) != len(ai): fail(f'"ai" in store.json can only be {json.dumps(list(MAY))}')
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
        body, about = (android_app if platform == "android" else windows_app)(project, info, Path(t)); about.update(declare(info, about, Path(t)))
        m = {**{k: info[k] for k in ("name", "tagline", "description", "category", "color")}, **about, "notes": o.notes.strip()}
        print(f"{m['name']} {m['versionName']} (version code {m['versionCode']}), {body.stat().st_size / 1e6:.1f} MB, {m['package']} for {platform}" + (f", asks the AI: {', '.join(info['ai'])}" if "may" in m else ""))
        about = Path(t) / "manifest.json"; about.write_text(json.dumps(m, ensure_ascii=False), encoding="utf-8")
        parts = {"manifest.json": about, f"app.{m['ext']}": body, **files}
        if o.check:
            if o.keep:
                o.keep.mkdir(parents=True, exist_ok=True)
                if any(o.keep.iterdir()): fail(f"{o.keep} is not empty")
                for n, f in parts.items(): shutil.copyfile(f, o.keep / n)
            print("Checked. Nothing was sent."); return
        print(f"Sending to {HOST} over SSH", flush=True)
        r = subprocess.Popen(["ssh", "-o", "BatchMode=yes", HOST, IN_POD.format(flags="-i") + "sh -c " + RECEIVE], stdin=subprocess.PIPE)
        try:
            with tarfile.open(fileobj=r.stdin, mode="w|", bufsize=1 << 20) as tar: # straight from the disk: an app can be bigger than the memory
                for n, f in parts.items():
                    i = tarfile.TarInfo(n); i.size = f.stat().st_size
                    with f.open("rb") as s: tar.addfile(i, s)
            r.stdin.close()
        except OSError: pass # it ended early, and says why itself
        if r.wait(): sys.exit("Not published: see the message above.")

if __name__ == "__main__": main()
