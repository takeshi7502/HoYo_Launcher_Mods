using System;
using HoYoLauncherModsWinUI.Services;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
namespace HoYoLauncherModsWinUI.Services;
public class JunctionService
{
    public record Result(bool Success, string? Error = null);
    public async Task<Result> EnableModAsync(string modFolder, string modsPath, string junctionKey)
    {
        try
        {
            Directory.CreateDirectory(modsPath);
            var linkPath = Path.Combine(modsPath, junctionKey);
            if (PathExists(linkPath))
                RemoveLinkOnly(linkPath);
            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                ArgumentList = { "/c", "mklink", "/J", linkPath, modFolder },
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            using var proc = Process.Start(psi)!;
            string stderr = await proc.StandardError.ReadToEndAsync();
            await proc.WaitForExitAsync();
            if (proc.ExitCode != 0)
                return new Result(false, string.IsNullOrWhiteSpace(stderr) ? Loc.Tf("mklink thất bại (mã {0})", proc.ExitCode) : stderr.Trim());
            return new Result(true);
        }
        catch (Exception ex)
        {
            return new Result(false, ex.Message);
        }
    }
    public Result DisableMod(string modsPath, string junctionKey)
    {
        try
        {
            var linkPath = Path.Combine(modsPath, junctionKey);
            if (PathExists(linkPath))
                RemoveLinkOnly(linkPath);
            return new Result(true);
        }
        catch (Exception ex)
        {
            return new Result(false, ex.Message);
        }
    }
    public static bool IsModEnabled(string modsPath, string junctionKey, string modFolder)
    {
        try
        {
            if (string.IsNullOrEmpty(modsPath) || string.IsNullOrEmpty(junctionKey)) return false;
            var linkPath = Path.Combine(modsPath, junctionKey);
            if (!Directory.Exists(linkPath)) return false;
            var attrs = File.GetAttributes(linkPath);
            if (!attrs.HasFlag(FileAttributes.ReparsePoint)) return false;
            var target = Directory.ResolveLinkTarget(linkPath, returnFinalTarget: true)?.FullName;
            if (string.IsNullOrEmpty(target)) return false;
            return string.Equals(
                target.TrimEnd('\\', '/'),
                modFolder.TrimEnd('\\', '/'),
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }
    private static bool PathExists(string path) => Directory.Exists(path) || File.Exists(path);
    private static void RemoveLinkOnly(string linkPath)
    {
        if (Directory.Exists(linkPath))
            Directory.Delete(linkPath, recursive: false);
        else if (File.Exists(linkPath))
            File.Delete(linkPath);
    }
}
