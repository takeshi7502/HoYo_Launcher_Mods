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
public partial class UnsortedViewModel : ObservableObject, IKeyStatusHost
{
    private readonly AppStateService _state;
    private readonly JunctionService _junction;
    private readonly ModFileService _modFiles;
    private readonly ToastService _toast;
    private readonly ShellUtilityService _shell;
    private readonly ThumbnailService _thumbnails;
    private readonly ModIndividualFixService _individualFix;
    private readonly ModFixerToolService _fixerTool;
    public ObservableCollection<ModItemVm> Mods { get; } = new();
    [ObservableProperty]
    private string statusText = "";
    [ObservableProperty]
    private bool isBusy;
    public int EnabledCount => Mods.Count(m => m.IsEnabled);
    public bool HasEnabledMods => EnabledCount > 0;
    private void RaiseEnabledCountChanged()
    {
        OnPropertyChanged(nameof(EnabledCount));
        OnPropertyChanged(nameof(HasEnabledMods));
    }
    private readonly EventHandler _onDatabaseChanged;
    public UnsortedViewModel(AppStateService state, JunctionService junction, ModFileService modFiles, ToastService toast, ShellUtilityService shell, ThumbnailService thumbnails, ModIndividualFixService individualFix, ModFixerToolService fixerTool)
    {
        _state = state;
        _junction = junction;
        _modFiles = modFiles;
        _toast = toast;
        _shell = shell;
        _thumbnails = thumbnails;
        _individualFix = individualFix;
        _fixerTool = fixerTool;
        _onDatabaseChanged = (_, _) => RebuildFromDatabase();
        _state.DatabaseChanged += _onDatabaseChanged;
        RebuildFromDatabase();
    }
    public void Detach() => _state.DatabaseChanged -= _onDatabaseChanged;
    /// <summary>Nghe lại sự kiện đổi dữ liệu (dùng khi vào lại tab).</summary>
    public void Attach() => _state.DatabaseChanged += _onDatabaseChanged;
    /// <summary>Đọc lại danh sách mod, không tạo lại ViewModel.</summary>
    public void Refresh() => RebuildFromDatabase();
    private void RebuildFromDatabase()
    {
        var source = _state.Database.Unsorted.OrderByDescending(m => m.Pinned).ToList();
        var unchanged = Mods.Count == source.Count;
        if (unchanged)
        {
            for (var i = 0; i < source.Count; i++)
            {
                if (!ReferenceEquals(Mods[i].Model, source[i])) { unchanged = false; break; }
            }
        }
        if (unchanged)
        {
            RaiseEnabledCountChanged();
            return;
        }
        Mods.Clear();
        foreach (var m in source)
            Mods.Add(new ModItemVm(m, "unsorted", "", _state.Database.ModFolders));
        RaiseEnabledCountChanged();
    }
    [RelayCommand]
    private async Task ToggleModAsync(ModItemVm? modVm)
    {
        if (modVm == null) return;
        var settings = _state.Database.Settings;
        if (string.IsNullOrEmpty(settings.ModsPath))
        {
            StatusText = Loc.T("Chưa cấu hình đường dẫn Mods trong Cài đặt.");
            _toast.Show(StatusText, isError: true);
            modVm.IsEnabled = !modVm.IsEnabled;
            return;
        }
        var wantEnable = modVm.IsEnabled;
        var result = wantEnable
            ? await _junction.EnableModAsync(modVm.Folder, settings.ModsPath, modVm.JunctionKey)
            : _junction.DisableMod(settings.ModsPath, modVm.JunctionKey);
        if (!result.Success)
        {
            StatusText = Loc.Tf("Lỗi: {0}", result.Error);
            _toast.Show(Loc.Tf("Lỗi khi {0} mod \"{1}\": {2}", (wantEnable ? "bật" : "tắt"), modVm.Name, result.Error), isError: true);
            modVm.IsEnabled = !wantEnable;
            return;
        }
        modVm.Model.Enabled = wantEnable;
        RaiseEnabledCountChanged();
        _state.AddRecentModEntry(modVm.Name, wantEnable);
        _state.SaveDatabase();
        _state.NotifyChanged();
        _shell.PressF10();
        StatusText = wantEnable ? Loc.Tf("Đã bật: {0}", modVm.Name) : Loc.Tf("Đã tắt: {0}", modVm.Name);
        _toast.Show(wantEnable ? Loc.Tf("✅ Đã bật: {0}", modVm.Name) : Loc.Tf("Đã tắt: {0}", modVm.Name));
    }
    [RelayCommand]
    private async Task DisableAllAsync()
    {
        var settings = _state.Database.Settings;
        foreach (var mod in Mods)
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
        RaiseEnabledCountChanged();
        _state.SaveDatabase();
        _state.NotifyChanged();
        _shell.PressF10();
        StatusText = Loc.T("Đã tắt toàn bộ mod chưa phân loại.");
        _toast.Show("🚫 Đã tắt toàn bộ mod chưa phân loại");
        await Task.CompletedTask;
    }
    [RelayCommand]
    private void TogglePinMod(ModItemVm? modVm)
    {
        if (modVm == null) return;
        modVm.IsPinned = !modVm.IsPinned;
        var resorted = Mods.OrderByDescending(m => m.IsPinned).ToList();
        Mods.Clear();
        foreach (var m in resorted) Mods.Add(m);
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
        if (modVm == null) return;
        var entry = new ModFolderEntry { Category = "unsorted", Entity = "", ModName = modVm.Name };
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
    public async Task DeleteModAsync(ModItemVm? modVm)
    {
        if (modVm == null) return;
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
            Category = "unsorted",
            Entity = "",
            OriginalFolder = modVm.Folder,
            TrashFolder = result.TrashFolder ?? "",
            Icon = ThumbnailService.DisplayPath(modVm.Model.Thumb, modVm.Model.Icon),
            DeletedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        });
        _state.Database.Unsorted.Remove(modVm.Model);
        Mods.Remove(modVm);
        ModFolderService.RemoveEntriesFor(_state.Database, "unsorted", "", modVm.Name);
        RaiseEnabledCountChanged();
        _state.SaveDatabase();
        _state.NotifyChanged();
        _shell.PressF10();
        StatusText = Loc.Tf("Đã chuyển vào thùng rác: {0}", modVm.Name);
        _toast.Show(Loc.Tf("🗑️ Đã chuyển vào thùng rác: {0}", modVm.Name));
        await Task.CompletedTask;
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
            _toast.Show(StatusText, isError: true);
        }
        finally { IsBusy = false; }
    }
    public async Task AddModAsync(string srcFolder)
    {
        try
        {
            var result = _modFiles.AddMod(srcFolder, _state.Database.Settings.DataPath, "unsorted",
                charName: null, usedNames: ModFileService.CollectUsedModNames(_state.Database));
            if (!result.Success)
            {
                StatusText = Loc.Tf("Lỗi thêm mod: {0}", result.Error);
                _toast.Show(StatusText, isError: true);
                return;
            }
            var icon = result.Icons is { Count: > 0 } ? result.Icons[0] : "";
            var thumb = await _thumbnails.MakeThumbAsync(icon, _state.Database.Settings.DataPath);
            var newMod = new ModItem
            {
                Id = $"unsorted_{result.Name}",
                Name = result.Name ?? Path.GetFileName(srcFolder),
                Folder = result.Folder ?? "",
                Icon = icon,
                Thumb = thumb,
                Enabled = false
            };
            _state.Database.Unsorted.Add(newMod);
            Mods.Add(new ModItemVm(newMod, "unsorted", "", _state.Database.ModFolders));
            _state.SaveDatabase();
            StatusText = Loc.Tf("Đã thêm mod: {0}", newMod.Name);
            _toast.Show(Loc.Tf("✅ Đã thêm mod: {0}", newMod.Name));
        }
        catch (Exception ex)
        {
            StatusText = Loc.Tf("Lỗi thêm mod: {0}", ex.Message);
            _toast.Show(StatusText, isError: true);
        }
    }
}
