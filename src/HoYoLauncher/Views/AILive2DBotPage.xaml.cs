using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using HoYoLauncherModsWinUI.Models;
using HoYoLauncherModsWinUI.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace HoYoLauncherModsWinUI.Views;

public sealed partial class AILive2DBotPage : Page, ICachedPage
{
    private readonly Live2DBotService _models = App.Services.GetRequiredService<Live2DBotService>();
    private readonly Live2DOverlayService _overlay = App.Services.GetRequiredService<Live2DOverlayService>();
    private readonly PickerService _picker = App.Services.GetRequiredService<PickerService>();
    private readonly AppStateService _state = App.Services.GetRequiredService<AppStateService>();
    private readonly ToastService _toast = App.Services.GetRequiredService<ToastService>();
    private List<Live2DBotModel> _items = new();
    private bool _loadingUi;

    public AILive2DBotPage()
    {
        InitializeComponent();
        Loaded += (_, _) => RefreshModels();
    }

    public void Activate(object? parameter) => RefreshModels();
    public void Deactivate() { }

    private Live2DBotModel? SelectedModel => ModelCombo.SelectedItem as Live2DBotModel;

    private void RefreshModels()
    {
        _loadingUi = true;
        try
        {
            _items = _models.GetModels();
            ModelCombo.ItemsSource = _items;
            ModelCombo.DisplayMemberPath = nameof(Live2DBotModel.Name);

            var active = _models.GetActiveModel();
            var index = active is null ? -1 : _items.FindIndex(m => m.Id == active.Id);
            ModelCombo.SelectedIndex = index >= 0
                ? index
                : (_items.Count > 0 ? 0 : -1);

            var s = _state.Database.Settings.Live2DBot;
            ScaleSlider.Value = Math.Clamp(s.ScalePercent, 0, 100);
            XSlider.Value = Math.Clamp(s.PositionXPercent, 0, 100);
            YSlider.Value = Math.Clamp(s.PositionYPercent, 0, 100);
            SwayToggle.IsOn = s.SwayEnabled;
            MouseToggle.IsOn = s.MouseFollowEnabled;
            KeyToggle.IsOn = s.KeyReactionEnabled;
            ClickThroughToggle.IsOn = s.ClickThrough;
            PerformanceToggle.IsOn = s.PerformanceMode;
            AutoStartToggle.IsOn = s.AutoStartOnLaunch;

            UpdateValueLabels();
            UpdateButtons();
            StatusBlock.Text = _items.Count == 0
                ? "Chưa có nhân vật. Chọn file zip chứa .model3.json để bắt đầu."
                : $"Đã có {_items.Count} nhân vật trong thư viện.";
        }
        finally
        {
            _loadingUi = false;
        }
    }

    private void UpdateButtons()
    {
        var hasModel = SelectedModel is not null;
        ApplyButton.IsEnabled = hasModel;
        StopButton.IsEnabled = _overlay.IsRunning;
        StateText.Text = _overlay.IsRunning ? Loc.T("Overlay đang chạy") : Loc.T("Overlay đang tắt");
        if (!hasModel) StatusBlock.Text = "Chưa có nhân vật. Chọn file zip chứa .model3.json để bắt đầu.";
        else if (_overlay.NativePetMissingCore)
            StatusBlock.Text =
                "Bản pet C# đã sẵn sàng nhưng thiếu Live2DCubismCore.dll — chép file này " +
                "(tải từ trang Live2D, bản x86_64) vào thư mục publish để chuyển sang bản nhẹ hơn Electron.";
    }

    private void UpdateValueLabels()
    {
        ScaleValueText.Text = $"{ScaleSlider.Value:0}%";
        XValueText.Text = $"{XSlider.Value:0}%";
        YValueText.Text = $"{YSlider.Value:0}%";
    }

