using System;
using HoYoLauncherModsWinUI.Services;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
namespace HoYoLauncherModsWinUI.Services;
public class ModKeyEntry
{
    public string IniFile { get; init; } = "";
    public int LineIndex { get; init; }
    public string Section { get; init; } = "";
    public string RawValue { get; init; } = "";
    public string Description { get; set; } = "";
    public string DescriptionSource { get; set; } = "";
    public string FileName => Path.GetFileName(IniFile);
}
public sealed class ModKeyScanResult
{
    public List<ModKeyEntry> Keys { get; } = new();
    public List<string> ReadmeFiles { get; } = new();
}
public record ModKeyEdit(string IniFile, string Section, string OldValue, string NewValue);
public record ModKeyApplySummary(int ChangedFiles, int ChangedLines, List<string> Warnings);
public interface IKeyStatusHost
{
    string StatusText { get; set; }
}
public class ModKeyService
{
    private static readonly Regex SectionLineRegex =
        new(@"^\s*\[(?<name>[^\]]+)\]\s*(?:;.*)?$", RegexOptions.Compiled);
    private static readonly Regex KeyLineRegex =
        new(@"^(?<pre>\s*key\s*=)(?<mid>\s*)(?<val>.*?)(?<comment>\s*;.*)?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex KeyPlainRegex =
        new(@"^\s*key\s*=\s*(?<val>.*?)\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly string[] ReadmeNameKeywords =
        { "readme", "read me", "help", "guide", "hotkey", "keybind", "hướng dẫn", "huong dan", "key" };
    private static readonly string[] DocExtensions = { ".txt", ".md" };
    private const string DisabledPrefix = "DISABLED_";
    private const string ManagedBackupSuffix = "_managed_backup";
    public ModKeyScanResult ScanMod(string modFolder)
    {
        var result = new ModKeyScanResult();
        if (string.IsNullOrWhiteSpace(modFolder) || !Directory.Exists(modFolder)) return result;
        var iniFiles = ListIniFiles(modFolder);
        var readmePaths = ListReadmeFiles(modFolder);
        result.ReadmeFiles.AddRange(readmePaths.Select(Path.GetFileName)!);
        List<ReadmeContent>? readmeContents = null;
        foreach (var ini in iniFiles)
        {
            string[] lines;
            try { lines = File.ReadAllLines(ini, Encoding.Latin1); }
            catch { continue; }
            var section = "";
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                var secMatch = SectionLineRegex.Match(line);
                if (secMatch.Success)
                {
                    section = secMatch.Groups["name"].Value.Trim();
                    continue;
                }
                if (line.TrimStart().StartsWith(";", StringComparison.Ordinal)) continue;
                var m = KeyPlainRegex.Match(line);
                if (!m.Success) continue;
                var value = m.Groups["val"].Value.Trim();
                if (value.Length == 0) continue;
                readmeContents ??= readmePaths
                    .Select(LoadReadme)
                    .Where(r => r != null)
                    .Cast<ReadmeContent>()
                    .ToList();
                var entry = new ModKeyEntry { IniFile = ini, LineIndex = i, Section = section, RawValue = value };
                (entry.Description, entry.DescriptionSource) = FindDescription(readmeContents, value, section);
                result.Keys.Add(entry);
            }
        }
        return result;
    }
    private static List<string> ListIniFiles(string modFolder)
    {
        var files = new List<string>();
        try
        {
            foreach (var f in Directory.EnumerateFiles(modFolder, "*.ini", SearchOption.AllDirectories))
            {
                var name = Path.GetFileName(f);
                if (name.StartsWith(DisabledPrefix, StringComparison.OrdinalIgnoreCase)) continue;
                if (name.EndsWith(ManagedBackupSuffix, StringComparison.OrdinalIgnoreCase)) continue;
                files.Add(f);
            }
        }
        catch {   }
        return files;
    }
    private static List<string> ListReadmeFiles(string modFolder)
    {
        var files = new List<string>();
        try
        {
            foreach (var f in Directory.EnumerateFiles(modFolder, "*.*", SearchOption.AllDirectories))
            {
                if (!DocExtensions.Contains(Path.GetExtension(f).ToLowerInvariant())) continue;
                var name = Path.GetFileName(f).ToLowerInvariant();
                if (ReadmeNameKeywords.Any(k => name.Contains(k))) files.Add(f);
            }
        }
        catch { }
        return files.OrderBy(f => f.Length).ToList();
    }
    private static ReadmeContent? LoadReadme(string path)
    {
        try
        {
            string[] lines;
            try { lines = File.ReadAllLines(path, new UTF8Encoding(false, true)); }
            catch (DecoderFallbackException) { lines = File.ReadAllLines(path, Encoding.Latin1); }
            return new ReadmeContent(Path.GetFileName(path), lines);
        }
        catch { return null; }
    }
    private sealed record ReadmeContent(string FileName, string[] Lines);
    private static (string Desc, string Source) FindDescription(List<ReadmeContent> readmes, string rawValue, string section)
    {
        foreach (var token in BuildValueTokens(rawValue))
        {
            var found = SearchToken(readmes, token);
            if (found.Desc.Length > 0) return found;
        }
        foreach (var token in BuildSectionTokens(section))
        {
            var found = SearchToken(readmes, token);
            if (found.Desc.Length > 0) return found;
        }
        return ("", "");
    }
    private static readonly Regex IniDeclarationLineRegex = new(
        @"^\s*(key|type|condition|post|run|back|forward|delay|transition|hash|filter|draworder|handling|index|\$[a-z_][\w]*)\s*=",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex SeparatorLineRegex = new(
        @"^[\s=\-_~*#•·+.]+$", RegexOptions.Compiled);
    private static bool IsDescriptionCandidate(string line)
    {
        var trimmed = line.Trim();
        if (trimmed.Length == 0) return false;
        if (trimmed.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return false;
        if (trimmed.StartsWith('[') && trimmed.EndsWith(']')) return false;
        if (IniDeclarationLineRegex.IsMatch(line)) return false;
        if (SeparatorLineRegex.IsMatch(trimmed)) return false;
        return true;
    }
    private static (string Desc, string Source) SearchToken(List<ReadmeContent> readmes, string token)
    {
        if (token.Length == 0) return ("", "");
        var found = SearchTokenWithRegex(readmes, @"(?i)\b" + Regex.Escape(token) + @"\b");
        if (found.Desc.Length > 0) return found;
        return SearchTokenWithRegex(readmes, @"(?i)\b" + Regex.Escape(token) + @"\w*");
    }
    private static (string Desc, string Source) SearchTokenWithRegex(List<ReadmeContent> readmes, string pattern)
    {
        Regex rx;
        try { rx = new Regex(pattern); }
        catch { return ("", ""); }
        foreach (var readme in readmes)
        {
            for (var i = 0; i < readme.Lines.Length; i++)
            {
                var line = readme.Lines[i];
                if (!IsDescriptionCandidate(line)) continue;
                if (!rx.IsMatch(line)) continue;
                var sb = new StringBuilder(line.Trim());
                var j = i;
                while (j + 1 < readme.Lines.Length && HasUnclosedBracket(sb.ToString()))
                {
                    j++;
                    sb.Append(' ').Append(readme.Lines[j].Trim());
                }
                var text = sb.ToString();
                if (text.Length > 220) text = text[..220].TrimEnd() + "…";
                return (text, readme.FileName);
            }
        }
        return ("", "");
    }
    private static bool HasUnclosedBracket(string s)
    {
        int paren = 0, bracket = 0;
        foreach (var ch in s)
        {
            if (ch == '(') paren++;
            else if (ch == ')') paren--;
            else if (ch == '[') bracket++;
            else if (ch == ']') bracket--;
        }
        return paren > 0 || bracket > 0;
    }
    private static readonly HashSet<string> ModifierWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "alt", "ctrl", "control", "shift", "win", "windows",
        "no_modifiers", "no_alt", "no_ctrl", "no_shift", "no_win",
        "ctrl_alt", "ctrl_shift", "alt_shift", "ctrl_alt_shift"
    };
    private static IEnumerable<string> BuildValueTokens(string raw)
    {
        var tokens = new List<string>();
        void Add(string t)
        {
            t = t.Trim();
            if (t.Length > 0 && !tokens.Contains(t, StringComparer.OrdinalIgnoreCase)) tokens.Add(t);
        }
        var v = raw.Trim();
        var words = v.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var mainPart = words.Length > 0 ? (words.FirstOrDefault(w => !ModifierWords.Contains(w)) ?? words[0]) : v;
        var hasWordChar = mainPart.Any(char.IsLetterOrDigit);
        if (!hasWordChar) return tokens;
        if (mainPart.Length >= 2) Add(mainPart);
        if (mainPart.StartsWith("VK_", StringComparison.OrdinalIgnoreCase))
        {
            var rest = mainPart[3..];
            if (rest.Equals("PRIOR", StringComparison.OrdinalIgnoreCase))
            {
                Add("PAGEUP"); Add("PAGE UP"); Add("PGUP");
            }
            else if (rest.Equals("NEXT", StringComparison.OrdinalIgnoreCase))
            {
                Add("PAGEDOWN"); Add("PAGE DOWN"); Add("PGDN");
            }
            else if (rest.Length >= 2)
            {
                Add(rest);
                var spaced = Regex.Replace(rest, @"^(?<word>[A-Z]+)(?<digit>\d+)$", "${word} ${digit}", RegexOptions.IgnoreCase);
                if (!spaced.Equals(rest, StringComparison.Ordinal)) Add(spaced);
            }
        }
        return tokens;
    }
    private static IEnumerable<string> BuildSectionTokens(string section)
    {
        var tokens = new List<string>();
        void Add(string t)
        {
            t = t.Trim();
            if (t.Length >= 3 && !tokens.Contains(t, StringComparer.OrdinalIgnoreCase)) tokens.Add(t);
        }
        if (string.IsNullOrWhiteSpace(section)) return tokens;
        Add(section);
        var stripped = Regex.Replace(section, "^(key|swap|toggle|change|switch)+", "", RegexOptions.IgnoreCase);
        if (stripped.Length >= 3 && !stripped.Equals(section, StringComparison.OrdinalIgnoreCase)) Add(stripped);
        foreach (var source in new[] { section, stripped })
        {
            if (source.Length < 4) continue;
            var spaced = Regex.Replace(source, "(?<!^)([A-Z])", " $1").Trim();
            if (!spaced.Equals(source, StringComparison.Ordinal) && spaced.Length >= 4) Add(spaced);
        }
        return tokens;
    }
    public ModKeyApplySummary ApplyKeyChanges(string modFolder, IReadOnlyList<ModKeyEdit> edits, bool includeDuplicates)
    {
        var summary = new ModKeyApplySummary(0, 0, new List<string>());
        if (edits.Count == 0) return summary;
        var validEdits = new List<ModKeyEdit>();
        foreach (var edit in edits)
        {
            if (IsValidKeyValue(edit.NewValue))
            {
                validEdits.Add(edit);
            }
            else
            {
                summary.Warnings.Add(Loc.Tf("Section \"{0}\": giá trị mới \"{1}\" không hợp lệ — bỏ qua.", edit.Section, edit.NewValue));
            }
        }
        if (validEdits.Count == 0) return summary;
        foreach (var ini in ListIniFiles(modFolder))
        {
            string text;
            try { text = File.ReadAllText(ini, Encoding.Latin1); }
            catch (Exception ex)
            {
                summary.Warnings.Add(Loc.Tf("{0}: không đọc được ({1})", Path.GetFileName(ini), ex.Message));
                continue;
            }
            var hadCr = new List<bool>();
            var lines = SplitKeepingLineEndings(text, hadCr);
            var changed = 0;
            var section = "";
            for (var i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                var secMatch = SectionLineRegex.Match(line);
                if (secMatch.Success) { section = secMatch.Groups["name"].Value.Trim(); continue; }
                var m = KeyLineRegex.Match(line);
                if (!m.Success) continue;
                var oldValue = m.Groups["val"].Value.Trim();
                if (oldValue.Length == 0) continue;
                foreach (var edit in validEdits)
                {
                    if (!string.Equals(edit.Section, section, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!string.Equals(edit.OldValue, oldValue, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!includeDuplicates && !string.Equals(edit.IniFile, ini, StringComparison.OrdinalIgnoreCase)) continue;
                    var newLine = $"{m.Groups["pre"].Value}{m.Groups["mid"].Value}{edit.NewValue.Trim()}";
                    if (m.Groups["comment"].Success) newLine += m.Groups["comment"].Value;
                    if (hadCr[i]) newLine += "\r";
                    lines[i] = newLine;
                    changed++;
                    break;
                }
            }
            if (changed == 0) continue;
            try
            {
                File.WriteAllText(ini, string.Join("\n", lines), Encoding.Latin1);
                summary = summary with { ChangedFiles = summary.ChangedFiles + 1, ChangedLines = summary.ChangedLines + changed };
            }
            catch (Exception ex)
            {
                summary.Warnings.Add(Loc.Tf("{0}: không ghi được ({1})", Path.GetFileName(ini), ex.Message));
            }
        }
        return summary;
    }
    private static List<string> SplitKeepingLineEndings(string text, List<bool> hadCr)
    {
        var lines = new List<string>();
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '\n') continue;
            var end = i;
            var cr = end > start && text[end - 1] == '\r';
            if (cr) end--;
            lines.Add(text.Substring(start, end - start));
            hadCr.Add(cr);
            start = i + 1;
        }
        if (start < text.Length)
        {
            var tail = text[start..];
            var cr = tail.EndsWith("\r", StringComparison.Ordinal);
            if (cr) tail = tail[..^1];
            lines.Add(tail);
            hadCr.Add(cr);
        }
        else if (text.EndsWith("\n", StringComparison.Ordinal))
        {
            lines.Add("");
            hadCr.Add(false);
        }
        return lines;
    }
    public static bool IsValidKeyValue(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var v = value.Trim();
        if (v.Length > 48) return false;
        foreach (var ch in v)
            if (ch is ';' or '=' or '\n' or '\r') return false;
        return true;
    }
    public static IReadOnlyList<string> KeySuggestions { get; } = BuildSuggestions();
    private static List<string> BuildSuggestions()
    {
        var list = new List<string>();
        for (var i = 1; i <= 12; i++) list.Add($"VK_F{i}");
        for (var i = 0; i <= 9; i++) list.Add($"VK_NUMPAD{i}");
        list.AddRange(new[]
        {
            "VK_UP", "VK_DOWN", "VK_LEFT", "VK_RIGHT",
            "VK_HOME", "VK_END", "VK_INSERT", "VK_DELETE", "VK_PRIOR", "VK_NEXT",
            "VK_SPACE", "VK_RETURN", "VK_BACK", "VK_TAB", "VK_ESCAPE",
            "VK_CAPITAL", "VK_SCROLL", "VK_PAUSE", "VK_NUMLOCK",
            "VK_OEM_1", "VK_OEM_2", "VK_OEM_3", "VK_OEM_4", "VK_OEM_5", "VK_OEM_6", "VK_OEM_7",
            "VK_OEM_PLUS", "VK_OEM_COMMA", "VK_OEM_MINUS", "VK_OEM_PERIOD"
        });
        for (var c = 'A'; c <= 'Z'; c++) list.Add($"VK_{c}");
        for (var i = 0; i <= 9; i++) list.Add($"VK_{i}");
        return list;
    }
    public static bool IsModifierOrMouseKey(int vk) =>
        vk is >= 0x01 and <= 0x07 or 0x0A or 0x0B or >= 0xA0 and <= 0xA5 or 0x5B or 0x5C;
    public static string? VirtualKeyToIniName(int vk)
    {
        if (IsModifierOrMouseKey(vk)) return null;
        return vk switch
        {
            >= 0x30 and <= 0x39 => $"VK_{vk - 0x30}",
            >= 0x60 and <= 0x69 => $"VK_NUMPAD{vk - 0x60}",
            >= 0x70 and <= 0x87 => $"VK_F{vk - 0x70 + 1}",
            0x08 => "VK_BACK",
            0x09 => "VK_TAB",
            0x0D => "VK_RETURN",
            0x13 => "VK_PAUSE",
            0x14 => "VK_CAPITAL",
            0x1B => "VK_ESCAPE",
            0x20 => "VK_SPACE",
            0x21 => "VK_PRIOR",
            0x22 => "VK_NEXT",
            0x23 => "VK_END",
            0x24 => "VK_HOME",
            0x25 => "VK_LEFT",
            0x26 => "VK_UP",
            0x27 => "VK_RIGHT",
            0x28 => "VK_DOWN",
            0x2D => "VK_INSERT",
            0x2E => "VK_DELETE",
            0x90 => "VK_NUMLOCK",
            0x91 => "VK_SCROLL",
            >= 0x41 and <= 0x5A => $"VK_{(char)vk}",
            _ => $"VK_{(Windows.System.VirtualKey)vk}".ToUpperInvariant()
        };
    }
}
