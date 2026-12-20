using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using HoYoLauncherModsWinUI.Services;
namespace HoYoLauncherModsWinUI.Models;
public class LauncherSettings
{
    [JsonPropertyName("gameExe")]
    public string GameExe { get; set; } = "";
    [JsonPropertyName("loaderExe")]
    public string LoaderExe { get; set; } = "";
    [JsonPropertyName("modsPath")]
    public string ModsPath { get; set; } = "";
    [JsonPropertyName("dataPath")]
    public string DataPath { get; set; } = "";
    [JsonPropertyName("background")]
    public string Background { get; set; } = "";
    // ═══════════════════════════════════════════════════════════════════════════
    // MẶC ĐỊNH CHO NGƯỜI DÙNG MỚI — chốt theo cấu hình đã dùng thật của tác giả.
    // Ai tải launcher lần đầu (chưa có datalauncher.json) sẽ nhận đúng bộ này;
    // người dùng cũ đã có khoá trong JSON thì JSON thắng, không bị đổi.
    // KHÔNG đưa đường dẫn cá nhân vào đây (gameExe / modsPath / dataPath /
    // heroImage / albumFolder / backgroundFolder / socialLinks / tài khoản
    // HoYoLAB) — chúng được để trống và người dùng tự chọn trong màn hình Setup.
    // Riêng NỀN MẶC ĐỊNH không nằm trong property nào cả: background để trống,
    // MainWindow.ResolveBackgroundPath() tự rơi về VIDEO đóng sẵn trong Assets
    // (DefaultAssets.FallbackBackgroundOrNull). Cách này hoạt động trên mọi máy
    // mới mà không cần biết đường dẫn cài đặt của từng người.
    // ═══════════════════════════════════════════════════════════════════════════
    /// <summary>
    /// MẶC ĐỊNH "NỀN TRẮNG CHỮ ĐEN" cho bản phát hành: theme sáng
    /// (LgBgColor #E8ECF8) + chữ mực đen (#0B0D12, xem Styles/LiquidGlass.xaml).
    /// ThemeService.Apply() đọc khoá này ngay trong MainWindow constructor, nên
    /// người tải launcher lần đầu có giao diện sáng ngay từ khung hình đầu tiên.
    /// </summary>
    [JsonPropertyName("theme")]
    public string Theme { get; set; } = ThemeService.Light;

