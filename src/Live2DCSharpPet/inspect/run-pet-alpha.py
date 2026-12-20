"""Chay pet o che do THAT (nen trong suot) va doc pixel thang tu framebuffer (co alpha)."""
import os
import struct
import subprocess
import sys
import time

from PIL import Image

EXE = r"C:\Admin\3Dmigoto Launcher Mod\System\Live2DCSharpPet\Live2DPet\AlyaPet.exe"
OUT = r"C:\Admin\3Dmigoto Launcher Mod\System\Live2DCSharpPet\inspect"

model = sys.argv[1] if len(sys.argv) > 1 else ""
tag = sys.argv[2] if len(sys.argv) > 2 else "alpha"
raw = os.path.join(OUT, f"snap-{tag}.raw")
if os.path.exists(raw): os.remove(raw)
png = os.path.join(OUT, f"snap-{tag}.png")

args = [EXE]
if model:
    args.append(model)
args += ["--snapshot", raw]

proc = subprocess.Popen(args, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, cwd=os.path.dirname(EXE))

for _ in range(60):
    time.sleep(0.25)
    if os.path.exists(raw) and os.path.getsize(raw) > 8:
        break

time.sleep(0.5)
try:
    proc.terminate()
    proc.wait(timeout=5)
except subprocess.TimeoutExpired:
    proc.kill()

if not os.path.exists(raw):
    print("KHONG CO SNAPSHOT")
    sys.exit(1)

with open(raw, "rb") as f:
    data = f.read()
w, h = struct.unpack("<ii", data[:8])
px = data[8:]
im = Image.frombytes("RGBA", (w, h), px)
im.save(png)

# thong ke alpha
alpha = im.getchannel("A")
hist = alpha.histogram()
opaque = sum(hist[200:])
semi = sum(hist[10:200])
clear = hist[0]
print(f"size={w}x{h}  alpha: trong suot={clear}  semi={semi}  opaque={opaque}")
print("saved:", png)
