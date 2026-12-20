using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HoYoLauncherModsWinUI.Models;
using HoYoLauncherModsWinUI.Services.Plugins;
using HoYoLauncherModsWinUI.Services;
namespace HoYoLauncherModsWinUI.Services;
public class LaunchService
{
    public record LaunchStatus(string Stage, string Message);
    private readonly PluginService? _plugins;
    private readonly StarLuxeService? _starLuxe;
    public LaunchService(PluginService? plugins = null, StarLuxeService? starLuxe = null)
    {
        _plugins = plugins;
        _starLuxe = starLuxe;
    }
    public async Task<(bool Success, string? Error)> LaunchAsync(
        LauncherSettings settings,
        IProgress<LaunchStatus>? progress,
        CancellationToken ct = default)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(settings.LoaderExe) || !File.Exists(settings.LoaderExe))
                throw new InvalidOperationException("Chưa cấu hình đường dẫn 3DMigoto Loader.exe hợp lệ (xem Cài đặt).");
            if (string.IsNullOrWhiteSpace(settings.GameExe) || !File.Exists(settings.GameExe))
                throw new InvalidOperationException("Chưa cấu hình đường dẫn GenshinImpact.exe hợp lệ (xem Cài đặt).");
            progress?.Report(new LaunchStatus("loader", Loc.T("Đang chuẩn bị tệp 3DMigoto (đọc trước cho antivirus quét xong)...")));
            WarmUpLoaderFiles(settings.LoaderExe);
            try { _plugins?.NotifyPreLaunch(); }
            catch {   }
            try { _starLuxe?.OnPreLaunch(); }
            catch {   }
            var loaderProcessName = Path.GetFileNameWithoutExtension(settings.LoaderExe);
            if (IsProcessRunning(loaderProcessName))
            {
                progress?.Report(new LaunchStatus("loader", Loc.T("3DMigoto Loader đang chạy sẵn — tái sử dụng tiến trình hiện có...")));
            }
            else
            {
                progress?.Report(new LaunchStatus("loader", Loc.T("Đang khởi chạy 3DMigoto Loader...")));
                StartDetached(settings.LoaderExe);
                progress?.Report(new LaunchStatus("loader", Loc.T("Đang chờ 3DMigoto Loader sẵn sàng (lần chạy đầu có thể mất vài chục giây nếu antivirus quét file)...")));
                var loaderReady = await PollProcessRunningAsync(loaderProcessName, TimeSpan.FromSeconds(60), ct);
                if (!loaderReady)
                {
                    progress?.Report(new LaunchStatus("error",
                        "3DMigoto Loader không khởi động được sau 60 giây. Kiểm tra lại đường dẫn Loader trong Cài đặt, hoặc thêm thư mục 3DMigoto vào ngoại lệ của antivirus rồi thử lại."));
                    return (false, "loader-timeout");
                }
            }
            progress?.Report(new LaunchStatus("loader", Loc.T("Đang chờ 3DMigoto Loader vào trạng thái canh game...")));
            await WaitForLoaderIdleAsync(loaderProcessName, TimeSpan.FromSeconds(3), ct);
            var delayMs = Math.Clamp(settings.LaunchDelay <= 0 ? 1500 : settings.LaunchDelay, 1000, 2000);
            await Task.Delay(delayMs, ct);
            progress?.Report(new LaunchStatus("game", Loc.T("Đang khởi chạy Genshin Impact...")));
            var gameStartLocal = DateTime.Now.AddSeconds(-1);
            var gamePid = SpawnGameForStarLuxe(settings.GameExe);
            var processName = Path.GetFileNameWithoutExtension(settings.GameExe);
            if (gamePid > 0)
            {
                try { _starLuxe?.ArmInjectForKnownPid(gamePid, processName); }
                catch {   }
            }
            else
            {
                StartDetached(settings.GameExe);
            }
            progress?.Report(new LaunchStatus("wait", Loc.T("Đang chờ tiến trình game khởi động...")));
            var found = await PollProcessRunningAsync(processName, TimeSpan.FromSeconds(60), ct);
            if (!found)
            {
                progress?.Report(new LaunchStatus("timeout", Loc.T("Không phát hiện tiến trình game sau 60s. Vui lòng kiểm tra thủ công.")));
                return (false, "timeout");
            }
            var migotoLogPath = Path.Combine(Path.GetDirectoryName(settings.LoaderExe) ?? "", "d3d11_log.txt");
            var injected = false;
            var initDelaySeconds = -1.0;
            var verifyDeadline = DateTime.UtcNow.AddSeconds(30);
            while (DateTime.UtcNow < verifyDeadline)
            {
                try
                {
                    if (File.Exists(migotoLogPath) && File.GetLastWriteTime(migotoLogPath) >= gameStartLocal)
                    {
                        injected = true;
                        initDelaySeconds = ReadInitDelaySeconds(migotoLogPath, gameStartLocal);
                        break;
                    }
                }
                catch {   }
                await Task.Delay(1000, ct);
            }
            try { GC.Collect(); GC.WaitForPendingFinalizers(); } catch {  }
            if (injected && initDelaySeconds > LateInjectionThresholdSeconds)
            {
                progress?.Report(new LaunchStatus("done",
                    Loc.Tf("⚠️ 3DMigoto đã nạp nhưng TIÊM TRỄ ~{0:0} giây sau khi game khởi động — ", initDelaySeconds) +
                    "lúc đó game có thể đã tạo xong device/shader nên mod sẽ không ăn (icon 3DMigoto vẫn hiện). " +
                    "Thoát game rồi bấm Bắt đầu Game lần nữa; nếu lặp lại mỗi lần mở máy, thêm thư mục 3DMigoto vào ngoại lệ antivirus."));
            }
            else if (injected)
            {
                progress?.Report(new LaunchStatus("done", Loc.T("Đã vào game! Mod đã được 3DMigoto nạp. Đang giải phóng tài nguyên Launcher...")));
            }
            else
            {
                progress?.Report(new LaunchStatus("done",
                    "⚠️ Đã vào game nhưng CHƯA phát hiện 3DMigoto tiêm mod (log không ghi gì mới). " +
                    "Nếu trong game không thấy mod: thoát game rồi bấm Bắt đầu Game lần nữa; nếu lặp lại, thêm thư mục 3DMigoto vào ngoại lệ antivirus."));
            }
            return (true, null);
        }
        catch (Exception ex)
        {
            progress?.Report(new LaunchStatus("error", ex.Message));
            return (false, ex.Message);
        }
    }
    private static bool IsProcessRunning(string processName)
    {
        if (string.IsNullOrEmpty(processName)) return false;
        try
        {
            var procs = Process.GetProcessesByName(processName);
            var running = procs.Length > 0;
            foreach (var p in procs) p.Dispose();
            return running;
        }
        catch { return false; }
    }
    private static void ReadWholeFile(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            var buffer = new byte[64 * 1024];
            while (fs.Read(buffer, 0, buffer.Length) > 0) { }
        }
        catch {   }
    }
    private static void WarmUpLoaderFiles(string loaderExe)
    {
        try
        {
            ReadWholeFile(loaderExe);
            var dir = Path.GetDirectoryName(loaderExe);
            if (string.IsNullOrEmpty(dir)) return;
            foreach (var name in new[] { "d3d11.dll", "d3dcompiler_46.dll", "nvapi64.dll", "d3dx.ini" })
            {
                var path = Path.Combine(dir, name);
                if (File.Exists(path)) ReadWholeFile(path);
            }
        }
        catch {   }
    }
    private const double LateInjectionThresholdSeconds = 8;
    private static double ReadInitDelaySeconds(string migotoLogPath, DateTime gameStartLocal)
    {
        try
        {
            var firstLine = File.ReadLines(migotoLogPath).FirstOrDefault();
            if (string.IsNullOrEmpty(firstLine)) return -1;
            var separator = firstLine.LastIndexOf(" - ", StringComparison.Ordinal);
            if (separator < 0) return -1;
            var stamp = firstLine[(separator + 3)..].Trim();
            if (!DateTime.TryParse(stamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out var initTime))
                return -1;
            return Math.Max(0, (initTime - gameStartLocal).TotalSeconds);
        }
        catch
        {
            return -1;
        }
    }
    private static async Task<bool> WaitForLoaderIdleAsync(string processName, TimeSpan timeout, CancellationToken ct)
    {
        var start = DateTime.UtcNow;
        while (DateTime.UtcNow - start < timeout)
        {
            Process? proc = null;
            try
            {
                var procs = Process.GetProcessesByName(processName);
                proc = procs.Length > 0 ? procs[0] : null;
                foreach (var p in procs) if (!ReferenceEquals(p, proc)) p.Dispose();
                if (proc == null)
                {
                    await Task.Delay(100, ct);
                    continue;
                }
                if (DateTime.UtcNow - proc.StartTime < TimeSpan.FromMilliseconds(300))
                {
                    await Task.Delay(150, ct);
                    continue;
                }
                var before = proc.TotalProcessorTime;
                await Task.Delay(250, ct);
                var after = proc.TotalProcessorTime;
                if (after - before <= TimeSpan.FromMilliseconds(4))
                    return true;
            }
            catch
            {
                return true;
            }
            finally
            {
                proc?.Dispose();
            }
        }
        return false;
    }
    private static void StartDetached(string exePath)
    {
        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            WorkingDirectory = Path.GetDirectoryName(exePath) ?? "",
            UseShellExecute = true
        };
        Process.Start(psi);
    }
    private int SpawnGameForStarLuxe(string exePath)
    {
        if (_starLuxe is null)
        {
            StartDetached(exePath);
            return -1;
        }
        var pid = StarLuxeService.SpawnGameReturningPid(exePath, out var spawnError);
        if (pid < 0)
            pid = StarLuxeService.SpawnViaShellReturningPid(exePath, out spawnError);
        if (pid < 0)
        {
            StartDetached(exePath);
            return -1;
        }
        return pid;
    }
    public bool IsGameRunning(LauncherSettings settings)
    {
        var name = SafeProcessName(settings.GameExe);
        if (string.IsNullOrEmpty(name)) return false;
        try
        {
            var procs = Process.GetProcessesByName(name);
            var running = procs.Length > 0;
            foreach (var p in procs) p.Dispose();
            return running;
        }
        catch { return false; }
    }
    public Process[] GetRunningGameProcesses(LauncherSettings settings)
    {
        var name = SafeProcessName(settings.GameExe);
        if (string.IsNullOrEmpty(name)) return Array.Empty<Process>();
        try { return Process.GetProcessesByName(name); }
        catch { return Array.Empty<Process>(); }
    }
    public bool CloseGame(LauncherSettings settings)
    {
        var name = SafeProcessName(settings.GameExe);
        if (string.IsNullOrEmpty(name)) return false;
        var closedAny = false;
        try
        {
            foreach (var p in Process.GetProcessesByName(name))
            {
                try { closedAny |= p.CloseMainWindow(); }
                catch { }
                finally { p.Dispose(); }
            }
        }
        catch { }
        return closedAny;
    }
    private static string SafeProcessName(string? exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath)) return "";
        try { return Path.GetFileNameWithoutExtension(exePath) ?? ""; }
        catch { return ""; }
    }
    private static async Task<bool> PollProcessRunningAsync(string processName, TimeSpan timeout, CancellationToken ct)
    {
        var start = DateTime.UtcNow;
        while (DateTime.UtcNow - start < timeout)
        {
            if (!string.IsNullOrEmpty(processName))
            {
                var procs = Process.GetProcessesByName(processName);
                var found = procs.Length > 0;
                foreach (var p in procs) p.Dispose();
                if (found) return true;
            }
            await Task.Delay(1000, ct);
        }
        return false;
    }
}