    private async void ImportButton_Click(object sender, RoutedEventArgs e)
    {
        var zipPath = await _picker.PickFileAsync(App.MainWindow, ".zip", ".7z", ".rar");
        if (string.IsNullOrWhiteSpace(zipPath)) return;

        BusyRing.IsActive = true;
        ImportButton.IsEnabled = false;
        try
        {
            var model = await Task.Run(() => _models.ImportZip(zipPath, message =>
                DispatcherQueue.TryEnqueue(() => StatusBlock.Text = message)));
            RefreshModels();
            _toast.Show($"Đã nhập nhân vật: {model.Name}");
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("AILive2DBot/Import", ex);
            StatusBlock.Text = ex.Message;
            _toast.Show(ex.Message, isError: true);
        }
        finally
        {
            BusyRing.IsActive = false;
            ImportButton.IsEnabled = true;
            UpdateButtons();
        }
    }

    private void ModelCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi) return;
        var model = SelectedModel;
        if (model is null) return;
        _models.SetActiveModel(model);
        if (_overlay.IsRunning) _overlay.SetModel(model);
        UpdateButtons();
    }

    private void ApplyButton_Click(object sender, RoutedEventArgs e)
    {
        var model = SelectedModel;
        if (model is null)
        {
            _toast.Show("Vui lòng nhập hoặc chọn một nhân vật trước.", isError: true);
            return;
        }

        var settings = BuildSettings();
        SaveSettings(settings);

        try
        {
            if (_overlay.IsRunning)
            {
                _overlay.SetModel(model);
                _overlay.ApplySettings(settings);
            }
            else
            {
                _overlay.Start(model, settings);
            }
            StatusBlock.Text = $"Đang chạy runtime {_overlay.RendererName}";
            _toast.Show("AI Live 2D Bot đang chạy trên lớp phủ trong suốt.");
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("AILive2DBot/Start", ex);
            StatusBlock.Text = ex.Message;
            _toast.Show(ex.Message, isError: true);
        }
        finally
        {
            UpdateButtons();
        }
    }

    private void StopButton_Click(object sender, RoutedEventArgs e)
    {
        SaveCurrentSettings();
        _overlay.Stop();
        UpdateButtons();
        _toast.Show("Đã tắt overlay.");
    }

    private void ScaleSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        UpdateValueLabels();
        if (_loadingUi) return;
        var settings = BuildSettings();
        if (_overlay.IsRunning) _overlay.ApplySettings(settings);
        SaveSettings(settings); // lưu ngay — đóng launcher không được mất vị trí/tỉ lệ
    }

    private void PositionSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        UpdateValueLabels();
        if (_loadingUi) return;
        var settings = BuildSettings();
        if (_overlay.IsRunning) _overlay.ApplySettings(settings);
        SaveSettings(settings);
    }

    private void BehaviorToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loadingUi) return;
        var settings = BuildSettings();
        if (_overlay.IsRunning) _overlay.ApplySettings(settings);
        SaveSettings(settings);
    }

    private void OpenFolderButton_Click(object sender, RoutedEventArgs e)
    {
        var shell = App.Services.GetRequiredService<ShellUtilityService>();
        if (!shell.OpenFolder(_models.LibraryRoot))
            _toast.Show("Không mở được thư mục thư viện Live2D.", isError: true);
    }

    private Live2DBotSettings BuildSettings()
    {
        var s = _state.Database.Settings.Live2DBot.Clone();
        s.ActiveModelId = SelectedModel?.Id ?? s.ActiveModelId;
        s.ScalePercent = ScaleSlider.Value;
        s.PositionXPercent = XSlider.Value;
        s.PositionYPercent = YSlider.Value;
        s.SwayEnabled = SwayToggle.IsOn;
        s.MouseFollowEnabled = MouseToggle.IsOn;
        s.KeyReactionEnabled = KeyToggle.IsOn;
        s.ClickThrough = ClickThroughToggle.IsOn;
        s.PerformanceMode = PerformanceToggle.IsOn;
        s.AutoStartOnLaunch = AutoStartToggle.IsOn;
        return s;
    }

    private void SaveCurrentSettings() => SaveSettings(BuildSettings());

    private void SaveSettings(Live2DBotSettings settings)
    {
        _state.Database.Settings.Live2DBot = settings;
        _state.SaveDatabase();
    }
}
