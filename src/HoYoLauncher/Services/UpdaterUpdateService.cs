using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using HoYoLauncherModsWinUI.Services;
namespace HoYoLauncherModsWinUI.Services;
public class UpdaterUpdateService
{
    public const string UpdaterPackageName = "Launcher Update.zip";
    public static readonly string UpdaterPackageUrlRaw =
        "https://raw.githubusercontent.com/" + LauncherUpdateService.RepoOwner + "/" +
        LauncherUpdateService.RepoName + "/main/" + Uri.EscapeDataString(UpdaterPackageName);
    public const string UpdaterExeName = LauncherUpdateStarter.UpdaterExeName;
    public const string UpdateSourceFolderName = "Update";
    private const string TempDirName = "updater Update.tmp";
    private const string BackupDirPrefix = "updater Update.bak_";
    private static readonly HttpClient Http = CreateHttpClient();
    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient(new HttpClientHandler
        {
            AutomaticDecompression = System.Net.DecompressionMethods.All
        })
        {
            Timeout = TimeSpan.FromSeconds(60)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("HoYoLauncherMods-UpdaterUpdate");
        return client;
    }
    public async Task RunManualCheckAsync(XamlRoot root)
    {
        var rootDir = FindRootDir();
        if (rootDir == null)
        {
            await ShowMessageAsync(root, Loc.T("Không tìm thấy bản cài"),
                "Không thấy thư mục «System\\Update» trong 15 cấp thư mục cha của launcher.\n" +
                "Trình cập nhật cần nằm đúng cấu trúc: <gốc>\\System\\Update và launcher ở <gốc>\\System\\Resources\\bin.");
            return;
        }
        CleanupTempDir(rootDir);
        TempPackage? package = null;
        var downloadError = "";
        try
        {
            package = await Task.Run(() => DownloadAndVerifyAsync(rootDir));
        }
        catch (Exception ex)
        {
            downloadError = ex.Message;
        }
        if (package == null)
        {
            await ShowMessageAsync(root, Loc.T("Không tải được trình Update mới"),
                downloadError +
                Loc.Tf("\n\nBạn vẫn có thể tải thủ công file «{0}» tại:\n{1}", UpdaterPackageName, UpdaterPackageUrlRaw));
            return;
        }
        var currentVersion = ReadCurrentVersion(rootDir);
        var confirm = await ShowConfirmAsync(root, currentVersion, package.VersionText);
        if (confirm != ContentDialogResult.Primary)
        {
            CleanupTempDir(rootDir);
            return;
        }
        string? installError = null;
        try { await Task.Run(() => Install(rootDir, package)); }
        catch (Exception ex)
        {
            installError = ex.GetType().Name + ": " + ex.Message;
        }
        CleanupTempDir(rootDir);
        if (installError != null)
        {
            RecentErrorLog.Add("Cập nhật trình Update", installError);
            await ShowMessageAsync(root, Loc.T("Cập nhật trình Update thất bại"),
                installError + "\n\nBản cài cũ vẫn được giữ nguyên an toàn — thử lại sau khi đóng cửa sổ trình Update.");
            return;
        }
        await ShowMessageAsync(root, Loc.T("✅ Đã cập nhật trình Update"),
            Loc.Tf("Trình cập nhật đã được thay bằng bản v{0}.\n\n", package.VersionText) +
            "Đã thay 2 đích: «launcher Update.exe» ở thư mục gốc + thư mục «System\\Update».\n" +
            "Launcher không bị đụng tới nên KHÔNG cần khởi động lại.");
    }
    private static string? FindRootDir()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        for (var level = 0; dir != null && level < 15; level++, dir = dir.Parent)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "System", UpdateSourceFolderName)))
                return dir.FullName;
        }
        return null;
    }
    private sealed class TempPackage
    {
        public string ExePath = "";
        public string UpdateDirPath = "";
        public string VersionText = "";
    }
    private static async Task<TempPackage> DownloadAndVerifyAsync(string rootDir)
    {
        var workDir = Path.Combine(rootDir, TempDirName);
        var zipDir = Path.Combine(workDir, "zip");
        var extractDir = Path.Combine(workDir, "pkg");
        Directory.CreateDirectory(zipDir);
        Directory.CreateDirectory(extractDir);
        var url = UpdaterPackageUrlRaw + "?t=" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var zipPath = Path.Combine(zipDir, UpdaterPackageName);
        using (var resp = await Http.GetAsync(url))
        {
            resp.EnsureSuccessStatusCode();
            using var file = File.Create(zipPath);
            await resp.Content.CopyToAsync(file);
        }
        ZipFile.ExtractToDirectory(zipPath, extractDir);
        var pkgExe = Path.Combine(extractDir, UpdaterExeName);
        var pkgUpdateDir = Path.Combine(extractDir, "System", UpdateSourceFolderName);
        if (!File.Exists(pkgExe) || !Directory.Exists(pkgUpdateDir))
            throw new InvalidOperationException(
                $@"File zip SAI cấu trúc đóng gói. Cần đúng mẫu:
  • «{UpdaterExeName}» ngay ở gốc zip
  • «System\Update» (đầy đủ source + bin) ngay dưới gốc zip
Mẫu chuẩn có sẵn tại gốc repo: {UpdaterPackageUrlRaw}");
        return new TempPackage
        {
            ExePath = pkgExe,
            UpdateDirPath = pkgUpdateDir,
            VersionText = ReadFileVersion(pkgExe),
        };
    }
    private static string ReadFileVersion(string exePath)
    {
        try
        {
            var version = FileVersionInfo.GetVersionInfo(exePath).FileVersion;
            return string.IsNullOrWhiteSpace(version) ? Loc.T("không rõ") : version.Trim();
        }
        catch { return "không rõ"; }
    }
    private static string ReadCurrentVersion(string rootDir)
    {
        var rootExe = Path.Combine(rootDir, UpdaterExeName);
        if (File.Exists(rootExe)) return ReadFileVersion(rootExe);
        var inSystem = Path.Combine(rootDir, "System", UpdateSourceFolderName, "bin", UpdaterExeName);
        if (File.Exists(inSystem)) return ReadFileVersion(inSystem);
        return Loc.T("(chưa cài)");
    }
    private static void Install(string rootDir, TempPackage package)
    {
        string baseFull = Path.GetFullPath(rootDir).TrimEnd('\\') + "\\";
        var rootExePath = Path.Combine(rootDir, UpdaterExeName);
        var updateDirPath = Path.Combine(rootDir, "System", UpdateSourceFolderName);
        foreach (var path in new[] { rootExePath, updateDirPath })
        {
            var full = Path.GetFullPath(path).TrimEnd('\\');
            if (!full.StartsWith(baseFull, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Đường dẫn đích nằm ngoài thư mục chương trình — hủy để bảo vệ dữ liệu.");
        }
        for (var i = 0; i < 40; i++)
        {
            if (!IsUpdaterRunning(baseFull)) break;
            Thread.Sleep(500);
            if (i == 39 && IsUpdaterRunning(baseFull))
                throw new InvalidOperationException(
                    "Trình Update vẫn đang mở và không chịu thoát. Hãy đóng cửa sổ trình cập nhật rồi bấm lại.");
        }
        CleanupStaleBackups(rootDir);
        var backupDir = CreateBackupDir(rootDir);
        var backedRootExe = false;
        var backedUpdateDir = false;
        try
        {
            if (File.Exists(rootExePath))
            {
                MoveWithRetry(rootExePath, Path.Combine(backupDir, UpdaterExeName));
                backedRootExe = true;
            }
            if (Directory.Exists(updateDirPath))
            {
                MoveWithRetry(updateDirPath, Path.Combine(backupDir, UpdateSourceFolderName));
                backedUpdateDir = true;
            }
            CopyFile(package.ExePath, rootExePath);
            CopyDirectory(package.UpdateDirPath, updateDirPath);
        }
        catch
        {
            if (backedRootExe && !File.Exists(rootExePath))
                MoveBackQuietly(Path.Combine(backupDir, UpdaterExeName), rootExePath, isDirectory: false);
            if (backedUpdateDir && !Directory.Exists(updateDirPath))
                MoveBackQuietly(Path.Combine(backupDir, UpdateSourceFolderName), updateDirPath, isDirectory: true);
            throw;
        }
        TryDeleteDir(backupDir, 5, 600);
    }
    private static string CreateBackupDir(string rootDir)
    {
        var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        var dir = Path.Combine(rootDir, BackupDirPrefix + stamp);
        var suffix = 2;
        while (Directory.Exists(dir))
            dir = Path.Combine(rootDir, $"{BackupDirPrefix}{stamp}_{suffix++}");
        Directory.CreateDirectory(dir);
        return dir;
    }
    private static void CleanupStaleBackups(string rootDir)
    {
        try
        {
            var root = Path.GetFullPath(rootDir);
            foreach (var dir in Directory.EnumerateDirectories(root, BackupDirPrefix + "*"))
                TryDeleteDir(dir, 2, 300);
        }
        catch {   }
    }
    private static void CopyFile(string src, string dst) => File.Copy(src, dst, true);
    private static void CopyDirectory(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (var file in Directory.EnumerateFiles(src))
            File.Copy(file, Path.Combine(dst, Path.GetFileName(file)), true);
        foreach (var sub in Directory.EnumerateDirectories(src))
            CopyDirectory(sub, Path.Combine(dst, Path.GetFileName(sub)));
    }
    private static void MoveWithRetry(string src, string dst)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (Directory.Exists(src) && !File.Exists(src)) Directory.Move(src, dst);
                else File.Move(src, dst, true);
                return;
            }
            catch when (attempt <= 5)
            {
                Thread.Sleep(400 * attempt);
            }
        }
    }
    private static void MoveBackQuietly(string src, string dst, bool isDirectory)
    {
        try
        {
            if (isDirectory) Directory.Move(src, dst);
            else File.Move(src, dst);
        }
        catch {   }
    }
    private static void TryDeleteDir(string dir, int retries, int delayMs)
    {
        for (var attempt = 1; attempt <= retries; attempt++)
        {
            try
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
                return;
            }
            catch
            {
                if (attempt == retries) return;
                Thread.Sleep(delayMs);
            }
        }
    }
    private static void CleanupTempDir(string rootDir) => TryDeleteDir(Path.Combine(rootDir, TempDirName), 3, 300);
    private static bool IsUpdaterRunning(string baseFull)
    {
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(UpdaterExeName)))
        {
            try
            {
                var exe = process.MainModule?.FileName;
                if (exe != null &&
                    Path.GetFullPath(exe).StartsWith(baseFull, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            catch {   }
            finally { process.Dispose(); }
        }
        return false;
    }
    private static async Task<ContentDialogResult> ShowSafelyAsync(ContentDialog dialog)
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            try { return await dialog.ShowAsync(); }
            catch { await Task.Delay(800); }
        }
        return ContentDialogResult.None;
    }
    private static async Task ShowMessageAsync(XamlRoot root, string title, string message)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = title,
            Content = new TextBlock
            {
                Text = message,
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 440
            },
            CloseButtonText = Loc.T("Đóng"),
            DefaultButton = ContentDialogButton.Close
        };
        ThemeService.StyleDialog(dialog);
        await ShowSafelyAsync(dialog);
    }
    private static async Task<ContentDialogResult> ShowConfirmAsync(XamlRoot root, string currentVersion, string packageVersion)
    {
        var cmp = CompareVersions(packageVersion, currentVersion);
        var primaryText = cmp switch
        {
            UpdaterVersionRelation.Newer => "⬆️ Cập nhật trình Update",
            UpdaterVersionRelation.Same => "🛠 Cài lại",
            UpdaterVersionRelation.Older => "⬇️ Hạ phiên bản",
            UpdaterVersionRelation.Unknown => "⬇️ Cài trình Update",
        };
        var relation = cmp switch
        {
            UpdaterVersionRelation.Newer => "MỚI HƠN bản đang cài.",
            UpdaterVersionRelation.Same => "CÙNG phiên bản với bản đang cài — cài lại nếu nghi file hỏng.",
            UpdaterVersionRelation.Older => "CŨ HƠN bản đang cài — chỉ chọn khi cần quay về bản cũ.",
            UpdaterVersionRelation.Unknown => "Chưa xác định (bản đang cài hay trong gói thiếu metadata phiên bản).",
        };
        var panel = new StackPanel { Spacing = 8, MaxWidth = 460 };
        panel.Children.Add(new TextBlock
        {
            Text = Loc.Tf("Version bản đang cài: {0}\n", currentVersion) +
                   Loc.Tf("Version trong gói GitHub: {0}", packageVersion),
            FontSize = 13, TextWrapping = TextWrapping.Wrap,
            Foreground = ThemeService.GetBrush("AppTextPrimaryBrush")
        });
        panel.Children.Add(new TextBlock
        {
            Text = Loc.T("Gói tải về: ") + relation,
            FontSize = 12, TextWrapping = TextWrapping.Wrap,
            Foreground = ThemeService.GetBrush("AppTextSecondaryBrush")
        });
        panel.Children.Add(new TextBlock
        {
            Text = Loc.T("Sắp thay thế:\n") +
                   "  • «launcher Update.exe» ở thư mục gốc\n" +
                   "  • thư mục «System\\Update» (source + bin trình cập nhật)\n\n" +
                   "KHÔNG đụng tới launcher chạy hàng ngày (System\\Resources\\bin) — xong là dùng ngay, không cần mở lại launcher. Đặt trước: hãy đóng cửa sổ trình Update đang mở nếu có.",
            FontSize = 12, TextWrapping = TextWrapping.Wrap,
            Foreground = ThemeService.GetBrush("AppTextSecondaryBrush")
        });
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = Loc.T("⬆️ Cập nhật trình Update"),
            Content = panel,
            PrimaryButtonText = primaryText,
            CloseButtonText = Loc.T("Đóng"),
            DefaultButton = ContentDialogButton.Primary
        };
        ThemeService.StyleDialog(dialog);
        return await ShowSafelyAsync(dialog);
    }
    private enum UpdaterVersionRelation
    {
        Newer,
        Same,
        Older,
        Unknown,
    }
    private static UpdaterVersionRelation CompareVersions(string? a, string? b)
    {
        var okA = System.Version.TryParse(a, out var va);
        var okB = System.Version.TryParse(b, out var vb);
        if (!okA || !okB) return UpdaterVersionRelation.Unknown;
        return va!.CompareTo(vb!) switch
        {
            > 0 => UpdaterVersionRelation.Newer,
            0 => UpdaterVersionRelation.Same,
            _ => UpdaterVersionRelation.Older,
        };
    }
}
