"""Kiem chung nhan vat co doi theo chuot khong.

Chay pet 2 lan: chuot o mep TRAI roi mep PHAI man hinh, moi lan doc framebuffer
va so sanh vi tri dau (vung tren cua nhan vat).

Dung:
    python test-mouse.py [model3.json]
"""

import ctypes
import os
import struct
import subprocess
import sys
import time

from PIL import Image

EXE = r"C:\Admin\3Dmigoto Launcher Mod\System\Live2DCSharpPet\Live2DPet\AlyaPet.exe"
OUT = r"C:\Admin\3Dmigoto Launcher Mod\System\Live2DCSharpPet\inspect"
LOG = r"C:\Admin\3Dmigoto Launcher Mod\System\Live2DCSharpPet\Live2DPet\AlyaPet.log"

model = sys.argv[1] if len(sys.argv) > 1 else ""

# Tat dung dua khi do: goc nghieng cua sway phu thuoc thoi gian thuc va lech pha
# giua 2 lan chay, se lam nhieu ket qua do dich chuyen dau.
SETTINGS = r"C://Admin//3Dmigoto Launcher Mod//System//Live2DCSharpPet//Live2DPet//pet-settings.json"
import json as _json
_prev = None
if os.path.exists(SETTINGS):
    _prev = open(SETTINGS, encoding="utf-8").read()
open(SETTINGS, "w", encoding="utf-8").write(_json.dumps({"swayEnabled": False}))

user32 = ctypes.windll.user32
SW, SH = user32.GetSystemMetrics(0), user32.GetSystemMetrics(1)


def move_mouse(x, y):
    user32.SetCursorPos(int(x), int(y))
    time.sleep(0.15)


def run(tag, mouse_xy):
    raw = os.path.join(OUT, f"snap-{tag}.raw")
    if os.path.exists(raw):
        os.remove(raw)
    if os.path.exists(LOG):
        os.remove(LOG)

    move_mouse(*mouse_xy)

    # Khung 90 (~1,5 s): du de bo lam muot (Response=12) bam het, tranh do luc
    # dang chay -> truoc day do o khung 30 nen ket qua dao dong +-7 px giua cac lan.
    args = [EXE] + ([model] if model else []) + ["--snapshot", raw, "90"]
    proc = subprocess.Popen(args, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                            cwd=os.path.dirname(EXE))
    for _ in range(80):
        time.sleep(0.2)
        if os.path.exists(raw) and os.path.getsize(raw) > 8:
            break
    time.sleep(0.4)
    try:
        proc.terminate()
        proc.wait(timeout=5)
    except Exception:
        proc.kill()

    if not os.path.exists(raw):
        print(f"[{tag}] KHONG CO SNAPSHOT")
        return None

    with open(raw, "rb") as f:
        data = f.read()
    w, h = struct.unpack("<ii", data[:8])
    im = Image.frombytes("RGBA", (w, h), data[8:])
    im.save(os.path.join(OUT, f"snap-{tag}.png"))
    os.remove(raw)

    # in gia tri tham so dau/cuoi tu log
    vals = {}
    try:
        with open(LOG, encoding="utf-8", errors="replace") as f:
            for line in f:
                if "[Param]" in line and "->" in line:
                    vals[line.split("]")[2].split("->")[0].strip()] = line.split("->")[1].strip()
    except FileNotFoundError:
        pass
    return im, vals


def head_centroid(im):
    """Tam khoi alpha cua 40% phan tren (vung dau) -> do dich chuyen ngang."""
    a = im.getchannel("A")
    w, h = im.size
    px = a.load()
    top = int(h * 0.45)
    sx = n = 0
    for y in range(0, top):
        for x in range(0, w):
            if px[x, y] > 128:
                sx += x
                n += 1
    return (sx / n if n else 0), n


left = run("mouse-left", (2, SH // 2))
right = run("mouse-right", (SW - 3, SH // 2))

if not left or not right:
    sys.exit(1)

for tag, (im, vals) in [("chuot TRAI", left), ("chuot PHAI", right)]:
    cx, n = head_centroid(im)
    print(f"{tag}: tam dau x={cx:.1f} ({n} pixel)")

(lx, _), (rx, _) = head_centroid(left[0]), head_centroid(right[0])
print(f"\ndich chuyen ngang cua dau: {rx - lx:+.1f} pixel")
print("KET LUAN:", "CO doi theo chuot" if abs(rx - lx) > 3 else "KHONG doi theo chuot")

# anh so sanh
a = left[0].convert("RGBA")
b = right[0].convert("RGBA")
bg = Image.new("RGBA", a.size, (26, 28, 34, 255))
a = Image.alpha_composite(bg, a).convert("RGB")
b = Image.alpha_composite(bg.copy(), b).convert("RGB")
w, h = a.size
out = Image.new("RGB", (w * 2 + 10, h), (10, 10, 12))
out.paste(a, (0, 0))
out.paste(b, (w + 10, 0))
out.save(os.path.join(OUT, "compare-mouse.png"))
print("saved: compare-mouse.png")

if _prev is None:
    if os.path.exists(SETTINGS): os.remove(SETTINGS)
else:
    open(SETTINGS, "w", encoding="utf-8").write(_prev)
