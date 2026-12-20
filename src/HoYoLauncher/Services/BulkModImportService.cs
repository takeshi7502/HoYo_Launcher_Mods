using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace HoYoLauncherModsWinUI.Services;

/// <summary>Một mod đã được quét trong lần "Thêm hàng loạt".</summary>
public sealed class BulkModScanItem
{
    /// <summary>
    /// Tên mod = tên file nén (bỏ phần mở rộng) khi thêm từ .zip/.7z/…;
    /// với thư mục nguồn thì vẫn là tên thư mục gốc. Tên này cũng là tên thư mục
    /// đích khi copy, không chỉ là nhãn hiển thị.
    /// </summary>
    public required string ModName { get; init; }
    /// <summary>Thư mục chứa mod đã giải nén (nguồn để copy).</summary>
    public required string SourceRoot { get; init; }
    /// <summary>Tên file .ini dùng để nhận diện nhân vật (không kèm .ini).</summary>
    public string? IniName { get; init; }
    /// <summary>Chuỗi thô đọc được từ tên file ini / tên thư mục.</summary>
    public string? DetectedName { get; init; }
    /// <summary>Nhân vật khớp được (null = không khớp nhân vật nào).</summary>
    public string? MatchedEntity { get; init; }
    public double Score { get; init; }
    /// <summary>Thư mục tạm của file nén — phải xoá sau khi copy xong.</summary>
    public string? TempContainer { get; init; }
    public string? Error { get; init; }
    public bool IsMatched => MatchedEntity is not null;
}

/// <summary>
/// Dò tên nhân vật từ các file .ini bên trong mod.
///
/// Quy ước của cộng đồng 3DMigoto: file ini gốc của mod thường được đặt tên theo
/// nhân vật (<c>Arlecchino.ini</c>, <c>RaidenShogun.ini</c>…) vì nó là thứ duy nhất
/// buộc phải có để mod chạy. Vì vậy chỉ cần đọc TÊN các file .ini (không đọc nội
/// dung — nội dung toàn hash/texture, không đáng tin) là đủ biết mod thuộc về ai.
/// Tên thư mục giải nén VÀ tên file nén được dùng làm nguồn thứ hai / thứ ba
/// khi mod không có ini đặt theo tên nhân vật.
///
/// Về ĐẶT TÊN: với mod lấy từ file nén, tên mod là TÊN FILE NÉN (bỏ đuôi), không
/// phải tên thư mục giải nén. Rất nhiều file nén khác nhau cùng chứa thư mục
/// "Mods" / "DISABLED" / "3DMigoto" nên dùng tên thư mục sẽ trùng tên thư mục đích
/// và cả lô bị báo "Mod đã tồn tại".
///
/// So khớp KHÔNG đòi hỏi trùng 100%: bỏ dấu, bỏ khoảng trắng/gạch nối/gạch dưới,
/// không phân biệt hoa thường, chấp nhận tên nhân vật nằm lẫn trong tên file
/// ("arlecchino_01", "Arlecchino - Crimson Witch") và chấp nhận lệch 1–2 ký tự.
/// </summary>
public static class BulkModScanner
{
    /// <summary>
    /// Điểm tối thiểu để coi là khớp. Dưới ngưỡng → để người dùng chọn tay.
    /// 0.80 đủ rộng cho lỗi gõ 1–2 ký tự trên tên dài ("neuvilete" → Neuvillette,
    /// 0.818) mà vẫn loại sạch các chuỗi rác trong mod ("mod", "textures", "README",
    /// "weapon_sword" đều dưới 0.36).
    /// </summary>
    public const double MatchThreshold = 0.80;

