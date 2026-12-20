using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;
namespace HoYoLauncherModsWinUI.Services;
public class ThumbnailService
{
    private const int ThumbMaxSide = 300;
    // Cache đổi sang PNG: icon mod là ảnh tách nền (alpha), JPEG không có alpha nên
    // vùng trong suốt bị mã hoá thành ĐEN — đó là các ô đen dưới chân icon. PNG giữ
    // nguyên alpha. Đổi version để mọi thumb cũ (.jpg) được dựng lại thành .png.
    private const string ThumbCacheVersion = "fit2png";
    private const string ThumbExtension = ".png";
    public static string CacheThumbDir(string dataPath)
    {
        var dir = Path.Combine(dataPath, "datalauncher", "cache_thumbs");
        Directory.CreateDirectory(dir);
        return dir;
    }
    public async Task<string> MakeThumbAsync(string? srcPath, string dataPath)
    {
        if (string.IsNullOrEmpty(srcPath) || !File.Exists(srcPath)) return "";
        try
        {
            var dir = CacheThumbDir(dataPath);
            var hash = Md5Hex(srcPath + "|" + ThumbCacheVersion);
            var outPath = Path.Combine(dir, hash + ThumbExtension);
            if (File.Exists(outPath))
            {
                var srcTime = File.GetLastWriteTimeUtc(srcPath);
                var outTime = File.GetLastWriteTimeUtc(outPath);
                if (outTime >= srcTime) return outPath;
            }
            await ResizeFitToPngAsync(srcPath, outPath, (uint)ThumbMaxSide);
            return outPath;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"thumb error for {srcPath}: {ex.Message}");
            return "";
        }
    }
    private static string Md5Hex(string input)
    {
        var bytes = MD5.HashData(Encoding.UTF8.GetBytes(input));
        var sb = new StringBuilder();
        foreach (var b in bytes) sb.Append(b.ToString("x2"));
        return sb.ToString();
    }
    public static bool IsCurrentThumb(string? thumbPath, string? srcPath)
    {
        if (string.IsNullOrEmpty(thumbPath) || string.IsNullOrEmpty(srcPath)) return false;
        if (!thumbPath.EndsWith(ThumbExtension, StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            return File.Exists(thumbPath)
                   && string.Equals(Path.GetFileNameWithoutExtension(thumbPath),
                       Md5Hex(srcPath + "|" + ThumbCacheVersion), StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }
    public static string DisplayPath(string? thumbPath, string? srcPath)
        => IsCurrentThumb(thumbPath, srcPath) ? thumbPath! : (srcPath ?? "");
    public static bool IsCachedThumb(string? path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        try
        {
            return path.EndsWith(ThumbExtension, StringComparison.OrdinalIgnoreCase)
                   && string.Equals(Path.GetFileName(Path.GetDirectoryName(path) ?? ""),
                       "cache_thumbs", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }
    public static int PruneCache(string dataPath, IReadOnlyCollection<string> usedThumbs)
    {
        try
        {
            var dir = Path.Combine(dataPath, "datalauncher", "cache_thumbs");
            if (!Directory.Exists(dir)) return 0;
            var keep = new HashSet<string>(usedThumbs, StringComparer.OrdinalIgnoreCase);
            int removed = 0;
            // Quét cả .png (bản mới) lẫn .jpg (bản cũ còn sót) để dọn sạch cache.
            foreach (var pattern in new[] { "*" + ThumbExtension, "*.jpg" })
            {
                foreach (var file in Directory.EnumerateFiles(dir, pattern))
                {
                    if (keep.Contains(file)) continue;
                    try { File.Delete(file); removed++; }
                    catch {   }
                }
            }
            return removed;
        }
        catch { return 0; }
    }
    private static async Task ResizeFitToPngAsync(string srcPath, string outPath, uint maxSide)
    {
        using var srcStream = await FileRandomAccessStreamFromPath(srcPath);
        var decoder = await BitmapDecoder.CreateAsync(srcStream);
        double srcW = decoder.PixelWidth;
        double srcH = decoder.PixelHeight;
        if (srcW < 1 || srcH < 1) return;
        double scale = Math.Min(1.0, maxSide / Math.Max(srcW, srcH));
        uint outW = Math.Max(1u, (uint)Math.Round(srcW * scale));
        uint outH = Math.Max(1u, (uint)Math.Round(srcH * scale));
        var transform = new BitmapTransform
        {
            ScaledWidth = outW,
            ScaledHeight = outH,
            InterpolationMode = BitmapInterpolationMode.Fant
        };
        // Alpha STRAIGHT (không premultiplied) để PNG mã hoá đúng kênh trong suốt,
        // không bị viền tối ở mép ảnh tách nền.
        var pixelData = await decoder.GetPixelDataAsync(
            BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, transform,
            ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);
        byte[] pixels = pixelData.DetachPixelData();
        Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
        using var outFile = File.Create(outPath);
        using var outStream = outFile.AsRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, outStream);
        encoder.SetPixelData(
            BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight,
            outW, outH, 96, 96, pixels);
        await encoder.FlushAsync();
    }
    private static async Task<IRandomAccessStream> FileRandomAccessStreamFromPath(string path)
    {
        var file = await StorageFile.GetFileFromPathAsync(path);
        return await file.OpenAsync(FileAccessMode.Read);
    }
}
