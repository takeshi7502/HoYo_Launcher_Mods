using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using HoYoLauncherModsWinUI.Services;
namespace HoYoLauncherModsWinUI.ViewModels;
public partial class SetupViewModel : ObservableObject
{
    private readonly AppStateService _state;
    private readonly PickerService _picker;
    private readonly SetupScanService _setupScan;
    private readonly FamilyPathService _family;
    private readonly EffectsDataService _effectsData;
    [ObservableProperty] private string gameExe = "";
    [ObservableProperty] private string migotoFolder = "";
    [ObservableProperty] private string loaderExe = "";
    [ObservableProperty] private string modsPath = "";
    [ObservableProperty] private string dataPath = "";
    [ObservableProperty] private bool isScanning;
    [ObservableProperty] private string scanStatusText = "";
    [ObservableProperty] private string statusText = "";
    [ObservableProperty] private string familyScopeText = "";
    [ObservableProperty] private bool isDownloadingEffects;
    [ObservableProperty] private string effectsStatusText = "";
    [ObservableProperty] private bool effectsInstalled;
    public bool CanScan => !IsScanning;
    public bool CanEnterLauncher =>
        File.Exists(GameExe.Trim())
        && File.Exists(LoaderExe.Trim())
        && Directory.Exists(DataPath.Trim())
        && EffectsInstalled
        && _family.IsProjectPathAllowed(MigotoFolder)
        && _family.IsProjectPathAllowed(DataPath);
    public bool ShowEnterHint => !CanEnterLauncher;
    public bool ShowEffectsMissingHint => !EffectsInstalled;
    public bool CanDownloadEffects => !IsDownloadingEffects && !string.IsNullOrWhiteSpace(DataPath);
    public bool HasLoaderExe => !string.IsNullOrWhiteSpace(LoaderExe);
    public string EffectsSummaryText => EffectsInstalled
        ? Loc.Tf("✅ Đã có dữ liệu hiệu ứng ({0} thư mục trong {1}).", EffectsDataService.CountTopLevelEntries(DataPath), EffectsDataService.FolderName)
        : "⛔ Chưa có dữ liệu hiệu ứng — bắt buộc tải một lần để tab Hiệu Ứng có nội dung.";
    public string DataFilePreview =>
        string.IsNullOrWhiteSpace(DataPath) ? "(chưa chọn thư mục Data Mods)" : Path.Combine(DataPath.Trim(), "datalauncher.json");
    partial void OnIsScanningChanged(bool value) => OnPropertyChanged(nameof(CanScan));
    partial void OnIsDownloadingEffectsChanged(bool value) => OnPropertyChanged(nameof(CanDownloadEffects));
    partial void OnEffectsInstalledChanged(bool value)
    {
        OnPropertyChanged(nameof(EffectsSummaryText));
        OnPropertyChanged(nameof(ShowEffectsMissingHint));
        OnPropertyChanged(nameof(CanEnterLauncher));
        OnPropertyChanged(nameof(ShowEnterHint));
    }
    partial void OnGameExeChanged(string value)
    {
        OnPropertyChanged(nameof(CanEnterLauncher));
        OnPropertyChanged(nameof(ShowEnterHint));
    }
    partial void OnMigotoFolderChanged(string value)
    {
        OnPropertyChanged(nameof(CanEnterLauncher));
        OnPropertyChanged(nameof(ShowEnterHint));
    }
    partial void OnLoaderExeChanged(string value)
    {
        OnPropertyChanged(nameof(CanEnterLauncher));
        OnPropertyChanged(nameof(ShowEnterHint));
        OnPropertyChanged(nameof(HasLoaderExe));
    }
    partial void OnDataPathChanged(string value)
    {
        OnPropertyChanged(nameof(DataFilePreview));
        OnPropertyChanged(nameof(CanEnterLauncher));
        OnPropertyChanged(nameof(ShowEnterHint));
        OnPropertyChanged(nameof(CanDownloadEffects));
        RefreshEffectsState();
    }
    public SetupViewModel(AppStateService state, PickerService picker, SetupScanService setupScan,
        FamilyPathService family, EffectsDataService effectsData)
    {
        _state = state;
        _picker = picker;
        _setupScan = setupScan;
        _family = family;
        _effectsData = effectsData;
        DataPath = state.ScannedDataModsPath ?? "";
        FamilyScopeText = family.DescribeScope();
        if (state.ScannedFamilyFolder == null)
            StatusText = "⚠️ " + family.DescribeScope();
        RefreshEffectsState();
    }
    private void RefreshEffectsState()
    {
        EffectsInstalled = EffectsDataService.HasData(DataPath);
        OnPropertyChanged(nameof(EffectsSummaryText));
        OnPropertyChanged(nameof(ShowEffectsMissingHint));
        OnPropertyChanged(nameof(CanEnterLauncher));
        OnPropertyChanged(nameof(ShowEnterHint));
        OnPropertyChanged(nameof(CanDownloadEffects));
    }
    [RelayCommand]
    private async Task DownloadEffectsAsync()
    {
        if (IsDownloadingEffects) return;
        if (string.IsNullOrWhiteSpace(DataPath))
        {
            EffectsStatusText = Loc.T("⚠️ Hãy chọn thư mục Data Mods ở trên trước khi tải dữ liệu hiệu ứng.");
            return;
        }
        IsDownloadingEffects = true;
        EffectsStatusText = Loc.T("⏳ Đang chuẩn bị tải dữ liệu hiệu ứng…");
        try
        {
            var progress = new Progress<EffectsDataProgress>(p => EffectsStatusText = p.Message);
            var result = await _effectsData.DownloadAndInstallAsync(DataPath, progress);
            EffectsStatusText = result.Message;
            if (result.Success)
            {
                try { Directory.CreateDirectory(DataPath.Trim()); } catch { }
                RefreshEffectsState();
                StatusText = Loc.T("✅ Đã có dữ liệu hiệu ứng — giờ có thể bấm \"🚀 Vào Launcher\".");
            }
        }
        catch (Exception ex)
        {
            EffectsStatusText = $"⚠️ {ex.Message}";
        }
        finally
        {
            IsDownloadingEffects = false;
        }
    }
    [RelayCommand]
    private async Task PickGameExeAsync()
    {
        try
        {
            var p = await _picker.PickExeAsync(App.MainWindow);
            if (p == null) return;
            if (!string.Equals(Path.GetFileName(p), "GenshinImpact.exe", StringComparison.OrdinalIgnoreCase))
            {
                StatusText = Loc.T("⚠️ File vừa chọn không phải GenshinImpact.exe — hãy chọn đúng file khởi chạy game.");
                return;
            }
            GameExe = p;
            StatusText = Loc.T("✅ Đã chọn GenshinImpact.exe.");
        }
        catch (Exception ex) { StatusText = $"⚠️ {ex.Message}"; }
    }
    [RelayCommand]
    private async Task PickMigotoFolderAsync()
    {
        try
        {
            var p = await _picker.PickFolderAsync(App.MainWindow);
            if (p == null) return;
            var reject = _family.ValidateProjectPath(p);
            if (reject != null)
            {
                StatusText = Loc.T("❌ Không chấp nhận — ") + reject;
                return;
            }
            ApplyMigotoFolder(p);
        }
        catch (Exception ex) { StatusText = $"⚠️ {ex.Message}"; }
    }
    private void ApplyMigotoFolder(string folder)
    {
        var (migoto, loader, mods) = SetupScanService.ResolveMigotoFolder(folder);
        var reject = _family.ValidateProjectPath(migoto) ?? _family.ValidateProjectPath(mods);
        if (reject != null)
        {
            StatusText = Loc.T("❌ Không chấp nhận — ") + reject;
            return;
        }
        MigotoFolder = migoto;
        LoaderExe = loader ?? "";
        ModsPath = mods;
        StatusText = loader == null
            ? "⚠️ Trong thư mục đã chọn không có 3DMigoto Loader.exe — hãy chọn lại đúng thư mục cài 3DMigoto."
            : "✅ Đã chọn thư mục 3DMigoto (Loader + thư mục Mods được nhận tự động).";
    }
    [RelayCommand]
    private async Task PickDataPathAsync()
    {
        try
        {
            var p = await _picker.PickFolderAsync(App.MainWindow);
            if (p == null) return;
            var reject = _family.ValidateProjectPath(p);
            if (reject != null)
            {
                StatusText = Loc.T("❌ Không chấp nhận — ") + reject;
                return;
            }
            DataPath = p;
            StatusText = Loc.T("✅ Đã chọn thư mục Data Mods.");
        }
        catch (Exception ex) { StatusText = $"⚠️ {ex.Message}"; }
    }
    [RelayCommand]
    private async Task AutoScanAsync()
    {
        if (IsScanning) return;
        IsScanning = true;
        ScanStatusText = Loc.T("🔍 Đang quét các thư mục quen thuộc gần launcher...");
        StatusText = "";
        try
        {
            var scan = await Task.Run(() => _setupScan.FindFamilyScan());
            var gameRoots = SetupScanService.GetGameScanRoots(scan.FamilyFolder);
            var gameExe = await Task.Run(() => _setupScan.FindNearestGameExe(gameRoots));
            var found = new List<string>();
            var missing = new List<string>();
            if (gameExe != null) { GameExe = gameExe; found.Add("GenshinImpact.exe"); }
            else missing.Add("GenshinImpact.exe");
            if (scan.ThreeDMigotoFolder != null && _family.IsProjectPathAllowed(scan.ThreeDMigotoFolder))
            {
                ApplyMigotoFolder(scan.ThreeDMigotoFolder);
                found.Add("thư mục 3DMigoto");
            }
            else missing.Add("thư mục 3DMigoto");
            if (scan.DataModsPath != null && _family.IsProjectPathAllowed(scan.DataModsPath))
            {
                DataPath = scan.DataModsPath;
                found.Add("Data Mods");
            }
            else missing.Add("Data Mods");
            var noFamilyNote = scan.FamilyFolder == null
                ? " " + _family.DescribeScope()
                : "";
            ScanStatusText = found.Count == 0
                ? "❌ Không tìm thấy gì gần launcher. Hãy chọn thủ công bằng các nút \"Chọn...\" bên dưới." + noFamilyNote
                : Loc.Tf("✅ Đã tự điền: {0}.", string.Join(", ", found))
                  + (missing.Count > 0
                      ? Loc.Tf(" Chưa tìm thấy: {0} — chọn thủ công nếu cần.", string.Join(", ", missing))
                      : " Bạn có thể bấm \"🚀 Vào Launcher\" ở dưới.")
                  + noFamilyNote;
        }
        catch (Exception ex)
        {
            ScanStatusText = Loc.Tf("⚠️ Lỗi khi quét: {0}", ex.Message);
        }
        finally
        {
            IsScanning = false;
        }
    }
    [RelayCommand]
    private async Task EnterLauncher()
    {
        try
        {
            var s = _state.Database.Settings;
            var modsPath = string.IsNullOrWhiteSpace(ModsPath)
                ? Path.Combine(MigotoFolder.Trim(), "Mods")
                : ModsPath.Trim();
            var loaderExe = LoaderExe.Trim();
            var dataPath = DataPath.Trim();
            var reject = _family.ValidateProjectPath(loaderExe)
                         ?? _family.ValidateProjectPath(modsPath)
                         ?? _family.ValidateProjectPath(dataPath);
            if (reject != null)
            {
                StatusText = Loc.T("❌ Không vào được launcher — ") + reject;
                return;
            }
            s.GameExe = GameExe.Trim();
            s.LoaderExe = loaderExe;
            s.ModsPath = modsPath;
            s.DataPath = dataPath;
            s.FirstRun = false;
            try { Directory.CreateDirectory(s.ModsPath); } catch { }
            try { Directory.CreateDirectory(s.DataPath); } catch { }
            _state.AdoptDataFile(Path.Combine(s.DataPath, "datalauncher.json"));
            _state.SaveDatabase();
            _state.CompleteSetup();
            try
            {
                var (ok, message) = App.Services.GetRequiredService<D3dxIniService>().SyncTargetPath(s);
                App.Services.GetRequiredService<ToastService>().Show(message, isError: !ok);
            }
            catch (Exception ex)
            {
                RecentErrorLog.Add("d3dx.ini", ex.GetType().Name + ": " + ex.Message);
            }
            (App.MainWindow as MainWindow)?.ExitSetupMode();
            await ShowTutorialGuideAsync();
        }
        catch (Exception ex)
        {
            StatusText = Loc.Tf("⚠️ Không vào được launcher: {0}", ex.Message);
        }
    }

    /// <summary>
    /// Sau khi thiết lập lần đầu xong thì bật cửa sổ hướng dẫn cho người mới
    /// (ảnh chụp từng bước + nút Quay lại / Kế tiếp). Hướng dẫn chỉ tự hiện
    /// MỘT lần — sau đó mở lại bằng mục «Hướng dẫn» trên thanh bên.
    /// </summary>
    private async Task ShowTutorialGuideAsync()
    {
        if (App.MainWindow is not MainWindow main) return;
        try
        {
            // Chờ một nhịp để launcher kịp dựng trang Khởi chạy rồi hướng dẫn mới
            // bật lên — tránh cảm giác cửa sổ "nhảy ra" giữa lúc giao diện đang
            // chuyển.
            await Task.Delay(350);
            main.ShowTutorialGuideOnce();
        }
        catch (Exception ex)
        {
            RecentErrorLog.Add("Hướng dẫn người mới", ex.GetType().Name + ": " + ex.Message);
        }
    }
}
