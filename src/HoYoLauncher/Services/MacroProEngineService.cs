using System;
using System.Collections.Generic;
using System.Linq;
using HoYoLauncherModsWinUI.Models;
namespace HoYoLauncherModsWinUI.Services;
public sealed class MacroProEngineService : IDisposable
{
    private readonly GlobalKeyboardHookService _hook;
    private readonly MacroProPlaybackService _proPlayback;
    private readonly MacroPlaybackService _basicPlayback;
    private readonly AppStateService _state;
    private readonly HashSet<int> _heldKeys = new();
    private bool _started;
    private volatile bool _locked;
    public MacroProEngineService(GlobalKeyboardHookService hook, MacroProPlaybackService proPlayback, MacroPlaybackService basicPlayback, AppStateService state)
    {
        _hook = hook;
        _proPlayback = proPlayback;
        _basicPlayback = basicPlayback;
        _state = state;
    }
    public bool IsLocked => _locked;
    public void Lock()
    {
        _locked = true;
        // Khi khoá (đang ghi macro) mọi key-event bị bỏ qua, kể cả key-up — nếu giữ
        // nguyên danh sách thì phím sẽ "kẹt" vĩnh viễn và macro không dừng được
        // bằng phím tắt của nó nữa.
        _heldKeys.Clear();
    }
    public void Unlock()
    {
        _heldKeys.Clear();
        _locked = false;
    }
    public void Start()
    {
        if (_started) return;
        _started = true;
        _hook.Start();
        _hook.KeyEvent += OnKeyEvent;
    }
    private void OnKeyEvent(GlobalKeyboardHookService.KeyEventArgs e)
    {
        if (e.IsInjected) return;
        var vk = TriggerKeyNormalizer.Normalize(e.VirtualKey);
        if (!e.IsKeyDown)
        {
            // Luôn xử lý key-up, kể cả lúc đang khoá — xem Lock().
            _heldKeys.Remove(vk);
            return;
        }
        if (_locked) return;
        var wasHeld = _heldKeys.Contains(vk);
        if (!wasHeld) _heldKeys.Add(vk);
        if (_proPlayback.IsPlaying)
        {
            var active = FindMacroById(_proPlayback.ActiveMacroId);
            if (active != null && active.StopMode == MacroStopMode.AnyKey)
            {
                _proPlayback.RequestStop();
                return;
            }
        }
        if (!wasHeld) CheckChordCompleted();
    }
    private void CheckChordCompleted()
    {
        foreach (var macro in _state.Database.MacroPros)
        {
            if (!macro.Enabled || macro.TriggerKeys.Count == 0) continue;
            if (!macro.TriggerKeys.Select(TriggerKeyNormalizer.Normalize).All(_heldKeys.Contains)) continue;
            if (_proPlayback.IsPlaying)
            {
                if (_proPlayback.ActiveMacroId == macro.Id && macro.StopMode == MacroStopMode.TriggerAgain)
                    _proPlayback.RequestStop();
                continue;
            }
            if (_basicPlayback.IsPlaying) continue;
            _proPlayback.Start(macro);
        }
    }
    private MacroProDefinition? FindMacroById(string? id) =>
        id == null ? null : _state.Database.MacroPros.FirstOrDefault(m => m.Id == id);
    public void Dispose()
    {
        _hook.KeyEvent -= OnKeyEvent;
    }
}
