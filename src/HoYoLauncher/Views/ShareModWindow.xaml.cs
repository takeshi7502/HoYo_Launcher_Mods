using System;
using System.Diagnostics;
using System.IO;
using HoYoLauncherModsWinUI.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.Storage;
namespace HoYoLauncherModsWinUI.Views;
public sealed partial class ShareModWindow : Window
{
    private readonly ModShareService _share = App.Services.GetRequiredService<ModShareService>();
    private readonly ShellUtilityService _shell = App.Services.GetRequiredService<ShellUtilityService>();
    private readonly string _packageDir;
    private readonly bool _elevated = ElevationService.IsRunningAsAdmin();
    private string _zipPath;
    public ShareModWindow(string modName, string? modIconPath, ModShareService.SharePackage package)
    {
        InitializeComponent();
        ThemeService.RegisterStandaloneWindow(RootGrid);
        FontScaleService.RegisterWindow(RootGrid);
        _packageDir = package.PackageDir;
        _zipPath = package.ZipPath;
        Title = Loc.Tf("Chia sẻ mod — {0}", modName);
        ModNameText.Text = modName;
        ZipNameText.Text = package.FileName;
        ZipNameBox.Text = Path.GetFileNameWithoutExtension(package.FileName);
        UpdateSizeText();
        var icon = string.IsNullOrWhiteSpace(modIconPath) ? null : modIconPath;
        if (icon != null && File.Exists(icon))
        {
            try
            {
                ModIconImage.Source = new BitmapImage(new Uri(icon, UriKind.Absolute));
                ModIconImage.Visibility = Visibility.Visible;
                ModIconFallback.Visibility = Visibility.Collapsed;
            }
            catch {   }
        }
        SetupWindowChrome();
        Closed += (_, _) => CleanupPackage();
        ApplyElevationMode();
    }
    /// <summary>
    /// Windows chặn OLE drag-drop trong tiến trình chạy quyền admin (UIPI) — WinUI ném
    /// COMException 0x8000FFFF "Drag start failed" mỗi lần kéo. Khi đó tắt CanDrag và
    /// chuyển sang trợ lý ShareDragHelper.exe chạy ở mức quyền thường.
    /// </summary>
    private void ApplyElevationMode()
    {
        if (!_elevated) return;
        ShareCard.CanDrag = false;
        DragHintText.Text = Loc.T("Bấm thẻ để mở cửa sổ kéo-thả");
    }
    private void ShareCard_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (_elevated) OpenDragHelper();
    }
    private void OpenDragHelper()
    {
        CommitRename();
        if (!File.Exists(_zipPath))
        {
            App.Services.GetRequiredService<ToastService>().Show(
                Loc.Tf("⚠️ Không kéo được file zip: {0}", Loc.T("File zip tạm không còn tồn tại trên đĩa.")),
                isError: true);
            return;
        }
        var helper = Path.Combine(AppContext.BaseDirectory, "ShareDragHelper.exe");
        if (!File.Exists(helper))
        {
            App.Services.GetRequiredService<ToastService>().Show(
                Loc.T("Thiếu tệp ShareDragHelper.exe bên cạnh launcher."), isError: true);
            return;
        }
        var pos = AppWindow.Position;
        var args = $"--file \"{_zipPath}\" --hint \"{Loc.T("Kéo thẻ này sang ứng dụng khác để gửi")}\"" +
                   $" --close \"{Loc.T("Đóng")}\" --x {pos.X + 16} --y {pos.Y + 120}";
        if (ElevationService.StartDeElevated(helper, args)) return;
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{helper}\" {args}",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            App.Services.GetRequiredService<ToastService>().Show(
                Loc.Tf("Không mở được cửa sổ kéo-thả: {0}", ex.Message), isError: true);
        }
    }
    private void SetupWindowChrome()
    {
        try
        {
            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
            if (File.Exists(iconPath)) AppWindow.SetIcon(iconPath);
            AppWindow.Resize(new SizeInt32 { Width = 480, Height = 430 });
            if (AppWindow.Presenter is OverlappedPresenter presenter)
            {
                presenter.IsResizable = false;
                presenter.IsMaximizable = false;
                presenter.IsMinimizable = false;
            }
        }
        catch {   }
    }
    private void ShareCard_DragStarting(UIElement sender, DragStartingEventArgs args)
    {
        if (_elevated)
        {
            args.Cancel = true;
            return;
        }
        CommitRename();
        args.AllowedOperations = DataPackageOperation.Copy;
        args.Data.RequestedOperation = DataPackageOperation.Copy;
        try
        {
            if (!File.Exists(_zipPath))
                throw new FileNotFoundException("File zip tạm không còn tồn tại trên đĩa.");
            var file = StorageFile.GetFileFromPathAsync(_zipPath).AsTask().GetAwaiter().GetResult();
            args.Data.SetStorageItems(new IStorageItem[] { file });
            args.Data.Properties.Title = Path.GetFileName(_zipPath);
        }
        catch (Exception ex)
        {
            args.Cancel = true;
            App.Services.GetRequiredService<ToastService>().Show(
                Loc.Tf("⚠️ Không kéo được file zip: {0}", ex.Message), isError: true);
        }
    }
    private void ZipNameBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter)
        {
            CommitRename();
            ShareCard.Focus(FocusState.Programmatic);
            e.Handled = true;
        }
    }
    private void ZipNameBox_LostFocus(object sender, RoutedEventArgs e) => CommitRename();
    private void CommitRename()
    {
        var desired = (ZipNameBox.Text ?? "").Trim();
        var current = Path.GetFileNameWithoutExtension(_zipPath);
        if (string.Equals(desired, current, StringComparison.Ordinal)) return;
        try
        {
            _zipPath = _share.RenameZip(_packageDir, _zipPath, desired);
            var safeName = Path.GetFileNameWithoutExtension(_zipPath);
            ZipNameBox.Text = safeName;
            ZipNameText.Text = safeName + ".zip";
        }
        catch (Exception ex)
        {
            App.Services.GetRequiredService<ToastService>().Show(
                Loc.Tf("⚠️ Không đổi được tên file: {0}", ex.Message), isError: true);
        }
    }
    private void UpdateSizeText()
    {
        try
        {
            var bytes = new FileInfo(_zipPath).Length;
            ZipSizeText.Text = Loc.Tf("Dung lượng: {0:0.##} MB", (bytes / 1024.0 / 1024.0));
        }
        catch
        {
            ZipSizeText.Text = "";
        }
    }
    private void OpenFolderLink_Click(object sender, RoutedEventArgs e)
        => _shell.OpenFolder(_packageDir);
    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
    private void CleanupPackage()
    {
        try
        {
            if (Directory.Exists(_packageDir)) Directory.Delete(_packageDir, recursive: true);
        }
        catch {   }
    }
}
