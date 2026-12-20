using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using HoYoLauncherModsWinUI.Models;
using HoYoLauncherModsWinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
namespace HoYoLauncherModsWinUI.ViewModels;
public class ColorSegmentVm
{
    public SolidColorBrush Brush { get; }
    public double Width { get; }
    public ColorSegmentVm(SolidColorBrush brush, double width)
    {
        Brush = brush;
        Width = width;
    }
}
public partial class ModItemVm : ObservableObject
{
    private const double CardContentWidth = 164;
    public ModItem Model { get; }
    public List<ColorSegmentVm> GroupColorSegments { get; private set; }
    public bool HasGroupColors => GroupColorSegments.Count > 0;
    private readonly string _category;
    private readonly string _entity;
    private readonly Func<string>? _fallbackImageProvider;
    public ModItemVm(ModItem model, string category = "", string entity = "", List<ModFolder>? folders = null,
        Func<string>? fallbackImageProvider = null)
    {
        Model = model;
        isEnabled = model.Enabled;
        isPinned = model.Pinned;
        _category = category;
        _entity = entity;
        _fallbackImageProvider = fallbackImageProvider;
        GroupColorSegments = BuildGroupColorSegments(model.Name, category, entity, folders);
    }
    public void RefreshGroupColors(List<ModFolder>? folders)
    {
        GroupColorSegments = BuildGroupColorSegments(Model.Name, _category, _entity, folders);
        OnPropertyChanged(nameof(GroupColorSegments));
        OnPropertyChanged(nameof(HasGroupColors));
    }
    private static List<ColorSegmentVm> BuildGroupColorSegments(string modName, string category, string entity, List<ModFolder>? folders)
    {
        var result = new List<ColorSegmentVm>();
        if (folders == null || folders.Count == 0) return result;
        var matching = folders.Where(f => f.Mods.Any(e =>
            e.Category == category && e.Entity == entity && e.ModName == modName)).ToList();
        if (matching.Count == 0) return result;
        var width = CardContentWidth / matching.Count;
        foreach (var folder in matching)
            result.Add(new ColorSegmentVm(new SolidColorBrush(ColorHexUtil.Parse(folder.Color)), width));
        return result;
    }
    public string Name => Model.Name;
    public string Folder => Model.Folder;
    public string JunctionKey => string.IsNullOrEmpty(Model.Id) ? Model.Name : Model.Id;
    private ImageSource? _displayImage;
    private bool _displayImageResolved;
    private ImageSource? BuildDisplayImage()
    {
        var p = ThumbnailService.DisplayPath(Model.Thumb, Model.Icon);
        if (string.IsNullOrEmpty(p) || !File.Exists(p))
            p = _fallbackImageProvider?.Invoke() ?? "";
        if (string.IsNullOrEmpty(p) || !File.Exists(p)) return null;
        try
        {
            if (ThumbnailService.IsCachedThumb(p))
                return LaunchViewModel.CreateSizedBitmap(p, 0, 0); // thumb ≤300px: giải mã nguyên bản
            return LaunchViewModel.CreateSizedBitmap(p, 400, 0);
        }
        catch
        {
            return null;
        }
    }
    public ImageSource? DisplayImage
    {
        get
        {
            if (!_displayImageResolved)
            {
                _displayImage = BuildDisplayImage();
                // KHÔNG chốt null: lần đầu fail (file bị khoá khi bật/tắt mod, thumb
                // đang ghi lại, path có ký tự đặc biệt...) sẽ được thử lại ở lần
                // truy cập sau — không để icon trống vĩnh viễn.
                _displayImageResolved = _displayImage is not null;
            }
            return _displayImage;
        }
    }
    public bool HasImage => DisplayImage is not null;
    public bool NoImage => !HasImage;
    [ObservableProperty]
    private bool isEnabled;
    partial void OnIsEnabledChanged(bool value)
    {
        Model.Enabled = value;
        OnPropertyChanged(nameof(CardBorderBrush));
        OnPropertyChanged(nameof(CardBorderThickness));
        OnPropertyChanged(nameof(CardBackground));
        OnPropertyChanged(nameof(CardGlowBrush));
        OnPropertyChanged(nameof(CardGlowOpacity));
        OnPropertyChanged(nameof(StateText));
        OnPropertyChanged(nameof(StateTextBrush));
    }
    public Microsoft.UI.Xaml.Media.Brush CardBorderBrush
    {
        get
        {
            if (DevSettingsService.TryParseColor(
                    DevSettingsService.Instance.Data.ModItemBorderColor, out var fixedColor))
                return new SolidColorBrush(fixedColor);
            // Bật/tắt chỉ khác nhau ở VIỀN: viền accent khi mod đang bật, viền
            // kính mảnh khi đang tắt — không tô nền đặc để thẻ vẫn nhìn xuyên qua.
            return IsEnabled
                ? ThemeService.GetBrush("LgAccentBrush")
                : ThemeService.GetBrush("LgFieldStrokeBrush");
        }
    }
    public Microsoft.UI.Xaml.Thickness CardBorderThickness => new(
        DevSettingsService.Instance.Thickness(nameof(DevSettingsData.ModItemBorderThickness), 1));
    public Microsoft.UI.Xaml.Media.Brush CardBackground => IsEnabled
        ? ThemeService.GetBrush("LgAccentTintBrush")
        : ThemeService.GetBrush("LgTileBrush");

