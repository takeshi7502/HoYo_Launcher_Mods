using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading.Tasks;
using HoYoLauncherModsWinUI.Services;
namespace HoYoLauncherModsWinUI.Services;
public class ModFixerToolService
{
    private const string ToolZipUrl = "https://github.com/manh00937-ui/3DMigoto-Launcher-Mod/raw/refs/heads/main/57releaseversion.zip";
    private const string ExeFileName = "57ReleaseVersion.exe";
    private const string ExpectedZipSha256 = "0D67E7BD97C870A2477AE3CD0C769267536707310112D85C69454AF892741A68";
    private const string ExpectedExeSha256 = "0924026DA74683DBFC073493AEA99800A5CDF9AFE5D6F6A5247C836DA1984DDA";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(3) };
    public async Task<(bool Success, string? Error, string ExePath)> EnsureToolDownloadedAsync(string toolCacheDir)
    {
        var exePath = Path.Combine(toolCacheDir, ExeFileName);
        if (File.Exists(exePath))
        {
            var cached = HashOfFile(exePath);
            if (string.Equals(cached, ExpectedExeSha256, StringComparison.OrdinalIgnoreCase))
                return (true, null, exePath);
            return (false, Loc.Tf("Bản {0} trong bộ nhớ đệm không khớp hash đã ghim — hãy xoá thư mục {1} để tải lại.",
                ExeFileName, toolCacheDir), exePath);
        }
        try
        {
            Directory.CreateDirectory(toolCacheDir);
            var zipPath = Path.Combine(toolCacheDir, "57releaseversion.zip");
            var bytes = await Http.GetByteArrayAsync(ToolZipUrl);
            var hash = HashOfBytes(bytes);
            if (!string.Equals(hash, ExpectedZipSha256, StringComparison.OrdinalIgnoreCase))
                return (false, Loc.Tf("Gói công cụ tải về không khớp hash đã ghim (thực tế: {0}) — đã dừng, không chạy file lạ.", hash), exePath);
            await File.WriteAllBytesAsync(zipPath, bytes);
            var extractError = ExtractSafe(zipPath, toolCacheDir);
            try { File.Delete(zipPath); } catch {   }
            if (extractError != null) return (false, extractError, exePath);
            if (!File.Exists(exePath))
                return (false, Loc.Tf("Đã giải nén nhưng không tìm thấy {0} trong gói tải về.", ExeFileName), exePath);
            var exeHash = HashOfFile(exePath);
            if (!string.Equals(exeHash, ExpectedExeSha256, StringComparison.OrdinalIgnoreCase))
                return (false, Loc.Tf("{0} trong gói tải về không khớp hash đã ghim — đã dừng.", ExeFileName), exePath);
            return (true, null, exePath);
        }
        catch (Exception ex)
        {
            return (false, ex.Message, exePath);
        }
    }
    private static string? ExtractSafe(string zipPath, string destination)
    {
        var root = Path.GetFullPath(destination);
        if (!root.EndsWith(Path.DirectorySeparatorChar)) root += Path.DirectorySeparatorChar;
        try
        {
            using var archive = ZipFile.OpenRead(zipPath);
            foreach (var entry in archive.Entries)
            {
                var entryName = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
                var target = Path.GetFullPath(Path.Combine(root, entryName));
                if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    return Loc.Tf("Gói công cụ chứa đường dẫn ngoài thư mục đích ({0}) — đã dừng.", entry.FullName);
                if (entry.FullName.EndsWith("/", StringComparison.Ordinal) ||
                    entry.FullName.EndsWith("\\", StringComparison.Ordinal))
                {
                    Directory.CreateDirectory(target);
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                entry.ExtractToFile(target, overwrite: true);
            }
        }
        catch (Exception ex)
        {
            return Loc.Tf("Không giải nén được gói công cụ: {0}", ex.Message);
        }
        return null;
    }
    private static string HashOfBytes(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    private static string HashOfFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
    /// <summary>Tải (nếu cần) và chạy tool ngay trên một thư mục mod riêng lẻ.</summary>
    public async Task<(bool Success, string Message)> RunForFolderAsync(string dataPath, string folder)
    {
        var baseDir = string.IsNullOrWhiteSpace(dataPath) ? AppContext.BaseDirectory : dataPath;
        var toolDir = Path.Combine(baseDir, "Tools", "57ReleaseVersion");
        var download = await EnsureToolDownloadedAsync(toolDir);
        if (!download.Success)
            return (false, Loc.Tf("Không tải được 57ReleaseVersion: {0}", download.Error));
        var run = await Task.Run(() => RunTool(download.ExePath, folder));
        return run.Success
            ? (true, Loc.Tf("✅ Đã chạy xong 57ReleaseVersion cho \"{0}\".", Path.GetFileName(folder.TrimEnd(
                Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))))
            : (false, Loc.Tf("Lỗi khi chạy 57ReleaseVersion: {0}", run.Error));
    }
    public (bool Success, string? Error) RunTool(string exePath, string modsPath)
    {
        if (!File.Exists(exePath))
            return (false, Loc.Tf("Không tìm thấy {0}.", Path.GetFileName(exePath)));
        if (string.IsNullOrWhiteSpace(modsPath) || !Directory.Exists(modsPath))
            return (false, Loc.T("Đường dẫn Mods không hợp lệ."));
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                WorkingDirectory = modsPath,
                UseShellExecute = true
            };
            using var proc = Process.Start(psi);
            proc?.WaitForExit();
            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }
}
