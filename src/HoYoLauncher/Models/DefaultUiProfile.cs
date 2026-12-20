using System.Collections.Generic;
namespace HoYoLauncherModsWinUI.Models;
/// <summary>
/// CẤU HÌNH GIAO DIỆN MẶC ĐỊNH — ĐÓNG SẴN TRONG BẢN PHÁT HÀNH.
/// Mọi cài đặt mới (chưa có datalauncher.json, tức người tải launcher lần đầu)
/// đều nhận đúng tỉ lệ cửa sổ + tỉ lệ / vị trí thẻ này, không cần import dữ liệu.
/// Người dùng cũ có sẵn các khoá này trong datalauncher.json thì JSON thắng (giữ nguyên).
///
/// Đây là "ảnh chụp" cấu hình tab Khởi chạy đã chốt. Các giá trị được nạp qua
/// property initializer của <see cref="LauncherSettings"/>, nên mọi đường tạo
/// settings mới (AppStateService.InitializeAsync, DatabaseService.Load, màn hình
/// Setup lần đầu) đều dùng chung một nguồn. Muốn đổi mặc định cho bản phát hành,
/// chỉ sửa file này rồi build lại; người dùng vẫn có thể tự chụp lại bằng nút
/// "💾 Lưu làm mặc định" (LaunchPage.CaptureLayoutAsDefault) cho riêng máy họ.
/// </summary>
public static class DefaultUiProfile
{
    public const string WindowSizeMode = "pinned";
    public const string WindowRatio = "19:6";
    public const int PinnedWindowWidth = 1612;
    public const int PinnedWindowHeight = 878;
    // Kích thước cửa sổ "mốc" dùng cho LaunchPage.CaptureLayoutAsDefault /
    // MainWindow.ResizeToDefault (chế độ free). Bằng kích thước đã ghim ở trên.
    // Màn hình nhỏ hơn sẽ được ResizeWithinWorkArea kẹp lại, không bị tràn.
    public const int DefaultWindowWidth = 1612;
    public const int DefaultWindowHeight = 878;
    /// <summary>
    /// Bố cục thẻ trong hệ toạ độ của cửa sổ mốc 1612×878. UiLayoutRefLeftCol /
    /// UiLayoutRefRightCol vẫn để 0: lần đầu mở tab, EnsureLayoutDefaults sẽ chụp
    /// mốc thật theo cột hiện tại, nên phóng to / thu nhỏ vẽ đúng hệ số f.
    /// </summary>
    /// <remarks>
    /// KHÔNG đưa launchStatusBarCollapsed vào đây: mặc định cho người mới là
    /// thanh trạng thái HIỆN (false). Ẩn thanh đồng nghĩa mất nút 🎨 Tùy chỉnh
    /// giao diện (bản [38] đã xoá nút nổi thay thế) nên người mới bị kẹt lối vào.
    /// </remarks>
    public static Dictionary<string, UiBlockLayout> CreateLayout() => new()
    {
        ["play"] = new UiBlockLayout { Version = 2, OffsetX = -58.0, OffsetY = -28.0, Scale = 1.25 },
        ["hero"] = new UiBlockLayout { Version = 2, Height = 591.2, BorderThickness = 4.0, BorderColorHex = "#E5E7EB", Order = 0, FullWidth = true },
        ["social"] = new UiBlockLayout { Version = 2, Width = 712.0, Height = 127.2, Order = 2, Column = 0, OverlayX = 442.8, OverlayY = 123.2 },
        ["hoyolab"] = new UiBlockLayout { Version = 2, Width = 483.9, Height = 319.2, BorderThickness = 4.0, BorderColorHex = "#5B8DEF", Order = 1, Column = 0, Overlay = true, OverlayX = 28.8, OverlayY = 242.0 },
        ["pinned"] = new UiBlockLayout { Version = 2, Width = 712.0, Height = 521.4, Order = 3 },
        ["errors"] = new UiBlockLayout { Version = 2, Width = 712.0, Height = 352.0, Order = 4 },
        ["recent"] = new UiBlockLayout { Version = 2, Width = 474.4, Height = 657.6, Order = 5 },
        ["log"] = new UiBlockLayout { Version = 2, Order = 6 },
        ["redeem"] = new UiBlockLayout { Version = 2, Order = 7 },
        ["pane"] = new UiBlockLayout { Version = 2, BorderThickness = 4.0, BorderColorHex = "#E5E7EB" },
    };
}
