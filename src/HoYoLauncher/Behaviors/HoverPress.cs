using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using HoYoLauncherModsWinUI.Services;

namespace HoYoLauncherModsWinUI.Behaviors;

/// <summary>
/// Hiệu ứng nhấn "mềm" cho mọi thể tương tác: rê chuột vào thì PHỒNG LÊN nhẹ,
/// nhấn thì LÚN XUỐNG, thả ra thì NẢY LÊN có đàn hồi (như giọt nước).
///
/// ── Vì sao bản này chạy trên GPU ────────────────────────────────────────────
/// Bản cũ tự tính lò xo trong <c>CompositionTarget.Rendering</c>. Sự kiện đó bám
/// theo vòng dựng hình của cửa sổ ⇒ app VẼ LIÊN TỤC 60 khung/s ngay cả khi
/// không có gì chuyển động, và mỗi khung hình phải ghi giá trị vào cây XAML
/// (ghi là vẽ lại trên CPU). Đó chính là lý do CPU bị gánh nặng và tab chuyển bị
/// giật.
///
/// Bản này chuyển việc co giãn sang COMPOSITION: giá trị scale / dịch chuyển do
/// compositor tính và áp thẳng lên GPU (Vector2KeyFrameAnimation /
/// Vector3KeyFrameAnimation trên "Scale" và "Translation" của visual) — UI thread
/// không còn tính tay từng khung hình nữa, và app không còn bị ép vẽ khi đứng yên.
/// Nếu máy không chạy nổi composition thì hiệu ứng chỉ "nhảy" luôn (không co),
/// không hỏng gì.
///
/// Tham số (đặt trong XAML):
///   beh:HoverPress.Enabled="True"
///   beh:HoverPress.HoverScale="1.05"   độ phồng khi rê chuột vào
///   beh:HoverPress.PressScale="0.93"   độ lún khi nhấn
///   beh:HoverPress.Lift="-6"           dịch lên (px) khi rê chuột vào
///   beh:HoverPress.Sink="2"            dịch xuống (px) khi nhấn
/// </summary>
public static class HoverPress
{
    // ── Thời lượng chuyển động (ms) ────────────────────────────────────────
    private const int HoverDurationMs = 240;
    private const int PressDurationMs = 90;
    private const int ReleaseDurationMs = 300;

    /// <summary>
    /// Thời gian chờ trước khi co lại sau khi chuột rời khỏi phần tử.
    ///
    /// Vì sao cần: khi phần tử PHỒNG LÊN (hoặc nâng lên) ngay dưới con trỏ, con
    /// trỏ có thể lọt ra ngoài mép nó → bắn `PointerExited` → phần tử co lại → con
    /// trỏ lại vào → `PointerEntered` → phồng lên… lặp lại, thành lúc được lúc
    /// không. Giữ trạng thái hover thêm một nhịp ngắn là hết.
    /// </summary>
    private const double ExitGraceSeconds = 0.12;

    public static readonly DependencyProperty EnabledProperty =
        DependencyProperty.RegisterAttached("Enabled", typeof(bool), typeof(HoverPress),
            new PropertyMetadata(false, OnEnabledChanged));
    public static void SetEnabled(DependencyObject obj, bool value) => obj.SetValue(EnabledProperty, value);
    public static bool GetEnabled(DependencyObject obj) => (bool)obj.GetValue(EnabledProperty);

    public static readonly DependencyProperty HoverScaleProperty =
        DependencyProperty.RegisterAttached("HoverScale", typeof(double), typeof(HoverPress),
            new PropertyMetadata(1.05));
    public static void SetHoverScale(DependencyObject obj, double value) => obj.SetValue(HoverScaleProperty, value);
    public static double GetHoverScale(DependencyObject obj) => (double)obj.GetValue(HoverScaleProperty);

    public static readonly DependencyProperty PressScaleProperty =
        DependencyProperty.RegisterAttached("PressScale", typeof(double), typeof(HoverPress),
            new PropertyMetadata(0.93));
    public static void SetPressScale(DependencyObject obj, double value) => obj.SetValue(PressScaleProperty, value);
    public static double GetPressScale(DependencyObject obj) => (double)obj.GetValue(PressScaleProperty);

    public static readonly DependencyProperty LiftProperty =
        DependencyProperty.RegisterAttached("Lift", typeof(double), typeof(HoverPress),
            new PropertyMetadata(-6.0));
    public static void SetLift(DependencyObject obj, double value) => obj.SetValue(LiftProperty, value);
    public static double GetLift(DependencyObject obj) => (double)obj.GetValue(LiftProperty);

