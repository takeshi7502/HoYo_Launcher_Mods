using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace HoYoLauncherModsWinUI.Models;

/// <summary>
/// Một tài khoản HoYoLAB độc lập. Mỗi tài khoản giữ đủ trạng thái riêng của nó:
/// cookie, lần điểm danh gần nhất, dữ liệu nhựa/xu (note), mã code đã đổi và
/// vùng lấy túi đồ — nhờ vậy tài khoản phụ vẫn được điểm danh ngầm mà không cần
/// người dùng chuyển qua lại.
///
/// Tài khoản được đánh dấu "chính" (xem <see cref="HoYoLabCheckInSettings.MainAccountId"/>)
/// là tài khoản mà toàn bộ các tab khác (Khởi chạy, Admin, Túi đồ) đọc dữ liệu.
/// </summary>
public class HoYoLabAccount
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";
    [JsonPropertyName("cookie")]
    public string Cookie { get; set; } = "";
    [JsonPropertyName("actId")]
    public string ActId { get; set; } = "e202102251931481";
    [JsonPropertyName("lastCheckInUtc")]
    public long LastCheckInUtc { get; set; } = 0;
    [JsonPropertyName("lastResult")]
    public string LastResult { get; set; } = "";
    [JsonPropertyName("lastSuccess")]
    public bool LastSuccess { get; set; } = false;
    /// <summary>
    /// HoYoLAB đã từng trả lỗi xác thực (-100 / "Not logged in") cho tài khoản này.
    /// Bật lên để UI hiện "cookie hết hạn" và cho đăng nhập lại đúng tài khoản đó,
    /// thay vì âm thầm thất bại mỗi ngày. Tự tắt khi điểm danh thành công.
    /// </summary>
    [JsonPropertyName("authInvalid")]
    public bool AuthInvalid { get; set; } = false;
    [JsonPropertyName("inventoryRegion")]
    public string InventoryRegion { get; set; } = "";
    [JsonPropertyName("inventoryUid")]
    public string InventoryUid { get; set; } = "";
    [JsonPropertyName("redeemServer")]
    public string RedeemServer { get; set; } = "Asia";
    [JsonPropertyName("redeemedCodes")]
    public List<string> RedeemedCodes { get; set; } = new();
    [JsonPropertyName("notifiedCodes")]
    public List<string> NotifiedCodes { get; set; } = new();
    [JsonPropertyName("redeemLastFetchUtc")]
    public long RedeemLastFetchUtc { get; set; }
    [JsonPropertyName("redeemLastResult")]
    public string RedeemLastResult { get; set; } = "";
    [JsonPropertyName("redeemLastUtc")]
    public long RedeemLastUtc { get; set; }
    [JsonPropertyName("noteRegion")]
    public string NoteRegion { get; set; } = "";
    [JsonPropertyName("noteUid")]
    public string NoteUid { get; set; } = "";
    [JsonPropertyName("noteNickname")]
    public string NoteNickname { get; set; } = "";
    [JsonPropertyName("noteDsSaltIndex")]
    public int NoteDsSaltIndex { get; set; } = -1;
    [JsonPropertyName("noteLastFetchUtc")]
    public long NoteLastFetchUtc { get; set; } = 0;
    [JsonPropertyName("noteCurrentResin")]
    public int NoteCurrentResin { get; set; } = -1;
    [JsonPropertyName("noteMaxResin")]
    public int NoteMaxResin { get; set; } = 200;
    [JsonPropertyName("noteResinFullUtc")]
    public long NoteResinFullUtc { get; set; } = 0;
    [JsonPropertyName("noteCurrentHomeCoin")]
    public int NoteCurrentHomeCoin { get; set; } = -1;
    [JsonPropertyName("noteMaxHomeCoin")]
    public int NoteMaxHomeCoin { get; set; } = 2400;
    [JsonPropertyName("noteHomeCoinFullUtc")]
    public long NoteHomeCoinFullUtc { get; set; } = 0;
    [JsonPropertyName("noteExpeditions")]
    public int NoteExpeditions { get; set; } = -1;
    [JsonPropertyName("noteExpeditionsMax")]
    public int NoteExpeditionsMax { get; set; } = 5;
    [JsonPropertyName("noteTasksFinished")]
    public int NoteTasksFinished { get; set; } = -1;
    [JsonPropertyName("noteTasksTotal")]
    public int NoteTasksTotal { get; set; } = -1;
    [JsonPropertyName("noteDiscountRemaining")]
    public int NoteDiscountRemaining { get; set; } = -1;
    [JsonPropertyName("noteDiscountTotal")]
    public int NoteDiscountTotal { get; set; } = 3;
    [JsonPropertyName("notifiedResin190Utc")]
    public long NotifiedResin190Utc { get; set; } = 0;
    [JsonPropertyName("notifiedResin200Utc")]
    public long NotifiedResin200Utc { get; set; } = 0;
    [JsonPropertyName("notifiedCoin2200Utc")]
    public long NotifiedCoin2200Utc { get; set; } = 0;
    [JsonPropertyName("notifiedCoin2400Utc")]
    public long NotifiedCoin2400Utc { get; set; } = 0;

    public HoYoLabAccount Clone() => new()
    {
        Id = Id,
        Name = Name,
        Cookie = Cookie,
        ActId = ActId,
        LastCheckInUtc = LastCheckInUtc,
        LastResult = LastResult,
        LastSuccess = LastSuccess,
        AuthInvalid = AuthInvalid,
        InventoryRegion = InventoryRegion,
        InventoryUid = InventoryUid,
        RedeemServer = RedeemServer,
        RedeemedCodes = new List<string>(RedeemedCodes),
        NotifiedCodes = new List<string>(NotifiedCodes),
        RedeemLastFetchUtc = RedeemLastFetchUtc,
        RedeemLastResult = RedeemLastResult,
        RedeemLastUtc = RedeemLastUtc,
        NoteRegion = NoteRegion,
        NoteUid = NoteUid,
        NoteNickname = NoteNickname,
        NoteDsSaltIndex = NoteDsSaltIndex,
        NoteLastFetchUtc = NoteLastFetchUtc,
        NoteCurrentResin = NoteCurrentResin,
        NoteMaxResin = NoteMaxResin,
        NoteResinFullUtc = NoteResinFullUtc,
        NoteCurrentHomeCoin = NoteCurrentHomeCoin,
        NoteMaxHomeCoin = NoteMaxHomeCoin,
        NoteHomeCoinFullUtc = NoteHomeCoinFullUtc,
        NoteExpeditions = NoteExpeditions,
        NoteExpeditionsMax = NoteExpeditionsMax,
        NoteTasksFinished = NoteTasksFinished,
        NoteTasksTotal = NoteTasksTotal,
        NoteDiscountRemaining = NoteDiscountRemaining,
        NoteDiscountTotal = NoteDiscountTotal,
        NotifiedResin190Utc = NotifiedResin190Utc,
        NotifiedResin200Utc = NotifiedResin200Utc,
        NotifiedCoin2200Utc = NotifiedCoin2200Utc,
        NotifiedCoin2400Utc = NotifiedCoin2400Utc
    };
}
