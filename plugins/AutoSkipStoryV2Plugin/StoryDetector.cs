using System;
using System.Collections.Generic;

namespace AutoSkipStoryV2Plugin;

/// <summary>Kết quả nhận diện 2 tầng, kèm điểm từng icon để hiển thị gỡ lỗi.</summary>
internal readonly record struct StoryDetection(
    bool HasHpBar,
    bool InStory,
    double PrimaryScore,
    double WrapScore,
    double PlayScore,
    double PauseScore,
    double ListScore,
    double PencilScore,
    double SpeakerScore,
    bool PlayMatched,
    bool PauseMatched,
    int WrapMatches);

/// <summary>
/// Nhận diện cốt truyện bằng SO KHỚP ẢNH. Chỉ nhận 2 vùng đã chụp riêng:
///  • top  = thanh điều khiển góc trên trái, chuẩn hoá 520x110 (neo góc trái, scale theo chiều cao);
///  • hp   = đáy giữa, chuẩn hoá 720x120 (neo đáy + tâm theo chiều ngang).
/// Template có thể thay bằng file ngoài (thư mục templates/) mà không build lại DLL.
/// </summary>
internal static class StoryDetector
{
    public const int TopW = 520;
    public const int TopH = 110;
    public const int HpW = 720;
    public const int HpH = 120;
    private const int T = 41;

    private static readonly byte[][] _defaults =
    {
        Convert.FromHexString(IconTemplates.Play),
        Convert.FromHexString(IconTemplates.Pause),
        Convert.FromHexString(IconTemplates.List),
        Convert.FromHexString(IconTemplates.Pencil),
        Convert.FromHexString(IconTemplates.Speaker)
    };

    private static readonly (int Dx, int Dy)[] _mask = BuildMask();
    private static readonly double[] _means = new double[5];
    private static readonly double[] _norms = new double[5];
    private static readonly byte[][] _templates = new byte[5][];
    private static readonly int[] _bestX = new int[5];
    private static readonly int[] _bestY = new int[5];
    private static readonly object _gate = new();

    private static readonly byte[] _topGray = new byte[TopW * TopH];
    private static readonly byte[] _hpGreen = new byte[HpW * HpH];

    // Góc trái của cửa sổ 41x41 ở bản chuẩn 1920x1080.
    // "Đang phát" dài hơn "Tự động" nên 3 icon sau dịch phải ~20px.
    private static readonly (int X0, int Y0, int X1, int Y1)[] _windows =
    {
        (44, 22, 58, 34),    // Play
        (44, 22, 58, 34),    // Pause
        (232, 22, 270, 34),  // List
        (306, 22, 344, 34),  // Pencil
        (380, 22, 418, 34)   // Speaker
    };

    static StoryDetector() => SetTemplates(_defaults);

    /// <summary>Thay template bằng mảng 41x41 grayscale. Truyền null để về bản nhúng.</summary>
    public static void SetTemplates(byte[][]? templates)
    {
        lock (_gate)
        {
            for (var i = 0; i < 5; i++)
            {
                var t = templates is not null && i < templates.Length && templates[i] is { Length: T * T }
                    ? templates[i]
                    : _defaults[i];
                _templates[i] = t;
                var sum = 0.0;
                foreach (var (dx, dy) in _mask) sum += t[dy * T + dx];
                var mean = sum / _mask.Length;
                var sq = 0.0;
                foreach (var (dx, dy) in _mask)
                {
                    var v = t[dy * T + dx] - mean;
                    sq += v * v;
                }
                _means[i] = mean;
                _norms[i] = Math.Sqrt(sq);
            }
        }
    }

    public static byte[] GetTemplate(int index)
    {
        lock (_gate) return (byte[])_templates[index].Clone();
    }

    public static StoryDetection Evaluate(byte[] topBgra, byte[] hpBgra, double threshold)
    {
        if (topBgra is null || topBgra.Length < TopW * TopH * 4 ||
            hpBgra is null || hpBgra.Length < HpW * HpH * 4)
            return new StoryDetection(false, false, 0, 0, 0, 0, 0, 0, 0, false, false, 0);

        lock (_gate)
        {
            BuildTopGray(topBgra);
            BuildHpGreen(hpBgra);

            var play = Scan(0);
            var pause = Scan(1);
            var list = Scan(2);
            var pencil = Scan(3);
            var speaker = Scan(4);

            var primary = Math.Max(play.Value, pause.Value);
            var wrap = Math.Max(list.Value, Math.Max(pencil.Value, speaker.Value));
            var wrapMatches = (list.Value >= threshold ? 1 : 0) +
                              (pencil.Value >= threshold ? 1 : 0) +
                              (speaker.Value >= threshold ? 1 : 0);
            var hasHp = HasHpBar();
            // UI tiếng Việt làm icon "Tự động" mờ hơn template gốc (Play ~0.74).
            // 2/3 icon phụ khớp >= ngưỡng là đủ chắc chắn đang ở thanh điều khiển hội thoại.
            var inStory = !hasHp &&
                          ((primary >= threshold && wrap >= threshold) || wrapMatches >= 2);

            return new StoryDetection(hasHp, inStory, primary, wrap,
                play.Value, pause.Value, list.Value, pencil.Value, speaker.Value,
                play.Value >= threshold, pause.Value >= threshold, wrapMatches);
        }
    }

