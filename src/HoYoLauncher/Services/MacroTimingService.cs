using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using HoYoLauncherModsWinUI.Models;
namespace HoYoLauncherModsWinUI.Services;
internal static class MacroPreciseWait
{
    [DllImport("winmm.dll")]
    private static extern uint timeBeginPeriod(uint uPeriod);
    [DllImport("winmm.dll")]
    private static extern uint timeEndPeriod(uint uPeriod);
    private static readonly object Sync = new();
    private static int _users;
    public sealed class ResolutionScope : IDisposable
    {
        private bool _disposed;
        public ResolutionScope()
        {
            lock (Sync)
            {
                if (_users++ == 0) timeBeginPeriod(1);
            }
        }
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            lock (Sync)
            {
                if (_users > 0 && --_users == 0) timeEndPeriod(1);
            }
        }
    }
    public static bool Until(Stopwatch clock, long targetMs, Func<bool> aborted)
    {
        var targetTicks = (long)(targetMs * (Stopwatch.Frequency / 1000.0));
        while (true)
        {
            if (aborted()) return false;
            var remainTicks = targetTicks - clock.ElapsedTicks;
            if (remainTicks <= 0) return !aborted();
            var remainMs = remainTicks * 1000.0 / Stopwatch.Frequency;
            if (remainMs > 2.0)
            {
                var chunk = (int)Math.Min(remainMs - 1.0, 20.0);
                Thread.Sleep(chunk >= 1 ? chunk : 1);
            }
            else if (remainMs > 0.5)
            {
                Thread.Sleep(1);
            }
            else
            {
                Thread.SpinWait(64);
            }
        }
    }
}
internal sealed class GameForegroundWatcher
{
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly AppStateService _state;
    private int _gamePid;
    private long _gamePidCheckedAt;
    private int _notGamePid;
    private long _notGamePidCheckedAt;
    private const long PositiveCacheMs = 5_000;
    private const long NegativeCacheMs = 300;
    public GameForegroundWatcher(AppStateService state) => _state = state;
    public bool IsGameForeground()
    {
        try
        {
            var hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return false;
            GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == 0) return false;
            var now = _clock.ElapsedMilliseconds;
            if (_gamePid != 0 && pid == _gamePid && now - _gamePidCheckedAt <= PositiveCacheMs)
                return true;
            if (_notGamePid != 0 && pid == _notGamePid && now - _notGamePidCheckedAt <= NegativeCacheMs)
                return false;
            var isGame = ResolveIsGame((int)pid);
            if (isGame)
            {
                _gamePid = (int)pid;
                _gamePidCheckedAt = now;
            }
            else
            {
                _notGamePid = (int)pid;
                _notGamePidCheckedAt = now;
            }
            return isGame;
        }
        catch
        {
            return false;
        }
    }
    private bool ResolveIsGame(int pid)
    {
        var gameExe = _state.Database.Settings.GameExe;
        if (string.IsNullOrWhiteSpace(gameExe)) return false;
        var expectedName = Path.GetFileNameWithoutExtension(gameExe);
        if (string.IsNullOrEmpty(expectedName)) return false;
        using var proc = Process.GetProcessById(pid);
        return string.Equals(proc.ProcessName, expectedName, StringComparison.OrdinalIgnoreCase);
    }
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
}
