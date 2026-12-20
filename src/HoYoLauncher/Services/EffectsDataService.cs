using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using SharpCompress.Archives;
using HoYoLauncherModsWinUI.Services;

namespace HoYoLauncherModsWinUI.Services;

public sealed record EffectsDataProgress(string Message, double? Percent);

public sealed record EffectsDataResult(bool Success, string Message, int FilesCopied, long BytesDownloaded);

public sealed class EffectsDataService
{
    public const string DownloadUrl =
        "https://github.com/manh00937-ui/HoYo_Launcher_Mods/releases/download/Effects/Effects.zip";

    public const string FolderName = "Effects";

    private const long MaxPackageBytes = 2L * 1024 * 1024 * 1024;

    private static readonly HttpClient Http = CreateHttpClient();

    public static string ResolveEffectsPath(string dataPath) => Path.Combine(dataPath, FolderName);

    public static bool HasData(string? dataPath)
    {
        if (string.IsNullOrWhiteSpace(dataPath)) return false;
        var root = ResolveEffectsPath(dataPath.Trim());
        try
        {
            if (!Directory.Exists(root)) return false;
            return Directory.EnumerateDirectories(root).Any() || Directory.EnumerateFiles(root).Any();
        }
        catch
        {
            return false;
        }
    }

    public static int CountTopLevelEntries(string? dataPath)
    {
        if (!HasData(dataPath)) return 0;
        try { return Directory.EnumerateDirectories(ResolveEffectsPath(dataPath!.Trim())).Count(); }
        catch { return 0; }
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient(new HttpClientHandler
        {
            AutomaticDecompression = System.Net.DecompressionMethods.All,
            AllowAutoRedirect = true
        })
        {
            Timeout = TimeSpan.FromMinutes(30)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("HoYoLauncherMods-EffectsData");
        return client;
    }

    public async Task<EffectsDataResult> DownloadAndInstallAsync(
        string? dataPath, IProgress<EffectsDataProgress>? progress, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(dataPath))
            return new EffectsDataResult(false, Loc.T("Chưa có thư mục Data Mods — hãy chọn thư mục Data Mods trước."), 0, 0);

        var dataRoot = dataPath.Trim();
        if (!Directory.Exists(dataRoot))
            return new EffectsDataResult(false, Loc.Tf("Thư mục Data Mods không tồn tại:\n{0}", dataRoot), 0, 0);

        var targetRoot = ResolveEffectsPath(dataRoot);
        var workDir = Path.Combine(Path.GetTempPath(), "EffectsData_" + Guid.NewGuid().ToString("N"));
        var zipPath = Path.Combine(workDir, "Effects.zip");
        var extractDir = Path.Combine(workDir, "extract");

        try
        {
            Directory.CreateDirectory(workDir);

            progress?.Report(new EffectsDataProgress("⬇ Đang tải «Effects.zip» từ GitHub…", null));
            var download = await DownloadAsync(zipPath, progress, ct);
            if (!download.Success)
                return new EffectsDataResult(false, download.Message, 0, download.Bytes);

            progress?.Report(new EffectsDataProgress("🔍 Đang kiểm tra file tải về…", null));
            if (!IsValidZip(zipPath, out var uncompressed, out var zipError))
                return new EffectsDataResult(false, zipError, 0, download.Bytes);

            var spaceError = CheckFreeSpace(workDir, dataRoot, uncompressed);
            if (spaceError != null)
                return new EffectsDataResult(false, spaceError, 0, download.Bytes);

            progress?.Report(new EffectsDataProgress("📦 Đang giải nén…", null));
            Directory.CreateDirectory(extractDir);
            var extracted = await Task.Run(() => ExtractEntries(zipPath, extractDir, progress, ct), ct);
            if (extracted == 0)
                return new EffectsDataResult(false, Loc.T("Không giải nén được file nào — bộ dữ liệu có thể rỗng hoặc hỏng."), 0, download.Bytes);
            try { File.Delete(zipPath); } catch { }

            var contentRoot = ResolveContentRoot(extractDir);
            if (contentRoot == null)
                return new EffectsDataResult(false, Loc.T("File nén rỗng — không có dữ liệu hiệu ứng nào để cài."), 0, download.Bytes);

            var copied = await Task.Run(() => MergeInto(contentRoot, targetRoot, progress, ct), ct);
            if (copied.Failed > 0 && copied.Done == 0)
                return new EffectsDataResult(false,
                    Loc.Tf("Không ghi được file nào vào:\n{0}\nLỗi đầu tiên: {1}", targetRoot, copied.FirstError), 0, download.Bytes);

            var suffix = copied.Failed > 0
                ? Loc.Tf(" ({0} file lỗi — lần đầu: {1})", copied.Failed, copied.FirstError)
                : "";
            var message = Loc.Tf("✅ Đã cài dữ liệu hiệu ứng: {0} file{1}.", copied.Done, suffix);
            progress?.Report(new EffectsDataProgress(message, 100));
            return new EffectsDataResult(copied.Failed == 0, message, copied.Done, download.Bytes);
        }
        catch (OperationCanceledException)
        {
            return new EffectsDataResult(false, Loc.T("Đã huỷ tải dữ liệu hiệu ứng."), 0, 0);
        }
        catch (Exception ex)
        {
            return new EffectsDataResult(false, Loc.Tf("Lỗi khi cài dữ liệu hiệu ứng: {0}", ex.Message), 0, 0);
        }
        finally
        {
            TryDeleteDirectory(workDir);
        }
    }

