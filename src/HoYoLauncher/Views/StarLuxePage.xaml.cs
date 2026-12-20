using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using HoYoLauncherModsWinUI.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
namespace HoYoLauncherModsWinUI.Views;
public sealed partial class StarLuxePage : Page, ICachedPage
{
    private readonly StarLuxeService _svc = App.Services.GetRequiredService<StarLuxeService>();
    private readonly AppStateService _state = App.Services.GetRequiredService<AppStateService>();
    private readonly ToastService _toast = App.Services.GetRequiredService<ToastService>();
    private readonly PickerService _picker = App.Services.GetRequiredService<PickerService>();
    private bool _pipelineBusy;
    private bool _loadingUi;
    private bool _resourceBusy;
    public StarLuxePage()
    {
        InitializeComponent();
    }
    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        Activate(e.Parameter);
    }
    public void Activate(object? parameter)
    {
        _ = LoadAsync();
    }
    public void Deactivate()
    {
    }
    private async Task LoadAsync()
    {
        if (!ApplyResourceGate()) return;
        var settings = _state.Database.Settings;
        _loadingUi = true;
        try
        {
            AutoInjectCheck.IsChecked = settings.StarLuxeAutoInject;
            ApplyPresetCheck.IsChecked = settings.StarLuxeApplyPreset;
        }
        finally { _loadingUi = false; }
        await RefreshPresetRowsAsync();
        await RefreshStatusAsync(null);
    }
    private void ShowPresetProgress(string text)
    {
        DispatcherQueue.GetForCurrentThread().TryEnqueue(() =>
        {
            PresetProgressText.Text = text;
            PresetProgressText.Visibility = string.IsNullOrEmpty(text)
                ? Visibility.Collapsed : Visibility.Visible;
        });
    }
    private void SetPresetRowsEnabled(bool enabled)
    {
        ToggleRows(PresetList, enabled);
        ToggleRows(ImportedPresetList, enabled);
        DownloadAllButton.IsEnabled = enabled;
        ImportButton.IsEnabled = enabled;
    }
    private static void ToggleRows(ItemsControl list, bool enabled)
    {
        foreach (var item in list.Items)
        {
            switch (item)
            {
                case Button b: b.IsEnabled = enabled; break;
                case Panel p:
                    foreach (var child in p.Children.OfType<Button>()) child.IsEnabled = enabled;
                    break;
            }
        }
    }
    private async Task RefreshStatusAsync(string? tailLine)
    {
        var text = await _svc.BuildStatusTextAsync();
        if (!string.IsNullOrWhiteSpace(tailLine)) text += $"\n→ {tailLine}";
        StatusText.Text = text;
    }
    private async Task RefreshPresetRowsAsync()
    {
        var selected = await Task.Run(_svc.GetSelectedPreset);
        var catalog = await Task.Run(_svc.GetPresetCatalog);
        if (selected.Length > 0 && catalog.Count > 0 &&
            !catalog.Any(p => string.Equals(p.Name, selected, StringComparison.OrdinalIgnoreCase)))
        {
            if (await Task.Run(() => _svc.SetSelectedPreset(""))) selected = "";
        }
        PresetList.Items.Clear();
        ImportedPresetList.Items.Clear();
        AddPresetRow(PresetList, "", "— Giữ preset hiện tại của game (không đổi) —",
            isSelected: selected.Length == 0, isDownloaded: true);
        foreach (var preset in catalog.Where(p => !StarLuxeService.IsImportedId(p.Id)))
            AddPresetRow(PresetList, preset.Name,
                (selected == preset.Name ? "▶ " : "") + preset.Name,
                isSelected: selected == preset.Name,
                isDownloaded: preset.IsDownloaded);
        foreach (var preset in catalog.Where(p => StarLuxeService.IsImportedId(p.Id)))
            AddImportedRow(preset.Name,
                (selected == preset.Name ? "▶ " : "") + preset.Name,
                isSelected: selected == preset.Name,
                isDownloaded: preset.IsDownloaded);
        ImportedEmptyText.Visibility = ImportedPresetList.Items.Count == 0
            ? Visibility.Visible : Visibility.Collapsed;
    }
    private static string BuildRowNote(string presetName, bool isSelected, bool isDownloaded) =>
        presetName.Length == 0
            ? ""
            : isSelected && isDownloaded ? "  ✅ đang dùng"
            : isSelected ? "  🔄 đang chọn — chưa tải"
            : isDownloaded ? "  ✅"
            : "  ⬇ (chạm để tự tải)";
    private void AddPresetRow(ItemsControl list, string presetName, string label, bool isSelected, bool isDownloaded)
    {
        var note = BuildRowNote(presetName, isSelected, isDownloaded);
        var row = new Button
        {
            Tag = presetName,
            Content = label + note,
            CornerRadius = new CornerRadius(12),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left
        };
        // Dùng chung kiểu "dòng danh sách" của bộ kính mờ (nền trong suốt, chỉ
        // sáng lên khi rê chuột) để danh sách preset khớp với các tab khác.
        if (ThemeService.GetStyle("LgRowButton") is { } rowStyle) row.Style = rowStyle;
        row.Click += PresetRow_Click;
        list.Items.Add(row);
    }
    private void AddImportedRow(string presetName, string label, bool isSelected, bool isDownloaded)
    {
        var note = BuildRowNote(presetName, isSelected, isDownloaded);
        var choose = new Button
        {
            Tag = presetName,
            Content = label + note,
            CornerRadius = new CornerRadius(12),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left
        };
        if (ThemeService.GetStyle("LgRowButton") is { } rowStyle) choose.Style = rowStyle;
        ToolTipService.SetToolTip(choose, "Chọn gói này (và áp nếu công tắc áp preset đang bật)");
        choose.Click += PresetRow_Click;
        var delete = new Button
        {
            Tag = presetName,
            Content = "🗑️",
            CornerRadius = new CornerRadius(12),
            MinWidth = 40
        };
        if (ThemeService.GetStyle("LgDangerButton") is { } dangerStyle) delete.Style = dangerStyle;
        ToolTipService.SetToolTip(delete, "Chuyển vào Thùng rác của launcher (khôi phục từ tab Thùng rác)");
        delete.Click += DeletePresetRow_Click;
        var grid = new Grid { ColumnSpacing = 6 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(choose, 0);
        Grid.SetColumn(delete, 1);
        grid.Children.Add(choose);
        grid.Children.Add(delete);
        ImportedPresetList.Items.Add(grid);
    }
    private async void PresetRow_Click(object sender, RoutedEventArgs e)
    {
        if (_pipelineBusy)
        {
            _toast.Show("StarLuxe: đang xử lý gói khác — đợi dòng tiến trình xong rồi chọn tiếp nhé.", isError: true);
            return;
        }
        var presetName = (sender as Button)?.Tag as string ?? "";
        _pipelineBusy = true;
        SetPresetRowsEnabled(false);
        try
        {
            ShowPresetProgress(presetName.Length == 0
                ? "Đang bỏ chọn (giữ preset hiện tại của game)…"
                : Loc.Tf("Đang chọn gói \"{0}\"…", presetName));
            var saved = await Task.Run(() => _svc.SetSelectedPreset(presetName));
            if (!saved)
            {
                _toast.Show("StarLuxe: không ghi được lựa chọn vào settings.json — nếu app StarLuxe đang mở, hãy đóng nó rồi chọn lại.", isError: true);
                await RefreshStatusAsync(Loc.T("không ghi được lựa chọn vào settings.json StarLuxe (file đang bị giữ?)."));
                return;
            }
            string tail;
            if (presetName.Length == 0)
            {
                tail = "đã bỏ chọn preset (giữ preset hiện tại của game).";
                ShowPresetProgress("");
                await RefreshPresetRowsAsync();
                await RefreshStatusAsync(tail);
                return;
            }
            var downloaded = await Task.Run(() => _svc.IsPresetDownloaded(presetName));
            if (!downloaded)
            {
                ShowPresetProgress(Loc.Tf("⬇ Tự động tải gói \"{0}\" từ GitHub (repo StarLuxe)…", presetName));
                var dlError = await _svc.DownloadPresetAsync(presetName);
                if (dlError is not null)
                {
                    RecentErrorLog.Add("StarLuxe", Loc.Tf("tự tải gói \"{0}\" thất bại: {1}", presetName, dlError));
                    _toast.Show("StarLuxe: tự tải gói thất bại — " + dlError, isError: true);
                    ShowPresetProgress("");
                    await RefreshPresetRowsAsync();
                    await RefreshStatusAsync(Loc.Tf("tự tải gói \"{0}\" THẤT BẠI: {1} — kiểm tra mạng rồi chạm gói một lần nữa để thử.", presetName, dlError));
                    return;
                }
                ShowPresetProgress(Loc.Tf("✅ Đã tải gói \"{0}\" về script\\Presets.", presetName));
            }
            if (ApplyPresetCheck.IsChecked == true)
            {
                ShowPresetProgress(Loc.Tf("Đang áp preset \"{0}\" vào ReShade.ini của game…", presetName));
                var (error, _) = await _svc.ApplySelectedPresetAsync();
                tail = error is null
                    ? Loc.Tf("đã chọn và áp gói \"{0}\" vào ReShade.ini của game.", presetName)
                    : Loc.Tf("đã chọn gói \"{0}\" — NHƯNG ÁP PRESET THẤT BẠI: {1}", presetName, error);
            }
            else
            {
                tail = Loc.Tf("đã chọn gói \"{0}\" (công tắc áp preset đang tắt nên chưa ghi vào ReShade.ini).", presetName);
            }
            ShowPresetProgress("");
            await RefreshPresetRowsAsync();
            await RefreshStatusAsync(tail);
        }
        catch (Exception ex)
        {
            RecentErrorLog.Add("StarLuxe", "chọn gói preset (PresetRow_Click): " + ex);
            try
            {
                ShowPresetProgress("");
                await RefreshPresetRowsAsync();
                await RefreshStatusAsync("lỗi không lường trước (đã ghi RecentErrorLog): " + ex.Message);
            }
            catch {   }
        }
        finally
        {
            _pipelineBusy = false;
            SetPresetRowsEnabled(true);
        }
    }
    private async void ImportButton_Click(object sender, RoutedEventArgs e)
    {
        if (_pipelineBusy)
        {
            _toast.Show("StarLuxe: đang xử lý tác vụ khác — đợi dòng tiến trình xong rồi import nhé.", isError: true);
            return;
        }
        _pipelineBusy = true;
        SetPresetRowsEnabled(false);
        try
        {
            var picked = await _picker.PickFolderAsync(App.MainWindow);
            if (string.IsNullOrWhiteSpace(picked)) return;
            ShowPresetProgress("Đang import gói cấu hình vào script\\Presets…");
            var (error, summary) = await Task.Run(() => _svc.ImportExternalPresets(picked));
            ShowPresetProgress("");
            if (error is not null)
            {
                RecentErrorLog.Add("StarLuxe", Loc.Tf("import gói \"{0}\": {1}", picked, error));
                _toast.Show("StarLuxe: IMPORT THẤT BẠI — " + error, isError: true);
                await RefreshPresetRowsAsync();
                await RefreshStatusAsync(Loc.Tf("import \"{0}\" thất bại: {1}", Path.GetFileName(picked.TrimEnd('\\')), error));
                return;
            }
            await RefreshPresetRowsAsync();
            await RefreshStatusAsync(Loc.Tf("import xong — {0} Chạm tên gói mới ở trên để chọn (và áp nếu công tắc bật).", summary));
            _toast.Show("✅ StarLuxe: " + summary);
        }
        catch (Exception ex)
        {
            RecentErrorLog.Add("StarLuxe", "import (ImportButton_Click): " + ex);
            try
            {
                ShowPresetProgress("");
                await RefreshPresetRowsAsync();
                await RefreshStatusAsync("import lỗi không lường trước (đã ghi RecentErrorLog): " + ex.Message);
            }
            catch {   }
        }
        finally
        {
            _pipelineBusy = false;
            SetPresetRowsEnabled(true);
        }
    }
    private async Task<bool> ConfirmDeleteAsync(string presetName)
    {
        try
        {
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = Loc.T("Chuyển preset vào Thùng rác?"),
                Content = "Preset import \"" + presetName + Loc.T("\" sẽ chuyển vào Thùng rác của launcher (tab Thùng rác) — từ đó có thể khôi phục; xóa hẳn bằng \"Xoá vĩnh viễn\" hoặc \"Dọn tất cả\" trong tab Thùng rác. Preset gốc của StarLuxe không bị ảnh hưởng."),
                PrimaryButtonText = Loc.T("Chuyển vào Thùng rác"),
                CloseButtonText = Loc.T("Hủy"),
                DefaultButton = ContentDialogButton.Close
            };
            return await dialog.ShowAsync() == ContentDialogResult.Primary;
        }
        catch (Exception ex)
        {
            RecentErrorLog.Add("StarLuxe", "hộp thoại xác nhận xóa: " + ex.Message);
            return false;
        }
    }
    private async void DeletePresetRow_Click(object sender, RoutedEventArgs e)
    {
        if (_pipelineBusy)
        {
            _toast.Show("StarLuxe: đang xử lý tác vụ khác — đợi dòng tiến trình xong rồi xóa nhé.", isError: true);
            return;
        }
        var presetName = (sender as Button)?.Tag as string ?? "";
        if (presetName.Length == 0) return;
        if (!await ConfirmDeleteAsync(presetName)) return;
        _pipelineBusy = true;
        SetPresetRowsEnabled(false);
        try
        {
            ShowPresetProgress(Loc.Tf("Đang chuyển \"{0}\" vào Thùng rác…", presetName));
            var (error, wasSelected) = await Task.Run(() => _svc.DeleteImportedPresetAsync(presetName));
            ShowPresetProgress("");
            if (error is not null)
            {
                RecentErrorLog.Add("StarLuxe", Loc.Tf("xóa preset \"{0}\": {1}", presetName, error));
                _toast.Show("StarLuxe: XÓA THẤT BẠI — " + error, isError: true);
                await RefreshPresetRowsAsync();
                await RefreshStatusAsync(Loc.Tf("xóa \"{0}\" thất bại: {1}", presetName, error));
                return;
            }
            _toast.Show(Loc.Tf("🗑️ StarLuxe: \"{0}\" đã vào Thùng rác của launcher.", presetName));
            await RefreshPresetRowsAsync();
            await RefreshStatusAsync(wasSelected
                ? Loc.Tf("đã chuyển preset \"{0}\" (là lựa chọn cũ) vào Thùng rác của launcher — bỏ chọn + phục hồi PresetPath gốc của game.", presetName)
                : Loc.Tf("đã chuyển preset \"{0}\" vào Thùng rác của launcher — tab Thùng rác có thể khôi phục.", presetName));
        }
        catch (Exception ex)
        {
            RecentErrorLog.Add("StarLuxe", "xóa preset import (DeletePresetRow_Click): " + ex);
            try
            {
                ShowPresetProgress("");
                await RefreshPresetRowsAsync();
                await RefreshStatusAsync("xóa lỗi không lường trước (đã ghi RecentErrorLog): " + ex.Message);
            }
            catch {   }
        }
        finally
        {
            _pipelineBusy = false;
            SetPresetRowsEnabled(true);
        }
    }
    private async void AutoInjectCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingUi) return;
        try
        {
            var settings = _state.Database.Settings;
            settings.StarLuxeAutoInject = AutoInjectCheck.IsChecked == true;
            _state.SaveDatabase();
            if (settings.StarLuxeAutoInject is false)
            {
                _svc.CancelGameWatchdog();
            }
            await RefreshStatusAsync(settings.StarLuxeAutoInject
                ? "sẽ tự tiêm ReShade StarLuxe vào game khi Bắt Đầu Game."
                : "không tiêm tự động nữa.");
        }
        catch (Exception ex) { RecentErrorLog.Add("StarLuxe", "công tắc tự tiêm: " + ex.Message); }
    }
    private async void ApplyPresetCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingUi) return;
        if (_pipelineBusy)
        {
            _toast.Show("StarLuxe: đang xử lý gói — công tắc áp preset sẽ có hiệu lực ở lần khai triển kế tiếp.", isError: true);
            return;
        }
        try
        {
            var on = ApplyPresetCheck.IsChecked == true;
            var settings = _state.Database.Settings;
            settings.StarLuxeApplyPreset = on;
            _state.SaveDatabase();
            if (!on)
            {
                await _svc.RestoreOriginalPresetAsync();
                await RefreshStatusAsync(Loc.T("đã tắt áp preset — PresetPath của game được phục hồi về giá trị gốc."));
                return;
            }
            var (error, _) = await _svc.ApplySelectedPresetAsync();
            await RefreshStatusAsync(error is null
                ? "đã áp preset vào ReShade.ini của game."
                : "không áp được preset: " + error);
        }
        catch (Exception ex) { RecentErrorLog.Add("StarLuxe", "công tắc áp preset: " + ex.Message); }
    }
    private async void DownloadAllButton_Click(object sender, RoutedEventArgs e)
    {
        if (_pipelineBusy)
        {
            _toast.Show("StarLuxe: đang xử lý gói khác — đợi xong rồi tải tiếp nhé.", isError: true);
            return;
        }
        _pipelineBusy = true;
        SetPresetRowsEnabled(false);
        try
        {
            var missing = await Task.Run(() => _svc.GetPresetCatalog().Where(p => !p.IsDownloaded).ToList());
            if (missing.Count == 0)
            {
                await RefreshStatusAsync(Loc.T("mọi gói preset đều có sẵn trong máy rồi."));
                return;
            }
            var ok = 0;
            string? lastError = null;
            for (var i = 0; i < missing.Count; i++)
            {
                ShowPresetProgress(Loc.Tf("⬇ Tải gói {0} ({1}/{2})…", missing[i].Name, i + 1, missing.Count));
                var error = await _svc.DownloadPresetAsync(missing[i].Name);
                if (error is null) ok++;
                else lastError = $"{missing[i].Name}: {error}";
            }
            ShowPresetProgress("");
            await RefreshPresetRowsAsync();
            await RefreshStatusAsync(Loc.Tf("tải hàng loạt xong: {0}/{1} gói thành công", ok, missing.Count)
                + (lastError is null ? "" : " — lỗi cuối: " + lastError));
            if (lastError is not null) _toast.Show("StarLuxe: có gói tải lỗi — xem chi tiết", isError: true);
        }
        catch (Exception ex)
        {
            RecentErrorLog.Add("StarLuxe", "tải tất cả (DownloadAllButton_Click): " + ex);
            ShowPresetProgress("");
        }
        finally
        {
            _pipelineBusy = false;
            SetPresetRowsEnabled(true);
        }
    }
    private async void SyncGamePathButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var error = await Task.Run(_svc.SyncGamePathAsync);
            await RefreshStatusAsync(error is null
                ? "đã ghi đường dẫn game của launcher vào settings.json StarLuxe."
                : "không đồng bộ được: " + error);
        }
        catch (Exception ex) { RecentErrorLog.Add("StarLuxe", "đồng bộ đường dẫn: " + ex.Message); }
    }
    private void OpenAppButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var error = _svc.OpenStarLuxeApp();
            if (error is not null) _toast.Show("StarLuxe: " + error, isError: true);
        }
        catch (Exception ex) { RecentErrorLog.Add("StarLuxe", "mở app StarLuxe: " + ex.Message); }
    }
    private void OpenFolderButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var error = _svc.OpenInstallFolder();
            if (error is not null) _toast.Show("StarLuxe: " + error, isError: true);
        }
        catch (Exception ex) { RecentErrorLog.Add("StarLuxe", "mở thư mục StarLuxe: " + ex.Message); }
    }
    private static string FormatSizeText(long bytes) => bytes >= 1073741824
        ? (bytes / 1073741824.0).ToString("0.#") + " GB"
        : bytes >= 1048576
            ? (bytes / 1048576.0).ToString("0.#") + " MB"
            : (bytes / 1024.0).ToString("0.#") + " KB";
    private bool ApplyResourceGate()
    {        if (_svc.IsResourceInstalled())
        {
            ResourceGate.Visibility = Visibility.Collapsed;
            MainContent.Visibility = Visibility.Visible;
            return true;
        }
        ResourceGate.Visibility = Visibility.Visible;
        MainContent.Visibility = Visibility.Collapsed;
        ResourceProgressBar.Visibility = Visibility.Collapsed;
        ResourceProgressText.Visibility = Visibility.Collapsed;
        ResourceProgressText.Text = "";
        return false;
    }
    private async Task<bool> ConfirmDownloadResourceAsync()
    {
        try
        {
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = Loc.T("Tải tài nguyên StarLuxe?"),
                Content = new TextBlock
                {
                    Text = Loc.T("Launcher sẽ tải gói «StarLuxe.zip» từ GitHub (dung lượng lớn — cần mạng ổn định), giải nén vào thư mục System rồi TỰ ĐỘNG KHỞI ĐỘNG LẠI launcher để áp dụng. Tiếp tục?"),
                    FontSize = 13,
                    TextWrapping = TextWrapping.Wrap,
                    MaxWidth = 440
                },
                PrimaryButtonText = Loc.T("⬇ Tải ngay"),
                CloseButtonText = Loc.T("Hủy"),
                DefaultButton = ContentDialogButton.Primary
            };
            return await dialog.ShowAsync() == ContentDialogResult.Primary;
        }
        catch (Exception ex)
        {
            RecentErrorLog.Add("StarLuxe", "hộp thoại xác nhận tải tài nguyên: " + ex.Message);
            return false;
        }
    }
    private async void DownloadResourceButton_Click(object sender, RoutedEventArgs e)
    {
        if (_resourceBusy) return;
        if (!await ConfirmDownloadResourceAsync()) return;
        _resourceBusy = true;
        DownloadResourceButton.IsEnabled = false;
        ResourceProgressBar.Visibility = Visibility.Visible;
        ResourceProgressBar.IsIndeterminate = true;
        ResourceProgressBar.Value = 0;
        ResourceProgressText.Visibility = Visibility.Visible;
        ResourceProgressText.Text = Loc.T("⬇ Đang tải «StarLuxe.zip» từ GitHub…");
        try
        {
            var progress = new Progress<StarLuxeService.StarLuxeResourceProgress>(p =>
            {
                if (p.Percent is { } value)
                {
                    ResourceProgressBar.IsIndeterminate = false;
                    ResourceProgressBar.Value = Math.Clamp(value, 0, 100);
                }
                else
                {
                    ResourceProgressBar.IsIndeterminate = true;
                }
                ResourceProgressText.Text = p.Text;
            });
            var (error, files, totalBytes) = await _svc.DownloadResourceAsync(progress);
            if (error is not null)
            {
                RecentErrorLog.Add("StarLuxe", Loc.Tf("tải tài nguyên StarLuxe thất bại: {0}", error));
                ResourceProgressBar.Visibility = Visibility.Collapsed;
                ResourceProgressBar.Value = 0;
                ResourceProgressText.Text = Loc.T("❌ Tải tài nguyên thất bại: ") + error;
                _toast.Show("StarLuxe: tải tài nguyên thất bại — " + error, isError: true);
                return;
            }
            ResourceProgressBar.IsIndeterminate = false;
            ResourceProgressBar.Value = 100;
            ResourceProgressText.Text = Loc.T("✅ Đã cài tài nguyên StarLuxe (") + files + " file"
                + (totalBytes > 0 ? ", " + FormatSizeText(totalBytes) : "")
                + ") — đang khởi động lại launcher…";
            _toast.Show("✅ StarLuxe: đã cài tài nguyên — launcher sắp khởi động lại.");
            await Task.Delay(1500);
            if (!ElevationService.RestartAsNormal())
            {
                ResourceProgressText.Text = Loc.T("✅ Đã cài tài nguyên StarLuxe nhưng không tự khởi động lại được — hãy đóng launcher và mở lại để áp dụng.");
                _toast.Show("StarLuxe: không tự khởi động lại được — hãy mở lại launcher.", isError: true);
            }
        }
        catch (Exception ex)
        {
            RecentErrorLog.Add("StarLuxe", "tải tài nguyên (DownloadResourceButton_Click): " + ex);
            try
            {
                ResourceProgressBar.Visibility = Visibility.Collapsed;
                ResourceProgressText.Text = Loc.T("❌ Lỗi không lường trước: ") + ex.Message;
            }
            catch { }
            _toast.Show("StarLuxe: tải tài nguyên lỗi — " + ex.Message, isError: true);
        }
        finally
        {
            _resourceBusy = false;
            DownloadResourceButton.IsEnabled = true;
        }
    }
    private async Task<bool> ConfirmUninstallResourceAsync()
    {
        try
        {
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = Loc.T("Gỡ tài nguyên StarLuxe?"),
                Content = new TextBlock
                {
                    Text = Loc.T("Thư mục «StarLuxe» sẽ chuyển vào Thùng rác của launcher (tab Thùng rác — có thể khôi phục). Preset đã ghi vào ReShade.ini của game được phục hồi về giá trị gốc, công tắc tự tiêm/áp preset bị tắt. Tính năng StarLuxe ngừng dùng cho tới khi tải tài nguyên lại."),
                    FontSize = 13,
                    TextWrapping = TextWrapping.Wrap,
                    MaxWidth = 440
                },
                PrimaryButtonText = Loc.T("🗑 Gỡ & chuyển vào Thùng rác"),
                CloseButtonText = Loc.T("Hủy"),
                DefaultButton = ContentDialogButton.Close
            };
            return await dialog.ShowAsync() == ContentDialogResult.Primary;
        }
        catch (Exception ex)
        {
            RecentErrorLog.Add("StarLuxe", "hộp thoại xác nhận gỡ tài nguyên: " + ex.Message);
            return false;
        }
    }
    private async void UninstallResourceButton_Click(object sender, RoutedEventArgs e)
    {
        if (_resourceBusy)
        {
            _toast.Show("StarLuxe: đang tải/cài tài nguyên — đợi xong rồi gỡ nhé.", isError: true);
            return;
        }
        if (!await ConfirmUninstallResourceAsync()) return;
        _resourceBusy = true;
        SetPresetRowsEnabled(false);
        UninstallResourceButton.IsEnabled = false;
        try
        {
            ShowPresetProgress("Đang chuyển tài nguyên StarLuxe vào Thùng rác của launcher…");
            var (error, trashFolder) = await Task.Run(_svc.UninstallResourceAsync);
            ShowPresetProgress("");
            if (error is not null)
            {
                RecentErrorLog.Add("StarLuxe", "gỡ tài nguyên: " + error);
                _toast.Show("StarLuxe: GỠ TÀI NGUYÊN THẤT BẠI — " + error, isError: true);
                return;
            }
            _toast.Show("🗑️ StarLuxe: «Tài nguyên StarLuxe» đã vào Thùng rác của launcher.");
        }
        catch (Exception ex)
        {
            RecentErrorLog.Add("StarLuxe", "gỡ tài nguyên (UninstallResourceButton_Click): " + ex);
            try { ShowPresetProgress(""); } catch { }
            _toast.Show("StarLuxe: gỡ tài nguyên lỗi — " + ex.Message, isError: true);
        }
        finally
        {
            _resourceBusy = false;
            SetPresetRowsEnabled(true);
            UninstallResourceButton.IsEnabled = true;
        }
        ApplyResourceGate();
    }
}
