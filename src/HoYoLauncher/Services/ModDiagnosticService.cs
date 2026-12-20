using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HoYoLauncherModsWinUI.Models;
using HoYoLauncherModsWinUI.Services;
namespace HoYoLauncherModsWinUI.Services;
public class ModDiagnosticService
{
    private static readonly Regex SectionRe = new(@"^\s*\[(?<name>[^\]]*)\]\s*$", RegexOptions.Compiled);
    private static readonly Regex KvRe = new(@"^\s*(?<key>[A-Za-z_][\w\.\-]*)\s*=\s*(?<val>.*?)\s*$", RegexOptions.Compiled);
    private static readonly Regex DrawIndexedRe =
        new(@"^(?<indent>[ \t]*)drawindexed[ \t]*=[ \t]*(?<idx>\d+)[ \t]*(?<sep>,)[ \t]*(?<vtx>\d+)[ \t]*(?:,|\s|$)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private readonly FixModsScanService _scan;
    public ModDiagnosticService(FixModsScanService scan) => _scan = scan;
    public record FixOutcome(bool Success, int FilesChanged, int DrawIndexedFixed, int IniFixed, string Message)
    {
        public static FixOutcome Fail(string message) => new(false, 0, 0, 0, message);
    }
    private static bool Wants(IReadOnlyCollection<DiagnosticCategory>? categories, DiagnosticCategory category) =>
        categories == null || categories.Count == 0 || categories.Contains(category);
    public ModDiagnosticReport Diagnose(string targetLabel, IEnumerable<string> modFolders,
        IEnumerable<string> enabledOtherFolders, IReadOnlyCollection<DiagnosticCategory>? categories = null)
    {
        var report = new ModDiagnosticReport { TargetLabel = targetLabel };
        var folders = modFolders.Where(Directory.Exists).Distinct().ToList();
        var others = enabledOtherFolders.Where(Directory.Exists).Distinct().ToList();
        var wantColor = Wants(categories, DiagnosticCategory.Color);
        var wantDeform = Wants(categories, DiagnosticCategory.Deformation);
        var wantGone = Wants(categories, DiagnosticCategory.Disappearing);
        var otherHashes = wantDeform && others.Count > 0
            ? BuildHashIndex(others)
            : new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var newestIni = DateTime.MinValue;
        var totalHashes = 0;
        var missingTextures = 0;
        var emptyTextures = 0;
        foreach (var folder in folders)
        {
            foreach (var file in EnumerateIniFiles(folder))
            {
                string text;
                try { text = File.ReadAllText(file); }
                catch { continue; }
                var newest = SafeLastWrite(file);
                if (newest > newestIni) newestIni = newest;
                var sections = ParseSections(text);
                var resources = CollectResources(sections);
                if (wantColor)
                    CheckColorIssues(report, file, sections, resources, ref missingTextures, ref emptyTextures);
                if (wantDeform)
                {
                    CheckGeometryIssues(report, file, sections, resources);
                    CheckHashConflicts(report, file, sections, otherHashes, ref totalHashes);
                }
            }
        }
        if (wantColor)
            CheckTextureConfigIssues(report, folders);
        if (!wantGone) { Deduplicate(report); return report; }
        report.Findings.Add(new DiagnosticFinding
        {
            Category = DiagnosticCategory.Disappearing,
            Severity = DiagnosticSeverity.Info,
            Title = Loc.T("Mod biến mất / nhân vật về dạng mặc định — 2 khả năng"),
            Details = folders.Count == 0
                ? "Chưa chọn mod nào để kiểm tra."
                : Loc.Tf("Mod vừa chọn khai báo {0} hash. Nếu hash đã cũ (mod làm trên bản game cũ) ", totalHashes) +
                  Loc.Tf("thì 3DMigoto không khớp draw call nào nên mod không hiện.\n") +
                  Loc.Tf("File .ini mới nhất trong mod: {0}.", (newestIni == DateTime.MinValue ? "—" : newestIni.ToString("dd/MM/yyyy HH:mm")))
        });
        report.Findings.Add(new DiagnosticFinding
        {
            Category = DiagnosticCategory.Disappearing,
            Severity = DiagnosticSeverity.Info,
            Title = Loc.T("Cách xử lý nhanh"),
            Details = "1) Bật mod xong vào game và nhấn F10 (3DMigoto nạp lại toàn bộ thư mục Mods) — " +
                      "thủ tục bắt buộc mỗi khi bật/tắt mod, nếu không game vẫn dùng cấu hình cũ.\n" +
                      "2) F10 xong vẫn không hiện → mod quá cũ, hash đã hỏng: cần bản cập nhật của mod đó " +
                      "hoặc dùng 3DMigoto Frame Analysis để lấy hash mới cho nhân vật/vũ khí.\n" +
                      "3) Nhân vật về dạng mặc định (không phải mod nào) → kiểm tra mod đó có đang BẬT thật " +
                      "không (biểu tượng công tắc trong tab tương ứng)."
        });
        Deduplicate(report);
        return report;
    }
    private static void Deduplicate(ModDiagnosticReport report)
    {
        const int perCategoryLimit = 15;
        var result = new List<DiagnosticFinding>();
        foreach (var group in report.Findings.GroupBy(f => (f.Category, f.Title, f.Details)))
        {
            var kept = 0;
            foreach (var f in group)
            {
                if (kept++ > 0) continue;
                result.Add(f);
            }
        }
        foreach (var category in Enum.GetValues<DiagnosticCategory>())
        {
            var items = result.Where(f => f.Category == category).ToList();
            if (items.Count <= perCategoryLimit) continue;
            var hidden = items.Count - perCategoryLimit;
            var hiddenItems = items.Skip(perCategoryLimit).ToList();
            var hiddenFixable = hiddenItems.Count(f => f.AutoFixable);
            result.RemoveAll(f => f.Category == category && !items.Take(perCategoryLimit).Contains(f));
            result.Add(new DiagnosticFinding
            {
                Category = category,
                Severity = DiagnosticSeverity.Info,
                Title = Loc.Tf("…và {0} phát hiện tương tự nữa", hidden),
                Details = "Các mục bị gộp có cùng nội dung với những mục đã liệt kê phía trên " +
                          "(thường do mod gộp nhiều bản khai báo trùng lặp)." +
                          (hiddenFixable > 0 ? Loc.Tf(" Trong đó {0} mục launcher vẫn tự sửa được.", hiddenFixable) : ""),
                AutoFixable = hiddenFixable > 0
            });
        }
        report.Findings = result.OrderBy(f => f.Severity switch
        {
            DiagnosticSeverity.Error => 0,
            DiagnosticSeverity.Warning => 1,
            _ => 2
        }).ToList();
    }
    private void CheckTextureConfigIssues(ModDiagnosticReport report, List<string> folders)
    {
        const int maxPerFolder = 12;
        foreach (var folder in folders)
        {
            FixModsScanResult scan;
            try
            {
                var modsPath = Path.GetDirectoryName(folder) ?? folder;
                scan = _scan.ScanMods(modsPath, new[] { folder });
            }
            catch { continue; }
            if (scan.Issues.Count == 0) continue;
            var shown = 0;
            foreach (var issue in scan.Issues)
            {
                if (shown >= maxPerFolder) break;
                shown++;
                report.Findings.Add(new DiagnosticFinding
                {
                    Category = DiagnosticCategory.Color,
                    Severity = DiagnosticSeverity.Error,
                    Title = Loc.Tf("Cấu hình texture chưa đúng: {0}", issue.FileName),
                    Details = Loc.Tf("Dòng {0} — {1}. Đây là nguyên nhân phổ biến nhất ", issue.LineNumber, issue.Description) +
                              "của lỗi sai lệch màu: 3DMigoto không nạp đúng phần texture nên hiện màu mặc định " +
                              "(xanh/vàng/đỏ/trắng xám). Nhấn \"Tra cứu & Đề xuất\" để launcher tự thêm dòng " +
                              "còn thiếu — file .bak được tạo tự động, sửa được trong Lịch sử sửa lỗi.",
                    AutoFixable = true
                });
            }
            if (scan.Issues.Count > shown)
                report.Findings.Add(new DiagnosticFinding
                {
                    Category = DiagnosticCategory.Color,
                    Severity = DiagnosticSeverity.Error,
                    Title = Loc.Tf("…và {0} lỗi cấu hình khác trong mod này", scan.Issues.Count - shown),
                    Details = "Tất cả đều được sửa khi bấm \"Tra cứu & Đề xuất\" (mỗi file .ini tạo 1 bản .bak).",
                    AutoFixable = true
                });
        }
    }
    private void CheckColorIssues(ModDiagnosticReport report, string file, Dictionary<string, SectionInfo> sections,
        Dictionary<string, ResourceInfo> resources, ref int missingTextures, ref int emptyTextures)
    {
        var usedTextures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in sections.Values)
            foreach (var (key, value) in s.Values)
            {
                if (key.StartsWith("ps-t", StringComparison.OrdinalIgnoreCase))
                {
                    var v = value.Trim();
                    if (v.Length > 0) usedTextures.Add(v);
                }
                else if (key.StartsWith("Resource\\GIMI\\", StringComparison.OrdinalIgnoreCase))
                {
                    var v = value.Trim();
                    var arrow = v.IndexOf('=');
                    if (arrow > 0) usedTextures.Add(v[..arrow].Trim());
                }
            }
        foreach (var (name, res) in resources)
        {
            if (!res.HasFilename) continue;
            if (res.IsBuffer) continue;
            if (res.IsGlobalFile) continue;
            if (!usedTextures.Contains(name)) continue;
            var path = ResolveFile(res.Filename!, Path.GetDirectoryName(file)!);
            if (path == null)
            {
                missingTextures++;
                if (missingTextures <= 10)
                    report.Findings.Add(new DiagnosticFinding
                    {
                        Category = DiagnosticCategory.Color,
                        Severity = DiagnosticSeverity.Warning,
                        Title = Loc.Tf("Thiếu file texture: {0}", res.Filename),
                        Details = Loc.Tf("[{0}] trong {1} — thiếu file .dds nên texture đó ", name, Path.GetFileName(file)) +
                                  "không được nạp, phần đó của mod sẽ hiện sai màu (thường trắng/xám).",
                        AutoFixable = false
                    });
                continue;
            }
            long size;
            try { size = new FileInfo(path).Length; }
            catch { continue; }
            if (size == 0)
            {
                emptyTextures++;
                if (emptyTextures <= 10)
                    report.Findings.Add(new DiagnosticFinding
                    {
                        Category = DiagnosticCategory.Color,
                        Severity = DiagnosticSeverity.Error,
                        Title = Loc.Tf("File texture rỗng: {0}", Path.GetFileName(path)),
                        Details = Loc.Tf("[{0}] — file 0 byte, thường do tải mod bị lỗi. 3DMigoto đọc được ", name) +
                                  "header nhưng không có dữ liệu pixel → hiện màu sai/đen.",
                        AutoFixable = false
                    });
                continue;
            }
            if (res.Format != null && !res.IsBuffer)
                CheckDdsFormat(report, file, name, res, path);
        }
        if (IsReshadeActive())
            report.Findings.Add(new DiagnosticFinding
            {
                Category = DiagnosticCategory.Color,
                Severity = DiagnosticSeverity.Warning,
                Title = Loc.T("ReShade đang được bật"),
                Details = "ReShade và 3DMigoto cùng can thiệp vào swapchain nên rất dễ lệch màu / thêm hiệu ứng " +
                          "lạ trên texture mod. Thử tắt ReShade trong launcher rồi mở lại game để so sánh.",
                AutoFixable = false
            });
    }
    private static void CheckDdsFormat(ModDiagnosticReport report, string file, string resourceName,
        ResourceInfo res, string path)
    {
        string fourCc;
        try
        {
            using var fs = File.OpenRead(path);
            var head = new byte[128];
            if (fs.Read(head, 0, 128) < 128) return;
            if (head[0] != 'D' || head[1] != 'D' || head[2] != 'S') return;
            fourCc = Encoding.ASCII.GetString(head, 84, 4);
        }
        catch { return; }
        var declared = (res.Format ?? "").ToUpperInvariant();
        var actual = fourCc switch
        {
            "DXT1" => "BC1",
            "DXT3" => "BC2",
            "DXT5" => "BC3",
            "DX10" => "BC7",
            "ATI1" => "BC4",
            "ATI2" => "BC5",
            _ => null
        };
        if (actual == null) return;
        var expectedBlock = actual switch
        {
            "BC1" => new[] { "R8_UNORM", "BC1" },
            "BC2" => new[] { "R8G8B8A8", "BC2", "DXT3" },
            "BC3" => new[] { "R8G8B8A8", "BC3", "DXT5" },
            "BC7" => new[] { "BC7", "DX10" },
            _ => Array.Empty<string>()
        };
        if (expectedBlock.Length == 0) return;
        if (expectedBlock.Any(e => declared.Contains(e, StringComparison.Ordinal))) return;
        report.Findings.Add(new DiagnosticFinding
        {
            Category = DiagnosticCategory.Color,
            Severity = DiagnosticSeverity.Warning,
            Title = Loc.Tf("Khai báo format lệch với file: {0}", Path.GetFileName(path)),
            Details = Loc.Tf("[{0}] trong {1} khai báo \"format = {2}\" nhưng ", resourceName, Path.GetFileName(file), res.Format) +
                      Loc.Tf("file .dds thật là {0} ({1}). Nén sai kiểu làm màu bị lệch/bệt — nên sửa ", fourCc, actual) +
                      "dòng format trong ini cho đúng, hoặc xuất lại texture đúng định dạng.",
            AutoFixable = false
        });
    }
    private static void CheckGeometryIssues(ModDiagnosticReport report, string file,
        Dictionary<string, SectionInfo> sections, Dictionary<string, ResourceInfo> resources)
    {
        var fileDir = Path.GetDirectoryName(file)!;
        var reported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (header, section) in sections)
        {
            var ibName = section.Get("ib");
            if (string.IsNullOrWhiteSpace(ibName)) continue;
            var res = resources.TryGetValue(ibName.Trim().ToLowerInvariant(), out var r) ? r : null;
            if (res == null || !res.HasFilename || res.IsGlobalFile) continue;
            var path = ResolveFile(res.Filename!, fileDir);
            if (path == null)
            {
                report.Findings.Add(new DiagnosticFinding
                {
                    Category = DiagnosticCategory.Deformation,
                    Severity = DiagnosticSeverity.Error,
                    Title = Loc.Tf("Thiếu file index buffer: {0}", res.Filename),
                    Details = Loc.Tf("[{0}] cần [{1}] → {2} nhưng không thấy file trong thư mục mod ", header, ibName, res.Filename) +
                              "(hoặc file sai tên). Không có file này thì mod không thể vẽ → nhân vật về dạng " +
                              "mặc định hoặc bị biến dạng. Cần tải lại bộ file của mod.",
                    AutoFixable = false
                });
                reported.Add(res.Filename!);
                continue;
            }
            long fileSize;
            try { fileSize = new FileInfo(path).Length; }
            catch { continue; }
            if (fileSize == 0)
            {
                report.Findings.Add(new DiagnosticFinding
                {
                    Category = DiagnosticCategory.Deformation,
                    Severity = DiagnosticSeverity.Error,
                    Title = Loc.Tf("File index buffer rỗng: {0}", Path.GetFileName(path)),
                    Details = Loc.Tf("[{0}] — file 0 byte (tải mod bị lỗi). Launcher không tự tạo được file này; ", header) +
                              "hãy tải lại mod.",
                    AutoFixable = false
                });
                reported.Add(res.Filename!);
                continue;
            }
            if (!TryGetIndexCount(path, fileSize, out var indexCount, out var note))
            {
                report.Findings.Add(new DiagnosticFinding
                {
                    Category = DiagnosticCategory.Deformation,
                    Severity = DiagnosticSeverity.Info,
                    Title = Loc.Tf("Không đọc được số index của {0}", Path.GetFileName(path)),
                    Details = Loc.Tf("[{0}] — {1}. Bỏ qua bước đối chiếu drawindexed cho buffer này.", header, note),
                    AutoFixable = false
                });
                continue;
            }
            var drawValues = section.DrawIndexed;
            foreach (var draw in drawValues)
            {
                if (draw.IndexCount <= indexCount) continue;
                report.Findings.Add(new DiagnosticFinding
                {
                    Category = DiagnosticCategory.Deformation,
                    Severity = DiagnosticSeverity.Error,
                    Title = Loc.Tf("drawindexed vượt quá số index thật ({0} > {1})", draw.IndexCount, indexCount),
                    Details = Loc.Tf("[{0}] trong {1} khai báo drawindexed = {2} ", header, Path.GetFileName(file), draw.IndexCount) +
                              Loc.Tf("nhưng {0} chỉ chứa {1} index — đọc vượt quá buffer ", Path.GetFileName(path), indexCount) +
                              "sẽ ra rác chỉ số nên hình bị vỡ/nhân vật bị biến dạng. " +
                              Loc.Tf("\"Sửa tự động\" sẽ đặt lại drawindexed = {0}.", indexCount),
                    AutoFixable = true
                });
            }
            var vbName = section.Get("vb");
            if (string.IsNullOrWhiteSpace(vbName)) continue;
            var vbRes = resources.TryGetValue(vbName.Trim().ToLowerInvariant(), out var vr) ? vr : null;
            if (vbRes?.Stride is not > 0) continue;
            var vbPath = ResolveFile(vbRes.Filename!, fileDir);
            if (vbPath == null) continue;
            long vbSize;
            try { vbSize = new FileInfo(vbPath).Length; }
            catch { continue; }
            var vertexCount = vbSize / vbRes.Stride!.Value;
            if (vertexCount == 0) continue;
            foreach (var draw in drawValues)
            {
                if (draw.VertexCount <= 0 || draw.VertexCount <= vertexCount) continue;
                report.Findings.Add(new DiagnosticFinding
                {
                    Category = DiagnosticCategory.Deformation,
                    Severity = DiagnosticSeverity.Error,
                    Title = Loc.Tf("drawindexed khai {0} vertex nhưng buffer chỉ có {1}", draw.VertexCount, vertexCount),
                    Details = Loc.Tf("[{0}] — {1} (stride {2}) chỉ chứa {3} vertex. ", header, Path.GetFileName(vbPath), vbRes.Stride, vertexCount) +
                              "\"Sửa tự động\" sẽ đặt lại tham số vertex trong drawindexed.",
                    AutoFixable = true
                });
            }
        }
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in sections.Values)
        {
            var ib = s.Get("ib")?.Trim();
            var vb = s.Get("vb")?.Trim();
            if (!string.IsNullOrEmpty(ib)) usedNames.Add(ib);
            if (!string.IsNullOrEmpty(vb)) usedNames.Add(vb);
        }
        foreach (var (name, res) in resources)
        {
            if (!res.IsBuffer || !res.HasFilename || res.IsGlobalFile) continue;
            if (reported.Contains(res.Filename!)) continue;
            if (!usedNames.Contains(name)) continue;
            var path = ResolveFile(res.Filename!, fileDir);
            if (path != null)
            {
                try { if (new FileInfo(path).Length > 0) continue; } catch { continue; }
                report.Findings.Add(new DiagnosticFinding
                {
                    Category = DiagnosticCategory.Deformation,
                    Severity = DiagnosticSeverity.Error,
                    Title = Loc.Tf("File buffer rỗng: {0}", Path.GetFileName(path)),
                    Details = Loc.Tf("[{0}] — 0 byte, thường do tải mod lỗi. Nhân vật sẽ thiếu/vỡ phần ứng với buffer này.", name),
                    AutoFixable = false
                });
                continue;
            }
            report.Findings.Add(new DiagnosticFinding
            {
                Category = DiagnosticCategory.Deformation,
                Severity = DiagnosticSeverity.Error,
                Title = Loc.Tf("Thiếu file buffer: {0}", res.Filename),
                Details = Loc.Tf("[{0}] được section dùng nhưng không thấy file trong thư mục mod — cần tải lại bộ file của mod.", name),
                AutoFixable = false
            });
        }
    }
    private static void CheckHashConflicts(ModDiagnosticReport report, string file,
        Dictionary<string, SectionInfo> sections, Dictionary<string, List<string>> otherHashes,
        ref int totalHashes)
    {
        if (otherHashes.Count == 0) return;
        foreach (var (header, section) in sections)
        {
            var hash = section.Get("hash");
            if (string.IsNullOrWhiteSpace(hash)) continue;
            totalHashes++;
            if (!otherHashes.TryGetValue(hash.Trim(), out var owners)) continue;
            report.Findings.Add(new DiagnosticFinding
            {
                Category = DiagnosticCategory.Deformation,
                Severity = DiagnosticSeverity.Warning,
                Title = Loc.Tf("Trùng hash {0} với mod đang bật khác", hash.Trim()),
                Details = Loc.Tf("[{0}] trong {1} dùng cùng hash với: {2}. ", header, Path.GetFileName(file), string.Join(" · ", owners)) +
                          "3DMigoto sẽ áp dụng cả hai override lên cùng draw call nên thường thấy màu bị trộn " +
                          "hoặc hình bị chồng. Hãy tắt 1 trong 2 mod (hoặc dùng biến thể if/elif để chuyển qua lại).",
                AutoFixable = false
            });
        }
    }
    private static Dictionary<string, List<string>> BuildHashIndex(IEnumerable<string> folders)
    {
        var index = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in folders)
        {
            foreach (var file in EnumerateIniFiles(folder))
            {
                string text;
                try { text = File.ReadAllText(file); }
                catch { continue; }
                foreach (var (header, section) in ParseSections(text))
                {
                    var hash = section.Get("hash");
                    if (string.IsNullOrWhiteSpace(hash)) continue;
                    var key = hash.Trim();
                    if (!index.TryGetValue(key, out var list))
                        index[key] = list = new List<string>();
                    if (list.Count < 4)
                        list.Add($"{Path.GetFileName(folder)} › {Path.GetFileName(file)} [{header}]");
                }
            }
        }
        return index;
    }
    public FixOutcome ApplyAutoFixes(IEnumerable<string> modFolders,
        IReadOnlyCollection<DiagnosticCategory>? categories = null)
    {
        var folders = modFolders.Where(Directory.Exists).Distinct().ToList();
        if (folders.Count == 0) return FixOutcome.Fail(Loc.T("Chưa chọn mod nào để sửa."));
        var wantColor = Wants(categories, DiagnosticCategory.Color);
        var wantDeform = Wants(categories, DiagnosticCategory.Deformation);
        var filesChanged = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var drawFixed = 0;
        var iniFixed = 0;
        if (wantDeform)
        {
            foreach (var folder in folders)
            {
                foreach (var file in EnumerateIniFiles(folder))
                {
                    string text;
                    try { text = File.ReadAllText(file); }
                    catch { continue; }
                    var updated = ClampDrawIndexed(text, file, ref drawFixed);
                    if (updated == null) continue;
                    try
                    {
                        var backup = file + ".bak";
                        if (!File.Exists(backup)) File.Copy(file, backup);
                        File.WriteAllText(file, updated, new UTF8Encoding(false));
                        filesChanged.Add(file);
                    }
                    catch {   }
                }
            }
        }
        if (wantColor)
        {
            // Bấm "Tra cứu & Đề xuất" = người dùng đồng ý thêm ORFix/NNFix.
            var colorOptions = new ModFixOptions { AddMissingOrFix = true };
            foreach (var folder in folders)
            {
                var modsPath = Path.GetDirectoryName(folder) ?? folder;
                var scan = _scan.ScanMods(modsPath, new[] { folder }, null, colorOptions);
                if (scan.Issues.Count == 0) continue;
                iniFixed += scan.Issues.Count;
                filesChanged.UnionWith(_scan.ApplyFixes(null, colorOptions).FixedFiles);
            }
        }
        var total = filesChanged.Count;
        if (total == 0)
            return new FixOutcome(true, 0, drawFixed, iniFixed,
                "Không tìm thấy sai lệch nào launcher sửa tự động được — hãy làm theo hướng dẫn bên dưới.");
        return new FixOutcome(true, total, drawFixed, iniFixed,
            Loc.Tf("Đã sửa {0} file .ini (tạo bản sao .bak): {1} dòng drawindexed, {2} lỗi cấu hình ORFix/GIMI. ", total, drawFixed, iniFixed) +
            "Nhấn F10 trong game để 3DMigoto nạp lại.");
    }
    private static string? ClampDrawIndexed(string text, string file, ref int fixedCount)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var allSections = ParseSections(string.Join("\n", lines));
        var resources = CollectResources(allSections);
        var fileDir = Path.GetDirectoryName(file)!;
        var newLines = (string[])lines.Clone();
        var changed = false;
        for (var i = 0; i < newLines.Length; i++)
        {
            var m = DrawIndexedRe.Match(newLines[i]);
            if (!m.Success) continue;
            var section = FindSectionAt(lines, i);
            if (section == null) continue;
            var idx = int.Parse(m.Groups["idx"].Value, CultureInfo.InvariantCulture);
            var vtx = int.Parse(m.Groups["vtx"].Value, CultureInfo.InvariantCulture);
            var maxIndex = ResolveIndexCount(section, resources, fileDir);
            var maxVertex = ResolveVertexCount(section, resources, fileDir);
            var newIdx = maxIndex is > 0 && idx > maxIndex.Value ? maxIndex.Value : idx;
            var newVtx = maxVertex is > 0 && vtx > maxVertex.Value ? maxVertex.Value : vtx;
            if (newIdx == idx && newVtx == vtx) continue;
            newLines[i] = $"{m.Groups["indent"].Value}drawindexed = {newIdx}{m.Groups["sep"].Value} {newVtx}, 0";
            changed = true;
            fixedCount++;
        }
        return changed ? string.Join("\n", newLines) : null;
    }
    private static SectionInfo? FindSectionAt(string[] lines, int index)
    {
        var cache = new Dictionary<string, SectionInfo>();
        for (var i = index; i >= 0; i--)
        {
            var header = SectionRe.Match(lines[i]);
            if (!header.Success) continue;
            var name = header.Groups["name"].Value;
            if (cache.TryGetValue(name, out var cached)) return cached;
            var parsed = ParseSectionBody(lines, i);
            cache[name] = parsed;
            return parsed;
        }
        return null;
    }
    private static int? ResolveIndexCount(SectionInfo section, Dictionary<string, ResourceInfo> resources, string fileDir)
    {
        var ibName = section.Get("ib")?.Trim();
        if (string.IsNullOrEmpty(ibName)) return null;
        if (!resources.TryGetValue(ibName.ToLowerInvariant(), out var res)) return null;
        if (!res.HasFilename || res.IsGlobalFile) return null;
        var path = ResolveFile(res.Filename!, fileDir);
        if (path == null) return null;
        long size;
        try { size = new FileInfo(path).Length; }
        catch { return null; }
        return TryGetIndexCount(path, size, out var count, out _) ? count : null;
    }
    private static int? ResolveVertexCount(SectionInfo section, Dictionary<string, ResourceInfo> resources, string fileDir)
    {
        var vbName = section.Get("vb")?.Trim();
        if (string.IsNullOrEmpty(vbName)) return null;
        if (!resources.TryGetValue(vbName.ToLowerInvariant(), out var res)) return null;
        if (!res.HasFilename || res.IsGlobalFile || res.Stride is not > 0) return null;
        var path = ResolveFile(res.Filename!, fileDir);
        if (path == null) return null;
        long size;
        try { size = new FileInfo(path).Length; }
        catch { return null; }
        var count = size / res.Stride.Value;
        return count > 0 ? (int)count : null;
    }
    public static bool TryGetIndexCount(string path, long fileSize, out int indexCount, out string note)
    {
        indexCount = 0;
        note = "";
        if (fileSize == 0) { note = "file 0 byte"; return false; }
        try
        {
            using var fs = File.OpenRead(path);
            var head = new byte[40];
            var read = fs.Read(head, 0, 40);
            if (read >= 3 && head[0] == 'I' && head[1] == 'B')
            {
                var u32 = new uint[10];
                for (var i = 0; i < 10; i++) u32[i] = BitConverter.ToUInt32(head, i * 4);
                foreach (var headerSize in new[] { 20, 24, 28, 32, 36, 40 })
                foreach (var indexSize in new[] { 4, 2 })
                {
                    if (fileSize <= headerSize) continue;
                    if ((fileSize - headerSize) % indexSize != 0) continue;
                    var expect = (fileSize - headerSize) / indexSize;
                    if (expect <= 0 || expect > int.MaxValue) continue;
                    for (var k = 1; k < 7; k++)
                    {
                        if (u32[k] != expect) continue;
                        indexCount = (int)expect;
                        note = Loc.Tf("có header {0} byte, index {1} byte", headerSize, indexSize);
                        return true;
                    }
                }
                note = "có header IB nhưng không xác định được số index";
                return false;
            }
            if (fileSize % 4 == 0) { indexCount = (int)(fileSize / 4); note = Loc.T("buffer thô (4 byte/index)"); return true; }
            if (fileSize % 2 == 0) { indexCount = (int)(fileSize / 2); note = Loc.T("buffer thô (2 byte/index)"); return true; }
        }
        catch (Exception ex)
        {
            note = Loc.Tf("không đọc được file: {0}", ex.Message);
            return false;
        }
        note = "kích thước không chia hết cho kích thước index";
        return false;
    }
    private sealed record DrawIndexedCall(int LineNumber, int IndexCount, int VertexCount);
    private sealed class SectionInfo
    {
        public string Name { get; init; } = "";
        public Dictionary<string, string> Values { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<DrawIndexedCall> DrawIndexed { get; } = new();
        public string? Get(string key) => Values.TryGetValue(key, out var v) ? v : null;
    }
    private sealed class ResourceInfo
    {
        public string Name { get; init; } = "";
        public string? Filename { get; init; }
        public bool HasFilename => !string.IsNullOrWhiteSpace(Filename);
        public string? Format { get; init; }
        public int? Stride { get; init; }
        public bool IsBuffer
        {
            get
            {
                var ext = Path.GetExtension(Filename ?? "").ToLowerInvariant();
                return ext is ".ib" or ".buf" or ".vb";
            }
        }
        public bool IsGlobalFile
        {
            get
            {
                var f = Filename ?? "";
                return f.Length > 0 && (f[0] == '\\' || f.Contains(":\\") || f[1] == ':');
            }
        }
    }
    private static Dictionary<string, SectionInfo> ParseSections(string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var result = new Dictionary<string, SectionInfo>(StringComparer.OrdinalIgnoreCase);
        var current = (SectionInfo?)null;
        for (var i = 0; i < lines.Length; i++)
        {
            var header = SectionRe.Match(lines[i]);
            if (header.Success)
            {
                var name = header.Groups["name"].Value;
                current = result.TryGetValue(name, out var existing) ? existing : new SectionInfo { Name = name };
                if (!result.ContainsKey(name)) result[name] = current;
                continue;
            }
            if (current == null) continue;
            var kv = KvRe.Match(lines[i]);
            if (kv.Success)
                current.Values.TryAdd(kv.Groups["key"].Value, kv.Groups["val"].Value);
            var draw = DrawIndexedRe.Match(lines[i]);
            if (draw.Success)
                current.DrawIndexed.Add(new DrawIndexedCall(
                    i + 1,
                    int.Parse(draw.Groups["idx"].Value, CultureInfo.InvariantCulture),
                    int.Parse(draw.Groups["vtx"].Value, CultureInfo.InvariantCulture)));
        }
        return result;
    }
    private static SectionInfo ParseSectionBody(string[] lines, int headerIndex)
    {
        var header = SectionRe.Match(lines[headerIndex]).Groups["name"].Value;
        var info = new SectionInfo { Name = header };
        for (var i = headerIndex + 1; i < lines.Length; i++)
        {
            if (SectionRe.Match(lines[i]).Success) break;
            var kv = KvRe.Match(lines[i]);
            if (kv.Success) info.Values.TryAdd(kv.Groups["key"].Value, kv.Groups["val"].Value);
            var draw = DrawIndexedRe.Match(lines[i]);
            if (draw.Success)
                info.DrawIndexed.Add(new DrawIndexedCall(
                    i + 1,
                    int.Parse(draw.Groups["idx"].Value, CultureInfo.InvariantCulture),
                    int.Parse(draw.Groups["vtx"].Value, CultureInfo.InvariantCulture)));
        }
        return info;
    }
    private static Dictionary<string, ResourceInfo> CollectResources(Dictionary<string, SectionInfo> sections)
    {
        var result = new Dictionary<string, ResourceInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, section) in sections)
        {
            var filename = section.Get("filename");
            if (filename == null) continue;
            var strideText = section.Get("stride");
            result[name] = new ResourceInfo
            {
                Name = name,
                Filename = filename.Trim().Trim('"'),
                Format = section.Get("format")?.Trim(),
                Stride = int.TryParse(strideText?.Trim(), out var s) ? s : null
            };
        }
        return result;
    }
    private static IEnumerable<string> EnumerateIniFiles(string folder)
    {
        string[] files;
        try { files = Directory.GetFiles(folder, "*.ini", SearchOption.AllDirectories); }
        catch { yield break; }
        foreach (var file in files)
        {
            var name = Path.GetFileName(file);
            if (string.Equals(name, "ORFix.ini", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "ORFixAPI.ini", StringComparison.OrdinalIgnoreCase))
                continue;
            yield return file;
        }
    }
    private static string? ResolveFile(string value, string baseDir)
    {
        var v = value.Trim().Trim('"');
        if (v.Length == 0) return null;
        if (v[0] == '\\' && v.Length > 1 && v[1] == ':') return null;
        try
        {
            var path = Path.GetFullPath(Path.Combine(baseDir, v));
            return File.Exists(path) ? path : null;
        }
        catch { return null; }
    }
    private static DateTime SafeLastWrite(string file)
    {
        try { return File.GetLastWriteTime(file); }
        catch { return DateTime.MinValue; }
    }
    private static bool IsReshadeActive()
    {
        try
        {
            var gameDir = AppContext.BaseDirectory;
            foreach (var dir in new[]
                     {
                         gameDir,
                         Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                             "HoYoLauncherMods", "reshade")
                     })
            {
                if (!Directory.Exists(dir)) continue;
                if (Directory.EnumerateFiles(dir, "dxgi.dll").Any() ||
                    Directory.EnumerateFiles(dir, "ReShade.ini").Any())
                    return true;
            }
        }
        catch {   }
        return false;
    }
}
