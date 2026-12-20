"""Chay AlyaPet o che do --opaque-test va chup man hinh de kiem tra co ve model hay khong."""
import ctypes
import os
import subprocess
import sys
import time
from ctypes import wintypes

from PIL import ImageGrab

EXE = r"C:\Admin\3Dmigoto Launcher Mod\System\Live2DCSharpPet\Live2DPet\AlyaPet.exe"
OUT = r"C:\Admin\3Dmigoto Launcher Mod\System\Live2DCSharpPet\inspect"

user32 = ctypes.windll.user32
user32.SetProcessDPIAware()

model = sys.argv[1] if len(sys.argv) > 1 else None
tag = sys.argv[2] if len(sys.argv) > 2 else "aly a"
tag = tag.replace(" ", "_")

args = [EXE]
if model:
    args.append(model)
args.append("--opaque-test")

log = open(os.path.join(OUT, f"pet-{tag}.log"), "w", encoding="utf-8", errors="replace")
proc = subprocess.Popen(args, stdout=log, stderr=subprocess.STDOUT, cwd=os.path.dirname(EXE))

time.sleep(6.0)

img = ImageGrab.grab(all_screens=True)
path = os.path.join(OUT, f"pet-{tag}.png")
img.save(path)

# tim hwnd cua AlyaPet de lay rect
found = []
EnumProc = ctypes.WINFUNCTYPE(ctypes.c_bool, wintypes.HWND, wintypes.LPARAM)


def cb(hwnd, lparam):
    buf = ctypes.create_unicode_buffer(256)
    user32.GetWindowTextW(hwnd, buf, 256)
    if buf.value == "AlyaPet":
        r = wintypes.RECT()
        user32.GetWindowRect(hwnd, ctypes.byref(r))
        found.append((hwnd, (r.left, r.top, r.right, r.bottom)))
    return True


user32.EnumWindows(EnumProc(cb), 0)

try:
    proc.wait(timeout=8)
except subprocess.TimeoutExpired:
    proc.terminate()
    try:
        proc.wait(timeout=5)
    except subprocess.TimeoutExpired:
        proc.kill()

log.close()
print("exit=", proc.returncode)
print("hwnd_rect=", found)
print("saved:", path, img.size)
