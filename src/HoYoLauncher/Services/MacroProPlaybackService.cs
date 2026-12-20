using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using HoYoLauncherModsWinUI.Models;
namespace HoYoLauncherModsWinUI.Services;
public sealed class MacroProPlaybackService
{
    public enum StopReason
    {
        Manual,
        AnyKey,
        TriggerAgain,
        RepeatCountReached,
        GameLostFocus,
        Error
    }
    private readonly MacroInputSenderService _sender;
    private readonly GameForegroundWatcher _foreground;
    private readonly object _lock = new();
    /// <summary>
    /// Trễ lịch quá ngưỡng này thì bỏ phần bù (không phát dồn). 40 ms ≈ 2–3 frame game:
    /// đủ để không lệch nhịp, nhưng không bao giờ tạo ra một chùm sự kiện chuột.
    /// </summary>
    private const long BurstResyncMs = 40;
    private CancellationTokenSource? _cts;
    private volatile bool _stopRequested;
    private string? _activeMacroId;
    public event Action<string>? PlaybackStarted;
    public event Action<string, StopReason>? PlaybackStopped;
    public bool IsPlaying => _activeMacroId != null;
    public string? ActiveMacroId => _activeMacroId;
    public MacroProPlaybackService(MacroInputSenderService sender, AppStateService state)
    {
        _sender = sender;
        _foreground = new GameForegroundWatcher(state);
    }
    public bool Start(MacroProDefinition macro)
    {
        CancellationTokenSource cts;
        lock (_lock)
        {
            if (_activeMacroId != null) return false;
            if (macro.Steps.Count == 0) return false;
            if (macro.RestrictToGame && !IsGameForeground()) return false;
            _stopRequested = false;
            _activeMacroId = macro.Id;
            _cts = cts = new CancellationTokenSource();
        }
        DiagnosticsLog.Append("Macro/Pro", $"Bắt đầu phát \"{macro.Name}\" ({macro.Steps.Count:N0} bước, dừng: {macro.StopMode}).");
        PlaybackStarted?.Invoke(macro.Id);
        _ = Task.Run(() => RunLoop(macro.Clone(), cts.Token));
        return true;
    }
    public void RequestStop() => _stopRequested = true;
    private void RunLoop(MacroProDefinition macro, CancellationToken ct)
    {
        var reason = StopReason.Manual;
        var rng = new Random();
        var heldKeys = new HashSet<int>();
        var heldButtons = new HashSet<MacroMouseButton>();
        Func<bool> aborted = () => _stopRequested || ct.IsCancellationRequested;
        using var timerScope = new MacroPreciseWait.ResolutionScope();
        var clock = Stopwatch.StartNew();
        long dueMs = 0;
        try
        {
            var iteration = 0;
            while (true)
            {
                if (_stopRequested || ct.IsCancellationRequested) { reason = StopReason.Manual; break; }
                if (macro.RestrictToGame && !IsGameForeground()) { reason = StopReason.GameLostFocus; break; }
                var interrupted = false;
                foreach (var step in macro.Steps)
                {
                    if (_stopRequested || ct.IsCancellationRequested) { reason = StopReason.Manual; interrupted = true; break; }
                    if (macro.RestrictToGame && !IsGameForeground()) { reason = StopReason.GameLostFocus; interrupted = true; break; }
                    var jitter = macro.JitterMaxMs > 0
                        ? (rng.Next(0, 2) == 0 ? 1 : -1) * rng.Next(macro.JitterMinMs, macro.JitterMaxMs + 1)
                        : 0;
                    dueMs += Math.Max(0, step.DelayMs + jitter);
                    var now = clock.ElapsedMilliseconds;
                    // Nếu lịch bị trễ (GC pause, máy lag), đừng "đuổi" bằng cách bắn dồn
                    // hàng trăm sự kiện chuột trong vài ms — chuột sẽ nhảy loạn khắp màn hình.
                    // Chỉ đồng bộ lại mốc thời gian rồi đi tiếp.
                    if (dueMs < now - BurstResyncMs) dueMs = now;
                    if (!MacroPreciseWait.Until(clock, dueMs, aborted)) { reason = StopReason.Manual; interrupted = true; break; }
                    switch (step.Kind)
                    {
                        case MacroProEventKind.KeyDown:
                            _sender.SendKeyDown(step.VirtualKey);
                            heldKeys.Add(step.VirtualKey);
                            break;
                        case MacroProEventKind.KeyUp:
                            _sender.SendKeyUp(step.VirtualKey);
                            heldKeys.Remove(step.VirtualKey);
                            break;
                        case MacroProEventKind.MouseMove:
                            _sender.SendMouseMove(step.Dx, step.Dy);
                            break;
                        case MacroProEventKind.MouseButtonDown:
                            _sender.SendMouseButton(step.Button, true);
                            heldButtons.Add(step.Button);
                            break;
                        case MacroProEventKind.MouseButtonUp:
                            _sender.SendMouseButton(step.Button, false);
                            heldButtons.Remove(step.Button);
                            break;
                        case MacroProEventKind.MouseWheel:
                            _sender.SendMouseWheel(step.WheelDelta);
                            break;
                    }
                }
                if (interrupted) break;
                iteration++;
                if (macro.StopMode == MacroStopMode.RepeatCount && iteration >= Math.Max(1, macro.RepeatCount))
                {
                    reason = StopReason.RepeatCountReached;
                    break;
                }
            }
        }
        catch
        {
            reason = StopReason.Error;
        }
        finally
        {
            foreach (var vk in heldKeys)
            {
                try { _sender.SendKeyUp(vk); } catch {   }
            }
            foreach (var btn in heldButtons)
            {
                try { _sender.SendMouseButton(btn, false); } catch {   }
            }
            lock (_lock)
            {
                _activeMacroId = null;
                _cts = null;
            }
            DiagnosticsLog.Append("Macro/Pro", $"Dừng phát \"{macro.Name}\" — lý do: {reason}.");
            PlaybackStopped?.Invoke(macro.Id, reason);
        }
    }
    public bool IsGameForeground() => _foreground.IsGameForeground();
}
