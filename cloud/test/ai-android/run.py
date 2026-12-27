"""Tries "AI for apps" on the Android test phone: the real My Apps (a debug build), a small app with the SDK, the real server and a pretend PC. This is the
only test of what goes through Android itself: the pipes, the app that dies, and the lock with Android's own RSA. Set JAVA_HOME.

    python cloud/test/ai-android/run.py          never takes over a phone that is running
"""
import json, os, re, subprocess, sys, time, urllib.parse, urllib.request
from pathlib import Path
HERE = Path(__file__).resolve().parent; TOP = HERE.parents[2]; PORT = "5558"; APP = "com.arafeh.clipvault.debug"
SDK = Path(os.environ.get("ANDROID_HOME") or Path(os.environ["LOCALAPPDATA"]) / "Android/Sdk"); PHONE = Path.home() / "Projects/tools/android-emulator/phone.py"; env = {**os.environ, "ANDROID_HOME": str(SDK)}
def phone(what): return subprocess.run([sys.executable, PHONE, what, "--port", PORT], capture_output=True, text=True)
def adb(*a): return subprocess.run([SDK / "platform-tools/adb.exe", "-s", f"emulator-{PORT}", *a], capture_output=True, text=True, encoding="utf-8", errors="replace").stdout
def do(what, text=""): adb("shell", "am", "start", "-n", f"{APP}/com.arafeh.aitest.Main", "--es", "do", what, "--es", "text", f"'{text}'")
def pc(more=""): return json.loads(tell("/pc?who=sam" + more))
def until(what, ok, seconds=30):
    end = time.time() + seconds
    while not (r := ok()):
        if time.time() > end: sys.exit("\n".join([f"FAILED: {what}"] + [ascii(l[:300]) for l in adb("logcat", "-d", "-v", "brief", "AITEST:V", "AITEST-problem:V", "AndroidRuntime:E", "*:S").splitlines()[-40:]]))
        time.sleep(0.3)
    print("ok", what, flush=True); return r
def heard(what): return lambda: any(l.endswith(": " + what) for l in adb("logcat", "-d", "-v", "brief", "AITEST:V", "*:S").splitlines())
def clear(): adb("logcat", "-c")
def tap(text):
    def look():
        adb("shell", "uiautomator", "dump", "/sdcard/look.xml"); m = re.search(rf'text="{text}"[^>]*bounds="\[(\d+),(\d+)\]\[(\d+),(\d+)\]"', adb("shell", "cat", "/sdcard/look.xml"))
        if m: x1, y1, x2, y2 = map(int, m.groups()); adb("shell", "input", "tap", str((x1 + x2) // 2), str((y1 + y2) // 2)); return True
    until(f"tapped {text}", look, 60)

if "not running" not in phone("status").stdout: sys.exit("The test phone is in use, so this was not run.")
gradle = TOP / "gradlew.bat"
subprocess.run([gradle, "-p", TOP, "assembleDebug", "-q", "-Pserver=http://10.0.2.2:8098", "-Pgoogle=http://10.0.2.2:8097"], env=env, check=True); subprocess.run([gradle, "-p", HERE, "assembleDebug", "lintDebug", "-q"], env=env, check=True)
if "--build" in sys.argv: sys.exit()
if (r := phone("start")).returncode: sys.exit("The test phone did not start, or somebody else has it: " + r.stdout + r.stderr)
server = subprocess.Popen(["node", "--max-semi-space-size=4", "--expose-gc", HERE.parent / "sdk-windows/serve.js"], stdout=subprocess.PIPE, text=True, env={**env, "PORTS": "8098,8097"})
try:
    control = json.loads(server.stdout.readline())["control"]; tell = lambda p: urllib.request.urlopen(control + p, timeout=60).read().decode()
    for apk in (TOP / "app/build/outputs/apk/debug/app-debug.apk", HERE / "build/outputs/apk/debug/ai-android-test-debug.apk"): print(adb("install", "-r", "-t", str(apk)).strip())
    clear(); do("sign-in"); tap("Continue with Google"); tap("Allow"); until("signed in", heard("signed in"))
    do("state"); until("no PC yet", heard("changed Off false")); pc("&state=needs-allow"); until("a PC came, by itself", heard("changed NeedsAllow false")); do("allow"); until("Allow reaches the PC", lambda: "wants" in pc()["heard"]); pc("&state=ready"); until("ready, by itself", heard("changed Ready false"))
    do("ask", "hello"); until("an answer, through Android's own lock and pipes", heard("answer Reply|hello")); do("big"); until("a long one, whole", heard("answer true")); do("parts", "bye"); until("in parts", heard("answer {formal=formal: bye, casual=casual: bye}"))
    pc("&how=big"); clear(); do("ask", "x"); until("an answer bigger than a pipe", lambda: "answer \u0645\u0645" in adb("logcat", "-d", "AITEST:V", "*:S")); pc("&how=limit"); do("ask", "x"); until("an error with its code", heard("failed limit"))
    pc("&how=wait"); n = len(pc()["asked"]); do("ask", "slow"); until("the PC works on it", lambda: len(pc()["asked"]) == n + 1); do("cancel"); until("cancelled on the PC", lambda: len(pc()["stopped"]) == 1)
    do("ask", "slow"); until("again", lambda: len(pc()["asked"]) == n + 2); adb("shell", "am", "force-stop", APP); until("the app died, and the PC stops", lambda: len(pc()["stopped"]) == 2, 10)
    pc("&how=echo"); clear(); do("ask", "back"); until("the app is back", heard("answer Reply|back")); pc("&name=laptop"); pc("&name=laptop&do=pick"); clear(); do("ask", "x"); until("a new PC waits for the person", heard("failed needs-allow")); do("allow"); until("on this phone", heard("allow NeedsAllow true")); assert pc("&name=laptop")["known"] == 0
    everything = adb("logcat", "-d", "--pid=" + adb("shell", "pidof", "com.arafeh.myapps").strip()); assert "back" not in re.findall(r"Reply\S*", everything) and "Reply|" not in everything; assert not adb("logcat", "-d", "-v", "brief", "AndroidRuntime:E", "*:S").count("FATAL"); print("ok nothing crashed, and My Apps wrote no question or answer in the log"); assert tell("/errors") == "none"
finally:
    try: tell("/quit"); server.wait(30)
    except Exception: server.kill()
    print(phone("stop").stdout)
