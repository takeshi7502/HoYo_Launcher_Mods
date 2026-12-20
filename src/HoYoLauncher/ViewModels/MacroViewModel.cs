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
public partial class MacroStepVm : ObservableObject
{
    public MacroStep Model { get; }
    private readonly Action _onDelayChanged;
    public MacroStepVm(
        MacroStep model,
        Action onDelayChanged,
        Action<MacroStepVm> onDelete,
        Action<MacroStepVm> onMoveUp,
        Action<MacroStepVm> onMoveDown,
        Action<MacroStepVm> onMoveToTop,
        Action<MacroStepVm> onMoveToBottom)
    {
        Model = model;
        _onDelayChanged = onDelayChanged;
        DeleteCommand = new RelayCommand(() => onDelete(this));
        MoveUpCommand = new RelayCommand(() => onMoveUp(this));
        MoveDownCommand = new RelayCommand(() => onMoveDown(this));
        MoveToTopCommand = new RelayCommand(() => onMoveToTop(this));
        MoveToBottomCommand = new RelayCommand(() => onMoveToBottom(this));
    }
    public IRelayCommand DeleteCommand { get; }
    public IRelayCommand MoveUpCommand { get; }
    public IRelayCommand MoveDownCommand { get; }
    public IRelayCommand MoveToTopCommand { get; }
    public IRelayCommand MoveToBottomCommand { get; }
    [ObservableProperty] private int index;
    public string KeyText => VirtualKeyDisplay.Name(Model.VirtualKey);
    public string KindText => Model.Kind == MacroActionKind.KeyDown ? Loc.T("Nhấn ↓") : Loc.T("Nhả ↑");
    public int DelayMs
    {
        get => Model.DelayMs;
        set
        {
            var v = Math.Clamp(value, 0, 60_000);
            if (Model.DelayMs == v) return;
            Model.DelayMs = v;
            OnPropertyChanged();
            _onDelayChanged();
        }
    }
}
public partial class MacroItemVm : ObservableObject
{
    public MacroDefinition Model { get; }
    private readonly Action _onChanged;
    public MacroItemVm(MacroDefinition model, Action onChanged)
    {
        Model = model;
        _onChanged = onChanged;
        RebuildStepsFromModel();
    }
    public string Id => Model.Id;
    public string Name
    {
        get => Model.Name;
        set
        {
            var v = string.IsNullOrWhiteSpace(value) ? "Macro" : value;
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
    public int StepCount => Steps.Count;
    public string StepCountText => StepCount == 0 ? "Chưa ghi thao tác nào" : Loc.Tf("Đã ghi {0} sự kiện phím", StepCount);
    public bool HasSteps => StepCount > 0;
    public ObservableCollection<MacroStepVm> Steps { get; } = new();
    public void RebuildStepsFromModel()
    {
        Steps.Clear();
        foreach (var s in Model.Steps)
            Steps.Add(new MacroStepVm(s, _onChanged, HandleDeleteStep, HandleMoveStepUp, HandleMoveStepDown, HandleMoveStepToTop, HandleMoveStepToBottom));
        RenumberSteps();
        OnPropertyChanged(nameof(StepCount));
        OnPropertyChanged(nameof(StepCountText));
        OnPropertyChanged(nameof(HasSteps));
    }
    private void RenumberSteps()
    {
        for (var i = 0; i < Steps.Count; i++) Steps[i].Index = i + 1;
    }
    private void SyncModelStepsFromVm()
    {
        Model.Steps = Steps.Select(s => s.Model).ToList();
        RenumberSteps();
        OnPropertyChanged(nameof(StepCount));
        OnPropertyChanged(nameof(StepCountText));
        OnPropertyChanged(nameof(HasSteps));
        _onChanged();
    }
    private void HandleDeleteStep(MacroStepVm step)
    {
        Steps.Remove(step);
        SyncModelStepsFromVm();
    }
    private void HandleMoveStepUp(MacroStepVm step)
    {
        var idx = Steps.IndexOf(step);
        if (idx <= 0) return;
        Steps.Move(idx, idx - 1);
        SyncModelStepsFromVm();
    }
    private void HandleMoveStepDown(MacroStepVm step)
    {
        var idx = Steps.IndexOf(step);
        if (idx < 0 || idx >= Steps.Count - 1) return;
        Steps.Move(idx, idx + 1);
        SyncModelStepsFromVm();
    }
    private void HandleMoveStepToTop(MacroStepVm step)
    {
        var idx = Steps.IndexOf(step);
        if (idx <= 0) return;
        Steps.Move(idx, 0);
        SyncModelStepsFromVm();
    }
    private void HandleMoveStepToBottom(MacroStepVm step)
    {
        var idx = Steps.IndexOf(step);
        if (idx < 0 || idx >= Steps.Count - 1) return;
        Steps.Move(idx, Steps.Count - 1);
        SyncModelStepsFromVm();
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
public partial class MacroViewModel : ObservableObject
{
    private readonly AppStateService _state;
    private readonly MacroRecorderService _recorder;
    private readonly MacroPlaybackService _playback;
    private readonly MacroEngineService _engine;
    private readonly MacroPanicService _panic;
    private readonly ModFileService _modFiles;
    private readonly ToastService _toast;
    private readonly WindowsToastService _winToast;
    private readonly DispatcherQueue _dispatcher;
    private readonly Action<string> _onPlaybackStarted;
    private readonly Action<string, MacroPlaybackService.StopReason> _onPlaybackStopped;
    private readonly Action _onPanicTriggered;
    private DispatcherQueueTimer? _restrictToGameRecordingTimer;
    public ObservableCollection<MacroItemVm> Macros { get; } = new();
    [ObservableProperty] private MacroItemVm? selected;
    public bool HasMacros => Macros.Count > 0;
    public bool NoMacros => !HasMacros;
    public MacroViewModel(AppStateService state, MacroRecorderService recorder, MacroPlaybackService playback, MacroEngineService engine, MacroPanicService panic, ModFileService modFiles, ToastService toast, WindowsToastService winToast)
    {
        _state = state;
        _recorder = recorder;
        _playback = playback;
        _engine = engine;
        _panic = panic;
        _modFiles = modFiles;
        _toast = toast;
        _winToast = winToast;
        _dispatcher = DispatcherQueue.GetForCurrentThread();
        _onPlaybackStarted = macroId => _dispatcher.TryEnqueue(() => HandlePlaybackStarted(macroId));
        _onPlaybackStopped = (macroId, reason) => _dispatcher.TryEnqueue(() => HandlePlaybackStopped(macroId, reason));
        _onPanicTriggered = () => _dispatcher.TryEnqueue(HandlePanicTriggered);
        _playback.PlaybackStarted += _onPlaybackStarted;
        _playback.PlaybackStopped += _onPlaybackStopped;
        _panic.PanicTriggered += _onPanicTriggered;
        foreach (var m in _state.Database.Macros)
        {
            MacroFileService.SaveMacroFile(_state.Database.Settings.DataPath, m);
            Macros.Add(new MacroItemVm(m, () => PersistMacro(m)));
        }
        Selected = Macros.FirstOrDefault();
    }
    private void PersistMacro(MacroDefinition model)
    {
        _state.SaveDatabase();
        MacroFileService.SaveMacroFile(_state.Database.Settings.DataPath, model);
    }
    public void Detach()
    {
        _playback.PlaybackStarted -= _onPlaybackStarted;
        _playback.PlaybackStopped -= _onPlaybackStopped;
        _panic.PanicTriggered -= _onPanicTriggered;
        _restrictToGameRecordingTimer?.Stop();
        // Xem MacroProViewModel.Detach: rời trang mà còn ghi thì recorder + engine
        // bị bỏ lại ở trạng thái khoá.
        if (Selected is { IsRecording: true }) StopRecordingFor(Selected);
        if (_playback.IsPlaying) _playback.RequestStop();
    }
    private void SaveDatabase() => _state.SaveDatabase();
    [RelayCommand]
    private void AddMacro()
    {
        var model = new MacroDefinition { Name = $"Macro {Macros.Count + 1}" };
        _state.Database.Macros.Add(model);
        MacroFileService.SaveMacroFile(_state.Database.Settings.DataPath, model);
        var vm = new MacroItemVm(model, () => PersistMacro(model));
        Macros.Add(vm);
        Selected = vm;
        SaveDatabase();
        OnPropertyChanged(nameof(HasMacros));
        OnPropertyChanged(nameof(NoMacros));
    }
    [RelayCommand]
    private void DeleteMacro(MacroItemVm? item)
    {
        item ??= Selected;
        if (item == null) return;
        if (_recorder.IsRecording && Selected == item) StopRecordingFor(item);
        if (_playback.ActiveMacroId == item.Id) _playback.RequestStop();
        var dataPath = _state.Database.Settings.DataPath;
        MacroFileService.SaveMacroFile(dataPath, item.Model);
        var macroFolder = MacroFileService.GetMacroFolder(dataPath, item.Id);
        var result = _modFiles.MoveModToTrash(macroFolder);
        if (!result.Success)
        {
            item.StatusText = Loc.Tf("Lỗi xoá macro: {0}", result.Error);
            _toast.Show(Loc.Tf("Lỗi xoá macro \"{0}\": {1}", item.Name, result.Error), isError: true);
            return;
        }
        _state.Database.Trash.Insert(0, new TrashEntry
        {
            Id = Guid.NewGuid().ToString("N"),
            ModName = item.Name,
            Category = "macro",
            Entity = "",
            OriginalFolder = macroFolder,
            TrashFolder = result.TrashFolder ?? "",
            Icon = "",
            DeletedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        });
        _state.Database.Macros.RemoveAll(m => m.Id == item.Id);
        Macros.Remove(item);
        if (ReferenceEquals(Selected, item)) Selected = Macros.FirstOrDefault();
        SaveDatabase();
        OnPropertyChanged(nameof(HasMacros));
        OnPropertyChanged(nameof(NoMacros));
        _toast.Show(Loc.Tf("🗑️ Đã chuyển vào thùng rác: {0}", item.Name));
    }
    public void SetSelectedTrigger(IReadOnlyCollection<int> vks) => Selected?.SetTriggerKeys(vks);
    [RelayCommand]
    private void StartRecording()
    {
        if (Selected == null) return;
        if (Selected.RestrictToGame && !_playback.IsGameForeground())
        {
            Selected.StatusText = Loc.T("⚠️ Không thể bắt đầu ghi — Game phải đang ở cửa sổ foreground (hoặc tắt \"Chỉ chạy trong Game\").");
            return;
        }
        var other = Macros.FirstOrDefault(m => m.IsRecording && !ReferenceEquals(m, Selected));
        if (other != null) StopRecordingFor(other);
        _engine.Lock();
        _recorder.Start();
        Selected.IsRecording = true;
        var activeOthers = FindOtherActiveMacros(Selected.Id);
        Selected.StatusText = activeOthers == null
            ? "🔴 Đang ghi... (đã tạm khoá mọi macro khác để tránh xung đột) hãy bấm các phím theo đúng thứ tự muốn phát lại, xong bấm \"Dừng ghi\"."
            : Loc.Tf("🔴 Đang ghi... (đã tạm khoá mọi macro khác để tránh xung đột) hãy bấm các phím theo đúng thứ tự muốn phát lại, xong bấm \"Dừng ghi\".\n⚠️ Đang có macro khác đã bật và có phím tắt riêng ({0}) — nếu thao tác bạn ghi trùng phím tắt của chúng, có thể xảy ra xung đột lúc phát lại.", activeOthers);
        _winToast.Show("🔴 Bắt đầu ghi Macro", Selected.Name);
        StartRestrictToGameRecordingWatch(Selected);
    }
    [RelayCommand]
    private void StopRecording()
    {
        if (Selected == null || !Selected.IsRecording) return;
        StopRecordingFor(Selected);
    }

    /// <summary>
    /// Phím thoát khẩn cấp đã dừng phát + nhả phím. Đóng ghi macro cho đúng cách
    /// (lưu bộ đệm + mở khoá engine) để item không kẹt ở trạng thái "Đang ghi".
    /// </summary>
    private void HandlePanicTriggered()
    {
        var recording = Macros.FirstOrDefault(m => m.IsRecording);
        if (recording != null) StopRecordingFor(recording);
        foreach (var m in Macros)
            if (m.IsPlaying) m.StatusText = Loc.T("⏹️ Đã dừng bằng phím thoát khẩn cấp.");
    }
    private string? FindOtherActiveMacros(string excludeId)
    {
        var names = _state.Database.Macros
            .Where(m => m.Enabled && m.TriggerKeys.Count > 0 && m.Id != excludeId)
            .Select(m => m.Name)
            .Concat(_state.Database.MacroPros
                .Where(m => m.Enabled && m.TriggerKeys.Count > 0)
                .Select(m => m.Name))
            .ToList();
        return names.Count == 0 ? null : string.Join(", ", names);
    }
    private void StartRestrictToGameRecordingWatch(MacroItemVm item)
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
        if (_playback.IsGameForeground()) return;
        sender.Stop();
        var item = Selected;
        StopRecordingFor(item);
        item.StatusText = Loc.T("⏹️ Đã tự dừng ghi — Game không còn ở cửa sổ foreground. Đã lưu lại thao tác ghi được tới lúc đó.");
        _winToast.Show("⏹️ Đã tự dừng ghi Macro", Loc.Tf("{0}: Game không còn ở cửa sổ foreground.", item.Name));
    }
    private void StopRecordingFor(MacroItemVm item)
    {
        _restrictToGameRecordingTimer?.Stop();
        var steps = _recorder.Stop();
        _engine.Unlock();
        item.Model.Steps = steps;
        item.RebuildStepsFromModel();
        item.IsRecording = false;
        var conflictWarning = FindTriggerConflict(item, steps);
        item.StatusText = steps.Count == 0
            ? "Chưa ghi được thao tác nào. Đã mở khoá lại mọi macro."
            : conflictWarning == null
                ? Loc.Tf("✅ Đã ghi {0} sự kiện phím. Đã mở khoá lại mọi macro.", steps.Count)
                : Loc.Tf("✅ Đã ghi {0} sự kiện phím. Đã mở khoá lại mọi macro.\n⚠️ Thao tác vừa ghi có lẫn phím trùng tổ hợp khởi chạy của: {1} — cân nhắc đổi tổ hợp phím tắt hoặc bấm phím khác khi ghi để tránh xung đột lúc phát lại.", steps.Count, conflictWarning);
        if (conflictWarning != null)
        {
            _toast.Show(Loc.Tf("⚠️ \"{0}\": thao tác vừa ghi trùng phím tắt của {1} — kiểm tra lại để tránh xung đột.", item.Name, conflictWarning), isError: true);
            _winToast.Show("⚠️ Trùng phím tắt", Loc.Tf("\"{0}\": trùng phím tắt của {1}.", item.Name, conflictWarning));
        }
        else
        {
            _toast.Show(steps.Count == 0
                ? Loc.Tf("Đã dừng ghi \"{0}\" — chưa ghi được thao tác nào. Mọi macro đã được mở khoá.", item.Name)
                : Loc.Tf("🔓 Đã dừng ghi \"{0}\" ({1} sự kiện) — mọi macro đã được mở khoá.", item.Name, steps.Count));
            _winToast.Show("⏹️ Đã dừng ghi Macro", steps.Count == 0
                ? Loc.Tf("{0}: chưa ghi được thao tác nào.", item.Name)
                : Loc.Tf("{0}: {1} sự kiện đã lưu.", item.Name, steps.Count));
        }
        PersistMacro(item.Model);
    }
    private string? FindTriggerConflict(MacroItemVm item, List<MacroStep> steps)
    {
        if (steps.Count == 0) return null;
        var usedKeys = steps.Select(s => s.VirtualKey).ToHashSet();
        var conflicting = _state.Database.Macros
            .Where(m => m.Enabled && m.TriggerKeys.Count > 0 && m.TriggerKeys.All(usedKeys.Contains))
            .Select(m => m.Id == item.Id ? Loc.Tf("{0} (chính macro này)", m.Name) : m.Name)
            .ToList();
        return conflicting.Count == 0 ? null : string.Join(", ", conflicting);
    }
    [RelayCommand]
    private void TestPlay(MacroItemVm? item)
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
    private void StopPlaying(MacroItemVm? item)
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
        _winToast.Show("▶️ Đang phát Macro", item.Name);
    }
    private void HandlePlaybackStopped(string macroId, MacroPlaybackService.StopReason reason)
    {
        var item = Macros.FirstOrDefault(m => m.Id == macroId);
        if (item == null) return;
        item.IsPlaying = false;
        var (text, toastReason) = reason switch
        {
            MacroPlaybackService.StopReason.RepeatCountReached => ("✅ Đã phát đủ số lần lặp.", "đủ số lần lặp"),
            MacroPlaybackService.StopReason.AnyKey => ("⏹️ Đã dừng (bấm phím bất kỳ).", "bấm phím bất kỳ"),
            MacroPlaybackService.StopReason.TriggerAgain => ("⏹️ Đã dừng (bấm lại tổ hợp phím tắt).", "bấm lại phím tắt"),
            MacroPlaybackService.StopReason.GameLostFocus => ("⏹️ Đã dừng — Game không còn ở cửa sổ foreground.", "Game mất foreground"),
            MacroPlaybackService.StopReason.Manual => ("⏹️ Đã dừng.", "thủ công"),
            _ => ("⚠️ Đã dừng do lỗi ngoài dự kiến.", "lỗi")
        };
        item.StatusText = text;
        _winToast.Show("⏹️ Đã dừng phát Macro", $"{item.Name} ({toastReason})");
    }
}