    public static readonly DependencyProperty SinkProperty =
        DependencyProperty.RegisterAttached("Sink", typeof(double), typeof(HoverPress),
            new PropertyMetadata(2.0));
    public static void SetSink(DependencyObject obj, double value) => obj.SetValue(SinkProperty, value);
    public static double GetSink(DependencyObject obj) => (double)obj.GetValue(SinkProperty);

    /// <summary>
    /// Tên phần tử con (nằm trong cây XAML) được co giãn. Rỗng = co chính phần
    /// tử được gắn.
    ///
    /// Vì sao cần tách: phần tử ĐƯỢC co thì mép của nó cũng dịch theo, mà vùng
    /// bắt chuột cũng theo mép đó. Nếu phần tử vừa nhận chuột vừa được co thì
    /// chuột có thể lọt ra ngoài mép → PointerExited → co lại → PointerEntered →
    /// lặp lại (hiệu ứng lúc được lúc không). Tách ra thì mép phần tử nhận chuột
    /// đứng yên, còn phần tử con bên trong co thoải mái.
    /// </summary>
    public static readonly DependencyProperty TargetNameProperty =
        DependencyProperty.RegisterAttached("TargetName", typeof(string), typeof(HoverPress),
            new PropertyMetadata(""));
    public static void SetTargetName(DependencyObject obj, string value) => obj.SetValue(TargetNameProperty, value);
    public static string GetTargetName(DependencyObject obj) => (string)obj.GetValue(TargetNameProperty);

    /// <summary>
    /// Trạng thái của một phần tử được co. Visual/Scale/Translation là trạng
    /// thái phía COMPOSITOR (GPU giữ, CPU không phải tính tay).
    /// </summary>
    private sealed class Rig
    {
        /// <summary>Phần tử thật sự được co (có thể khác phần tử nhận chuột).</summary>
        public FrameworkElement Target = null!;
        public Visual? Visual;
        public Compositor? Compositor;
        /// <summary>"Scale" của Visual là Vector3 (z luôn = 1).</summary>
        public Vector3 Scale = Vector3.One;
        public Vector3 Translation = Vector3.Zero;
        public double CenterWidth;
        public double CenterHeight;
        public bool Over;
        public bool Pressed;
        public double ExitAt;
    }

    /// <summary>Rig theo phần tử NHẬN chuột (mạnh) — dùng để biết ai đang chạy.</summary>
    private static readonly Dictionary<FrameworkElement, Rig> Live = new();

