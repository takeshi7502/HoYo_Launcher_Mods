using System;
using System.Numerics;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;

namespace HoYoLauncherModsWinUI.Controls;

/// <summary>
/// Danh sách cuộn có hai mép mờ dần (top / bottom fade) — "danh sách nhân vật ở
/// dưới cùng mờ dần" để mắt thấy còn nội dung và việc cuộn trông mượt hơn.
///
/// Cách làm: ScrollViewer chạy bình thường, nhưng hai lớp phủ gradient được gắn
/// thẳng vào lớp composition (chạy trên GPU, không bị cắt theo lưới layout) và neo
/// vào ScrollViewer — nên chúng đứng yên tại chỗ trong khi nội dung trượt bên dưới.
///
/// Màu lớp phủ phải trùng màu thẻ kính phía sau (nội dung luôn nằm trên thẻ), nhờ
/// vậy mép mờ hoà liền vào nền thẻ thay vì lộ một dải màu lạ. Control tự đọc màu từ
/// brush <see cref="FadeBrush"/> (mặc định LgCardAcrylic của theme đang dùng) và tự
/// cập nhật khi đổi sáng/tối.
/// </summary>
public sealed class FadeScrollViewer : Grid
{
    private readonly ScrollViewer _scroller;
    private readonly Border _topFade;
    private readonly Border _bottomFade;
    private readonly Border _contentHost = new()
    {
        HorizontalAlignment = HorizontalAlignment.Stretch,
        VerticalAlignment = VerticalAlignment.Top,
        Background = new SolidColorBrush(Colors.Transparent),
    };

    /// <summary>
    /// Bản sao trong suốt của khung nhìn, gắn vào composition để chụp được nội
    /// dung đang hiển thị (ScrollViewer có <c>IsTabStop=False</c> nên không có
    /// composition visual riêng; xem <see cref="RefreshViewportSurface"/>).
    /// </summary>
    private readonly Border _viewport;
    private Microsoft.UI.Composition.CompositionVisualSurface? _viewportSurface;
    private Microsoft.UI.Composition.CompositionSurfaceBrush? _viewportBrush;
    private Microsoft.UI.Composition.SpriteVisual? _viewportSprite;

    private double _topFadeHeight = 0;
    private double _bottomFadeHeight = 56;

    // ── Thanh cuộn tự vẽ ───────────────────────────────────────────────────
    // ScrollBar mặc định của WinUI là lớp phủ tự ẩn: chỉ hiện khi rê chuột vào
    // hoặc đang cuộn, nên nhìn ảnh chụp tĩnh thì "không có thanh cuộn" và người
    // dùng tưởng danh sách không cuộn được. Ở đây vẽ một thanh mảnh luôn hiện
    // khi còn nội dung, kéo được, và bấm vào rãnh để cuộn từng trang.
    private const double ScrollBarWidth = 6;
    private const double ScrollBarGutter = 4;
    private readonly Border _sbTrack;
    private readonly Border _sbThumb;
    private readonly TranslateTransform _thumbShift = new();
    private bool _draggingThumb;
    private double _dragStartY;
    private double _dragStartOffset;
    private double _lastViewport = -1;
    private double _lastScrollable = -1;

    public FadeScrollViewer()
    {
        _scroller = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            // Thanh cuộn hệ thống tắt hẳn — đã có thanh tự vẽ bên dưới.
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollMode = ScrollMode.Enabled,
            HorizontalScrollMode = ScrollMode.Disabled,
            // Nội dung phải luôn đo theo bề ngang khung nhìn: ItemsWrapGrid cần biết
            // bề rộng để chia cột, nếu đo vô hạn (mặc định của ScrollViewer dọc) thì
            // lưới xếp mọi thứ thành một hàng và danh sách không bao giờ cao lên,
            // kéo theo việc không có gì để cuộn.
            VerticalContentAlignment = VerticalAlignment.Top,
            IsTabStop = false,
            Background = new SolidColorBrush(Colors.Transparent),
        };
        _scroller.Content = _contentHost;
        _scroller.ViewChanged += (_, _) =>
        {
            UpdateFades();
            UpdateScrollBar();
        };

