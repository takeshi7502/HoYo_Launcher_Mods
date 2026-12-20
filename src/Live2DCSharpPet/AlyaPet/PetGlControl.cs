using System;
using System.IO;
using System.Runtime.InteropServices;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.VisualTree;
using Avalonia.Controls;
using Live2DCSharpSDK.App;
using Live2DCSharpSDK.Avalonia;      // AvaloniaApi (copy tu sample, giu nguyen namespace)
using Live2DCSharpSDK.Framework;
using Live2DCSharpSDK.OpenGL;

namespace AlyaPet;

/// <summary>Control OpenGL ve model Alya. Dua tren OpenGlPageControl cua Live2DCSharpSDK.OpenGL.Avalonia (MIT).</summary>
public class PetGlControl : OpenGlControlBase
{
    LAppDelegate? _lapp;
    CubismContext? _context;
    LAppModel? _model;
    readonly PetBehavior _behavior = new();
    DateTime _time;

    int _frames;
    bool _diagDone;
    bool _scaleLogged;

    // Do thoi gian de tim cho nghen: tong thoi gian 1 khung va thoi gian rieng
    // phan cap nhat + ve cua SDK.
    readonly System.Diagnostics.Stopwatch _frameSw = new();
    readonly System.Diagnostics.Stopwatch _gapSw = System.Diagnostics.Stopwatch.StartNew();
    double _sumTotalMs, _sumSdkMs, _maxTotalMs, _maxSdkMs;
    double _sumGapMs, _maxGapMs;
    int _perfFrames;

    public string Status { get; private set; } = "";

    // Thoi diem do hop alpha de canh le (khung). Bat dau sau khi model da on dinh
    // vai chu ky va ket thuc truoc 4 giay de khong anh huong luc dang dung.
    const int BoxSampleFirst = 40;
    const int BoxSampleLast = 220;
    const int BoxSampleStep = 20;

    protected override void OnOpenGlInit(GlInterface gl)
    {
        try
        {
            var allocator = new LAppAllocator();
            // Log cua Cubism Core phai an toan: callback bi goi tu native code,
            // neu nem exception se lam treo cac ham native (csmReviveMocInPlace...).
            var option = new CubismOption { LogFunction = PetLog.Write, LoggingLevel = LAppDefine.CubismLoggingLevel };
            _context = CubismContext.Create(allocator, option);
            _context.StartUp();

            _lapp = new LAppDelegateOpenGL(new AvaloniaApi(this, gl))
            {
                BGColor = new(0, 0, 0, 0),      // alpha = 0: nen trong suot
                Context = _context,
            };
            PetLog.Info("[Pet] GL init xong. Renderer=" + gl.GetString(GlConsts.GL_RENDERER)
                              + " | Version=" + gl.GetString(GlConsts.GL_VERSION));
        }
        catch (Exception e)
        {
            PetLog.Info("[Pet] " + e);
            _context?.Dispose(); _context = null;
            Status = "Khoi tao that bai (thieu Live2DCubismCore.dll?): " + e.Message;
            return;
        }

        try
        {
            var dir = Path.IsPathRooted(PetSettings.ModelDirectory)
                ? PetSettings.ModelDirectory
                : Path.Combine(AppContext.BaseDirectory, PetSettings.ModelDirectory);
            PetLog.Info("[Pet] Nap model: " + dir + " / " + PetSettings.ModelName);
            _model = _lapp.Live2dManager.LoadModel(dir, PetSettings.ModelName);
            _model.RandomMotion = false;                 // Alya khong co motion idle
            _model.CustomValueUpdate = true;             // bat hook ghi tham so
            _model.ValueUpdate = m => _behavior.Apply(m, _lapp!.DeltaTime, _lapp.WindowWidth, _lapp.WindowHeight);
            Status = "OK";
            DumpModel();
        }
        catch (Exception e)
        {
            PetLog.Info("[Pet] " + e);
            Status = "Nap model that bai: " + e.Message;
        }
    }

