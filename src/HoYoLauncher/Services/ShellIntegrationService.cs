using System;
using System.IO;
using System.Runtime.InteropServices;
namespace HoYoLauncherModsWinUI.Services;
public sealed class ShellIntegrationService : IDisposable
{
    public const uint MOD_ALT = 0x0001;
    public const uint MOD_CONTROL = 0x0002;
    public const uint MOD_SHIFT = 0x0004;
    public const uint MOD_WIN = 0x0008;
    public const uint MOD_NOREPEAT = 0x4000;
    private const int WM_HOTKEY = 0x0312;
    private const int WM_COMMAND = 0x0111;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_LBUTTONDBLCLK = 0x0203;
    private const int WM_RBUTTONUP = 0x0205;
    private const int WM_APP = 0x8000;
    private const int WM_TRAYICON = WM_APP + 1;
    private const uint NIM_ADD = 0x00000000;
    private const uint NIM_MODIFY = 0x00000001;
    private const uint NIM_DELETE = 0x00000002;
    private const uint NIF_MESSAGE = 0x00000001;
    private const uint NIF_ICON = 0x00000002;
    private const uint NIF_TIP = 0x00000004;
    private const uint MF_STRING = 0x00000000;
    private const uint TPM_RIGHTALIGN = 0x0008;
    private const uint TPM_RETURNCMD = 0x0100;
    private const int CMD_SHOW = 1001;
    private const int CMD_EXIT = 1002;
    private const int HOTKEY_ID = 1;
    private const int PANIC_HOTKEY_ID = 2;
    private const uint IMAGE_ICON = 1;
    private const uint LR_LOADFROMFILE = 0x00000010;
    private const string ClassName = "GmlShellIntegrationWnd";
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uID;
        public uint uFlags;
        public int uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public int dwState;
        public int dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public int uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public int dwInfoFlags;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct WNDCLASSEX
    {
        public int cbSize;
        public int style;
        public WndProcDelegate lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszMenuName;
        [MarshalAs(UnmanagedType.LPWStr)] public string lpszClassName;
        public IntPtr hIconSm;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }
    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassEx(ref WNDCLASSEX lpwcx);
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(int dwExStyle, string lpClassName, string lpWindowName, int dwStyle,
        int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);
    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool UnregisterClass(string lpClassName, IntPtr hInstance);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIcon(uint dwMessage, ref NOTIFYICONDATA lpData);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadImage(IntPtr hinst, string lpszName, uint uType, int cxDesired, int cyDesired, uint fuLoad);
    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);
    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenu(IntPtr hMenu, uint uFlags, uint uIDNewItem, string lpNewItem);
    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr hMenu);
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")]
    private static extern uint TrackPopupMenuEx(IntPtr hMenu, uint uFlags, int x, int y, IntPtr hWnd, IntPtr lptpm);
    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);
    private IntPtr _hwnd = IntPtr.Zero;
    private IntPtr _hIcon = IntPtr.Zero;
    private WndProcDelegate? _wndProcDelegate;
    private bool _trayIconAdded;
    private bool _hotkeyRegistered;
    private bool _panicHotkeyRegistered;
    public event Action? TrayIconActivated;
    public event Action? TrayExitRequested;
    public event Action? HotkeyPressed;
    /// <summary>Phím thoát khẩn cấp của macro được bấm (đăng ký bằng RegisterHotKey).</summary>
    public event Action? PanicHotkeyPressed;
    public void Initialize()
    {
        if (_hwnd != IntPtr.Zero) return;
        _wndProcDelegate = WndProc;
        var wc = new WNDCLASSEX
        {
            cbSize = Marshal.SizeOf<WNDCLASSEX>(),
            lpfnWndProc = _wndProcDelegate,
            hInstance = GetModuleHandle(null),
            lpszClassName = ClassName
        };
        RegisterClassEx(ref wc);
        _hwnd = CreateWindowEx(0, ClassName, "", 0, 0, 0, 0, 0,
            IntPtr.Zero, IntPtr.Zero, wc.hInstance, IntPtr.Zero);
    }
    private IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case WM_HOTKEY when wParam.ToInt32() == HOTKEY_ID:
                HotkeyPressed?.Invoke();
                return IntPtr.Zero;
            case WM_HOTKEY when wParam.ToInt32() == PANIC_HOTKEY_ID:
                PanicHotkeyPressed?.Invoke();
                return IntPtr.Zero;
            case WM_TRAYICON:
                var lp = lParam.ToInt32();
                if (lp is WM_LBUTTONUP or WM_LBUTTONDBLCLK)
                    TrayIconActivated?.Invoke();
                else if (lp == WM_RBUTTONUP)
                    ShowContextMenu();
                return IntPtr.Zero;
            case WM_COMMAND:
                var cmd = wParam.ToInt32() & 0xFFFF;
                if (cmd == CMD_SHOW) TrayIconActivated?.Invoke();
                else if (cmd == CMD_EXIT) TrayExitRequested?.Invoke();
                return IntPtr.Zero;
        }
        return DefWindowProc(hWnd, msg, wParam, lParam);
    }
    private void ShowContextMenu()
    {
        var hMenu = CreatePopupMenu();
        if (hMenu == IntPtr.Zero) return;
        try
        {
            AppendMenu(hMenu, MF_STRING, CMD_SHOW, "Mở Launcher");
            AppendMenu(hMenu, MF_STRING, CMD_EXIT, "Thoát");
            GetCursorPos(out var pt);
            SetForegroundWindow(_hwnd);
            var cmd = TrackPopupMenuEx(hMenu, TPM_RIGHTALIGN | TPM_RETURNCMD, pt.X, pt.Y, _hwnd, IntPtr.Zero);
            if (cmd == CMD_SHOW) TrayIconActivated?.Invoke();
            else if (cmd == CMD_EXIT) TrayExitRequested?.Invoke();
        }
        finally
        {
            DestroyMenu(hMenu);
        }
    }
    public void ShowTrayIcon(string iconPath, string tooltip)
    {
        if (_hwnd == IntPtr.Zero) return;
        if (_hIcon == IntPtr.Zero && File.Exists(iconPath))
            _hIcon = LoadImage(IntPtr.Zero, iconPath, IMAGE_ICON, 0, 0, LR_LOADFROMFILE);
        var data = new NOTIFYICONDATA
        {
            cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd = _hwnd,
            uID = 1,
            uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
            uCallbackMessage = WM_TRAYICON,
            hIcon = _hIcon,
            szTip = tooltip.Length > 127 ? tooltip[..127] : tooltip
        };
        Shell_NotifyIcon(_trayIconAdded ? NIM_MODIFY : NIM_ADD, ref data);
        _trayIconAdded = true;
    }
    public void HideTrayIcon()
    {
        if (!_trayIconAdded || _hwnd == IntPtr.Zero) return;
        var data = new NOTIFYICONDATA { cbSize = Marshal.SizeOf<NOTIFYICONDATA>(), hWnd = _hwnd, uID = 1 };
        Shell_NotifyIcon(NIM_DELETE, ref data);
        _trayIconAdded = false;
    }
    public bool RegisterHotkey(uint modifiers, uint virtualKey)
    {
        if (_hwnd == IntPtr.Zero) return false;
        UnregisterCurrentHotkey();
        _hotkeyRegistered = RegisterHotKey(_hwnd, HOTKEY_ID, modifiers, virtualKey);
        return _hotkeyRegistered;
    }
    public void UnregisterCurrentHotkey()
    {
        if (!_hotkeyRegistered || _hwnd == IntPtr.Zero) return;
        UnregisterHotKey(_hwnd, HOTKEY_ID);
        _hotkeyRegistered = false;
    }

    /// <summary>
    /// Đăng ký phím thoát khẩn cấp bằng RegisterHotKey (WM_HOTKEY về message window
    /// riêng của launcher). Khác hook LL, cách này VẪN nhận được phím khi cửa sổ Game
    /// đang giữ foreground — đúng tình huống cần panic nhất.
    /// </summary>
    public bool RegisterPanicHotkey(uint modifiers, uint virtualKey)
    {
        if (_hwnd == IntPtr.Zero) return false;
        UnregisterPanicHotkey();
        _panicHotkeyRegistered = RegisterHotKey(_hwnd, PANIC_HOTKEY_ID, modifiers, virtualKey);
        return _panicHotkeyRegistered;
    }

    public void UnregisterPanicHotkey()
    {
        if (!_panicHotkeyRegistered || _hwnd == IntPtr.Zero) return;
        UnregisterHotKey(_hwnd, PANIC_HOTKEY_ID);
        _panicHotkeyRegistered = false;
    }

    public void Dispose()
    {
        UnregisterCurrentHotkey();
        UnregisterPanicHotkey();
        HideTrayIcon();
        if (_hIcon != IntPtr.Zero) { DestroyIcon(_hIcon); _hIcon = IntPtr.Zero; }
        if (_hwnd != IntPtr.Zero) { DestroyWindow(_hwnd); _hwnd = IntPtr.Zero; }
        UnregisterClass(ClassName, GetModuleHandle(null));
    }
}
