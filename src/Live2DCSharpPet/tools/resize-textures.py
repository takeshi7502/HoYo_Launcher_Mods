"""Nen texture Live2D 4096 -> 2048 MA KHONG lam den vung trong suot.

Vi sao can script nay:
    Cach lam sai (premultiply -> resize -> unpremultiply) khien moi pixel
    alpha=0 bi chia cho 0 => RGB thanh den tuyet doi. Khi GPU loc song tuyen
    o ria texture, mau den lem vao vien => "vien den" quanh cac khop/model.

Cach lam dung:
    Resize kenh RGB va kenh alpha DOC LAP (khong premultiply). Vung trong
    suot giu nguyen mau goc cua texture 4096, nen khong con vien den.

Dung:
    python resize-textures.py <thu_muc_nguon_4096> <thu_muc_dich_2048>
    python resize-textures.py --verify <thu_muc_4096> <thu_muc_2048>
"""

import os
import sys
from PIL import Image


def resize_keep_rgb(src_path, dst_path, size=(2048, 2048)):
    im = Image.open(src_path).convert("RGBA")
    if im.size == size:
        im.save(dst_path)
        return

    rgb = im.convert("RGB").resize(size, Image.LANCZOS)
    alpha = im.getchannel("A").resize(size, Image.LANCZOS)

    out = rgb.convert("RGBA")
    out.putalpha(alpha)
    out.save(dst_path, optimize=True)


def alpha0_rgb(im, step=4):
    """RGB trung binh cua cac pixel gan nhu trong suot (alpha < 32)."""
    px = im.load()
    w, h = im.size
    n = r = g = b = 0
    for y in range(0, h, step):
        for x in range(0, w, step):
            pr, pg, pb, pa = px[x, y]
            if pa < 32:
                n += 1
                r += pr
                g += pg
                b += pb
    if n == 0:
        return None, 0
    return (r / n, g / n, b / n), n


def verify(src_dir, dst_dir):
    ok = True
    names = sorted(f for f in os.listdir(src_dir) if f.lower().endswith(".png"))
    for name in names:
        p_src = os.path.join(src_dir, name)
        p_dst = os.path.join(dst_dir, name)
        if not os.path.exists(p_dst):
            print(f"  {name}: THIEU file dich")
            ok = False
            continue
        a = Image.open(p_src).convert("RGBA")
        b = Image.open(p_dst).convert("RGBA")
        ca, na = alpha0_rgb(a)
        cb, nb = alpha0_rgb(b)
        if ca is None or cb is None:
            print(f"  {name}: khong co vung trong suot")
            continue
        diff = max(abs(ca[i] - cb[i]) for i in range(3))
        status = "OK" if diff <= 12 else "LOI (vien den)"
        if diff > 12:
            ok = False
        print(f"  {name}: {a.size}->{b.size}  RGB@alpha0 goc=({ca[0]:.0f},{ca[1]:.0f},{ca[2]:.0f}) "
              f"nen=({cb[0]:.0f},{cb[1]:.0f},{cb[2]:.0f})  lech={diff:.0f}  {status}")
    return ok


def main():
    args = [a for a in sys.argv[1:] if not a.startswith("--")]
    if len(args) < 2:
        print(__doc__)
        return 1

    if "--verify" in sys.argv:
        print("KIEM TRA:", args[0], "->", args[1])
        return 0 if verify(args[0], args[1]) else 2

    src_dir, dst_dir = args[0], args[1]
    os.makedirs(dst_dir, exist_ok=True)
    names = sorted(f for f in os.listdir(src_dir) if f.lower().endswith(".png"))
    for name in names:
        dst = os.path.join(dst_dir, name)
        resize_keep_rgb(os.path.join(src_dir, name), dst)
        print(f"  {name}: {os.path.getsize(dst)/1024:.0f} KB")
    print("\nKiem tra lai:")
    return 0 if verify(src_dir, dst_dir) else 2


if __name__ == "__main__":
    sys.exit(main())
