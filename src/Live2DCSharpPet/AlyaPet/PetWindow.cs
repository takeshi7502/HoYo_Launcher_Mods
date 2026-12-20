using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Live2DCSharpSDK.Avalonia;

namespace AlyaPet;

public class PetWindow : Window
{
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
    const int GWL_EXSTYLE = -20;
    const long WS_EX_LAYERED = 0x00080000, WS_EX_TRANSPARENT = 0x00000020, WS_EX_TOOLWINDOW = 0x00000080;

    readonly PetGlControl _gl = new();
    readonly FpsTimer _timer;
    readonly PetPipe _pipe = new();

    public PetWindow()
    {
        Title = "AlyaPet";
        Width = PetSettings.WindowWidth;
        Height = PetSettings.WindowHeight;
        // Che do kiem thu: cua so dac, khong trong suot, de chup man hinh kiem tra
        // phan ve OpenGL co that su ra hinh hay khong (DWM khong cho GDI chup
        // cua so trong suot).
        if (PetDebug.OpaqueTest)
        {
            TransparencyLevelHint = [WindowTransparencyLevel.None];
            Background = Brushes.Magenta;
        }
        else
        {
            TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
            Background = Brushes.Transparent;
        }
        WindowDecorations = WindowDecorations.None;       // API cua Avalonia 12
        Topmost = true;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Content = _gl;

        _timer = new FpsTimer(_gl) { Fps = PetSettings.Fps };   // ve theo FPS co dinh

        // Khi do xong hop alpha (biet nhan vat cach mep bao nhieu px) thi canh lai.
        _gl.LayoutHint += () => Dispatcher.UIThread.Post(ApplyLayout, DispatcherPriority.Background);

        Opened += (_, _) =>
        {
            ApplyLayout();
            SetClickThrough(PetSettings.ClickThrough);
            PetInput.Start();

            _pipe.Command += cmd => Dispatcher.UIThread.Post(() => HandleCommand(cmd));
            _pipe.Start();
        };
        Closing += (_, _) => { _timer.Close(); PetInput.Stop(); _pipe.Dispose(); };
    }

    /// <summary>
    /// Cua so dung kich thuoc theo ScalePercent (so voi chieu cao man hinh) va
    /// dat theo PositionX/PositionY (%) trong vung lam viec. Giong cach Electron
    /// ban cu: X=100% la can phai, Y=100% la can duoi.
    ///
    /// <para><b>"Can phai" nghia la nhan vat sat le, khong phai cua so sat le:</b>
    /// cua so luon rong hon nhan vat nen neu chi dat cua so sat le man hinh thi
    /// nhan vat van con mot khoang trong. Vi vay sau khi tinh vi tri, dich them
    /// dung bang khoang trong do (do tu framebuffer - <see cref="PetMetrics"/>),
    /// cho cua so lan ra ngoai man hinh mot chut.</para>
    /// </summary>
    void ApplyLayout()
    {
        var wa = Screens.Primary?.WorkingArea ?? new PixelRect(0, 0, 1920, 1080);
        double scale = Math.Clamp(PetSettings.ScalePercent, 0, 100) / 100.0;
        if (scale <= 0) { Hide(); return; }

        double h = Math.Max(40, wa.Height * scale);
        double w = Math.Max(40, Math.Min(wa.Width, h * (double)PetSettings.WindowWidth / PetSettings.WindowHeight));
        double s = RenderScaling <= 0 ? 1 : RenderScaling;
        Width = w / s;
        Height = h / s;

        // Kep trong vung lam viec: neu khong, dat Y=100% se day cua so xuong
        // de len taskbar va chan nhan vat bi cat.
        double pxF = wa.X + (wa.Width - w) * (PetSettings.PositionXPercent / 100.0);
        double pyF = wa.Y + (wa.Height - h) * (PetSettings.PositionYPercent / 100.0);
        pxF = Math.Clamp(pxF, wa.X, wa.X + Math.Max(0, wa.Width - w));
        pyF = Math.Clamp(pyF, wa.Y, wa.Y + Math.Max(0, wa.Height - h));

        // --- Dich cua so ra ngoai de nhan vat sat le that ---
        // Khoang trong (px) giua hinh nhan vat va mep cua so, suy ra tu hop alpha
        // trong clip space. Noi suy theo % vi tri: 50% = canh giua nhu cu, 100% =
        // sat le hoan toan.
        if (PetMetrics.HasBox)
        {
            double gapLeft = (PetMetrics.X0 + 1) * 0.5 * w;
            double gapRight = (1 - PetMetrics.X1) * 0.5 * w;
            double gapTop = (1 - PetMetrics.Y1) * 0.5 * h;
            double gapBottom = (PetMetrics.Y0 + 1) * 0.5 * h;

            int px = PetSettings.PositionXPercent, py = PetSettings.PositionYPercent;
            if (px > 50) pxF += gapRight * ((px - 50) / 50.0);
            else if (px < 50) pxF -= gapLeft * ((50 - px) / 50.0);
            if (py > 50) pyF += gapBottom * ((py - 50) / 50.0);
            else if (py < 50) pyF -= gapTop * ((50 - py) / 50.0);
        }

        Position = new PixelPoint((int)Math.Round(pxF), (int)Math.Round(pyF));
    }

