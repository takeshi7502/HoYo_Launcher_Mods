using System;
using HoYoLauncherModsWinUI.Services;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using HoYoLauncherModsWinUI.Models;
namespace HoYoLauncherModsWinUI.Services;
public sealed class HoYoLabNoteResult
{
    public bool Success { get; set; }
    public string Message { get; set; } = "";
    public string Nickname { get; set; } = "";
    public string Region { get; set; } = "";
    public string Uid { get; set; } = "";
    public int CurrentResin { get; set; }
    public int MaxResin { get; set; }
    public long ResinFullUtc { get; set; }
    public int CurrentHomeCoin { get; set; }
    public int MaxHomeCoin { get; set; }
    public long HomeCoinFullUtc { get; set; }
    public int Expeditions { get; set; }
    public int ExpeditionsMax { get; set; }
    public int TasksFinished { get; set; }
    public int TasksTotal { get; set; }
    public int DiscountRemaining { get; set; }
    public int DiscountTotal { get; set; }
}
public class HoYoLabNoteService
{
    private const string BaseUrl = "https://bbs-api-os.hoyoverse.com/game_record/genshin/api/dailyNote";
    private const string UserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36";
    private static readonly string[] DsSalts =
    {
        "6cqshh5dhw73bzxn20oexa9k516chk7s",
        "6s25oLEA6W1GugFmCO9BFUShI3NYvyVO",
        "ZenlTdcKuhYc5OVNGpuw9F9Hzqpcr76m",
    };
    private static readonly HttpClient Http = new(new HttpClientHandler
    {
        AutomaticDecompression = DecompressionMethods.All
    })
    {
        Timeout = TimeSpan.FromSeconds(20)
    };
    private static string MakeDs(string salt)
    {
        var t = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var r = Guid.NewGuid().ToString("N")[..6];
        var hash = Md5Hex($"salt={salt}&t={t}&r={r}");
        return $"{t},{r},{hash}";
    }
    private static string Md5Hex(string input)
    {
        using var md5 = MD5.Create();
        var bytes = md5.ComputeHash(Encoding.UTF8.GetBytes(input));
        var sb = new StringBuilder(bytes.Length * 2);
        foreach (var b in bytes) sb.Append(b.ToString("x2"));
        return sb.ToString();
    }
    private static HttpRequestMessage BuildRequest(string url, string cookie, string ds)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        req.Headers.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
        req.Headers.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.9");
        req.Headers.TryAddWithoutValidation("Cookie", cookie.Trim());
        req.Headers.TryAddWithoutValidation("DS", ds);
        req.Headers.TryAddWithoutValidation("Origin", "https://webstatic-sea.hoyolab.com");
        req.Headers.TryAddWithoutValidation("Referer", "https://webstatic-sea.hoyolab.com/");
        req.Headers.TryAddWithoutValidation("x-rpc-language", "en-us");
        req.Headers.TryAddWithoutValidation("x-rpc-app_version", "1.5.0");
        req.Headers.TryAddWithoutValidation("x-rpc-client_type", "4");
        return req;
    }
    private async Task<(JsonElement Data, string Error, int SaltIndex)> FetchDailyNoteRawAsync(
        string url, string cookie, int preferredSalt)
    {
        var lastError = "không rõ";
        var order = new List<int>();
        if (preferredSalt >= 0 && preferredSalt < DsSalts.Length) order.Add(preferredSalt);
        for (var i = 0; i < DsSalts.Length; i++) if (!order.Contains(i)) order.Add(i);
        foreach (var idx in order)
        {
            try
            {
                using var req = BuildRequest(url, cookie, MakeDs(DsSalts[idx]));
                using var resp = await Http.SendAsync(req);
                var body = await resp.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;
                var retcode = root.TryGetProperty("retcode", out var rc) ? rc.GetInt32() : -999;
                if (retcode == 0 && root.TryGetProperty("data", out var data))
                    return (data.Clone(), "", idx);
                var msg = root.TryGetProperty("message", out var m) ? m.GetString() ?? "" : "";
                lastError = $"retcode {retcode}" + (msg.Length > 0 ? $" — {msg}" : "");
            }
            catch (Exception ex)
            {
                lastError = $"{ex.GetType().Name}: {ex.Message}";
            }
        }
        return (default, lastError, -1);
    }
    public async Task<HoYoLabNoteResult?> GetNoteAsync(LauncherSettings settings, string dataPath,
        HoYoLabBagService bag)
    {
        var cfg = settings.HoYoLabCheckIn;
        if (cfg is null || !HoYoLabCheckInService.HasCredentials(cfg.Cookie)) return null;
        var result = new HoYoLabNoteResult();
        try
        {
            string region, uid;
            if (!string.IsNullOrWhiteSpace(cfg.NoteUid) && !string.IsNullOrWhiteSpace(cfg.NoteRegion))
            {
                region = cfg.NoteRegion;
                uid = cfg.NoteUid;
            }
            else
            {
                var roles = bag.LoadRolesCache(dataPath);
                if (roles.Count == 0)
                {
                    try { roles = await bag.FetchRolesAsync(cfg.Cookie, dataPath); }
                    catch { roles = new List<HoYoLabGameRole>(); }
                }
                if (roles.Count == 0)
                    return Fail(result, Loc.Tf("Không dò được nhân vật Genshin từ HoYoLAB — hãy vào tab Cơ sở dữ liệu chọn máy chủ một lần."));
                HoYoLabGameRole? pick = null;
                foreach (var r in roles)
                {
                    if (string.Equals(r.Uid, cfg.InventoryUid, StringComparison.Ordinal) &&
                        string.Equals(r.Region, cfg.InventoryRegion, StringComparison.OrdinalIgnoreCase))
                    { pick = r; break; }
                }
                pick ??= roles[0];
                region = pick.Region;
                uid = pick.Uid;
                cfg.NoteRegion = region;
                cfg.NoteUid = uid;
                cfg.NoteNickname = pick.Nickname;
            }
            var url = $"{BaseUrl}?server={Uri.EscapeDataString(region)}&role_id={Uri.EscapeDataString(uid)}&schedule_type=1";
            var (data, error, saltIndex) = await FetchDailyNoteRawAsync(url, cfg.Cookie, cfg.NoteDsSaltIndex);
            if (saltIndex >= 0)
            {
                if (cfg.NoteDsSaltIndex != saltIndex) cfg.NoteDsSaltIndex = saltIndex;
            }
            else
            {
                return Fail(result, Loc.Tf("Không đọc được dữ liệu HoYoLAB ({0}).", error));
            }
            if (data.ValueKind == JsonValueKind.Object)
            {
                result.CurrentResin = data.TryGetProperty("current_resin", out var resin) ? resin.GetInt32() : 0;
                result.MaxResin = data.TryGetProperty("max_resin", out var maxResin) ? maxResin.GetInt32() : 200;
                var resinRecovery = data.TryGetProperty("resin_recovery_time", out var rr) ? rr.GetString() ?? "" : "";
                result.ResinFullUtc = ParseRecoveryUtc(resinRecovery);
                result.CurrentHomeCoin = data.TryGetProperty("current_home_coin", out var coin) ? coin.GetInt32() : 0;
                result.MaxHomeCoin = data.TryGetProperty("max_home_coin", out var maxCoin) ? maxCoin.GetInt32() : 2400;
                var coinRecovery = data.TryGetProperty("home_coin_recovery_time", out var hcr) ? hcr.GetString() ?? "" : "";
                result.HomeCoinFullUtc = ParseRecoveryUtc(coinRecovery);
                result.Expeditions = data.TryGetProperty("current_expedition_num", out var exp) ? exp.GetInt32() : 0;
                result.ExpeditionsMax = data.TryGetProperty("max_expedition_num", out var expMax) ? expMax.GetInt32() : 5;
                if (data.TryGetProperty("daily_task", out var task) && task.ValueKind == JsonValueKind.Object)
                {
                    result.TasksFinished = task.TryGetProperty("finished_num", out var fin) ? fin.GetInt32() : 0;
                    result.TasksTotal = task.TryGetProperty("total_num", out var tot) ? tot.GetInt32() : 0;
                }
                if (data.TryGetProperty("remain_resin_discount_num", out var disc))
                    result.DiscountRemaining = disc.GetInt32();
                if (data.TryGetProperty("resin_discount_num_limit", out var discLimit))
                    result.DiscountTotal = discLimit.GetInt32();
                result.Success = true;
                cfg.NoteLastFetchUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                cfg.NoteCurrentResin = result.CurrentResin;
                cfg.NoteMaxResin = result.MaxResin;
                cfg.NoteResinFullUtc = result.ResinFullUtc;
                cfg.NoteCurrentHomeCoin = result.CurrentHomeCoin;
                cfg.NoteMaxHomeCoin = result.MaxHomeCoin;
                cfg.NoteHomeCoinFullUtc = result.HomeCoinFullUtc;
                cfg.NoteExpeditions = result.Expeditions;
                cfg.NoteExpeditionsMax = result.ExpeditionsMax;
                cfg.NoteTasksFinished = result.TasksFinished;
                cfg.NoteTasksTotal = result.TasksTotal;
                cfg.NoteDiscountRemaining = result.DiscountRemaining;
                cfg.NoteDiscountTotal = result.DiscountTotal;
                return result;
            }
            return Fail(result, error);
        }
        catch (Exception ex)
        {
            return Fail(result, $"{ex.GetType().Name}: {ex.Message}");
        }
    }
    private static HoYoLabNoteResult Fail(HoYoLabNoteResult result, string message)
    {
        result.Success = false;
        result.Message = message;
        return result;
    }
    private static long ParseRecoveryUtc(string seconds)
    {
        if (string.IsNullOrWhiteSpace(seconds) || !long.TryParse(seconds, out var s) || s <= 0) return 0;
        return DateTimeOffset.UtcNow.ToUnixTimeSeconds() + s;
    }
}
