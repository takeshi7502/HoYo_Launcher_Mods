using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace HoYoLauncherModsWinUI.Controls;

/// <summary>
/// Vòng đo kiểu "liquid glass": rãnh mờ + cung tiến trình bo tròn hai đầu.
/// WinUI không có conic-gradient nên cung được dựng bằng PathGeometry và cập nhật
/// mỗi khi Value / Maximum / kích thước thay đổi.
/// </summary>
public sealed class RingMeter : Grid
{
    private readonly Ellipse _track = new();
    private readonly Path _arc = new();
    private bool _ready;

    public RingMeter()
    {
        Width = 64;
        Height = 64;
        Children.Add(_track);
        Children.Add(_arc);
        Loaded += (_, _) => { _ready = true; Update(); };
        SizeChanged += (_, _) => Update();
    }

    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(RingMeter), new PropertyMetadata(0d, OnVisualChanged));

    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(double), typeof(RingMeter), new PropertyMetadata(100d, OnVisualChanged));

    public static readonly DependencyProperty ThicknessProperty = DependencyProperty.Register(
        nameof(Thickness), typeof(double), typeof(RingMeter), new PropertyMetadata(6d, OnVisualChanged));

    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush), typeof(Brush), typeof(RingMeter), new PropertyMetadata(null, OnVisualChanged));

    public static readonly DependencyProperty ArcBrushProperty = DependencyProperty.Register(
        nameof(ArcBrush), typeof(Brush), typeof(RingMeter), new PropertyMetadata(null, OnVisualChanged));

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public double Thickness
    {
        get => (double)GetValue(ThicknessProperty);
        set => SetValue(ThicknessProperty, value);
    }

    public Brush? TrackBrush
    {
        get => (Brush?)GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    public Brush? ArcBrush
    {
        get => (Brush?)GetValue(ArcBrushProperty);
        set => SetValue(ArcBrushProperty, value);
    }

    private static void OnVisualChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((RingMeter)d).Update();

    private void Update()
    {
        if (!_ready) return;
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 0) return;

        var thickness = Math.Max(1, Thickness);
        var radius = Math.Max(1, (size - thickness) / 2);
        var center = size / 2;

        _track.Width = size;
        _track.Height = size;
        _track.StrokeThickness = thickness;
        _track.Stroke = TrackBrush;
        _track.Fill = null;

        _arc.StrokeThickness = thickness;
        _arc.Stroke = ArcBrush;
        _arc.StrokeStartLineCap = PenLineCap.Round;
        _arc.StrokeEndLineCap = PenLineCap.Round;
        _arc.Fill = null;

        var max = Maximum <= 0 ? 100 : Maximum;
        var ratio = Math.Clamp(Value / max, 0, 1);

        if (ratio <= 0.001)
        {
            _arc.Visibility = Visibility.Collapsed;
            return;
        }
        _arc.Visibility = Visibility.Visible;

        if (ratio >= 0.999)
        {
            _arc.Data = new EllipseGeometry
            {
                Center = new Point(center, center),
                RadiusX = radius,
                RadiusY = radius
            };
            return;
        }

        var sweep = ratio * 360.0;
        var startAngle = -90.0 * Math.PI / 180.0;
        var endAngle = (-90.0 + sweep) * Math.PI / 180.0;
        var start = new Point(center + radius * Math.Cos(startAngle), center + radius * Math.Sin(startAngle));
        var end = new Point(center + radius * Math.Cos(endAngle), center + radius * Math.Sin(endAngle));

        var figure = new PathFigure { StartPoint = start, IsClosed = false, IsFilled = false };
        figure.Segments.Add(new ArcSegment
        {
            Point = end,
            Size = new Size(radius, radius),
            IsLargeArc = sweep > 180,
            SweepDirection = SweepDirection.Clockwise
        });

        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        _arc.Data = geometry;
    }
}
