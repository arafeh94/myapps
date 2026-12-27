"""Tests the Android SDK on this PC, without a phone: Android's own database and threads through Robolectric, the real server, a real MySQL
and a stand-in for My Apps on the phone. Set JAVA_HOME (the one in Android Studio will do).

    python cloud/test/sdk-android/run.py
"""
import json, os, subprocess, sys, urllib.request
from pathlib import Path
HERE = Path(__file__).resolve().parent; TOP = HERE.parents[2]
server = subprocess.Popen(["node", HERE.parent / "sdk-windows/serve.js"], stdout=subprocess.PIPE, text=True); code = 1
try:
    at = json.loads(server.stdout.readline() or sys.exit("The server did not start"))
    home = os.environ.get("ANDROID_HOME") or Path(os.environ["LOCALAPPDATA"]) / "Android/Sdk"
    code = subprocess.run([TOP / "gradlew.bat", "-p", HERE, "testDebugUnitTest", "--console=plain", *sys.argv[1:]], env={**os.environ, "ANDROID_HOME": str(home), "SDK_SERVER": at["server"], "SDK_CONTROL": at["control"]}).returncode
finally:
    try: urllib.request.urlopen(at["control"] + "/quit", timeout=5).read(); server.wait(30)
    except Exception: server.kill()
sys.exit(code)
