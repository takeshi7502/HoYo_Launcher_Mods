using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace AutoSkipStoryV2Plugin;

/// <summary>
/// Vòng lặp Auto Skip V2. Chỉ chụp 4 vùng nhỏ khi cần, không đọc toàn màn:
///   top    — thanh điều khiển góc trên trái (mọi chu kỳ)
///   hp     — thanh máu đáy giữa (mọi chu kỳ)
///   skip   — chấm vàng bỏ qua (chỉ khi sắp bấm)
///   option — dãy lựa chọn (chỉ khi không có chấm bỏ qua)
/// </summary>
internal sealed class AutoSkipRunner : IDisposable
{
    private const int InputMouse = 0;
    private const uint MouseLeftDown = 0x0002;
    private const uint MouseLeftUp = 0x0004;

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int dx, dy;
        public uint mouseData, dwFlags, time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion { [FieldOffset(0)] public MouseInput mi; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input { public uint type; public InputUnion u; }

    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint n, Input[] p, int size);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool GetCursorPos(out CursorPoint point);

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorPoint { public int X, Y; }
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern uint MapVirtualKey(uint code, uint mapType);
    private const uint KeyUp = 0x0002;
    private const uint WmMouseMove = 0x0200, WmLButtonDown = 0x0201, WmLButtonUp = 0x0202;
    private const uint WmKeyDown = 0x0100, WmKeyUp = 0x0101, WmChar = 0x0102;
    private const uint WmActivate = 0x0006;
    private const int VkSpace = 0x20;
    private const int MkLButton = 0x0001;

    private static readonly int InputSize = Marshal.SizeOf<Input>();

    private readonly string _gameName;
    private readonly V2Settings _settings;
    private readonly Action<string> _log;
    private readonly Action<string, string> _status;
    private readonly Action<StoryDetection> _detected;
    private readonly Action? _autoStopped;
    private readonly Action<int>? _clickModeChanged;
    private readonly GameFrameCapture _capture = new();
    private readonly object _gate = new();

    private CancellationTokenSource? _cts;
    private int _clickCount;
    private int _storyFrames;
    private bool _voiceWaitDone;
    private long _nextClickDue;
    private long _nextPickDue;
    private byte[]? _lastTop;
    private byte[]? _lastHp;
    // Chế độ chuột thật: mượn con trỏ trong lúc bỏ qua cốt truyện rồi trả về chỗ cũ.
    private bool _cursorSaved;
    private int _savedCursorX, _savedCursorY;
    private int _lastClickX, _lastClickY;
    // Mốc bắt đầu "không còn thấy cốt truyện" — chỉ trả chuột khi trạng thái này
    // kéo dài, tránh giật con trỏ qua lại ở các đoạn chuyển cảnh ngắn.
    private long _storyLostAt;
    // Dấu vân tay vùng phụ đề để biết cú bấm nền có ăn hay không.
    private long _dialogueSig;
    private int _stalledClicks;
    // Nhớ cửa sổ game giữa các vòng: liệt kê process mỗi 100 ms là quá tốn.
    private IntPtr _gameHwnd;
    private uint _gamePid;

    public bool IsRunning { get { lock (_gate) return _cts is not null; } }
    public int ClickCount { get { lock (_gate) return _clickCount; } }

    public AutoSkipRunner(string gameExePath, V2Settings settings,
        Action<string> log, Action<string, string> status, Action<StoryDetection> detected,
        Action? autoStopped = null, Action<int>? clickModeChanged = null)
    {
        _settings = settings;
        _log = log;
        _status = status;
        _detected = detected;
        _autoStopped = autoStopped;
        _clickModeChanged = clickModeChanged;
        var name = Path.GetFileNameWithoutExtension(gameExePath);
        _gameName = string.IsNullOrWhiteSpace(name) ? "YuanShen" : name;
    }

    public static IntPtr FindGameWindow(string gameName, out uint pid)
    {
        pid = 0;
        Process[]? processes = null;
        try
        {
            processes = Process.GetProcessesByName(gameName);
            foreach (var process in processes)
            {
                try
                {
                    process.Refresh();
                    if (!process.HasExited && process.MainWindowHandle != IntPtr.Zero)
                    {
                        pid = (uint)process.Id;
                        return process.MainWindowHandle;
                    }
                }
                catch { }
            }
        }
        catch { }
        finally
        {
            if (processes is not null)
                foreach (var p in processes) try { p.Dispose(); } catch { }
        }
        return IntPtr.Zero;
    }

