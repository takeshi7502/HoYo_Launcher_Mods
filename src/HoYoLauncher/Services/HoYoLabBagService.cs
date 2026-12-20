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
public sealed class HoYoLabGameRole
{
    public string Region { get; set; } = "";
    public string Uid { get; set; } = "";
    public string Nickname { get; set; } = "";
    public int Level { get; set; }
    public string RegionName { get; set; } = "";
    public string DisplayName
    {
        get
        {
            var server = string.IsNullOrWhiteSpace(RegionName) ? Region : RegionName;
            var who = string.IsNullOrWhiteSpace(Nickname) ? "chưa tạo nhân vật" : Nickname;
            return $"{server} — {who} (Lv.{Level})";
        }
    }
}
public sealed class HoYoLabBagItem
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string IconUrl { get; set; } = "";
    public string Category { get; set; } = "";
    public int Count { get; set; }
}
public sealed class HoYoLabBag
{
    public DateTime FetchedLocal { get; set; }
    public string Region { get; set; } = "";
    public string Uid { get; set; } = "";
    public bool HasDefaultRole { get; set; }
    public List<HoYoLabBagItem> Items { get; set; } = new();
    public List<string> Categories { get; set; } = new();
}
public sealed class HoYoLabBagService
{
    private const string RolesUrl =
        "https://sg-public-api.hoyolab.com/binding/api/getUserGameRolesByCookie";
    private const string MaterialUrl =
        "https://sg-public-api.hoyolab.com/common/map_user/ys_obc/v1/user/sync_game_material_info";
    private const string LabelTreeUrl =
        "https://sg-public-api.hoyolab.com/common/map_user/ys_obc/v1/map/label/tree";
    private const string ImageFolder = "images";
    private const string UserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
    private static readonly TimeSpan LabelTreeMaxAge = TimeSpan.FromHours(24);
    public static string RegionFallbackName(string region) => region switch
    {
        "os_asia" => "Asia",
        "os_usa" => "America",
        "os_euro" => "Europe",
        "os_cht" => "TW/HK/MO",
        "os_chs" => "China",
        _ => ""
    };
    private static bool IsUsable(HoYoLabGameRole r) =>
        !string.IsNullOrWhiteSpace(r.Region) && !string.IsNullOrWhiteSpace(r.Uid);
    private static string CacheDir(string dataPath)
    {
        var dir = Path.Combine(dataPath, "datalauncher", "cache_hoyolab");
        try { Directory.CreateDirectory(dir); } catch { }
        return dir;
    }
    private static string RolesPath(string dataPath) => Path.Combine(CacheDir(dataPath), "roles.json");
    private static string TreePath(string dataPath) => Path.Combine(CacheDir(dataPath), "label_tree.json");
    public static string BagPath(string dataPath, string region, string uid)
    {
        foreach (var c in Path.GetInvalidFileNameChars())
        {
            region = region.Replace(c, '_');
            uid = uid.Replace(c, '_');
        }
        return Path.Combine(CacheDir(dataPath), $"bag_{region}_{uid}.json");
    }
    private static string ImageCacheDir(string dataPath)
    {
        var dir = Path.Combine(CacheDir(dataPath), ImageFolder);
        try { Directory.CreateDirectory(dir); } catch { }
        return dir;
    }
    private async Task<JsonElement> GetJsonAsync(string url, string cookie)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        req.Headers.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
        req.Headers.TryAddWithoutValidation("Accept-Language", "vi-VN,vi;q=0.9,en;q=0.8");
        req.Headers.TryAddWithoutValidation("Cookie", cookie.Trim());
        req.Headers.TryAddWithoutValidation("Referer", "https://act.hoyolab.com/");
        req.Headers.TryAddWithoutValidation("Origin", "https://act.hoyolab.com");
        req.Headers.TryAddWithoutValidation("x-rpc-map_version", "4.5");
        req.Headers.TryAddWithoutValidation("x-rpc-platform", "4");
        req.Headers.TryAddWithoutValidation("x-rpc-view_source", "1");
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
        return root.TryGetProperty("data", out var data)
            ? data.Clone()
            : default;
    }
    private static void EnsureCookie(string? cookie)
    {
        if (string.IsNullOrWhiteSpace(cookie))
            throw new InvalidOperationException("Chưa đăng nhập HoYoLAB — thiếu cookie.");
        if (!HoYoLabCheckInService.TryExtractCredentials(cookie, out _, out _, out _))
            throw new InvalidOperationException("Cookie chưa chứa ltoken/ltuid — hãy đăng nhập lại.");
    }
    public List<HoYoLabGameRole> LoadRolesCache(string dataPath)
    {
        try
        {
            var path = RolesPath(dataPath);
            if (!File.Exists(path)) return new List<HoYoLabGameRole>();
            var roles = JsonSerializer.Deserialize<List<HoYoLabGameRole>>(File.ReadAllText(path), JsonOpts);
            return roles?.Where(IsUsable).ToList() ?? new List<HoYoLabGameRole>();
        }
        catch
        {
            return new List<HoYoLabGameRole>();
        }
    }
    public async Task<List<HoYoLabGameRole>> FetchRolesAsync(string? cookie, string dataPath)
    {
        EnsureCookie(cookie);
        var data = await GetJsonAsync($"{RolesUrl}?game_biz=hk4e_global", cookie!);
        var roles = new List<HoYoLabGameRole>();
        if (data.ValueKind == JsonValueKind.Object &&
            data.TryGetProperty("list", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var it in list.EnumerateArray())
            {
                var r = new HoYoLabGameRole
                {
                    Region = Str(it, "region"),
                    Uid = Str(it, "game_uid"),
                    Nickname = Str(it, "nickname"),
                    Level = Int(it, "level"),
                    RegionName = Str(it, "region_name")
                };
                if (string.IsNullOrWhiteSpace(r.RegionName))
                    r.RegionName = RegionFallbackName(r.Region);
                if (IsUsable(r)) roles.Add(r);
            }
        }
        var order = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["os_asia"] = 0, ["os_euro"] = 1, ["os_usa"] = 2, ["os_cht"] = 3, ["os_chs"] = 4
        };
        roles = roles
            .OrderBy(r => order.TryGetValue(r.Region, out var o) ? o : 99)
            .ThenByDescending(r => r.Level)
            .ToList();
        try { File.WriteAllText(RolesPath(dataPath), JsonSerializer.Serialize(roles, JsonOpts)); }
        catch {   }
        return roles;
    }
    private sealed class TreeCache
    {
        public DateTime FetchedLocal { get; set; }
        public Dictionary<string, TreeEntry> Nodes { get; set; } = new();
    }
    private sealed class TreeEntry
    {
        public string Name { get; set; } = "";
        public string Icon { get; set; } = "";
        public int ParentId { get; set; }
        public int Depth { get; set; }
    }
    private TreeCache? LoadTreeCache(string dataPath)
    {
        try
        {
            var path = TreePath(dataPath);
            if (!File.Exists(path)) return null;
            var cache = JsonSerializer.Deserialize<TreeCache>(File.ReadAllText(path), JsonOpts);
            if (cache is null || cache.Nodes.Count == 0) return null;
            if (DateTime.Now - cache.FetchedLocal > LabelTreeMaxAge) return null;
            return cache;
        }
        catch
        {
            return null;
        }
    }
    private async Task<Dictionary<string, TreeEntry>> GetTreeAsync(string? cookie, string dataPath, bool force)
    {
        if (!force)
        {
            var cached = LoadTreeCache(dataPath);
            if (cached is not null) return cached.Nodes;
        }
        EnsureCookie(cookie);
        var data = await GetJsonAsync($"{LabelTreeUrl}?map_id=2&app_sn=ys_obc&lang=vi-vn", cookie!);
        var nodes = new Dictionary<string, TreeEntry>();
        if (data.ValueKind == JsonValueKind.Object &&
            data.TryGetProperty("tree", out var tree) && tree.ValueKind == JsonValueKind.Array)
            Flatten(tree, nodes);
        if (nodes.Count > 0)
        {
            var cache = new TreeCache { FetchedLocal = DateTime.Now, Nodes = nodes };
            try { File.WriteAllText(TreePath(dataPath), JsonSerializer.Serialize(cache, JsonOpts)); }
            catch {   }
        }
        return nodes;
    }
    private static void Flatten(JsonElement arr, Dictionary<string, TreeEntry> into)
    {
        foreach (var n in arr.EnumerateArray())
        {
            if (!n.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.Number) continue;
            into[id.GetInt32().ToString(CultureInfo.InvariantCulture)] = new TreeEntry
            {
                Name = Str(n, "name"),
                Icon = Str(n, "icon"),
                ParentId = n.TryGetProperty("parent_id", out var p) && p.ValueKind == JsonValueKind.Number
                    ? p.GetInt32()
                    : 0,
                Depth = n.TryGetProperty("depth", out var d) && d.ValueKind == JsonValueKind.Number
                    ? d.GetInt32()
                    : 0
            };
            if (n.TryGetProperty("children", out var kids) && kids.ValueKind == JsonValueKind.Array)
                Flatten(kids, into);
        }
    }
    public HoYoLabBag? LoadCache(string dataPath, string region, string uid)
    {
        try
        {
            var path = BagPath(dataPath, region, uid);
            if (!File.Exists(path)) return null;
            var bag = JsonSerializer.Deserialize<HoYoLabBag>(File.ReadAllText(path), JsonOpts);
            if (bag is null || bag.Items.Count == 0) return null;
            return bag;
        }
        catch
        {
            return null;
        }
    }
    public async Task<HoYoLabBag> FetchAsync(
        string? cookie, string region, string uid, string dataPath, bool forceTree = false)
    {
        EnsureCookie(cookie);
        if (string.IsNullOrWhiteSpace(region) || string.IsNullOrWhiteSpace(uid))
            throw new InvalidOperationException("Chưa chọn máy chủ — hãy chọn server trong danh sách.");
        var treeTask = GetTreeAsync(cookie, dataPath, forceTree);
        var matTask = GetJsonAsync(
            $"{MaterialUrl}?map_id=2&region={region}&uid={uid}&app_sn=ys_obc&lang=vi-vn", cookie!);
        await Task.WhenAll(treeTask, matTask);
        var tree = await treeTask;
        var matData = await matTask;
        var bag = new HoYoLabBag
        {
            FetchedLocal = DateTime.Now,
            Region = region,
            Uid = uid,
            HasDefaultRole = matData.ValueKind == JsonValueKind.Object &&
                             matData.TryGetProperty("has_default_role", out var hdr) &&
                             hdr.ValueKind == JsonValueKind.True
        };
        if (matData.ValueKind == JsonValueKind.Object &&
            matData.TryGetProperty("material_info", out var info) && info.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in info.EnumerateObject())
            {
                if (!int.TryParse(p.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
                    continue;
                if (!tree.TryGetValue(p.Name, out var node)) continue;
                var count = p.Value.ValueKind == JsonValueKind.Number ? p.Value.GetInt32() : 0;
                var category = "";
                if (tree.TryGetValue(node.ParentId.ToString(CultureInfo.InvariantCulture), out _))
                {
                    category = FindTopCategory(tree, node.ParentId);
                }
                if (string.IsNullOrWhiteSpace(category))
                    category = node.Depth <= 1 ? node.Name : "";
                bag.Items.Add(new HoYoLabBagItem
                {
                    Id = id,
                    Name = node.Name,
                    IconUrl = node.Icon,
                    Category = category,
                    Count = count
                });
            }
        }
        bag.Categories = bag.Items
            .Select(i => i.Category)
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Distinct()
            .ToList();
        try
        {
            File.WriteAllText(BagPath(dataPath, region, uid), JsonSerializer.Serialize(bag, JsonOpts));
        }
        catch {   }
        return bag;
    }
    private static string FindTopCategory(Dictionary<string, TreeEntry> tree, int startId)
    {
        var cur = startId;
        for (var hop = 0; hop < 12; hop++)
        {
            if (!tree.TryGetValue(cur.ToString(CultureInfo.InvariantCulture), out var n))
                return "";
            if (n.Depth <= 1) return n.Name;
            if (n.ParentId == 0 || n.ParentId == cur) return n.Name;
            cur = n.ParentId;
        }
        return "";
    }
    private static string Str(JsonElement e, string prop) =>
        e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? ""
            : "";
    private static int Int(JsonElement e, string prop) =>
        e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number
            ? v.GetInt32()
            : 0;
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
        IEnumerable<HoYoLabBagItem> items, string dataPath, int maxParallel = 10)
    {
        var wanted = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var it in items)
            if (!string.IsNullOrEmpty(it.IconUrl))
                wanted.TryAdd(it.IconUrl, "bag_" + it.Id);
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
    public static readonly IComparer<HoYoLabBagItem> Sorter =
        Comparer<HoYoLabBagItem>.Create((a, b) =>
        {
            var c = b.Count.CompareTo(a.Count);
            if (c != 0) return c;
            return string.Compare(a.Name, b.Name, new CultureInfo("vi-VN"), CompareOptions.IgnoreCase);
        });
}