    /// <summary>Quầng sáng quanh thẻ mod — chỉ sáng khi mod đang bật.</summary>
    public Microsoft.UI.Xaml.Media.Brush CardGlowBrush => ThemeService.GetBrush("LgAccentBrush");

    /// <summary>Độ mờ quầng sáng (0 = không sáng).</summary>
    public double CardGlowOpacity => IsEnabled ? 0.38 : 0;
    public string StateText => IsEnabled ? Loc.T("● Đang bật") : Loc.T("Đã tắt");
    public Microsoft.UI.Xaml.Media.Brush StateTextBrush => IsEnabled
        ? ThemeService.GetBrush("LgAccentBrush")
        : ThemeService.GetBrush("LgInk3Brush");
    [ObservableProperty]
    private bool isPinned;
    partial void OnIsPinnedChanged(bool value)
    {
        Model.Pinned = value;
        OnPropertyChanged(nameof(PinMenuText));
    }
    public string PinMenuText => IsPinned ? Loc.T("📌 Bỏ ghim mod") : Loc.T("📌 Ghim mod lên đầu");
    public bool HasFixBackup => !string.IsNullOrEmpty(Model.LastFixHistoryId);
    public void RaiseFixBackupChanged() => OnPropertyChanged(nameof(HasFixBackup));
    public void RaiseImageChanged()
    {
        _displayImageResolved = false;
        _displayImage = null;
        OnPropertyChanged(nameof(DisplayImage));
        OnPropertyChanged(nameof(HasImage));
        OnPropertyChanged(nameof(NoImage));
    }
}
public partial class EntityGroupVm : ObservableObject
{
    public string Name { get; }
    public EntityGroup Model { get; }
    public ObservableCollection<ModItemVm> Mods { get; }
    public EntityGroupVm(string name, EntityGroup model, string category = "", List<ModFolder>? folders = null)
    {
        Name = name;
        Model = model;
        Mods = new ObservableCollection<ModItemVm>();
        foreach (var m in model.Mods.OrderByDescending(m => m.Pinned))
            Mods.Add(new ModItemVm(m, category, name, folders,
                () => ThumbnailService.DisplayPath(model.Thumb, model.Icon)));
    }
    private ImageSource? _displayImage;
    private bool _displayImageResolved;
    public ImageSource? DisplayImage
    {
        get
        {
            if (!_displayImageResolved)
            {
                _displayImage = BuildDisplayImage();
                // Giống ModItemVm: null không được cache — thử lại lần sau.
                _displayImageResolved = _displayImage is not null;
            }
            return _displayImage;
        }
    }
    private ImageSource? BuildDisplayImage()
    {
        var p = ThumbnailService.DisplayPath(Model.Thumb, Model.Icon);
        if (string.IsNullOrEmpty(p) || !File.Exists(p)) return null;
        try
        {
            if (ThumbnailService.IsCachedThumb(p))
                return LaunchViewModel.CreateSizedBitmap(p, 0, 0); // thumb ≤300px: giải mã nguyên bản
            return LaunchViewModel.CreateSizedBitmap(p, 400, 0);
        }
        catch
        {
            return null;
        }
    }
    public bool HasImage => DisplayImage is not null;
    public bool NoImage => !HasImage;
    public void RaiseImageChanged()
    {
        _displayImageResolved = false;
        _displayImage = null;
        OnPropertyChanged(nameof(DisplayImage));
        OnPropertyChanged(nameof(HasImage));
        OnPropertyChanged(nameof(NoImage));
    }
    public int EnabledCount
    {
        get
        {
            int c = 0;
            foreach (var m in Mods) if (m.IsEnabled) c++;
            return c;
        }
    }
    public bool HasEnabledMods => EnabledCount > 0;

