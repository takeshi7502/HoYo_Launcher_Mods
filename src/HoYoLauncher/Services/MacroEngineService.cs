using System;
using System.Collections.Generic;
using System.Linq;
using HoYoLauncherModsWinUI.Models;
namespace HoYoLauncherModsWinUI.Services;
public sealed class MacroEngineService : IDisposable
{
    private readonly GlobalKeyboardHookService _hook;
    private readonly MacroPlaybackService _playback;
    private readonly MacroProPlaybackService _proPlayback;
    private readonly AppStateService _state;
    private readonly HashSet<int> _heldKeys = new();
    private bool _started;
    private volatile bool _locked;
    public MacroEngineService(GlobalKeyboardHookService hook, MacroPlaybackService playback, MacroProPlaybackService proPlayback, AppStateService state)
    {
        _hook = hook;
        _playback = playback;
        _proPlayback = proPlayback;
        _state = state;
    }
    public bool IsLocked => _locked;
    public void Lock()
    {
        _locked = true;
        // Đang ghi macro thì mọi key-event bị bỏ qua (kể cả key-up) → xoá danh sách
        // để phím không bị "kẹt" và macro vẫn dừng được bằng phím tắt.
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
        if (_playback.IsPlaying)
        {
            var active = FindMacroById(_playback.ActiveMacroId);
            if (active != null && active.StopMode == MacroStopMode.AnyKey)
            {
                _playback.RequestStop();
                return;
            }
        }
        if (!wasHeld) CheckChordCompleted();
    }
    private void CheckChordCompleted()
    {
        foreach (var macro in _state.Database.Macros)
        {
            if (!macro.Enabled || macro.TriggerKeys.Count == 0) continue;
            if (!macro.TriggerKeys.Select(TriggerKeyNormalizer.Normalize).All(_heldKeys.Contains)) continue;
            if (_playback.IsPlaying)
            {
                if (_playback.ActiveMacroId == macro.Id && macro.StopMode == MacroStopMode.TriggerAgain)
                    _playback.RequestStop();
                continue;
            }
            if (_proPlayback.IsPlaying) continue;
            _playback.Start(macro);
        }
    }
    private MacroDefinition? FindMacroById(string? id) =>
        id == null ? null : _state.Database.Macros.FirstOrDefault(m => m.Id == id);
    public void Dispose()
    {
        _hook.KeyEvent -= OnKeyEvent;
    }
}
