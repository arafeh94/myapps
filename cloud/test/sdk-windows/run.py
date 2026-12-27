"""Tests the Windows SDK: two pretend PCs, the real server, a real MySQL and a stand-in for Google.   python cloud/test/sdk-windows/run.py"""
import json, os, shutil, subprocess, sys, tempfile, urllib.request
from pathlib import Path
HERE = Path(__file__).resolve().parent
SDK = Path(os.environ.get("MYAPPS_SDK") or Path.home() / "Projects/myapps-sdk") / "windows/MyAppsCloud.cs"  # its own project: github.com/arafeh94/myapps-sdk
CSC = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
work = Path(tempfile.mkdtemp(prefix="myapps-sdk-")); exe = work / "test.exe"; server = None
try:
    # The same old compiler ClipVault is built with, so the SDK can't quietly start to need a newer one.
    subprocess.run([CSC, "-nologo", "-codepage:65001", "-langversion:5", "-warn:4", "-warnaserror", f"-out:{exe}", "-r:System.Security.dll", "-r:System.Web.Extensions.dll", SDK, HERE / "Test.cs"], check=True)
    server = subprocess.Popen(["node", HERE / "serve.js"], stdout=subprocess.PIPE, text=True)
    at = json.loads(server.stdout.readline() or sys.exit("The server did not start"))
    code = subprocess.run([exe, work, at["server"], at["control"]], timeout=400).returncode
finally:
    if server:
        try: urllib.request.urlopen(at["control"] + "/quit", timeout=5).read(); server.wait(30)
        except Exception: server.kill()
    shutil.rmtree(work, ignore_errors=True)
sys.exit(code)