    private static async Task<(bool Success, string Message, long Bytes)> DownloadAsync(
        string zipPath, IProgress<EffectsDataProgress>? progress, CancellationToken ct)
    {
        try
        {
            using var resp = await Http.GetAsync(DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!resp.IsSuccessStatusCode)
                return (false,
                    Loc.Tf("GitHub trả lỗi {0} — không tải được «Effects.zip».\n", (int)resp.StatusCode) +
                    "Kiểm tra kết nối mạng, hoặc tải thủ công tại:\n" + DownloadUrl, 0);

            var total = resp.Content.Headers.ContentLength ?? 0;
            if (total > MaxPackageBytes)
                return (false, Loc.Tf("File tải về quá lớn ({0:0} MB) — đã dừng để an toàn.", total / 1024.0 / 1024.0), 0);

            await using var source = await resp.Content.ReadAsStreamAsync(ct);
            await using var file = File.Create(zipPath);
            var buffer = new byte[1024 * 1024];
            long received = 0;
            var lastPercent = -1;
            int read;
            while ((read = await source.ReadAsync(buffer, ct)) > 0)
            {
                await file.WriteAsync(buffer.AsMemory(0, read), ct);
                received += read;
                if (received > MaxPackageBytes)
                    return (false, Loc.T("File tải về vượt giới hạn dung lượng — đã dừng để an toàn."), received);

                var percent = total > 0 ? (int)(100 * received / total) : -1;
                if (percent == lastPercent) continue;
                lastPercent = percent;
                progress?.Report(new EffectsDataProgress(
                    percent >= 0
                        ? Loc.Tf("⬇ Tải {0} / {1} ({2}%)", FormatBytes(received), FormatBytes(total), percent)
                        : Loc.Tf("⬇ Tải {0}…", FormatBytes(received)),
                    percent >= 0 ? percent : null));
            }

            if (received == 0)
                return (false, Loc.T("File tải về rỗng — kiểm tra kết nối mạng rồi thử lại."), 0);

            return (true, "", received);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            return (false, Loc.Tf("Không tải được «Effects.zip»: {0}", ex.Message), 0);
        }
    }

    private static bool IsValidZip(string zipPath, out long uncompressedBytes, out string error)
    {
        error = "";
        uncompressedBytes = 0;
        try
        {
            using var archive = ZipFile.OpenRead(zipPath);
            if (archive.Entries.Count == 0)
            {
                error = "File nén rỗng — nhà phát hành có thể đã upload lỗi. Thử lại sau.";
                return false;
            }
            uncompressedBytes = archive.Entries.Sum(e => e.Length);
            return true;
        }
        catch (InvalidDataException)
        {
            error = "File tải về không phải ZIP hợp lệ (có thể bị lỗi mạng hoặc bị chặn giữa đường). Thử lại.";
            return false;
        }
        catch (Exception ex)
        {
            error = "Không đọc được file nén: " + ex.Message;
            return false;
        }
    }

