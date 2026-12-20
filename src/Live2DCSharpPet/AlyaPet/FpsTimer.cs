using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Avalonia.OpenGL.Controls;
using Avalonia.Threading;

namespace Live2DCSharpSDK.Avalonia;

/// <summary>
/// Bo dieu nhip khung hinh cho <see cref="OpenGlControlBase"/>.
///
/// <para><b>Vi sao khong dung "ve xong roi Sleep(interval)":</b> cach do cho chu ky
/// = thoi gian ve + thoi gian ngu. Voi model Live2D nang (~28 ms/khung) va FPS 30
/// (33 ms), chu ky thanh ~61 ms => chi con ~16 FPS, cam giac rat lag.</para>
///
/// <para><b>Cach lam o day:</b> tinh deadline tuyen doi tu mot moc co dinh
/// (<c>nextDue += interval</c>), nen sai so khong cong don. Neu da tre qua 1 khung
/// thi bo qua khung do thay vi don no vao hang doi (tranh "duoi kip" ngay cang lag).</para>
///
/// <para><b>Chong nghen hang doi:</b> chi giu toi da 1 yeu cau ve dang cho. Neu UI
/// thread chua ve xong, khong post them - neu khong moi khung se xep hang va pet
/// phan hoi tre dan.</para>
/// </summary>
public sealed class FpsTimer : IDisposable
{
    readonly OpenGlControlBase _render;
    readonly Stopwatch _clock = Stopwatch.StartNew();
    readonly object _lock = new();

    Thread? _thread;
    volatile bool _run;
    volatile bool _paused;

    int _pending;              // 1 = da co 1 yeu cau ve dang cho UI thread
    double _nextDueMs;         // deadline cua khung ke tiep (ms, theo _clock)

    int _fps = 30;

    // Windows mac dinh lam tron Thread.Sleep len ~15,6 ms (do phan giai timer he thong).
    // Voi FPS 30 (33 ms) dieu nay lam moi khung tre them 5-13 ms => tut xuong ~20 FPS.
    // timeBeginPeriod(1) dua do phan giai ve 1 ms de bam deadline chinh xac.
    [DllImport("winmm.dll", EntryPoint = "timeBeginPeriod")]
    static extern uint TimeBeginPeriod(uint ms);

    [DllImport("winmm.dll", EntryPoint = "timeEndPeriod")]
    static extern uint TimeEndPeriod(uint ms);

    bool _timerRaised;

    /// <summary>So khung mong muon moi giay (10..240).</summary>
    public int Fps
    {
        get => _fps;
        set
        {
            int v = Math.Clamp(value, 10, 240);
            if (v == _fps) return;
            _fps = v;
            // Dat lai moc de khong phai cho deadline cu (co the cach rat xa).
            lock (_lock) _nextDueMs = _clock.Elapsed.TotalMilliseconds;
        }
    }

    /// <summary>Tam dung ve (khung hinh bi an) de khong ton CPU/GPU.</summary>
    public bool Pause
    {
        get => _paused;
        set
        {
            if (_paused == value) return;
            _paused = value;
            if (!value)
            {
                lock (_lock) _nextDueMs = _clock.Elapsed.TotalMilliseconds;
            }
        }
    }

    /// <summary>So khung thuc te trong giay vua roi.</summary>
    public int NowFps { get; private set; }

    /// <summary>Goi moi giay voi so khung thuc te (dung de hien thi/debug).</summary>
    public Action<int>? FpsTick { get; init; }

    public FpsTimer(OpenGlControlBase render)
    {
        _render = render;
        _run = true;
        _nextDueMs = 0;

        _thread = new Thread(Loop)
        {
            Name = "AlyaPet.RenderPacer",
            IsBackground = true,
            Priority = ThreadPriority.AboveNormal,
        };
        _thread.Start();
    }

    void Loop()
    {
        // Nang do phan giai timer 1 lan cho ca vong doi cua thread nay.
        if (!_timerRaised)
        {
            _timerRaised = true;
            try { TimeBeginPeriod(1); } catch { /* khong co winmm: bo qua */ }
        }

        var counter = Stopwatch.StartNew();
        int frames = 0;

        while (_run)
        {
            if (_paused)
            {
                // Khong ve khi dang an: nghi dai, khong dot CPU.
                Thread.Sleep(50);
                _nextDueMs = _clock.Elapsed.TotalMilliseconds;
                continue;
            }

            double now = _clock.Elapsed.TotalMilliseconds;
            double due;
            lock (_lock) due = _nextDueMs;

            double wait = due - now;
            if (wait > 0)
            {
                // Ngu giam dan: khoang lon -> ngu mot lan gan het; khoang nho -> ngu
                // tung 1 ms (da co timeBeginPeriod(1)); cuoi cung quay nhe de khong
                // bao gio ngu qua deadline.
                if (wait > 9.0)
                {
                    Thread.Sleep((int)(wait - 7.0));
                    continue;
                }
                if (wait > 1.2)
                {
                    Thread.Sleep(1);
                    continue;
                }

                var spin = Stopwatch.StartNew();
                while (spin.Elapsed.TotalMilliseconds < wait && _run && !_paused)
                    Thread.SpinWait(30);
                continue;
            }

            // Den han (hoac tre): dat deadline ke tiep theo moc tuyet doi.
            double interval = 1000.0 / _fps;
            lock (_lock)
            {
                _nextDueMs += interval;
                // Tre qua 2 khung => bo khung, dong bo lai moc thay vi don no.
                if (_nextDueMs < now - interval)
                    _nextDueMs = now + interval;
            }

            // Chi 1 yeu cau ve toi da: neu UI thread con dang ve thi bo khung nay.
            if (Interlocked.CompareExchange(ref _pending, 1, 0) == 0)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    Volatile.Write(ref _pending, 0);
                    if (_run && !_paused) _render.RequestNextFrameRendering();
                }, DispatcherPriority.Render);
            }

            frames++;
            if (counter.ElapsedMilliseconds >= 1000)
            {
                NowFps = frames;
                FpsTick?.Invoke(frames);
                frames = 0;
                counter.Restart();
            }
        }
    }

    public void Close() => Dispose();

    public void Dispose()
    {
        if (!_run) return;
        _run = false;
        try { _thread?.Join(300); } catch { /* khong quan trong khi thoat */ }
        _thread = null;
        if (_timerRaised)
        {
            try { TimeEndPeriod(1); } catch { }
            _timerRaised = false;
        }
    }
}
