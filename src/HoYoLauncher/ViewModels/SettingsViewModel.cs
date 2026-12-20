using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HoYoLauncherModsWinUI.Services;
using VirtualKey = Windows.System.VirtualKey;
namespace HoYoLauncherModsWinUI.ViewModels;
public partial class SettingsViewModel : ObservableObject
{
    private readonly AppStateService _state;
    private readonly PickerService _picker;
    private readonly D3dxIniService _d3dxIni;
    private readonly GamePathScanService _pathScan;
    private readonly FamilyPathService _family;
    private readonly FolderBackupService _backup;
    private CancellationTokenSource? _scanCts;
    [ObservableProperty] private string gameExe = "";
    [ObservableProperty] private string loaderExe = "";
    [ObservableProperty] private string modsPath = "";
    [ObservableProperty] private string dataPath = "";
    [ObservableProperty] private string background = "";
    [ObservableProperty] private string statsPanelImage = "";
    [ObservableProperty] private string dataFile = "";
    [ObservableProperty] private bool minimizeToTray = true;
    [ObservableProperty] private int launchDelay = 1500;
    [ObservableProperty] private double opacityPercent = 100;
    [ObservableProperty] private double overlayOpacityPercent = 55;
    [ObservableProperty] private double glassOpacityPercent = 100;
    [ObservableProperty] private bool autoThemeFromBackground = true;
    partial void OnAutoThemeFromBackgroundChanged(bool value)
    {
        if (_isLoadingSettings) return;
        _state.Database.Settings.AutoThemeFromBackground = value;
        _state.SaveDatabase();
        if (value) (App.MainWindow as MainWindow)?.ReapplyAutoTheme();
    }
    /// <summary>
    /// Trang Cài đặt đã bind xong. Trước mốc này Slider có thể đẩy 0 vào thuộc tính
    /// (giá trị mặc định của nó) và ghi đè độ đục thật xuống file — đó là lý do
    /// kính cứ tự chuyển sang trong suốt hoàn toàn sau vài lần mở Cài đặt.
    /// </summary>
    private bool _uiReady;

    public void MarkUiReady()
    {
        GlassOpacityPercent = _state.Database.Settings.GlassOpacityPercent;
        // Trả lại đúng giá trị thật cho công tắc (control có thể đã đẩy false vào lúc tạo).
        ShowWindowBackground = _state.Database.Settings.ShowWindowBackground;
        UiEffectsEnabled = _state.Database.Settings.UiEffectsEnabled;
        TextColorModeIndex = TextColorModeToIndex(_state.Database.Settings.TextColorMode);
        PageCacheSizeIndex = PageCacheIndexFromSize(_state.Database.Settings.PageCacheSize);
        _uiReady = true;
        GlassService.Apply(GlassOpacityPercent);
    }

