using HoYoLauncherModsWinUI.Models.Plugins;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using System.Diagnostics;

namespace Live2DPlugin;

/// <summary>
/// Plugin Live2D độc lập. Toàn bộ runtime (AlyaPet + Cubism Core) và thư viện
/// model nằm trong thư mục plugin, không đụng vào thư mục cài của launcher.
/// </summary>
public sealed class Live2DEntry : ILauncherPlugin
{
    private IPluginHost? _host;
    private DispatcherQueue? _uiQueue;
    private Live2DBotSettings _settings = new();
    private string _settingsPath = "";
    private Live2DModelLibrary? _library;
    private Live2DPetController? _pet;

    private ComboBox? _modelCombo;
    private TextBlock? _statusText;
    private TextBlock? _stateText;
    private ProgressRing? _busyRing;
    private Button? _applyButton;
    private Button? _stopButton;
    private Slider? _scaleSlider;
    private Slider? _xSlider;
    private Slider? _ySlider;
    private TextBlock? _scaleLabel;
    private TextBlock? _xLabel;
    private TextBlock? _yLabel;
    private ToggleSwitch? _swayToggle;
    private ToggleSwitch? _mouseToggle;
    private ToggleSwitch? _keysToggle;
    private ToggleSwitch? _clickToggle;
    private ToggleSwitch? _perfToggle;
    private ToggleSwitch? _autoToggle;

    private List<Live2DBotModel> _items = new();
    private bool _loadingUi;

    public void OnLoad(IPluginHost host)
    {
        _host = host;
        _uiQueue = DispatcherQueue.GetForCurrentThread();
        _settingsPath = Path.Combine(host.PluginDataPath, "settings.json");
        _settings = SettingsStore.Load(_settingsPath);

        var log = new Action<string>(message => host.Log(message));
        _library = new Live2DModelLibrary(Path.Combine(host.PluginDataPath, "Live2DBots"), log);
        _pet = new Live2DPetController(Path.Combine(host.PluginDataPath, "Live2DPet"), log);

        try
        {
            host.RegisterTab("AI Live 2D Bot", BuildPage());
        }
        catch (Exception ex)
        {
            host.Log($"Live2D/RegisterTab: {ex}");
        }

        // Tự bật lại overlay lúc mở launcher nếu người dùng đã bật tuỳ chọn.
        // Lỗi chỉ ghi log, không được làm launcher crash lúc boot.
        if (_settings.AutoStartOnLaunch)
        {
            try
            {
                var model = _library.GetActive(_settings);
                if (model is not null && _pet.IsAvailable)
                {
                    _pet.Start(model, _settings);
                    host.Log($"Live2D/AutoStart: {model.Name}");
                }
                else
                {
                    host.Log("Live2D/AutoStart: bỏ qua — không có model hợp lệ hoặc thiếu runtime.");
                }
            }
            catch (Exception ex)
            {
                host.Log($"Live2D/AutoStart: {ex}");
            }
        }
    }

    public void OnUnload()
    {
        SaveSettings();
        _pet?.Dispose();
        _pet = null;
    }

