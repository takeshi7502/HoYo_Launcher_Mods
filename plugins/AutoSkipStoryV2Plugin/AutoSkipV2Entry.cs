using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using HoYoLauncherModsWinUI.Models.Plugins;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace AutoSkipStoryV2Plugin;

/// <summary>
/// Plugin Auto Skip Cốt Truyện V2 — thay thế bản tích hợp trong launcher.
/// Template có thể hiệu chỉnh ngoài; gỡ lỗi xem điểm từng vùng chụp.
/// </summary>
public sealed class AutoSkipV2Entry : ILauncherPlugin
{
    private IPluginHost? _host;
    private DispatcherQueue? _ui;
    private V2Settings _settings = new();
    private string _settingsPath = "";
    private AutoSkipRunner? _runner;
    private TemplateStore? _templates;
    private Timer? _hotkeyTimer;
    private bool _hotkeyHeld;
    private bool _calibrating;
    private bool? _lastRunnerRunning;

    private TextBlock? _stateText;
    private TextBlock? _detailText;
    private Button? _toggleButton;
    private Slider? _intervalSlider;
    private Slider? _jitterSlider;
    private Slider? _thresholdSlider;
    private TextBlock? _intervalLabel;
    private TextBlock? _jitterLabel;
    private TextBlock? _thresholdLabel;
    private ComboBox? _hotkeyCombo;
    private Button? _customKeyButton;
    private TextBlock? _customKeyLabel;
    private bool _customCapturing;
    private long _customCaptureDeadline;
    private int _customLastVk;
    private TextBlock? _debugIcons;
    private TextBlock? _debugHp;
    private TextBlock? _templateSource;
    private ComboBox? _optionCombo;
    private TextBlock? _beforeClickLabel;
    private TextBlock? _afterChooseLabel;
    private TextBlock? _voiceWaitLabel;
    private Slider? _beforeClickSlider;
    private Slider? _afterChooseSlider;
    private Slider? _voiceWaitSlider;
    private CheckBox? _autoPickCheck;
    private CheckBox? _loadingGuardCheck;
    private ComboBox? _pickKeyCombo;
    private ComboBox? _clickModeCombo;
    private bool _loading;

    private static readonly int[] PickVks = { 0x46, 0x45, 0x47, 0x20 }; // F, E, G, Space

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    private const int VkShift = 0x10, VkControl = 0x11, VkMenu = 0x12, VkS = 0x53, VkF12 = 0x7B;
    private const int HotkeyCustom = 3, HotkeyOff = 4;

    // Phím có thể gán: 0-9, A-Z, F1-F12 và vài phím dấu câu thông dụng.
    private static readonly int[] CaptureVks = Enumerable.Range(0x30, 0x2B)
        .Concat(Enumerable.Range(0x70, 0x0C))
        .Concat(new[] { 0xBD, 0xBB, 0xBC, 0xBE, 0xC0, 0xDB, 0xDD, 0xDC, 0xDE, 0x20 })
        .ToArray();

