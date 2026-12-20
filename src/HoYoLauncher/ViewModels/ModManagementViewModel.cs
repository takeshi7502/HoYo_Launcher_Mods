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
public enum EntitySortMode
{
    Name,
    RecentlyModified,
    ModCount
}
public partial class ModManagementViewModel : ObservableObject, IKeyStatusHost
{
    private readonly AppStateService _state;
    private readonly JunctionService _junction;
    private readonly ModFileService _modFiles;
    private readonly ToastService _toast;
    private readonly ShellUtilityService _shell;
    private readonly ThumbnailService _thumbnails;
    private readonly ModIndividualFixService _individualFix;
    private readonly ModFixerToolService _fixerTool;
    private readonly EffectsDataService _effectsData;
    private readonly string _category;
    private readonly List<EntityGroupVm> _allEntities = new();
    public ObservableCollection<EntityGroupVm> Entities { get; } = new();
    [ObservableProperty]
    private EntityGroupVm? selectedEntity;

    /// <summary>
    /// Mục đang chọn đổi thì các thẻ trong danh sách vẽ lại quầng sáng.
    /// </summary>
    partial void OnSelectedEntityChanged(EntityGroupVm? value)
    {
        foreach (var entity in _allEntities)
            entity.IsSelected = ReferenceEquals(entity, value);
    }
    [ObservableProperty]
    private string statusText = "";
    [ObservableProperty]
    private bool isBusy;
    [ObservableProperty]
    private string entitySearchText = "";
    partial void OnEntitySearchTextChanged(string value) => ApplyFilterAndSort();
    [ObservableProperty]
    private EntitySortMode sortMode = EntitySortMode.Name;
    partial void OnSortModeChanged(EntitySortMode value)
    {
        ApplyFilterAndSort();
        _state.Database.Settings.EntitySortModes[_category] = value.ToString();
        _state.SaveDatabase();
    }
    public string Category => _category;
    public string CategoryTitle => _category switch
    {
        "characters" => "Nhân vật",
        "weapons" => "Vũ khí",
        "effects" => "Hiệu ứng",
        _ => _category
    };
    public bool IsEffectsCategory => string.Equals(_category, "effects", StringComparison.OrdinalIgnoreCase);
    /// <summary>Chỉ tab Nhân vật mới có nút "Thêm hàng loạt mod".</summary>
    public bool IsCharactersCategory => string.Equals(_category, "characters", StringComparison.OrdinalIgnoreCase);
    /// <summary>Tên mọi mục trong tab — dùng để dò nhân vật khi thêm hàng loạt.</summary>
    public IReadOnlyList<string> EntityNames => _allEntities.Select(e => e.Name).ToList();
    public EntityGroupVm? FindEntity(string name)
    {
        foreach (var e in _allEntities)
            if (string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase)) return e;
        return null;
    }
    public string DataPath => _state.Database.Settings.DataPath;
    [ObservableProperty]
    private bool isDownloadingEffectsData;
    [ObservableProperty]
    private string effectsDataStatusText = "";
    public string EffectsDataSummaryText
    {
        get
        {
            if (!IsEffectsCategory) return "";
            var path = _state.Database.Settings.DataPath;
            return EffectsDataService.HasData(path)
                ? Loc.Tf("Dữ liệu hiệu ứng hiện có: {0} thư mục.", EffectsDataService.CountTopLevelEntries(path))
                : "Chưa có dữ liệu hiệu ứng trong thư mục Data Mods.";
        }
    }
    public async Task<bool> DownloadEffectsDataAsync()
    {
        if (IsDownloadingEffectsData) return false;
        IsDownloadingEffectsData = true;
        EffectsDataStatusText = Loc.T("⏳ Đang chuẩn bị tải dữ liệu hiệu ứng…");
        try
        {
            var dataPath = _state.Database.Settings.DataPath;
            var progress = new Progress<EffectsDataProgress>(p => EffectsDataStatusText = p.Message);
            var result = await _effectsData.DownloadAndInstallAsync(dataPath, progress);
            EffectsDataStatusText = result.Message;
            _toast.Show(result.Message, isError: !result.Success);
            OnPropertyChanged(nameof(EffectsDataSummaryText));
            if (!result.Success) return false;
            await RefreshAsync();
            return true;
        }
        catch (Exception ex)
        {
            EffectsDataStatusText = $"⚠️ {ex.Message}";
            return false;
        }
        finally
        {
            IsDownloadingEffectsData = false;
        }
    }
    private readonly EventHandler _onDatabaseChanged;
    public ModManagementViewModel(AppStateService state, JunctionService junction, ModFileService modFiles, ToastService toast, ShellUtilityService shell, ThumbnailService thumbnails, ModIndividualFixService individualFix, ModFixerToolService fixerTool, EffectsDataService effectsData, string category)
    {
        _state = state;
        _junction = junction;
        _modFiles = modFiles;
        _toast = toast;
        _shell = shell;
        _thumbnails = thumbnails;
        _individualFix = individualFix;
        _fixerTool = fixerTool;
        _effectsData = effectsData;
        _category = category;
        if (_state.Database.Settings.EntitySortModes.TryGetValue(_category, out var savedSort) &&
            Enum.TryParse<EntitySortMode>(savedSort, out var savedMode))
        {
            sortMode = savedMode;
        }
        _onDatabaseChanged = (_, _) => RebuildFromDatabase();
        _state.DatabaseChanged += _onDatabaseChanged;
        RebuildFromDatabase();
    }
    public void Detach() => _state.DatabaseChanged -= _onDatabaseChanged;
    /// <summary>Nghe lại sự kiện đổi dữ liệu (dùng khi vào lại tab).</summary>
    public void Attach() => _state.DatabaseChanged += _onDatabaseChanged;
    /// <summary>
    /// Đọc lại dữ liệu từ database mà không tạo lại ViewModel. Hàm dựng lại danh
    /// sách CHỈ khi có thay đổi thật ⇒ danh sách đang hiển thị không bị dựng lại
    /// ⇒ chuyển tab tức thì.
    /// </summary>
    public void Refresh() => RebuildFromDatabase();
    private void RebuildFromDatabase()
    {
        var pinnedNames = _state.Database.Pinned.GetList(_category);
        var category = _state.Database.GetCategory(_category);
        for (int i = _allEntities.Count - 1; i >= 0; i--)
        {
            var vm = _allEntities[i];
            if (!category.TryGetValue(vm.Name, out var model) || !ReferenceEquals(model, vm.Model))
                _allEntities.RemoveAt(i);
        }
        var existingNames = new HashSet<string>(_allEntities.Select(e => e.Name));
        foreach (var kv in category)
        {
            if (existingNames.Contains(kv.Key)) continue;
            _allEntities.Add(new EntityGroupVm(kv.Key, kv.Value, _category, _state.Database.ModFolders)
            {
                IsPinned = pinnedNames.Contains(kv.Key)
            });
        }
        foreach (var e in _allEntities) e.IsPinned = pinnedNames.Contains(e.Name);
        ApplyFilterAndSort();
        if (SelectedEntity == null && Entities.Count > 0)
            SelectedEntity = Entities[0];
    }
    private void ApplyFilterAndSort()
    {
        var keepSelected = SelectedEntity?.Name;
        IEnumerable<EntityGroupVm> query = _allEntities;
        if (!string.IsNullOrWhiteSpace(EntitySearchText))
        {
            var keyword = EntitySearchText.Trim();
            query = query.Where(e => e.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase));
        }
        query = SortMode switch
        {
            EntitySortMode.RecentlyModified => query.OrderByDescending(e => e.LastModifiedUtc),
            EntitySortMode.ModCount => query.OrderByDescending(e => e.Mods.Count),
            _ => query.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
        };
        var ordered = query.OrderByDescending(e => e.IsPinned).ToList();
        if (!ordered.SequenceEqual(Entities))
        {
            Entities.Clear();
            foreach (var e in ordered) Entities.Add(e);
        }
        SelectedEntity = keepSelected != null ? FindByName(keepSelected) : SelectedEntity;
        // Đồng bộ cờ "đang chọn" cho mọi thẻ (danh sách vừa dựng lại thì các thẻ
        // mới chưa biết mục nào đang chọn).
        foreach (var e in _allEntities) e.IsSelected = ReferenceEquals(e, SelectedEntity);
    }
    private EntityGroupVm? FindByName(string name)
    {
        foreach (var e in _allEntities) if (e.Name == name) return e;
        return null;
    }
    [RelayCommand]
    private async Task RefreshAsync()
    {
        IsBusy = true;
        StatusText = Loc.T("Đang quét lại thư mục...");
        try
        {
            await _state.RefreshFromDiskAsync();
            StatusText = Loc.T("Đã làm mới.");
        }
        catch (Exception ex)
        {
            StatusText = Loc.Tf("Lỗi làm mới: {0}", ex.Message);
        }
        finally { IsBusy = false; }
    }
    [RelayCommand]
    private async Task ToggleModAsync(ModItemVm? modVm)
    {
        if (modVm == null) return;
        var settings = _state.Database.Settings;
        if (string.IsNullOrEmpty(settings.ModsPath))
        {
            StatusText = Loc.T("Chưa cấu hình đường dẫn Mods trong Cài đặt.");
            modVm.IsEnabled = !modVm.IsEnabled;
            return;
        }
        var wantEnable = modVm.IsEnabled;
        if (wantEnable && _category == "characters" && SelectedEntity != null)
        {
            foreach (var sibling in SelectedEntity.Mods)
            {
                if (ReferenceEquals(sibling, modVm) || !sibling.IsEnabled) continue;
                var offResult = _junction.DisableMod(settings.ModsPath, sibling.JunctionKey);
                if (offResult.Success)
                {
                    sibling.IsEnabled = false;
                }
                else
                {
                    _toast.Show(Loc.Tf("Không tắt được mod cũ \"{0}\": {1}", sibling.Name, offResult.Error), isError: true);
                }
            }
        }
        var result = wantEnable
            ? await _junction.EnableModAsync(modVm.Folder, settings.ModsPath, modVm.JunctionKey)
            : ToJunctionTuple(_junction.DisableMod(settings.ModsPath, modVm.JunctionKey));
        if (!result.Success)
        {
            StatusText = Loc.Tf("Lỗi: {0}", result.Error);
            _toast.Show(Loc.Tf("Lỗi khi {0} mod \"{1}\": {2}", (wantEnable ? "bật" : "tắt"), modVm.Name, result.Error), isError: true);
            modVm.IsEnabled = !wantEnable;
            return;
        }
        modVm.Model.Enabled = wantEnable;
        SelectedEntity?.RaiseEnabledCountChanged();
        _state.AddRecentModEntry(modVm.Name, wantEnable);
        _state.SaveDatabase();
        _state.NotifyChanged();
        _shell.PressF10();
        StatusText = wantEnable ? Loc.Tf("Đã bật: {0}", modVm.Name) : Loc.Tf("Đã tắt: {0}", modVm.Name);
        _toast.Show(wantEnable ? Loc.Tf("✅ Đã bật: {0}", modVm.Name) : Loc.Tf("Đã tắt: {0}", modVm.Name));
    }
    private static JunctionService.Result ToJunctionTuple(JunctionService.Result r) => r;
    [RelayCommand]
    private async Task DisableAllAsync()
    {
        if (SelectedEntity == null) return;
        var settings = _state.Database.Settings;
        foreach (var mod in SelectedEntity.Mods)
        {
            if (!mod.IsEnabled) continue;
            var r = _junction.DisableMod(settings.ModsPath, mod.JunctionKey);
            if (r.Success)
            {
                mod.IsEnabled = false;
                mod.Model.Enabled = false;
                _state.AddRecentModEntry(mod.Name, false);
            }
        }
        SelectedEntity.RaiseEnabledCountChanged();
        _state.SaveDatabase();
        _state.NotifyChanged();
        _shell.PressF10();
        StatusText = Loc.T("Đã tắt toàn bộ mod của mục này.");
        _toast.Show(Loc.Tf("🚫 Đã tắt toàn bộ mod của {0}", SelectedEntity.Name));
        await Task.CompletedTask;
    }
    [RelayCommand]
    private void TogglePinEntity(EntityGroupVm? entityVm)
    {
        if (entityVm == null) return;
        var pinnedNames = _state.Database.Pinned.GetList(_category);
        entityVm.IsPinned = !entityVm.IsPinned;
        if (entityVm.IsPinned) { if (!pinnedNames.Contains(entityVm.Name)) pinnedNames.Add(entityVm.Name); }
        else pinnedNames.Remove(entityVm.Name);
        ApplyFilterAndSort();
        _state.SaveDatabase();
        _toast.Show(entityVm.IsPinned ? Loc.Tf("📌 Đã ghim: {0}", entityVm.Name) : Loc.Tf("Đã bỏ ghim: {0}", entityVm.Name));
    }
    [RelayCommand]
    private void TogglePinMod(ModItemVm? modVm)
    {
        if (modVm == null || SelectedEntity == null) return;
        modVm.IsPinned = !modVm.IsPinned;
        var resorted = SelectedEntity.Mods.OrderByDescending(m => m.IsPinned).ToList();
        SelectedEntity.Mods.Clear();
        foreach (var m in resorted) SelectedEntity.Mods.Add(m);
        _state.SaveDatabase();
        _toast.Show(modVm.IsPinned ? Loc.Tf("📌 Đã ghim mod: {0}", modVm.Name) : Loc.Tf("Đã bỏ ghim: {0}", modVm.Name));
    }
    [RelayCommand]
    private void OpenModFolder(ModItemVm? modVm) => _shell.OpenFolder(modVm?.Folder);
    [RelayCommand]
    private async Task FixModAsync(ModItemVm? modVm)
    {
        if (modVm == null) return;
        IsBusy = true;
        StatusText = Loc.Tf("Đang quét lỗi ini cho mod \"{0}\"...", modVm.Name);
        try
        {
            var outcome = await _individualFix.FixModAsync(modVm.Model);
            StatusText = outcome.Message;
            _toast.Show(outcome.Message, isError: !outcome.Success);
            if (outcome.Success && outcome.HadIssues)
            {
                modVm.RaiseFixBackupChanged();
                _shell.PressF10();
            }
            if (outcome.Success)
            {
                StatusText = Loc.T("Đang chạy 57ReleaseVersion...");
                var tool = await _fixerTool.RunForFolderAsync(_state.Database.Settings.DataPath, modVm.Model.Folder);
                StatusText = outcome.Message + " " + tool.Message;
                _toast.Show(tool.Message, isError: !tool.Success);
            }
        }
        catch (Exception ex)
        {
            StatusText = Loc.Tf("Lỗi sửa mod \"{0}\": {1}", modVm.Name, ex.Message);
            _toast.Show(StatusText, isError: true);
        }
        finally { IsBusy = false; }
    }
    [RelayCommand]
    private async Task RunFixerToolAsync(ModItemVm? modVm)
    {
        if (modVm == null || string.IsNullOrWhiteSpace(modVm.Folder)) return;
        IsBusy = true;
        StatusText = Loc.Tf("Đang chạy 57ReleaseVersion cho \"{0}\"...", modVm.Name);
        try
        {
            var tool = await _fixerTool.RunForFolderAsync(_state.Database.Settings.DataPath, modVm.Folder);
            StatusText = tool.Message;
            _toast.Show(tool.Message, isError: !tool.Success);
        }
        catch (Exception ex)
        {
            StatusText = Loc.Tf("Lỗi khi chạy 57ReleaseVersion: {0}", ex.Message);
            _toast.Show(StatusText, isError: true);
        }
        finally { IsBusy = false; }
    }
    [RelayCommand]
    private async Task FixModDeepAsync(ModItemVm? modVm)
    {
        if (modVm == null) return;
        IsBusy = true;
        StatusText = Loc.Tf("Đang chuyển mod \"{0}\" sang cấu trúc GIMI...", modVm.Name);
        try
        {
            var outcome = await _individualFix.FixModDeepAsync(modVm.Model);
            StatusText = outcome.Message;
            _toast.Show(outcome.Message, isError: !outcome.Success);
            if (outcome.Success && outcome.HadIssues)
            {
                modVm.RaiseFixBackupChanged();
                _shell.PressF10();
            }
        }
        catch (Exception ex)
        {
            StatusText = Loc.Tf("Lỗi Fix Chuyên Sâu \"{0}\": {1}", modVm.Name, ex.Message);
            _toast.Show(StatusText, isError: true);
        }
        finally { IsBusy = false; }
    }
    [RelayCommand]
    private async Task RestoreModOriginalAsync(ModItemVm? modVm)
    {
        if (modVm == null) return;
        IsBusy = true;
        StatusText = Loc.Tf("Đang khôi phục định dạng gốc cho \"{0}\"...", modVm.Name);
        try
        {
            var outcome = await _individualFix.RestoreOriginalAsync(modVm.Model);
            StatusText = outcome.Message;
            _toast.Show(outcome.Message, isError: !outcome.Success);
            modVm.RaiseFixBackupChanged();
        }
        catch (Exception ex)
        {
            StatusText = Loc.Tf("Lỗi khôi phục \"{0}\": {1}", modVm.Name, ex.Message);
            _toast.Show(StatusText, isError: true);
        }
        finally { IsBusy = false; }
    }
    public List<ModFolder> ModFolders => _state.Database.ModFolders;
    public void AddModToGroup(ModItemVm? modVm, ModFolder folder)
    {
        if (modVm == null || SelectedEntity == null) return;
        var entry = new ModFolderEntry { Category = _category, Entity = SelectedEntity.Name, ModName = modVm.Name };
        var added = ModFolderService.AddEntry(_state.Database, folder, entry);
        if (!added)
        {
            _toast.Show(Loc.Tf("\"{0}\" đã có trong nhóm \"{1}\".", modVm.Name, folder.Name), isError: true);
            return;
        }
        modVm.RefreshGroupColors(_state.Database.ModFolders);
        _state.SaveDatabase();
        StatusText = Loc.Tf("Đã thêm \"{0}\" vào nhóm \"{1}\".", modVm.Name, folder.Name);
        _toast.Show(Loc.Tf("🗂️ Đã thêm \"{0}\" vào nhóm \"{1}\"", modVm.Name, folder.Name));
    }
    public async Task ChangeModIconAsync(ModItemVm? modVm, string? newIconPath)
    {
        if (modVm == null || string.IsNullOrEmpty(newIconPath)) return;
        modVm.Model.Icon = newIconPath;
        modVm.Model.Thumb = await _thumbnails.MakeThumbAsync(newIconPath, _state.Database.Settings.DataPath);
        modVm.RaiseImageChanged();
        _state.SaveDatabase();
        StatusText = Loc.Tf("Đã đổi icon: {0}", modVm.Name);
        _toast.Show(Loc.Tf("✅ Đã đổi icon: {0}", modVm.Name));
    }
    public async Task ChangeEntityIconAsync(EntityGroupVm? entityVm, string? newIconPath)
    {
        if (entityVm == null || string.IsNullOrEmpty(newIconPath)) return;
        entityVm.Model.Icon = newIconPath;
        entityVm.Model.Thumb = await _thumbnails.MakeThumbAsync(newIconPath, _state.Database.Settings.DataPath);
        entityVm.RaiseImageChanged();
        foreach (var modVm in entityVm.Mods) modVm.RaiseImageChanged();
        _state.SaveDatabase();
        StatusText = Loc.Tf("Đã đổi icon: {0}", entityVm.Name);
        _toast.Show(Loc.Tf("✅ Đã đổi icon: {0}", entityVm.Name));
    }
    public async Task DeleteModAsync(ModItemVm? modVm)
    {
        if (modVm == null || SelectedEntity == null) return;
        var settings = _state.Database.Settings;
        if (modVm.IsEnabled && !string.IsNullOrEmpty(settings.ModsPath))
        {
            var offResult = _junction.DisableMod(settings.ModsPath, modVm.JunctionKey);
            if (!offResult.Success)
            {
                StatusText = Loc.Tf("Lỗi xoá mod: không gỡ được liên kết (junction) — {0}", offResult.Error);
                _toast.Show(Loc.Tf("Không xoá được \"{0}\": không gỡ được liên kết (junction) — {1}", modVm.Name, offResult.Error), isError: true);
                return;
            }
        }
        var result = _modFiles.MoveModToTrash(modVm.Folder);
        if (!result.Success)
        {
            StatusText = Loc.Tf("Lỗi xoá mod: {0}", result.Error);
            _toast.Show(Loc.Tf("Lỗi xoá mod \"{0}\": {1}", modVm.Name, result.Error), isError: true);
            return;
        }
        _state.Database.Trash.Insert(0, new TrashEntry
        {
            Id = Guid.NewGuid().ToString("N"),
            ModName = modVm.Name,
            Category = _category,
            Entity = SelectedEntity.Name,
            OriginalFolder = modVm.Folder,
            TrashFolder = result.TrashFolder ?? "",
            Icon = ThumbnailService.DisplayPath(modVm.Model.Thumb, modVm.Model.Icon),
            DeletedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        });
        SelectedEntity.Model.Mods.Remove(modVm.Model);
        SelectedEntity.Mods.Remove(modVm);
        ModFolderService.RemoveEntriesFor(_state.Database, _category, SelectedEntity.Name, modVm.Name);
        SelectedEntity.RaiseEnabledCountChanged();
        _state.SaveDatabase();
        _state.NotifyChanged();
        _shell.PressF10();
        StatusText = Loc.Tf("Đã chuyển vào thùng rác: {0}", modVm.Name);
        _toast.Show(Loc.Tf("🗑️ Đã chuyển vào thùng rác: {0}", modVm.Name));
        await Task.CompletedTask;
    }
    public void CreateEntity(string name, string? iconPath)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        var result = _modFiles.CreateCharacter(_state.Database.Settings.DataPath, _category, name.Trim(), iconPath);
        if (!result.Success)
        {
            StatusText = Loc.Tf("Lỗi tạo mới: {0}", result.Error);
            _toast.Show(Loc.Tf("Lỗi tạo mới \"{0}\": {1}", name.Trim(), result.Error), isError: true);
            return;
        }
        _state.Database.GetCategory(_category)[name.Trim()] = new EntityGroup
        {
            Icon = result.Icon ?? "",
            Thumb = "",
            Mods = new()
        };
        _state.SaveDatabase();
        _state.NotifyChanged();
        StatusText = Loc.Tf("Đã tạo: {0}", name.Trim());
        _toast.Show(Loc.Tf("✅ Đã tạo: {0}", name.Trim()));
    }
    public async Task AddModToSelectedEntityAsync(string srcFolder)
    {
        if (SelectedEntity == null)
        {
            StatusText = Loc.T("Hãy chọn một nhân vật/mục trước khi thêm mod.");
            _toast.Show("Hãy chọn một nhân vật/mục trước khi thêm mod.", isError: true);
            return;
        }
        await AddModToEntityAsync(SelectedEntity, srcFolder);
    }

    /// <summary>
    /// Thêm một mod vào ĐÚNG một mục (dùng cho cả thêm lẻ và thêm hàng loạt).
    /// <paramref name="silent"/> = không ghi StatusText / toast từng mod, để lần
    /// thêm hàng loạt chỉ báo một lần ở cuối thay vì 50 cái toast.
    /// <paramref name="preferredName"/> = tên mod lấy từ file nén khi thêm hàng
    /// loạt; null (thêm lẻ) thì giữ cách cũ: lấy tên thư mục nguồn.
    /// </summary>
    public async Task<(bool Success, string? Error)> AddModToEntityAsync(
        EntityGroupVm entity, string srcFolder, bool silent = false, string? preferredName = null)
    {
        try
        {
            var result = _modFiles.AddMod(srcFolder, _state.Database.Settings.DataPath,
                _category, entity.Name, preferredName,
                ModFileService.CollectUsedModNames(_state.Database));
            if (!result.Success)
            {
                var error = result.Error ?? Loc.T("Không rõ lỗi.");
                if (!silent)
                {
                    StatusText = Loc.Tf("Lỗi thêm mod: {0}", error);
                    _toast.Show(Loc.Tf("Lỗi thêm mod \"{0}\": {1}", Path.GetFileName(srcFolder), error), isError: true);
                }
                return (false, error);
            }
            var icon = result.Icons is { Count: > 0 } ? result.Icons[0] : "";
            var thumb = await _thumbnails.MakeThumbAsync(icon, _state.Database.Settings.DataPath);
            var newMod = new ModItem
            {
                Id = $"{_category}_{entity.Name}_{result.Name}",
                Name = result.Name ?? Path.GetFileName(srcFolder),
                Folder = result.Folder ?? "",
                Icon = icon,
                Thumb = thumb,
                Enabled = false
            };
            entity.Model.Mods.Add(newMod);
            entity.Mods.Add(new ModItemVm(newMod, _category, entity.Name, _state.Database.ModFolders));
            _state.SaveDatabase();
            if (!silent)
            {
                StatusText = Loc.Tf("Đã thêm mod: {0}", newMod.Name);
                _toast.Show(Loc.Tf("✅ Đã thêm mod: {0}", newMod.Name));
            }
            return (true, null);
        }
        catch (Exception ex)
        {
            if (!silent)
            {
                StatusText = Loc.Tf("Lỗi thêm mod: {0}", ex.Message);
                _toast.Show(Loc.Tf("Lỗi thêm mod: {0}", ex.Message), isError: true);
            }
            return (false, ex.Message);
        }
    }

    /// <summary>Kết quả một lần "Thêm hàng loạt mod".</summary>
    public sealed record BulkImportSummary(int Added, IReadOnlyList<string> Failures);

    /// <summary>
    /// Copy hàng loạt mod vào đúng nhân vật đã được xác định trước đó (xem
    /// <see cref="BulkModImportService"/>). Mỗi cặp là (mod đã quét, tên nhân vật đích).
    /// </summary>
    public async Task<BulkImportSummary> AddModsBulkAsync(
        IReadOnlyList<(BulkModScanItem Item, string EntityName)> assignments)
    {
        var added = 0;
        var failures = new List<string>();
        IsBusy = true;
        StatusText = Loc.Tf("Đang thêm {0} mod...", assignments.Count);
        try
        {
            for (var i = 0; i < assignments.Count; i++)
            {
                var (item, entityName) = assignments[i];
                StatusText = Loc.Tf("Đang thêm {0}/{1}: {2}", i + 1, assignments.Count, item.ModName);
                var entity = FindEntity(entityName);
                if (entity is null)
                {
                    failures.Add(Loc.Tf("{0}: không có mục \"{1}\"", item.ModName, entityName));
                    continue;
                }
                if (string.IsNullOrWhiteSpace(item.SourceRoot) || !Directory.Exists(item.SourceRoot))
                {
                    failures.Add(Loc.Tf("{0}: không tìm thấy thư mục nguồn", item.ModName));
                    continue;
                }
                // Truyền tên lấy từ file nén xuống tận ModFileService: nếu chỉ đổi
                // item.ModName thì thư mục đích VẪN mang tên thư mục giải nén.
                var result = await AddModToEntityAsync(entity, item.SourceRoot,
                    silent: true, preferredName: item.ModName);
                if (result.Success) added++;
                else failures.Add(Loc.Tf("{0}: {1}", item.ModName, result.Error ?? Loc.T("lỗi không rõ")));
            }
            _state.SaveDatabase();
            _state.NotifyChanged();
            _shell.PressF10();
        }
        finally
        {
            IsBusy = false;
        }
        StatusText = failures.Count == 0
            ? Loc.Tf("✅ Đã thêm {0} mod vào đúng nhân vật.", added)
            : Loc.Tf("⚠️ Đã thêm {0} mod, {1} mod lỗi (xem chi tiết bên dưới).", added, failures.Count);
        return new BulkImportSummary(added, failures);
    }
    public async Task RenameEntityAsync(EntityGroupVm? entityVm, string newName)
    {
        if (entityVm == null) return;
        newName = newName.Trim();
        var oldName = entityVm.Name;
        if (newName.Length == 0 || newName == oldName) return;
        if (newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || newName.EndsWith(".") || newName.EndsWith(" "))
        {
            StatusText = Loc.T("Tên mới chứa ký tự không hợp lệ cho tên thư mục.");
            _toast.Show("⚠️ Tên mới chứa ký tự không hợp lệ cho tên thư mục.", isError: true);
            return;
        }
        var category = _state.Database.GetCategory(_category);
        if (category.ContainsKey(newName))
        {
            StatusText = Loc.Tf("Đã tồn tại mục tên \"{0}\".", newName);
            _toast.Show(Loc.Tf("⚠️ Đã tồn tại mục tên \"{0}\" trong {1}.", newName, CategoryTitle), isError: true);
            return;
        }
        IsBusy = true;
        StatusText = Loc.Tf("Đang đổi tên \"{0}\" → \"{1}\"...", oldName, newName);
        try
        {
            var settings = _state.Database.Settings;
            var modsPath = settings.ModsPath;
            var enabledMods = new List<ModItem>();
            if (!string.IsNullOrEmpty(modsPath))
            {
                foreach (var mod in entityVm.Model.Mods)
                {
                    if (!mod.Enabled) continue;
                    if (_junction.DisableMod(modsPath, mod.Id).Success)
                        enabledMods.Add(mod);
                    else
                        _toast.Show(Loc.Tf("Không gỡ được liên kết của mod \"{0}\" — mod này sẽ bị tắt sau khi đổi tên.", mod.Name), isError: true);
                }
            }
            var catFolder = Path.Combine(settings.DataPath, ModFileService.Capitalize(_category));
            var oldFolder = Path.Combine(catFolder, oldName);
            var newFolder = Path.Combine(catFolder, newName);
            var folderRenamed = false;
            if (Directory.Exists(oldFolder))
            {
                if (Directory.Exists(newFolder) && !string.Equals(oldFolder, newFolder, StringComparison.OrdinalIgnoreCase))
                {
                    _toast.Show(Loc.Tf("⚠️ Trên đĩa đã có thư mục \"{0}\" — chỉ đổi tên trong dữ liệu launcher, mod trên đĩa vẫn nằm ở thư mục cũ.", newName), isError: true);
                }
                else
                {
                    try
                    {
                        var tempFolder = oldFolder + "__renaming__";
                        if (string.Equals(oldFolder, newFolder, StringComparison.OrdinalIgnoreCase))
                        {
                            Directory.Move(oldFolder, tempFolder);
                            Directory.Move(tempFolder, newFolder);
                        }
                        else
                        {
                            Directory.Move(oldFolder, newFolder);
                        }
                        folderRenamed = true;
                    }
                    catch (Exception ex)
                    {
                        StatusText = Loc.Tf("Lỗi đổi tên thư mục: {0}", ex.Message);
                        _toast.Show(Loc.Tf("Lỗi đổi tên thư mục \"{0}\": {1}", oldName, ex.Message), isError: true);
                        await ReEnableModsAsync(enabledMods, modsPath);
                        return;
                    }
                }
            }
            var group = category[oldName];
            category.Remove(oldName);
            category[newName] = group;
            foreach (var mod in group.Mods)
            {
                mod.Id = $"{_category}_{newName}_{mod.Name}";
                if (folderRenamed && !string.IsNullOrEmpty(mod.Folder) &&
                    mod.Folder.StartsWith(oldFolder, StringComparison.OrdinalIgnoreCase))
                {
                    mod.Folder = newFolder + mod.Folder[oldFolder.Length..];
                }
            }
            if (folderRenamed && !string.IsNullOrEmpty(group.Icon) &&
                group.Icon.StartsWith(oldFolder, StringComparison.OrdinalIgnoreCase))
            {
                group.Icon = newFolder + group.Icon[oldFolder.Length..];
                group.Thumb = await _thumbnails.MakeThumbAsync(group.Icon, settings.DataPath);
            }
            var pinned = _state.Database.Pinned.GetList(_category);
            var pinnedIndex = pinned.IndexOf(oldName);
            if (pinnedIndex >= 0) pinned[pinnedIndex] = newName;
            foreach (var folder in _state.Database.ModFolders)
                foreach (var entry in folder.Mods)
                    if (entry.Category == _category && entry.Entity == oldName)
                        entry.Entity = newName;
            foreach (var trash in _state.Database.Trash)
            {
                if (trash.Category != _category || trash.Entity != oldName) continue;
                trash.Entity = newName;
                if (folderRenamed && !string.IsNullOrEmpty(trash.OriginalFolder) &&
                    trash.OriginalFolder.StartsWith(oldFolder, StringComparison.OrdinalIgnoreCase))
                {
                    trash.OriginalFolder = newFolder + trash.OriginalFolder[oldFolder.Length..];
                }
            }
            _state.SaveDatabase();
            await ReEnableModsAsync(enabledMods, modsPath);
            _state.NotifyChanged();
            foreach (var e in Entities)
            {
                if (e.Name == newName) { SelectedEntity = e; break; }
            }
            _shell.PressF10();
            StatusText = Loc.Tf("Đã đổi tên: {0} → {1}", oldName, newName);
            _toast.Show(Loc.Tf("✅ Đã đổi tên: {0} → {1}", oldName, newName));
        }
        finally { IsBusy = false; }
    }
    private async Task ReEnableModsAsync(List<ModItem> mods, string? modsPath)
    {
        if (mods.Count == 0 || string.IsNullOrEmpty(modsPath)) return;
        foreach (var mod in mods)
        {
            var r = await _junction.EnableModAsync(mod.Folder, modsPath, mod.Id);
            if (r.Success)
            {
                mod.Enabled = true;
            }
            else
            {
                _toast.Show(Loc.Tf("Không bật lại được mod \"{0}\" sau khi đổi tên: {1}", mod.Name, r.Error), isError: true);
            }
        }
    }
    public async Task DeleteEntityAsync(EntityGroupVm? entityVm)
    {
        if (entityVm == null) return;
        IsBusy = true;
        StatusText = Loc.Tf("Đang xoá \"{0}\"...", entityVm.Name);
        try
        {
            var settings = _state.Database.Settings;
            var modsPath = settings.ModsPath;
            var failed = new List<string>();
            foreach (var modVm in entityVm.Mods.ToList())
            {
                var model = modVm.Model;
                if (model.Enabled && !string.IsNullOrEmpty(modsPath))
                {
                    var offResult = _junction.DisableMod(modsPath, model.Id);
                    if (!offResult.Success)
                    {
                        failed.Add(model.Name);
                        continue;
                    }
                    model.Enabled = false;
                }
                var result = _modFiles.MoveModToTrash(modVm.Folder);
                if (!result.Success)
                {
                    failed.Add(model.Name);
                    continue;
                }
                _state.Database.Trash.Insert(0, new TrashEntry
                {
                    Id = Guid.NewGuid().ToString("N"),
                    ModName = model.Name,
                    Category = _category,
                    Entity = entityVm.Name,
                    OriginalFolder = modVm.Folder,
                    TrashFolder = result.TrashFolder ?? "",
                    Icon = ThumbnailService.DisplayPath(model.Thumb, model.Icon),
                    DeletedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
                });
                entityVm.Model.Mods.Remove(model);
                entityVm.Mods.Remove(modVm);
                ModFolderService.RemoveEntriesFor(_state.Database, _category, entityVm.Name, model.Name);
            }
            try
            {
                var entityFolder = Path.Combine(settings.DataPath, ModFileService.Capitalize(_category), entityVm.Name);
                if (Directory.Exists(entityFolder)) Directory.Delete(entityFolder, recursive: true);
            }
            catch { }
            _state.Database.GetCategory(_category).Remove(entityVm.Name);
            _state.Database.Pinned.GetList(_category).Remove(entityVm.Name);
            _state.SaveDatabase();
            _state.NotifyChanged();
            _shell.PressF10();
            if (failed.Count == 0)
            {
                StatusText = Loc.Tf("Đã xoá: {0} (toàn bộ mod đã chuyển vào thùng rác).", entityVm.Name);
                _toast.Show(Loc.Tf("🗑️ Đã xoá: {0}", entityVm.Name));
            }
            else
            {
                StatusText = Loc.Tf("Đã xoá \"{0}\" nhưng {1} mod không xoá được: {2}", entityVm.Name, failed.Count, string.Join(", ", failed));
                _toast.Show(Loc.Tf("⚠️ Đã xoá \"{0}\" nhưng một số mod không chuyển được vào thùng rác: {1}", entityVm.Name, string.Join(", ", failed)), isError: true);
            }
        }
        finally { IsBusy = false; }
    }
}