        _topFade = CreateFadeLayer();
        _bottomFade = CreateFadeLayer();
        _viewport = new Border
        {
            IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Visibility = Visibility.Collapsed,
        };

        _sbTrack = new Border
        {
            Width = ScrollBarWidth,
            CornerRadius = new CornerRadius(ScrollBarWidth / 2),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Stretch,
            Margin = new Thickness(0, ScrollBarGutter, ScrollBarGutter, ScrollBarGutter),
            Visibility = Visibility.Collapsed,
        };
        _sbTrack.PointerPressed += OnTrackPressed;

        _sbThumb = new Border
        {
            Width = ScrollBarWidth,
            CornerRadius = new CornerRadius(ScrollBarWidth / 2),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, ScrollBarGutter, ScrollBarGutter, ScrollBarGutter),
            RenderTransform = _thumbShift,
            Visibility = Visibility.Collapsed,
        };
        _sbThumb.PointerPressed += OnThumbPressed;
        _sbThumb.PointerMoved += OnThumbMoved;
        _sbThumb.PointerReleased += OnThumbReleased;
        _sbThumb.PointerCaptureLost += (_, _) => _draggingThumb = false;

        Children.Add(_scroller);
        Children.Add(_topFade);
        Children.Add(_bottomFade);
        Children.Add(_viewport);
        Children.Add(_sbTrack);
        Children.Add(_sbThumb);

        // Lưới không tự nhận sự kiện lăn chuột của ScrollViewer con khi ScrollViewer
        // đã xử lý xong — handler này chỉ chạy khi nó KHÔNG xử lý (ví dụ khi cả
        // trang nằm trong Viewbox), lúc đó tự cuộn để chuột vẫn dùng được.
        PointerWheelChanged += OnWheelFallback;

        SizeChanged += (_, _) =>
        {
            RefreshViewportSurface();
            UpdateFades();
            UpdateScrollBar();
        };
        LayoutUpdated += (_, _) =>
        {
            RefreshViewportSurface();
            UpdateScrollBar();
        };
        Loaded += (_, _) =>
        {
            Services.ThemeService.ThemeChanged -= OnThemeChanged;
            Services.ThemeService.ThemeChanged += OnThemeChanged;
            ApplyFadeColor();
            ApplyScrollBarColor();
            UpdateFades();
            UpdateScrollBar();
        };
        Unloaded += (_, _) => Services.ThemeService.ThemeChanged -= OnThemeChanged;
    }

    /// <summary>
    /// Nội dung cuộn. Đặt trong một Grid có <c>HorizontalAlignment=Stretch</c> để nội
    /// dung luôn đo theo bề ngang của khung nhìn (ItemsWrapGrid mới biết chia cột và
    /// danh sách mới cao lên để cuộn được).
    /// </summary>
    public object? Content
    {
        get => _contentHost.Child;
        set => _contentHost.Child = value as UIElement;
    }

    /// <summary>Đệm trong nội dung cuộn.</summary>
    public Thickness ContentPadding
    {
        get => _scroller.Padding;
        set => _scroller.Padding = value;
    }

    /// <summary>Chiều cao mép mờ phía trên (pixel). 0 = không mờ.</summary>
    public double TopFadeHeight
    {
        get => _topFadeHeight;
        set { _topFadeHeight = Math.Max(0, value); UpdateFades(); }
    }

    /// <summary>Chiều cao mép mờ phía dưới (pixel).</summary>
    public double BottomFadeHeight
    {
        get => _bottomFadeHeight;
        set { _bottomFadeHeight = Math.Max(0, value); UpdateFades(); }
    }

    /// <summary>
    /// Chế độ hiện thanh cuộn **hệ thống**. Mặc định <c>Hidden</c> vì control đã tự
    /// vẽ thanh cuộn luôn hiện (xem <see cref="UpdateScrollBar"/>); đặt <c>Auto</c>
    /// nếu muốn dùng lại thanh của WinUI (nó tự ẩn khi không rê chuột).
    /// </summary>
    public ScrollBarVisibility VerticalScrollBarVisibility
    {
        get => _scroller.VerticalScrollBarVisibility;
        set => _scroller.VerticalScrollBarVisibility = value;
    }

    /// <summary>
    /// Brush quyết định màu lớp phủ. Để trống thì lấy token LgFadeColor của theme
    /// đang dùng (trùng màu thẻ kính); đặt brush khác nếu danh sách nằm trên nền khác.
    /// </summary>
    public Brush? FadeBrush { get; set; }

    /// <summary>Cuộn về đầu danh sách.</summary>
    public void ScrollToTop() => _scroller.ChangeView(null, 0, null, disableAnimation: true);

    /// <summary>ScrollViewer bên trong (nếu cần thao tác trực tiếp).</summary>
    public ScrollViewer Scroller => _scroller;

    private Border CreateFadeLayer()
    {
        var border = new Border
        {
            IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Visibility = Visibility.Collapsed,
        };
        // Lớp phủ nằm trên nội dung nhưng phải nằm ngoài vùng layout của ScrollViewer:
        // gắn vào composition để nó không bị cắt và không đẩy layout.
        ElementCompositionPreview.SetIsTranslationEnabled(border, true);
        return border;
    }

    private void OnThemeChanged() => DispatcherQueue?.TryEnqueue(() =>
    {
        ApplyFadeColor();
        ApplyScrollBarColor();
        UpdateFades();
    });

    private void ApplyFadeColor()
    {
        var brush = FadeBrush ?? Services.ThemeService.GetBrush("LgFadeColor");
        var color = brush is SolidColorBrush solid ? solid.Color : Color.FromArgb(255, 20, 26, 44);
        _topFade.Background = MakeGradient(color, fromTop: true);
        _bottomFade.Background = MakeGradient(color, fromTop: false);
    }

    /// <summary>
    /// Gradient dọc: sát mép thì đặc (che nội dung), xa mép thì trong suốt. Dùng
    /// nhiều điểm dừng để đường cong mềm đúng kiểu fade, không bị "vạch" ở giữa.
    /// </summary>
    private static LinearGradientBrush MakeGradient(Color color, bool fromTop)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0.5, 0),
            EndPoint = new Point(0.5, 1),
        };
        var stops = new (double Offset, double Alpha)[]
        {
            (0.00, 1.00),
            (0.28, 0.72),
            (0.55, 0.38),
            (0.80, 0.12),
            (1.00, 0.00),
        };
        foreach (var (offset, alpha) in stops)
        {
            var at = fromTop ? offset : 1 - offset;
            brush.GradientStops.Add(new GradientStop
            {
                Offset = at,
                Color = Color.FromArgb((byte)Math.Round(alpha * 255), color.R, color.G, color.B),
            });
        }
        return brush;
    }

    /// <summary>
    /// Chụp đúng phần nội dung đang hiển thị của ScrollViewer thành một surface
    /// composition và vẽ nó lên control.
    ///
    /// Vì sao phải làm thế: XAML chỉ cho một phần tử UIElement nằm trong một chỗ
    /// trên cây (ScrollViewer lấy mất ContentPresenter), nên không thể "vẽ lại" nội
    /// dung để đặt gradient mờ lên trên mà vẫn giữ được cuộn thật. Còn
    /// CompositionVisualSurface cần một visual đã commit — ScrollViewer đặt
    /// IsTabStop=False nên không có visual riêng. Vì vậy control này giữ một Border
    /// trong suốt phủ khít khung nhìn: nó nằm trong cây XAML, cùng vị trí và cùng
    /// kích thước với ScrollViewer, nên surface chụp từ nó cho ra đúng khung hình
    /// đang hiển thị. Border đó không bắt chuột nên mọi thao tác cuộn vẫn xuống
    /// ScrollViewer bên dưới.
    /// </summary>
    private void RefreshViewportSurface()
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 0 || h <= 0)
        {
            if (_viewportSprite is not null) _viewportSprite.IsVisible = false;
            return;
        }

        if (_viewportSurface is null)
        {
            var compositor = ElementCompositionPreview.GetElementVisual(_viewport).Compositor;
            _viewportSurface = compositor.CreateVisualSurface();
            _viewportBrush = compositor.CreateSurfaceBrush(_viewportSurface);
            _viewportBrush.Stretch = CompositionStretch.None;
            _viewportBrush.HorizontalAlignmentRatio = 0f;
            _viewportBrush.VerticalAlignmentRatio = 0f;
            var sprite = compositor.CreateSpriteVisual();
            _viewportSprite = sprite;
            sprite.Brush = _viewportBrush;
            sprite.RelativeSizeAdjustment = Vector2.One;
            sprite.IsHitTestVisible = false;
            ElementCompositionPreview.SetElementChildVisual(this, sprite);
        }

        _viewportSurface.SourceVisual = ElementCompositionPreview.GetElementVisual(_viewport);
        _viewportSurface.SourceSize = new Vector2((float)w, (float)h);
        _viewportSurface.SourceOffset = Vector2.Zero;
        if (_viewportSprite is not null) _viewportSprite.IsVisible = true;
        _viewport.Visibility = Visibility.Visible;
    }

    /// <summary>
    /// Chỉ hiện mép mờ khi thật sự còn nội dung để cuộn về phía đó — danh sách ngắn
    /// thì không bị tối hai đầu.
    /// </summary>
    private void UpdateFades()
    {
        var canScroll = _scroller.ScrollableHeight > 1;
        var offset = _scroller.VerticalOffset;

        var showTop = canScroll && offset > 1 && _topFadeHeight > 0;
        _topFade.Visibility = showTop ? Visibility.Visible : Visibility.Collapsed;
        if (showTop)
        {
            _topFade.Height = _topFadeHeight;
            _topFade.VerticalAlignment = VerticalAlignment.Top;
        }

        var showBottom = canScroll && offset < _scroller.ScrollableHeight - 1 && _bottomFadeHeight > 0;
        _bottomFade.Visibility = showBottom ? Visibility.Visible : Visibility.Collapsed;
        if (showBottom)
        {
            _bottomFade.Height = _bottomFadeHeight;
            _bottomFade.VerticalAlignment = VerticalAlignment.Bottom;
        }
    }

    // ── Thanh cuộn tự vẽ ───────────────────────────────────────────────────────

    private void ApplyScrollBarColor()
    {
        var dark = ActualTheme == ElementTheme.Dark;
        _sbTrack.Background = new SolidColorBrush(dark
            ? Color.FromArgb(38, 255, 255, 255)
            : Color.FromArgb(30, 16, 20, 32));
        _sbThumb.Background = new SolidColorBrush(dark
            ? Color.FromArgb(132, 255, 255, 255)
            : Color.FromArgb(120, 16, 20, 32));
    }

    /// <summary>
    /// Cập nhật rãnh + con trượt theo tỉ lệ khung nhìn / tổng chiều cao nội dung.
    /// Chỉ hiện khi thật sự cuộn được — danh sách ngắn thì không có thanh nào.
    /// </summary>
    private void UpdateScrollBar()
    {
        var viewport = _scroller.ViewportHeight;
        var scrollable = _scroller.ScrollableHeight;

        // LayoutUpdated gọi rất thường xuyên: bỏ qua khi số đo chưa đổi.
        if (Math.Abs(viewport - _lastViewport) < 0.5 && Math.Abs(scrollable - _lastScrollable) < 0.5)
        {
            UpdateThumbPosition();
            return;
        }
        _lastViewport = viewport;
        _lastScrollable = scrollable;

        var trackHeight = ActualHeight - ScrollBarGutter * 2;
        if (scrollable <= 1 || viewport <= 1 || trackHeight <= 0)
        {
            _sbTrack.Visibility = Visibility.Collapsed;
            _sbThumb.Visibility = Visibility.Collapsed;
            _sbThumbHeight = 0;
            return;
        }

        _sbTrack.Visibility = Visibility.Visible;
        _sbThumb.Visibility = Visibility.Visible;

        var thumbHeight = Math.Max(26, trackHeight * (viewport / (viewport + scrollable)));
        _sbThumbHeight = Math.Min(thumbHeight, trackHeight);
        _sbThumb.Height = _sbThumbHeight;
        UpdateThumbPosition();
    }

    private double _sbThumbHeight;

    private void UpdateThumbPosition()
    {
        if (_sbThumbHeight <= 0) return;
        var trackHeight = ActualHeight - ScrollBarGutter * 2;
        var maxShift = Math.Max(0, trackHeight - _sbThumbHeight);
        var scrollable = _scroller.ScrollableHeight;
        var ratio = scrollable <= 0 ? 0 : Math.Clamp(_scroller.VerticalOffset / scrollable, 0, 1);
        _thumbShift.Y = maxShift * ratio;
    }

    private void OnThumbPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        _draggingThumb = true;
        _dragStartY = e.GetCurrentPoint(this).Position.Y;
        _dragStartOffset = _scroller.VerticalOffset;
        _sbThumb.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void OnThumbMoved(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (!_draggingThumb) return;
        var trackHeight = Math.Max(1, ActualHeight - ScrollBarGutter * 2);
        var maxShift = Math.Max(1, trackHeight - _sbThumbHeight);
        var perPixel = _scroller.ScrollableHeight / maxShift;
        var y = e.GetCurrentPoint(this).Position.Y;
        var target = _dragStartOffset + (y - _dragStartY) * perPixel;
        _scroller.ChangeView(null, Math.Clamp(target, 0, _scroller.ScrollableHeight), null, disableAnimation: true);
        e.Handled = true;
    }

    private void OnThumbReleased(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        _draggingThumb = false;
        _sbThumb.ReleasePointerCapture(e.Pointer);
        e.Handled = true;
    }

    /// <summary>Bấm vào rãnh: cuộn một trang về phía vừa bấm.</summary>
    private void OnTrackPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        var y = e.GetCurrentPoint(this).Position.Y;
        var page = Math.Max(40, _scroller.ViewportHeight * 0.9);
        var up = y < ScrollBarGutter + _thumbShift.Y + _sbThumbHeight / 2;
        var target = _scroller.VerticalOffset + (up ? -page : page);
        _scroller.ChangeView(null, Math.Clamp(target, 0, _scroller.ScrollableHeight), null, disableAnimation: true);
        e.Handled = true;
    }

    /// <summary>
    /// Dự phòng cho trường hợp ScrollViewer không xử lý được con lăn (hay gặp khi
    /// control nằm trong <c>Viewbox</c>): handler này chỉ chạy khi sự kiện chưa bị
    /// xử lý, nên không bao giờ cuộn hai lần.
    /// </summary>
    private void OnWheelFallback(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (_scroller.ScrollableHeight <= 1) return;
        var delta = e.GetCurrentPoint(this).Properties.MouseWheelDelta;
        if (delta == 0) return;
        var target = _scroller.VerticalOffset - delta * 0.6;
        _scroller.ChangeView(null, Math.Clamp(target, 0, _scroller.ScrollableHeight), null, disableAnimation: true);
        e.Handled = true;
    }
}
