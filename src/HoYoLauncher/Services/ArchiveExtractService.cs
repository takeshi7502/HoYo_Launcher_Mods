using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using SharpCompress.Archives;
namespace HoYoLauncherModsWinUI.Services;
public class ArchiveExtractService
{
    // Zip do tool Trung tạo thường ghi tên bằng GBK (CP936) mà không bật cờ UTF-8.
    // .NET Core không load sẵn bảng mã này, phải đăng ký provider trước.
    private static readonly Encoding LegacyChineseEncoding = RegisterLegacyEncoding();
    private static Encoding RegisterLegacyEncoding()
    {
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(936);
        }
        catch { return Encoding.UTF8; }
    }

    public static readonly string[] ArchiveExts = { ".zip", ".rar", ".7z", ".tar", ".gz", ".tgz", ".bz2", ".xz" };
    public static bool IsArchive(string path) =>
        ArchiveExts.Contains(Path.GetExtension(path).ToLowerInvariant());
    public record ExtractResult(string ContentRoot, string TempContainer);
    public ExtractResult Extract(string archivePath)
    {
        var container = Path.Combine(Path.GetTempPath(), "AddModExtract_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(container);
        try
        {
            if (string.Equals(Path.GetExtension(archivePath), ".zip", StringComparison.OrdinalIgnoreCase))
            {
                ExtractZipEntries(archivePath, container);
            }
            else
            {
                using var archive = ArchiveFactory.Open(archivePath);
                if (archive.Entries.Any(entry => entry.IsEncrypted))
                    throw new InvalidOperationException("File nén có đặt mật khẩu — không giải nén được.");
                foreach (var entry in archive.Entries)
                {
                    if (entry.IsDirectory) continue;
                    var dest = SafeEntryPath(container, entry.Key);
                    if (dest is null) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    using var output = File.Create(dest);
                    entry.WriteTo(output);
                }
            }
            return new ExtractResult(WrapSingleTopLevel(container, ArchiveBaseName(archivePath)), container);
        }
        catch
        {
            DeleteContainer(container);
            throw;
        }
    }
    /// <summary>
    /// Giải nén zip thủ công thay vì ZipFile.ExtractToDirectory vì hai lý do:
    ///  · Nhiều zip Live2D do tool Trung tạo ra ghi tên UTF-8 nhưng KHÔNG bật cờ
    ///    UTF-8 (bit 11 của general purpose flag). .NET sẽ decode bằng code page
    ///    hệ thống ⇒ các tên như "哭.exp3.json" và "晕.exp3.json" bị gập thành
    ///    cùng "??.exp3.json" và ExtractToDirectory ném IOException ngay.
    ///    Ta thử UTF-8 trước; chỉ quay về code page cũ khi kết quả có ký tự
    ///    thay thế U+FFFD (tức zip đó thực sự dùng bảng mã kế thừa).
    ///  · Khi vẫn trùng tên (zip lỗi), thêm đuôi "(2)" thay vì bỏ dở quá trình.
    /// </summary>
    private static void ExtractZipEntries(string archivePath, string container)
    {
        using var stream = File.OpenRead(archivePath);
        ZipArchive? archive = null;
        try
        {
            archive = OpenZipWithBestEncoding(stream);

            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var done = 0;
            foreach (var entry in archive.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name)) continue;
                var dest = SafeEntryPath(container, entry.FullName);
                if (dest is null) continue;
                dest = MakeUniquePath(dest, used);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                entry.ExtractToFile(dest, overwrite: true);
                done++;
            }
            if (done == 0)
                throw new InvalidOperationException("File zip trống (không chứa file nào).");
        }
        finally
        {
            archive?.Dispose();
        }
    }

    /// <summary>
    /// Thử UTF-8 rồi GBK; chọn bảng mã nào giải mã ra ít ký tự thay thế U+FFFD
    /// nhất. Zip có cờ UTF-8 thì ZipArchive tự dùng UTF-8, bỏ qua entryNameEncoding.
    /// </summary>
    private static ZipArchive OpenZipWithBestEncoding(FileStream stream)
    {
        ZipArchive? best = null;
        var bestBadCount = int.MaxValue;
        foreach (var enc in new[] { Encoding.UTF8, LegacyChineseEncoding })
        {
            stream.Position = 0;
            ZipArchive candidate;
            try { candidate = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true, entryNameEncoding: enc); }
            catch { continue; }
            var bad = candidate.Entries.Count(e => e.FullName.IndexOf('\uFFFD') >= 0);
            if (bad == 0) return candidate;
            if (bad < bestBadCount)
            {
                best?.Dispose();
                best = candidate;
                bestBadCount = bad;
            }
            else candidate.Dispose();
        }
        return best ?? new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
    }

    private static string MakeUniquePath(string path, HashSet<string> used)
    {
        if (used.Add(path)) return path;
        var dir = Path.GetDirectoryName(path)!;
        var stem = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        for (var i = 2; ; i++)
        {
            var candidate = Path.Combine(dir, $"{stem} ({i}){ext}");
            if (used.Add(candidate)) return candidate;
        }
    }

    public static void DeleteContainer(string? tempContainer)
    {
        if (string.IsNullOrEmpty(tempContainer)) return;
        try { if (Directory.Exists(tempContainer)) Directory.Delete(tempContainer, recursive: true); }
        catch {   }
    }
    /// <summary>
    /// Tên gốc của file nén (bỏ .zip/.7z/.rar, kể cả .tar.gz/.tar.bz2/.tgz… đã
    /// làm sạch ký tự không hợp lệ). Đây cũng là tên mod khi "Thêm hàng loạt":
    /// lấy theo TÊN FILE NÉN thay vì tên thư mục giải nén, vì nhiều file nén khác
    /// nhau cùng chứa thư mục "Mods"/"DISABLED" → trùng tên thư mục đích.
    /// </summary>
    public static string ArchiveBaseName(string archivePath)
    {
        var fileName = Path.GetFileName(archivePath);
        foreach (var doubleExt in new[] { ".tar.gz", ".tar.bz2", ".tar.xz", ".tgz" })
            if (fileName.EndsWith(doubleExt, StringComparison.OrdinalIgnoreCase))
                return SanitizeName(fileName[..^doubleExt.Length]);
        return SanitizeName(Path.GetFileNameWithoutExtension(fileName));
    }
    private static string SanitizeName(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        name = name.Trim();
        return string.IsNullOrEmpty(name) ? "Mod" : name;
    }
    private static string? SafeEntryPath(string destRoot, string? entryKey)
    {
        if (string.IsNullOrWhiteSpace(entryKey)) return null;
        var normalized = entryKey.Replace('/', Path.DirectorySeparatorChar)
                                 .Replace('\\', Path.DirectorySeparatorChar);
        var full = Path.GetFullPath(Path.Combine(destRoot, normalized));
        var rootPrefix = Path.GetFullPath(destRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return full.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase) ? full : null;
    }
    private static string WrapSingleTopLevel(string container, string fallbackName)
    {
        var topDirs = Directory.GetDirectories(container);
        var topFiles = Directory.GetFiles(container);
        if (topDirs.Length == 1 && topFiles.Length == 0)
            return topDirs[0];
        var wrapped = Path.Combine(container, fallbackName);
        for (var i = 2; Directory.Exists(wrapped) || File.Exists(wrapped); i++)
            wrapped = Path.Combine(container, $"{fallbackName} ({i})");
        Directory.CreateDirectory(wrapped);
        foreach (var d in topDirs) Directory.Move(d, Path.Combine(wrapped, Path.GetFileName(d)));
        foreach (var f in topFiles) File.Move(f, Path.Combine(wrapped, Path.GetFileName(f)));
        return wrapped;
    }
}
