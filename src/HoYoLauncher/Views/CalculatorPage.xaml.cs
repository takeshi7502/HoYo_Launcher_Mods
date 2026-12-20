using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Threading.Tasks;
using HoYoLauncherModsWinUI.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.Web.WebView2.Core;
namespace HoYoLauncherModsWinUI.Views;
public sealed partial class CalculatorPage : Page, ICachedPage
{
    public const string CalculatorUrl = "https://act.hoyolab.com/ys/event/calculator-sea/index.html";
    private const string LangVi = "vi-vn";
    private const string LangEn = "en-us";
    private string _currentLang = LangVi;
    private string ToolUrl => CalculatorUrl + "?lang=" + _currentLang;
    public const string HoyolabHomeUrl = "https://www.hoyolab.com/";
    private bool _initStarted;
    private bool _webReady;
    private bool _navigating;
    private bool _launcherHidden;
    private bool _suspended;
    private double _zoom = 1.0;
    private CompositionRoundedRectangleGeometry? _webClipGeometry;
    private const float WebCornerRadius = 22f;
    public CalculatorPage()
    {
        InitializeComponent();
        SetLoginChip(loggedIn: null);
        // Border có CornerRadius chỉ tự cắt NỀN CỦA NÓ, KHÔNG cắt child trong
        // WinUI 3. WebView2 là child của WebHost nên 4 góc trang web vẫn vuông,
        // lòi ra ngoài khung kính (và phần nền sáng còn lấn lên thanh công cụ).
        // Cắt cả cây visual của WebHost bằng geometry bo góc — cùng cách
        // Controls/LensLayer.cs đang làm với thấu kính.
        WebHost.SizeChanged += (_, _) => ApplyWebCornerClip();
        Loaded += (_, _) => ApplySuspendState();
    }
    public void Activate(object? parameter)
    {
        ApplySuspendState();
    }
    public void Deactivate()
    {
    }
    /// <summary>
    /// Bo góc thật cho toàn bộ khung web (kể cả nội dung WebView2 vốn là một
    /// surface composition riêng, không chịu CornerRadius của Border cha).
    /// </summary>
    private void ApplyWebCornerClip()
    {
        var w = WebHost.ActualWidth;
        var h = WebHost.ActualHeight;
        if (w <= 0 || h <= 0) return;
        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(WebHost);
            if (_webClipGeometry is null)
            {
                var compositor = visual.Compositor;
                _webClipGeometry = compositor.CreateRoundedRectangleGeometry();
                visual.Clip = compositor.CreateGeometricClip(_webClipGeometry);
            }
            _webClipGeometry.Size = new Vector2((float)w, (float)h);
            _webClipGeometry.CornerRadius = new Vector2(WebCornerRadius, WebCornerRadius);
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("Calculator.WebClip", ex);
        }
    }
    private async void Page_Loaded(object sender, RoutedEventArgs e)
    {
        ApplyWebCornerClip();
        if (_webReady)
        {
            UpdateNavButtons();
            await EnsureLoginFromLauncherAsync(reloadIfNeeded: true);
            ApplySuspendState();
            return;
        }
        if (_initStarted) return;
        _initStarted = true;
        await InitAsync();
    }
    private async Task InitAsync()
    {
        ShowLoading("Đang mở công cụ từ HoYoLAB...");
        try
        {
            await Web.EnsureCoreWebView2Async();
            var core = Web.CoreWebView2;
            if (core is null)
            {
                ShowError(Loc.T("Trình duyệt nhúng chưa sẵn sàng trên máy này."),
                    "Có thể máy chưa cài WebView2 Runtime (WebView2 Evergreen).");
                return;
            }
            core.NavigationStarting += (_, args) =>
            {
                _navigating = true;
                ShowLoading(NiceHost(args.Uri) + " ...");
                UpdateNavButtons();
            };
            core.NavigationCompleted += async (sender, args) =>
            {
                _navigating = false;
                HideOverlays();
                UpdateNavButtons();
                if (!args.IsSuccess)
                {
                    ShowError(Loc.T("Trang không tải được (") + args.WebErrorStatus + ").",
                        "Có thể do mất mạng, URL bị chặn hoặc HoYoLAB đang bảo trì. Thử lại hoặc mở bằng trình duyệt ngoài.");
                    return;
                }
                UrlText.Text = core.Source;
                SyncLanguageFromUrl(core.Source);
                await ApplyZoomAsync();
                await RefreshLoginStateAsync();
            };
            core.SourceChanged += (_, _) =>
            {
                UrlText.Text = core.Source;
                SyncLanguageFromUrl(core.Source);
                UpdateNavButtons();
            };
            core.NewWindowRequested += (_, args) =>
            {
                args.Handled = true;
                OpenExternal(args.Uri);
            };
            core.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            _webReady = true;
            _navigating = false;
            await SyncLoginCookiesAsync();
            Web.Source = new Uri(ToolUrl);
            UrlText.Text = ToolUrl;
            HideOverlays();
            UpdateNavButtons();
            await RefreshLoginStateAsync();
            ApplySuspendState();
        }
        catch (Exception ex)
        {
            _webReady = false;
            ShowError(Loc.T("Không mở được trình duyệt nhúng (có thể máy chưa cài WebView2 Runtime): ") + ex.Message,
                "Bạn vẫn xem được công cụ bằng nút \"Mở trong trình duyệt mặc định\" bên dưới.");
        }
    }
    private void ShowLoading(string text)
    {
        ErrorPanel.Visibility = Visibility.Collapsed;
        LoadingText.Text = text;
        LoadingRing.IsActive = true;
        LoadingPanel.Visibility = Visibility.Visible;
    }
    private void HideOverlays()
    {
        LoadingRing.IsActive = false;
        LoadingPanel.Visibility = Visibility.Collapsed;
        ErrorPanel.Visibility = Visibility.Collapsed;
    }
    private void ShowError(string title, string? detail)
    {
        LoadingRing.IsActive = false;
        LoadingPanel.Visibility = Visibility.Collapsed;
        ErrorTitle.Text = "⚠️ " + title;
        ErrorDetail.Text = detail ?? "";
        ErrorDetail.Visibility = string.IsNullOrEmpty(detail) ? Visibility.Collapsed : Visibility.Visible;
        ErrorPanel.Visibility = Visibility.Visible;
    }
    private static string NiceHost(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) ? "Đang tải " + u.Host : "Đang tải trang";
    private void Back_Click(object sender, RoutedEventArgs e)
    {
        if (!CanUseWeb()) return;
        if (Web.CoreWebView2!.CanGoBack) Web.CoreWebView2.GoBack();
    }
    private void Forward_Click(object sender, RoutedEventArgs e)
    {
        if (!CanUseWeb()) return;
        if (Web.CoreWebView2!.CanGoForward) Web.CoreWebView2.GoForward();
    }
    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        if (!CanUseWeb() || !_navigating) return;
        Web.CoreWebView2!.Stop();
        _navigating = false;
        HideOverlays();
        UpdateNavButtons();
    }
    private void Reload_Click(object sender, RoutedEventArgs e)
    {
        if (!CanUseWeb()) return;
        Web.CoreWebView2!.Reload();
    }
    private void Top_Click(object sender, RoutedEventArgs e)
    {
        if (!CanUseWeb()) return;
        _ = Web.CoreWebView2!.ExecuteScriptAsync("window.scrollTo(0,0);");
    }
    private void Login_Click(object sender, RoutedEventArgs e)
    {
        if (!CanUseWeb()) return;
        Web.CoreWebView2!.Navigate(HoyolabHomeUrl);
    }
    private void BackToTool_Click(object sender, RoutedEventArgs e)
    {
        if (!CanUseWeb()) return;
        Web.CoreWebView2!.Navigate(ToolUrl);
    }
    private void Language_Click(object sender, RoutedEventArgs e)
    {
        if (!CanUseWeb()) return;
        _currentLang = _currentLang == LangVi ? LangEn : LangVi;
        Web.CoreWebView2!.Navigate(ToolUrl);
    }
    private void SyncLanguageFromUrl(string? url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var u))
            SyncLanguageFromQuery(u.Query);
        LangButton.Content = _currentLang == LangEn ? "🌐 English" : Loc.T("🌐 Tiếng Việt");
    }
    private void SyncLanguageFromQuery(string query)
    {
        foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = part.Split('=', 2);
            if (kv.Length != 2 || !kv[0].Equals("lang", StringComparison.OrdinalIgnoreCase)) continue;
            var code = Uri.UnescapeDataString(kv[1]);
            if (string.Equals(code, LangEn, StringComparison.OrdinalIgnoreCase)) _currentLang = LangEn;
            else if (string.Equals(code, LangVi, StringComparison.OrdinalIgnoreCase)) _currentLang = LangVi;
            break;
        }
    }
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => SetZoom(_zoom - 0.1);
    private void ZoomIn_Click(object sender, RoutedEventArgs e) => SetZoom(_zoom + 0.1);
    private void SetZoom(double value)
    {
        _zoom = Math.Clamp(Math.Round(value, 2), 0.5, 2.0);
        ZoomText.Text = (int)Math.Round(_zoom * 100) + "%";
        _ = ApplyZoomAsync();
    }
    private async Task ApplyZoomAsync()
    {
        if (!CanUseWeb()) return;
        try
        {
            var json = "{\"pageScaleFactor\":" + _zoom.ToString("0.00", CultureInfo.InvariantCulture) + "}";
            await Web.CoreWebView2!.CallDevToolsProtocolMethodAsync("Emulation.setPageScaleFactor", json);
        }
        catch
        {
        }
    }
    private void OpenExternal_Click(object sender, RoutedEventArgs e)
    {
        var url = _webReady && Web.CoreWebView2 != null ? Web.CoreWebView2.Source : UrlText.Text;
        OpenExternal(url);
    }
    private void OpenExternal(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) url = CalculatorUrl;
        var (ok, error) = App.Services.GetRequiredService<ShellUtilityService>().OpenUrl(url);
        if (!ok)
            ShowError(Loc.T("Không mở được trình duyệt ngoài."), error);
    }
    private async void Retry_Click(object sender, RoutedEventArgs e)
    {
        ErrorPanel.Visibility = Visibility.Collapsed;
        if (_webReady && Web.CoreWebView2 != null)
        {
            Web.CoreWebView2.Reload();
            return;
        }
        _initStarted = false;
        await InitAsync();
    }
    public void SetLauncherHidden(bool hidden)
    {
        _launcherHidden = hidden;
        ApplySuspendState();
    }
    private void Page_Unloaded(object sender, RoutedEventArgs e)
    {
        ApplySuspendState();
    }
    private async void ApplySuspendState()
    {
        if (!CanUseWeb()) return;
        var core = Web.CoreWebView2!;
        var shouldSuspend = _launcherHidden || !IsLoaded;
        if (shouldSuspend == _suspended) return;
        try
        {
            if (shouldSuspend)
            {
                _suspended = await core.TrySuspendAsync();
            }
            else
            {
                core.Resume();
                _suspended = false;
            }
        }
        catch
        {
            _suspended = false;
        }
    }
    private bool CanUseWeb() => _webReady && Web.CoreWebView2 != null;
    private void UpdateNavButtons()
    {
        var core = _webReady ? Web.CoreWebView2 : null;
        BackButton.IsEnabled = core?.CanGoBack == true;
        ForwardButton.IsEnabled = core?.CanGoForward == true;
    }
    private async Task RefreshLoginStateAsync() => SetLoginChip(await ReadWebLoginAsync());
    private async Task<bool?> ReadWebLoginAsync()
    {
        if (!CanUseWeb()) return null;
        try
        {
            var cm = Web.CoreWebView2!.CookieManager;
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var url in new[] { HoyolabHomeUrl, "https://act.hoyolab.com" })
            {
                var list = await cm.GetCookiesAsync(url);
                if (list is null) continue;
                foreach (var c in list) map[c.Name] = c.Value;
            }
            return HasLoginTokens(map);
        }
        catch
        {
            return null;
        }
    }
    private static bool HasLoginTokens(IReadOnlyDictionary<string, string> cookies) =>
        (cookies.ContainsKey("ltoken_v2") && cookies.ContainsKey("ltuid_v2"))
        || (cookies.ContainsKey("ltoken") && cookies.ContainsKey("ltuid"))
        || cookies.ContainsKey("cookie_token_v2");
    private static string? LauncherCookie()
    {
        try
        {
            return App.Services.GetRequiredService<AppStateService>()
                .Database.Settings?.HoYoLabCheckIn?.Cookie;
        }
        catch
        {
            return null;
        }
    }
    private async Task SyncLoginCookiesAsync()
    {
        if (!CanUseWeb()) return;
        var pairs = ParseCookiePairs(LauncherCookie());
        if (pairs.Count == 0) return;
        try
        {
            var cm = Web.CoreWebView2!.CookieManager;
            foreach (var (name, value) in pairs)
            {
                var cookie = cm.CreateCookie(name, value, ".hoyolab.com", "/");
                cookie.IsSecure = true;
                cookie.SameSite = CoreWebView2CookieSameSiteKind.None;
                cookie.Expires = DateTimeOffset.UtcNow.AddDays(30).ToUnixTimeSeconds();
                cm.AddOrUpdateCookie(cookie);
            }
        }
        catch
        {
        }
    }
    private async Task EnsureLoginFromLauncherAsync(bool reloadIfNeeded)
    {
        if (!CanUseWeb()) return;
        var webLogin = await ReadWebLoginAsync();
        if (webLogin == true) return;
        if (!HoYoLabCheckInService.HasCredentials(LauncherCookie())) return;
        await SyncLoginCookiesAsync();
        await RefreshLoginStateAsync();
        if (reloadIfNeeded && (await ReadWebLoginAsync()) == true)
            Web.CoreWebView2!.Reload();
    }
    private static Dictionary<string, string> ParseCookiePairs(string? raw)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(raw)) return result;
        foreach (var part in raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0) continue;
            var name = part[..eq].Trim();
            var value = part[(eq + 1)..].Trim();
            if (name.Length > 0 && value.Length > 0) result[name] = value;
        }
        return result;
    }
    private void SetLoginChip(bool? loggedIn)
    {
        switch (loggedIn)
        {
            case true:
                LoginChipText.Text = Loc.T("✅ Đã đăng nhập HoYoLAB");
                LoginChip.Background = ThemeService.GetBrush("AppAccentSoftBrush");
                break;
            default:
                LoginChipText.Text = loggedIn == false
                    ? "👤 Chưa đăng nhập"
                    : "Đang kiểm tra đăng nhập...";
                LoginChip.Background = ThemeService.GetBrush("AppFieldBrush");
                break;
        }
    }
}
