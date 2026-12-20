using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using TexKind = HoYoLauncherModsWinUI.Services.IniFixRules.TexKind;

namespace HoYoLauncherModsWinUI.Services;

/// <summary>
/// Chuyển mod từ đường ORFix/NNFix (đọc trực tiếp ps-t) sang đường GIMI
/// (Resource\GIMI\* = ref Resource... + run = CommandList\GIMI\SetTextures).
/// Không đụng tới luồng Fix Mod cũ; file đã có GIMI ref được bỏ qua.
/// </summary>
public sealed class GimiDeepFixService
{
    public sealed class PlannedFile
    {
        public string Path = "";
        public IniTextFile Content = null!;
        public List<string> NewLines = new();
    }

    public sealed class DeepFixPlan
    {
        public List<PlannedFile> Files { get; } = new();
        public List<string> AlreadyGimi { get; } = new();
        public List<string> Errors { get; } = new();
    }

    public sealed class DeepFixOutcome
    {
        public List<string> FixedFiles { get; } = new();
        public List<string> SkippedFiles { get; } = new();
        public List<string> AlreadyGimi { get; } = new();
        public List<string> Errors { get; } = new();
    }

    private static readonly Regex GimiRefRegex = new(
        @"^[ \t]*Resource\\GIMI\\[A-Za-z0-9_]+[ \t]*=[ \t]*ref[ \t]+",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private const string GimiRun = "run = CommandList\\GIMI\\SetTextures";

    private static readonly Regex DrawRegex = new(
        @"^[ \t]*(draw|drawindexed)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private sealed record RefGroup(int End, List<string> Refs, string BranchKey);

    public DeepFixPlan PlanFolders(IEnumerable<string> folders)
    {
        var plan = new DeepFixPlan();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in folders)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) continue;
            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(folder, "*.ini", SearchOption.AllDirectories);
            }
            catch (Exception ex)
            {
                plan.Errors.Add(Loc.Tf("{0}: {1}", folder, ex.Message));
                continue;
            }
            foreach (var file in files)
            {
                var name = Path.GetFileName(file);
                if (name.Equals("ORFix.ini", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("ORFixAPI.ini", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
                    continue;
                var real = Path.GetFullPath(file);
                if (!seen.Add(real)) continue;
                var planned = PlanFile(real, plan);
                if (planned != null) plan.Files.Add(planned);
            }
        }
        return plan;
    }

    public PlannedFile? PlanFile(string path) => PlanFile(path, null);

    private PlannedFile? PlanFile(string path, DeepFixPlan? plan)
    {
        IniTextFile content;
        try { content = IniTextFile.Load(path); }
        catch (Exception ex)
        {
            plan?.Errors.Add(Loc.Tf("{0}: không đọc được file ({1})", Path.GetFileName(path), ex.Message));
            return null;
        }
        var lines = content.SplitLines();
        if (lines.Count == 0) return null;
        if (lines.Any(l => GimiRefRegex.IsMatch(l)))
        {
            plan?.AlreadyGimi.Add(path);
            return null;
        }
        List<string> newLines;
        try { newLines = Transform(lines); }
        catch (Exception ex)
        {
            plan?.Errors.Add(Loc.Tf("{0}: lỗi khi chuyển đổi ({1})", Path.GetFileName(path), ex.Message));
            return null;
        }
        if (newLines.SequenceEqual(lines, StringComparer.Ordinal)) return null;
        return new PlannedFile { Path = path, Content = content, NewLines = newLines };
    }

    public DeepFixOutcome Apply(DeepFixPlan plan)
    {
        var outcome = new DeepFixOutcome();
        outcome.Errors.AddRange(plan.Errors);
        outcome.AlreadyGimi.AddRange(plan.AlreadyGimi);
        foreach (var pf in plan.Files)
        {
            try
            {
                var current = IniTextFile.Load(pf.Path);
                if (ComputeHash(current.Text) != ComputeHash(pf.Content.Text))
                {
                    outcome.SkippedFiles.Add(pf.Path);
                    outcome.Errors.Add(Loc.Tf("{0}: file đã đổi sau khi quét — không ghi đè", Path.GetFileName(pf.Path)));
                    continue;
                }
                var backup = pf.Path + ".bak";
                if (!File.Exists(backup)) File.Copy(pf.Path, backup);
                var tmp = pf.Path + ".tmp";
                File.WriteAllBytes(tmp, pf.Content.ToBytes(pf.Content.JoinLines(pf.NewLines)));
                File.Move(tmp, pf.Path, overwrite: true);
                outcome.FixedFiles.Add(pf.Path);
            }
            catch (Exception ex)
            {
                outcome.SkippedFiles.Add(pf.Path);
                outcome.Errors.Add(Loc.Tf("{0}: không ghi được file ({1})", Path.GetFileName(pf.Path), ex.Message));
            }
        }
        return outcome;
    }

    private static string ComputeHash(string text) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(text)));

    private static List<string> Transform(List<string> lines)
    {
        var result = new List<string>(lines.Count + 16);
        var i = 0;
        while (i < lines.Count)
        {
            var end = i + 1;
            while (end < lines.Count && !IniFixRules.SectionHeaderRegex.IsMatch(lines[end])) end++;
            TransformSection(lines, i, end, result);
            i = end;
        }
        // Dọn nốt các run ORFix/NNFix nằm ngoài khối ps-t (CommandList dùng chung).
        for (var k = 0; k < result.Count; k++)
        {
            var value = IniFixRules.RunValue(result[k]);
            if (value == null || !IniFixRules.IsOrFixFamily(value)) continue;
            if (HasAdjacentGimiRun(result, k))
            {
                result.RemoveAt(k);
                k--;
                continue;
            }
            var indent = new string(' ', result[k].TakeWhile(c => c == ' ' || c == '\t').Count());
            result[k] = indent + GimiRun;
        }
        return result;
    }

    private static bool HasAdjacentGimiRun(List<string> lines, int idx)
    {
        for (var k = idx + 1; k < lines.Count && k <= idx + 3; k++)
        {
            var s = lines[k].Trim();
            if (s.Length == 0 || s.StartsWith(";")) continue;
            var v = IniFixRules.RunValue(lines[k]);
            return v != null && IniFixRules.IsTarget(v, IniFixRules.GimiRunTarget);
        }
        return false;
    }

    private static void TransformSection(List<string> src, int start, int end, List<string> dest)
    {
        var sectionLines = new List<string>();
        var groups = new List<RefGroup>();
        var drawKeys = new List<(int Line, string BranchKey)>();
        var branch = new Stack<string>();
        var k = start;

        while (k < end)
        {
            var line = src[k];
            var flow = IniFixRules.ClassifyFlow(line);
            if (flow == IniFixRules.FlowKind.If) branch.Push(line.Trim());
            else if (flow == IniFixRules.FlowKind.ElseIf || flow == IniFixRules.FlowKind.Else)
            {
                if (branch.Count > 0) branch.Pop();
                branch.Push(line.Trim());
            }
            else if (flow == IniFixRules.FlowKind.EndIf && branch.Count > 0) branch.Pop();

            var branchKey = branch.Count == 0 ? "" : string.Join("|", branch.Reverse());
            if (DrawRegex.IsMatch(line)) drawKeys.Add((sectionLines.Count, branchKey));

            var match = IniFixRules.PsTRegex.Match(line);
            if (!match.Success)
            {
                sectionLines.Add(line);
                k++;
                continue;
            }

            // Gom khối ps-t liên tiếp (cho phép dòng trống/ghi chú ở giữa).
            var slots = new List<(int Index, string Indent, string Value, TexKind Kind)>();
            var lastSlot = k;
            var j = k;
            while (j < end)
            {
                var m = IniFixRules.PsTRegex.Match(src[j]);
                if (m.Success)
                {
                    var val = CleanValue(m.Groups["val"].Value.Trim());
                    slots.Add((j, m.Groups["indent"].Value, val, ClassifyKind(val)));
                    lastSlot = j;
                    j++;
                    continue;
                }
                if (IniFixRules.IsBlank(src[j]) || IniFixRules.IsComment(src[j])) { j++; continue; }
                break;
            }
            var refs = new List<string>();
            for (var s = k; s <= lastSlot; s++)
            {
                var sm = IniFixRules.PsTRegex.Match(src[s]);
                if (!sm.Success) { sectionLines.Add(src[s]); continue; } // dòng trống/ghi chú
                var val = CleanValue(sm.Groups["val"].Value.Trim());
                // Face diffuse KHÔNG đi qua GIMI: texture mặt phải gán bằng "this =".
                // (cùng quy tắc Face Fix của luồng sửa cũ)
                if (ModCompatRules.IsFaceDiffuseResource(val))
                {
                    sectionLines.Add($"{sm.Groups["indent"].Value}this = {val}");
                    continue;
                }
                var kind = ClassifyKind(val);
                if (kind == TexKind.Other)
                {
                    // Slot khác (ps-t69/70 TexFx...) giữ nguyên, đúng thứ tự.
                    sectionLines.Add(src[s]);
                    continue;
                }
                refs.Add($"{sm.Groups["indent"].Value}Resource\\GIMI\\{KindName(kind)} = ref {val}");
            }
            if (refs.Count == 0)
            {
                // Khối chỉ có slot khác (TexFx) → giữ nguyên mọi dòng, kể cả run.
                k = lastSlot + 1;
                continue;
            }

            sectionLines.AddRange(refs);
            // Xử lý các dòng run ngay sau khối ps-t (bỏ qua dòng trống/ghi chú).
            var r = lastSlot + 1;
            var insertedGimi = false;
            while (r < end)
            {
                if (IniFixRules.IsBlank(src[r]) || IniFixRules.IsComment(src[r]))
                {
                    sectionLines.Add(src[r]);
                    r++;
                    continue;
                }
                var rv = IniFixRules.RunValue(src[r]);
                if (rv == null) break;
                if (IniFixRules.IsOrFixFamily(rv))
                {
                    if (!insertedGimi)
                    {
                        var indent = new string(src[r].TakeWhile(c => c == ' ' || c == '\t').ToArray());
                        sectionLines.Add(indent + GimiRun);
                        insertedGimi = true;
                    }
                }
                else
                {
                    sectionLines.Add(src[r]);
                    if (IniFixRules.IsTarget(rv, IniFixRules.GimiRunTarget)) insertedGimi = true;
                }
                r++;
            }
            if (!insertedGimi) sectionLines.Add(GimiRun);
            groups.Add(new RefGroup(sectionLines.Count, refs, branchKey));
            k = r;
        }

        // Bảo đảm mỗi drawindexed có GIMI ref + SetTextures ngay trước nó.
        var finalLines = new List<string>(sectionLines.Count + 16);
        RefGroup? lastEmitted = null;
        var consumed = false;
        for (var n = 0; n < sectionLines.Count; n++)
        {
            var line = sectionLines[n];
            if (DrawRegex.IsMatch(line))
            {
                var key = drawKeys.FirstOrDefault(d => d.Line == n).BranchKey ?? "";
                var applicable = groups.LastOrDefault(g => g.End <= n &&
                    (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(g.BranchKey) || g.BranchKey == key));
                if (applicable == null && groups.Count > 0)
                    applicable = groups.LastOrDefault(g => g.End <= n);
                if (applicable != null && (lastEmitted != applicable || consumed))
                {
                    finalLines.AddRange(applicable.Refs);
                    finalLines.Add(GimiRun);
                    lastEmitted = applicable;
                    consumed = false;
                }
                finalLines.Add(line);
                if (applicable != null) consumed = true;
                continue;
            }
            finalLines.Add(line);
            if (groups.Any(g => g.End == n + 1)) { lastEmitted = groups.Last(g => g.End == n + 1); consumed = false; }
        }
        dest.AddRange(finalLines);
    }

    /// <summary>
    /// Nhận diện loại texture bằng cách đọc phần tên SAU tiền tố "Resource":
    /// ResourceColumbinaBodyALightMap → LightMap, ResourceXxxDiffuse1 → Diffuse.
    /// Giữ nguyên toàn bộ tên (kể cả tiền tố nhiều tầng) làm giá trị ref.
    /// </summary>
    private static TexKind ClassifyKind(string value)
    {
        var s = value.Trim();
        if (s.StartsWith("Resource", StringComparison.OrdinalIgnoreCase)) s = s[8..];
        s = s.TrimStart('\\', '/', '_', '.', '-');
        var m = Regex.Match(s, "(LightMap|NormalMap|Diffuse)", RegexOptions.IgnoreCase);
        if (!m.Success) return TexKind.Other;
        return m.Value.ToLowerInvariant() switch
        {
            "lightmap" => TexKind.LightMap,
            "normalmap" => TexKind.NormalMap,
            "diffuse" => TexKind.Diffuse,
            _ => TexKind.Other
        };
    }

    private static string KindName(TexKind kind) => kind switch
    {
        TexKind.NormalMap => "NormalMap",
        TexKind.Diffuse => "Diffuse",
        TexKind.LightMap => "LightMap",
        _ => ""
    };

    private static string CleanValue(string value)
    {
        if (value.StartsWith("ref ", StringComparison.OrdinalIgnoreCase)) value = value[4..].TrimStart();
        if (value.StartsWith("copy ", StringComparison.OrdinalIgnoreCase)) value = value[5..].TrimStart();
        if (value.EndsWith("unless_null", StringComparison.OrdinalIgnoreCase))
            value = value[..value.LastIndexOf("unless_null", StringComparison.OrdinalIgnoreCase)].TrimEnd();
        return value;
    }
}
