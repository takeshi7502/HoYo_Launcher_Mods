using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace HoYoLauncherModsWinUI.Controls;

/// <summary>
/// Panel xếp các con theo chiều ngang và <b>tự xuống dòng</b> khi hết bề ngang.
///
/// Dùng cho dãy nút thao tác trong thẻ DANH SÁCH MOD. Trước đây dãy nút nằm trong
/// <c>StackPanel Orientation="Horizontal"</c> ở cột <c>Auto</c>: cột đó luôn đòi
/// đúng tổng bề rộng của 4 nút, nên khi cửa sổ hẹp hoặc cỡ chữ phóng to, cột tên
/// ("*") bị ép còn vài chục px → "Columbina" vỡ thành Colu / mbi / na và nút đè
/// lên chữ. Đặt WrapPanel vào cột "*" thì nó nhận bề rộng HỮU HẠN và tự xếp nút
/// sang dòng mới thay vì nuốt chỗ của tên.
///
/// Chỉ dùng Measure/Arrange thuần tuý — KHÔNG đăng ký SizeChanged, KHÔNG dùng
/// VisualState/AdaptiveTrigger (FontScaleService đã ghi nhận SizeChanged gây treo
/// app khi phóng chữ). Trẻ em bị Collapsed được bỏ qua hoàn toàn (nút "Thêm Hàng
/// Loạt Mod" ẩn ở tab Vũ khí / Hiệu ứng).
/// </summary>
public sealed class WrapPanel : Panel
{
    /// <summary>Khoảng cách ngang giữa hai phần tử trên cùng dòng.</summary>
    public double ItemSpacing { get; set; } = 8;

    /// <summary>Khoảng cách dọc giữa hai dòng.</summary>
    public double LineSpacing { get; set; } = 8;

    /// <summary>
    /// Căn ngang cả dòng trong bề rộng được cấp. Dùng Right để dãy nút vẫn sát
    /// mép phải như thiết kế gốc khi cửa sổ rộng.
    /// </summary>
    public HorizontalAlignment HorizontalContentAlignment { get; set; } = HorizontalAlignment.Left;

    private sealed class Line
    {
        public readonly List<UIElement> Items = new();
        public double Width;
        public double Height;
    }

    /// <summary>
    /// Chia các con thành từng dòng theo <paramref name="width"/>. Dựa trên
    /// DesiredSize đã có sau pha Measure, nên Measure và Arrange luôn ra cùng
    /// số dòng (tránh lệch chiều cao giữa 2 pha).
    /// </summary>
    private List<Line> BuildLines(double width)
    {
        var lines = new List<Line>();
        var line = new Line();
        var canWrap = !double.IsInfinity(width) && !double.IsNaN(width) && width > 0;

        for (var i = 0; i < Children.Count; i++)
        {
            var child = Children[i];
            if (child.Visibility != Visibility.Visible) continue;

            var desired = child.DesiredSize;
            var gap = line.Items.Count > 0 ? ItemSpacing : 0d;

            if (line.Items.Count > 0 && canWrap && line.Width + gap + desired.Width > width)
            {
                lines.Add(line);
                line = new Line();
                gap = 0d;
            }

            line.Width += gap + desired.Width;
            line.Height = Math.Max(line.Height, desired.Height);
            line.Items.Add(child);
        }

        if (line.Items.Count > 0) lines.Add(line);
        return lines;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        // Đo từng con ở bề rộng tự nhiên để nút không bị cắt chữ; chính WrapPanel
        // quyết định xuống dòng, không phải nút.
        for (var i = 0; i < Children.Count; i++)
        {
            var child = Children[i];
            if (child.Visibility != Visibility.Visible) continue;
            child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        }

        var lines = BuildLines(availableSize.Width);
        double width = 0;
        double height = 0;
        for (var i = 0; i < lines.Count; i++)
        {
            width = Math.Max(width, lines[i].Width);
            height += lines[i].Height + (i > 0 ? LineSpacing : 0d);
        }

        if (!double.IsInfinity(availableSize.Width))
            width = Math.Min(width, Math.Max(0, availableSize.Width));

        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var lines = BuildLines(finalSize.Width);
        double y = 0;

        foreach (var line in lines)
        {
            double x = HorizontalContentAlignment switch
            {
                HorizontalAlignment.Right => Math.Max(0, finalSize.Width - line.Width),
                HorizontalAlignment.Center => Math.Max(0, (finalSize.Width - line.Width) / 2),
                _ => 0d,
            };

            foreach (var child in line.Items)
            {
                var desired = child.DesiredSize;
                // Căn giữa theo chiều dọc trong dòng (nút có chiều cao khác nhau).
                var top = y + Math.Max(0, (line.Height - desired.Height) / 2);
                child.Arrange(new Rect(x, top, desired.Width, desired.Height));
                x += desired.Width + ItemSpacing;
            }

            y += line.Height + LineSpacing;
        }

        return finalSize;
    }
}
