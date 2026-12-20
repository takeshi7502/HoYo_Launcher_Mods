using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Win32;
namespace HoYoLauncherModsWinUI.Services;
public static class StartupService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "HoYoLauncherMods";
    private const string TaskName = "HoYoLauncherModsAutostart";
    private const string ExeFileName = "HoYoLauncher.exe";
    public const string TrayArg = "--tray";

    /// <summary>
    /// True nếu tiến trình hiện tại được khởi chạy với tham số <see cref="TrayArg"/>
    /// (tức là bản chạy nền ẩn trong khay hệ thống).
    /// </summary>
    public static bool LaunchedInTrayMode
    {
        get
        {
            try
            {
                return Environment.GetCommandLineArgs()
                    .Any(a => string.Equals(a, TrayArg, StringComparison.OrdinalIgnoreCase));
            }
            catch { return false; }
        }
    }
    private static string ExePath =>
        Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName ?? "";
    public static bool IsEnabled()
    {
        try
        {
            if (TaskExists()) return true;
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return !string.IsNullOrEmpty(key?.GetValue(ValueName) as string);
        }
        catch { return false; }
    }
    public static void SetEnabled(bool enabled)
    {
        try
        {
            DeleteLegacyRunValue();
            DeleteLegacyStartupShortcut();
            if (enabled)
            {
                var exePath = ExePath;
                if (string.IsNullOrEmpty(exePath)) return;
                CreateTask(exePath);
            }
            else
            {
                DeleteTask();
            }
        }
        catch { }
    }
    public static void EnsureAdminCompatible(bool enabledIntent)
    {
        try
        {
            var exePath = ExePath;
            if (string.IsNullOrEmpty(exePath)) return;
            DeleteLegacyRunValue();
            DeleteLegacyStartupShortcut();
            if (enabledIntent) CreateTask(exePath);
            else DeleteTask();
        }
        catch { }
    }
    private static bool TaskExists()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = $"/Query /TN \"{TaskName}\" /NH",
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
            if (p == null) return false;
            p.WaitForExit(10000);
            return p.HasExited && p.ExitCode == 0;
        }
        catch { return false; }
    }
    private static void CreateTask(string exePath)
    {
        var tr = $"\\\"{exePath}\\\" {TrayArg}";
        RunSchtasks($"/Create /F /TN \"{TaskName}\" /SC ONLOGON /RL HIGHEST /TR \"{tr}\"");
    }
    private static void DeleteTask()
    {
        RunSchtasks($"/Delete /F /TN \"{TaskName}\"");
    }
    private static bool RunSchtasks(string arguments)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = arguments,
                CreateNoWindow = true,
                UseShellExecute = false,
            });
            if (p == null) return false;
            p.WaitForExit(15000);
            return p.HasExited && p.ExitCode == 0;
        }
        catch { return false; }
    }
    private static void DeleteLegacyRunValue()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        catch { }
    }

    /// <summary>
    /// Dọn shortcut khởi động cũ trong thư mục Startup của Windows.
    /// Bản cũ tạo shortcut .lnk trỏ thẳng vào HoYoLauncher.exe mà KHÔNG kèm tham số
    /// "--tray", nên khi bật máy nó mở cửa sổ trắng thay vì chạy nền trong khay hệ
    /// thống. Bản hiện tại dùng Task Scheduler (đã kèm --tray) nên shortcut này
    /// là thừa - xoá đi để app chỉ khởi động đúng một lần.
    /// </summary>
    public static void DeleteLegacyStartupShortcut()
    {
        try
        {
            var folder = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return;
            foreach (var lnk in Directory.GetFiles(folder, "*.lnk", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    var target = ReadShortcutTarget(lnk);
                    if (string.IsNullOrEmpty(target)) continue;
                    if (!Path.GetFileName(target).Equals(ExeFileName, StringComparison.OrdinalIgnoreCase)) continue;
                    File.Delete(lnk);
                }
                catch { }
            }
        }
        catch { }
    }

    /// <summary>
    /// Đọc TargetPath của file .lnk qua WScript.Shell (COM). Dùng reflection để
    /// khỏi cần reference thêm Microsoft.CSharp cho dynamic.
    /// </summary>
    private static string ReadShortcutTarget(string lnkPath)
    {
        try
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return "";
            var shell = Activator.CreateInstance(shellType);
            if (shell == null) return "";
            var shortcut = shellType.InvokeMember(
                "CreateShortcut",
                BindingFlags.InvokeMethod,
                null,
                shell,
                new object[] { lnkPath });
            if (shortcut == null) return "";
            var target = shortcut.GetType().InvokeMember(
                "TargetPath",
                BindingFlags.GetProperty,
                null,
                shortcut,
                null) as string;
            return target ?? "";
        }
        catch { return ""; }
    }
}
