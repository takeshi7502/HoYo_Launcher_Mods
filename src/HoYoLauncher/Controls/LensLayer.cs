using System;
using System.Numerics;
using HoYoLauncherModsWinUI.Services;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace HoYoLauncherModsWinUI.Controls;

public sealed class LensLayer : Grid
{
    public static readonly DependencyProperty ImageOpacityProperty =
        DependencyProperty.Register(nameof(ImageOpacity), typeof(double), typeof(LensLayer),
            new PropertyMetadata(1.0, OnVisualPropertyChanged));

    public static new readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.Register(nameof(CornerRadius), typeof(CornerRadius), typeof(LensLayer),
            new PropertyMetadata(new CornerRadius(24), OnVisualPropertyChanged));

    /// <summary>
    /// Tắt thấu kính cho một thẻ cụ thể. Thẻ có ảnh nền riêng (ảnh Genshin ở thẻ
    /// Khởi chạy) đặt false để ảnh không bị bản sao mờ của nền phía sau phủ lên.
    /// </summary>
    public static readonly DependencyProperty LensEnabledProperty =
        DependencyProperty.Register(nameof(LensEnabled), typeof(bool), typeof(LensLayer),
            new PropertyMetadata(true, OnVisualPropertyChanged));

    public bool LensEnabled
    {
        get => (bool)GetValue(LensEnabledProperty);
        set => SetValue(LensEnabledProperty, value);
    }

    public double ImageOpacity
    {
        get => (double)GetValue(ImageOpacityProperty);
        set => SetValue(ImageOpacityProperty, value);
    }

    public new CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    private const float BlurAmount = 12f;

    private readonly Border _veil = new();
    private SpriteVisual? _glass;
    private CompositionRoundedRectangleGeometry? _geometry;

    public LensLayer()
    {
        IsHitTestVisible = false;
        _veil.Opacity = 0;
        Children.Add(_veil);
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        SizeChanged += (_, _) => UpdateGeometry();
        ActualThemeChanged += (_, _) => ApplyState();
        ApplyState();
    }

    private static void OnVisualPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((LensLayer)d).ApplyState();

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Chế độ máy yếu (tắt toàn bộ hiệu ứng) ⇒ không tạo lớp làm mờ: đọc
        // pixel nền liên tục là một trong những thứ tốn năng lượng nhất.
        if (EffectsService.Enabled) EnsureVisual();
        GlassState.Changed += ApplyState;
        EffectsService.Changed += OnEffectsChanged;
        ApplyState();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        GlassState.Changed -= ApplyState;
        EffectsService.Changed -= OnEffectsChanged;
    }

    /// <summary>Người dùng bật/tắt hiệu ứng → tạo/bỏ lớp làm mờ cho khớp.</summary>
    private void OnEffectsChanged()
    {
        if (EffectsService.Enabled) EnsureVisual();
        ApplyState();
    }

    private void EnsureVisual()
    {
        if (_glass != null) return;
        try
        {
            var compositor = ElementCompositionPreview.GetElementVisual(this).Compositor;
            var backdrop = compositor.CreateBackdropBrush();
            var blur = new GaussianBlurEffect
            {
                BlurAmount = BlurAmount,
                BorderMode = EffectBorderMode.Hard,
                Optimization = EffectOptimization.Speed,
                Source = new CompositionEffectSourceParameter("Backdrop"),
            };
            var brush = compositor.CreateEffectFactory(blur).CreateBrush();
            brush.SetSourceParameter("Backdrop", backdrop);
            _glass = compositor.CreateSpriteVisual();
            _glass.Brush = brush;
            _geometry = compositor.CreateRoundedRectangleGeometry();
            _glass.Clip = compositor.CreateGeometricClip(_geometry);
            ElementCompositionPreview.SetElementChildVisual(this, _glass);
            UpdateGeometry();
        }
        catch
        {
            _glass = null;
            _geometry = null;
        }
    }

    private void UpdateGeometry()
    {
        if (_glass == null || _geometry == null) return;
        var w = (float)Math.Max(0, ActualWidth);
        var h = (float)Math.Max(0, ActualHeight);
        _glass.Size = new Vector2(w, h);
        _geometry.Size = new Vector2(w, h);
        var r = (float)CornerRadius.TopLeft;
        _geometry.CornerRadius = new Vector2(r, r);
    }

    private void ApplyState()
    {
        _veil.CornerRadius = CornerRadius;
        UpdateGeometry();
        if (!EffectsService.Enabled)
        {
            // Tắt hiệu ứng: thẻ chỉ còn lớp màu acrylic, không làm mờ nền.
            if (_glass != null) _glass.Opacity = 0;
            _veil.Opacity = 0;
            return;
        }
        if (!LensEnabled)
        {
            if (_glass != null) _glass.Opacity = 0;
            _veil.Opacity = 0;
            return;
        }
        var factor = Math.Clamp(GlassState.GlassFactor, 0, 2);
        var lens = Math.Clamp(factor * 3.0, 0, 1);
        if (_glass != null)
            _glass.Opacity = (float)Math.Clamp(ImageOpacity * lens, 0, 1);
        var veil = Math.Clamp((factor - 1) * 0.55, 0, 0.75);
        _veil.Opacity = veil;
        _veil.Background = ActualTheme == ElementTheme.Dark ? _veilDark : _veilLight;
    }

    private static readonly SolidColorBrush _veilDark =
        new(Color.FromArgb(255, 5, 7, 15));

    private static readonly SolidColorBrush _veilLight =
        new(Color.FromArgb(255, 233, 239, 251));
}
