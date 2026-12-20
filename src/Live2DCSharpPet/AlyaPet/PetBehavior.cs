using System;
using System.Collections.Generic;
using Live2DCSharpSDK.App;
using Live2DCSharpSDK.Framework.Model;

namespace AlyaPet;

/// <summary>
/// Ghi tham so cua model moi khung hinh: chuot + phim (+ dat vi tri model).
/// Chay trong <c>LAppModel.ValueUpdate</c>.
///
/// <para><b>Vi sao phai do tham so theo ten:</b> moi model Live2D dat ten tham so
/// khac nhau. Ban Alya (VTube Studio) co <c>Param_M_X</c>/<c>Param_M_Y</c> rieng,
/// con model chuan Cubism (vi du 星野) chi co <c>ParamAngleX/Y</c>,
/// <c>ParamEyeBallX/Y</c>. Neu chi ghi mot bo ten co dinh thi model khong co ten do
/// se khong phan ung gi ca (day chinh la loi "nhan vat khong doi theo chuot").</para>
///
/// <para>Lop nay do danh sach tham so co that trong model luc khoi tao va chon
/// tham so thay the phu hop, dong thoi doc dung mien gia tri (min..max) cua tung
/// tham so de chuan hoa -1..1.</para>
/// </summary>
public sealed class PetBehavior
{
    /// <summary>Mot tham so da gan vao model, kem mien gia tri de chuan hoa.</summary>
    sealed class Slot
    {
        public string Id = "";
        public int Index = -1;
        public float Min, Max;
        public float Cur;          // gia tri hien tai (da lam muot)
        public bool Has => Index >= 0;

        /// <summary>Chuan hoa dau vao -1..1 thanh gia tri trong mien cua tham so.</summary>
        public float Map(float unit) =>
            unit >= 0 ? unit * Max : -unit * Min;
    }

    readonly Dictionary<string, Slot> _slots = new(StringComparer.Ordinal);
    readonly List<Slot> _bound = [];
    bool _boundDone;

    int _placeLog;

    // Cac "vai tro" va danh sach ten ung vien, uu tien tu trai sang phai.
    static readonly (string Role, string[] Ids)[] Roles =
    [
        ("headX",  ["Param_M_X", "ParamAngleX"]),      // quay dau ngang
        ("headY",  ["Param_M_Y", "ParamAngleY"]),      // quay dau doc
        ("headZ",  ["ParamAngleZ"]),                   // nghieng dau
        ("eyeX",   ["ParamEyeBallX"]),
        ("eyeY",   ["ParamEyeBallY"]),
        ("bodyX",  ["ParamBodyAngleX"]),
        ("bodyZ",  ["ParamBodyAngleZ"]),
        ("breath", ["ParamBreath"]),
        // "Overall Movement" cua model Alya: day moi ca nhan vat theo chuot.
        // CAN THIET vi Param_M_X/Param_M_Y cua model nay la slider VTube Studio
        // nhung khong noi vao rig nao -> do tac dung = 0 px (da do).
        // ParamAllX: +-30 -> +-28,5 px | ParamAllRotate: +-30 -> +-62,3 px.
        ("allX",   ["ParamAllX"]),
        ("allY",   ["ParamAllY"]),
        ("allRot", ["ParamAllRotate"]),
        // Phan ung ban phim (chi model Alya co cac tham so nay)
        ("keyW",   ["Param_W"]),
        ("keyW2",  ["ParamW"]),
        ("keyA",   ["Param_A"]),
        ("keyD",   ["Param_D"]),
        ("keyS",   ["Param_S"]),
        ("keyAD",  ["ParamS"]),
        ("keyTab", ["Param_tab"]),
    ];

    double _clock;

    // Bbox vertex (toa do goc). Tinh 1 lan roi dung lai: tham so/hanh dong chi lam
    // model nhun nho, khong doi khoi dong hinh.
    bool _bboxReady;
    float _minX = -0.5f, _maxX = 0.5f, _minY = -0.5f, _maxY = 0.5f;