    public static bool IsForeground(uint gamePid)
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return false;
        GetWindowThreadProcessId(hwnd, out var pid);
        return pid == gamePid;
    }

    public bool Start()
    {
        CancellationTokenSource cts;
        lock (_gate)
        {
            if (_cts is not null) return false;
            _clickCount = 0;
            _storyFrames = 0;
            _voiceWaitDone = false;
            _nextClickDue = 0;
            _nextPickDue = 0;
            _cursorSaved = false;
            _dialogueSig = 0;
            _stalledClicks = 0;
            cts = _cts = new CancellationTokenSource();
        }
        _log($"Auto Skip V2 bật — game='{_gameName}', ngưỡng={_settings.MatchThreshold:0.00}.");
        _ = Task.Run(() => Run(cts));
        return true;
    }

    public void Stop(string? reason = null)
    {
        CancellationTokenSource? cts;
        lock (_gate)
        {
            cts = _cts;
            _cts = null;
        }
        if (cts is null) return;
        try { cts.Cancel(); } catch { }
        RestoreCursor();
        _log("Auto Skip V2 tắt." + (string.IsNullOrEmpty(reason) ? "" : " " + reason));
    }

    /// <summary>Lưu ảnh ghép từ 2 vùng chụp gần nhất để xem khi nhận diện sai.</summary>
    public string? SaveDebugFrame(string dir)
    {
        byte[]? top, hp;
        lock (_gate) { top = _lastTop; hp = _lastHp; }
        if (top is null || hp is null) return null;

        try
        {
            Directory.CreateDirectory(dir);
            var w = StoryDetector.HpW;
            var h = StoryDetector.HpH + StoryDetector.TopH + 8;
            var canvas = new byte[w * h * 4];
            for (var i = 0; i < canvas.Length; i += 4)
            {
                canvas[i] = 24; canvas[i + 1] = 24; canvas[i + 2] = 28; canvas[i + 3] = 255;
            }
            for (var y = 0; y < StoryDetector.TopH; y++)
                Array.Copy(top, y * StoryDetector.TopW * 4, canvas,
                    y * w * 4, StoryDetector.TopW * 4);
            var dstRow = (StoryDetector.TopH + 8) * w * 4;
            for (var y = 0; y < StoryDetector.HpH; y++)
                Array.Copy(hp, y * StoryDetector.HpW * 4, canvas,
                    dstRow + y * w * 4, StoryDetector.HpW * 4);

            var path = Path.Combine(dir, "frame-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".png");
            PngIO.SaveBgra(path, canvas, w, h);
            return path;
        }
        catch { return null; }
    }

    private void Run(CancellationTokenSource cts)
    {
        var ct = cts.Token;
        var clock = Stopwatch.StartNew();
        var rng = new Random();
        var gameSeen = false;
        var misses = 0;
        string? gameName = _gameName;

        try
        {
            while (!ct.IsCancellationRequested)
            {
                // Chỉ dò lại process khi cửa sổ cũ không còn tồn tại (game tắt/mở lại).
                if (_gameHwnd == IntPtr.Zero || !IsWindow(_gameHwnd))
                {
                    _gameHwnd = FindGameWindow(gameName!, out var pid);
                    _gamePid = _gameHwnd == IntPtr.Zero ? 0 : pid;
                }
                var hwnd = _gameHwnd;
                var gamePid = _gamePid;
                if (hwnd == IntPtr.Zero)
                {
                    misses++;
                    // Chờ ngắn lúc bật (8 x 300ms) để game kịp mở; nếu đã từng thấy
                    // game rồi thì chỉ cần 2 lần miss (~600ms) là tự tắt ngay.
                    if (misses >= (gameSeen ? 2 : 8))
                    {
                        _status("Đã tự tắt", "Không thấy cửa sổ game — Auto Skip đã tắt.");
                        Stop("Không thấy game.");
                        try { _autoStopped?.Invoke(); } catch { }
                        break;
                    }
                    _status("Đang chờ game", $"Chưa thấy cửa sổ game... ({misses}/8)");
                    Sleep(300, ct);
                    continue;
                }
                gameSeen = true;
                misses = 0;

                if (!IsForeground(gamePid))
                {
                    _status("Tạm dừng", "Game không ở foreground — không bấm");
                    Sleep(200, ct);
                    continue;
                }

                if (!GameFrameCapture.TryGetGeometry(hwnd, out var cw, out var ch,
                        out var ox, out var oy))
                {
                    Sleep(250, ct);
                    continue;
                }

                // Scale theo CHIỀU CAO, neo góc trên trái. 21:9 / 16:10 vẫn khớp.
                var s = ch / 1080.0;
                var top = _capture.TryCaptureRegion(hwnd,
                    0, 0, (int)Math.Ceiling(StoryDetector.TopW * s),
                    (int)Math.Ceiling(StoryDetector.TopH * s),
                    StoryDetector.TopW, StoryDetector.TopH);
                // Thanh máu neo theo đáy + tâm chiều ngang.
                var hp = _capture.TryCaptureRegion(hwnd,
                    cw / 2 - (int)(384 * s), ch - (int)(108 * s),
                    (int)Math.Ceiling(StoryDetector.HpW * s),
                    (int)Math.Ceiling(StoryDetector.HpH * s),
                    StoryDetector.HpW, StoryDetector.HpH);

                if (top is null || hp is null)
                {
                    _status("Đang chờ ảnh", "Chưa chụp được vùng game");
                    Sleep(250, ct);
                    continue;
                }
                lock (_gate) { _lastTop = (byte[])top.Clone(); _lastHp = (byte[])hp.Clone(); }

                // BetterGI xử lý màn hình loading: frame gần như đồng màu thì không bấm.
                if (_settings.LoadingGuardEnabled &&
                    ClickZoneDetector.IsUniformFrame(top, StoryDetector.TopW, StoryDetector.TopH))
                {
                    _storyFrames = 0;
                    _status("Màn hình loading", "Frame gần như trống — tạm dừng bấm.");
                    Sleep(200, ct);
                    continue;
                }

                var d = StoryDetector.Evaluate(top, hp, _settings.MatchThreshold);
                try { _detected(d); } catch { }
                var scoreText = $"Play={d.PlayScore:0.00} Pause={d.PauseScore:0.00} " +
                                $"List={d.ListScore:0.00} Pencil={d.PencilScore:0.00} " +
                                $"Speaker={d.SpeakerScore:0.00}";

                if (d.HasHpBar)
                {
                    _storyFrames = 0;
                    MarkStoryLost();
                    // BetterGI autoPick: chỉ nhặt khi ngoài cốt truyện, dùng icon thay vì OCR.
                    if (_settings.AutoPickEnabled && clock.ElapsedMilliseconds >= _nextPickDue)
                    {
                        var pickX = (int)(cw * 0.36);
                        var pickY = (int)(ch * 0.72);
                        var pickW = (int)Math.Ceiling(cw * 0.28);
                        var pickH = (int)Math.Ceiling(ch * 0.16);
                        var pick = _capture.TryCaptureRegion(hwnd, pickX, pickY, pickW, pickH, 240, 120);
                        if (pick is not null && ClickZoneDetector.HasLootLikeIcon(pick, 240, 120)
                            && IsForeground(gamePid))
                        {
                            PressPickKey();
                            _nextPickDue = clock.ElapsedMilliseconds + 250;
                        }
                    }
                    _status("Ngoài cốt truyện", "Có thanh máu — tuyệt đối không bấm. " + scoreText);
                    Sleep(150, ct);
                    continue;
                }

                if (!d.InStory)
                {
                    _storyFrames = 0;
                    MarkStoryLost();
                    _status("Không có dấu hiệu", "Không máu nhưng tầng 1 chưa khớp. " + scoreText);
                    Sleep(150, ct);
                    continue;
                }

                _storyLostAt = 0;
                _storyFrames++;
                if (_storyFrames < 2)
                {
                    _status("Đang xác nhận", "Khớp ảnh lần 1. " + scoreText);
                    Sleep(120, ct);
                    continue;
                }

                // Port từ BetterGI autoWaitDialogueOptionVoice: chờ cố định lần đầu
                // khi vào cốt truyện để hội thoại/giọng nói kịp hiện (không cần VAD).
                if (!_voiceWaitDone && _settings.VoiceWaitMs > 0)
                {
                    _voiceWaitDone = true;
                    _status("Chờ giọng nói", $"Chờ {_settings.VoiceWaitMs}ms trước khi bấm. " + scoreText);
                    Sleep(_settings.VoiceWaitMs, ct);
                    if (ct.IsCancellationRequested) break;
                }

                if (clock.ElapsedMilliseconds < _nextClickDue)
                {
                    _status("Trong cốt truyện", "Chờ nhịp bấm. " + scoreText);
                    Sleep(80, ct);
                    continue;
                }

                // Chế độ nền: nếu bấm 10 nhịp mà vùng phụ đề không đổi một pixel thì
                // gần như chắc chắn game không nhận PostMessage → tự chuyển sang
                // chuột thật để không đứng im. Chỉ áp dụng cho chế độ 3.
                if (_settings.ClickMode == 3 && DialogueSignature(hwnd, cw, ch) is { } sig)
                {
                    if (_dialogueSig != 0 && sig == _dialogueSig) _stalledClicks++;
                    else _stalledClicks = 0;
                    _dialogueSig = sig;
                    if (_stalledClicks >= 10)
                    {
                        _settings.ClickMode = 0;
                        _stalledClicks = 0;
                        _clickModeChanged?.Invoke(0);
                        _log("PostMessage không làm đổi khung hình sau 10 nhịp — tự chuyển sang chuột thật.");
                        _status("Đã đổi cách bấm", "Game không nhận bấm nền — chuyển sang chuột thật.");
                    }
                }

                var (screenX, screenY, how) = FindClickPoint(hwnd, cw, ch, ox, oy, s);
                if (_settings.BeforeClickDelayMs > 0)
                {
                    Sleep(_settings.BeforeClickDelayMs, ct);
                    if (ct.IsCancellationRequested) break;
                }
                Click(hwnd, screenX, screenY, screenX - ox, screenY - oy);
                if (how.Contains("lựa chọn") && _settings.AfterChooseDelayMs > 0)
                {
                    Sleep(_settings.AfterChooseDelayMs, ct);
                    if (ct.IsCancellationRequested) break;
                }
                int n;
                lock (_gate) { n = ++_clickCount; }
                var jitter = _settings.JitterMaxMs > _settings.JitterMinMs
                    ? rng.Next(_settings.JitterMinMs, _settings.JitterMaxMs + 1)
                    : _settings.JitterMinMs;
                var delta = jitter > 0 && rng.Next(2) == 0 ? -jitter : jitter;
                _nextClickDue = clock.ElapsedMilliseconds + Math.Max(50, _settings.IntervalMs + delta);
                if (n == 1 || n % 20 == 0)
                    _log($"Click #{n}: {how} at ({screenX},{screenY}) | {scoreText}");
                _status("Đang bấm", $"Đã bấm {n} lần — {how}. " + scoreText);
                Sleep(80, ct);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _log("Lỗi vòng lặp Auto Skip V2: " + ex);
            _status("Lỗi", ex.Message);
        }
        finally
        {
            // Chỉ xoá khi đúng CTS của vòng lặp này: nếu người dùng Tắt rồi Bật lại
            // thật nhanh thì vòng cũ kết thúc sau vòng mới và sẽ xoá nhầm cờ đang chạy.
            lock (_gate) { if (ReferenceEquals(_cts, cts)) _cts = null; }
            _capture.Dispose();
            try { cts.Dispose(); } catch { }
        }
    }

    /// <summary>Chỉ chụp thêm 1 trong 2 vùng nhỏ cần thiết để chọn điểm bấm.</summary>
    private (int X, int Y, string How) FindClickPoint(IntPtr hwnd, int cw, int ch,
        int ox, int oy, double s)
    {
        // Thứ tự QUAN TRỌNG: phải dò đáp án TRƯỚC chấm bỏ qua.
        // Genshin vẫn vẽ chấm vàng ở giữa đáy khi đang chờ chọn đáp án; nếu bấm
        // chấm trước thì chỉ bấm vào giữa đáy — chỗ đó không có tác dụng khi
        // danh sách lựa chọn đang mở, nên plugin đứng im mãi (lỗi 2.3.3).
        // BetterGI mặc định chọn dòng ĐẦU; plugin cũ chọn dòng CUỐI.
        var first = _settings.OptionStrategy == 0;
        var optX = (int)(cw * 0.58);
        var optY = (int)(ch * 0.52);
        var optW = (int)Math.Ceiling(cw * 0.32);
        var optH = (int)Math.Ceiling(ch * 0.30);
        var opt = _capture.TryCaptureRegion(hwnd, optX, optY, optW, optH, 240, 240);
        // UI tiếng Việt/Anh: chữ trắng trên nền tối → dò theo dải sáng trước.
        if (opt is not null && ClickZoneDetector.FindOptionRow(opt, 240, 240, first) is { } row)
            return (ox + optX + row.X * optW / 240,
                    oy + optY + row.Y * optH / 240,
                    first ? "dòng lựa chọn đầu (text)" : "dòng lựa chọn cuối (text)");
        if (opt is not null && ClickZoneDetector.FindOption(opt, 240, 240, first) is { } hit)
            return (ox + optX + hit.X * optW / 240,
                    oy + optY + hit.Y * optH / 240,
                    first ? "dòng lựa chọn đầu tiên" : "dòng lựa chọn dưới cùng");

        // Không thấy đáp án → bấm chấm vàng "bỏ qua" ở giữa đáy.
        var skipX = (int)(cw * 0.41);
        var skipY = (int)(ch * 0.91);
        var skipW = (int)Math.Ceiling(cw * 0.18);
        var skipH = (int)Math.Ceiling(ch * 0.09);
        var skip = _capture.TryCaptureRegion(hwnd, skipX, skipY, skipW, skipH, 200, 80);
        if (skip is not null && ClickZoneDetector.HasSkipDot(skip, 200, 80))
            return (ox + skipX + skipW / 2, oy + skipY + skipH / 2, "chấm bỏ qua");

        return (ox + cw / 2, oy + (int)(ch * 0.965), "giữa đáy màn hình");
    }

    /// <summary>
    /// 4 cách bấm (đúng thứ tự combo "Cách bấm"):
    ///  • 0 = SendInput chuột thật, MƯỢN con trỏ rồi trả về chỗ cũ khi hết cốt truyện;
    ///  • 1 = SendInput chuột thật, để nguyên con trỏ ở chỗ vừa bấm;
    ///  • 2 = phím Space gửi vào cửa sổ game;
    ///  • 3 = PostMessage nền — Genshin (Unity) đọc vị trí con trỏ thật nên thường
    ///        KHÔNG nhận; tự chuyển sang 0 sau 10 nhịp khung hình không đổi.
    /// </summary>
    private void Click(IntPtr hwnd, int screenX, int screenY, int clientX, int clientY)
    {
        try
        {
            switch (_settings.ClickMode)
            {
                case 0: // chuột thật + trả con trỏ về chỗ cũ
                case 1: // chuột thật, giữ nguyên con trỏ
                    // Nhớ vị trí con trỏ THẬT một lần khi bắt đầu bỏ qua cốt truyện,
                    // rồi trả lại khi xong. Tránh nhấp nháy con trỏ mỗi cú bấm.
                    if (_settings.ClickMode == 0 && !_cursorSaved && GetCursorPos(out var saved))
                    {
                        _savedCursorX = saved.X;
                        _savedCursorY = saved.Y;
                        _cursorSaved = true;
                    }
                    if (!SetCursorPos(screenX, screenY)) return;
                    _lastClickX = screenX;
                    _lastClickY = screenY;
                    SendInput(1, new[] { MakeMouse(MouseLeftDown) }, InputSize);
                    Thread.Sleep(35);
                    SendInput(1, new[] { MakeMouse(MouseLeftUp) }, InputSize);
                    break;
                case 2:
                    PostKey(hwnd, VkSpace);
                    break;
                default:
                    PostClick(hwnd, clientX, clientY);
                    break;
            }
        }
        catch { }
    }

    /// <summary>Tổng độ sáng vùng phụ đề (90x24) — đổi là biết hội thoại đã tiến.</summary>
    private long? DialogueSignature(IntPtr hwnd, int cw, int ch)
    {
        var crop = _capture.TryCaptureRegion(hwnd,
            (int)(cw * 0.15), (int)(ch * 0.76),
            (int)Math.Ceiling(cw * 0.70), (int)Math.Ceiling(ch * 0.20), 90, 24);
        if (crop is null) return null;
        long sum = 0;
        for (var i = 0; i < crop.Length; i += 4)
            sum += (crop[i] * 29 + crop[i + 1] * 150 + crop[i + 2] * 77) >> 8;
        return sum;
    }

    /// <summary>Ghi nhận đã ra khỏi cốt truyện; chỉ trả chuột khi kéo dài > 1,5s.</summary>
    private void MarkStoryLost()
    {
        var now = Environment.TickCount64;
        if (_storyLostAt == 0) _storyLostAt = now;
        else if (now - _storyLostAt > 1_500) RestoreCursor();
    }

    /// <summary>
    /// Trả con trỏ về chỗ cũ sau khi hết cốt truyện. Nếu người dùng đã tự di
    /// chuột đi chỗ khác thì thôi, không giật về nữa.
    /// </summary>
    private void RestoreCursor()
    {
        if (!_cursorSaved) return;
        _cursorSaved = false;
        try
        {
            if (GetCursorPos(out var now))
            {
                var dx = now.X - _lastClickX;
                var dy = now.Y - _lastClickY;
                if (dx * dx + dy * dy > 60 * 60) return; // người dùng đã tự di chuột
            }
            SetCursorPos(_savedCursorX, _savedCursorY);
        }
        catch { }
    }

    /// <summary>
    /// Bấm nền đúng như BetterGI (PostMessageSimulator.LeftButtonClickBackground):
    /// phải gửi WM_ACTIVATE trước, nếu không game coi cửa sổ đang ở nền và BỎ QUA
    /// cả click lẫn phím. Đây chính là bước plugin 2.3.x còn thiếu.
    /// </summary>
    private static void PostClick(IntPtr hwnd, int x, int y)
    {
        var lp = (IntPtr)((y << 16) | (x & 0xFFFF));
        PostMessage(hwnd, WmActivate, (IntPtr)1, IntPtr.Zero);
        PostMessage(hwnd, WmLButtonDown, (IntPtr)MkLButton, lp);
        Thread.Sleep(80);
        PostMessage(hwnd, WmLButtonUp, IntPtr.Zero, lp);
    }

    /// <summary>BetterGI gửi thêm WM_CHAR giữa KEYDOWN và KEYUP, và lParam có scancode.</summary>
    private static void PostKey(IntPtr hwnd, int vk)
    {
        var down = MakeKeyLParam(vk, false);
        var up = MakeKeyLParam(vk, true);
        PostMessage(hwnd, WmActivate, (IntPtr)1, IntPtr.Zero);
        PostMessage(hwnd, WmKeyDown, (IntPtr)vk, down);
        PostMessage(hwnd, WmChar, (IntPtr)vk, down);
        PostMessage(hwnd, WmKeyUp, (IntPtr)vk, up);
    }

    private static IntPtr MakeKeyLParam(int vk, bool up)
    {
        var scan = MapVirtualKey((uint)vk, 0) & 0xFFu;
        var lp = 1u | (scan << 16);
        if (IsExtendedKey(vk)) lp |= 1u << 24;
        if (up) lp |= (1u << 30) | (1u << 31);
        return (IntPtr)lp;
    }

    private static bool IsExtendedKey(int vk) => vk is
        0x21 or 0x22 or 0x23 or 0x24 or 0x25 or 0x26 or 0x27 or 0x28 or 0x2D or 0x2E or 0x90 or 0x91;

    private static Input MakeMouse(uint flags) => new()
    {
        type = InputMouse,
        u = new InputUnion { mi = new MouseInput { dx = 0, dy = 0, dwFlags = flags } }
    };

    private void PressPickKey()
    {
        try
        {
            var vk = (byte)_settings.PickKeyVk;
            keybd_event(vk, 0, 0, UIntPtr.Zero);
            Thread.Sleep(20);
            keybd_event(vk, 0, KeyUp, UIntPtr.Zero);
            _log($"AutoPick: nhấn VK{vk} để nhặt đồ.");
        }
        catch { }
    }

    private static void Sleep(int ms, CancellationToken ct)
    {
        var deadline = Environment.TickCount64 + ms;
        while (Environment.TickCount64 < deadline && !ct.IsCancellationRequested)
            Thread.Sleep(Math.Min(25, ms));
    }

    public void Dispose() => Stop();
}
