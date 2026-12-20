using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HoYoLauncherModsWinUI.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
namespace HoYoLauncherModsWinUI.Views;
public sealed class RedeemCodeRow
{
    public string Code { get; set; } = "";
    public string Note { get; set; } = "";
    public bool Done { get; set; }
}
public sealed class RedeemServerItem
{
    public string DisplayName { get; set; } = "";
    public override string ToString() => DisplayName;
}
public sealed partial class HoYoLabRedeemWindow : Window
{
    private const string HelperJs = @"window.__wfRedeem = {
  state: function () {
    const q = s => document.querySelector(s);
    const inp = q('#cdkey__code'), btn = q('.cdkey-form__submit');
    const user = q('.cdkey__user-btn'), sbtn = q('.cdkey-select__btn'), chr = q('#cdkey__character');
    const errs = [];
    document.querySelectorAll('.cdkey-form__error').forEach(e => {
      const t = (e.innerText || '').trim();
      if (t) errs.push(t);
    });
    return {
      ready: !!(inp && btn),
      loggedIn: !!user && !/vui lòng|please log ?in/i.test(user.innerText || ''),
      server: sbtn ? (sbtn.innerText || '').trim() : '',
      charName: chr ? (chr.value || '') : '',
      code: inp ? (inp.value || '') : '',
      disabled: btn ? btn.disabled === true : true,
      errors: errs
    };
  },
  dismissCookie: function () {
    const b = [].slice.call(document.querySelectorAll('button')).find(x => /^(ok|accept|đồng ý|agree)$/i.test((x.innerText || '').trim()));
    if (b) { b.click(); return true; }
    return false;
  },
  selectServer: function (name) {
    const btn = document.querySelector('.cdkey-select__btn');
    if (!btn) return false;
    const cur = (btn.innerText || '').trim();
    if (cur === name || cur.indexOf(name) === 0) return true;
    btn.click();
    const opt = [].slice.call(document.querySelectorAll('.cdkey-select__option'))
                    .find(o => (o.innerText || '').trim() === name);
    if (opt) { opt.click(); return true; }
    return false;
  },
  setCode: function (code) {
    const inp = document.querySelector('#cdkey__code');
    if (!inp) return false;
    const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set;
    setter.call(inp, code);
    inp.dispatchEvent(new Event('input',  { bubbles: true }));
    inp.dispatchEvent(new Event('change', { bubbles: true }));
    return inp.value === code;
  },
  submit: function () {
    const btn = document.querySelector('.cdkey-form__submit');
    if (!btn || btn.disabled) return false;
    btn.click();
    return true;
  },
  login: function () {
    const b = document.querySelector('.cdkey__user-btn') || document.querySelector('.login__btn');
    if (!b) return false;
    b.click();
    return true;
  }
};";
    private sealed class PageState
    {
        public bool ready { get; set; }
        public bool loggedIn { get; set; }
        public string server { get; set; } = "";
        public string charName { get; set; } = "";
        public string code { get; set; } = "";
        public bool disabled { get; set; }
        public string[] errors { get; set; } = Array.Empty<string>();
    }
    private readonly RedeemCodeService _svc;
    private readonly AppStateService _state;
    private List<RedeemCodeEvent> _events = new();
    private RedeemCodeState _redeemState = new();
    private static readonly JsonSerializerOptions PageJson =
        new() { PropertyNameCaseInsensitive = true };
    private CancellationTokenSource? _cts;
    private bool _running;
    private bool _webReady;
    private bool _fillingServers;
    private readonly Stopwatch _sinceLastSubmit = Stopwatch.StartNew();
    public event Action? RedeemStateChanged;
    public HoYoLabRedeemWindow(RedeemCodeService service, AppStateService state)
    {
        InitializeComponent();
        ThemeService.RegisterStandaloneWindow(RootGrid);
        FontScaleService.RegisterWindow(RootGrid);
        _svc = service;
        _state = state;
        Title = Loc.T("Đổi mã quà Genshin");
        SetupWindowChrome();
        RootGrid.Loaded += (_, _) =>
        {
            if (_loadedOnce) return;
            _loadedOnce = true;
            OnLoaded();
        };
    }
    private bool _loadedOnce;
    private void SetupWindowChrome()
    {
        try
        {
            var iconPath = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
            if (System.IO.File.Exists(iconPath)) AppWindow.SetIcon(iconPath);
            AppWindow.Resize(new Windows.Graphics.SizeInt32 { Width = 1180, Height = 860 });
            if (AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter)
            {
                presenter.IsResizable = true;
                presenter.IsMaximizable = true;
                presenter.IsMinimizable = true;
            }
        }
        catch {   }
    }
    private string DataPath
    {
        get
        {
            var p = _state.Database.Settings.DataPath;
            return string.IsNullOrWhiteSpace(p) ? AppContext.BaseDirectory : p;
        }
    }
    private async void OnLoaded()
    {
        LoadFromDisk();
        BuildServerBox();
        await RefreshCodesAsync(silent: false);
        await InitWebAsync();
    }
    private string SelectedServer =>
        _state.Database.Settings.HoYoLabCheckIn?.RedeemServer is { Length: > 0 } s
            ? s
            : RedeemCodeService.DefaultServer;
    private void SaveSelectedServer(string server)
    {
        var cfg = _state.Database.Settings.HoYoLabCheckIn;
        if (cfg is null || cfg.RedeemServer == server) return;
        cfg.RedeemServer = server;
        _state.SaveDatabase();
    }
    private void LoadFromDisk()
    {
        var path = DataPath;
        _redeemState = _svc.LoadState(path);
        _events = _svc.LoadCache(path) ?? new List<RedeemCodeEvent>();
    }
    private void BuildServerBox()
    {
        _fillingServers = true;
        ServerBox.ItemsSource = RedeemCodeService.Servers
            .Select(s => new RedeemServerItem { DisplayName = s }).ToList();
        var idx = Math.Max(0, RedeemCodeService.Servers.ToList()
            .FindIndex(s => string.Equals(s, SelectedServer, StringComparison.OrdinalIgnoreCase)));
        ServerBox.SelectedIndex = idx;
        _fillingServers = false;
    }
    private async Task RefreshCodesAsync(bool silent)
    {
        var path = DataPath;
        var cached = _svc.LoadCache(path);
        if (cached is not null) _events = cached;
        try
        {
            _events = await _svc.FetchAsync(path);
            var st = _svc.LoadState(path);
            st.LastFetchUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var notices = _svc.CollectNewNotices(_events, st);
            _svc.SaveState(path, st);
            _redeemState = st;
            if (notices.Count > 0)
            {
                var toast = App.Services.GetRequiredService<WindowsToastService>();
                foreach (var n in notices)
                {
                    var body = string.IsNullOrEmpty(n.Rewards) ? n.Title : $"{n.Title} — {n.Rewards}";
                    toast.Show("🎁 Mã quà mới: " + n.Code, body);
                    Log(Loc.Tf("🎁 Mã mới: {0} — {1}", n.Code, body));
                }
            }
            Log(Loc.Tf("Đã tải danh sách mã: {0} sự kiện.", _events.Count));
        }
        catch (Exception ex)
        {
            Log("Không tải được danh sách mã: " + ex.Message);
            if (!silent && _events.Count == 0)
                StatusText.Text = Loc.T("Chưa có danh sách mã — bấm 🔄 Làm mới sau khi có mạng.");
        }
        RebuildQueue();
    }
    private async Task InitWebAsync()
    {
        try
        {
            await webView.EnsureCoreWebView2Async();
            var core = webView.CoreWebView2;
            if (core is null) { ShowError(Loc.T("Trình duyệt nhúng chưa sẵn sàng."), null); return; }
            await core.AddScriptToExecuteOnDocumentCreatedAsync(HelperJs);
            await HoYoLabCookieSync.SyncAsync(core, HoYoLabCookieSync.GetLauncherCookie());
            core.NavigationCompleted += async (_, args) =>
            {
                if (!args.IsSuccess) return;
                await SafeCallAsync("window.__wfRedeem && window.__wfRedeem.dismissCookie()");
            };
            core.NewWindowRequested += (sender, args) =>
            {
                args.Handled = true;
                _ = ShowLoginPopupAsync(args.Uri);
            };
            core.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
            _webReady = true;
            webView.Source = new Uri(RedeemCodeService.RedeemPageUrl);
            StatusText.Text = Loc.T("Trang đổi mã đang mở. Nếu chưa đăng nhập, hãy bấm \"Đăng Nhập\" trên trang.");
        }
        catch (Exception ex)
        {
            ShowError(Loc.T("Không mở được trình duyệt nhúng (máy có thể chưa cài WebView2 Runtime): ") + ex.Message,
                "Bạn vẫn đổi mã được bằng cách mở trang bằng trình duyệt mặc định, nhưng khi đó " +
                "launcher không tự điền mã giúp được.");
        }
    }
    private void ShowError(string title, string? detail)
    {
        ErrorTitle.Text = "⚠️ " + title;
        ErrorDetail.Text = detail ?? "";
        ErrorDetail.Visibility = string.IsNullOrEmpty(detail) ? Visibility.Collapsed : Visibility.Visible;
        ErrorPanel.Visibility = Visibility.Visible;
    }
    private void RebuildQueue()
    {
        var rows = new List<RedeemCodeRow>();
        var done = new HashSet<string>(_redeemState.Redeemed, StringComparer.OrdinalIgnoreCase);
        foreach (var ev in _events.OrderByDescending(e => e.ValidDate ?? DateTime.MinValue))
        {
            foreach (var code in ev.Codes)
            {
                var international = RedeemCodeEvent.IsInternationalCode(code);
                var already = done.Contains(code);
                rows.Add(new RedeemCodeRow
                {
                    Code = code,
                    Note = already ? Loc.T("✅ Đã nhập")
                         : !international ? "🇨🇳 Chỉ dùng cho máy chủ Trung Quốc"
                         : ev.IsExpired ? "⌛ Đã hết hạn"
                         : Loc.Tf("🕒 Hết hạn {0}", ev.Valid),
                    Done = already || !international || ev.IsExpired
                });
            }
        }
        CodeList.ItemsSource = rows;
        var pendingCount = RedeemCodeService.PendingInternational(_events, _redeemState).Sum(e => e.Codes.Count);
        var doneCount = rows.Count(r => r.Done);
        StatusText.Text = pendingCount > 0
            ? Loc.Tf("{0} mã quốc tế chờ nhập · {1}/{2} mã không cần nhập.", pendingCount, doneCount, rows.Count)
            : "Không còn mã quốc tế nào chờ nhập.";
    }
    private async void Start_Click(object sender, RoutedEventArgs e) => await RunAutoRedeemAsync();
    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
        Log("⏹ Đã yêu cầu dừng.");
    }
    private async Task RunAutoRedeemAsync()
    {
        if (_running) return;
        if (!_webReady)
        {
            ShowError(Loc.T("Trang đổi mã chưa sẵn sàng."), Loc.T("Đợi trang tải xong rồi bấm lại, hoặc mở bằng trình duyệt ngoài."));
            return;
        }
        var queue = RedeemCodeService.PendingInternational(_events, _redeemState);
        var codes = queue.SelectMany(e => e.Codes.Select(c => (Event: e.Title, Code: c))).ToList();
        if (codes.Count == 0)
        {
            Log("Không có mã quốc tế nào chờ nhập.");
            return;
        }
        var ready = await WaitForAsync(async () => (await ReadStateAsync())?.ready == true, 20,
            "Trang đổi mã chưa sẵn sàng.");
        if (!ready) return;
        var st = await ReadStateAsync();
        if (st is null || !st.loggedIn)
        {
            Log("⚠️ Chưa đăng nhập HoYoVerse — mở popup đăng nhập, xong launcher tự chạy tiếp.");
            await StartLoginAsync();
            if ((await ReadStateAsync())?.loggedIn != true)
            {
                StatusText.Text = Loc.T("Cần đăng nhập trước khi nhập mã (xem khung bên phải).");
                return;
            }
        }
        var server = ServerBox.SelectedItem is RedeemServerItem s ? s.DisplayName : RedeemCodeService.DefaultServer;
        Log(Loc.Tf("🌐 Đặt máy chủ: {0}", server));
        await SafeCallAsync($"window.__wfRedeem && window.__wfRedeem.selectServer({JsonSerializer.Serialize(server)})");
        await WaitForAsync(async () =>
        {
            var s2 = await ReadStateAsync();
            return s2 is not null && (s2.server.Contains(server, StringComparison.OrdinalIgnoreCase)
                                      || string.IsNullOrEmpty(s2.server));
        }, 10, "Không chọn được máy chủ trên trang.");
        await WaitForAsync(async () =>
        {
            var s2 = await ReadStateAsync();
            return s2 is not null && !string.IsNullOrEmpty(s2.charName);
        }, 12, "Trang chưa lấy được tên nhân vật.");
        _running = true;
        _cts = new CancellationTokenSource();
        StartButton.IsEnabled = false;
        StopButton.IsEnabled = true;
        int ok = 0, fail = 0;
        var summary = new List<string>();
        try
        {
            var index = 0;
            foreach (var item in codes)
            {
                index++;
                _cts.Token.ThrowIfCancellationRequested();
                var wait = RedeemCodeService.MinIntervalBetweenCodes - _sinceLastSubmit.Elapsed;
                if (wait > TimeSpan.Zero) await Task.Delay(wait, _cts.Token);
                StatusText.Text = Loc.Tf("Đang nhập mã {0}/{1}: {2}", index, codes.Count, item.Code);
                Log($"▶ [{index}/{codes.Count}] {item.Code} — {item.Event}");
                var before = await ReadStateAsync();
                if (!await SafeCallAsync($"window.__wfRedeem && window.__wfRedeem.setCode({JsonSerializer.Serialize(item.Code)})", false))
                {
                    Log("   ⚠️ Không điền được mã (trang đổi cấu trúc?).");
                    fail++;
                    summary.Add(Loc.Tf("{0}: không điền được", item.Code));
                    continue;
                }
                await Task.Delay(150, _cts.Token);
                var clicked = await SafeCallAsync("window.__wfRedeem && window.__wfRedeem.submit()", false);
                _sinceLastSubmit.Restart();
                if (!clicked)
                {
                    Log("   ⚠️ Nút \"Xác nhận đổi\" đang bị khoá — bỏ qua mã này.");
                    fail++;
                    summary.Add(Loc.Tf("{0}: nút bị khoá", item.Code));
                    continue;
                }
                var message = await WaitForResultAsync(before, _cts.Token);
                var okResult = IsSuccessMessage(message);
                var definitive = okResult || IsDefinitiveFailure(message);
                if (definitive)
                {
                    _redeemState.Redeemed.Add(item.Code);
                    _svc.SaveState(DataPath, _redeemState);
                    if (okResult) ok++; else fail++;
                    summary.Add($"{item.Code}: {(okResult ? "✅ " : "⚠️ ")}{Shorten(message)}");
                }
                else
                {
                    fail++;
                    summary.Add($"{item.Code}: ❓ {Shorten(message)}");
                }
                Log(okResult ? $"   ✅ {Shorten(message)}" : $"   {Shorten(message)}");
            }
        }
        catch (OperationCanceledException)
        {
            Log("⏹ Đã dừng theo yêu cầu.");
        }
        catch (Exception ex)
        {
            Log("⚠️ Lỗi: " + ex.Message);
        }
        finally
        {
            _running = false;
            StartButton.IsEnabled = true;
            StopButton.IsEnabled = false;
            _redeemState.LastRedeemUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            _redeemState.LastResult = Loc.Tf("Nhập {0}/{1} mã vừa rồi.", ok, ok + fail);
            _svc.SaveState(DataPath, _redeemState);
            StatusText.Text = _redeemState.LastResult;
            RebuildQueue();
            RedeemStateChanged?.Invoke();
        }
    }
    private async Task<string> WaitForResultAsync(PageState? before, CancellationToken ct)
    {
        var beforeText = string.Join(" | ", before?.errors ?? Array.Empty<string>());
        for (var i = 0; i < 12; i++)
        {
            ct.ThrowIfCancellationRequested();
            await Task.Delay(400, ct);
            var now = await ReadStateAsync();
            if (now is null) continue;
            var text = string.Join(" | ", now.errors);
            if (!string.IsNullOrEmpty(text) && text != beforeText) return text;
            if (!string.IsNullOrEmpty(before?.code) && string.IsNullOrEmpty(now.code))
                return Loc.T("Đã xử lý (trang đã xoá ô nhập) — xem trên trang.");
        }
        return Loc.T("Không nhận được phản hồi từ trang (thử lại sau).");
    }
    private static bool IsSuccessMessage(string message)
    {
        var m = message.ToLowerInvariant();
        return m.Contains("thành công") || m.Contains("đã đổi") || m.Contains("success")
               || m.Contains("đã nhận") || m.Contains("exchanged");
    }
    private static bool IsDefinitiveFailure(string message)
    {
        var m = message.ToLowerInvariant();
        return m.Contains("không hợp lệ") || m.Contains("không tồn tại") || m.Contains("đã sử dụng")
               || m.Contains("hết hạn") || m.Contains("invalid") || m.Contains("expired")
               || m.Contains("đã dùng") || m.Contains("used") || m.Contains("đã quá");
    }
    private static string Shorten(string message)
    {
        var m = message.Replace("\r", " ").Replace("\n", " ").Trim();
        return m.Length <= 160 ? m : m[..160] + "…";
    }
    private async Task<PageState?> ReadStateAsync()
    {
        var json = await EvalJsonAsync("window.__wfRedeem ? window.__wfRedeem.state() : null");
        if (string.IsNullOrEmpty(json) || json == "null") return null;
        try { return JsonSerializer.Deserialize<PageState>(json!, PageJson); }
        catch { return null; }
    }
    private async Task<string?> EvalJsonAsync(string js)
    {
        if (!CanUseWeb()) return null;
        try
        {
            var raw = await webView.CoreWebView2!.ExecuteScriptAsync("JSON.stringify(" + js + ")");
            return JsonSerializer.Deserialize<string>(raw);
        }
        catch
        {
            return null;
        }
    }
    private async Task<bool> SafeCallAsync(string js, bool retTrueOnNull = true)
    {
        if (!CanUseWeb()) return retTrueOnNull;
        try
        {
            var raw = await webView.CoreWebView2!.ExecuteScriptAsync("JSON.stringify(" + js + ")");
            return JsonSerializer.Deserialize<bool>(raw);
        }
        catch
        {
            return retTrueOnNull;
        }
    }
    private async Task<bool> WaitForAsync(Func<Task<bool>> condition, int seconds, string? logIfFail = null)
    {
        for (var i = 0; i < seconds * 2; i++)
        {
            if (await condition()) return true;
            await Task.Delay(500);
        }
        if (logIfFail is not null) Log("⚠️ " + logIfFail);
        return false;
    }
    private bool CanUseWeb() => _webReady && webView.CoreWebView2 != null;
    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        StartButton.IsEnabled = false;
        try { await RefreshCodesAsync(silent: false); }
        finally { StartButton.IsEnabled = !_running; }
        RedeemStateChanged?.Invoke();
    }
    private void ServerBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_fillingServers) return;
        if (ServerBox.SelectedItem is not RedeemServerItem item) return;
        SaveSelectedServer(item.DisplayName);
        _ = SafeCallAsync($"window.__wfRedeem && window.__wfRedeem.selectServer({JsonSerializer.Serialize(item.DisplayName)})");
        RedeemStateChanged?.Invoke();
    }
    private void OpenExternal_Click(object sender, RoutedEventArgs e)
    {
        var url = webView.CoreWebView2?.Source ?? RedeemCodeService.RedeemPageUrl;
        OpenExternal(url);
    }
    private void OpenExternal(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) url = RedeemCodeService.RedeemPageUrl;
        var (ok, error) = App.Services.GetRequiredService<ShellUtilityService>().OpenUrl(url);
        if (!ok) ShowError(Loc.T("Không mở được trình duyệt ngoài."), error);
    }
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private async void Login_Click(object sender, RoutedEventArgs e) => await StartLoginAsync();
    private async Task StartLoginAsync()
    {
        var ok = await SafeCallAsync("window.__wfRedeem && window.__wfRedeem.login()", false);
        if (!ok)
        {
            StatusText.Text = Loc.T("Bấm nút \"Đăng Nhập\" trên trang web để đăng nhập.");
            return;
        }
        StatusText.Text = Loc.T("Đăng nhập trong khung con… xong sẽ tự quay lại.");
        Log("🔐 Đang đăng nhập (khung con, cùng phiên trình duyệt của launcher).");
        await WatchForLoginAsync(TimeSpan.FromMinutes(3));
    }
    private async Task WatchForLoginAsync(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(1000);
            if (_cts is { IsCancellationRequested: true }) return;
            var st = await ReadStateAsync();
            if (st?.loggedIn != true) continue;
            CloseLoginPopup();
            StatusText.Text = Loc.T("✅ Đã đăng nhập — sẵn sàng nhập mã.");
            Log("✅ Đăng nhập thành công. Bấm ▶ Nhập tự động để chạy tiếp.");
            return;
        }
        StatusText.Text = Loc.T("Chưa đăng nhập xong — thử lại hoặc đăng nhập tay trên trang.");
    }
    private async Task ShowLoginPopupAsync(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        try
        {
            if (loginWeb.CoreWebView2 is null)
            {
                await loginWeb.EnsureCoreWebView2Async();
                if (loginWeb.CoreWebView2 is not null)
                {
                    loginWeb.CoreWebView2.NewWindowRequested += (sender, args) =>
                    {
                        args.Handled = true;
                        if (Uri.TryCreate(args.Uri, UriKind.Absolute, out var next))
                            loginWeb.Source = next;
                    };
                }
            }
            loginWeb.Source = new Uri(url);
            loginWeb.Visibility = Visibility.Visible;
            StatusText.Text = Loc.T("Đăng nhập trong khung con… xong sẽ tự quay lại trang đổi mã.");
        }
        catch (Exception ex)
        {
            Log("Không mở được khung đăng nhập: " + ex.Message);
            OpenExternal(url);
        }
    }
    private void CloseLoginPopup()
    {
        loginWeb.Visibility = Visibility.Collapsed;
        try { loginWeb.Source = new Uri("about:blank"); } catch {   }
    }
    private void Log(string message)
    {
        var line = $"[{DateTime.Now:HH:mm:ss}] {message}";
        LogPanel.Children.Add(new TextBlock
        {
            Text = line,
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Foreground = ThemeService.GetBrush("AppTextSecondaryBrush")
        });
    }
}