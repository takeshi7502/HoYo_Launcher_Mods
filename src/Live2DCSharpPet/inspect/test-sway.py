"""Kiem chung nhan vat CO chuyen dong (dung dua) khong.

Chup 2 khung cach nhau ~2 giay roi so sanh: neu giong het nhau thi model dung im.

Dung:
    python test-sway.py [model3.json]
"""

import os
import struct
import subprocess
import sys
import time

from PIL import Image

EXE = r"C:\Admin\3Dmigoto Launcher Mod\System\Live2DCSharpPet\Live2DPet\AlyaPet.exe"
OUT = r"C:\Admin\3Dmigoto Launcher Mod\System\Live2DCSharpPet\inspect"

model = sys.argv[1] if len(sys.argv) > 1 else ""

r1 = os.path.join(OUT, "sway-a.raw")
r2 = os.path.join(OUT, "sway-b.raw")
for f in (r1, r2):
    if os.path.exists(f):
        os.remove(f)

args = [EXE] + ([model] if model else [])
args += ["--snapshot", r1, "40", "--snapshot2", r2, "200"]

p = subprocess.Popen(args, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                     cwd=os.path.dirname(EXE))
for _ in range(120):
    time.sleep(0.2)
    if os.path.exists(r1) and os.path.exists(r2):
        break
time.sleep(0.3)
p.terminate()
try:
    p.wait(timeout=5)
except Exception:
    p.kill()


def load(path):
    d = open(path, "rb").read()
    w, h = struct.unpack("<ii", d[:8])
    return Image.frombytes("RGBA", (w, h), d[8:])


if not (os.path.exists(r1) and os.path.exists(r2)):
    print("KHONG DU 2 ANH")
    sys.exit(1)

a, b = load(r1), load(r2)
a.save(os.path.join(OUT, "sway-a.png"))
b.save(os.path.join(OUT, "sway-b.png"))

pa, pb = a.load(), b.load()
w, h = a.size
diff = 0
maxd = 0
sx_a = sx_b = n_a = n_b = 0
for y in range(h):
    for x in range(w):
        ra, ga, ba, aa = pa[x, y]
        rb, gb, bb, ab = pb[x, y]
        d = max(abs(ra - rb), abs(ga - gb), abs(ba - bb), abs(aa - ab))
        if d > 10:
            diff += 1
        if d > maxd:
            maxd = d
        if aa > 128:
            sx_a += x
            n_a += 1
        if ab > 128:
            sx_b += x
            n_b += 1

tot = w * h
print(f"kich thuoc: {w}x{h}")
print(f"pixel khac >10: {diff}/{tot} = {100*diff/tot:.2f}%  lech lon nhat={maxd}")
if n_a and n_b:
    print(f"tam ngang: {sx_a/n_a:.1f} -> {sx_b/n_b:.1f}  (dich {(sx_b/n_b)-(sx_a/n_a):+.1f} px)")
print("KET LUAN:", "CO chuyen dong" if diff > tot * 0.005 else "DUNG IM (khong dung dua)")

for f in (r1, r2):
    if os.path.exists(f):
        os.remove(f)
