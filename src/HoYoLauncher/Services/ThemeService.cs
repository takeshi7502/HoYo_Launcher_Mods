using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
namespace HoYoLauncherModsWinUI.Services;
public static class ThemeService
{
    public const string Dark = "dark";
    public const string Light = "light";
    private static readonly List<FrameworkElement> Roots = new();
    public static string Current { get; private set; } = Dark;
    public static ElementTheme Element => Normalize(Current) == Light ? ElementTheme.Light : ElementTheme.Dark;
    public static event Action? ThemeChanged;
    public static void Register(FrameworkElement? root)
    {
        if (root is null) return;
        if (!Roots.Contains(root)) Roots.Add(root);
        ApplyTo(root);
    }
    public static void Unregister(FrameworkElement? root)
    {
        if (root is null) return;
        Roots.Remove(root);
    }
    public static void Apply(string? theme)
    {
        Current = Normalize(theme);
        foreach (var root in Roots) ApplyTo(root);
        ThemeChanged?.Invoke();
    }
    public static string Normalize(string? theme) =>
        string.Equals(theme, Light, StringComparison.OrdinalIgnoreCase) ? Light : Dark;
    private static void ApplyTo(FrameworkElement root) => root.RequestedTheme = Element;
    /// <summary>
    /// Bảng màu cũ (App*) còn sót trong code dựng UI bằng tay được ánh xạ sang
    /// token kính mờ (Lg*) để cả app chỉ còn MỘT bảng màu. Nhờ vậy các trang cũ
    /// không phải sửa từng dòng, mà vẫn tự đổi màu theo ảnh nền như tab Khởi chạy.
    /// </summary>
    private static readonly Dictionary<string, string> LegacyBrushAliases = new(StringComparer.Ordinal)
    {
        ["AppGlassBrush"] = "LgTileBrush",
        ["AppGlassStrongBrush"] = "LgCardAcrylic",
        ["AppGlassBorderBrush"] = "LgFieldStrokeBrush",
        ["AppGlassBorderStrongBrush"] = "LgHoverRimBrush",
        ["AppCardBrush"] = "LgTileBrush",
        ["AppPanelBrush"] = "LgTileBrush",
        ["AppFieldBrush"] = "LgFieldBrush",
        ["AppTextPrimaryBrush"] = "LgInkBrush",
        ["AppTextSecondaryBrush"] = "LgInk2Brush",
        ["AppTextTertiaryBrush"] = "LgInk3Brush",
        ["AppAccentBrush"] = "LgAccentBrush",
        ["AppAccentSoftBrush"] = "LgFieldBrush",
        ["AppDangerBrush"] = "LgDangerBrush",
        ["AppSuccessBrush"] = "LgSuccessBrush",
        ["AppWarningBrush"] = "LgWarnBrush",
        ["AppHoverBrush"] = "LgHoverBrush",
        ["AppPressedBrush"] = "LgPressedBrush",
    };

