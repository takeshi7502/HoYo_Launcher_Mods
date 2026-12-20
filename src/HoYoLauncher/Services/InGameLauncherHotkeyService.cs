using System;
using System.Collections.Generic;

namespace HoYoLauncherModsWinUI.Services;

public sealed class InGameLauncherHotkeyService : IDisposable
{
    private const int VkShift = 0x10;
    private const int VkControl = 0x11;
    private const int VkMenu = 0x12;
    private const int VkLWin = 0x5B;
    private const int VkRWin = 0x5C;
    private readonly GlobalKeyboardHookService _hook;
    private readonly AppStateService _state;
    private readonly GameForegroundWatcher _foreground;
    private readonly HashSet<int> _heldKeys = new();
    private bool _triggerHeld;
    private int _triggerVk;
    public event Action? HotkeyPressed;
    public InGameLauncherHotkeyService(GlobalKeyboardHookService hook, AppStateService state)
    {
        _hook = hook;
        _state = state;
        _foreground = new GameForegroundWatcher(state);
        _hook.KeyEvent += OnKeyEvent;
    }
    private void OnKeyEvent(GlobalKeyboardHookService.KeyEventArgs e)
    {
        if (e.IsInjected) return;
        var vk = TriggerKeyNormalizer.Normalize(e.VirtualKey);
        if (!e.IsKeyDown)
        {
            _heldKeys.Remove(vk);
            if (_triggerHeld && vk == _triggerVk) _triggerHeld = false;
            return;
        }
        _heldKeys.Add(vk);
        var s = _state.Database.Settings;
        if (!s.InGameHotkeyEnabled) return;
        var mainVk = s.InGameHotkeyVirtualKey;
        if (mainVk == 0) return;
        if (TriggerKeyNormalizer.Normalize(mainVk) != vk) return;
        if (_triggerHeld) return;
        _triggerHeld = true;
        _triggerVk = vk;
        if (!ModifiersMatch(s.InGameHotkeyModifiers)) return;
        if (!_foreground.IsGameForeground()) return;
        HotkeyPressed?.Invoke();
    }
    private bool ModifiersMatch(int required)
    {
        uint held = 0;
        if (_heldKeys.Contains(VkControl)) held |= ShellIntegrationService.MOD_CONTROL;
        if (_heldKeys.Contains(VkMenu)) held |= ShellIntegrationService.MOD_ALT;
        if (_heldKeys.Contains(VkShift)) held |= ShellIntegrationService.MOD_SHIFT;
        if (_heldKeys.Contains(VkLWin) || _heldKeys.Contains(VkRWin)) held |= ShellIntegrationService.MOD_WIN;
        return held == (uint)required;
    }
    public void Dispose() => _hook.KeyEvent -= OnKeyEvent;
}
