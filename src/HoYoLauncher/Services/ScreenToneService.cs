using System;
using System.Runtime.InteropServices;

namespace HoYoLauncherModsWinUI.Services;

/// <summary>
/// Chụp vùng màn hình đang hiện phía sau cửa sổ launcher và đo độ sáng nền của
/// từng vùng nhỏ bên trong.
///
/// Vì sao cần: khi cửa sổ ở chế độ TRONG SUỐT, phần nền "phía sau" không phải
/// ảnh nào trong app mà là desktop / cửa sổ khác trên màn hình — không đọc được
/// bằng cách mở file ảnh. Cách duy nhất đáng tin là chụp đúng vùng màn hình đó
/// rồi đo. Vì ảnh chụp có CẢ chữ của launcher nằm trong vùng đo, ta không lấy
/// trung bình mà tìm CỤM SÁNG đông nhất (nền chiếm phần lớn diện tích, chữ chỉ
/// chiếm vài phần trăm) — nhờ vậy màu nền đọc được chính xác dù chữ đang trắng
/// hay đang đen.
///
/// Đo bằng GDI (BitBlt từ DC của màn hình) vì nhẹ, không cần quyền đặc biệt và
/// cho ra đúng thứ người dùng NHÌN THẤY (kể cả phần acrylic của DWM).
/// </summary>
public sealed class ScreenToneReader
{
    private const uint SRCCOPY = 0x00CC0020;
    private const uint CAPTUREBLT = 0x40000000;
    private const uint WDA_NONE = 0x0;
    private const uint WDA_EXCLUDEFROMCAPTURE = 0x11;
    private const int BINS = 32;
    private const double TOLERANCE = 0.10;

    private byte[] _pixels = Array.Empty<byte>();
    private int _width;
    private int _height;

    /// <summary>Toạ độ (pixel vật lý) của góc trên-trái vùng đã chụp trên màn hình.</summary>
    public int OriginX { get; private set; }

    /// <summary>Toạ độ (pixel vật lý) của góc trên-trái vùng đã chụp trên màn hình.</summary>
    public int OriginY { get; private set; }

    /// <summary>Bề rộng vùng đã chụp (pixel vật lý).</summary>
    public int Width => _width;

    /// <summary>Chiều cao vùng đã chụp (pixel vật lý).</summary>
    public int Height => _height;

    public bool IsValid => _width > 0 && _height > 0;

