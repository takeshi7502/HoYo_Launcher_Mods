using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using HoYoLauncherModsWinUI.Models;
using HoYoLauncherModsWinUI.Services;
namespace HoYoLauncherModsWinUI.Services;
public class StarLuxeService
{
    private const string InstallFolderName = "StarLuxe";
    private const string SettingsFileName = "settings.json";
    private const string PresetsRelative = "script/Presets";
    private const string GameKey = "genshin_impact";
    public const string RepoOwner = "Dimitri-Matheus";
    public const string RepoName = "StarLuxe";
    public const string ResourceDownloadUrl =
        "https://github.com/manh00937-ui/HoYo_Launcher_Mods/releases/download/StarLuxe/StarLuxe.zip";
    private const int MaxGameWaitSeconds = 180;
    private const int MaxInjectRetries = 6;
    private const int ModuleWaitSeconds = 60;
    private const int RetryDelayMs = 3000;
    private readonly AppStateService _state;
    private readonly ToastService _toast;
    private CancellationTokenSource? _watchCts;
    private static readonly HttpClient Http = CreateHttpClient();
    private DateTime _lastWarnUtc = DateTime.MinValue;
    public StarLuxeService(AppStateService state, ToastService toast)
    {
        _state = state;
        _toast = toast;
    }
    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient(new HttpClientHandler
        {
            AutomaticDecompression = System.Net.DecompressionMethods.All
        })
        {
            Timeout = TimeSpan.FromSeconds(30)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("HoYoLauncherMods-StarLuxe-Integration");
        return client;
    }
    public sealed class StarLuxePresetInfo
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Author { get; set; } = "";
        public string Description { get; set; } = "";
        public bool IsDownloaded { get; set; }
    }
    public string ResolveInstallDir()
    {
        try
        {
            var dataPath = _state.Database.Settings.DataPath;
            if (!string.IsNullOrWhiteSpace(dataPath))
            {
                var root = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataPath)));
                if (!string.IsNullOrEmpty(root))
                {
                    var candidate = Path.Combine(root, InstallFolderName);
                    if (Directory.Exists(candidate)) return candidate;
                }
            }
            DirectoryInfo? dir = new(AppContext.BaseDirectory);
            for (var level = 0; dir is not null && level < 6; level++, dir = dir.Parent)
            {
                var candidate = Path.Combine(dir.FullName, InstallFolderName);
                if (Directory.Exists(candidate)) return candidate;
            }
        }
        catch (Exception ex)
        {
            LogWrite("ResolveInstallDir lỗi: " + ex.Message);
        }
        return "";
    }
    private void LogWrite(string message)
    {
        System.Diagnostics.Debug.WriteLine("StarLuxe: " + message);
        try
        {
            var dataPath = _state.Database.Settings.DataPath;
            if (string.IsNullOrWhiteSpace(dataPath)) return;
            Directory.CreateDirectory(dataPath);
            lock (this)
                File.AppendAllText(Path.Combine(dataPath, "starluxe-bridge.log"),
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}\n");
        }
        catch {   }
    }
    private void WarnOncePerSession(string message)
    {
        if ((DateTime.UtcNow - _lastWarnUtc).TotalSeconds < 30) return;
        _lastWarnUtc = DateTime.UtcNow;
        LogWrite("Cảnh báo: " + message);
        _toast.Show("StarLuxe: " + message, isError: true);
    }
    public void LogSpawnFailureDetail(string detail) => LogWrite(detail);
    private JsonNode? LoadStarLuxeSettingsNode()
    {
        var dir = ResolveInstallDir();
        if (dir.Length == 0) return null;
        var path = Path.Combine(dir, SettingsFileName);
        if (!File.Exists(path))
        {
            WarnOncePerSession(Loc.T("thiếu «") + SettingsFileName + Loc.T("» trong thư mục StarLuxe."));
            return null;
        }
        try
        {
            return JsonNode.Parse(File.ReadAllText(path));
        }
        catch (Exception ex)
        {
            LogWrite("Đọc settings.json thất bại: " + ex.Message);
            return null;
        }
    }
    private bool SaveStarLuxeSettingsNode(JsonNode node)
    {
        var dir = ResolveInstallDir();
        if (dir.Length == 0) return false;
        var path = Path.Combine(dir, SettingsFileName);
        try
        {
            File.WriteAllText(path,
                node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }),
                new UTF8Encoding(false));
            return true;
        }
        catch (Exception ex)
        {
            LogWrite("Lưu settings.json thất bại: " + ex.Message);
            return false;
        }
    }
    public async Task<string?> SyncGamePathAsync()
    {
        try
        {
            var gameExe = _state.Database.Settings.GameExe ?? "";
            if (string.IsNullOrWhiteSpace(gameExe))
                return Loc.T("launcher chưa cấu hình đường dẫn GenshinImpact.exe (tab Cài đặt).");
            if (!File.Exists(gameExe))
                return Loc.T("game không tồn tại tại: ") + gameExe;
            var node = LoadStarLuxeSettingsNode();
            if (node is null)
                return Loc.T("thiếu/hỏng «") + SettingsFileName + Loc.T("» trong thư mục StarLuxe.");
            var games = node["Games"] ??= new JsonObject();
            var entry = games[GameKey] ??= new JsonObject();
            var gameDir = Path.GetDirectoryName(gameExe) ?? "";
            var dirWithSlash = gameDir.EndsWith("\\") ? gameDir : gameDir + "\\";
            entry["folder"] = dirWithSlash;
            entry["exe"] = Path.GetFileName(gameExe);
            if (!SaveStarLuxeSettingsNode(node))
                return Loc.T("không ghi được settings.json (file đang bị chương trình khác giữ?).");
            LogWrite("Đã đồng bộ đường dẫn game vào settings.json: " + dirWithSlash);
            return null;
        }
        catch (Exception ex)
        {
            LogWrite("SyncGamePath lỗi: " + ex);
            return ex.Message;
        }
    }
    public List<StarLuxePresetInfo> GetPresetCatalog()
    {
        var result = new List<StarLuxePresetInfo>();
        try
        {
            var dir = ResolveInstallDir();
            if (dir.Length == 0) return result;
            var presetsRoot = Path.Combine(dir, PresetsRelative.Replace('/', '\\'));
            var path = Path.Combine(presetsRoot, "metadata.json");
            if (File.Exists(path))
            {
                var data = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(File.ReadAllText(path));
                if (data is not null && data.TryGetValue("presets", out var listEl)
                    && listEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in listEl.EnumerateArray())
                    {
                        var name = item.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String
                            ? (n.GetString() ?? "") : "";
                        if (string.IsNullOrWhiteSpace(name)) continue;
                        result.Add(new StarLuxePresetInfo
                        {
                            Id = item.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String
                                ? (id.GetString() ?? "") : "",
                            Name = name,
                            Author = item.TryGetProperty("author", out var a) && a.ValueKind == JsonValueKind.String
                                ? (a.GetString() ?? "") : "",
                            Description = item.TryGetProperty("description", out var d) && d.ValueKind == JsonValueKind.String
                                ? (d.GetString() ?? "") : "",
                            IsDownloaded = IsPresetDownloaded(name)
                        });
                    }
                }
            }
            var known = new HashSet<string>(
                result.Select(p => p.Name), StringComparer.OrdinalIgnoreCase);
            var memoList = ReadImportsSidecar(presetsRoot);
            var memos = new Dictionary<string, ImportMemo>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in memoList) memos[m.Name] = m;
            foreach (var sub in Directory.EnumerateDirectories(presetsRoot))
            {
                var name = Path.GetFileName(sub);
                if (name.Length == 0 || !known.Add(name)) continue;
                var memo = memos.TryGetValue(name, out var m) ? m : null;
                result.Add(new StarLuxePresetInfo
                {
                    Id = "imp_" + StableHash16(name),
                    Name = name,
                    Author = memo is not null && memo.Author.Length > 0 ? memo.Author : "Import (máy cục bộ)",
                    Description = memo is not null && memo.Desc.Length > 0
                        ? memo.Desc : "Gói preset nhập từ thư mục cấu hình bên ngoài.",
                    IsDownloaded = IsPresetDownloaded(name)
                });
            }
        }
        catch (Exception ex)
        {
            LogWrite("Đọc metadata.json thất bại: " + ex.Message);
        }
        return result;
    }
    public bool IsPresetDownloaded(string presetName)
    {
        try
        {
            var dir = Path.Combine(ResolveInstallDir(), PresetsRelative.Replace('/', '\\'), presetName);
            if (!Directory.Exists(dir)) return false;
            return Directory.EnumerateFiles(dir, "*.ini", SearchOption.AllDirectories).Any();
        }
        catch { return false; }
    }
    private const string ImportsSidecarFile = ".launcher-imports.json";
    private sealed record ImportMemo(string Name, string Author, string Desc, string Source, string Page);
    private static string ImportsSidecarPath(string presetsRoot) =>
        Path.Combine(presetsRoot, ImportsSidecarFile);
    private List<ImportMemo> ReadImportsSidecar(string presetsRoot)
    {
        var list = new List<ImportMemo>();
        try
        {
            var p = ImportsSidecarPath(presetsRoot);
            if (!File.Exists(p)) return list;
            using var doc = JsonDocument.Parse(File.ReadAllText(p));
            if (!doc.RootElement.TryGetProperty("imports", out var arr)
                || arr.ValueKind != JsonValueKind.Array) return list;
            foreach (var it in arr.EnumerateArray())
            {
                string G(string k) => it.TryGetProperty(k, out var e) && e.ValueKind == JsonValueKind.String
                    ? (e.GetString() ?? "") : "";
                var n = G("name");
                if (n.Length == 0) continue;
                list.Add(new ImportMemo(n, G("author"), G("description"), G("source"), G("source_page")));
            }
        }
        catch {   }
        return list;
    }
    private void WriteImportsSidecar(string presetsRoot, IReadOnlyList<ImportMemo> memos)
    {
        var arr = new JsonArray();
        foreach (var m in memos)
        {
            arr.Add(new JsonObject
            {
                ["name"] = m.Name,
                ["author"] = m.Author,
                ["description"] = m.Desc,
                ["source"] = m.Source,
                ["source_page"] = m.Page.Length > 0 ? JsonValue.Create(m.Page) : null
            });
        }
        var root = new JsonObject { ["imports"] = arr };
        File.WriteAllText(
            ImportsSidecarPath(presetsRoot),
            root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }),
            new UTF8Encoding(false));
    }
    private void UpsertImportsSidecar(
        string presetsRoot, string name, string author, string desc, string source, string page)
    {
        var list = ReadImportsSidecar(presetsRoot);
        list.RemoveAll(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));
        list.Add(new ImportMemo(name, author, desc, source, page));
        WriteImportsSidecar(presetsRoot, list);
    }
    private void RemoveImportsSidecarEntry(string presetsRoot, string presetName)
    {
        var list = ReadImportsSidecar(presetsRoot);
        var before = list.Count;
        list.RemoveAll(m => string.Equals(m.Name, presetName, StringComparison.OrdinalIgnoreCase));
        if (list.Count != before) WriteImportsSidecar(presetsRoot, list);
    }
    private static string StableHash16(string text)
    {
        var bytes = System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(bytes)[..16].ToLowerInvariant();
    }
    public string GetSelectedPreset()
    {
        var node = LoadStarLuxeSettingsNode();
        if (node?["Packages"]?["selected"] is not JsonArray arr || arr.Count == 0) return "";
        return arr[0]?.GetValue<string>() ?? "";
    }
    public bool SetSelectedPreset(string presetName)
    {
        try
        {
            var node = LoadStarLuxeSettingsNode();
            if (node is null) return false;
            var packages = node["Packages"] ??= new JsonObject();
            packages["selected"] = string.IsNullOrWhiteSpace(presetName)
                ? new JsonArray()
                : new JsonArray(presetName);
            return SaveStarLuxeSettingsNode(node);
        }
        catch (Exception ex)
        {
            LogWrite("SetSelectedPreset lỗi: " + ex.Message);
            return false;
        }
    }
    public async Task<string?> DownloadPresetAsync(string presetName)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(presetName))
                return Loc.T("chưa chọn gói preset nào.");
            if (!GetPresetCatalog().Any(p =>
                    string.Equals(p.Name, presetName, StringComparison.OrdinalIgnoreCase)))
                return Loc.T("không có gói \"") + presetName + Loc.T("\" trong metadata.json của StarLuxe.");
            var inst = ResolveInstallDir();
            if (inst.Length == 0) return Loc.T("không tìm thấy thư mục StarLuxe.");
            var destRoot = Path.Combine(inst, PresetsRelative.Replace('/', '\\'), presetName);
            Directory.CreateDirectory(destRoot);
            var files = new List<(string RepoPath, string DownloadUrl)>();
            var pending = new Stack<string>();
            pending.Push(PresetsRelative + "/" + Uri.EscapeDataString(presetName));
            var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (pending.Count > 0)
            {
                var apiPath = pending.Pop();
                var url = $"https://api.github.com/repos/{RepoOwner}/{RepoName}/contents/{apiPath}?ref=main";
                using var resp = await Http.GetAsync(url);
                resp.EnsureSuccessStatusCode();
                var items = JsonSerializer.Deserialize<JsonElement>(await resp.Content.ReadAsStringAsync());
                if (items.ValueKind != JsonValueKind.Array) return Loc.T("GitHub trả dữ liệu không như kỳ vọng.");
                foreach (var item in items.EnumerateArray())
                {
                    var type = item.TryGetProperty("type", out var t) ? t.GetString() : null;
                    if (type == "dir")
                    {
                        var sub = item.TryGetProperty("path", out var p) ? p.GetString() : null;
                        if (!string.IsNullOrEmpty(sub) && seenPaths.Add(sub!))
                        {
                            var escaped = string.Join("/",
                                sub!.Split('/').Select(Uri.EscapeDataString));
                            pending.Push(escaped);
                        }
                    }
                    else if (type == "file")
                    {
                        var path = item.TryGetProperty("path", out var p) ? p.GetString() : "";
                        var dl = item.TryGetProperty("download_url", out var u) &&
                                 u.ValueKind == JsonValueKind.String ? u.GetString() : null;
                        if (!string.IsNullOrEmpty(path) && !string.IsNullOrEmpty(dl))
                            files.Add((path!, dl!));
                    }
                }
            }
            if (files.Count == 0)
                return Loc.T("gói \"") + presetName + Loc.T("\" trên GitHub trống — thử lại sau.");
            var prefix = PresetsRelative + "/" + presetName + "/";
            foreach (var (repoPath, downloadUrl) in files)
            {
                if (!repoPath.StartsWith(prefix, StringComparison.Ordinal)) continue;
                var rel = repoPath[prefix.Length..].Replace('/', '\\');
                if (rel.Contains("..")) continue;
                var dest = Path.Combine(destRoot, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                using var resp = await Http.GetAsync(
                    downloadUrl + (downloadUrl.Contains('?') ? "&" : "?") + "t=" +
                    DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                resp.EnsureSuccessStatusCode();
                var bytes = await resp.Content.ReadAsByteArrayAsync();
                await File.WriteAllBytesAsync(dest, bytes);
            }
            LogWrite(Loc.Tf("Đã tải gói preset \"{0}\" ({1} file) từ GitHub về {2}.", presetName, files.Count, destRoot));
            return null;
        }
        catch (Exception ex)
        {
            LogWrite(Loc.Tf("Tải gói \"{0}\" thất bại: {1}", presetName, ex.Message));
            return ex.Message;
        }
    }
    private static readonly char[] InvalidFolderChars = Path.GetInvalidFileNameChars();
    private const string ImportMarkerFile = "_launcher-import.json";
    private sealed record ImportUnit(
        string? SourceDir,
        string? SingleFile,
        string RawName,
        string Author, string Description, string Source, string SourcePage);
    private sealed class ImportStats
    {
        public int Imported, SameAsExisting, PresetFilesCopied, PresetFilesKept, BundleCopied, BundleKept;
        public List<string> NewNames = new();
    }
    private static string SafePresetFolderName(string raw)
    {
        var name = string.Join("", raw.Split(InvalidFolderChars)).Trim();
        while (name.Length > 0 && (name.EndsWith(' ') || name.EndsWith('.'))) name = name[..^1];
        return name.Length == 0 ? "Imported" : name;
    }
    private string MakeUniquePresetName(string baseName, string presetsRoot, string sourceTag)
    {
        if (!Directory.Exists(Path.Combine(presetsRoot, baseName))) return baseName;
        var withTag = $"{baseName} ({sourceTag})";
        if (!Directory.Exists(Path.Combine(presetsRoot, withTag))) return withTag;
        var n = 2;
        while (Directory.Exists(Path.Combine(presetsRoot, $"{baseName} ({sourceTag}) {n}"))) n++;
        return $"{baseName} ({sourceTag}) {n}";
    }
    private static void CopyPreservingExisting(string source, string dest, ImportStats stats, bool countAsBundle = false)
    {
        Directory.CreateDirectory(dest);
        foreach (var file in Directory.EnumerateFiles(source))
        {
            var target = Path.Combine(dest, Path.GetFileName(file));
            if (File.Exists(target)) { if (countAsBundle) stats.BundleKept++; else stats.PresetFilesKept++; continue; }
            File.Copy(file, target, overwrite: false);
            if (countAsBundle) stats.BundleCopied++; else stats.PresetFilesCopied++;
        }
        foreach (var dir in Directory.EnumerateDirectories(source))
        {
            if (File.GetAttributes(dir).HasFlag(FileAttributes.ReparsePoint)) continue;
            CopyPreservingExisting(dir, Path.Combine(dest, Path.GetFileName(dir)), stats, countAsBundle);
        }
    }
    private static bool DirectoryContentsSame(string source, string dest)
    {
        try
        {
            string Collect(string root) => string.Join("\n", EnumerateNoReparse(root)
                .Where(p => !string.Equals(Path.GetFileName(p), ImportMarkerFile, StringComparison.OrdinalIgnoreCase))
                .Select(p => Path.GetRelativePath(root, p).Replace('\\', '/') + "|" + new FileInfo(p).Length));
            return string.Equals(Collect(source), Collect(dest), StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }
    private static IEnumerable<string> EnumerateNoReparse(string root)
    {
        var stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var current = stack.Pop();
            foreach (var file in Directory.EnumerateFiles(current)) yield return file;
            foreach (var dir in Directory.EnumerateDirectories(current))
            {
                if (File.GetAttributes(dir).HasFlag(FileAttributes.ReparsePoint)) continue;
                stack.Push(dir);
            }
        }
    }
    private static Dictionary<string, (string Author, string Description, string Source, string SourcePage)>
        ReadBundleMeta(string metadataPath)
    {
        var map = new Dictionary<string, (string, string, string, string)>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!File.Exists(metadataPath)) return map;
            using var doc = JsonDocument.Parse(File.ReadAllText(metadataPath));
            if (!doc.RootElement.TryGetProperty("presets", out var arr) || arr.ValueKind != JsonValueKind.Array)
                return map;
            foreach (var item in arr.EnumerateArray())
            {
                var name = item.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String
                    ? n.GetString() : null;
                if (string.IsNullOrWhiteSpace(name)) continue;
                var author = item.TryGetProperty("author", out var a) && a.ValueKind == JsonValueKind.String
                    ? (a.GetString() ?? "") : "";
                var desc = item.TryGetProperty("description", out var d) && d.ValueKind == JsonValueKind.String
                    ? (d.GetString() ?? "") : "";
                var source = item.TryGetProperty("source", out var s) && s.ValueKind == JsonValueKind.String
                    ? (s.GetString() ?? "") : "";
                var page = item.TryGetProperty("source_page", out var p) && p.ValueKind == JsonValueKind.String
                    ? (p.GetString() ?? "") : "";
                map[name!] = (author, desc, source, page);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("StarLuxe: đọc metadata gói import lỗi: " + ex.Message);
        }
        return map;
    }
    public (string? Error, string Summary) ImportExternalPresets(string pickedPath)
    {
        var stats = new ImportStats();
        try
        {
            if (string.IsNullOrWhiteSpace(pickedPath)) return (Loc.T("chưa chọn thư mục nào."), "");
            var inst = ResolveInstallDir();
            if (inst.Length == 0) return (Loc.T("không tìm thấy thư mục StarLuxe."), "");
            var presetsRoot = Path.Combine(inst, PresetsRelative.Replace('/', '\\'));
            Directory.CreateDirectory(presetsRoot);
            var sourceTagRaw = File.Exists(pickedPath) ? Path.GetFileNameWithoutExtension(pickedPath)
                : SafePresetFolderName(Path.GetFileName(pickedPath.TrimEnd('\\')));
            var units = new List<ImportUnit>();
            string? bundleCopyDir = null;
            Dictionary<string, (string Author, string Description, string Source, string SourcePage)> metaMap = new(StringComparer.OrdinalIgnoreCase);
            var fallbackAuthor = "Import";
            var fallbackDesc = "Preset nhập từ gói cộng đồng.";
            var fallbackSource = "Import (máy cục bộ)";
            if (File.Exists(pickedPath))
            {
                if (!string.Equals(Path.GetExtension(pickedPath), ".ini", StringComparison.OrdinalIgnoreCase))
                    return (Loc.T("launcher chỉ hỗ trợ import thư mục gói cấu hình hoặc file .ini."), "");
                var stem = SafePresetFolderName(Path.GetFileNameWithoutExtension(pickedPath));
                units.Add(new ImportUnit(null, pickedPath, stem, fallbackAuthor, "Preset nhập từ file .ini đơn.", fallbackSource, ""));
            }
            else if (Directory.Exists(pickedPath))
            {
                var inside = Directory.Exists(Path.Combine(pickedPath, "Presets"))
                    ? Path.Combine(pickedPath, "Presets") : pickedPath;
                var metaFile = Path.Combine(inside, "metadata.json");
                var looksLikeBundle = Directory.Exists(inside) &&
                    (File.Exists(metaFile) ||
                     Directory.EnumerateFiles(inside, "*.ini", SearchOption.TopDirectoryOnly).Any());
                if (looksLikeBundle)
                {
                    metaMap = ReadBundleMeta(metaFile);
                    foreach (var sub in Directory.EnumerateDirectories(inside))
                    {
                        if (File.GetAttributes(sub).HasFlag(FileAttributes.ReparsePoint)) continue;
                        if (!Directory.EnumerateFiles(sub, "*.ini", SearchOption.AllDirectories).Any()) continue;
                        var name = Path.GetFileName(sub.TrimEnd('\\'))!;
                        var meta = metaMap.TryGetValue(name, out var m) ? m : (fallbackAuthor, fallbackDesc, fallbackSource, "");
                        units.Add(new ImportUnit(sub, null, name, meta.Item1.Length > 0 ? meta.Item1 : fallbackAuthor,
                            meta.Item2.Length > 0 ? meta.Item2 : fallbackDesc,
                            meta.Item3.Length > 0 ? meta.Item3 : fallbackSource, meta.Item4));
                    }
                    foreach (var ini in Directory.EnumerateFiles(inside, "*.ini", SearchOption.TopDirectoryOnly))
                    {
                        var stem = SafePresetFolderName(Path.GetFileNameWithoutExtension(ini));
                        var meta = metaMap.TryGetValue(stem, out var m) ? m : (fallbackAuthor, "Preset .ini lẻ trong gói (không nằm trong thư mục con).", fallbackSource, "");
                        units.Add(new ImportUnit(null, ini, stem, meta.Item1.Length > 0 ? meta.Item1 : fallbackAuthor,
                            meta.Item2.Length > 0 ? meta.Item2 : fallbackDesc,
                            meta.Item3.Length > 0 ? meta.Item3 : fallbackSource, meta.Item4));
                    }
                }
                else
                {
                    if (!Directory.EnumerateFiles(pickedPath, "*.ini", SearchOption.AllDirectories).Any())
                        return (Loc.T("không có preset .ini nào trong thư mục chọn — hãy chọn đúng thư mục gói cấu hình (vd \"Dodo shader\")."), "");
                    units.Add(new ImportUnit(pickedPath, null, Path.GetFileName(pickedPath.TrimEnd('\\')),
                        fallbackAuthor, fallbackDesc, fallbackSource, ""));
                }
                var tagName = SafePresetFolderName(Path.GetFileName(pickedPath.TrimEnd('\\')));
                var bundleNaturalDest = Path.Combine(inst, "script", tagName);
                if (Directory.Exists(bundleNaturalDest) && DirectoryContentsSame(pickedPath, bundleNaturalDest))
                {
                    LogWrite(Loc.Tf("Gói \"{0}\" đã có trong script\\ cùng nội dung — bỏ qua copy bundle (chỉ cần set đường dẫn shader).", tagName));
                    bundleCopyDir = bundleNaturalDest;
                }
                else
                {
                    var uniqueName = tagName;
                    for (var n = 2; Directory.Exists(Path.Combine(inst, "script", uniqueName)); n++)
                        uniqueName = $"{tagName} ({n})";
                    bundleCopyDir = Path.Combine(inst, "script", uniqueName);
                    var beforeCopied = stats.BundleCopied;
                    CopyPreservingExisting(pickedPath, bundleCopyDir, stats, countAsBundle: true);
                    LogWrite(Loc.Tf("Copy bundle import: {0} (thêm {1} file, giữ nguyên {2} file đã có).", bundleCopyDir, stats.BundleCopied - beforeCopied, stats.BundleKept));
                }
            }
            else return (Loc.T("đường dẫn không tồn tại: ") + pickedPath, "");
            if (units.Count == 0) return (Loc.T("gói này không có preset nào nhập được."), "");
            var importedNames = new List<(string Name, string Author, string Desc, string Source, string Page)>();
            foreach (var unit in units)
            {
                var baseName = SafePresetFolderName(unit.RawName);
                var naturalDest = Path.Combine(presetsRoot, baseName);
                var sameContent = unit.SourceDir is not null
                    ? Directory.Exists(naturalDest) && DirectoryContentsSame(unit.SourceDir, naturalDest)
                    : Directory.Exists(naturalDest) &&
                      File.Exists(Path.Combine(naturalDest, Path.GetFileName(unit.SingleFile!))) &&
                      new FileInfo(unit.SingleFile!).Length ==
                      new FileInfo(Path.Combine(naturalDest, Path.GetFileName(unit.SingleFile!))).Length;
                if (sameContent)
                {
                    stats.SameAsExisting++;
                    LogWrite(Loc.Tf("Preset \"{0}\" đã có sẵn cùng nội dung — không nhập lại.", baseName));
                    continue;
                }
                var destName = MakeUniquePresetName(baseName, presetsRoot, sourceTagRaw);
                var dest = Path.Combine(presetsRoot, destName);
                if (unit.SourceDir is not null)
                    CopyPreservingExisting(unit.SourceDir, dest, stats);
                else
                {
                    Directory.CreateDirectory(dest);
                    var target = Path.Combine(dest, Path.GetFileName(unit.SingleFile!));
                    if (!File.Exists(target))
                    {
                        File.Copy(unit.SingleFile!, target, overwrite: false);
                        stats.PresetFilesCopied++;
                    }
                    else stats.PresetFilesKept++;
                }
                LogWrite($"Import preset \"{destName}\" → {dest}");
                importedNames.Add((destName, unit.Author, unit.Description, unit.Source, unit.SourcePage));
                stats.NewNames.Add(destName);
                stats.Imported++;
            }
            string? effectDir = null, textureDir = null;
            if (bundleCopyDir is not null)
            {
                effectDir = FindBundleShaderSubDir(bundleCopyDir, "Shaders");
                textureDir = FindBundleShaderSubDir(bundleCopyDir, "Textures");
                if (effectDir is not null || textureDir is not null)
                {
                    var iniError = AppendGameIniSearchPaths(GameIniPath(), effectDir, textureDir);
                    if (iniError is not null)
                        return (Loc.T("import preset ok NHƯNG không ghi được đường dẫn shader vào ReShade.ini của game: ") + iniError, "");
                }
            }
            if (importedNames.Count > 0)
                AppendCatalogEntries(presetsRoot, importedNames);
            var summary = Loc.Tf("nhập {0} preset mới", stats.Imported)
                + (stats.NewNames.Count > 0 ? ": " + string.Join(", ", stats.NewNames) : "")
                + Loc.Tf(", {0} file chép, {1} file giữ nguyên", stats.PresetFilesCopied, stats.PresetFilesKept)
                + (stats.SameAsExisting > 0 ? Loc.Tf(", {0} gói trùng nội dung bỏ qua", stats.SameAsExisting) : "");
            if (bundleCopyDir is not null)
            {
                summary += Loc.Tf("; bundle copy tại script\\{0}", Path.GetFileName(bundleCopyDir));
                if (effectDir is not null || textureDir is not null)
                {
                    if (effectDir is not null) summary += $"; EffectSearchPaths += {effectDir}";
                    if (textureDir is not null) summary += $"; TextureSearchPaths += {textureDir}";
                }
                else summary += "; gói không có thư mục Shaders/Textures — preset dùng shader chuẩn của StarLuxe.";
            }
            return (null, summary);
        }
        catch (Exception ex)
        {
            LogWrite("ImportExternalPresets lỗi: " + ex);
            return (ex.Message, "");
        }
    }
    private static string? FindBundleShaderSubDir(string bundleDir, string name)
    {
        foreach (var direct in new[]
        {
            Path.Combine(bundleDir, "reshade-shaders", name),
            Path.Combine(bundleDir, name)
        })
            if (Directory.Exists(direct)) return direct;
        var queue = new Queue<(string Dir, int Depth)>();
        queue.Enqueue((bundleDir, 0));
        while (queue.Count > 0)
        {
            var (dir, depth) = queue.Dequeue();
            if (depth > 3) continue;
            foreach (var sub in Directory.EnumerateDirectories(dir))
            {
                if (File.GetAttributes(sub).HasFlag(FileAttributes.ReparsePoint)) continue;
                if (string.Equals(Path.GetFileName(sub), name, StringComparison.OrdinalIgnoreCase))
                    return sub;
                queue.Enqueue((sub, depth + 1));
            }
        }
        return null;
    }
    private string AppendGameIniSearchPaths(string iniPath, string? effectDir, string? textureDir)
    {
        try
        {
            if ((effectDir is null || effectDir.Length == 0) && (textureDir is null || textureDir.Length == 0))
                return null!;
            if (iniPath.Length == 0)
                return Loc.T("launcher chưa cấu hình game hợp lệ (tab Cài đặt) nên không ghi được đường dẫn shader.");
            if (!File.Exists(iniPath))
            {
                var inst = ResolveInstallDir();
                var sourceIni = Path.Combine(inst, "script", "ReShade.ini");
                if (!File.Exists(sourceIni))
                    return Loc.T("game chưa có ReShade.ini và StarLuxe thiếu «script\\ReShade.ini» mẫu — không tạo được nền.");
                File.Copy(sourceIni, iniPath, overwrite: false);
                LogWrite("Import: game chưa có ReShade.ini — đã copy bản chuẩn StarLuxe về: " + iniPath);
            }
            var text = File.ReadAllText(iniPath);
            var lines = text.Split('\n').ToList();
            var changed = false;
            var inGeneral = false;
            var sawEffect = effectDir is null || effectDir.Length == 0;
            var sawTexture = textureDir is null || textureDir.Length == 0;
            for (var i = 0; i < lines.Count; i++)
            {
                var line = lines[i].TrimEnd('\r');
                if (line.TrimStart().StartsWith('['))
                {
                    inGeneral = line.TrimStart().StartsWith("[GENERAL]", StringComparison.OrdinalIgnoreCase);
                    continue;
                }
                if (!inGeneral) continue;
                var eq = line.IndexOf('=');
                if (eq <= 0) continue;
                var key = line[..eq].Trim();
                var value = line[(eq + 1)..].Trim();
                if (sawEffect is false && key.Equals("EffectSearchPaths", StringComparison.OrdinalIgnoreCase))
                {
                    sawEffect = true;
                    if (!ContainsPathToken(value, effectDir!))
                    {
                        lines[i] = "EffectSearchPaths=" + value + "," + effectDir;
                        changed = true;
                    }
                }
                else if (sawTexture is false && key.Equals("TextureSearchPaths", StringComparison.OrdinalIgnoreCase))
                {
                    sawTexture = true;
                    if (!ContainsPathToken(value, textureDir!))
                    {
                        lines[i] = "TextureSearchPaths=" + value + "," + textureDir;
                        changed = true;
                    }
                }
            }
            if (!sawEffect)
            {
                lines.Add("");
                lines.Add("EffectSearchPaths=" + effectDir);
                changed = true;
            }
            if (!sawTexture)
            {
                lines.Add("TextureSearchPaths=" + textureDir);
                changed = true;
            }
            if (changed)
            {
                File.WriteAllText(iniPath, string.Join("\n", lines), new UTF8Encoding(false));
                LogWrite("Import: đã thêm đường dẫn shader của gói vào ReShade.ini của game"
                    + (effectDir is not null ? " [EffectSearchPaths += " + effectDir + "]" : "")
                    + (textureDir is not null ? " [TextureSearchPaths += " + textureDir + "]" : ""));
            }
            else
                LogWrite("Import: đường dẫn shader của gói đã có sẵn trong ReShade.ini của game — bỏ qua.");
            return null!;
        }
        catch (Exception ex)
        {
            LogWrite("AppendGameIniSearchPaths lỗi: " + ex);
            return ex.Message;
        }
    }
    public static bool IsImportedId(string id) =>
        id.StartsWith("imp_", StringComparison.Ordinal);
    public const string TrashCategory = "starluxepreset";
    public const string TrashResourceCategory = "starluxeresource";
    public async Task<(string? Error, bool WasSelected)> DeleteImportedPresetAsync(string presetName)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(presetName)) return (Loc.T("chưa chỉ định gói cần xóa."), false);
            var inst = ResolveInstallDir();
            if (inst.Length == 0) return (Loc.T("không tìm thấy thư mục StarLuxe."), false);
            var presetsRoot = Path.Combine(inst, PresetsRelative.Replace('/', '\\'));
            var fullDir = Path.GetFullPath(Path.Combine(presetsRoot, presetName));
            if (!fullDir.StartsWith(Path.GetFullPath(presetsRoot) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return (Loc.T("đường dẫn gói không hợp lệ."), false);
            if (!Directory.Exists(fullDir))
                return (Loc.T("gói không còn trong script\\Presets (có thể đã xóa trước đó)."), false);
            var info = GetPresetCatalog().FirstOrDefault(p =>
                string.Equals(p.Name, presetName, StringComparison.OrdinalIgnoreCase));
            if (info is null || !IsImportedId(info.Id))
                return ("\"" + presetName + Loc.T("\" là preset GỐC của StarLuxe — launcher không cho xóa preset gốc."), false);
            var wasSelected = string.Equals(GetSelectedPreset(), presetName, StringComparison.OrdinalIgnoreCase);
            var modFiles = new ModFileService();
            var moved = modFiles.MoveModToTrash(fullDir);
            if (!moved.Success)
                return (Loc.T("chuyển vào Thùng rác của launcher thất bại: ") + moved.Error + Loc.T(" — file có thể đang bị giữ (app StarLuxe hay game đang mở?)."), wasSelected);
            LogWrite(Loc.Tf("Đã chuyển preset import \"{0}\" vào Thùng rác launcher: {1}", presetName, moved.TrashFolder));
            _state.Database.Trash.Insert(0, new TrashEntry
            {
                Id = Guid.NewGuid().ToString("N"),
                ModName = presetName,
                Category = TrashCategory,
                Entity = "",
                OriginalFolder = fullDir,
                TrashFolder = moved.TrashFolder ?? "",
                Icon = "",
                DeletedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
            });
            _state.SaveDatabase();
            RemoveCatalogEntry(presetsRoot, presetName);
            if (wasSelected)
            {
                SetSelectedPreset("");
                await RestoreOriginalPresetAsync();
            }
            return (null, wasSelected);
        }
        catch (Exception ex)
        {
            LogWrite("DeleteImportedPreset lỗi: " + ex);
            return (ex.Message, false);
        }
    }
    private void RemoveCatalogEntry(string presetsRoot, string presetName)
    {
        try { RemoveImportsSidecarEntry(presetsRoot, presetName); }
        catch (Exception ex) { LogWrite("RemoveImportsSidecarEntry lỗi: " + ex.Message); }
        try
        {
            var metaPath = Path.Combine(presetsRoot, "metadata.json");
            if (!File.Exists(metaPath)) return;
            if (JsonNode.Parse(File.ReadAllText(metaPath)) is not JsonObject root) return;
            if (root["presets"] is not JsonArray arr) return;
            JsonNode? victim = null;
            foreach (var item in arr.OfType<JsonObject>())
            {
                var name = item["name"]?.GetValue<string?>() ?? "";
                var id = item["id"]?.GetValue<string?>() ?? "";
                if (string.Equals(name, presetName, StringComparison.OrdinalIgnoreCase) &&
                    id.StartsWith("imp_", StringComparison.Ordinal))
                { victim = item; break; }
            }
            if (victim is null) return;
            arr.Remove(victim);
            File.WriteAllText(metaPath,
                root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }),
                new UTF8Encoding(false));
            LogWrite(Loc.Tf("Đã gỡ entry import \"{0}\" khỏi metadata.json.", presetName));
        }
        catch (Exception ex)
        {
            LogWrite("RemoveCatalogEntry lỗi: " + ex.Message);
        }
    }
    public void ReAppendRestoredPresetEntry(string presetName)
    {
        try
        {
            var inst = ResolveInstallDir();
            if (inst.Length == 0)
            {
                LogWrite("ReAppendRestoredPresetEntry: không tìm thấy thư mục StarLuxe — bỏ qua.");
                return;
            }
            var presetsRoot = Path.Combine(inst, PresetsRelative.Replace('/', '\\'));
            if (!Directory.Exists(Path.Combine(presetsRoot, presetName)))
            {
                LogWrite(Loc.Tf("ReAppendRestoredPresetEntry: thư mục \"{0}\" chưa có trong script\\Presets — bỏ qua.", presetName));
                return;
            }
            AppendCatalogEntries(presetsRoot, new[]
            {
                (presetName,
                 "Import (khôi phục từ Thùng rác launcher)",
                 "Preset import được khôi phục từ Thùng rác của launcher.",
                 "Import (máy cục bộ)",
                 "")
            });
            LogWrite(Loc.Tf("Đã tái lập entry danh mục cho preset khôi phục \"{0}\".", presetName));
        }
        catch (Exception ex)
        {
            LogWrite("ReAppendRestoredPresetEntry lỗi: " + ex.Message);
        }
    }
    private void AppendCatalogEntries(
        string presetsRoot,
        IEnumerable<(string Name, string Author, string Desc, string Source, string Page)> entries)
    {
        try
        {
            var addedNames = new List<string>();
            foreach (var (name, author, desc, source, page) in entries)
            {
                var list = ReadImportsSidecar(presetsRoot);
                if (list.Any(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)))
                {
                    LogWrite(Loc.Tf("Danh mục đã có preset \"{0}\" — không thêm entry trùng.", name));
                    continue;
                }
                list.Add(new ImportMemo(name, author, desc, source, page));
                WriteImportsSidecar(presetsRoot, list);
                addedNames.Add(name);
            }
            if (addedNames.Count > 0)
                LogWrite(Loc.Tf("Danh mục preset: thêm {0} gói import ({1}).", addedNames.Count, string.Join(", ", addedNames)));
        }
        catch (Exception ex)
        {
            LogWrite("AppendCatalogEntries lỗi: " + ex.Message + " — gói đã vào script\\Presets nhưng chưa có chữ ký trong file nhớ.");
        }
    }
    private string? EnsurePresetsJunction(string gameDir, string instDir)
    {
        try
        {
            var linkPath = Path.Combine(gameDir, "Presets");
            var target = Path.Combine(instDir, PresetsRelative.Replace('/', '\\'));
            if (Directory.Exists(linkPath))
            {
                var attrs = File.GetAttributes(linkPath);
                if (!attrs.HasFlag(FileAttributes.ReparsePoint))
                {
                    LogWrite("«Presets» trong game là thư mục thật — giữ nguyên, không đụng.");
                    return null;
                }
                var existing = Directory.ResolveLinkTarget(linkPath, returnFinalTarget: true)?.FullName ?? "";
                if (string.Equals(existing.TrimEnd('\\'), target.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    return null;
                if (existing.Length > 0 && Directory.Exists(existing))
                {
                    LogWrite(Loc.Tf("«Presets» hiện trỏ tới \"{0}\" (khác target mong muốn) — giữ nguyên.", existing));
                    return null;
                }
                LogWrite(Loc.Tf("«Presets» trỏ tới \"{0}\" (target không còn) — tự lành: tạo lại trỏ \"{1}\".", existing, target));
                Directory.Delete(linkPath, recursive: false);
            }
            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c mklink /J \"{linkPath}\" \"{target}\"",
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var proc = Process.Start(psi);
            if (proc is null) return Loc.T("không khởi chạy được cmd để tạo junction «Presets».");
            proc.StandardOutput.ReadToEnd();
            proc.StandardError.ReadToEnd();
            proc.WaitForExit(5000);
            if (!Directory.Exists(linkPath))
                return Loc.T("tạo junction «Presets» thất bại (chi tiết trong starluxe-bridge.log).");
            LogWrite("Đã tạo junction " + linkPath + " → " + target);
            return null;
        }
        catch (Exception ex)
        {
            LogWrite("EnsurePresetsJunction lỗi: " + ex.Message);
            return ex.Message;
        }
    }
    private string GameIniPath()
    {
        var gameExe = _state.Database.Settings.GameExe ?? "";
        if (string.IsNullOrWhiteSpace(gameExe) || !File.Exists(gameExe)) return "";
        return Path.Combine(Path.GetDirectoryName(gameExe)!, "ReShade.ini");
    }
    public async Task<(string? Error, bool Applied)> ApplySelectedPresetAsync()
    {
        try
        {
            var iniPath = GameIniPath();
            if (iniPath.Length == 0)
                return (Loc.T("launcher chưa cấu hình game hợp lệ (tab Cài đặt)."), false);
            var inst = ResolveInstallDir();
            if (inst.Length == 0) return (Loc.T("không tìm thấy thư mục StarLuxe."), false);
            var selected = GetSelectedPreset();
            if (selected.Length == 0)
                return (Loc.T("chưa chọn gói preset nào trong tab StarLuxe."), false);
            if (!IsPresetDownloaded(selected))
                return (Loc.T("gói \"") + selected + Loc.T("\" chưa tải về — bấm nút tải gói trong tab StarLuxe."), false);
            var gameDir = Path.GetDirectoryName(iniPath)!;
            var junctionError = EnsurePresetsJunction(gameDir, inst);
            if (junctionError is not null) return (junctionError, false);
            var presetDir = Path.Combine(inst, PresetsRelative.Replace('/', '\\'), selected);
            var presetIni = Directory.EnumerateFiles(presetDir, "*.ini", SearchOption.AllDirectories)
                .OrderBy(f => !Path.GetFileNameWithoutExtension(f)
                    .Equals(selected, StringComparison.OrdinalIgnoreCase))
                .ThenBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
                .First();
            var presetsRoot = Path.Combine(inst, PresetsRelative.Replace('/', '\\'));
            var presetRelative = Path.GetRelativePath(presetsRoot, presetIni);
            var presetPathValue = ".\\Presets\\" + presetRelative;
            if (!File.Exists(iniPath))
            {
                var sourceIni = Path.Combine(inst, "script", "ReShade.ini");
                if (!File.Exists(sourceIni))
                    return (Loc.T("StarLuxe thiếu «script\\ReShade.ini» mẫu."), false);
                File.Copy(sourceIni, iniPath, overwrite: false);
                LogWrite("Đã copy ReShade.ini chuẩn của StarLuxe vào thư mục game: " + iniPath);
            }
            var text = await File.ReadAllTextAsync(iniPath);
            var state = _state.Database.Settings;
            if (string.IsNullOrEmpty(state.StarLuxeOriginalPresetPath))
            {
                var original = ReadIniGeneralValue(text, "PresetPath") ?? "";
                state.StarLuxeOriginalPresetPath = original;
                _state.SaveDatabase();
                LogWrite("Đã nắm giữ PresetPath gốc: \"" + original + "\"");
            }
            var shadersRoot = Path.Combine(inst, "script", "reshade-shaders").TrimEnd('\\');
            var shaderWant = shadersRoot + @"\Shaders\**";
            var texWant = shadersRoot + @"\Textures\**";
            var (newText, changed) = EditIniGeneralKeys(text, presetPathValue, shaderWant, texWant);
            if (changed)
            {
                await File.WriteAllTextAsync(iniPath, newText, new UTF8Encoding(false));
                LogWrite(Loc.Tf("Đã áp preset \"{0}\" vào ReShade.ini (PresetPath={1}).", selected, presetPathValue));
            }
            return (null, true);
        }
        catch (Exception ex)
        {
            LogWrite("Áp preset thất bại: " + ex);
            return (ex.Message, false);
        }
    }
    public async Task RestoreOriginalPresetAsync()
    {
        try
        {
            var iniPath = GameIniPath();
            if (iniPath.Length == 0 || !File.Exists(iniPath)) return;
            var original = _state.Database.Settings.StarLuxeOriginalPresetPath;
            if (original.Length == 0) return;
            var text = await File.ReadAllTextAsync(iniPath);
            var current = ReadIniGeneralValue(text, "PresetPath") ?? "";
            var isOurs = current.StartsWith(".\\Presets\\", StringComparison.OrdinalIgnoreCase)
                || current.StartsWith("./Presets/", StringComparison.OrdinalIgnoreCase);
            if (!isOurs)
            {
                LogWrite("Không phục hồi PresetPath (giá trị hiện tại không phải do launcher đặt): \""
                    + current + "\"");
                return;
            }
            if (string.Equals(current, original, StringComparison.OrdinalIgnoreCase))
            {
                _state.Database.Settings.StarLuxeOriginalPresetPath = "";
                _state.SaveDatabase();
                return;
            }
            var (newText, _) = EditIniGeneralKeys(text, original, null, null);
            if (!string.Equals(newText, text, StringComparison.Ordinal))
                await File.WriteAllTextAsync(iniPath, newText, new UTF8Encoding(false));
            _state.Database.Settings.StarLuxeOriginalPresetPath = "";
            _state.SaveDatabase();
            LogWrite("Đã phục hồi PresetPath gốc: \"" + original + "\"");
        }
        catch (Exception ex)
        {
            LogWrite("Phục hồi PresetPath thất bại: " + ex.Message);
        }
    }
    private static (string Text, bool Changed) EditIniGeneralKeys(
        string text, string? presetPathValue, string? shaderPathWant, string? texturePathWant)
    {
        var lines = text.Split('\n').ToList();
        var changed = false;
        var inGeneral = false;
        var generalEndExclusive = -1;
        var sawPresetKey = false;
        var sawShaderPath = shaderPathWant is null;
        var sawTexturePath = texturePathWant is null;
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i].TrimEnd('\r');
            if (line.TrimStart().StartsWith('['))
            {
                if (inGeneral) { generalEndExclusive = i; inGeneral = false; }
                inGeneral = line.TrimStart().StartsWith("[GENERAL]", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (!inGeneral) continue;
            var eq = line.IndexOf('=');
            if (eq <= 0) continue;
            var key = line[..eq].Trim();
            var value = line[(eq + 1)..].Trim();
            if (presetPathValue is not null &&
                key.Equals("PresetPath", StringComparison.OrdinalIgnoreCase))
            {
                sawPresetKey = true;
                if (!string.Equals(value, presetPathValue, StringComparison.OrdinalIgnoreCase))
                {
                    lines[i] = "PresetPath=" + presetPathValue;
                    changed = true;
                }
            }
            else if (shaderPathWant is not null &&
                     key.Equals("EffectSearchPaths", StringComparison.OrdinalIgnoreCase))
            {
                sawShaderPath = true;
                if (!ContainsPathToken(value, shaderPathWant))
                {
                    lines[i] = "EffectSearchPaths=" + value + "," + shaderPathWant;
                    changed = true;
                }
            }
            else if (texturePathWant is not null &&
                     key.Equals("TextureSearchPaths", StringComparison.OrdinalIgnoreCase))
            {
                sawTexturePath = true;
                if (!ContainsPathToken(value, texturePathWant))
                {
                    lines[i] = "TextureSearchPaths=" + value + "," + texturePathWant;
                    changed = true;
                }
            }
        }
        if (presetPathValue is not null && !sawPresetKey)
        {
            var headerIdx = lines.FindIndex(l =>
                l.TrimEnd('\r').TrimStart().Equals("[GENERAL]", StringComparison.OrdinalIgnoreCase));
            if (headerIdx >= 0)
            {
                lines.Insert(headerIdx + 1, "PresetPath=" + presetPathValue);
                changed = true;
            }
        }
        if (shaderPathWant is not null && !sawShaderPath)
        {
            lines.Add("");
            lines.Add("EffectSearchPaths=" + shaderPathWant);
            changed = true;
        }
        if (texturePathWant is not null && !sawTexturePath)
        {
            lines.Add("TextureSearchPaths=" + texturePathWant);
            changed = true;
        }
        _ = generalEndExclusive;
        return (string.Join("\n", lines), changed);
    }
    private static bool ContainsPathToken(string list, string want)
    {
        var wantNorm = NormalizePathToken(want);
        return list.Split(',')
            .Select(t => NormalizePathToken(t.Trim()))
            .Any(t => t.Length > 0 && string.Equals(t, wantNorm, StringComparison.OrdinalIgnoreCase));
    }
    private static string NormalizePathToken(string path) =>
        path.Replace('/', '\\').Trim().TrimEnd('\\');
    private static string? ReadIniGeneralValue(string text, string key)
    {
        var inGeneral = false;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r').Trim();
            if (line.StartsWith('['))
            {
                inGeneral = line.Equals("[GENERAL]", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (!inGeneral) continue;
            var eq = line.IndexOf('=');
            if (eq <= 0) continue;
            if (line[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                return line[(eq + 1)..].Trim();
        }
        return null;
    }
    public void OnPreLaunch()
    {
        try
        {
            var settings = _state.Database.Settings;
            _ = Task.Run(async () =>
            {
                try { await SyncGamePathAsync(); }
                catch (Exception ex) { LogWrite("Đồng bộ đường dẫn (nền) lỗi: " + ex.Message); }
                try
                {
                    if (settings.StarLuxeApplyPreset) await ApplySelectedPresetAsync();
                    else await RestoreOriginalPresetAsync();
                }
                catch (Exception ex) { LogWrite("Áp/hoàn tác preset (nền) lỗi: " + ex.Message); }
            });
            if (!settings.StarLuxeAutoInject) return;
            ArmInjectWatchdog();
        }
        catch (Exception ex)
        {
            LogWrite("OnPreLaunch lỗi: " + ex);
        }
    }
    private void ArmInjectWatchdog()
    {
        var inst = ResolveInstallDir();
        if (inst.Length == 0)
        {
            WarnOncePerSession(Loc.T("công tắc \"tự tiêm\" đang bật nhưng không tìm thấy thư mục StarLuxe cạnh bản cài launcher."));
            return;
        }
        var dll = Path.Combine(inst, "script", "ReShade64.dll");
        if (!File.Exists(dll))
        {
            WarnOncePerSession(Loc.T("thiếu «script\\ReShade64.dll» — mở app StarLuxe để nó tự khôi phục/bản cập nhật."));
            return;
        }
        var gameExe = _state.Database.Settings.GameExe ?? "";
        if (string.IsNullOrWhiteSpace(gameExe) || !File.Exists(gameExe))
        {
            LogWrite("Tự tiêm bỏ qua: launcher chưa cấu hình game hợp lệ.");
            return;
        }
        var processName = Path.GetFileNameWithoutExtension(gameExe);
        _watchCts?.Cancel();
        _watchCts = new CancellationTokenSource();
        var token = _watchCts.Token;
        LogWrite(Loc.Tf("Bắt đầu canh tiến trình \"{0}\" để tiêm {1}...", processName, dll));
        _ = Task.Run(async () => await WatchAndInjectAsync(processName, dll, token), token);
    }
    private async Task WatchAndInjectAsync(string processName, string dllPath, CancellationToken token)
    {
        try
        {
            var deadline = DateTime.UtcNow.AddSeconds(MaxGameWaitSeconds);
            int? pid = null;
            while (DateTime.UtcNow < deadline && !token.IsCancellationRequested)
            {
                if (!_state.Database.Settings.StarLuxeAutoInject)
                {
                    LogWrite("Công tắc tự tiêm bị tắt giữa nhịp — dừng canh game.");
                    return;
                }
                var processes = Process.GetProcessesByName(processName);
                if (processes.Length > 0)
                {
                    pid = processes[0].Id;
                    foreach (var p in processes) p.Dispose();
                    break;
                }
                foreach (var p in processes) p.Dispose();
                await Task.Delay(500, token);
            }
            if (token.IsCancellationRequested) return;
            if (pid is null)
            {
                WarnOncePerSession(Loc.Tf("không thấy tiến trình \"{0}\" trong {1}s — không tiêm.", processName, MaxGameWaitSeconds));
                return;
            }
            var injected = await InjectAndVerifyAsync(pid.Value, dllPath, token);
            if (injected)
            {
                LogWrite(Loc.Tf("✅ Đã tiêm {0} vào \"{1}\" (pid={2}) — xác minh thành công (module hoặc ReShade.log ghi mới).", Path.GetFileName(dllPath), processName, pid));
                _toast.Show("✅ StarLuxe: ReShade đã được tiêm vào game.");
                return;
            }
            WarnOncePerSession(Loc.Tf("tiêm ReShade vào \"{0}\" thất bại sau {1} lần — chi tiết trong starluxe-bridge.log.", processName, MaxInjectRetries));
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            LogWrite("WatchAndInject lỗi ngoài dự kiến: " + ex);
        }
    }
    private async Task<bool> InjectAndVerifyAsync(int pid, string dllPath, CancellationToken token)
    {
        var dllName = Path.GetFileName(dllPath);
        for (var attempt = 1; attempt <= MaxInjectRetries; attempt++)
        {
            if (token.IsCancellationRequested) return false;
            var attemptStartUtc = DateTime.UtcNow;
            var error = TryInjectRemoteLibrary(pid, dllPath, out var exitCode);
            if (error is not null)
            {
                LogWrite(Loc.Tf("Lần {0}/{1}: bước tiêm vấp — {2}", attempt, MaxInjectRetries, error));
                await Task.Delay(RetryDelayMs, token);
                continue;
            }
            LogWrite(Loc.Tf("Lần {0}/{1}: remote thread đã kết thúc (exit=0x{2:X}) — chờ module \"{3}\" xuất hiện trong process…", attempt, MaxInjectRetries, exitCode, dllName));
            var deadline = DateTime.UtcNow.AddSeconds(ModuleWaitSeconds);
            while (DateTime.UtcNow < deadline && !token.IsCancellationRequested)
            {
                if (HasModule(pid, dllName) || IsReShadeLogFresh(attemptStartUtc)) return true;
                var procExited = false;
                try { procExited = Process.GetProcessById(pid).HasExited; }
                catch { procExited = true; }
                if (procExited) break;
                if (exitCode == 0) break;
                await Task.Delay(1000, token);
            }
            LogWrite(Loc.Tf("Lần {0}/{1}: chưa thấy module \"{2}\" trong process (exit=0x{3:X}) — sẽ thử lại.", attempt, MaxInjectRetries, dllName, exitCode));
            await Task.Delay(RetryDelayMs, token);
        }
        return false;
    }
    private static bool HasModule(int pid, string moduleName)
    {
        try
        {
            foreach (var module in Process.GetProcessById(pid).Modules.OfType<ProcessModule>())
            {
                if (module.ModuleName.Equals(moduleName, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        catch {   }
        return false;
    }
    private bool IsReShadeLogFresh(DateTime sinceUtc)
    {
        try
        {
            var gameExe = _state.Database.Settings.GameExe ?? "";
            if (string.IsNullOrWhiteSpace(gameExe)) return false;
            var log = Path.Combine(Path.GetDirectoryName(gameExe) ?? "", "ReShade.log");
            return File.Exists(log) && File.GetLastWriteTimeUtc(log) >= sinceUtc.AddSeconds(-1);
        }
        catch { return false; }
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct STARTUPINFOW
    {
        public uint cb;
        public IntPtr lpReserved;
        public IntPtr lpDesktop;
        public IntPtr lpTitle;
        public uint dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars;
        public uint dwFillAttribute, dwFlags;
        public ushort wShowWindow, cbReserved2;
        public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public IntPtr hProcess, hThread;
        public int dwProcessId, dwThreadId;
    }
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateProcessW(string lpApplicationName, string lpCommandLine,
        IntPtr lpProcessAttributes, IntPtr lpThreadAttributes, bool bInheritHandles, uint dwCreationFlags,
        IntPtr lpEnvironment, string lpCurrentDirectory, ref STARTUPINFOW lpStartupInfo,
        out PROCESS_INFORMATION lpProcessInformation);
    public bool EnsureGameRunsInvoker()
    {
        try
        {
            var exe = _state.Database.Settings.GameExe ?? "";
            if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe)) return false;
            const string layersPath = @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";
            var key = Registry.CurrentUser.OpenSubKey(layersPath, writable: true);
            if (key is null) key = Registry.CurrentUser.CreateSubKey(layersPath, writable: true);
            if (key is null)
            {
                LogWrite("Không mở/ tạo được khoá AppCompatFlags\\Layers (HKCU) — bỏ qua cờ RUNASINVOKER.");
                return false;
            }
            using (key)
            {
                var existing = key.GetValue(exe) as string;
                if (existing is not null && existing.Contains("RUNASINVOKER")) return true;
                key.SetValue(exe, "~ RUNASINVOKER", RegistryValueKind.String);
            }
            LogWrite("Đã ghi cờ tương thích RUNASINVOKER cho \"" + Path.GetFileName(exe) +
                     "\" (HKCU) — từ giờ game bắn thẳng được mà launcher không cần quyền admin.");
            return true;
        }
        catch (Exception ex)
        {
            LogWrite("Ghi cờ RUNASINVOKER lỗi: " + ex.Message);
            return false;
        }
    }
    public static int SpawnGameReturningPid(string exePath, out string? error)
    {
        error = null;
        try
        {
            var si = default(STARTUPINFOW);
            si.cb = (uint)Marshal.SizeOf(typeof(STARTUPINFOW));
            if (!CreateProcessW(exePath, "\"" + exePath + "\"", IntPtr.Zero, IntPtr.Zero,
                    false, 0, IntPtr.Zero, Path.GetDirectoryName(exePath) ?? "", ref si, out var pi))
            {
                error = Loc.Tf("CreateProcessW thất bại (Win32Error={0})", Marshal.GetLastWin32Error());
                return -1;
            }
            var pid = pi.dwProcessId;
            LogStatic(Loc.Tf("Đã bắn game, pid={0}", pid));
            if (pi.hProcess != IntPtr.Zero) CloseHandle(pi.hProcess);
            if (pi.hThread != IntPtr.Zero) CloseHandle(pi.hThread);
            return pid;
        }
        catch (Exception ex)
        {
            error = ex.Message + " (" + ex.GetType().Name + ")";
            return -1;
        }
    }
    public static int SpawnViaShellReturningPid(string exePath, out string? error)
    {
        error = null;
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                WorkingDirectory = Path.GetDirectoryName(exePath) ?? "",
                UseShellExecute = true
            };
            var proc = Process.Start(psi);
            if (proc is null)
            {
                error = "Process.Start trả về null (shell không trả handle)";
                return -1;
            }
            try
            {
                var pid = proc.Id;
                LogStatic($"shell-spawn: game pid={pid}");
                return pid;
            }
            catch (Exception idEx)
            {
                error = "không đọc được PID từ process vừa bắn bằng shell: " + idEx.Message;
                return -1;
            }
            finally
            {
                proc.Dispose();
            }
        }
        catch (Exception ex)
        {
            error = ex.Message + " (" + ex.GetType().Name + ")";
            return -1;
        }
    }
    private static void LogStatic(string message)
    {
        try
        {
            var dir = new DirectoryInfo(Path.GetFullPath(AppContext.BaseDirectory));
            for (var i = 0; i < 6 && dir is not null; i++)
            {
                var candidate = Path.Combine(dir.FullName, "Data Mods");
                if (Directory.Exists(candidate))
                {
                    Directory.CreateDirectory(candidate);
                    File.AppendAllText(Path.Combine(candidate, "starluxe-bridge.log"),
                        $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}\n");
                    return;
                }
                dir = dir.Parent!;
            }
        }
        catch {   }
    }
    private const int KnownPidPollMs = 300;
    private const int KnownPidDeadlineSeconds = 25;
    public void CancelGameWatchdog()
    {
        try
        {
            _watchCts?.Cancel();
            LogWrite("Công tắc tự tiêm được tắt — hủy mọi canh/tiêm ReShade đang chờ.");
        }
        catch (Exception ex)
        {
            LogWrite("CancelGameWatchdog lỗi: " + ex.Message);
        }
    }
    public void ArmInjectForKnownPid(int pid, string processName)
    {
        try
        {
            if (!_state.Database.Settings.StarLuxeAutoInject)
            {
                LogWrite(Loc.Tf("Tự tiêm đang TẮT — bỏ qua tiêm ReShade vào \"{0}\" (pid={1}).", processName, pid));
                return;
            }
            _watchCts?.Cancel();
            _watchCts = new CancellationTokenSource();
            var token = _watchCts.Token;
            LogWrite(Loc.Tf("Nhận PID trực tiếp {0} (\"{1}\") từ luồng bắn game — tiêm sớm nhất có thể…", pid, processName));
            _ = Task.Run(async () => await InjectKnownPidAsync(pid, token), token);
        }
        catch (Exception ex)
        {
            LogWrite("ArmInjectForKnownPid lỗi: " + ex);
        }
    }
    private async Task InjectKnownPidAsync(int pid, CancellationToken token)
    {
        var inst = ResolveInstallDir();
        if (inst.Length == 0)
        {
            WarnOncePerSession(Loc.T("công tắc tự tiêm đang bật nhưng không tìm thấy thư mục StarLuxe cạnh bản cài launcher."));
            return;
        }
        var dll = Path.Combine(inst, "script", "ReShade64.dll");
        if (!File.Exists(dll))
        {
            WarnOncePerSession(Loc.T("thiếu «script\\ReShade64.dll» — mở app StarLuxe để nó tự khôi phục/bản cập nhật."));
            return;
        }
        var dllName = Path.GetFileName(dll);
        var armUtc = DateTime.UtcNow;
        var deniedStreak = 0;
        var deadline = DateTime.UtcNow.AddSeconds(KnownPidDeadlineSeconds);
        var attempt = 0;
        string? lastLoggedError = null;
        while (DateTime.UtcNow < deadline && !token.IsCancellationRequested)
        {
            attempt++;
            if (!_state.Database.Settings.StarLuxeAutoInject)
            {
                LogWrite("Công tắc tự tiêm bị tắt giữa nhịp — dừng tiêm.");
                return;
            }
            try
            {
                if (Process.GetProcessById(pid).HasExited)
                {
                    WarnOncePerSession(Loc.T("game thoát ngay sau lúc bắn (game cũ còn chạy chiếm single-instance?) — hãy đóng game cũ rồi bấm Bắt Đầu Game một lần nữa."));
                    LogWrite("Process thoát sớm — dừng tiêm.");
                    return;
                }
            }
            catch
            {
                WarnOncePerSession(Loc.T("game thoát ngay sau lúc bắn — dừng tiêm."));
                return;
            }
            var error = TryInjectRemoteLibrary(pid, dll, out var exitCode);
            var moduleSeen = HasModule(pid, dllName);
            var logSeen = !moduleSeen && IsReShadeLogFresh(armUtc);
            if (error is null && (moduleSeen || logSeen))
            {
                LogWrite(Loc.Tf("✅ Đã tiêm {0} (pid={1}) sau {2} nhịp — bằng chứng: ", dllName, pid, attempt) +
                         (moduleSeen
                             ? "module hiển diện trong danh sách module của process."
                             : "ReShade.log của game được ghi mới ngay sau tiêm (anti-cheat cản việc liệt kê module nhưng dll THẬT SỰ đã nạp). ") +
                         "Anti-cheat chưa kịp chặn vì đã tiêm ngay khoảnh khắc sinh.");
                _toast.Show("✅ StarLuxe: ReShade đã được tiêm vào game.");
                return;
            }
            if (error is not null)
            {
                if (error.Contains("OpenProcess", StringComparison.OrdinalIgnoreCase)) deniedStreak++;
                if (deniedStreak == 10)
                    WarnOncePerSession(Loc.T("OpenProcess bị từ chối liên tục ~3s — nhịp 300ms không lọt qua: launcher thiếu quyền ") +
                                       "(game chạy elevated?) hoặc anti-cheat đã chặn hẳn. Hãy chạy launcher bằng \"Run as administrator\".");
                if (error != lastLoggedError)
                {
                    LogWrite(Loc.Tf("Nhịp {0}: {1}", attempt, error));
                    lastLoggedError = error;
                }
            }
            else if (exitCode == 0)
            {
                if (lastLoggedError is null)
                {
                    LogWrite("Nhịp " + attempt + ": remote thread chạy nhưng LoadLibraryW trả 0 (process còn " +
                             "đang nạp ban đầu) — thử lại tiếp.");
                    lastLoggedError = "LoadLibraryW trả 0";
                }
            }
            else if (lastLoggedError is null)
            {
                LogWrite(Loc.Tf("Nhịp {0}: remote thread trả 0x{1:X} nhưng module chưa thấy — thử lại (process ", attempt, exitCode) +
                         "có thể đang giữ loader-lock).");
                lastLoggedError = "module chua duoc xac minh";
            }
            await Task.Delay(KnownPidPollMs, token);
        }
        WarnOncePerSession(Loc.T("tiêm ReShade thất bại sau ~") + KnownPidDeadlineSeconds + Loc.T("s (anti-cheat đã chặn OpenProcess?) — ") +
            "chi tiết trong starluxe-bridge.log.");
    }
    private const uint ProcessAllAccess = 0x001F0FFF;
    private const uint MemCommit = 0x1000, MemReserve = 0x2000, MemRelease = 0x8000;
    private const uint PageReadWrite = 0x04;
    private const uint StillActive = 0x00000103;
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, int processId);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr VirtualAllocEx(IntPtr hProcess, IntPtr lpAddress, nuint dwSize,
        uint allocationType, uint protect);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool VirtualFreeEx(IntPtr hProcess, IntPtr lpAddress, nuint dwSize, uint freeType);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WriteProcessMemory(IntPtr hProcess, IntPtr lpBaseAddress, byte[] lpBuffer,
        nuint nSize, out nint lpNumberOfBytesWritten);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string lpModuleName);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Ansi)]
    private static extern IntPtr GetProcAddress(IntPtr hModule, string lpProcName);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateRemoteThread(IntPtr hProcess, IntPtr lpThreadAttributes,
        nuint dwStackSize, IntPtr lpStartAddress, IntPtr lpParameter, uint dwCreationFlags, out uint lpThreadId);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetExitCodeThread(IntPtr hThread, out int lpExitCode);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);
    private string? TryInjectRemoteLibrary(int pid, string dllPath, out int exitCode)
    {
        exitCode = 0;
        IntPtr proc = IntPtr.Zero, remoteMem = IntPtr.Zero, thread = IntPtr.Zero;
        try
        {
            proc = OpenProcess(ProcessAllAccess, false, pid);
            if (proc == IntPtr.Zero)
                return Loc.Tf("OpenProcess({0}) thất bại (Win32Error={1})", pid, Marshal.GetLastWin32Error());
            var pathBytes = Encoding.Unicode.GetBytes(dllPath + "\0");
            remoteMem = VirtualAllocEx(proc, IntPtr.Zero, (nuint)pathBytes.Length,
                MemCommit | MemReserve, PageReadWrite);
            if (remoteMem == IntPtr.Zero)
                return Loc.Tf("VirtualAllocEx thất bại (Win32Error={0})", Marshal.GetLastWin32Error());
            if (!WriteProcessMemory(proc, remoteMem, pathBytes, (nuint)pathBytes.Length, out _))
                return Loc.Tf("WriteProcessMemory thất bại (Win32Error={0})", Marshal.GetLastWin32Error());
            var kernel32 = GetModuleHandleW("kernel32.dll");
            var loadLibrary = kernel32 == IntPtr.Zero ? IntPtr.Zero : GetProcAddress(kernel32, "LoadLibraryW");
            if (loadLibrary == IntPtr.Zero)
                return Loc.Tf("GetProcAddress(\"LoadLibraryW\") thất bại (Win32Error={0})", Marshal.GetLastWin32Error());
            thread = CreateRemoteThread(proc, IntPtr.Zero, 0, loadLibrary, remoteMem, 0, out _);
            if (thread == IntPtr.Zero)
                return Loc.Tf("CreateRemoteThread thất bại (Win32Error={0})", Marshal.GetLastWin32Error());
            var wait = WaitForSingleObject(thread, 15000);
            if (wait == 258)
            {
                exitCode = (int)StillActive;
                return null;
            }
            if (!GetExitCodeThread(thread, out exitCode))
                return Loc.Tf("GetExitCodeThread thất bại (Win32Error={0})", Marshal.GetLastWin32Error());
            return null;
        }
        finally
        {
            if (thread != IntPtr.Zero) CloseHandle(thread);
            if (remoteMem != IntPtr.Zero && proc != IntPtr.Zero)
                VirtualFreeEx(proc, remoteMem, 0, MemRelease);
            if (proc != IntPtr.Zero) CloseHandle(proc);
        }
    }
    public Task<string> BuildStatusTextAsync() => Task.Run(() =>
    {
        var lines = new List<string>();
        try
        {
            var settings = _state.Database.Settings;
            var inst = ResolveInstallDir();
            lines.Add("Thư mục StarLuxe : " + (inst.Length > 0
                ? "✅ " + inst
                : "❌ không thấy thư mục «StarLuxe» cạnh bản cài launcher"));
            if (inst.Length > 0)
            {
                var node = LoadStarLuxeSettingsNode();
                lines.Add("settings.json    : " + (node is not null
                    ? "✅ hợp lệ" : "❌ thiếu hoặc hỏng cú pháp JSON"));
                var dll = Path.Combine(inst, "script", "ReShade64.dll");
                lines.Add("ReShade64.dll    : " + (File.Exists(dll)
                    ? "✅ sẵn sàng để tiêm"
                    : "❌ thiếu — mở app StarLuxe để nó tự tải lại"));
            }
            else
            {
                lines.Add("settings.json    : (thư mục chưa có — bỏ qua)");
            }
            var gameExe = settings.GameExe ?? "";
            lines.Add("Game (Cài đặt)   : " + (string.IsNullOrWhiteSpace(gameExe)
                ? "❌ chưa cấu hình trong tab Cài đặt"
                : File.Exists(gameExe) ? "✅ " + gameExe : "⚠️ không tồn tại: " + gameExe));
            var presets = GetPresetCatalog();
            var downloaded = presets.Where(p => p.IsDownloaded).ToList();
            lines.Add(presets.Count == 0
                ? "Gói preset       : ⚠️ chưa đọc được metadata.json (script/Presets)"
                : Loc.Tf("Gói preset       : {0}/{1} đã tải — ", downloaded.Count, presets.Count) +
                  (downloaded.Count > 0 ? string.Join(", ", downloaded.Select(p => p.Name)) : "(chưa gói nào)"));
            var selected = GetSelectedPreset();
            lines.Add("Preset đang chọn : " + (selected.Length > 0 ? selected : "(không chọn)"));
            lines.Add("Tự tiêm khi vào game : " + (settings.StarLuxeAutoInject ? "🟢 BẬT" : "⚪ TẮT")
                + "  |  Áp preset vào game : " + (settings.StarLuxeApplyPreset ? "🟢 BẬT" : "⚪ TẮT"));
            if (settings.StarLuxeApplyPreset)
            {
                var saved = settings.StarLuxeOriginalPresetPath;
                lines.Add("PresetPath gốc của game : " +
                    (saved.Length > 0 ? saved : "(chưa đè vào — không cần phục hồi)"));
            }
        }
        catch (Exception ex)
        {
            lines.Add("(lỗi dựng trạng thái: " + ex.Message + ")");
        }
        return string.Join("\n", lines);
    });
    public string? OpenStarLuxeApp()
    {
        var inst = ResolveInstallDir();
        if (inst.Length == 0) return Loc.T("không tìm thấy thư mục StarLuxe.");
        var exe = Path.Combine(inst, "Starluxe.exe");
        if (!File.Exists(exe)) return Loc.T("thiếu Starluxe.exe trong thư mục StarLuxe.");
        try
        {
            Process.Start(new ProcessStartInfo { FileName = exe, UseShellExecute = true });
            return null;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }
    public string? OpenInstallFolder()
    {
        var inst = ResolveInstallDir();
        if (inst.Length == 0) return Loc.T("không tìm thấy thư mục StarLuxe.");
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = "\"" + inst + "\"",
                UseShellExecute = true
            });
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }
    public sealed record StarLuxeResourceProgress(string Text, double? Percent);
    public string GetSystemDir()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        for (var level = 0; dir is not null && level < 15; level++, dir = dir.Parent)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "System")))
                return Path.Combine(dir.FullName, "System");
        }
        return "";
    }
    public string GetResourceRoot()
    {
        var sysDir = GetSystemDir();
        return sysDir.Length == 0 ? "" : Path.Combine(sysDir, InstallFolderName);
    }
    public bool IsResourceInstalled() => ResolveInstallDir().Length > 0;
    public async Task<(string? Error, int FileCount, long TotalBytes)> DownloadResourceAsync(
        IProgress<StarLuxeResourceProgress>? progress)
    {
        var workDir = "";
        var keepTempOnError = false;
        try
        {
            var sysDir = GetSystemDir();
            if (sysDir.Length == 0)
                return (Loc.T("không tìm thấy thư mục System của launcher."), 0, 0);
            workDir = Path.Combine(Path.GetDirectoryName(sysDir)!, "StarLuxe.download");
            TryDeleteDirQuiet(workDir, 3, 300);
            Directory.CreateDirectory(workDir);
            var zipPath = Path.Combine(workDir, "StarLuxe.zip");
            var extractDir = Path.Combine(workDir, "extract");
            progress?.Report(new StarLuxeResourceProgress("⬇ Đang tải «StarLuxe.zip» từ GitHub…", null));
            using (var resp = await Http.GetAsync(ResourceDownloadUrl, HttpCompletionOption.ResponseHeadersRead))
            {
                if (!resp.IsSuccessStatusCode)
                    return (Loc.T("GitHub trả lỗi ") + (int)resp.StatusCode + Loc.T(" — không tải được «StarLuxe.zip». ") +
                            "Kiểm tra kết nối mạng rồi thử lại.", 0, 0);
                var total = resp.Content.Headers.ContentLength ?? 0;
                await using var source = await resp.Content.ReadAsStreamAsync();
                await using var file = File.Create(zipPath);
                var buffer = new byte[1024 * 1024];
                long received = 0;
                var lastPercent = -1;
                int read;
                while ((read = await source.ReadAsync(buffer)) > 0)
                {
                    await file.WriteAsync(buffer.AsMemory(0, read));
                    received += read;
                    var percent = total > 0 ? (int)(100 * received / total) : -1;
                    if (percent == lastPercent) continue;
                    lastPercent = percent;
                    progress?.Report(new StarLuxeResourceProgress(percent >= 0
                        ? Loc.Tf("⬇ Tải {0} / {1} ({2}%)", FormatBytes(received), FormatBytes(total), percent)
                        : Loc.Tf("⬇ Tải {0}…", FormatBytes(received)), percent >= 0 ? percent : (double?)null));
                }
            }
            if (new FileInfo(zipPath).Length == 0)
                return (Loc.T("file tải về rỗng — kiểm tra kết nối mạng rồi thử lại."), 0, 0);
            progress?.Report(new StarLuxeResourceProgress("📦 Đang giải nén «StarLuxe.zip»…", null));
            ZipFile.ExtractToDirectory(zipPath, extractDir);
            var src = FindResourceContentDir(extractDir, workDir);
            if (src is null)
            {
                keepTempOnError = true;
                var listing = "";
                try
                {
                    listing = string.Join(" | ", Directory.EnumerateFileSystemEntries(extractDir)
                        .Select(p => Path.GetFileName(p))
                        .Take(10));
                }
                catch { }
                return (Loc.T("cấu trúc «StarLuxe.zip» không như kỳ vọng — không tìm thấy nội dung StarLuxe (gốc gói: ")
                    + listing + "). File tải về được GIỮ lại để kiểm tra tại: " + workDir, 0, 0);
            }
            var fileCount = 0;
            try { fileCount = Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories).Count(); }
            catch { }
            if (fileCount == 0)
                return (Loc.T("gói «StarLuxe.zip» tải về trống — thử lại sau."), 0, 0);
            progress?.Report(new StarLuxeResourceProgress("🔧 Đang cài tài nguyên vào thư mục System…", null));
            var dest = Path.Combine(sysDir, InstallFolderName);
            var asideOld = "";
            if (Directory.Exists(dest))
            {
                asideOld = Path.Combine(sysDir, InstallFolderName + ".cũ " + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
                Directory.Move(dest, asideOld);
            }
            try { Directory.Move(src, dest); }
            catch
            {
                if (asideOld.Length > 0 && !Directory.Exists(dest))
                    Directory.Move(asideOld, dest);
                throw;
            }
            if (asideOld.Length > 0)
            {
                PreserveUserResourceFiles(asideOld, dest);
                TryDeleteDirQuiet(asideOld, 3, 300);
            }
            LogWrite(Loc.Tf("Đã tải & cài tài nguyên StarLuxe ({0} file) vào {1}.", fileCount, dest));
            return (null, fileCount, new FileInfo(zipPath).Length);
        }
        catch (Exception ex)
        {
            LogWrite("Tải/cài tài nguyên StarLuxe thất bại: " + ex.Message);
            return (ex.Message, 0, 0);
        }
        finally
        {
            if (workDir.Length > 0 && !keepTempOnError)
                TryDeleteDirQuiet(workDir, 2, 300);
        }
    }
    public async Task<(string? Error, string? TrashFolder)> UninstallResourceAsync()
    {
        try
        {
            var inst = ResolveInstallDir();
            if (inst.Length == 0)
                return (Loc.T("không tìm thấy thư mục StarLuxe để gỡ."), null);
            CancelGameWatchdog();
            await RestoreOriginalPresetAsync();
            var modFiles = new ModFileService();
            var moved = modFiles.MoveModToTrash(inst);
            if (!moved.Success)
                return (Loc.T("chuyển vào Thùng rác của launcher thất bại: ") + moved.Error +
                        " — nếu app Starluxe.exe hay cửa sổ file nào đang mở từ thư mục đó, hãy đóng hết rồi thử lại.", null);
            LogWrite("Đã gỡ tài nguyên StarLuxe → Thùng rác launcher: " + moved.TrashFolder);
            _state.Database.Trash.Insert(0, new TrashEntry
            {
                Id = Guid.NewGuid().ToString("N"),
                ModName = "Tài nguyên StarLuxe",
                Category = TrashResourceCategory,
                Entity = "",
                OriginalFolder = inst,
                TrashFolder = moved.TrashFolder ?? "",
                Icon = "",
                DeletedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
            });
            var settings = _state.Database.Settings;
            settings.StarLuxeAutoInject = false;
            settings.StarLuxeApplyPreset = false;
            settings.StarLuxeOriginalPresetPath = "";
            _state.SaveDatabase();
            return (null, moved.TrashFolder);
        }
        catch (Exception ex)
        {
            LogWrite("Gỡ tài nguyên StarLuxe lỗi: " + ex);
            return (ex.Message, null);
        }
    }
    private static string? FindResourceContentDir(string extractRoot, string workDir)
    {
        var direct = Path.Combine(extractRoot, InstallFolderName);
        if (Directory.Exists(direct)) return direct;
        string[] tops;
        try { tops = Directory.GetDirectories(extractRoot); }
        catch { return null; }
        if (tops.Length == 1 && Directory.GetFiles(extractRoot).Length == 0)
            return tops[0];
        if (LooksLikeStarLuxeContent(extractRoot))
        {
            var staged = Path.Combine(workDir, "staged", InstallFolderName);
            try
            {
                Directory.CreateDirectory(staged);
                foreach (var dir in tops)
                    Directory.Move(dir, Path.Combine(staged, Path.GetFileName(dir)));
                foreach (var file in Directory.GetFiles(extractRoot))
                    File.Move(file, Path.Combine(staged, Path.GetFileName(file)));
                return staged;
            }
            catch
            {
                System.Diagnostics.Debug.WriteLine("StarLuxe: staging nội dung gói lỗi.");
                return null;
            }
        }
        return null;
    }
    private static void PreserveUserResourceFiles(string oldDir, string dest)
    {
        try
        {
            var oldSettings = Path.Combine(oldDir, "settings.json");
            if (File.Exists(oldSettings))
                File.Copy(oldSettings, Path.Combine(dest, "settings.json"), true);
            var oldPresets = Path.Combine(oldDir, "script", "Presets");
            var newPresets = Path.Combine(dest, "script", "Presets");
            if (Directory.Exists(oldPresets) && Directory.Exists(newPresets))
            {
                foreach (var f in Directory.GetFiles(oldPresets, "*.json", SearchOption.TopDirectoryOnly))
                    File.Copy(f, Path.Combine(newPresets, Path.GetFileName(f)), true);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("StarLuxe: giữ lại cấu hình tài nguyên lỗi: " + ex.Message);
        }
    }
    private static bool LooksLikeStarLuxeContent(string dir)
    {
        try
        {
            foreach (var file in Directory.GetFiles(dir))
            {
                var name = Path.GetFileName(file);
                if (string.Equals(name, "Starluxe.exe", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name, "settings.json", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return Directory.Exists(Path.Combine(dir, "script"));
        }
        catch { return false; }
    }
    private static string FormatBytes(long bytes) => bytes >= 1073741824
        ? (bytes / 1073741824.0).ToString("0.#") + " GB"
        : bytes >= 1048576
            ? (bytes / 1048576.0).ToString("0.#") + " MB"
            : (bytes / 1024.0).ToString("0.#") + " KB";
    private static void TryDeleteDirQuiet(string dir, int attempts, int delayMs)
    {
        for (var i = 1; i <= attempts; i++)
        {
            try
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
                return;
            }
            catch
            {
                if (i == attempts) return;
                Thread.Sleep(delayMs);
            }
        }
    }
}