    public static Microsoft.UI.Xaml.Media.Brush GetBrush(string key)
    {
        if (LegacyBrushAliases.TryGetValue(key, out var alias)) key = alias;
        var res = Application.Current?.Resources;
        if (res != null)
        {
            var themeKey = Element == ElementTheme.Light ? "Light" : "Dark";
            if (TryGetBrush(res, key, themeKey, out var found)) return found;
        }
        return new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.White);
    }

    /// <summary>
    /// Lấy Style từ tài nguyên ứng dụng (đi qua cả MergedDictionaries, vì
    /// Styles/LiquidGlass.xaml được merge vào App.Resources). Dùng cho các control
    /// dựng bằng code — ví dụ danh sách preset của tab StarLuxe — để chúng cũng
    /// mặc đúng bộ kính mờ thay vì kiểu nút mặc định của WinUI.
    /// </summary>
    public static Style? GetStyle(string key)
    {
        var res = Application.Current?.Resources;
        return res is null ? null : FindStyle(res, key);
    }

    private static Style? FindStyle(ResourceDictionary dict, string key)
    {
        if (dict.TryGetValue(key, out var value) && value is Style style) return style;
        foreach (var merged in dict.MergedDictionaries)
            if (FindStyle(merged, key) is { } found) return found;
        return null;
    }

    /// <summary>
    /// Ép một ContentDialog dựng bằng code dùng CÙNG bảng màu với launcher.
    ///
    /// ContentDialog không nằm trong cây của MainWindow nên không tự thừa hưởng
    /// RequestedTheme / brush của app. Trước đây thông báo quan trọng và thông
    /// báo update hiện nền đen của WinUI trong khi chữ đã bị chế độ "luôn chữ
    /// đậm" ép thành đen → đen trên đen, đọc không được.
    ///
    /// Chọn nền theo MÀU CHỮ HIỆN TẠI (chứ không chỉ theo tên theme): chế độ
    /// màu chữ và tự đo sáng ảnh nền đều sửa trực tiếp LgInkBrush.
    /// </summary>
    public static void StyleDialog(ContentDialog dialog)
    {
        if (dialog is null) return;
        var inkIsLight = InkIsLight();
        // Ép theme theo MÀU CHỮ THỰC TẾ, không theo ThemeService.Current:
        // chữ đen mà để theme tối thì các token LgField/LgCard vẫn là lớp tối
        // → chữ đen trên nền tối.
        dialog.RequestedTheme = inkIsLight ? ElementTheme.Dark : ElementTheme.Light;

        var surface = new SolidColorBrush(ParseHex(inkIsLight ? "#171C2B" : "#F5F7FC"));
        var foreground = new SolidColorBrush(ParseHex(inkIsLight ? "#F3F5FF" : "#0B0D12"));
        var buttonBackground = new SolidColorBrush(ParseHex(inkIsLight ? "#252D42" : "#E4E9F6"));
        var buttonHover = new SolidColorBrush(ParseHex(inkIsLight ? "#323C56" : "#D5DEEF"));
        var buttonPressed = new SolidColorBrush(ParseHex(inkIsLight ? "#3E4966" : "#C4D0E6"));
        var border = new SolidColorBrush(ParseHex(inkIsLight ? "#3A445C" : "#CDD5E6"));

        dialog.Resources["ContentDialogBackground"] = surface;
        dialog.Resources["ContentDialogForeground"] = foreground;
        dialog.Resources["ContentDialogBorderBrush"] = border;
        dialog.Resources["ContentDialogSeparatorBorderBrush"] = border;
        dialog.Resources["ContentDialogButtonBackground"] = buttonBackground;
        dialog.Resources["ContentDialogButtonBackgroundPointerOver"] = buttonHover;
        dialog.Resources["ContentDialogButtonBackgroundPressed"] = buttonPressed;
        dialog.Resources["ContentDialogButtonForeground"] = foreground;
        dialog.Resources["ContentDialogButtonForegroundPointerOver"] = foreground;
        dialog.Resources["ContentDialogButtonForegroundPressed"] = foreground;
        dialog.Resources["ContentDialogButtonBorderBrush"] = border;
        dialog.Resources["ContentDialogButtonBorderPointerOverBrush"] = border;
        dialog.Resources["ContentDialogButtonBorderPressedBrush"] = border;
        dialog.Resources["TextControlForeground"] = foreground;
        dialog.Resources["TextControlForegroundPointerOver"] = foreground;
        dialog.Resources["TextControlForegroundFocused"] = foreground;
    }

    /// <summary>Đọc màu chữ HIỆN TẠI sau mọi lần ép màu / tự đo sáng ảnh nền.</summary>
    private static bool InkIsLight()
    {
        if (GetBrush("LgInkBrush") is SolidColorBrush ink)
        {
            var c = ink.Color;
            var luminance = (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;
            return luminance > 0.5;
        }
        return Element == ElementTheme.Dark;
    }

    /// <summary>
    /// Chuẩn hoá bảng màu cho một cửa sổ PHỤ (hướng dẫn, đăng nhập, chia sẻ…).
    ///
    /// Các cửa sổ này không nằm trong cây của MainWindow nhưng lại dùng chung
    /// {ThemeResource LgInkBrush}. Khi chế độ "tự đo sáng ảnh nền" đổi brush đó
    /// thành đen toàn cục, cửa sổ đang có nền tối sẽ thành ĐEN TRÊN ĐEN (đúng
    /// lỗi trong cửa sổ «Hướng dẫn cho người mới»). Cấp cho từng cửa sổ một bộ
    /// brush RIÊNG đã khớp màu chữ, không phụ thuộc vào brush toàn cục nữa.
    /// </summary>
    public static void RegisterStandaloneWindow(FrameworkElement root)
    {
        if (root is null) return;
        var dark = InkIsLight();
        root.RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light;

        var surface = new SolidColorBrush(ParseHex(dark ? "#171C2B" : "#F5F7FC"));
        var ink = new SolidColorBrush(ParseHex(dark ? "#F3F5FF" : "#0B0D12"));
        var ink2 = new SolidColorBrush(ParseHex(dark ? "#D3DAEC" : "#0B0D12"));
        var ink3 = new SolidColorBrush(ParseHex(dark ? "#AEB8D2" : "#0B0D12"));
        var ink4 = new SolidColorBrush(ParseHex(dark ? "#7A85A3" : "#0B0D12"));
        var field = new SolidColorBrush(ParseHex(dark ? "#14FFFFFF" : "#8CFFFFFF"));
        var stroke = new SolidColorBrush(ParseHex(dark ? "#26FFFFFF" : "#B3FFFFFF"));
        var tile = new SolidColorBrush(ParseHex(dark ? "#1AFFFFFF" : "#99FFFFFF"));
        var divider = new SolidColorBrush(ParseHex(dark ? "#1FFFFFFF" : "#26131A2F"));
        var card = new SolidColorBrush(ParseHex(dark ? "#4D05070F" : "#80FFFFFF"));
        var pane = new SolidColorBrush(ParseHex(dark ? "#6105070F" : "#99FFFFFF"));

        // QUAN TRỌNG: {ThemeResource LgBgBrush} trong XAML đã được resolve lúc
        // dựng cửa sổ. Chỉ ghi đè resource SAU đó thì Background vẫn giữ màu cũ
        // (đúng lỗi "fix rồi mà vẫn đen") — phải gán thẳng vào root.
        if (root is Panel panel) panel.Background = surface;
        else if (root is Control control) control.Background = surface;

        root.Resources["LgBgBrush"] = surface;
        root.Resources["AppWindowBgBrush"] = surface;
        root.Resources["AppBgBrush"] = surface;
        root.Resources["LgInkBrush"] = ink;
        root.Resources["LgInk2Brush"] = ink2;
        root.Resources["LgInk3Brush"] = ink3;
        root.Resources["LgInk4Brush"] = ink4;
        root.Resources["LgPlayInkBrush"] = ink;
        root.Resources["LgMutedInkBrush"] = ink3;
        root.Resources["AppTextPrimaryBrush"] = ink;
        root.Resources["AppTextSecondaryBrush"] = ink2;
        root.Resources["AppTextTertiaryBrush"] = ink3;
        root.Resources["LgFieldBrush"] = field;
        root.Resources["LgFieldStrokeBrush"] = stroke;
        root.Resources["LgTileBrush"] = tile;
        root.Resources["LgDividerBrush"] = divider;
        root.Resources["LgCardAcrylic"] = card;
        root.Resources["LgPaneAcrylic"] = pane;
    }

    // ─────────────────────────────────────────────────────────────────────
    //  Màu chữ theo ẢNH NỀN, không theo theme
    // ─────────────────────────────────────────────────────────────────────
    //  Theme chỉ quyết định độ đục/màu của lớp kính. Còn chữ thì phải đọc được
    //  trên ảnh nền: nền sáng → chữ đậm, nền tối → chữ trắng. Nếu để chữ theo
    //  theme thì bật "giao diện tối" là chữ trắng ngay, dù ảnh nền vẫn sáng.
    //
    //  Cách làm: sửa thẳng Color của brush trong CẢ HAI theme dictionary. Mọi
    //  chỗ dùng {ThemeResource LgInkBrush} đều trỏ tới cùng một instance brush
    //  nên đổi màu là đổi ngay toàn app, không cần bind lại.

    // Ở chế độ CHỮ ĐEN, mọi bậc chữ đều phải là đen — không được còn sắc xám.
    // LgInk2/3/4 vốn là các sắc xám xanh để phân cấp trên nền tối, nhưng khi ép
    // chữ đen thì LgHint / LgCaption / LgSub / LgSectionLabel / mọi nhãn phụ vẫn
    // hiện ra màu xám. Dùng chung MỘT màu đen cho tất cả bậc; việc phân cấp vẫn
    // rõ nhờ FontSize / FontWeight có sẵn trong từng Style.
    private const string BlackInk = "#0B0D12";

    private static readonly (string Key, string OnBright, string OnDark)[] InkTokens =
    {
        ("LgInkBrush",     BlackInk, "#F3F5FF"),
        ("LgInk2Brush",    BlackInk, "#D3DAEC"),
        ("LgInk3Brush",    BlackInk, "#AEB8D2"),
        ("LgInk4Brush",    BlackInk, "#7A85A3"),
        ("LgPlayInkBrush", BlackInk, "#FFFFFF"),

        // Bảng cũ App* trong App.xaml là những instance SolidColorBrush RIÊNG,
        // không trỏ vào Lg*. Trước đây SetBrushColor chỉ đụng vào Lg* nên các cửa
        // sổ phụ (đăng nhập HoYoLab, chẩn đoán mod, redeem…) giữ nguyên chữ xám
        // dù đã bật "Luôn chữ đậm". Đưa luôn vào danh sách để đi cùng bảng màu.
        ("AppTextPrimaryBrush",   BlackInk, "#F3F5FF"),
        ("AppTextSecondaryBrush", BlackInk, "#D3DAEC"),
        ("AppTextTertiaryBrush",  BlackInk, "#AEB8D2"),

        // Brush phẳng (ngoài ThemeDictionaries) cho status text trong ViewModel.
        ("LgMutedInkBrush",    BlackInk, "#AEB8D2"),
    };

    /// <summary>Chữ đậm khi nền sáng, chữ trắng khi nền tối.</summary>
    public static void ApplyInkForLuminance(double luminance)
    {
        var bright = luminance > 0.58;
        foreach (var (key, onBright, onDark) in InkTokens)
            SetBrushColor(key, bright ? onBright : onDark);
    }

    // ─────────────────────────────────────────────────────────────────────
    //  CHẾ ĐỘ MÀU CHỮ: light / dark / theme
    // ─────────────────────────────────────────────────────────────────────
    //  "light"  — luôn chữ sáng (nền tối)
    //  "dark"   — luôn chữ đậm (nền sáng)
    //  "theme"  — theo bảng màu của theme đang dùng, không tự đo gì cả
    //  ĐÃ BỎ "auto" (tự đo màu chữ theo nền): cơ chế đo phải chụp màn hình
    //  cửa sổ liên tục nên làm launcher giật.
    public const string TextColorLight = "light";
    public const string TextColorDark = "dark";
    public const string TextColorTheme = "theme";

    public static string NormalizeTextColorMode(string? mode) =>
        string.Equals(mode, TextColorLight, StringComparison.OrdinalIgnoreCase) ? TextColorLight
        : string.Equals(mode, TextColorDark, StringComparison.OrdinalIgnoreCase) ? TextColorDark
        : TextColorTheme;

    /// <summary>
    /// Ép màu chữ theo chế độ đã chọn. "auto" thì không ép gì — bảng màu chung
    /// được cơ chế tự đo trên màn hình điều khiển từng khối.
    /// </summary>
    public static void ApplyTextColorMode(string? mode)
    {
        switch (NormalizeTextColorMode(mode))
        {
            case TextColorLight:
                ApplyInkForLuminance(0.0);
                break;
            case TextColorDark:
                ApplyInkForLuminance(1.0);
                break;
            case TextColorTheme:
                ResetInk();
                break;
        }
    }

    /// <summary>Không có ảnh nền: trả chữ về đúng bảng màu của theme đang dùng.</summary>
    public static void ResetInk()
    {
        foreach (var (key, onBright, onDark) in InkTokens)
        {
            var darkTheme = Element == ElementTheme.Dark;
            SetBrushColor(key, darkTheme ? onDark : onBright);
        }
    }

    /// <summary>
    /// Bật/tắt lớp MÀU NỀN gốc của cửa sổ (LgBgBrush). Tắt = brush trong suốt hoàn
    /// toàn để phần desktop phía sau lộ ra (dùng cho tuỳ chọn "Tắt hình nền").
    ///
    /// Vì sao sửa Opacity của brush thay vì gán Background = Transparent cho RootGrid:
    /// RootGrid và Rectangle trong BackgroundHost đều dùng {ThemeResource LgBgBrush},
    /// tức cùng trỏ vào một instance brush của theme đang bật. Đổi Opacity là cả hai
    /// lớp trong suốt ngay, và KHÔNG phá liên kết ThemeResource — nên khi người dùng
    /// đổi sáng/tối thì màu nền vẫn tự cập nhật đúng như trước.
    /// Phải set cho CẢ HAI theme dictionary vì mỗi theme giữ một instance riêng.
    /// </summary>
    public static void SetBaseBackgroundVisible(bool visible)
    {
        if (Application.Current?.Resources is not { } res) return;
        var opacity = visible ? 1.0 : 0.0;
        foreach (var themeKey in new[] { "Dark", "Light" })
        {
            if (TryGetBrush(res, "LgBgBrush", themeKey, out var brush))
                brush.Opacity = opacity;
        }
    }

    private static void SetBrushColor(string key, string hex)
    {
        if (Application.Current?.Resources is not { } res) return;
        var color = ParseHex(hex);
        foreach (var themeKey in new[] { "Dark", "Light" })
        {
            if (TryGetBrush(res, key, themeKey, out var brush) &&
                brush is Microsoft.UI.Xaml.Media.SolidColorBrush solid)
            {
                solid.Color = color;
            }
        }
    }

    private static Windows.UI.Color ParseHex(string hex)
    {
        var s = hex.TrimStart('#');
        byte r = Convert.ToByte(s.Substring(0, 2), 16);
        byte g = Convert.ToByte(s.Substring(2, 2), 16);
        byte b = Convert.ToByte(s.Substring(4, 2), 16);
        byte a = s.Length >= 8 ? Convert.ToByte(s.Substring(6, 2), 16) : (byte)255;
        return Windows.UI.Color.FromArgb(a, r, g, b);
    }

    /// <summary>
    /// Tìm brush trong dictionary, gồm cả ThemeDictionaries của các dictionary đã merge
    /// (LiquidGlass.xaml được merge vào App.Resources nên phải duyệt đệ quy mới thấy).
    ///
    /// THỨ TỰ RẤT QUAN TRỌNG: phải đệ quy vào MergedDictionaries TRƯỚC khi tra key
    /// phẳng ở cấp ngoài. Lý do: ResourceDictionary.TryGetValue ở cấp Application tự
    /// resolve ThemeResource theo theme của *ứng dụng* (mặc định là tối), không theo
    /// themeKey mà ta muốn. Tra phẳng trước là nó trả về brush của theme tối rồi
    /// return luôn — đó chính là lý do mục sidebar và các tiêu đề đứng im màu trắng
    /// dù app đang ở theme sáng.
    /// </summary>
    private static bool TryGetBrush(ResourceDictionary dict, string key, string themeKey,
        out Microsoft.UI.Xaml.Media.Brush brush)
    {
        brush = null!;
        if (dict.ThemeDictionaries.TryGetValue(themeKey, out var themed) &&
            themed is ResourceDictionary themeDict &&
            themeDict.TryGetValue(key, out var themedValue) &&
            themedValue is Microsoft.UI.Xaml.Media.Brush themedBrush)
        {
            brush = themedBrush;
            return true;
        }
        foreach (var merged in dict.MergedDictionaries)
            if (TryGetBrush(merged, key, themeKey, out brush)) return true;
        if (dict.TryGetValue(key, out var plain) && plain is Microsoft.UI.Xaml.Media.Brush plainBrush)
        {
            brush = plainBrush;
            return true;
        }
        return false;
    }
}
