using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
namespace HoYoLauncherModsWinUI.Services;
public static class ImageTransitionHelper
{
    public const string None = "none";
    public const string Fade = "fade";
    public const string PushVertical = "pushVertical";
    public const string PushHorizontal = "pushHorizontal";
    public const string Perspective = "perspective";
    public const string SettingFade = "Làm mờ dần";
    public const string SettingPushVertical = "Đẩy dọc";
    public const string SettingPushHorizontal = "Trượt ngang";
    public const string SettingPerspective = "Phối cảnh";
    public const string SettingNone = "Không hiệu ứng";
    public static bool IsValid(string? effect) =>
        effect == None || effect == Fade || effect == PushVertical || effect == PushHorizontal || effect == Perspective;
    public static string Normalize(string? effect) => IsValid(effect) ? effect! : None;
    public static TimeSpan DefaultDuration { get; set; } = TimeSpan.FromMilliseconds(600);
    public static void RunTransition(
        string? effect,
        Image incoming, TranslateTransform incomingTransform,
        Image outgoing, TranslateTransform outgoingTransform,
        double width, double height,
        Action? onCompleted,
        TimeSpan? duration = null)
    {
        incomingTransform.X = 0;
        incomingTransform.Y = 0;
        incoming.Opacity = 1;
        incoming.Visibility = Visibility.Visible;
        // Chế độ máy yếu (tắt toàn bộ hiệu ứng): không chạy chuyển động, hiện
        // thẳng ảnh mới — khỏi tốn CPU chạy Storyboard.
        if (!EffectsService.Enabled)
        {
            ResetElement(outgoing, outgoingTransform);
            onCompleted?.Invoke();
            return;
        }
        var d = duration ?? DefaultDuration;
        var sb = new Storyboard();
        var animated = false;
        switch (Normalize(effect))
        {
            case Fade:
            {
                var outOpacity = new DoubleAnimation { To = 0, Duration = d };
                Storyboard.SetTarget(outOpacity, outgoing);
                Storyboard.SetTargetProperty(outOpacity, "Opacity");
                sb.Children.Add(outOpacity);
                var inOpacity = new DoubleAnimation { From = 0, To = 1, Duration = d };
                Storyboard.SetTarget(inOpacity, incoming);
                Storyboard.SetTargetProperty(inOpacity, "Opacity");
                sb.Children.Add(inOpacity);
                animated = true;
                break;
            }
            case PushVertical:
            {
                var outY = new DoubleAnimation { To = -height, Duration = d, EasingFunction = Ease() };
                Storyboard.SetTarget(outY, outgoingTransform);
                Storyboard.SetTargetProperty(outY, "Y");
                sb.Children.Add(outY);
                incomingTransform.Y = height;
                var inY = new DoubleAnimation { To = 0, Duration = d, EasingFunction = Ease() };
                Storyboard.SetTarget(inY, incomingTransform);
                Storyboard.SetTargetProperty(inY, "Y");
                sb.Children.Add(inY);
                animated = true;
                break;
            }
            case PushHorizontal:
            {
                var outX = new DoubleAnimation { To = -width, Duration = d, EasingFunction = Ease() };
                Storyboard.SetTarget(outX, outgoingTransform);
                Storyboard.SetTargetProperty(outX, "X");
                sb.Children.Add(outX);
                incomingTransform.X = width;
                var inX = new DoubleAnimation { To = 0, Duration = d, EasingFunction = Ease() };
                Storyboard.SetTarget(inX, incomingTransform);
                Storyboard.SetTargetProperty(inX, "X");
                sb.Children.Add(inX);
                animated = true;
                break;
            }
            case Perspective:
            {
                var outProj = GetOrCreateProjection(outgoing);
                var inProj = GetOrCreateProjection(incoming);
                var outRot = new DoubleAnimation { To = 85, Duration = d, EasingFunction = Ease() };
                Storyboard.SetTarget(outRot, outProj);
                Storyboard.SetTargetProperty(outRot, "RotationX");
                sb.Children.Add(outRot);
                var outFade = new DoubleAnimation { To = 0.25, Duration = d, EasingFunction = Ease() };
                Storyboard.SetTarget(outFade, outgoing);
                Storyboard.SetTargetProperty(outFade, "Opacity");
                sb.Children.Add(outFade);
                inProj.RotationX = -85;
                var inRot = new DoubleAnimation { To = 0, Duration = d, EasingFunction = Ease() };
                Storyboard.SetTarget(inRot, inProj);
                Storyboard.SetTargetProperty(inRot, "RotationX");
                sb.Children.Add(inRot);
                var inFade = new DoubleAnimation { From = 0.25, To = 1, Duration = d, EasingFunction = Ease() };
                Storyboard.SetTarget(inFade, incoming);
                Storyboard.SetTargetProperty(inFade, "Opacity");
                sb.Children.Add(inFade);
                animated = true;
                break;
            }
        }
        if (!animated)
        {
            ResetElement(outgoing, outgoingTransform);
            incoming.Visibility = Visibility.Visible;
            onCompleted?.Invoke();
            return;
        }
        sb.Completed += (_, _) =>
        {
            ResetElement(outgoing, outgoingTransform);
            onCompleted?.Invoke();
        };
        sb.Begin();
    }
    public static void ShowInstant(
        Image incoming, TranslateTransform incomingTransform,
        Image outgoing, TranslateTransform outgoingTransform)
    {
        incomingTransform.X = 0;
        incomingTransform.Y = 0;
        incoming.Opacity = 1;
        incoming.Visibility = Visibility.Visible;
        ResetElement(outgoing, outgoingTransform);
    }
    private static void ResetElement(Image image, TranslateTransform transform)
    {
        transform.X = 0;
        transform.Y = 0;
        image.Opacity = 1;
        image.Visibility = Visibility.Collapsed;
        if (image.Projection is PlaneProjection) image.Projection = null;
    }
    private static PlaneProjection GetOrCreateProjection(Image image)
    {
        if (image.Projection is PlaneProjection p) return p;
        p = new PlaneProjection();
        image.Projection = p;
        return p;
    }
    private static QuadraticEase Ease() => new() { EasingMode = EasingMode.EaseInOut };
}
