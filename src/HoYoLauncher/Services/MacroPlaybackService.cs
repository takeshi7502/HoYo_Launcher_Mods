using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using HoYoLauncherModsWinUI.Models;
namespace HoYoLauncherModsWinUI.Services;
public sealed class MacroPlaybackService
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
    /// <summary>Trễ lịch quá ngưỡng này thì đồng bộ lại mốc thay vì phát bù dồn (xem MacroProPlaybackService).</summary>
    private const long BurstResyncMs = 40;
    private CancellationTokenSource? _cts;
    private volatile bool _stopRequested;
    private string? _activeMacroId;
    public event Action<string>? PlaybackStarted;
    public event Action<string, StopReason>? PlaybackStopped;
    public bool IsPlaying => _activeMacroId != null;
    public string? ActiveMacroId => _activeMacroId;
    public MacroPlaybackService(MacroInputSenderService sender, AppStateService state)
    {
        _sender = sender;
        _foreground = new GameForegroundWatcher(state);
    }
    public bool Start(MacroDefinition macro)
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
        PlaybackStarted?.Invoke(macro.Id);
        DiagnosticsLog.Append("Macro/CoBan", $"Bắt đầu phát \"{macro.Name}\" ({macro.Steps.Count:N0} bước, dừng: {macro.StopMode}).");
        _ = Task.Run(() => RunLoop(macro.Clone(), cts.Token));
        return true;
    }
    public void RequestStop() => _stopRequested = true;
    private void RunLoop(MacroDefinition macro, CancellationToken ct)
    {
        var reason = StopReason.Manual;
        var rng = new Random();
        var heldVks = new System.Collections.Generic.HashSet<int>();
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
                    if (dueMs < now - BurstResyncMs) dueMs = now;
                    if (!MacroPreciseWait.Until(clock, dueMs, aborted)) { reason = StopReason.Manual; interrupted = true; break; }
                    if (step.Kind == MacroActionKind.KeyDown)
                    {
                        _sender.SendKeyDown(step.VirtualKey);
                        heldVks.Add(step.VirtualKey);
                    }
                    else
                    {
                        _sender.SendKeyUp(step.VirtualKey);
                        heldVks.Remove(step.VirtualKey);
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
            foreach (var vk in heldVks)
            {
                try { _sender.SendKeyUp(vk); } catch {   }
            }
            lock (_lock)
            {
                _activeMacroId = null;
                _cts = null;
            }
            DiagnosticsLog.Append("Macro/CoBan", $"Dừng phát \"{macro.Name}\" — lý do: {reason}.");
            PlaybackStopped?.Invoke(macro.Id, reason);
        }
    }
    public bool IsGameForeground() => _foreground.IsGameForeground();
}
