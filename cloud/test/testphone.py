"""A test phone for the run.py files here, with the shared tools of this PC: ~/Projects/tools/android-emulator (phone.py gets a phone, drive.py looks and
taps; both have --help). Each run has a phone of its own, so runs don't wait for each other. It stops at the end, or by itself when nobody uses it.

adb() is only for what drive.py doesn't do: the log and other long or binary output (it gives 3000 characters), and starting an activity with extras.
"""
import os, re, shlex, subprocess, sys, tempfile
from pathlib import Path

TOOLS = Path(os.environ.get("PHONE_TOOLS") or Path.home() / "Projects/tools/android-emulator"); SDK = Path(os.environ.get("ANDROID_HOME") or Path(os.environ["LOCALAPPDATA"]) / "Android/Sdk")
SIGN_IN = Path(__file__).with_name("sign-in.txt")

class Phone:
    def __init__(self):
        said = self._tool("phone.py", "get"); m = re.search(r"^READY emulator-(\d+) id (\S+)", said.stdout, re.M)
        if not m: raise SystemExit("No test phone: " + said.stdout + said.stderr)
        self.port, self.id = m.groups(); self.read = [] # all that drive.py has read from the screen
        print("  ", m[0], flush=True)
    @staticmethod
    def _tool(name, *a): return subprocess.run([sys.executable, TOOLS / name, *map(str, a)], capture_output=True, text=True, encoding="utf-8", errors="replace", env={**os.environ, "PYTHONIOENCODING": "utf-8"})
    def stop(self): return self._tool("phone.py", "stop", self.id).stdout.strip()
    def adb(self, *a, raw=False):
        r = subprocess.run([SDK / "platform-tools/adb.exe", "-s", f"emulator-{self.port}", *map(str, a)], capture_output=True).stdout; return r if raw else r.decode("utf-8", "replace")

    def drive(self, *steps, file=None, ok=False):
        """Does the steps of drive.py, or those in a file. Gives what they read. A step that fails ends the run with the reason and the screen, or gives None with `ok`."""
        r = self._tool("drive.py", self.id, "--quiet", *(["--file", file] if file else []), *steps)
        if r.returncode:
            if ok and r.returncode == 1: self.why = r.stdout; return None
            raise AssertionError(r.stdout + r.stderr)
        said = r.stdout.rsplit("OK ", 1)[0].strip(); self.read.append(said); return said
    def sign_in(self):
        """With sign-in.txt. A phone that has only just started on a busy PC may say once that it can't reach My Apps: then again, as a person would, and the run says so."""
        if self.drive(file=SIGN_IN, ok=True) is None:
            if "Can't reach My Apps" not in self.why: raise AssertionError(self.why)
            print("   the phone couldn't reach My Apps, so it signs in again", flush=True); self.drive(file=SIGN_IN)
    def words(self):
        """What is on the screen now, the keyboard too, one after the other."""
        return [re.sub(r" \((?:focused|checked|selected|disabled|, )+\)$", "", w).removeprefix("field[").removesuffix("]") for w in self.drive("read all").split(" | ")]
    def shot(self, file=None):
        """A picture of the screen, for Pillow, and in `file` when it is to be kept."""
        from io import BytesIO; from PIL import Image
        to = Path(file or Path(tempfile.gettempdir()) / f"testphone-{self.id}.png"); self.drive(f"shot {shlex.quote(str(to))}"); data = to.read_bytes()
        if not file: to.unlink()
        return Image.open(BytesIO(data)).convert("RGB")
def exactly(text):
    """For drive.py: only this text, whatever is in it."""
    return shlex.quote("text=" + text)
