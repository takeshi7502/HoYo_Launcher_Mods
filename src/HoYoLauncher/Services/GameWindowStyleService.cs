using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
namespace HoYoLauncherModsWinUI.Services;
/// <summary>
/// Ép cửa sổ game sang Windowed Borderless.
///
/// NGUYÊN TẮC: chỉ can thiệp một số lần RẤT NHỎ cho mỗi cửa sổ, và tuyệt đối không
/// "giành cửa sổ" với game. Mỗi lần SetWindowPos lên cửa sổ đang chơi, game sẽ:
///   • bỏ ClipCursor (con trỏ chuột được thả ra rồi tự kẹp lại → chuột nhảy),
///   • tái tạo swapchain khi nhận WM_SIZE/WM_NCCALCSIZE,
///   • cướp lại focus nếu cờ SWP_NOACTIVATE không được đặt.
/// Lặp lại 2 giây một lần (bản cũ) vì thế làm chuột "mất kiểm soát" liên tục.
/// Nếu game trả style/kích thước về như cũ thì ta DỪNG HẲN, không thử lại nữa.
/// </summary>
public sealed class GameWindowStyleService
{
    private const int GWL_STYLE = -16;
    private const long WS_POPUP = 0x80000000L;
    private const long WS_CAPTION = 0x00C00000L;
    private const long WS_THICKFRAME = 0x00040000L;
    private const long WS_SYSMENU = 0x00080000L;
    private const long WS_MINIMIZEBOX = 0x00020000L;
    private const long WS_MAXIMIZEBOX = 0x00010000L;
    private const int SW_RESTORE = 9;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_FRAMECHANGED = 0x0020;
    private const uint SWP_SHOWWINDOW = 0x0040;
    private const uint MONITOR_DEFAULTTONEAREST = 2;
    /// <summary>Số lần can thiệp tối đa vào MỘT cửa sổ game trong cả phiên.</summary>
    private const int MaxAttempts = 3;
    /// <summary>Khoảng cách tối thiểu giữa hai lần can thiệp (ms).</summary>
    private const long RetryCooldownMs = 4000;
    /// <summary>Dung sai kích thước (px) khi so cửa sổ với màn hình.</summary>
    private const int SizeTolerancePx = 4;
    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left; public int Top; public int Right; public int Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }
    /// <summary>Ảnh chụp style + hình học cửa sổ, dùng để biết game có thật sự nhận thay đổi không.</summary>
    private readonly struct Snapshot : IEquatable<Snapshot>
    {
        public readonly long Style;
        public readonly int Left;
        public readonly int Top;
        public readonly int Width;
        public readonly int Height;
        public Snapshot(long style, int left, int top, int width, int height)
        {
            Style = style;
            Left = left;
            Top = top;
            Width = width;
            Height = height;
        }
        public bool Equals(Snapshot o)
            => Style == o.Style && Left == o.Left && Top == o.Top && Width == o.Width && Height == o.Height;
        public override bool Equals(object? obj) => obj is Snapshot s && Equals(s);
        public override int GetHashCode() => HashCode.Combine(Style, Left, Top, Width, Height);
        public static bool operator ==(Snapshot a, Snapshot b) => a.Equals(b);
        public static bool operator !=(Snapshot a, Snapshot b) => !a.Equals(b);
    }
    private sealed class WindowState
    {
        public int Attempts;
        public long LastAttemptTick;
        public bool GaveUp;
        public bool LoggedSuccess;
        public bool LoggedGiveUp;
    }
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint flag);
    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
    [DllImport("user32.dll")]
    private static extern bool IsZoomed(IntPtr hWnd);
    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);
    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    private readonly AppStateService _state;
    private readonly LaunchService _launch;
    private readonly Dictionary<IntPtr, WindowState> _windows = new();
    private int _applyCount;
    public GameWindowStyleService(AppStateService state, LaunchService launch)
    {
        _state = state;
        _launch = launch;
    }
    public bool ApplyBorderlessWhileGameRunning(bool gameRunning)
    {
        var settings = _state.Database.Settings;
        if (!gameRunning || !settings.BorderlessWhileGameRunning) return false;
        var procs = _launch.GetRunningGameProcesses(settings);
        if (procs.Length == 0) return false;
        try { return ApplyBorderless(procs); }
        finally { foreach (var p in procs) p.Dispose(); }
    }
    public bool ApplyBorderless(Process[] procs)
    {
        var hwnd = GetGameWindowHandle(procs);
        if (hwnd == IntPtr.Zero) return false;
        if (!IsWindow(hwnd)) return false;
        // Thu nhỏ: GetWindowRect trả về -32000 và mọi phép đo đều vô nghĩa.
        if (IsIconic(hwnd)) return false;
        PruneStaleWindows();
        if (!_windows.TryGetValue(hwnd, out var st))
        {
            st = new WindowState();
            _windows[hwnd] = st;
        }
        // Đã borderless đúng nghĩa → không chạm vào cửa sổ nữa.
        if (IsBorderless(hwnd)) return true;
        // Game đã từng chống lại → thôi, không giành cửa sổ với game.
        if (st.GaveUp) return false;
        var now = Environment.TickCount64;
        if (st.Attempts > 0 && now - st.LastAttemptTick < RetryCooldownMs) return false;
        if (st.Attempts >= MaxAttempts)
        {
            GiveUp(hwnd, st, $"đã thử {st.Attempts} lần mà cửa sổ vẫn không chịu đổi");
            return false;
        }
        st.Attempts++;
        st.LastAttemptTick = now;
        try
        {
            var before = Capture(hwnd);
            Apply(hwnd);
            var after = Capture(hwnd);
            var ok = IsBorderless(hwnd);
            _applyCount++;
            if (ok)
            {
                if (!st.LoggedSuccess)
                {
                    st.LoggedSuccess = true;
                    DiagnosticsLog.Append("GameBorderless",
                        $"Đã ép borderless cửa sổ game (lần {_applyCount} trong phiên này, " +
                        $"{st.Attempts} lần thử, hwnd=0x{hwnd.ToInt64():X}).");
                }
                return true;
            }
            // Game không phản ứng gì với thay đổi của ta → dừng ngay, khỏi đánh nhau.
            if (before == after)
            {
                GiveUp(hwnd, st, "game không cho phép đổi cửa sổ (style/kích thước giữ nguyên sau khi can thiệp)");
                return false;
            }
            DiagnosticsLog.Append("GameBorderless",
                $"Cửa sổ game chưa nhận borderless (lần thử {st.Attempts}/{MaxAttempts}, " +
                $"hwnd=0x{hwnd.ToInt64():X}) — sẽ thử lại sau {RetryCooldownMs / 1000}s.");
            return false;
        }
        catch { return false; }
    }
    private void GiveUp(IntPtr hwnd, WindowState st, string reason)
    {
        st.GaveUp = true;
        if (st.LoggedGiveUp) return;
        st.LoggedGiveUp = true;
        // Đây chính là tình huống gây "chuột mất kiểm soát": launcher và game cùng
        // sửa một cửa sổ. Launcher rút lui để chuột trở lại bình thường.
        DiagnosticsLog.Append("GameBorderless",
            $"Ngừng can thiệp vào cửa sổ game: {reason} (hwnd=0x{hwnd.ToInt64():X}). " +
            "Launcher sẽ không ép borderless lại cho tới khi game được mở lại.");
    }
    private static void Apply(IntPtr hwnd)
    {
        if (IsZoomed(hwnd)) ShowWindow(hwnd, SW_RESTORE);
        var style = GetStyle(hwnd);
        var cleaned = style & ~(WS_CAPTION | WS_THICKFRAME | WS_SYSMENU | WS_MINIMIZEBOX | WS_MAXIMIZEBOX);
        var target = cleaned | WS_POPUP;
        var styleChanged = false;
        if (target != style && SetStyle(hwnd, target)) styleChanged = true;
        var monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info)) return;
        var x = info.rcMonitor.Left;
        var y = info.rcMonitor.Top;
        var w = info.rcMonitor.Right - info.rcMonitor.Left;
        var h = info.rcMonitor.Bottom - info.rcMonitor.Top;
        var sameRect = false;
        if (GetWindowRect(hwnd, out var rect))
        {
            sameRect = Math.Abs(rect.Left - x) <= SizeTolerancePx
                       && Math.Abs(rect.Top - y) <= SizeTolerancePx
                       && Math.Abs(rect.Right - rect.Left - w) <= SizeTolerancePx
                       && Math.Abs(rect.Bottom - rect.Top - h) <= SizeTolerancePx;
        }
        var visible = IsWindowVisible(hwnd);
        // Không có gì phải sửa thì tuyệt đối không gọi SetWindowPos — mỗi lần gọi là
        // một lần game phải làm lại clip chuột và swapchain.
        if (sameRect && visible && !styleChanged) return;
        var flags = SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED;
        if (!visible) flags |= SWP_SHOWWINDOW;
        SetWindowPos(hwnd, IntPtr.Zero, x, y, w, h, flags);
    }
    private static Snapshot Capture(IntPtr hwnd)
    {
        var style = GetStyle(hwnd);
        if (!GetWindowRect(hwnd, out var r)) return new Snapshot(style, 0, 0, 0, 0);
        return new Snapshot(style, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
    }
    public bool IsBorderless(IntPtr hwnd)
    {
        try
        {
            var style = GetStyle(hwnd);
            if ((style & WS_CAPTION) != 0) return false;
            if (!GetWindowRect(hwnd, out var rect)) return false;
            var monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(monitor, ref info)) return false;
            long w = rect.Right - rect.Left;
            long h = rect.Bottom - rect.Top;
            long mw = info.rcMonitor.Right - info.rcMonitor.Left;
            long mh = info.rcMonitor.Bottom - info.rcMonitor.Top;
            return w * h >= mw * mh * 9 / 10;
        }
        catch { return false; }
    }
    /// <summary>Bỏ trạng thái của những cửa sổ đã đóng (game tắt / đổi handle).</summary>
    private void PruneStaleWindows()
    {
        if (_windows.Count == 0) return;
        List<IntPtr>? dead = null;
        foreach (var kv in _windows)
            if (!IsWindow(kv.Key)) (dead ??= new List<IntPtr>()).Add(kv.Key);
        if (dead == null) return;
        foreach (var h in dead) _windows.Remove(h);
    }
    private static long GetStyle(IntPtr hwnd) => unchecked((long)GetWindowLongPtr64(hwnd, GWL_STYLE).ToInt64());
    private static bool SetStyle(IntPtr hwnd, long style)
    {
        try { return SetWindowLongPtr64(hwnd, GWL_STYLE, new IntPtr(style)) != IntPtr.Zero || GetStyle(hwnd) == style; }
        catch { return false; }
    }
    private static IntPtr GetGameWindowHandle(Process[] procs)
    {
        foreach (var p in procs)
        {
            try
            {
                p.Refresh();
                if (!p.HasExited && p.MainWindowHandle != IntPtr.Zero) return p.MainWindowHandle;
            }
            catch { }
        }
        return IntPtr.Zero;
    }
}
