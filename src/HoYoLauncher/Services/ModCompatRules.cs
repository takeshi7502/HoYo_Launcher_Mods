using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace HoYoLauncherModsWinUI.Services;

public enum CompatEditKind
{
    FaceFixed,
    FaceRisk,
    TexFxRunAdded,
    TexFxLibraryMissing,
    LegacyNingguang
}

public sealed record CompatEdit(CompatEditKind Kind, int LineIndex, string Section, string Value);

public readonly record struct IniSectionSpan(string Name, int Start, int End);

public static class ModCompatRules
{
    private static readonly Regex PsT0Regex = new(
        @"^(?<indent>[ \t]*)ps-t0[ \t]*=[ \t]*(?<val>\S.*?)[ \t]*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex PsT69Regex = new(
        @"^(?<indent>[ \t]*)ps-t69[ \t]*=[ \t]*(?<val>\S.*?)[ \t]*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex ThisRegex = new(
        @"^[ \t]*this[ \t]*=",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex ThisValueRegex = new(
        @"^[ \t]*this[ \t]*=[ \t]*(?<val>\S.*?)[ \t]*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex FilenameRegex = new(
        @"^[ \t]*filename[ \t]*=[ \t]*(?<val>\S.*?)[ \t]*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex TexFxSectionRegex = new(
        @"(?:^|\\)TexFx\\Transparency(?<suffix>\.[0-9]+)?$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private const string TexFxRunPrefix = @"CommandList\TexFx\";

    private static readonly HashSet<string> GlobalLibraryFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "TexFx.ini"
    };

    public static bool IsGlobalLibraryFile(string path) =>
        GlobalLibraryFiles.Contains(Path.GetFileName(path));

    public static bool SectionOverridesFaceDiffuse(IReadOnlyList<string> lines, int start, int end)
    {
        for (var i = start + 1; i < end && i < lines.Count; i++)
        {
            var m = ThisValueRegex.Match(lines[i]);
            if (m.Success && IsFaceDiffuseResource(m.Groups["val"].Value)) return true;
        }
        return false;
    }

    public static bool IsFaceDiffuseResource(string value)
    {
        var name = LastNamePart(value);
        if (name.Length == 0) return false;
        if (name.Contains("normal", StringComparison.OrdinalIgnoreCase)) return false;
        if (name.Contains("lightmap", StringComparison.OrdinalIgnoreCase)) return false;
        return name.Contains("face", StringComparison.OrdinalIgnoreCase) &&
               name.Contains("diffuse", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsTexFxResource(string value, IReadOnlyDictionary<string, string> resourceFiles)
    {
        var name = LastNamePart(value);
        if (name.Length == 0) return false;
        if (name.Equals("null", StringComparison.OrdinalIgnoreCase)) return false;
        if (name.Contains("texfx", StringComparison.OrdinalIgnoreCase)) return true;
        if (!resourceFiles.TryGetValue(name, out var fileName)) return false;
        return Path.GetFileName(fileName).Contains("texfx", StringComparison.OrdinalIgnoreCase);
    }

    private static string LastNamePart(string value)
    {
        var v = (value ?? "").Trim();
        var cut = v.IndexOf(';');
        if (cut >= 0) v = v[..cut].Trim();
        var slash = v.LastIndexOf('\\');
        return slash >= 0 ? v[(slash + 1)..].Trim() : v;
    }

    public static List<IniSectionSpan> GetSections(IReadOnlyList<string> lines)
    {
        var result = new List<IniSectionSpan>();
        var start = -1;
        var name = "";
        for (var i = 0; i < lines.Count; i++)
        {
            var m = IniFixRules.SectionHeaderRegex.Match(lines[i]);
            if (!m.Success) continue;
            if (start >= 0) result.Add(new IniSectionSpan(name, start, i));
            start = i;
            name = m.Groups["name"].Value.Trim();
        }
        if (start >= 0) result.Add(new IniSectionSpan(name, start, lines.Count));
        return result;
    }

    public static Dictionary<string, string> CollectResourceFiles(IReadOnlyList<string> lines)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var section in GetSections(lines))
        {
            for (var i = section.Start + 1; i < section.End; i++)
            {
                var m = FilenameRegex.Match(lines[i]);
                if (!m.Success) continue;
                result[section.Name] = m.Groups["val"].Value.Trim();
                break;
            }
        }
        return result;
    }

    public static string? FindTexFxTransparencyTarget(IEnumerable<IReadOnlyList<string>> files)
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var lines in files)
        {
            foreach (var section in GetSections(lines))
            {
                if (!section.Name.Contains("commandlist", StringComparison.OrdinalIgnoreCase)) continue;
                if (!TexFxSectionRegex.IsMatch(section.Name)) continue;
                found.Add(section.Name);
            }
        }
        if (found.Count == 0) return null;
        foreach (var preferred in new[] { ".1", ".0", "" })
        {
            var hit = found.FirstOrDefault(n => n.EndsWith("Transparency" + preferred, StringComparison.OrdinalIgnoreCase));
            if (hit != null) return hit;
        }
        return found.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).First();
    }

    public static (List<string> Lines, List<CompatEdit> Edits) Apply(
        IReadOnlyList<string> lines,
        bool applyFaceFix,
        bool addTexFxRun,
        string? texFxTarget)
    {
        var edits = new List<CompatEdit>();
        var sections = GetSections(lines);
        if (sections.Count == 0) return (lines.ToList(), edits);
        var resources = CollectResourceFiles(lines);
        var output = new List<string>(lines.Count + 4);
        var cursor = 0;

        foreach (var section in sections)
        {
            for (; cursor < section.Start && cursor < lines.Count; cursor++) output.Add(lines[cursor]);

            var isTextureOverride = section.Name.Contains("textureoverride", StringComparison.OrdinalIgnoreCase);
            var hasThis = false;
            var hasTexFxRun = false;
            var faceIndex = -1;
            var faceValue = "";
            var ps69Index = -1;
            var ps69Value = "";
            var orFixRunIndex = -1;

            for (var i = section.Start + 1; i < section.End; i++)
            {
                var line = lines[i];
                if (PsT0Regex.IsMatch(line))
                {
                    var value = PsT0Regex.Match(line).Groups["val"].Value.Trim();
                    if (faceIndex < 0 && IsFaceDiffuseResource(value))
                    {
                        faceIndex = i;
                        faceValue = value;
                    }
                }

                var ps69 = PsT69Regex.Match(line);
                if (ps69.Success)
                {
                    ps69Index = i;
                    ps69Value = ps69.Groups["val"].Value.Trim();
                }

                if (ThisRegex.IsMatch(line)) hasThis = true;
                var run = IniFixRules.RunValue(line);
                if (run == null) continue;
                if (run.IndexOf(TexFxRunPrefix, StringComparison.OrdinalIgnoreCase) >= 0) hasTexFxRun = true;
                if (orFixRunIndex < 0 && IniFixRules.IsOrFixFamily(run)) orFixRunIndex = i;
            }

            var replaceFace = -1;
            if (isTextureOverride && faceIndex >= 0 && !hasThis)
            {
                if (applyFaceFix)
                {
                    replaceFace = faceIndex;
                    edits.Add(new CompatEdit(CompatEditKind.FaceFixed, faceIndex, section.Name, faceValue));
                }
                else
                {
                    edits.Add(new CompatEdit(CompatEditKind.FaceRisk, faceIndex, section.Name, faceValue));
                }
            }

            var insertIndex = -1;
            if (isTextureOverride && ps69Index >= 0 && !hasTexFxRun &&
                IsTexFxResource(ps69Value, resources))
            {
                if (texFxTarget == null)
                {
                    edits.Add(new CompatEdit(CompatEditKind.TexFxLibraryMissing, ps69Index, section.Name, ps69Value));
                }
                else if (addTexFxRun)
                {
                    insertIndex = orFixRunIndex >= 0 ? orFixRunIndex : ps69Index + 1;
                    edits.Add(new CompatEdit(CompatEditKind.TexFxRunAdded, ps69Index, section.Name, texFxTarget));
                }
            }

            for (var i = section.Start; i < section.End; i++)
            {
                if (i == insertIndex)
                    output.Add($"{IndentOf(lines[ps69Index])}run = {texFxTarget}");
                if (i == replaceFace)
                {
                    output.Add($"{IndentOf(lines[i])}this = {faceValue}");
                    continue;
                }
                output.Add(lines[i]);
            }
            if (insertIndex == section.End)
                output.Add($"{IndentOf(lines[ps69Index])}run = {texFxTarget}");

            cursor = section.End;
        }

        for (; cursor < lines.Count; cursor++) output.Add(lines[cursor]);

        var legacy = DetectLegacyNingguang(lines, sections);
        if (legacy != null) edits.Add(legacy);
        return (output, edits);
    }

    private static string IndentOf(string line)
    {
        var i = 0;
        while (i < line.Length && (line[i] == ' ' || line[i] == '\t')) i++;
        return line[..i];
    }

    private static CompatEdit? DetectLegacyNingguang(IReadOnlyList<string> lines, List<IniSectionSpan> sections)
    {
        var hasOverride = sections.Any(s => s.Name.Contains("Ningguang", StringComparison.OrdinalIgnoreCase));
        if (!hasOverride) return null;
        for (var i = 0; i < lines.Count; i++)
        {
            var m = FilenameRegex.Match(lines[i]);
            if (!m.Success) continue;
            if (!m.Groups["val"].Value.Contains("NingguangBlend.buf", StringComparison.OrdinalIgnoreCase)) continue;
            return new CompatEdit(CompatEditKind.LegacyNingguang, i, "Ningguang", m.Groups["val"].Value.Trim());
        }
        return null;
    }
}
