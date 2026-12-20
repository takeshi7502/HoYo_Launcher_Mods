using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace AlyaPet;

/// <summary>Doc chuot + phim toan cuc (Win32 polling). Khong phu thuoc Avalonia.</summary>
public static class PetInput
{
    public static volatile float MouseX, MouseY;          // -1..1 (len tren / sang phai = +1)
    public static volatile bool W, A, S, D, Tab;

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vKey);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int n);   // 0 = rong, 1 = cao (man chinh)

    static Timer? _timer;
    static bool _tabPrev, _tabOn;

    public static void Start()
    {
        _timer ??= new Timer(_ => Poll(), null, 0, 16);
    }

    public static void Stop() { _timer?.Dispose(); _timer = null; }

    static void Poll()
    {
        if (PetSettings.MouseFollowEnabled)
        {
            if (GetCursorPos(out var p))
            {
                int w = Math.Max(1, GetSystemMetrics(0)), h = Math.Max(1, GetSystemMetrics(1));
                MouseX = Math.Clamp(p.X / (float)w * 2f - 1f, -1f, 1f);
                MouseY = Math.Clamp(-(p.Y / (float)h * 2f - 1f), -1f, 1f);
            }
        }
        else
        {
            MouseX = 0f;
            MouseY = 0f;
        }

        if (!PetSettings.KeyReactionEnabled)
        {
            W = A = S = D = Tab = false;
            _tabOn = false;
            _tabPrev = false;
            return;
        }

        static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;
        W = Down(0x57); A = Down(0x41); S = Down(0x53); D = Down(0x44);
        bool tab = Down(0x09);
        if (tab && !_tabPrev) _tabOn = !_tabOn;            // Tab: bam bat/tat
        _tabPrev = tab; Tab = _tabOn;
    }
}
