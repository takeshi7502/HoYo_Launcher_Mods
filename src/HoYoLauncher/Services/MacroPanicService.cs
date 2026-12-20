using System;
using System.Threading;
using System.Threading.Tasks;

namespace HoYoLauncherModsWinUI.Services;

/// <summary>
/// Phím thoát khẩn cấp (panic key): dừng NGAY mọi macro đang phát và nhả toàn bộ
/// phím/nút chuột mà macro có thể đang giữ.
///
/// Vì sao cần: macro gửi key-down rồi bị dừng giữa chừng (hoặc tiến trình chết) sẽ
/// để lại phím/nút chuột ở trạng thái "đang nhấn" — Windows không tự nhả, nên chuột
/// và bàn phím có cảm giác hỏng cho tới khi bấm lại đúng phím đó. Dịch vụ này là
/// đường thoát duy nhất không phụ thuộc vào việc macro có phản hồi hay không.
///
/// Hai tổ hợp, dùng được cả khi engine đang bị khoá vì ghi macro:
///   • Ctrl + Alt + Shift + F12  (mặc định, có trên mọi bàn phím)
///   • Pause                     (một phím, cho bàn phím đầy đủ)
/// </summary>
public sealed class MacroPanicService : IDisposable
{
    /// <summary>Phím chính của tổ hợp mặc định: F12 — Genshin không dùng, Steam chỉ dùng F12 trần.</summary>
    public const int ChordVirtualKey = 0x7B;

    /// <summary>Phím Pause — một phím duy nhất, dành cho bàn phím có phím này.</summary>
    public const int PauseVirtualKey = 0x13;

    /// <summary>Mô tả tổ hợp để hiển thị trên UI / log.</summary>
    public const string ChordDisplay = "Ctrl + Alt + Shift + F12";

    private const int DebounceMs = 700;

    private readonly GlobalKeyboardHookService _hook;
    private readonly MacroProPlaybackService _proPlayback;
    private readonly MacroPlaybackService _basicPlayback;
    private readonly MacroEngineService _basicEngine;
    private readonly MacroProEngineService _proEngine;
    private readonly MacroInputSenderService _sender;
    private readonly WindowsToastService _toast;
    private readonly ShellIntegrationService _shell;

    private bool _ctrl;
    private bool _alt;
    private bool _shift;
    private long _lastTriggerMs;
    private bool _started;

    /// <summary>Bắn sau khi đã dừng phát + nhả phím, để ViewModel dọn trạng thái UI/ghi macro.</summary>
    public event Action? PanicTriggered;

    public MacroPanicService(
        GlobalKeyboardHookService hook,
        MacroProPlaybackService proPlayback,
        MacroPlaybackService basicPlayback,
        MacroEngineService basicEngine,
        MacroProEngineService proEngine,
        MacroInputSenderService sender,
        WindowsToastService toast,
        ShellIntegrationService shell)
    {
        _hook = hook;
        _proPlayback = proPlayback;
        _basicPlayback = basicPlayback;
        _basicEngine = basicEngine;
        _proEngine = proEngine;
        _sender = sender;
        _toast = toast;
        _shell = shell;
    }

    public void Start()
    {
        if (_started) return;
        _started = true;

        // Hai đường bắt phím, cố ý chồng nhau:
        //   1) RegisterHotKey — WM_HOTKEY vẫn tới được launcher khi Game giữ foreground
        //      (hook LL có thể bị UIPI "ỉm" sự kiện, xem banner quyền hạn ở tab Macro).
        //   2) Hook bàn phím toàn cục — dự phòng khi tổ hợp bị ứng dụng khác chiếm.
        // Trigger() có debounce nên hai đường cùng bắn cũng chỉ dừng một lần.
        _hook.Start();
        _hook.KeyEvent += OnKeyEvent;

        _shell.PanicHotkeyPressed += OnPanicHotkey;
        var registered = _shell.RegisterPanicHotkey(
            ShellIntegrationService.MOD_CONTROL | ShellIntegrationService.MOD_ALT |
            ShellIntegrationService.MOD_SHIFT | ShellIntegrationService.MOD_NOREPEAT,
            (uint)ChordVirtualKey);
        if (!registered)
        {
            DiagnosticsLog.Append("Macro/Panic",
                $"Không đăng ký được hotkey hệ thống {ChordDisplay} (có thể ứng dụng khác đang giữ) — chỉ còn đường hook bàn phím.");
        }
    }