    /// <summary>In thong tin model de chan doan: canvas, drawable, texture, ma tran.</summary>
    void DumpModel()
    {
        if (_model is null) return;
        var m = _model.Model;
        PetLog.Info($"[Pet] canvas={m.GetCanvasWidth()}x{m.GetCanvasHeight()} "
                          + $"drawables={m.GetDrawableCount()} offscreens={m.GetOffscreenCount()} "
                          + $"opacity={m.GetModelOpacity():0.###}");
        PetLog.Info($"[Pet] matrix scale=({m0().GetScaleX():0.####},{m0().GetScaleY():0.####}) "
                          + $"translate=({m0().Tr[12]:0.###},{m0().Tr[13]:0.###})");
        PetLog.Info($"[Pet] textures={_model.Textures.Count}");
        foreach (var t in _model.Textures)
            PetLog.Info($"[Pet]   tex[{t.Index}] id={t.Id} {t.Width}x{t.Height} {t.FileName}");
        PetLog.Info($"[Pet] params={_model.Parameters.Count} motions={_model.MotionGroups.Count} expr={_model.Expressions.Count}");
    }

    Live2DCSharpSDK.Framework.Math.CubismModelMatrix m0() => _model!.ModelMatrix;

    protected override void OnOpenGlDeinit(GlInterface gl)
    {
        _lapp?.Dispose(); _lapp = null; _model = null;
        CubismOffscreenManager_OpenGLES2.ReleaseInstance();
        _context?.Dispose(); _context = null;
    }

    protected override void OnOpenGlRender(GlInterface gl, int fb)
    {
        if (_lapp == null) return;

        _frameSw.Restart();
        double gapMs = _gapSw.Elapsed.TotalMilliseconds;
        _gapSw.Restart();
        _frames++;
        if (_frames <= 3)
            PetLog.Info($"[Pet] frame {_frames} fb={fb} bounds={Bounds.Width}x{Bounds.Height}");

        // Avalonia cung cap framebuffer rieng cho control: phai bind no truoc khi ve,
        // neu khong phan bi duoc cua so nen (mac dinh) va khong duoc compose vao cua so.
        if (fb != 0)
            gl.BindFramebuffer(GlConsts.GL_FRAMEBUFFER, fb);

        int x = (int)Bounds.Width, y = (int)Bounds.Height;
        // VisualRoot cua control trong cua so khong phai TopLevel (Avalonia 12 bo
        // lop RootVisual), nen dung TopLevel.GetTopLevel(this) de lay ty le DPI that.
        var top = TopLevel.GetTopLevel(this);
        if (top is not null)
        {
            // RenderScaling = ty le DPI cua man hinh. Bounds la don vi DIP,
            // nen phai nhan voi ty le nay de viewport khop voi framebuffer that (pixel).
            double s = top.RenderScaling;
            if (s > 0)
            {
                x = (int)Math.Ceiling(Bounds.Width * s);
                y = (int)Math.Ceiling(Bounds.Height * s);
            }
            else if (top.FrameSize is { } fs && fs.Width > 0)
            {
                x = (int)fs.Width; y = (int)fs.Height;
            }
            if (!_scaleLogged)
            {
                _scaleLogged = true;
                PetLog.Info($"[Pet] RenderScaling={s} FrameSize={top.FrameSize} -> viewport {x}x{y} (Bounds {Bounds.Width}x{Bounds.Height})");
            }
        }
        gl.Viewport(0, 0, x, y);
        if (x > 0 && y > 0) _lapp.Live2dManager.SetRenderTargetSize(x, y);

        var now = DateTime.Now;
        float span = _time.Ticks == 0 ? 0 : (float)(now - _time).TotalSeconds;
        _time = now;

        var sdkStart = _frameSw.Elapsed.TotalMilliseconds;
        _lapp.Run(span);
        double sdkMs = _frameSw.Elapsed.TotalMilliseconds - sdkStart;

        if (!_diagDone && _frames >= 3)
        {
            _diagDone = true;
            DumpModel();
            DumpVertexBox();
            // WGL (Core Profile) bao GL_INVALID_OPERATION tu cac lenh kieu GLES2 cua SDK
            // (ANGLE chiu duoc). Da doi chieu pixel: hinh ve giong het ANGLE nen loi nay
            // vo hai - chi ghi nhan de khong lan voi loi that.
            int err = gl.GetError();
            if (err != 0)
                PetLog.Info("[Pet] GL error sau khung 3 = " + err
                                  + " (vo hai: backend WGL/Core Profile, hinh ve da doi chieu dung)");
        }

        if (PetDebug.SnapshotPath is not null && _frames == PetDebug.SnapshotFrame)
            SaveSnapshot(gl, fb, x, y, PetDebug.SnapshotPath);
        if (PetDebug.SnapshotPathLate is not null && _frames == PetDebug.SnapshotLateFrame)
            SaveSnapshot(gl, fb, x, y, PetDebug.SnapshotPathLate);

        // Do hop alpha thuc te vai lan trong ~3 giay dau de canh le chinh xac.
        // Lay hop lon nhat qua mot chu ky tho (3,23 s) nen khong bi cat khi dau nghieng.
        if (_frames is >= BoxSampleFirst and <= BoxSampleLast && (_frames - BoxSampleFirst) % BoxSampleStep == 0)
            MeasureVisibleBox(gl, fb, x, y);

        // --- Thong ke hieu nang: ghi 1 dong moi 120 khung ---
        double totalMs = _frameSw.Elapsed.TotalMilliseconds;
        _sumTotalMs += totalMs;
        _sumSdkMs += sdkMs;
        if (totalMs > _maxTotalMs) _maxTotalMs = totalMs;
        if (sdkMs > _maxSdkMs) _maxSdkMs = sdkMs;
        _sumGapMs += gapMs;
        if (gapMs > _maxGapMs) _maxGapMs = gapMs;
        _perfFrames++;

        if (_perfFrames >= 120)
        {
            PetLog.Info($"[Perf] {_perfFrames} khung (tong {_frames}) | tong TB={_sumTotalMs / _perfFrames:0.00}ms "
                              + $"max={_maxTotalMs:0.00}ms | SDK TB={_sumSdkMs / _perfFrames:0.00}ms "
                              + $"max={_maxSdkMs:0.00}ms | cach nhau TB={_sumGapMs / _perfFrames:0.00}ms max={_maxGapMs:0.00}ms | {_behavior.DebugValues(_model!.Model)}");
            _sumTotalMs = _sumSdkMs = _sumGapMs = 0;
            _maxTotalMs = _maxSdkMs = _maxGapMs = 0;
            _perfFrames = 0;
        }
    }