    /// <summary>
    /// Bật/tắt việc loại cửa sổ launcher khỏi ảnh chụp màn hình.
    ///
    /// HÀM NÀY HIỆN CHỈ ĐƯỢC GỌI VỚI <c>exclude = false</c> (xem
    /// MainWindow.EnsureWindowCaptureable). Lý do: từ khi bỏ chế độ tự đo màu chữ
    /// theo nền, không còn ai cần ảnh chụp của nền phía sau nữa — trong khi cờ
    /// WDA_EXCLUDEFROMCAPTURE lại làm launcher BIẾN MẤT khỏi OBS và mọi công cụ
    /// chụp màn hình. Giữ lại hàm để dọn cờ này ở các phiên bản đã từng gắn nó.
    /// </summary>
    public static bool SetCaptureExclusion(IntPtr hwnd, bool exclude)
    {
        if (hwnd == IntPtr.Zero) return false;
        try
        {
            return SetWindowDisplayAffinity(hwnd, exclude ? WDA_EXCLUDEFROMCAPTURE : WDA_NONE);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Chụp vùng client của cửa sổ. Trả false nếu không chụp được (cửa sổ đã
    /// đóng, màn hình khóa, thiếu quyền...). Bộ đệm được tái dùng giữa các lần
    /// chụp để không dồn rác mỗi vài trăm mili giây.
    /// </summary>
    public bool TryCapture(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;

        RECT client;
        if (!GetClientRect(hwnd, out client)) return false;
        var width = client.Right - client.Left;
        var height = client.Bottom - client.Top;
        if (width <= 0 || height <= 0) return false;
        if (!ClientToScreen(hwnd, ref client)) return false;

        // DC "DISPLAY" phủ toàn bộ vùng ảo (kể cả màn hình phụ nằm bên trái, có
        // toạ độ âm) — GetDC(NULL) chỉ phủ màn hình chính nên sẽ chụp lệch.
        var screenDc = CreateDC("DISPLAY", null, null, IntPtr.Zero);
        if (screenDc == IntPtr.Zero) return false;

        IntPtr memDc = IntPtr.Zero;
        IntPtr dib = IntPtr.Zero;
        IntPtr previous = IntPtr.Zero;
        try
        {
            memDc = CreateCompatibleDC(screenDc);
            if (memDc == IntPtr.Zero) return false;

            var info = new BITMAPINFO
            {
                bmiHeader = new BITMAPINFOHEADER
                {
                    biSize = Marshal.SizeOf<BITMAPINFOHEADER>(),
                    biWidth = width,
                    biHeight = -height,   // âm = hàng đầu nằm trên cùng
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0,
                },
            };

            dib = CreateDIBSection(screenDc, ref info, 0, out var bits, IntPtr.Zero, 0);
            if (dib == IntPtr.Zero || bits == IntPtr.Zero) return false;

            previous = SelectObject(memDc, dib);
            // CAPTUREBLT để lấy cả cửa sổ layered của app khác (nhiều app
            // vẽ bằng lớp trong suốt, không có nó thì vùng đo bị đụng).
            if (!BitBlt(memDc, 0, 0, width, height, screenDc, client.Left, client.Top, SRCCOPY | CAPTUREBLT))
                return false;

            var needed = width * height * 4;
            if (_pixels.Length != needed) _pixels = new byte[needed];
            Marshal.Copy(bits, _pixels, 0, needed);

            // Ảnh chụp toàn màu đen = BitBlt thất bại (màn hình khóa, session
            // không có desktop...). Đo trên ảnh đó thì chữ bị đổi màu oan.
            if (IsUniformBlack(_pixels)) return false;

            _width = width;
            _height = height;
            OriginX = client.Left;
            OriginY = client.Top;
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (previous != IntPtr.Zero && memDc != IntPtr.Zero) SelectObject(memDc, previous);
            if (dib != IntPtr.Zero) DeleteObject(dib);
            if (memDc != IntPtr.Zero) DeleteDC(memDc);
            DeleteDC(screenDc);
        }
    }

    /// <summary>
    /// Độ sáng của NỀN trong vùng cho trước (toạ độ pixel vật lý trên màn hình).
    /// Trả null nếu vùng không có nền rõ ràng (quá nhỏ, nằm ngoài ảnh chụp, hoặc
    /// độ sáng trải đều không tìm thấy cụm nào chiếm ưu thế).
    /// </summary>
    /// <param name="ignoreLuma">
    /// Độ sáng của chính màu chữ đang hiển thị. Nếu cụm sáng đông nhất trùng
    /// với màu chữ thì đó là CHỮ chứ không phải nền → trả null để không đoán
    /// theo chính màu ta đang quyết định (nguồn gây nhấp nháy).
    /// </param>
    public double? SampleDominantLuminance(int screenX, int screenY, int width, int height, double? ignoreLuma = null)
    {
        if (!IsValid || width <= 0 || height <= 0) return null;

        var x0 = Math.Max(0, screenX - OriginX);
        var y0 = Math.Max(0, screenY - OriginY);
        var x1 = Math.Min(_width, screenX - OriginX + width);
        var y1 = Math.Min(_height, screenY - OriginY + height);
        if (x1 <= x0 || y1 <= y0) return null;
        return SampleDominant(_pixels, _width, _height, x0, y0, x1, y1, ignoreLuma);
    }

    private static bool IsUniformBlack(byte[] pixels)
    {
        if (pixels.Length < 12) return false;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i] != 0 || pixels[i + 1] != 0 || pixels[i + 2] != 0) return false;
        }
        return true;
    }

