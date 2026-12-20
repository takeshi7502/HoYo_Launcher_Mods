using System.Text.Json.Serialization;
namespace HoYoLauncherModsWinUI.Models;
public class UiBlockLayout
{
    public const int CurrentVersion = 2;
    public const double DefaultBorderThickness = 2;
    [JsonPropertyName("v")]
    public int Version { get; set; } = 0;
    [JsonIgnore]
    public bool IsCurrent => Version >= CurrentVersion;
    [JsonPropertyName("offsetX")]
    public double OffsetX { get; set; } = 0;
    [JsonPropertyName("offsetY")]
    public double OffsetY { get; set; } = 0;
    [JsonPropertyName("width")]
    public double Width { get; set; } = 0;
    [JsonPropertyName("height")]
    public double Height { get; set; } = 0;
    [JsonPropertyName("borderThickness")]
    public double BorderThickness { get; set; } = DefaultBorderThickness;
    [JsonPropertyName("borderColorHex")]
    public string? BorderColorHex { get; set; }
    [JsonPropertyName("glassOpacity")]
    public double GlassOpacity { get; set; } = 0;
    /// <summary>Thứ tự xếp thẻ. -1 = chưa đặt (dùng thứ tự mặc định).</summary>
    [JsonPropertyName("order")]
    public int Order { get; set; } = -1;
    /// <summary>Cột chứa thẻ (0 = trái, 1 = phải). -1 = chưa đặt (dùng cột mặc định).</summary>
    [JsonPropertyName("column")]
    public int Column { get; set; } = -1;
    /// <summary>Thẻ trải rộng toàn bộ tab Khởi chạy (đẩy mọi thẻ phía dưới xuống).</summary>
    [JsonPropertyName("fullWidth")]
    public bool FullWidth { get; set; }
    /// <summary>
    /// Thẻ đang NẰM ĐÈ lên thẻ hero (ngoại lệ duy nhất được chồng). Khi true, thẻ không
    /// tham gia xếp cột nữa mà được đặt tại <see cref="OverlayX"/>/<see cref="OverlayY"/>
    /// tính từ góc trên-trái của thẻ hero, nằm trên cùng về z-order.
    /// </summary>
    [JsonPropertyName("overlay")]
    public bool Overlay { get; set; }
    [JsonPropertyName("overlayX")]
    public double OverlayX { get; set; }
    [JsonPropertyName("overlayY")]
    public double OverlayY { get; set; }
    /// <summary>
    /// Hệ số thu phóng (0 = chưa đặt = 1). Hiện chỉ dùng cho khối nút Bắt đầu game
    /// (PlayHost: nút Play + nút 3 gạch), kẹp trong [0.5, 2.0].
    /// </summary>
    [JsonPropertyName("scale")]
    public double Scale { get; set; }
    public UiBlockLayout Clone() => new()
    {
        Version = Version,
        OffsetX = OffsetX,
        OffsetY = OffsetY,
        Width = Width,
        Height = Height,
        BorderThickness = BorderThickness,
        BorderColorHex = BorderColorHex,
        GlassOpacity = GlassOpacity,
        Order = Order,
        Column = Column,
        FullWidth = FullWidth,
        Overlay = Overlay,
        OverlayX = OverlayX,
        OverlayY = OverlayY,
        Scale = Scale
    };
}