    public void OnLoad(IPluginHost host)
    {
        _host = host;
        _ui = DispatcherQueue.GetForCurrentThread();
        _settingsPath = Path.Combine(host.PluginDataPath, "settings.json");
        _settings = V2Settings.Load(_settingsPath);
        _templates = new TemplateStore(host.PluginDataPath);
        var templateState = _templates.HasExternal ? "đã nạp" : "không có — dùng bản nhúng";
        host.Log("AutoSkipV2: template ngoài " + templateState + ".");

        _runner = new AutoSkipRunner(host.GameExePath, _settings,
            message => host.Log("AutoSkipV2: " + message),
            (state, detail) => _ui?.TryEnqueue(() =>
            {
                if (_stateText is not null) _stateText.Text = state;
                if (_detailText is not null) _detailText.Text = detail;
            }),
            d => _ui?.TryEnqueue(() =>
            {
                if (_debugIcons is not null)
                    _debugIcons.Text = $"Play {d.PlayScore:0.00}   Pause {d.PauseScore:0.00}   " +
                                       $"List {d.ListScore:0.00}   Pencil {d.PencilScore:0.00}   " +
                                       $"Speaker {d.SpeakerScore:0.00}";
                if (_debugHp is not null)
                {
                    var hpState = d.HasHpBar
                        ? "Thanh máu: CÓ → ngoài cốt truyện (không bấm)"
                        : d.InStory
                            ? "Thanh máu: KHÔNG → trong cốt truyện (được bấm)"
                            : "Thanh máu: KHÔNG → chưa khớp tầng 1";
                    _debugHp.Text = hpState + " | kết luận: " + d.InStory;
                }
            }), autoStopped: () =>
            {
                _ui?.TryEnqueue(RefreshUi);
                _host.ShowToast("Auto Skip V2: đã tự tắt vì game chưa bật / đã đóng.");
            }, clickModeChanged: mode => _ui?.TryEnqueue(() =>
            {
                // Runner tự chuyển PostMessage → chuột thật. Phải ghi xuống file và
                // cập nhật combo, nếu không người dùng thấy sai và lần sau lại lỗi.
                _settings.ClickMode = mode;
                _settings.Save(_settingsPath);
                RefreshUi();
                _host.ShowToast("Auto Skip V2: game không nhận bấm nền — đã chuyển sang chuột thật.");
            }));

        try
        {
            host.RegisterTab("Auto Skip Cốt Truyện V2", BuildPage());
        }
        catch (Exception ex)
        {
            host.Log("AutoSkipV2/RegisterTab: " + ex);
        }

        _hotkeyTimer = new Timer(_ => PollHotkey(), null, TimeSpan.FromMilliseconds(80),
            TimeSpan.FromMilliseconds(80));
    }

    public void OnUnload()
    {
        _hotkeyTimer?.Dispose();
        _hotkeyTimer = null;
        _runner?.Stop();
        _runner?.Dispose();
        _runner = null;
        _settings.Save(_settingsPath);
    }

    private void PollHotkey()
    {
        try
        {
            // Runner có thể tự tắt khi mất game; đồng bộ lại nút trong vòng 80ms.
            var running = _runner?.IsRunning == true;
            if (running != _lastRunnerRunning)
            {
                _lastRunnerRunning = running;
                _ui?.TryEnqueue(RefreshUi);
            }

            if (_customCapturing)
            {
                CaptureCustomKey();
                return;
            }

            var preset = _settings.HotkeyPreset;
            bool down = preset switch
            {
                0 or 1 => KeyDown(VkControl) && KeyDown(VkMenu) &&
                          (preset == 0 || KeyDown(VkShift)) && KeyDown(VkS),
                2 => KeyDown(VkControl) && KeyDown(VkMenu) && KeyDown(VkF12),
                HotkeyCustom => (!_settings.CustomCtrl || KeyDown(VkControl)) &&
                                (!_settings.CustomAlt || KeyDown(VkMenu)) &&
                                (!_settings.CustomShift || KeyDown(VkShift)) &&
                                KeyDown(_settings.CustomMainVk),
                _ => false
            };
            if (down && !_hotkeyHeld) _ui?.TryEnqueue(Toggle);
            _hotkeyHeld = down;
        }
        catch { }
    }

    private void CaptureCustomKey()
    {
        if (Environment.TickCount64 > _customCaptureDeadline)
        {
            _customCapturing = false;
            SetStatus("Hết giờ gán phím", "Chưa gán; bấm lại nút để thử.");
            _ui?.TryEnqueue(RefreshUi);
            return;
        }

        int? hit = null;
        foreach (var vk in CaptureVks)
            if (KeyDown(vk)) { hit = vk; break; }
        if (hit is null) { _customLastVk = 0; return; }
        if (hit == _customLastVk) return;
        _customLastVk = hit.Value;

        var ctrl = KeyDown(VkControl);
        var alt = KeyDown(VkMenu);
        var shift = KeyDown(VkShift);
        var isFunc = hit.Value is >= 0x70 and <= 0x87;
        if (!ctrl && !alt && !shift && !isFunc)
        {
            SetStatus("Cần phím Modifier", "Nhấn kèm Ctrl / Alt / Shift, hoặc dùng riêng F1–F12.");
            return;
        }

        _settings.CustomCtrl = ctrl;
        _settings.CustomAlt = alt;
        _settings.CustomShift = shift;
        _settings.CustomMainVk = hit.Value;
        _settings.Save(_settingsPath);
        _customCapturing = false;
        var text = CustomHotkeyText();
        _ui?.TryEnqueue(() =>
        {
            RefreshUi();
            SetStatus("Đã gán phím tắt", text);
        });
        _host?.ShowToast("Auto Skip V2: phím tắt = " + text);
    }

