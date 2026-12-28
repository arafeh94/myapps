"""Builds the release that goes to the store: python windows/build.py

It starts clean, because a build that reuses old files once left out a new picture. It stops when something the code uses is missing.
"""
import re, shutil, subprocess, sys
from pathlib import Path
here = Path(__file__).resolve().parent
for d in ("obj/Release", "bin/Release"): shutil.rmtree(here / d, ignore_errors=True)
if subprocess.run(["dotnet", "build", here, "-c", "Release", "--nologo"]).returncode: sys.exit(1)
exe = (here / "bin/Release/MyApps.exe").read_bytes(); project = (here / "MyApps.csproj").read_text(encoding="utf-8")
listed = re.search(r'<Resource Include="([^"]+)"', project)[1].split(";"); code = "\n".join(p.read_text(encoding="utf-8") for p in (here / "src").glob("*.cs"))
used = {f"art/{n}.png" for call in re.findall(r'Ui\.Art\(([^;]*?), \d', code) for n in re.findall(r'"([a-z-]+)"', call)}
missing = [n for n in sorted({*listed, *used}) if n.lower().encode("utf-16-le") not in exe]
if missing or len(used) < 3: sys.exit(f"Not in the program: {missing}. Pictures the code uses: {sorted(used)}")
print("Every picture is in the program")
