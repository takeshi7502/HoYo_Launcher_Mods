using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using HoYoLauncherModsWinUI.Models;
using HoYoLauncherModsWinUI.Services;
namespace HoYoLauncherModsWinUI.Services;
public sealed class HoYoLabCheckInResult
{
    public bool Success { get; set; }
    public bool Skipped { get; set; }
    public bool AlreadySigned { get; set; }
    public string Message { get; set; } = "";
    /// <summary>Tài khoản đã xử lý (rỗng khi kết quả là tổng hợp nhiều tài khoản).</summary>
    public string AccountId { get; set; } = "";
    public string AccountName { get; set; } = "";
    /// <summary>Chi tiết từng tài khoản khi điểm danh hàng loạt.</summary>
    public List<HoYoLabCheckInResult> Details { get; set; } = new();
    public static HoYoLabCheckInResult SkippedResult(string reason = "") => new()
    {
        Success = true,
        Skipped = true,
        Message = reason
    };
}
public sealed class HoYoLabStatus
{
    public bool IsSignedToday { get; set; }
    public int TotalSignDays { get; set; }
    public int TodayReward { get; set; }
}
public enum HoYoLabProbeState
{
    /// <summary>Cookie dùng được, HoYoLAB trả dữ liệu bình thường.</summary>
    Ok,
    /// <summary>HoYoLAB từ chối cookie (-100 / "Not logged in") — cookie hỏng hoặc đã hết hạn.</summary>
    InvalidCookie,
    /// <summary>Không gọi được API (mạng, 429…) — chưa kết luận được gì về cookie.</summary>
    NetworkError,
    /// <summary>HoYoLAB trả lỗi khác — không phải lỗi đăng nhập.</summary>
    Unknown
}
/// <summary>Kết quả kiểm tra một cookie trước khi lưu / trước khi điểm danh.</summary>
public sealed class HoYoLabProbeResult
{
    public HoYoLabProbeState State { get; init; } = HoYoLabProbeState.Unknown;
    public HoYoLabStatus? Status { get; init; }
    public string Message { get; init; } = "";
    /// <summary>Không kết luận được cookie hỏng (mạng lỗi) — vẫn cho phép dùng tiếp.</summary>
    public bool IsUsable => State is HoYoLabProbeState.Ok or HoYoLabProbeState.NetworkError;
}
public class HoYoLabCheckInService
{
    private const string Lang = "en-us";
    private const string ApiHost = "https://sg-hk4e-api.hoyolab.com";
    private static string SignUrl(string actId) => $"{ApiHost}/event/sol/sign?lang={Lang}&act_id={actId}";
    private static string InfoUrl(string actId) => $"{ApiHost}/event/sol/info?lang={Lang}&act_id={actId}";
    private const string UserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36";
    private static readonly HttpClient Http = new(new HttpClientHandler
    {
        AutomaticDecompression = DecompressionMethods.All
    })
    {
        Timeout = TimeSpan.FromSeconds(20)
    };
    public static bool HasCredentials(string? cookie) =>
        TryExtractCredentials(cookie, out _, out _, out _);
    public static bool TryExtractCredentials(string? cookie, out string ltuid, out string ltoken, out bool isV2)
    {
        ltuid = "";
        ltoken = "";
        isV2 = false;
        if (string.IsNullOrWhiteSpace(cookie)) return false;
        string? v2Uid = null, v2Token = null, v1Uid = null, v1Token = null;
        foreach (var part in cookie.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0) continue;
            var key = part[..eq].Trim();
            var value = part[(eq + 1)..].Trim();
            switch (key)
            {
                case "ltuid_v2": v2Uid = value; break;
                case "ltoken_v2": v2Token = value; break;
                case "ltuid": v1Uid = value; break;
                case "ltoken": v1Token = value; break;
            }
        }
        if (!string.IsNullOrEmpty(v2Uid) && !string.IsNullOrEmpty(v2Token))
        {
            ltuid = v2Uid;
            ltoken = v2Token;
            isV2 = true;
            return true;
        }
        if (!string.IsNullOrEmpty(v1Uid) && !string.IsNullOrEmpty(v1Token))
        {
            ltuid = v1Uid;
            ltoken = v1Token;
            return true;
        }
        return false;
    }
    // ------------------------------------------------------------------
    // Trạng thái điểm danh
    // ------------------------------------------------------------------
    public Task<HoYoLabStatus?> GetStatusAsync(LauncherSettings settings)
    {
        var cfg = settings.HoYoLabCheckIn;
        if (cfg is null || !HasCredentials(cfg.Cookie)) return Task.FromResult<HoYoLabStatus?>(null);
        return GetStatusAsync(cfg.Cookie, cfg.ActId);
    }
    /// <summary>
    /// Kiểm tra cookie có thật sự đăng nhập được không, và phân biệt rõ ba trường hợp:
    /// dùng được / HoYoLAB từ chối / không gọi được API. Dùng trước khi lưu tài khoản mới
    /// và trước khi đăng nhập lại, để không lưu một cookie hỏng rồi thất bại âm thầm mỗi ngày.
    /// </summary>
    public async Task<HoYoLabProbeResult> ProbeAsync(string cookie, string actId)
    {
        if (!HasCredentials(cookie))
            return new HoYoLabProbeResult
            {
                State = HoYoLabProbeState.InvalidCookie,
                Message = Loc.T("Cookie thiếu ltoken_v2/ltuid_v2.")
            };
        var id = string.IsNullOrWhiteSpace(actId) ? "e202102251931481" : actId;
        try
        {
            using var req = BuildRequest(HttpMethod.Get, InfoUrl(id), cookie);
            using var resp = await Http.SendAsync(req);
            if (resp.StatusCode == HttpStatusCode.TooManyRequests)
                return new HoYoLabProbeResult
                {
                    State = HoYoLabProbeState.NetworkError,
                    Message = Loc.T("Bị giới hạn yêu cầu (HTTP 429).")
                };
            var body = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var retcode = root.TryGetProperty("retcode", out var rc) ? rc.GetInt32() : -1;
            var apiMsg = root.TryGetProperty("message", out var m) ? m.GetString() ?? "" : "";
            if (retcode == 0 && root.TryGetProperty("data", out var data))
            {
                return new HoYoLabProbeResult
                {
                    State = HoYoLabProbeState.Ok,
                    Message = "OK",
                    Status = new HoYoLabStatus
                    {
                        IsSignedToday = data.TryGetProperty("is_sign", out var isSign) && isSign.GetBoolean(),
                        TotalSignDays = data.TryGetProperty("total_sign_day", out var total) ? total.GetInt32() : 0,
                        TodayReward = data.TryGetProperty("today_reward", out var reward) ? reward.GetInt32() : 0
                    }
                };
            }
            if (retcode is -100 or -10001 || apiMsg.Contains("login", StringComparison.OrdinalIgnoreCase))
                return new HoYoLabProbeResult
                {
                    State = HoYoLabProbeState.InvalidCookie,
                    Message = Loc.T("HoYoLAB báo chưa đăng nhập (cookie hết hạn hoặc không khớp tài khoản).")
                };
            return new HoYoLabProbeResult
            {
                State = HoYoLabProbeState.Unknown,
                Message = string.IsNullOrWhiteSpace(apiMsg) ? $"retcode {retcode}" : $"{apiMsg} (retcode {retcode})"
            };
        }
        catch (Exception ex)
        {
            return new HoYoLabProbeResult { State = HoYoLabProbeState.NetworkError, Message = ex.Message };
        }
    }
    public async Task<HoYoLabStatus?> GetStatusAsync(string cookie, string actId)
    {
        var probe = await ProbeAsync(cookie, actId);
        return probe.Status;
    }
    // ------------------------------------------------------------------
    // Điểm danh một tài khoản
    // ------------------------------------------------------------------
    /// <summary>Điểm danh tài khoản chính (giữ nguyên API cũ).</summary>
    public Task<HoYoLabCheckInResult> CheckInAsync(LauncherSettings settings)
    {
        var main = HoYoLabAccounts.MainAccount(settings);
        if (main is null)
            return Task.FromResult(new HoYoLabCheckInResult { Success = false, Message = Loc.T("Chưa đăng nhập HoYoLAB — hãy dán cookie trước.") });
        return CheckInAsync(settings, main);
    }
    public async Task<HoYoLabCheckInResult> CheckInAsync(LauncherSettings settings, HoYoLabAccount account)
    {
        var actId = string.IsNullOrWhiteSpace(account.ActId) ? "e202102251931481" : account.ActId;
        var name = HoYoLabAccounts.DisplayName(settings, account);
        if (!HasCredentials(account.Cookie))
            return new HoYoLabCheckInResult
            {
                Success = false,
                AccountId = account.Id,
                AccountName = name,
                Message = Loc.T("Chưa đăng nhập HoYoLAB — hãy dán cookie trước.")
            };
        try
        {
            using var req = BuildRequest(HttpMethod.Post, SignUrl(actId), account.Cookie);
            using var resp = await Http.SendAsync(req);
            if (resp.StatusCode == HttpStatusCode.TooManyRequests)
                return Fail(settings, account, Loc.T("Bị giới hạn yêu cầu (HTTP 429) — thử lại sau ít phút."));
            var body = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var retcode = root.TryGetProperty("retcode", out var rc) ? rc.GetInt32() : -1;
            var apiMsg = root.TryGetProperty("message", out var m) ? m.GetString() ?? "" : "";
            if (retcode == 0)
            {
                MarkSigned(settings, account, "Điểm danh thành công — nhận thưởng trên HoYoLAB!");
                return new HoYoLabCheckInResult
                {
                    Success = true,
                    AccountId = account.Id,
                    AccountName = name,
                    Message = Loc.T("Điểm danh thành công — nhận thưởng trên HoYoLAB!")
                };
            }
            if (retcode == -5003)
            {
                MarkSigned(settings, account, "Hôm nay bạn đã điểm danh rồi.");
                return new HoYoLabCheckInResult
                {
                    Success = true,
                    AlreadySigned = true,
                    AccountId = account.Id,
                    AccountName = name,
                    Message = Loc.T("Hôm nay bạn đã điểm danh rồi.")
                };
            }
            if (retcode is -100 or -10001 || apiMsg.Contains("login", StringComparison.OrdinalIgnoreCase))
            {
                // Đánh dấu để UI hiện "cookie hết hạn" và cho đăng nhập lại đúng tài khoản này.
                account.AuthInvalid = true;
                return Fail(settings, account, Loc.T("Cookie không hợp lệ hoặc đã hết hạn — hãy đăng nhập lại bằng cookie mới."));
            }
            if (apiMsg.Contains("character", StringComparison.OrdinalIgnoreCase))
                return Fail(settings, account, Loc.Tf("Tài khoản chưa liên kết nhân vật Genshin Impact ({0}).", apiMsg));
            var status = await GetStatusAsync(account.Cookie, actId);
            if (status is { IsSignedToday: true })
            {
                MarkSigned(settings, account, "Hôm nay bạn đã điểm danh rồi.");
                return new HoYoLabCheckInResult
                {
                    Success = true,
                    AlreadySigned = true,
                    AccountId = account.Id,
                    AccountName = name,
                    Message = Loc.T("Hôm nay bạn đã điểm danh rồi.")
                };
            }
            return Fail(settings, account, string.IsNullOrWhiteSpace(apiMsg)
                ? Loc.Tf("Điểm danh thất bại (retcode {0}).", retcode)
                : Loc.Tf("Điểm danh thất bại: {0} (retcode {1}).", apiMsg, retcode));
        }
        catch (Exception ex)
        {
            return Fail(settings, account, Loc.Tf("Lỗi khi điểm danh (kiểm tra kết nối mạng): {0}", ex.Message));
        }
    }
    // ------------------------------------------------------------------
    // Điểm danh hàng loạt
    // ------------------------------------------------------------------
    /// <summary>
    /// Quét toàn bộ tài khoản đã đăng nhập. Tài khoản chính được xử lý trước để UI
    /// cập nhật sớm nhất; các tài khoản phụ điểm danh ngầm ngay sau đó.
    /// </summary>
    public async Task<HoYoLabCheckInResult> CheckInAllAsync(LauncherSettings settings)
    {
        var accounts = Ordered(settings);
        var details = new List<HoYoLabCheckInResult>();
        foreach (var acc in accounts)
        {
            if (!HasCredentials(acc.Cookie)) continue;
            details.Add(await CheckInAsync(settings, acc));
        }
        return Aggregate(settings, details);
    }
    /// <summary>Điểm danh tự động theo lịch: chỉ chạy khi bật tự động và còn tài khoản chưa điểm danh.</summary>
    public async Task<HoYoLabCheckInResult> RunScheduledAsync(LauncherSettings settings)
    {
        var cfg = settings.HoYoLabCheckIn;
        if (cfg is null || !cfg.AutoCheckInEnabled)
            return HoYoLabCheckInResult.SkippedResult();
        var accounts = Ordered(settings);
        if (!accounts.Any(a => HasCredentials(a.Cookie)))
            return HoYoLabCheckInResult.SkippedResult(Loc.T("Chưa đăng nhập HoYoLAB — bỏ qua điểm danh tự động."));
        var details = new List<HoYoLabCheckInResult>();
        foreach (var acc in accounts)
        {
            if (!HasCredentials(acc.Cookie)) continue;
            if (IsCheckedToday(acc.LastCheckInUtc)) continue;
            details.Add(await CheckInAsync(settings, acc));
        }
        if (details.Count == 0) return HoYoLabCheckInResult.SkippedResult();
        return Aggregate(settings, details);
    }
    /// <summary>Tài khoản chính đứng đầu, phần còn lại giữ nguyên thứ tự trong danh sách.</summary>
    private static List<HoYoLabAccount> Ordered(LauncherSettings settings)
    {
        var list = HoYoLabAccounts.List(settings).ToList();
        var main = HoYoLabAccounts.MainAccount(settings);
        if (main is null) return list;
        list.Remove(main);
        list.Insert(0, main);
        return list;
    }
    private static HoYoLabCheckInResult Aggregate(LauncherSettings settings, List<HoYoLabCheckInResult> details)
    {
        if (details.Count == 0)
            return HoYoLabCheckInResult.SkippedResult(Loc.T("Không có tài khoản nào cần điểm danh."));
        var ok = details.Count(d => d.Success);
        var failed = details.Count - ok;
        var result = new HoYoLabCheckInResult
        {
            Success = failed == 0,
            Details = details,
            AccountId = details[0].AccountId,
            AccountName = details[0].AccountName
        };
        if (details.Count == 1)
        {
            result.Message = details[0].Message;
            result.AlreadySigned = details[0].AlreadySigned;
            return result;
        }
        result.Message = failed == 0
            ? Loc.Tf("Đã điểm danh {0}/{1} tài khoản.", ok, details.Count)
            : Loc.Tf("Điểm danh {0}/{1} tài khoản — {2} tài khoản lỗi.", ok, details.Count, failed);
        return result;
    }
    public const int CheckInDayStartHour = 5;
    public static DateTime CheckInDayOf(DateTime localTime) =>
        localTime.AddHours(-CheckInDayStartHour).Date;
    public static bool IsCheckedToday(long lastCheckInUtc)
    {
        if (lastCheckInUtc <= 0) return false;
        var lastLocal = DateTimeOffset.FromUnixTimeSeconds(lastCheckInUtc).ToLocalTime().DateTime;
        return CheckInDayOf(lastLocal) >= CheckInDayOf(DateTime.Now);
    }
    public static string DescribeLastCheckIn(long lastCheckInUtc)
    {
        if (lastCheckInUtc <= 0) return Loc.T("Chưa có lần điểm danh nào.");
        var local = DateTimeOffset.FromUnixTimeSeconds(lastCheckInUtc).ToLocalTime().DateTime;
        return Loc.Tf("Lần gần nhất: {0:dd/MM HH:mm}", local);
    }
    private static HttpRequestMessage BuildRequest(HttpMethod method, string url, string cookie)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        req.Headers.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
        req.Headers.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.9");
        req.Headers.TryAddWithoutValidation("Cookie", cookie.Trim());
        req.Headers.TryAddWithoutValidation("Origin", "https://act.hoyolab.com");
        req.Headers.TryAddWithoutValidation("Referer", "https://act.hoyolab.com/");
        req.Headers.TryAddWithoutValidation("x-rpc-language", Lang);
        req.Headers.TryAddWithoutValidation("x-rpc-client_type", "4");
        req.Headers.TryAddWithoutValidation("x-rpc-app_version", "2.34.1");
        return req;
    }
    /// <summary>
    /// Ghi nhận điểm danh vào đúng tài khoản. Nếu đó là tài khoản chính thì đồng bộ
    /// ngay ra bộ trường cũ để các tab khác thấy thay đổi mà không cần nạp lại.
    /// </summary>
    private static void MarkSigned(LauncherSettings settings, HoYoLabAccount account, string message)
    {
        account.LastCheckInUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        account.LastSuccess = true;
        account.LastResult = message;
        account.AuthInvalid = false;
        if (HoYoLabAccounts.IsMain(settings, account)) HoYoLabAccounts.ApplyMainToLegacy(settings);
    }
    private static HoYoLabCheckInResult Fail(LauncherSettings settings, HoYoLabAccount account, string message)
    {
        account.LastResult = message;
        account.LastSuccess = false;
        if (HoYoLabAccounts.IsMain(settings, account)) HoYoLabAccounts.ApplyMainToLegacy(settings);
        return new HoYoLabCheckInResult
        {
            Success = false,
            AccountId = account.Id,
            AccountName = HoYoLabAccounts.DisplayName(settings, account),
            Message = message
        };
    }
}