    partial void OnGlassOpacityPercentChanged(double value)
    {
        // Chưa bind xong thì bỏ qua: đây là giá trị rác từ lúc Slider mới tạo.
        if (!_uiReady) return;
        // Xem trước ngay khi kéo thanh trượt, không cần bấm Lưu.
        GlassService.Apply(value);
        if (_isLoadingSettings) return;
        _state.Database.Settings.GlassOpacityPercent = value;
        _state.SaveDatabase();
    }
    [ObservableProperty] private int themeIndex;
    partial void OnThemeIndexChanged(int value)
    {
        var theme = value == 1 ? ThemeService.Light : ThemeService.Dark;
        ThemeService.Apply(theme);
        if (_isLoadingSettings) return;
        if (string.Equals(_state.Database.Settings.Theme, theme, StringComparison.OrdinalIgnoreCase)) return;
        _state.Database.Settings.Theme = theme;
        _state.SaveDatabase();
    }
    [ObservableProperty] private string heroImage = "";
    /// <summary>Bật/tắt ảnh riêng trong thẻ khởi chạy.</summary>
    [ObservableProperty] private bool showHeroImage = true;
    [ObservableProperty] private bool isHeroSlideshow;
    [ObservableProperty] private string heroFolder = "";
    [ObservableProperty] private double heroIntervalSeconds = 10;
    [ObservableProperty] private bool heroRandomOrder = true;
    [ObservableProperty] private int heroTransitionIndex;
    [ObservableProperty] private bool isBackgroundSlideshow;
    [ObservableProperty] private string backgroundFolder = "";
    [ObservableProperty] private double backgroundIntervalSeconds = 10;
    [ObservableProperty] private bool backgroundRandomOrder = true;
    [ObservableProperty] private bool backgroundOnlyWhenMinimized;
    /// <summary>
    /// Tạm dừng video nền launcher khi launcher thu nhỏ xuống khay hệ thống
    /// hoặc chạy ngầm. (Video thẻ khởi chạy đã bỏ — chỉ còn video nền.)
    /// </summary>
    [ObservableProperty] private bool pauseVideoWhenHidden = true;
    [ObservableProperty] private int backgroundTransitionIndex;
    /// <summary>
    /// Hiện hình nền của cửa sổ. Tắt → bỏ ảnh nền + làm nền trong suốt để nhìn xuyên
    /// thấy desktop phía sau. Áp dụng NGAY, không cần bấm Lưu (giống thanh độ đục kính).
    /// </summary>
    [ObservableProperty] private bool showWindowBackground = true;
    /// <summary>
    /// Tắt/bật TOÀN BỘ hiệu ứng (dành cho máy yếu): co giãn khi rê chuột, làm
    /// mờ kính, hiệu ứng chuyển ảnh, video nền. Áp dụng NGAY, không cần bấm Lưu
    /// (giống các mục "Hiện hình nền" / "Độ đục của kính").
    /// </summary>
    [ObservableProperty] private bool uiEffectsEnabled = true;
    /// <summary>
    /// Công tắc trên UI mang nhãn "TẮT toàn bộ hiệu ứng", nên IsOn = true phải
    /// tương ứng với UiEffectsEnabled = false. Thuộc tính đảo chiều này giúp khỏi
    /// phải dùng converter trong XAML: bật công tắc = tắt hiệu ứng.
    /// </summary>
    public bool DisableAllEffects
    {
        get => !UiEffectsEnabled;
        set
        {
            if (DisableAllEffects == value) return;
            UiEffectsEnabled = !value; // OnUiEffectsEnabledChanged báo lại cho binding
        }
    }
    partial void OnUiEffectsEnabledChanged(bool value)
    {
        // Giữ cho công tắc đảo chiều đồng bộ cả khi nạp cài đặt / MarkUiReady,
        // tức là cả lúc _uiReady còn false.
        OnPropertyChanged(nameof(DisableAllEffects));
        // ToggleSwitch mới tạo đẩy IsOn = false vào đây trước khi nạp cài đặt —
        // không chặn thì mỗi lần mở Cài đặt là hiệu ứng tự tắt.
        if (!_uiReady) return;
        _state.Database.Settings.UiEffectsEnabled = value;
        _state.SaveDatabase();
        EffectsService.Apply(value);
    }
    /// <summary>
    /// Chế độ màu chữ: 0 = luôn chữ sáng, 1 = luôn chữ đậm,
    /// 2 = theo bảng màu của theme. (Đã bỏ "tự động theo nền".)
    /// </summary>
    public IReadOnlyList<string> TextColorModeOptions { get; } = new[]
    {
        "Luôn chữ sáng",
        "Luôn chữ đậm",
        "Theo theme",
    };
    [ObservableProperty] private int textColorModeIndex;
    partial void OnTextColorModeIndexChanged(int value)
    {
        if (!_uiReady) return;
        var mode = TextColorModeFromIndex(value);
        _state.Database.Settings.TextColorMode = mode;
        _state.SaveDatabase();
        (App.MainWindow as MainWindow)?.ApplyTextColorMode(mode);
    }
    partial void OnShowWindowBackgroundChanged(bool value)
    {
        // ToggleSwitch mới tạo đẩy IsOn = false vào đây trước khi LoadFromState chạy —
        // không chặn thì mỗi lần mở Cài đặt là hình nền tự tắt và ghi false xuống file.
        if (!_uiReady) return;
        _state.Database.Settings.ShowWindowBackground = value;
        _state.SaveDatabase();
        OnPropertyChanged(nameof(ShowBackgroundStaticFields));
        OnPropertyChanged(nameof(ShowBackgroundSlideshowFields));
        (App.MainWindow as MainWindow)?.ApplyWindowBackgroundMode(value);
    }
    public IReadOnlyList<string> TransitionEffectOptions { get; } = new[]
    {
        ImageTransitionHelper.SettingNone,
        ImageTransitionHelper.SettingFade,
        ImageTransitionHelper.SettingPushVertical,
        ImageTransitionHelper.SettingPushHorizontal,
        ImageTransitionHelper.SettingPerspective,
    };
    private static string EffectKeyFromIndex(int index) => index switch
    {
        1 => ImageTransitionHelper.Fade,
        2 => ImageTransitionHelper.PushVertical,
        3 => ImageTransitionHelper.PushHorizontal,
        4 => ImageTransitionHelper.Perspective,
        _ => ImageTransitionHelper.None,
    };
    private static int EffectIndexFromKey(string? key) => ImageTransitionHelper.Normalize(key) switch
    {
        ImageTransitionHelper.Fade => 1,
        ImageTransitionHelper.PushVertical => 2,
        ImageTransitionHelper.PushHorizontal => 3,
        ImageTransitionHelper.Perspective => 4,
        _ => 0,
    };
    // Tắt hình nền thì cả cụm tuỳ chọn ảnh nền biến mất — không còn gì để chỉnh.
    public bool ShowBackgroundStaticFields => ShowWindowBackground && !IsBackgroundSlideshow;
    public bool ShowBackgroundSlideshowFields => ShowWindowBackground && IsBackgroundSlideshow;
    partial void OnIsBackgroundSlideshowChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowBackgroundStaticFields));
        OnPropertyChanged(nameof(ShowBackgroundSlideshowFields));
    }
    public bool ShowHeroStaticFields => !IsHeroSlideshow;
    public bool ShowHeroSlideshowFields => IsHeroSlideshow;
    partial void OnIsHeroSlideshowChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowHeroStaticFields));
        OnPropertyChanged(nameof(ShowHeroSlideshowFields));
    }
    private static string TextColorModeFromIndex(int index) => index switch
    {
        1 => ThemeService.TextColorDark,
        2 => ThemeService.TextColorTheme,
        _ => ThemeService.TextColorLight,
    };
    private static int TextColorModeToIndex(string? mode) =>
        ThemeService.NormalizeTextColorMode(mode) switch
        {
            ThemeService.TextColorDark => 1,
            ThemeService.TextColorTheme => 2,
            _ => 0,
        };

    [ObservableProperty] private bool runAtWindowsStartup;
    [ObservableProperty] private bool closeToTray = true;
    [ObservableProperty] private bool alwaysOnTopWhileGameRunning;
    [ObservableProperty] private bool borderlessWhileGameRunning;
    [ObservableProperty] private bool hotkeyEnabled;
    /// <summary>
    /// Số tab được giữ trong RAM (mỗi tab dựng đúng một lần rồi giữ cây giao diện).
    /// 0 = 2 tab · 1 = 4 tab · 2 = 6 tab · 3 = 10 tab · 4 = 16 tab.
    /// </summary>
    [ObservableProperty] private int pageCacheSizeIndex = 2;
    public IReadOnlyList<string> PageCacheSizeOptions { get; } = new[]
    {
        Loc.T("2 tab (tiết kiệm nhiều RAM nhất)"),
        Loc.T("4 tab"),
        Loc.T("6 tab (mặc định)"),
        Loc.T("10 tab"),
        Loc.T("16 tab (gần như không giới hạn)"),
    };
    private static int PageCacheSizeFromIndex(int index) => index switch
    {
        0 => 2,
        1 => 4,
        2 => 6,
        3 => 10,
        _ => 16,
    };
    private static int PageCacheIndexFromSize(int size) => size switch
    {
        <= 2 => 0,
        <= 4 => 1,
        <= 6 => 2,
        <= 10 => 3,
        _ => 4,
    };
    partial void OnPageCacheSizeIndexChanged(int value)
    {
        if (_isLoadingSettings || !_uiReady) return;
        var size = PageCacheSizeFromIndex(value);
        _state.Database.Settings.PageCacheSize = size;
        _state.SaveDatabase();
        (App.MainWindow as MainWindow)?.ApplyPageCacheSize();
    }
    /// <summary>
    /// Chế độ tối ưu: dựng sẵn toàn bộ cây giao diện của các tab vào RAM khi mở
    /// launcher (dành cho máy khoẻ). Khi bật, số tab giữ trong RAM bị bỏ qua.
    /// </summary>
    [ObservableProperty] private bool preloadAllPages;
    partial void OnPreloadAllPagesChanged(bool value)
    {
        if (_isLoadingSettings || !_uiReady) return;
        _state.Database.Settings.PreloadAllPages = value;
        _state.SaveDatabase();
        (App.MainWindow as MainWindow)?.ApplyPageCacheMode();
        OnPropertyChanged(nameof(ShowPageCacheSize));
    }
    public bool ShowPageCacheSize => !PreloadAllPages;
    [ObservableProperty] private string hotkeyDisplayText = Loc.T("Chưa đặt phím tắt");
    [ObservableProperty] private string inGameHotkeyDisplayText = Loc.T("Chưa đặt phím tắt");
    [ObservableProperty] private bool inGameHotkeyEnabled;
    [ObservableProperty] private int windowSizeModeIndex;
    [ObservableProperty] private int windowRatioIndex;
    [ObservableProperty] private string pinnedSizeText = Loc.T("Chưa ghim kích thước nào.");
    public IReadOnlyList<string> WindowRatioOptions { get; } = new[] { "Full màn hình", "21:9", "19:6", "16:9", "16:10", "4:3" };
    public string FamilyScopeText => _family.DescribeScope();
    public bool ShowRatioPicker => WindowSizeModeIndex == 1;
    public bool ShowPinControls => WindowSizeModeIndex == 2;
    partial void OnWindowSizeModeIndexChanged(int value)
    {
        OnPropertyChanged(nameof(ShowRatioPicker));
        OnPropertyChanged(nameof(ShowPinControls));
    }
    private static string SizeModeKeyFromIndex(int index) => index switch
    {
        1 => "ratio",
        2 => "pinned",
        _ => "free",
    };
    private static int SizeModeIndexFromKey(string? key) => key switch
    {
        "ratio" => 1,
        "pinned" => 2,
        _ => 0,
    };
    private static string RatioKeyFromIndex(int index) => index switch
    {
        0 => "fullscreen",
        1 => "21:9",
        2 => "19:6",
        3 => "16:9",
        4 => "16:10",
        _ => "4:3",
    };
    private static int RatioIndexFromKey(string? key) => key switch
    {
        "fullscreen" => 0,
        "21:9" => 1,
        "19:6" => 2,
        "16:9" => 3,
        "16:10" => 4,
        "4:3" => 5,
        _ => 3,
    };
    private int _pinnedWindowWidth;
    private int _pinnedWindowHeight;
    private void RefreshPinnedSizeText()
    {
        PinnedSizeText = (_pinnedWindowWidth > 0 && _pinnedWindowHeight > 0)
            ? Loc.Tf("Đã ghim: {0} × {1} px — mỗi lần mở launcher sẽ dùng đúng kích thước này.", _pinnedWindowWidth, _pinnedWindowHeight)
            : "Chưa ghim kích thước nào.";
    }
    [RelayCommand]
    private void PinCurrentWindowSize()
    {
        try
        {
            var size = App.MainWindow?.AppWindow?.Size;
            if (size == null || size.Value.Width <= 0 || size.Value.Height <= 0)
            {
                StatusText = Loc.T("⚠️ Không đọc được kích thước cửa sổ hiện tại.");
                return;
            }
            _pinnedWindowWidth = size.Value.Width;
            _pinnedWindowHeight = size.Value.Height;
            RefreshPinnedSizeText();
            if (!_isLoadingSettings) IsDirty = true;
            StatusText = Loc.T("Đã ghim kích thước hiện tại — nhớ bấm \"💾 Lưu cài đặt\" để áp dụng.");
        }
        catch (Exception ex)
        {
            StatusText = Loc.Tf("⚠️ Không ghim được kích thước: {0}", ex.Message);
        }
    }
    private int _hotkeyModifiers;
    private int _hotkeyVirtualKey;
    private int _inGameHotkeyModifiers;
    private int _inGameHotkeyVirtualKey;
    [ObservableProperty] private string d3dxIniPath = "";
    [ObservableProperty] private bool autoSyncD3dxIni = true;
    [ObservableProperty] private string resolvedD3dxIniText = Loc.T("Chưa xác định");
    [ObservableProperty] private string statusText = "";
    [ObservableProperty] private string folderBackupPath = "";
    [ObservableProperty] private string folderBackupStatusText = "";
    [ObservableProperty] private bool backupBusy;
    [ObservableProperty] private bool folderAutoBackup;
    public bool BackupIdle => !BackupBusy;
    partial void OnBackupBusyChanged(bool value) => OnPropertyChanged(nameof(BackupIdle));
    partial void OnFolderAutoBackupChanged(bool value)
    {
        if (_isLoadingSettings) return;
        var cfg = _backup.EnsureConfig();
        if (cfg.Enabled == value) return;
        cfg.Enabled = value;
        cfg.FolderPath = FolderBackupPath.Trim();
        _state.SaveDatabase();
        RefreshFolderBackupStateText();
    }
    private void RefreshFolderBackupStateText()
    {
        FolderBackupStatusText = FolderBackupService.DescribeConfig(_backup.EnsureConfig());
    }
    [RelayCommand]
    private async Task FolderBackupPickAsync()
    {
        try
        {
            var folder = await _picker.PickFolderAsync(App.MainWindow);
            if (string.IsNullOrWhiteSpace(folder)) return;
            FolderBackupPath = folder;
            var cfg = _backup.EnsureConfig();
            cfg.FolderPath = folder;
            _state.SaveDatabase();
            RefreshFolderBackupStateText();
        }
        catch (Exception ex)
        {
            FolderBackupStatusText = Loc.Tf("❌ Không chọn được thư mục: {0}", ex.Message);
        }
    }
    [RelayCommand]
    private async Task FolderBackupNowAsync()
    {
        if (BackupBusy) return;
        BackupBusy = true;
        try
        {
            var cfg = _backup.EnsureConfig();
            cfg.FolderPath = FolderBackupPath.Trim();
            _state.SaveDatabase();
            var result = await _backup.BackupNowAsync();
            RefreshFolderBackupStateText();
            FolderBackupStatusText = (result.Success ? Loc.T("✅ Đã sao lưu — ") : "❌ ") + result.Message;
        }
        catch (Exception ex)
        {
            FolderBackupStatusText = $"❌ {ex.Message}";
        }
        finally
        {
            BackupBusy = false;
        }
    }
    public ObservableCollection<string> AvailableDrives { get; } = new();
    [ObservableProperty] private string? selectedDrive;
    [ObservableProperty] private bool isScanning;
    [ObservableProperty] private string scanStatusText = "";
    [ObservableProperty] private string scanProgressText = "";
    public bool HasMultipleDrives => AvailableDrives.Count > 1;
    public bool CanScan => !IsScanning && !string.IsNullOrWhiteSpace(SelectedDrive);
    partial void OnIsScanningChanged(bool value) => OnPropertyChanged(nameof(CanScan));
    partial void OnSelectedDriveChanged(string? value) => OnPropertyChanged(nameof(CanScan));
    private bool _isLoadingSettings;
    private bool _isDirty;
    public bool IsDirty
    {
        get => _isDirty;
        set => SetProperty(ref _isDirty, value);
    }
    private static readonly HashSet<string> TrackedDirtyProperties = new()
    {
        nameof(GameExe), nameof(LoaderExe), nameof(ModsPath), nameof(DataPath), nameof(Background),
        nameof(StatsPanelImage), nameof(HeroImage), nameof(ShowHeroImage),
        nameof(IsBackgroundSlideshow), nameof(BackgroundFolder), nameof(BackgroundIntervalSeconds),
        nameof(BackgroundRandomOrder), nameof(BackgroundOnlyWhenMinimized), nameof(BackgroundTransitionIndex),
        nameof(PauseVideoWhenHidden),
        nameof(IsHeroSlideshow), nameof(HeroFolder), nameof(HeroIntervalSeconds),
        nameof(HeroRandomOrder), nameof(HeroTransitionIndex),
        nameof(MinimizeToTray), nameof(LaunchDelay), nameof(OpacityPercent), nameof(OverlayOpacityPercent), nameof(GlassOpacityPercent), nameof(AutoThemeFromBackground),
        nameof(D3dxIniPath), nameof(AutoSyncD3dxIni), nameof(RunAtWindowsStartup), nameof(CloseToTray),
        nameof(AlwaysOnTopWhileGameRunning), nameof(BorderlessWhileGameRunning), nameof(HotkeyEnabled),
        nameof(InGameHotkeyEnabled),
        nameof(WindowSizeModeIndex), nameof(WindowRatioIndex),
    };
    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_isLoadingSettings || _isDirty) return;
        if (e.PropertyName != null && TrackedDirtyProperties.Contains(e.PropertyName))
            IsDirty = true;
    }
    public SettingsViewModel(AppStateService state, PickerService picker, D3dxIniService d3dxIni,
        GamePathScanService pathScan, FamilyPathService family, FolderBackupService backupSvc)
    {
        _state = state;
        _picker = picker;
        _d3dxIni = d3dxIni;
        _pathScan = pathScan;
        _family = family;
        _backup = backupSvc;
        foreach (var drive in GamePathScanService.GetAvailableDriveRoots()) AvailableDrives.Add(drive);
        OnPropertyChanged(nameof(HasMultipleDrives));
        SelectedDrive = AvailableDrives.FirstOrDefault(d => d.StartsWith("C", StringComparison.OrdinalIgnoreCase))
                         ?? AvailableDrives.FirstOrDefault();
        LoadFromState();
    }
    public void LoadFromState()
    {
        _isLoadingSettings = true;
        var s = _state.Database.Settings;
        GameExe = s.GameExe ?? "";
        LoaderExe = s.LoaderExe ?? "";
        ModsPath = s.ModsPath ?? "";
        DataPath = s.DataPath ?? "";
        Background = s.Background ?? "";
        StatsPanelImage = s.StatsPanelImage ?? "";
        ThemeIndex = string.Equals(s.Theme, ThemeService.Light, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        HeroImage = s.HeroImage ?? "";
        ShowHeroImage = s.ShowHeroImage;
        IsBackgroundSlideshow = string.Equals(s.BackgroundMode, "slideshow", StringComparison.OrdinalIgnoreCase);
        BackgroundFolder = s.BackgroundFolder ?? "";
        BackgroundIntervalSeconds = s.BackgroundIntervalSeconds <= 0 ? 10 : s.BackgroundIntervalSeconds;
        BackgroundRandomOrder = s.BackgroundRandomOrder;
        BackgroundOnlyWhenMinimized = s.BackgroundOnlyWhenMinimized;
        PauseVideoWhenHidden = s.PauseVideoWhenHidden;
        BackgroundTransitionIndex = EffectIndexFromKey(s.BackgroundTransition);
        ShowWindowBackground = s.ShowWindowBackground;
        UiEffectsEnabled = s.UiEffectsEnabled;
        TextColorModeIndex = TextColorModeToIndex(s.TextColorMode);
        IsHeroSlideshow = string.Equals(s.HeroMode, "slideshow", StringComparison.OrdinalIgnoreCase);
        HeroFolder = s.HeroFolder ?? "";
        HeroIntervalSeconds = s.HeroIntervalSeconds <= 0 ? 10 : s.HeroIntervalSeconds;
        HeroRandomOrder = s.HeroRandomOrder;
        HeroTransitionIndex = EffectIndexFromKey(s.HeroTransition);
        MinimizeToTray = s.MinimizeToTray;
        LaunchDelay = s.LaunchDelay <= 0 ? 1500 : s.LaunchDelay;
        DataFile = _state.Bootstrap.DataFile ?? "";
        OpacityPercent = Math.Round((_state.Bootstrap.Opacity <= 0 ? 1.0 : _state.Bootstrap.Opacity) * 100);
        OverlayOpacityPercent = Math.Round(s.OtherTabsOverlayOpacity * 100);
        GlassOpacityPercent = s.GlassOpacityPercent;
        AutoThemeFromBackground = s.AutoThemeFromBackground;
        PageCacheSizeIndex = PageCacheIndexFromSize(s.PageCacheSize);
        PreloadAllPages = s.PreloadAllPages;
        OnPropertyChanged(nameof(ShowPageCacheSize));
        D3dxIniPath = s.D3dxIniPath ?? "";
        AutoSyncD3dxIni = s.AutoSyncD3dxIni;
        RunAtWindowsStartup = StartupService.IsEnabled();
        CloseToTray = s.CloseToTray;
        AlwaysOnTopWhileGameRunning = s.AlwaysOnTopWhileGameRunning;
        BorderlessWhileGameRunning = s.BorderlessWhileGameRunning;
        WindowSizeModeIndex = SizeModeIndexFromKey(s.WindowSizeMode);
        WindowRatioIndex = RatioIndexFromKey(s.WindowRatio);
        _pinnedWindowWidth = s.PinnedWindowWidth;
        _pinnedWindowHeight = s.PinnedWindowHeight;
        RefreshPinnedSizeText();
        var fb = s.FolderBackup;
        FolderBackupPath = fb?.FolderPath ?? "";
        FolderAutoBackup = fb?.Enabled == true;
        RefreshFolderBackupStateText();
        HotkeyEnabled = s.HotkeyEnabled;
        _hotkeyModifiers = s.HotkeyModifiers;
        _hotkeyVirtualKey = s.HotkeyVirtualKey;
        RefreshHotkeyDisplay();
        InGameHotkeyEnabled = s.InGameHotkeyEnabled;
        _inGameHotkeyModifiers = s.InGameHotkeyModifiers;
        _inGameHotkeyVirtualKey = s.InGameHotkeyVirtualKey;
        RefreshInGameHotkeyDisplay();
        StatusText = "";
        RefreshResolvedIniPath();
        _isLoadingSettings = false;
        IsDirty = false;
    }
    public void SetHotkeyFromKeys(IEnumerable<VirtualKey> keys)
    {
        uint mods = 0;
        var mainKey = VirtualKey.None;
        foreach (var k in keys)
        {
            switch (k)
            {
                case VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl:
                    mods |= ShellIntegrationService.MOD_CONTROL; break;
                case VirtualKey.Menu or VirtualKey.LeftMenu or VirtualKey.RightMenu:
                    mods |= ShellIntegrationService.MOD_ALT; break;
                case VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift:
                    mods |= ShellIntegrationService.MOD_SHIFT; break;
                case VirtualKey.LeftWindows or VirtualKey.RightWindows:
                    mods |= ShellIntegrationService.MOD_WIN; break;
                default:
                    mainKey = k; break;
            }
        }
        _hotkeyModifiers = (int)mods;
        _hotkeyVirtualKey = mainKey == VirtualKey.None ? 0 : (int)mainKey;
        HotkeyDisplayText = FormatHotkey(_hotkeyModifiers, _hotkeyVirtualKey, isPreview: true);
        if (!_isLoadingSettings) IsDirty = true;
    }
    public void RefreshHotkeyDisplay() => HotkeyDisplayText = FormatHotkey(_hotkeyModifiers, _hotkeyVirtualKey, isPreview: false);
    public void ShowHotkeyRecordingPrompt() => HotkeyDisplayText = Loc.T("Nhấn tổ hợp phím...");
    public void SetInGameHotkeyFromKeys(IEnumerable<VirtualKey> keys)
    {
        uint mods = 0;
        var mainKey = VirtualKey.None;
        foreach (var k in keys)
        {
            switch (k)
            {
                case VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl:
                    mods |= ShellIntegrationService.MOD_CONTROL; break;
                case VirtualKey.Menu or VirtualKey.LeftMenu or VirtualKey.RightMenu:
                    mods |= ShellIntegrationService.MOD_ALT; break;
                case VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift:
                    mods |= ShellIntegrationService.MOD_SHIFT; break;
                case VirtualKey.LeftWindows or VirtualKey.RightWindows:
                    mods |= ShellIntegrationService.MOD_WIN; break;
                default:
                    mainKey = k; break;
            }
        }
        _inGameHotkeyModifiers = (int)mods;
        _inGameHotkeyVirtualKey = mainKey == VirtualKey.None ? 0 : (int)mainKey;
        if (_inGameHotkeyVirtualKey != 0 && mods == 0)
        {
            InGameHotkeyDisplayText = Loc.T("Cần thêm phím bổ trợ (Ctrl/Alt/Shift/Win)");
            return;
        }
        InGameHotkeyDisplayText = FormatHotkey(_inGameHotkeyModifiers, _inGameHotkeyVirtualKey, isPreview: true);
        if (!_isLoadingSettings) IsDirty = true;
    }
    public void RefreshInGameHotkeyDisplay() => InGameHotkeyDisplayText = FormatHotkey(_inGameHotkeyModifiers, _inGameHotkeyVirtualKey, isPreview: false);
    public void ShowInGameHotkeyRecordingPrompt() => InGameHotkeyDisplayText = Loc.T("Nhấn tổ hợp phím...");
    [RelayCommand]
    private void ClearInGameHotkey()
    {
        _inGameHotkeyModifiers = 0;
        _inGameHotkeyVirtualKey = 0;
        InGameHotkeyEnabled = false;
        RefreshInGameHotkeyDisplay();
        if (!_isLoadingSettings) IsDirty = true;
    }
    [RelayCommand]
    private void ClearHotkey()
    {
        _hotkeyModifiers = 0;
        _hotkeyVirtualKey = 0;
        HotkeyEnabled = false;
        RefreshHotkeyDisplay();
        if (!_isLoadingSettings) IsDirty = true;
    }
    private static string FormatHotkey(int modifiers, int vk, bool isPreview)
    {
        var parts = new List<string>();
        if ((modifiers & ShellIntegrationService.MOD_CONTROL) != 0) parts.Add("Ctrl");
        if ((modifiers & ShellIntegrationService.MOD_ALT) != 0) parts.Add("Alt");
        if ((modifiers & ShellIntegrationService.MOD_SHIFT) != 0) parts.Add("Shift");
        if ((modifiers & ShellIntegrationService.MOD_WIN) != 0) parts.Add("Win");
        if (vk != 0) parts.Add(KeyDisplayName((VirtualKey)vk));
        if (parts.Count == 0) return isPreview ? Loc.T("Nhấn tổ hợp phím...") : Loc.T("Chưa đặt phím tắt");
        var text = string.Join(" + ", parts);
        return isPreview && vk == 0 ? text + " + ..." : text;
    }
    private static string KeyDisplayName(VirtualKey key) => key switch
    {
        VirtualKey.Space => "Space",
        VirtualKey.Escape => "Esc",
        VirtualKey.Enter => "Enter",
        VirtualKey.Tab => "Tab",
        >= VirtualKey.Number0 and <= VirtualKey.Number9 => ((int)key - (int)VirtualKey.Number0).ToString(),
        >= VirtualKey.F1 and <= VirtualKey.F24 => "F" + ((int)key - (int)VirtualKey.F1 + 1),
        _ => key.ToString()
    };
    partial void OnGameExeChanged(string value) => RefreshResolvedIniPath();
    partial void OnLoaderExeChanged(string value) => RefreshResolvedIniPath();
    partial void OnD3dxIniPathChanged(string value) => RefreshResolvedIniPath();
    private void RefreshResolvedIniPath()
    {
        var probe = _state.Database.Settings.Clone();
        probe.GameExe = GameExe;
        probe.LoaderExe = LoaderExe;
        probe.D3dxIniPath = D3dxIniPath;
        var found = _d3dxIni.ResolveIniPath(probe);
        ResolvedD3dxIniText = found ?? Loc.T("Chưa tìm thấy — kiểm tra lại đường dẫn 3DMigoto Loader.exe hoặc khai báo thủ công bên dưới.");
    }
    [RelayCommand]
    private async Task AutoScanAsync()
    {
        if (IsScanning) return;
        var root = SelectedDrive;
        if (string.IsNullOrWhiteSpace(root))
        {
            ScanStatusText = Loc.T("⚠️ Vui lòng chọn ổ đĩa cần quét.");
            return;
        }
        IsScanning = true;
        ScanStatusText = Loc.T("🔍 Đang quét, vui lòng chờ (có thể mất vài phút tùy dung lượng ổ)...");
        ScanProgressText = "";
        _scanCts = new CancellationTokenSource();
        var progress = new Progress<string>(p => ScanProgressText = p);
        try
        {
            var result = await _pathScan.ScanAsync(root, progress, _scanCts.Token);
            var found = new List<string>();
            var missing = new List<string>();
            if (result.GameExe != null) { GameExe = result.GameExe; found.Add("GenshinImpact.exe"); }
            else missing.Add("GenshinImpact.exe");
            var rejected = new List<string>();
            if (result.LoaderExe != null)
            {
                if (_family.IsProjectPathAllowed(result.LoaderExe)) { LoaderExe = result.LoaderExe; found.Add("3DMigoto Loader.exe"); }
                else rejected.Add("3DMigoto Loader.exe");
            }
            else missing.Add("3DMigoto Loader.exe");
            if (result.ModsPath != null)
            {
                if (_family.IsProjectPathAllowed(result.ModsPath)) { ModsPath = result.ModsPath; found.Add("Mods"); }
                else rejected.Add("Mods");
            }
            else missing.Add("Mods");
            if (result.DataPath != null)
            {
                if (_family.IsProjectPathAllowed(result.DataPath)) { DataPath = result.DataPath; found.Add("Data Mods"); }
                else rejected.Add("Data Mods");
            }
            else missing.Add("Data Mods");
            RefreshResolvedIniPath();
            var rejectedNote = rejected.Count > 0
                ? Loc.Tf(" Bỏ qua (ngoài thư mục mẹ): {0}.", string.Join(", ", rejected))
                : "";
            var truncatedNote = result.Truncated
                ? " ⚠️ Quét chỉ dò tới một mức độ sâu nhất định nên có thể còn thư mục chưa được dò" +
                  " — thử chọn thư mục/ổ cụ thể hơn hoặc chọn tay."
                : "";
            ScanStatusText = found.Count == 0
                ? "❌ Không tìm thấy gì trên ổ đã chọn. Hãy thử ổ khác hoặc chọn thủ công bên dưới." + rejectedNote + truncatedNote
                : Loc.Tf("✅ Đã tự điền: {0}.", string.Join(", ", found))
                  + (missing.Count > 0 ? Loc.Tf(" Chưa tìm thấy: {0} — chọn thủ công nếu cần.", string.Join(", ", missing)) : " Nhớ bấm \"💾 Lưu cài đặt\" để áp dụng.")
                  + rejectedNote + truncatedNote;
        }
        catch (OperationCanceledException)
        {
            ScanStatusText = Loc.T("⏹️ Đã hủy quét.");
        }
        catch (Exception ex)
        {
            ScanStatusText = Loc.Tf("⚠️ Lỗi khi quét: {0}", ex.Message);
        }
        finally
        {
            IsScanning = false;
            ScanProgressText = "";
            _scanCts = null;
        }
    }
    [RelayCommand]
    private void CancelScan() => _scanCts?.Cancel();
    [RelayCommand]
    private async Task PickGameExeAsync()
    {
        try
        {
            var p = await _picker.PickExeAsync(App.MainWindow);
            if (p != null) { GameExe = p; StatusText = Loc.T("Đã chọn GenshinImpact.exe"); }
        }
        catch (Exception ex) { StatusText = $"⚠️ {ex.Message}"; }
    }
    private bool AcceptProjectPath(string? path, string okMessage)
    {
        if (path == null) return false;
        var reject = _family.ValidateProjectPath(path);
        if (reject != null)
        {
            StatusText = Loc.T("❌ Không chấp nhận — ") + reject;
            return false;
        }
        StatusText = okMessage;
        return true;
    }
    [RelayCommand]
    private async Task PickLoaderExeAsync()
    {
        try
        {
            var p = await _picker.PickExeAsync(App.MainWindow);
            if (AcceptProjectPath(p, "Đã chọn 3DMigoto Loader.exe")) LoaderExe = p!;
        }
        catch (Exception ex) { StatusText = $"⚠️ {ex.Message}"; }
    }
    [RelayCommand]
    private async Task PickModsPathAsync()
    {
        try
        {
            var p = await _picker.PickFolderAsync(App.MainWindow);
            if (AcceptProjectPath(p, "Đã chọn thư mục Mods")) ModsPath = p!;
        }
        catch (Exception ex) { StatusText = $"⚠️ {ex.Message}"; }
    }
    [RelayCommand]
    private async Task PickDataPathAsync()
    {
        try
        {
            var p = await _picker.PickFolderAsync(App.MainWindow);
            if (AcceptProjectPath(p, "Đã chọn thư mục Data Mods")) DataPath = p!;
        }
        catch (Exception ex) { StatusText = $"⚠️ {ex.Message}"; }
    }
    [RelayCommand]
    private async Task PickBackgroundAsync()
    {
        try
        {
            // Nền cửa sổ nhận cả ảnh lẫn video (.mp4/.webm/...) — nên hộp thoại chọn
            // file phải cho chọn video nữa, không chỉ ảnh.
            var p = await _picker.PickMediaAsync(App.MainWindow, includeVideo: true);
            if (p != null) { Background = p; StatusText = Loc.T("Đã chọn ảnh nền"); }
        }
        catch (Exception ex) { StatusText = $"⚠️ {ex.Message}"; }
    }
    [RelayCommand]
    private async Task PickBackgroundFolderAsync()
    {
        try
        {
            var p = await _picker.PickFolderAsync(App.MainWindow);
            if (p != null) { BackgroundFolder = p; StatusText = Loc.T("Đã chọn thư mục ảnh nền"); }
        }
        catch (Exception ex) { StatusText = $"⚠️ {ex.Message}"; }
    }
    [RelayCommand]
    private async Task PickHeroImageAsync()
    {
        try
        {
            // Thẻ khởi chạy CHỈ nhận ảnh — video thẻ đã bỏ. Nếu cấu hình cũ còn
            // trỏ tới tệp video thì lúc dựng thẻ sẽ bỏ qua (không phát).
            var p = await _picker.PickMediaAsync(App.MainWindow, includeVideo: false);
            if (p != null) { HeroImage = p; StatusText = Loc.T("Đã chọn ảnh cho thẻ Genshin Impact"); }
        }
        catch (Exception ex) { StatusText = $"⚠️ {ex.Message}"; }
    }
    [RelayCommand]
    private async Task PickHeroFolderAsync()
    {
        try
        {
            var p = await _picker.PickFolderAsync(App.MainWindow);
            if (p != null) { HeroFolder = p; StatusText = Loc.T("Đã chọn thư mục ảnh cho thẻ Genshin Impact"); }
        }
        catch (Exception ex) { StatusText = $"⚠️ {ex.Message}"; }
    }
    [RelayCommand]
    private async Task PickStatsPanelImageAsync()
    {
        try
        {
            var p = await _picker.PickImageAsync(App.MainWindow);
            if (p != null) { StatsPanelImage = p; StatusText = Loc.T("Đã chọn ảnh panel thống kê"); }
        }
        catch (Exception ex) { StatusText = $"⚠️ {ex.Message}"; }
    }
    [RelayCommand]
    private async Task PickDataFileAsync()
    {
        try
        {
            var folder = await _picker.PickFolderAsync(App.MainWindow);
            if (folder == null) return;
            if (!AcceptProjectPath(folder, Loc.T("Đã chọn vị trí file datalauncher.json"))) return;
            DataFile = Path.Combine(folder, "datalauncher.json");
        }
        catch (Exception ex) { StatusText = $"⚠️ {ex.Message}"; }
    }
    [RelayCommand]
    private async Task PickD3dxIniPathAsync()
    {
        try
        {
            var p = await _picker.PickFileAsync(App.MainWindow, ".ini");
            if (AcceptProjectPath(p, "Đã chọn d3dx.ini")) D3dxIniPath = p!;
        }
        catch (Exception ex) { StatusText = $"⚠️ {ex.Message}"; }
    }
    [RelayCommand]
    private void SyncD3dxIniNow()
    {
        var probe = _state.Database.Settings.Clone();
        probe.GameExe = GameExe.Trim();
        probe.LoaderExe = LoaderExe.Trim();
        probe.D3dxIniPath = D3dxIniPath.Trim();
        var (_, message) = _d3dxIni.SyncTargetPath(probe);
        StatusText = message;
        RefreshResolvedIniPath();
    }
    [RelayCommand]
    private async Task SaveAsync()
    {
        var rejectScope = _family.ValidateProjectPath(LoaderExe.Trim())
                          ?? _family.ValidateProjectPath(ModsPath.Trim())
                          ?? _family.ValidateProjectPath(DataPath.Trim())
                          ?? _family.ValidateProjectPath(DataFile.Trim())
                          ?? _family.ValidateProjectPath(D3dxIniPath.Trim());
        if (rejectScope != null)
        {
            StatusText = Loc.T("❌ Chưa lưu cài đặt — ") + rejectScope;
            return;
        }
        var s = _state.Database.Settings;
        s.GameExe = GameExe.Trim();
        s.LoaderExe = LoaderExe.Trim();
        s.ModsPath = ModsPath.Trim();
        s.DataPath = DataPath.Trim();
        s.Background = Background.Trim();
        s.StatsPanelImage = StatsPanelImage.Trim();
        s.HeroImage = HeroImage.Trim();
        s.ShowHeroImage = ShowHeroImage;
        s.Theme = string.Equals(ThemeService.Current, ThemeService.Light) ? ThemeService.Light : ThemeService.Dark;
        s.BackgroundMode = IsBackgroundSlideshow ? "slideshow" : "static";
        s.BackgroundFolder = BackgroundFolder.Trim();
        s.BackgroundIntervalSeconds = BackgroundIntervalSeconds <= 0 ? 10 : (int)BackgroundIntervalSeconds;
        s.BackgroundRandomOrder = BackgroundRandomOrder;
        s.BackgroundOnlyWhenMinimized = BackgroundOnlyWhenMinimized;
        s.PauseVideoWhenHidden = PauseVideoWhenHidden;
        s.BackgroundTransition = EffectKeyFromIndex(BackgroundTransitionIndex);
        s.ShowWindowBackground = ShowWindowBackground;
        s.UiEffectsEnabled = UiEffectsEnabled;
        s.TextColorMode = TextColorModeFromIndex(TextColorModeIndex);
        s.HeroMode = IsHeroSlideshow ? "slideshow" : "static";
        s.HeroFolder = HeroFolder.Trim();
        s.HeroIntervalSeconds = HeroIntervalSeconds <= 0 ? 10 : (int)HeroIntervalSeconds;
        s.HeroRandomOrder = HeroRandomOrder;
        s.HeroTransition = EffectKeyFromIndex(HeroTransitionIndex);
        s.MinimizeToTray = MinimizeToTray;
        s.LaunchDelay = LaunchDelay <= 0 ? 1500 : LaunchDelay;
        s.D3dxIniPath = D3dxIniPath.Trim();
        s.AutoSyncD3dxIni = AutoSyncD3dxIni;
        s.OtherTabsOverlayOpacity = Math.Clamp(OverlayOpacityPercent, 0, 90) / 100.0;
        s.GlassOpacityPercent = Math.Clamp(GlassOpacityPercent, 0, 200);
        s.AutoThemeFromBackground = AutoThemeFromBackground;
        s.PageCacheSize = PageCacheSizeFromIndex(PageCacheSizeIndex);
        s.PreloadAllPages = PreloadAllPages;
        s.RunAtWindowsStartup = RunAtWindowsStartup;
        s.CloseToTray = CloseToTray;
        s.AlwaysOnTopWhileGameRunning = AlwaysOnTopWhileGameRunning;
        s.BorderlessWhileGameRunning = BorderlessWhileGameRunning;
        s.WindowSizeMode = SizeModeKeyFromIndex(WindowSizeModeIndex);
        s.WindowRatio = RatioKeyFromIndex(WindowRatioIndex);
        s.PinnedWindowWidth = _pinnedWindowWidth;
        s.PinnedWindowHeight = _pinnedWindowHeight;
        s.HotkeyEnabled = HotkeyEnabled && _hotkeyVirtualKey != 0;
        s.HotkeyModifiers = _hotkeyModifiers;
        s.HotkeyVirtualKey = _hotkeyVirtualKey;
        s.InGameHotkeyEnabled = InGameHotkeyEnabled && _inGameHotkeyVirtualKey != 0;
        s.InGameHotkeyModifiers = _inGameHotkeyModifiers;
        s.InGameHotkeyVirtualKey = _inGameHotkeyVirtualKey;
        var fbState = s.FolderBackup ?? (s.FolderBackup = new HoYoLauncherModsWinUI.Models.FolderBackupSettings());
        fbState.FolderPath = FolderBackupPath.Trim();
        fbState.Enabled = FolderAutoBackup;
        StartupService.SetEnabled(RunAtWindowsStartup);
        (App.MainWindow as MainWindow)?.ApplyHotkeySettings();
        (App.MainWindow as MainWindow)?.ApplyWindowSizeLock();
        (App.MainWindow as MainWindow)?.ApplyVideoPauseState();
        var newDataFile = DataFile.Trim();
        var pathChanged = !string.IsNullOrWhiteSpace(newDataFile)
                           && !string.Equals(newDataFile, _state.Bootstrap.DataFile, StringComparison.OrdinalIgnoreCase);
        _state.Bootstrap.Opacity = Math.Clamp(OpacityPercent, 20, 100) / 100.0;
        if (pathChanged)
        {
            _state.SaveDatabase();
            await _state.SwitchDataFile(newDataFile);
            LoadFromState();
            StatusText = Loc.Tf("✅ Đã lưu cài đặt vào profile cũ và chuyển sang profile mới: {0}. ", Path.GetFileName(newDataFile)) +
                         "Các ô bên trên đã được nạp lại theo profile mới.";
            return;
        }
        _state.SaveBootstrap();
        _state.SaveDatabase();
        IsDirty = false;
        var syncSuffix = "";
        var activeSettings = _state.Database.Settings;
        if (AutoSyncD3dxIni && !string.IsNullOrWhiteSpace(activeSettings.GameExe))
        {
            var (_, message) = _d3dxIni.SyncTargetPath(activeSettings);
            syncSuffix = " • " + message;
        }
        StatusText = Loc.T("✅ Đã lưu cài đặt") + syncSuffix;
        RefreshResolvedIniPath();
        _state.NotifyChanged();
    }
}
