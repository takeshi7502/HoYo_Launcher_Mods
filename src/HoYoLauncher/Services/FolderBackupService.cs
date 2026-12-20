using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using HoYoLauncherModsWinUI.Models;
using HoYoLauncherModsWinUI.Services;
namespace HoYoLauncherModsWinUI.Services;
public sealed class FolderBackupResult
{
    public bool Success { get; set; }
    public string Message { get; set; } = "";
}
public sealed class FolderBackupService : IDisposable
{
    public const string BackupFileName = "datalauncher-launcher-backup.json";
    public const string AutoLogSource = "FolderBackup/Auto";
    private readonly AppStateService _state;
    private System.Threading.Timer? _timer;
    private int _busy;
    private bool _disposed;
    public FolderBackupService(AppStateService state) => _state = state;
    public FolderBackupSettings? Config => _state.Database.Settings.FolderBackup;
    public FolderBackupSettings EnsureConfig() =>
        _state.Database.Settings.FolderBackup ??= new FolderBackupSettings();
    public void Start()
    {
        if (_timer is not null) return;
        _timer = new System.Threading.Timer(async _ =>
        {
            try { await AutoTickAsync(); }
            catch {   }
        }, null, TimeSpan.FromSeconds(20), TimeSpan.FromMinutes(30));
    }
    private async Task AutoTickAsync()
    {
        var cfg = Config;
        if (_disposed || cfg is null || !cfg.Enabled || !cfg.HasFolder) return;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (cfg.LastBackupUtc > 0 && now - cfg.LastBackupUtc < TimeSpan.FromHours(24).TotalSeconds - 120) return;
        var hash = await ComputeFileHashAsync(_state.DataFilePath);
        if (hash is null) return;
        if (!string.IsNullOrEmpty(cfg.LastBackupHash) &&
            string.Equals(hash, cfg.LastBackupHash, StringComparison.Ordinal)) return;
        var result = await BackupNowAsync();
        if (result.Success)
        {
            DiagnosticsLog.Append(AutoLogSource,
                Loc.Tf("Tự sao lưu datalauncher.json vào {0} ({1}).", cfg.FolderPath, result.Message));
        }
        else
        {
            DiagnosticsLog.Append(AutoLogSource,
                new InvalidOperationException(Loc.Tf("Tự sao lưu thư mục thất bại: {0}", result.Message)));
        }
    }
    public static string DescribeConfig(FolderBackupSettings cfg)
    {
        if (!cfg.HasFolder) return Loc.T("Chưa chọn thư mục sao lưu.");
        if (cfg.LastBackupUtc <= 0) return Loc.T("Đã chọn thư mục — chưa sao lưu lần nào.");
        var local = DateTimeOffset.FromUnixTimeSeconds(cfg.LastBackupUtc).ToLocalTime();
        var result = cfg.LastSuccess ? "thành công" : "thất bại";
        return Loc.Tf("Đã sao lưu • lần gần nhất {0:dd/MM HH:mm} ({1}).", local, result);
    }
    public async Task<FolderBackupResult> BackupNowAsync()
    {
        if (System.Threading.Interlocked.Exchange(ref _busy, 1) == 1)
            return new FolderBackupResult { Success = false, Message = Loc.T("Đang có lần sao lưu khác chạy — chờ tí nhé.") };
        try
        {
            var cfg = EnsureConfig();
            if (!cfg.HasFolder)
                return new FolderBackupResult { Success = false, Message = Loc.T("Hãy chọn thư mục sao lưu trước.") };
            var folder = cfg.FolderPath.Trim();
            if (!Directory.Exists(folder))
                return new FolderBackupResult { Success = false, Message = Loc.Tf("Thư mục không tồn tại (ổ đám mây chưa gắn vào máy?): {0}", folder) };
            var dataPath = _state.DataFilePath;
            if (string.IsNullOrWhiteSpace(dataPath) || !File.Exists(dataPath))
                return new FolderBackupResult { Success = false, Message = Loc.T("Chưa tìm thấy file datalauncher.json để sao chép.") };
            byte[] payload;
            try { payload = await File.ReadAllBytesAsync(dataPath); }
            catch (Exception ex)
            {
                return new FolderBackupResult { Success = false, Message = Loc.Tf("Không đọc được {0}: {1}", Path.GetFileName(dataPath), ex.Message) };
            }
            var target = Path.Combine(folder, BackupFileName);
            await File.WriteAllBytesAsync(target, payload);
            cfg.LastBackupUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            cfg.LastBackupHash = Sha256Hex(payload);
            cfg.LastSuccess = true;
            cfg.LastResult = Loc.Tf("Đã ghi {0} vào {1} ({2:N0} byte).", BackupFileName, folder, payload.Length);
            _state.SaveDatabase();
            return new FolderBackupResult { Success = true, Message = $"{BackupFileName} → {folder} ({payload.Length:N0} byte)" };
        }
        catch (Exception ex)
        {
            var cfg2 = EnsureConfig();
            cfg2.LastSuccess = false;
            cfg2.LastResult = ex.Message;
            _state.SaveDatabase();
            return new FolderBackupResult { Success = false, Message = Loc.Tf("Lỗi sao lưu: {0}", ex.Message) };
        }
        finally
        {
            System.Threading.Interlocked.Exchange(ref _busy, 0);
        }
    }
    private static async Task<string?> ComputeFileHashAsync(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
            var bytes = await File.ReadAllBytesAsync(path);
            return Sha256Hex(bytes);
        }
        catch
        {
            return null;
        }
    }
    private static string Sha256Hex(byte[] bytes)
    {
        using var sha = SHA256.Create();
        var hash = sha.ComputeHash(bytes);
        var sb = new StringBuilder(hash.Length * 2);
        foreach (var b in hash) sb.Append(b.ToString("x2"));
        return sb.ToString();
    }
    public void Dispose()
    {
        _disposed = true;
        _timer?.Dispose();
    }
}