    /// <summary>
    /// Chuẩn hoá để so sánh: "Yae Miko" / "yae-miko" / "YaeMiko" / "Yae_Miko" → "yaemiko".
    /// Giữ nguyên chữ Hán/Nhật/Hàn (char.IsLetterOrDigit vẫn đúng với chúng).
    /// </summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            // 'đ' tiếng Việt không tách được bằng FormD.
            if (ch is 'đ' or 'Đ') { sb.Append('d'); continue; }
            if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString();
    }

    /// <summary>Điểm khớp 0..1 giữa tên nhân vật và một chuỗi đọc được từ mod.</summary>
    public static double Score(string entityName, string candidate)
    {
        var e = Normalize(entityName);
        var c = Normalize(candidate);
        if (e.Length == 0 || c.Length == 0) return 0;
        if (c == e) return 1.00;
        if (c.StartsWith(e, StringComparison.Ordinal)) return 0.93;
        if (c.EndsWith(e, StringComparison.Ordinal)) return 0.91;
        if (c.Contains(e, StringComparison.Ordinal)) return 0.88;
        if (c.Length >= 4 && e.Contains(c, StringComparison.Ordinal)) return 0.86;
        // Lệch chính tả nhẹ (thiếu/thừa 1–2 ký tự, gõ sai một chữ): dùng thẳng độ
        // giống nhau của chuỗi để tên càng dài càng dễ được tha lỗi.
        var longest = Math.Max(e.Length, c.Length);
        return 1.0 - (double)Levenshtein(e, c) / longest;
    }

    /// <summary>Tên nhân vật khớp nhất với <paramref name="candidate"/>, null nếu dưới ngưỡng.</summary>
    public static string? BestMatch(string candidate, IReadOnlyCollection<string> entityNames, out double bestScore)
    {
        bestScore = 0;
        string? best = null;
        foreach (var entity in entityNames)
        {
            var score = Score(entity, candidate);
            if (score <= bestScore) continue;
            bestScore = score;
            best = entity;
        }
        return bestScore >= MatchThreshold ? best : null;
    }

    private static int Levenshtein(string a, string b)
    {
        if (a.Length == 0) return b.Length;
        if (b.Length == 0) return a.Length;
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) prev[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
            }
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }
}

/// <summary>
/// Quét một loạt file nén / thư mục mod rồi đoán nhân vật cho từng mod.
/// Việc copy mod vào đúng thư mục nhân vật do ViewModel làm (cần database + thumbnail).
/// </summary>
public sealed class BulkModImportService
{
    private readonly ArchiveExtractService _archives = new();

    /// <summary>
    /// Giải nén (nếu là file nén) rồi liệt kê các mod tìm thấy và nhân vật tương ứng.
    /// Các thư mục tạm được giữ lại trong <see cref="BulkModScanItem.TempContainer"/>;
    /// gọi <see cref="Cleanup"/> sau khi đã copy xong.
    /// </summary>
    public List<BulkModScanItem> Scan(
        IReadOnlyList<string> archives,
        IReadOnlyList<string> folders,
        IReadOnlyCollection<string> entityNames)
    {
        var results = new List<BulkModScanItem>();

        foreach (var archive in archives)
        {
            // TÊN MOD = tên file nén (đã xử lý .tar.gz / ký tự lạ), không phải tên
            // thư mục giải nén. Dùng chung cho cả nhánh lỗi để báo lỗi dễ nhận ra.
            var archiveName = ArchiveExtractService.ArchiveBaseName(archive);
            string? container = null;
            try
            {
                var extract = _archives.Extract(archive);
                container = extract.TempContainer;
                var roots = ResolveModRoots(extract.ContentRoot);
                if (roots.Count == 0)
                {
                    results.Add(new BulkModScanItem
                    {
                        ModName = archiveName,
                        SourceRoot = extract.ContentRoot,
                        TempContainer = container,
                        Error = Loc.T("Không tìm thấy file .ini nào trong file nén.")
                    });
                    continue;
                }

                // Một file nén có thể chứa NHIỀU mod (nhiều .ini mẹ). Tất cả đều
                // mang tên file nén → thêm hậu tố (2), (3)… để không tự trùng nhau.
                var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var root in roots)
                {
                    var name = archiveName;
                    var suffix = 2;
                    while (!used.Add(name)) name = $"{archiveName} ({suffix++})";
                    results.Add(Describe(root, entityNames, container, name));
                }
            }
            catch (Exception ex)
            {
                results.Add(new BulkModScanItem
                {
                    ModName = archiveName,
                    SourceRoot = "",
                    TempContainer = container,
                    Error = ex.Message
                });
            }
        }

