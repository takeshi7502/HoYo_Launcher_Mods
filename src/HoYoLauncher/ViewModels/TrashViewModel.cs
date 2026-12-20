using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using HoYoLauncherModsWinUI.Models;
using HoYoLauncherModsWinUI.Services;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
namespace HoYoLauncherModsWinUI.ViewModels;
public partial class TrashItemVm : ObservableObject
{
    public TrashEntry Model { get; }
    public TrashItemVm(TrashEntry model) => Model = model;
    public string ModName => Model.ModName;
    private ImageSource? _displayImage;
    private bool _displayImageResolved;
    private ImageSource? BuildDisplayImage()
    {
        if (string.IsNullOrEmpty(Model.Icon) || !File.Exists(Model.Icon)) return null;
        try
        {
            return new BitmapImage
            {
                DecodePixelType = DecodePixelType.Logical,
                DecodePixelWidth = 400,
                UriSource = new Uri(Model.Icon, UriKind.Absolute)
            };
        }
        catch { return null; }
    }
    public ImageSource? DisplayImage
    {
        get
        {
            if (!_displayImageResolved)
            {
                _displayImage = BuildDisplayImage();
                _displayImageResolved = true;
            }
            return _displayImage;
        }
    }
    public bool HasImage => DisplayImage is not null;
    public bool NoImage => !HasImage;
    public string CategoryTitle => Model.Category switch
    {
        "characters" => "Nhân vật",
        "weapons" => "Vũ khí",
        "effects" => "Hiệu ứng",
        "unsorted" => "Chưa phân loại",
        "macro" => "Macro",
        "macropro" => "Macro Pro",
        _ => Model.Category
    };
    public string SubtitleText => string.IsNullOrEmpty(Model.Entity) ? CategoryTitle : $"{CategoryTitle} • {Model.Entity}";
    public string DeletedAtText
    {
        get
        {
            try { return DateTimeOffset.FromUnixTimeSeconds(Model.DeletedAt).ToLocalTime().ToString("dd/MM/yyyy HH:mm"); }
            catch { return ""; }
        }
    }
}
public partial class TrashViewModel : ObservableObject
{
    private readonly AppStateService _state;
    private readonly ModFileService _modFiles;
    private readonly ToastService _toast;
    public ObservableCollection<TrashItemVm> Items { get; } = new();
    [ObservableProperty] private string statusText = "";
    [ObservableProperty] private string totalSizeText = "";
    public bool HasTotalSize => TotalSizeText.Length > 0;
    partial void OnTotalSizeTextChanged(string value) => OnPropertyChanged(nameof(HasTotalSize));
    public bool HasItems => Items.Count > 0;
    public bool NoItems => !HasItems;
    private int _totalSizeVersion;
    private readonly EventHandler _onDatabaseChanged;
    public TrashViewModel(AppStateService state, ModFileService modFiles, ToastService toast)
    {
        _state = state;
        _modFiles = modFiles;
        _toast = toast;
        _onDatabaseChanged = (_, _) => RebuildFromDatabase();
        _state.DatabaseChanged += _onDatabaseChanged;
        RebuildFromDatabase();
    }
    public void Detach() => _state.DatabaseChanged -= _onDatabaseChanged;
    /// <summary>Nghe lại sự kiện đổi dữ liệu (dùng khi vào lại tab).</summary>
    public void Attach() => _state.DatabaseChanged += _onDatabaseChanged;
    /// <summary>Đọc lại danh sách thùng rác, không tạo lại ViewModel.</summary>
    public void Refresh() => RebuildFromDatabase();
    private void RebuildFromDatabase()
    {
        var source = _state.Database.Trash.ToList();
        var unchanged = Items.Count == source.Count;
        if (unchanged)
        {
            for (var i = 0; i < source.Count; i++)
            {
                if (!ReferenceEquals(Items[i].Model, source[i])) { unchanged = false; break; }
            }
        }
        if (!unchanged)
        {
            Items.Clear();
            foreach (var entry in source)
                Items.Add(new TrashItemVm(entry));
        }
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(NoItems));
        _ = RefreshTotalSizeAsync();
    }
    private async Task RefreshTotalSizeAsync()
    {
        var version = ++_totalSizeVersion;
        var trashRoot = ModFileService.GetTrashRoot();
        var targets = new List<string>();
        try
        {
            if (Directory.Exists(trashRoot)) targets.Add(trashRoot);
        }
        catch {   }
        if (targets.Count == 0)
            foreach (var folder in _state.Database.Trash.Select(t => t.TrashFolder)
                         .Where(f => !string.IsNullOrWhiteSpace(f)).Distinct(StringComparer.OrdinalIgnoreCase))
                if (Directory.Exists(folder)) targets.Add(folder);
        if (targets.Count == 0)
        {
            if (version == _totalSizeVersion) TotalSizeText = "";
            return;
        }
        var bytes = await Task.Run(() =>
        {
            long total = 0;
            foreach (var root in targets) total += DirSize(root);
            return total;
        });
        if (version != _totalSizeVersion) return;
        TotalSizeText = bytes <= 0
            ? ""
            : Loc.Tf("Tổng dung lượng thùng rác đang chiếm dụng: {0}", FormatSize(bytes));
    }
    private static long DirSize(string path)
    {
        long total = 0;
        try
        {
            foreach (var file in Directory.EnumerateFiles(path))
                try { total += new FileInfo(file).Length; } catch { }
            foreach (var dir in Directory.EnumerateDirectories(path))
                total += DirSize(dir);
        }
        catch {   }
        return total;
    }
    public static string FormatSize(long bytes)
    {
        if (bytes >= 1024L * 1024 * 1024) return $"{bytes / 1024.0 / 1024.0 / 1024.0:0.##} GB";
        if (bytes >= 1024L * 1024) return $"{bytes / 1024.0 / 1024.0:0.##} MB";
        if (bytes >= 1024) return $"{bytes / 1024.0:0.##} KB";
        return $"{bytes} B";
    }
    public async Task RestoreAsync(TrashItemVm? itemVm)
    {
        if (itemVm == null) return;
        var result = _modFiles.RestoreFromTrash(itemVm.Model.TrashFolder, itemVm.Model.OriginalFolder);
        if (!result.Success)
        {
            StatusText = Loc.Tf("Lỗi khôi phục: {0}", result.Error);
            _toast.Show(Loc.Tf("Lỗi khôi phục \"{0}\": {1}", itemVm.ModName, result.Error), isError: true);
            return;
        }
        _state.Database.Trash.Remove(itemVm.Model);
        Items.Remove(itemVm);
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(NoItems));
        _ = RefreshTotalSizeAsync();
        if (itemVm.Model.Category == "macro")
        {
            var restored = !string.IsNullOrEmpty(result.RestoredFolder)
                ? MacroFileService.LoadMacroFile(result.RestoredFolder)
                : null;
            if (restored != null && !_state.Database.Macros.Any(m => m.Id == restored.Id))
                _state.Database.Macros.Add(restored);
            _state.SaveDatabase();
            _state.NotifyChanged();
        }
        else if (itemVm.Model.Category == "macropro")
        {
            var restoredPro = !string.IsNullOrEmpty(result.RestoredFolder)
                ? MacroFileService.LoadMacroProFile(result.RestoredFolder)
                : null;
            if (restoredPro != null && !_state.Database.MacroPros.Any(m => m.Id == restoredPro.Id))
                _state.Database.MacroPros.Add(restoredPro);
            _state.SaveDatabase();
            _state.NotifyChanged();
        }
        else
        {
            _state.SaveDatabase();
            await _state.RefreshFromDiskAsync();
        }
        StatusText = Loc.Tf("Đã khôi phục: {0}", itemVm.ModName);
        _toast.Show(Loc.Tf("↩️ Đã khôi phục: {0}", itemVm.ModName));
    }
    public void DeleteForever(TrashItemVm? itemVm)
    {
        if (itemVm == null) return;
        var result = _modFiles.DeletePermanently(itemVm.Model.TrashFolder);
        if (!result.Success)
        {
            StatusText = Loc.Tf("Lỗi xoá vĩnh viễn: {0}", result.Error);
            _toast.Show(Loc.Tf("Lỗi xoá vĩnh viễn \"{0}\": {1}", itemVm.ModName, result.Error), isError: true);
            return;
        }
        _state.Database.Trash.Remove(itemVm.Model);
        Items.Remove(itemVm);
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(NoItems));
        _ = RefreshTotalSizeAsync();
        _state.SaveDatabase();
        StatusText = Loc.Tf("Đã xoá vĩnh viễn: {0}", itemVm.ModName);
        _toast.Show(Loc.Tf("🗑️ Đã xoá vĩnh viễn: {0}", itemVm.ModName));
    }
    public void EmptyTrash()
    {
        if (Items.Count == 0) return;
        var failed = new List<string>();
        foreach (var entry in _state.Database.Trash.ToList())
        {
            var result = _modFiles.DeletePermanently(entry.TrashFolder);
            if (result.Success) _state.Database.Trash.Remove(entry);
            else failed.Add(entry.ModName);
        }
        RebuildFromDatabase();
        _state.SaveDatabase();
        if (failed.Count == 0)
        {
            StatusText = Loc.T("Đã dọn sạch thùng rác.");
            _toast.Show("🗑️ Đã dọn sạch thùng rác");
        }
        else
        {
            StatusText = Loc.Tf("Đã dọn thùng rác, một số mục lỗi: {0}", string.Join(", ", failed));
            _toast.Show(Loc.Tf("Một số mục không xoá được: {0}", string.Join(", ", failed)), isError: true);
        }
    }
}
