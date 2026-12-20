using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using HoYoLauncherModsWinUI.Services;
using HoYoLauncherModsWinUI.ViewModels;
using VirtualKey = Windows.System.VirtualKey;
namespace HoYoLauncherModsWinUI.Views;
public sealed partial class MacroPage : Page, ICachedPage
{
    public MacroViewModel Vm { get; private set; } = null!;
    public MacroProViewModel ProVm { get; private set; } = null!;
    // app.manifest đặt requireAdministrator → launcher LUÔN chạy quyền Admin.
    // Không còn IsNotAdmin / IsAdmin hay nút "khởi động lại với quyền Admin".
    private bool _isRecordingTrigger;
    private readonly HashSet<VirtualKey> _recordingKeys = new();
    private bool _isRecordingProTrigger;
    private readonly HashSet<VirtualKey> _recordingProKeys = new();
    private bool _isRecordingToggleKey;
    private bool _isRecordingLootKey;
    public MacroPage()
    {
        InitializeComponent();
        ApplyMacroTab(0);
    }

    // ══════════════════ THANH CHỌN CƠ BẢN / PRO ══════════════════
    //  Thay Pivot mặc định của WinUI bằng các nút kính để thanh chọn khớp với
    //  tab Khởi chạy. Chỉ bật/tắt Visibility — KHÔNG tạo lại ViewModel, nên
    //  trạng thái ghi/phát không bị mất khi chuyển qua lại.
    private void BasicTab_Click(object sender, RoutedEventArgs e) => ApplyMacroTab(0);
    private void ProTab_Click(object sender, RoutedEventArgs e) => ApplyMacroTab(1);

    private void ApplyMacroTab(int tab)
    {
        if (BasicPanel is null || ProPanel is null) return;
        BasicPanel.Visibility = tab == 0 ? Visibility.Visible : Visibility.Collapsed;
        ProPanel.Visibility = tab == 1 ? Visibility.Visible : Visibility.Collapsed;

        // Mục đang chọn dùng kiểu "nút chính" (nền gradient accent), mục còn lại
        // dùng kiểu "nút trong suốt" — giống cách thanh điều hướng bên trái đánh
        // dấu mục đang mở.
        var active = ThemeService.GetStyle("LgPrimaryButton");
        var idle = ThemeService.GetStyle("LgGhostButton");
        if (BasicTabButton is not null) BasicTabButton.Style = tab == 0 ? active : idle;
        if (ProTabButton is not null) ProTabButton.Style = tab == 1 ? active : idle;
    }
    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        Activate(e.Parameter);
    }
    public void Activate(object? parameter)
    {
        Vm?.Detach();
        Vm = new MacroViewModel(
            App.Services.GetRequiredService<AppStateService>(),
            App.Services.GetRequiredService<MacroRecorderService>(),
            App.Services.GetRequiredService<MacroPlaybackService>(),
            App.Services.GetRequiredService<MacroEngineService>(),
            App.Services.GetRequiredService<MacroPanicService>(),
            App.Services.GetRequiredService<ModFileService>(),
            App.Services.GetRequiredService<ToastService>(),
            App.Services.GetRequiredService<WindowsToastService>());
        ProVm?.Detach();
        ProVm = new MacroProViewModel(
            App.Services.GetRequiredService<AppStateService>(),
            App.Services.GetRequiredService<MacroProRecorderService>(),
            App.Services.GetRequiredService<MacroProPlaybackService>(),
            App.Services.GetRequiredService<MacroProEngineService>(),
            App.Services.GetRequiredService<MacroPlaybackService>(),
            App.Services.GetRequiredService<MacroPanicService>(),
            App.Services.GetRequiredService<ModFileService>(),
            App.Services.GetRequiredService<ToastService>(),
            App.Services.GetRequiredService<WindowsToastService>());
        Bindings.Update();
    }
    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        Deactivate();
    }
    public void Deactivate()
    {
        // Rời tab Macro phải dọn trạng thái ghi/phát, nếu không recorder vẫn chạy ngầm
        // và macro vẫn bắn chuột dù không còn giao diện nào để bấm Dừng.
        Vm?.Detach();
        ProVm?.Detach();
        // Auto Skip V2 nằm ở plugin riêng, không còn trạng thái UI trong core.
        _isRecordingLootKey = false;
    }
    private void MacroList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ListView { SelectedItem: MacroItemVm item }) Vm.Selected = item;
    }
    private void ProMacroList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ListView { SelectedItem: MacroProItemVm item }) ProVm.Selected = item;
    }
    private void TriggerRecorder_GotFocus(object sender, RoutedEventArgs e)
    {
        _isRecordingTrigger = true;
        _recordingKeys.Clear();
        if (Vm.Selected != null) Vm.Selected.StatusText = Loc.T("Nhấn tối đa 3 phím muốn dùng làm phím tắt cho macro này...");
    }
    private void TriggerRecorder_LostFocus(object sender, RoutedEventArgs e)
    {
        _isRecordingTrigger = false;
        _recordingKeys.Clear();
    }
    private void TriggerRecorder_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (!_isRecordingTrigger || Vm.Selected == null) return;
        e.Handled = true;
        if (_recordingKeys.Count < 3) _recordingKeys.Add(e.Key);
        Vm.SetSelectedTrigger(_recordingKeys.Select(k => (int)k).ToList());
    }
    private void TriggerRecorder_KeyUp(object sender, KeyRoutedEventArgs e)
    {
        if (!_isRecordingTrigger) return;
        e.Handled = true;
        _recordingKeys.Remove(e.Key);
    }
    private void ClearTrigger_Click(object sender, RoutedEventArgs e)
    {
        Vm.SetSelectedTrigger(System.Array.Empty<int>());
    }
    private void ProTriggerRecorder_GotFocus(object sender, RoutedEventArgs e)
    {
        _isRecordingProTrigger = true;
        _recordingProKeys.Clear();
        if (ProVm.Selected != null) ProVm.Selected.StatusText = Loc.T("Nhấn tối đa 3 phím muốn dùng làm phím tắt PHÁT LẠI cho macro này...");
    }
    private void ProTriggerRecorder_LostFocus(object sender, RoutedEventArgs e)
    {
        _isRecordingProTrigger = false;
        _recordingProKeys.Clear();
    }
    private void ProTriggerRecorder_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (!_isRecordingProTrigger || ProVm.Selected == null) return;
        e.Handled = true;
        if (_recordingProKeys.Count < 3) _recordingProKeys.Add(e.Key);
        ProVm.SetSelectedTrigger(_recordingProKeys.Select(k => (int)k).ToList());
    }
    private void ProTriggerRecorder_KeyUp(object sender, KeyRoutedEventArgs e)
    {
        if (!_isRecordingProTrigger) return;
        e.Handled = true;
        _recordingProKeys.Remove(e.Key);
    }
    private void ClearProTrigger_Click(object sender, RoutedEventArgs e)
    {
        ProVm.SetSelectedTrigger(System.Array.Empty<int>());
    }
    private void RecordToggleKey_GotFocus(object sender, RoutedEventArgs e)
    {
        _isRecordingToggleKey = true;
    }
    private void RecordToggleKey_LostFocus(object sender, RoutedEventArgs e)
    {
        _isRecordingToggleKey = false;
    }
    private void RecordToggleKey_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (!_isRecordingToggleKey) return;
        e.Handled = true;
        ProVm.SetRecordToggleKey((int)e.Key);
        _isRecordingToggleKey = false;
    }
    private void ClearRecordToggleKey_Click(object sender, RoutedEventArgs e)
    {
        ProVm.SetRecordToggleKey(0);
    }

}
