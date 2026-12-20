using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml.Media;
using HoYoLauncherModsWinUI.Models;
using HoYoLauncherModsWinUI.Services;
namespace HoYoLauncherModsWinUI.ViewModels;
public partial class ModFoldersViewModel : ObservableObject
{
    public static readonly string[] ColorPalette =
    {
        "#5B8DEF", "#8B7CF6", "#6366F1", "#B85BEF", "#EC7CB0", "#F472B6", "#EF5BAA", "#F87171",
        "#EF5B5B", "#FB923C", "#EF8D5B", "#FBBF24", "#EFD65B", "#A3E635", "#5BEF8D", "#4ADE80",
        "#2DD4BF", "#5BD6EF", "#22D3EE", "#38BDF8", "#94A3B8", "#E5E7EB", "#1F2937", "#78716C"
    };
    private readonly AppStateService _state;
    private readonly ModFolderService _folders;
    private readonly ToastService _toast;
    public ObservableCollection<ModFolderVm> Groups { get; } = new();
    [ObservableProperty]
    private ModFolderVm? selectedGroup;
    [ObservableProperty]
    private string statusText = "";
    [ObservableProperty]
    private bool isBusy;
    public bool HasSelectedGroup => SelectedGroup != null;
    public bool NoSelectedGroup => SelectedGroup == null;
    public bool NotBusy => !IsBusy;
    private readonly EventHandler _onDatabaseChanged;
    public ModFoldersViewModel(AppStateService state, ModFolderService folders, ToastService toast)
    {
        _state = state;
        _folders = folders;
        _toast = toast;
        _onDatabaseChanged = (_, _) => RebuildFromDatabase();
        _state.DatabaseChanged += _onDatabaseChanged;
        RebuildFromDatabase();
    }
    public void Detach() => _state.DatabaseChanged -= _onDatabaseChanged;
    /// <summary>Nghe lại sự kiện đổi dữ liệu (dùng khi vào lại tab).</summary>
    public void Attach() => _state.DatabaseChanged += _onDatabaseChanged;
    /// <summary>Đọc lại danh sách nhóm, không tạo lại ViewModel.</summary>
    public void Refresh() => RebuildFromDatabase();
    partial void OnSelectedGroupChanged(ModFolderVm? value)
    {
        OnPropertyChanged(nameof(HasSelectedGroup));
        OnPropertyChanged(nameof(NoSelectedGroup));
    }
    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(NotBusy));
    private void RebuildFromDatabase()
    {
        var keepId = SelectedGroup?.Model.Id;
        var source = _state.Database.ModFolders.ToList();
        var unchanged = Groups.Count == source.Count;
        if (unchanged)
        {
            for (var i = 0; i < source.Count; i++)
            {
                if (!ReferenceEquals(Groups[i].Model, source[i])) { unchanged = false; break; }
            }
        }
        if (!unchanged)
        {
            Groups.Clear();
            foreach (var g in source)
                Groups.Add(new ModFolderVm(g, _state.Database));
        }
        SelectedGroup = keepId != null ? Groups.FirstOrDefault(g => g.Model.Id == keepId) : Groups.FirstOrDefault();
    }
    public void CreateGroup(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        var color = ColorPalette[Groups.Count % ColorPalette.Length];
        var model = new ModFolder { Name = name.Trim(), Color = color };
        _state.Database.ModFolders.Add(model);
        var vm = new ModFolderVm(model, _state.Database);
        Groups.Add(vm);
        SelectedGroup = vm;
        _state.SaveDatabase();
        StatusText = Loc.Tf("Đã tạo thư mục mod: {0}", model.Name);
        _toast.Show(Loc.Tf("✅ Đã tạo thư mục mod: {0}", model.Name));
    }
    public void SetGroupColor(string hex)
    {
        if (SelectedGroup == null || string.IsNullOrWhiteSpace(hex)) return;
        SelectedGroup.SetColor(hex);
        _state.SaveDatabase();
    }
    public void RenameGroup(string newName)
    {
        if (SelectedGroup == null || string.IsNullOrWhiteSpace(newName)) return;
        SelectedGroup.Rename(newName.Trim());
        _state.SaveDatabase();
        StatusText = Loc.Tf("Đã đổi tên thành: {0}", SelectedGroup.Name);
        _toast.Show(Loc.Tf("✅ Đã đổi tên thư mục mod thành: {0}", SelectedGroup.Name));
    }
    public void MergeEnabledModsIntoOneFolder(string name)
    {
        var db = _state.Database;
        var entries = new List<ModFolderEntry>();
        void Collect(Dictionary<string, EntityGroup> category, string categoryKey)
        {
            foreach (var (entityName, group) in category)
                foreach (var mod in group.Mods.Where(m => m.Enabled))
                    entries.Add(new ModFolderEntry
                    { Category = categoryKey, Entity = entityName, ModName = mod.Name });
        }
        Collect(db.Characters, "characters");
        Collect(db.Weapons, "weapons");
        Collect(db.Effects, "effects");
        foreach (var mod in db.Unsorted.Where(m => m.Enabled))
            entries.Add(new ModFolderEntry { Category = "unsorted", Entity = "", ModName = mod.Name });
        if (entries.Count == 0)
        {
            StatusText = Loc.T("Không có mod nào đang bật — bật ít nhất 1 mod rồi mới gộp được.");
            _toast.Show("📥 Không có mod nào đang bật trong toàn bộ launcher.", isError: true);
            return;
        }
        name = name.Trim();
        if (string.IsNullOrWhiteSpace(name)) name = "Tất cả mod đang bật";
        var model = new ModFolder { Name = name, Color = ColorPalette[Groups.Count % ColorPalette.Length] };
        foreach (var e in entries)
            if (!model.Mods.Any(x => x.Category == e.Category && x.Entity == e.Entity && x.ModName == e.ModName))
                model.Mods.Add(e);
        db.ModFolders.Add(model);
        var vm = new ModFolderVm(model, db);
        Groups.Add(vm);
        SelectedGroup = vm;
        _state.SaveDatabase();
        StatusText = Loc.Tf("Đã gộp {0} mod đang bật vào thư mục \"{1}\".", model.Mods.Count, model.Name);
        _toast.Show(Loc.Tf("✅ Đã gộp {0} mod đang bật vào thư mục \"{1}\"", model.Mods.Count, model.Name));
    }
    [RelayCommand]
    private void DeleteGroup()
    {
        if (SelectedGroup == null) return;
        var name = SelectedGroup.Model.Name;
        _state.Database.ModFolders.Remove(SelectedGroup.Model);
        Groups.Remove(SelectedGroup);
        SelectedGroup = Groups.FirstOrDefault();
        _state.SaveDatabase();
        StatusText = Loc.Tf("Đã xoá: {0}", name);
        _toast.Show(Loc.Tf("🗑️ Đã xoá thư mục mod: {0}", name));
    }
    public void AddEntryToSelectedGroup(ModFolderEntry entry)
    {
        if (SelectedGroup == null) return;
        var already = SelectedGroup.Model.Mods.Any(m =>
            m.Category == entry.Category && m.Entity == entry.Entity && m.ModName == entry.ModName);
        if (already) return;
        SelectedGroup.Model.Mods.Add(entry);
        SelectedGroup.RebuildMods();
        _state.SaveDatabase();
    }
    [RelayCommand]
    public void RemoveEntry(ModFolderEntryVm? entryVm)
    {
        if (SelectedGroup == null || entryVm == null) return;
        SelectedGroup.Model.Mods.Remove(entryVm.Model);
        SelectedGroup.RebuildMods();
        _state.SaveDatabase();
    }
    [RelayCommand]
    private async Task EnableGroupAsync()
    {
        if (SelectedGroup == null) return;
        if (string.IsNullOrEmpty(_state.Database.Settings.ModsPath))
        {
            StatusText = Loc.T("Chưa cấu hình đường dẫn Mods trong Cài đặt.");
            _toast.Show(StatusText, isError: true);
            return;
        }
        IsBusy = true;
        try
        {
            var result = await _folders.EnableGroupAsync(_state.Database, SelectedGroup.Model);
            SelectedGroup.RebuildMods();
            foreach (var entry in SelectedGroup.Model.Mods)
            {
                var mod = ModFolderService.Resolve(_state.Database, entry);
                if (mod is { Enabled: true }) _state.AddRecentModEntry(mod.Name, true);
            }
            _state.SaveDatabase();
            _state.NotifyChanged();
            StatusText = result.Errors.Count == 0
                ? Loc.Tf("Đã bật {0} mod trong \"{1}\".", result.SucceededCount, SelectedGroup.Model.Name)
                : Loc.Tf("Bật {0} mod, lỗi {1}: {2}", result.SucceededCount, result.Errors.Count, string.Join("; ", result.Errors));
            _toast.Show(result.Errors.Count == 0
                ? Loc.Tf("✅ Đã bật cả nhóm: {0}", SelectedGroup.Model.Name)
                : Loc.Tf("Bật nhóm \"{0}\" có {1} lỗi", SelectedGroup.Model.Name, result.Errors.Count), isError: result.Errors.Count > 0);
        }
        finally { IsBusy = false; }
    }
    [RelayCommand]
    private void DisableGroup()
    {
        if (SelectedGroup == null) return;
        if (string.IsNullOrEmpty(_state.Database.Settings.ModsPath))
        {
            StatusText = Loc.T("Chưa cấu hình đường dẫn Mods trong Cài đặt.");
            _toast.Show(StatusText, isError: true);
            return;
        }
        var result = _folders.DisableGroup(_state.Database, SelectedGroup.Model);
        SelectedGroup.RebuildMods();
        foreach (var entry in SelectedGroup.Model.Mods)
        {
            var mod = ModFolderService.Resolve(_state.Database, entry);
            if (mod is { Enabled: false }) _state.AddRecentModEntry(mod.Name, false);
        }
        _state.SaveDatabase();
        _state.NotifyChanged();
        StatusText = result.Errors.Count == 0
            ? Loc.Tf("Đã tắt {0} mod trong \"{1}\".", result.SucceededCount, SelectedGroup.Model.Name)
            : Loc.Tf("Tắt {0} mod, lỗi {1}: {2}", result.SucceededCount, result.Errors.Count, string.Join("; ", result.Errors));
        _toast.Show(result.Errors.Count == 0
            ? Loc.Tf("Đã tắt cả nhóm: {0}", SelectedGroup.Model.Name)
            : Loc.Tf("Tắt nhóm \"{0}\" có {1} lỗi", SelectedGroup.Model.Name, result.Errors.Count), isError: result.Errors.Count > 0);
    }
}
public partial class ModFolderVm : ObservableObject
{
    public ModFolder Model { get; }
    private readonly LauncherDatabase _db;
    public ObservableCollection<ModFolderEntryVm> Entries { get; } = new();
    public string Name => Model.Name;
    public SolidColorBrush ColorBrush => new(ParseColor(Model.Color));
    public ModFolderVm(ModFolder model, LauncherDatabase db)
    {
        Model = model;
        _db = db;
        RebuildMods();
    }
    public void SetColor(string hex)
    {
        Model.Color = hex;
        OnPropertyChanged(nameof(ColorBrush));
    }
    public void Rename(string newName)
    {
        Model.Name = newName;
        OnPropertyChanged(nameof(Name));
    }
    public static Windows.UI.Color ParseColor(string hex) => ColorHexUtil.Parse(hex);
    public void RebuildMods()
    {
        Entries.Clear();
        foreach (var e in Model.Mods) Entries.Add(new ModFolderEntryVm(e, _db));
        OnPropertyChanged(nameof(EnabledCount));
        OnPropertyChanged(nameof(TotalCount));
        OnPropertyChanged(nameof(StatusSummary));
    }
    public int TotalCount => Entries.Count;
    public int EnabledCount => Entries.Count(e => e.IsEnabled);
    public string StatusSummary => TotalCount == 0 ? "Chưa có mod nào" : Loc.Tf("{0}/{1} mod đang bật", EnabledCount, TotalCount);
}
public class ModFolderEntryVm
{
    public ModFolderEntry Model { get; }
    private readonly ModItem? _mod;
    public ModFolderEntryVm(ModFolderEntry model, LauncherDatabase db)
    {
        Model = model;
        _mod = ModFolderService.Resolve(db, model);
    }
    public string ModName => Model.ModName;
    public string EntityLabel => string.IsNullOrEmpty(Model.Entity) ? Loc.T("Chưa phân loại") : Model.Entity;
    public string CategoryLabel => Model.Category switch
    {
        "characters" => "Nhân vật",
        "weapons" => "Vũ khí",
        "effects" => "Hiệu ứng",
        _ => "Chưa phân loại"
    };
    public bool IsEnabled => _mod?.Enabled ?? false;
    public bool IsMissing => _mod == null;
    public string StatusText => IsMissing ? Loc.T("⚠️ Không tìm thấy") : (IsEnabled ? Loc.T("● Đang bật") : Loc.T("Đã tắt"));
}
