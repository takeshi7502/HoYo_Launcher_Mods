using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace HoYoLauncherModsWinUI.Controls;

/// <summary>
/// Thẻ "liquid glass": nền acrylic (blur nội dung phía sau), lớp thấu kính (làm
/// mờ ảnh nền, khớp 1:1 với nền thật), viền sáng 1px và bo góc lớn. Toàn bộ hình
/// khối nằm trong Styles/LiquidGlass.xaml, control này chỉ để XAML gọn.
/// </summary>
public sealed class GlassCard : ContentControl
{
    /// <summary>
    /// Ảnh nền của thẻ (thẻ Genshin Impact ở trang Khởi chạy). Ảnh do TEMPLATE vẽ
    /// nên nằm trên lớp kính và dưới nội dung: ảnh nguyên nét, không bị thấu kính
    /// làm mờ. Không truyền UIElement qua template — ContentPresenter nhận UIElement
    /// từ một namescope khác làm XAML runtime ném InvalidCastException
    /// "No such interface supported" ngay ở lượt render đầu tiên.
    /// </summary>
    public static readonly DependencyProperty ImageSourceProperty =
        DependencyProperty.Register(nameof(ImageSource), typeof(ImageSource), typeof(GlassCard),
            new PropertyMetadata(null));

    public ImageSource? ImageSource
    {
        get => (ImageSource?)GetValue(ImageSourceProperty);
        set => SetValue(ImageSourceProperty, value);
    }

    /// <summary>Ảnh của khung hình HIỆN TẠI trong template — đích của hiệu ứng chuyển ảnh.</summary>
    public Image? ImageElement => GetTemplateChild("CardImage") as Image;

    /// <summary>
    /// Ảnh của khung hình TRƯỚC, nằm dưới <see cref="ImageElement"/>. Giữ lại khung
    /// hình cũ trong lúc chuyển để hiệu ứng (mờ dần / trượt / thu phóng) phủ lên trên
    /// nó thay vì lộ nền trống. Trang gọi tự đặt Source rồi xoá sau khi hiệu ứng xong.
    /// </summary>
    public Image? PreviousImageElement => GetTemplateChild("CardImagePrev") as Image;

    /// <summary>Tắt thấu kính của thẻ này (xem <see cref="LensLayer.LensEnabled"/>).</summary>
    public static readonly DependencyProperty LensEnabledProperty =
        DependencyProperty.Register(nameof(LensEnabled), typeof(bool), typeof(GlassCard),
            new PropertyMetadata(true));

    public bool LensEnabled
    {
        get => (bool)GetValue(LensEnabledProperty);
        set => SetValue(LensEnabledProperty, value);
    }

    public GlassCard()
    {
        DefaultStyleKey = typeof(GlassCard);
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
    }
}
