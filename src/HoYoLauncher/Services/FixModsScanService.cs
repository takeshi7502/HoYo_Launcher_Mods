using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using HoYoLauncherModsWinUI.Models;
using HoYoLauncherModsWinUI.Services;
using SlotBlock = HoYoLauncherModsWinUI.Services.IniFixRules.SlotBlock;
using SlotLine = HoYoLauncherModsWinUI.Services.IniFixRules.SlotLine;
using SubBlock = HoYoLauncherModsWinUI.Services.IniFixRules.SubBlock;
using TexKind = HoYoLauncherModsWinUI.Services.IniFixRules.TexKind;
namespace HoYoLauncherModsWinUI.Services;
public class FixModsScanService
{
    private static readonly Regex PsTRegex = IniFixRules.PsTRegex;
    private static readonly Regex GimiRegex =
        new(@"^(?<indent>[ \t]*)Resource\\GIMI\\(?<kind>LightMap|NormalMap|Diffuse)(?<sep>[ \t]*=[ \t]*)ref[ \t]+(?<val>\S.*?)[ \t]*$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex RunRegex = IniFixRules.RunRegex;
    private static readonly Regex SectionHeaderRegex = IniFixRules.SectionHeaderRegex;
    private static readonly Regex DrawRegex =
        new(@"^[ \t]*(draw|drawindexed)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex VariantSuffixRegex =
        new(@"(?:[._\-]?\d+)+$", RegexOptions.Compiled);
    private static readonly Regex NormalMapKindRegex =
        new(@"NormalMap[A-Za-z0-9_]{0,3}$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex LightMapKindRegex =
        new(@"LightMap[A-Za-z0-9_]{0,3}$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex DiffuseKindRegex =
        new(@"Diffuse[A-Za-z0-9_]{0,3}$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private const string OrFixRunTarget = IniFixRules.OrFixRunTarget;
    private const string NnFixRunTarget = IniFixRules.NnFixRunTarget;
    private const string GimiRunTarget = IniFixRules.GimiRunTarget;
    private static readonly string[] LegacyShaderFixSections =
    {
        "ShaderRegexCharReflection", "ShaderRegexCharOutline",
        "CommandListReflectionTexture", "CommandListOutline"
    };
    private readonly List<ScannedFile> _scanned = new();
    private sealed class ScannedFile
    {
        public string Path = "";
        public string ModName = "";
        public string Hash = "";
    }
    private sealed class ParsedFile
    {
        public string Path = "";
        public string ModName = "";
        public List<string> Lines = new();
        public string Hash = "";
    }
    private sealed class FileContext
    {
        public string FilePath = "";
        public string ModName = "";
        public IReadOnlyDictionary<string, ModFixAction>? Actions;
        public ModFixOptions Options = new();
        public HashSet<string> OptedInSections = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> MergedSections = new(StringComparer.OrdinalIgnoreCase);
        public string? TexFxTransparencyTarget;
        public int FaceLinesReplaced;
        public List<ModIniIssue> Issues = new();
    }
    public FixModsScanResult ScanMods(string modsPath) => ScanMods(modsPath, null);
    public FixModsScanResult ScanMods(string modsPath, IEnumerable<string>? scanRootDirs,
        IReadOnlyDictionary<string, ModFixAction>? sectionActions = null, ModFixOptions? options = null)
    {
        _scanned.Clear();
        var result = new FixModsScanResult();
        var roots = scanRootDirs?.Where(Directory.Exists).ToList();
        if (roots == null || roots.Count == 0)
        {
            if (string.IsNullOrWhiteSpace(modsPath) || !Directory.Exists(modsPath))
                return result;
            roots = new List<string> { modsPath };
        }
        List<string> files;
        try
        {
            files = roots
                .SelectMany(root => Directory.EnumerateFiles(root, "*.ini", SearchOption.AllDirectories))
                .Select(ResolveRealPath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch { return result; }
        var opts = options ?? new ModFixOptions();
        var parsed = new List<ParsedFile>();
        foreach (var file in files)
        {
            var fileName = Path.GetFileName(file);
            if (string.Equals(fileName, "ORFix.ini", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(fileName, "ORFixAPI.ini", StringComparison.OrdinalIgnoreCase))
                continue;
            IniTextFile content;
            try { content = IniTextFile.Load(file); }
            catch (Exception ex)
            {
                result.Errors.Add(Loc.Tf("{0}: không đọc được file ({1})", Path.GetFileName(file), ex.Message));
                continue;
            }
            var lines = content.SplitLines();
            if (lines.Count == 0) continue;
            parsed.Add(new ParsedFile
            {
                Path = file,
                ModName = GetModNameFromPath(modsPath, file),
                Lines = lines,
                Hash = ComputeHash(content.Text)
            });
        }
        var (globalOptIn, mergedSections) = ComputeGlobalOptIn(parsed);
        var texFxTarget = ModCompatRules.FindTexFxTransparencyTarget(parsed.Select(p => (IReadOnlyList<string>)p.Lines));
        foreach (var pf in parsed)
        {
            var ctx = new FileContext
            {
                FilePath = pf.Path,
                ModName = pf.ModName,
                Actions = sectionActions,
                Options = opts,
                OptedInSections = globalOptIn,
                MergedSections = mergedSections,
                TexFxTransparencyTarget = texFxTarget
            };
            var (newLines, issues) = ProcessLines(ctx, pf.Lines);
            var legacy = DetectLegacyShaderFix(pf.Lines);
            if (legacy.HasValue)
            {
                issues.Add(new ModIniIssue
                {
                    FilePath = pf.Path,
                    ModName = pf.ModName,
                    LineNumber = legacy.Value.Line,
                    Description = legacy.Value.Text
                });
            }
            var sections = CollectSections(pf.Lines, pf.Path, pf.ModName, issues, opts.AddMissingOrFix, globalOptIn);
            result.Sections.AddRange(sections);
            if (issues.Count > 0)
            {
                result.Issues.AddRange(issues);
                result.FilesNeedingFix.Add(pf.Path);
            }
            if (issues.Count > 0 || sections.Count > 0)
                _scanned.Add(new ScannedFile { Path = pf.Path, ModName = pf.ModName, Hash = pf.Hash });
        }
        return result;
    }
    private static string ResolveRealPath(string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            var info = new FileInfo(full);
            if (info.Exists && info.LinkTarget != null)
            {
                var resolved = info.ResolveLinkTarget(true)?.FullName;
                if (!string.IsNullOrEmpty(resolved)) return resolved;
            }
            return full;
        }
        catch { return path; }
    }
    private static string ComputeHash(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        return Convert.ToHexString(SHA256.HashData(bytes));
    }
    private static (HashSet<string> OptedIn, HashSet<string> Merged) ComputeGlobalOptIn(List<ParsedFile> parsed)
    {
        var local = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var refs = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var pf in parsed)
        {
            foreach (var sec in ParseSections(pf.Lines))
            {
                var body = pf.Lines.Skip(sec.Start + 1).Take(sec.End - sec.Start - 1).ToList();
                var usesOrFix = body.Any(l =>
                    IniFixRules.IsTarget(IniFixRules.RunValue(l), OrFixRunTarget) ||
                    IniFixRules.IsTarget(IniFixRules.RunValue(l), NnFixRunTarget));
                if (!usesOrFix) continue;
                local.Add(sec.Name);
                if (!refs.TryGetValue(sec.Name, out var list))
                {
                    list = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    refs[sec.Name] = list;
                }
                foreach (var cmd in FindCommandListRefs(body)) list.Add(cmd);
            }
        }
        var global = new HashSet<string>(local, StringComparer.OrdinalIgnoreCase);
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (var kv in refs)
            {
                if (!global.Contains(kv.Key)) continue;
                foreach (var cmd in kv.Value)
                    if (global.Add(cmd)) changed = true;
            }
        }
        var merged = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in global)
            if (!local.Contains(name)) merged.Add(name);
        return (global, merged);
    }
    private static (int Line, string Text)? DetectLegacyShaderFix(List<string> lines)
    {
        foreach (var sec in ParseSections(lines))
        {
            var bare = sec.Name.Contains('\\') ? sec.Name[(sec.Name.LastIndexOf('\\') + 1)..] : sec.Name;
            foreach (var legacy in LegacyShaderFixSections)
            {
                if (!string.Equals(bare, legacy, StringComparison.OrdinalIgnoreCase)) continue;
                return (sec.Start + 1,
                    Loc.Tf("còn khối shader fix cũ của AGMG [{0}] — chồng lên ORFix, nên gỡ thủ công", sec.Name));
            }
        }
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].IndexOf("$CharacterIB", StringComparison.OrdinalIgnoreCase) < 0) continue;
            return (i + 1,
                Loc.T("còn biến $CharacterIB (shader fix cũ của AGMG) — chồng lên ORFix, nên gỡ thủ công"));
        }
        return null;
    }
    public FixApplyResult ApplyFixes() => ApplyFixes(null, null);
    public FixApplyResult ApplyFixes(IReadOnlyDictionary<string, ModFixAction>? sectionActions, ModFixOptions? options)
    {
        var result = new FixApplyResult();
        var opts = options ?? new ModFixOptions();
        var loaded = new List<(ScannedFile File, IniTextFile Content, List<string> Lines)>();
        var parsed = new List<ParsedFile>();
        foreach (var sf in _scanned.ToList())
        {
            IniTextFile content;
            try
            {
                content = IniTextFile.Load(sf.Path);
            }
            catch (Exception ex)
            {
                result.Errors.Add(Loc.Tf("{0}: không đọc được file ({1})", sf.Path, ex.Message));
                result.SkippedFiles.Add(sf.Path);
                continue;
            }
            if (ComputeHash(content.Text) != sf.Hash)
                result.ChangedSinceScan.Add(sf.Path);
            var lines = content.SplitLines();
            if (lines.Count == 0) continue;
            loaded.Add((sf, content, lines));
            parsed.Add(new ParsedFile { Path = sf.Path, ModName = sf.ModName, Lines = lines, Hash = sf.Hash });
        }
        var (globalOptIn, mergedSections) = ComputeGlobalOptIn(parsed);
        var texFxTarget = ModCompatRules.FindTexFxTransparencyTarget(parsed.Select(p => (IReadOnlyList<string>)p.Lines));
        foreach (var item in loaded)
        {
            var sf = item.File;
            var content = item.Content;
            var lines = item.Lines;
            var ctx = new FileContext
            {
                FilePath = sf.Path,
                ModName = sf.ModName,
                Actions = sectionActions,
                Options = opts,
                OptedInSections = globalOptIn,
                MergedSections = mergedSections,
                TexFxTransparencyTarget = texFxTarget
            };
            List<string> newLines;
            try
            {
                var (processed, _) = ProcessLines(ctx, lines);
                newLines = processed;
            }
            catch (Exception ex)
            {
                result.Errors.Add(Loc.Tf("{0}: lỗi khi xử lý ({1})", sf.Path, ex.Message));
                result.SkippedFiles.Add(sf.Path);
                continue;
            }
            if (newLines.Count == lines.Count && newLines.SequenceEqual(lines))
                continue;
            var validation = IniFixValidator.Validate(lines, newLines, ctx.FaceLinesReplaced);
            if (validation.Count > 0)
            {
                result.Errors.Add(Loc.Tf("{0}: bỏ qua vì nội dung sau sửa không hợp lệ — {1}",
                    Path.GetFileName(sf.Path), string.Join("; ", validation)));
                result.SkippedFiles.Add(sf.Path);
                continue;
            }
            try
            {
                var backupPath = sf.Path + ".bak";
                if (!File.Exists(backupPath)) File.Copy(sf.Path, backupPath);
                var bytes = content.ToBytes(content.JoinLines(newLines));
                WriteAtomic(sf.Path, bytes);
                result.FixedFiles.Add(sf.Path);
            }
            catch (Exception ex)
            {
                result.Errors.Add(Loc.Tf("{0}: không ghi được file ({1})", sf.Path, ex.Message));
                result.SkippedFiles.Add(sf.Path);
            }
        }
        _scanned.Clear();
        return result;
    }
    private static void WriteAtomic(string path, byte[] bytes)
    {
        var tmp = path + ".tmp";
        File.WriteAllBytes(tmp, bytes);
        File.Move(tmp, path, overwrite: true);
    }
    private static string GetModNameFromPath(string modsPath, string filePath)
    {
        try
        {
            var rel = Path.GetRelativePath(modsPath, filePath);
            var firstSegment = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).FirstOrDefault();
            return string.IsNullOrEmpty(firstSegment) ? Path.GetFileName(filePath) : firstSegment;
        }
        catch { return Path.GetFileName(filePath); }
    }
    private static TexKind ClassifyKind(string val)
    {
        var baseName = VariantSuffixRegex.Replace(val, "");
        if (NormalMapKindRegex.IsMatch(baseName)) return TexKind.NormalMap;
        if (LightMapKindRegex.IsMatch(baseName)) return TexKind.LightMap;
        if (DiffuseKindRegex.IsMatch(baseName)) return TexKind.Diffuse;
        return TexKind.Other;
    }
    private static bool IsOrFixFamilyRun(string line)
    {
        var value = IniFixRules.RunValue(line);
        return IniFixRules.IsOrFixFamily(value);
    }
    private static bool IsBlank(string line) => IniFixRules.IsBlank(line);
    private static bool IsComment(string line) => IniFixRules.IsComment(line);
    private static List<int> ConsecutiveRuns(List<string> lines, int firstRunIdx)
    {
        var result = new List<int>();
        for (var k = firstRunIdx; k < lines.Count; k++)
        {
            if (IsBlank(lines[k]) || IsComment(lines[k])) continue;
            if (!IsRunLine(lines[k])) break;
            result.Add(k);
        }
        return result;
    }
    private static bool IsFaceSection(string? sectionName) =>
        !string.IsNullOrEmpty(sectionName) && IniFixRules.IsPascalToken(sectionName, "Face");
    private static bool IsRunLine(string line) => RunRegex.Match(line).Success;
    private static bool IsRunLineTarget(string line, string target)
    {
        var value = IniFixRules.RunValue(line);
        return IniFixRules.IsTarget(value, target);
    }
    private sealed record RunScan(bool Covered, int CoveredIdx, int InsertIdx);
    private static RunScan ScanForRun(List<string> lines, int blockEnd)
    {
        var relDepth = 0;
        var branchChanged = false;
        var exited = false;
        var insertIdx = -1;
        var floorIdx = blockEnd;
        var nestedRunIdx = -1;
        var j = blockEnd;
        while (j < lines.Count)
        {
            var line = lines[j];
            if (IsBlank(line)) { j++; continue; }
            if (SectionHeaderRegex.Match(line).Success) break;
            var flow = IniFixRules.ClassifyFlow(line);
            if (flow == IniFixRules.FlowKind.If)
            {
                relDepth++;
                j++;
                continue;
            }
            if (flow == IniFixRules.FlowKind.ElseIf || flow == IniFixRules.FlowKind.Else)
            {
                if (relDepth == 0 && !exited)
                {
                    if (insertIdx < 0) insertIdx = j;
                    branchChanged = true;
                }
                j++;
                continue;
            }
            if (flow == IniFixRules.FlowKind.EndIf)
            {
                if (relDepth == 0)
                {
                    if (insertIdx < 0) insertIdx = j;
                    exited = true;
                    j++;
                    continue;
                }
                relDepth--;
                j++;
                continue;
            }
            if (RunRegex.Match(line).Success)
            {
                if (exited) return new RunScan(true, j, insertIdx);
                if (!branchChanged && relDepth == 0) return new RunScan(true, j, insertIdx);
                if (!branchChanged && relDepth > 0)
                {
                    if (nestedRunIdx < 0) nestedRunIdx = j;
                }
                j++;
                continue;
            }
            if (relDepth == 0 && !branchChanged && !exited &&
                (DrawRegex.Match(line).Success || PsTRegex.Match(line).Success || GimiRegex.Match(line).Success))
            {
                if (insertIdx < 0) insertIdx = j;
                break;
            }
            j++;
        }
        if (nestedRunIdx >= 0)
            return new RunScan(true, nestedRunIdx, insertIdx >= 0 ? insertIdx : floorIdx);
        return new RunScan(false, -1, insertIdx >= 0 ? insertIdx : floorIdx);
    }
    private static List<SlotBlock> CollectSlotBlocks(List<string> lines) => IniFixRules.CollectSlotBlocks(lines);
    private static List<SubBlock> SplitSubBlocks(SlotBlock block) => IniFixRules.SplitSubBlocks(block);
    private static (List<string> NewLines, List<ModIniIssue> Issues) ProcessLines(FileContext ctx, List<string> lines)
    {
        var opts = ctx.Options;
        var issues = ctx.Issues;
        var actionMap = ctx.Actions == null || ctx.Actions.Count == 0
            ? null
            : new Dictionary<string, ModFixAction>(ctx.Actions, StringComparer.OrdinalIgnoreCase);
        var renameSlot = opts.RenamePsT69 ? opts.NormalizePsT69Slot() : null;
        var work = renameSlot != null
            ? RenamePsT69Lines(lines, renameSlot, issues, ctx.FilePath, ctx.ModName)
            : lines;
        var mirrors = new List<(string Cmd, string Src)>();
        if (opts.MirrorToCommandLists && actionMap != null)
            actionMap = PropagateForcedTargets(work, actionMap, mirrors);
        var result = new List<string>();
        var blocks = CollectSlotBlocks(work);
        var blockByStart = new Dictionary<int, SlotBlock>();
        foreach (var block in blocks) blockByStart[block.Start] = block;
        var sections = ParseSections(work);
        var sectionOf = new Dictionary<int, IniSectionRange>();
        foreach (var sec in sections)
            for (var k = sec.Start; k < sec.End; k++) sectionOf[k] = sec;
        var i = 0;
        string? currentSection = null;
        var currentAction = ModFixAction.Auto;
        while (i < work.Count)
        {
            var sectionMatch = SectionHeaderRegex.Match(work[i]);
            if (sectionMatch.Success)
            {
                currentSection = sectionMatch.Groups["name"].Value;
                currentAction = ActionFor(actionMap, currentSection);
                if (currentAction == ModFixAction.Skip || currentAction == ModFixAction.Remove)
                {
                    var (kept, removedRuns, next) = CopySectionWhole(
                        work, i, currentAction == ModFixAction.Remove);
                    result.AddRange(kept);
                    if (removedRuns > 0)
                        issues.Add(new ModIniIssue
                        {
                            FilePath = ctx.FilePath,
                            ModName = ctx.ModName,
                            LineNumber = i + 1,
                            Description = Loc.Tf("[{0}] xoá {1} dòng run ORFix/NNFix theo lựa chọn thủ công", currentSection, removedRuns)
                        });
                    i = next;
                    continue;
                }
                result.Add(work[i]);
                i++;
                continue;
            }
            if (blockByStart.TryGetValue(i, out var block))
            {
                i = ProcessSlotBlock(ctx, work, block, result, currentSection, currentAction, sectionOf);
                continue;
            }
            if (TryMatchGimiRun(work, i, out var gimiBlock, out var gimiEnd))
            {
                var kinds = gimiBlock.Select(b => b.Kind).ToList();
                var isGimi = (gimiBlock.Count == 2 || gimiBlock.Count == 3) && kinds.Distinct().Count() == kinds.Count;
                if (isGimi)
                {
                    var runIndent = gimiBlock[0].Indent;
                    var runScan = ScanForRun(work, gimiEnd);
                    if (runScan.Covered)
                    {
                        result.AddRange(gimiBlock.Select(b => b.RawLine));
                        for (var s = gimiEnd; s <= runScan.CoveredIdx; s++) result.Add(work[s]);
                        i = runScan.CoveredIdx + 1;
                        continue;
                    }
                    issues.Add(new ModIniIssue
                    {
                        FilePath = ctx.FilePath,
                        ModName = ctx.ModName,
                        LineNumber = i + 1,
                        Description = Loc.Tf("thiếu dòng run = {0} — đã thêm", GimiRunTarget)
                    });
                    result.AddRange(gimiBlock.Select(b => b.RawLine));
                    result.Add($"{runIndent}run = {GimiRunTarget}");
                    i = gimiEnd;
                    continue;
                }
                result.AddRange(gimiBlock.Select(b => b.RawLine));
                i = gimiEnd;
                continue;
            }
            result.Add(work[i]);
            i++;
        }
        PrefixMirrorIssues(issues, work, mirrors);
        if (!ModCompatRules.IsGlobalLibraryFile(ctx.FilePath))
        {
            var (compat, edits) = ModCompatRules.Apply(result, opts.ApplyFaceFix,
                opts.AddTexFxTransparencyRun, ctx.TexFxTransparencyTarget);
            result = compat;
            foreach (var edit in edits)
            {
                issues.Add(new ModIniIssue
                {
                    FilePath = ctx.FilePath,
                    ModName = ctx.ModName,
                    LineNumber = edit.LineIndex + 1,
                    Description = DescribeCompat(edit)
                });
                if (edit.Kind == CompatEditKind.FaceFixed) ctx.FaceLinesReplaced++;
            }
        }
        return (result, issues);
    }

