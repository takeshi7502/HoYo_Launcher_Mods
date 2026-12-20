using System.Collections.Generic;
using System.IO;
using HoYoLauncherModsWinUI.Models;
namespace HoYoLauncherModsWinUI.Services;
public class PathValidationService
{
    public record PathIssue(string Label, string Path, string? Detail = null);
    private readonly FamilyPathService _family;
    public PathValidationService(FamilyPathService family) => _family = family;
    public List<PathIssue> Validate(LauncherSettings s)
    {
        var issues = new List<PathIssue>();
        void CheckFile(string label, string? path)
        {
            if (!string.IsNullOrWhiteSpace(path) && !File.Exists(path))
                issues.Add(new PathIssue(label, path));
        }
        void CheckFolder(string label, string? path)
        {
            if (!string.IsNullOrWhiteSpace(path) && !Directory.Exists(path))
                issues.Add(new PathIssue(label, path));
        }
        CheckFile("GenshinImpact.exe", s.GameExe);
        CheckFile("3DMigoto Loader.exe", s.LoaderExe);
        CheckFolder("Thư mục Mods", s.ModsPath);
        CheckFolder("Thư mục Data Mods", s.DataPath);
        CheckFile("d3dx.ini (khai báo thủ công)", s.D3dxIniPath);
        void CheckScope(string label, string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            var reason = _family.ValidateProjectPath(path);
            if (reason != null) issues.Add(new PathIssue(label, path, reason));
        }
        CheckScope("3DMigoto Loader.exe (ngoài thư mục mẹ)", s.LoaderExe);
        CheckScope("Thư mục Mods (ngoài thư mục mẹ)", s.ModsPath);
        CheckScope("Thư mục Data Mods (ngoài thư mục mẹ)", s.DataPath);
        CheckScope("d3dx.ini (ngoài thư mục mẹ)", s.D3dxIniPath);
        return issues;
    }
}
