"""So sanh tac dung cua tung tham so len hinh ve.

Ep mot tham so ve 2 gia tri khac nhau (min/max) roi do dich chuyen dau.
Dung de biet ten tham so nao THAT SU lam dau quay, thay vi doan.

Dung:
    python test-param.py ParamAngleX -30 30 [model3.json]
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

name = sys.argv[1]
v1 = sys.argv[2] if len(sys.argv) > 2 else "-30"
v2 = sys.argv[3] if len(sys.argv) > 3 else "30"
model = sys.argv[4] if len(sys.argv) > 4 else ""

prev = open(SETTINGS, encoding="utf-8").read() if os.path.exists(SETTINGS) else None
# Tat sway + tat theo chuot de chi con tham so ep tac dong
open(SETTINGS, "w", encoding="utf-8").write(json.dumps({"swayEnabled": False, "mouseFollowEnabled": False}))


def run(tag, val):
    raw = os.path.join(OUT, f"param-{tag}.raw")
    if os.path.exists(raw):
        os.remove(raw)
    if os.path.exists(LOG):
        os.remove(LOG)
    args = [EXE] + ([model] if model else []) + ["--snapshot", raw, "90", "--param", f"{name}={val}"]
    p = subprocess.Popen(args, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, cwd=DIR)
    for _ in range(80):
        time.sleep(0.2)
        if os.path.exists(raw) and os.path.getsize(raw) > 8:
            break
    time.sleep(0.4)
    try:
        p.terminate(); p.wait(timeout=5)
    except Exception:
        p.kill()
    if not os.path.exists(raw):
        return None
    d = open(raw, "rb").read()
    w, h = struct.unpack("<ii", d[:8])
    im = Image.frombytes("RGBA", (w, h), d[8:])
    os.remove(raw)
    im.save(os.path.join(OUT, f"param-{tag}.png"))
    return im


def centroid(im):
    """Tam khoi alpha ca anh -> (x, y, so pixel)."""
    a = im.getchannel("A")
    w, h = im.size
    px = a.load()
    sx = sy = n = 0
    for y in range(h):
        for x in range(w):
            if px[x, y] > 128:
                sx += x
                sy += y
                n += 1
    return (sx / n if n else 0), (sy / n if n else 0), n


a = run("a", v1)
b = run("b", v2)
if a is None or b is None:
    print("KHONG CO SNAPSHOT")
    sys.exit(1)

xa, ya, na = centroid(a)
xb, yb, nb = centroid(b)
print(f"{name} = {v1}: tam ({xa:.1f}, {ya:.1f}) ({na} px)")
print(f"{name} = {v2}: tam ({xb:.1f}, {yb:.1f}) ({nb} px)")
print(f"dich chuyen: ngang {xb - xa:+.1f} px, doc {yb - ya:+.1f} px")
print("KET LUAN:", "CO tac dung" if max(abs(xb - xa), abs(yb - ya)) > 3 else "KHONG tac dung (hoac rat it)")

if prev is None:
    if os.path.exists(SETTINGS):
        os.remove(SETTINGS)
else:
    open(SETTINGS, "w", encoding="utf-8").write(prev)
