using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using HoYoLauncherModsWinUI.Behaviors;
using HoYoLauncherModsWinUI.Services;

namespace HoYoLauncherModsWinUI.Controls;

/// <summary>
/// Một dòng trong sidebar Liquid Glass — thay cho NavigationViewItem, vì pane của
/// NavigationView không cuộn được nên danh sách dài bị cắt mất các mục cuối.
/// </summary>
public sealed class NavItem : Button
{
    private bool _isActive;

    public NavItem(string tag, string glyph, string text)
    {
        Tag = tag;
        // Cao TỰ ĐỘNG (tối thiểu 38) thay vì cố định: khi người dùng phóng cỡ
        // chữ, nhãn dài hơn sẽ xuống dòng — nếu chiều cao cố định thì dòng
        // thứ hai bị cắt.
        Height = double.NaN;
        MinHeight = 38;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Center;
        Padding = new Thickness(12, 0, 12, 0);
        CornerRadius = new CornerRadius(19);
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        UseSystemFocusVisuals = false;

        Icon = new FontIcon
        {
            Glyph = glyph,
            FontSize = 16,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Label = new TextBlock
        {
            Text = text,
            FontSize = 13.5,
            VerticalAlignment = VerticalAlignment.Center,
            // KHÔNG cắt chữ bằng "…": khi cỡ chữ phóng lên, nhãn dài sẽ tràn
            // ra ngoài ô. Thay vào đó cho chữ tự xuống dòng (TextWrapping.Wrap,
            // khung cha co giãn nên chữ vẫn nằm gọn trong ô).
            TextWrapping = TextWrapping.Wrap,
        };

        // Icon + chữ: dùng GRID 2 cột (icon cố định, chữ co giãn phần còn lại)
        // thay vì StackPanel ngang — StackPanel ngang không co giãn bề rộng con nên
        // chữ không bao giờ xuống dòng được.
        var panel = new Grid
        {
            ColumnSpacing = 11,
            VerticalAlignment = VerticalAlignment.Center,
        };
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(Icon, 0);
        Grid.SetColumn(Label, 1);
        panel.Children.Add(Icon);
        panel.Children.Add(Label);

        // Nội dung (icon + chữ) nằm trong một ContentControl có template co giãn
        // riêng (LgCardContent) — giống hệt các nút khác: bộ dựng hình tự animate
        // nên đứng yên không tốn CPU, và trạng thái hover không phụ thuộc mép đã bị
        // co ⇒ không bao giờ nhấp nháy.
        var content = new ContentControl
        {
            Name = "NavItemContent",
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (ThemeService.GetStyle("LgCardContent") is { } cardStyle) content.Style = cardStyle;
        content.Content = panel;
        Content = content;

        // Nút mới là nơi NGHE chuột (mép của nó đứng yên), ContentControl là phần
        // ĐƯỢC CO. Nếu để nút vừa nhận chuột vừa bị co thì con trỏ bị đẩy ra ngoài
        // mép khi nội dung phồng lên → PointerExited → co lại → lặp lại.
        HoverPress.SetEnabled(this, true);
        HoverPress.SetTargetName(this, "NavItemContent");
        HoverPress.SetHoverScale(this, 1.05);
        HoverPress.SetPressScale(this, 0.93);
        HoverPress.SetLift(this, 0);
        HoverPress.SetSink(this, 0);

        if (Application.Current.Resources.TryGetValue("LgNavItem", out var style) && style is Style navStyle)
            Style = navStyle;

        // Đổi sáng/tối là phải tô lại màu thủ công: Background/Foreground ở đây là
        // giá trị local (do IsActive quyết định) nên không tự theo ThemeResource.
        //
        // Ba đường bảo hiểm, vì thứ tự khởi tạo rất dễ lệch:
        //   1. Loaded  — lúc này RequestedTheme đã áp xong, đọc brush là chắc chắn đúng.
        //   2. ActualThemeChanged — khi cửa sổ đổi theme lúc đang chạy.
        //   3. ThemeService.ThemeChanged — khi theme đổi trước cả lúc item vào cây,
        //      trường hợp này ActualThemeChanged KHÔNG bắn nên phải nghe riêng.
        // Thiếu đường 1 và 3 là mục sidebar bị kẹt màu trắng của theme tối.
        Loaded += (_, _) =>
        {
            ThemeService.ThemeChanged -= OnThemeChanged;
            ThemeService.ThemeChanged += OnThemeChanged;
            RefreshColors();
        };
        Unloaded += (_, _) => ThemeService.ThemeChanged -= OnThemeChanged;
        ActualThemeChanged += (_, _) => RefreshColors();

        RefreshColors();
    }

    private void OnThemeChanged() => RefreshColors();

    public FontIcon Icon { get; }
    public TextBlock Label { get; }

    public string NavTag => Tag as string ?? "";

    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (_isActive == value) return;
            _isActive = value;
            RefreshColors();
        }
    }

    /// <summary>Đọc lại màu theo theme hiện tại (gọi khi đổi sáng/tối).</summary>
    public void RefreshColors()
    {
        // Nền của mục đang chọn do "viên thuốc" dùng chung trong MainWindow vẽ
        // (nó trượt bằng lò xo giữa các mục), nên ở đây luôn để trong suốt.
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        Label.Foreground = ThemeService.GetBrush(_isActive ? "LgInkBrush" : "LgInk2Brush");
        // Chữ sidebar phải đủ đậm để đọc được trên ảnh nền sáng: để Normal thì
        // các mục không chọn trông nhạt nhoà, gần như biến mất.
        Label.FontWeight = _isActive ? FontWeights.Bold : FontWeights.SemiBold;
        Icon.Foreground = _isActive ? ThemeService.GetBrush("LgAccentBrush") : ThemeService.GetBrush("LgInk2Brush");
    }
}
