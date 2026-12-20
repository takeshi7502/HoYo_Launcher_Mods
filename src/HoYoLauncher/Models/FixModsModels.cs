using System;
using HoYoLauncherModsWinUI.Services;
using System.Collections.Generic;
using System.Linq;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
namespace HoYoLauncherModsWinUI.Models;
public class ModIniIssue
{
    public string FilePath { get; set; } = "";
    public string ModName { get; set; } = "";
    public int LineNumber { get; set; }
    public string Description { get; set; } = "";
    public string FileName => System.IO.Path.GetFileName(FilePath);
}
public class FixModsScanResult
{
    public List<ModIniIssue> Issues { get; set; } = new();
    public List<string> FilesNeedingFix { get; set; } = new();
    public List<ModIniSection> Sections { get; set; } = new();
    public List<string> Errors { get; set; } = new();
}
public class FixApplyResult
{
    public List<string> FixedFiles { get; set; } = new();
    public List<string> SkippedFiles { get; set; } = new();
    public List<string> Errors { get; set; } = new();
    public List<string> ChangedSinceScan { get; set; } = new();
}
public class OrFixCheckResult
{
    public bool Success { get; set; }
    public bool Skipped { get; set; }
    public bool Updated { get; set; }
    public string Message { get; set; } = "";
    public static OrFixCheckResult SkippedResult() => new() { Success = true, Skipped = true, Message = "Chưa tới thời điểm kiểm tra lại ORFix (đã kiểm tra trong 24h qua)." };
}
public class FixScopeOption
{
    public string DisplayName { get; set; } = "";
    public string? Category { get; set; }
    public string? Entity { get; set; }
    public bool IsAll => Category is null;
    public string JunctionPrefix => IsAll ? "" : $"{Category}_{Entity}_";
    public static FixScopeOption All() => new() { DisplayName = "🌐 Tất cả mod (toàn bộ thư mục Mods)" };
    public override bool Equals(object? obj) =>
        obj is FixScopeOption o && o.Category == Category && o.Entity == Entity;
    public override int GetHashCode() => (Category, Entity).GetHashCode();
}
public class FixHistoryTarget
{
    [JsonPropertyName("realFolder")]
    public string RealFolder { get; set; } = "";
    [JsonPropertyName("backupFolder")]
    public string BackupFolder { get; set; } = "";
    [JsonPropertyName("modLabel")]
    public string ModLabel { get; set; } = "";
    [JsonPropertyName("postFixHashes")]
    public Dictionary<string, string> PostFixHashes { get; set; } = new();
}
public class FixHistoryEntry
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = System.Guid.NewGuid().ToString("N");
    [JsonPropertyName("timestampUtc")]
    public long TimestampUtc { get; set; }
    [JsonPropertyName("scopeLabel")]
    public string ScopeLabel { get; set; } = "";
    [JsonPropertyName("issueCount")]
    public int IssueCount { get; set; }
    [JsonPropertyName("toolRan")]
    public bool ToolRan { get; set; }
    [JsonPropertyName("resultMessage")]
    public string ResultMessage { get; set; } = "";
    [JsonPropertyName("isUndone")]
    public bool IsUndone { get; set; }
    [JsonPropertyName("targets")]
    public List<FixHistoryTarget> Targets { get; set; } = new();
}
public enum ModFixAction
{
    Auto,
    OrFix,
    NnFix,
    Skip,
    Remove,
}
public sealed class ModFixActionOption
{
    public ModFixAction Action { get; set; }
    public string DisplayName { get; set; } = "";
    public static readonly List<ModFixActionOption> All = new()
    {
        new ModFixActionOption { Action = ModFixAction.Auto,   DisplayName = "⚙️ Tự động (chuẩn ORFixGuide)" },
        new ModFixActionOption { Action = ModFixAction.OrFix,  DisplayName = "🔧 Ép ORFix (3 dòng NM/Diffuse/LM)" },
        new ModFixActionOption { Action = ModFixAction.NnFix,  DisplayName = "🔧 Ép NNFix (2 dòng Diffuse/LM)" },
        new ModFixActionOption { Action = ModFixAction.Skip,   DisplayName = "⏭️ Bỏ qua section này" },
        new ModFixActionOption { Action = ModFixAction.Remove, DisplayName = "🗑️ Xoá dòng run ORFix/NNFix" },
    };
    public static string DisplayNameOf(ModFixAction action)
    {
        foreach (var o in All)
            if (o.Action == action) return o.DisplayName;
        return action.ToString();
    }
    public override string ToString() => DisplayName;
}
public sealed class ModIniSection : INotifyPropertyChanged
{
    public string FilePath { get; set; } = "";
    public string ModName { get; set; } = "";
    public string SectionName { get; set; } = "";
    public string SectionKind { get; set; } = "";
    public int LineNumber { get; set; }
    public int LineCount { get; set; } = 1;
    public string ModeText { get; set; } = "—";
    public string RunsText { get; set; } = "—";
    public string SuggestedText { get; set; } = "—";
    public int BlockCount { get; set; }
    public bool HasIssues { get; set; }
    public bool IsDuplicateName { get; set; }
    public string SectionDisplayName => IsDuplicateName ? Loc.Tf("{0} (dòng {1})", SectionName, LineNumber) : SectionName;
    public string FileName => System.IO.Path.GetFileName(FilePath);
    private ModFixAction _action = ModFixAction.Auto;
    public ModFixAction Action
    {
        get => _action;
        set
        {
            if (_action == value) return;
            _action = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ActionText));
            ActionChanged?.Invoke(this, EventArgs.Empty);
        }
    }
    public List<ModFixActionOption> ActionOptions => ModFixActionOption.All;
    public string ActionText => ModFixActionOption.DisplayNameOf(Action);
    public event EventHandler? ActionChanged;
    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
public class ModFixOptions
{
    public bool MirrorToCommandLists { get; set; } = true;
    public bool KeepRunsInPlace { get; set; } = true;
    public bool RenamePsT69 { get; set; }
    public string RenamePsT69Slot { get; set; } = "ps-t70";
    public bool ApplyFaceFix { get; set; }
    public bool AddTexFxTransparencyRun { get; set; } = true;
    // ORFix không bắt buộc → quét bình thường không coi là lỗi.
    // Nhưng khi người dùng bấm sửa mod thì vẫn thêm run ORFix/NNFix cho mọi khối ps-t đủ điều kiện.
    public bool AddMissingOrFix { get; set; }
    public string? NormalizePsT69Slot()
    {
        var s = (RenamePsT69Slot ?? "").Trim().ToLowerInvariant();
        if (s.StartsWith("ps-t", StringComparison.Ordinal)) s = s[4..];
        return s.Length > 0 && s.All(char.IsDigit) ? "ps-t" + s : null;
    }
}
