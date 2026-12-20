using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Dispatching;
using HoYoLauncherModsWinUI.Models;
using HoYoLauncherModsWinUI.Services;
namespace HoYoLauncherModsWinUI.ViewModels;
public partial class MacroProItemVm : ObservableObject
{
    public MacroProDefinition Model { get; }
    private readonly Action _onChanged;
    public MacroProItemVm(MacroProDefinition model, Action onChanged)
    {
        Model = model;
        _onChanged = onChanged;
    }
    public string Id => Model.Id;
    public string Name
    {
        get => Model.Name;
        set
        {
            var v = string.IsNullOrWhiteSpace(value) ? "Macro Pro" : value;
            if (Model.Name == v) return;
            Model.Name = v;
            OnPropertyChanged();
            _onChanged();
        }
    }
    public bool Enabled
    {
        get => Model.Enabled;
        set
        {
            if (Model.Enabled == value) return;
            Model.Enabled = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CardBorderBrush));
            _onChanged();
        }
    }
    public Microsoft.UI.Xaml.Media.Brush CardBorderBrush => Enabled
        ? new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 91, 141, 239))
        : new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 90, 98, 114));
    public Microsoft.UI.Xaml.Thickness CardBorderThickness => new(2);
    public bool RestrictToGame
    {
        get => Model.RestrictToGame;
        set { if (Model.RestrictToGame == value) return; Model.RestrictToGame = value; OnPropertyChanged(); _onChanged(); }
    }
    public int RepeatCount
    {
        get => Model.RepeatCount;
        set
        {
            var v = Math.Clamp(value, 1, 100_000);
            if (Model.RepeatCount == v) return;
            Model.RepeatCount = v;
            OnPropertyChanged();
            _onChanged();
        }
    }
    public int JitterMinMs
    {
        get => Model.JitterMinMs;
        set
        {
            var v = Math.Clamp(value, 0, 2000);
            if (Model.JitterMinMs == v) return;
            Model.JitterMinMs = v;
            if (Model.JitterMaxMs < v) { Model.JitterMaxMs = v; OnPropertyChanged(nameof(JitterMaxMs)); }
            OnPropertyChanged();
            _onChanged();
        }
    }
    public int JitterMaxMs
    {
        get => Model.JitterMaxMs;
        set
        {
            var v = Math.Clamp(value, 0, 5000);
            if (Model.JitterMaxMs == v) return;
            Model.JitterMaxMs = v;
            if (Model.JitterMinMs > v) { Model.JitterMinMs = v; OnPropertyChanged(nameof(JitterMinMs)); }
            OnPropertyChanged();
            _onChanged();
        }
    }
    public bool StopOnAnyKey
    {
        get => Model.StopMode == MacroStopMode.AnyKey;
        set { if (value) SetStopMode(MacroStopMode.AnyKey); }
    }
    public bool StopOnTriggerAgain
    {
        get => Model.StopMode == MacroStopMode.TriggerAgain;
        set { if (value) SetStopMode(MacroStopMode.TriggerAgain); }
    }
    public bool StopOnRepeatCount
    {
        get => Model.StopMode == MacroStopMode.RepeatCount;
        set { if (value) SetStopMode(MacroStopMode.RepeatCount); }
    }
    public bool IsRepeatCountMode => Model.StopMode == MacroStopMode.RepeatCount;
    private void SetStopMode(MacroStopMode mode)
    {
        if (Model.StopMode == mode) return;
        Model.StopMode = mode;
        OnPropertyChanged(nameof(StopOnAnyKey));
        OnPropertyChanged(nameof(StopOnTriggerAgain));
        OnPropertyChanged(nameof(StopOnRepeatCount));
        OnPropertyChanged(nameof(IsRepeatCountMode));
        _onChanged();
    }
    public int StepCount => Model.Steps.Count;
    public string StepCountText => StepCount == 0
        ? "Chưa ghi thao tác nào"
        : Loc.Tf("Đã ghi {0:N0} sự kiện (phím + chuột)", StepCount);
    public bool HasSteps => StepCount > 0;
    public void RefreshStepCount()
    {
        OnPropertyChanged(nameof(StepCount));
        OnPropertyChanged(nameof(StepCountText));
        OnPropertyChanged(nameof(HasSteps));
    }
    public string TriggerDisplayText => Model.TriggerKeys.Count == 0
        ? "Chưa đặt phím tắt"
        : string.Join(" + ", Model.TriggerKeys.Select(VirtualKeyDisplay.Name));
    [ObservableProperty] private bool isRecording;
    [ObservableProperty] private bool isPlaying;
    [ObservableProperty] private string statusText = "";
    public bool IsNotRecording => !IsRecording;
    public bool IsNotPlaying => !IsPlaying;
    partial void OnIsRecordingChanged(bool value) => OnPropertyChanged(nameof(IsNotRecording));
    partial void OnIsPlayingChanged(bool value) => OnPropertyChanged(nameof(IsNotPlaying));
    public void SetTriggerKeys(IReadOnlyCollection<int> vks)
    {
        Model.TriggerKeys = TriggerKeyNormalizer.NormalizeAll(vks.Take(3));
        OnPropertyChanged(nameof(TriggerDisplayText));
        _onChanged();
    }
}
public partial class MacroProViewModel : ObservableObject
{
    private readonly AppStateService _state;
    private readonly MacroProRecorderService _recorder;
    private readonly MacroProPlaybackService _playback;
    private readonly MacroProEngineService _engine;
    private readonly MacroPlaybackService _basicPlayback;
    private readonly MacroPanicService _panic;
    private readonly ModFileService _modFiles;
    private readonly ToastService _toast;
    private readonly WindowsToastService _winToast;
    private readonly DispatcherQueue _dispatcher;
    private readonly Action<string> _onPlaybackStarted;
    private readonly Action<string, MacroProPlaybackService.StopReason> _onPlaybackStopped;
    private readonly Action _onToggleHotkeyPressed;
    private readonly Action _onPanicTriggered;
    private DispatcherQueueTimer? _restrictToGameRecordingTimer;
    public ObservableCollection<MacroProItemVm> Macros { get; } = new();
    [ObservableProperty] private MacroProItemVm? selected;
    public bool HasMacros => Macros.Count > 0;
    public bool NoMacros => !HasMacros;
    public string RecordToggleKeyDisplayText => _state.Database.MacroProRecordToggleKey == 0
        ? "Chưa đặt phím tắt"
        : VirtualKeyDisplay.Name(_state.Database.MacroProRecordToggleKey);
    public MacroProViewModel(
        AppStateService state,
        MacroProRecorderService recorder,
        MacroProPlaybackService playback,
        MacroProEngineService engine,
        MacroPlaybackService basicPlayback,
        MacroPanicService panic,
        ModFileService modFiles,
        ToastService toast,
        WindowsToastService winToast)
    {
        _state = state;
        _recorder = recorder;
        _playback = playback;
        _engine = engine;
        _basicPlayback = basicPlayback;
        _panic = panic;
        _modFiles = modFiles;
        _toast = toast;
        _winToast = winToast;
        _dispatcher = DispatcherQueue.GetForCurrentThread();
        _onPlaybackStarted = macroId => _dispatcher.TryEnqueue(() => HandlePlaybackStarted(macroId));
        _onPlaybackStopped = (macroId, reason) => _dispatcher.TryEnqueue(() => HandlePlaybackStopped(macroId, reason));
        _onToggleHotkeyPressed = () => _dispatcher.TryEnqueue(HandleToggleHotkeyPressed);
        _onPanicTriggered = () => _dispatcher.TryEnqueue(HandlePanicTriggered);
        _playback.PlaybackStarted += _onPlaybackStarted;
        _playback.PlaybackStopped += _onPlaybackStopped;
        _recorder.ToggleHotkeyPressed += _onToggleHotkeyPressed;
        _panic.PanicTriggered += _onPanicTriggered;
        foreach (var m in _state.Database.MacroPros)
        {
            MacroFileService.SaveMacroProFile(_state.Database.Settings.DataPath, m);
            Macros.Add(new MacroProItemVm(m, () => PersistMacro(m)));
        }
        Selected = Macros.FirstOrDefault();
    }
    private void PersistMacro(MacroProDefinition model)
    {
        _state.SaveDatabase();
        MacroFileService.SaveMacroProFile(_state.Database.Settings.DataPath, model);
    }
    public void Detach()
    {
        _playback.PlaybackStarted -= _onPlaybackStarted;
        _playback.PlaybackStopped -= _onPlaybackStopped;
        _recorder.ToggleHotkeyPressed -= _onToggleHotkeyPressed;
        _panic.PanicTriggered -= _onPanicTriggered;
        _restrictToGameRecordingTimer?.Stop();
        // Rời trang khi vẫn đang ghi = recorder tiếp tục nuốt sự kiện chuột/phím vào
        // bộ đệm và engine bị khoá vĩnh viễn (mọi macro khác ngừng chạy). Phải dọn.
        if (Selected is { IsRecording: true }) StopRecordingFor(Selected);
        if (_playback.IsPlaying) _playback.RequestStop();
    }
    private void SaveDatabase() => _state.SaveDatabase();
    [RelayCommand]
    private void AddMacro()
    {
        var model = new MacroProDefinition { Name = $"Macro Pro {Macros.Count + 1}" };
        _state.Database.MacroPros.Add(model);
        MacroFileService.SaveMacroProFile(_state.Database.Settings.DataPath, model);
        var vm = new MacroProItemVm(model, () => PersistMacro(model));
        Macros.Add(vm);
        Selected = vm;
        SaveDatabase();
        OnPropertyChanged(nameof(HasMacros));
        OnPropertyChanged(nameof(NoMacros));
    }
    [RelayCommand]
    private void DeleteMacro(MacroProItemVm? item)
    {
        item ??= Selected;
        if (item == null) return;
        if (_recorder.IsRecording && Selected == item) StopRecordingFor(item);
        if (_playback.ActiveMacroId == item.Id) _playback.RequestStop();
        var dataPath = _state.Database.Settings.DataPath;
        MacroFileService.SaveMacroProFile(dataPath, item.Model);
        var macroFolder = MacroFileService.GetProMacroFolder(dataPath, item.Id);
        var result = _modFiles.MoveModToTrash(macroFolder);
        if (!result.Success)
        {
            item.StatusText = Loc.Tf("Lỗi xoá macro: {0}", result.Error);
            _toast.Show(Loc.Tf("Lỗi xoá Macro Pro \"{0}\": {1}", item.Name, result.Error), isError: true);
            return;
        }
        _state.Database.Trash.Insert(0, new TrashEntry
        {
            Id = Guid.NewGuid().ToString("N"),
            ModName = item.Name,
            Category = "macropro",
            Entity = "",
            OriginalFolder = macroFolder,
            TrashFolder = result.TrashFolder ?? "",
            Icon = "",
            DeletedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        });
        _state.Database.MacroPros.RemoveAll(m => m.Id == item.Id);
        Macros.Remove(item);
        if (ReferenceEquals(Selected, item)) Selected = Macros.FirstOrDefault();
        SaveDatabase();
        OnPropertyChanged(nameof(HasMacros));
        OnPropertyChanged(nameof(NoMacros));
        _toast.Show(Loc.Tf("🗑️ Đã chuyển vào thùng rác: {0}", item.Name));
    }
    public void SetSelectedTrigger(IReadOnlyCollection<int> vks) => Selected?.SetTriggerKeys(vks);
    public void SetRecordToggleKey(int vk)
    {
        _state.Database.MacroProRecordToggleKey = vk;
        OnPropertyChanged(nameof(RecordToggleKeyDisplayText));
        SaveDatabase();
    }
    [RelayCommand]
    private void StartRecording()
    {
        if (Selected == null) return;
        StartRecordingFor(Selected);
    }
    [RelayCommand]
    private void StopRecording()
    {
        if (Selected == null || !Selected.IsRecording) return;
        StopRecordingFor(Selected);
    }
    private void HandleToggleHotkeyPressed()
    {
        if (Selected == null)
        {
            _winToast.Show("⚠️ Macro Pro", "Chưa chọn macro nào trong danh sách để ghi — hãy mở launcher, chọn 1 macro Pro rồi thử lại.");
            return;
        }
        if (Selected.IsRecording) StopRecordingFor(Selected);
        else StartRecordingFor(Selected);
    }

