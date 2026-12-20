using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HoYoLauncherModsWinUI.Models;
using HoYoLauncherModsWinUI.Services;
namespace HoYoLauncherModsWinUI.ViewModels;
public partial class ModDiagnosticViewModel : ObservableObject
{
    private readonly AppStateService _state;
    private readonly ModDiagnosticService _service;
    private readonly FixHistoryService _history;
    private readonly ToastService _toast;
    public ObservableCollection<DiagnosticTargetOption> Targets { get; } = new();
    public ObservableCollection<DiagnosticModOption> Mods { get; } = new();
    public ObservableCollection<DiagnosticFinding> ColorFindings { get; } = new();
    public ObservableCollection<DiagnosticFinding> DeformationFindings { get; } = new();
    public ObservableCollection<DiagnosticFinding> DisappearingFindings { get; } = new();
    public event EventHandler? ReportChanged;
    public ModDiagnosticViewModel(AppStateService state, ModDiagnosticService service,
        FixHistoryService history, ToastService toast)
    {
        _state = state;
        _service = service;
        _history = history;
        _toast = toast;
        LoadTargets();
    }
    [ObservableProperty] private DiagnosticTargetOption? selectedTarget;
    [ObservableProperty] private DiagnosticModOption? selectedMod;
    [ObservableProperty] private bool checkColor = true;
    [ObservableProperty] private bool checkDeformation = true;
    [ObservableProperty] private bool checkDisappearing = true;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private bool hasResult;
    [ObservableProperty] private string statusText = Loc.T("Tích những lỗi bạn đang gặp rồi bấm “Tra cứu & Đề xuất”.");
    [ObservableProperty] private string summaryText = "";
    [ObservableProperty] private string colorResultText = "";
    [ObservableProperty] private string deformationResultText = "";
    [ObservableProperty] private string disappearingResultText = "";
    public ModDiagnosticViewModel(AppStateService state, ModDiagnosticService service, ToastService toast)
    {
        _state = state;
        _service = service;
        _toast = toast;
        LoadTargets();
    }
    partial void OnCheckColorChanged(bool value) => OnSelectionChanged();
    partial void OnCheckDeformationChanged(bool value) => OnSelectionChanged();
    partial void OnCheckDisappearingChanged(bool value) => OnSelectionChanged();
    private void OnSelectionChanged()
    {
        OnPropertyChanged(nameof(CanRun));
        OnPropertyChanged(nameof(SelectionHint));
    }
    private List<DiagnosticCategory> SelectedCategories()
    {
        var list = new List<DiagnosticCategory>();
        if (CheckColor) list.Add(DiagnosticCategory.Color);
        if (CheckDeformation) list.Add(DiagnosticCategory.Deformation);
        if (CheckDisappearing) list.Add(DiagnosticCategory.Disappearing);
        return list;
    }
    public bool CanRun => !IsBusy && SelectedCategories().Count > 0;
    public string SelectionHint => SelectedCategories().Count switch
    {
        0 => "⚠️ Hãy tích ít nhất 1 loại lỗi bạn đang gặp.",
        1 => "Đang kiểm tra: " + NameOf(SelectedCategories()[0]),
        _ => "Đang kiểm tra: " + string.Join(" · ", SelectedCategories().Select(NameOf))
    };
    public static string NameOf(DiagnosticCategory category) => category switch
    {
        DiagnosticCategory.Color => "sai lệch màu",
        DiagnosticCategory.Deformation => "biến dạng nhân vật",
        _ => "mod biến mất"
    };
    private void LoadTargets()
    {
        var prev = SelectedTarget?.DisplayName;
        Targets.Clear();
        void Add(string icon, string kind, string title, System.Collections.Generic.Dictionary<string, EntityGroup> entities)
        {
            foreach (var (entityName, group) in entities.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
            {
                var mods = group.Mods.Where(m => !string.IsNullOrWhiteSpace(m.Folder)).ToList();
                if (mods.Count == 0) continue;
                Targets.Add(new DiagnosticTargetOption
                {
                    Kind = kind,
                    Entity = entityName,
                    DisplayName = $"{icon} {entityName} ({title}, {mods.Count} mod)",
                    ModFolders = mods.Select(m => m.Folder).ToList()
                });
            }
        }
        Add("🧑", "characters", "Nhân vật", _state.Database.Characters);
        Add("⚔️", "weapons", "Vũ khí", _state.Database.Weapons);
        Add("✨", "effects", "Hiệu ứng", _state.Database.Effects);
        SelectedTarget = Targets.FirstOrDefault(t => t.DisplayName == prev) ?? Targets.FirstOrDefault();
    }
    partial void OnSelectedTargetChanged(DiagnosticTargetOption? value)
    {
        Mods.Clear();
        if (value == null) { SelectedMod = null; return; }
        Mods.Add(new DiagnosticModOption { Name = Loc.Tf("— Tất cả mod của {0} —", value.Entity), RealFolder = "" });
        foreach (var folder in value.ModFolders)
        {
            var mod = FindMod(folder);
            Mods.Add(new DiagnosticModOption
            {
                Name = mod?.Name ?? Path.GetFileName(folder),
                RealFolder = folder,
                Enabled = mod?.Enabled ?? false
            });
        }
        SelectedMod = Mods.FirstOrDefault();
    }
    private ModItem? FindMod(string folder) =>
        _state.Database.Characters.Values.SelectMany(g => g.Mods)
            .Concat(_state.Database.Weapons.Values.SelectMany(g => g.Mods))
            .Concat(_state.Database.Effects.Values.SelectMany(g => g.Mods))
            .FirstOrDefault(m => string.Equals(m.Folder, folder, StringComparison.OrdinalIgnoreCase));
    private List<string> SelectedFolders()
    {
        if (SelectedTarget == null) return new List<string>();
        if (SelectedMod is { RealFolder.Length: > 0 }) return new List<string> { SelectedMod.RealFolder };
        return SelectedTarget.ModFolders.Where(Directory.Exists).ToList();
    }
    private string SelectedLabel()
    {
        if (SelectedTarget == null) return "";
        return SelectedMod is { RealFolder.Length: > 0 } && !SelectedMod.Name.StartsWith("—")
            ? $"{SelectedTarget.Entity} › {SelectedMod.Name}"
            : Loc.Tf("Tất cả mod của {0}", SelectedTarget.Entity);
    }
    private List<string> EnabledFoldersExcept(IReadOnlyCollection<string> scope)
    {
        var scopeSet = new HashSet<string>(scope, StringComparer.OrdinalIgnoreCase);
        return _state.Database.Characters.Values.SelectMany(g => g.Mods)
            .Concat(_state.Database.Weapons.Values.SelectMany(g => g.Mods))
            .Concat(_state.Database.Effects.Values.SelectMany(g => g.Mods))
            .Where(m => m.Enabled && !string.IsNullOrWhiteSpace(m.Folder))
            .Where(m => !scopeSet.Contains(m.Folder))
            .Select(m => m.Folder)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
    [RelayCommand]
    private async Task RunAndFixAsync()
    {
        await RunInternalAsync(applyFixes: true);
    }
    [RelayCommand]
    private async Task DiagnoseOnlyAsync()
    {
        await RunInternalAsync(applyFixes: false);
    }
    [RelayCommand]
    private async Task AutoFixAsync()
    {
        var folders = SelectedFolders();
        if (folders.Count == 0) return;
        IsBusy = true;
        StatusText = Loc.T("Đang áp dụng đề xuất sửa…");
        try
        {
            await FixWithHistoryAsync(folders);
            await ReDiagnoseAsync(folders);
        }
        catch (Exception ex)
        {
            StatusText = Loc.Tf("Lỗi khi sửa: {0}", ex.Message);
            _toast.Show(StatusText, isError: true);
        }
        finally { IsBusy = false; }
    }
    private async Task FixWithHistoryAsync(List<string> folders)
    {
        var others = EnabledFoldersExcept(folders);
        var dry = await Task.Run(() => _service.Diagnose(SelectedLabel(), folders, others, SelectedCategories()));
        // ORFix không bắt buộc nên phần "sai lệch màu" không còn hiện trong báo cáo quét.
        // Nhưng nếu người dùng bấm sửa và vẫn tích "sai lệch màu" thì vẫn thêm ORFix/NNFix.
        var wantsColorFix = SelectedCategories().Contains(DiagnosticCategory.Color);
        if (dry.AutoFixableCount == 0 && !wantsColorFix)
        {
            StatusText = Loc.T("Không có mục nào launcher sửa tự động được — hãy làm theo hướng dẫn bên dưới.");
            FillReport(dry);
            return;
        }
        var entry = CreateSnapshot();
        var outcome = await Task.Run(() => _service.ApplyAutoFixes(folders, SelectedCategories()));
        if (!outcome.Success)
        {
            FixHistoryService.DeleteBackup(entry);
            StatusText = outcome.Message;
            return;
        }
        if (outcome.FilesChanged > 0)
        {
            entry.ResultMessage = Loc.Tf("Tra cứu & đề xuất: đã sửa {0} file .ini ", outcome.FilesChanged) +
                                  Loc.Tf("({0} dòng drawindexed, {1} lỗi cấu hình ORFix/GIMI).", outcome.DrawIndexedFixed, outcome.IniFixed);
            FixHistoryService.AddAndTrim(_state.Database.FixHistory, entry);
            _state.SaveDatabase();
            ReportChanged?.Invoke(this, EventArgs.Empty);
        }
        else
        {
            FixHistoryService.DeleteBackup(entry);
        }
        ApplyFixSummary(outcome);
    }
    private FixHistoryEntry CreateSnapshot()
    {
        var modsPath = _state.Database.Settings.ModsPath;
        if (SelectedMod is { RealFolder.Length: > 0 } && SelectedTarget != null)
        {
            var name = SelectedMod.Name.StartsWith("—") ? Path.GetFileName(SelectedMod.RealFolder) : SelectedMod.Name;
            return _history.BeginSnapshotForMod(SelectedMod.RealFolder, name);
        }
        var scope = new FixScopeOption
        {
            Category = SelectedTarget?.Kind,
            Entity = SelectedTarget?.Entity,
            DisplayName = Loc.Tf("🩺 Tra cứu: tất cả mod của {0}", SelectedTarget?.Entity)
        };
        return _history.BeginSnapshot(modsPath, scope);
    }
    private async Task RunInternalAsync(bool applyFixes)
    {
        var folders = SelectedFolders();
        if (folders.Count == 0)
        {
            StatusText = Loc.T("Không tìm thấy thư mục mod hợp lệ cho lựa chọn này.");
            return;
        }
        if (SelectedCategories().Count == 0)
        {
            StatusText = Loc.T("Hãy tích ít nhất 1 loại lỗi bạn đang gặp.");
            return;
        }
        var categories = SelectedCategories();
        IsBusy = true;
        StatusText = applyFixes ? Loc.T("Đang tra cứu và sửa…") : Loc.T("Đang tra cứu…");
        try
        {
            var others = EnabledFoldersExcept(folders);
            if (applyFixes)
            {
                await FixWithHistoryAsync(folders);
            }
            else
            {
                ColorResultText = "";
                DeformationResultText = "";
                DisappearingResultText = "";
            }
            var report = await Task.Run(() => _service.Diagnose(SelectedLabel(), folders, others, categories));
            FillReport(report);
        }
        catch (Exception ex)
        {
            StatusText = Loc.Tf("Lỗi tra cứu: {0}", ex.Message);
            _toast.Show(StatusText, isError: true);
        }
        finally { IsBusy = false; }
    }
    private async Task ReDiagnoseAsync(List<string> folders)
    {
        var others = EnabledFoldersExcept(folders);
        var report = await Task.Run(() => _service.Diagnose(SelectedLabel(), folders, others, SelectedCategories()));
        FillReport(report);
    }
    private void ApplyFixSummary(ModDiagnosticService.FixOutcome outcome)
    {
        var parts = new List<string>();
        if (CheckColor && outcome.IniFixed > 0) parts.Add(Loc.Tf("{0} lỗi cấu hình ORFix/GIMI", outcome.IniFixed));
        if (CheckDeformation && outcome.DrawIndexedFixed > 0) parts.Add(Loc.Tf("{0} dòng drawindexed", outcome.DrawIndexedFixed));
        if (parts.Count == 0)
        {
            var nothing = "Không có mục nào launcher sửa tự động được.";
            if (CheckColor) ColorResultText = nothing;
            if (CheckDeformation) DeformationResultText = nothing;
            StatusText = outcome.Message;
            return;
        }
        var text = Loc.Tf("✅ Launcher đã tự sửa {0} trong {1} file .ini (đã tạo .bak). Nhấn F10 trong game để 3DMigoto nạp lại.", string.Join(" và ", parts), outcome.FilesChanged);
        if (CheckColor) ColorResultText = CheckDeformation ? text : text;
        if (CheckDeformation) DeformationResultText = text;
        StatusText = text;
        SummaryText = text;
    }
    private void FillReport(ModDiagnosticReport report)
    {
        ColorFindings.Clear();
        DeformationFindings.Clear();
        DisappearingFindings.Clear();
        foreach (var f in report.Findings)
        {
            switch (f.Category)
            {
                case DiagnosticCategory.Color: ColorFindings.Add(f); break;
                case DiagnosticCategory.Deformation: DeformationFindings.Add(f); break;
                default: DisappearingFindings.Add(f); break;
            }
        }
        HasResult = true;
        RefreshTexts();
    }
    public string ColorStatus => StatusOf(ColorFindings);
    public string DeformationStatus => StatusOf(DeformationFindings);
    public string DisappearingStatus => StatusOf(DisappearingFindings);
    public int AutoFixableCount => ColorFindings.Count(f => f.AutoFixable) + DeformationFindings.Count(f => f.AutoFixable);
    public bool CanAutoFix => !IsBusy && AutoFixableCount > 0;
    public string ColorAdvice =>
        "Sai lệch màu thường do: cấu hình ORFix/GIMI sai (launcher tự sửa được), texture thiếu/rỗng, " +
        "khai báo format .dds lệch với file thật, hoặc ReShade đang bật.";
    public string DeformationAdvice =>
        "Không phát hiện sai lệch drawindexed/ib/buf thì rất có thể do “Tăng độ phân giải động thái nhân vật” " +
        "(Dynamic Resolution) trong cài đặt game vẫn đang bật — tắt tính năng đó rồi thử lại.";
    public string DisappearingAdvice =>
        "Mod biến mất chỉ có 2 khả năng: hash trong mod đã cũ/hỏng, hoặc bạn chưa nhấn F10 trong game sau khi bật mod.";
    private static string StatusOf(IReadOnlyCollection<DiagnosticFinding> items)
    {
        if (items.Count == 0) return "—";
        var errors = items.Count(f => f.Severity == DiagnosticSeverity.Error);
        var warnings = items.Count(f => f.Severity == DiagnosticSeverity.Warning);
        if (errors + warnings == 0) return Loc.T("✅ Không phát hiện sai lệch tự động");
        return errors > 0
            ? Loc.Tf("❌ {0} lỗi{1}", errors, (warnings > 0 ? $" · {warnings} cảnh báo" : ""))
            : Loc.Tf("⚠️ {0} cảnh báo", warnings);
    }
    private void RefreshTexts()
    {
        OnPropertyChanged(nameof(ColorStatus));
        OnPropertyChanged(nameof(DeformationStatus));
        OnPropertyChanged(nameof(DisappearingStatus));
        OnPropertyChanged(nameof(AutoFixableCount));
        OnPropertyChanged(nameof(CanAutoFix));
        var errors = Findings_AllErrors();
        var warnings = Findings_AllWarnings();
        StatusText = errors == 0 && warnings == 0
            ? "✅ Không phát hiện sai lệch nào ở các loại lỗi đã tích. Hãy làm theo hướng dẫn trong từng thẻ."
            : Loc.Tf("Tra cứu xong: {0} lỗi, {1} cảnh báo", errors, warnings) +
              (AutoFixableCount > 0 ? Loc.Tf(" · {0} mục sửa tự động được.", AutoFixableCount) : ".");
        int Findings_AllErrors() => ColorFindings.Count(f => f.Severity == DiagnosticSeverity.Error)
                                    + DeformationFindings.Count(f => f.Severity == DiagnosticSeverity.Error);
        int Findings_AllWarnings() => ColorFindings.Count(f => f.Severity == DiagnosticSeverity.Warning)
                                      + DeformationFindings.Count(f => f.Severity == DiagnosticSeverity.Warning);
    }
}
