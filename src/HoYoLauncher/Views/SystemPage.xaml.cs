using System;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using HoYoLauncherModsWinUI.Services;
using HoYoLauncherModsWinUI.ViewModels;

namespace HoYoLauncherModsWinUI.Views;

/// <summary>
/// Tab "Hệ Thống" — nơi ở mới của bốn thẻ từng nằm ở trang Khởi chạy:
/// Mod gần đây, Mạng xã hội, Lỗi gần đây, Đổi mã quà.
///
/// Dùng chung <see cref="LaunchViewModel"/> nên mọi dữ liệu (mod, lỗi, mã quà,
/// liên kết mạng xã hội) vẫn như cũ, chỉ khác chỗ trình bày.
/// </summary>
public sealed partial class SystemPage : Page, ICachedPage
{
    public LaunchViewModel Vm { get; private set; } = null!;
    private AppStateService? _state;

    public SystemPage()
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
        if (Vm is null)
        {
            Vm = new LaunchViewModel(
                App.Services.GetRequiredService<AppStateService>(),
                App.Services.GetRequiredService<LaunchService>(),
                App.Services.GetRequiredService<Services.Plugins.PluginService>(),
                App.Services.GetRequiredService<WindowsToastService>(),
                App.Services.GetRequiredService<HoYoLabCheckInService>(),
                App.Services.GetRequiredService<RedeemCodeService>(),
                App.Services.GetRequiredService<HoYoLabNoteService>(),
                App.Services.GetRequiredService<HoYoLabBagService>());
            Vm.RequestHoYoLabRedeem += ShowHoYoLabRedeemWindow;
            Vm.RequestHoYoLabLogin += ShowHoYoLabLoginWindow;
            Vm.RequestNavigateToSettings += () => (App.MainWindow as MainWindow)?.NavigateToSettings();
            _state = App.Services.GetRequiredService<AppStateService>();
            Bindings.Update();
        }
        else
        {
            Vm.Attach();
            Vm.RefreshOnActivate();
        }
        Vm.RequestHoYoLabRedeem -= ShowHoYoLabRedeemWindow;
        Vm.RequestHoYoLabRedeem += ShowHoYoLabRedeemWindow;
        Vm.RequestHoYoLabLogin -= ShowHoYoLabLoginWindow;
        Vm.RequestHoYoLabLogin += ShowHoYoLabLoginWindow;
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        Deactivate();
    }

    public void Deactivate()
    {
        if (Vm is not null)
        {
            Vm.RequestHoYoLabRedeem -= ShowHoYoLabRedeemWindow;
            Vm.RequestHoYoLabLogin -= ShowHoYoLabLoginWindow;
        }
        Vm?.Detach();
    }

    // ═══════════════════════════ TƯƠNG TÁC ═══════════════════════════

    private void RecentMod_Click(object sender, RoutedEventArgs e)
    {
        // Hai ô trong một hàng dùng chung DataContext (hàng), nên đọc mục từ Content.
        if (sender is Button { Content: RecentModVm mod })
            (App.MainWindow as MainWindow)?.NavigateToModLocation(mod.Name);
    }

    private void SeeAllMods_Click(object sender, RoutedEventArgs e)
        => (App.MainWindow as MainWindow)?.NavigateToTab("characters");

    private async void SocialLink_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Content: SocialLinkVm link })
        {
            await ShowSimpleDialogAsync("Lỗi icon mạng xã hội",
                "Không đọc được dữ liệu của icon mạng xã hội.");
            return;
        }
        if (!link.HasUrl)
        {
            await ShowSimpleDialogAsync("Chưa có đường liên kết",
                Loc.Tf("Icon \"{0}\" chưa được đặt URL. Mở Khởi chạy → nút bánh răng cạnh nút Bắt đầu game để nhập link.", link.Tooltip));
            return;
        }
        var (success, error) = App.Services.GetRequiredService<ShellUtilityService>().OpenUrl(link.Url);
        if (!success)
        {
            await ShowSimpleDialogAsync(Loc.Tf("Không mở được \"{0}\"", link.Tooltip),
                $"URL: {link.Url}\n\n{error}");
        }
    }

    private void OpenRedeemWindow_Click(object sender, RoutedEventArgs e) => ShowHoYoLabRedeemWindow();

    private async Task ShowSimpleDialogAsync(string title, string message)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            CloseButtonText = "Đóng",
            XamlRoot = XamlRoot
        };
        await dialog.ShowAsync();
    }

    // ═══════════════════════════ CỬA SỔ CON ═══════════════════════════

    private HoYoLabLoginWindow? _hoYoLabLoginWin;

    private void ShowHoYoLabLoginWindow()
    {
        if (_hoYoLabLoginWin is not null)
        {
            try { _hoYoLabLoginWin.Activate(); return; }
            catch { _hoYoLabLoginWin = null; }
        }
        try
        {
            var win = new HoYoLabLoginWindow(Vm.LoginWithCookieAsync);
            win.Closed += (_, _) => _hoYoLabLoginWin = null;
            _hoYoLabLoginWin = win;
            win.Activate();
        }
        catch (Exception ex)
        {
            RecentErrorLog.Add("Mở đăng nhập HoYoLAB", ex.Message);
            _ = ShowSimpleDialogAsync("Không mở được cửa sổ đăng nhập", ex.Message);
        }
    }

    private HoYoLabRedeemWindow? _redeemWin;

    private void ShowHoYoLabRedeemWindow()
    {
        if (_redeemWin is not null)
        {
            try { _redeemWin.Activate(); return; }
            catch { _redeemWin = null; }
        }
        try
        {
            var win = new HoYoLabRedeemWindow(
                App.Services.GetRequiredService<RedeemCodeService>(),
                App.Services.GetRequiredService<AppStateService>());
            win.RedeemStateChanged += () => Vm.RefreshRedeemSummary();
            win.Closed += (_, _) =>
            {
                _redeemWin = null;
                Vm.RefreshRedeemSummary();
            };
            _redeemWin = win;
            win.Activate();
        }
        catch (Exception ex)
        {
            RecentErrorLog.Add("Mở đổi mã quà", ex.Message);
            _ = ShowSimpleDialogAsync("Không mở được cửa sổ đổi mã", ex.Message);
        }
    }
}
