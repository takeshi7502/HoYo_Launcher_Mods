using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using HoYoLauncherModsWinUI.Services;
namespace HoYoLauncherModsWinUI.Services;
public class ShellUtilityService
{
    private readonly ToastService _toast;
    private readonly AppStateService _state;
    private readonly LaunchService _launch;
    private readonly MacroInputSenderService _input;
    public ShellUtilityService(ToastService toast, AppStateService state, LaunchService launch,
        MacroInputSenderService input)
    {
        _toast = toast;
        _state = state;
        _launch = launch;
        _input = input;
    }
    private int _f10Busy;
    public void PressF10()
    {
        try
        {
            var settings = _state.Database.Settings;
            if (!_launch.IsGameRunning(settings))
                return;
            if (Interlocked.Exchange(ref _f10Busy, 1) == 1)
                return;
            Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(500);
                    if (_input.SendKeyDown(0x79))
                    {
                        await Task.Delay(80);
                        _input.SendKeyUp(0x79);
                        DiagnosticsLog.Append("F10/AutoReload",
                            "Game đang chạy → đã gửi F10 để 3DMigoto nạp lại mod.");
                    }
                    else
                    {
                        DiagnosticsLog.Append("F10/AutoReload",
                            "Gửi F10 thất bại (SendInput trả lỗi).");
                    }
                }
                catch (Exception ex)
                {
                    DiagnosticsLog.Append("F10/AutoReload", ex);
                }
                finally
                {
                    await Task.Delay(1500);
                    Interlocked.Exchange(ref _f10Busy, 0);
                }
            });
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"F10 error: {ex.Message}");
        }
    }
    public bool OpenFolder(string? folderPath, string? selectFileName = null)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            _toast.Show("⚠️ Không có thư mục để mở.", isError: true);
            return false;
        }
        if (!Directory.Exists(folderPath))
        {
            var missing = Loc.Tf("⚠️ Thư mục không còn tồn tại: {0}", folderPath);
            DiagnosticsLog.Append("OpenFolder", new DirectoryNotFoundException(missing));
            _toast.Show(missing, isError: true);
            return false;
        }
        var target = string.IsNullOrWhiteSpace(selectFileName)
            ? folderPath
            : Path.Combine(folderPath, selectFileName);
        var errors = new List<string>();
        try
        {
            var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            Process.Start(new ProcessStartInfo
            {
                FileName = File.Exists(explorer) ? explorer : "explorer.exe",
                Arguments = string.IsNullOrWhiteSpace(selectFileName)
                    ? $"\"{folderPath}\""
                    : $"/select,\"{target}\"",
                UseShellExecute = true
            });
            return true;
        }
        catch (Exception ex)
        {
            errors.Add($"explorer.exe: {ex.GetType().Name} - {ex.Message}");
        }
        try
        {
            var hr = OpenFolderNative(target);
            if (hr == 0) return true;
            errors.Add($"SHOpenFolderAndSelectItems: HRESULT=0x{hr:X8}");
        }
        catch (Exception ex)
        {
            errors.Add($"SHOpenFolderAndSelectItems: {ex.GetType().Name} - {ex.Message}");
        }
        try
        {
            Process.Start(new ProcessStartInfo { FileName = folderPath, UseShellExecute = true });
            return true;
        }
        catch (Exception ex)
        {
            errors.Add($"ShellExecute: {ex.GetType().Name} - {ex.Message}");
        }
        var combined = string.Join("\n", errors);
        DiagnosticsLog.Append("OpenFolder/all-methods-failed", combined);
        _toast.Show(Loc.Tf("⚠️ Không mở được thư mục. {0}", errors[0]), isError: true);
        Debug.WriteLine($"open-folder all methods failed:\n{combined}");
        return false;
    }
    private static int OpenFolderNative(string targetPath)
    {
        var hr = SHParseDisplayName(targetPath, IntPtr.Zero, out var pidl, 0, out _);
        if (hr != 0 || pidl == IntPtr.Zero) return hr != 0 ? hr : unchecked((int)0x80004005);
        try
        {
            return SHOpenFolderAndSelectItems(pidl, 0, null, 0);
        }
        finally
        {
            CoTaskMemFree(pidl);
        }
    }
    public (bool Success, string? Error) OpenUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return (false, Loc.T("URL rỗng."));
        var target = url.Trim();
        if (!target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !target.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            target = "https://" + target;
        }
        var errors = new List<string>();
        try
        {
            using var p1 = Process.Start(new ProcessStartInfo { FileName = target, UseShellExecute = true });
            if (p1 != null) return (true, null);
            errors.Add("Cách 1 (ShellExecute trực tiếp): Process.Start trả về null.");
        }
        catch (Exception ex)
        {
            errors.Add(Loc.Tf("Cách 1 (ShellExecute trực tiếp): {0} - {1}", ex.GetType().Name, ex.Message));
        }
        try
        {
            using var p2 = Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{target}\"",
                UseShellExecute = false,
                CreateNoWindow = true
            });
            if (p2 != null) return (true, null);
            errors.Add("Cách 2 (explorer.exe): Process.Start trả về null.");
        }
        catch (Exception ex)
        {
            errors.Add(Loc.Tf("Cách 2 (explorer.exe): {0} - {1}", ex.GetType().Name, ex.Message));
        }
        try
        {
            using var p3 = Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c start \"\" \"{target}\"",
                UseShellExecute = false,
                CreateNoWindow = true
            });
            if (p3 != null) return (true, null);
            errors.Add("Cách 3 (cmd /c start): Process.Start trả về null.");
        }
        catch (Exception ex)
        {
            errors.Add(Loc.Tf("Cách 3 (cmd /c start): {0} - {1}", ex.GetType().Name, ex.Message));
        }
        var combined = string.Join("\n", errors);
        Debug.WriteLine($"open-url all methods failed:\n{combined}");
        return (false, combined);
    }
    public bool CreateDesktopShortcut(string targetExePath, string shortcutName, string? iconPath = null)
    {
        if (string.IsNullOrWhiteSpace(targetExePath) || !File.Exists(targetExePath)) return false;
        try
        {
            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            var lnkPath = Path.Combine(desktop, $"{shortcutName}.lnk");
            var workingDir = Path.GetDirectoryName(targetExePath) ?? "";
            var iconArg = !string.IsNullOrWhiteSpace(iconPath) && File.Exists(iconPath) ? iconPath : targetExePath;
            var script =
                "$ws = New-Object -ComObject WScript.Shell; " +
                $"$s = $ws.CreateShortcut('{EscapeForPowerShellSingleQuote(lnkPath)}'); " +
                $"$s.TargetPath = '{EscapeForPowerShellSingleQuote(targetExePath)}'; " +
                $"$s.WorkingDirectory = '{EscapeForPowerShellSingleQuote(workingDir)}'; " +
                $"$s.IconLocation = '{EscapeForPowerShellSingleQuote(iconArg)}'; " +
                "$s.Save();";
            var psi = new ProcessStartInfo
            {
                FileName = "powershell",
                Arguments = $"-NoProfile -WindowStyle Hidden -Command \"{script}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var proc = Process.Start(psi);
            proc?.WaitForExit(5000);
            return File.Exists(lnkPath);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"create-shortcut error: {ex.Message}");
            return false;
        }
    }
    private static string EscapeForPowerShellSingleQuote(string value) => value.Replace("'", "''");
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHParseDisplayName(string pszName, IntPtr pbc, out IntPtr ppidl,
        uint sfgaoInAttrs, out uint psfgaoOutAttrs);
    [DllImport("shell32.dll", PreserveSig = true)]
    private static extern int SHOpenFolderAndSelectItems(IntPtr pidlFolder, uint cidl,
        [MarshalAs(UnmanagedType.LPArray)] IntPtr[]? apidl, uint dwFlags);
    [DllImport("ole32.dll")]
    private static extern void CoTaskMemFree(IntPtr pv);
}
