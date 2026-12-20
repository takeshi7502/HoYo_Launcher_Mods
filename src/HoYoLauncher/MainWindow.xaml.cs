using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using Windows.UI;
using HoYoLauncherModsWinUI.Behaviors;
using HoYoLauncherModsWinUI.Models;
using HoYoLauncherModsWinUI.Models.Plugins;
using HoYoLauncherModsWinUI.Services;
using HoYoLauncherModsWinUI.Services.Plugins;
using HoYoLauncherModsWinUI.Views;
namespace HoYoLauncherModsWinUI;
public sealed partial class MainWindow : Window
{
    private string? _pendingFocusEntity;
    private string? _pendingFocusMod;
    private readonly DispatcherQueueTimer _toastTimer;
    private readonly AppStateService _state = App.Services.GetRequiredService<AppStateService>();
    private readonly PluginService _plugins = App.Services.GetRequiredService<PluginService>();
    private readonly VideoMediaService _videoMedia = App.Services.GetRequiredService<VideoMediaService>();
    private ShellIntegrationService? _shell;
    private bool _overlayShown;
    private GameRunningWatcherService? _gameWatcher;
    private string _currentTab = "launch";
    private readonly PageCacheService _pageCache = new();
    private readonly Dictionary<string, UIElement> _attached = new(StringComparer.Ordinal);
    // ShowCachedPage chỉ được gắn Loaded handler MỘT LẦN cho mỗi Page. Trước đây
    // mỗi lần chuyển tab lại += handler mới → handler chồng lên nhau, mỗi lần
    // Loaded (khi trang bị dựng lại) chạy cả chục lượt duyệt cây/font-scale.
    private static readonly ConditionalWeakTable<Page, object> LoadedHookedPages = new();
    private UIElement? _currentElement;
    private string? _currentPageKey;

    /// <summary>
    /// True khi launcher được khởi động bởi Task Scheduler với --tray.
    /// Lúc này cửa sổ phải im lặng tuyệt đối: không preload 16 trang, không
    /// hiện hộp thoại kiểm tra đường dẫn cho đến khi user bấm icon khay.
    /// </summary>
    public bool StartedHiddenToTray { get; set; }
    private bool _preloadDeferredUntilVisible;
    private bool _deferredPathCheckDone;

    // Chạy nền lúc boot: cửa sổ bị đẩy ra NGOÀI màn hình thay vì chỉ Hide().
    // Hide() thuần đôi khi bị WinUI/DWM ghi đè ở nhịp Loaded → khung trắng trên desktop.
    private Windows.Graphics.PointInt32? _positionBeforeTrayParking;
    private static readonly Windows.Graphics.PointInt32 OffscreenParkingPosition =
        new() { X = -32000, Y = -32000 };