    private void OnPanicHotkey() => Trigger();

    private void OnKeyEvent(GlobalKeyboardHookService.KeyEventArgs e)
    {
        // Bỏ qua input do chính macro bơm vào: macro ghi lại tổ hợp này sẽ tự kích hoạt
        // panic mỗi lần phát lại nếu không lọc.
        if (e.IsInjected) return;

        var vk = TriggerKeyNormalizer.Normalize(e.VirtualKey);

        if (!e.IsKeyDown)
        {
            switch (vk)
            {
                case 0x11: _ctrl = false; break;
                case 0x12: _alt = false; break;
                case 0x10: _shift = false; break;
            }
            return;
        }

        switch (vk)
        {
            case 0x11: _ctrl = true; break;
            case 0x12: _alt = true; break;
            case 0x10: _shift = true; break;
        }

        if (vk == PauseVirtualKey)
        {
            Trigger();
            return;
        }

        if (vk == ChordVirtualKey && _ctrl && _alt && _shift)
            Trigger();
    }

    /// <summary>
    /// Dừng mọi macro + nhả mọi phím/nút. An toàn khi gọi nhiều lần (có debounce).
    /// </summary>
    public void Trigger()
    {
        var now = Environment.TickCount64;
        if (now - _lastTriggerMs < DebounceMs) return;
        _lastTriggerMs = now;

        // ReleaseAll bên dưới gửi key-up cho modifier dưới dạng input TIÊM (bị hook bỏ
        // qua), nên phải tự xoá trạng thái — nếu không lần bấm F12 trần sau đó sẽ kích
        // hoạt panic lần nữa.
        _ctrl = false;
        _alt = false;
        _shift = false;

        try
        {
            // 1. Yêu cầu dừng trước để vòng phát không bấm thêm phím mới.
            _proPlayback.RequestStop();
            _basicPlayback.RequestStop();

            // 2. Nhả ngay — người dùng phải thấy tác dụng tức thì.
            var released = _sender.ReleaseAll();

            // 3. Mở khoá engine: nếu đang ghi macro thì đây là đường thoát duy nhất,
            //    vì mọi phím tắt khác đều bị bỏ qua khi _locked = true.
            _proEngine.Unlock();
            _basicEngine.Unlock();

            DiagnosticsLog.Append("Macro/Panic",
                $"Phím thoát khẩn cấp → đã dừng mọi macro, nhả {released} input (phím + nút chuột).");

            PanicTriggered?.Invoke();

            try
            {
                _toast.Show("🛑 Đã dừng toàn bộ macro",
                    $"Đã nhả mọi phím/nút chuột đang bị giữ. Lần sau bấm {ChordDisplay} hoặc Pause khi cần.");
            }
            catch
            {
            }

            // 4. Nhả lần cuối sau khi vòng phát thực sự kết thúc: nó có thể vừa kịp bấm
            //    thêm một phím trong lúc ta đang nhả.
            Task.Run(() =>
            {
                try
                {
                    var deadline = Environment.TickCount64 + 600;
                    while ((_proPlayback.IsPlaying || _basicPlayback.IsPlaying) &&
                           Environment.TickCount64 < deadline)
                        Thread.Sleep(10);
                    _sender.ReleaseAll();
                }
                catch
                {
                }
            });
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("Macro/Panic", ex);
        }
    }

    public void Dispose()
    {
        if (!_started) return;
        _started = false;
        _hook.KeyEvent -= OnKeyEvent;
        _shell.PanicHotkeyPressed -= OnPanicHotkey;
        _shell.UnregisterPanicHotkey();
    }
}
