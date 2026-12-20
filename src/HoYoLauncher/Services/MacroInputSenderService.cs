using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using HoYoLauncherModsWinUI.Models;
namespace HoYoLauncherModsWinUI.Services;
public sealed class MacroInputSenderService
{
    private const int INPUT_KEYBOARD = 1;
    private const int INPUT_MOUSE = 0;
    private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const uint MAPVK_VK_TO_VSC = 0x00;
    private const uint MOUSEEVENTF_MOVE = 0x0001;
    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    private const uint MOUSEEVENTF_LEFTUP = 0x0004;
    private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
    private const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
    private const uint MOUSEEVENTF_MIDDLEUP = 0x0040;
    private const uint MOUSEEVENTF_XDOWN = 0x0080;
    private const uint MOUSEEVENTF_XUP = 0x0100;
    private const uint MOUSEEVENTF_WHEEL = 0x0800;
    private const uint XBUTTON1 = 0x0001;
    private const uint XBUTTON2 = 0x0002;
    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct HARDWAREINPUT
    {
        public uint uMsg;
        public ushort wParamL;
        public ushort wParamH;
    }
    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public HARDWAREINPUT hi;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion u;
    }
    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);
    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint uCode, uint uMapType);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetCursorPos(int X, int Y);
    private static readonly int InputSize = Marshal.SizeOf<INPUT>();
    private static bool IsExtendedKey(int vk) => vk is
        0x21 or
        0x22 or
        0x23 or
        0x24 or
        0x25 or
        0x26 or
        0x27 or
        0x28 or
        0x2D or
        0x2E or
        0x5B or
        0x5C or
        0x5D or
        0x6F or
        0x91 or
        0xA3 or
        0xA5;
    private static INPUT MakeKeyInput(int vk, bool keyDown)
    {
        var scan = MapVirtualKey((uint)vk, MAPVK_VK_TO_VSC);
        var flags = (keyDown ? 0u : KEYEVENTF_KEYUP) | (IsExtendedKey(vk) ? KEYEVENTF_EXTENDEDKEY : 0u);
        return new INPUT
        {
            type = INPUT_KEYBOARD,
            u = new InputUnion
            {
                ki = new KEYBDINPUT
                {
                    wVk = (ushort)vk,
                    wScan = (ushort)scan,
                    dwFlags = flags,
                    time = 0,
                    dwExtraInfo = IntPtr.Zero
                }
            }
        };
    }
    public bool SendKeyDown(int vk) => SendInput(1, new[] { MakeKeyInput(vk, true) }, InputSize) == 1;
    public bool SendKeyUp(int vk) => SendInput(1, new[] { MakeKeyInput(vk, false) }, InputSize) == 1;
    private static INPUT MakeMouseInput(int dx, int dy, uint mouseData, uint flags) => new()
    {
        type = INPUT_MOUSE,
        u = new InputUnion
        {
            mi = new MOUSEINPUT
            {
                dx = dx,
                dy = dy,
                mouseData = mouseData,
                dwFlags = flags,
                time = 0,
                dwExtraInfo = IntPtr.Zero
            }
        }
    };
    public bool SendMouseMove(int dx, int dy) =>
        (dx != 0 || dy != 0) && SendInput(1, new[] { MakeMouseInput(dx, dy, 0, MOUSEEVENTF_MOVE) }, InputSize) == 1;
    public bool SendMouseButton(MacroMouseButton button, bool down)
    {
        var (flag, data) = button switch
        {
            MacroMouseButton.Left => (down ? MOUSEEVENTF_LEFTDOWN : MOUSEEVENTF_LEFTUP, 0u),
            MacroMouseButton.Right => (down ? MOUSEEVENTF_RIGHTDOWN : MOUSEEVENTF_RIGHTUP, 0u),
            MacroMouseButton.Middle => (down ? MOUSEEVENTF_MIDDLEDOWN : MOUSEEVENTF_MIDDLEUP, 0u),
            MacroMouseButton.X1 => (down ? MOUSEEVENTF_XDOWN : MOUSEEVENTF_XUP, XBUTTON1),
            MacroMouseButton.X2 => (down ? MOUSEEVENTF_XDOWN : MOUSEEVENTF_XUP, XBUTTON2),
            _ => (0u, 0u)
        };
        if (flag == 0) return false;
        return SendInput(1, new[] { MakeMouseInput(0, 0, data, flag) }, InputSize) == 1;
    }
    public bool SendMouseWheel(int delta) =>
        delta != 0 && SendInput(1, new[] { MakeMouseInput(0, 0, unchecked((uint)delta), MOUSEEVENTF_WHEEL) }, InputSize) == 1;

    /// <summary>
    /// Đưa con trỏ tới một điểm TUYỆT ĐỐI trên màn hình rồi bấm chuột trái.
    /// Dùng cho Auto Skip Cốt Truyện: điểm cần bấm được tính từ ảnh chụp game,
    /// nên là pixel màn hình thật — không phải độ lệch tương đối như macro ghi.
    /// Vẫn đi qua SendInput cho nút chuột để phanh tay ReleaseAll() có tác dụng.
    /// </summary>
    public bool SendAbsoluteMouseClick(int screenX, int screenY)
    {
        try
        {
            if (!SetCursorPos(screenX, screenY)) return false;
            var down = SendInput(1, new[] { MakeMouseInput(0, 0, 0, MOUSEEVENTF_LEFTDOWN) }, InputSize) == 1;
            Thread.Sleep(35);   // đủ lâu để game nhận press trước khi release
            var up = SendInput(1, new[] { MakeMouseInput(0, 0, 0, MOUSEEVENTF_LEFTUP) }, InputSize) == 1;
            return down || up;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Toàn bộ phím có thể bị macro giữ lại. Gồm modifier (thủ phạm chính của "kẹt phím"),
    /// chữ/số, F1–F24, phím điều hướng, numpad và các phím OEM.
    /// </summary>
    private static readonly int[] ReleaseVirtualKeys = BuildReleaseKeyList();

    private static int[] BuildReleaseKeyList()
    {
        var list = new List<int>
        {
            // Shift / Ctrl / Alt / Win (cả trái và phải) — kẹt mấy phím này là nặng nhất.
            0x10, 0x11, 0x12, 0x5B, 0x5C, 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5,
            // Backspace, Tab, Enter, Pause, Esc, Space
            0x08, 0x09, 0x0D, 0x13, 0x1B, 0x20,
            // Insert, Delete, Home, End, PageUp, PageDown, mũi tên
            0x2D, 0x2E, 0x24, 0x23, 0x21, 0x22, 0x25, 0x26, 0x27, 0x28,
            // PrintScreen, ScrollLock, NumLock, CapsLock
            0x2C, 0x91, 0x90, 0x14
        };
        for (var vk = 0x30; vk <= 0x39; vk++) list.Add(vk);   // 0–9
        for (var vk = 0x41; vk <= 0x5A; vk++) list.Add(vk);   // A–Z
        for (var vk = 0x60; vk <= 0x6F; vk++) list.Add(vk);   // numpad 0–9 + phép tính
        for (var vk = 0x70; vk <= 0x87; vk++) list.Add(vk);   // F1–F24
        for (var vk = 0xBA; vk <= 0xE2; vk++) list.Add(vk);   // OEM: ; = , - . / ` [ \ ] '
        var seen = new HashSet<int>();
        var result = new List<int>(list.Count);
        foreach (var vk in list)
            if (seen.Add(vk)) result.Add(vk);
        return result.ToArray();
    }

    /// <summary>
    /// Phanh tay: nhả MỌI phím và cả 5 nút chuột trong một lệnh SendInput duy nhất.
    /// Gửi key-up cho phím không được nhấn là vô hại, nên có thể gọi "mù" mà không
    /// cần biết macro đã bấm những gì.
    /// </summary>
    /// <returns>Số input đã gửi thành công (0 nếu bị UIPI chặn).</returns>
    public int ReleaseAll()
    {
        try
        {
            var inputs = new List<INPUT>(ReleaseVirtualKeys.Length + 5);
            foreach (var vk in ReleaseVirtualKeys) inputs.Add(MakeKeyInput(vk, false));
            inputs.Add(MakeMouseInput(0, 0, 0, MOUSEEVENTF_LEFTUP));
            inputs.Add(MakeMouseInput(0, 0, 0, MOUSEEVENTF_RIGHTUP));
            inputs.Add(MakeMouseInput(0, 0, 0, MOUSEEVENTF_MIDDLEUP));
            inputs.Add(MakeMouseInput(0, 0, XBUTTON1, MOUSEEVENTF_XUP));
            inputs.Add(MakeMouseInput(0, 0, XBUTTON2, MOUSEEVENTF_XUP));
            var batch = inputs.ToArray();
            return (int)SendInput((uint)batch.Length, batch, InputSize);
        }
        catch
        {
            return 0;
        }
    }
}
