using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
namespace HoYoLauncherModsWinUI.Services;
public sealed class GlobalKeyboardHookService : IDisposable
{
    public readonly struct KeyEventArgs
    {
        public KeyEventArgs(int virtualKey, bool isKeyDown, bool isInjected, long timestampMs)
        {
            VirtualKey = virtualKey;
            IsKeyDown = isKeyDown;
            IsInjected = isInjected;
            TimestampMs = timestampMs;
        }
        public int VirtualKey { get; }
        public bool IsKeyDown { get; }
        public bool IsInjected { get; }
        public long TimestampMs { get; }
    }
    public event Action<KeyEventArgs>? KeyEvent;
    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);
    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;
    private const uint LLKHF_INJECTED = 0x00000010;
    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);
    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);
    private const int MaxRetryAttempts = 5;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(400);
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private HookProc? _hookProc;
    private IntPtr _hookHandle = IntPtr.Zero;
    private DispatcherQueueTimer? _retryTimer;
    private int _retryAttempt;
    public bool IsActive => _hookHandle != IntPtr.Zero;
    public event Action? HookInstallFailedPermanently;
    public void Start()
    {
        if (_hookHandle != IntPtr.Zero || _retryTimer != null) return;
        _retryAttempt = 0;
        TryInstallHook();
    }
    private void TryInstallHook()
    {
        _retryAttempt++;
        _hookProc = HookCallback;
        using var curModule = Process.GetCurrentProcess().MainModule;
        var hMod = curModule != null ? GetModuleHandle(curModule.ModuleName) : IntPtr.Zero;
        _hookHandle = SetWindowsHookEx(WH_KEYBOARD_LL, _hookProc, hMod, 0);
        if (_hookHandle != IntPtr.Zero)
        {
            _retryTimer?.Stop();
            _retryTimer = null;
            return;
        }
        var lastError = Marshal.GetLastWin32Error();
        Debug.WriteLine($"[GlobalKeyboardHookService] SetWindowsHookEx thất bại (lần {_retryAttempt}/{MaxRetryAttempts}), GetLastError={lastError}.");
        if (_retryAttempt >= MaxRetryAttempts)
        {
            _retryTimer?.Stop();
            _retryTimer = null;
            HookInstallFailedPermanently?.Invoke();
            return;
        }
        if (_retryTimer == null)
        {
            var dispatcher = DispatcherQueue.GetForCurrentThread();
            _retryTimer = dispatcher.CreateTimer();
            _retryTimer.Interval = RetryDelay;
            _retryTimer.IsRepeating = false;
            _retryTimer.Tick += (_, _) => TryInstallHook();
        }
        _retryTimer.Start();
    }
    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            try
            {
                var msg = wParam.ToInt32();
                if (msg is WM_KEYDOWN or WM_KEYUP or WM_SYSKEYDOWN or WM_SYSKEYUP)
                {
                    var data = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                    var isDown = msg is WM_KEYDOWN or WM_SYSKEYDOWN;
                    var injected = (data.flags & LLKHF_INJECTED) != 0;
                    KeyEvent?.Invoke(new KeyEventArgs((int)data.vkCode, isDown, injected, _clock.ElapsedMilliseconds));
                }
            }
            catch {   }
        }
        return CallNextHookEx(_hookHandle, nCode, wParam, lParam);
    }
    public void Dispose()
    {
        _retryTimer?.Stop();
        _retryTimer = null;
        if (_hookHandle != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hookHandle);
            _hookHandle = IntPtr.Zero;
        }
    }
}
