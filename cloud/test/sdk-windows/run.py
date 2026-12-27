"""Tests the Windows SDK: two pretend PCs, the real server, a real MySQL and a stand-in for Google.

    python cloud/test/sdk-windows/run.py [framework] [net]        without a name: both

The same file is built twice: with the old compiler of Windows for .NET Framework, as ClipVault is, and in a .NET 8 project as strict as Crew's.
"""
import json, os, shutil, subprocess, sys, tempfile, urllib.request
from pathlib import Path
HERE = Path(__file__).resolve().parent
SDK = Path(os.environ.get("MYAPPS_SDK") or Path.home() / "Projects/myapps-sdk") / "windows/MyAppsCloud.cs"  # its own project: github.com/arafeh94/myapps-sdk
CSC = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
work = Path(tempfile.mkdtemp(prefix="myapps-sdk-")); code = 0

def framework():
    # The same old compiler ClipVault is built with, so the SDK can't quietly start to need a newer one.
    exe = work / "framework/test.exe"; exe.parent.mkdir()
    subprocess.run([CSC, "-nologo", "-codepage:65001", "-langversion:5", "-warn:4", "-warnaserror", f"-out:{exe}", "-r:System.Security.dll", "-r:System.Web.Extensions.dll", SDK, HERE / "Test.cs"], check=True); return exe
def net():
    # The SDK in a library with every warning an error; the test itself uses some old ways of .NET Framework.
    lib, app = work / "net/sdk", work / "net/app"; lib.mkdir(parents=True); app.mkdir()
    (lib / "sdk.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net8.0-windows</TargetFramework><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings><LangVersion>12</LangVersion><TreatWarningsAsErrors>true</TreatWarningsAsErrors><IsTrimmable>true</IsTrimmable></PropertyGroup>
      <ItemGroup><Compile Include="{SDK}" /><PackageReference Include="System.Security.Cryptography.ProtectedData" Version="8.0.0" /></ItemGroup></Project>""", encoding="utf-8")
    (app / "test.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net8.0-windows</TargetFramework><NoWarn>SYSLIB0014</NoWarn></PropertyGroup>
      <ItemGroup><Compile Include="{HERE / 'Test.cs'}" /><ProjectReference Include="../sdk/sdk.csproj" /></ItemGroup></Project>""", encoding="utf-8")
    subprocess.run(["dotnet", "build", app, "-c", "Release", "-v", "q", "--nologo", "-o", work / "net/out"], check=True); return work / "net/out/test.exe"

try:
    for build in [b for b in (framework, net) if len(sys.argv) < 2 or b.__name__ in sys.argv[1:]]:
        print(f"--- {build.__name__}", flush=True); exe = build(); server = None; data = work / f"{build.__name__}-data"; data.mkdir()
        try:
            server = subprocess.Popen(["node", HERE / "serve.js"], stdout=subprocess.PIPE, text=True)
            at = json.loads(server.stdout.readline() or sys.exit("The server did not start"))
            code = subprocess.run([exe, data, at["server"], at["control"]], timeout=600).returncode or code
        finally:
            if server:
                try: urllib.request.urlopen(at["control"] + "/quit", timeout=5).read(); server.wait(30)
                except Exception: server.kill()
finally: shutil.rmtree(work, ignore_errors=True)
sys.exit(code)
