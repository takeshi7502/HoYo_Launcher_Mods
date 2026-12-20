using System;
using System.IO;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using HoYoLauncherModsWinUI.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using HoYoLauncherModsWinUI.Services;
namespace HoYoLauncherModsWinUI.ViewModels;
public partial class PinnedCharacterVm : ObservableObject
{
    public string Name { get; }
    private readonly string? _imagePath;
    [ObservableProperty] private double avatarSize = 56;
    public bool HasEnabledMods { get; }
    // Trạng thái "chưa có mod bật" dùng brush ink trung tính thay vì xám cứng:
    // bật chế độ chữ đen thì dòng status này cũng hoá đen, không còn đứng im xám.
    public Brush BorderBrush => HasEnabledMods
        ? new SolidColorBrush(Windows.UI.Color.FromArgb(255, 91, 141, 239))
        : ThemeService.GetBrush("LgMutedInkBrush");
    public Thickness BorderThickness => new(2);
    public bool NoEnabledMods => !HasEnabledMods;
    public string StatusText => HasEnabledMods ? "CÓ MOD BẬT" : Loc.T("CHƯA CÓ MOD BẬT");
    public Brush StatusBrush => BorderBrush;
    public PinnedCharacterVm(string name, string? imagePath, bool hasEnabledMods = false)
    {
        Name = name;
        _imagePath = imagePath;
        HasEnabledMods = hasEnabledMods;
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
                _displayImageResolved = true;
            }
            return _displayImage;
        }
    }
    private ImageSource? BuildDisplayImage()
    {
        if (string.IsNullOrEmpty(_imagePath) || !File.Exists(_imagePath)) return null;
        try { return LaunchViewModel.CreateSizedBitmap(_imagePath, 200, 200); }
        catch { return null; }
    }
    public void RaiseImageChanged()
    {
        _displayImageResolved = false;
        _displayImage = null;
        OnPropertyChanged(nameof(DisplayImage));
        OnPropertyChanged(nameof(HasImage));
        OnPropertyChanged(nameof(NoImage));
    }
    public bool HasImage => DisplayImage is not null;
    public bool NoImage => !HasImage;
}
public partial class SocialLinkVm : ObservableObject
{
    public string Key { get; }
    public string IconKind { get; }
    public string IconPathData { get; }
    public string IconGlyph { get; }
    public string Tooltip { get; }
    public string Url { get; private set; }
    public bool Editable { get; }
    [ObservableProperty] private double iconSize = 44;
    public bool HasUrl => !string.IsNullOrWhiteSpace(Url);
    public bool IsPathIcon => IconKind == "path";
    public bool IsGlyphIcon => IconKind == "glyph";
    public SocialLinkVm(string key, string iconKind, string iconValue, string tooltip, string url, bool editable)
    {
        Key = key;
        IconKind = iconKind;
        IconPathData = iconKind == "path" ? iconValue : "";
        IconGlyph = iconKind == "glyph" ? iconValue : "";
        Tooltip = tooltip;
        Url = url;
        Editable = editable;
    }
    public void UpdateUrl(string url)
    {
        Url = url;
        OnPropertyChanged(nameof(Url));
        OnPropertyChanged(nameof(HasUrl));
    }
}
public class RecentModVm
{
    public string Name { get; }
    public bool Enabled { get; }
    public string StatusGlyph => Enabled ? "🟢" : "⚪";
    /// <summary>
    /// Tên đầy đủ — cắt chữ do TextTrimming của TextBlock lo theo bề ngang thật
    /// của ô, không cắt cứng ở 22 ký tự như trước (ô rộng vẫn bị "…" oan).
    /// </summary>
    public string DisplayName => Name;
    public string Monogram
    {
        get
        {
            var letters = new string(Name.Where(char.IsLetterOrDigit).Take(2).ToArray());
            return string.IsNullOrEmpty(letters) ? "?" : letters.ToUpperInvariant();
        }
    }
    public string StatusText => Enabled ? Loc.T("ĐANG BẬT") : Loc.T("ĐÃ TẮT");
    public Brush StatusBrush { get; }
    public RecentModVm(RecentModEntry entry, bool? liveEnabled = null)
    {
        Name = entry.Name;
        Enabled = liveEnabled ?? entry.Enabled;
        StatusBrush = Enabled
            ? new SolidColorBrush(Windows.UI.Color.FromArgb(255, 34, 197, 94))
            : ThemeService.GetBrush("LgMutedInkBrush");
    }
}
/// <summary>
/// Một hàng của lưới 2 cột "Mod gần đây". Ghép cặp sẵn trong ViewModel thay vì
/// dùng ItemsWrapGrid: bên trong ScrollViewer, lưới cuộn bị đo với bề ngang vô
/// hạn nên luôn dồn về 1 cột. Mỗi hàng là Grid hai cột * nên chia đều bất kể
/// thẻ co giãn thế nào.
/// </summary>
public class RecentModRowVm
{
    public RecentModVm Left { get; }
    public RecentModVm? Right { get; }
    public bool HasRight => Right is not null;
    /// <summary>Hàng lẻ chỉ có một mục thì ô đó chiếm cả hai cột, không để trống nửa hàng.</summary>
    public int LeftSpan => Right is null ? 2 : 1;
    public RecentModRowVm(RecentModVm left, RecentModVm? right)
    {
        Left = left;
        Right = right;
    }
}
/// <summary>Một hàng của lưới 2 cột "Mạng xã hội" (cùng lý do với <see cref="RecentModRowVm"/>).</summary>
public class SocialLinkRowVm
{
    public SocialLinkVm Left { get; }
    public SocialLinkVm? Right { get; }
    public bool HasRight => Right is not null;
    public int LeftSpan => Right is null ? 2 : 1;
    public SocialLinkRowVm(SocialLinkVm left, SocialLinkVm? right)
    {
        Left = left;
        Right = right;
    }
}
public class LaunchErrorVm
{
    public string Time { get; }
    public string Source { get; }
    public string Message { get; }
    public LaunchErrorVm(DateTime time, string source, string message)
    {
        Time = time.ToString("HH:mm:ss");
        Source = source;
        Message = message;
    }
}
