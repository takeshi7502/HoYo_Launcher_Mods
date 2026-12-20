using System;
using System.Collections.Generic;
using System.Diagnostics;
using HoYoLauncherModsWinUI.Models;
namespace HoYoLauncherModsWinUI.Services;
public sealed class MacroProRecorderService
{
    private const int MaxSteps = 500_000;
    private readonly GlobalKeyboardHookService _keyHook;
    private readonly RawMouseInputService _mouseHook;
    private readonly AppStateService _state;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly object _lock = new();
    private bool _recording;
    private long _lastEventMs;
    private List<MacroProStep>? _buffer;
    private bool _toggleKeyHeld;
    public event Action? ToggleHotkeyPressed;
    public MacroProRecorderService(GlobalKeyboardHookService keyHook, RawMouseInputService mouseHook, AppStateService state)
    {
        _keyHook = keyHook;
        _mouseHook = mouseHook;
        _state = state;
        _keyHook.KeyEvent += OnKeyEvent;
        _mouseHook.MouseEvent += OnMouseEvent;
    }
    public bool IsRecording => _recording;
    public void Start()
    {
        lock (_lock)
        {
            _buffer = new List<MacroProStep>();
            _lastEventMs = 0;
            _recording = true;
        }
    }
    public List<MacroProStep> Stop()
    {
        lock (_lock)
        {
            _recording = false;
            var result = _buffer ?? new List<MacroProStep>();
            _buffer = null;
            return result;
        }
    }
    private void OnKeyEvent(GlobalKeyboardHookService.KeyEventArgs e)
    {
        if (e.IsInjected) return;
        var toggleVk = _state.Database.MacroProRecordToggleKey;
        if (toggleVk != 0 && e.VirtualKey == toggleVk)
        {
            if (e.IsKeyDown)
            {
                if (!_toggleKeyHeld)
                {
                    _toggleKeyHeld = true;
                    ToggleHotkeyPressed?.Invoke();
                }
            }
            else
            {
                _toggleKeyHeld = false;
            }
            return;
        }
        lock (_lock)
        {
            if (!_recording || _buffer == null) return;
            AppendStep(new MacroProStep
            {
                Kind = e.IsKeyDown ? MacroProEventKind.KeyDown : MacroProEventKind.KeyUp,
                VirtualKey = e.VirtualKey
            });
        }
    }
    private void OnMouseEvent(RawMouseInputService.RawMouseEventArgs e)
    {
        lock (_lock)
        {
            if (!_recording || _buffer == null) return;
            var chargeDelay = true;
            if (e.Dx != 0 || e.Dy != 0)
            {
                AppendStep(new MacroProStep { Kind = MacroProEventKind.MouseMove, Dx = e.Dx, Dy = e.Dy }, chargeDelay);
                chargeDelay = false;
            }
            var flags = e.ButtonFlags;
            if ((flags & RawMouseInputService.RI_MOUSE_LEFT_BUTTON_DOWN) != 0) { AppendStep(Btn(MacroMouseButton.Left, true), chargeDelay); chargeDelay = false; }
            if ((flags & RawMouseInputService.RI_MOUSE_LEFT_BUTTON_UP) != 0) { AppendStep(Btn(MacroMouseButton.Left, false), chargeDelay); chargeDelay = false; }
            if ((flags & RawMouseInputService.RI_MOUSE_RIGHT_BUTTON_DOWN) != 0) { AppendStep(Btn(MacroMouseButton.Right, true), chargeDelay); chargeDelay = false; }
            if ((flags & RawMouseInputService.RI_MOUSE_RIGHT_BUTTON_UP) != 0) { AppendStep(Btn(MacroMouseButton.Right, false), chargeDelay); chargeDelay = false; }
            if ((flags & RawMouseInputService.RI_MOUSE_MIDDLE_BUTTON_DOWN) != 0) { AppendStep(Btn(MacroMouseButton.Middle, true), chargeDelay); chargeDelay = false; }
            if ((flags & RawMouseInputService.RI_MOUSE_MIDDLE_BUTTON_UP) != 0) { AppendStep(Btn(MacroMouseButton.Middle, false), chargeDelay); chargeDelay = false; }
            if ((flags & RawMouseInputService.RI_MOUSE_BUTTON_4_DOWN) != 0) { AppendStep(Btn(MacroMouseButton.X1, true), chargeDelay); chargeDelay = false; }
            if ((flags & RawMouseInputService.RI_MOUSE_BUTTON_4_UP) != 0) { AppendStep(Btn(MacroMouseButton.X1, false), chargeDelay); chargeDelay = false; }
            if ((flags & RawMouseInputService.RI_MOUSE_BUTTON_5_DOWN) != 0) { AppendStep(Btn(MacroMouseButton.X2, true), chargeDelay); chargeDelay = false; }
            if ((flags & RawMouseInputService.RI_MOUSE_BUTTON_5_UP) != 0) { AppendStep(Btn(MacroMouseButton.X2, false), chargeDelay); chargeDelay = false; }
            if ((flags & RawMouseInputService.RI_MOUSE_WHEEL) != 0)
                AppendStep(new MacroProStep { Kind = MacroProEventKind.MouseWheel, WheelDelta = e.WheelDelta }, chargeDelay);
        }
    }
    private static MacroProStep Btn(MacroMouseButton button, bool down) => new()
    {
        Kind = down ? MacroProEventKind.MouseButtonDown : MacroProEventKind.MouseButtonUp,
        Button = button
    };
    private void AppendStep(MacroProStep step, bool chargeDelay = true)
    {
        var now = _clock.ElapsedMilliseconds;
        if (chargeDelay)
        {
            step.DelayMs = _lastEventMs == 0 ? 0 : (int)Math.Clamp(now - _lastEventMs, 0, 60_000);
            _lastEventMs = now;
        }
        _buffer!.Add(step);
        if (_buffer.Count >= MaxSteps) _recording = false;
    }
}