    /// <summary>
    /// Phiên bản schema giao diện. Bản 1 = giao diện cũ (thẻ kéo-thả, thanh trạng thái).
    /// Bản 2 = giao diện "liquid glass" dựng lại hoàn toàn — khi nâng cấp, mọi thiết lập
    /// bố cục của giao diện cũ bị xoá một lần (xem App.OnLaunched).
    /// </summary>
    [JsonPropertyName("uiSchema")]
    public int UiSchema { get; set; }
    [JsonPropertyName("language")]
    public string Language { get; set; } = "vi";
    [JsonPropertyName("heroImage")]
    public string HeroImage { get; set; } = "";
    /// <summary>Hiện ảnh riêng trong thẻ khởi chạy (mặc định bật).</summary>
    [JsonPropertyName("showHeroImage")]
    public bool ShowHeroImage { get; set; } = true;
    [JsonPropertyName("heroMode")]
    public string HeroMode { get; set; } = "static";
    [JsonPropertyName("heroFolder")]
    public string HeroFolder { get; set; } = "";
    [JsonPropertyName("heroIntervalSeconds")]
    public int HeroIntervalSeconds { get; set; } = 5;
    [JsonPropertyName("heroRandomOrder")]
    public bool HeroRandomOrder { get; set; } = true;
    [JsonPropertyName("heroTransition")]
    public string HeroTransition { get; set; } = ImageTransitionHelper.Fade;
    [JsonPropertyName("launchDelay")]
    public int LaunchDelay { get; set; } = 1000;
    [JsonPropertyName("minimizeToTray")]
    public bool MinimizeToTray { get; set; } = true;
    [JsonPropertyName("opacity")]
    public double Opacity { get; set; } = 1.0;
    [JsonPropertyName("firstRun")]
    public bool FirstRun { get; set; } = true;
    /// <summary>
    /// Hướng dẫn cho người mới đã được hiển thị tự động sau khi thiết lập lần
    /// đầu (xem <c>Views/TutorialGuideWindow.xaml</c>). Cờ này để hướng dẫn chỉ
    /// tự hiện MỘT lần; sau đó người dùng mở lại bất cứ lúc nào bằng mục
    /// «Hướng dẫn» trên thanh bên.
    /// </summary>
    [JsonPropertyName("tutorialGuideShown")]
    public bool TutorialGuideShown { get; set; } = false;
    [JsonPropertyName("statsPanelImage")]
    public string StatsPanelImage { get; set; } = "";
    [JsonPropertyName("d3dxIniPath")]
    public string D3dxIniPath { get; set; } = "";
    [JsonPropertyName("autoSyncD3dxIni")]
    public bool AutoSyncD3dxIni { get; set; } = true;
    // MẶC ĐỊNH ĐÓNG SẴN TRONG BẢN PHÁT HÀNH (xem Models/DefaultUiProfile.cs):
    // người tải launcher lần đầu chưa có datalauncher.json → new LauncherSettings()
    // tự có đúng tỉ lệ cửa sổ + tỉ lệ / vị trí thẻ. Người dùng cũ có khoá này trong
    // JSON thì System.Text.Json ghi đè lên initializer, nên dữ liệu cũ được giữ nguyên.
    [JsonPropertyName("uiLayout")]
    public Dictionary<string, UiBlockLayout> UiLayout { get; set; } = DefaultUiProfile.CreateLayout();
    /// <summary>
    /// Thanh trạng thái ở tab Khởi chạy đang thu gọn. Bật/tắt bằng chuột phải vào nút
    /// Cài đặt (xem <c>LaunchPage.ToggleStatusBar</c>) — nhớ qua các lần mở app.
    /// </summary>
    [JsonPropertyName("launchStatusBarCollapsed")]
    public bool LaunchStatusBarCollapsed { get; set; } = false;
    // ───── Cấu hình mặc định của tab Khởi chạy ─────
    // "Lấy setting tỉ lệ cửa sổ + tỉ lệ/vị trí thẻ làm mặc định": ảnh chụp cấu hình
    // hiện tại (cỡ thẻ, vị trí, thứ tự, hệ số thu phóng) cùng kích thước/chế độ tỉ lệ
    // cửa sổ. Mọi giá trị lưu trong UiLayout được hiểu trong hệ toạ độ của cửa sổ mốc
    // (UiLayoutRefLeftCol/RightCol); khi cửa sổ đổi cỡ chỉ NHÂN để VẼ, không ghi đè
    // setting gốc. Nhờ vậy cấu hình mặc định không bị trôi qua các lần phóng/thu.
    // Các giá trị khởi tạo cũng lấy từ DefaultUiProfile để "↺ Khôi phục định dạng gốc"
    // hoạt động đúng ngay cả trước khi EnsureLayoutDefaults kịp chụp lại lần đầu.
    [JsonPropertyName("uiLayoutDefault")]
    public Dictionary<string, UiBlockLayout> UiLayoutDefault { get; set; } = DefaultUiProfile.CreateLayout();
    // Vẫn để 0: lần đầu mở tab Khởi chạy, LaunchPage.EnsureLayoutDefaults chụp mốc
    // theo bề rộng cột THẬT của cửa sổ hiện tại → hệ số f đúng trên mọi màn hình.
    [JsonPropertyName("uiLayoutRefLeftCol")]
    public double UiLayoutRefLeftCol { get; set; } = 0;
    [JsonPropertyName("uiLayoutRefRightCol")]
    public double UiLayoutRefRightCol { get; set; } = 0;
    [JsonPropertyName("uiDefaultWindowWidth")]
    public int UiDefaultWindowWidth { get; set; } = DefaultUiProfile.DefaultWindowWidth;
    [JsonPropertyName("uiDefaultWindowHeight")]
    public int UiDefaultWindowHeight { get; set; } = DefaultUiProfile.DefaultWindowHeight;
    [JsonPropertyName("uiDefaultWindowSizeMode")]
    public string UiDefaultWindowSizeMode { get; set; } = DefaultUiProfile.WindowSizeMode;
    [JsonPropertyName("uiDefaultWindowRatio")]
    public string UiDefaultWindowRatio { get; set; } = DefaultUiProfile.WindowRatio;
    [JsonPropertyName("uiDefaultPinnedWindowWidth")]
    public int UiDefaultPinnedWindowWidth { get; set; } = DefaultUiProfile.PinnedWindowWidth;
    [JsonPropertyName("uiDefaultPinnedWindowHeight")]
    public int UiDefaultPinnedWindowHeight { get; set; } = DefaultUiProfile.PinnedWindowHeight;
    [JsonPropertyName("otherTabsOverlayOpacity")]
    public double OtherTabsOverlayOpacity { get; set; } = 0;
    /// <summary>
    /// Độ đục của lớp kính giao diện mới (Liquid Glass), tính theo %.
    /// 100 = mặc định, 0 = trong hoàn toàn, 200 = đục gấp đôi.
    /// </summary>
    [JsonPropertyName("glassOpacityPercent")]
    public double GlassOpacityPercent { get; set; } = 30;
    /// <summary>
    /// Tự đo độ sáng ảnh nền để chọn màu chữ (đen/trắng) và theme tương ứng.
    /// Tắt khi người dùng bấm nút đổi sáng/tối bằng tay.
    /// </summary>
    [JsonPropertyName("autoThemeFromBackground")]
    public bool AutoThemeFromBackground { get; set; } = true;
    [JsonPropertyName("runAtWindowsStartup")]
    public bool RunAtWindowsStartup { get; set; } = true;
    [JsonPropertyName("closeToTray")]
    public bool CloseToTray { get; set; } = true;
    [JsonPropertyName("alwaysOnTopWhileGameRunning")]
    public bool AlwaysOnTopWhileGameRunning { get; set; } = true;
    [JsonPropertyName("borderlessWhileGameRunning")]
    public bool BorderlessWhileGameRunning { get; set; } = true;
    // Chế độ / kích thước cửa sổ mặc định cho bản phát hành (cùng nguồn với
    // DefaultUiProfile). ApplyWindowSizeLock sẽ kẹp vào work area nếu màn hình nhỏ hơn.
    [JsonPropertyName("windowSizeMode")]
    public string WindowSizeMode { get; set; } = DefaultUiProfile.WindowSizeMode;
    [JsonPropertyName("windowRatio")]
    public string WindowRatio { get; set; } = DefaultUiProfile.WindowRatio;
    [JsonPropertyName("pinnedWindowWidth")]
    public int PinnedWindowWidth { get; set; } = DefaultUiProfile.PinnedWindowWidth;
    [JsonPropertyName("pinnedWindowHeight")]
    public int PinnedWindowHeight { get; set; } = DefaultUiProfile.PinnedWindowHeight;
    [JsonPropertyName("hotkeyEnabled")]
    public bool HotkeyEnabled { get; set; } = true;
    [JsonPropertyName("hotkeyModifiers")]
    public int HotkeyModifiers { get; set; } = 6;
    [JsonPropertyName("hotkeyVirtualKey")]
    public int HotkeyVirtualKey { get; set; } = 88;
    [JsonPropertyName("inGameHotkeyEnabled")]
    public bool InGameHotkeyEnabled { get; set; } = false;
    [JsonPropertyName("inGameHotkeyModifiers")]
    public int InGameHotkeyModifiers { get; set; } = 0;
    [JsonPropertyName("inGameHotkeyVirtualKey")]
    public int InGameHotkeyVirtualKey { get; set; } = 0;
    // Auto Skip toggle hotkey — mặc định Ctrl + Alt + S (MOD_CONTROL=2 | MOD_ALT=1, VK_S=0x53).
    // Chỉ lưu phím, KHÔNG lưu trạng thái bật/tắt của tính năng Auto Skip.
    [JsonPropertyName("autoSkipHotkeyEnabled")]
    public bool AutoSkipHotkeyEnabled { get; set; } = true;
    [JsonPropertyName("autoSkipHotkeyModifiers")]
    public int AutoSkipHotkeyModifiers { get; set; } = 3;
    [JsonPropertyName("autoSkipHotkeyVirtualKey")]
    public int AutoSkipHotkeyVirtualKey { get; set; } = 0x53;
    [JsonPropertyName("albumFolder")]
    public string AlbumFolder { get; set; } = "";
    [JsonPropertyName("albumIntervalSeconds")]
    public int AlbumIntervalSeconds { get; set; } = 3;
    [JsonPropertyName("albumRandomOrder")]
    public bool AlbumRandomOrder { get; set; } = true;
    [JsonPropertyName("backgroundMode")]
    public string BackgroundMode { get; set; } = "static";
    [JsonPropertyName("backgroundFolder")]
    public string BackgroundFolder { get; set; } = "";
    [JsonPropertyName("backgroundIntervalSeconds")]
    public int BackgroundIntervalSeconds { get; set; } = 10;
    [JsonPropertyName("backgroundRandomOrder")]
    public bool BackgroundRandomOrder { get; set; } = true;
    [JsonPropertyName("backgroundOnlyWhenMinimized")]
    public bool BackgroundOnlyWhenMinimized { get; set; } = false;
    /// <summary>
    /// Tạm dừng video nền launcher khi launcher thu nhỏ xuống khay hệ thống
    /// hoặc chạy ngầm. Bật để không tốn CPU/không phát nhạc lúc không ai xem.
    /// </summary>
    [JsonPropertyName("pauseVideoWhenHidden")]
    public bool PauseVideoWhenHidden { get; set; } = true;
    [JsonPropertyName("backgroundTransition")]
    public string BackgroundTransition { get; set; } = ImageTransitionHelper.Fade;
    /// <summary>
    /// Hiện ảnh nền của cửa sổ launcher. Tắt = bỏ luôn ảnh nền LẪN lớp màu nền đục,
    /// đồng thời bật chế độ trong suốt ở mức cửa sổ (DWM) để nhìn xuyên thấy desktop
    /// phía sau. Các thẻ kính / chữ / nút vẫn hiển thị bình thường.
    /// </summary>
    [JsonPropertyName("showWindowBackground")]
    public bool ShowWindowBackground { get; set; } = true;
    /// <summary>
    /// Màu chữ của launcher: "light" = luôn chữ sáng, "dark" = luôn chữ đậm,
    /// "theme" = theo bảng màu của theme. Chế độ "auto" (tự đo theo nền) ĐÃ BỎ
    /// vì phải chụp màn hình liên tục làm giật cửa sổ; ThemeService gom mọi giá
    /// trị lạ về "theme".
    ///
    /// Mặc định bản phát hành là "dark" để ghép với Theme = "light" thành
    /// "nền trắng chữ đen" và GIỮ CHỮ ĐEN cố định dù nền là video (video không
    /// đi qua luồng tự dò sáng/tối của ảnh). Người dùng cũ có khoá này trong
    /// datalauncher.json thì JSON thắng, không bị ghi đè.
    /// </summary>
    [JsonPropertyName("textColorMode")]
    public string TextColorMode { get; set; } = ThemeService.TextColorDark;
    [JsonPropertyName("albumMode")]
    public string AlbumMode { get; set; } = "slideshow";
    [JsonPropertyName("albumImage")]
    public string AlbumImage { get; set; } = "";
    [JsonPropertyName("albumTransition")]
    public string AlbumTransition { get; set; } = ImageTransitionHelper.PushVertical;
    [JsonPropertyName("entitySortModes")]
    public Dictionary<string, string> EntitySortModes { get; set; } = new() { ["characters"] = "ModCount" };
    [JsonPropertyName("socialLinks")]
    public Dictionary<string, string> SocialLinks { get; set; } = new();
    [JsonPropertyName("orFixAutoCheckEnabled")]
    public bool OrFixAutoCheckEnabled { get; set; } = true;
    [JsonPropertyName("orFixLastCheckUtc")]
    public long OrFixLastCheckUtc { get; set; } = 0;
    [JsonPropertyName("orFixHash")]
    public string OrFixHash { get; set; } = "";
    [JsonPropertyName("orFixApiHash")]
    public string OrFixApiHash { get; set; } = "";
    [JsonPropertyName("fixMirrorToCommandLists")]
    public bool FixMirrorToCommandLists { get; set; } = true;
    [JsonPropertyName("fixKeepRunsInPlace")]
    public bool FixKeepRunsInPlace { get; set; } = true;
    [JsonPropertyName("fixRenamePsT69")]
    public bool FixRenamePsT69 { get; set; }
    [JsonPropertyName("fixRenamePsT69Slot")]
    public string FixRenamePsT69Slot { get; set; } = "ps-t70";
    [JsonPropertyName("fixApplyFaceFix")]
    public bool FixApplyFaceFix { get; set; }
    [JsonPropertyName("fixAddTexFxRun")]
    public bool FixAddTexFxRun { get; set; } = true;
    [JsonPropertyName("hoYoLabCheckIn")]
    public HoYoLabCheckInSettings? HoYoLabCheckIn { get; set; }
    [JsonPropertyName("folderBackup")]
    public FolderBackupSettings? FolderBackup { get; set; }
    [JsonPropertyName("launcherUpdateSnoozeUntilUtc")]
    public long LauncherUpdateSnoozeUntilUtc { get; set; } = 0;
    [JsonPropertyName("importantNoticeDismissedHash")]
    public string ImportantNoticeDismissedHash { get; set; } = "";
    [JsonPropertyName("starLuxeAutoInject")]
    public bool StarLuxeAutoInject { get; set; } = false;
    [JsonPropertyName("starLuxeApplyPreset")]
    public bool StarLuxeApplyPreset { get; set; } = false;
    [JsonPropertyName("starLuxeOriginalPresetPath")]
    public string StarLuxeOriginalPresetPath { get; set; } = "";
    /// <summary>
    /// Bật/tắt TOÀN BỘ hiệu ứng của launcher (co giãn khi rê chuột, làm mờ kính,
    /// hiệu ứng chuyển ảnh, video nền). Tắt đi thì launcher chỉ còn giao diện tĩnh —
    /// dành cho máy yếu, hoặc khi muốn launcher đừng giành CPU với game.
    /// </summary>
    [JsonPropertyName("uiEffectsEnabled")]
    public bool UiEffectsEnabled { get; set; } = true;
    /// <summary>
    /// Số tab được giữ trong RAM. Mỗi tab chỉ được dựng (parse XAML + tạo cây
    /// giao diện) đúng MỘT lần rồi giữ lại — chuyển tab không dựng lại nữa.
    /// Số này giới hạn số tab được giữ: vượt quá thì tab cũ nhất bị thả khỏi RAM.
    /// </summary>
    [JsonPropertyName("pageCacheSize")]
    public int PageCacheSize { get; set; } = 6;
    /// <summary>
    /// Chế độ tối ưu (dành cho máy khoẻ): dựng sẵn cây giao diện của TẤT CẢ các
    /// tab ngay khi mở launcher, thay vì chỉ dựng khi bấm vào tab. Chuyển tab tức
    /// thì (không phải dựng lại XAML) nhưng launcher chiếm nhiều RAM hơn.
    /// </summary>
    [JsonPropertyName("preloadAllPages")]
    public bool PreloadAllPages { get; set; } = false;
    // ───── Auto Skip Cốt Truyện (tab Macro) ─────
    // Chỉ lưu THÔNG SỐ, không lưu trạng thái bật/tắt: tính năng này phát ra
    // cú bấm chuột thật, nên không được tự khởi động khi mở lại launcher.
    /// <summary>Khoảng cách giữa hai lần bấm hội thoại (ms). Mặc định 500.</summary>
    [JsonPropertyName("autoSkipStoryIntervalMs")]
    public int AutoSkipStoryIntervalMs { get; set; } = 500;
    /// <summary>Sai số ngẫu nhiên nhỏ nhất tính theo ms. Mặc định 10.</summary>
    [JsonPropertyName("autoSkipStoryJitterMinMs")]
    public int AutoSkipStoryJitterMinMs { get; set; } = 10;
    /// <summary>Sai số ngẫu nhiên lớn nhất tính theo ms. Mặc định 30.</summary>
    [JsonPropertyName("autoSkipStoryJitterMaxMs")]
    public int AutoSkipStoryJitterMaxMs { get; set; } = 30;

