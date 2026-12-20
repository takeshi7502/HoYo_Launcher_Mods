using System;
using System.Collections.Generic;
using System.Linq;

namespace HoYoLauncherModsWinUI.Services;

public static class IniFixValidator
{
    public static List<string> Validate(List<string> original, List<string> updated) =>
        Validate(original, updated, 0);

    public static List<string> Validate(List<string> original, List<string> updated, int allowedPsTRemoved)
    {
        var errors = new List<string>();
        var origPsT = original.Count(l => IniFixRules.PsTRegex.IsMatch(l));
        var newPsT = updated.Count(l => IniFixRules.PsTRegex.IsMatch(l));
        if (newPsT != origPsT - allowedPsTRemoved)
            errors.Add(Loc.Tf("số dòng ps-t thay đổi ({0} → {1})", origPsT, newPsT));
        errors.AddRange(CompareBalance(original, updated));
        errors.AddRange(CompareRunPerBlock(original, updated));
        return errors;
    }

    private sealed record SectionBalance(string Name, int Depth, bool Negative);

    private static List<SectionBalance> ComputeBalance(List<string> lines)
    {
        var result = new List<SectionBalance>();
        string? current = null;
        var depth = 0;
        var negative = false;
        foreach (var line in lines)
        {
            var header = IniFixRules.SectionHeaderRegex.Match(line);
            if (header.Success)
            {
                if (current != null) result.Add(new SectionBalance(current, depth, negative));
                current = header.Groups["name"].Value;
                depth = 0;
                negative = false;
                continue;
            }
            switch (IniFixRules.ClassifyFlow(line))
            {
                case IniFixRules.FlowKind.If:
                case IniFixRules.FlowKind.ElseIf:
                    depth++;
                    break;
                case IniFixRules.FlowKind.EndIf:
                    depth--;
                    if (depth < 0) negative = true;
                    break;
            }
        }
        if (current != null) result.Add(new SectionBalance(current, depth, negative));
        return result;
    }

    private static List<string> CompareBalance(List<string> original, List<string> updated)
    {
        var errors = new List<string>();
        var orig = ComputeBalance(original);
        var upd = ComputeBalance(updated);
        if (orig.Count != upd.Count)
        {
            errors.Add(Loc.Tf("số section thay đổi ({0} → {1})", orig.Count, upd.Count));
            return errors;
        }
        for (var i = 0; i < upd.Count; i++)
        {
            if (!string.Equals(orig[i].Name, upd[i].Name, StringComparison.OrdinalIgnoreCase))
            {
                errors.Add(Loc.Tf("thứ tự section thay đổi (mục {0})", i + 1));
                continue;
            }
            if (upd[i].Depth == orig[i].Depth) continue;
            errors.Add(Loc.Tf("section [{0}] mất cân bằng if/endif ({1} → {2})",
                upd[i].Name, orig[i].Depth, upd[i].Depth));
        }
        return errors;
    }

    private static List<int> CountRunsPerBlock(List<string> lines)
    {
        var blocks = IniFixRules.CollectSubBlocks(lines);
        var sectionEnds = ComputeSectionEnds(lines);
        var result = new List<int>();
        for (var k = 0; k < blocks.Count; k++)
        {
            var start = blocks[k].End;
            var end = k + 1 < blocks.Count ? blocks[k + 1].Start : lines.Count;
            if (sectionEnds.TryGetValue(blocks[k].Start, out var sectionEnd) && sectionEnd < end)
                end = sectionEnd;
            var count = 0;
            for (var i = start; i < end && i < lines.Count; i++)
            {
                var value = IniFixRules.RunValue(lines[i]);
                if (value == null) continue;
                if (!IniFixRules.IsOrFixFamily(value)) continue;
                count++;
            }
            result.Add(count);
        }
        return result;
    }

    private static Dictionary<int, int> ComputeSectionEnds(List<string> lines)
    {
        var result = new Dictionary<int, int>();
        var headers = new List<int>();
        for (var i = 0; i < lines.Count; i++)
            if (IniFixRules.SectionHeaderRegex.IsMatch(lines[i])) headers.Add(i);
        for (var h = 0; h < headers.Count; h++)
        {
            var end = h + 1 < headers.Count ? headers[h + 1] : lines.Count;
            for (var i = headers[h]; i < end; i++) result[i] = end;
        }
        return result;
    }

    private static List<string> CompareRunPerBlock(List<string> original, List<string> updated)
    {
        var errors = new List<string>();
        var orig = CountRunsPerBlock(original);
        var upd = CountRunsPerBlock(updated);
        var blocks = IniFixRules.CollectSubBlocks(updated);
        for (var i = 0; i < upd.Count; i++)
        {
            var before = i < orig.Count ? orig[i] : 0;
            if (upd[i] <= 1 || upd[i] <= before) continue;
            var line = i < blocks.Count ? blocks[i].Start + 1 : 0;
            errors.Add(Loc.Tf("khối ps-t ở dòng {0} có {1} lệnh ORFix/NNFix (tối đa 1)", line, upd[i]));
        }
        return errors;
    }
}
