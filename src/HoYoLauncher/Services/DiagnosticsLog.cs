using System;
using HoYoLauncherModsWinUI.Services;
using System.IO;
using Microsoft.Win32;
namespace HoYoLauncherModsWinUI.Services;
public static class DiagnosticsLog
{
    public static readonly string LogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HoYoLauncherModsWinUI", "crash.log");
    public static string Context()
    {
        try
        {
            var integrity = ElevationService.GetCurrentIntegrityLevel();
            return $"[os={Environment.OSVersion.Version} integrity={integrity} " +
                   $"elevated={(integrity >= ProcessIntegrityLevel.High)} uac={ReadUacState()}]";
        }
        catch (Exception ex)
        {
            return $"[context-error={ex.GetType().Name}: {ex.Message}]";
        }
    }
    private static string ReadUacState()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System");
            return key?.GetValue("EnableLUA") is int enable ? enable.ToString() : "?";
        }
        catch
        {
            return "?";
        }
    }
    public static void Append(string source, Exception ex)
        => Append(source, $"{ex.GetType().Name}: {ex.Message}\n{ex}");
    public static void Append(string source, string details)
    {
        RecentErrorLog.Add(source, details);
        Write(source, details);
    }
    /// <summary>
    /// Chỉ ghi ra file, KHÔNG thêm vào danh sách "Lỗi gần đây" của tab Hệ Thống.
    /// Dùng cho log đo thời gian (Navigate / FontScale / Preload): mỗi lần chuyển
    /// tab sinh vài dòng log, nếu đổ vào danh sách lỗi thì danh sách đó bị dựng lại
    /// liên tục ⇒ chính tab Hệ Thống lại chậm.
    /// </summary>
    public static void AppendOnly(string source, string details)
    {
        Write(source, details);
    }
    private static void Write(string source, string details)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            lock (Gate)
            {
                TrimIfNeeded();
                File.AppendAllText(LogPath,
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {source} {Context()}\n{details}\n\n");
            }
        }
        catch
        {
        }
    }
    private static readonly object Gate = new();
    private const long MaxLogBytes = 1024 * 1024;
    private static void TrimIfNeeded()
    {
        try
        {
            var info = new FileInfo(LogPath);
            if (!info.Exists || info.Length <= MaxLogBytes) return;
            var text = File.ReadAllText(LogPath);
            var keep = text[(text.Length / 2)..];
            var nl = keep.IndexOf('\n');
            if (nl >= 0 && nl + 1 < keep.Length) keep = keep[(nl + 1)..];
            File.WriteAllText(LogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] crash.log tự cắt bớt " +
                                       Loc.Tf("(vượt {0}KB) — chỉ giữ {1}KB mới nhất.\n\n{2}", MaxLogBytes / 1024, keep.Length / 1024, keep));
        }
        catch
        {
        }
    }
}
