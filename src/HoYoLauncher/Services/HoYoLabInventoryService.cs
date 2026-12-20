using System;
using HoYoLauncherModsWinUI.Services;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
namespace HoYoLauncherModsWinUI.Services;
public sealed class HoYoLabInventoryItem
{
    public string Kind { get; set; } = "avatar";
    public int ItemId { get; set; }
    public string Name { get; set; } = "";
    public string IconUrl { get; set; } = "";
    public int Attr { get; set; }
    public int Stars { get; set; }
    public List<int> Labels { get; set; } = new();
}
public sealed class HoYoLabInventory
{
    public DateTime FetchedLocal { get; set; }
    public DateTime AvatarSynced { get; set; }
    public DateTime WeaponSynced { get; set; }
    public List<HoYoLabInventoryItem> Avatars { get; set; } = new();
    public List<HoYoLabInventoryItem> Weapons { get; set; } = new();
}
public sealed class HoYoLabInventoryService
{
    private const string ItemUrl =
        "https://sg-public-api.hoyolab.com/common/map_user/ys_obc/v1/map/game_item";
    public const string MapUrl =
        "https://act.hoyolab.com/ys/app/interactive-map/index.html?lang=vi-vn#/map/2";
    private const string CacheFileName = "inventory.json";
    private const string ImageFolder = "images";
    private const string UserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
    public static string ElementName(int attr) => attr switch
    {
        1 => "Pyro",
        2 => "Anemo",
        3 => "Geo",
        4 => "Dendro",
        5 => "Electro",
        6 => "Hydro",
        7 => "Cryo",
        _ => ""
    };
    public static string ElementColor(int attr) => attr switch
    {
        1 => "#FF6B52",
        2 => "#63D3A5",
        3 => "#E9BC4A",
        4 => "#A8C64A",
        5 => "#B18CE8",
        6 => "#4C9BE8",
        7 => "#7FD4E8",
        _ => "#888888"
    };
    public static string WeaponTypeName(int attr) => attr switch
    {
        1 => "Kiếm",
        10 => "Pháp khí",
        11 => "Trọng kiếm",
        12 => "Cung",
        13 => "Trường thương",
        _ => ""
    };
    private static string CacheDir(string dataPath)
    {
        var dir = Path.Combine(dataPath, "datalauncher", "cache_hoyolab");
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
    public HoYoLabInventory? LoadCache(string dataPath)
    {
        try
        {
            var path = CacheJsonPath(dataPath);
            if (!File.Exists(path)) return null;
            var inv = JsonSerializer.Deserialize<HoYoLabInventory>(File.ReadAllText(path), JsonOpts);
            if (inv is null || (inv.Avatars.Count == 0 && inv.Weapons.Count == 0)) return null;
            return inv;
        }
        catch
        {
            return null;
        }
    }
    public async Task<HoYoLabInventory> FetchAsync(string? cookie, string dataPath)
    {
        if (string.IsNullOrWhiteSpace(cookie))
            throw new InvalidOperationException("Chưa đăng nhập HoYoLAB — thiếu cookie.");
        if (!HoYoLabCheckInService.TryExtractCredentials(cookie, out _, out _, out _))
            throw new InvalidOperationException("Cookie chưa chứa ltoken/ltuid — hãy đăng nhập lại.");
        using var req = new HttpRequestMessage(HttpMethod.Get,
            $"{ItemUrl}?map_id=2&app_sn=ys_obc&lang=vi-vn");
        req.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        req.Headers.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
        req.Headers.TryAddWithoutValidation("Accept-Language", "vi-VN,vi;q=0.9,en;q=0.8");
        req.Headers.TryAddWithoutValidation("Cookie", cookie.Trim());
        req.Headers.TryAddWithoutValidation("Referer", "https://act.hoyolab.com/");
        using var resp = await Http.SendAsync(req);
        var body = await resp.Content.ReadAsStringAsync();
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"API HoYoLAB trả về HTTP {(int)resp.StatusCode}.");
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        var retcode = root.TryGetProperty("retcode", out var rc) && rc.ValueKind == JsonValueKind.Number
            ? rc.GetInt32()
            : 0;
        if (retcode != 0)
        {
            var msg = root.TryGetProperty("message", out var m) ? m.GetString() : "";
            throw new InvalidOperationException(
                msg is { Length: > 0 } ? Loc.Tf("HoYoLAB báo lỗi: {0} (retcode {1}).", msg, retcode)
                                       : Loc.Tf("HoYoLAB báo lỗi retcode {0}.", retcode));
        }
        var data = root.TryGetProperty("data", out var d) ? d : default;
        var inv = new HoYoLabInventory { FetchedLocal = DateTime.Now };
        if (data.ValueKind == JsonValueKind.Object)
        {
            Fill(data, "avatar", inv.Avatars, out var aSync);
            Fill(data, "weapon", inv.Weapons, out var wSync);
            inv.AvatarSynced = aSync;
            inv.WeaponSynced = wSync;
        }
        try { File.WriteAllText(CacheJsonPath(dataPath), JsonSerializer.Serialize(inv, JsonOpts)); }
        catch {   }
        return inv;
    }
    private static void Fill(JsonElement data, string key, List<HoYoLabInventoryItem> into, out DateTime synced)
    {
        synced = default;
        if (!data.TryGetProperty(key, out var grp) || grp.ValueKind != JsonValueKind.Object) return;
        if (grp.TryGetProperty("update_time", out var ut) && ut.ValueKind == JsonValueKind.Number)
        {
            var s = ut.GetInt64();
            if (s > 0)
                synced = DateTimeOffset.FromUnixTimeSeconds(s).LocalDateTime;
        }
        if (!grp.TryGetProperty("list", out var list) || list.ValueKind != JsonValueKind.Array) return;
        foreach (var it in list.EnumerateArray())
        {
            if (!it.TryGetProperty("item_id", out var id)) continue;
            var item = new HoYoLabInventoryItem
            {
                Kind = key,
                ItemId = id.ValueKind == JsonValueKind.Number ? id.GetInt32() : 0,
                Name = (it.TryGetProperty("name", out var n) ? n.GetString() : "") ?? "",
                IconUrl = (it.TryGetProperty("icon", out var ic) ? ic.GetString() : "") ?? "",
                Attr = it.TryGetProperty("attr", out var at) && at.ValueKind == JsonValueKind.Number
                    ? at.GetInt32()
                    : 0,
                Stars = it.TryGetProperty("level", out var lv) && lv.ValueKind == JsonValueKind.Number
                    ? lv.GetInt32()
                    : 0
            };
            if (it.TryGetProperty("labels", out var labs) && labs.ValueKind == JsonValueKind.Array)
                foreach (var l in labs.EnumerateArray())
                    if (l.ValueKind == JsonValueKind.Number)
                        item.Labels.Add(l.GetInt32());
            into.Add(item);
        }
    }
    public async Task<string> GetImagePathAsync(string url, string cacheKey, string dataPath)
    {
        if (string.IsNullOrWhiteSpace(url)) return "";
        var file = Path.Combine(ImageCacheDir(dataPath), Sanitize(cacheKey) + ".png");
        try { if (File.Exists(file)) return file; } catch { }
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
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
        IEnumerable<HoYoLabInventoryItem> items, string dataPath, int maxParallel = 10)
    {
        var wanted = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var it in items)
            if (!string.IsNullOrEmpty(it.IconUrl))
                wanted.TryAdd(it.IconUrl, it.Kind + "_" + it.ItemId);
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
    public static readonly IComparer<HoYoLabInventoryItem> Sorter =
        Comparer<HoYoLabInventoryItem>.Create((a, b) =>
        {
            var s = b.Stars.CompareTo(a.Stars);
            if (s != 0) return s;
            return string.Compare(a.Name, b.Name, new CultureInfo("vi-VN"), CompareOptions.IgnoreCase);
        });
}