    public MainWindow()
    {
        InitializeComponent();
        BuildSidebar();
        RootGrid.Loaded += MainWindow_Loaded;
        ThemeService.Apply(_state.Database.Settings.Theme);
        Services.GlassService.Apply(_state.Database.Settings.GlassOpacityPercent);
        ThemeService.Register(RootGrid);
        Closed += (_, _) => ThemeService.Unregister(RootGrid);
        // Cỡ chữ + độ đậm chữ (tuỳ chọn nhà phát triển) — áp cho toàn bộ cửa sổ
        // và cho mọi trang mở sau này.
        FontScaleService.RegisterWindow(RootGrid);
        _pageCache.Capacity = _state.Database.Settings.PreloadAllPages
            ? PreloadPageCapacity
            : _state.Database.Settings.PageCacheSize;
        _pageCache.Evicted += OnPageEvicted;
        ThemeService.ThemeChanged += OnThemeChangedForChrome;
        Closed += (_, _) => ThemeService.ThemeChanged -= OnThemeChangedForChrome;
        ApplyTitleBarChrome();
        UpdateThemeToggleChrome();
        Title = "HoYo Launcher Mods " + CurrentVersion();
        ApplyWindowIcon();
        Loc.LanguageChanged += OnLanguageChanged;
        Closed += (_, _) => Loc.LanguageChanged -= OnLanguageChanged;
        Activated += (_, args) =>
        {
            if (args.WindowActivationState != WindowActivationState.Deactivated)
            {
                SetBackgroundHidden(false);
                StopMacrosForLauncherFocus();
                // Bấm lại cửa sổ sau khi minimize: MediaPlayerElement đã tự Pause()
                // video nền. Áp lại ngay và áp thêm một nhịp trễ vì trạng thái
                // presenter (Minimized → Restored) đôi khi cập nhật sau event này.
                ApplyVideoPauseState();
                ScheduleVideoResumeCheck();
            }
        };
        _toastTimer = DispatcherQueue.CreateTimer();
        _toastTimer.Interval = TimeSpan.FromSeconds(5);
        _toastTimer.IsRepeating = false;
        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); HideToast(); };        var toast = App.Services.GetRequiredService<ToastService>();
        toast.ToastRequested += (_, e) =>
        {
            DispatcherQueue.TryEnqueue(() => ShowToast(e.Message, e.IsError));
        };
        _state.DatabaseChanged += (_, _) => DispatcherQueue.TryEnqueue(RefreshBackgroundVisuals);
        // Người dùng bật/tắt "toàn bộ hiệu ứng" trong Cài đặt → áp lại ngay.
        EffectsService.Changed += OnEffectsChanged;
        Closed += (_, _) => EffectsService.Changed -= OnEffectsChanged;
        RefreshBackgroundVisuals();
        var startupScan = App.Services.GetRequiredService<StartupScanService>();
        EventHandler onSetupRequired = (_, _) => DispatcherQueue.TryEnqueue(EnterSetupMode);
        startupScan.SetupRequired += onSetupRequired;
        Closed += (_, _) => startupScan.SetupRequired -= onSetupRequired;
        _plugins.TabsChanged += (_, _) => DispatcherQueue.TryEnqueue(RebuildPluginTabs);
        RebuildPluginTabs();
        if (!string.IsNullOrEmpty(_state.LastLoadWarning))
            toast.Show(_state.LastLoadWarning, isError: true);
        if (!string.IsNullOrEmpty(_state.AutoReconnectedDataFile))
            toast.Show(Loc.Tf("🔄 Đã tự kết nối lại dữ liệu (datalauncher.json):\n{0}", _state.AutoReconnectedDataFile));
    }
    private void ApplyWindowIcon()
    {
        try
        {
            var iconPath = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
            if (System.IO.File.Exists(iconPath) && AppWindow != null)
                AppWindow.SetIcon(iconPath);
        }
        catch { }
    }

    // ═══════════════════════════════════════════════════════════════════════
    //  CHROME CỬA SỔ — title bar tuỳ biến, quầng màu, toast kính
    // ═══════════════════════════════════════════════════════════════════════

    /// <summary>Kéo giãn nội dung vào vùng title bar và tô nút hệ thống theo theme.</summary>
    private void ApplyTitleBarChrome()
    {
        try
        {
            ExtendsContentIntoTitleBar = true;
            SetTitleBar(TitleDragRegion);
            var bar = AppWindow?.TitleBar;
            if (bar is null) return;
            var ink = ThemeService.Element == ElementTheme.Light
                ? Windows.UI.Color.FromArgb(255, 19, 26, 47)
                : Windows.UI.Color.FromArgb(255, 243, 245, 255);
            bar.ButtonBackgroundColor = Colors.Transparent;
            bar.ButtonInactiveBackgroundColor = Colors.Transparent;
            bar.ButtonForegroundColor = ink;
            bar.ButtonInactiveForegroundColor = ink;
            bar.ButtonHoverBackgroundColor = Windows.UI.Color.FromArgb(40, 255, 255, 255);
            bar.ButtonHoverForegroundColor = ink;
            bar.ButtonPressedBackgroundColor = Windows.UI.Color.FromArgb(60, 255, 255, 255);
            bar.ButtonPressedForegroundColor = ink;
        }
        catch { }
    }

    private void OnThemeChangedForChrome()
    {
        ApplyTitleBarChrome();
        UpdateThemeToggleChrome();
        // Đợi một nhịp để RequestedTheme kịp đổi rồi mới đọc lại brush của theme mới.
        DispatcherQueue.TryEnqueue(() =>
        {
            foreach (var item in NavItems()) item.RefreshColors();
            if (_toolsHeader is not null) _toolsHeader.Foreground = ThemeService.GetBrush("LgInk3Brush");
            if (_systemHeader is not null) _systemHeader.Foreground = ThemeService.GetBrush("LgInk3Brush");
            foreach (var page in _pageCache.Pages)
            {
                try { page.RequestedTheme = ThemeService.Element; }
                catch (Exception ex) { DiagnosticsLog.Append("ThemeChangedPage", ex); }
            }
            // Đổi theme thì màu chữ cố định (sáng/tối/theme) phải theo lại.
            ApplyInkForCurrentMode();
        });
    }

    private void UpdateThemeToggleChrome()
    {
        if (ThemeGlyph is null || ThemeToggleText is null) return;
        var dark = ThemeService.Element == ElementTheme.Dark;
        // E708 = ban đêm, E706 = mặt trời
        ThemeGlyph.Glyph = dark ? "\uE708" : "\uE706";
        ThemeToggleText.Text = dark ? Loc.T("Chế độ tối") : Loc.T("Chế độ sáng");
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e) => NavigateToSettings();

    /// <summary>Ẩn/hiện cụm nút cố định ở đáy sidebar (Cài đặt + đổi sáng/tối).</summary>
    private void SetSidebarFooterVisible(bool visible)
    {
        var state = visible ? Visibility.Visible : Visibility.Collapsed;
        if (SettingsButton is not null) SettingsButton.Visibility = state;
        if (ThemeToggleButton is not null) ThemeToggleButton.Visibility = state;
    }

    private void ThemeToggle_Click(object sender, RoutedEventArgs e)
    {
        var next = ThemeService.Element == ElementTheme.Dark ? ThemeService.Light : ThemeService.Dark;
        ThemeService.Apply(next);
        // Chỉ đổi theme lần này. KHÔNG tắt chế độ tự dò màu từ ảnh nền nữa —
        // nếu tắt, người dùng bấm nút một lần là chữ thôi đổi màu vĩnh viễn.
        // Muốn cố định chọn tay thì bỏ tick trong Cài đặt.
        _state.Database.Settings.Theme = next;
        _state.SaveDatabase();
        UpdateThemeToggleChrome();
    }

    private void ShowToast(string message, bool isError)
    {
        ToastText.Text = message;
        ToastGlyph.Glyph = isError ? "\uEA39" : "\uE73E";
        ToastGlyph.Foreground = ThemeService.GetBrush(isError ? "LgDangerBrush" : "LgSuccessBrush");
        ToastBar.Visibility = Visibility.Visible;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    private void HideToast() => ToastBar.Visibility = Visibility.Collapsed;

    /// <summary>
    /// Người dùng bật/tắt "toàn bộ hiệu ứng" (Cài đặt → Giao Diện). Áp lại ngay:
    /// dừng/cho chạy video nền, trả các thẻ đang co về trạng thái gốc, làm mới
    /// lớp kính (bỏ hoặc tạo lại hiệu ứng làm mờ).
    /// </summary>
    private void OnEffectsChanged()
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            try
            {
                ApplyVideoPauseState();
                HoverPress.ResetAll();
                GlassState.NotifyChanged();
                RefreshBackgroundVisuals();
            }
            catch (Exception ex)
            {
                DiagnosticsLog.Append("OnEffectsChanged", ex);
            }
        });
    }

    private void RefreshBackgroundVisuals()
    {
        var s = _state.Database.Settings;
        Services.GlassService.Apply(_state.Database.Settings.GlassOpacityPercent);
        ReloadBackgroundImages(s);
        ApplyWindowBackgroundMode(s.ShowWindowBackground);
        UpdateBackgroundDisplay(animate: false);
        UpdateBackgroundTimerState();
        SetBackgroundHidden(IsWindowHidden());
        UpdateOverlayForTab(_currentTab);
    }
    private DispatcherQueueTimer? _backgroundTimer;
    private bool _backgroundFrontIsA = true;
    private string? _backgroundCurrentPath;
    private bool _backgroundHidden;
    private static bool IsBackgroundSlideshow(LauncherSettings s) =>
        string.Equals(s.BackgroundMode, "slideshow", StringComparison.OrdinalIgnoreCase);
    private bool IsWindowHidden()
    {
        var appWindow = AppWindow;
        if (appWindow == null) return false;
        if (!appWindow.IsVisible) return true;
        return appWindow.Presenter is OverlappedPresenter p && p.State == OverlappedPresenterState.Minimized;
    }

    /// <summary>
    /// True khi cửa sổ đang nằm ẩn trong khay hệ thống (AppWindow.Hide).
    /// Dùng để biết app có đang chạy nền hay không.
    /// </summary>
    public bool IsHiddenToTray => IsWindowHidden();
    private string? _backgroundScannedFolder;
    private DateTime _backgroundScannedAt = DateTime.MinValue;
    private bool _backgroundScanned;

    /// <summary>
    /// Bao lâu thì quét lại thư mục ảnh nền. Trước đây MỖI lần chuyển tab đều
    /// quét lại từ đầu (đọc đĩa ngay trên UI thread) — càng nhiều ảnh trong
    /// thư mục càng giật khi bấm chuyển tab. Giờ chỉ quét khi thật sự cần.
    /// </summary>
    private static readonly TimeSpan BackgroundRescanInterval = TimeSpan.FromSeconds(30);

    private void ReloadBackgroundImages(LauncherSettings s)
    {
        if (!IsBackgroundSlideshow(s))
        {
            _state.BackgroundImagesCache = new List<string>();
            _state.BackgroundPlayOrder = new List<string>();
            _state.BackgroundIndexCache = 0;
            _state.BackgroundRandomOrderCache = s.BackgroundRandomOrder;
            _backgroundScanned = false;
            _backgroundScannedFolder = null;
            return;
        }
        var folder = s.BackgroundFolder;
        var folderChanged = !string.Equals(folder, _backgroundScannedFolder, StringComparison.OrdinalIgnoreCase);
        var modeChanged = s.BackgroundRandomOrder != _state.BackgroundRandomOrderCache;
        var stale = (DateTime.UtcNow - _backgroundScannedAt) > BackgroundRescanInterval;
        // Đã quét rồi, thư mục không đổi, thứ tự không đổi và chưa quá hạn → khỏi
        // quét lại. (Ảnh mới thêm vào thư mục sẽ được nhận sau tối đa 30 giây.)
        if (_backgroundScanned && !folderChanged && !modeChanged && !stale) return;
        _backgroundScanned = true;
        _backgroundScannedFolder = folder;
        _backgroundScannedAt = DateTime.UtcNow;
        var images = !string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder)
            ? FolderScanService.FindAllMedia(folder, topOnly: true)
            : new List<string>();
        var listChanged = !images.SequenceEqual(_state.BackgroundImagesCache);
        if (listChanged || modeChanged)
        {
            _state.BackgroundImagesCache = images;
            _state.BackgroundRandomOrderCache = s.BackgroundRandomOrder;
            var order = new List<string>(images);
            if (s.BackgroundRandomOrder) ShuffleInPlace(order);
            _state.BackgroundPlayOrder = order;
            _state.BackgroundIndexCache = 0;
        }
    }
    private static void ShuffleInPlace(List<string> list)
    {
        for (var i = list.Count - 1; i > 0; i--)
        {
            var j = Random.Shared.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }
    private string? ResolveBackgroundPath(LauncherSettings s)
    {
        if (!IsBackgroundSlideshow(s))
        {
            var p = s.Background;
            if (!string.IsNullOrWhiteSpace(p) && File.Exists(p)) return p;
            // Chưa đặt ảnh nền riêng → dùng luôn ảnh hero làm hình nền toàn cửa sổ,
            // để các thẻ kính có "vật thể" phía sau mà làm mờ (liquid glass).
            // Chỉ lấy ẢNH hero: nếu hero cũng là video thì sẽ phải giải mã 2 bản
            // (nền + thẻ) trên cùng một khung hình. Đây là lựa chọn CỦA NGƯỜI DÙNG,
            // khác với video nền MẶC ĐỊNH ở FallbackBackgroundOrNull bên dưới —
            // trường hợp đó thẻ hero dùng ảnh JPG nên không bị trùng.
            if (!string.IsNullOrWhiteSpace(s.HeroImage) && File.Exists(s.HeroImage)
                && !VideoMediaService.IsVideoPath(s.HeroImage)) return s.HeroImage;
            if (!string.IsNullOrWhiteSpace(s.HeroFolder) && Directory.Exists(s.HeroFolder))
            {
                var first = FolderScanService.FindAllImages(s.HeroFolder, topOnly: true).FirstOrDefault();
                if (first is not null) return first;
            }
            // Không có nền riêng / đường dẫn hỏng (điển hình: datalauncher.json
            // đi kèm bản phát hành còn trỏ tới máy tác giả) → VIDEO đóng sẵn trong
            // bản phát hành. Nhờ vậy người tải launcher lần đầu cũng có nền ngay.
            return DefaultAssets.FallbackBackgroundOrNull;
        }
        var order = _state.BackgroundPlayOrder;
        // Thư mục album rỗng hoặc toàn đường dẫn chết → vẫn phải có nền.
        if (order.Count == 0) return DefaultAssets.FallbackBackgroundOrNull;
        var start = Math.Clamp(_state.BackgroundIndexCache, 0, order.Count - 1);
        for (var i = 0; i < order.Count; i++)
        {
            var probe = (start + i) % order.Count;
            var path = order[probe];
            if (!File.Exists(path)) continue;
            _state.BackgroundIndexCache = probe;
            return path;
        }
        return DefaultAssets.FallbackBackgroundOrNull;
    }
    private static BitmapImage? LoadBackgroundBitmap(string path)
    {
        try
        {
            return new BitmapImage
            {
                DecodePixelType = DecodePixelType.Logical,
                DecodePixelWidth = 1920,
                UriSource = new Uri(path, UriKind.Absolute)
            };
        }
        catch { return null; }
    }
    private void UpdateBackgroundDisplay(bool animate)
    {
        var s = _state.Database.Settings;
        // Đang tắt hình nền: không nạp ảnh, không chạy hiệu ứng (BackgroundHost đã ẩn
        // nên ActualWidth = 0, chạy transition sẽ chia cho 0 và ảnh hiện sai chỗ).
        if (!_windowBackgroundEnabled) { ClearBackground(); return; }
        var path = ResolveBackgroundPath(s);
        if (string.IsNullOrWhiteSpace(path))
        {
            ClearBackground();
            return;
        }
        if (path == _backgroundCurrentPath) return;
        if (VideoMediaService.IsVideoPath(path))
        {
            DiagnosticsLog.Append("Background", $"nền dạng VIDEO: {path}");
            ShowBackgroundVideo(path);
            return;
        }
        // Đổi từ video sang ảnh: MediaPlayerElement nằm SAU hai Image trong
        // BackgroundHost nên nếu chỉ nạp ảnh mà không tháo player cũ, video vẫn
        // hiện lên trên ảnh và cứ phát mãi — người dùng thấy "chọn ảnh nhưng chỉ
        // được video". Phải đóng player TRƯỚC khi nạp ảnh.
        if (BackgroundVideo.Visibility == Visibility.Visible || BackgroundVideo.MediaPlayer is not null)
            HideBackgroundVideo();
        var incoming = _backgroundFrontIsA ? BackgroundImageB : BackgroundImageA;
        var incomingTransform = _backgroundFrontIsA ? BackgroundImageBTransform : BackgroundImageATransform;
        var outgoing = _backgroundFrontIsA ? BackgroundImageA : BackgroundImageB;
        var outgoingTransform = _backgroundFrontIsA ? BackgroundImageATransform : BackgroundImageBTransform;
        var bmp = LoadBackgroundBitmap(path);
        if (bmp == null)
        {
            ClearBackground();
            return;
        }
        incoming.Source = bmp;
        _backgroundCurrentPath = path;
        _ = ApplyAutoThemeForWallpaperAsync(path);
        if (animate && outgoing.Visibility == Visibility.Visible)
        {
            var incomingBecomesFront = !_backgroundFrontIsA;
            ImageTransitionHelper.RunTransition(
                s.BackgroundTransition,
                incoming, incomingTransform,
                outgoing, outgoingTransform,
                BackgroundHost.ActualWidth, BackgroundHost.ActualHeight,
                onCompleted: () =>
                {
                    _backgroundFrontIsA = incomingBecomesFront;
                    outgoing.Source = null;
                });
        }
        else
        {
            ImageTransitionHelper.ShowInstant(incoming, incomingTransform, outgoing, outgoingTransform);
            outgoing.Source = null;
            _backgroundFrontIsA = !_backgroundFrontIsA;
        }
    }
    /// <summary>
    /// Đọc độ sáng ảnh nền để chọn THEME sáng/tối (đã bỏ phần tự đổi màu chữ
    /// theo nền — cơ chế đo ấy phải chụp màn hình liên tục nên làm giật).
    /// </summary>
    private async Task ApplyAutoThemeForWallpaperAsync(string path)
    {
        var settings = _state.Database.Settings;
        var luminance = await WallpaperToneService.GetLuminanceAsync(path);
        // Không đọc được ảnh thì giữ nguyên theme đang dùng, không đoán bừa.
        if (luminance is null) return;
        if (!settings.AutoThemeFromBackground) return;
        var target = WallpaperToneService.ThemeForLuminance(luminance.Value);
        settings.Theme = target;
        if (string.Equals(ThemeService.Normalize(ThemeService.Current), target, StringComparison.OrdinalIgnoreCase))
            return;
        ThemeService.Apply(target);
        UpdateThemeToggleChrome();
    }

    /// <summary>Dò lại theme sáng/tối theo ảnh nền hiện tại.</summary>
    public void ReapplyAutoTheme()
    {
        if (!string.IsNullOrEmpty(_backgroundCurrentPath))
            _ = ApplyAutoThemeForWallpaperAsync(_backgroundCurrentPath!);
    }

    /// <summary>
    /// Nền dạng VIDEO: dùng MediaPlayerElement thay cho hai lớp ảnh.
    /// Video chạy không tiếng và lặp vô hạn; khi launcher thu nhỏ xuống khay thì
    /// dừng lại (xem ApplyVideoPauseState).
    /// </summary>
    private void ShowBackgroundVideo(string path)
    {
        BackgroundImageA.Visibility = Visibility.Collapsed;
        BackgroundImageB.Visibility = Visibility.Collapsed;
        BackgroundImageA.Source = null;
        BackgroundImageB.Source = null;
        HideBackgroundVideo();
        var player = _videoMedia.CreatePlayer(path, muted: true, loop: true);
        BackgroundVideo.SetMediaPlayer(player);
        BackgroundVideo.Visibility = Visibility.Visible;
        _backgroundCurrentPath = path;
        DiagnosticsLog.Append("Background", $"đã gắn video nền, phát={player.PlaybackSession.PlaybackState}, ẩn={_windowBackgroundEnabled}, host={BackgroundHost.Visibility}");
    }

    private void HideBackgroundVideo()
    {
        var player = BackgroundVideo.MediaPlayer;
        if (player == null && BackgroundVideo.Visibility == Visibility.Collapsed) return;
        BackgroundVideo.Visibility = Visibility.Collapsed;
        _videoMedia.DisposePlayer(player);
    }

    /// <summary>
    /// Dừng / chạy lại video nền theo trạng thái ẩn của launcher và
    /// tuỳ chọn "Tạm dừng video khi launcher thu nhỏ xuống khay hoặc chạy ngầm".
    /// </summary>
    public void ApplyVideoPauseState()
    {
        var s = _state.Database.Settings;
        var hidden = _backgroundHidden || IsWindowHidden();
        // Tắt toàn bộ hiệu ứng (chế độ máy yếu) ⇒ video nền cũng dừng luôn:
        // video là thứ tốn CPU nặng nhất trong launcher.
        // Tắt "Hiện hình nền" cũng phải dừng video: người dùng đã yêu cầu
        // trong suốt, không còn lý do gì để giải mã video nữa.
        var suspended = (hidden && s.PauseVideoWhenHidden)
                        || !EffectsService.Enabled
                        || !_windowBackgroundEnabled;
        _videoMedia.SetSuspended(suspended);
    }

    private DispatcherQueueTimer? _videoResumeTimer;

    /// <summary>
    /// Áp lại trạng thái video MỘT LẦN sau ~400ms. Dùng khi cửa sổ vừa được
    /// khôi phục: lúc đó MediaPlayerElement có thể vẫn đang dựng lại surface và
    /// tự Pause() player sau khi ta đã gọi Play() — một cú kiểm tra muộn sẽ
    /// bắt lại. Timer chạy đúng 1 nhịp, không phải vòng lặp tốn CPU.
    /// </summary>
    private void ScheduleVideoResumeCheck()
    {
        if (DispatcherQueue == null) return;
        if (_videoResumeTimer is null)
        {
            _videoResumeTimer = DispatcherQueue.CreateTimer();
            _videoResumeTimer.IsRepeating = false;
            _videoResumeTimer.Interval = TimeSpan.FromMilliseconds(400);
            _videoResumeTimer.Tick += (_, _) => ApplyVideoPauseState();
        }
        _videoResumeTimer.Stop();
        _videoResumeTimer.Start();
    }

    private void ClearBackground()
    {
        ImageTransitionHelper.ShowInstant(BackgroundImageA, BackgroundImageATransform,
            BackgroundImageB, BackgroundImageBTransform);
        BackgroundImageA.Source = null;
        BackgroundImageA.Visibility = Visibility.Collapsed;
        HideBackgroundVideo();
        _backgroundCurrentPath = null;
        // Không còn ảnh nền thì chữ quay về bảng màu của theme.
        ApplyInkForCurrentMode(resetWhenAuto: true);
    }

    /// <summary>
    /// Chuyển màu chữ theo chế độ người dùng đã chọn. Ở chế độ "tự động" thì
    /// bảng màu chung do cơ chế đo nền quyết định — không đụng vào, trừ khi
    /// <paramref name="resetWhenAuto"/> (không còn ảnh nền nên chữ phải quay về
    /// bảng màu của theme).
    /// </summary>
    private void ApplyInkForCurrentMode(bool resetWhenAuto = false)
    {
        var mode = ThemeService.NormalizeTextColorMode(_state.Database.Settings.TextColorMode);
        switch (mode)
        {
            case ThemeService.TextColorTheme:
                ThemeService.ResetInk();
                break;
            case ThemeService.TextColorLight:
            case ThemeService.TextColorDark:
                ThemeService.ApplyTextColorMode(mode);
                break;
            default:
                if (resetWhenAuto) ThemeService.ResetInk();
                break;
        }
    }

    // ═══════════════════════════════════════════════════════════════════════
    //  TẮT HÌNH NỀN → CỬA SỔ TRONG SUỐT
    // ═══════════════════════════════════════════════════════════════════════
    //  Tắt hình nền không chỉ là bỏ tấm ảnh: RootGrid và Rectangle trong
    //  BackgroundHost đều tô {ThemeResource LgBgBrush} — một màu ĐỤC. Chỉ ẩn ảnh
    //  thì vẫn còn tấm màu đó che desktop. Nên phải làm 4 việc:
    //    1. Ẩn BackgroundHost (bỏ ảnh nền + tắt luôn slideshow cho đỡ tốn CPU).
    //    2. Đưa LgBgBrush về trong suốt + gán thẳng RootGrid.Background = Transparent.
    //    3. Gắn ClearAcrylicBackdrop (DesktopAcrylicController không tint) để DWM
    //       lấy desktop phía sau làm nền — ĐÂY mới là bước quyết định. Các cách
    //       DwmExtendFrameIntoClientArea(-1) / SetWindowCompositionAttribute /
    //       DwmEnableBlurBehindWindow đều thất bại: cho ra khối ĐEN hoặc TRẮNG đặc.
    //    4. Tắt thấu kính blur của LensLayer (nó lấy CreateBackdropBrush() của
    //       cửa sổ, nên sẽ blur một bề mặt đen thành các thẻ kính đen kịt).
    private bool _windowBackgroundEnabled = true;
    private bool _backgroundModeApplied;
    private bool _windowTransparent;

    [StructLayout(LayoutKind.Sequential)]
    private struct DwmMargins { public int Left, Right, Top, Bottom; }

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref DwmMargins margins);

    /// <summary>
    /// Bật/tắt toàn bộ phần nền của launcher. Tắt = trong suốt, nhìn xuyên thấy
    /// desktop phía sau; thẻ kính / chữ / nút vẫn nguyên. Gọi lại nhiều lần vô hại.
    /// </summary>
    public void ApplyWindowBackgroundMode(bool showBackground)
    {
        // Đã áp đúng chế độ này rồi thì KHÔNG làm lại: hàm này gọi
        // EnsureWindowCaptureable() (ép DWM vẽ lại cửa sổ) và gán lại brush nền.
        // Trước đây hàm chạy lại mỗi lần chuyển tab ⇒ mỗi lần bấm tab lại ép
        // DWM vẽ lại ⇒ giật.
        if (_backgroundModeApplied && _windowBackgroundEnabled == showBackground) return;
        _backgroundModeApplied = true;
        var wasOff = !_windowBackgroundEnabled;
        _windowBackgroundEnabled = showBackground;
        try
        {
            if (showBackground)
            {
                ThemeService.SetBaseBackgroundVisible(true);
                RootGrid.Background = ThemeService.GetBrush("LgBgBrush");
                BackgroundHost.Visibility = Visibility.Visible;
                if (wasOff)
                {
                    GlassService.Apply(_state.Database.Settings.GlassOpacityPercent);
                    // ClearBackground() lúc tắt đã xoá Source và đặt _backgroundCurrentPath
                    // = null. Phải nạp lại ảnh, nếu không bật lại chỉ thấy màu nền trơn.
                    UpdateBackgroundDisplay(animate: false);
                    UpdateBackgroundTimerState();
                }
                SetWindowTransparent(false);
                ApplyVideoPauseState();
            }
            else
            {
                StopBackgroundTimer();
                ClearBackground();
                BackgroundHost.Visibility = Visibility.Collapsed;
                ThemeService.SetBaseBackgroundVisible(false);
                // Gán đích danh brush trong suốt (ngoài việc bật Opacity=0 ở token),
                // phòng khi ThemeResource trỏ tới một instance brush khác.
                RootGrid.Background = new SolidColorBrush(Colors.Transparent);
                // Thấu kính dùng CreateBackdropBrush(): khi cửa sổ trong suốt nó lấy
                // phải bề mặt đen của DWM nên các thẻ kính biến thành khối đen đặc.
                // Tắt riêng lớp blur (giữ nguyên màu acrylic) là desktop lộ qua thẻ.
                GlassState.GlassFactor = 0;
                GlassState.NotifyChanged();
                SetWindowTransparent(true);
                ApplyVideoPauseState();
            }
            EnsureWindowCaptureable();
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("ApplyWindowBackgroundMode", ex);
        }
    }

    private SystemBackdrop? _transparentBackdrop;

    /// <summary>
    /// Acrylic KHÔNG pha màu: DesktopAcrylicBackdrop của bản 1.5 không có thuộc
    /// tính TintOpacity/LuminosityOpacity nên mặc định cho một mặt kính trắng đục.
    /// Dùng trực tiếp DesktopAcrylicController để đưa cả hai về 0 — DWM lấy chính
    /// desktop phía sau làm nền, chỉ còn lại độ mờ (blur) rất nhẹ của acrylic.
    /// Controller phải sống cùng SystemBackdrop và gỡ target lúc ngắt kết nối,
    /// nếu không lần bật lại sẽ bị giữ nền cũ.
    /// </summary>
    private sealed class ClearAcrylicBackdrop : SystemBackdrop
    {
        private Microsoft.UI.Composition.SystemBackdrops.DesktopAcrylicController? _controller;

        protected override void OnTargetConnected(
            Microsoft.UI.Composition.ICompositionSupportsSystemBackdrop connectedTarget,
            XamlRoot xamlRoot)
        {
            base.OnTargetConnected(connectedTarget, xamlRoot);
            try
            {
                var controller = new Microsoft.UI.Composition.SystemBackdrops.DesktopAcrylicController
                {
                    TintColor = Color.FromArgb(0, 255, 255, 255),
                    TintOpacity = 0f,
                    LuminosityOpacity = 0f,
                    FallbackColor = Color.FromArgb(0, 0, 0, 0),
                };
                controller.SetSystemBackdropConfiguration(
                    new Microsoft.UI.Composition.SystemBackdrops.SystemBackdropConfiguration
                    {
                        IsInputActive = true,
                        Theme = Microsoft.UI.Composition.SystemBackdrops.SystemBackdropTheme.Default,
                    });
                controller.AddSystemBackdropTarget(connectedTarget);
                _controller = controller;
            }
            catch (Exception ex)
            {
                DiagnosticsLog.Append("ClearAcrylicBackdrop", ex);
            }
        }

        protected override void OnTargetDisconnected(
            Microsoft.UI.Composition.ICompositionSupportsSystemBackdrop disconnectedTarget)
        {
            try
            {
                if (_controller is { } c)
                {
                    c.RemoveSystemBackdropTarget(disconnectedTarget);
                    c.Dispose();
                    _controller = null;
                }
            }
            catch (Exception ex)
            {
                DiagnosticsLog.Append("ClearAcrylicBackdrop.Disconnect", ex);
            }
            base.OnTargetDisconnected(disconnectedTarget);
        }
    }

    /// <summary>
    /// Bật/tắt trong suốt cho cửa sổ:
    ///   1. Gắn ClearAcrylicBackdrop: DesktopAcrylicController với TintOpacity =
    ///      LuminosityOpacity = 0, để DWM lấy chính desktop phía sau làm nền.
    ///      DesktopAcrylicBackdrop mặc định (bản WinAppSDK 1.5) cho mặt kính trắng
    ///      đục; còn tự tạo Windows.UI.Composition.Compositor() để gán brush alpha=0
    ///      thì ném UnauthorizedAccessException "must initialize DispatcherQueue".
    ///   2. RootGrid.Background = Transparent (đặt ở ApplyWindowBackgroundMode),
    ///      ẩn BackgroundHost và tắt thấu kính blur để không che mất nền mới.
    ///   3. DwmExtendFrameIntoClientArea margins = 0. Dùng -1 sẽ kéo khung cửa sổ
    ///      (trắng ở light / đen ở dark) phủ kín client — chính là cái khối đen
    ///      trong ảnh chụp của người dùng.
    ///  Bật lại nền: SystemBackdrop = null → Windows vẽ nền như cũ.
    /// </summary>
    private void SetWindowTransparent(bool transparent)
    {
        if (_windowTransparent == transparent) return;
        try
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            if (hwnd == IntPtr.Zero) return;

            SystemBackdrop = transparent
                ? (_transparentBackdrop ??= new ClearAcrylicBackdrop())
                : null;

            // Kéo margins về 0 để DWM không tô khung cửa sổ (trắng/đen) lên client.
            var margins = new DwmMargins { Left = 0, Right = 0, Top = 0, Bottom = 0 };
            DwmExtendFrameIntoClientArea(hwnd, ref margins);

            _windowTransparent = transparent;
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("SetWindowTransparent", ex);
        }
    }
    private void AdvanceBackground(bool animate)
    {
        var s = _state.Database.Settings;
        if (!IsBackgroundSlideshow(s)) return;
        var order = _state.BackgroundPlayOrder;
        if (order.Count == 0) return;
        var next = _state.BackgroundIndexCache + 1;
        if (next >= order.Count)
        {
            next = 0;
            if (s.BackgroundRandomOrder && order.Count > 1) ShuffleInPlace(order);
        }
        _state.BackgroundIndexCache = next;
        UpdateBackgroundDisplay(animate);
    }
    private void UpdateBackgroundTimerState()
    {
        var s = _state.Database.Settings;
        var shouldRun = _windowBackgroundEnabled && IsBackgroundSlideshow(s) && (!s.BackgroundOnlyWhenMinimized || _backgroundHidden);
        if (shouldRun) StartBackgroundTimer();
        else StopBackgroundTimer();
    }
    private void StartBackgroundTimer()
    {
        var s = _state.Database.Settings;
        if (!IsBackgroundSlideshow(s) || !_windowBackgroundEnabled) return;
        if (s.BackgroundOnlyWhenMinimized && !_backgroundHidden) return;
        _backgroundTimer ??= DispatcherQueue.CreateTimer();
        var wanted = TimeSpan.FromSeconds(Math.Max(1, s.BackgroundIntervalSeconds));
        if (_backgroundTimer.IsRunning && _backgroundTimer.Interval == wanted) return;
        _backgroundTimer.Stop();
        _backgroundTimer.Interval = wanted;
        _backgroundTimer.IsRepeating = true;
        _backgroundTimer.Tick -= BackgroundTimer_Tick;
        _backgroundTimer.Tick += BackgroundTimer_Tick;
        _backgroundTimer.Start();
    }
    private void StopBackgroundTimer() => _backgroundTimer?.Stop();
    private void BackgroundTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        var s = _state.Database.Settings;
        if (!IsBackgroundSlideshow(s) || !_windowBackgroundEnabled) { StopBackgroundTimer(); return; }
        var wanted = TimeSpan.FromSeconds(Math.Max(1, s.BackgroundIntervalSeconds));
        if (sender.Interval != wanted) sender.Interval = wanted;
        SetBackgroundHidden(IsWindowHidden());
        if (s.BackgroundOnlyWhenMinimized && !_backgroundHidden) return;
        AdvanceBackground(animate: !_backgroundHidden);
    }
    private void SetBackgroundHidden(bool hidden)
    {
        if (_backgroundHidden == hidden) return;
        _backgroundHidden = hidden;
        if (_pageCache.TryGet("calculator", out var calc) && calc is Views.CalculatorPage calculator)
            calculator.SetLauncherHidden(hidden);
        ApplyVideoPauseState();
        var s = _state.Database.Settings;
        if (!IsBackgroundSlideshow(s) || !s.BackgroundOnlyWhenMinimized) return;
        if (hidden)
        {
            UpdateBackgroundTimerState();
        }
        else
        {
            StopBackgroundTimer();
            AdvanceBackground(animate: true);
        }
    }
    private void UpdateOverlayForTab(string tag)
    {
        _currentTab = tag;
        var s = _state.Database.Settings;
        TabOverlay.Opacity = Math.Clamp(s.OtherTabsOverlayOpacity, 0, 0.9);

        // Mọi tab đã có thẻ kính riêng (GlassCard) nên không dùng tấm kính lớn
        // phía sau nữa — giữ nguyên Collapsed để không sinh lớp nền đục kép.
        if (PageGlass != null)
            PageGlass.Visibility = Visibility.Collapsed;
    }
    private static string CurrentVersion() => LauncherUpdateService.CurrentVersion;
    public void ApplyDevVersion()
    {
        var ver = CurrentVersion();
        Title = "HoYo Launcher Mods " + ver;
        if (PaneVersionText != null) PaneVersionText.Text = "v" + ver;
    }
    private void ApplyPaneChrome()
    {
        PaneVersionText.Text = "v" + CurrentVersion();
        ApplyDevTabLabels();
    }
    public void ApplyDevTabLabels()
    {
        ApplyLocalizedChrome();
    }

    // ═══════════════════════════ SIDEBAR ═══════════════════════════

    /// <summary>Thứ tự mục menu; tag rỗng = dòng tiêu đề nhóm.</summary>
    private static readonly (string Tag, string Glyph, string Key)[] NavDefs =
    {
        ("launch",      "\uE768", "Khởi chạy"),
        ("system",      "\uE770", "Hệ Thống"),
        ("characters",  "\uE77B", "Nhân vật"),
        ("weapons",     "\uE7C8", "Vũ khí"),
        ("effects",     "\uE945", "Hiệu ứng"),
        ("unsorted",    "\uE71D", "Chưa phân loại"),
        ("modfolders",  "\uE8B7", "Thư Mục Mod"),
        ("",            "",       "CÔNG CỤ"),
        ("hoyolab",     "\uE7EF", "Admin [ Quản trị viên ]"),
        ("starluxe",    "\uE790", "StarLuxe"),
        ("fixmods",     "\uE90F", "Fix Mods"),
        ("macro",       "\uE765", "Macro"),
        ("plugins",     "\uEA86", "Plugin"),
        ("database",    "\uE8F1", "Cơ sở dữ liệu"),
        ("calculator",  "\uE8EF", "Công Cụ Dự Tính Bồi Dưỡng"),
        ("",            "",       "HỆ THỐNG"),
        ("guide",       "\uE946", "Hướng dẫn"),
        ("trash",       "\uE74D", "Thùng rác"),
    };

    private TextBlock? _toolsHeader;
    private TextBlock? _systemHeader;

    private void BuildSidebar()
    {
        NavStack.Children.Clear();
        _toolsHeader = null;
        _systemHeader = null;
        var headerIndex = 0;
        foreach (var def in NavDefs)
        {
            if (string.IsNullOrEmpty(def.Tag))
            {
                var header = new TextBlock
                {
                    Text = Loc.T(def.Key),
                    FontSize = 11,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    CharacterSpacing = 80,
                    Foreground = ThemeService.GetBrush("LgInk3Brush"),
                    Margin = new Thickness(12, 10, 12, 4),
                };
                if (headerIndex++ == 0) _toolsHeader = header; else _systemHeader = header;
                NavStack.Children.Add(header);
                continue;
            }
            var item = CreateNavItem(def.Tag, def.Glyph, Loc.T(def.Key));
            NavStack.Children.Add(item);
        }
    }

    private Controls.NavItem CreateNavItem(string tag, string glyph, string text)
    {
        var item = new Controls.NavItem(tag, glyph, text);
        item.Click += NavItem_Click;
        return item;
    }

    private IEnumerable<Controls.NavItem> NavItems()
    {
        foreach (var child in NavStack.Children)
            if (child is Controls.NavItem item) yield return item;
    }

    /// <summary>Navigation tag -> Vietnamese source key used for translation.</summary>
    private static readonly Dictionary<string, string> NavLabelKeys = new()
    {
        ["launch"] = "Khởi chạy",
        ["characters"] = "Nhân vật",
        ["weapons"] = "Vũ khí",
        ["effects"] = "Hiệu ứng",
        ["starluxe"] = "StarLuxe",
        ["hoyolab"] = "Admin [ Quản trị viên ]",
        ["database"] = "Cơ sở dữ liệu",
        ["calculator"] = "Công Cụ Dự Tính Bồi Dưỡng",
        ["unsorted"] = "Chưa phân loại",
        ["modfolders"] = "Thư Mục Mod",
        ["fixmods"] = "Fix Mods",
        ["macro"] = "Macro",
        ["trash"] = "Thùng rác",
        ["guide"] = "Hướng dẫn",
        ["system"] = "Hệ Thống",
        ["plugins"] = "Plugin",
        ["settings"] = "Cài đặt",
    };
    /// <summary>
    /// Re-applies every string this window parsed once at startup (nav pane, pane header,
    /// settings entry). Dev-custom tab names always win over the translated defaults.
    /// </summary>
    public void ApplyLocalizedChrome()
    {
        PaneTitleText.Text = Loc.T("HOYO LAUNCHER");
        if (_toolsHeader is not null) _toolsHeader.Text = Loc.T("CÔNG CỤ");
        if (_systemHeader is not null) _systemHeader.Text = Loc.T("HỆ THỐNG");
        foreach (var item in NavItems())
        {
            var tag = item.NavTag;
            if (tag.StartsWith("plugin:", StringComparison.Ordinal))
            {
                var plugin = _plugins.Tabs.FirstOrDefault(t => t.NavTag == tag);
                if (plugin is not null) item.Label.Text = Loc.T(plugin.Title);
                continue;
            }
            var custom = DevSettingsService.Instance.TabLabelOrNull(tag);
            if (custom is not null)
            {
                item.Label.Text = custom;
                continue;
            }
            if (NavLabelKeys.TryGetValue(tag, out var key)) item.Label.Text = Loc.T(key);
        }
        UpdateThemeToggleChrome();
    }
    private void OnLanguageChanged(object? sender, EventArgs e) => ReloadForLanguage();
    /// <summary>
    /// Called after the translation dictionary has been swapped. Text already parsed by XAML
    /// is frozen, so the current page is re-navigated to rebuild it against the new strings.
    /// </summary>
    public void ReloadForLanguage()
    {
        ApplyLocalizedChrome();
        if (FindNavItem(_currentTab) is null && _currentTab != "settings") return;
        _languageReload = true;
        try
        {
            ClearPageCache();
            _ = NavigateToTagAsync(_currentTab);
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("MainWindow.ReloadForLanguage", ex);
        }
        finally
        {
            _languageReload = false;
        }
    }
    private Controls.NavItem? FindNavItem(string tag)
    {
        foreach (var item in NavItems())
            if (item.NavTag == tag) return item;
        return null;
    }
    private bool _languageReload;

    /// <summary>Đánh dấu mục đang chọn trong sidebar.</summary>
    private void SetActiveNavItem(string? tag)
    {
        Controls.NavItem? active = null;
        foreach (var item in NavItems())
        {
            item.IsActive = item.NavTag == tag;
            if (item.IsActive) active = item;
        }
        MoveNavIndicator(active, animate: _navIndicatorPlaced);
        if (active != null) _navIndicatorPlaced = true;
    }

    private bool _navIndicatorPlaced;
    private double _navPos;
    private Microsoft.UI.Composition.Visual? _navVisual;

    /// <summary>
    /// Trượt "viên thuốc" đang chọn tới mục <paramref name="item"/>.
    ///
    /// Chuyển động do COMPOSITOR chạy (GPU): ta chỉ giao một lệnh "dịch tới Y
    /// này", compositor tự tính từng khung hình. Trước đây là timer 16ms trên
    /// UI thread ghi Y vào XAML — mỗi lần ghi là một lần vẽ lại cây XAML, và
    /// chính cái timer đó còn giữ app vẽ liên tục 60 khung/s ⇒ CPU bị gánh nặng
    /// đúng lúc người dùng bấm chuyển tab.
    /// </summary>
    private void MoveNavIndicator(Controls.NavItem? item, bool animate)
    {
        if (NavIndicator == null) return;
        if (item == null)
        {
            NavIndicator.Opacity = 0;
            _navIndicatorPlaced = false;
            return;
        }

        // Mục vừa được dựng có thể chưa đo xong — chờ khung hình sau.
        if (item.ActualHeight < 1)
        {
            DispatcherQueue.TryEnqueue(() => MoveNavIndicator(item, animate));
            return;
        }

        double offsetY;
        try { offsetY = item.TransformToVisual(NavStack).TransformPoint(new Point(0, 0)).Y; }
        catch { return; }

        NavIndicator.Opacity = 1;
        NavIndicator.Height = item.ActualHeight;

        if (!animate || !EffectsService.Enabled)
        {
            SetNavIndicatorPosition(offsetY);
            return;
        }
        AnimateNavIndicatorTo(offsetY);
    }

    /// <summary>Đặt "viên thuốc" đúng chỗ, không có chuyển động.</summary>
    private void SetNavIndicatorPosition(double y)
    {
        _navPos = y;
        var visual = EnsureNavVisual();
        if (visual is null) return;
        try
        {
            // "Translation" là property của CompositionPropertySet: phải bật cờ
            // SetIsTranslationEnabled trước khi ghi/animate (xem LaunchPage).
            ElementCompositionPreview.SetIsTranslationEnabled(NavIndicator, true);
            visual.StopAnimation("Translation");
            visual.Properties.InsertVector3("Translation", new Vector3(0f, (float)y, 0f));
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("NavIndicator", ex);
        }
    }

    /// <summary>
    /// Trượt "viên thuốc" bằng animation của COMPOSITOR (GPU chạy, UI thread
    /// không phải tính tay từng khung hình).
    /// </summary>
    private void AnimateNavIndicatorTo(double y)
    {
        var visual = EnsureNavVisual();
        if (visual is null)
        {
            SetNavIndicatorPosition(y);
            return;
        }
        try
        {
            var compositor = visual.Compositor;
            // Vọt nhẹ qua đích rồi lắng xuống (nảy một chút như bản lò xo cũ).
            CompositionAnimationHelper.AnimateTranslation(compositor, visual, NavIndicator,
                new Vector3(0f, (float)_navPos, 0f),
                new Vector3(0f, (float)y, 0f),
                TimeSpan.FromMilliseconds(280),
                overshoot: true);
            _navPos = y;
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("NavIndicator", ex);
            SetNavIndicatorPosition(y);
        }
    }

    /// <summary>Lấy visual của "viên thuốc" để giao việc dịch chuyển cho GPU.</summary>
    private Microsoft.UI.Composition.Visual? EnsureNavVisual()
    {
        if (_navVisual is not null) return _navVisual;
        if (NavIndicator is null) return null;
        try
        {
            _navVisual = ElementCompositionPreview.GetElementVisual(NavIndicator);
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("NavIndicator", ex);
            _navVisual = null;
        }
        return _navVisual;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        ApplyPaneChrome();
        ApplyTextColorMode(_state.Database.Settings.TextColorMode);
        if (_state.IsSetupMode)
        {
            EnterSetupMode();
            return;
        }
        await NavigateToTagAsync("launch");
        if (_state.Database.Settings.PreloadAllPages) StartPreloadAll();
        // Bảo vệ thêm: WinUI đôi khi tự hiện cửa sổ ở nhịp Loaded dù đã Hide() từ
        // OnLaunched. Nếu chuyện đó xảy ra, đẩy ra ngoài màn hình + ẩn lại ngay.
        if (StartedHiddenToTray && AppWindow?.IsVisible == true)
        {
            DiagnosticsLog.Append("Window.LateHide", "WinUI tự hiện cửa sổ ở nhịp Loaded.");
            HideToTray();
        }
        // Chạy nền lúc bật máy: đừng dựng hộp thoại/path-check ngay (dễ thành
        // cửa sổ trắng trên desktop). Để dần khi ShowFromTray().
        if (!StartedHiddenToTray) await CheckSettingsPathsAsync();
    }

    /// <summary>
    /// Áp dụng chế độ màu chữ đã chọn trong Cài đặt: luôn sáng, luôn tối,
    /// hoặc theo theme. (Đã bỏ chế độ "tự động theo nền" — cơ chế đo ấy phải
    /// chụp màn hình cửa sổ liên tục nên làm cửa sổ giật.)
    /// </summary>
    public void ApplyTextColorMode(string? mode)
    {
        var normalized = ThemeService.NormalizeTextColorMode(mode);
        ThemeService.ApplyTextColorMode(normalized);
        EnsureWindowCaptureable();
    }

    /// <summary>
    /// Đảm bảo launcher LUÔN HIỂN THỊ trong ảnh chụp màn hình / OBS.
    ///
    /// Trước đây chế độ trong suốt gắn cờ WDA_EXCLUDEFROMCAPTURE để ảnh chụp dùng
    /// để tự đo màu chữ không bị chính chữ của launcher làm nhiễu. Chức năng tự đo
    /// theo nền ĐÃ BỎ, nên cờ đó giờ chỉ còn tác dụng phụ: launcher biến mất khỏi
    /// mọi ảnh chụp / bản ghi. Gọi WDA_NONE để dọn cờ nếu phiên bản cũ từng gắn;
    /// gọi lại nhiều lần vô hại.
    /// </summary>
    private void EnsureWindowCaptureable()
    {
        try
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            if (hwnd == IntPtr.Zero) return;
            ScreenToneReader.SetCaptureExclusion(hwnd, false);
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("EnsureWindowCaptureable", ex);
        }
    }
    private bool _setupMode;
    private void EnterSetupMode()
    {
        _setupMode = true;
        foreach (var child in NavStack.Children)
            if (child is FrameworkElement fe) fe.Visibility = Visibility.Collapsed;
        SetSidebarFooterVisible(false);
        TabOverlay.Opacity = 0;
        ShowCachedPage("setup");
    }
    public void ExitSetupMode()
    {
        if (!_setupMode) return;
        _setupMode = false;
        foreach (var child in NavStack.Children)
            if (child is FrameworkElement fe) fe.Visibility = Visibility.Visible;
        SetSidebarFooterVisible(true);
        RefreshBackgroundVisuals();
        _ = NavigateToTagAsync("launch");
    }

    // ═══════════════════════════════════════════════════════════════════
    //  HƯỚNG DẪN CHO NGƯỜI MỚI
    // ═══════════════════════════════════════════════════════════════════

    private Views.TutorialGuideWindow? _tutorialGuideWindow;

    /// <summary>
    /// Mở cửa sổ hướng dẫn cho người mới (ảnh chụp từng bước + nút Quay lại /
    /// Kế tiếp). Nếu cửa sổ đang mở thì đưa nó lên trước thay vì mở cửa sổ thứ hai.
    /// </summary>
    public void ShowTutorialGuide()
    {
        if (_tutorialGuideWindow is not null)
        {
            try { _tutorialGuideWindow.Activate(); return; }
            catch { _tutorialGuideWindow = null; }
        }
        try
        {
            var win = Views.TutorialGuideWindow.Show(this);
            _tutorialGuideWindow = win;
            win.Closed += (_, _) =>
            {
                if (ReferenceEquals(_tutorialGuideWindow, win)) _tutorialGuideWindow = null;
            };
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("MainWindow.ShowTutorialGuide", ex);
        }
    }

    /// <summary>
    /// Hướng dẫn tự hiện đúng MỘT lần: ngay sau khi người dùng mới hoàn tất
    /// thiết lập lần đầu. Sau đó người dùng mở lại bất cứ lúc nào bằng mục
    /// «Hướng dẫn» trên thanh bên.
    /// </summary>
    public void ShowTutorialGuideOnce()
    {
        try
        {
            var s = _state.Database.Settings;
            if (s.TutorialGuideShown) return;
            s.TutorialGuideShown = true;
            _state.SaveDatabase();
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("MainWindow.ShowTutorialGuideOnce", ex);
        }
        ShowTutorialGuide();
    }
    public void NavigateToSettings()
    {
        if (_currentTab == "settings" && _currentElement is Views.SettingsPage) return;
        // Nút Cài đặt đi thẳng vào đây (không qua NavigateToTagAsync) → phải tự
        // trả margin về 40px, nếu không trang Cài đặt vẫn dính margin 20 của tab
        // Khởi chạy và nội dung bị đè lên vùng kéo cửa sổ.
        ContentFrame.Margin = new Thickness(0, 40, 0, 0);
        UpdateOverlayForTab("settings");
        ShowCachedPage("settings");
    }
    public bool NavigateToTab(string tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return false;
        if (tag == "settings")
        {
            NavigateToSettings();
            return true;
        }
        if (FindNavItem(tag) is null) return false;
        _ = NavigateToTagAsync(tag);
        return true;
    }
    private void RebuildPluginTabs()
    {
        var tabs = _plugins.Tabs;
        var newTags = tabs.Select(t => t.NavTag).ToHashSet();
        if (_currentTab.StartsWith("plugin:", StringComparison.Ordinal) && !newTags.Contains(_currentTab))
            _ = NavigateToTagAsync("launch");

        for (var i = NavStack.Children.Count - 1; i >= 0; i--)
        {
            if (NavStack.Children[i] is Controls.NavItem existing &&
                existing.NavTag.StartsWith("plugin:", StringComparison.Ordinal))
            {
                NavStack.Children.RemoveAt(i);
            }
        }
        var insertIndex = NavStack.Children.Count;
        for (var i = 0; i < NavStack.Children.Count; i++)
        {
            if (NavStack.Children[i] is Controls.NavItem mi && mi.NavTag == "plugins")
            {
                insertIndex = i;
                break;
            }
        }
        foreach (var tabInfo in tabs)
        {
            var item = CreateNavItem(tabInfo.NavTag, "\uEA86", Loc.T(tabInfo.Title));
            item.Visibility = _setupMode ? Visibility.Collapsed : Visibility.Visible;
            NavStack.Children.Insert(insertIndex, item);
            insertIndex++;
        }
    }
    private async Task CheckSettingsPathsAsync()
    {
        try
        {
            var validator = App.Services.GetRequiredService<PathValidationService>();
            var settingsSnapshot = _state.Database.Settings;
            var issues = await Task.Run(() => validator.Validate(settingsSnapshot));
            if (issues.Count == 0) return;
            var sb = new StringBuilder();
            foreach (var issue in issues)
            {
                sb.AppendLine($"• {issue.Label}:\n   {issue.Path}");
                if (!string.IsNullOrEmpty(issue.Detail))
                    sb.AppendLine($"   ↳ {issue.Detail}");
            }
            var dialog = new ContentDialog
            {
                Title = Loc.T("⚠️ Một số đường dẫn không hợp lệ"),
                Content = new ScrollViewer
                {
                    Content = new TextBlock { Text = sb.ToString().TrimEnd(), TextWrapping = TextWrapping.Wrap },
                    MaxHeight = 260
                },
                PrimaryButtonText = Loc.T("Đi tới Cài đặt"),
                CloseButtonText = Loc.T("Để sau"),
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = Content.XamlRoot
            };
            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.Primary)
                NavigateToSettings();
        }
        catch {   }
    }
    private bool _suppressSelectionChanged;
    private void LockDevOptions()
    {
        try
        {
            var dev = DevSettingsService.Instance;
            if (dev.Data.Unlocked) dev.Lock();
            (_currentElement as Views.SettingsPage)?.ApplyDevLockState();
        }
        catch {   }
    }
    private void NavItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Controls.NavItem item) _ = NavigateToTagAsync(item.NavTag);
    }

    private async Task NavigateToTagAsync(string tag)
    {
        if (string.IsNullOrEmpty(tag)) return;
        _navStartTicks = System.Diagnostics.Stopwatch.GetTimestamp();
        _navStartTag = tag;
        // Người dùng đang bấm tab liên tiếp: tạm dừng preload nền để không có
        // thêm Page mới được dựng/đính vào cây XAML giữa lúc đang đổi tab.
        DeferPreloadWhileNavigating();
        var isSettings = tag == "settings";

        // Trang Khởi chạy: bớt khoảng trống phía trên để thẻ khởi chạy được kéo
        // cao lên sát vạch người dùng đánh dấu (xem LaunchPage.xaml). Các trang
        // khác GIỮ 40px như cũ — nếu bớt thì nội dung sẽ đè lên vùng kéo cửa sổ
        // ở thanh tiêu đề (TitleDragRegion cao 46px).
        ContentFrame.Margin = tag == "launch"
            ? new Thickness(0, 20, 0, 0)
            : new Thickness(0, 40, 0, 0);

        if (!_languageReload &&
            _currentTab == "settings" && !isSettings &&
            _currentElement is Views.SettingsPage { Vm.IsDirty: true } settingsPage)
        {
            var shouldLeave = await ConfirmLeaveSettingsAsync(settingsPage);
            if (!shouldLeave) { SetActiveNavItem(null); return; }
        }
        if (!_languageReload && _currentTab == "settings" && !isSettings)
            LockDevOptions();
        if (isSettings)
        {
            NavigateToSettings();
            return;
        }

        // Mục «Hướng dẫn» KHÔNG phải một tab: nó mở cửa sổ hướng dẫn riêng,
        // tab hiện tại giữ nguyên nên người dùng không mất mạch đang xem.
        if (tag == "guide")
        {
            ShowTutorialGuide();
            return;
        }

        if (tag != "unsorted" && tag != "modfolders" && tag is not ("characters" or "weapons" or "effects"))
            _pendingFocusMod = null;
        RefreshBackgroundVisuals();
        _navPrepTicks = System.Diagnostics.Stopwatch.GetTimestamp();
        UpdateOverlayForTab(tag);
        SetActiveNavItem(tag);

        if (tag.StartsWith("plugin:", StringComparison.Ordinal))
        {
            var tabInfo = _plugins.Tabs.FirstOrDefault(t => t.NavTag == tag);
            DeactivateCurrentPage();
                if (tabInfo?.Page is UIElement pluginElement)
                {
                    // Plugin tự dựng UI ở cỡ chữ 100%. Ép cỡ 115%/đậm +100 của
                    // launcher lên cây của nó làm nhãn bị cắt trong các thẻ thống
                    // kê — đánh dấu bỏ qua, trả chữ về cỡ gốc rồi mới hiện.
                    if (pluginElement is FrameworkElement pluginFrameworkElement)
                        FontScaleService.MarkAsExternal(pluginFrameworkElement);
                    AttachPage(tag, pluginElement, applyFontScale: false);
                }
            else
            {
                if (_currentElement is not null) _currentElement.Visibility = Visibility.Collapsed;
                _currentElement = null;
            }
            _currentPageKey = null;
            _pageCache.Pin(null);
            FontScaleService.ScheduleApply();
            return;
        }
        switch (tag)
        {
            case "characters":
            case "weapons":
            case "effects":
            {
                object navParam = _pendingFocusEntity != null
                    ? (tag, _pendingFocusEntity, _pendingFocusMod)
                    : tag;
                _pendingFocusEntity = null;
                _pendingFocusMod = null;
                DiagnosticsLog.Append("NavigateToTagAsync", $"{tag} → ModManagementPage, tiêu điểm: {navParam}");
                ShowCachedPage(tag, navParam);
                break;
            }
            case "launch":
                ShowCachedPage("launch");
                break;
            case "unsorted":
            {
                object navParam = _pendingFocusMod != null ? (tag, _pendingFocusMod) : tag;
                _pendingFocusMod = null;
                ShowCachedPage("unsorted", navParam);
                break;
            }
            case "modfolders":
            {
                object navParam = _pendingFocusMod != null ? (tag, _pendingFocusMod) : tag;
                _pendingFocusMod = null;
                ShowCachedPage("modfolders", navParam);
                break;
            }
            case "fixmods":
                ShowCachedPage("fixmods");
                break;
            case "macro":
                ShowCachedPage("macro");
                break;
            case "trash":
                ShowCachedPage("trash");
                break;
            case "system":
                ShowCachedPage("system");
                break;
            case "plugins":
                ShowCachedPage("plugins");
                break;
            case "starluxe":
                ShowCachedPage("starluxe");
                break;
            case "hoyolab":
                ShowCachedPage("hoyolab");
                break;
            case "database":
                ShowCachedPage("database");
                break;
            case "calculator":
                ShowCachedPage("calculator");
                break;
        }
    }

    /// <summary>
    /// Trang bị đẩy khỏi kho (hết chỗ) → gỡ khỏi cây giao diện để không giữ
    /// visual tree của một trang không còn dùng.
    /// </summary>
    private void OnPageEvicted(string key, Page page)
    {
        try
        {
            _attached.Remove(key);
            ContentFrame.Children.Remove(page);
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("OnPageEvicted", ex);
        }
    }

    private Page CreatePageForTag(string tag) => tag switch
    {
        "launch" => new LaunchPage(),
        "characters" => new ModManagementPage(),
        "weapons" => new ModManagementPage(),
        "effects" => new ModManagementPage(),
        "unsorted" => new UnsortedPage(),
        "modfolders" => new ModFoldersPage(),
        "fixmods" => new FixModsPage(),
        "macro" => new MacroPage(),
        "trash" => new TrashPage(),
        "system" => new SystemPage(),
        "plugins" => new PluginsPage(),
        "starluxe" => new StarLuxePage(),
        "hoyolab" => new HoYoLabProfilePage(),
        "database" => new DatabasePage(),
        "calculator" => new Views.CalculatorPage(),
        "settings" => new Views.SettingsPage(),
        "setup" => new SetupPage(),
        _ => throw new ArgumentOutOfRangeException(nameof(tag), tag, null),
    };

    private void ShowCachedPage(string key, object? parameter = null)
    {
        try
        {
            _pageCache.Pin(_currentPageKey);
            var reused = _pageCache.Contains(key);
            var buildWatch = System.Diagnostics.Stopwatch.StartNew();
            var page = _pageCache.GetOrCreate(key, () => CreatePageForTag(key));
            buildWatch.Stop();

            // Trang MỚI (chưa có trong cache) phải đúng cỡ chữ TRƯỚC khi vẽ.
            // Lỗi cũ: AttachPage bật Visible ngay, còn Apply chỉ chạy sau 120 ms
            // (cộng thời gian duyệt cây) → lộ một khung hình cỡ chữ gốc rồi chữ
            // "nhảy" lên cỡ đã cài. Ẩn bằng Opacity=0: layout vẫn chạy, template
            // vẫn áp, Loaded vẫn phát — chỉ không có khung hình sai nào lọt ra.
            var coldPage = !reused ? page as FrameworkElement : null;
            if (coldPage is not null)
            {
                // Scale cây XAML của trang ngay, lúc cỡ chữ còn nguyên bản (hai pha
                // chụp-gốc-rồi-scale trong ApplyToTree nên không nhân dồn).
                FontScaleService.ApplyToTree(coldPage);
                coldPage.Opacity = 0;

                // Fallback: lỡ Loaded không phát vì lý do gì đó thì vẫn phải hiện
                // trang (lúc này Apply toàn cục ở 120 ms đã kịp scale xong).
                var revealTimer = DispatcherQueue.CreateTimer();
                revealTimer.Interval = TimeSpan.FromMilliseconds(400);
                revealTimer.IsRepeating = false;
                revealTimer.Tick += (_, _) =>
                {
                    revealTimer.Stop();
                    if (coldPage.Opacity < 1) coldPage.Opacity = 1;
                };
                revealTimer.Start();
            }

            // Chỉ gắn Loaded handler cho Page CÓ CỘNG MỚI, và chỉ một lần duy nhất.
            // Các lần quay lại tab sau đó page đã Loaded sẵn → không cần hook lại.
            if (coldPage is not null && !LoadedHookedPages.TryGetValue(page, out _))
            {
                LoadedHookedPages.Add(page, new object());
                var loadedWatch = System.Diagnostics.Stopwatch.StartNew();
                var loadedLogged = false;
                page.Loaded += (_, _) =>
                {
                    if (loadedLogged) return;
                    loadedLogged = true;
                    DiagnosticsLog.AppendOnly("Navigate",
                        $"→ {page.GetType().Name} [{key}] Loaded sau {loadedWatch.Elapsed.TotalMilliseconds:F0} ms (đo từ lúc gắn trang)");
                    // Template control chỉ được áp ở lượt layout đầu → scale nốt phần
                    // vừa sinh ra, ngay TRƯỚC khi gỡ Opacity=0. Chỉ duyệt cây trang
                    // này nên rẻ hơn nhiều so với Apply() toàn app. finally bảo đảm
                    // trang không bao giờ bị kẹt ở trạng thái ẩn.
                    try { FontScaleService.ApplyToTree(coldPage); }
                    finally { coldPage.Opacity = 1; }
                    // Bắt nốt các phần tử sinh ra muộn (item GridView materialize khi
                    // cuộn…). Có debounce nên gộp với lần gọi cuối ShowCachedPage.
                    FontScaleService.ScheduleApply();
                };
            }
            DeactivateCurrentPage();
            AttachPage(key, page);
            _currentPageKey = key;
            _pageCache.Pin(key);
            if (page is ICachedPage cached)
                cached.Activate(parameter);
            LogNavigationTiming(page.GetType().Name, reused, buildWatch.Elapsed.TotalMilliseconds);
            FontScaleService.ScheduleApply();
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("ShowCachedPage", ex);
        }
    }

    /// <summary>
    /// Đưa trang vào cây giao diện (nếu chưa có) rồi bật hiện nó, đồng thời ẩn trang
    /// đang mở. Trang KHÔNG bị tháo khỏi cây ⇒ WinUI giữ nguyên layout, item
    /// container và ảnh đã nạp ⇒ chuyển tab gần như tức thì.
    /// </summary>
    private void AttachPage(string key, UIElement element, bool applyFontScale = true)
    {
        if (!_attached.ContainsKey(key))
        {
            _attached[key] = element;
            element.Visibility = Visibility.Collapsed;
            ContentFrame.Children.Add(element);
        }
        if (_currentElement is not null && !ReferenceEquals(_currentElement, element))
            _currentElement.Visibility = Visibility.Collapsed;
        // Báo trang đang hiển thị cho FontScaleService: các lượt scale định kỳ sau
        // mỗi lần bấm tab chỉ duyệt cây trang này, không kéo theo 15 trang đã cache
        // (vẫn nằm Collapsed trong ContentFrame) → tránh cú giật ~600 ms.
        FontScaleService.SetCurrentPage(applyFontScale ? element as FrameworkElement : null);
        element.Visibility = Visibility.Visible;
        _currentElement = element;
    }

    private void DeactivateCurrentPage()
    {
        if (_currentElement is not ICachedPage current) return;
        try { current.Deactivate(); }
        catch (Exception ex) { DiagnosticsLog.Append("DeactivateCurrentPage", ex); }
    }

    private void ClearPageCache()
    {
        DeactivateCurrentPage();
        foreach (var element in _attached.Values)
        {
            try { ContentFrame.Children.Remove(element); }
            catch { }
        }
        _attached.Clear();
        _currentElement = null;
        _pageCache.Clear();
        _pageCache.Pin(null);
        _currentPageKey = null;
    }

    public void ApplyPageCacheSize()
    {
        _pageCache.Capacity = _state.Database.Settings.PageCacheSize;
    }

    private const int PreloadPageCapacity = 64;

    private static readonly string[] PreloadKeys =
    {
        "launch", "system", "characters", "weapons", "effects", "unsorted",
        "modfolders", "hoyolab", "starluxe", "fixmods", "macro", "plugins",
        "database", "calculator", "trash", "settings",
    };

    private DispatcherQueueTimer? _preloadTimer;
    private DispatcherQueueTimer? _preloadIdleTimer;
    private Queue<string>? _preloadQueue;

    public void ApplyPageCacheMode()
    {
        var s = _state.Database.Settings;
        if (s.PreloadAllPages)
        {
            _pageCache.Capacity = PreloadPageCapacity;
            StartPreloadAll();
            return;
        }
        StopPreloadAll();
        _pageCache.Capacity = s.PageCacheSize;
    }

    private void StartPreloadAll()
    {
        if (_preloadQueue is not null) return;

        // Autostart bằng --tray: cửa sổ đang ẩn, khỏi cần dựng 16 trang ngay
        // lúc Windows còn đang bật (CPU/GPU đang bịLive2D + wallpaper tranh).
        if (StartedHiddenToTray && IsWindowHidden())
        {
            _preloadDeferredUntilVisible = true;
            DiagnosticsLog.Append("Preload", "Hoãn dựng sẵn vì launcher đang chạy nền (--tray).");
            return;
        }

        _preloadQueue = new Queue<string>(PreloadKeys);
        _preloadTimer ??= DispatcherQueue.CreateTimer();
        _preloadTimer.Interval = TimeSpan.FromMilliseconds(70);
        _preloadTimer.IsRepeating = true;
        _preloadTimer.Tick -= PreloadTimer_Tick;
        _preloadTimer.Tick += PreloadTimer_Tick;
        _preloadTimer.Start();
        DiagnosticsLog.Append("Preload", Loc.Tf("Bắt đầu dựng sẵn {0} trang.", PreloadKeys.Length));
    }

    /// <summary>
    /// Tạm dừng preload trong lúc người dùng bấm tab liên tiếp, rồi tự chạy lại
    /// sau 1,2 giây không thao tác. Trước đây preload dựng Page mới cứ 70 ms dù
    /// đang chuyển tab → XAML vừa đổi cây vừa bị FontScale duyệt → đơ/crash.
    /// </summary>
    private void DeferPreloadWhileNavigating()
    {
        if (_preloadQueue is null || _preloadQueue.Count == 0 || _preloadTimer is null) return;
        _preloadTimer.Stop();
        _preloadIdleTimer ??= DispatcherQueue.CreateTimer();
        _preloadIdleTimer.Interval = TimeSpan.FromMilliseconds(1200);
        _preloadIdleTimer.IsRepeating = false;
        _preloadIdleTimer.Tick -= PreloadIdleTimer_Tick;
        _preloadIdleTimer.Tick += PreloadIdleTimer_Tick;
        _preloadIdleTimer.Stop();
        _preloadIdleTimer.Start();
    }

    private void PreloadIdleTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        sender.Stop();
        if (_preloadQueue is { Count: > 0 }) _preloadTimer?.Start();
    }

    private void StopPreloadAll()
    {
        if (_preloadQueue is null) return;
        _preloadQueue = null;
        _preloadTimer?.Stop();
        _preloadIdleTimer?.Stop();
        DiagnosticsLog.Append("Preload", "Dừng dựng sẵn.");
    }

    private void PreloadTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        var queue = _preloadQueue;
        if (queue is null || queue.Count == 0)
        {
            sender.Stop();
            _preloadQueue = null;
            DiagnosticsLog.Append("Preload", Loc.T("Đã dựng sẵn xong toàn bộ trang."));
            return;
        }
        var key = queue.Dequeue();
        try
        {
            if (!_pageCache.Contains(key))
                _pageCache.GetOrCreate(key, () => CreatePageForTag(key));
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("Preload", ex);
        }
    }

    private async Task<bool> ConfirmLeaveSettingsAsync(Views.SettingsPage settingsPage)
    {
        var dialog = new ContentDialog
        {
            Title = Loc.T("Có thay đổi chưa lưu"),
            Content = Loc.T("Bạn có thay đổi chưa lưu ở trang Cài đặt. Lưu lại trước khi rời trang?"),
            PrimaryButtonText = Loc.T("Lưu và Thoát"),
            SecondaryButtonText = Loc.T("Thoát"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = Content.XamlRoot
        };
        var result = await dialog.ShowAsync();
        switch (result)
        {
            case ContentDialogResult.Primary:
                await settingsPage.Vm.SaveCommand.ExecuteAsync(null);
                return true;
            case ContentDialogResult.Secondary:
                settingsPage.Vm.IsDirty = false;
                return true;
            default:
                return false;
        }
    }
    /// <summary>
    /// Sang thẳng tab Nhân vật và chọn một nhân vật. Không đi qua FindNavItem để
    /// không phụ thuộc vào việc tìm mục trong sidebar.
    /// </summary>
    public void GoToCharactersTab(string entityName)
    {
        _pendingFocusEntity = entityName;
        _pendingFocusMod = null;
        _ = NavigateToTagAsync("characters");
    }

    public void NavigateToEntity(string category, string entityName, string? modName = null)
    {
        var nav = FindNavItem(category);
        DiagnosticsLog.Append("NavigateToEntity", $"{category} / {entityName} — tìm thấy mục: {nav is not null}");
        if (nav is null) return;
        if (_currentTab == category)
        {
            ShowCachedPage(category, (category, entityName, modName));
            return;
        }
        _pendingFocusEntity = entityName;
        _pendingFocusMod = modName;
        _ = NavigateToTagAsync(category);
    }
    public void NavigateToModLocation(string modName)
    {
        if (string.IsNullOrWhiteSpace(modName)) return;
        var db = _state.Database;
        string? category = null;
        string? entity = null;
        foreach (var kv in db.Characters)
            if (kv.Value.Mods.Any(m => m.Name == modName)) { category = "characters"; entity = kv.Key; break; }
        if (category == null)
            foreach (var kv in db.Weapons)
                if (kv.Value.Mods.Any(m => m.Name == modName)) { category = "weapons"; entity = kv.Key; break; }
        if (category == null)
            foreach (var kv in db.Effects)
                if (kv.Value.Mods.Any(m => m.Name == modName)) { category = "effects"; entity = kv.Key; break; }
        if (category != null && entity != null)
        {
            NavigateToEntity(category, entity, modName);
            return;
        }
        if (db.Unsorted.Any(m => m.Name == modName))
        {
            FocusModInTab("unsorted", modName);
            return;
        }
        if (db.ModFolders.Any(f => f.Mods.Any(e => e.ModName == modName)))
        {
            FocusModInTab("modfolders", modName);
            return;
        }
        NavigateToTab("characters");
    }
    private void FocusModInTab(string tag, string modName)
    {
        if (_currentTab == tag)
        {
            switch (tag)
            {
                case "unsorted":
                    (_currentElement as UnsortedPage)?.FocusMod(modName);
                    break;
                case "modfolders":
                    (_currentElement as ModFoldersPage)?.FocusMod(modName);
                    break;
            }
            return;
        }
        _pendingFocusMod = modName;
        if (!NavigateToTab(tag)) _pendingFocusMod = null;
    }
    public void AttachShellIntegration(ShellIntegrationService shell)
    {
        _shell = shell;
        var iconPath = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
        _shell.ShowTrayIcon(iconPath, "HoYo Launcher Mods");
        _shell.TrayIconActivated += () => DispatcherQueue.TryEnqueue(ShowFromTray);
        _shell.TrayExitRequested += () => DispatcherQueue.TryEnqueue(() =>
        {
            _state.SessionWindowSize = null;
            StopMacrosForExit();
            Application.Current.Exit();
        });
        _shell.HotkeyPressed += () => DispatcherQueue.TryEnqueue(ToggleVisibility);
        ApplyHotkeySettings();
        if (AppWindow != null)
        {
            AppWindow.Closing += AppWindow_Closing;
            AppWindow.Changed += OnAppWindowChanged;
        }
        _gameWatcher = App.Services.GetRequiredService<GameRunningWatcherService>();
        _gameWatcher.GameRunningChanged += (_, running) => DispatcherQueue.TryEnqueue(() => ApplyAlwaysOnTop(running));
        _gameWatcher.GameTick += (_, running) => DispatcherQueue.TryEnqueue(() => ApplyGameBorderless(running));
        _gameWatcher.Start();
        App.Services.GetRequiredService<MacroEngineService>().Start();
        App.Services.GetRequiredService<RawMouseInputService>().Start();
        App.Services.GetRequiredService<MacroProEngineService>().Start();
        App.Services.GetRequiredService<MacroPanicService>().Start();
        App.Services.GetRequiredService<MacroProRecorderService>();
        var inGameHotkey = App.Services.GetRequiredService<InGameLauncherHotkeyService>();
        inGameHotkey.HotkeyPressed += () => DispatcherQueue.TryEnqueue(ToggleInGameLauncher);
        // Auto Skip V2 là plugin: tự quản lý phím tắt và trạng thái, không đụng core.
    }
    private void AppWindow_Closing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (!_state.Database.Settings.CloseToTray)
        {
            _state.SessionWindowSize = null;
            StopMacrosForExit();
            return;
        }
        args.Cancel = true;
        HideToTray();
    }
    /// <summary>
    /// Khởi động bằng --tray: đẩy cửa sổ ra ngoài màn hình TRƯỚC khi WinUI kịp vẽ,
    /// rồi mới ẩn. Ngay cả khi một nhịp Loaded/Activate sau đó tự hiện cửa sổ,
    /// khung trắng cũng nằm ngoài desktop nên người dùng không thấy gì.
    /// </summary>
    public void PrepareTrayStartup()
    {
        ParkWindowOffscreen();
        HideToTray();
        DiagnosticsLog.Append("Window.PrepareTrayStartup",
            $"visible={AppWindow?.IsVisible}; pos={AppWindow?.Position.X},{AppWindow?.Position.Y}");
    }

    private void ParkWindowOffscreen()
    {
        if (AppWindow == null) return;
        try
        {
            var pos = AppWindow.Position;
            if (pos.X == OffscreenParkingPosition.X && pos.Y == OffscreenParkingPosition.Y) return;
            _positionBeforeTrayParking ??= pos;
            AppWindow.Move(OffscreenParkingPosition);
        }
        catch (Exception ex) { DiagnosticsLog.Append("Window.ParkOffscreen", ex); }
    }

    private void RestoreWindowPositionAfterTray()
    {
        if (AppWindow == null) return;
        try
        {
            if (_positionBeforeTrayParking is Windows.Graphics.PointInt32 saved)
            {
                AppWindow.Move(saved);
                _positionBeforeTrayParking = null;
            }
            else CenterWindowAtStartup();
        }
        catch (Exception ex) { DiagnosticsLog.Append("Window.RestorePosition", ex); }
    }

    public void HideToTray()
    {
        _overlayShown = false;
        SetBackgroundHidden(true);
        if (StartedHiddenToTray) ParkWindowOffscreen();
        AppWindow?.Hide();
        DiagnosticsLog.Append("Window.HideToTray",
            $"tray={StartedHiddenToTray}; visible={AppWindow?.IsVisible}; pos={AppWindow?.Position.X},{AppWindow?.Position.Y}");
    }
    public void ShowFromTray()
    {
        DiagnosticsLog.Append("Window.ShowFromTray",
            $"tray={StartedHiddenToTray}; visible={AppWindow?.IsVisible}");
        _overlayShown = false;
        SetBackgroundHidden(false);
        if (AppWindow == null) return;
        RestoreWindowPositionAfterTray();
        AppWindow.Show();
        if (AppWindow.Presenter is OverlappedPresenter presenter) presenter.Restore();
        RestoreWindowSizeForShow();
        Activate();

        // Vừa được mở từ khay sau lần autostart: giờ mới dựng sẵn trang và
        // kiểm tra đường dẫn. Trước đó làm ở nền là nguyên nhân cửa sổ trắng +
        // CPU/GPU vọt cao trong lúc Windows vừa boot.
        if (_preloadDeferredUntilVisible)
        {
            _preloadDeferredUntilVisible = false;
            if (_state.Database.Settings.PreloadAllPages) StartPreloadAll();
        }
        if (StartedHiddenToTray && !_deferredPathCheckDone)
        {
            _deferredPathCheckDone = true;
            _ = CheckSettingsPathsAsync();
        }

        // Hiện cửa sổ xong mới tính lại trạng thái video (lúc này cửa sổ đã thấy
        // được nên video phải chạy lại nếu đang bị tạm dừng).
        ApplyVideoPauseState();
        ScheduleVideoResumeCheck();
        DispatcherQueue.TryEnqueue(() =>
        {
            var root = Content.XamlRoot;
            if (root == null) return;
            _ = App.Services.GetRequiredService<ImportantNoticeService>().TryShowPendingAsync(root);
            _ = App.Services.GetRequiredService<LauncherUpdateService>().TryShowPendingAsync(root);
        });
    }
    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    private const int SW_SHOWNOACTIVATE = 4;
    private void ToggleVisibility()
    {
        if (AppWindow == null) return;
        if (AppWindow.IsVisible && !IsWindowHidden())
        {
            HideToTray();
            return;
        }
        // Bấm phím tắt mở launcher = người dùng muốn thao tác trên launcher:
        // dừng macro trước để chuột không bị hai nguồn input giành nhau.
        StopMacrosForLauncherFocus();
        if (_gameWatcher?.LastGameRunning == true)
        {
            ShowInGameOverlay();
            return;
        }
        ShowFromTray();
    }

    private void ToggleInGameLauncher()
    {
        if (AppWindow == null) return;
        if (_overlayShown && AppWindow.IsVisible)
        {
            HideToTray();
            return;
        }
        StopMacrosForLauncherFocus();
        ShowInGameOverlay();
    }

    private void ShowInGameOverlay()
    {
        if (AppWindow == null) return;
        _overlayShown = true;
        ApplyGameBorderless(_gameWatcher?.LastGameRunning == true);
        SetBackgroundHidden(false);
        try
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            if (hwnd != IntPtr.Zero) ShowWindow(hwnd, SW_SHOWNOACTIVATE);
        }
        catch {   }
        if (AppWindow.Presenter is OverlappedPresenter presenter) presenter.IsAlwaysOnTop = true;
    }
    private OverlappedPresenterState? _lastPresenterState;
    private void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        SetBackgroundHidden(IsWindowHidden());
        // Minimize / Restore đổi trạng thái presenter: phải tự áp lại video, vì
        // SetBackgroundHidden() bỏ qua nếu cờ _backgroundHidden không đổi.
        ApplyVideoPauseState();
        if (!IsWindowHidden()) ScheduleVideoResumeCheck();
        TrackWindowSize(sender);
    }
    private void LogNavigationTiming(string pageName, bool reused, double buildMs)
    {
        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        var prep = _navPrepTicks == 0 ? 0 : (_navPrepTicks - _navStartTicks) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        var nav = _navStartTicks == 0 ? 0 : (now - _navPrepTicks) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        _navStartTicks = 0;
        _navPrepTicks = 0;
        var cache = reused ? "tái dùng" : $"dựng mới {buildMs:F0} ms";
        _pendingNavLine = $"→ {pageName} [{_navStartTag}] chuẩn bị {prep:F0} ms · điều hướng {nav:F0} ms · {cache}";
        LogFirstFrame();
    }
    private void LogFirstFrame()
    {
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        void Handler(object? s, object e)
        {
            CompositionTarget.Rendering -= Handler;
            var ms = (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            var line = _pendingNavLine;
            _pendingNavLine = null;
            if (line is null) return;
            DiagnosticsLog.AppendOnly("Navigate", $"{line} · khung hình đầu tiên {ms:F0} ms");
        }
        CompositionTarget.Rendering += Handler;
    }
    private string? _pendingNavLine;
    private long _navStartTicks;
    private long _navPrepTicks;
    private string _navStartTag = "";
    public bool ApplyWindowSizeLock()
    {
        if (AppWindow == null) return false;
        var s = _state.Database.Settings;
        if (string.Equals(s.WindowSizeMode, "ratio", StringComparison.OrdinalIgnoreCase))
        {
            ApplyRatioSize(AppWindow, s.WindowRatio);
            return true;
        }
        if (string.Equals(s.WindowSizeMode, "pinned", StringComparison.OrdinalIgnoreCase)
            && s.PinnedWindowWidth > 0 && s.PinnedWindowHeight > 0)
        {
            ResizeWithinWorkArea(AppWindow, s.PinnedWindowWidth, s.PinnedWindowHeight);
            return true;
        }
        return false;
    }
    private void ApplyRatioSize(AppWindow aw, string ratio)
    {
        try
        {
            // Cửa sổ đang maximize thì AppWindow.Resize bị bỏ qua → tỉ lệ "không đồng bộ".
            if (aw.Presenter is OverlappedPresenter p && p.State != OverlappedPresenterState.Restored)
            {
                try { p.Restore(); } catch { }
            }
            var wa = DisplayArea.GetFromWindowId(aw.Id, DisplayAreaFallback.Nearest).WorkArea;
            if (string.Equals(ratio, "fullscreen", StringComparison.OrdinalIgnoreCase))
            {
                ResizeWithinWorkArea(aw, wa.Width, wa.Height);
                return;
            }
            var sep = ratio.IndexOf(':');
            if (sep > 0
                && double.TryParse(ratio[..sep], System.Globalization.CultureInfo.InvariantCulture, out var rw) && rw > 0
                && double.TryParse(ratio[(sep + 1)..], System.Globalization.CultureInfo.InvariantCulture, out var rh) && rh > 0)
            {
                var targetRatio = rw / rh;
                var workRatio = (double)wa.Width / wa.Height;
                int w, h;
                if (workRatio > targetRatio) { h = wa.Height; w = (int)Math.Round(h * targetRatio); }
                else { w = wa.Width; h = (int)Math.Round(w / targetRatio); }
                ResizeWithinWorkArea(aw, w, h);
            }
        }
        catch {   }
    }
    private bool _snappingRatio;
    /// <summary>Ép lại tỉ lệ sau khi người dùng kéo cạnh cửa sổ. true = vừa resize.</summary>
    private bool TrySnapToRatio(AppWindow aw)
    {
        if (_snappingRatio) return false;
        var settings = _state.Database.Settings;
        if (!string.Equals(settings.WindowSizeMode, "ratio", StringComparison.OrdinalIgnoreCase)) return false;
        if (!TryParseRatio(settings.WindowRatio, out var ratio)) return false;
        var size = aw.Size;
        if (size.Width <= 0 || size.Height <= 0) return false;
        var targetHeight = (int)Math.Round(size.Width / ratio);
        if (Math.Abs(targetHeight - size.Height) <= 4) return false;
        _snappingRatio = true;
        try
        {
            aw.Resize(new Windows.Graphics.SizeInt32
            {
                Width = size.Width,
                Height = Math.Max(120, targetHeight)
            });
        }
        catch
        {
        }
        finally
        {
            _snappingRatio = false;
        }
        return true;
    }
    private static bool TryParseRatio(string? ratio, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(ratio)) return false;
        var sep = ratio.IndexOf(':');
        if (sep <= 0) return false;
        if (!double.TryParse(ratio[..sep], System.Globalization.CultureInfo.InvariantCulture, out var rw) || rw <= 0) return false;
        if (!double.TryParse(ratio[(sep + 1)..], System.Globalization.CultureInfo.InvariantCulture, out var rh) || rh <= 0) return false;
        value = rw / rh;
        return true;
    }
    /// <summary>
    /// Đưa cửa sổ về đúng kích thước của "cấu hình mặc định" đã lưu (dùng khi chế độ
    /// tỉ lệ là "tự do", vì ApplyWindowSizeLock khi đó không ép cỡ). Kẹp trong work area.
    /// </summary>
    public void ResizeToDefault(int width, int height)
    {
        if (AppWindow is null || width <= 0 || height <= 0) return;
        try { ResizeWithinWorkArea(AppWindow, width, height); } catch { }
    }
    private void ResizeWithinWorkArea(AppWindow aw, int width, int height)
    {
        try
        {
            var wa = DisplayArea.GetFromWindowId(aw.Id, DisplayAreaFallback.Nearest).WorkArea;
            var w = Math.Clamp(width, 200, wa.Width);
            var h = Math.Clamp(height, 120, wa.Height);
            if (aw.Size.Width != w || aw.Size.Height != h)
                aw.Resize(new Windows.Graphics.SizeInt32 { Width = w, Height = h });
            var pos = aw.Position;
            var x = Math.Clamp(pos.X, wa.X, Math.Max(wa.X, wa.X + wa.Width - w));
            var y = Math.Clamp(pos.Y, wa.Y, Math.Max(wa.Y, wa.Y + wa.Height - h));
            if (x != pos.X || y != pos.Y)
                aw.Move(new Windows.Graphics.PointInt32 { X = x, Y = y });
        }
        catch {   }
    }
    private void TrackWindowSize(AppWindow aw)
    {
        if (aw.Presenter is not OverlappedPresenter presenter) return;
        var state = presenter.State;
        if (_lastPresenterState == OverlappedPresenterState.Minimized && state == OverlappedPresenterState.Restored)
        {
            if (ApplyWindowSizeLock())
            {
                _lastPresenterState = state;
                return;
            }
            var remembered = _state.SessionWindowSize;
            if (remembered != null && aw.Size != remembered.Value)
            {
                try { aw.Resize(remembered.Value); } catch {   }
                _lastPresenterState = state;
                return;
            }
        }
        if (state == OverlappedPresenterState.Restored)
        {
            // Ở chế độ "tỉ lệ", kéo cạnh cửa sổ vẫn phải giữ đúng tỉ lệ đã chọn.
            if (TrySnapToRatio(aw)) return;
            _state.SessionWindowSize = aw.Size;
        }
        _lastPresenterState = state;
    }
    private void RestoreWindowSizeForShow()
    {
        if (AppWindow == null) return;
        if (ApplyWindowSizeLock()) return;
        var remembered = _state.SessionWindowSize;
        if (remembered == null) return;
        if (AppWindow.Presenter is not OverlappedPresenter p || p.State != OverlappedPresenterState.Restored) return;
        if (AppWindow.Size == remembered.Value) return;
        try { AppWindow.Resize(remembered.Value); } catch { }
    }
    public void CenterWindowAtStartup()
    {
        if (AppWindow == null) return;
        try
        {
            var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
            var size = AppWindow.Size;
            var x = area.X + Math.Max(0, (area.Width - size.Width) / 2);
            var y = area.Y + Math.Max(0, (area.Height - size.Height) / 2);
            AppWindow.Move(new Windows.Graphics.PointInt32(x, y));
        }
        catch { }
    }
    public void ApplyHotkeySettings()
    {
        if (_shell == null) return;
        var s = _state.Database.Settings;
        if (s.HotkeyEnabled && s.HotkeyVirtualKey != 0 && s.HotkeyModifiers != 0)
            _shell.RegisterHotkey((uint)s.HotkeyModifiers | ShellIntegrationService.MOD_NOREPEAT, (uint)s.HotkeyVirtualKey);
        else
            _shell.UnregisterCurrentHotkey();
    }
    private void ApplyAlwaysOnTop(bool gameRunning)
    {
        if (AppWindow?.Presenter is not OverlappedPresenter presenter) return;
        var shouldPin = _state.Database.Settings.AlwaysOnTopWhileGameRunning && gameRunning;
        if (presenter.IsAlwaysOnTop != shouldPin) presenter.IsAlwaysOnTop = shouldPin;
    }
    private GameWindowStyleService? _borderlessSvc;
    private void ApplyGameBorderless(bool gameRunning)
    {
        _borderlessSvc ??= App.Services.GetRequiredService<GameWindowStyleService>();
        _borderlessSvc.ApplyBorderlessWhileGameRunning(gameRunning);
    }

    /// <summary>
    /// Người dùng đang thao tác trên launcher thì không được để macro tiếp tục bắn
    /// chuột/phím — hai nguồn input sẽ giành nhau và con trỏ nhảy loạn.
    /// Overlay trong game dùng SW_SHOWNOACTIVATE nên KHÔNG kích hoạt cửa sổ, tức là
    /// chỉ khi người dùng thật sự bấm vào launcher thì macro mới bị dừng.
    /// </summary>
    private void StopMacrosForLauncherFocus()
    {
        try
        {
            var pro = App.Services.GetRequiredService<MacroProPlaybackService>();
            if (pro.IsPlaying)
            {
                pro.RequestStop();
                DiagnosticsLog.Append("Macro/Stop", "Launcher được kích hoạt → dừng Macro Pro đang phát.");
            }
            var basic = App.Services.GetRequiredService<MacroPlaybackService>();
            if (basic.IsPlaying)
            {
                basic.RequestStop();
                DiagnosticsLog.Append("Macro/Stop", "Launcher được kích hoạt → dừng Macro Cơ Bản đang phát.");
            }
        }
        catch
        {
        }
    }

    /// <summary>
    /// Thoát launcher khi macro đang phát: dừng và chờ một nhịp để khối finally của
    /// vòng phát nhả hết phím/nút chuột. Nếu tiến trình chết đột ngột khi đang giữ
    /// nút trái, Windows sẽ tưởng chuột vẫn bị nhấn → "lỗi chuột" toàn hệ thống.
    /// </summary>
    private void StopMacrosForExit()
    {
        try
        {
            var pro = App.Services.GetRequiredService<MacroProPlaybackService>();
            var basic = App.Services.GetRequiredService<MacroPlaybackService>();
            pro.RequestStop();
            basic.RequestStop();
            var deadline = Environment.TickCount64 + 500;
            while ((pro.IsPlaying || basic.IsPlaying) && Environment.TickCount64 < deadline)
                System.Threading.Thread.Sleep(10);
        }
        catch
        {
        }
    }
}
