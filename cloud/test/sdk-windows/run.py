"""Tests the Windows SDK: two pretend PCs, the real server, a real MySQL and a stand-in for Google.

    python cloud/test/sdk-windows/run.py [framework] [net] [sync] [files]        without a name: all

The same file is built twice: with the old compiler of Windows for .NET Framework, as ClipVault is, and in a .NET 8 project as strict as Crew's.
"""
import json, os, shutil, subprocess, sys, tempfile, urllib.request
from pathlib import Path
HERE = Path(__file__).resolve().parent
SDK = Path(os.environ.get("MYAPPS_SDK") or Path.home() / "Projects/myapps-sdk") / "windows/MyAppsCloud.cs"  # its own project: github.com/arafeh94/myapps-sdk
CSC = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
work = Path(tempfile.mkdtemp(prefix="myapps-sdk-")); code = 0
sys.path.insert(0, str(HERE.parent / "stand-in"))
from build import build as stand_in
picked = lambda names: [n for n in names if n in sys.argv[1:]] or names
TESTS = {"sync": ("Test.cs", "serve.js"), "files": ("FilesTest.cs", "files-server.js")}

def framework(name, test):
    # The same old compiler ClipVault is built with, so the SDK can't quietly start to need a newer one.
    exe = work / f"framework-{name}/test.exe"; exe.parent.mkdir()
    subprocess.run([CSC, "-nologo", "-codepage:65001", "-langversion:5", "-warn:4", "-warnaserror", f"-out:{exe}", "-r:System.Security.dll", "-r:System.Web.Extensions.dll", SDK, HERE / test], check=True); return exe
def net(name, test):
    # The SDK in a library with every warning an error; the test itself uses some old ways of .NET Framework.
    top = work / f"net-{name}"; lib, app = top / "sdk", top / "app"; lib.mkdir(parents=True); app.mkdir()
    (lib / "sdk.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net8.0-windows</TargetFramework><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings><LangVersion>12</LangVersion><TreatWarningsAsErrors>true</TreatWarningsAsErrors><IsTrimmable>true</IsTrimmable></PropertyGroup>
      <ItemGroup><Compile Include="{SDK}" /><PackageReference Include="System.Security.Cryptography.ProtectedData" Version="8.0.0" /></ItemGroup></Project>""", encoding="utf-8")
    (app / "test.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net8.0-windows</TargetFramework><NoWarn>SYSLIB0014</NoWarn></PropertyGroup>
      <ItemGroup><Compile Include="{HERE / test}" /><ProjectReference Include="../sdk/sdk.csproj" /></ItemGroup></Project>""", encoding="utf-8")
    subprocess.run(["dotnet", "build", app, "-c", "Release", "-v", "q", "--nologo", "-o", top / "out"], check=True); return top / "out/test.exe"

try:
    for build, name in [(globals()[b], n) for n in picked(["sync", "files"]) for b in picked(["framework", "net"])]:
        print(f"--- {build.__name__}, {name}", flush=True); test, serve = TESTS[name]; exe = build(name, test); server = None; data = work / f"{build.__name__}-{name}-data"; data.mkdir()
        try:
            server = subprocess.Popen(["node", HERE / serve if name == "sync" else HERE.parent / serve], stdout=subprocess.PIPE, text=True, env={**os.environ, **({"PORTS": "0,0", "FILES_LIMITS": '{"free":0}'} if name == "files" else {})})
            at = json.loads(server.stdout.readline() or sys.exit("The server did not start"))
            code = subprocess.run([exe, data, at["server"], at["control"], *([stand_in(work / "stand-in")] if name == "files" else [])], timeout=600).returncode or code
        finally:
            if server:
                try: urllib.request.urlopen(at["control"] + "/quit", timeout=5).read(); server.wait(30)
                except Exception: server.kill()
finally: shutil.rmtree(work, ignore_errors=True)
sys.exit(code)