    // ───── Auto Loot Items (mở rộng của Auto Skip) ─────
    // Không lưu trạng thái bật/tắt của Auto Skip, nhưng CHO PHÉP lưu tuỳ chọn Auto Loot
    // và phím nhặt: đây là cấu hình game của người chơi, không phải hành động tự chạy.
    /// <summary>Bật nhặt vật phẩm trong cùng vòng lặp Auto Skip. Mặc định bật.</summary>
    [JsonPropertyName("autoLootEnabled")]
    public bool AutoLootEnabled { get; set; } = true;
    /// <summary>Phím nhặt đồ trong game do người chơi setup. Mặc định F (VK_F = 0x46).</summary>
    [JsonPropertyName("autoLootPickupVirtualKey")]
    public int AutoLootPickupVirtualKey { get; set; } = 0x46;
    /// <summary>Nhịp giữa hai lần đọc danh sách tương tác (ms). Mặc định 220.</summary>
    [JsonPropertyName("autoLootIntervalMs")]
    public int AutoLootIntervalMs { get; set; } = 220;

    // ───── AI Live 2D Bot (tab riêng) ─────
    // Lưu cấu hình hiển thị + ý định bật/tắt (Live2DBotSettings.AutoStartOnLaunch).
    // App khởi động lại overlay lúc mở launcher nếu tuỳ chọn đó đang bật.
    [JsonPropertyName("live2dBot")]
    public Live2DBotSettings Live2DBot { get; set; } = new();

