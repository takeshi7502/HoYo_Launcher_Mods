using System;
using System.Runtime.InteropServices;

namespace AutoSkipStoryV2Plugin;

/// <summary>
/// Chụp RIÊNG TỪNG VÙNG cần thiết của cửa sổ game bằng GDI StretchBlt.
/// Không đọc toàn bộ client 1920x1080 (8 MB/frame) — mỗi lần chỉ lấy vùng nhỏ
/// đã co về kích thước chuẩn, nên vừa nhanh vừa đúng tỉ lệ 21:9 / 16:10.
/// </summary>
internal sealed class GameFrameCapture : IDisposable
{
    private const uint SrcCopy = 0x00CC0020;

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public int biSize, biWidth, biHeight;
        public short biPlanes, biBitCount;
        public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public BitmapInfoHeader bmiHeader;
        public uint bmiColors;
    }

    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr hwnd, ref Rect point);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateDC(string? device, string? deviceSpec, string? deviceMode, IntPtr security);
    [DllImport("gdi32.dll", SetLastError = true)] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BitmapInfo info, uint usage,
        out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll", SetLastError = true)] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool StretchBlt(IntPtr dest, int x, int y, int w, int h,
        IntPtr src, int srcX, int srcY, int srcW, int srcH, uint rop);
    [DllImport("gdi32.dll", SetLastError = true)] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll", SetLastError = true)] private static extern bool DeleteDC(IntPtr hdc);

    /// <summary>Kích thước client và gốc client trên màn hình (pixel vật lý).</summary>
    public static bool TryGetGeometry(IntPtr hwnd, out int width, out int height,
        out int originX, out int originY)
    {
        width = height = originX = originY = 0;
        if (hwnd == IntPtr.Zero || IsIconic(hwnd) || !GetClientRect(hwnd, out var rect))
            return false;
        width = rect.Right - rect.Left;
        height = rect.Bottom - rect.Top;
        if (!ClientToScreen(hwnd, ref rect)) return false;
        originX = rect.Left;
        originY = rect.Top;
        return true;
    }

    /// <summary>
    /// Chụp một vùng trong client game và co về đúng dstW x dstH.
    /// Trả mảng BGRA mới (kích thước nhỏ) hoặc null nếu thất bại.
    /// </summary>
    public byte[]? TryCaptureRegion(IntPtr hwnd, int srcX, int srcY, int srcW, int srcH,
        int dstW, int dstH)
    {
        if (hwnd == IntPtr.Zero || IsIconic(hwnd)) return null;
        if (!GetClientRect(hwnd, out var client)) return null;
        var cw = client.Right - client.Left;
        var ch = client.Bottom - client.Top;
        if (cw < 320 || ch < 240) return null;
        if (!ClientToScreen(hwnd, ref client)) return null;

        srcX = Math.Clamp(srcX, 0, Math.Max(0, cw - 1));
        srcY = Math.Clamp(srcY, 0, Math.Max(0, ch - 1));
        srcW = Math.Clamp(srcW, 1, cw - srcX);
        srcH = Math.Clamp(srcH, 1, ch - srcY);

        var result = new byte[dstW * dstH * 4];
        var screenDc = CreateDC("DISPLAY", null, null, IntPtr.Zero);
        if (screenDc == IntPtr.Zero) return null;
        IntPtr memDc = IntPtr.Zero, dib = IntPtr.Zero, previous = IntPtr.Zero;
        try
        {
            memDc = CreateCompatibleDC(screenDc);
            if (memDc == IntPtr.Zero) return null;
            var info = new BitmapInfo
            {
                bmiHeader = new BitmapInfoHeader
                {
                    biSize = Marshal.SizeOf<BitmapInfoHeader>(),
                    biWidth = dstW,
                    biHeight = -dstH,
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0
                }
            };
            dib = CreateDIBSection(screenDc, ref info, 0, out var bits, IntPtr.Zero, 0);
            if (dib == IntPtr.Zero || bits == IntPtr.Zero) return null;
            previous = SelectObject(memDc, dib);
            if (!StretchBlt(memDc, 0, 0, dstW, dstH, screenDc,
                    client.Left + srcX, client.Top + srcY, srcW, srcH, SrcCopy))
                return null;
            Marshal.Copy(bits, result, 0, result.Length);
            return IsAllZero(result) ? null : result;
        }
        catch { return null; }
        finally
        {
            if (previous != IntPtr.Zero && memDc != IntPtr.Zero) SelectObject(memDc, previous);
            if (dib != IntPtr.Zero) DeleteObject(dib);
            if (memDc != IntPtr.Zero) DeleteDC(memDc);
            DeleteDC(screenDc);
        }
    }

    private static bool IsAllZero(byte[] data)
    {
        for (var i = 0; i < data.Length; i += 4)
            if (data[i] != 0 || data[i + 1] != 0 || data[i + 2] != 0) return false;
        return true;
    }

    public void Dispose() { }
}