    private UIElement BuildPage()
    {
        var scroll = new ScrollViewer
        {
            VerticalScrollMode = ScrollMode.Enabled,
            HorizontalScrollMode = ScrollMode.Disabled,
            Padding = new Thickness(18)
        };
        scroll.Loaded += (_, _) => _uiQueue ??= DispatcherQueue.GetForCurrentThread();

        var root = new StackPanel { Spacing = 12 };
        scroll.Content = root;

        var header = new Grid { ColumnSpacing = 12 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.Children.Add(NewText("AI LIVE 2D BOT", 20, true));
        _stateText = NewText("Overlay đang tắt", 12);
        Grid.SetColumn(_stateText, 1);
        _stateText.HorizontalAlignment = HorizontalAlignment.Right;
        _stateText.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(_stateText);
        root.Children.Add(Card(header));
        root.Children.Add(NewText(
            "Nhập nhân vật Live2D dạng .zip/.7z/.rar, rồi chỉnh vị trí và tỉ lệ trên lớp phủ trong suốt. "
            + "Runtime AlyaPet nằm ngay trong thư mục plugin, hoạt động độc lập với launcher.", 13));

        // --- Thư viện ---
        var library = new StackPanel { Spacing = 8 };
        library.Children.Add(NewText("Thư viện nhân vật", 15, true));
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var importButton = new Button { Content = "Nhập model (.zip/.7z/.rar)" };
        importButton.Click += ImportButton_Click;
        row.Children.Add(importButton);

        _modelCombo = new ComboBox
        {
            PlaceholderText = "Chưa có nhân vật nào",
            MinWidth = 220,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        _modelCombo.SelectionChanged += ModelCombo_SelectionChanged;
        row.Children.Add(_modelCombo);

        _applyButton = new Button { Content = "Bật / Áp dụng", IsEnabled = false };
        _applyButton.Click += ApplyButton_Click;
        row.Children.Add(_applyButton);

        _stopButton = new Button { Content = "Tắt overlay", IsEnabled = false };
        _stopButton.Click += (_, _) =>
        {
            SaveCurrentSettings();
            _pet?.Stop();
            UpdateStateOnly();
            _host?.ShowToast("Đã tắt overlay.");
        };
        row.Children.Add(_stopButton);
        library.Children.Add(row);

        var statusRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        _statusText = NewText("", 12);
        _statusText.TextWrapping = TextWrapping.Wrap;
        _statusText.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(_statusText, 0);
        var statusHost = new Grid();
        statusHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        statusHost.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        statusHost.Children.Add(_statusText);
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        _busyRing = new ProgressRing { Width = 18, Height = 18, IsActive = false };
        right.Children.Add(_busyRing);
        var openFolder = new Button { Content = "Mở thư mục" };
        openFolder.Click += (_, _) =>
        {
            if (_library is null) return;
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_library.LibraryRoot}\"")
                { UseShellExecute = true });
            }
            catch (Exception ex) { _statusText.Text = ex.Message; }
        };
        right.Children.Add(openFolder);
        Grid.SetColumn(right, 1);
        statusHost.Children.Add(right);
        library.Children.Add(statusHost);
        root.Children.Add(Card(library));

        // --- Vị trí / kích thước ---
        var geometry = new StackPanel { Spacing = 10 };
        geometry.Children.Add(NewText("Vị trí và kích thước", 15, true));
        (_scaleSlider, _scaleLabel) = AddSlider(geometry, "Tỉ lệ", "0% ẩn · 100% đầy màn hình", 45);
        (_xSlider, _xLabel) = AddSlider(geometry, "Vị trí ngang (X)", "", 72);
        (_ySlider, _yLabel) = AddSlider(geometry, "Vị trí dọc (Y)", "", 22);
        root.Children.Add(Card(geometry));

        // --- Hành vi ---
        var behavior = new StackPanel { Spacing = 10 };
        behavior.Children.Add(NewText("Hành vi", 15, true));
        _swayToggle = AddToggle(behavior, "Lắc lư nhẹ", true);
        _mouseToggle = AddToggle(behavior, "Theo chuột", true);
        _keysToggle = AddToggle(behavior, "Phản ứng A/D/S/W", true);
        _clickToggle = AddToggle(behavior, "Xuyên chuột", true);
        _perfToggle = AddToggle(behavior, "Tiết kiệm GPU (30 FPS)", false);
        _autoToggle = AddToggle(behavior, "Tự bật khi mở Launcher", false);
        behavior.Children.Add(NewText(
            "Runtime được khởi động như một tiến trình riêng: launcher có tắt thì overlay vẫn chạy. "
            + "Tuỳ chọn tự bật được lưu trong settings.json của plugin.", 12));
        root.Children.Add(Card(behavior));

        WireDynamicEvents();
        RefreshUi();
        return scroll;
    }

    private static Border Card(UIElement child) => new()
    {
        Padding = new Thickness(14),
        Child = child
    };

    private static TextBlock NewText(string text, double size = 13, bool bold = false) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = bold ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
        TextWrapping = TextWrapping.Wrap
    };

    private static (Slider, TextBlock) AddSlider(StackPanel parent, string label, string hint, double value)
    {
        var row = new Grid { ColumnSpacing = 12 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
        var title = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        title.Children.Add(NewText(label, 12.5));
        if (!string.IsNullOrEmpty(hint)) title.Children.Add(NewText(hint, 11));
        row.Children.Add(title);

        var slider = new Slider
        {
            Minimum = 0, Maximum = 100, TickFrequency = 1, StepFrequency = 1,
            Value = value, VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(slider, 1);
        row.Children.Add(slider);

        var valueText = NewText($"{value:0}%", 12);
        valueText.HorizontalAlignment = HorizontalAlignment.Right;
        valueText.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(valueText, 2);
        row.Children.Add(valueText);
        parent.Children.Add(row);
        return (slider, valueText);
    }

    private static ToggleSwitch AddToggle(StackPanel parent, string header, bool on)
    {
        var toggle = new ToggleSwitch
        {
            Header = header,
            IsOn = on,
            OnContent = "Bật",
            OffContent = "Tắt"
        };
        parent.Children.Add(toggle);
        return toggle;
    }

    private void WireDynamicEvents()
    {
        // Gắn sau khi RefreshUi đã đặt giá trị để không ghi nhầm trong lúc load.
        _scaleSlider!.ValueChanged += Slider_ValueChanged;
        _xSlider!.ValueChanged += Slider_ValueChanged;
        _ySlider!.ValueChanged += Slider_ValueChanged;
        foreach (var toggle in new[] { _swayToggle, _mouseToggle, _keysToggle,
                                      _clickToggle, _perfToggle, _autoToggle })
            toggle!.Toggled += Toggle_Toggled;
    }

    private void RefreshUi()
    {
        if (_library is null) return;
        _loadingUi = true;
        try
        {
            _items = _library.GetModels();
            _modelCombo!.ItemsSource = _items;
            var active = _library.GetActive(_settings);
            var index = active is null ? -1 : _items.FindIndex(m => m.Id == active.Id);
            _modelCombo.SelectedIndex = index >= 0 ? index : (_items.Count > 0 ? 0 : -1);

            _scaleSlider!.Value = Math.Clamp(_settings.ScalePercent, 0, 100);
            _xSlider!.Value = Math.Clamp(_settings.PositionXPercent, 0, 100);
            _ySlider!.Value = Math.Clamp(_settings.PositionYPercent, 0, 100);
            _swayToggle!.IsOn = _settings.SwayEnabled;
            _mouseToggle!.IsOn = _settings.MouseFollowEnabled;
            _keysToggle!.IsOn = _settings.KeyReactionEnabled;
            _clickToggle!.IsOn = _settings.ClickThrough;
            _perfToggle!.IsOn = _settings.PerformanceMode;
            _autoToggle!.IsOn = _settings.AutoStartOnLaunch;

            UpdateValueLabels();
            UpdateStateOnly();
            _statusText!.Text = _items.Count == 0
                ? "Chưa có nhân vật. Chọn file zip chứa .model3.json để bắt đầu."
                : $"Đã có {_items.Count} nhân vật trong thư viện plugin.";
        }
        finally
        {
            _loadingUi = false;
        }
    }

    private void UpdateValueLabels()
    {
        if (_scaleLabel is null) return;
        _scaleLabel.Text = $"{_scaleSlider!.Value:0}%";
        _xLabel!.Text = $"{_xSlider!.Value:0}%";
        _yLabel!.Text = $"{_ySlider!.Value:0}%";
    }

    private void UpdateStateOnly()
    {
        if (_stateText is null || _pet is null) return;
        var running = _pet.IsRunning;
        _stateText.Text = running ? "Overlay đang chạy" : "Overlay đang tắt";
        _applyButton!.IsEnabled = _modelCombo?.SelectedItem is not null;
        _stopButton!.IsEnabled = running;
        if (!_pet.HasCubismCore)
            _statusText!.Text = "Thiếu Live2DCubismCore.dll trong Live2DPet của plugin — overlay sẽ không ra hình.";
    }

    private async void ImportButton_Click(object sender, RoutedEventArgs e)
    {
        var path = await NativeFilePicker.PickModelArchiveAsync();
        if (string.IsNullOrWhiteSpace(path) || _library is null) return;

        _busyRing!.IsActive = true;
        try
        {
            var model = await Task.Run(() => _library.ImportArchive(path, message =>
                _uiQueue?.TryEnqueue(() => _statusText!.Text = message)));
            RefreshUi();
            _host?.ShowToast($"Đã nhập nhân vật: {model.Name}");
        }
        catch (Exception ex)
        {
            _host?.Log($"Live2D/Import: {ex}");
            _statusText!.Text = ex.Message;
            _host?.ShowToast(ex.Message);
        }
        finally
        {
            _busyRing.IsActive = false;
        }
    }

    private void ModelCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi || _library is null) return;
        if (_modelCombo?.SelectedItem is not Live2DBotModel model) return;
        _settings.ActiveModelId = model.Id;
        SaveSettings();
        if (_pet?.IsRunning == true)
        {
            try { _pet.Start(model, _settings); }
            catch (Exception ex) { _host?.Log($"Live2D/SwitchModel: {ex}"); }
        }
        UpdateStateOnly();
    }

    private void ApplyButton_Click(object sender, RoutedEventArgs e)
    {
        if (_modelCombo?.SelectedItem is not Live2DBotModel model || _pet is null)
        {
            _host?.ShowToast("Vui lòng nhập hoặc chọn nhân vật trước.");
            return;
        }
        SaveCurrentSettings();
        try
        {
            if (!_pet.IsAvailable)
                throw new InvalidOperationException("Thiếu AlyaPet.exe hoặc Live2DCubismCore.dll trong thư mục Live2DPet của plugin.");
            _pet.Start(model, _settings);
            _statusText!.Text = "Đang chạy renderer C# native (AlyaPet).";
            _host?.ShowToast("AI Live 2D Bot đang chạy trên lớp phủ trong suốt.");
        }
        catch (Exception ex)
        {
            _host?.Log($"Live2D/Start: {ex}");
            _statusText!.Text = ex.Message;
            _host?.ShowToast(ex.Message);
        }
        finally
        {
            UpdateStateOnly();
        }
    }

    private void Slider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        UpdateValueLabels();
        if (_loadingUi) return;
        ApplyLiveSettings();
    }

    private void Toggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loadingUi) return;
        ApplyLiveSettings();
    }

    private void ApplyLiveSettings()
    {
        var settings = BuildSettings();
        SaveSettings(settings);
        try { _pet?.ApplySettings(settings); }
        catch (Exception ex) { _host?.Log($"Live2D/ApplySettings: {ex}"); }
    }

    private Live2DBotSettings BuildSettings() => new()
    {
        ActiveModelId = (_modelCombo?.SelectedItem as Live2DBotModel)?.Id ?? _settings.ActiveModelId,
        ScalePercent = _scaleSlider?.Value ?? _settings.ScalePercent,
        PositionXPercent = _xSlider?.Value ?? _settings.PositionXPercent,
        PositionYPercent = _ySlider?.Value ?? _settings.PositionYPercent,
        SwayEnabled = _swayToggle?.IsOn ?? _settings.SwayEnabled,
        MouseFollowEnabled = _mouseToggle?.IsOn ?? _settings.MouseFollowEnabled,
        KeyReactionEnabled = _keysToggle?.IsOn ?? _settings.KeyReactionEnabled,
        ClickThrough = _clickToggle?.IsOn ?? _settings.ClickThrough,
        PerformanceMode = _perfToggle?.IsOn ?? _settings.PerformanceMode,
        AutoStartOnLaunch = _autoToggle?.IsOn ?? _settings.AutoStartOnLaunch
    };

    private void SaveCurrentSettings() => SaveSettings(BuildSettings());

    private void SaveSettings(Live2DBotSettings settings)
    {
        _settings = settings.Clone();
        SettingsStore.Save(_settingsPath, _settings);
    }

    private void SaveSettings() => SettingsStore.Save(_settingsPath, _settings);
}