    private static string DescribeCompat(CompatEdit edit) => edit.Kind switch
    {
        CompatEditKind.FaceFixed => Loc.Tf(
            "[{0}] Face Fix: chuyển {1} từ ps-t0 sang this (lỗi mặt do ORFix không đọc được texture mặt)",
            edit.Section, edit.Value),
        CompatEditKind.FaceRisk => Loc.Tf(
            "[{0}] nghi lỗi mặt: {1} đang nằm ở ps-t0 — bật \"Face Fix\" nếu nhân vật mất makeup hoặc có vòng trắng ở mắt",
            edit.Section, edit.Value),
        CompatEditKind.TexFxRunAdded => Loc.Tf(
            "[{0}] thêm run = {1} cho resource TexFx", edit.Section, edit.Value),
        CompatEditKind.TexFxLibraryMissing => Loc.Tf(
            "[{0}] mod dùng TexFx ({1}) nhưng chưa thấy CommandList\\TexFx\\Transparency trong Mods — cài TexFx.ini rồi quét lại",
            edit.Section, edit.Value),
        CompatEditKind.LegacyNingguang => Loc.Tf(
            "mod Ningguang cũ dùng {0} (Blend 119) — cần migrate bằng ORFix Repair hoặc sửa tay, launcher không tự đổi blend",
            edit.Value),
        _ => Loc.Tf("[{0}] {1}", edit.Section, edit.Value)
    };
    private static int ProcessSlotBlock(FileContext ctx, List<string> work, SlotBlock block,
        List<string> result, string? currentSection, ModFixAction currentAction,
        Dictionary<int, IniSectionRange> sectionOf)
    {
        var subBlocks = SplitSubBlocks(block);
        var cursor = block.Start;
        foreach (var sub in subBlocks)
        {
            for (var k = cursor; k < sub.Start; k++) result.Add(work[k]);
            cursor = ProcessSubBlock(ctx, work, sub, result, currentSection, currentAction, sectionOf);
        }
        return cursor;
    }
    private static int ProcessSubBlock(FileContext ctx, List<string> work, SubBlock sub, List<string> result,
        string? currentSection, ModFixAction currentAction, Dictionary<int, IniSectionRange> sectionOf)
    {
        var opts = ctx.Options;
        var issues = ctx.Issues;
        var kinds = sub.Slots.Select(b => b.Kind).ToList();
        var hasNormal = kinds.Count(k => k == TexKind.NormalMap) == 1;
        var hasDiffuse = kinds.Count(k => k == TexKind.Diffuse) == 1;
        var hasLight = kinds.Count(k => k == TexKind.LightMap) == 1;
        var isOrFix = hasNormal && hasDiffuse && hasLight;
        var isNnFix = !isOrFix && hasDiffuse && hasLight;
        var forcedRunTarget = currentAction switch
        {
            ModFixAction.OrFix => OrFixRunTarget,
            ModFixAction.NnFix => NnFixRunTarget,
            _ => null
        };
        var sectionOptsIn = currentSection != null && ctx.OptedInSections.Contains(currentSection);
        var isFace = IsFaceSection(currentSection);
        if (isFace && forcedRunTarget == null)
        {
            if (isOrFix || isNnFix)
            {
                issues.Add(new ModIniIssue
                {
                    FilePath = ctx.FilePath,
                    ModName = ctx.ModName,
                    LineNumber = sub.Start + 1,
                    Description = Loc.T("section Face — không thêm ORFix/NNFix (nên chuyển sang API GIMI)")
                });
            }
            result.AddRange(BlockLines(work, sub));
            return sub.End;
        }
        if (forcedRunTarget == null && sectionOf.TryGetValue(sub.Start, out var faceSpan) &&
            ModCompatRules.SectionOverridesFaceDiffuse(work, faceSpan.Start, faceSpan.End))
        {
            result.AddRange(BlockLines(work, sub));
            return sub.End;
        }
        if (!sectionOptsIn && forcedRunTarget == null && !opts.AddMissingOrFix)
        {
            result.AddRange(BlockLines(work, sub));
            return sub.End;
        }
        if (!isOrFix && !isNnFix && forcedRunTarget == null)
        {
            result.AddRange(BlockLines(work, sub));
            return sub.End;
        }
        var requiredRunTarget = forcedRunTarget ?? (isOrFix ? OrFixRunTarget : NnFixRunTarget);
        var desiredOrder = forcedRunTarget == OrFixRunTarget
            ? new[] { TexKind.NormalMap, TexKind.Diffuse, TexKind.LightMap }
            : forcedRunTarget == NnFixRunTarget
                ? new[] { TexKind.Diffuse, TexKind.LightMap }
                : isOrFix
                    ? new[] { TexKind.NormalMap, TexKind.Diffuse, TexKind.LightMap }
                    : new[] { TexKind.Diffuse, TexKind.LightMap };
        var coreCount = kinds.Count(k => k != TexKind.Other);
        if (coreCount != desiredOrder.Length)
        {
            issues.Add(new ModIniIssue
            {
                FilePath = ctx.FilePath,
                ModName = ctx.ModName,
                LineNumber = sub.Start + 1,
                Description = forcedRunTarget != null
                    ? Loc.Tf("khối ps-t không đúng bộ texture của mục tiêu đã ép ({0} dòng) — giữ nguyên, không thêm lệnh run",
                        coreCount)
                    : Loc.Tf("khối ps-t có {0} dòng texture lõi — không đủ điều kiện ORFix/NNFix", coreCount)
            });
            result.AddRange(BlockLines(work, sub));
            return sub.End;
        }
        var rewrite = BuildSlotRewrite(work, sub, desiredOrder, sectionOf, out var rewriteBlocked, out var rewriteNote);
        if (rewriteBlocked)
        {
            issues.Add(new ModIniIssue
            {
                FilePath = ctx.FilePath,
                ModName = ctx.ModName,
                LineNumber = sub.Start + 1,
                Description = rewriteNote
            });
            result.AddRange(BlockLines(work, sub));
            return sub.End;
        }
        var reordered = false;
        for (var k = 0; k < sub.SlotIndices.Count && !reordered; k++)
        {
            var pos = sub.SlotIndices[k] - sub.Start;
            if (pos < 0 || pos >= rewrite.Count) continue;
            if (!string.Equals(rewrite[pos], work[sub.SlotIndices[k]], StringComparison.Ordinal))
                reordered = true;
        }
        var fixedSuffix = opts.AddMissingOrFix ? " — đã sắp lại" : "";
        var addedSuffix = opts.AddMissingOrFix ? " — đã thêm" : "";
        var mergedTag = ctx.MergedSections.Contains(currentSection ?? "")
            ? Loc.T(" (mod gộp: TextureOverride gọi tới CommandList này)")
            : "";
        var runScan = ScanForRun(work, sub.End);
        var runGroup = runScan.Covered ? ConsecutiveRuns(work, runScan.CoveredIdx) : new List<int>();
        var groupEnd = runGroup.Count > 0 ? runGroup[^1] : -1;
        var hasRequiredRun = runGroup.Any(k => IsRunLineTarget(work[k], requiredRunTarget));
        var familyRunIdx = runGroup.FirstOrDefault(
            k => IsOrFixFamilyRun(work[k]) && !IsRunLineTarget(work[k], requiredRunTarget), -1);
        if (hasRequiredRun)
        {
            if (reordered)
            {
                issues.Add(new ModIniIssue
                {
                    FilePath = ctx.FilePath,
                    ModName = ctx.ModName,
                    LineNumber = sub.Start + 1,
                    Description = (isOrFix
                        ? "thứ tự ps-t0/1/2 chưa đúng NormalMap/Diffuse/LightMap cho ORFix"
                        : "thứ tự ps-t0/1 chưa đúng Diffuse/LightMap cho NNFix") + fixedSuffix + mergedTag
                });
            }
            result.AddRange(rewrite);
            for (var s = sub.End; s <= groupEnd; s++) result.Add(work[s]);
            return groupEnd + 1;
        }
        if (familyRunIdx >= 0)
        {
            if (opts.KeepRunsInPlace)
            {
                var oldTarget = IniFixRules.RunValue(work[familyRunIdx]) ?? "";
                result.AddRange(rewrite);
                for (var s = sub.End; s < familyRunIdx; s++) result.Add(work[s]);
                result.Add(RewriteRunLine(work[familyRunIdx], requiredRunTarget));
                issues.Add(new ModIniIssue
                {
                    FilePath = ctx.FilePath,
                    ModName = ctx.ModName,
                    LineNumber = sub.Start + 1,
                    Description = Loc.Tf("đã đổi tại chỗ dòng run \"{0}\" sang {1} (giữ nguyên vị trí)", oldTarget, requiredRunTarget) + mergedTag
                });
                return familyRunIdx + 1;
            }
            issues.Add(new ModIniIssue
            {
                FilePath = ctx.FilePath,
                ModName = ctx.ModName,
                LineNumber = sub.Start + 1,
                Description = Loc.Tf("khối ps-t có dòng run khác loại ({0}) — đã bỏ qua khối này, bật tuỳ chọn \"giữ nguyên vị trí\" để sửa tại chỗ",
                    IniFixRules.RunValue(work[familyRunIdx]) ?? "")
            });
            result.AddRange(BlockLines(work, sub));
            for (var s = sub.End; s <= groupEnd; s++) result.Add(work[s]);
            return groupEnd + 1;
        }
        var problems = new List<string>();
        if (reordered)
            problems.Add((isOrFix
                ? "thứ tự ps-t0/1/2 chưa đúng NormalMap/Diffuse/LightMap cho ORFix"
                : "thứ tự ps-t0/1 chưa đúng Diffuse/LightMap cho NNFix") + fixedSuffix);
        problems.Add(Loc.Tf("thiếu dòng run = {0}{1}", requiredRunTarget, addedSuffix) + mergedTag);
        issues.Add(new ModIniIssue
        {
            FilePath = ctx.FilePath,
            ModName = ctx.ModName,
            LineNumber = sub.Start + 1,
            Description = string.Join("; ", problems)
        });
        var runIndent = sub.Slots[0].Indent;
        result.AddRange(rewrite);
        if (groupEnd >= sub.End)
        {
            for (var s = sub.End; s <= groupEnd; s++) result.Add(work[s]);
            result.Add($"{runIndent}run = {requiredRunTarget}");
            return groupEnd + 1;
        }
        result.Add($"{runIndent}run = {requiredRunTarget}");
        return sub.End;
    }
    private static List<string> BuildSlotRewrite(List<string> work, SubBlock sub, TexKind[] desiredOrder,
        Dictionary<int, IniSectionRange> sectionOf, out bool blocked, out string note)
    {
        blocked = false;
        note = "";
        var original = BlockLines(work, sub);
        var coreIndexes = new List<int>();
        var otherIndexes = new List<int>();
        for (var k = 0; k < sub.Slots.Count; k++)
        {
            if (sub.Slots[k].Kind == TexKind.Other) otherIndexes.Add(k);
            else coreIndexes.Add(k);
        }
        coreIndexes.Sort((a, b) => sub.Slots[a].SlotNumber.CompareTo(sub.Slots[b].SlotNumber));
        var desiredCore = new List<int>();
        foreach (var kind in desiredOrder)
        {
            var found = -1;
            for (var k = 0; k < coreIndexes.Count; k++)
            {
                if (sub.Slots[coreIndexes[k]].Kind != kind) continue;
                found = coreIndexes[k];
                break;
            }
            if (found < 0)
            {
                blocked = true;
                note = Loc.T("khối ps-t không khớp bộ texture chuẩn — giữ nguyên thứ tự slot");
                return original;
            }
            desiredCore.Add(found);
        }
        if (desiredCore.Count != coreIndexes.Count)
        {
            blocked = true;
            note = Loc.T("khối ps-t có nhiều dòng cùng loại texture — không sắp lại thứ tự slot");
            return original;
        }
        var targetSlots = desiredOrder.Length;
        var alreadyOk = true;
        for (var k = 0; k < coreIndexes.Count; k++)
        {
            if (coreIndexes[k] != desiredCore[k]) { alreadyOk = false; break; }
            if (sub.Slots[coreIndexes[k]].SlotNumber != k) { alreadyOk = false; break; }
        }
        if (alreadyOk)
        {
            foreach (var oi in otherIndexes)
            {
                if (sub.Slots[oi].SlotNumber < targetSlots) { alreadyOk = false; break; }
            }
        }
        if (alreadyOk)
            return original;
        foreach (var ci in coreIndexes)
        {
            if (sub.Slots[ci].SlotNumber > 2)
            {
                blocked = true;
                note = Loc.T("thứ tự ps-t chưa đúng chuẩn nhưng khối dùng slot từ ps-t3 trở lên — không tự sắp lại để tránh hỏng mod, cần xem tay");
                return original;
            }
        }
        foreach (var oi in otherIndexes)
        {
            if (sub.Slots[oi].SlotNumber >= targetSlots) continue;
            blocked = true;
            note = Loc.Tf("khối ps-t dùng chung slot ps-t{0} với texture khác — không sắp lại thứ tự slot", sub.Slots[oi].SlotNumber);
            return original;
        }
        if (!sectionOf.TryGetValue(sub.Start, out var section))
        {
            blocked = true;
            note = Loc.T("không xác định được section của khối ps-t — không sắp lại thứ tự slot");
            return original;
        }
        var branchKeys = ComputeBranchKeys(work, section.Start, section.End);
        var blockKey = branchKeys.TryGetValue(sub.Start, out var bk) ? bk : "";
        for (var k = section.Start; k < section.End; k++)
        {
            if (k >= sub.Start && k < sub.End) continue;
            var m = PsTRegex.Match(work[k]);
            if (!m.Success) continue;
            var num = int.Parse(m.Groups["num"].Value);
            if (num >= targetSlots) continue;
            var key = branchKeys.TryGetValue(k, out var otherKey) ? otherKey : "";
            if (!string.Equals(key, blockKey, StringComparison.Ordinal)) continue;
            blocked = true;
            note = Loc.Tf("khối ps-t dùng chung slot ps-t{0} với dòng ps-t khác trong cùng section — không sắp lại thứ tự slot", num);
            return original;
        }
        var assigned = new Dictionary<int, string>();
        for (var k = 0; k < coreIndexes.Count; k++)
        {
            var slot = sub.Slots[desiredCore[k]];
            assigned[sub.SlotIndices[coreIndexes[k]]] = $"{slot.Indent}ps-t{k}{slot.Sep}{slot.Value}";
        }
        var rewritten = new List<string>(original.Count);
        for (var k = sub.Start; k < sub.End; k++)
            rewritten.Add(assigned.TryGetValue(k, out var text) ? text : work[k]);
        return rewritten;
    }
    private static List<string> BlockLines(List<string> work, SubBlock sub)
    {
        var result = new List<string>(sub.End - sub.Start);
        for (var k = sub.Start; k < sub.End; k++) result.Add(work[k]);
        return result;
    }
    private static Dictionary<int, string> ComputeBranchKeys(List<string> lines, int start, int end)
    {
        var result = new Dictionary<int, string>();
        var stack = new List<int>();
        for (var i = start; i < end; i++)
        {
            result[i] = string.Join(",", stack);
            switch (IniFixRules.ClassifyFlow(lines[i]))
            {
                case IniFixRules.FlowKind.If:
                    stack.Add(0);
                    break;
                case IniFixRules.FlowKind.ElseIf:
                case IniFixRules.FlowKind.Else:
                    if (stack.Count > 0) stack[^1]++;
                    break;
                case IniFixRules.FlowKind.EndIf:
                    if (stack.Count > 0) stack.RemoveAt(stack.Count - 1);
                    break;
            }
        }
        return result;
    }
    private static ModFixAction ActionFor(Dictionary<string, ModFixAction>? map, string? section)
    {
        if (map == null || map.Count == 0 || string.IsNullOrEmpty(section)) return ModFixAction.Auto;
        return map.TryGetValue(section, out var action) ? action : ModFixAction.Auto;
    }
    private static bool IsTextureOverrideSection(string name) =>
        name.StartsWith("TextureOverride", StringComparison.OrdinalIgnoreCase);
    private static bool IsCommandListSection(string name) =>
        name.StartsWith("CommandList", StringComparison.OrdinalIgnoreCase);
    private static string RewriteRunLine(string oldLine, string target)
    {
        var indent = oldLine[..(oldLine.Length - oldLine.TrimStart(' ', '\t').Length)];
        return $"{indent}run = {target}";
    }
    private static (List<string> Kept, int RemovedRuns, int NextIndex) CopySectionWhole(
        List<string> lines, int headerIdx, bool removeRuns)
    {
        var kept = new List<string> { lines[headerIdx] };
        var removed = 0;
        var i = headerIdx + 1;
        for (; i < lines.Count; i++)
        {
            if (SectionHeaderRegex.Match(lines[i]).Success) break;
            if (removeRuns && (IsRunLineTarget(lines[i], OrFixRunTarget) || IsRunLineTarget(lines[i], NnFixRunTarget)))
            {
                removed++;
                continue;
            }
            kept.Add(lines[i]);
        }
        return (kept, removed, i);
    }
    private sealed record IniSectionRange(string Name, int Start, int End);
    private static List<IniSectionRange> ParseSections(List<string> lines)
    {
        var result = new List<IniSectionRange>();
        string? name = null;
        var start = -1;
        for (var i = 0; i < lines.Count; i++)
        {
            var m = SectionHeaderRegex.Match(lines[i]);
            if (!m.Success) continue;
            if (name != null && start >= 0) result.Add(new IniSectionRange(name, start, i));
            name = m.Groups["name"].Value;
            start = i;
        }
        if (name != null && start >= 0) result.Add(new IniSectionRange(name, start, lines.Count));
        return result;
    }
    private static List<string> FindCommandListRefs(IEnumerable<string> body)
    {
        var refs = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in body)
        {
            var value = IniFixRules.RunValue(line);
            if (value == null) continue;
            if (!value.StartsWith("CommandList", StringComparison.OrdinalIgnoreCase)) continue;
            if (value.IndexOf(@"\global\ORFix\", StringComparison.OrdinalIgnoreCase) >= 0) continue;
            refs.Add(value);
        }
        return refs.ToList();
    }
    private static Dictionary<string, ModFixAction>? PropagateForcedTargets(List<string> lines,
        Dictionary<string, ModFixAction>? map, List<(string Cmd, string Src)> mirrors)
    {
        if (map == null || map.Count == 0) return map;
        var sections = ParseSections(lines);
        var byName = new Dictionary<string, IniSectionRange>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in sections) byName[s.Name] = s;
        var result = new Dictionary<string, ModFixAction>(map, StringComparer.OrdinalIgnoreCase);
        var changed = false;
        foreach (var src in sections)
        {
            if (!IsTextureOverrideSection(src.Name)) continue;
            var action = ActionFor(map, src.Name);
            if (action != ModFixAction.OrFix && action != ModFixAction.NnFix) continue;
            var body = lines.Skip(src.Start + 1).Take(src.End - src.Start - 1).ToList();
            foreach (var cmdName in FindCommandListRefs(body))
            {
                if (!byName.TryGetValue(cmdName, out var cmd)) continue;
                if (!IsCommandListSection(cmd.Name)) continue;
                if (ActionFor(map, cmd.Name) != ModFixAction.Auto) continue;
                if (result.ContainsKey(cmd.Name)) continue;
                result[cmd.Name] = action;
                mirrors.Add((cmd.Name, src.Name));
                changed = true;
            }
        }
        return changed ? result : map;
    }
    private static void PrefixMirrorIssues(List<ModIniIssue> issues, List<string> lines,
        List<(string Cmd, string Src)> mirrors)
    {
        if (mirrors.Count == 0) return;
        var sections = ParseSections(lines);
        foreach (var (cmd, src) in mirrors)
        {
            var sec = sections.FirstOrDefault(s => string.Equals(s.Name, cmd, StringComparison.OrdinalIgnoreCase));
            if (sec == null) continue;
            foreach (var iss in issues.Where(i =>
                         i.LineNumber >= sec.Start + 1 && i.LineNumber <= sec.End &&
                         !i.Description.StartsWith("[")))
                iss.Description = Loc.Tf("[{0}] nhân bản từ [{1}]: {2}", cmd, src, iss.Description);
        }
    }
    private static List<string> RenamePsT69Lines(List<string> lines, string slot, List<ModIniIssue> issues,
        string filePath, string modName)
    {
        if (string.Equals(slot, "ps-t69", StringComparison.OrdinalIgnoreCase)) return lines;
        var slotNumber = slot[4..];
        var outLines = new List<string>(lines.Count);
        var renamed = 0;
        var firstLine = -1;
        var sectionHasSlot = false;
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var header = SectionHeaderRegex.Match(line);
            if (header.Success)
            {
                sectionHasSlot = false;
                for (var j = i + 1; j < lines.Count && !SectionHeaderRegex.IsMatch(lines[j]); j++)
                {
                    var probe = PsTRegex.Match(lines[j]);
                    if (probe.Success && probe.Groups["num"].Value == slotNumber)
                    {
                        sectionHasSlot = true;
                        break;
                    }
                }
                outLines.Add(line);
                continue;
            }
            var ps = PsTRegex.Match(line);
            if (!ps.Success)
            {
                outLines.Add(line);
                continue;
            }
            if (ps.Groups["num"].Value == "69" && !sectionHasSlot)
            {
                outLines.Add($"{ps.Groups["indent"].Value}{slot}{ps.Groups["sep"].Value}{ps.Groups["val"].Value}");
                renamed++;
                if (firstLine < 0) firstLine = i;
            }
            else
            {
                outLines.Add(line);
            }
        }
        if (renamed > 0)
            issues.Add(new ModIniIssue
            {
                FilePath = filePath,
                ModName = modName,
                LineNumber = firstLine + 1,
                Description = Loc.Tf("đã đổi {0} dòng ps-t69 sang {1} (tuỳ chọn hiếm)", renamed, slot)
            });
        return outLines;
    }
    private static List<ModIniSection> CollectSections(List<string> lines, string filePath, string modName,
        List<ModIniIssue> issues, bool addMissingOrFix, HashSet<string> optedInSections)
    {
        var result = new List<ModIniSection>();
        var fileOptsIn = addMissingOrFix ||
            lines.Any(l => IsRunLineTarget(l, OrFixRunTarget) || IsRunLineTarget(l, NnFixRunTarget));
        foreach (var s in ParseSections(lines))
        {
            if (!IsTextureOverrideSection(s.Name) && !IsCommandListSection(s.Name)) continue;
            var body = lines.Skip(s.Start + 1).Take(s.End - s.Start - 1).ToList();
            var modeCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            var gimiCount = 0;
            var runCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var blockCount = 0;
            for (var i = 0; i < body.Count;)
            {
                if (TryMatchPsTRun(body, i, out var psBlock, out var psEnd))
                {
                    blockCount++;
                    var kinds = psBlock.Select(b => b.Kind).ToList();
                    var hasNormal = kinds.Count(k => k == TexKind.NormalMap) == 1;
                    var hasDiffuse = kinds.Count(k => k == TexKind.Diffuse) == 1;
                    var hasLight = kinds.Count(k => k == TexKind.LightMap) == 1;
                    var mode = (hasNormal && hasDiffuse && hasLight)
                        ? "3 dòng (NormalMap/Diffuse/LightMap)"
                        : (hasDiffuse && hasLight)
                            ? "2 dòng (Diffuse/LightMap)"
                            : "tùy chỉnh";
                    modeCounts[mode] = modeCounts.GetValueOrDefault(mode) + 1;
                    i = psEnd;
                    continue;
                }
                if (TryMatchGimiRun(body, i, out var gimiBlock, out var gimiEnd))
                {
                    var kinds = gimiBlock.Select(b => b.Kind).ToList();
                    if ((gimiBlock.Count == 2 || gimiBlock.Count == 3) && kinds.Distinct().Count() == kinds.Count)
                    {
                        gimiCount++;
                        blockCount++;
                    }
                    i = gimiEnd;
                    continue;
                }
                var run = RunRegex.Match(body[i]);
                if (run.Success)
                {
                    var target = run.Groups["val"].Value.Trim();
                    var label = string.Equals(target, OrFixRunTarget, StringComparison.OrdinalIgnoreCase) ? "ORFix"
                        : string.Equals(target, NnFixRunTarget, StringComparison.OrdinalIgnoreCase) ? "NNFix"
                        : string.Equals(target, GimiRunTarget, StringComparison.OrdinalIgnoreCase) ? "GIMI SetTextures"
                        : target;
                    runCounts[label] = runCounts.GetValueOrDefault(label) + 1;
                }
                i++;
            }
            var refs = FindCommandListRefs(body);
            if (blockCount == 0 && runCounts.Count == 0 && refs.Count == 0) continue;
            var modeText = string.Join(", ", modeCounts.Select(kv => Loc.Tf("{0} ×{1}", kv.Key, kv.Value)));
            if (gimiCount > 0) modeText = (modeText.Length > 0 ? modeText + ", " : "") + Loc.Tf("GIMI ×{0}", gimiCount);
            if (modeText.Length == 0) modeText = Loc.T("không có khối ps-t");
            var runsText = runCounts.Count == 0
                ? "chưa có dòng run"
                : string.Join(", ", runCounts.Select(kv => Loc.Tf("{0} ×{1}", kv.Key, kv.Value)));
            var suggested = new List<string>();
            if (modeCounts.ContainsKey("3 dòng (NormalMap/Diffuse/LightMap)")) suggested.Add("ORFix");
            if (modeCounts.ContainsKey("2 dòng (Diffuse/LightMap)")) suggested.Add("NNFix");
            if (gimiCount > 0) suggested.Add("GIMI SetTextures");
            var sectionOptsIn = fileOptsIn || optedInSections.Contains(s.Name);
            if (!sectionOptsIn)
                suggested = new List<string> { "không cần sửa (mod không dùng ORFix)" };
            else if (suggested.Count == 0)
                suggested.Add(blockCount > 0 ? "không rõ — giữ nguyên" : "không cần sửa");
            else if (IsFaceSection(s.Name) && !suggested.Contains("GIMI SetTextures"))
                suggested = new List<string> { "bỏ qua (section Face)" };
            result.Add(new ModIniSection
            {
                FilePath = filePath,
                ModName = modName,
                SectionName = s.Name,
                SectionKind = IsTextureOverrideSection(s.Name) ? "TextureOverride" : "CommandList",
                LineNumber = s.Start + 1,
                LineCount = s.End - s.Start,
                ModeText = modeText,
                RunsText = runsText,
                SuggestedText = string.Join(" + ", suggested),
                BlockCount = blockCount,
                HasIssues = issues.Any(i2 => i2.LineNumber >= s.Start + 1 && i2.LineNumber <= s.End)
            });
        }
        return result;
    }
    private static bool TryMatchPsTRun(List<string> lines, int startIdx, out List<SlotLine> block, out int endIdx)
    {
        block = new List<SlotLine>();
        var idx = startIdx;
        while (idx < lines.Count)
        {
            var m = PsTRegex.Match(lines[idx]);
            if (!m.Success) break;
            var val = m.Groups["val"].Value.Trim();
            block.Add(new SlotLine(lines[idx], m.Groups["indent"].Value, m.Groups["sep"].Value, val,
                ClassifyKind(val), int.Parse(m.Groups["num"].Value)));
            idx++;
        }
        endIdx = idx;
        return block.Count > 0;
    }
    private static bool TryMatchGimiRun(List<string> lines, int startIdx, out List<SlotLine> block, out int endIdx)
    {
        block = new List<SlotLine>();
        var idx = startIdx;
        while (idx < lines.Count)
        {
            var m = GimiRegex.Match(lines[idx]);
            if (!m.Success) break;
            var kind = m.Groups["kind"].Value.ToLowerInvariant() switch
            {
                "lightmap" => TexKind.LightMap,
                "normalmap" => TexKind.NormalMap,
                "diffuse" => TexKind.Diffuse,
                _ => TexKind.Other
            };
            block.Add(new SlotLine(lines[idx], m.Groups["indent"].Value, m.Groups["sep"].Value,
                m.Groups["val"].Value.Trim(), kind, 0));
            idx++;
        }
        endIdx = idx;
        return block.Count > 0;
    }
}
