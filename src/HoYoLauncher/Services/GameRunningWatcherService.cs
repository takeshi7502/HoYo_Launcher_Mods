using System;
using System.Threading;
using HoYoLauncherModsWinUI.Models;
namespace HoYoLauncherModsWinUI.Services;
public sealed class GameRunningWatcherService : IDisposable
{
    private readonly AppStateService _state;
    private readonly LaunchService _launch;
    private Timer? _timer;
    private bool _lastState;
    private bool _lastHookRisk;
    private int _isPolling;
    public event EventHandler<bool>? GameRunningChanged;
    public event EventHandler<bool>? GameHookRiskChanged;
    public event EventHandler<bool>? GameTick;
    public bool LastGameRunning => _lastState;
    public GameRunningWatcherService(AppStateService state, LaunchService launch)
    {
        _state = state;
        _launch = launch;
    }
    public void Start()
    {
        _timer ??= new Timer(_ => Poll(), null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
    }
    private void Poll()
    {
        if (Interlocked.Exchange(ref _isPolling, 1) == 1) return;
        try
        {
            var settings = _state.Database.Settings;
            var running = _launch.IsGameRunning(settings);
            GameTick?.Invoke(this, running);
            if (running != _lastState)
            {
                _lastState = running;
                GameRunningChanged?.Invoke(this, running);
            }
            var hookRisk = running && DetectHookRisk(settings);
            if (hookRisk != _lastHookRisk)
            {
                _lastHookRisk = hookRisk;
                GameHookRiskChanged?.Invoke(this, hookRisk);
            }
        }
        catch {   }
        finally { Interlocked.Exchange(ref _isPolling, 0); }
    }
    private bool DetectHookRisk(LauncherSettings settings)
    {
        if (ElevationService.IsRunningAsAdmin()) return false;
        var procs = _launch.GetRunningGameProcesses(settings);
        if (procs.Length == 0) return false;
        try
        {
            var launcherLevel = ElevationService.GetCurrentIntegrityLevel();
            foreach (var p in procs)
            {
                ProcessIntegrityLevel gameLevel;
                try { gameLevel = ElevationService.GetIntegrityLevelByProcessId(p.Id); }
                catch { gameLevel = ProcessIntegrityLevel.Unknown; }
                if (gameLevel == ProcessIntegrityLevel.Unknown) return true;
                if (gameLevel > launcherLevel) return true;
            }
            return false;
        }
        finally
        {
            foreach (var p in procs) p.Dispose();
        }
    }
    public void Dispose() => _timer?.Dispose();
}