    public LauncherSettings Clone()
    {
        var clone = new LauncherSettings
        {
            GameExe = GameExe,
            LoaderExe = LoaderExe,
            ModsPath = ModsPath,
            DataPath = DataPath,
            Background = Background,
            Theme = Theme,
            Language = Language,
            HeroImage = HeroImage,
            ShowHeroImage = ShowHeroImage,
            HeroMode = HeroMode,
            HeroFolder = HeroFolder,
            HeroIntervalSeconds = HeroIntervalSeconds,
            HeroRandomOrder = HeroRandomOrder,
            HeroTransition = HeroTransition,
            LaunchDelay = LaunchDelay,
            MinimizeToTray = MinimizeToTray,
            Opacity = Opacity,
            FirstRun = FirstRun,
            TutorialGuideShown = TutorialGuideShown,
            StatsPanelImage = StatsPanelImage,
            D3dxIniPath = D3dxIniPath,
            AutoSyncD3dxIni = AutoSyncD3dxIni,
            OtherTabsOverlayOpacity = OtherTabsOverlayOpacity,
            GlassOpacityPercent = GlassOpacityPercent,
            AutoThemeFromBackground = AutoThemeFromBackground,
            RunAtWindowsStartup = RunAtWindowsStartup,
            CloseToTray = CloseToTray,
            AlwaysOnTopWhileGameRunning = AlwaysOnTopWhileGameRunning,
            BorderlessWhileGameRunning = BorderlessWhileGameRunning,
            WindowSizeMode = WindowSizeMode,
            WindowRatio = WindowRatio,
            PinnedWindowWidth = PinnedWindowWidth,
            PinnedWindowHeight = PinnedWindowHeight,
            HotkeyEnabled = HotkeyEnabled,
            HotkeyModifiers = HotkeyModifiers,
            HotkeyVirtualKey = HotkeyVirtualKey,
            InGameHotkeyEnabled = InGameHotkeyEnabled,
            InGameHotkeyModifiers = InGameHotkeyModifiers,
            InGameHotkeyVirtualKey = InGameHotkeyVirtualKey,
            AutoSkipHotkeyEnabled = AutoSkipHotkeyEnabled,
            AutoSkipHotkeyModifiers = AutoSkipHotkeyModifiers,
            AutoSkipHotkeyVirtualKey = AutoSkipHotkeyVirtualKey,
            AlbumFolder = AlbumFolder,
            AlbumIntervalSeconds = AlbumIntervalSeconds,
            AlbumRandomOrder = AlbumRandomOrder,
            BackgroundMode = BackgroundMode,
            BackgroundFolder = BackgroundFolder,
            BackgroundIntervalSeconds = BackgroundIntervalSeconds,
            BackgroundRandomOrder = BackgroundRandomOrder,
            BackgroundOnlyWhenMinimized = BackgroundOnlyWhenMinimized,
            PauseVideoWhenHidden = PauseVideoWhenHidden,
            BackgroundTransition = BackgroundTransition,
            ShowWindowBackground = ShowWindowBackground,
            TextColorMode = TextColorMode,
            AlbumMode = AlbumMode,
            AlbumImage = AlbumImage,
            AlbumTransition = AlbumTransition,
            OrFixAutoCheckEnabled = OrFixAutoCheckEnabled,
            LaunchStatusBarCollapsed = LaunchStatusBarCollapsed,
            UiLayout = UiLayout.ToDictionary(kv => kv.Key, kv => kv.Value?.Clone()!),
            UiLayoutDefault = UiLayoutDefault.ToDictionary(kv => kv.Key, kv => kv.Value?.Clone()!),
            UiLayoutRefLeftCol = UiLayoutRefLeftCol,
            UiLayoutRefRightCol = UiLayoutRefRightCol,
            UiDefaultWindowWidth = UiDefaultWindowWidth,
            UiDefaultWindowHeight = UiDefaultWindowHeight,
            UiDefaultWindowSizeMode = UiDefaultWindowSizeMode,
            UiDefaultWindowRatio = UiDefaultWindowRatio,
            UiDefaultPinnedWindowWidth = UiDefaultPinnedWindowWidth,
            UiDefaultPinnedWindowHeight = UiDefaultPinnedWindowHeight,
            OrFixLastCheckUtc = OrFixLastCheckUtc,
            OrFixHash = OrFixHash,
            OrFixApiHash = OrFixApiHash,
            FixMirrorToCommandLists = FixMirrorToCommandLists,
            FixKeepRunsInPlace = FixKeepRunsInPlace,
            FixRenamePsT69 = FixRenamePsT69,
            FixRenamePsT69Slot = FixRenamePsT69Slot,
            FixApplyFaceFix = FixApplyFaceFix,
            FixAddTexFxRun = FixAddTexFxRun,
            LauncherUpdateSnoozeUntilUtc = LauncherUpdateSnoozeUntilUtc,
            ImportantNoticeDismissedHash = ImportantNoticeDismissedHash,
            StarLuxeAutoInject = StarLuxeAutoInject,
            StarLuxeApplyPreset = StarLuxeApplyPreset,
            StarLuxeOriginalPresetPath = StarLuxeOriginalPresetPath,
            UiEffectsEnabled = UiEffectsEnabled,
            PageCacheSize = PageCacheSize,
            PreloadAllPages = PreloadAllPages,
            AutoSkipStoryIntervalMs = AutoSkipStoryIntervalMs,
            AutoSkipStoryJitterMinMs = AutoSkipStoryJitterMinMs,
            AutoSkipStoryJitterMaxMs = AutoSkipStoryJitterMaxMs,
            AutoLootEnabled = AutoLootEnabled,
            AutoLootPickupVirtualKey = AutoLootPickupVirtualKey,
            AutoLootIntervalMs = AutoLootIntervalMs,
            Live2DBot = Live2DBot.Clone(),
            HoYoLabCheckIn = HoYoLabCheckIn is null ? null : HoYoLabCheckIn.Clone(),
            FolderBackup = FolderBackup is null ? null : FolderBackup.Clone()
        };
        foreach (var kv in UiLayout) clone.UiLayout[kv.Key] = kv.Value.Clone();
        foreach (var kv in EntitySortModes) clone.EntitySortModes[kv.Key] = kv.Value;
        foreach (var kv in SocialLinks) clone.SocialLinks[kv.Key] = kv.Value;
        return clone;
    }
}
