using System;
using System.Collections.Generic;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Windows.System;
using HoYoLauncherModsWinUI.Services;
using HoYoLauncherModsWinUI.ViewModels;
namespace HoYoLauncherModsWinUI.Views;
public sealed partial class SettingsPage : Page, ICachedPage
{
    public SettingsViewModel Vm { get; private set; } = null!;
    private readonly HashSet<VirtualKey> _recordingKeys = new();
    private bool _isRecordingHotkey;
    private readonly HashSet<VirtualKey> _recordingInGameKeys = new();
    private bool _isRecordingInGameHotkey;
    private static readonly Dictionary<string, string> CategoryTitles = new()
    {
        ["general"] = "Thông Dụng",
        ["paths"] = "Đường Dẫn & Mod",
        ["appearance"] = "Giao Diện",
        ["launch"] = "Khởi Chạy",
        ["app"] = "Vận Hành Ứng Dụng",
        ["dev"] = "Tùy Chọn Nhà Phát Triển",
    };    public SettingsPage()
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
        Vm = new SettingsViewModel(
            App.Services.GetRequiredService<AppStateService>(),
            App.Services.GetRequiredService<PickerService>(),
            App.Services.GetRequiredService<D3dxIniService>(),
            App.Services.GetRequiredService<GamePathScanService>(),
            App.Services.GetRequiredService<FamilyPathService>(),
            App.Services.GetRequiredService<FolderBackupService>());
        Bindings.Update();
        Vm.MarkUiReady();
        BuildLanguageOptions();
        if (CategoryList.SelectedIndex != 0)
        {
            CategoryList.SelectedIndex = 0;
        }
        else
        {
            ShowCategory("general");
        }
    }
    public void Deactivate()
    {
    }
    private void CategoryList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CategoryList.SelectedItem is ListViewItem item && item.Tag is string tag)
        {
            ShowCategory(tag);
        }
    }
    private void ShowCategory(string tag)
    {
        GeneralPanel.Visibility = tag == "general" ? Visibility.Visible : Visibility.Collapsed;
        PathsPanel.Visibility = tag == "paths" ? Visibility.Visible : Visibility.Collapsed;
        AppearancePanel.Visibility = tag == "appearance" ? Visibility.Visible : Visibility.Collapsed;
        LaunchPanel.Visibility = tag == "launch" ? Visibility.Visible : Visibility.Collapsed;
        AppOpsPanel.Visibility = tag == "app" ? Visibility.Visible : Visibility.Collapsed;
        if (tag == "dev")
        {
            DevPanel.Visibility = Visibility.Visible;
            LoadDevFields();
            ApplyDevLockState();
        }
        else
        {
            DevPanel.Visibility = Visibility.Collapsed;
        }
        CategoryTitleText.Text = CategoryTitles.TryGetValue(tag, out var title) ? Loc.T(title) : string.Empty;
    }
    private bool _languageLoading;
    /// <summary>Fills the language picker with native language names.</summary>
    private void BuildLanguageOptions()
    {
        _languageLoading = true;
        try
        {
            LanguageBox.Items.Clear();
            foreach (var language in Enum.GetValues<AppLanguage>())
            {
                LanguageBox.Items.Add(new ComboBoxItem
                {
                    Content = Loc.DisplayName(language),
                    Tag = Loc.CodeOf(language)
                });
            }
            LanguageBox.SelectedIndex = (int)Loc.Current;
        }
        finally
        {
            _languageLoading = false;
        }
    }
    private void LanguageBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_languageLoading) return;
        if (LanguageBox.SelectedItem is not ComboBoxItem { Tag: string code }) return;
        if (Loc.CodeOf(Loc.Current) == code) return;
        // Republishing the dictionary re-creates this page. Defer past the SelectionChanged
        // handler so the ComboBox finishes unwinding before its page is torn down.
        DispatcherQueue.TryEnqueue(() => App.ApplyLanguage(code));
    }
    private void HotkeyRecorderButton_GotFocus(object sender, RoutedEventArgs e)
    {
        _isRecordingHotkey = true;
        _recordingKeys.Clear();
        Vm.ShowHotkeyRecordingPrompt();
    }
    private void HotkeyRecorderButton_LostFocus(object sender, RoutedEventArgs e)
    {
        _isRecordingHotkey = false;
        _recordingKeys.Clear();
        Vm.RefreshHotkeyDisplay();
    }
    private void HotkeyRecorderButton_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (!_isRecordingHotkey) return;
        e.Handled = true;
        if (_recordingKeys.Count < 4) _recordingKeys.Add(e.Key);
        Vm.SetHotkeyFromKeys(_recordingKeys);
    }
    private void HotkeyRecorderButton_KeyUp(object sender, KeyRoutedEventArgs e)
    {
        if (!_isRecordingHotkey) return;
        e.Handled = true;
        _recordingKeys.Remove(e.Key);
    }
    private void InGameHotkeyRecorderButton_GotFocus(object sender, RoutedEventArgs e)
    {
        _isRecordingInGameHotkey = true;
        _recordingInGameKeys.Clear();
        Vm.ShowInGameHotkeyRecordingPrompt();
    }
    private void InGameHotkeyRecorderButton_LostFocus(object sender, RoutedEventArgs e)
    {
        _isRecordingInGameHotkey = false;
        _recordingInGameKeys.Clear();
        Vm.RefreshInGameHotkeyDisplay();
    }
    private void InGameHotkeyRecorderButton_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (!_isRecordingInGameHotkey) return;
        e.Handled = true;
        if (_recordingInGameKeys.Count < 4) _recordingInGameKeys.Add(e.Key);
        Vm.SetInGameHotkeyFromKeys(_recordingInGameKeys);
    }
    private void InGameHotkeyRecorderButton_KeyUp(object sender, KeyRoutedEventArgs e)
    {
        if (!_isRecordingInGameHotkey) return;
        e.Handled = true;
        _recordingInGameKeys.Remove(e.Key);
    }
    private async void CheckUpdateButton_Click(object sender, RoutedEventArgs e)
    {
        await App.Services.GetRequiredService<LauncherUpdateService>()
            .RunManualCheckAsync(Content.XamlRoot);
    }
    private async void CheckUpdaterUpdateButton_Click(object sender, RoutedEventArgs e)
    {
        await App.Services.GetRequiredService<UpdaterUpdateService>()
            .RunManualCheckAsync(Content.XamlRoot);
    }
    private readonly Dictionary<string, TextBox> _devTabBoxes = new();
    private void BuildDevTabNameBoxes()
    {
        if (_devTabBoxes.Count > 0) return;
        var items = DevSettingsService.TabLabelOrder;
        var rows = (items.Count + 1) / 2;
        DevTabNameGrid.RowDefinitions.Clear();
        for (var r = 0; r < rows; r++)
            DevTabNameGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var i = 0; i < items.Count; i++)
        {
            var tag = items[i].Key;
            var defaultName = Loc.TIn(items[i].Value, Loc.Current);
            var box = new TextBox
            {
                PlaceholderText = defaultName,
                Text = ""
            };
            ToolTipService.SetToolTip(box, Loc.Tf("Mặc định: {0}\nTag: {1}", defaultName, tag));
            _devTabBoxes[tag] = box;
            var label = new TextBlock
            {
                Text = defaultName,
                FontSize = 11,
                TextTrimming = Microsoft.UI.Xaml.TextTrimming.CharacterEllipsis,
                Foreground = ThemeService.GetBrush("AppTextSecondaryBrush")
            };
            var cell = new StackPanel { Spacing = 2 };
            cell.Children.Add(label);
            cell.Children.Add(box);
            Grid.SetColumn(cell, i % 2);
            Grid.SetRow(cell, i / 2);
            DevTabNameGrid.Children.Add(cell);
        }
    }
    private void DevResetTabNames_Click(object sender, RoutedEventArgs e)
    {
        foreach (var box in _devTabBoxes.Values) box.Text = "";
        DevSaveStatus.Text = Loc.T("Đã xóa hết tên riêng — bấm Lưu để áp dụng (mọi tab về tên mặc định).");
    }
    public void ApplyDevLockState()
    {
        var unlocked = DevSettingsService.Instance.Data.Unlocked;
        DevContent.Opacity = unlocked ? 1.0 : 0.14;
        DevContent.IsHitTestVisible = unlocked;
        DevLockOverlay.Visibility = unlocked ? Visibility.Collapsed : Visibility.Visible;
    }
    private void LoadDevFields()
    {
        var d = DevSettingsService.Instance.Data;
        BuildDevTabNameBoxes();
        var svc = DevSettingsService.Instance;
        foreach (var (tag, box) in _devTabBoxes)
            box.Text = svc.CustomTabLabel(tag, Loc.Current) ?? "";
        DevVersionBox.Text = d.VersionLabel;
        DevOrfixCheckBox.Text = d.OrfixCheckUrl;
        DevOrfixDownloadBox.Text = d.OrfixDownloadUrl;
        DevNoticeUrlBox.Text = d.ImportantNoticeUrl;
        DevEntityBorderSlider.Value = d.EntityIconBorderThickness;
        DevEntityColorBox.Text = d.EntityIconBorderColor;
        DevModItemBorderSlider.Value = d.ModItemBorderThickness;
        DevModItemColorBox.Text = d.ModItemBorderColor;
        DevIntervalSlider.Value = d.CheckInIntervalHours;
        DevIntervalValueText.Text = Loc.Tf("{0} giờ", d.CheckInIntervalHours);
        DevProfileRefreshSlider.Value = d.ProfileRefreshMinutes;
        DevProfileRefreshValueText.Text = Loc.Tf("{0} phút", d.ProfileRefreshMinutes);
        DevInventoryRefreshSlider.Value = d.InventoryRefreshHours;
        DevInventoryRefreshValueText.Text = Loc.Tf("{0} giờ", d.InventoryRefreshHours);
        DevBagRefreshSlider.Value = d.BagRefreshMinutes;
        DevBagRefreshValueText.Text = Loc.Tf("{0} phút", d.BagRefreshMinutes);
        DevSaveStatus.Text = "";
        DevKeyHint.Text = "";
        DevPathText.Text = Loc.Tf("Lưu tại: {0}", DevSettingsService.Instance.PrimaryPath);
    }
    private void DevUnlockButton_Click(object sender, RoutedEventArgs e) => TryUnlockDev();
    private void DevKeyBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Enter) return;
        e.Handled = true;
        TryUnlockDev();
    }
    private void TryUnlockDev()
    {
        if (DevSettingsService.Instance.TryUnlock(DevKeyBox.Password))
        {
            DevKeyBox.Password = "";
            DevKeyHint.Foreground = ThemeService.GetBrush("AppSuccessBrush");
            DevKeyHint.Text = Loc.T("✅ Đã mở khóa.");
            ApplyDevLockState();
        }
        else
        {
            DevKeyHint.Foreground = ThemeService.GetBrush("AppDangerBrush");
            DevKeyHint.Text = Loc.T("❌ Key không đúng — thử lại.");
        }
    }
    private void DevLockAgainButton_Click(object sender, RoutedEventArgs e)
    {
        DevSettingsService.Instance.Lock();
        ApplyDevLockState();
    }
    private void DevBorder_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (sender is not Slider s) return;
        var label = s.Name switch
        {
            "DevEntityBorderSlider" => DevEntityBorderValueText,
            "DevModItemBorderSlider" => DevModItemBorderValueText,
            _ => null
        };
        if (label is null) return;
        label.Text = $"{e.NewValue:0.#} px";
    }
    private void DevInterval_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (sender is not Slider s) return;
        var label = s.Name switch
        {
            "DevIntervalSlider" => DevIntervalValueText,
            "DevProfileRefreshSlider" => DevProfileRefreshValueText,
            "DevInventoryRefreshSlider" => DevInventoryRefreshValueText,
            "DevBagRefreshSlider" => DevBagRefreshValueText,
            _ => null
        };
        if (label is null) return;
        label.Text = s.Name is "DevProfileRefreshSlider" or "DevBagRefreshSlider"
            ? Loc.Tf("{0:0.#} phút", e.NewValue)
            : Loc.Tf("{0:0.#} giờ", e.NewValue);
    }
    private void DevColor_TextChanged(object sender, TextChangedEventArgs e)    {
        if (sender is not TextBox tb) return;
        Microsoft.UI.Xaml.Shapes.Rectangle? preview = tb.Name switch
        {
            "DevEntityColorBox" => DevEntityColorPreview,
            "DevModItemColorBox" => DevModItemColorPreview,
            _ => null
        };
        if (preview is null) return;
        preview.Fill = DevSettingsService.TryParseColor(tb.Text, out var color)
            ? new SolidColorBrush(color)
            : null;
    }
    private void SaveDevButton_Click(object sender, RoutedEventArgs e)
    {
        var svc = DevSettingsService.Instance;
        var d = svc.Data;
        d.VersionLabel = DevVersionBox.Text ?? "";
        d.OrfixCheckUrl = DevOrfixCheckBox.Text ?? "";
        d.OrfixDownloadUrl = DevOrfixDownloadBox.Text ?? "";
        d.ImportantNoticeUrl = DevNoticeUrlBox.Text ?? "";
        d.EntityIconBorderThickness = DevEntityBorderSlider.Value;
        d.EntityIconBorderColor = DevEntityColorBox.Text ?? "";
        d.ModItemBorderThickness = DevModItemBorderSlider.Value;
        d.ModItemBorderColor = DevModItemColorBox.Text ?? "";
        d.CheckInIntervalHours = (int)(DevIntervalSlider.Value + 0.5);
        d.ProfileRefreshMinutes = (int)(DevProfileRefreshSlider.Value + 0.5);
        d.InventoryRefreshHours = (int)(DevInventoryRefreshSlider.Value + 0.5);
        d.BagRefreshMinutes = (int)(DevBagRefreshSlider.Value + 0.5);
        var currentLanguage = Loc.Current;
        var names = new Dictionary<string, string>();
        foreach (var (tag, box) in _devTabBoxes)
        {
            var name = box.Text?.Trim() ?? "";
            if (name.Length > 0) names[tag] = name;
        }
        svc.SetCustomTabLabels(currentLanguage, names);
        svc.Save();
        if (App.MainWindow is MainWindow mainWindow)
        {
            mainWindow.ApplyDevVersion();
            mainWindow.ApplyDevTabLabels();
        }
        // Cỡ chữ 115% + độ đậm +1 bậc đã cố định trong FontScaleService → không
        // còn áp lại theo cấu hình khi bấm Lưu.
        DevPathText.Text = Loc.Tf("Lưu tại: {0}", svc.PrimaryPath);
        DevSaveStatus.Text = Loc.T("✅ Đã lưu. Mở lại tab Nhân vật / Vũ khí / Hiệu ứng để thấy viền mới; ") +
                             "chu kỳ điểm danh và chu kỳ làm mới tab Admin áp dụng cho lần chạy kế tiếp.";
    }
    private async void OpenOrfixCheck_Click(object sender, RoutedEventArgs e)
        => await OpenDevUrl(DevOrfixCheckBox.Text);
    private async void OpenOrfixDownload_Click(object sender, RoutedEventArgs e)
        => await OpenDevUrl(DevOrfixDownloadBox.Text);
    private async void OpenNoticeUrl_Click(object sender, RoutedEventArgs e)
        => await OpenDevUrl(DevNoticeUrlBox.Text);
    private async void CheckNoticeContent_Click(object sender, RoutedEventArgs e)
    {
        var url = DevNoticeUrlBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(url)
            || !Uri.TryCreate(url, UriKind.Absolute, out var parsed)
            || (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps))
            url = DevSettingsService.Instance.Data.ImportantNoticeUrl;
        var content = await ImportantNoticeService.FetchUrlAsync(url);
        var text = string.IsNullOrEmpty(content)
            ? "(File TRỐNG hoặc không tải được — launcher sẽ KHÔNG hiện thông báo.)"
            : content;
        var preview = new TextBlock { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxWidth = 460 };
        var dialog = new ContentDialog
        {
            XamlRoot = this.XamlRoot,
            Title = Loc.T("📋 Nội dung file THÔNG BÁO hiện tại"),
            Content = new ScrollViewer { Content = preview, MaxHeight = 360, Margin = new Thickness(0, 4, 0, 0) },
            CloseButtonText = Loc.T("Đóng"),
            DefaultButton = ContentDialogButton.Close
        };
        ThemeService.StyleDialog(dialog);
        await dialog.ShowAsync();
    }
    private static async System.Threading.Tasks.Task OpenDevUrl(string? url)
    {
        url = url?.Trim();
        if (string.IsNullOrEmpty(url)) return;
        if (!System.Uri.TryCreate(url, System.UriKind.Absolute, out var uri)) return;
        if (uri.Scheme != System.Uri.UriSchemeHttp && uri.Scheme != System.Uri.UriSchemeHttps) return;
        try { await Windows.System.Launcher.LaunchUriAsync(uri); }
        catch {   }
    }
}
