using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using HoYoLauncherModsWinUI.Services;

namespace HoYoLauncherModsWinUI.Views;

public enum FixMode { Cancel, Normal, Deep }

/// <summary>Hộp thoại chọn 2 chế độ khi bấm Fix Mod / Fix All Mods.</summary>
public static class FixModeDialog
{
    public static async Task<FixMode> AskAsync(XamlRoot xamlRoot, string? target = null)
    {
        var where = string.IsNullOrEmpty(target) ? Loc.T("các mod đã chọn") : $"\"{target}\"";
        var dialog = new ContentDialog
        {
            Title = Loc.T("🔧 Chọn chế độ sửa mod"),
            Content = Loc.Tf("Áp dụng cho {0}:\n\n", where) +
                Loc.T("• Fix Mod: giữ nguyên cách sửa cũ (ORFix/NNFix, sửa thứ tự ps-t, thêm run…).\n\n") +
                Loc.T("• Fix Chuyên Sâu: ép viết lại ps-t... = Resource... thành Resource\\GIMI\\* = ref Resource... " +
                      "kèm run = CommandList\\GIMI\\SetTextures. Bỏ hẳn ORFix/NNFix, giữ nguyên slot khác (ps-t69/70 TexFx). " +
                      "Mỗi drawindexed dùng texture khác nhau sẽ được gán lại ref trước khi vẽ. " +
                      "Mod đã có sẵn Resource\\GIMI\\* = ref ... sẽ được bỏ qua."),
            PrimaryButtonText = Loc.T("Fix Mod (cũ)"),
            SecondaryButtonText = Loc.T("Fix Chuyên Sâu"),
            CloseButtonText = Loc.T("Hủy"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = xamlRoot
        };
        var result = await dialog.ShowAsync();
        return result switch
        {
            ContentDialogResult.Primary => FixMode.Normal,
            ContentDialogResult.Secondary => FixMode.Deep,
            _ => FixMode.Cancel
        };
    }
}
