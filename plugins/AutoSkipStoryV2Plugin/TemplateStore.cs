using System;
using System.Collections.Generic;
using System.IO;

namespace AutoSkipStoryV2Plugin;

/// <summary>
/// Template ngoài (templates\*.png). Ưu tiên file ngoài nếu có, nếu không dùng bản nhúng.
/// Nút "Hiệu chỉnh" cắt template mới từ vùng top đã chụp và ghi đè các file này.
/// </summary>
internal sealed class TemplateStore
{
    private static readonly string[] Names = { "play", "pause", "list", "pencil", "speaker" };
    private const int T = 41;
    private const int Radius = 17;

    private readonly string _dir;
    private readonly (int Dx, int Dy)[] _mask;

    public string Directory => _dir;
    public bool HasExternal { get; private set; }
    public IReadOnlyList<string> NamesList => Names;

    public TemplateStore(string pluginDataPath)
    {
        _dir = Path.Combine(pluginDataPath, "templates");
        var list = new List<(int, int)>();
        for (var dy = -Radius; dy <= Radius; dy++)
            for (var dx = -Radius; dx <= Radius; dx++)
                if (dx * dx + dy * dy <= Radius * Radius)
                    list.Add((dx + 20, dy + 20));
        _mask = list.ToArray();
        Reload();
    }

    /// <summary>Nạp template ngoài vào StoryDetector. Trả số template tìm được.</summary>
    public int Reload()
    {
        var loaded = new byte[5][];
        var count = 0;
        for (var i = 0; i < Names.Length; i++)
        {
            var path = Path.Combine(_dir, Names[i] + ".png");
            var gray = PngIO.LoadGray(path, out var w, out var h);
            if (gray is null || w != T || h != T) continue;
            loaded[i] = gray;
            count++;
        }
        // Cho phép template ngoài MỘT PHẦN: file nào thiếu thì dùng bản nhúng.
        HasExternal = count > 0;
        StoryDetector.SetTemplates(count > 0 ? loaded : null);
        return count;
    }

    /// <summary>
    /// Cắt 5 template mới từ vùng top 520x110 BGRA. Với List/Pencil/Speaker thử cả
    /// hai vị trí (bản "Tự động" và bản "Đang phát") rồi chọn vị trí khớp hơn.
    /// </summary>
    public void CalibrateFromTop(byte[] topBgra)
    {
        if (topBgra is null || topBgra.Length < StoryDetector.TopW * StoryDetector.TopH * 4)
            throw new InvalidOperationException("Không có khung hình top hợp lệ.");

        System.IO.Directory.CreateDirectory(_dir);
        // Dò bằng template nhúng trước, tránh lấy toạ độ cố định của UI tiếng Trung.
        StoryDetector.SetTemplates(null);
        var centers = StoryDetector.LocateTemplates(topBgra);
        if (centers.Length != Names.Length)
            throw new InvalidOperationException("Không dò được vị trí icon trong khung hình.");

        // Play/Pause chỉ có một icon hiện tại: lưu bản khớp hơn, xoá bản còn lại
        // để file thiếu tự dùng template nhúng.
        var playScore = Ncc(topBgra, StoryDetector.TopW, StoryDetector.GetTemplate(0),
            centers[0].X, centers[0].Y);
        var pauseScore = Ncc(topBgra, StoryDetector.TopW, StoryDetector.GetTemplate(1),
            centers[1].X, centers[1].Y);
        var winner = playScore >= pauseScore ? 0 : 1;

        var written = 0;
        for (var i = 0; i < Names.Length; i++)
        {
            if (i <= 1 && i != winner)
            {
                var stale = Path.Combine(_dir, Names[i] + ".png");
                if (File.Exists(stale)) File.Delete(stale);
                continue;
            }

            var (cx, cy) = centers[i];
            var gray = new byte[T * T];
            for (var y = 0; y < T; y++)
                for (var x = 0; x < T; x++)
                {
                    var px = cx - 20 + x;
                    var py = cy - 20 + y;
                    if (px < 0 || px >= StoryDetector.TopW || py < 0 || py >= StoryDetector.TopH)
                    {
                        gray[y * T + x] = 0;
                        continue;
                    }
                    var p = (py * StoryDetector.TopW + px) * 4;
                    gray[y * T + x] =
                        (byte)((topBgra[p] * 29 + topBgra[p + 1] * 150 + topBgra[p + 2] * 77) >> 8);
                }
            PngIO.SaveGray(Path.Combine(_dir, Names[i] + ".png"), gray, T, T);
            written++;
        }
        Reload();
        // 3 icon phụ + 1 trong Play/Pause là đủ; file còn lại dùng bản nhúng.
        if (written < 4)
            throw new InvalidOperationException("Ghi template không đầy đủ.");
    }

    private double Ncc(byte[] bgra, int width, byte[] template, int cx, int cy)
    {
        var sumT = 0.0;
        foreach (var (dx, dy) in _mask) sumT += template[dy * T + dx];
        var meanT = sumT / _mask.Length;
        double sum = 0.0, sumSq = 0.0, cross = 0.0;
        foreach (var (dx, dy) in _mask)
        {
            var x = cx - 20 + dx;
            var y = cy - 20 + dy;
            if (x < 0 || x >= width || y < 0 || y * width + x >= bgra.Length / 4) return -2;
            var p = (y * width + x) * 4;
            var v = (bgra[p] * 29 + bgra[p + 1] * 150 + bgra[p + 2] * 77) >> 8;
            sum += v;
            sumSq += v * v;
            cross += v * (template[dy * T + dx] - meanT);
        }
        var n = _mask.Length;
        var mean = sum / n;
        var variance = sumSq - n * mean * mean;
        var normT = 0.0;
        foreach (var (dx, dy) in _mask)
        {
            var d = template[dy * T + dx] - meanT;
            normT += d * d;
        }
        if (variance <= 1e-6 || normT <= 1e-6) return -1;
        return cross / (Math.Sqrt(variance * normT));
    }
}