    public void Apply(LAppModel m, float dt, int winW, int winH)
    {
        var model = m.Model;

        if (!_boundDone) Bind(model);

        // Dong ho phai tang TRUOC khi dat vi tri: Place dung no de tinh do dung dua.
        _clock += dt;

        Place(m, winW, winH);

        float k = 1f - MathF.Exp(-PetSettings.Response * Math.Max(dt, 0.001f));

        // Lam muot theo thoi gian thuc roi CONG vao model.
        //
        // Dung AddParameterValue chu KHONG phai SetParameterValue: SDK Cubism co san
        // bo "breath" (CubismBreathUpdater) cong mot dao dong nho vao ParamAngleX/Y/Z
        // va ParamBodyAngleX - do chinh la chuyen dong dung dua tu nhien cua nhan vat.
        // Neu ta Set thi se ghi de mat dao dong do, nhan vat dung im.
        void Drive(string role, float unit)
        {
            if (!_slots.TryGetValue(role, out var s) || !s.Has) return;
            float target = s.Map(Math.Clamp(unit, -1f, 1f));
            s.Cur += (target - s.Cur) * k;
            model.AddParameterValue(s.Index, s.Cur);
        }

        float mx = PetInput.MouseX * (PetSettings.InvertMouseX ? -1 : 1);
        float my = PetInput.MouseY * (PetSettings.InvertMouseY ? -1 : 1);
        if (!PetSettings.MouseFollowEnabled) { mx = 0; my = 0; }

        // --- Dau nhin theo chuot ---
        Drive("headX", mx);
        Drive("headY", my);
        Drive("headZ", mx * 0.30f);        // nghieng dau theo chieu ngang
        Drive("eyeX", mx);
        Drive("eyeY", my);
        Drive("bodyX", mx * 0.60f);        // ca than xoay cung chieu

        // Model Alya: day ca nhan vat theo chuot (headX cua no gan vao Param_M_X
        // khong co tac dung). Bien do nho de khong bi cat khi dang can sat le.
        Drive("allX", mx * 0.28f);         // +-30 -> ~8 px ngang
        Drive("allY", my * 0.12f);         // +-30 -> ~28 px doc, de nho cho khoi "bay"
        Drive("allRot", mx * 0.10f);

        // --- Ban phim (chi co o model co tham so tuong ung) ---
        Drive("keyW", PetInput.W ? 1 : 0);
        Drive("keyW2", PetInput.W ? 1 : 0);
        Drive("keyA", PetInput.A ? 1 : 0);
        Drive("keyD", PetInput.D ? 1 : 0);
        Drive("keyS", PetInput.S ? 1 : 0);
        Drive("keyAD", PetInput.A ? 1 : (PetInput.D ? -1 : 0));
        Drive("keyTab", PetInput.Tab ? 1 : 0);

        // --- Tho (breath) ---
        // Khi bat "dung dua": KHONG ghi ParamBreath de bo breath cua SDK tu chay
        // (giong het ban Electron: breath = (sin(t*1.6)+1)/2).
        // Khi tat: ghim ve giua mien de nhan vat dung yen.
        if (!PetSettings.SwayEnabled && _slots.TryGetValue("breath", out var br) && br.Has)
        {
            model.SetParameterValue(br.Index, br.Min + (br.Max - br.Min) * 0.5f);
        }

        // Tham so ep (chi dung khi kiem thu)
        if (PetDebug.ForcedParams.Count > 0)
        {
            foreach (var kv in PetDebug.ForcedParams)
                model.SetParameterValue(kv.Key, kv.Value);
        }
    }

    /// <summary>In gia tri hien tai cua cac tham so quan trong (chan doan).</summary>
    public string DebugValues(CubismModel model)
    {
        // In ca gia tri DOC LAI tu model (khong phai gia tri ta nghi da ghi):
        // neu doc lai khac Cur thi co thu gi do ghi de sau chung ta.
        string F(Slot s) => s.Has ? $"{s.Id}={s.Cur:0.##}/{model.GetParameterValue(s.Index):0.##}" : "-";
        var parts = new System.Collections.Generic.List<string>();
        foreach (var role in new[] { "headX", "headY", "bodyZ", "breath" })
            if (_slots.TryGetValue(role, out var s)) parts.Add(F(s));
        return string.Join(" ", parts);
    }

    /// <summary>Do cac tham so co that trong model va chon ten thay the phu hop.</summary>
    void Bind(CubismModel model)
    {
        int count = model.GetParameterCount();
        if (count <= 0) return;

        var indexById = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < count; i++)
        {
            var id = model.GetParameterId(i);
            if (!string.IsNullOrEmpty(id)) indexById[id] = i;
        }

        foreach (var (role, ids) in Roles)
        {
            foreach (var id in ids)
            {
                if (!indexById.TryGetValue(id, out int idx)) continue;

                float min = model.GetParameterMinimumValue(idx);
                float max = model.GetParameterMaximumValue(idx);
                // Mien di hop le: phai co ca hai phia de chuan hoa -1..1.
                if (min >= 0f || max <= 0f)
                {
                    if (min > max) (min, max) = (max, min);
                    if (min == max) continue;
                }

                var slot = new Slot { Id = id, Index = idx, Min = min, Max = max, Cur = model.GetParameterValue(idx) };
                _slots[role] = slot;
                _bound.Add(slot);
                PetLog.Info($"[Param] {role} -> {id} (index {idx}, mien {min:0.##}..{max:0.##})");
                break;
            }
        }