    /// <summary>
    /// Phím thoát khẩn cấp đã dừng phát + nhả phím. Việc còn lại là đóng ghi macro
    /// cho đúng cách (lưu bộ đệm + mở khoá engine), nếu không item sẽ kẹt ở trạng thái
    /// "Đang ghi" và lần bấm Dừng sau đó sẽ ghi đè bằng danh sách rỗng.
    /// </summary>
    private void HandlePanicTriggered()
    {
        var recording = Macros.FirstOrDefault(m => m.IsRecording);
        if (recording != null) StopRecordingFor(recording);
        foreach (var m in Macros)
            if (m.IsPlaying) m.StatusText = Loc.T("⏹️ Đã dừng bằng phím thoát khẩn cấp.");
    }
    private void StartRecordingFor(MacroProItemVm item)
    {
        if (item.IsRecording) return;
        if (_playback.IsPlaying || IsAnyBasicMacroPlaying())
        {
            item.StatusText = Loc.T("⚠️ Không thể ghi lúc đang có macro khác phát — hãy dừng macro đó trước.");
            return;
        }
        if (item.RestrictToGame && !_basicPlayback.IsGameForeground())
        {
            item.StatusText = Loc.T("⚠️ Không thể bắt đầu ghi — Game phải đang ở cửa sổ foreground (hoặc tắt \"Chỉ chạy trong Game\").");
            return;
        }
        var other = Macros.FirstOrDefault(m => m.IsRecording && !ReferenceEquals(m, item));
        if (other != null) StopRecordingFor(other);
        _engine.Lock();
        _recorder.Start();
        item.IsRecording = true;
        var activeOthers = FindOtherActiveMacros(item.Id);
        item.StatusText = activeOthers == null
            ? "🔴 Đang ghi... (đã tạm khoá phím tắt phát của mọi Macro Pro khác) — hãy thao tác trong Game như bình thường, bấm lại phím tắt Bật/Tắt ghi khi xong."
            : Loc.Tf("🔴 Đang ghi... (đã tạm khoá phím tắt phát của mọi Macro Pro khác) — hãy thao tác trong Game như bình thường, bấm lại phím tắt Bật/Tắt ghi khi xong.\n⚠️ Đang có macro khác đã bật và có phím tắt riêng ({0}) — nếu thao tác bạn ghi trùng phím tắt của chúng, có thể xảy ra xung đột lúc phát lại.", activeOthers);
        _winToast.Show("🔴 Bắt đầu ghi Macro Pro", item.Name);
        StartRestrictToGameRecordingWatch(item);
    }
    private string? FindOtherActiveMacros(string excludeId)
    {
        var names = _state.Database.MacroPros
            .Where(m => m.Enabled && m.TriggerKeys.Count > 0 && m.Id != excludeId)
            .Select(m => m.Name)
            .Concat(_state.Database.Macros
                .Where(m => m.Enabled && m.TriggerKeys.Count > 0)
                .Select(m => m.Name))
            .ToList();
        return names.Count == 0 ? null : string.Join(", ", names);
    }
    private void StartRestrictToGameRecordingWatch(MacroProItemVm item)
    {
        _restrictToGameRecordingTimer?.Stop();
        if (!item.RestrictToGame) return;
        _restrictToGameRecordingTimer ??= _dispatcher.CreateTimer();
        _restrictToGameRecordingTimer.Interval = TimeSpan.FromMilliseconds(500);
        _restrictToGameRecordingTimer.IsRepeating = true;
        _restrictToGameRecordingTimer.Tick -= OnRestrictToGameRecordingTick;
        _restrictToGameRecordingTimer.Tick += OnRestrictToGameRecordingTick;
        _restrictToGameRecordingTimer.Start();
    }
    private void OnRestrictToGameRecordingTick(DispatcherQueueTimer sender, object args)
    {
        if (Selected == null || !Selected.IsRecording || !Selected.RestrictToGame)
        {
            sender.Stop();
            return;
        }
        if (_basicPlayback.IsGameForeground()) return;
        sender.Stop();
        var item = Selected;
        StopRecordingFor(item);
        item.StatusText = Loc.T("⏹️ Đã tự dừng ghi — Game không còn ở cửa sổ foreground. Đã lưu lại thao tác ghi được tới lúc đó.");
        _winToast.Show("⏹️ Đã tự dừng ghi Macro Pro", Loc.Tf("{0}: Game không còn ở cửa sổ foreground.", item.Name));
    }
    private void StopRecordingFor(MacroProItemVm item)
    {
        _restrictToGameRecordingTimer?.Stop();
        var steps = _recorder.Stop();
        _engine.Unlock();
        item.Model.Steps = steps;
        item.RefreshStepCount();
        item.IsRecording = false;
        item.StatusText = steps.Count == 0
            ? "Chưa ghi được thao tác nào. Đã mở khoá lại mọi Macro Pro khác."
            : Loc.Tf("✅ Đã ghi {0:N0} sự kiện. Đã mở khoá lại mọi Macro Pro khác.", steps.Count);
        _toast.Show(steps.Count == 0
            ? Loc.Tf("Đã dừng ghi \"{0}\" — chưa ghi được thao tác nào.", item.Name)
            : Loc.Tf("🔓 Đã dừng ghi \"{0}\" ({1:N0} sự kiện).", item.Name, steps.Count));
        _winToast.Show("⏹️ Đã dừng ghi Macro Pro", steps.Count == 0
            ? Loc.Tf("{0}: chưa ghi được thao tác nào.", item.Name)
            : Loc.Tf("{0}: {1:N0} sự kiện đã lưu.", item.Name, steps.Count));
        PersistMacro(item.Model);
    }
    private bool IsAnyBasicMacroPlaying() => _basicPlayback.IsPlaying;
    [RelayCommand]
    private void TestPlay(MacroProItemVm? item)
    {
        item ??= Selected;
        if (item == null) return;
        if (item.Model.Steps.Count == 0)
        {
            item.StatusText = Loc.T("Macro chưa có thao tác nào để phát — hãy ghi thao tác trước.");
            return;
        }
        var started = _playback.Start(item.Model);
        if (!started)
        {
            item.StatusText = item.Model.RestrictToGame
                ? "⚠️ Không phát được — Game phải đang ở cửa sổ foreground (hoặc tắt \"Chỉ chạy trong Game\")."
                : "⚠️ Không phát được — đang có macro khác chạy, hãy dừng macro đó trước.";
        }
    }
    [RelayCommand]
    private void StopPlaying(MacroProItemVm? item)
    {
        item ??= Selected;
        if (item != null && _playback.ActiveMacroId == item.Id) _playback.RequestStop();
    }
    private void HandlePlaybackStarted(string macroId)
    {
        var item = Macros.FirstOrDefault(m => m.Id == macroId);
        if (item == null) return;
        item.IsPlaying = true;
        item.StatusText = Loc.T("▶️ Đang phát...");
        _winToast.Show("▶️ Đang phát Macro Pro", item.Name);
    }
    private void HandlePlaybackStopped(string macroId, MacroProPlaybackService.StopReason reason)
    {
        var item = Macros.FirstOrDefault(m => m.Id == macroId);
        if (item == null) return;
        item.IsPlaying = false;
        var (text, toastReason) = reason switch
        {
            MacroProPlaybackService.StopReason.RepeatCountReached => ("✅ Đã phát đủ số lần lặp.", "đủ số lần lặp"),
            MacroProPlaybackService.StopReason.AnyKey => ("⏹️ Đã dừng (bấm phím bất kỳ).", "bấm phím bất kỳ"),
            MacroProPlaybackService.StopReason.TriggerAgain => ("⏹️ Đã dừng (bấm lại tổ hợp phím tắt).", "bấm lại phím tắt"),
            MacroProPlaybackService.StopReason.GameLostFocus => ("⏹️ Đã dừng — Game không còn ở cửa sổ foreground.", "Game mất foreground"),
            MacroProPlaybackService.StopReason.Manual => ("⏹️ Đã dừng.", "thủ công"),
            _ => ("⚠️ Đã dừng do lỗi ngoài dự kiến.", "lỗi")
        };
        item.StatusText = text;
        _winToast.Show("⏹️ Đã dừng phát Macro Pro", $"{item.Name} ({toastReason})");
    }
}
