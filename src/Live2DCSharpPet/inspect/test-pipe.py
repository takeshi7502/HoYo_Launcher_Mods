"""Kiem tra tich hop launcher <-> pet: ghi pet-settings.json, chay AlyaPet, gui lenh qua named pipe."""
import ctypes
import json
import os
import subprocess
import sys
import time

EXE = r"C:\Admin\3Dmigoto Launcher Mod\System\Live2DCSharpPet\Live2DPet\AlyaPet.exe"
ROOT = os.path.dirname(EXE)
MODEL = r"C:\Admin\3Dmigoto Launcher Mod\System\Resources\bin\Live2DBots\星野1_by_小z_CuO_fixed\星野.model3.json"

# --- 1. launcher ghi pet-settings.json ---
settings = {
    "fps": 30,
    "scalePercent": 30,
    "positionXPercent": 100,
    "positionYPercent": 95,
    "clickThrough": True,
    "mouseFollowEnabled": True,
    "keyReactionEnabled": True,
    "swayEnabled": True,
    "performanceMode": True,
}
with open(os.path.join(ROOT, "pet-settings.json"), "w", encoding="utf-8") as f:
    json.dump(settings, f, indent=2)
print("da ghi pet-settings.json")

# --- 2. chay pet ---
proc = subprocess.Popen([EXE, MODEL], cwd=ROOT,
                        stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
print("pet pid =", proc.pid)

# --- 3. gui lenh qua named pipe 'AlyaPetControl' ---
kernel32 = ctypes.windll.kernel32
kernel32.CreateFileW.restype = ctypes.c_void_p
kernel32.CreateFileW.argtypes = [ctypes.c_wchar_p, ctypes.c_uint32, ctypes.c_uint32,
                                 ctypes.c_void_p, ctypes.c_uint32, ctypes.c_uint32, ctypes.c_void_p]
kernel32.WriteFile.argtypes = [ctypes.c_void_p, ctypes.c_char_p, ctypes.c_uint32,
                                ctypes.c_void_p, ctypes.c_void_p]
kernel32.CloseHandle.argtypes = [ctypes.c_void_p]
GENERIC_WRITE = 0x40000000
OPEN_EXISTING = 3
FILE_ATTRIBUTE_NORMAL = 0x80


def send(cmd):
    for attempt in range(40):
        h = kernel32.CreateFileW(r"\\.\pipe\AlyaPetControl", GENERIC_WRITE, 0, None,
                                 OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, None)
        if h and h != 0xFFFFFFFFFFFFFFFF:
            data = (cmd + "\n").encode("utf-8")
            written = ctypes.c_uint32(0)
            kernel32.WriteFile(h, data, len(data), ctypes.byref(written), None)
            kernel32.CloseHandle(h)
            print(f"  -> gui lenh '{cmd}'")
            return True
        time.sleep(0.15)
    print(f"  !! khong gui duoc '{cmd}'")
    return False


time.sleep(2.5)
send("show")
send("scale 45")
send("pos 60 80")
send("clickthrough off")
send("mouse off")
send("sway off")
send("perf on")
time.sleep(1.5)

# --- 4. kiem tra cua so pet ---
user32 = ctypes.windll.user32
rects = []
EnumProc = ctypes.WINFUNCTYPE(ctypes.c_bool, ctypes.c_void_p, ctypes.c_long)


def cb(hwnd, lparam):
    buf = ctypes.create_unicode_buffer(256)
    user32.GetWindowTextW(hwnd, buf, 256)
    if buf.value == "AlyaPet":
        class wintypes_rect(ctypes.Structure):
            _fields_ = [("left", ctypes.c_long), ("top", ctypes.c_long),
                        ("right", ctypes.c_long), ("bottom", ctypes.c_long)]
        r = wintypes_rect()
        user32.GetWindowRect(hwnd, ctypes.byref(r))
        rects.append((r.left, r.top, r.right, r.bottom, r.right - r.left, r.bottom - r.top))
    return True


user32.EnumWindows(EnumProc(cb), 0)
print("cua so pet:", rects)

# --- 5. quit ---
send("quit")
try:
    rc = proc.wait(timeout=8)
    print("pet exit code =", rc)
except subprocess.TimeoutExpired:
    proc.kill()
    print("!! pet khong tho duoc")
