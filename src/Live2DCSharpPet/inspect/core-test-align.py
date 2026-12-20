"""Kiem tra moc3 truc tiep voi Live2DCubismCore.dll (ctypes).

Luu y: bo dem moc phai canh 64 byte (csmAlignofMoc = 64), neu khong thi
csmHasMocConsistency tra 0 va csmReviveMocInPlace tra NULL.
"""
import ctypes
import sys
import time
from ctypes import c_void_p, c_int, c_uint32

CORE = r"C:\Admin\3Dmigoto Launcher Mod\System\Live2DCSharpPet\Live2DPet\Live2DCubismCore.dll"

moc = sys.argv[1] if len(sys.argv) > 1 else r"C:\Admin\3Dmigoto Launcher Mod\System\Live2DCSharpPet\Live2DPet\Alya\Alya.moc3"

dll = ctypes.WinDLL(CORE)

dll.csmGetMocVersion.restype = c_uint32
dll.csmGetMocVersion.argtypes = [c_void_p, c_int]
dll.csmHasMocConsistency.restype = ctypes.c_int
dll.csmHasMocConsistency.argtypes = [c_void_p, c_int]
dll.csmReviveMocInPlace.restype = c_void_p
dll.csmReviveMocInPlace.argtypes = [c_void_p, c_int]
dll.csmGetSizeofModel.restype = c_int
dll.csmGetSizeofModel.argtypes = [c_void_p]

data = open(moc, "rb").read()
print("moc size:", len(data))

buf = ctypes.create_string_buffer(data, len(data))
addr = ctypes.cast(buf, c_void_p)
print("addr:", hex(addr.value or 0))

t = time.time()
ver = dll.csmGetMocVersion(addr, len(data))
print("csmGetMocVersion ->", ver, f"({time.time()-t:.3f}s)")

t = time.time()
ok = dll.csmHasMocConsistency(addr, len(data))
print("csmHasMocConsistency ->", ok, f"({time.time()-t:.3f}s)")

t = time.time()
ptr = dll.csmReviveMocInPlace(addr, len(data))
print("csmReviveMocInPlace ->", hex(ptr or 0), f"({time.time()-t:.3f}s)")

if ptr:
    t = time.time()
    sz = dll.csmGetSizeofModel(ptr)
    print("csmGetSizeofModel ->", sz, f"({time.time()-t:.3f}s)")