        PetLog.Info($"[Param] gan duoc {_bound.Count}/{Roles.Length} vai tro");
        _boundDone = true;
    }

    /// <summary>
    /// Dat model vua khung hinh.
    ///
    /// <para>Luu y: <c>LAppLive2DManager.OnUpdate</c> tu dat lai <c>SetWidth(2)</c> moi khung
    /// va <c>Place</c> chay sau do (trong <c>LAppModel.Update</c>), nen ma tran cua ta
    /// la ma tran cuoi cung.</para>
    ///
    /// <para>Core Cubism 6 bao <c>canvas = 1 x ~1.25</c> va vertex da o toa do chuan hoa
    /// (thuong la -0.5..0.5), nen khong the dua vao <c>SetWidth/CenterX/Bottom</c>
    /// (chung tinh theo kich thuoc canvas) ma phai tinh tu bbox thuc te cua vertex.</para>
    /// </summary>
    void Place(LAppModel m, int winW, int winH)
    {
        if (winW <= 0 || winH <= 0) return;

        var model = m.Model;

        // --- 1. Projection cua SDK: phai giong het de tinh dung ---
        bool landscape = model.GetCanvasWidth() > 1.0f;
        float sx, sy;
        if (landscape && winW < winH)
        {
            sx = 1f;
            sy = (float)winW / winH;
        }
        else
        {
            sx = (float)winH / winW;
            sy = 1f;
        }

        // --- 2. Bbox vertex (toa do goc) ---
        if (!_bboxReady && TryGetVertexBox(model, out _minX, out _maxX, out _minY, out _maxY))
            _bboxReady = true;

        float bw = _maxX - _minX;
        float bh = _maxY - _minY;
        if (bw <= 0.0001f || bh <= 0.0001f)
        {
            bw = 1f; bh = 1f;
            _minX = -0.5f; _maxX = 0.5f; _minY = -0.5f; _maxY = 0.5f;
        }

        // --- 3. Chon scale de model vua khung hinh ---
        // Model duoc ve vao clip space [-1, 1]. Dung 1.70 (~85%) de chua du cho
        // khi than xoay theo chuot / dung dua - neu sat qua thi chan va toc bi cat.
        const float Fill = 1.70f;
        float s = MathF.Min(Fill / (sx * bw), Fill / (sy * bh)) * PetSettings.Zoom;

        // --- 4. Canh giua ca hai chieu ---
        // Chi canh giua o day. Viec "sat le" khi PositionX/Y = 0% hoac 100% do
        // PetWindow.ApplyLayout lam bang cach dich ca cua so theo so do pixel thuc
        // (xem PetMetrics) - khong dich trong ma tran, vi ma tran con bi nhan voi
        // projection cua SDK nen khong doi 1:1 ra pixel.
        float tx = -s * (_minX + _maxX) * 0.5f;
        float ty = -s * (_minY + _maxY) * 0.5f + PetSettings.BottomMargin;

        // Scale()/TranslateX() chi ghi vai o cua ma tran, KHONG xoa cac o con lai,
        // nen phai dua ma tran ve identity truoc. Neu khong, phan xoay cua khung
        // truoc con sot lai va bi nhan don moi khung -> model xoay va phong to dan.
        m.ModelMatrix.LoadIdentity();
        m.ModelMatrix.Scale(s, s);

        if (++_placeLog >= 120)
        {
            _placeLog = 0;
            PetLog.Info($"[Place] win={winW}x{winH} s={s:0.###} vertex X[{_minX:0.###},{_maxX:0.###}] "
                              + $"Y[{_minY:0.###},{_maxY:0.###}] tx={tx:0.###} ty={ty:0.###}");
        }

        // Khong xoay ma tran: chuyen dong "dung dua" de cho bo breath cua SDK lo
        // (no cong vao ParamAngleX/Y/Z va ParamBodyAngleX). Xoay ca ma tran se
        // thanh nghieng ca nguoi - khac han kieu tho tu nhien cua ban Electron.

        m.ModelMatrix.TranslateX(tx);
        m.ModelMatrix.TranslateY(ty);
    }

    /// <summary>Tinh bbox cua cac vertex dang hien (opacity &gt; 0).</summary>
    static unsafe bool TryGetVertexBox(CubismModel model, out float minX, out float maxX, out float minY, out float maxY)
    {
        minX = maxX = minY = maxY = 0f;
        int count = model.GetDrawableCount();
        if (count <= 0) return false;

        float lo = float.MaxValue, hi = float.MinValue;
        float loY = float.MaxValue, hiY = float.MinValue;
        bool any = false;

        for (int i = 0; i < count; i++)
        {
            if (model.GetDrawableOpacity(i) <= 0.01f) continue;
            var v = model.GetDrawableVertexPositions(i);
            if (v is null) continue;
            int n = model.GetDrawableVertexCount(i);
            for (int k = 0; k < n; k++)
            {
                float px = v[k].X, py = v[k].Y;
                if (px < lo) lo = px;
                if (px > hi) hi = px;
                if (py < loY) loY = py;
                if (py > hiY) hiY = py;
                any = true;
            }
        }

        if (!any) return false;
        minX = lo; maxX = hi; minY = loY; maxY = hiY;
        return true;
    }
}
