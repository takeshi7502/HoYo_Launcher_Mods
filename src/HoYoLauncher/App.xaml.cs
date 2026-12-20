using System;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using HoYoLauncherModsWinUI.Services;
using HoYoLauncherModsWinUI.Services.Plugins;
namespace HoYoLauncherModsWinUI;
public partial class App : Application
{
    public static IServiceProvider Services { get; private set; } = null!;
    public static Window MainWindow { get; private set; } = null!;
    private Window? _window;
    private static void LogCrash(string source, Exception ex)
    {
        DiagnosticsLog.Append(source, ex);
    }

    public App()
    {
        InitializeComponent();
        // NOTE: do not touch Application.Resources here. The XAML runtime is not
        // ready inside the App constructor and the access throws COMException
        // 0x8000FFFF. The translation table is published in OnLaunched, before
        // the first Window is constructed (see LocalizationResources.Apply).
        Services = ConfigureServices();
        this.UnhandledException += (_, e) =>
        {
            LogCrash("Application.UnhandledException", e.Exception);
            e.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex) LogCrash("AppDomain.UnhandledException", ex);
        };
        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            LogCrash("TaskScheduler.UnobservedTaskException", e.Exception);
            e.SetObserved();
        };
    }
    private static IServiceProvider ConfigureServices()
    {
        var sc = new ServiceCollection();
        sc.AddSingleton<BootstrapService>();
        sc.AddSingleton<DatabaseService>();
        sc.AddSingleton<ThumbnailService>();
        sc.AddSingleton<FolderScanService>();
        sc.AddSingleton<JunctionService>();
        sc.AddSingleton<ModFileService>();
        sc.AddSingleton<AppStateService>();
        sc.AddSingleton<PickerService>();
        sc.AddSingleton<LaunchService>();
        sc.AddSingleton<ToastService>();
        sc.AddSingleton<StarLuxeService>();
        sc.AddSingleton<ShellUtilityService>();
        sc.AddSingleton<D3dxIniService>();
        sc.AddSingleton<ModFolderService>();
        sc.AddSingleton<PathValidationService>();
        sc.AddSingleton<GamePathScanService>();
        sc.AddSingleton<SetupScanService>();
        sc.AddSingleton<FamilyPathService>();
        sc.AddSingleton<ShellIntegrationService>();
        sc.AddSingleton<GameRunningWatcherService>();
        sc.AddSingleton<GameWindowStyleService>();
        sc.AddSingleton<OrFixUpdateService>();
        sc.AddSingleton<ModFixerToolService>();
        sc.AddSingleton<FixModsScanService>();
        sc.AddSingleton<GimiDeepFixService>();
        sc.AddSingleton<ModDiagnosticService>();
        sc.AddSingleton<FixHistoryService>();
        sc.AddSingleton<ModIndividualFixService>();
        sc.AddSingleton<ModShareService>();
        sc.AddSingleton<ModKeyService>();
        sc.AddSingleton<ArchiveExtractService>();
        // Live2D đã chuyển sang plugin riêng (live2d-overlay). Giữ lại đăng ký
        // ở đây sẽ tạo tab trùng và tự bật overlay hai lần lúc boot.
        sc.AddSingleton<HoYoLabCheckInService>();
        sc.AddSingleton<HoYoLabNoteService>();
        sc.AddSingleton<HoYoLabProfileService>();
        sc.AddSingleton<PaimonItemsService>();
        sc.AddSingleton<HoYoLabInventoryService>();
        sc.AddSingleton<HoYoLabBagService>();
        sc.AddSingleton<RedeemCodeService>();
        sc.AddSingleton<FolderBackupService>();
        sc.AddSingleton<EffectsDataService>();
        sc.AddSingleton<LauncherUpdateService>();
        sc.AddSingleton<ImportantNoticeService>();
        sc.AddSingleton<UpdaterUpdateService>();
        sc.AddSingleton<StartupScanService>();
        sc.AddSingleton<PluginService>();
        sc.AddSingleton<GlobalKeyboardHookService>();
        sc.AddSingleton<MacroInputSenderService>();
        sc.AddSingleton<MacroRecorderService>();
        sc.AddSingleton<MacroPlaybackService>();
        sc.AddSingleton<MacroProPlaybackService>();
        sc.AddSingleton<MacroEngineService>();
        sc.AddSingleton<RawMouseInputService>();
        sc.AddSingleton<MacroProRecorderService>();
        sc.AddSingleton<MacroProEngineService>();
        sc.AddSingleton<MacroPanicService>();
        // Auto Skip Cốt Truyện đã chuyển sang plugin độc lập (auto-skip-story-v2).
        sc.AddSingleton<InGameLauncherHotkeyService>();
        sc.AddSingleton<WindowsToastService>();
        sc.AddSingleton<VideoMediaService>();
        return sc.BuildServiceProvider();
    }

    /// <summary>
    /// Switches the UI language: republishes the translation dictionary, persists the
    /// choice and lets the shell re-parse itself (MainWindow listens to Loc.LanguageChanged).
    /// </summary>
    public static void ApplyLanguage(string? code)
    {
        var language = Loc.Parse(code);
        // Publish the new strings first so the reload below parses against them.
        LocalizationResources.Apply(language);
        Loc.SetLanguage(language);
        try
        {
            var state = Services.GetService<AppStateService>();
            if (state is not null)
            {
                state.Database.Settings.Language = Loc.CodeOf(language);
                state.SaveDatabase();
            }
        }
        catch (Exception ex)
        {
            LogCrash("App.ApplyLanguage", ex);
        }
    }

    /// <summary>
    /// Giao diện được dựng lại hoàn toàn (schema 2). Bỏ toàn bộ thiết lập bố cục của
    /// giao diện cũ — thẻ kéo-thả, vị trí/kích thước thẻ, thanh trạng thái — và đưa
    /// theme về mặc định sáng của bản thiết kế mới. Chỉ chạy đúng một lần.
    /// </summary>
    private static void MigrateUiSchema(AppStateService state)
    {
        const int CurrentUiSchema = 2;
        try
        {
            var s = state.Database.Settings;
            if (s.UiSchema >= CurrentUiSchema) return;
            s.UiLayout.Clear();
            s.UiLayoutDefault.Clear();
            s.UiLayoutRefLeftCol = 0;
            s.UiLayoutRefRightCol = 0;
            s.LaunchStatusBarCollapsed = false;
            s.Theme = ThemeService.Light;
            s.UiSchema = CurrentUiSchema;
            state.SaveDatabase();
            DiagnosticsLog.Append("App.MigrateUiSchema", $"Đã chuyển giao diện sang schema {CurrentUiSchema}.");
        }
        catch (Exception ex)
        {
            LogCrash("App.MigrateUiSchema", ex);
        }
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            var state = Services.GetRequiredService<AppStateService>();
            await state.InitializeAsync();
            MigrateUiSchema(state);
            // Chế độ máy yếu: tắt toàn bộ hiệu ứng (co giãn, làm mờ kính, chuyển
            // ảnh, video nền) — phải bật/tắt TRƯỚC khi dựng cửa sổ để không bị
            // hiệu ứng nào chạy một lần rồi mới tắt.
            EffectsService.Apply(state.Database.Settings.UiEffectsEnabled);
            // Pick up the saved language before any window/page is parsed, so the
            // UI comes up in the right language without a flash of Vietnamese.
            Loc.Initialize(state.Database.Settings.Language);
            LocalizationResources.Apply(Loc.Current);
            StartupService.EnsureAdminCompatible(state.Database.Settings.RunAtWindowsStartup);
            await Services.GetRequiredService<PluginService>().LoadAllEnabledAsync();
            Services.GetRequiredService<WindowsToastService>().Initialize();
            Services.GetRequiredService<FolderBackupService>().Start();
            _window = new MainWindow();
            MainWindow = _window;

            // ẨN NGAY sau khi tạo cửa sổ. Trước đây bước này nằm sau Live2D/resize/center
            // nên WinUI kịp vẽ một khung trắng 1290x702 trong lúc Windows vừa logon.
            var startMinimizedToTray = Environment.GetCommandLineArgs()
                .Any(a => string.Equals(a, StartupService.TrayArg, StringComparison.OrdinalIgnoreCase));
            var mainWindow = (MainWindow)_window;
            mainWindow.StartedHiddenToTray = startMinimizedToTray;
            if (startMinimizedToTray)
                mainWindow.PrepareTrayStartup();
            DiagnosticsLog.Append("App.StartupWindow",
                $"Đã tạo cửa sổ; tray={startMinimizedToTray}; visible={_window.AppWindow?.IsVisible}");

            var shell = Services.GetRequiredService<ShellIntegrationService>();
            shell.Initialize();
            ((MainWindow)_window).AttachShellIntegration(shell);
            // Live2D tự bật giờ do plugin live2d-overlay đảm nhiệm trong OnLoad.
            // Ở chế độ thường (không --tray) mới dựng kích thước/đặt giữa màn hình
            // và kích hoạt cửa sổ. Với --tray, cửa sổ đã bị đẩy ra ngoài màn hình
            // và ẩn từ trước — gọi Resize/Center ở đây có thể kéo nó trở lại và
            // tạo ra khung trắng lúc Windows vừa logon. Sẽ làm lại khi ShowFromTray().
            if (!startMinimizedToTray)
            {
                // Cấu hình mặc định đã lưu (xem LaunchPage.CaptureLayoutAsDefault): nếu chế độ
                // cửa sổ là "tự do" thì khôi phục đúng kích thước đã chụp, còn chế độ tỉ lệ /
                // ghim đã do ApplyWindowSizeLock xử lý. Chưa có mặc định (lần chạy đầu) → bỏ qua.
                if (!mainWindow.ApplyWindowSizeLock())
                    mainWindow.ResizeToDefault(
                        state.Database.Settings.UiDefaultWindowWidth,
                        state.Database.Settings.UiDefaultWindowHeight);
                mainWindow.CenterWindowAtStartup();
                _window.Activate();
            }
            Services.GetRequiredService<StartupScanService>().Start(showUi: !startMinimizedToTray);
        }
        catch (Exception ex)
        {
            LogCrash("App.OnLaunched", ex);
            throw;
        }
    }
}