        foreach (var folder in folders)
        {
            try
            {
                var roots = ResolveModRoots(folder);
                if (roots.Count == 0)
                {
                    results.Add(new BulkModScanItem
                    {
                        ModName = Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar)),
                        SourceRoot = folder,
                        Error = Loc.T("Không tìm thấy file .ini nào trong thư mục.")
                    });
                    continue;
                }
                foreach (var root in roots)
                    results.Add(Describe(root, entityNames, null));
            }
            catch (Exception ex)
            {
                results.Add(new BulkModScanItem
                {
                    ModName = Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar)),
                    SourceRoot = "",
                    Error = ex.Message
                });
            }
        }

        return results;
    }

    /// <summary>Xoá các thư mục tạm của file nén sau khi đã copy xong.</summary>
    public static void Cleanup(IEnumerable<BulkModScanItem> items)
    {
        foreach (var container in items.Select(i => i.TempContainer)
                     .Where(c => !string.IsNullOrWhiteSpace(c))
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            ArchiveExtractService.DeleteContainer(container);
        }
    }

    private static bool HasIni(string folder, bool recursive)
    {
        try
        {
            return Directory.EnumerateFiles(
                    folder, "*.ini",
                    recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly)
                .Any();
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Gom các file .ini của container thành từng "mod", dựa trên cây thư mục.
    ///
    /// Bối cảnh: nhiều mod được tác giả build theo kiểu có file .ini CHÍNH đặt
    /// ngoài cùng cùng texture, rồi .ini phụ nằm trong thư mục con
    /// (ví dụ "Mod/Mod.ini" + "Mod/Weapon/Weapon.ini"). Code cũ coi mỗi thư mục
    /// con có .ini là MỘT mod riêng → 1 mod bị tách thành nhiều mod, và texture
    /// đặt ở cấp ngoài bị bỏ rơi.
    ///
    /// Cách mới — đọc TẤT CẢ .ini rồi dựng cây:
    /// - ".ini mẹ" = file .ini mà thư mục CHA của nó KHÔNG chứa .ini nào.
    ///   Đúng là "file .ini chính" của mod — tác giả đặt nó ngoài cùng.
    /// - Thư mục chứa .ini mẹ = gốc của mod.
    /// - .ini nằm dưới thư mục chứa .ini mẹ → thuộc cùng mod đó (không tách).
    ///
    /// Ví dụ:
    ///   Mod/Mod.ini                 → .ini mẹ (cha "Mod" không có .ini) → gốc = Mod
    ///   Mod/Weapon/Weapon.ini       → cha "Mod" có .ini → thuộc mod Mod
    ///   Other/Other.ini             → .ini mẹ → gốc = Other (mod riêng)
    /// </summary>
    private static List<string> ResolveModRoots(string container)
    {
        var roots = new List<string>();
        if (!Directory.Exists(container)) return roots;
        // .ini ngay ở cấp ngoài cùng → cả container là 1 mod (kèm texture đi kèm).
        if (HasIni(container, recursive: false))
        {
            roots.Add(container);
            return roots;
        }

        // Thu thập mọi file .ini cùng thư mục chứa nó.
        var iniFiles = new List<string>();
        try
        {
            iniFiles.AddRange(Directory.EnumerateFiles(container, "*.ini", SearchOption.AllDirectories));
        }
        catch
        {
            return roots;
        }
        if (iniFiles.Count == 0) return roots;

        // Tập thư mục (tương đối so với container) có chứa .ini.
        var dirsWithIni = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in iniFiles)
            dirsWithIni.Add(Path.GetDirectoryName(file) ?? container);

        // ".ini mẹ" = .ini mà thư mục cha của nó KHÔNG chứa .ini nào.
        // (Bỏ qua .ini nằm ở cấp container — đã xử lý ở trên.)
        var parentInis = new List<string>();
        foreach (var file in iniFiles)
        {
            var dir = Path.GetDirectoryName(file) ?? container;
            if (string.Equals(dir, container, StringComparison.OrdinalIgnoreCase)) continue;
            var parentDir = Path.GetDirectoryName(dir);
            if (parentDir is null) continue;
            if (!dirsWithIni.Contains(parentDir)) parentInis.Add(file);
        }

        // Gốc mod = thư mục chứa .ini mẹ.
        var modRoots = parentInis
            .Select(f => Path.GetDirectoryName(f)!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Nếu cả nhánh (thư mục con cấp 1) chỉ có MỘT mod mà .ini mẹ nằm sâu
        // bên trong → nâng gốc lên cả nhánh để không bỏ sót texture đặt cùng.
        var topBranches = iniFiles
            .Select(f => Path.GetRelativePath(container, f)
                .Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        foreach (var branch in topBranches)
        {
            var branchDir = Path.Combine(container, branch);
            var inBranch = modRoots.Where(r => IsUnder(r, branchDir)).ToList();
            if (inBranch.Count != 1) continue;
            var only = inBranch[0];
            if (string.Equals(only, branchDir, StringComparison.OrdinalIgnoreCase)) continue;
            modRoots.Remove(only);
            modRoots.Add(branchDir);
        }

        roots.AddRange(modRoots.OrderBy(r => r, StringComparer.OrdinalIgnoreCase));
        return roots;
    }

    /// <summary>Thư mục <paramref name="dir"/> có nằm trong <paramref name="ancestor"/> không.</summary>
    private static bool IsUnder(string dir, string ancestor)
    {
        var a = Path.GetFullPath(ancestor).TrimEnd(Path.DirectorySeparatorChar);
        var d = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar);
        return d.Length > a.Length
            && d.StartsWith(a + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Đọc tên các file .ini (nông nhất trước) + tên thư mục giải nén + tên file nén
    /// rồi chấm điểm. <paramref name="forcedModName"/> là tên lấy từ file nén; khi có
    /// nó, ModName dùng tên file nén nhưng TÊN THƯ MỤC vẫn giữ làm manh mối nhận
    /// diện nhân vật (tên file nén đôi khi chỉ là "GI_MOD_001").
    /// </summary>
    private static BulkModScanItem Describe(
        string root,
        IReadOnlyCollection<string> entityNames,
        string? container,
        string? forcedModName = null)
    {
        var folderName = Path.GetFileName(root.TrimEnd(Path.DirectorySeparatorChar));
        var modName = string.IsNullOrWhiteSpace(forcedModName) ? folderName : forcedModName;
        var candidates = new List<string>();
        try
        {
            // Sắp xếp theo độ sâu: .ini nông nhất (file .ini mẹ, đặt ngoài cùng)
            // đứng trước → tên nhân vật thường nằm ở file .ini mẹ nên khớp đúng.
            candidates.AddRange(Directory.EnumerateFiles(root, "*.ini", SearchOption.AllDirectories)
                .OrderBy(f => f.Count(ch => ch == Path.DirectorySeparatorChar))
                .ThenBy(f => f, StringComparer.OrdinalIgnoreCase)
                .Select(Path.GetFileNameWithoutExtension)
                .Where(n => !string.IsNullOrWhiteSpace(n))!);
        }
        catch
        {
            // thư mục không đọc được → chỉ còn tên thư mục làm manh mối
        }
        // Manh mối nhận diện: tên thư mục giải nén trước, rồi tên file nén.
        // Không thay thế cái này bằng cái kia — file .ini vẫn là nguồn chính.
        candidates.Add(folderName);
        if (!string.Equals(modName, folderName, StringComparison.OrdinalIgnoreCase))
            candidates.Add(modName);

        string? best = null;
        string? bestRaw = null;
        var bestScore = 0.0;
        foreach (var candidate in candidates)
        {
            var match = BulkModScanner.BestMatch(candidate!, entityNames, out var score);
            if (match is null || score <= bestScore) continue;
            best = match;
            bestRaw = candidate;
            bestScore = score;
        }

        return new BulkModScanItem
        {
            ModName = modName,
            SourceRoot = root,
            IniName = candidates.Count > 1 ? candidates[0] : modName,
            DetectedName = bestRaw ?? candidates.FirstOrDefault(),
            MatchedEntity = best,
            Score = bestScore,
            TempContainer = container
        };
    }
}
