using System;
using System.Text.Json.Serialization;

namespace HoYoLauncherModsWinUI.Models;

/// <summary>
/// Một nhân vật Live2D đã được nhập vào launcher. Đường dẫn là thư mục đã giải nén,
/// không phải file zip gốc, để overlay có thể đọc trực tiếp ảnh/texture/model.
/// </summary>
public class Live2DBotModel
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("folderPath")]
    public string FolderPath { get; set; } = "";

    [JsonPropertyName("modelJsonPath")]
    public string ModelJsonPath { get; set; } = "";

    [JsonPropertyName("iconPath")]
    public string IconPath { get; set; } = "";

    [JsonPropertyName("addedUtc")]
    public long AddedUtc { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public bool IsValid =>
        !string.IsNullOrWhiteSpace(FolderPath) &&
        System.IO.Directory.Exists(FolderPath) &&
        !string.IsNullOrWhiteSpace(ModelJsonPath) &&
        System.IO.File.Exists(ModelJsonPath);
}

/// <summary>
/// Cấu hình hiển thị của overlay + tuỳ chọn tự bật lúc mở launcher.
/// Trạng thái "đang chạy" không được lưu trực tiếp (tiến trình pet không sống
/// qua lần mở lại); thay vào đó <see cref="AutoStartOnLaunch"/> lưu Ý ĐỊNH của
/// người dùng, và App sẽ khởi động lại overlay khi giá trị này là true.
/// </summary>
public class Live2DBotSettings
{
    /// <summary>Model đang được chọn (% theo danh sách đã nhập).</summary>
    [JsonPropertyName("activeModelId")]
    public string ActiveModelId { get; set; } = "";

    /// <summary>
    /// Tỷ lệ tuyến tính theo màn hình: 100 = phủ kín màn hình, 0 = biến mất.
    /// </summary>
    [JsonPropertyName("scalePercent")]
    public double ScalePercent { get; set; } = 45;

    /// <summary>Vị trí góc trái trên tính theo % vùng có thể dịch chuyển.</summary>
    [JsonPropertyName("positionXPercent")]
    public double PositionXPercent { get; set; } = 72;

    [JsonPropertyName("positionYPercent")]
    public double PositionYPercent { get; set; } = 22;

    [JsonPropertyName("swayEnabled")]
    public bool SwayEnabled { get; set; } = true;

    [JsonPropertyName("mouseFollowEnabled")]
    public bool MouseFollowEnabled { get; set; } = true;

    [JsonPropertyName("keyReactionEnabled")]
    public bool KeyReactionEnabled { get; set; } = true;

    /// <summary>Overlay xuyên chuột để không cản thao tác với game/launcher.</summary>
    [JsonPropertyName("clickThrough")]
    public bool ClickThrough { get; set; } = true;

    /// <summary>
    /// Tiết kiệm GPU: khung hình bịt ở 30 FPS, bỏ antialias, kết xuất ở độ phân
    /// giải 1x và giảm tần suất đẩy toạ độ chuột xuống renderer. Nên bật khi chơi
    /// game full màn — khác biệt dễ thấy mà chuyển động Live2D vẫn mượt.
    /// </summary>
    [JsonPropertyName("performanceMode")]
    // false = 60 FPS (renderer C# chi ton ~1 ms/khung), true = 30 FPS tiet kiem dien.
    public bool PerformanceMode { get; set; } = false;

    /// <summary>
    /// Giữ trạng thái bật/tắt của Live2D qua lần đóng hẳn launcher: khi bật,
    /// overlay tự chạy lại ngay lúc mở launcher (miễn còn model hợp lệ).
    /// </summary>
    [JsonPropertyName("autoStartOnLaunch")]
    public bool AutoStartOnLaunch { get; set; } = false;

    public Live2DBotSettings Clone() => new()
    {
        ActiveModelId = ActiveModelId,
        ScalePercent = ScalePercent,
        PositionXPercent = PositionXPercent,
        PositionYPercent = PositionYPercent,
        SwayEnabled = SwayEnabled,
        MouseFollowEnabled = MouseFollowEnabled,
        KeyReactionEnabled = KeyReactionEnabled,
        ClickThrough = ClickThrough,
        PerformanceMode = PerformanceMode,
        AutoStartOnLaunch = AutoStartOnLaunch
    };
}
