using System;
using System.Collections.Generic;
using System.Linq;
using HoYoLauncherModsWinUI.Models;

namespace HoYoLauncherModsWinUI.Services;

/// <summary>
/// Quản lý danh sách tài khoản HoYoLAB (tối đa <see cref="MaxAccounts"/>).
///
/// Thiết kế: <see cref="HoYoLabCheckInSettings"/> vẫn giữ nguyên bộ trường "một tài khoản"
/// ở cấp cao nhất, nhưng bộ trường đó luôn là **bản phản chiếu của tài khoản chính**.
/// Nhờ vậy toàn bộ code cũ (tab Khởi chạy, Admin, Túi đồ, đổi code, note nhựa/xu) không
/// phải sửa một dòng nào mà vẫn tự động hiển thị đúng tài khoản đang được chọn.
///
/// Hai mốc đồng bộ:
///  • <see cref="EnsureMigrated(HoYoLabCheckInSettings)"/> chạy sau khi nạp file dữ liệu
///    → tài khoản chính ghi đè bộ trường cũ.
///  • <see cref="CaptureLegacyToMain(HoYoLabCheckInSettings)"/> chạy ngay trước khi ghi file
///    → bộ trường cũ ghi ngược vào tài khoản chính.
///
/// Mọi hàm lõi nhận thẳng <see cref="HoYoLabCheckInSettings"/> để có thể kiểm thử mà
/// không cần dựng cả launcher; các overload nhận <see cref="LauncherSettings"/> chỉ là
/// lớp tiện dụng cho call site cũ.
/// </summary>
public static class HoYoLabAccounts
{
    public const int MaxAccounts = 5;

    // ------------------------------------------------------------------
    // Truy cập cơ bản
    // ------------------------------------------------------------------

    public static HoYoLabCheckInSettings EnsureSettings(LauncherSettings settings)
    {
        settings.HoYoLabCheckIn ??= new HoYoLabCheckInSettings();
        settings.HoYoLabCheckIn.Accounts ??= new List<HoYoLabAccount>();
        return settings.HoYoLabCheckIn;
    }

    public static HoYoLabAccount? MainAccount(HoYoLabCheckInSettings cfg)
    {
        if (cfg.Accounts is null || cfg.Accounts.Count == 0) return null;
        foreach (var acc in cfg.Accounts)
            if (acc.Id == cfg.MainAccountId) return acc;
        var first = cfg.Accounts[0];
        cfg.MainAccountId = first.Id;
        return first;
    }

    public static HoYoLabAccount? MainAccount(LauncherSettings settings) =>
        MainAccount(EnsureSettings(settings));

    public static IReadOnlyList<HoYoLabAccount> List(HoYoLabCheckInSettings cfg) =>
        cfg.Accounts ?? (cfg.Accounts = new List<HoYoLabAccount>());

    public static IReadOnlyList<HoYoLabAccount> List(LauncherSettings settings) =>
        List(EnsureSettings(settings));

    public static int Count(LauncherSettings settings) => EnsureSettings(settings).Accounts.Count;

    public static bool IsFull(LauncherSettings settings) => Count(settings) >= MaxAccounts;

    public static bool IsMain(HoYoLabCheckInSettings cfg, HoYoLabAccount account) =>
        account.Id == cfg.MainAccountId;

    public static bool IsMain(LauncherSettings settings, HoYoLabAccount account) =>
        IsMain(EnsureSettings(settings), account);

    public static string NewId() => Guid.NewGuid().ToString("N")[..12];

    // ------------------------------------------------------------------
    // Nâng cấp / đổi tài khoản chính / thêm / xoá
    // ------------------------------------------------------------------

