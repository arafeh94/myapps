"""Makes MyApps.exe, which stands in for My Apps on this PC: docs/files.md, section 6.        python cloud/test/stand-in/build.py <folder>"""
import os, subprocess, sys
from pathlib import Path

def build(folder):
    exe = Path(folder).resolve() / "MyApps.exe"; exe.parent.mkdir(parents=True, exist_ok=True)
    if (exe.parent / "MyApps.ico").exists() or exe.parent == Path(os.environ["LOCALAPPDATA"]) / "Programs/MyApps": sys.exit("That is where the real one lives. Give another folder.")
    subprocess.run([Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe", "-nologo", "-warnaserror", f"-out:{exe}", Path(__file__).resolve().parent / "MyApps.cs"], check=True); return exe

if __name__ == "__main__": print(build(sys.argv[1] if len(sys.argv) == 2 else sys.exit(__doc__)))
