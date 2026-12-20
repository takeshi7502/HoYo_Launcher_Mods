using System;
using HoYoLauncherModsWinUI.Services;
using System.Collections.Generic;
using System.Linq;
namespace HoYoLauncherModsWinUI.Models;
public enum DiagnosticSeverity
{
    Info,
    Warning,
    Error,
}
public enum DiagnosticCategory
{
    Color,
    Deformation,
    Disappearing,
}
public class DiagnosticFinding
{
    public DiagnosticCategory Category { get; set; }
    public DiagnosticSeverity Severity { get; set; }
    public string Title { get; set; } = "";
    public string Details { get; set; } = "";
    public bool AutoFixable { get; set; }
    public string SeverityIcon => Severity switch
    {
        DiagnosticSeverity.Error => "❌",
        DiagnosticSeverity.Warning => "⚠️",
        _ => "ℹ️"
    };
    public string FixBadge => AutoFixable ? "  [SỬA TỰ ĐỘNG ĐƯỢC]" : "";
}
public class DiagnosticTargetOption
{
    public string Kind { get; set; } = "";
    public string? Entity { get; set; }
    public string DisplayName { get; set; } = "";
    public List<string> ModFolders { get; set; } = new();
}
public class DiagnosticModOption
{
    public string Name { get; set; } = "";
    public string RealFolder { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public string DisplayName => Enabled ? Name : Loc.Tf("{0}  (đang tắt)", Name);
}
public class ModDiagnosticReport
{
    public string TargetLabel { get; set; } = "";
    public List<DiagnosticFinding> Findings { get; set; } = new();
    public int AutoFixableCount => Findings.Count(f => f.AutoFixable);
    public IEnumerable<DiagnosticFinding> In(DiagnosticCategory category) =>
        Findings.Where(f => f.Category == category);
}
