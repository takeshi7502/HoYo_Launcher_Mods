using System;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using HoYoLauncherModsWinUI.Models;
using HoYoLauncherModsWinUI.Services;
using HoYoLauncherModsWinUI.ViewModels;
namespace HoYoLauncherModsWinUI.Views;
public sealed partial class FixModsPage : Page, ICachedPage
{
    public FixModsViewModel Vm { get; private set; } = null!;
    public FixModsPage()
    {
        InitializeComponent();
    }
    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        Activate(e.Parameter);
    }
    public void Activate(object? parameter)
    {
        Vm = new FixModsViewModel(
            App.Services.GetRequiredService<AppStateService>(),
            App.Services.GetRequiredService<OrFixUpdateService>(),
            App.Services.GetRequiredService<FixModsScanService>(),
            App.Services.GetRequiredService<ModFixerToolService>(),
            App.Services.GetRequiredService<FixHistoryService>(),
            App.Services.GetRequiredService<ToastService>(),
            App.Services.GetRequiredService<ShellUtilityService>(),
            App.Services.GetRequiredService<GimiDeepFixService>());
        Vm.ConfirmUndoAsync = ConfirmUndoAsync;
        Bindings.Update();
    }
    public void Deactivate()
    {
    }
    private async void FixAllModsButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var mode = await FixModeDialog.AskAsync(XamlRoot, null);
            if (mode == FixMode.Deep)
                await Vm.FixAllModsDeepAsync();
            else if (mode == FixMode.Normal)
                await Vm.FixAllModsAsync(ConfirmFixesAsync);
        }
        catch (Exception ex)
        {
            Vm.StatusText = $"⚠️ {ex.Message}";
        }
    }
    private void DiagnosticButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var vm = new ModDiagnosticViewModel(
                App.Services.GetRequiredService<AppStateService>(),
                App.Services.GetRequiredService<ModDiagnosticService>(),
                App.Services.GetRequiredService<FixHistoryService>(),
                App.Services.GetRequiredService<ToastService>());
            var window = new ModDiagnosticWindow(vm);
            window.Hooked += async () =>
            {
                try { await Vm.RefreshAfterExternalFixAsync(); }
                catch {   }
            };
            window.Activate();
        }
        catch (Exception ex)
        {
            Vm.StatusText = Loc.Tf("⚠️ Không mở được Tra cứu: {0}", ex.Message);
        }
    }
    private async Task<bool> ConfirmFixesAsync(int issueCount)
    {
        var dialog = new ContentDialog
        {
            Title = Loc.T("⚠️ Phát hiện sai lệch trong ini"),
            Content = Loc.Tf("Tìm thấy {0} sai lệch (thiếu dòng run=, sai thứ tự ps-t, thiếu run GIMI, nghi lỗi mặt, thiếu run TexFx, mod Ningguang cũ…) trong các file .ini của mod.\n\n", issueCount) +
                      "Bấm \"Bắt đầu sửa lỗi\" để launcher tự sửa các file này (mỗi file gốc sẽ được backup thành .bak trước khi ghi đè), sau đó chạy tiếp công cụ 57ReleaseVersion.\n\n" +
                      "Các hành động bạn đặt riêng cho từng section và các tuỳ chọn nâng cao ở thẻ ⚙️ cũng được áp dụng trong lần sửa này.",
            PrimaryButtonText = Loc.T("Bắt đầu sửa lỗi"),
            CloseButtonText = Loc.T("Hủy"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = this.XamlRoot
        };
        var result = await dialog.ShowAsync();
        return result == ContentDialogResult.Primary;
    }
    private async Task<bool> ConfirmUndoAsync(FixHistoryItemVm item)
    {
        var changed = item.ChangedFiles.Count > 0
            ? Loc.Tf("\n\n⚠️ Có {0} file đã bị sửa thêm sau lần sửa này ({1}). Hoàn tác sẽ ghi đè các thay đổi đó.",
                item.ChangedFiles.Count, string.Join(", ", item.ChangedFiles.Take(5)))
            : "";
        var dialog = new ContentDialog
        {
            Title = Loc.T("↩️ Hoàn tác lần sửa lỗi này?"),
            Content = Loc.Tf("Lần sửa lúc {0} ({1}):\n{2}\n\n", item.TimeText, item.ScopeLabel, item.SummaryText) +
                      "Hoàn tác sẽ khôi phục lại đúng nội dung các file .ini của mod liên quan về TRƯỚC lần sửa này, " +
                      "ghi đè mọi thay đổi đã xảy ra với các file đó kể từ đó tới nay." + changed,
            PrimaryButtonText = Loc.T("Hoàn tác"),
            CloseButtonText = Loc.T("Hủy"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = this.XamlRoot
        };
        var result = await dialog.ShowAsync();
        return result == ContentDialogResult.Primary;
    }
}
