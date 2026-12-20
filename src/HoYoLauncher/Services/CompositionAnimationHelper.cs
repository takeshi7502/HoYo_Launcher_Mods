using System;
using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;

namespace HoYoLauncherModsWinUI.Services;

/// <summary>
/// Chuyển động do COMPOSITOR (GPU) chạy cho các phần tử XAML.
///
/// Dùng đúng quy ước đã có trong dự án (xem LaunchPage.RunHeroTransition):
///   · "Scale" là thuộc tính Vector3 của Visual (visual.Scale);
///   · "Translation" là property của CompositionPropertySet, PHẢI gọi
///     SetIsTranslationEnabled(element, true) trước, nếu không sẽ ném
///     ArgumentException "The specified property was not found or cannot be
///     animated. Context: Translation";
///   · giá trị nền Visual / property được gán bằng ĐÍCH trước khi StartAnimation,
///     để khi animation kết thúc phần tử vẫn đứng đúng chỗ (không nhảy ngược lại);
///   · easing: Compositor.CreateCubicBezierEasingFunction (Windows App SDK 1.5).
///
/// UI thread chỉ gọi 1 lần để giao lệnh; từng khung hình do compositor tính và
/// áp trên GPU — không còn timer / CompositionTarget.Rendering trên CPU.
/// </summary>
public static class CompositionAnimationHelper
{
    /// <summary>
    /// Đường cong nảy: vọt nhẹ qua đích rồi lắng xuống (thay cho lò xo tự tính
    /// trước đây). Hai điểm điều khiển của cubic-bezier, y &gt; 1 tạo độ vọt.
    /// </summary>
    private static Vector2[] EasePoints(bool overshoot) => overshoot
        ? new[] { new Vector2(0.22f, 1.35f), new Vector2(0.50f, 1f) }
        : new[] { new Vector2(0.20f, 0f), new Vector2(0.20f, 1f) };

    /// <summary>Co giãn Visual ("Scale": Vector3; z luôn = 1).</summary>
    public static void AnimateScale(Compositor compositor, Visual visual,
        Vector3 from, Vector3 to, TimeSpan duration, bool overshoot)
    {
        var points = EasePoints(overshoot);
        var ease = compositor.CreateCubicBezierEasingFunction(points[0], points[1]);
        var animation = compositor.CreateVector3KeyFrameAnimation();
        animation.InsertKeyFrame(0f, from);
        animation.InsertKeyFrame(1f, to, ease);
        animation.Duration = duration;
        visual.StopAnimation("Scale");
        visual.Scale = to;                 // giá trị nền = đích
        visual.StartAnimation("Scale", animation);
    }

    /// <summary>Dịch chuyển Visual ("Translation": Vector3).</summary>
    public static void AnimateTranslation(Compositor compositor, Visual visual, UIElement element,
        Vector3 from, Vector3 to, TimeSpan duration, bool overshoot)
    {
        // BẮT BUỘC: không bật cờ này thì "Translation" không tồn tại và animation
        // ném ArgumentException (xem ghi chú trong LaunchPage.RunHeroTransition).
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var points = EasePoints(overshoot);
        var ease = compositor.CreateCubicBezierEasingFunction(points[0], points[1]);
        var animation = compositor.CreateVector3KeyFrameAnimation();
        animation.InsertKeyFrame(0f, from);
        animation.InsertKeyFrame(1f, to, ease);
        animation.Duration = duration;
        visual.StopAnimation("Translation");
        visual.Properties.InsertVector3("Translation", to);   // giá trị nền = đích
        visual.StartAnimation("Translation", animation);
    }
}
