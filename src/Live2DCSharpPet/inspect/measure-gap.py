"""Do khoang trong (trong suot) giua nhan vat va mep cua so.

Chay pet voi --snapshot, roi do bbox cua pixel alpha>8 trong anh framebuffer.
In ra lech trai/phai/tren/duoi de biet nhan vat co sat le chua.

Dung:
    python measure-gap.py [posX] [posY] [scale] [model3.json]
"""

import json
import os
import struct
import subprocess
import sys
import time

from PIL import Image

EXE = r"C:\Admin\3Dmigoto Launcher Mod\System\Live2DCSharpPet\Live2DPet\AlyaPet.exe"
DIR = r"C:\Admin\3Dmigoto Launcher Mod\System\Live2DCSharpPet\Live2DPet"
OUT = r"C:\Admin\3Dmigoto Launcher Mod\System\Live2DCSharpPet\inspect"
SETTINGS = os.path.join(DIR, "pet-settings.json")
LOG = os.path.join(DIR, "AlyaPet.log")

posx = int(sys.argv[1]) if len(sys.argv) > 1 else 100
posy = int(sys.argv[2]) if len(sys.argv) > 2 else 95
scale = int(sys.argv[3]) if len(sys.argv) > 3 else 30
model = sys.argv[4] if len(sys.argv) > 4 else ""
# mouse=L|R: dat con tro o mep trai/phai man hinh truoc khi chup, de kiem tra
# nhan vat co bi cat khi dang can sat le va dong thoi nghieng het ve phia do khong.
mouse = sys.argv[5] if len(sys.argv) > 5 else ""

import ctypes
if mouse:
    u = ctypes.windll.user32
    SW, SH = u.GetSystemMetrics(0), u.GetSystemMetrics(1)
    u.SetCursorPos(2 if mouse.upper() == "L" else SW - 3, SH // 2)
    time.sleep(0.3)

prev = open(SETTINGS, encoding="utf-8").read() if os.path.exists(SETTINGS) else None
open(SETTINGS, "w", encoding="utf-8").write(json.dumps({
    "positionXPercent": posx, "positionYPercent": posy,
    "scalePercent": scale, "swayEnabled": False,
}))

raw = os.path.join(OUT, "gap.raw")
if os.path.exists(raw):
    os.remove(raw)
if os.path.exists(LOG):
    os.remove(LOG)

args = [EXE] + ([model] if model else []) + ["--snapshot", raw, "300"]   # 300: sau khi do xong hop alpha
p = subprocess.Popen(args, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, cwd=DIR)
for _ in range(100):
    time.sleep(0.2)
    if os.path.exists(raw) and os.path.getsize(raw) > 8:
        break
time.sleep(0.4)
try:
    p.terminate(); p.wait(timeout=5)
except Exception:
    p.kill()

if not os.path.exists(raw):
    print("KHONG CO SNAPSHOT")
    sys.exit(1)

d = open(raw, "rb").read()
w, h = struct.unpack("<ii", d[:8])
im = Image.frombytes("RGBA", (w, h), d[8:])
im.save(os.path.join(OUT, "gap.png"))
os.remove(raw)

a = im.getchannel("A").load()
xs = [x for x in range(w) for y in range(h) if a[x, y] > 8]
ys = [y for y in range(h) for x in range(w) if a[x, y] > 8]
x0, x1 = min(xs), max(xs)
y0, y1 = min(ys), max(ys)

print(f"cua so (viewport): {w}x{h} px")
print(f"nhan vat        : x {x0}..{x1} (rong {x1-x0+1}), y {y0}..{y1} (cao {y1-y0+1})")
print(f"lech trai={x0}  phai={w-1-x1}  tren={y0}  duoi={h-1-y1}")
print(f"ti le lap day: ngang {(x1-x0+1)/w*100:.1f}%  doc {(y1-y0+1)/h*100:.1f}%")
print(f"posX={posx}% posY={posy}% scale={scale}%")

if prev is None:
    if os.path.exists(SETTINGS):
        os.remove(SETTINGS)
else:
    open(SETTINGS, "w", encoding="utf-8").write(prev)
