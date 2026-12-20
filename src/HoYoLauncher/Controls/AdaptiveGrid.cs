using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace HoYoLauncherModsWinUI.Controls;

/// <summary>
/// Lưới tự co giãn: chia đều bề rộng cho tối đa <see cref="MaxColumns"/> cột, tự rút
/// xuống 1 cột khi cửa sổ hẹp. Dùng cho các tab mới để bố cục không vỡ ở màn hình nhỏ.
/// </summary>
public sealed class AdaptiveGrid : Panel
{
    public double MinItemWidth { get; set; } = 360;
    public double ItemSpacing { get; set; } = 16;
    public int MaxColumns { get; set; } = 2;

    private int ColumnsFor(double width)
    {
        if (double.IsInfinity(width) || double.IsNaN(width) || width <= 0) return 1;
        var byMin = (int)Math.Floor((width + ItemSpacing) / (MinItemWidth + ItemSpacing));
        return Math.Clamp(byMin, 1, Math.Max(1, MaxColumns));
    }

    private double ColumnWidth(double width, int columns) =>
        Math.Max(0, (width - ItemSpacing * (columns - 1)) / columns);

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = availableSize.Width;
        if (double.IsInfinity(width)) width = 1100;
        var columns = ColumnsFor(width);
        var colWidth = ColumnWidth(width, columns);

        var rowHeights = new double[(Children.Count + columns - 1) / Math.Max(1, columns)];
        double total = 0;
        for (var i = 0; i < Children.Count; i++)
        {
            var child = Children[i];
            child.Measure(new Size(colWidth, double.PositiveInfinity));
            var row = i / columns;
            rowHeights[row] = Math.Max(rowHeights[row], child.DesiredSize.Height);
        }
        for (var r = 0; r < rowHeights.Length; r++)
            total += rowHeights[r] + (r > 0 ? ItemSpacing : 0);

        return new Size(width, total);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var width = finalSize.Width;
        var columns = ColumnsFor(width);
        var colWidth = ColumnWidth(width, columns);

        var rowHeights = new double[(Children.Count + columns - 1) / Math.Max(1, columns)];
        for (var i = 0; i < Children.Count; i++)
        {
            var row = i / columns;
            rowHeights[row] = Math.Max(rowHeights[row], Children[i].DesiredSize.Height);
        }

        double y = 0;
        for (var i = 0; i < Children.Count; i++)
        {
            var row = i / columns;
            var col = i % columns;
            var x = col * (colWidth + ItemSpacing);
            Children[i].Arrange(new Rect(x, y, colWidth, rowHeights[row]));
            if (col == columns - 1 || i == Children.Count - 1)
                y += rowHeights[row] + ItemSpacing;
        }
        return finalSize;
    }
}