    private static string? CheckFreeSpace(string workDir, string dataRoot, long uncompressedBytes)
    {
        try
        {
            var tempRoot = Path.GetPathRoot(Path.GetFullPath(workDir)) ?? "";
            var targetRoot = Path.GetPathRoot(Path.GetFullPath(dataRoot)) ?? "";
            var sameDrive = string.Equals(tempRoot, targetRoot, StringComparison.OrdinalIgnoreCase);
            var need = uncompressedBytes + 64L * 1024 * 1024;

            var tempFree = new DriveInfo(tempRoot).AvailableFreeSpace;
            var targetFree = new DriveInfo(targetRoot).AvailableFreeSpace;
            var required = sameDrive ? need * 2 : need;

            if (sameDrive)
            {
                if (tempFree < required)
                    return Loc.Tf("Không đủ dung lượng trên ổ {0} — cần khoảng {1} trống ", tempRoot, FormatBytes(required)) +
                           Loc.Tf("để giải nén tạm rồi ghi vào Data Mods (hiện còn {0}).", FormatBytes(tempFree));
                return null;
            }

            if (tempFree < need)
                return Loc.Tf("Không đủ dung lượng tạm trên ổ {0} — cần khoảng {1} ", tempRoot, FormatBytes(need)) +
                       Loc.Tf("(hiện còn {0}).", FormatBytes(tempFree));
            if (targetFree < need)
                return Loc.Tf("Không đủ dung lượng trên ổ {0} — cần khoảng {1} ", targetRoot, FormatBytes(need)) +
                       Loc.Tf("cho thư mục Effects (hiện còn {0}).", FormatBytes(targetFree));
            return null;
        }
        catch
        {
            return null;
        }
    }

    private static string? ResolveContentRoot(string extractDir)
    {
        var topDirs = Directory.GetDirectories(extractDir);
        var topFiles = Directory.GetFiles(extractDir);
        if (topDirs.Length == 1 && topFiles.Length == 0)
            return topDirs[0];
        if (topDirs.Length == 0 && topFiles.Length == 0)
            return null;
        return extractDir;
    }

    private static int ExtractEntries(
        string zipPath, string extractDir, IProgress<EffectsDataProgress>? progress, CancellationToken ct)
    {
        var root = Path.GetFullPath(extractDir).TrimEnd(Path.DirectorySeparatorChar)
                   + Path.DirectorySeparatorChar;
        var done = 0;

        using var archive = ArchiveFactory.Open(zipPath);
        var entries = archive.Entries.Where(e => !e.IsDirectory).ToList();
        var total = entries.Count;

        foreach (var entry in entries)
        {
            ct.ThrowIfCancellationRequested();
            var key = entry.Key;
            if (string.IsNullOrWhiteSpace(key)) continue;

            var relative = key.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
            var dest = Path.GetFullPath(Path.Combine(extractDir, relative));
            if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;

            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            using (var output = File.Create(dest))
                entry.WriteTo(output);

            done++;
            if (done % 100 == 0 && total > 0)
                progress?.Report(new EffectsDataProgress(
                    Loc.Tf("📦 Đang giải nén {0}/{1} file…", done, total), 100.0 * done / total));
        }

        return done;
    }

    private static (int Done, int Failed, string FirstError) MergeInto(
        string sourceRoot, string targetRoot, IProgress<EffectsDataProgress>? progress, CancellationToken ct)
    {
        var done = 0;
        var failed = 0;
        var firstError = "";
        var sourceFull = Path.GetFullPath(sourceRoot).TrimEnd(Path.DirectorySeparatorChar)
                         + Path.DirectorySeparatorChar;

        var files = Directory.EnumerateFiles(sourceRoot, "*", SearchOption.AllDirectories).ToList();
        var total = files.Count;

        foreach (var src in files)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var relative = Path.GetFullPath(src).Substring(sourceFull.Length);
                var dest = Path.Combine(targetRoot, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                if (File.Exists(dest))
                {
                    var attributes = File.GetAttributes(dest);
                    if (attributes.HasFlag(FileAttributes.ReadOnly))
                        File.SetAttributes(dest, attributes & ~FileAttributes.ReadOnly);
                }
                File.Copy(src, dest, overwrite: true);
                done++;
            }
            catch (Exception ex)
            {
                failed++;
                if (firstError.Length == 0) firstError = ex.Message;
            }

            if (done % 25 == 0 && total > 0)
                progress?.Report(new EffectsDataProgress(
                    Loc.Tf("📂 Đang cài {0}/{1} file…", done, total), 100.0 * done / total));
        }

        return (done, failed, firstError);
    }

    private static string FormatBytes(long bytes) => bytes switch
    {
        >= 1024L * 1024 * 1024 => $"{bytes / 1024.0 / 1024.0 / 1024.0:0.##} GB",
        >= 1024L * 1024 => $"{bytes / 1024.0 / 1024.0:0.#} MB",
        >= 1024L => $"{bytes / 1024.0:0.#} KB",
        _ => $"{bytes} B"
    };

    private static void TryDeleteDirectory(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return;
            foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                try
                {
                    var attributes = File.GetAttributes(file);
                    if (attributes.HasFlag(FileAttributes.ReadOnly))
                        File.SetAttributes(file, attributes & ~FileAttributes.ReadOnly);
                }
                catch { }
            }
            Directory.Delete(dir, recursive: true);
        }
        catch { }
    }
}
