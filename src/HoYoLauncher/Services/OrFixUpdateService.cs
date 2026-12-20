using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using HoYoLauncherModsWinUI.Models;
using HoYoLauncherModsWinUI.Services;
namespace HoYoLauncherModsWinUI.Services;
public class OrFixUpdateService
{
    private const string OrFixUrl = "https://raw.githubusercontent.com/leotorrez/LeoTools/main/releases/ORFix.ini";
    private const string OrFixApiUrl = "https://raw.githubusercontent.com/leotorrez/LeoTools/main/releases/ORFixAPI.ini";
    private const string OrFixFileName = "ORFix.ini";
    private const string OrFixApiFileName = "ORFixAPI.ini";
    private const int MinOrFixBytes = 1024;
    private static readonly HttpClient Http = new(new HttpClientHandler { AutomaticDecompression = System.Net.DecompressionMethods.All })
    {
        Timeout = TimeSpan.FromSeconds(20)
    };
    public async Task<OrFixCheckResult> CheckAndUpdateAsync(Models.LauncherSettings settings, bool force = false)
    {
        var now = DateTimeOffset.UtcNow;
        if (!force)
        {
            if (!settings.OrFixAutoCheckEnabled)
                return OrFixCheckResult.SkippedResult();
            var last = DateTimeOffset.FromUnixTimeSeconds(settings.OrFixLastCheckUtc);
            if (settings.OrFixLastCheckUtc > 0 && now - last < TimeSpan.FromHours(24))
                return OrFixCheckResult.SkippedResult();
        }
        if (string.IsNullOrWhiteSpace(settings.ModsPath) || !Directory.Exists(settings.ModsPath))
        {
            return new OrFixCheckResult
            {
                Success = false,
                Message = Loc.T("Chưa cấu hình đường dẫn Mods hợp lệ trong Cài đặt — không thể kiểm tra cập nhật ORFix.")
            };
        }
        try
        {
            var orfixBytes = await DownloadAsync(OrFixUrl);
            var apiBytes = await DownloadAsync(OrFixApiUrl);
            var orfixError = ValidateOrFix(orfixBytes);
            if (orfixError != null)
                return new OrFixCheckResult { Success = false, Message = Loc.Tf("Bản ORFix tải về không hợp lệ — đã giữ nguyên file cũ: {0}", orfixError) };
            var apiError = ValidateOrFixApi(apiBytes);
            if (apiError != null)
                return new OrFixCheckResult { Success = false, Message = Loc.Tf("Bản ORFixAPI tải về không hợp lệ — đã giữ nguyên file cũ: {0}", apiError) };
            var orfixHash = HashOf(orfixBytes);
            var apiHash = HashOf(apiBytes);
            var orfixPath = Path.Combine(settings.ModsPath, OrFixFileName);
            var apiPath = Path.Combine(settings.ModsPath, OrFixApiFileName);
            var orfixMissing = !File.Exists(orfixPath);
            var apiMissing = !File.Exists(apiPath);
            var orfixChanged = orfixMissing || !string.Equals(orfixHash, settings.OrFixHash, StringComparison.Ordinal);
            var apiChanged = apiMissing || !string.Equals(apiHash, settings.OrFixApiHash, StringComparison.Ordinal);
            if (orfixChanged) WriteAtomic(orfixPath, orfixBytes);
            if (apiChanged) WriteAtomic(apiPath, apiBytes);
            settings.OrFixHash = orfixHash;
            settings.OrFixApiHash = apiHash;
            settings.OrFixLastCheckUtc = now.ToUnixTimeSeconds();
            var updated = orfixChanged || apiChanged;
            var message = updated ? BuildUpdatedMessage(orfixChanged, orfixMissing, apiChanged, apiMissing)
                                  : "ORFix.ini / ORFixAPI.ini đã là bản mới nhất — không có gì để cập nhật.";
            var version = ReadVersion(orfixBytes);
            if (!string.IsNullOrEmpty(version)) message += Loc.Tf(" (phiên bản {0})", version);
            var duplicates = FindDuplicateOrFixFiles(settings.ModsPath);
            if (duplicates.Count > 0)
                message += " " + Loc.Tf("⚠️ Còn {0} bản ORFix/ORFixAPI khác trong thư mục Mods ({1}) — nên chuyển ra ngoài để tránh trùng namespace.",
                    duplicates.Count, string.Join(", ", duplicates.Take(3)));
            return new OrFixCheckResult { Success = true, Updated = updated, Message = message };
        }
        catch (Exception ex)
        {
            return new OrFixCheckResult
            {
                Success = false,
                Message = Loc.Tf("Lỗi khi kiểm tra cập nhật ORFix (kiểm tra kết nối mạng): {0}", ex.Message)
            };
        }
    }
    private static string BuildUpdatedMessage(bool orfixChanged, bool orfixMissing, bool apiChanged, bool apiMissing)
    {
        var parts = new List<string>();
        if (orfixChanged) parts.Add(orfixMissing ? "ORFix.ini (file bị thiếu — đã tải lại)" : "ORFix.ini (bản mới)");
        if (apiChanged) parts.Add(apiMissing ? "ORFixAPI.ini (file bị thiếu — đã tải lại)" : "ORFixAPI.ini (bản mới)");
        return Loc.Tf("🔄 Đã tải {0} vào thư mục Mods.", string.Join(" + ", parts));
    }
    private static async Task<byte[]> DownloadAsync(string url)
    {
        var bytes = await Http.GetByteArrayAsync(url);
        if (bytes.Length == 0) throw new InvalidDataException("file tải về rỗng");
        return bytes;
    }
    private static string HashOf(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    private static void WriteAtomic(string path, byte[] bytes)
    {
        var tmp = path + ".tmp";
        File.WriteAllBytes(tmp, bytes);
        File.Move(tmp, path, overwrite: true);
    }
    private static string? ValidateOrFix(byte[] bytes)
    {
        if (bytes.Length < MinOrFixBytes) return Loc.T("file quá nhỏ");
        var text = DecodeText(bytes);
        if (!text.Contains("namespace = global\\ORFix", StringComparison.OrdinalIgnoreCase))
            return Loc.T("thiếu dòng \"namespace = global\\ORFix\"");
        if (!text.Contains("[CommandListORFix]", StringComparison.OrdinalIgnoreCase))
            return Loc.T("thiếu section [CommandListORFix]");
        if (!text.Contains("[CommandListNNFix]", StringComparison.OrdinalIgnoreCase))
            return Loc.T("thiếu section [CommandListNNFix]");
        return null;
    }
    private static string? ValidateOrFixApi(byte[] bytes)
    {
        if (bytes.Length < 64) return Loc.T("file quá nhỏ");
        var text = DecodeText(bytes);
        if (!text.Contains("[CommandListSetTextures]", StringComparison.OrdinalIgnoreCase))
            return Loc.T("thiếu section [CommandListSetTextures]");
        return null;
    }
    private static string DecodeText(byte[] bytes)
    {
        try { return new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException) { return Encoding.Latin1.GetString(bytes); }
    }
    public static string? ReadVersion(byte[] bytes)
    {
        var text = DecodeText(bytes);
        foreach (var line in text.Split('\n'))
        {
            var trimmed = line.Trim();
            if (!trimmed.StartsWith(";", StringComparison.Ordinal)) continue;
            var body = trimmed.TrimStart(';').Trim();
            if (!body.StartsWith("ORFix.ini Version", StringComparison.OrdinalIgnoreCase)) continue;
            return body["ORFix.ini Version".Length..].Trim();
        }
        return null;
    }
    public static List<string> FindDuplicateOrFixFiles(string modsPath)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(modsPath) || !Directory.Exists(modsPath)) return result;
        try
        {
            foreach (var file in Directory.EnumerateFiles(modsPath, "*.ini", SearchOption.AllDirectories))
            {
                var name = Path.GetFileName(file);
                if (!name.StartsWith("ORFix", StringComparison.OrdinalIgnoreCase)) continue;
                if (string.Equals(name, OrFixFileName, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name, OrFixApiFileName, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (string.Equals(Path.GetDirectoryName(file), modsPath, StringComparison.OrdinalIgnoreCase)) continue;
                result.Add(Path.GetRelativePath(modsPath, file));
            }
        }
        catch { }
        return result;
    }
}