    /// <summary>
    /// Đo trên một mảng pixel BGRA thuần. Tách riêng để kiểm thử được mà không
    /// cần mở cửa sổ thật.
    /// </summary>
    public static double? SampleDominant(byte[] pixels, int imageWidth, int imageHeight,
                                          int x0, int y0, int x1, int y1, double? ignoreLuma = null)
    {
        if (pixels is null || imageWidth <= 0 || imageHeight <= 0) return null;
        if (x0 < 0) x0 = 0;
        if (y0 < 0) y0 = 0;
        if (x1 > imageWidth) x1 = imageWidth;
        if (y1 > imageHeight) y1 = imageHeight;
        if (x1 <= x0 || y1 <= y0) return null;

        var histogram = new int[BINS];
        var total = 0;
        for (var y = y0; y < y1; y++)
        {
            var row = y * imageWidth;
            for (var x = x0; x < x1; x++)
            {
                var i = (row + x) * 4;
                if (i + 3 >= pixels.Length) break;
                var b = pixels[i];
                var g = pixels[i + 1];
                var r = pixels[i + 2];
                var luma = (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255.0;
                var bin = (int)(luma * (BINS - 1) + 0.5);
                if (bin < 0) bin = 0;
                if (bin >= BINS) bin = BINS - 1;
                histogram[bin]++;
                total++;
            }
        }
        if (total == 0) return null;

        // Cụm sáng đông nhất = nền. Dùng trung bình có trọng số lân cận để gộp
        // các mức sáng gần nhau (nền gradient nhẹ vẫn gom thành một cụm).
        // Ngoài biên phải tính là 0 — nếu không thì ô cuối cùng bị nhân đôi và
        // cụm sáng ở rìa nền luôn thắng.
        var smoothed = new int[BINS];
        for (var i = 0; i < BINS; i++)
        {
            var left = i > 0 ? histogram[i - 1] : 0;
            var right = i < BINS - 1 ? histogram[i + 1] : 0;
            smoothed[i] = left + histogram[i] * 2 + right;
        }

        var peak = 0;
        var peakCount = -1;
        for (var i = 0; i < BINS; i++)
        {
            if (smoothed[i] > peakCount)
            {
                peakCount = smoothed[i];
                peak = i;
            }
        }
        // Không có cụm nào rõ ràng → nền rối loạn, đừng đoán.
        if (peakCount < total * 0.08) return null;

        // Có cụm thứ hai ngang ngửa thì không dám đoán (ví dụ chữ phủ gần hết
        // vùng đo) — giữ màu cũ còn hơn đoán sai.
        var second = 0;
        for (var i = 0; i < BINS; i++)
        {
            if (Math.Abs(i - peak) < 4) continue;
            if (smoothed[i] > second) second = smoothed[i];
        }
        if (second > peakCount * 0.85) return null;

        var center = (peak + 0.5) / BINS;

        // Cụm đông nhất lại trùng màu chữ đang hiển thị → đo được chính màu ta
        // đang quyết định. Bỏ qua lần này thay vì đoán (nguồn gây nhấp nháy).
        if (ignoreLuma is { } ignore && Math.Abs(center - ignore) < 0.09) return null;

        double sum = 0;
        var accepted = 0;
        for (var y = y0; y < y1; y++)
        {
            var row = y * imageWidth;
            for (var x = x0; x < x1; x++)
            {
                var i = (row + x) * 4;
                if (i + 3 >= pixels.Length) break;
                var b = pixels[i];
                var g = pixels[i + 1];
                var r = pixels[i + 2];
                var luma = (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255.0;
                if (Math.Abs(luma - center) > TOLERANCE) continue;
                sum += luma;
                accepted++;
            }
        }
        if (accepted == 0) return null;
        return sum / accepted;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public int biSize, biWidth, biHeight;
        public short biPlanes, biBitCount;
        public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
        public uint bmiColors;
    }

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateDC(string? device, string? deviceSpec, string? deviceMode, IntPtr securityAttributes);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO info, uint usage, out IntPtr bits, IntPtr section, uint offset);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool BitBlt(IntPtr dest, int x, int y, int width, int height, IntPtr src, int srcX, int srcY, uint rop);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool DeleteObject(IntPtr obj);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetClientRect(IntPtr hwnd, out RECT rect);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool ClientToScreen(IntPtr hwnd, ref RECT point);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
}