    private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement el) return;
        if ((bool)e.NewValue)
        {
            LogAttach(el);
            // KHÔNG được bỏ qua khi chưa tạo được transform: lúc gắn, cây XAML
            // của khuôn mẫu chưa dựng nên phần tử con (TargetName) chưa tồn tại.
            el.PointerEntered += OnPointerEntered;
            el.PointerMoved += OnPointerMoved;
            el.PointerExited += OnPointerExited;
            el.PointerPressed += OnPointerPressed;
            el.PointerReleased += OnPointerReleased;
            el.PointerCanceled += OnPointerReleased;
            el.PointerCaptureLost += OnPointerReleased;
            el.Unloaded += OnUnloaded;
            el.Loaded += OnLoaded;
            Live[el] = GetRig(el);
        }
        else
        {
            el.PointerEntered -= OnPointerEntered;
            el.PointerMoved -= OnPointerMoved;
            el.PointerExited -= OnPointerExited;
            el.PointerPressed -= OnPointerPressed;
            el.PointerReleased -= OnPointerReleased;
            el.PointerCanceled -= OnPointerReleased;
            el.PointerCaptureLost -= OnPointerReleased;
            el.Unloaded -= OnUnloaded;
            el.Loaded -= OnLoaded;
            if (Live.Remove(el, out var old)) Reset(old);
        }
    }

    /// <summary>
    /// Lúc phần tử vừa được nạp vào cây, cây khuôn mẫu (và phần tử con có
    /// TargetName) mới tồn tại — tìm lại để gắn hiệu ứng ĐÚNG chỗ, rồi gắn visual.
    /// </summary>
    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        var el = (FrameworkElement)sender;
        var rig = GetRig(el);
        ResolveTarget(el, rig);
        // Visual được gắn LAZY ở lần đầu có hiệu ứng (AnimateTo) — không quét
        // hàng trăm thẻ trong danh sách ngay lúc dựng tab.
    }

    /// <summary>
    /// Thẻ bị gỡ khỏi cây (lưới cuộn và tái sử dụng) thì thôi theo dõi — nếu
    /// không, danh sách sẽ giữ tham chiếu tới mọi thẻ từng tạo ra.
    /// </summary>
    private static void OnUnloaded(object sender, RoutedEventArgs e)
    {
        var el = (FrameworkElement)sender;
        if (Live.Remove(el, out var old)) Reset(old);
    }

    /// <summary>
    /// Tìm lại phần tử con theo TargetName sau khi cây XAML đã dựng xong. Lúc
    /// gắn behavior (trong constructor / DataTemplate) cây chưa tồn tại nên lần
    /// đầu thường rớt về chính phần tử nhận chuột.
    /// </summary>
    private static void ResolveTarget(FrameworkElement host, Rig rig)
    {
        var name = GetTargetName(host);
        if (string.IsNullOrEmpty(name)) return;
        var target = FindByName(host, name);
        if (target is null || ReferenceEquals(target, rig.Target)) return;
        rig.Target = target;
        rig.Visual = null;
        rig.Compositor = null;
        rig.CenterWidth = rig.CenterHeight = 0;
    }

    /// <summary>
    /// Gắn visual của phần tử vào compositor. Trả về false nếu không được (máy
    /// không hỗ trợ) — lúc đó hiệu ứng chỉ nhảy luôn, không co.
    /// </summary>
    private static bool EnsureVisual(Rig rig)
    {
        if (rig.Visual is not null) return true;
        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(rig.Target);
            if (visual is null) return false;
            rig.Visual = visual;
            rig.Compositor = visual.Compositor;
            return true;
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("HoverPress", ex);
            rig.Visual = null;
            rig.Compositor = null;
            return false;
        }
    }

    /// <summary>Tìm phần tử con theo tên (x:Name trong cây XAML).</summary>
    private static FrameworkElement? FindByName(FrameworkElement root, string name)
    {
        if (root.Name == name) return root;
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            if (VisualTreeHelper.GetChild(root, i) is FrameworkElement child)
            {
                var found = FindByName(child, name);
                if (found is not null) return found;
            }
        }
        return null;
    }

    private static Rig GetRig(FrameworkElement host)
    {
        if (Live.TryGetValue(host, out var cached)) return cached;
        var name = GetTargetName(host);
        var target = string.IsNullOrEmpty(name) ? host : FindByName(host, name);
        if (target is null) target = host;
        var rig = new Rig { Target = target };
        Live[host] = rig;
        return rig;
    }

    // ══════════════════════════════════════════════════════════════════════
    //  PHẦN CO GIÃN — do COMPOSITOR chạy (GPU), UI thread chỉ "ra lệnh" 1 lần
    // ══════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Đặt tâm co giãn vào GIỮA phần tử (giống RenderTransformOrigin 0.5,0.5 của
    /// bản cũ). CenterPoint của Visual làm đúng việc đó.
    /// </summary>
    private static void UpdateCenterPoint(Rig rig)
    {
        var w = rig.Target.ActualWidth;
        var h = rig.Target.ActualHeight;
        if (w <= 0 || h <= 0) return;
        // Ghi lại mỗi lần: XAML engine có thể đặt lại CenterPoint lúc đo layout.
        rig.CenterWidth = w;
        rig.CenterHeight = h;
        if (rig.Visual is null) return;
        try
        {
            rig.Visual.CenterPoint = new Vector3((float)(w / 2), (float)(h / 2), 0f);
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("HoverPress.CenterPoint", ex);
        }
    }

    /// <summary>
    /// Chạy chuyển động tới đích. Nếu hiệu ứng đang TẮT (chế độ máy yếu) thì
    /// nhảy thẳng tới đích, không có chuyển động nào.
    /// </summary>
    private static void AnimateTo(Rig rig, double scale, double lift, int durationMs, bool overshoot)
    {
        var targetScale = new Vector3((float)scale, (float)scale, 1f);
        var targetTranslation = new Vector3(0f, (float)lift, 0f);

        if (!EffectsService.Enabled)
        {
            // Tắt hiệu ứng: LUÔN đứng yên, kể cả lúc rê chuột / nhấn.
            rig.Scale = Vector3.One;
            rig.Translation = Vector3.Zero;
            ApplyInstant(rig);
            return;
        }
        if (!EnsureVisual(rig))
        {
            rig.Scale = targetScale;
            rig.Translation = targetTranslation;
            ApplyInstant(rig);
            return;
        }

        UpdateCenterPoint(rig);
        var compositor = rig.Compositor;
        var visual = rig.Visual;
        if (compositor is null || visual is null)
        {
            ApplyInstant(rig);
            return;
        }

        try
        {
            var duration = TimeSpan.FromMilliseconds(durationMs);
            CompositionAnimationHelper.AnimateScale(compositor, visual,
                rig.Scale, targetScale, duration, overshoot);
            CompositionAnimationHelper.AnimateTranslation(compositor, visual, rig.Target,
                rig.Translation, targetTranslation, duration, overshoot);

            rig.Scale = targetScale;
            rig.Translation = targetTranslation;
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("HoverPress.Animate", ex);
            ApplyInstant(rig);
        }
    }

    /// <summary>Nhảy thẳng tới giá trị đích (không chuyển động).</summary>
    private static void ApplyInstant(Rig rig)
    {
        var visual = rig.Visual;
        if (visual is null) return;
        try
        {
            visual.StopAnimation("Scale");
            visual.StopAnimation("Translation");
            visual.Scale = rig.Scale;
            // "Translation" phải bật cờ trước khi ghi, nếu không ném
            // ArgumentException (xem LaunchPage.RunHeroTransition).
            ElementCompositionPreview.SetIsTranslationEnabled(rig.Target, true);
            visual.Properties.InsertVector3("Translation", rig.Translation);
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("HoverPress.Instant", ex);
        }
    }

    /// <summary>Trả phần tử về trạng thái ban đầu (không co, không nâng).</summary>
    private static void Reset(Rig rig)
    {
        rig.Over = false;
        rig.Pressed = false;
        rig.ExitAt = 0;
        rig.Scale = Vector3.One;
        rig.Translation = Vector3.Zero;
        ApplyInstant(rig);
    }

    /// <summary>
    /// Gọi khi người dùng TẮT toàn bộ hiệu ứng: mọi phần tử đang co phải về lại
    /// ngay, không để lại vết co giãn.
    /// </summary>
    public static void ResetAll()
    {
        // Chụp danh sách ra bản riêng: GoToState có thể làm template nạp lại và
        // bắn Loaded/Unloaded → sửa Live ngay lúc đang duyệt.
        foreach (var rig in new List<Rig>(Live.Values))
        {
            if (UseVisualState(rig))
            {
                // Control: trả về trạng thái "Normal" của template (có thể có
                // storyboard nhảy về 1.0 — chỉ xảy ra đúng một lần lúc tắt).
                SetVisualState(rig.Target, "Normal");
                continue;
            }
            Reset(rig);
        }
    }

    /// <summary>
    /// Dùng VisualStateManager (như các nút khác) khi phần tử được co là một
    /// Control — bộ dựng hình tự animate nên không tốn CPU lúc đứng yên.
    /// Với phần tử không phải Control thì rơi về composition (GPU).
    /// </summary>
    private static bool UseVisualState(Rig rig) => rig.Target is Control;

    private static void SetVisualState(FrameworkElement target, string state)
    {
        if (target is Control control) VisualStateManager.GoToState(control, state, true);
    }

    // ══════════════════════════════════════════════════════════════════════
    //  SỰ KIỆN CHUỘT
    // ══════════════════════════════════════════════════════════════════════

    private static void OnPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        var el = (FrameworkElement)sender;
        LogHover(el);
        var rig = GetRig(el);
        rig.Over = true;
        rig.ExitAt = 0;
        UpdateTargets(el, rig);
    }

    /// <summary>
    /// Dự phòng: nếu PointerEntered không tới (đôi khi phần tử nằm trong một
    /// lưới có tái sử dụng container) thì PointerMoved vẫn cho biết chuột đang
    /// ở trên.
    /// </summary>
    private static void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        var el = (FrameworkElement)sender;
        var rig = GetRig(el);
        if (rig.Over && rig.ExitAt <= 0) return;
        rig.Over = true;
        rig.ExitAt = 0;
        UpdateTargets(el, rig);
    }

    private static void OnPointerExited(object sender, PointerRoutedEventArgs e)
    {
        var el = (FrameworkElement)sender;
        var rig = GetRig(el);
        if (UseVisualState(rig))
        {
            // Trạng thái do VisualStateManager điều khiển: bộ dựng hình lo phần
            // animate nên không tốn CPU, và mép phần tử nhận chuột không đổi ⇒ không
            // có vòng lặp enter/exit.
            SetVisualState(rig.Target, rig.Pressed ? "Press" : "Normal");
            rig.Over = false;
            rig.ExitAt = 0;
            return;
        }
        // Chưa co lại ngay: chờ một nhịp ngắn xem chuột có quay lại không.
        rig.ExitAt = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency + ExitGraceSeconds;
        EnsureGraceTimer();
    }

    private static void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var el = (FrameworkElement)sender;
        var rig = GetRig(el);
        rig.Pressed = true;
        rig.ExitAt = 0;
        UpdateTargets(el, rig);
    }

    private static void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        var el = (FrameworkElement)sender;
        var rig = GetRig(el);
        rig.Pressed = false;
        if (UseVisualState(rig))
        {
            SetVisualState(rig.Target, rig.Over ? "Hover" : "Normal");
            return;
        }
        UpdateTargets(el, rig);
    }

    private static void UpdateTargets(FrameworkElement el, Rig rig)
    {
        if (UseVisualState(rig))
        {
            if (!EffectsService.Enabled) return;
            SetVisualState(rig.Target, rig.Pressed ? "Press" : "Hover");
            return;
        }
        if (rig.Pressed)
        {
            AnimateTo(rig, GetPressScale(el), GetSink(el), PressDurationMs, overshoot: false);
        }
        else if (rig.Over)
        {
            AnimateTo(rig, GetHoverScale(el), GetLift(el), HoverDurationMs, overshoot: true);
        }
        else
        {
            AnimateTo(rig, 1, 0, ReleaseDurationMs, overshoot: true);
        }
    }

    // ══════════════════════════════════════════════════════════════════════
    //  HẸN GIỜ CHỜ — chỉ chạy trong lúc "đợi xem chuột có quay lại không"
    // ══════════════════════════════════════════════════════════════════════
    //  KHÔNG dùng CompositionTarget.Rendering: sự kiện đó bám theo vòng dựng
    //  hình của cửa sổ nên app phải vẽ liên tục 60 khung/s ngay cả khi đứng
    //  yên — đó là nguồn CPU lớn nhất của launcher. Ở đây chỉ có một timer
    //  nhỏ chạy đúng lúc cần (vài trăm ms sau khi chuột rời phần tử).

    private static DispatcherQueueTimer? _graceTimer;

    private static void EnsureGraceTimer()
    {
        if (_graceTimer is not null) return;
        var queue = DispatcherQueue.GetForCurrentThread();
        if (queue is null) return;
        _graceTimer = queue.CreateTimer();
        _graceTimer.Interval = TimeSpan.FromMilliseconds(40);
        _graceTimer.IsRepeating = true;
        _graceTimer.Tick += OnGraceTick;
    }

    private static void OnGraceTick(DispatcherQueueTimer sender, object args)
    {
        var now = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        var pending = false;
        // Bản chụp để an toàn nếu UpdateTargets kéo theo sự kiện Loaded/Unloaded.
        foreach (var pair in new List<KeyValuePair<FrameworkElement, Rig>>(Live))
        {
            var rig = pair.Value;
            if (rig.ExitAt <= 0) continue;
            if (now < rig.ExitAt)
            {
                pending = true;
                continue;
            }
            rig.ExitAt = 0;
            rig.Over = false;
            rig.Pressed = false;
            if (UseVisualState(rig))
            {
                SetVisualState(rig.Target, "Normal");
                continue;
            }
            UpdateTargets(pair.Key, rig);
        }
        if (!pending) sender.Stop();
    }

    // ══════════════════════════════════════════════════════════════════════
    //  LOG
    // ══════════════════════════════════════════════════════════════════════

    private static bool _logged;

    private static void LogAttach(FrameworkElement element)
    {
        if (_logged) return;
        _logged = true;
        DiagnosticsLog.Append("HoverPress", "đã gắn lên " + element.GetType().Name);
    }

    private static bool _loggedHover;

    private static void LogHover(FrameworkElement element)
    {
        if (_loggedHover) return;
        _loggedHover = true;
        DiagnosticsLog.Append("HoverPress", Loc.Tf("hover đầu tiên trên {0}", element.GetType().Name));
    }
}
