using System;
using System.Collections.Generic;

namespace AutoSkipStoryV2Plugin;

/// <summary>
/// Nhận diện trong 2 vùng nhỏ chỉ cần lúc sắp bấm:
///  • chấm vàng "bỏ qua" giữa đáy màn hình (200x80);
///  • dãy lựa chọn hội thoại (240x240) — lấy dòng DƯỚI CÙNG.
/// Không chụp/phân tích toàn màn.
/// </summary>
internal static class ClickZoneDetector
{
    private readonly record struct Box(int X0, int Y0, int X1, int Y1, int Count)
    {
        public int Width => X1 - X0 + 1;
        public int Height => Y1 - Y0 + 1;
    }

    private readonly record struct Hole(int Size, double CenterY, double CenterX);

    public static bool HasSkipDot(byte[] bgra, int width, int height)
    {
        if (bgra is null || width < 40 || height < 20 ||
            bgra.Length < width * height * 4) return false;

        var gold = new bool[width * height];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var i = (y * width + x) * 4;
                var b = bgra[i];
                var g = bgra[i + 1];
                var r = bgra[i + 2];
                gold[y * width + x] = r > 150 && g > 105 && b < 180 && r - b > 45 && g - b > 10;
            }

        var seen = new bool[gold.Length];
        var stack = new Stack<int>();
        var minSize = Math.Max(10, (int)(width * 0.03));
        for (var k = 0; k < gold.Length; k++)
        {
            if (!gold[k] || seen[k]) continue;
            stack.Clear();
            stack.Push(k);
            seen[k] = true;
            var count = 0;
            double sx = 0, sy = 0;
            while (stack.Count > 0)
            {
                var j = stack.Pop();
                var cy = j / width;
                var cx = j - cy * width;
                count++;
                sx += cx;
                sy += cy;
                Visit(cx - 1, cy);
                Visit(cx + 1, cy);
                Visit(cx, cy - 1);
                Visit(cx, cy + 1);
            }
            if (count < minSize) continue;
            var cxn = sx / count / width;
            var cyn = sy / count / height;
            if (cxn >= 0.35 && cxn <= 0.65 && cyn >= 0.25 && cyn <= 0.95) return true;
        }
        return false;

