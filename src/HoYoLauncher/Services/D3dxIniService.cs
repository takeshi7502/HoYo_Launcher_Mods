using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using HoYoLauncherModsWinUI.Models;
using HoYoLauncherModsWinUI.Services;
namespace HoYoLauncherModsWinUI.Services;
public class D3dxIniService
{
    private static readonly Regex TargetLineRegex =
        new(@"^(?<indent>\s*)target(?<eq>\s*=\s*).*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex SectionRegex =
        new(@"^\s*\[(?<name>[^\]]+)\]\s*$", RegexOptions.Compiled);
    public string? ResolveIniPath(LauncherSettings s)
    {
        if (!string.IsNullOrWhiteSpace(s.D3dxIniPath) && File.Exists(s.D3dxIniPath))
            return s.D3dxIniPath;
        foreach (var dir in new[] { TryDir(s.LoaderExe), TryDir(s.GameExe) })
        {
            if (string.IsNullOrWhiteSpace(dir)) continue;
            var path = Path.Combine(dir, "d3dx.ini");
            if (File.Exists(path)) return path;
        }
        return null;
    }
    private static string? TryDir(string? exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath)) return null;
        try { return Path.GetDirectoryName(exePath); }
        catch { return null; }
    }
    public string? ReadTarget(string? iniPath)
    {
        if (string.IsNullOrWhiteSpace(iniPath) || !File.Exists(iniPath)) return null;
        try
        {
            string? currentSection = null;
            foreach (var raw in File.ReadLines(iniPath))
            {
                var line = raw.TrimEnd('\r');
                var sec = SectionRegex.Match(line);
                if (sec.Success)
                {
                    currentSection = sec.Groups["name"].Value.Trim();
                    continue;
                }
                if (!string.Equals(currentSection, "Loader", StringComparison.OrdinalIgnoreCase)) continue;
                var m = TargetLineRegex.Match(line);
                if (m.Success) return line[(m.Groups["eq"].Index + m.Groups["eq"].Length)..].Trim().Trim('"');
            }
            return null;
        }
        catch
        {
            return null;
        }
    }
    public string? ReadTarget(LauncherSettings s) => ReadTarget(ResolveIniPath(s));
    public (bool Success, string Message) SyncTargetPath(LauncherSettings s)
    {
        if (string.IsNullOrWhiteSpace(s.GameExe))
            return (false, Loc.T("Chưa chọn đường dẫn GenshinImpact.exe nên chưa thể đồng bộ d3dx.ini."));
        var iniPath = ResolveIniPath(s);
        if (iniPath == null)
        {
            return (false,
                "Không tìm thấy d3dx.ini cạnh 3DMigoto Loader.exe / GenshinImpact.exe. " +
                "Khai báo thủ công đường dẫn d3dx.ini trong mục \"Đồng bộ d3dx.ini\" bên dưới.");
        }
        try
        {
            var original = File.ReadAllText(iniPath, Encoding.UTF8);
            var lines = original.Split('\n');
            string? currentSection = null;
            var replaced = false;
            for (var i = 0; i < lines.Length; i++)
            {
                var raw = lines[i];
                var line = raw.TrimEnd('\r');
                var secMatch = SectionRegex.Match(line);
                if (secMatch.Success)
                {
                    currentSection = secMatch.Groups["name"].Value.Trim();
                    continue;
                }
                if (!string.Equals(currentSection, "Loader", StringComparison.OrdinalIgnoreCase)) continue;
                var m = TargetLineRegex.Match(line);
                if (!m.Success) continue;
                var hadCr = raw.EndsWith("\r", StringComparison.Ordinal);
                lines[i] = $"{m.Groups["indent"].Value}target{m.Groups["eq"].Value}{s.GameExe}" + (hadCr ? "\r" : "");
                replaced = true;
                break;
            }
            if (!replaced)
                return (false, Loc.Tf("Không tìm thấy dòng \"target =\" trong section [Loader] của {0}.", Path.GetFileName(iniPath)));
            var backupPath = iniPath + ".bak";
            if (!File.Exists(backupPath)) File.Copy(iniPath, backupPath);
            File.WriteAllText(iniPath, string.Join('\n', lines), new UTF8Encoding(false));
            return (true, Loc.Tf("✅ Đã cập nhật đường dẫn game vào {0}", Path.GetFileName(iniPath)));
        }
        catch (Exception ex)
        {
            return (false, Loc.Tf("Lỗi khi ghi d3dx.ini: {0}", ex.Message));
        }
    }
}
