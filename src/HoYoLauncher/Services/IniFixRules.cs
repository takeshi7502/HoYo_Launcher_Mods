using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace HoYoLauncherModsWinUI.Services;

public static class IniFixRules
{
    public const string OrFixRunTarget = @"CommandList\global\ORFix\ORFix";
    public const string NnFixRunTarget = @"CommandList\global\ORFix\NNFix";
    public const string GimiRunTarget = @"CommandList\GIMI\SetTextures";

    public enum TexKind { NormalMap, Diffuse, LightMap, Other }

    public sealed record SlotLine(string RawLine, string Indent, string Sep, string Value, TexKind Kind, int SlotNumber);

    public sealed class SlotBlock
    {
        public List<SlotLine> Slots = new();
        public List<int> SlotIndices = new();
        public int Start = -1;
        public int End = -1;
    }

    public sealed record SubBlock(int Start, int End, List<SlotLine> Slots, List<int> SlotIndices);

    private static readonly Regex VariantSuffixRegex = new(@"(?:[._\-]?\d+)+$", RegexOptions.Compiled);
    private static readonly Regex NormalMapKindRegex = new(@"NormalMap[A-Za-z0-9_]{0,3}$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex LightMapKindRegex = new(@"LightMap[A-Za-z0-9_]{0,3}$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex DiffuseKindRegex = new(@"Diffuse[A-Za-z0-9_]{0,3}$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static TexKind ClassifyKind(string val)
    {
        var baseName = VariantSuffixRegex.Replace(val, "");
        if (NormalMapKindRegex.IsMatch(baseName)) return TexKind.NormalMap;
        if (LightMapKindRegex.IsMatch(baseName)) return TexKind.LightMap;
        if (DiffuseKindRegex.IsMatch(baseName)) return TexKind.Diffuse;
        return TexKind.Other;
    }

    public static List<SlotBlock> CollectSlotBlocks(List<string> lines)
    {
        var result = new List<SlotBlock>();
        var i = 0;
        while (i < lines.Count)
        {
            if (!PsTRegex.IsMatch(lines[i])) { i++; continue; }
            var block = new SlotBlock { Start = i };
            var lastSlot = i;
            var k = i;
            while (k < lines.Count)
            {
                var m = PsTRegex.Match(lines[k]);
                if (m.Success)
                {
                    var val = m.Groups["val"].Value.Trim();
                    block.Slots.Add(new SlotLine(lines[k], m.Groups["indent"].Value,
                        m.Groups["sep"].Value, val, ClassifyKind(val),
                        int.Parse(m.Groups["num"].Value)));
                    block.SlotIndices.Add(k);
                    lastSlot = k;
                    k++;
                    continue;
                }
                if (IsBlank(lines[k]) || IsComment(lines[k])) { k++; continue; }
                break;
            }
            block.End = lastSlot + 1;
            result.Add(block);
            i = block.End;
        }
        return result;
    }

    public static List<SubBlock> SplitSubBlocks(SlotBlock block)
    {
        var counts = new Dictionary<TexKind, int>();
        foreach (var slot in block.Slots)
        {
            if (slot.Kind == TexKind.Other) continue;
            counts[slot.Kind] = counts.GetValueOrDefault(slot.Kind) + 1;
        }
        var duplicated = counts.Values.Any(c => c > 1);
        if (!duplicated)
            return new List<SubBlock> { new SubBlock(block.Start, block.End, block.Slots, block.SlotIndices) };
        var result = new List<SubBlock>();
        var slots = new List<SlotLine>();
        var indices = new List<int>();
        var start = -1;
        for (var k = 0; k < block.SlotIndices.Count; k++)
        {
            var idx = block.SlotIndices[k];
            if (slots.Count > 0 && idx != block.SlotIndices[k - 1] + 1)
            {
                result.Add(new SubBlock(start, indices[^1] + 1, slots, indices));
                slots = new List<SlotLine>();
                indices = new List<int>();
                start = -1;
            }
            if (slots.Count == 0) start = idx;
            slots.Add(block.Slots[k]);
            indices.Add(idx);
        }
        if (slots.Count > 0)
            result.Add(new SubBlock(start, indices[^1] + 1, slots, indices));
        return result;
    }

    public static List<SubBlock> CollectSubBlocks(List<string> lines)
    {
        var result = new List<SubBlock>();
        foreach (var block in CollectSlotBlocks(lines))
            result.AddRange(SplitSubBlocks(block));
        return result;
    }

    public static readonly Regex PsTRegex = new(
        @"^(?<indent>[ \t]*)ps-t(?<num>\d+)(?<sep>[ \t]*=[ \t]*)(?<val>\S.*?)[ \t]*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static readonly Regex RunRegex = new(
        @"^[ \t]*run[ \t]*=[ \t]*(?<val>\S.*?)[ \t]*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static readonly Regex SectionHeaderRegex = new(
        @"^[ \t]*\[(?<name>[^\]]*)\][ \t]*$",
        RegexOptions.Compiled);

    public static readonly Regex CommentRegex = new(
        @"^[ \t]*;",
        RegexOptions.Compiled);

    public enum FlowKind { None, If, ElseIf, Else, EndIf }

    public static bool IsBlank(string? line) => string.IsNullOrWhiteSpace(line);

    public static bool IsComment(string? line) => !string.IsNullOrEmpty(line) && CommentRegex.IsMatch(line);

    public static FlowKind ClassifyFlow(string? line)
    {
        var s = (line ?? "").Trim();
        if (s.Length == 0) return FlowKind.None;
        if (StartsWithKeyword(s, "if")) return FlowKind.If;
        if (StartsWithKeyword(s, "else if") || StartsWithKeyword(s, "elif")) return FlowKind.ElseIf;
        if (s.Equals("else", StringComparison.OrdinalIgnoreCase)) return FlowKind.Else;
        if (s.Equals("endif", StringComparison.OrdinalIgnoreCase)) return FlowKind.EndIf;
        return FlowKind.None;
    }

    private static bool StartsWithKeyword(string s, string keyword)
    {
        if (!s.StartsWith(keyword, StringComparison.OrdinalIgnoreCase)) return false;
        if (s.Length == keyword.Length) return true;
        return char.IsWhiteSpace(s[keyword.Length]);
    }

    public static string? RunValue(string? line)
    {
        if (line == null) return null;
        var m = RunRegex.Match(line);
        return m.Success ? m.Groups["val"].Value.Trim() : null;
    }

    public static bool IsOrFixFamily(string? value) =>
        value != null && value.IndexOf(@"\global\ORFix\", StringComparison.OrdinalIgnoreCase) >= 0;

    public static bool IsTarget(string? value, string target) =>
        value != null && string.Equals(value.Trim(), target, StringComparison.OrdinalIgnoreCase);

    public static bool IsPascalToken(string name, string token)
    {
        foreach (var part in SplitPascalTokens(name))
            if (part.Equals(token, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    public static List<string> SplitPascalTokens(string name)
    {
        var tokens = new List<string>();
        var current = new System.Text.StringBuilder();
        foreach (var ch in name)
        {
            if (!char.IsLetterOrDigit(ch))
            {
                if (current.Length > 0) { tokens.Add(current.ToString()); current.Clear(); }
                continue;
            }
            if (char.IsUpper(ch) && current.Length > 0 && !char.IsUpper(current[current.Length - 1]))
            {
                tokens.Add(current.ToString());
                current.Clear();
            }
            current.Append(ch);
        }
        if (current.Length > 0) tokens.Add(current.ToString());
        return tokens;
    }
}