    void HandleCommand(string cmd)
    {
        var parts = cmd.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return;
        switch (parts[0])
        {
            case "show": Show(); _timer.Pause = false; break;
            case "hide": Hide(); _timer.Pause = true; break;          // dung ve khi an
            case "quit": Close(); break;
            case "clickthrough":
                if (parts.Length > 1)
                {
                    PetSettings.ClickThrough = parts[1] == "on";
                    SetClickThrough(PetSettings.ClickThrough);
                }
                break;
            case "scale":
                if (parts.Length > 1 && int.TryParse(parts[1], out var scale))
                {
                    PetSettings.ScalePercent = PetSettings.ClampPercent(scale);
                    ApplyLayout();
                }
                break;
            case "pos":
                if (parts.Length > 2 && int.TryParse(parts[1], out var px) && int.TryParse(parts[2], out var py))
                {
                    PetSettings.PositionXPercent = PetSettings.ClampPercent(px);
                    PetSettings.PositionYPercent = PetSettings.ClampPercent(py);
                    ApplyLayout();
                }
                break;
            case "mouse":
                if (parts.Length > 1) PetSettings.MouseFollowEnabled = parts[1] == "on";
                break;
            case "keys":
                if (parts.Length > 1) PetSettings.KeyReactionEnabled = parts[1] == "on";
                break;
            case "sway":
                if (parts.Length > 1) PetSettings.SwayEnabled = parts[1] == "on";
                break;
            case "perf":
                if (parts.Length > 1)
                {
                    PetSettings.PerformanceMode = parts[1] == "on";
                    _timer.Fps = PetSettings.PerformanceMode ? 30 : 60;
                }
                break;
            case "fps":
                if (parts.Length > 1 && int.TryParse(parts[1], out var fps))
                {
                    PetSettings.Fps = Math.Clamp(fps, 10, 120);
                    _timer.Fps = PetSettings.Fps;
                }
                break;
        }
    }

    // Cua so trong suot cua Avalonia 12 khong tu co WS_EX_LAYERED, nen gan thu cong
    // (WS_EX_TRANSPARENT chi co tac dung tren cua so layered).
    void SetClickThrough(bool on)
    {
        var h = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (h == IntPtr.Zero) return;
        long ex = GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64();
        // Che do kiem thu: bo qua WS_EX_LAYERED de GDI chup duoc cua so.
        if (!PetDebug.OpaqueTest)
            ex |= WS_EX_LAYERED | WS_EX_TOOLWINDOW;      // TOOLWINDOW: an khoi Alt+Tab
        ex = on ? (ex | WS_EX_TRANSPARENT) : (ex & ~WS_EX_TRANSPARENT);
        SetWindowLongPtr(h, GWL_EXSTYLE, (IntPtr)ex);
    }
}