    /// <summary>Mục đang được chọn (dùng để vẽ quầng sáng cho thẻ).</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            RaiseGlowChanged();
        }
    }
    private bool _isSelected;

    /// <summary>
    /// Màu quầng sáng quanh thẻ — CHỈ mục đang chọn mới sáng. Mục khác tắt hẳn
    /// (độ mờ 0) để danh sách không rối màu.
    /// </summary>
    public Microsoft.UI.Xaml.Media.Brush CardGlowBrush => ThemeService.GetBrush("LgAccentBrush");

    /// <summary>Độ mờ của quầng sáng (0 = không sáng).</summary>
    public double CardGlowOpacity => IsSelected ? 0.5 : 0;

    public void RaiseGlowChanged()
    {
        OnPropertyChanged(nameof(CardGlowBrush));
        OnPropertyChanged(nameof(CardGlowOpacity));
    }

    public Microsoft.UI.Xaml.Media.Brush CardBorderBrush
    {
        get
        {
            if (DevSettingsService.TryParseColor(
                    DevSettingsService.Instance.Data.EntityIconBorderColor, out var fixedColor))
                return new SolidColorBrush(fixedColor);
            return HasEnabledMods
                ? ThemeService.GetBrush("LgAccentBrush")
                : ThemeService.GetBrush("LgFieldStrokeBrush");
        }
    }
    public Microsoft.UI.Xaml.Thickness CardBorderThickness => new(
        DevSettingsService.Instance.Thickness(nameof(DevSettingsData.EntityIconBorderThickness), 1));
    public DateTime LastModifiedUtc
    {
        get
        {
            var latest = DateTime.MinValue;
            foreach (var m in Mods)
            {
                try
                {
                    if (!string.IsNullOrEmpty(m.Folder) && Directory.Exists(m.Folder))
                    {
                        var t = Directory.GetLastWriteTimeUtc(m.Folder);
                        if (t > latest) latest = t;
                    }
                }
                catch {   }
            }
            return latest;
        }
    }
    public void RaiseEnabledCountChanged()
    {
        OnPropertyChanged(nameof(EnabledCount));
        OnPropertyChanged(nameof(HasEnabledMods));
        OnPropertyChanged(nameof(CardBorderBrush));
        RaiseGlowChanged();
    }
    [ObservableProperty]
    private bool isPinned;
    partial void OnIsPinnedChanged(bool value) => OnPropertyChanged(nameof(PinMenuText));
    public string PinMenuText => IsPinned ? Loc.T("📌 Bỏ ghim") : Loc.T("📌 Ghim lên đầu");
}
