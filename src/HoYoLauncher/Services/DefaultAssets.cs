using System;
using System.IO;

namespace HoYoLauncherModsWinUI.Services;

/// <summary>
/// Tài nguyên ĐÓNG SẴN trong bản phát hành (nằm cạnh file exe trong thư mục Assets).
/// Có 2 thứ: VIDEO nền mặc định (dùng cho nền toàn cửa sổ) và ẢNH nền mặc định
/// (dùng cho thẻ khởi chạy / làm phương án dự phòng khi video bị thiếu).
///
/// Đây là "lưới an toàn" của toàn bộ giao diện: mọi thẻ kính (GlassCard) đều làm
/// mờ nội dung phía sau, nên nếu cửa sổ không có nền nào thì giao diện sẽ thành
/// một khối xám phẳng. Vì vậy khi người dùng chưa đặt nền, đặt đường dẫn sai,
/// hoặc trỏ vào thư mục album rỗng/hỏng, launcher rơi về tài nguyên đóng sẵn thay
/// vì để trống.
///
/// QUAN TRỌNG cho người tải launcher LẦN ĐẦU: datalauncher.json đi kèm bản phát
/// hành có thể còn giữ đường dẫn nền tuyệt đối của máy tác giả. Trên máy khác
/// File.Exists() sai → ResolveBackgroundPath() gọi FallbackBackgroundOrNull →
/// lấy đúng video đóng gói này. Không cần (và không nên) ghi đường dẫn máy cá
/// nhân vào property initializer của LauncherSettings.
/// </summary>
public static class DefaultAssets
{
    public const string BackgroundFileName = "DefaultBackground.jpg";
    public const string BackgroundVideoFileName = "DefaultBackgroundVideo.mp4";

    /// <summary>
    /// Đường dẫn tuyệt đối tới tài nguyên đóng sẵn. Dùng AppContext.BaseDirectory
    /// chứ không dùng ms-appx:/// vì app chạy unpackaged — BitmapImage và
    /// MediaSource.CreateFromUri đều cần đường dẫn thật trên đĩa (giống mọi nền
    /// người dùng tự chọn).
    /// </summary>
    public static string BackgroundPath =>
        Path.Combine(AppContext.BaseDirectory, "Assets", BackgroundFileName);

    public static string BackgroundVideoPath =>
        Path.Combine(AppContext.BaseDirectory, "Assets", BackgroundVideoFileName);

    public static bool HasBackground => File.Exists(BackgroundPath);
    public static bool HasBackgroundVideo => File.Exists(BackgroundVideoPath);

    /// <summary>Ảnh nền mặc định nếu file có mặt, ngược lại null.</summary>
    public static string? BackgroundOrNull => HasBackground ? BackgroundPath : null;

    /// <summary>Video nền mặc định nếu file có mặt, ngược lại null.</summary>
    public static string? BackgroundVideoOrNull => HasBackgroundVideo ? BackgroundVideoPath : null;

    /// <summary>
    /// Nền dùng khi người dùng chưa cấu hình gì (hoặc cấu hình hỏng): ưu tiên
    /// ẢNH đóng gói, video chỉ là phương án dự phòng cuối.
    ///
    /// Trước đây ưu tiên video nên người dùng đã bỏ file ảnh vào «Đường dẫn
    /// ảnh hoặc video» nhưng đường dẫn hỏng (hoặc để trống) vẫn thấy video chạy
    /// và tưởng launcher không chịu nhận ảnh. Ảnh tĩnh nhẹ hơn, không có tiếng
    /// và đúng với kỳ vọng mặc định của "hình nền".
    /// MainWindow.ResolveBackgroundPath() dùng cái này ở mọi nhánh fallback;
    /// LaunchPage.ResolveHeroImagePath() dùng BackgroundOrNull (chỉ ảnh) để thẻ
    /// khởi chạy không phát trùng một bản video thứ hai.
    /// </summary>
    public static string? FallbackBackgroundOrNull => BackgroundOrNull ?? BackgroundVideoOrNull;
}
