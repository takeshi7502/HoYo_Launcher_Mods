"""Chay pet N giay va doc thong ke hieu nang tu AlyaPet.log.

Dung:
    python bench.py [giay] [model3.json]
"""

import os
import re
import subprocess
import sys
import time

EXE = r"C:\Admin\3Dmigoto Launcher Mod\System\Live2DCSharpPet\Live2DPet\AlyaPet.exe"
LOG = r"C:\Admin\3Dmigoto Launcher Mod\System\Live2DCSharpPet\Live2DPet\AlyaPet.log"

seconds = float(sys.argv[1]) if len(sys.argv) > 1 else 8.0
model = sys.argv[2] if len(sys.argv) > 2 else ""

if os.path.exists(LOG):
    os.remove(LOG)

extra = [a for a in sys.argv[3:] if a.startswith("--")]
args = [EXE] + ([model] if model else []) + extra
proc = subprocess.Popen(args, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                        cwd=os.path.dirname(EXE))

start = time.time()
time.sleep(seconds)

# dem so khung thuc te
frames = 0
try:
    with open(LOG, encoding="utf-8", errors="replace") as f:
        txt = f.read()
    m = re.findall(r"\[Perf\] 120 khung \(tong (\d+)\) \| tong TB=([\d.]+)ms max=([\d.]+)ms \| SDK TB=([\d.]+)ms max=([\d.]+)ms \| cach nhau TB=([\d.]+)ms", txt)
    for g in m:
        frames = int(g[0])
    # khung le
    mf = re.findall(r"\[Pet\] frame (\d+) ", txt)
    print(f"thoi gian chay: {time.time()-start:.1f}s")
    if m:
        print(f"{'dot':>4s} {'tongTB':>9s} {'tongMax':>9s} {'SDKTB':>8s} {'SDKMax':>8s} {'cachNhau':>9s}")
        for i, g in enumerate(m, 1):
            print(f"{i:4d} {g[1]:>8s} {g[2]:>8s} {g[3]:>7s} {g[4]:>7s} {g[5]:>8s}")
        tot = sum(float(g[1]) for g in m) / len(m)
        sdk = sum(float(g[3]) for g in m) / len(m)
        print(f"\ntong TB toan bo: {tot:.2f} ms/khung  ->  tran ly thuyet {1000/tot:.0f} FPS")
        print(f"SDK TB toan bo : {sdk:.2f} ms/khung")
        print(f"chi phi ngoai SDK (Avalonia): {tot-sdk:.2f} ms/khung")
    else:
        print("khong co dong [Perf] nao")
    # FPS thuc do tu tong so khung trong dong [Perf] cuoi
    if m:
        total_frames = int(m[-1][0])
        print(f"so khung da ve: {total_frames}")
        print(f"FPS thuc te: {total_frames / (time.time()-start):.1f}")
except FileNotFoundError:
    print("khong tim thay log:", LOG)
finally:
    try:
        proc.terminate()
        proc.wait(timeout=5)
    except Exception:
        proc.kill()