    private static (double Value, int X, int Y) Scan(int templateIndex)
    {
        var win = _windows[templateIndex];
        var best = -2.0;
        var bx = 0;
        var by = 0;
        for (var y = win.Y0; y <= win.Y1; y++)
        {
            for (var x = win.X0; x <= win.X1; x++)
            {
                var score = MatchAt(templateIndex, x, y);
                if (score > best) { best = score; bx = x; by = y; }
            }
        }
        _bestX[templateIndex] = bx;
        _bestY[templateIndex] = by;
        return (best, bx, by);
    }

    /// <summary>
    /// Dò vị trí tâm 41x41 của 5 template trong vùng top hiện tại.
    /// Dùng cho "Hiệu chỉnh": cắt đúng chỗ thay vì toạ độ cố định theo UI tiếng Trung.
    /// </summary>
    public static (int X, int Y)[] LocateTemplates(byte[] topBgra)
    {
        if (topBgra is null || topBgra.Length < TopW * TopH * 4)
            return Array.Empty<(int, int)>();
        lock (_gate)
        {
            BuildTopGray(topBgra);
            var result = new (int X, int Y)[5];
            for (var i = 0; i < 5; i++)
            {
                Scan(i);
                result[i] = (_bestX[i] + 20, _bestY[i] + 20);
            }
            return result;
        }
    }

    private static double MatchAt(int templateIndex, int x, int y)
    {
        var t = _templates[templateIndex];
        var tMean = _means[templateIndex];
        var tNorm = _norms[templateIndex];
        if (tNorm < 1e-6) return -1;

        var sum = 0.0;
        var sumSq = 0.0;
        var cross = 0.0;
        foreach (var (dx, dy) in _mask)
        {
            var v = _topGray[(y + dy) * TopW + x + dx];
            sum += v;
            sumSq += (double)v * v;
            cross += v * (t[dy * T + dx] - tMean);
        }
        var n = _mask.Length;
        var mean = sum / n;
        var variance = sumSq - n * mean * mean;
        if (variance <= 1e-6) return -1;
        return cross / (Math.Sqrt(variance) * tNorm);
    }

    private static void BuildTopGray(byte[] bgra)
    {
        for (var y = 0; y < TopH; y++)
        {
            var srcRow = y * TopW * 4;
            var dstRow = y * TopW;
            for (var x = 0; x < TopW; x++)
            {
                var i = srcRow + x * 4;
                _topGray[dstRow + x] =
                    (byte)((bgra[i] * 29 + bgra[i + 1] * 150 + bgra[i + 2] * 77) >> 8);
            }
        }
    }

    private static void BuildHpGreen(byte[] bgra)
    {
        for (var y = 0; y < HpH; y++)
        {
            var row = y * HpW;
            var srcRow = row * 4;
            for (var x = 0; x < HpW; x++)
            {
                var i = srcRow + x * 4;
                var b = bgra[i];
                var g = bgra[i + 1];
                var r = bgra[i + 2];
                _hpGreen[row + x] = (byte)(g > 140 && g - r > 55 && g - b > 55 ? 1 : 0);
            }
        }
    }

    private static bool HasHpBar()
    {
        var bestCount = 0;
        var bestRun = 0;
        var thickRows = 0;
        for (var y = 0; y < HpH; y++)
        {
            var row = y * HpW;
            var count = 0;
            var run = 0;
            var longest = 0;
            for (var x = 0; x < HpW; x++)
            {
                if (_hpGreen[row + x] != 0)
                {
                    count++;
                    run++;
                    if (run > longest) longest = run;
                }
                else run = 0;
            }
            if (count > bestCount) bestCount = count;
            if (longest > bestRun) bestRun = longest;
            if (count >= 60) thickRows++;
        }
        return bestCount >= 90 && bestRun >= 30 && thickRows >= 3;
    }

    private static (int Dx, int Dy)[] BuildMask()
    {
        var list = new List<(int, int)>();
        const double radius = 17.5;
        for (var dy = -18; dy <= 18; dy++)
            for (var dx = -18; dx <= 18; dx++)
                if (dx * dx + dy * dy <= radius * radius)
                    list.Add((dx + 20, dy + 20));
        return list.ToArray();
    }
}
