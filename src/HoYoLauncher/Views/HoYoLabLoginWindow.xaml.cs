using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using HoYoLauncherModsWinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
namespace HoYoLauncherModsWinUI.Views;
public sealed partial class HoYoLabLoginWindow : Window
{
    private readonly Func<string, Task<(bool Ok, string Message)>> _loginAsync;
    private readonly bool _isolatedSession;
    private CoreWebView2Environment? _env;
    private string? _tempFolder;
    private static readonly string[] WantedCookies =
    {
        "ltoken_v2", "ltuid_v2", "ltmid_v2",
        "account_mid_v2", "account_id_v2", "cookie_token_v2",
        "ltoken", "ltuid"
    };
    /// <param name="loginAsync">Hàm nhận cookie và lưu lại.</param>
    /// <param name="isolatedSession">
    /// true = mở phiên WebView2 sạch (thư mục dữ liệu tạm riêng). Cần thiết khi thêm tài khoản
    /// thứ 2 trở đi: dùng chung phiên sẽ đọc lại đúng cookie của tài khoản đang đăng nhập.
    /// </param>
    public HoYoLabLoginWindow(Func<string, Task<(bool Ok, string Message)>> loginAsync, bool isolatedSession = false)
    {
        InitializeComponent();
        ThemeService.RegisterStandaloneWindow(RootGrid);
        FontScaleService.RegisterWindow(RootGrid);
        Closed += (_, _) => CleanupTempFolder();
        _loginAsync = loginAsync;
        _isolatedSession = isolatedSession;
        Title = Loc.T("Đăng nhập HoYoLAB");
        SetupWindowChrome();
    }
    private async Task EnsureWebViewAsync()
    {
        if (webView.CoreWebView2 is not null) return;
        if (_isolatedSession)
        {
            _tempFolder ??= Path.Combine(Path.GetTempPath(), "HoYoLauncher",
                "hoyolab-login-" + Guid.NewGuid().ToString("N")[..8]);
            _env ??= await CoreWebView2Environment.CreateWithOptionsAsync(null, _tempFolder, null);
            await webView.EnsureCoreWebView2Async(_env);
        }
        else
        {
            await webView.EnsureCoreWebView2Async();
        }
    }
    private void CleanupTempFolder()
    {
        if (string.IsNullOrEmpty(_tempFolder)) return;
        try { Directory.Delete(_tempFolder, recursive: true); }
        catch {   }
        _tempFolder = null;
    }
    private void SetupWindowChrome()
    {
        try
        {
            var iconPath = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
            if (System.IO.File.Exists(iconPath)) AppWindow.SetIcon(iconPath);
            AppWindow.Resize(new Windows.Graphics.SizeInt32 { Width = 640, Height = 820 });
            if (AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter)
            {
                presenter.IsResizable = true;
                presenter.IsMaximizable = true;
                presenter.IsMinimizable = true;
            }
        }
        catch {   }
    }
    private async void OnWebViewLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            webView.Source = new Uri("https://www.hoyolab.com/");
            await EnsureWebViewAsync();
            StatusText.Text = _isolatedSession
                ? Loc.T("Đăng nhập tài khoản HoYoLAB muốn thêm (phiên đăng nhập sạch), rồi bấm \"Lấy cookie & đăng nhập\".")
                : Loc.T("Hãy đăng nhập HoYoLAB trong khung bên dưới, rồi bấm \"Lấy cookie & đăng nhập\".");
        }
        catch (Exception ex)
        {
            ShowManualPanel("Không mở được trình duyệt nhúng (có thể máy chưa cài WebView2 Runtime): " +
                            ex.Message + ". Bạn vẫn có thể dán cookie thủ công bên dưới.");
        }
    }
    private async void GrabCookie_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (webView.CoreWebView2 is null)
                await EnsureWebViewAsync();
            var cookie = await GrabCookieAsync();
            if (cookie is null)
            {
                StatusText.Text = Loc.T("Chưa thấy cookie đăng nhập (cần ltoken_v2 và ltuid_v2). Hãy đăng nhập xong rồi bấm lại.");
                return;
            }
            await SubmitAsync(cookie);
        }
        catch (Exception ex)
        {
            StatusText.Text = Loc.T("Lỗi khi đọc cookie: ") + ex.Message;
            GrabButton.IsEnabled = true;
        }
    }
    private async Task<string?> GrabCookieAsync()
    {
        var cm = webView.CoreWebView2.CookieManager;
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var url in new[] { "https://hoyolab.com", "https://www.hoyolab.com", "https://act.hoyolab.com" })
        {
            var list = await cm.GetCookiesAsync(url);
            if (list is null) continue;
            foreach (var c in list)
                map[c.Name] = c.Value;
        }
        var hasV2 = map.ContainsKey("ltoken_v2") && map.ContainsKey("ltuid_v2");
        var hasV1 = map.ContainsKey("ltoken") && map.ContainsKey("ltuid");
        if (!hasV2 && !hasV1) return null;
        return string.Join("; ", WantedCookies.Where(map.ContainsKey).Select(k => k + "=" + map[k]));
    }
    private async Task SubmitAsync(string cookie)
    {
        GrabButton.IsEnabled = false;
        StatusText.Text = Loc.T("Đang xác nhận cookie...");
        try
        {
            var (ok, msg) = await _loginAsync(cookie);
            StatusText.Text = msg;
            if (ok) Close();
        }
        finally
        {
            GrabButton.IsEnabled = true;
        }
    }
    private void Manual_Click(object sender, RoutedEventArgs e)
    {
        ShowManualPanel("Đăng nhập hoyolab.com trên trình duyệt, mở DevTools (F12) → Application/Storage → " +
                        "Cookies → https://act.hoyolab.com, rồi copy ltoken_v2 và ltuid_v2 dán vào ô dưới " +
                        "theo dạng: ltuid_v2=...; ltoken_v2=...");
    }
    private async void ManualConfirm_Click(object sender, RoutedEventArgs e)
    {
        var text = ManualBox.Text?.Trim() ?? "";
        if (string.IsNullOrEmpty(text))
        {
            StatusText.Text = Loc.T("Hãy dán cookie vào ô trên trước.");
            return;
        }
        await SubmitAsync(text);
    }
    private void ShowManualPanel(string? hint)
    {
        if (!string.IsNullOrEmpty(hint)) ManualHint.Text = hint;
        ManualPanel.Visibility = Visibility.Visible;
        WebViewHost.Visibility = Visibility.Collapsed;
    }
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>
    /// Xoá toàn bộ cookie của phiên WebView2 hiện tại rồi tải lại trang. Cần có nút này vì
    /// muốn thêm tài khoản thứ 2 trở đi thì phải thoát phiên của tài khoản đang đăng nhập —
    /// không có nút thì người dùng bị kẹt ở đúng tài khoản cũ.
    /// </summary>
    private async void SignOut_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (webView.CoreWebView2 is null) await EnsureWebViewAsync();
            var core = webView.CoreWebView2;
            if (core is null)
            {
                StatusText.Text = Loc.T("Không xoá được phiên đăng nhập: ") +
                                  Loc.T("Không mở được trình duyệt nhúng (có thể máy chưa cài WebView2 Runtime): ");
                return;
            }
            core.CookieManager.DeleteAllCookies();
            core.Navigate("https://www.hoyolab.com/");
            StatusText.Text = Loc.T("Đã xoá phiên đăng nhập — hãy đăng nhập tài khoản muốn thêm.");
        }
        catch (Exception ex)
        {
            StatusText.Text = Loc.T("Không xoá được phiên đăng nhập: ") + ex.Message;
        }
    }
}
