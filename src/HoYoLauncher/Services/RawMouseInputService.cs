using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
namespace HoYoLauncherModsWinUI.Services;
public sealed class RawMouseInputService : IDisposable
{
    public readonly struct RawMouseEventArgs
    {
        public RawMouseEventArgs(int dx, int dy, ushort buttonFlags, short wheelDelta, long timestampMs)
        {
            Dx = dx;
            Dy = dy;
            ButtonFlags = buttonFlags;
            WheelDelta = wheelDelta;
            TimestampMs = timestampMs;
        }
        public int Dx { get; }
        public int Dy { get; }
        public ushort ButtonFlags { get; }
        public short WheelDelta { get; }
        public long TimestampMs { get; }
    }
    public const ushort RI_MOUSE_LEFT_BUTTON_DOWN = 0x0001;
    public const ushort RI_MOUSE_LEFT_BUTTON_UP = 0x0002;
    public const ushort RI_MOUSE_RIGHT_BUTTON_DOWN = 0x0004;
    public const ushort RI_MOUSE_RIGHT_BUTTON_UP = 0x0008;
    public const ushort RI_MOUSE_MIDDLE_BUTTON_DOWN = 0x0010;
    public const ushort RI_MOUSE_MIDDLE_BUTTON_UP = 0x0020;
    public const ushort RI_MOUSE_BUTTON_4_DOWN = 0x0040;
    public const ushort RI_MOUSE_BUTTON_4_UP = 0x0080;
    public const ushort RI_MOUSE_BUTTON_5_DOWN = 0x0100;
    public const ushort RI_MOUSE_BUTTON_5_UP = 0x0200;
    public const ushort RI_MOUSE_WHEEL = 0x0400;
    private const int WM_INPUT = 0x00FF;
    private const uint RID_INPUT = 0x10000003;
    private const uint RIM_TYPEMOUSE = 0;
    private const ushort HID_USAGE_PAGE_GENERIC = 0x01;
    private const ushort HID_USAGE_GENERIC_MOUSE = 0x02;
    private const uint RIDEV_INPUTSINK = 0x00000100;
    private const uint RIDEV_REMOVE = 0x00000001;
    private const string ClassName = "GmlRawMouseWnd";
    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICE
    {
        public ushort usUsagePage;
        public ushort usUsage;
        public uint dwFlags;
        public IntPtr hwndTarget;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTHEADER
    {
        public uint dwType;
        public uint dwSize;
        public IntPtr hDevice;
        public IntPtr wParam;
    }
    [StructLayout(LayoutKind.Explicit)]
    private struct RAWMOUSE
    {
        [FieldOffset(0)] public ushort usFlags;
        [FieldOffset(4)] public ushort usButtonFlags;
        [FieldOffset(6)] public ushort usButtonData;
        [FieldOffset(8)] public uint ulRawButtons;
        [FieldOffset(12)] public int lLastX;
        [FieldOffset(16)] public int lLastY;
        [FieldOffset(20)] public uint ulExtraInformation;
    }
    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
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
    private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] pRawInputDevices, uint uiNumDevices, uint cbSize);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRawInputData(IntPtr hRawInput, uint uiCommand, IntPtr pData, ref uint pcbSize, uint cbSizeHeader);
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private WndProcDelegate? _wndProcDelegate;
    private IntPtr _hwnd = IntPtr.Zero;
    private IntPtr _buffer = IntPtr.Zero;
    private readonly int _bufferSize = Marshal.SizeOf<RAWINPUTHEADER>() + Marshal.SizeOf<RAWMOUSE>() + 16;
    public bool IsActive => _hwnd != IntPtr.Zero;
    public event Action<RawMouseEventArgs>? MouseEvent;
    public void Start()
    {
        if (_hwnd != IntPtr.Zero) return;
        _wndProcDelegate = WndProc;
        var hInstance = GetModuleHandle(null);
        var wc = new WNDCLASSEX
        {
            cbSize = Marshal.SizeOf<WNDCLASSEX>(),
            lpfnWndProc = _wndProcDelegate,
            hInstance = hInstance,
            lpszClassName = ClassName
        };
        RegisterClassEx(ref wc);
        _hwnd = CreateWindowEx(0, ClassName, "", 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, hInstance, IntPtr.Zero);
        if (_hwnd == IntPtr.Zero) return;
        _buffer = Marshal.AllocHGlobal(_bufferSize);
        var devices = new[]
        {
            new RAWINPUTDEVICE
            {
                usUsagePage = HID_USAGE_PAGE_GENERIC,
                usUsage = HID_USAGE_GENERIC_MOUSE,
                dwFlags = RIDEV_INPUTSINK,
                hwndTarget = _hwnd
            }
        };
        RegisterRawInputDevices(devices, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
    }
    private IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WM_INPUT)
        {
            try { HandleRawInput(lParam); }
            catch {   }
        }
        return DefWindowProc(hWnd, msg, wParam, lParam);
    }
    private void HandleRawInput(IntPtr lParam)
    {
        var size = (uint)_bufferSize;
        var read = GetRawInputData(lParam, RID_INPUT, _buffer, ref size, (uint)Marshal.SizeOf<RAWINPUTHEADER>());
        if (read == unchecked((uint)-1) || read == 0) return;
        var header = Marshal.PtrToStructure<RAWINPUTHEADER>(_buffer);
        if (header.dwType != RIM_TYPEMOUSE) return;
        var mouseOffset = Marshal.SizeOf<RAWINPUTHEADER>();
        var mouse = Marshal.PtrToStructure<RAWMOUSE>(IntPtr.Add(_buffer, mouseOffset));
        var hasWheel = (mouse.usButtonFlags & RI_MOUSE_WHEEL) != 0;
        var wheelDelta = hasWheel ? unchecked((short)mouse.usButtonData) : (short)0;
        if (mouse.lLastX == 0 && mouse.lLastY == 0 && mouse.usButtonFlags == 0) return;
        MouseEvent?.Invoke(new RawMouseEventArgs(mouse.lLastX, mouse.lLastY, mouse.usButtonFlags, wheelDelta, _clock.ElapsedMilliseconds));
    }
    public void Dispose()
    {
        if (_hwnd != IntPtr.Zero)
        {
            try
            {
                var remove = new[]
                {
                    new RAWINPUTDEVICE
                    {
                        usUsagePage = HID_USAGE_PAGE_GENERIC,
                        usUsage = HID_USAGE_GENERIC_MOUSE,
                        dwFlags = RIDEV_REMOVE,
                        hwndTarget = IntPtr.Zero
                    }
                };
                RegisterRawInputDevices(remove, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
            }
            catch {   }
            DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }
        UnregisterClass(ClassName, GetModuleHandle(null));
        if (_buffer != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(_buffer);
            _buffer = IntPtr.Zero;
        }
    }
}