        void Visit(int nx, int ny)
        {
            if (nx < 0 || nx >= width || ny < 0 || ny >= height) return;
            var nk = ny * width + nx;
            if (!gold[nk] || seen[nk]) return;
            seen[nk] = true;
            stack.Push(nk);
        }
    }

    /// <summary>Trả tâm dòng lựa chọn DƯỚI CÙNG trong vùng cắt, hoặc null.</summary>
    public static (int X, int Y)? FindLowestOption(byte[] bgra, int width, int height) =>
        FindOption(bgra, width, height, false);

    /// <summary>Chọn dòng đầu (BetterGI) hoặc dòng cuối (hành vi cũ của plugin).</summary>
    public static (int X, int Y)? FindOption(byte[] bgra, int width, int height, bool first)
    {
        if (bgra is null || width < 40 || height < 40 ||
            bgra.Length < width * height * 4) return null;

        var light = new bool[width * height];
        for (var i = 0; i < light.Length; i++)
        {
            var p = i * 4;
            var b = bgra[p];
            var g = bgra[p + 1];
            var r = bgra[p + 2];
            var min = Math.Min(b, Math.Min(g, r));
            var max = Math.Max(b, Math.Max(g, r));
            light[i] = min > 150 && max - min < 40;
        }

        var opened = Opening(light, width, height, 2);
        var minW = Math.Max(10, (int)(width * 0.055));
        var maxW = Math.Max(minW + 6, (int)(width * 0.19));
        var minH = Math.Max(8, (int)(height * 0.045));
        var maxH = Math.Max(minH + 6, (int)(height * 0.17));

        Box? chosen = null;
        foreach (var b in Components(opened, width, height))
        {
            if (b.Width < minW || b.Width > maxW || b.Height < minH || b.Height > maxH)
                continue;

            var holes = CountHoles(light, width, height, b.X0, b.Y0, b.X1, b.Y1);
            var dots = new List<Hole>();
            foreach (var hole in holes)
                if (hole.Size >= 0.18 * b.Width && hole.Size <= 0.80 * b.Width)
                    dots.Add(hole);
            if (dots.Count < 3) continue;

            dots.Sort((a, c) => a.CenterX.CompareTo(c.CenterX));
            var ys = new List<double>();
            var xs = new List<double>();
            for (var i = 0; i < 3; i++) { ys.Add(dots[i].CenterY); xs.Add(dots[i].CenterX); }
            if (Max(ys) - Min(ys) > b.Height * 0.60) continue;
            if (Max(xs) - Min(xs) < b.Width * 0.30) continue;
            var sizes = new List<int> { dots[0].Size, dots[1].Size, dots[2].Size };
            if (Max(sizes) / Math.Max(1, Min(sizes)) > 3) continue;

            if (chosen is null ||
                (first ? b.Y0 < chosen.Value.Y0 : b.Y1 > chosen.Value.Y1))
                chosen = b;
        }
        if (chosen is null) return null;
        return ((chosen.Value.X0 + chosen.Value.X1) / 2, (chosen.Value.Y0 + chosen.Value.Y1) / 2);
    }

    private static bool[] Opening(bool[] src, int width, int height, int radius) =>
        Morphological(Morphological(src, width, height, radius, true), width, height, radius, false);

    private static bool[] Morphological(bool[] src, int width, int height, int radius, bool erode)
    {
        var current = (bool[])src.Clone();
        var next = new bool[src.Length];
        for (var pass = 0; pass < radius; pass++)
        {
            Array.Fill(next, false);
            for (var y = 0; y < height; y++)
                for (var x = 0; x < width; x++)
                {
                    var i = y * width + x;
                    next[i] = erode
                        ? current[i] && (y > 0 ? current[i - width] : false) &&
                          (y < height - 1 ? current[i + width] : false) &&
                          (x > 0 ? current[i - 1] : false) &&
                          (x < width - 1 ? current[i + 1] : false)
                        : current[i] || (y > 0 && current[i - width]) ||
                          (y < height - 1 && current[i + width]) ||
                          (x > 0 && current[i - 1]) ||
                          (x < width - 1 && current[i + 1]);
                }
            (current, next) = (next, current);
        }
        return current;
    }

    private static List<Box> Components(bool[] mask, int width, int height)
    {
        var visited = new bool[mask.Length];
        var result = new List<Box>();
        var stack = new Stack<int>();
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var seed = y * width + x;
                if (!mask[seed] || visited[seed]) continue;
                stack.Clear();
                stack.Push(seed);
                visited[seed] = true;
                var x0 = x; var x1 = x; var y0 = y; var y1 = y; var count = 0;
                while (stack.Count > 0)
                {
                    var i = stack.Pop();
                    var cy = i / width;
                    var cx = i - cy * width;
                    count++;
                    if (cx < x0) x0 = cx;
                    if (cx > x1) x1 = cx;
                    if (cy < y0) y0 = cy;
                    if (cy > y1) y1 = cy;
                    Push(i - width, cy > 0);
                    Push(i + width, cy < height - 1);
                    Push(i - 1, cx > 0);
                    Push(i + 1, cx < width - 1);
                }
                result.Add(new Box(x0, y0, x1, y1, count));
            }
        return result;

        void Push(int i, bool ok)
        {
            if (!ok || !mask[i] || visited[i]) return;
            visited[i] = true;
            stack.Push(i);
        }
    }

    private static List<Hole> CountHoles(bool[] light, int width, int height,
        int x0, int y0, int x1, int y1)
    {
        const int pad = 3;
        var bw = x1 - x0 + 1 + 2 * pad;
        var bh = y1 - y0 + 1 + 2 * pad;
        if (bw <= 0 || bh <= 0 || bw * bh > 200_000) return new List<Hole>();

        var isLight = new bool[bw * bh];
        for (var ly = 0; ly < bh; ly++)
            for (var lx = 0; lx < bw; lx++)
            {
                var ax = x0 - pad + lx;
                var ay = y0 - pad + ly;
                if (ax >= 0 && ax < width && ay >= 0 && ay < height)
                    isLight[ly * bw + lx] = light[ay * width + ax];
            }

        var background = new bool[bw * bh];
        for (var i = 0; i < background.Length; i++) background[i] = !isLight[i];
        var outside = new bool[bw * bh];
        var stack = new Stack<int>();
        void Seed(int i)
        {
            if (!background[i] || outside[i]) return;
            outside[i] = true;
            stack.Push(i);
        }
        for (var x = 0; x < bw; x++) { Seed(x); Seed((bh - 1) * bw + x); }
        for (var y = 0; y < bh; y++) { Seed(y * bw); Seed(y * bw + bw - 1); }
        while (stack.Count > 0)
        {
            var i = stack.Pop();
            var cy = i / bw;
            var cx = i - cy * bw;
            SeedAround(cx - 1, cy);
            SeedAround(cx + 1, cy);
            SeedAround(cx, cy - 1);
            SeedAround(cx, cy + 1);
        }
        void SeedAround(int nx, int ny)
        {
            if (nx < 0 || nx >= bw || ny < 0 || ny >= bh) return;
            Seed(ny * bw + nx);
        }

        var holes = new List<Hole>();
        var seen = new bool[bw * bh];
        for (var k = 0; k < background.Length; k++)
        {
            if (!background[k] || outside[k] || seen[k]) continue;
            stack.Clear();
            stack.Push(k);
            seen[k] = true;
            var size = 0;
            double sy = 0, sx = 0;
            while (stack.Count > 0)
            {
                var j = stack.Pop();
                var cy = j / bw;
                var cx = j - cy * bw;
                size++;
                sx += cx;
                sy += cy;
                Visit(cx - 1, cy);
                Visit(cx + 1, cy);
                Visit(cx, cy - 1);
                Visit(cx, cy + 1);
            }
            if (size > 0)
                holes.Add(new Hole(size, sy / size + y0 - pad, sx / size + x0 - pad));
        }
        return holes;

        void Visit(int nx, int ny)
        {
            if (nx < 0 || nx >= bw || ny < 0 || ny >= bh) return;
            var nk = ny * bw + nx;
            if (!background[nk] || outside[nk] || seen[nk]) return;
            seen[nk] = true;
            stack.Push(nk);
        }
    }

    /// <summary>
    /// Tìm dòng lựa chọn theo DẢI CHỮ SÁNG (UI tiếng Việt/Anh: chữ trắng trên nền tối).
    /// Trả tâm dòng đầu hoặc dòng cuối trong vùng cắt 240x240.
    /// </summary>
    public static (int X, int Y)? FindOptionRow(byte[] bgra, int width, int height, bool first)
    {
        if (bgra is null || width < 40 || height < 40 ||
            bgra.Length < width * height * 4) return null;

        var light = new bool[width * height];
        var rows = new int[height];
        var sumX = new double[height];
        var rightX = new int[height];
        Array.Fill(rightX, -1);
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var i = (y * width + x) * 4;
                var lum = (bgra[i] * 29 + bgra[i + 1] * 150 + bgra[i + 2] * 77) >> 8;
                if (lum <= 165) continue;
                light[y * width + x] = true;
                rows[y]++;
                sumX[y] += x;
                rightX[y] = x;
            }

        var minCount = Math.Max(5, width * 3 / 100);
        var bands = new List<(int Y0, int Y1, int Count, double SumX, int MaxX)>();
        var start = -1;
        var gap = 0;
        var count = 0;
        double sum = 0;
        var maxX = -1;
        for (var y = 0; y < height; y++)
        {
            if (rows[y] >= minCount)
            {
                if (start < 0) { start = y; count = 0; sum = 0; maxX = -1; }
                gap = 0;
                count += rows[y];
                sum += sumX[y];
                if (rightX[y] > maxX) maxX = rightX[y];
            }
            else if (start >= 0 && ++gap > 2)
            {
                bands.Add((start, y - gap, count, sum, maxX));
                start = -1;
            }
        }
        if (start >= 0) bands.Add((start, height - 1, count, sum, maxX));

        // 2.3.9: chỉ nhận dòng có ĐÚNG icon bong bóng thoại ở đầu pill.
        // Mép phải chỉ là proxy: nó bắt cả nền/cảnh sáng (314.66, 435.79) và
        // icon lẻ trên đầu nhân vật (232.16, 317.32, 364.34, 371.8, 382.73).
        // Đo trên clip 13/12: bong bóng thật luôn 13x24 ở x=66/240 (25–30%),
        // phía sau là 7–38 cụm chữ nhỏ, kéo dài 81–160 px; cảnh không có.
        var options = new List<(int Y0, int Y1, int Count, double SumX, int MaxX, bool Bubble)>();
        foreach (var b in bands)
        {
            var h = b.Y1 - b.Y0 + 1;
            if (h < 8 || h > height * 0.40) continue;
            if (b.Count < Math.Max(30, width * 2)) continue;
            // Chữ thật thì THƯA nét: mật độ điểm sáng trong dải phải thấp.
            // Tóc vàng, nền trời, mảng sáng đặc cho mật độ gần 1 → loại, tránh
            // bấm bừa vào cảnh khi không hề có danh sách lựa chọn.
            var density = (double)b.Count / (width * h);
            if (density > 0.42) continue;
            if (!HasBubbleIcon(light, width, b.Y0, b.Y1, b.MaxX)) continue;
            options.Add((b.Y0, b.Y1, b.Count, b.SumX, b.MaxX, true));
        }
        if (options.Count == 0) return null;

        var chosen = options[0];
        foreach (var o in options)
        {
            var better = first ? o.Y0 < chosen.Y0 : o.Y1 > chosen.Y1;
            if (better) chosen = o;
        }
        var cx = (int)(chosen.SumX / chosen.Count);
        var cy = (chosen.Y0 + chosen.Y1) / 2;
        return (Math.Clamp(cx, 4, width - 4), cy);
    }

    /// <summary>
    /// Icon bong bóng thoại ở đầu mỗi pill đáp án: khối sáng đặc 13x24 px ở
    /// x=25–30% vùng cắt 240x240, phía sau là một dòng chữ thật (nhiều cụm nhỏ
    /// kéo dài sang phải). Đo trên clip 13/12: bong bóng thật luôn ở x=66,
    /// 13x24, fill 0,67–0,78, 7–38 cụm chữ, kéo dài 81–160 px; icon lẻ trên
    /// cảnh (mũ, ngực, tai, ghế) lệch x hoặc không có chữ phía sau.
    /// </summary>
    private static bool HasBubbleIcon(bool[] light, int width, int y0, int y1, int bandMaxX)
    {
        var h = y1 - y0 + 1;
        if (h < 21 || h > 120 || y0 < 0) return false;
        var mask = new bool[width * h];
        Array.Copy(light, y0 * width, mask, 0, mask.Length);
        var boxes = Components(mask, width, h);
        var minX = width * 24 / 100;
        var maxX = width * 30 / 100;
        foreach (var box in boxes)
        {
            var w = box.Width;
            var bh = box.Height;
            if (w < 11 || w > 15 || bh < 20 || bh > 27) continue;
            var fill = (double)box.Count / (w * bh);
            if (fill < 0.55 || fill > 0.82) continue;
            if (box.X0 < minX || box.X0 > maxX) continue;
            if (bandMaxX - (box.X0 + w) < width * 12 / 100) continue;
            var glyphs = 0;
            foreach (var c in boxes)
            {
                if (c.X0 <= box.X0 + w) continue;
                if (c.Width < 3 || c.Width > 22) continue;
                if (c.Height < 6 || c.Height > 27) continue;
                glyphs++;
            }
            if (glyphs < 4) continue;
            // Nền pill tối: vòng 2 px quanh bong bóng (trừ phía chữ) phải tối.
            var ringLight = 0;
            var ringTotal = 0;
            for (var yy = Math.Max(0, box.Y0 - 2); yy <= Math.Min(h - 1, box.Y1 + 2); yy++)
                for (var xx = Math.Max(0, box.X0 - 2); xx <= Math.Min(width - 1, box.X1 + 2); xx++)
                {
                    if (xx >= box.X0 && xx <= box.X1 &&
                        yy >= box.Y0 && yy <= box.Y1) continue;
                    if (xx >= box.X0 + w) continue;
                    ringTotal++;
                    if (mask[yy * width + xx]) ringLight++;
                }
            if (ringTotal > 0 && ringLight * 2 >= ringTotal) continue;
            return true;
        }
        return false;
    }

    /// <summary>Frame gần như đồng màu → đang loading hoặc chuyển cảnh.</summary>
    public static bool IsUniformFrame(byte[] bgra, int width, int height)
    {
        if (bgra is null || width <= 0 || height <= 0 ||
            bgra.Length < width * height * 4) return true;
        var lo = 255;
        var hi = 0;
        for (var i = 0; i < bgra.Length; i += 16) // lấy mẫu 4 điểm một
        {
            var v = (bgra[i] * 29 + bgra[i + 1] * 150 + bgra[i + 2] * 77) >> 8;
            if (v < lo) lo = v;
            if (v > hi) hi = v;
        }
        return hi - lo < 18;
    }

    /// <summary>Icon đồ rơi: cụm sáng vàng/trắng trong vùng nhỏ đáy giữa.</summary>
    public static bool HasLootLikeIcon(byte[] bgra, int width, int height)
    {
        if (bgra is null || width < 40 || height < 20 ||
            bgra.Length < width * height * 4) return false;
        var count = 0;
        for (var i = 0; i < bgra.Length; i += 4)
        {
            var b = bgra[i];
            var g = bgra[i + 1];
            var r = bgra[i + 2];
            if (r > 185 && g > 165 && b < 205 && Math.Abs(r - g) < 70 && g - b > 15)
                count++;
        }
        return count >= Math.Max(30, width * height / 120);
    }

    private static double Max(List<int> v) { var m = v[0]; foreach (var x in v) if (x > m) m = x; return m; }
    private static double Min(List<int> v) { var m = v[0]; foreach (var x in v) if (x < m) m = x; return m; }
    private static double Max(List<double> v) { var m = v[0]; foreach (var x in v) if (x > m) m = x; return m; }
    private static double Min(List<double> v) { var m = v[0]; foreach (var x in v) if (x < m) m = x; return m; }
}