    /// <summary>
    /// Doc pixel truc tiep tu framebuffer va ghi ra file raw (RGBA8, hang tren truc).
    /// Dung de kiem chung chinh xac pixel ve ra cua renderer (ke ca alpha),
    /// vi cua so trong suot khong chup duoc bang GDI.
    /// </summary>
    unsafe void SaveSnapshot(GlInterface gl, int fb, int w, int h, string path)
    {
        if (w <= 0 || h <= 0) return;
        try
        {
            if (fb != 0) gl.BindFramebuffer(GlConsts.GL_FRAMEBUFFER, fb);
            int stride = w * 4;
            var pixels = Marshal.AllocHGlobal(stride * h);
            gl.ReadPixels(0, 0, w, h, GlConsts.GL_RGBA, GlConsts.GL_UNSIGNED_BYTE, pixels);

            // GL doc tu duoi len: ghi ra theo thu tu hang tren -> duoi.
            var src = (byte*)pixels;
            using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
            using var w2 = new BinaryWriter(fs);
            w2.Write(w); w2.Write(h);
            var row = new byte[stride];
            for (int y = h - 1; y >= 0; y--)
            {
                Marshal.Copy((IntPtr)(src + y * stride), row, 0, stride);                w2.Write(row);
            }
            Marshal.FreeHGlobal(pixels);
            PetLog.Info($"[Pet] Da luu snapshot {w}x{h} -> {path}");
        }
        catch (Exception e)
        {
            PetLog.Info("[Pet] snapshot that bai: " + e.Message);
        }
    }

