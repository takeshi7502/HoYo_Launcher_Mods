using System;

namespace HoYoLauncherModsWinUI.Services;

/// <summary>
/// Công tắc TẮT / BẬT toàn bộ hiệu ứng của launcher.
///
/// Vì sao cần: WinUI 3 vẽ cửa sổ bằng DirectComposition (GPU), nhưng PHẦN LỚN
/// việc "dựng hình" mà ta tưởng nằm trên GPU thật ra do UI thread gánh:
///   · mỗi khung hình hiệu ứng nhấn đều phải tính tay rồi ghi giá trị vào cây XAML
///     → mỗi lần ghi là một lần vẽ lại (vẽ lại trên CPU);
///   · hiệu ứng làm mờ (thấu kính / acrylic) đọc pixel nền liên tục;
///   · video nền phát ở 60fps;
///   · hiệu ứng chuyển ảnh (mờ dần / đẩy / phối cảnh) chạy bằng Storyboard.
///
/// Trên máy yếu (đặc biệt khi vừa mở app vừa bấm chuyển tab) những thứ này cộng
/// lại kéo CPU lên 100%, cửa sổ giật lag. Bật công tắc này → launcher chỉ còn giao
/// diện tĩnh: không co giãn, không blur, không chuyển ảnh, không video nền.
///
/// Mặc định = BẬT (giữ nguyên giao diện cũ). Người dùng tự tắt trong
/// Cài đặt → Giao Diện → "Tắt toàn bộ hiệu ứng (dành cho máy yếu)".
/// </summary>
public static class EffectsService
{
    private static bool _enabled = true;

    /// <summary>true = hiệu ứng đang bật; false = đã tắt toàn bộ.</summary>
    public static bool Enabled => _enabled;

    /// <summary>
    /// Bắn ra khi trạng thái đổi. Các thành phần đang theo dõi (LensLayer, ảnh nền,
    /// hiệu ứng nhấn...) tự làm lại phần việc của mình.
    /// </summary>
    public static event Action? Changed;

    /// <summary>Bật/tắt hiệu ứng và thông báo cho các thành phần liên quan.</summary>
    public static void Apply(bool enabled)
    {
        if (_enabled == enabled) return;
        _enabled = enabled;
        DiagnosticsLog.Append("EffectsService", enabled
            ? "Bật lại toàn bộ hiệu ứng"
            : "Tắt toàn bộ hiệu ứng (chế độ máy yếu)");
        Changed?.Invoke();
    }
}
