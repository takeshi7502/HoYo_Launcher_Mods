using System;
using System.Collections.Generic;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using HoYoLauncherModsWinUI.Models;
using HoYoLauncherModsWinUI.Services;
namespace HoYoLauncherModsWinUI.Views;
public sealed partial class HoYoLabProfilePage : Page, ICachedPage
{
    private readonly HoYoLabProfileService _profile;
    private readonly HoYoLabCheckInService _checkIn;
    private DispatcherQueueTimer? _timer;
    private bool _isRefreshing;
    private HoYoLabProfile? _loaded;
    private static LauncherSettings Settings =>
        App.Services.GetRequiredService<AppStateService>().Database.Settings;
    public HoYoLabProfilePage()
    {
        InitializeComponent();
        _profile = App.Services.GetRequiredService<HoYoLabProfileService>();
        _checkIn = App.Services.GetRequiredService<HoYoLabCheckInService>();
        GenderText.Text = "";
        UidText.Text = "";
        EmailText.Text = "";
    }
    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        Activate(e.Parameter);
    }
    public void Activate(object? parameter)
    {
        EnsureTimer();
        _timer?.Start();
        UpdateCycleCard();
        RenderAccountBar();
        if (_loaded is null || DateTime.Now - _loaded.FetchedLocal >= DevSettingsService.Instance.ProfileRefreshInterval())
            _ = RefreshAsync();
    }
    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        _timer?.Stop();
        base.OnNavigatedFrom(e);
        Deactivate();
    }
    public void Deactivate()
    {
        _timer?.Stop();
    }
    private void EnsureTimer()
    {
        if (_timer is null)
        {
            _timer = App.MainWindow?.DispatcherQueue?.CreateTimer();
            if (_timer is not null)
                _timer.Tick += (_, _) => _ = RefreshAsync(silent: true);
        }
        if (_timer is not null)
            _timer.Interval = DevSettingsService.Instance.ProfileRefreshInterval();
    }
    private async void RefreshButton_Click(object sender, RoutedEventArgs e) => await RefreshAsync();
    private async System.Threading.Tasks.Task RefreshAsync(bool silent = false)
    {
        if (_isRefreshing) return;
        _isRefreshing = true;
        try
        {
            RefreshButton.IsEnabled = false;
            var settings = Settings;
            var cookie = settings.HoYoLabCheckIn?.Cookie;
            if (string.IsNullOrWhiteSpace(cookie) || !HoYoLabCheckInService.HasCredentials(cookie))
            {
                _loaded = null;
                ShowNotLoggedIn();
                return;
            }
            HoYoLabProfile data;
            try
            {
                data = await _profile.FetchAsync(cookie);
            }
            catch (Exception ex)
            {
                if (!silent)
                {
                    StatusText.Foreground = ThemeService.GetBrush("AppDangerBrush");
                    StatusText.Text = Loc.Tf("❌ Không lấy được thông tin HoYoLAB: {0}", ex.Message);
                }
                return;
            }
            _loaded = data;
            ApplyProfileName(data);
            Render(data);
            await RenderCheckInAsync(settings);
            UpdateCycleCard();
            RenderAccountBar();
            StatusText.Foreground = ThemeService.GetBrush("AppAccentBrush");
            StatusText.Text = silent ? "" : Loc.T("✅ Đã làm mới thông tin tài khoản HoYoLAB.");
        }
        finally
        {
            _isRefreshing = false;
            RefreshButton.IsEnabled = true;
        }
    }
    private void ShowNotLoggedIn()
    {
        NotLoggedInCard.Visibility = Visibility.Visible;
        StatsCard.Visibility = Visibility.Collapsed;
        GamesCard.Visibility = Visibility.Collapsed;
        CheckInCard.Visibility = Visibility.Collapsed;
        AccountCard.Visibility = Visibility.Collapsed;
        CycleCard.Visibility = Visibility.Collapsed;
        NameText.Text = Loc.T("Chưa đăng nhập HoYoLAB");
        BioText.Text = "";
        GenderText.Text = "";
        UidText.Text = "";
        EmailText.Text = "";
        LastRefreshText.Text = "";
        AvatarImage.Visibility = Visibility.Collapsed;
        AvatarFallback.Visibility = Visibility.Visible;
        StatusText.Foreground = ThemeService.GetBrush("AppDangerBrush");
        StatusText.Text = Loc.T("🔒 Tab này cần cookie đăng nhập HoYoLAB.");
    }
    private void Render(HoYoLabProfile p)
    {
        NotLoggedInCard.Visibility = Visibility.Collapsed;
        StatsCard.Visibility = Visibility.Visible;
        GamesCard.Visibility = Visibility.Visible;
        CheckInCard.Visibility = Visibility.Visible;
        AccountCard.Visibility = Visibility.Visible;
        CycleCard.Visibility = Visibility.Visible;
        NameText.Text = string.IsNullOrEmpty(p.Nickname) ? Loc.T("(không có tên)") : p.Nickname;
        BioText.Text = p.Introduce ?? "";
        GenderText.Text = Loc.T(p.GenderText);
        UidText.Text = $"UID: {p.HoYoLabUid}";
        EmailText.Text = p.EmailMasked ?? "";
        LastRefreshText.Text = Loc.Tf("Cập nhật {0:HH:mm dd/MM/yyyy}", p.FetchedLocal);
        RenderAvatar(p.AvatarUrl);
        RenderStats(p.CommunityStats);
        RenderGames(p.Games);
        RenderAccountInfo(p);
    }
    private void RenderAvatar(string url)
    {
        if (string.IsNullOrWhiteSpace(url) || url == "-1" ||
            (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)))
        {
            AvatarImage.Visibility = Visibility.Collapsed;
            AvatarFallback.Visibility = Visibility.Visible;
            return;
        }
        AvatarImage.Source = new BitmapImage(new Uri(url));
        AvatarImage.Visibility = Visibility.Visible;
        AvatarFallback.Visibility = Visibility.Collapsed;
    }
    private void RenderAccountInfo(HoYoLabProfile p)
    {
        AccountLine1.Text = $"HoYoLAB UID: {p.HoYoLabUid}";
        AccountLine2.Text = Loc.Tf("Giới tính: {0}", Loc.T(p.GenderText));
        AccountLine3.Text = string.IsNullOrEmpty(p.EmailMasked) ? "Email: (không công khai)" : $"Email: {p.EmailMasked}";
        var totalCharacters = 0;
        var totalAchievements = 0;
        var deepestAbyss = "";
        string? highestLevel = null;
        string? highestLevelGame = null;
        foreach (var g in p.Games)
        {
            if (highestLevel == null && int.TryParse(g.Level, out var lv))
            {
                highestLevel = g.Level;
                highestLevelGame = g.GameName;
            }
            foreach (var s in g.Stats)
            {
                if (s.Label == "Nhân vật đã có" && int.TryParse(s.Value, out var chars))
                    totalCharacters += chars;
                else if (s.Label == "Thành tựu" && int.TryParse(s.Value, out var ach))
                    totalAchievements += ach;
                else if (s.Label == "Vực sâu" && !string.IsNullOrEmpty(s.Value))
                    deepestAbyss = s.Value;
            }
        }
        var parts = new List<string> { Loc.Tf("Số game đã liên kết: {0}", p.Games.Count) };
        if (totalCharacters > 0) parts.Add(Loc.Tf("Tổng nhân vật (Genshin): {0}", totalCharacters));
        if (totalAchievements > 0) parts.Add(Loc.Tf("Tổng thành tựu: {0}", totalAchievements));
        if (!string.IsNullOrEmpty(deepestAbyss)) parts.Add(Loc.Tf("Vực sâu: {0}", deepestAbyss));
        if (highestLevel != null) parts.Add(Loc.Tf("Cấp cao nhất: {0} ({1})", highestLevel, highestLevelGame));
        AccountSummary.Text = string.Join("  •  ", parts);
    }
    private async System.Threading.Tasks.Task RenderCheckInAsync(LauncherSettings settings)
    {
        var cfg = settings.HoYoLabCheckIn;
        var status = await _checkIn.GetStatusAsync(settings);
        if (status is null)
        {
            CheckInTodayText.Text = "—";
            CheckInTotalText.Text = Loc.T("Không đọc được trạng thái điểm danh.");
            CheckInRewardText.Text = "";
        }
        else
        {
            CheckInTodayText.Text = status.IsSignedToday
                ? Loc.T("✅ Đã điểm danh hôm nay")
                : Loc.T("❌ Chưa điểm danh hôm nay");
            CheckInTotalText.Text = Loc.Tf("Tổng số ngày điểm danh: {0}", status.TotalSignDays);
            CheckInRewardText.Text = status.TodayReward > 0
                ? Loc.Tf("Phần thưởng hôm nay: {0}", status.TodayReward)
                : Loc.T("Phần thưởng hôm nay: (chưa điểm)");
        }
        if (cfg is null || cfg.LastCheckInUtc <= 0)
        {
            CheckInLastText.Text = Loc.T("Lần điểm danh gần nhất: chưa có");
            CheckInNextText.Text = Loc.T("Điểm danh tự động kế tiếp: khi vào game hoặc theo chu kỳ.");
            return;
        }
        var last = DateTimeOffset.FromUnixTimeSeconds(cfg.LastCheckInUtc).ToLocalTime();
        var cycle = DevSettingsService.Instance.CheckInInterval();
        var next = last + cycle;
        CheckInLastText.Text = Loc.Tf("Lần điểm danh gần nhất: {0:HH:mm dd/MM/yyyy}", last);
        CheckInNextText.Text = next > DateTimeOffset.Now
            ? Loc.Tf("Điểm danh tự động kế tiếp: {0:HH:mm dd/MM/yyyy}", next)
            : Loc.T("Điểm danh tự động kế tiếp: đã tới chu kỳ — lần quét định kỳ kế tiếp sẽ chạy.");
    }
    private void UpdateCycleCard()
    {
        var cycle = DevSettingsService.Instance.ProfileRefreshInterval();
        CycleIntervalText.Text = Loc.Tf("Chu kỳ làm mới: mỗi {0:0.#} phút", cycle.TotalMinutes);
        if (_loaded is null)
        {
            CycleNextText.Text = Loc.T("Chưa tải dữ liệu lần nào trong phiên này.");
        }
        else
        {
            var next = _loaded.FetchedLocal + cycle;
            CycleNextText.Text = Loc.Tf("Lần cập nhật cuối: {0:HH:mm dd/MM/yyyy}  •  ", _loaded.FetchedLocal) +
                                  Loc.Tf("kế tiếp: {0:HH:mm dd/MM/yyyy}", next);
        }
        var settings = Settings.HoYoLabCheckIn;
        var loggedIn = settings is not null && HoYoLabCheckInService.HasCredentials(settings.Cookie);
        CycleCookieText.Text = loggedIn
            ? "Cookie đăng nhập HoYoLAB: ✅ hợp lệ"
            : "Cookie đăng nhập HoYoLAB: ❌ chưa đăng nhập";
    }
    // ------------------------------------------------------------------
    // Quản lý nhiều tài khoản HoYoLAB (tối đa 5)
    // ------------------------------------------------------------------

    private HoYoLabLoginWindow? _addAccountWin;

    /// <summary>
    /// Vẽ lại thanh chọn tài khoản. Tài khoản có viền accent + nhãn "CHÍNH" là tài khoản
    /// đang cấp dữ liệu cho tab này, tab Khởi chạy và Túi đồ.
    /// </summary>
    private void RenderAccountBar()
    {
        var settings = Settings;
        var accounts = HoYoLabAccounts.List(settings);
        var main = HoYoLabAccounts.MainAccount(settings);
        var full = accounts.Count >= HoYoLabAccounts.MaxAccounts;

        AccountsHeaderText.Text = Loc.Tf("TÀI KHOẢN HOYOLAB ({0}/{1})", accounts.Count, HoYoLabAccounts.MaxAccounts);
        AddAccountButton.Content = full
            ? Loc.Tf("Đã đủ {0} tài khoản", HoYoLabAccounts.MaxAccounts)
            : Loc.T("＋ Thêm tài khoản");
        AddAccountButton.IsEnabled = !full;

        AccountBarPanel.Children.Clear();
        foreach (var acc in accounts)
            AccountBarPanel.Children.Add(BuildAccountChip(acc, main is not null && main.Id == acc.Id));

        if (accounts.Count == 0)
            AccountBarHintText.Text = Loc.T("Chưa có tài khoản nào — bấm \"＋ Thêm tài khoản\" để đăng nhập tài khoản đầu tiên.");
        else
            AccountBarHintText.Text = Loc.Tf(
                "Tài khoản chính quyết định dữ liệu hiển thị ở tab này, tab Khởi chạy và Túi đồ. {0} tài khoản còn lại vẫn được điểm danh tự động hằng ngày ngay cả khi bạn không mở tab này.",
                Math.Max(0, accounts.Count - 1));
    }

    private FrameworkElement BuildAccountChip(HoYoLabAccount acc, bool isMain)
    {
        var settings = Settings;
        var hasCookie = HoYoLabCheckInService.HasCredentials(acc.Cookie);
        var checkedToday = HoYoLabCheckInService.IsCheckedToday(acc.LastCheckInUtc);

        var avatar = new Border
        {
            Width = 28,
            Height = 28,
            CornerRadius = new CornerRadius(8),
            Background = ThemeService.GetBrush("AppPanelBrush"),
            BorderBrush = ThemeService.GetBrush("AppGlassBorderBrush"),
            BorderThickness = new Thickness(1),
            Child = new TextBlock
            {
                Text = HoYoLabAccounts.Initials(settings, acc),
                FontSize = 12,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = ThemeService.GetBrush("AppTextPrimaryBrush"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };

        var nameRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        nameRow.Children.Add(new TextBlock
        {
            Text = HoYoLabAccounts.DisplayName(settings, acc),
            FontSize = 12,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = ThemeService.GetBrush("AppTextPrimaryBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 130
        });
        if (isMain)
        {
            nameRow.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(20),
                Background = ThemeService.GetBrush("AppAccentBrush"),
                Padding = new Thickness(6, 0, 6, 1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = Loc.T("CHÍNH"),
                    FontSize = 8,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Foreground = ThemeService.GetBrush("AppTextPrimaryBrush")
                }
            });
        }

        var statusText = !hasCookie
            ? Loc.T("chưa có cookie")
            : acc.AuthInvalid
                ? Loc.T("⚠ cookie hết hạn — đăng nhập lại")
                : checkedToday
                    ? Loc.T("✓ đã điểm danh hôm nay")
                    : Loc.T("○ chưa điểm danh hôm nay");

        var info = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(nameRow);
        info.Children.Add(new TextBlock
        {
            Text = statusText,
            FontSize = 10,
            Foreground = acc.AuthInvalid
                ? ThemeService.GetBrush("AppDangerBrush")
                : checkedToday
                    ? ThemeService.GetBrush("AppAccentBrush")
                    : ThemeService.GetBrush("AppTextTertiaryBrush")
        });

        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        content.Children.Add(avatar);
        content.Children.Add(info);

        var chip = new Button
        {
            Content = content,
            Padding = new Thickness(8, 5, 10, 5),
            CornerRadius = new CornerRadius(10),
            Background = ThemeService.GetBrush("AppPanelBrush"),
            BorderBrush = acc.AuthInvalid
                ? ThemeService.GetBrush("AppDangerBrush")
                : isMain
                    ? ThemeService.GetBrush("AppAccentBrush")
                    : ThemeService.GetBrush("AppGlassBorderBrush"),
            BorderThickness = new Thickness(isMain ? 2 : 1),
            VerticalAlignment = VerticalAlignment.Center
        };
        ToolTipService.SetToolTip(chip, isMain
            ? Loc.T("Đang là tài khoản chính. Bấm chuột phải để xoá.")
            : Loc.T("Bấm để đặt làm tài khoản chính. Bấm chuột phải để xoá."));
        chip.Click += async (_, _) => await SwitchMainAccountAsync(acc);

        var flyout = new MenuFlyout();
        var reloginItem = new MenuFlyoutItem { Text = Loc.T("Đăng nhập lại tài khoản này") };
        reloginItem.Click += (_, _) => OpenLoginWindow(cookie => ReloginWithCookieAsync(acc, cookie));
        var setMainItem = new MenuFlyoutItem
        {
            Text = Loc.T("Đặt làm tài khoản chính"),
            IsEnabled = !isMain
        };
        setMainItem.Click += async (_, _) => await SwitchMainAccountAsync(acc);
        var deleteItem = new MenuFlyoutItem { Text = Loc.T("Xoá tài khoản này") };
        deleteItem.Click += async (_, _) => await DeleteAccountAsync(acc);
        flyout.Items.Add(reloginItem);
        flyout.Items.Add(setMainItem);
        flyout.Items.Add(deleteItem);
        chip.ContextFlyout = flyout;

        return chip;
    }

    private async System.Threading.Tasks.Task SwitchMainAccountAsync(HoYoLabAccount acc)
    {
        var settings = Settings;
        if (HoYoLabAccounts.IsMain(settings, acc)) return;
        HoYoLabAccounts.SetMain(settings, acc.Id);
        App.Services.GetRequiredService<AppStateService>().SaveDatabase();
        RenderAccountBar();
        UpdateCycleCard();
        _loaded = null;
        StatusText.Foreground = ThemeService.GetBrush("AppAccentBrush");
        StatusText.Text = Loc.Tf("🔀 Đã chuyển tài khoản chính sang {0} — đang đồng bộ lại các tab.",
            HoYoLabAccounts.DisplayName(settings, acc));
        await RefreshAsync(silent: true);
    }

    private async System.Threading.Tasks.Task DeleteAccountAsync(HoYoLabAccount acc)
    {
        var settings = Settings;
        var name = HoYoLabAccounts.DisplayName(settings, acc);
        var wasMain = HoYoLabAccounts.IsMain(settings, acc);
        var dialog = new ContentDialog
        {
            Title = Loc.T("Xoá tài khoản HoYoLAB"),
            Content = Loc.Tf("Xoá \"{0}\" khỏi launcher? Cookie và trạng thái điểm danh của tài khoản này sẽ bị xoá khỏi máy.", name),
            PrimaryButtonText = Loc.T("Xoá"),
            CloseButtonText = Loc.T("Hủy"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        HoYoLabAccounts.Remove(settings, acc.Id);
        App.Services.GetRequiredService<AppStateService>().SaveDatabase();
        RenderAccountBar();
        UpdateCycleCard();
        StatusText.Foreground = ThemeService.GetBrush("AppAccentBrush");
        StatusText.Text = Loc.Tf("Đã xoá tài khoản {0}.", name);
        if (wasMain)
        {
            _loaded = null;
            await RefreshAsync(silent: true);
        }
    }

    private void AddAccountButton_Click(object sender, RoutedEventArgs e)
    {
        var settings = Settings;
        if (HoYoLabAccounts.IsFull(settings))
        {
            StatusText.Foreground = ThemeService.GetBrush("AppDangerBrush");
            StatusText.Text = Loc.Tf("Đã đủ {0} tài khoản — xoá bớt một tài khoản trước khi thêm mới.",
                HoYoLabAccounts.MaxAccounts);
            return;
        }
        // Luôn mở phiên WebView2 sạch: dùng chung phiên sẽ đọc lại đúng cookie của
        // tài khoản đang đăng nhập và tạo ra tài khoản trùng.
        OpenLoginWindow(AddAccountWithCookieAsync);
    }

    private void OpenLoginWindow(Func<string, System.Threading.Tasks.Task<(bool Ok, string Message)>> loginAsync)
    {
        if (_addAccountWin is not null)
        {
            try { _addAccountWin.Activate(); return; }
            catch { _addAccountWin = null; }
        }
        try
        {
            var win = new HoYoLabLoginWindow(loginAsync, isolatedSession: true);
            win.Closed += (_, _) => _addAccountWin = null;
            _addAccountWin = win;
            win.Activate();
        }
        catch (Exception ex)
        {
            StatusText.Foreground = ThemeService.GetBrush("AppDangerBrush");
            StatusText.Text = Loc.Tf("Không mở được cửa sổ đăng nhập: {0}", ex.Message);
        }
    }

    /// <summary>
    /// Callback cho cửa sổ đăng nhập: thêm tài khoản mới, lấy nickname thật từ HoYoLAB
    /// và kiểm tra xem hôm nay tài khoản đó đã điểm danh chưa.
    /// </summary>
    private async System.Threading.Tasks.Task<(bool Ok, string Message)> AddAccountWithCookieAsync(string cookie)
    {
        var settings = Settings;
        if (HoYoLabAccounts.IsFull(settings))
            return (false, Loc.Tf("Đã đủ {0} tài khoản — hãy xoá bớt trước khi thêm.", HoYoLabAccounts.MaxAccounts));

        var cfg = HoYoLabAccounts.EnsureSettings(settings);
        var duplicate = HoYoLabAccounts.FindByCookie(cfg, cookie);
        if (duplicate is not null)
            return (false, Loc.Tf("Tài khoản này đã có trong danh sách ({0}) — hãy đăng nhập một tài khoản HoYoLAB khác.",
                HoYoLabAccounts.DisplayName(cfg, duplicate)));

        // Xác minh TRƯỚC khi lưu: cookie hỏng mà vẫn lưu sẽ thất bại âm thầm mỗi ngày,
        // và người dùng không có cách nào biết vì sao tài khoản phụ không được điểm danh.
        var probe = await _checkIn.ProbeAsync(cookie, cfg.ActId);
        if (probe.State == HoYoLabProbeState.InvalidCookie)
            return (false, Loc.Tf("Cookie này không đăng nhập được: {0} Hãy bấm \"Đăng xuất\" trong khung trình duyệt rồi đăng nhập lại đúng tài khoản muốn thêm.", probe.Message));
        if (probe.State == HoYoLabProbeState.Unknown)
            return (false, Loc.Tf("HoYoLAB từ chối cookie: {0}", probe.Message));

        var acc = HoYoLabAccounts.Add(settings, cookie);
        if (acc is null)
            return (false, Loc.T("Cookie chưa chứa đủ token ltoken_v2 và ltuid_v2 — hãy sao chép đúng theo hướng dẫn trong hộp thoại."));

        var state = App.Services.GetRequiredService<AppStateService>();
        acc.AuthInvalid = false;
        state.SaveDatabase();
        RenderAccountBar();

        try
        {
            var profile = await _profile.FetchAsync(acc.Cookie);
            if (!string.IsNullOrWhiteSpace(profile.Nickname)) acc.Name = profile.Nickname.Trim();
        }
        catch
        {
            // Không lấy được hồ sơ (mạng/cookie) — vẫn giữ tài khoản, tên tạm "Tài khoản N".
        }

        if (probe.Status is { IsSignedToday: true } && !HoYoLabCheckInService.IsCheckedToday(acc.LastCheckInUtc))
        {
            acc.LastCheckInUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            acc.LastSuccess = true;
            acc.LastResult = "Hôm nay đã điểm danh trên HoYoLAB.";
        }

        state.SaveDatabase();
        RenderAccountBar();
        UpdateCycleCard();
        StatusText.Foreground = ThemeService.GetBrush("AppAccentBrush");
        StatusText.Text = Loc.Tf("✅ Đã thêm tài khoản {0}.", HoYoLabAccounts.DisplayName(settings, acc));

        return (true, probe.State == HoYoLabProbeState.NetworkError
            ? Loc.T("Đã thêm tài khoản nhưng chưa kiểm tra được trạng thái (có thể do mạng).")
            : probe.Status is { IsSignedToday: true }
                ? Loc.T("Thêm tài khoản thành công — hôm nay tài khoản này đã điểm danh.")
                : Loc.T("Thêm tài khoản thành công — sẵn sàng điểm danh."));
    }

    /// <summary>
    /// Cập nhật cookie cho một tài khoản đã có (cookie cũ hết hạn). Chỉ nhận cookie của
    /// đúng tài khoản đó — so theo ltuid — để không ghi đè nhầm bằng tài khoản khác.
    /// </summary>
    private async System.Threading.Tasks.Task<(bool Ok, string Message)> ReloginWithCookieAsync(HoYoLabAccount acc, string cookie)
    {
        var settings = Settings;
        var cfg = HoYoLabAccounts.EnsureSettings(settings);
        var name = HoYoLabAccounts.DisplayName(cfg, acc);

        if (!HoYoLabCheckInService.TryExtractCredentials(cookie, out var newUid, out _, out _))
            return (false, Loc.T("Cookie chưa chứa đủ token ltoken_v2 và ltuid_v2 — hãy sao chép đúng theo hướng dẫn trong hộp thoại."));

        if (HoYoLabCheckInService.TryExtractCredentials(acc.Cookie, out var oldUid, out _, out _) &&
            !string.Equals(oldUid, newUid, StringComparison.Ordinal))
            return (false, Loc.Tf("Cookie này thuộc tài khoản khác (UID {0}), không phải {1}. Hãy đăng nhập đúng tài khoản đó, hoặc xoá rồi thêm lại.", newUid, name));

        var actId = string.IsNullOrWhiteSpace(acc.ActId) ? cfg.ActId : acc.ActId;
        var probe = await _checkIn.ProbeAsync(cookie, actId);
        if (probe.State == HoYoLabProbeState.InvalidCookie)
            return (false, Loc.Tf("Cookie này không đăng nhập được: {0} Hãy bấm \"Đăng xuất\" trong khung trình duyệt rồi đăng nhập lại.", probe.Message));
        if (probe.State == HoYoLabProbeState.Unknown)
            return (false, Loc.Tf("HoYoLAB từ chối cookie: {0}", probe.Message));

        acc.Cookie = cookie.Trim();
        acc.AuthInvalid = false;
        acc.LastSuccess = false;
        acc.LastResult = "";
        if (probe.Status is { IsSignedToday: true })
        {
            acc.LastCheckInUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            acc.LastSuccess = true;
            acc.LastResult = "Hôm nay đã điểm danh trên HoYoLAB.";
        }

        var isMain = HoYoLabAccounts.IsMain(cfg, acc);
        if (isMain) HoYoLabAccounts.ApplyMainToLegacy(settings);
        App.Services.GetRequiredService<AppStateService>().SaveDatabase();
        RenderAccountBar();
        UpdateCycleCard();
        StatusText.Foreground = ThemeService.GetBrush("AppAccentBrush");
        StatusText.Text = Loc.Tf("✅ Đã cập nhật cookie cho {0}.", name);
        if (isMain)
        {
            _loaded = null;
            await RefreshAsync(silent: true);
        }
        return (true, Loc.T("Đã cập nhật cookie — tài khoản sẵn sàng điểm danh."));
    }

    /// <summary>Nickname HoYoLAB là tên hiển thị tốt nhất cho tài khoản chính.</summary>
    private void ApplyProfileName(HoYoLabProfile p)
    {
        var settings = Settings;
        var main = HoYoLabAccounts.MainAccount(settings);
        if (main is null || string.IsNullOrWhiteSpace(p.Nickname)) return;
        var nickname = p.Nickname.Trim();
        if (main.Name == nickname) return;
        main.Name = nickname;
        App.Services.GetRequiredService<AppStateService>().SaveDatabase();
    }

    private void RenderStats(IReadOnlyList<HoYoLabProfileStat> stats)
    {
        StatsGrid.Children.Clear();
        StatsGrid.ColumnDefinitions.Clear();
        if (stats.Count == 0)
        {
            StatsCard.Visibility = Visibility.Collapsed;
            return;
        }
        foreach (var _ in stats)
            StatsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var i = 0; i < stats.Count; i++)
        {
            var stat = stats[i];
            var tile = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = ThemeService.GetBrush("AppCardBrush"),
                BorderBrush = ThemeService.GetBrush("AppGlassBorderBrush"),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 10, 12, 10)
            };
            var panel = new StackPanel { Spacing = 2 };
            panel.Children.Add(new TextBlock
            {
                Text = stat.Value,
                FontSize = 20,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = ThemeService.GetBrush("AppTextPrimaryBrush"),
                HorizontalAlignment = HorizontalAlignment.Center
            });
            panel.Children.Add(new TextBlock
            {
                Text = Loc.T(stat.Label),
                FontSize = 11,
                Foreground = ThemeService.GetBrush("AppTextTertiaryBrush"),
                HorizontalAlignment = HorizontalAlignment.Center
            });
            tile.Child = panel;
            Grid.SetColumn(tile, i);
            StatsGrid.Children.Add(tile);
        }
    }
    private void RenderGames(IReadOnlyList<HoYoLabProfileGame> games)
    {
        GamesPanel.Children.Clear();
        if (games.Count == 0)
        {
            GamesCard.Visibility = Visibility.Collapsed;
            return;
        }
        foreach (var g in games)
            GamesPanel.Children.Add(BuildGameCard(g));
    }
    private static Border BuildGameCard(HoYoLabProfileGame g)
    {
        var card = new Border
        {
            CornerRadius = new CornerRadius(12),
            Background = ThemeService.GetBrush("AppPanelBrush"),
            BorderBrush = ThemeService.GetBrush("AppGlassBorderBrush"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14, 12, 14, 12)
        };
        var root = new StackPanel { Spacing = 8 };
        var head = new Grid { ColumnSpacing = 10 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var title = new StackPanel { Spacing = 2 };
        title.Children.Add(new TextBlock
        {
            Text = g.GameName,
            FontSize = 14,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = ThemeService.GetBrush("AppTextPrimaryBrush")
        });
        title.Children.Add(new TextBlock
        {
            Text = $"{g.Nickname}  •  {g.RegionName}",
            FontSize = 11,
            Foreground = ThemeService.GetBrush("AppTextSecondaryBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        Grid.SetColumn(title, 0);
        head.Children.Add(title);
        if (!string.IsNullOrEmpty(g.Level))
        {
            var level = new TextBlock
            {
                Text = $"Lv. {g.Level}",
                FontSize = 14,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = ThemeService.GetBrush("AppAccentBrush"),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(level, 1);
            head.Children.Add(level);
        }
        root.Children.Add(head);
        if (!string.IsNullOrEmpty(g.GameUid))
        {
            root.Children.Add(new TextBlock
            {
                Text = $"UID: {g.GameUid}",
                FontSize = 11,
                FontFamily = new FontFamily("Consolas"),
                Foreground = ThemeService.GetBrush("AppTextTertiaryBrush")
            });
        }
        if (g.Stats.Count > 0)
        {
            var row = new StackPanel { Spacing = 4, Margin = new Thickness(0, 2, 0, 0) };
            foreach (var s in g.Stats)
            {
                row.Children.Add(new TextBlock
                {
                    Text = $"{Loc.T(s.Label)}: {s.Value}",
                    FontSize = 11,
                    Foreground = ThemeService.GetBrush("AppTextSecondaryBrush")
                });
            }
            root.Children.Add(row);
        }
        card.Child = root;
        return card;
    }
}
