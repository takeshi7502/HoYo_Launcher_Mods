using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
namespace HoYoLauncherModsWinUI.Services;
public sealed class PaimonEntity
{
    public string Kind { get; set; } = "character";
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string ImageUrl { get; set; } = "";
}
public sealed class PaimonMaterial
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string DayKey { get; set; } = "";
    public string ImageUrl { get; set; } = "";
    public List<PaimonEntity> Entities { get; set; } = new();
}
public sealed class PaimonItemDatabase
{
    public DateTime FetchedLocal { get; set; }
    public List<PaimonMaterial> Materials { get; set; } = new();
}
public sealed class PaimonItemsService
{
    public const string SourceUrl = "https://paimon.moe/items";
    public const string SiteRoot = "https://paimon.moe";
    private const string CacheFileName = "paimon_items.json";
    private const string ImageFolder = "images";
    private const string UserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(45) };
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
    private static string CacheDir(string dataPath)
    {
        var dir = Path.Combine(dataPath, "datalauncher", "cache_paimon");
        try { Directory.CreateDirectory(dir); } catch { }
        return dir;
    }
    public static string CacheJsonPath(string dataPath) => Path.Combine(CacheDir(dataPath), CacheFileName);
    private static string ImageCacheDir(string dataPath)
    {
        var dir = Path.Combine(CacheDir(dataPath), ImageFolder);
        try { Directory.CreateDirectory(dir); } catch { }
        return dir;
    }
    public PaimonItemDatabase? LoadCache(string dataPath)
    {
        try
        {
            var path = CacheJsonPath(dataPath);
            if (!File.Exists(path)) return null;
            var db = JsonSerializer.Deserialize<PaimonItemDatabase>(File.ReadAllText(path), JsonOpts);
            if (db is null || db.Materials.Count == 0) return null;
            return db;
        }
        catch
        {
            return null;
        }
    }
    public async Task<PaimonItemDatabase> FetchAsync(string dataPath)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, SourceUrl);
        req.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        req.Headers.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
        req.Headers.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.9");
        using var resp = await Http.SendAsync(req);
        var html = await resp.Content.ReadAsStringAsync();
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"paimon.moe trả về HTTP {(int)resp.StatusCode}.");
        var materials = ParseHtml(html);
        if (materials.Count == 0)
            throw new InvalidOperationException("Không đọc được bảng Item List — trang paimon.moe đã đổi cấu trúc.");
        var db = new PaimonItemDatabase { FetchedLocal = DateTime.Now, Materials = materials };
        SaveCache(db, dataPath);
        return db;
    }
    private static void SaveCache(PaimonItemDatabase db, string dataPath)
    {
        try { File.WriteAllText(CacheJsonPath(dataPath), JsonSerializer.Serialize(db, JsonOpts)); }
        catch {   }
    }
    public static List<PaimonMaterial> ParseHtml(string html)
    {
        var result = new List<PaimonMaterial>();
        if (string.IsNullOrEmpty(html)) return result;
        var bodyMatch = Regex.Match(html, "(?is)<tbody[^>]*>(.*?)</tbody>");
        if (!bodyMatch.Success) return result;
        var day = "";
        foreach (Match row in Regex.Matches(bodyMatch.Groups[1].Value, "(?is)<tr[^>]*>(.*?)</tr>"))
        {
            var cells = Regex.Matches(row.Groups[1].Value, "(?is)<td[^>]*>(.*?)</td>");
            if (cells.Count < 3) continue;
            var dayText = StripTags(Regex.Replace(cells[0].Groups[1].Value, "(?i)<br\\s*/?>", "/")).Trim();
            if (dayText.Length > 0) day = dayText;
            var materialCell = cells[1].Groups[1].Value;
            var idMatch = Regex.Match(materialCell, "(?i)src=\"[^\"]*?/images/items/([^\"/]+)\\.png\"");
            if (!idMatch.Success) continue;
            var id = idMatch.Groups[1].Value;
            var nameMatch = Regex.Match(materialCell, "(?is)<span[^>]*>([^<]*)</span>");
            var material = new PaimonMaterial
            {
                Id = id,
                Name = WebUtility.HtmlDecode(nameMatch.Success ? nameMatch.Groups[1].Value : id).Trim(),
                DayKey = day,
                ImageUrl = $"{SiteRoot}/images/items/{id}.png"
            };
            foreach (Match a in Regex.Matches(
                         cells[2].Groups[1].Value,
                         "(?is)<a href=\"/(characters|weapons)/([^\"/]+)\"(.*?)</a>"))
            {
                var inner = a.Groups[3].Value;
                var titleMatch = Regex.Match(inner, "(?i)title=\"([^\"]*)\"");
                if (!titleMatch.Success) continue;
                var imgMatch = Regex.Match(inner, "(?i)src=\"([^\"]+)\"");
                material.Entities.Add(new PaimonEntity
                {
                    Kind = a.Groups[1].Value,
                    Id = a.Groups[2].Value,
                    Name = WebUtility.HtmlDecode(titleMatch.Groups[1].Value).Trim(),
                    ImageUrl = imgMatch.Success
                        ? (imgMatch.Groups[1].Value.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                            ? imgMatch.Groups[1].Value
                            : SiteRoot + imgMatch.Groups[1].Value)
                        : ""
                });
            }
            result.Add(material);
        }
        return result;
    }
    private static string StripTags(string s) => Regex.Replace(s, "(?s)<[^>]+>", "");
    public async Task<string> GetImagePathAsync(string url, string cacheKey, string dataPath)
    {
        if (string.IsNullOrWhiteSpace(url)) return "";
        var file = Path.Combine(ImageCacheDir(dataPath), Sanitize(cacheKey) + ".png");
        try { if (File.Exists(file)) return file; } catch { }
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
            req.Headers.TryAddWithoutValidation("Referer", SiteRoot + "/");
            using var resp = await Http.SendAsync(req);
            if (!resp.IsSuccessStatusCode) return url;
            var bytes = await resp.Content.ReadAsByteArrayAsync();
            if (bytes.Length == 0) return url;
            await File.WriteAllBytesAsync(file, bytes);
            return file;
        }
        catch
        {
            return url;
        }
    }
    public async Task<Dictionary<string, string>> PrefetchImagesAsync(
        IEnumerable<PaimonMaterial> materials, string dataPath, int maxParallel = 8)
    {
        var wanted = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in materials)
        {
            if (!string.IsNullOrEmpty(m.ImageUrl)) wanted.TryAdd(m.ImageUrl, "item_" + m.Id);
            foreach (var e in m.Entities)
                if (!string.IsNullOrEmpty(e.ImageUrl)) wanted.TryAdd(e.ImageUrl, e.Kind + "_" + e.Id);
        }
        var map = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var gate = new SemaphoreSlim(maxParallel);
        var tasks = new List<Task>(wanted.Count);
        foreach (var (url, key) in wanted)
        {
            var u = url;
            var k = key;
            tasks.Add(Task.Run(async () =>
            {
                await gate.WaitAsync();
                try { map[u] = await GetImagePathAsync(u, k, dataPath); }
                catch { map[u] = u; }
                finally { gate.Release(); }
            }));
        }
        await Task.WhenAll(tasks);
        return new Dictionary<string, string>(map, StringComparer.OrdinalIgnoreCase);
    }
    private static string Sanitize(string key)
    {
        foreach (var c in Path.GetInvalidFileNameChars())
            key = key.Replace(c, '_');
        return key;
    }
    public static string DayLabel(string dayKey) => dayKey switch
    {
        "Monday/Thursday" => "Thứ 2 & Thứ 5",
        "Tuesday/Friday" => "Thứ 3 & Thứ 6",
        "Wednesday/Saturday" => "Thứ 4 & Thứ 7",
        "" => "Mọi ngày",
        _ => dayKey
    };
    public static string TodayKey() => DateTime.Now.DayOfWeek switch
    {
        DayOfWeek.Monday or DayOfWeek.Thursday => "Monday/Thursday",
        DayOfWeek.Tuesday or DayOfWeek.Friday => "Tuesday/Friday",
        DayOfWeek.Wednesday or DayOfWeek.Saturday => "Wednesday/Saturday",
        _ => ""
    };
    public static DateTime TodayFiveAm() => DateTime.Now.Date.AddHours(5);
    public static DateTime LastReset()
    {
        var now = DateTime.Now;
        var t = now.Date.AddHours(5);
        return t > now ? t.AddDays(-1) : t;
    }
}
