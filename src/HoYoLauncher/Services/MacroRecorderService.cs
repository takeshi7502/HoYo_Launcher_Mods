using System;
using System.Collections.Generic;
using HoYoLauncherModsWinUI.Models;
namespace HoYoLauncherModsWinUI.Services;
public sealed class MacroRecorderService
{
    private readonly GlobalKeyboardHookService _hook;
    private readonly object _lock = new();
    private bool _recording;
    private long _lastEventMs;
    private List<MacroStep>? _buffer;
    public MacroRecorderService(GlobalKeyboardHookService hook)
    {
        _hook = hook;
        _hook.KeyEvent += OnKeyEvent;
    }
    public bool IsRecording => _recording;
    public void Start()
    {
        lock (_lock)
        {
            _buffer = new List<MacroStep>();
            _lastEventMs = 0;
            _recording = true;
        }
    }
    public List<MacroStep> Stop()
    {
        lock (_lock)
        {
            _recording = false;
            var result = _buffer ?? new List<MacroStep>();
            _buffer = null;
            return result;
        }
    }
    private void OnKeyEvent(GlobalKeyboardHookService.KeyEventArgs e)
    {
        if (e.IsInjected) return;
        lock (_lock)
        {
            if (!_recording || _buffer == null) return;
            var delay = _lastEventMs == 0 ? 0 : (int)Math.Clamp(e.TimestampMs - _lastEventMs, 0, 60_000);
            _lastEventMs = e.TimestampMs;
            _buffer.Add(new MacroStep
            {
                Kind = e.IsKeyDown ? MacroActionKind.KeyDown : MacroActionKind.KeyUp,
                VirtualKey = e.VirtualKey,
                DelayMs = delay
            });
        }
    }
}