    /// <summary>
    /// Nâng cấp dữ liệu một-tài-khoản cũ sang danh sách: nếu chưa có tài khoản nào mà
    /// cấu hình cũ đã có cookie thì tạo tài khoản đầu tiên từ đúng dữ liệu đó, rồi
    /// đồng bộ ngược tài khoản chính ra các trường cũ. Idempotent — gọi nhiều lần vô hại.
    /// </summary>
    public static void EnsureMigrated(HoYoLabCheckInSettings cfg)
    {
        cfg.Accounts ??= new List<HoYoLabAccount>();

        if (cfg.Accounts.Count == 0 && (!string.IsNullOrWhiteSpace(cfg.Cookie) || cfg.LastCheckInUtc > 0))
        {
            var acc = new HoYoLabAccount
            {
                Id = NewId(),
                Name = string.IsNullOrWhiteSpace(cfg.NoteNickname) ? "" : cfg.NoteNickname
            };
            CaptureLegacyInto(acc, cfg);
            cfg.Accounts.Add(acc);
            cfg.MainAccountId = acc.Id;
        }

        // Bỏ id rỗng / id trùng do dữ liệu cũ hoặc file bị sửa tay.
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var acc in cfg.Accounts)
        {
            if (string.IsNullOrWhiteSpace(acc.Id)) acc.Id = NewId();
            while (!seen.Add(acc.Id)) acc.Id = NewId();
            acc.RedeemedCodes ??= new List<string>();
            acc.NotifiedCodes ??= new List<string>();
        }

        if (cfg.Accounts.Count == 0) cfg.MainAccountId = "";
        else if (cfg.Accounts.All(a => a.Id != cfg.MainAccountId)) cfg.MainAccountId = cfg.Accounts[0].Id;