    private static bool KeyDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    private void Toggle()
    {
        if (_runner is null) return;
        if (_runner.IsRunning) _runner.Stop("Đã tắt bằng phím tắt.");
        else _runner.Start();
        RefreshUi();
    }

    private UIElement BuildPage()
    {
        var scroll = new ScrollViewer
        {
            VerticalScrollMode = ScrollMode.Enabled,
            HorizontalScrollMode = ScrollMode.Disabled,
            Padding = new Thickness(18)
        };
        var root = new StackPanel { Spacing = 12 };
        scroll.Content = root;

        var header = new Grid { ColumnSpacing = 12 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.Children.Add(Text("AUTO SKIP CỐT TRUYỆN V2", 20, true));
        _stateText = Text("Đang tắt", 13);
        Grid.SetColumn(_stateText, 1);
        _stateText.HorizontalAlignment = HorizontalAlignment.Right;
        _stateText.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(_stateText);
        root.Children.Add(Card(header));

        root.Children.Add(Card(new StackPanel
        {
            Spacing = 8,
            Children =
            {
                Text("Logic 2 tầng (khác bản cũ)", 14, true),
                Text("Tầng 1 — so khớp ảnh thanh điều khiển góc trên trái: nút Play/Tự động hoặc Pause/Đang phát, cộng thêm ít nhất một nút tròn List/Pencil/Speaker. Không dùng màu nền.", 12),
                Text("Tầng 2 — kiểm tra thanh máu nhân vật. Có máu → chắc chắn ngoài cốt truyện, KHÔNG bấm. Không có máu + khớp tầng 1 → đang cốt truyện, tự bấm.", 12),
                Text("Chỉ chụp riêng 4 vùng nhỏ (điều khiển, thanh máu, chấm bỏ qua, dãy lựa chọn) — không đọc toàn màn. Co ảnh theo chiều cao, neo góc trái/đáy nên 21:9 và 16:10 vẫn khớp.", 12)
            }
        }));

        _toggleButton = new Button
        {
            Content = "▶️ Bật Auto Skip V2",
            Style = LgStyle("LgPillButton"),
            HorizontalAlignment = HorizontalAlignment.Left,
            MinWidth = 220
        };
        _toggleButton.Click += (_, _) => Toggle();
        _detailText = Text("Chưa quét", 12);
        var action = new StackPanel { Spacing = 8 };
        action.Children.Add(_toggleButton);
        action.Children.Add(_detailText);
        root.Children.Add(Card(action));

        _intervalSlider = Slider(50, 3000, 10, _settings.IntervalMs);
        _jitterSlider = Slider(0, 200, 10, _settings.JitterMaxMs);
        _thresholdSlider = new Slider
        {
            Minimum = 60, Maximum = 99, StepFrequency = 1,
            Value = Math.Round(_settings.MatchThreshold * 100)
        };
        _intervalLabel = Text("", 12);
        _jitterLabel = Text("", 12);
        _thresholdLabel = Text("", 12);
        _intervalSlider.ValueChanged += (_, e) => Save(() => _settings.IntervalMs = (int)Math.Round(e.NewValue));
        _jitterSlider.ValueChanged += (_, e) => Save(() => _settings.JitterMaxMs = (int)Math.Round(e.NewValue));
        _thresholdSlider.ValueChanged += (_, e) => Save(() => _settings.MatchThreshold = e.NewValue / 100.0);

        _customKeyLabel = Text("", 12);
        _customKeyButton = new Button
        {
            Content = "🎹 Nhấn để gán phím...",
            Style = LgStyle("LgGhostButton"),
            HorizontalAlignment = HorizontalAlignment.Left,
            MinWidth = 220
        };
        _customKeyButton.Click += (_, _) =>
        {
            _customCapturing = true;
            _customLastVk = 0;
            _customCaptureDeadline = Environment.TickCount64 + 5_000;
            SetStatus("Đang gán phím tắt", "Nhấn Ctrl / Alt / Shift + phím bất kỳ, hoặc riêng F1–F12.");
        };

        // ── Tính năng port từ BetterGI (không cần OCR/ONNX) ──
        _optionCombo = new ComboBox
        {
            Header = "Chọn đáp án khi không có chấm bỏ qua",
            Width = 300,
            ItemsSource = new[]
            {
                "Dòng đầu tiên (mặc định BetterGI)", "Dòng cuối cùng (hành vi cũ)"
            },
            SelectedIndex = _settings.OptionStrategy
        };
        _optionCombo.SelectionChanged += (_, _) => Save(() =>
            _settings.OptionStrategy = _optionCombo.SelectedIndex < 0 ? 0 : _optionCombo.SelectedIndex);

        _beforeClickLabel = Text("", 12);
        _afterChooseLabel = Text("", 12);
        _voiceWaitLabel = Text("", 12);
        _beforeClickSlider = Slider(0, 2000, 50, _settings.BeforeClickDelayMs);
        _afterChooseSlider = Slider(0, 5000, 50, _settings.AfterChooseDelayMs);
        _voiceWaitSlider = Slider(0, 5000, 100, _settings.VoiceWaitMs);
        _beforeClickSlider.ValueChanged += (_, e) =>
            Save(() => _settings.BeforeClickDelayMs = (int)Math.Round(e.NewValue));
        _afterChooseSlider.ValueChanged += (_, e) =>
            Save(() => _settings.AfterChooseDelayMs = (int)Math.Round(e.NewValue));
        _voiceWaitSlider.ValueChanged += (_, e) =>
            Save(() => _settings.VoiceWaitMs = (int)Math.Round(e.NewValue));

        _loadingGuardCheck = new CheckBox
        {
            Content = "Không bấm khi màn hình loading/chuyển cảnh",
            IsChecked = _settings.LoadingGuardEnabled
        };
        _loadingGuardCheck.Checked += (_, _) => Save(() => _settings.LoadingGuardEnabled = true);
        _loadingGuardCheck.Unchecked += (_, _) => Save(() => _settings.LoadingGuardEnabled = false);

        _autoPickCheck = new CheckBox
        {
            Content = "Tự nhặt đồ theo icon (thay OCR bằng template/icon)",
            IsChecked = _settings.AutoPickEnabled
        };
        _autoPickCheck.Checked += (_, _) => Save(() => _settings.AutoPickEnabled = true);
        _autoPickCheck.Unchecked += (_, _) => Save(() => _settings.AutoPickEnabled = false);
        _pickKeyCombo = new ComboBox
        {
            Header = "Phím nhặt đồ",
            Width = 160,
            ItemsSource = new[] { "F", "E", "G", "Space" },
            SelectedIndex = Array.IndexOf(PickVks, _settings.PickKeyVk) is >= 0 and < 4
                ? Array.IndexOf(PickVks, _settings.PickKeyVk) : 0
        };
        _pickKeyCombo.SelectionChanged += (_, _) => Save(() =>
        {
            var i = _pickKeyCombo.SelectedIndex;
            _settings.PickKeyVk = i >= 0 && i < PickVks.Length ? PickVks[i] : PickVks[0];
        });

        _clickModeCombo = new ComboBox
        {
            Header = "Cách bấm khi bỏ qua / chọn đáp án",
            Width = 340,
            ItemsSource = new[]
            {
                "Chuột thật — mượn con trỏ rồi trả lại chỗ cũ (khuyên dùng)",
                "Chuột thật — để nguyên con trỏ ở chỗ vừa bấm",
                "Phím Space — gửi vào cửa sổ game",
                "Nền — PostMessage (Genshin thường KHÔNG nhận)"
            },
            SelectedIndex = _settings.ClickMode
        };
        _clickModeCombo.SelectionChanged += (_, _) => Save(() =>
            _settings.ClickMode = _clickModeCombo.SelectedIndex < 0 ? 0 : _clickModeCombo.SelectedIndex);

        _hotkeyCombo = new ComboBox
        {
            Header = "Phím tắt bật/tắt",
            Width = 260,
            ItemsSource = new[]
            {
                "Ctrl + Alt + S", "Ctrl + Alt + Shift + S", "Ctrl + Alt + F12",
                "Tự đặt — người dùng gán", "Tắt phím tắt"
            },
            SelectedIndex = _settings.HotkeyPreset
        };
        _hotkeyCombo.SelectionChanged += (_, _) => Save(() =>
        {
            _settings.HotkeyPreset = _hotkeyCombo.SelectedIndex < 0 ? HotkeyOff : _hotkeyCombo.SelectedIndex;
            if (_settings.HotkeyPreset != HotkeyCustom) _customCapturing = false;
        });

        root.Children.Add(Card(new StackPanel
        {
            Spacing = 10,
            Children =
            {
                Text("Tuỳ chỉnh", 14, true),
                _intervalLabel, _intervalSlider,
                _jitterLabel, _jitterSlider,
                _thresholdLabel, _thresholdSlider,
                _hotkeyCombo,
                _customKeyLabel, _customKeyButton,
                Text("Từ BetterGI", 13, true),
                _clickModeCombo,
                _optionCombo,
                _beforeClickLabel, _beforeClickSlider,
                _afterChooseLabel, _afterChooseSlider,
                _voiceWaitLabel, _voiceWaitSlider,
                _loadingGuardCheck,
                _autoPickCheck,
                _pickKeyCombo
            }
        }));

        // ── Xem trước & gỡ lỗi ──
        _debugIcons = Text("Chưa có khung hình", 12);
        _debugHp = Text("Chưa có khung hình", 12);
        _templateSource = Text(_templates!.HasExternal
            ? "Đang dùng template ngoài: templates\\*.png"
            : "Đang dùng template nhúng trong DLL", 12);

        var calibrateButton = new Button
        {
            Content = "🔧 Hiệu chỉnh template",
            Style = LgStyle("LgPillButton"),
            HorizontalAlignment = HorizontalAlignment.Left,
            MinWidth = 200
        };
        calibrateButton.Click += (_, _) => _ = CalibrateAsync();

        var saveFrameButton = new Button
        {
            Content = "💾 Lưu khung hình lỗi",
            Style = LgStyle("LgGhostButton"),
            HorizontalAlignment = HorizontalAlignment.Left,
            MinWidth = 200
        };
        saveFrameButton.Click += (_, _) => SaveFrame();

        var debugButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        debugButtons.Children.Add(calibrateButton);
        debugButtons.Children.Add(saveFrameButton);

        root.Children.Add(Card(new StackPanel
        {
            Spacing = 8,
            Children =
            {
                Text("Xem trước & gỡ lỗi", 14, true),
                _debugIcons,
                _debugHp,
                _templateSource,
                debugButtons,
                Text("Hiệu chỉnh: đợi tối đa 15s, hãy đưa cửa sổ game lên trước. Plugin sẽ chụp riêng vùng góc trên trái và ghi 5 template vào thư mục templates\\ của plugin; lần sau tự dùng template ngoài, không cần build lại DLL.", 12)
            }
        }));

        RefreshUi();
        return scroll;
    }

    private async Task CalibrateAsync()
    {
        if (_calibrating || _host is null || _templates is null) return;
        _calibrating = true;
        try
        {
            SetStatus("Đang hiệu chỉnh", "Đưa cửa sổ game lên foreground trong 15 giây...");
            var name = Path.GetFileNameWithoutExtension(_host.GameExePath);
            if (string.IsNullOrWhiteSpace(name)) name = "YuanShen";

            IntPtr hwnd = IntPtr.Zero;
            uint pid = 0;
            var deadline = Environment.TickCount64 + 15_000;
            while (Environment.TickCount64 < deadline)
            {
                hwnd = AutoSkipRunner.FindGameWindow(name, out pid);
                if (hwnd != IntPtr.Zero && AutoSkipRunner.IsForeground(pid)) break;
                await Task.Delay(200);
            }
            if (hwnd == IntPtr.Zero || !AutoSkipRunner.IsForeground(pid))
            {
                SetStatus("Hiệu chỉnh thất bại", "Không thấy game ở foreground trong 15 giây.");
                return;
            }

            if (!GameFrameCapture.TryGetGeometry(hwnd, out _, out var ch, out _, out _))
            {
                SetStatus("Hiệu chỉnh thất bại", "Không đọc được kích thước cửa sổ game.");
                return;
            }
            var s = ch / 1080.0;
            using var capture = new GameFrameCapture();
            var top = capture.TryCaptureRegion(hwnd, 0, 0,
                (int)Math.Ceiling(StoryDetector.TopW * s),
                (int)Math.Ceiling(StoryDetector.TopH * s),
                StoryDetector.TopW, StoryDetector.TopH);
            if (top is null)
            {
                SetStatus("Hiệu chỉnh thất bại", "Không chụp được vùng điều khiển.");
                return;
            }

            _templates.CalibrateFromTop(top);
            if (_templateSource is not null)
                _templateSource.Text = "Đang dùng template ngoài: templates\\*.png";
            SetStatus("Đã hiệu chỉnh", "5 template mới đã lưu vào templates\\ và nạp lại.");
            _host.ShowToast("Auto Skip V2: đã lưu template mới.");
            _host.Log("AutoSkipV2/Calibrate: " + _templates.Directory);
        }
        catch (Exception ex)
        {
            SetStatus("Hiệu chỉnh lỗi", ex.Message);
            _host.Log("AutoSkipV2/Calibrate: " + ex);
        }
        finally { _calibrating = false; }
    }

    private void SaveFrame()
    {
        if (_host is null || _runner is null) return;
        var path = _runner.SaveDebugFrame(Path.Combine(_host.PluginDataPath, "debug"));
        SetStatus("Lưu khung hình", path is null
            ? "Chưa có khung hình nào để lưu."
            : "Đã lưu: " + path);
        if (path is not null) _host.ShowToast("Auto Skip V2: đã lưu khung hình lỗi.");
    }

    private void SetStatus(string state, string detail) => _ui?.TryEnqueue(() =>
    {
        if (_stateText is not null) _stateText.Text = state;
        if (_detailText is not null) _detailText.Text = detail;
    });

    private Slider Slider(double min, double max, double step, double value) => new()
    {
        Minimum = min, Maximum = max, StepFrequency = step, Value = value
    };

    private void Save(Action change)
    {
        if (_loading) return;
        change();
        _settings.Save(_settingsPath);
        RefreshUi();
    }

    private void RefreshUi()
    {
        _loading = true;
        try
        {
            if (_toggleButton is not null)
            {
                var on = _runner is { IsRunning: true };
                _toggleButton.Content = on ? "⏹️ Tắt Auto Skip V2" : "▶️ Bật Auto Skip V2";
                _toggleButton.Style = LgStyle(on ? "LgPrimaryButton" : "LgPillButton");
            }
            if (_intervalLabel is not null && _intervalSlider is not null)
            {
                _intervalSlider.Value = _settings.IntervalMs;
                _intervalLabel.Text = $"Nhịp bấm tối thiểu: {_settings.IntervalMs} ms";
            }
            if (_jitterLabel is not null && _jitterSlider is not null)
            {
                _jitterSlider.Value = _settings.JitterMaxMs;
                _jitterLabel.Text = $"Jitter tối đa: ±{_settings.JitterMaxMs} ms";
            }
            if (_thresholdLabel is not null && _thresholdSlider is not null)
            {
                _thresholdSlider.Value = Math.Round(_settings.MatchThreshold * 100);
                _thresholdLabel.Text = $"Ngưỡng khớp ảnh: {_settings.MatchThreshold * 100:0}%";
            }
            if (_hotkeyCombo is not null && _hotkeyCombo.SelectedIndex != _settings.HotkeyPreset)
                _hotkeyCombo.SelectedIndex = _settings.HotkeyPreset;

            var custom = _settings.HotkeyPreset == HotkeyCustom;
            if (_customKeyLabel is not null)
            {
                _customKeyLabel.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;
                _customKeyLabel.Text = custom ? "Phím hiện tại: " + CustomHotkeyText() : "";
            }
            if (_customKeyButton is not null)
            {
                _customKeyButton.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;
                if (!_customCapturing) _customKeyButton.Content = "🎹 Nhấn để gán phím...";
            }
            if (_clickModeCombo is not null && _clickModeCombo.SelectedIndex != _settings.ClickMode)
                _clickModeCombo.SelectedIndex = _settings.ClickMode;
            if (_optionCombo is not null && _optionCombo.SelectedIndex != _settings.OptionStrategy)
                _optionCombo.SelectedIndex = _settings.OptionStrategy;
            if (_beforeClickLabel is not null && _beforeClickSlider is not null)
            {
                _beforeClickSlider.Value = _settings.BeforeClickDelayMs;
                _beforeClickLabel.Text = $"Chờ trước khi bấm: {_settings.BeforeClickDelayMs} ms";
            }
            if (_afterChooseLabel is not null && _afterChooseSlider is not null)
            {
                _afterChooseSlider.Value = _settings.AfterChooseDelayMs;
                _afterChooseLabel.Text = $"Chờ sau khi chọn option: {_settings.AfterChooseDelayMs} ms";
            }
            if (_voiceWaitLabel is not null && _voiceWaitSlider is not null)
            {
                _voiceWaitSlider.Value = _settings.VoiceWaitMs;
                _voiceWaitLabel.Text = $"Chờ giọng nói lần đầu: {_settings.VoiceWaitMs} ms";
            }
            if (_loadingGuardCheck is not null)
                _loadingGuardCheck.IsChecked = _settings.LoadingGuardEnabled;
            if (_autoPickCheck is not null)
                _autoPickCheck.IsChecked = _settings.AutoPickEnabled;
            if (_pickKeyCombo is not null)
            {
                var idx = Array.IndexOf(PickVks, _settings.PickKeyVk);
                if (idx < 0) idx = 0;
                if (_pickKeyCombo.SelectedIndex != idx) _pickKeyCombo.SelectedIndex = idx;
            }
        }
        finally { _loading = false; }
    }

    private string CustomHotkeyText()
    {
        if (_settings.CustomMainVk <= 0) return "Chưa đặt";
        var parts = new List<string>();
        if (_settings.CustomCtrl) parts.Add("Ctrl");
        if (_settings.CustomAlt) parts.Add("Alt");
        if (_settings.CustomShift) parts.Add("Shift");
        parts.Add(KeyName(_settings.CustomMainVk));
        return string.Join(" + ", parts);
    }

    private static string KeyName(int vk)
    {
        if (vk is >= 0x30 and <= 0x39 || vk is >= 0x41 and <= 0x5A) return ((char)vk).ToString();
        if (vk is >= 0x70 and <= 0x87) return "F" + (vk - 0x6F);
        return vk switch
        {
            0x20 => "Space",
            0x1B => "Esc",
            0x0D => "Enter",
            0xBD => "-",
            0xBB => "=",
            0xBC => ",",
            0xBE => ".",
            0xC0 => "`",
            0xDB => "[",
            0xDD => "]",
            0xDC => "\\",
            0xDE => "'",
            _ => "VK" + vk
        };
    }

    private static TextBlock Text(string text, double size, bool bold = false)
    {
        var tb = new TextBlock
        {
            Text = text,
            FontSize = size,
            FontWeight = bold ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
            TextWrapping = TextWrapping.Wrap
        };
        if (Resource<Brush>("LgInkBrush") is { } ink) tb.Foreground = ink;
        return tb;
    }

    private static Border Card(UIElement content)
    {
        var card = new Border
        {
            Child = content,
            Padding = new Thickness(16),
            CornerRadius = new CornerRadius(20),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 0, 2)
        };
        // Dùng chung style khung kính của launcher thay vì Border trần.
        if (Resource<Style>("LgPanel") is { } panelStyle) card.Style = panelStyle;
        else
        {
            card.Background = Resource<Brush>("LgCardAcrylic") ?? Resource<Brush>("LgFieldBrush");
            card.BorderBrush = Resource<Brush>("LgCardStroke") ?? Resource<Brush>("LgFieldStrokeBrush");
        }
        return card;
    }

    private static Style? LgStyle(string key) =>
        Resource<Style>(key) ?? Resource<Style>("LgPillButton");

    /// <summary>Lấy resource từ App.Resources của launcher, kể cả merged/theme dictionary.</summary>
    private static T? Resource<T>(string key) where T : class
    {
        var res = Application.Current?.Resources;
        return res is null ? null : Find<T>(res, key);
    }

    private static T? Find<T>(ResourceDictionary dict, string key) where T : class
    {
        if (dict.TryGetValue(key, out var value) && value is T found) return found;
        foreach (var merged in dict.MergedDictionaries)
            if (Find<T>(merged, key) is { } inMerged) return inMerged;
        foreach (var theme in dict.ThemeDictionaries.Values)
            if (theme is ResourceDictionary td && Find<T>(td, key) is { } inTheme) return inTheme;
        return null;
    }
}