    /// <summary>
    /// Do hop bao cua phan alpha nhin thay trong framebuffer roi doi ve toa do model.
    /// Dung de <see cref="PetBehavior.Place"/> canh nhan vat sat mep cua so: hop
    /// vertex rong hon hinh ve that nen canh theo no se con ho mot khoang.
    /// </summary>
    unsafe void MeasureVisibleBox(GlInterface gl, int fb, int w, int h)
    {
        if (_model is null || w <= 0 || h <= 0) return;
        try
        {
            if (fb != 0) gl.BindFramebuffer(GlConsts.GL_FRAMEBUFFER, fb);
            int stride = w * 4;
            var pixels = Marshal.AllocHGlobal(stride * h);
            gl.ReadPixels(0, 0, w, h, GlConsts.GL_RGBA, GlConsts.GL_UNSIGNED_BYTE, pixels);

            var src = (byte*)pixels;
            int x0 = int.MaxValue, x1 = int.MinValue, y0 = int.MaxValue, y1 = int.MinValue;
            for (int y = 0; y < h; y++)
            {
                byte* row = src + y * stride;
                for (int x = 0; x < w; x++)
                {
                    if (row[x * 4 + 3] <= 8) continue;      // bo qua pixel trong suot
                    if (x < x0) x0 = x;
                    if (x > x1) x1 = x;
                    if (y < y0) y0 = y;
                    if (y > y1) y1 = y;
                }
            }
            Marshal.FreeHGlobal(pixels);
            if (x1 < x0 || y1 < y0) return;

            // Doi pixel -> clip space cua cua so (-1..1). Day chinh la toa do ma
            // compositor nhin thay, khong can nghich dao ma tran (ma tran con bi
            // nhan voi projection cua SDK nen khong doi 1:1 ra pixel).
            // GL doc tu duoi len: chi so y = 0 la day cua so (clip y = -1).
            float cx0 = (x0 + 0.5f) / w * 2f - 1f, cx1 = (x1 + 0.5f) / w * 2f - 1f;
            float cy0 = (y0 + 0.5f) / h * 2f - 1f, cy1 = (y1 + 0.5f) / h * 2f - 1f;

            PetMetrics.AddSample(cx0, cx1, cy0, cy1);

            PetLog.Info($"[Pet] hop alpha khung {_frames}: {x1 - x0 + 1}x{y1 - y0 + 1} px "
                              + $"(x {x0}..{x1}, y {y0}..{y1}) -> clip "
                              + $"X[{PetMetrics.X0:0.###},{PetMetrics.X1:0.###}] "
                              + $"Y[{PetMetrics.Y0:0.###},{PetMetrics.Y1:0.###}] "
                              + $"| le trai={x0}px phai={w - 1 - x1}px tren={h - 1 - y1}px duoi={y0}px");

            // Bao cua so canh lai (cua so dich ra ngoai dung bang khoang trong nay).
            // Lam moi lan do duoc de cua so nhich dan theo hop lon nhat, khong giat
            // mot cuc va khong dung so do con thieu.
            LayoutHint?.Invoke();
        }
        catch (Exception e)
        {
            PetLog.Info("[Pet] do hop alpha that bai: " + e.Message);
        }
    }

    /// <summary>Phat khi da co so do hop alpha (cua so can canh lai vi tri).</summary>
    public event Action? LayoutHint;

    /// <summary>In bbox cua vertex trong toa do canvas de tinh vi tri model.</summary>
    unsafe void DumpVertexBox()
    {
        if (_model is null) return;
        var m = _model.Model;
        int n = m.GetDrawableCount();
        float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
        int used = 0;
        for (int i = 0; i < n; i++)
        {
            if (m.GetDrawableOpacity(i) <= 0.01f) continue;
            used++;
            var v = m.GetDrawableVertexPositions(i);
            int cnt = m.GetDrawableVertexCount(i);
            for (int k = 0; k < cnt; k++)
            {
                float px = v[k].X, py = v[k].Y;
                if (px < minX) minX = px;
                if (px > maxX) maxX = px;
                if (py < minY) minY = py;
                if (py > maxY) maxY = py;
            }
        }
        PetLog.Info($"[Pet] vertex box (drawable co opacity>0: {used}/{n}) = "
                          + $"X[{minX:0.#},{maxX:0.#}] Y[{minY:0.#},{maxY:0.#}]");
    }
}
