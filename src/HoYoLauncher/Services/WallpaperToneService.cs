using System;
using System.IO;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;

namespace HoYoLauncherModsWinUI.Services;

/// <summary>
/// Đo độ sáng trung bình của ảnh nền để quyết định dùng chữ trắng hay chữ đen.
/// Ảnh được thu nhỏ về 32x32 rồi lấy trung bình theo công thức độ sáng tương đối
/// (Rec. 709), nên chi phí gần như bằng 0 kể cả khi đổi ảnh liên tục.
/// </summary>
public static class WallpaperToneService
{
    /// <summary>
    /// Trả về 0 (đen tuyền) .. 1 (trắng tuyền), hoặc null nếu không đọc được ảnh.
    /// Đọc thẳng bằng FileStream thay vì StorageFile: StorageFile.GetFileFromPathAsync
    /// ném lỗi với khá nhiều đường dẫn (ổ khác, thư mục lạ) và khi đó hàm cũ trả 0.5
    /// → luôn rơi vào theme tối, khiến chữ "không chịu" đổi màu theo ảnh nền.
    /// </summary>
    public static async Task<double?> GetLuminanceAsync(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        try
        {
            using var file = File.OpenRead(path);
            using var stream = file.AsRandomAccessStream();
            var decoder = await BitmapDecoder.CreateAsync(stream);
            var transform = new BitmapTransform
            {
                ScaledWidth = 32,
                ScaledHeight = 32,
                InterpolationMode = BitmapInterpolationMode.Fant,
            };
            var pixels = await decoder.GetPixelDataAsync(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Ignore,
                transform,
                ExifOrientationMode.IgnoreExifOrientation,
                ColorManagementMode.DoNotColorManage);
            var bytes = pixels.DetachPixelData();
            double sum = 0;
            var count = 0;
            for (var i = 0; i + 3 < bytes.Length; i += 4)
            {
                var b = bytes[i] / 255.0;
                var g = bytes[i + 1] / 255.0;
                var r = bytes[i + 2] / 255.0;
                sum += 0.2126 * r + 0.7152 * g + 0.0722 * b;
                count++;
            }
            return count == 0 ? null : Math.Clamp(sum / count, 0, 1);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Ngưỡng chọn theme: nền sáng → giao diện sáng (chữ đen), nền tối → chữ trắng.</summary>
    public static string ThemeForLuminance(double luminance) =>
        luminance > 0.58 ? ThemeService.Light : ThemeService.Dark;
}
