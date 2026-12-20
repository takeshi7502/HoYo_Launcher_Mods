"""Kiem chung nhan vat co sat le MAN HINH chua (khong chi sat le cua so).

Cua so trong suot nen khong chup man hinh duoc. Thay vao do:
  1. Chay pet voi vi tri can kiem (posX/posY).
  2. Tim cua so "AlyaPet" bang FindWindow, doc GetWindowRect.
  3. Doc khoang trong (px) giua nhan vat va mep cua so tu log (hop alpha).
  4. Tinh mep that cua nhan vat tren man hinh va so voi mep man hinh.

Dung:
    python verify-edge.py [posX] [posY] [scale]
"""

import ctypes
import json
import os
import re
import subprocess
import sys
import time
from ctypes import wintypes

EXE = r"C:\Admin\3Dmigoto Launcher Mod\System\Live2DCSharpPet\Live2DPet\AlyaPet.exe"
DIR = r"C:\Admin\3Dmigoto Launcher Mod\System\Live2DCSharpPet\Live2DPet"
LOG = os.path.join(DIR, "AlyaPet.log")
SETTINGS = os.path.join(DIR, "pet-settings.json")

posx = int(sys.argv[1]) if len(sys.argv) > 1 else 100
posy = int(sys.argv[2]) if len(sys.argv) > 2 else 95
scale = int(sys.argv[3]) if len(sys.argv) > 3 else 30

user32 = ctypes.windll.user32
user32.FindWindowW.restype = wintypes.HWND
user32.FindWindowW.argtypes = [wintypes.LPCWSTR, wintypes.LPCWSTR]


class RECT(ctypes.Structure):
    _fields_ = [("left", ctypes.c_long), ("top", ctypes.c_long),
                ("right", ctypes.c_long), ("bottom", ctypes.c_long)]


prev = open(SETTINGS, encoding="utf-8").read() if os.path.exists(SETTINGS) else None
open(SETTINGS, "w", encoding="utf-8").write(json.dumps({
    "positionXPercent": posx, "positionYPercent": posy,
    "scalePercent": scale, "swayEnabled": False,
}))
if os.path.exists(LOG):
    os.remove(LOG)

p = subprocess.Popen([EXE], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, cwd=DIR)

hwnd = 0
for _ in range(60):
    time.sleep(0.2)
    hwnd = user32.FindWindowW(None, "AlyaPet")   # lop cua so cua Avalonia khong ten "AlyaPet"
    if hwnd:
        break
if not hwnd:
    print("KHONG TIM THAY CUA SO AlyaPet")
    p.kill()
    sys.exit(1)

# Doi den khi do xong hop alpha (log co dong "hop alpha") roi moi doc vi tri
rect = RECT()
for _ in range(80):
    time.sleep(0.2)
    txt = open(LOG, encoding="utf-8", errors="replace").read() if os.path.exists(LOG) else ""
    if "hop alpha" in txt:
        break
time.sleep(0.6)          # de ApplyLayout chay sau khi co so do
user32.GetWindowRect(hwnd, ctypes.byref(rect))

txt = open(LOG, encoding="utf-8", errors="replace").read()
p.terminate()
try:
    p.wait(timeout=5)
except Exception:
    p.kill()

m = re.findall(r"hop alpha khung \d+: \d+x\d+ px .*?\| le trai=(\d+)px phai=(\d+)px tren=(\d+)px duoi=(\d+)px", txt)
if not m:
    print("KHONG DOC DUOC SO DO HOP ALPHA tu log")
    sys.exit(1)
gl, gr, gt, gb = (int(v) for v in m[-1])

SW, SH = user32.GetSystemMetrics(0), user32.GetSystemMetrics(1)

# Vung lam viec (da tru taskbar) - pet can day vao day chu khong phai day man hinh.
wa = RECT()
user32.SystemParametersInfoW(0x0030, 0, ctypes.byref(wa), 0)   # SPI_GETWORKAREA
ww, wh = rect.right - rect.left, rect.bottom - rect.top

char_left = rect.left + gl
char_right = rect.right - 1 - gr
char_top = rect.top + gt
char_bottom = rect.bottom - 1 - gb

print(f"man hinh        : {SW}x{SH}")
print(f"vung lam viec   : x {wa.left}..{wa.right - 1}  y {wa.top}..{wa.bottom - 1}")
print(f"cua so          : x {rect.left}..{rect.right - 1}  y {rect.top}..{rect.bottom - 1}  ({ww}x{wh})")
print(f"nhan vat (man hinh): x {char_left}..{char_right}  y {char_top}..{char_bottom}")
print(f"  cach le trai={char_left - wa.left}  phai={wa.right - 1 - char_right}  "
      f"tren={char_top - wa.top}  duoi={wa.bottom - 1 - char_bottom}")
print(f"posX={posx}% posY={posy}% scale={scale}%")
print()
if posx >= 100:
    print("KET LUAN ngang:", "SAT MEP PHAI" if wa.right - 1 - char_right <= 2 else f"CON CACH {wa.right - 1 - char_right} px")
elif posx <= 0:
    print("KET LUAN ngang:", "SAT MEP TRAI" if char_left - wa.left <= 2 else f"CON CACH {char_left - wa.left} px")
if posy >= 100:
    print("KET LUAN doc  :", "SAT DAY" if wa.bottom - 1 - char_bottom <= 2 else f"CON CACH {wa.bottom - 1 - char_bottom} px")
elif posy <= 0:
    print("KET LUAN doc  :", "SAT DINH" if char_top - wa.top <= 2 else f"CON CACH {char_top - wa.top} px")

if prev is None:
    if os.path.exists(SETTINGS):
        os.remove(SETTINGS)
else:
    open(SETTINGS, "w", encoding="utf-8").write(prev)
