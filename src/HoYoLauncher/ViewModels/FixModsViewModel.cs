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
public partial class FixHistoryItemVm : ObservableObject
{
    public FixHistoryEntry Model { get; }
    private readonly Func<FixHistoryItemVm, Task> _onUndo;
    public FixHistoryItemVm(FixHistoryEntry model, Func<FixHistoryItemVm, Task> onUndo)
    {
        Model = model;
        _onUndo = onUndo;
        UndoCommand = new AsyncRelayCommand(() => _onUndo(this), () => CanUndo);
    }
    public IAsyncRelayCommand UndoCommand { get; }
    public string TimeText
    {
        get
        {
            try { return DateTimeOffset.FromUnixTimeSeconds(Model.TimestampUtc).ToLocalTime().ToString("dd/MM/yyyy HH:mm"); }
            catch { return ""; }
        }
    }
    public string ScopeLabel => Model.ScopeLabel;
    public string SummaryText
    {
        get
        {
            var parts = new System.Collections.Generic.List<string>();
            parts.Add(Model.IssueCount > 0 ? Loc.Tf("Đã sửa {0} sai lệch trong ini", Model.IssueCount) : "Không có sai lệch ini");
            if (Model.ToolRan) parts.Add("đã chạy công cụ 57ReleaseVersion");
            if (Model.Targets.Count > 0) parts.Add(Loc.Tf("{0} mod đã được sao lưu", Model.Targets.Count));
            return string.Join(" · ", parts);
        }
    }
    public bool IsUndone => Model.IsUndone;
    public string StatusText => IsUndone ? Loc.T("↩️ Đã hoàn tác") : "";
    public bool CanUndo => !IsUndone && Model.Targets.Count > 0;
    public List<string> ChangedFiles { get; set; } = new();
    public void RefreshAfterUndo()
    {
        OnPropertyChanged(nameof(IsUndone));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(CanUndo));
        UndoCommand.NotifyCanExecuteChanged();
    }
}
public partial class FixModsViewModel : ObservableObject
{
    private readonly AppStateService _state;
    private readonly OrFixUpdateService _orFix;
    private readonly FixModsScanService _scanner;
    private readonly ModFixerToolService _fixerTool;
    private readonly FixHistoryService _history;
    private readonly ToastService _toast;
    private readonly ShellUtilityService _shell;
    private readonly GimiDeepFixService _deepFix;
    public ObservableCollection<ModIniIssue> Issues { get; } = new();
    public ObservableCollection<FixScopeOption> ScopeOptions { get; } = new();
    public ObservableCollection<FixHistoryItemVm> History { get; } = new();
    public ObservableCollection<ModIniSection> Sections { get; } = new();
    public ObservableCollection<ModIniSection> VisibleSections { get; } = new();
    [ObservableProperty]
    private string statusText = Loc.T("Bấm \"FIX ALL MODS\" để kiểm tra cập nhật ORFix, quét lỗi ini và chạy công cụ sửa lỗi.");
    [ObservableProperty]
    private bool isBusy;
    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(NotBusy));
    public bool NotBusy => !IsBusy;
    public bool HasHistory => History.Count > 0;
    public bool NoHistory => !HasHistory;
    [ObservableProperty]
    private FixScopeOption selectedScope = FixScopeOption.All();
    public Func<FixHistoryItemVm, Task<bool>>? ConfirmUndoAsync { get; set; }
    public bool AutoCheckEnabled
    {
        get => _state.Database.Settings.OrFixAutoCheckEnabled;
        set
        {
            if (_state.Database.Settings.OrFixAutoCheckEnabled == value) return;
            _state.Database.Settings.OrFixAutoCheckEnabled = value;
            _state.SaveDatabase();
            OnPropertyChanged();
        }
    }
    public string LastCheckText
    {
        get
        {
            var ts = _state.Database.Settings.OrFixLastCheckUtc;
            if (ts <= 0) return Loc.T("Chưa kiểm tra lần nào.");
            var local = DateTimeOffset.FromUnixTimeSeconds(ts).ToLocalTime();
            return Loc.Tf("Lần kiểm tra ORFix gần nhất: {0:dd/MM/yyyy HH:mm}", local);
        }
    }
    public FixModsViewModel(AppStateService state, OrFixUpdateService orFix, FixModsScanService scanner,
        ModFixerToolService fixerTool, FixHistoryService history, ToastService toast,
        ShellUtilityService shell, GimiDeepFixService deepFix)
    {
        _state = state;
        _orFix = orFix;
        _scanner = scanner;
        _fixerTool = fixerTool;
        _history = history;
        _toast = toast;
        _shell = shell;
        _deepFix = deepFix;
        RefreshScopeOptions();
        RefreshHistoryFromDatabase();
        LoadFixOptions();
        Sections.CollectionChanged += (_, _) => ApplySectionFilter();
    }
    public bool ShowAllSections
    {
        get => _showAllSections;
        set
        {
            if (_showAllSections == value) return;
            _showAllSections = value;
            OnPropertyChanged();
            ApplySectionFilter();
        }
    }
    private bool _showAllSections;
    public bool HasSections => Sections.Count > 0;
    public bool NoSections => !HasSections;
    public string SectionSummaryText
    {
        get
        {
            if (Sections.Count == 0) return Loc.T("Chưa quét — bấm \"Chỉ quét\" để lập danh sách section.");
            var custom = Sections.Count(s => s.Action != ModFixAction.Auto);
            var shown = VisibleSections.Count;
            var head = ShowAllSections
                ? Loc.Tf("Đang hiện tất cả {0} section", shown)
                : Loc.Tf("Đang hiện {0}/{1} section (có vấn đề hoặc đã đặt hành động riêng)", shown, Sections.Count);
            return custom > 0 ? Loc.Tf("{0} · {1} section đang được đặt hành động riêng", head, custom) : head;
        }
    }
    public bool MirrorToCommandLists
    {
        get => _state.Database.Settings.FixMirrorToCommandLists;
        set
        {
            if (_state.Database.Settings.FixMirrorToCommandLists == value) return;
            _state.Database.Settings.FixMirrorToCommandLists = value;
            _state.SaveDatabase();
            OnPropertyChanged();
        }
    }
    public bool KeepRunsInPlace
    {
        get => _state.Database.Settings.FixKeepRunsInPlace;
        set
        {
            if (_state.Database.Settings.FixKeepRunsInPlace == value) return;
            _state.Database.Settings.FixKeepRunsInPlace = value;
            _state.SaveDatabase();
            OnPropertyChanged();
        }
    }
    public bool RenamePsT69
    {
        get => _state.Database.Settings.FixRenamePsT69;
        set
        {
            if (_state.Database.Settings.FixRenamePsT69 == value) return;
            _state.Database.Settings.FixRenamePsT69 = value;
            _state.SaveDatabase();
            OnPropertyChanged();
        }
    }
    public bool ApplyFaceFix
    {
        get => _state.Database.Settings.FixApplyFaceFix;
        set
        {
            if (_state.Database.Settings.FixApplyFaceFix == value) return;
            _state.Database.Settings.FixApplyFaceFix = value;
            _state.SaveDatabase();
            OnPropertyChanged();
        }
    }
    public bool AddTexFxRun
    {
        get => _state.Database.Settings.FixAddTexFxRun;
        set
        {
            if (_state.Database.Settings.FixAddTexFxRun == value) return;
            _state.Database.Settings.FixAddTexFxRun = value;
            _state.SaveDatabase();
            OnPropertyChanged();
        }
    }
    public string RenamePsT69Slot
    {
        get => _state.Database.Settings.FixRenamePsT69Slot;
        set
        {
            if (_state.Database.Settings.FixRenamePsT69Slot == value) return;
            _state.Database.Settings.FixRenamePsT69Slot = value;
            _state.SaveDatabase();
            OnPropertyChanged();
        }
    }
    private void LoadFixOptions()
    {
        OnPropertyChanged(nameof(MirrorToCommandLists));
        OnPropertyChanged(nameof(KeepRunsInPlace));
        OnPropertyChanged(nameof(RenamePsT69));
        OnPropertyChanged(nameof(RenamePsT69Slot));
        OnPropertyChanged(nameof(ApplyFaceFix));
        OnPropertyChanged(nameof(AddTexFxRun));
    }
    private Dictionary<string, ModFixAction> BuildActionMap() =>
        Sections.Where(s => s.Action != ModFixAction.Auto)
                .GroupBy(s => s.SectionName, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().Action, StringComparer.OrdinalIgnoreCase);
    private ModFixOptions BuildFixOptions(bool addMissingOrFix = false) => new()
    {
        MirrorToCommandLists = MirrorToCommandLists,
        KeepRunsInPlace = KeepRunsInPlace,
        RenamePsT69 = RenamePsT69,
        RenamePsT69Slot = RenamePsT69Slot,
        ApplyFaceFix = ApplyFaceFix,
        AddTexFxTransparencyRun = AddTexFxRun,
        // Chỉ bật khi người dùng thực sự bấm sửa: ORFix không bắt buộc, nên "Chỉ quét"
        // không được báo lỗi cho mod không dùng ORFix.
        AddMissingOrFix = addMissingOrFix
    };
    private void LoadSections(FixModsScanResult scan)
    {
        var previous = new Dictionary<(string File, string Section), ModFixAction>();
        foreach (var old in Sections)
        {
            var key = (old.FilePath, old.SectionName);
            if (!previous.ContainsKey(key)) previous[key] = old.Action;
        }
        Sections.Clear();
        foreach (var section in scan.Sections)
        {
            var item = previous.TryGetValue((section.FilePath, section.SectionName), out var action)
                ? new ModIniSection
                {
                    FilePath = section.FilePath, ModName = section.ModName, SectionName = section.SectionName,
                    SectionKind = section.SectionKind, LineNumber = section.LineNumber, LineCount = section.LineCount,
                    ModeText = section.ModeText, RunsText = section.RunsText, SuggestedText = section.SuggestedText,
                    BlockCount = section.BlockCount, HasIssues = section.HasIssues, Action = action
                }
                : section;
            Sections.Add(item);
        }
        var seenNames = new HashSet<(string File, string Section)>();
        var duplicateNames = new HashSet<(string File, string Section)>();
        foreach (var s in Sections)
        {
            var key = (s.FilePath, s.SectionName);
            if (!seenNames.Add(key)) duplicateNames.Add(key);
        }
        foreach (var s in Sections)
            s.IsDuplicateName = duplicateNames.Contains((s.FilePath, s.SectionName));
        ApplySectionFilter();
        OnPropertyChanged(nameof(HasSections));
        OnPropertyChanged(nameof(NoSections));
        OnPropertyChanged(nameof(SectionSummaryText));
    }
    private void ApplySectionFilter()
    {
        VisibleSections.Clear();
        foreach (var s in Sections)
            if (ShowAllSections || s.HasIssues || s.Action != ModFixAction.Auto)
                VisibleSections.Add(s);
        foreach (var s in VisibleSections)
            s.ActionChanged += OnSectionActionChanged;
        OnPropertyChanged(nameof(SectionSummaryText));
    }
    private void OnSectionActionChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(SectionSummaryText));
        if (sender is ModIniSection s && !ShowAllSections && s.Action != ModFixAction.Auto && !VisibleSections.Contains(s))
            VisibleSections.Add(s);
    }
    [RelayCommand]
    private void SetAllSectionsAuto()
    {
        foreach (var s in Sections) s.Action = ModFixAction.Auto;
        ApplySectionFilter();
    }
    [RelayCommand]
    private void SetAllSectionsSkip()
    {
        foreach (var s in Sections) s.Action = ModFixAction.Skip;
        ApplySectionFilter();
    }
    public void RefreshScopeOptions()
    {
        var prevSelection = SelectedScope;
        ScopeOptions.Clear();
        ScopeOptions.Add(FixScopeOption.All());
        void AddCategory(string category, string icon, string title,
            System.Collections.Generic.Dictionary<string, EntityGroup> entities)
        {
            foreach (var (entityName, group) in entities.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
            {
                if (!group.Mods.Any(m => m.Enabled)) continue;
                ScopeOptions.Add(new FixScopeOption
                {
                    Category = category,
                    Entity = entityName,
                    DisplayName = $"{icon} {entityName} ({title})"
                });
            }
        }
        AddCategory("characters", "🧑", "Nhân vật", _state.Database.Characters);
        AddCategory("weapons", "⚔️", "Vũ khí", _state.Database.Weapons);
        AddCategory("effects", "✨", "Hiệu ứng", _state.Database.Effects);
        SelectedScope = ScopeOptions.FirstOrDefault(o => o.Equals(prevSelection)) ?? ScopeOptions[0];
    }
    private void RefreshHistoryFromDatabase()
    {
        History.Clear();
        foreach (var entry in _state.Database.FixHistory)
            History.Add(new FixHistoryItemVm(entry, UndoFixAsync));
        OnPropertyChanged(nameof(HasHistory));
        OnPropertyChanged(nameof(NoHistory));
    }
    [RelayCommand]
    private async Task CheckOrFixUpdateAsync()
    {
        IsBusy = true;
        StatusText = Loc.T("Đang kiểm tra cập nhật ORFix trên GitHub...");
        try
        {
            var result = await _orFix.CheckAndUpdateAsync(_state.Database.Settings, force: true);
            _state.SaveDatabase();
            OnPropertyChanged(nameof(LastCheckText));
            StatusText = result.Message;
            _toast.Show(result.Message, isError: !result.Success);
        }
        catch (Exception ex)
        {
            StatusText = Loc.Tf("Lỗi kiểm tra cập nhật ORFix: {0}", ex.Message);
            _toast.Show(StatusText, isError: true);
        }
        finally { IsBusy = false; }
    }
    [RelayCommand]
    private async Task ScanOnlyAsync()
    {
        var settings = _state.Database.Settings;
        if (string.IsNullOrWhiteSpace(settings.ModsPath) || !Directory.Exists(settings.ModsPath))
        {
            StatusText = Loc.T("Chưa cấu hình đường dẫn Mods hợp lệ trong Cài đặt.");
            _toast.Show(StatusText, isError: true);
            return;
        }
        IsBusy = true;
        StatusText = Loc.Tf("Đang quét mod ({0})...", SelectedScope.DisplayName);
        try
        {
            var scanRoots = FixHistoryService.ResolveScopeJunctionDirs(settings.ModsPath, SelectedScope);
            if (!SelectedScope.IsAll && scanRoots.Count == 0)
            {
                StatusText = Loc.Tf("Không tìm thấy mod đang bật nào cho \"{0}\" trong thư mục Mods.", SelectedScope.DisplayName);
                _toast.Show(StatusText, isError: true);
                return;
            }
            var scan = await Task.Run(() => _scanner.ScanMods(
                settings.ModsPath, SelectedScope.IsAll ? null : scanRoots, BuildActionMap(), BuildFixOptions()));
            Issues.Clear();
            foreach (var issue in scan.Issues) Issues.Add(issue);
            LoadSections(scan);
            var customCount = Sections.Count(s => s.Action != ModFixAction.Auto);
            StatusText = scan.Issues.Count == 0
                ? Loc.Tf("Không phát hiện sai lệch trong ini.{0}", CustomText(customCount))
                : Loc.Tf("Phát hiện {0} sai lệch trong {1} file .ini (chưa sửa — bấm \"FIX ALL MODS\" để sửa).{2}", scan.Issues.Count, scan.FilesNeedingFix.Count, CustomText(customCount));
        }
        catch (Exception ex)
        {
            StatusText = Loc.Tf("Lỗi quét mod: {0}", ex.Message);
            _toast.Show(StatusText, isError: true);
        }
        finally { IsBusy = false; }
    }
    private string CustomText(int customCount) =>
        customCount > 0 ? Loc.Tf(" ({0} section đang được đặt hành động riêng)", customCount) : "";
    private void ReportApplyProblems(FixApplyResult applyResult)
    {
        if (applyResult.ChangedSinceScan.Count > 0)
        {
            _toast.Show(Loc.Tf("ℹ️ {0} file đã thay đổi sau lần quét — đã xử lý lại từ nội dung mới nhất.",
                applyResult.ChangedSinceScan.Count));
        }
        if (applyResult.Errors.Count == 0) return;
        var detail = string.Join(" | ", applyResult.Errors.Take(5));
        var text = Loc.Tf("⚠️ {0} file không sửa được: {1}", applyResult.Errors.Count, detail);
        StatusText = text;
        _toast.Show(text, isError: true);
    }
    public async Task FixAllModsAsync(Func<int, Task<bool>> confirmFixesAsync)
    {
        var settings = _state.Database.Settings;
        var scope = SelectedScope;
        IsBusy = true;
        Issues.Clear();
        try
        {
            StatusText = Loc.T("Đang kiểm tra cập nhật ORFix...");
            var orfixResult = await _orFix.CheckAndUpdateAsync(settings, force: true);
            _state.SaveDatabase();
            OnPropertyChanged(nameof(LastCheckText));
            if (!orfixResult.Success || orfixResult.Updated)
                _toast.Show(orfixResult.Message, isError: !orfixResult.Success);
            if (string.IsNullOrWhiteSpace(settings.ModsPath) || !Directory.Exists(settings.ModsPath))
            {
                StatusText = Loc.T("Chưa cấu hình đường dẫn Mods hợp lệ trong Cài đặt.");
                _toast.Show(StatusText, isError: true);
                return;
            }
            var scopeDirs = FixHistoryService.ResolveScopeJunctionDirs(settings.ModsPath, scope);
            if (!scope.IsAll && scopeDirs.Count == 0)
            {
                StatusText = Loc.Tf("Không tìm thấy mod đang bật nào cho \"{0}\" — chưa sửa gì cả.", scope.DisplayName);
                _toast.Show(StatusText, isError: true);
                return;
            }
            var historyEntry = await Task.Run(() => _history.BeginSnapshot(settings.ModsPath, scope));
            var actions = BuildActionMap();
            // Bấm FIX ALL MODS = người dùng đồng ý thêm ORFix/NNFix, kể cả mod chưa dùng.
            var fixOptions = BuildFixOptions(addMissingOrFix: true);
            var fixedFilesCount = 0;
            StatusText = Loc.Tf("Đang quét mod ({0})...", scope.DisplayName);
            var scan = await Task.Run(() => _scanner.ScanMods(settings.ModsPath, scope.IsAll ? null : scopeDirs, actions, fixOptions));
            Issues.Clear();
            foreach (var issue in scan.Issues) Issues.Add(issue);
            LoadSections(scan);
            historyEntry.IssueCount = scan.Issues.Count;
            if (scan.Issues.Count > 0)
            {
                StatusText = Loc.Tf("Phát hiện {0} sai lệch trong {1} file .ini.{2}", scan.Issues.Count, scan.FilesNeedingFix.Count, CustomText(Sections.Count(s => s.Action != ModFixAction.Auto)));
                var confirmed = await confirmFixesAsync(scan.Issues.Count);
                if (!confirmed)
                {
                    StatusText = Loc.T("Đã hủy — chưa sửa file ini nào và chưa chạy công cụ sửa lỗi.");
                    FixHistoryService.DeleteBackup(historyEntry);
                    return;
                }
                StatusText = Loc.T("Đang sửa các file .ini...");
                var applyResult = await Task.Run(() => _scanner.ApplyFixes(actions, fixOptions));
                fixedFilesCount = applyResult.FixedFiles.Count;
                FixHistoryService.RecordPostFixHashes(historyEntry, applyResult.FixedFiles);
                StatusText = Loc.Tf("Đã sửa {0} file .ini (đã tạo backup .bak). Đang chạy công cụ sửa lỗi 57ReleaseVersion...", fixedFilesCount);
                _toast.Show(Loc.Tf("🛠️ Đã sửa {0} file .ini", fixedFilesCount));
                ReportApplyProblems(applyResult);
            }
            else
            {
                StatusText = Loc.T("Không phát hiện sai lệch trong ini. Đang chạy công cụ sửa lỗi 57ReleaseVersion...");
            }
            var toolResult = await RunFixerToolInternalAsync(settings, scope.IsAll ? null : scopeDirs);
            historyEntry.ToolRan = toolResult.Success;
            historyEntry.ResultMessage = toolResult.Message;
            StatusText = toolResult.Message;
            _toast.Show(toolResult.Message, isError: !toolResult.Success);
            if (historyEntry.Targets.Count > 0)
            {
                FixHistoryService.AddAndTrim(_state.Database.FixHistory, historyEntry);
                _state.SaveDatabase();
                RefreshHistoryFromDatabase();
            }
            else
            {
                FixHistoryService.DeleteBackup(historyEntry);
                if (scan.Issues.Count > 0 || toolResult.Success)
                    _toast.Show("⚠️ Không sao lưu được mod nào trước khi sửa — sẽ không có nút Hoàn tác cho lần này.", isError: true);
            }
            RefreshScopeOptions();
            if (fixedFilesCount > 0 || toolResult.Success)
            {
                var after = await Task.Run(() => _scanner.ScanMods(
                    settings.ModsPath, scope.IsAll ? null : scopeDirs, actions, fixOptions));
                Issues.Clear();
                foreach (var issue in after.Issues) Issues.Add(issue);
                LoadSections(after);
                _shell.PressF10();
            }
        }
        catch (Exception ex)
        {
            StatusText = Loc.Tf("Lỗi FIX ALL MODS: {0}", ex.Message);
            _toast.Show(StatusText, isError: true);
        }
        finally { IsBusy = false; }
    }
    /// <summary>
    /// Fix Chuyên Sâu cho toàn bộ phạm vi đã chọn: ép sang GIMI ref + SetTextures,
    /// không chạy ORFix/NNFix và không chạy công cụ 57ReleaseVersion.
    /// </summary>
    public async Task FixAllModsDeepAsync()
    {
        var settings = _state.Database.Settings;
        var scope = SelectedScope;
        IsBusy = true;
        Issues.Clear();
        Sections.Clear();
        VisibleSections.Clear();
        try
        {
            if (string.IsNullOrWhiteSpace(settings.ModsPath) || !Directory.Exists(settings.ModsPath))
            {
                StatusText = Loc.T("Chưa cấu hình đường dẫn Mods hợp lệ trong Cài đặt.");
                _toast.Show(StatusText, isError: true);
                return;
            }
            var scopeDirs = FixHistoryService.ResolveScopeJunctionDirs(settings.ModsPath, scope);
            if (!scope.IsAll && scopeDirs.Count == 0)
            {
                StatusText = Loc.Tf("Không tìm thấy mod đang bật nào cho \"{0}\" — chưa sửa gì cả.", scope.DisplayName);
                _toast.Show(StatusText, isError: true);
                return;
            }
            StatusText = Loc.Tf("Đang quét cấu trúc GIMI ({0})...", scope.DisplayName);
            var dirs = scope.IsAll ? new[] { settings.ModsPath } : scopeDirs.ToArray();
            var plan = await Task.Run(() => _deepFix.PlanFolders(dirs));
            if (plan.Files.Count == 0)
            {
                StatusText = Loc.T("Không có file ini nào cần chuyển sang GIMI (đã đúng cấu trúc hoặc không có ps-t texture).");
                _toast.Show(StatusText);
                return;
            }
            var historyEntry = await Task.Run(() => _history.BeginSnapshot(settings.ModsPath, scope));
            historyEntry.IssueCount = plan.Files.Count;
            StatusText = Loc.Tf("Đang chuyển {0} file .ini sang GIMI SetTextures...", plan.Files.Count);
            var result = await Task.Run(() => _deepFix.Apply(plan));
            FixHistoryService.RecordPostFixHashes(historyEntry, result.FixedFiles);
            historyEntry.ResultMessage = Loc.Tf("Fix Chuyên Sâu: đã chuyển {0} file .ini sang Resource\\GIMI\\* = ref ... + SetTextures " +
                "(bỏ qua {1} file đã dùng GIMI).", result.FixedFiles.Count, result.AlreadyGimi.Count);
            if (result.Errors.Count > 0)
                historyEntry.ResultMessage += " " + Loc.Tf("Lỗi: {0}", string.Join("; ", result.Errors.Take(3)));
            StatusText = historyEntry.ResultMessage;
            _toast.Show(StatusText, isError: result.Errors.Count > 0);
            if (historyEntry.Targets.Count > 0 && result.FixedFiles.Count > 0)
            {
                FixHistoryService.AddAndTrim(_state.Database.FixHistory, historyEntry);
                _state.SaveDatabase();
                RefreshHistoryFromDatabase();
            }
            else
                FixHistoryService.DeleteBackup(historyEntry);
            RefreshScopeOptions();
            if (result.FixedFiles.Count > 0) _shell.PressF10();
        }
        catch (Exception ex)
        {
            StatusText = Loc.Tf("Lỗi Fix Chuyên Sâu: {0}", ex.Message);
            _toast.Show(StatusText, isError: true);
        }
        finally { IsBusy = false; }
    }
    public async Task RefreshAfterExternalFixAsync()
    {
        var settings = _state.Database.Settings;
        if (string.IsNullOrWhiteSpace(settings.ModsPath) || !Directory.Exists(settings.ModsPath)) return;
        var scopeDirs = FixHistoryService.ResolveScopeJunctionDirs(settings.ModsPath, SelectedScope);
        var scan = await Task.Run(() => _scanner.ScanMods(
            settings.ModsPath, SelectedScope.IsAll ? null : scopeDirs, BuildActionMap(), BuildFixOptions()));
        Issues.Clear();
        foreach (var issue in scan.Issues) Issues.Add(issue);
        LoadSections(scan);
        RefreshHistoryFromDatabase();
        StatusText = Loc.Tf("Đã cập nhật danh sách: {0} sai lệch trong {1} file .ini.", scan.Issues.Count, scan.FilesNeedingFix.Count);
    }
    private async Task UndoFixAsync(FixHistoryItemVm itemVm)
    {
        if (itemVm.IsUndone) return;
        itemVm.ChangedFiles = FixHistoryService.CollectChangedFiles(itemVm.Model);
        if (ConfirmUndoAsync != null && !await ConfirmUndoAsync(itemVm))
            return;
        IsBusy = true;
        StatusText = Loc.T("Đang hoàn tác...");
        try
        {
            var result = await Task.Run(() => _history.Restore(itemVm.Model));
            if (result.Success)
            {
                itemVm.Model.IsUndone = true;
                FixHistoryService.DeleteBackup(itemVm.Model);
                _state.SaveDatabase();
                itemVm.RefreshAfterUndo();
                await _state.RefreshFromDiskAsync();
                RefreshScopeOptions();
                StatusText = Loc.Tf("↩️ Đã hoàn tác lần sửa lúc {0} ({1}).", itemVm.TimeText, itemVm.ScopeLabel);
                if (result.Warnings.Count > 0)
                    StatusText += " " + Loc.Tf("Cảnh báo: {0}", string.Join("; ", result.Warnings));
                _toast.Show(StatusText);
            }
            else
            {
                StatusText = Loc.Tf("Hoàn tác chưa trọn vẹn: {0}", string.Join("; ", result.Errors));
                _toast.Show(StatusText, isError: true);
            }
        }
        catch (Exception ex)
        {
            StatusText = Loc.Tf("Lỗi khi hoàn tác: {0}", ex.Message);
            _toast.Show(StatusText, isError: true);
        }
        finally { IsBusy = false; }
    }
    private async Task<(bool Success, string Message)> RunFixerToolInternalAsync(
        LauncherSettings settings, System.Collections.Generic.List<string>? scopeDirs)
    {
        var baseDir = string.IsNullOrWhiteSpace(settings.DataPath) ? AppContext.BaseDirectory : settings.DataPath;
        var toolDir = Path.Combine(baseDir, "Tools", "57ReleaseVersion");
        var download = await _fixerTool.EnsureToolDownloadedAsync(toolDir);
        if (!download.Success)
            return (false, Loc.Tf("Không tải được công cụ 57ReleaseVersion: {0}", download.Error));
        if (scopeDirs == null)
        {
            var run = await Task.Run(() => _fixerTool.RunTool(download.ExePath, settings.ModsPath));
            return run.Success
                ? (true, "✅ Đã chạy xong 57ReleaseVersion trên thư mục Mods.")
                : (false, Loc.Tf("Lỗi khi chạy 57ReleaseVersion: {0}", run.Error));
        }
        var errors = new System.Collections.Generic.List<string>();
        var okCount = 0;
        foreach (var dir in scopeDirs)
        {
            var run = await Task.Run(() => _fixerTool.RunTool(download.ExePath, dir));
            if (run.Success) okCount++;
            else errors.Add($"{Path.GetFileName(dir)}: {run.Error}");
        }
        if (errors.Count == 0)
            return (true, Loc.Tf("✅ Đã chạy xong 57ReleaseVersion trên {0} mod trong phạm vi đã chọn.", okCount));
        return (okCount > 0,
            Loc.Tf("⚠️ Đã chạy 57ReleaseVersion trên {0}/{1} mod trong phạm vi — lỗi: {2}", okCount, scopeDirs.Count, string.Join("; ", errors)));
    }
}
