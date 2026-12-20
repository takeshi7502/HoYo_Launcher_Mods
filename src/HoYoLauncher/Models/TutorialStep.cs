using System.Collections.Generic;

namespace HoYoLauncherModsWinUI.Models;

/// <summary>
/// Một bước trong hướng dẫn dành cho người mới: tiêu đề, tóm tắt, các gạch đầu
/// dòng chi tiết và ảnh minh hoạ.
///
/// Ảnh nằm trong <c>Assets/Tutorial/</c> (đóng gói kèm launcher). Mọi chuỗi đều là
/// bản tiếng Việt gốc — đa ngữ hoá bằng <c>Loc.T()</c> khi dựng danh sách bước
/// (xem <c>TutorialGuideViewModel</c>).
/// </summary>
public sealed class TutorialStep
{
    public TutorialStep(string title, string summary, IReadOnlyList<string> details, string imageFileName)
    {
        Title = title;
        Summary = summary;
        Details = details;
        ImageFileName = imageFileName;
    }

    /// <summary>Tiêu đề bước (ví dụ: "Đăng nhập HoYoLAB").</summary>
    public string Title { get; }

    /// <summary>Câu tóm tắt ngắn gọn hiện ngay dưới tiêu đề.</summary>
    public string Summary { get; }

    /// <summary>Các gạch đầu dòng chi tiết (có thể rỗng).</summary>
    public IReadOnlyList<string> Details { get; }

    /// <summary>Tên file ảnh trong <c>Assets/Tutorial/</c>.</summary>
    public string ImageFileName { get; }
}
