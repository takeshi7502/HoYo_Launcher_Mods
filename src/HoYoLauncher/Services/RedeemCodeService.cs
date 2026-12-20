using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
namespace HoYoLauncherModsWinUI.Services;
public sealed class RedeemCodeEvent
{
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("content")] public string Content { get; set; } = "";
    [JsonPropertyName("time")] public string Time { get; set; } = "";
    [JsonPropertyName("codes")] public List<string> Codes { get; set; } = new();
    [JsonPropertyName("valid")] public string Valid { get; set; } = "";
    public DateTime? ValidDate =>
        DateTime.TryParse(Valid, out var d) ? d.Date : null;
    public bool IsExpired => ValidDate is { } d && d.Date < DateTime.Today;
    public static bool IsInternationalCode(string? code) =>
        !string.IsNullOrWhiteSpace(code) && code.All(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9');
}
public sealed class RedeemCodeState
{
    [JsonPropertyName("redeemed")] public List<string> Redeemed { get; set; } = new();
    [JsonPropertyName("notified")] public List<string> Notified { get; set; } = new();
    [JsonPropertyName("lastFetchUtc")] public long LastFetchUtc { get; set; }
    [JsonPropertyName("lastResult")] public string LastResult { get; set; } = "";
    [JsonPropertyName("lastRedeemUtc")] public long LastRedeemUtc { get; set; }
}
public sealed class RedeemCodeService
{
    private readonly AppStateService _state;
    public RedeemCodeService(AppStateService state) => _state = state;
    public const string SourceUrl = "https://cnb.cool/bettergi/genshin-redeem-code/-/git/raw/main/codes.json";
    public const string RedeemPageUrl = "https://genshin.hoyoverse.com/vi/gift";
    public static readonly TimeSpan MinIntervalBetweenCodes = TimeSpan.FromSeconds(5);
    public const string DefaultServer = "Asia";
    public static readonly IReadOnlyList<string> Servers = new[] { "America", "Europe", "Asia", "TW, HK, MO" };
    private const string CacheFolderName = "cache_codes";
    private const string CodesFileName = "codes.json";
    private const string StateFileName = "redeem_state.json";
    private const string UserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(45) };
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
    private static string CacheDir(string dataPath)
    {
        var dir = Path.Combine(dataPath, "datalauncher", CacheFolderName);
        try { Directory.CreateDirectory(dir); } catch { }
        return dir;
    }
    private static string CodesPath(string dataPath) => Path.Combine(CacheDir(dataPath), CodesFileName);
    private static string StatePath(string dataPath) => Path.Combine(CacheDir(dataPath), StateFileName);
    public List<RedeemCodeEvent>? LoadCache(string dataPath)
    {
        try
        {
            var path = CodesPath(dataPath);
            if (!File.Exists(path)) return null;
            var list = JsonSerializer.Deserialize<List<RedeemCodeEvent>>(File.ReadAllText(path), JsonOpts);
            return list is { Count: > 0 } ? list : null;
        }
        catch
        {
            return null;
        }
    }
    public async Task<List<RedeemCodeEvent>> FetchAsync(string dataPath, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, SourceUrl);
        req.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        req.Headers.TryAddWithoutValidation("Accept", "application/json,text/plain,*/*");
        using var res = await Http.SendAsync(req, ct);
        res.EnsureSuccessStatusCode();
        var json = await res.Content.ReadAsStringAsync(ct);
        var list = JsonSerializer.Deserialize<List<RedeemCodeEvent>>(json, JsonOpts)
                   ?? throw new InvalidDataException("Danh sách mã rỗng.");
        File.WriteAllText(CodesPath(dataPath), JsonSerializer.Serialize(list, JsonOpts));
        return list;
    }
    public RedeemCodeState LoadState(string dataPath)
    {
        var result = BuildStateFromSettings();
        MigrateLegacyStateFile(dataPath, result);
        return result;
    }
    public void SaveState(string dataPath, RedeemCodeState state)
    {
        var cfg = _state.Database.Settings.HoYoLabCheckIn ??= new Models.HoYoLabCheckInSettings();
        cfg.RedeemedCodes = state.Redeemed.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        cfg.NotifiedCodes = state.Notified.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        cfg.RedeemLastFetchUtc = state.LastFetchUtc;
        cfg.RedeemLastResult = state.LastResult;
        cfg.RedeemLastUtc = state.LastRedeemUtc;
        _state.SaveDatabase();
    }
    private RedeemCodeState BuildStateFromSettings()
    {
        var cfg = _state.Database.Settings.HoYoLabCheckIn;
        return new RedeemCodeState
        {
            Redeemed = cfg?.RedeemedCodes?.ToList() ?? new List<string>(),
            Notified = cfg?.NotifiedCodes?.ToList() ?? new List<string>(),
            LastFetchUtc = cfg?.RedeemLastFetchUtc ?? 0,
            LastResult = cfg?.RedeemLastResult ?? "",
            LastRedeemUtc = cfg?.RedeemLastUtc ?? 0
        };
    }
    private void MigrateLegacyStateFile(string dataPath, RedeemCodeState result)
    {
        try
        {
            var legacy = StatePath(dataPath);
            if (!File.Exists(legacy)) return;
            var old = JsonSerializer.Deserialize<RedeemCodeState>(File.ReadAllText(legacy), JsonOpts);
            if (old is not null)
            {
                result.Redeemed = result.Redeemed.Concat(old.Redeemed)
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                result.Notified = result.Notified.Concat(old.Notified)
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (result.LastResult.Length == 0) result.LastResult = old.LastResult;
            }
            File.Delete(legacy);
            SaveState(dataPath, result);
        }
        catch
        {
        }
    }
    public static List<RedeemCodeEvent> PendingInternational(IEnumerable<RedeemCodeEvent> events, RedeemCodeState state)
    {
        var done = new HashSet<string>(state.Redeemed, StringComparer.OrdinalIgnoreCase);
        return events
            .Where(e => !e.IsExpired)
            .Select(e => new RedeemCodeEvent
            {
                Title = e.Title,
                Content = e.Content,
                Time = e.Time,
                Valid = e.Valid,
                Codes = e.Codes.Where(c => RedeemCodeEvent.IsInternationalCode(c) && !done.Contains(c)).ToList()
            })
            .Where(e => e.Codes.Count > 0)
            .ToList();
    }
    public sealed record RedeemCodeNotice(string Code, string Title, string Rewards);
    public List<RedeemCodeNotice> CollectNewNotices(IEnumerable<RedeemCodeEvent> events, RedeemCodeState state)
    {
        var seen = new HashSet<string>(state.Notified, StringComparer.OrdinalIgnoreCase);
        var notices = new List<RedeemCodeNotice>();
        foreach (var ev in events)
        {
            foreach (var code in ev.Codes)
            {
                if (!RedeemCodeEvent.IsInternationalCode(code)) continue;
                if (!seen.Add(code)) continue;
                notices.Add(new RedeemCodeNotice(code, Translate(ev.Title), Translate(ev.Content)));
            }
        }
        state.Notified = seen.ToList();
        return notices;
    }
    private static readonly (string From, string To)[] Translations =
    {
        ("大英雄的经验", "Kinh nghiệm Đại Anh Hùng"),
        ("精锻用魔矿", "Quặng ma tinh tinh luyện"),
        ("圣遗物经验", "Kinh nghiệm di vật"),
        ("冒险经历", "Nhật ký phiêu lưu"),
        ("好感经验", "Kinh nghiệm thân thiện"),
        ("国际服", "Quốc tế"),
        ("前瞻直播", "Livestream"),
        ("兑换码", "mã quà"),
        ("前瞻", "Livestream"),
        ("奖励", "phần thưởng"),
        ("原石", "Nguyên thạch"),
        ("摩拉", "Mora"),
        ("魔矿", "Quặng ma tinh"),
        ("经验", "Kinh nghiệm"),
        ("精粹", "Tinh túy nguyên liệu"),
        ("配方", "Công thức"),
        ("版本", "phiên bản"),
        ("原神", "Genshin")
    };
    public static string Translate(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var result = text;
        foreach (var (from, to) in Translations)
            result = result.Replace(from, to, StringComparison.OrdinalIgnoreCase);
        return result.Trim();
    }
}