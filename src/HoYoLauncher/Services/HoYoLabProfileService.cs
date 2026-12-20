using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using HoYoLauncherModsWinUI.Services;
namespace HoYoLauncherModsWinUI.Services;
public sealed class HoYoLabProfileStat
{
    public string Label { get; set; } = "";
    public string Value { get; set; } = "";
}
public sealed class HoYoLabProfileGame
{
    public string GameName { get; set; } = "";
    public string Nickname { get; set; } = "";
    public string GameUid { get; set; } = "";
    public string RegionName { get; set; } = "";
    public string Level { get; set; } = "";
    public string LogoUrl { get; set; } = "";
    public string RecordUrl { get; set; } = "";
    public List<HoYoLabProfileStat> Stats { get; } = new();
}
public sealed class HoYoLabProfile
{
    public string HoYoLabUid { get; set; } = "";
    public string Nickname { get; set; } = "";
    public string Introduce { get; set; } = "";
    public string AvatarUrl { get; set; } = "";
    public string GenderText { get; set; } = "";
    public string EmailMasked { get; set; } = "";
    public List<HoYoLabProfileStat> CommunityStats { get; } = new();
    public List<HoYoLabProfileGame> Games { get; } = new();
    public DateTime FetchedLocal { get; set; }
}
public sealed class HoYoLabProfileService
{
    private const string UserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36";
    private const string ProfileUrl = "https://bbs-api-os.hoyolab.com/community/user/wapi/getUserFullInfo";
    private const string GameCardUrl = "https://bbs-api-os.hoyolab.com/game_record/card/wapi/getGameRecordCard";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    public async Task<HoYoLabProfile> FetchAsync(string? cookie)
    {
        if (string.IsNullOrWhiteSpace(cookie))
            throw new InvalidOperationException("Chưa đăng nhập HoYoLAB — thiếu cookie.");
        if (!HoYoLabCheckInService.TryExtractCredentials(cookie, out var ltuid, out var ltoken, out _) ||
            string.IsNullOrEmpty(ltuid) || string.IsNullOrEmpty(ltoken))
            throw new InvalidOperationException("Cookie chưa chứa ltoken/ltuid — hãy đăng nhập lại.");
        var profile = new HoYoLabProfile { HoYoLabUid = ltuid };
        var profileDoc = await GetJsonAsync($"{ProfileUrl}?uid={ltuid}&lang=en-us", cookie);
        FillProfile(profile, profileDoc);
        try
        {
            var gamesDoc = await GetJsonAsync($"{GameCardUrl}?uid={ltuid}&gids=2&lang=en-us", cookie);
            FillGames(profile, gamesDoc);
        }
        catch
        {
        }
        profile.FetchedLocal = DateTime.Now;
        return profile;
    }
    private static async Task<JsonDocument> GetJsonAsync(string url, string cookie)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        req.Headers.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
        req.Headers.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.9");
        req.Headers.TryAddWithoutValidation("Cookie", cookie.Trim());
        req.Headers.TryAddWithoutValidation("Referer", "https://act.hoyolab.com/");
        req.Headers.TryAddWithoutValidation("x-rpc-language", "en-us");
        using var resp = await Http.SendAsync(req);
        var body = await resp.Content.ReadAsStringAsync();
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"API HoYoLAB trả về HTTP {(int)resp.StatusCode}.");
        var doc = JsonDocument.Parse(body);
        var retcode = doc.RootElement.TryGetProperty("retcode", out var rc) && rc.ValueKind == JsonValueKind.Number
            ? rc.GetInt32()
            : 0;
        if (retcode != 0)
        {
            var message = doc.RootElement.TryGetProperty("message", out var m) ? m.GetString() : "";
            throw new InvalidOperationException($"API HoYoLAB lỗi {retcode}: {message}");
        }
        return doc;
    }
    private static string Str(JsonElement el, string name, string fallback = "")
    {
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(name, out var v))
            return fallback;
        return v.ValueKind switch
        {
            JsonValueKind.String => v.GetString() ?? fallback,
            JsonValueKind.Number => v.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => fallback
        };
    }
    private static void FillProfile(HoYoLabProfile profile, JsonDocument doc)
    {
        if (!doc.RootElement.TryGetProperty("data", out var data) ||
            !data.TryGetProperty("user_info", out var ui))
            return;
        profile.Nickname = Str(ui, "nickname");
        profile.Introduce = Str(ui, "introduce");
        profile.AvatarUrl = Str(ui, "avatar_url");
        profile.EmailMasked = Str(ui, "community_email");
        profile.GenderText = Str(ui, "gender") switch
        {
            "1" => "Nam",
            "2" => "Nữ",
            _ => "Ẩn danh"
        };
        if (ui.TryGetProperty("achieve", out var ach) && ach.ValueKind == JsonValueKind.Object)
        {
            profile.CommunityStats.Add(new HoYoLabProfileStat { Label = Loc.T("Thích"), Value = Str(ach, "like_num", "0") });
            profile.CommunityStats.Add(new HoYoLabProfileStat { Label = Loc.T("Bài viết"), Value = Str(ach, "post_num", "0") });
            profile.CommunityStats.Add(new HoYoLabProfileStat { Label = Loc.T("Trả lời"), Value = Str(ach, "replypost_num", "0") });
            profile.CommunityStats.Add(new HoYoLabProfileStat { Label = Loc.T("Đang theo dõi"), Value = Str(ach, "follow_cnt", "0") });
            profile.CommunityStats.Add(new HoYoLabProfileStat { Label = Loc.T("Người theo dõi"), Value = Str(ach, "followed_cnt", "0") });
        }
    }
    private static void FillGames(HoYoLabProfile profile, JsonDocument doc)
    {
        if (!doc.RootElement.TryGetProperty("data", out var data) ||
            !data.TryGetProperty("list", out var list) || list.ValueKind != JsonValueKind.Array)
            return;
        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var game = new HoYoLabProfileGame
            {
                GameName = MapGameName(Str(item, "game_name")),
                Nickname = Str(item, "nickname"),
                GameUid = Str(item, "game_role_id"),
                RegionName = Str(item, "region_name", Str(item, "region")),
                Level = Str(item, "level"),
                LogoUrl = Str(item, "logo"),
                RecordUrl = Str(item, "url")
            };
            if (item.TryGetProperty("data", out var stats) && stats.ValueKind == JsonValueKind.Array)
            {
                foreach (var s in stats.EnumerateArray())
                {
                    if (s.ValueKind != JsonValueKind.Object) continue;
                    game.Stats.Add(new HoYoLabProfileStat
                    {
                        Label = MapStatName(Str(s, "name")),
                        Value = Str(s, "value", "-")
                    });
                }
            }
            profile.Games.Add(game);
        }
    }
    private static string MapGameName(string raw) => raw.Trim() switch
    {
        "原神" or "Genshin Impact" => "Genshin Impact",
        "崩坏：星穹铁道" or "崩坏:星穹铁道" or "Honkai: Star Rail" => "Honkai: Star Rail",
        "绝区零" or "Zenless Zone Zero" => "Zenless Zone Zero",
        "崩坏3rd" or "崩坏3" or "Honkai Impact 3rd" => "Honkai Impact 3rd",
        "未定事件簿" or "Tears of Themis" => "Tears of Themis",
        _ => string.IsNullOrEmpty(raw) ? "Game" : raw
    };
    private static string MapStatName(string raw) => raw.Trim() switch
    {
        "活跃天数" or "Active days" or "Days Active" => "Ngày hoạt động",
        "获得角色数" or "Characters" or "Characters Unlocked" => "Nhân vật đã có",
        "成就达成数" or "Achievements" or "Achievements Unlocked" => "Thành tựu",
        "深境螺旋" or "Spiral Abyss" => "Vực sâu",
        "宝箱" or "Chests" or "Treasures Opened" => "Rương",
        "开拓等级" or "Trailblaze Level" => "Cấp Trailblaze",
        "活跃时长" or "Time Active" or "Active Hours" => "Thời gian hoạt động",
        "模拟宇宙" or "Simulated Universe" => "Vũ trụ mô phỏng",
        "忘却之庭" or "Forgotten Hall" => "Đại sảnh lãng quên",
        "混沌回忆" or "Memory of Chaos" => "Ký ức hỗn mang",
        "末日幻影" or "Apocalyptic Shadow" => "Ảo ảnh tận thế",
        "虚构叙事" or "Pure Fiction" => "Huyền thoại thuần",
        "式舆防卫战" or "Shiyu Defense" => "Shiyu Phòng thủ",
        "星徽等级" or "Star Level" => "Cấp sao",
        _ => string.IsNullOrEmpty(raw) ? "Thống kê" : raw
    };
}