        ApplyMainToLegacy(cfg);
    }

    public static void EnsureMigrated(LauncherSettings? settings)
    {
        if (settings is null) return;
        EnsureMigrated(EnsureSettings(settings));
    }

    /// <summary>Đặt tài khoản chính mới và đồng bộ lại toàn bộ tab.</summary>
    public static bool SetMain(HoYoLabCheckInSettings cfg, string accountId)
    {
        var target = cfg.Accounts?.FirstOrDefault(a => a.Id == accountId);
        if (target is null) return false;

        CaptureLegacyToMain(cfg);   // lưu trạng thái tài khoản chính cũ
        cfg.MainAccountId = target.Id;
        ApplyMainToLegacy(cfg);     // nạp trạng thái tài khoản mới ra các trường cũ
        return true;
    }

    public static bool SetMain(LauncherSettings settings, string accountId) =>
        SetMain(EnsureSettings(settings), accountId);

    /// <summary>
    /// Tìm tài khoản đã có cùng danh tính HoYoLAB (so theo ltuid, không so theo token vì
    /// token đổi mỗi lần đăng nhập). Dùng để chặn thêm trùng khi cửa sổ đăng nhập vẫn còn
    /// phiên của tài khoản trước.
    /// </summary>
    public static HoYoLabAccount? FindByCookie(HoYoLabCheckInSettings cfg, string cookie)
    {
        if (cfg.Accounts is null) return null;
        if (!HoYoLabCheckInService.TryExtractCredentials(cookie, out var uid, out _, out _)) return null;
        foreach (var acc in cfg.Accounts)
        {
            if (!HoYoLabCheckInService.TryExtractCredentials(acc.Cookie, out var otherUid, out _, out _)) continue;
            if (string.Equals(uid, otherUid, StringComparison.Ordinal)) return acc;
        }
        return null;
    }

    public static HoYoLabAccount? FindByCookie(LauncherSettings settings, string cookie) =>
        FindByCookie(EnsureSettings(settings), cookie);

    /// <summary>
    /// Thêm tài khoản mới. Trả về null nếu đã đủ <see cref="MaxAccounts"/>, cookie không hợp lệ
    /// hoặc tài khoản đó đã có trong danh sách.
    /// </summary>
    public static HoYoLabAccount? Add(HoYoLabCheckInSettings cfg, string cookie, string? name = null)
    {
        cfg.Accounts ??= new List<HoYoLabAccount>();
        if (cfg.Accounts.Count >= MaxAccounts) return null;
        var trimmed = (cookie ?? "").Trim();
        if (!HoYoLabCheckInService.HasCredentials(trimmed)) return null;
        if (FindByCookie(cfg, trimmed) is not null) return null;

        CaptureLegacyToMain(cfg);
        var acc = new HoYoLabAccount
        {
            Id = NewId(),
            Name = string.IsNullOrWhiteSpace(name) ? "" : name!.Trim(),
            Cookie = trimmed,
            ActId = string.IsNullOrWhiteSpace(cfg.ActId) ? "e202102251931481" : cfg.ActId
        };
        cfg.Accounts.Add(acc);

        if (cfg.Accounts.Count == 1 || string.IsNullOrEmpty(cfg.MainAccountId))
        {
            cfg.MainAccountId = acc.Id;
            ApplyMainToLegacy(cfg);
        }
        return acc;
    }

    public static HoYoLabAccount? Add(LauncherSettings settings, string cookie, string? name = null) =>
        Add(EnsureSettings(settings), cookie, name);

    /// <summary>Xoá tài khoản; nếu xoá tài khoản chính thì tài khoản kế tiếp lên làm chính.</summary>
    public static bool Remove(HoYoLabCheckInSettings cfg, string accountId)
    {
        var acc = cfg.Accounts?.FirstOrDefault(a => a.Id == accountId);
        if (acc is null) return false;

        var wasMain = cfg.MainAccountId == acc.Id;
        cfg.Accounts!.Remove(acc);

        if (cfg.Accounts.Count == 0)
        {
            cfg.MainAccountId = "";
            ClearLegacy(cfg);
        }
        else if (wasMain)
        {
            cfg.MainAccountId = cfg.Accounts[0].Id;
            ApplyMainToLegacy(cfg);
        }
        return true;
    }

    public static bool Remove(LauncherSettings settings, string accountId) =>
        Remove(EnsureSettings(settings), accountId);

    // ------------------------------------------------------------------
    // Hiển thị
    // ------------------------------------------------------------------

    /// <summary>Tên hiển thị: tên người dùng đặt → nickname HoYoLAB → "Tài khoản N".</summary>
    public static string DisplayName(HoYoLabCheckInSettings cfg, HoYoLabAccount account)
    {
        if (!string.IsNullOrWhiteSpace(account.Name)) return account.Name.Trim();
        if (!string.IsNullOrWhiteSpace(account.NoteNickname)) return account.NoteNickname.Trim();
        var index = cfg.Accounts?.IndexOf(account) ?? -1;
        return Loc.Tf("Tài khoản {0}", index >= 0 ? index + 1 : 1);
    }

    public static string DisplayName(LauncherSettings settings, HoYoLabAccount account) =>
        DisplayName(EnsureSettings(settings), account);

    /// <summary>Hai ký tự đầu để vẽ avatar chữ khi chưa có ảnh.</summary>
    public static string Initials(HoYoLabCheckInSettings cfg, HoYoLabAccount account)
    {
        var name = DisplayName(cfg, account).Trim();
        if (name.Length == 0) return "?";
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 2 && parts[0].Length > 0 && parts[1].Length > 0)
            return char.ToUpperInvariant(parts[0][0]).ToString() + char.ToUpperInvariant(parts[1][0]);
        return char.ToUpperInvariant(name[0]).ToString();
    }

    public static string Initials(LauncherSettings settings, HoYoLabAccount account) =>
        Initials(EnsureSettings(settings), account);

    /// <summary>Có tài khoản nào cần điểm danh hôm nay không (đã có cookie, chưa điểm danh).</summary>
    public static bool AnyPending(HoYoLabCheckInSettings? cfg)
    {
        if (cfg?.Accounts is null) return false;
        foreach (var acc in cfg.Accounts)
        {
            if (!HoYoLabCheckInService.HasCredentials(acc.Cookie)) continue;
            if (!HoYoLabCheckInService.IsCheckedToday(acc.LastCheckInUtc)) return true;
        }
        return false;
    }

    public static bool AnyPending(LauncherSettings? settings) =>
        settings?.HoYoLabCheckIn is null ? false : AnyPending(settings.HoYoLabCheckIn);

    // ------------------------------------------------------------------
    // Đồng bộ hai chiều giữa tài khoản chính và bộ trường cấp cao nhất
    // ------------------------------------------------------------------

    /// <summary>Tài khoản chính → các trường cũ (sau khi nạp file hoặc khi đổi tài khoản chính).</summary>
    public static void ApplyMainToLegacy(HoYoLabCheckInSettings cfg)
    {
        var main = MainAccount(cfg);
        if (main is null)
        {
            ClearLegacy(cfg);
            return;
        }
        ApplyInto(main, cfg);
    }

    public static void ApplyMainToLegacy(LauncherSettings? settings)
    {
        if (settings?.HoYoLabCheckIn is null) return;
        ApplyMainToLegacy(settings.HoYoLabCheckIn);
    }

    /// <summary>Các trường cũ → tài khoản chính (ngay trước khi ghi file).</summary>
    public static void CaptureLegacyToMain(HoYoLabCheckInSettings cfg)
    {
        var main = MainAccount(cfg);
        if (main is null) return;
        CaptureLegacyInto(main, cfg);
    }

    public static void CaptureLegacyToMain(LauncherSettings? settings)
    {
        if (settings?.HoYoLabCheckIn is null) return;
        CaptureLegacyToMain(settings.HoYoLabCheckIn);
    }

    private static void ApplyInto(HoYoLabAccount from, HoYoLabCheckInSettings to)
    {
        to.Cookie = from.Cookie;
        to.ActId = from.ActId;
        to.LastCheckInUtc = from.LastCheckInUtc;
        to.LastResult = from.LastResult;
        to.LastSuccess = from.LastSuccess;
        to.InventoryRegion = from.InventoryRegion;
        to.InventoryUid = from.InventoryUid;
        to.RedeemServer = from.RedeemServer;
        to.RedeemedCodes = new List<string>(from.RedeemedCodes);
        to.NotifiedCodes = new List<string>(from.NotifiedCodes);
        to.RedeemLastFetchUtc = from.RedeemLastFetchUtc;
        to.RedeemLastResult = from.RedeemLastResult;
        to.RedeemLastUtc = from.RedeemLastUtc;
        to.NoteRegion = from.NoteRegion;
        to.NoteUid = from.NoteUid;
        to.NoteNickname = from.NoteNickname;
        to.NoteDsSaltIndex = from.NoteDsSaltIndex;
        to.NoteLastFetchUtc = from.NoteLastFetchUtc;
        to.NoteCurrentResin = from.NoteCurrentResin;
        to.NoteMaxResin = from.NoteMaxResin;
        to.NoteResinFullUtc = from.NoteResinFullUtc;
        to.NoteCurrentHomeCoin = from.NoteCurrentHomeCoin;
        to.NoteMaxHomeCoin = from.NoteMaxHomeCoin;
        to.NoteHomeCoinFullUtc = from.NoteHomeCoinFullUtc;
        to.NoteExpeditions = from.NoteExpeditions;
        to.NoteExpeditionsMax = from.NoteExpeditionsMax;
        to.NoteTasksFinished = from.NoteTasksFinished;
        to.NoteTasksTotal = from.NoteTasksTotal;
        to.NoteDiscountRemaining = from.NoteDiscountRemaining;
        to.NoteDiscountTotal = from.NoteDiscountTotal;
        to.NotifiedResin190Utc = from.NotifiedResin190Utc;
        to.NotifiedResin200Utc = from.NotifiedResin200Utc;
        to.NotifiedCoin2200Utc = from.NotifiedCoin2200Utc;
        to.NotifiedCoin2400Utc = from.NotifiedCoin2400Utc;
    }

    private static void CaptureLegacyInto(HoYoLabAccount to, HoYoLabCheckInSettings from)
    {
        to.Cookie = from.Cookie;
        to.ActId = from.ActId;
        to.LastCheckInUtc = from.LastCheckInUtc;
        to.LastResult = from.LastResult;
        to.LastSuccess = from.LastSuccess;
        to.InventoryRegion = from.InventoryRegion;
        to.InventoryUid = from.InventoryUid;
        to.RedeemServer = from.RedeemServer;
        to.RedeemedCodes = new List<string>(from.RedeemedCodes);
        to.NotifiedCodes = new List<string>(from.NotifiedCodes);
        to.RedeemLastFetchUtc = from.RedeemLastFetchUtc;
        to.RedeemLastResult = from.RedeemLastResult;
        to.RedeemLastUtc = from.RedeemLastUtc;
        to.NoteRegion = from.NoteRegion;
        to.NoteUid = from.NoteUid;
        to.NoteNickname = from.NoteNickname;
        to.NoteDsSaltIndex = from.NoteDsSaltIndex;
        to.NoteLastFetchUtc = from.NoteLastFetchUtc;
        to.NoteCurrentResin = from.NoteCurrentResin;
        to.NoteMaxResin = from.NoteMaxResin;
        to.NoteResinFullUtc = from.NoteResinFullUtc;
        to.NoteCurrentHomeCoin = from.NoteCurrentHomeCoin;
        to.NoteMaxHomeCoin = from.NoteMaxHomeCoin;
        to.NoteHomeCoinFullUtc = from.NoteHomeCoinFullUtc;
        to.NoteExpeditions = from.NoteExpeditions;
        to.NoteExpeditionsMax = from.NoteExpeditionsMax;
        to.NoteTasksFinished = from.NoteTasksFinished;
        to.NoteTasksTotal = from.NoteTasksTotal;
        to.NoteDiscountRemaining = from.NoteDiscountRemaining;
        to.NoteDiscountTotal = from.NoteDiscountTotal;
        to.NotifiedResin190Utc = from.NotifiedResin190Utc;
        to.NotifiedResin200Utc = from.NotifiedResin200Utc;
        to.NotifiedCoin2200Utc = from.NotifiedCoin2200Utc;
        to.NotifiedCoin2400Utc = from.NotifiedCoin2400Utc;
    }

    private static void ClearLegacy(HoYoLabCheckInSettings cfg)
    {
        cfg.Cookie = "";
        cfg.LastCheckInUtc = 0;
        cfg.LastResult = "";
        cfg.LastSuccess = false;
        cfg.InventoryRegion = "";
        cfg.InventoryUid = "";
        cfg.RedeemedCodes = new List<string>();
        cfg.NotifiedCodes = new List<string>();
        cfg.RedeemLastFetchUtc = 0;
        cfg.RedeemLastResult = "";
        cfg.RedeemLastUtc = 0;
        cfg.NoteRegion = "";
        cfg.NoteUid = "";
        cfg.NoteNickname = "";
        cfg.NoteDsSaltIndex = -1;
        cfg.NoteLastFetchUtc = 0;
        cfg.NoteCurrentResin = -1;
        cfg.NoteMaxResin = 200;
        cfg.NoteResinFullUtc = 0;
        cfg.NoteCurrentHomeCoin = -1;
        cfg.NoteMaxHomeCoin = 2400;
        cfg.NoteHomeCoinFullUtc = 0;
        cfg.NoteExpeditions = -1;
        cfg.NoteExpeditionsMax = 5;
        cfg.NoteTasksFinished = -1;
        cfg.NoteTasksTotal = -1;
        cfg.NoteDiscountRemaining = -1;
        cfg.NoteDiscountTotal = 3;
        cfg.NotifiedResin190Utc = 0;
        cfg.NotifiedResin200Utc = 0;
        cfg.NotifiedCoin2200Utc = 0;
        cfg.NotifiedCoin2400Utc = 0;
    }
}
