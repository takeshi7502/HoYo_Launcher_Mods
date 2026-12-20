using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using HoYoLauncherModsWinUI.Models;
using HoYoLauncherModsWinUI.Services;
namespace HoYoLauncherModsWinUI.Services;
public sealed class StartupScanReport
{
    public bool SetupRequired { get; set; }
    public int SyncedModStates { get; set; }
    public string? OrFixMessage { get; set; }
    public string? HoYoLabMessage { get; set; }
    public List<PathValidationService.PathIssue> PathIssues { get; } = new();
    public string? D3dxIssue { get; set; }
    public bool HasIssues => PathIssues.Count > 0 || D3dxIssue != null;
}
public class StartupScanService
{
    private const string OrFixFileName = "ORFix.ini";
    private const string OrFixApiFileName = "ORFixAPI.ini";
    private readonly AppStateService _state;
    private readonly PathValidationService _paths;
    private readonly D3dxIniService _d3dx;
    private readonly OrFixUpdateService _orFix;
    private readonly LauncherUpdateService _updates;
    private readonly ImportantNoticeService _notices;
    private readonly ToastService _toast;
    private readonly WindowsToastService _winToast;
    private readonly HoYoLabCheckInService _hoYoLab;
    private readonly ThumbnailService _thumbs;
    public StartupScanService(AppStateService state, PathValidationService paths, D3dxIniService d3dx,
        OrFixUpdateService orFix, LauncherUpdateService updates, ToastService toast,
        WindowsToastService winToast, HoYoLabCheckInService hoYoLab, ThumbnailService thumbs,
        ImportantNoticeService notices)
    {
        _state = state;
        _paths = paths;
        _d3dx = d3dx;
        _orFix = orFix;
        _updates = updates;
        _toast = toast;
        _winToast = winToast;
        _hoYoLab = hoYoLab;
        _thumbs = thumbs;
        _notices = notices;
    }
    public event EventHandler? SetupRequired;
    private static DispatcherQueueTimer? _timer;
    private DispatcherQueueTimer? _checkInTimer;
    private long _lastCheckInAttemptUtc;
    private bool _checkInTickRunning;
    private static bool _running;
    public void Start(bool showUi)
    {
        try
        {
            _ = RunAsync(isFirstRun: true, showUi: showUi);
            if (_timer != null) return;
            var queue = App.MainWindow?.DispatcherQueue;
            if (queue == null) return;
            _timer = queue.CreateTimer();
            _timer.Interval = DevSettingsService.Instance.CheckInInterval();
            _timer.Tick += (_, _) => _ = RunAsync(isFirstRun: false, showUi: true);
            _timer.Start();
            if (_checkInTimer == null && queue != null)
            {
                _checkInTimer = queue.CreateTimer();
                _checkInTimer.Interval = TimeSpan.FromMinutes(30);
                _checkInTimer.Tick += (_, _) => _ = RunHoYoLabCheckInTickAsync();
                _checkInTimer.Start();
            }
        }
        catch (Exception ex)
        {
            RecentErrorLog.Add("Quét định kỳ", $"{ex.GetType().Name}: {ex.Message}");
        }
    }
    public async Task<StartupScanReport> RunAsync(bool isFirstRun, bool showUi)
    {
        var report = new StartupScanReport();
        if (_running) return report;
        _running = true;
        try
        {
            var settings = _state.Database.Settings;
            var wasSetupMode = _state.IsSetupMode;
            var reconnectedBefore = _state.AutoReconnectedDataFile;
            var setupRequired = _state.RecheckDataFile();
            var reconnectedNow = _state.AutoReconnectedDataFile;
            if (!string.IsNullOrEmpty(reconnectedNow) &&
                !string.Equals(reconnectedBefore, reconnectedNow, StringComparison.Ordinal))
                _toast.Show(Loc.Tf("🔄 Đã tự kết nối lại dữ liệu (datalauncher.json):\n{0}", reconnectedNow));
            if (setupRequired)
            {
                report.SetupRequired = true;
                if (!wasSetupMode)
                    SetupRequired?.Invoke(this, EventArgs.Empty);
                return report;
            }
            await RunStepAsync("Bước 2 · đồng bộ trạng thái mod", () =>
            {
                var synced = _state.SyncEnabledFromDisk();
                if (synced > 0)
                {
                    report.SyncedModStates = synced;
                    _toast.Show(Loc.Tf("🔄 Đã đồng bộ trạng thái bật/tắt của {0} mod với thư mục Mods.", synced));
                }
                return Task.CompletedTask;
            });
            await RunStepAsync("Bước 6 · điểm danh HoYoLAB", () => RunHoYoLabCheckInStepAsync(settings, report));
            await RunStepAsync("Bước 3 · ORFix", () => RunOrFixStepAsync(settings, report));
            await RunStepAsync("Bước 4 · đường dẫn + d3dx.ini", () => RunPathAndD3dxStepAsync(settings, report, isFirstRun, showUi));
            await RunStepAsync(Loc.T("Bước 8 · thông báo quan trọng"), () => RunImportantNoticeStepAsync(showUi));
            await RunStepAsync("Bước 5 · cập nhật launcher", () => RunLauncherUpdateStepAsync(report, showUi));
            await RunStepAsync("Bước 7 · nâng cấp thumbnail", () => UpgradeThumbsAsync(settings));
            return report;
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("Quét định kỳ · Chẩn đoán khởi động", ex);
            return report;
        }
        finally
        {
            _running = false;
        }
    }
    private static async Task<bool> RunStepAsync(string name, Func<Task> step)
    {
        try
        {
            await step();
            return true;
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append($"Quét định kỳ · {name}", ex);
            return false;
        }
    }
    private async Task RunOrFixStepAsync(LauncherSettings settings, StartupScanReport report)
    {
        var needCheck = await Task.Run(() =>
        {
            if (string.IsNullOrWhiteSpace(settings.ModsPath) || !Directory.Exists(settings.ModsPath))
                return false;
            var missing = !File.Exists(Path.Combine(settings.ModsPath, OrFixFileName))
                       || !File.Exists(Path.Combine(settings.ModsPath, OrFixApiFileName));
            if (missing) return true;
            return settings.OrFixAutoCheckEnabled;
        });
        if (!needCheck) return;
        var result = await _orFix.CheckAndUpdateAsync(settings, force: true);
        if (result.Success && result.Updated)
        {
            _state.SaveDatabase();
            report.OrFixMessage = result.Message;
            _toast.Show(result.Message);
        }
        else if (!result.Success && !result.Skipped)
        {
            RecentErrorLog.Add("Kiểm tra ORFix", result.Message);
            report.OrFixMessage = result.Message;
        }
    }
    private async Task RunPathAndD3dxStepAsync(LauncherSettings settings, StartupScanReport report,
        bool isFirstRun, bool showUi)
    {
        var issues = await Task.Run(() => _paths.Validate(settings));
        report.PathIssues.AddRange(issues);
        var (d3dxIssue, autoSyncNote) = await Task.Run(() => CheckAndAutoSyncD3dx(settings));
        if (!string.IsNullOrEmpty(autoSyncNote)) _toast.Show(autoSyncNote);
        if (d3dxIssue != null)
        {
            report.D3dxIssue = d3dxIssue;
            RecentErrorLog.Add("d3dx.ini", d3dxIssue);
        }
        if (!report.HasIssues) return;
        if (isFirstRun || !showUi) return;
        await ShowIssueDialogAsync(report);
    }
    private (string? Issue, string? AutoSyncNote) CheckAndAutoSyncD3dx(LauncherSettings s)
    {
        if (string.IsNullOrWhiteSpace(s.GameExe) && string.IsNullOrWhiteSpace(s.LoaderExe))
            return (null, null);
        var iniPath = _d3dx.ResolveIniPath(s);
        if (iniPath == null)
            return (Loc.T("Không tìm thấy d3dx.ini cạnh 3DMigoto Loader.exe / GenshinImpact.exe — ") +
                    "khai báo thủ công đường dẫn d3dx.ini trong mục \"Đồng bộ d3dx.ini\".", null);
        var target = _d3dx.ReadTarget(iniPath);
        if (target == null)
            return (Loc.Tf("Không đọc được dòng \"target =\" trong section [Loader] của {0}.", Path.GetFileName(iniPath)), null);
        if (!string.IsNullOrWhiteSpace(s.GameExe) && !SameExe(target, iniPath, s.GameExe))
        {
            if (s.AutoSyncD3dxIni)
            {
                var (ok, message) = _d3dx.SyncTargetPath(s);
                if (ok)
                    return (null, Loc.Tf("🔄 Đã tự đồng bộ đường dẫn game vào {0} ", Path.GetFileName(iniPath)) +
                                  $"({System.IO.Path.GetFileName(s.GameExe)})");
                return (message, null);
            }
            return (Loc.Tf("{0} đang trỏ target về \"{1}\" nhưng GenshinImpact.exe ", Path.GetFileName(iniPath), target) +
                    Loc.Tf("đang khai báo là \"{0}\" — bấm \"Đồng bộ d3dx.ini\" ở tab Cài đặt để cập nhật.", s.GameExe), null);
        }
        return (null, null);
    }
    private static bool SameExe(string target, string iniPath, string configuredGameExe)
    {
        var resolvedTarget = ResolveAgainst(target, Path.GetDirectoryName(iniPath));
        var resolvedGame = ResolveAgainst(configuredGameExe, null);
        return string.Equals(resolvedTarget, resolvedGame, StringComparison.OrdinalIgnoreCase);
    }
    private static string ResolveAgainst(string path, string? baseDir)
    {
        try
        {
            if (!Path.IsPathRooted(path) && !string.IsNullOrEmpty(baseDir))
                path = Path.Combine(baseDir, path);
            return Path.GetFullPath(path);
        }
        catch
        {
            return path;
        }
    }
    private async Task ShowIssueDialogAsync(StartupScanReport report)
    {
        var sb = new StringBuilder();
        foreach (var issue in report.PathIssues)
        {
            sb.AppendLine($"• {issue.Label}:\n   {issue.Path}");
            if (!string.IsNullOrEmpty(issue.Detail)) sb.AppendLine($"   ↳ {issue.Detail}");
        }
        if (report.D3dxIssue != null) sb.AppendLine($"• {report.D3dxIssue}");
        var message = sb.ToString().TrimEnd();
        RecentErrorLog.Add("Kiểm tra đường dẫn", report.PathIssues.Count > 0
            ? Loc.Tf("{0} đường dẫn khai báo không còn tồn tại trên đĩa.", report.PathIssues.Count)
            : report.D3dxIssue ?? "");
        var window = App.MainWindow;
        if (window?.Content?.XamlRoot == null) return;
        window.DispatcherQueue.TryEnqueue(() => _ = ShowIssueDialogCoreAsync(window, message));
    }
    private static async Task ShowIssueDialogCoreAsync(Window window, string message)
    {
        if (window.AppWindow != null && !window.AppWindow.IsVisible) return;
        var dialog = new ContentDialog
        {
            Title = Loc.T("⚠️ Quét định kỳ: đường dẫn có vấn đề"),
            Content = new ScrollViewer
            {
                Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                MaxHeight = 260
            },
            PrimaryButtonText = Loc.T("Đi tới Cài đặt"),
            CloseButtonText = Loc.T("Để sau"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = window.Content!.XamlRoot
        };
        ThemeService.StyleDialog(dialog);
        for (int attempt = 0; attempt < 10; attempt++)
        {
            ContentDialogResult result;
            try { result = await dialog.ShowAsync(); }
            catch { await Task.Delay(800); continue; }
            if (result == ContentDialogResult.Primary)
                (window as MainWindow)?.NavigateToSettings();
            return;
        }
    }
    private async Task RunImportantNoticeStepAsync(bool showUi)
    {
        await _notices.CheckPendingAsync();
        if (!showUi || !_notices.HasPending) return;
        var window = App.MainWindow;
        var root = window?.Content?.XamlRoot;
        if (root == null) return;
        if (window!.AppWindow != null && !window.AppWindow.IsVisible) return;
        await _notices.TryShowPendingAsync(root);
    }
    private async Task RunLauncherUpdateStepAsync(StartupScanReport report, bool showUi)
    {
        await _updates.CheckPendingAsync();
        if (!showUi) return;
        var window = App.MainWindow;
        var root = window?.Content?.XamlRoot;
        if (root == null) return;
        if (window!.AppWindow != null && !window.AppWindow.IsVisible) return;
        await _updates.TryShowPendingAsync(root);
    }
    private async Task RunHoYoLabCheckInTickAsync()
    {
        if (_checkInTickRunning) return;
        try
        {
            var settings = _state.Database.Settings;
            var cfg = settings.HoYoLabCheckIn;
            if (cfg is not { AutoCheckInEnabled: true }) return;
            // Chỉ quyết định theo tài khoản chính là sẽ bỏ sót tài khoản phụ — hỏi cả danh sách.
            if (!HoYoLabAccounts.AnyPending(settings)) return;
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (_lastCheckInAttemptUtc > 0 && now - _lastCheckInAttemptUtc < 2 * 3600) return;
            _checkInTickRunning = true;
            _lastCheckInAttemptUtc = now;
            var result = await _hoYoLab.RunScheduledAsync(settings);
            if (result.Skipped) return;
            _state.SaveDatabase();
            if (result.Success)
                _winToast.Show("📅 Điểm danh HoYoLAB", result.Message);
            else
                RecentErrorLog.Add("Điểm danh HoYoLAB", result.Message);
        }
        catch (Exception ex)
        {
            RecentErrorLog.Add("Điểm danh HoYoLAB", $"{ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            _checkInTickRunning = false;
        }
    }
    private async Task RunHoYoLabCheckInStepAsync(LauncherSettings settings, StartupScanReport report)
    {
        var cfg = settings.HoYoLabCheckIn;
        var autoOn = cfg is { AutoCheckInEnabled: true };
        var anyAccount = cfg is not null &&
                         HoYoLabAccounts.List(settings).Any(a => HoYoLabCheckInService.HasCredentials(a.Cookie));
        var loggedIn = autoOn && anyAccount;
        void Notify(string message, bool isError = false)
            => _winToast.Show(isError ? "⚠️ Điểm danh HoYoLAB" : "📅 Điểm danh HoYoLAB", message);
        var result = await _hoYoLab.RunScheduledAsync(settings);
        report.HoYoLabMessage = result.Message;
        if (result.Skipped)
        {
            if (autoOn && !loggedIn)
            {
                RecentErrorLog.Add("Điểm danh HoYoLAB", "Đã bật tự động điểm danh nhưng chưa đăng nhập HoYoLAB — mở tab Khởi chạy để dán cookie.");
                return;
            }
            if (!autoOn)
                return;
            Notify("Đã điểm hôm nay — sẽ kiểm tra lại từ 05:00 ngày mai");
            return;
        }
        if (result.Success)
        {
            _state.SaveDatabase();
            Notify(result.Message);
        }
        else
        {
            _state.SaveDatabase();
            RecentErrorLog.Add("Điểm danh HoYoLAB", result.Message);
            Notify(result.Message, isError: true);
        }
    }
    private async Task UpgradeThumbsAsync(LauncherSettings settings)
    {
        var dataPath = settings.DataPath;
        if (string.IsNullOrEmpty(dataPath) || string.IsNullOrEmpty(_state.DataFilePath)) return;
        var changed = false;
        try
        {
            await Task.Run(async () =>
            {
                var db = _state.Database;
                async Task RefreshAsync(string? icon, string current, Action<string> apply)
                {
                    var t = await _thumbs.MakeThumbAsync(icon, dataPath);
                    if (string.IsNullOrEmpty(t) ||
                        string.Equals(t, current, StringComparison.OrdinalIgnoreCase)) return;
                    apply(t);
                    changed = true;
                }
                foreach (var cat in new[] { db.Characters, db.Weapons, db.Effects })
                {
                    foreach (var group in cat.Values)
                    {
                        await RefreshAsync(group.Icon, group.Thumb, t => group.Thumb = t);
                        foreach (var mod in group.Mods)
                            await RefreshAsync(mod.Icon, mod.Thumb, t => mod.Thumb = t);
                    }
                }
                foreach (var mod in db.Unsorted)
                    await RefreshAsync(mod.Icon, mod.Thumb, t => mod.Thumb = t);
            });
        }
        catch (Exception ex)
        {
            RecentErrorLog.Add("Cache thumbnail", $"{ex.GetType().Name}: {ex.Message}");
        }
        if (changed) _state.SaveDatabase();
    }
}
