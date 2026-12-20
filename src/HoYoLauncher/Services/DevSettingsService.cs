using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using Microsoft.UI.Xaml.Media;
namespace HoYoLauncherModsWinUI.Services;
public sealed class DevSettingsData
{
    public bool Unlocked { get; set; }
    public string VersionLabel { get; set; } = "";
    public string OrfixCheckUrl { get; set; } =
        "https://raw.githubusercontent.com/leotorrez/LeoTools/main/releases/ORFix.ini";
    public string OrfixDownloadUrl { get; set; } =
        "https://github.com/leotorrez/LeoTools/tree/main/releases";
    public string ImportantNoticeUrl { get; set; } = ImportantNoticeService.NoticeRawUrl;
    public double EntityIconBorderThickness { get; set; } = 1;
    public string EntityIconBorderColor { get; set; } = "";
    public double ModCardBorderThickness { get; set; } = 0;
    public string ModCardBorderColor { get; set; } = "";
    public double ModItemBorderThickness { get; set; } = 1;
    public string ModItemBorderColor { get; set; } = "";
    public int CheckInIntervalHours { get; set; } = 24;
    public int ProfileRefreshMinutes { get; set; } = 60;
    public int InventoryRefreshHours { get; set; } = 24;
    public int BagRefreshMinutes { get; set; } = 30;
    // Legacy: custom names saved before per-language support. Treated as Vietnamese.
    public Dictionary<string, string> TabLabels { get; set; } = new();
    // Custom names keyed by language code ("vi", "en", ...) then nav tag.
    public Dictionary<string, Dictionary<string, string>> TabLabelsByLanguage { get; set; } = new();
}
public sealed class DevSettingsService
{
    public const string UnlockKey = "25102007";
    private const string FileName = "devsettings.json";
    private const string ProjectMarker = "HoYoLauncher.csproj";
    public static readonly IReadOnlyDictionary<string, string> DefaultTabLabels =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["launch"] = "Khởi chạy",
            ["characters"] = "Nhân vật",
            ["weapons"] = "Vũ khí",
            ["effects"] = "Hiệu ứng",
            ["hoyolab"] = "Admin [ Quản trị viên ]",
            ["database"] = "Cơ sở dữ liệu",
            ["calculator"] = "Công Cụ Dự Tính Bồi Dưỡng",
            ["unsorted"] = "Chưa phân loại",
            ["modfolders"] = "Thư Mục Mod",
            ["fixmods"] = "Fix Mods",
            ["macro"] = "Macro",
            ["trash"] = "Thùng rác",
            ["plugins"] = "Plugin",
            ["settings"] = "Cài đặt"
        };
    public static readonly IReadOnlyList<KeyValuePair<string, string>> TabLabelOrder =
        new List<KeyValuePair<string, string>>(DefaultTabLabels);
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };
    private static DevSettingsService? _instance;
    public static DevSettingsService Instance => _instance ??= new DevSettingsService();
    public DevSettingsData Data { get; private set; } = new();
    public string PrimaryPath { get; }
    private DevSettingsService()
    {
        PrimaryPath = ResolveProjectPath();
        Load();
    }
    private static string ResolveProjectPath()
    {
        var dir = AppContext.BaseDirectory;
        for (var i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
        {
            try
            {
                if (File.Exists(Path.Combine(dir, ProjectMarker)))
                    return Path.Combine(dir, FileName);
            }
            catch {   }
            var parent = Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (string.IsNullOrEmpty(parent) || string.Equals(parent, dir, StringComparison.OrdinalIgnoreCase)) break;
            dir = parent;
        }
        return Path.Combine(AppContext.BaseDirectory, FileName);
    }
    private IEnumerable<string> CandidatePaths()
    {
        yield return PrimaryPath;
        var exeSide = Path.Combine(AppContext.BaseDirectory, FileName);
        if (!string.Equals(PrimaryPath, exeSide, StringComparison.OrdinalIgnoreCase))
            yield return exeSide;
    }
    private void Load()
    {
        foreach (var path in CandidatePaths())
        {
            try
            {
                if (!File.Exists(path)) continue;
                var loaded = JsonSerializer.Deserialize<DevSettingsData>(File.ReadAllText(path), JsonOpts);
                if (loaded != null) { Data = Normalize(loaded); return; }
            }
            catch {   }
        }
        Data = Normalize(new DevSettingsData());
    }
    public void Save()
    {
        Data = Normalize(Data);
        var json = JsonSerializer.Serialize(Data, JsonOpts);
        var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in CandidatePaths())
        {
            if (string.IsNullOrEmpty(path) || !written.Add(path)) continue;
            try
            {
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(path, json);
            }
            catch {   }
        }
    }
    public bool TryUnlock(string? key)
    {
        if (!string.Equals((key ?? "").Trim(), UnlockKey, StringComparison.Ordinal)) return false;
        Data.Unlocked = true;
        Save();
        return true;
    }
    public void Lock()
    {
        Data.Unlocked = false;
        Save();
    }
    public static string? NullIfBlank(string? s) =>
        string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    public static bool TryParseColor(string? text, out Windows.UI.Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.Trim().TrimStart('#');
        if (s.Length == 3) s = $"{s[0]}{s[0]}{s[1]}{s[1]}{s[2]}{s[2]}";
        if (s.Length == 6) s = "FF" + s;
        if (s.Length != 8) return false;
        if (!uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) return false;
        color = Windows.UI.Color.FromArgb(
            (byte)((v >> 24) & 0xFF),
            (byte)((v >> 16) & 0xFF),
            (byte)((v >> 8) & 0xFF),
            (byte)(v & 0xFF));
        return true;
    }
    public double Thickness(string property, double fallback)
    {
        var v = property switch
        {
            nameof(DevSettingsData.EntityIconBorderThickness) => Data.EntityIconBorderThickness,
            nameof(DevSettingsData.ModCardBorderThickness) => Data.ModCardBorderThickness,
            nameof(DevSettingsData.ModItemBorderThickness) => Data.ModItemBorderThickness,
            _ => fallback
        };
        return double.IsNaN(v) || v < 0 || v > 12 ? fallback : v;
    }
    public Brush BorderBrush(string colorProperty, string fallbackBrushKey)
    {
        var raw = colorProperty switch
        {
            nameof(DevSettingsData.EntityIconBorderColor) => Data.EntityIconBorderColor,
            nameof(DevSettingsData.ModCardBorderColor) => Data.ModCardBorderColor,
            nameof(DevSettingsData.ModItemBorderColor) => Data.ModItemBorderColor,
            _ => ""
        };
        return TryParseColor(raw, out var c)
            ? new SolidColorBrush(c)
            : ThemeService.GetBrush(fallbackBrushKey);
    }
    public string DisplayVersion(string buildVersion)
    {
        var v = NullIfBlank(Data.VersionLabel);
        if (v is null) return buildVersion;
        if (v.Length > 0 && (v[0] == 'v' || v[0] == 'V')) v = v.Substring(1).Trim();
        return v.Length == 0 ? buildVersion : v;
    }
    public TimeSpan CheckInInterval()
    {
        var h = Data.CheckInIntervalHours;
        if (h < 1 || h > 168) h = 24;
        return TimeSpan.FromHours(h);
    }
    public TimeSpan ProfileRefreshInterval()
    {
        var m = Data.ProfileRefreshMinutes;
        if (m < 5 || m > 1440) m = 60;
        return TimeSpan.FromMinutes(m);
    }
    public TimeSpan InventoryRefreshInterval()
    {
        var h = Data.InventoryRefreshHours;
        if (h < 1 || h > 168) h = 24;
        return TimeSpan.FromHours(h);
    }
    public TimeSpan BagRefreshInterval()
    {
        var m = Data.BagRefreshMinutes;
        if (m < 5 || m > 1440) m = 30;
        return TimeSpan.FromMinutes(m);
    }

    /// <summary>
    /// Custom name set for one specific language. Never falls back to another
    /// language's custom name — a Vietnamese name must not leak into English UI.
    /// </summary>
    public string? CustomTabLabel(string tag, AppLanguage language)
    {
        var key = NullIfBlank(tag);
        if (key is null) return null;
        var code = Loc.CodeOf(language);
        if (Data.TabLabelsByLanguage is not null
            && Data.TabLabelsByLanguage.TryGetValue(code, out var bucket)
            && bucket.TryGetValue(key, out var custom)
            && NullIfBlank(custom) is { } renamed)
            return renamed;
        return null;
    }

    public void SetCustomTabLabels(AppLanguage language, IReadOnlyDictionary<string, string> labels)
    {
        Data.TabLabelsByLanguage ??= new Dictionary<string, Dictionary<string, string>>();
        var code = Loc.CodeOf(language);
        var bucket = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in labels)
        {
            var value = NullIfBlank(pair.Value);
            if (value is null) continue;
            bucket[pair.Key] = value.Length > 60 ? value[..60] : value;
        }
        if (bucket.Count == 0) Data.TabLabelsByLanguage.Remove(code);
        else Data.TabLabelsByLanguage[code] = bucket;
        // The legacy flat map is kept empty so a saved file cannot re-seed the
        // Vietnamese bucket on the next load.
        Data.TabLabels.Clear();
    }

    /// <summary>
    /// Resolved nav label for a tag: the custom name for the CURRENT language,
    /// otherwise the translated original tab name.
    /// </summary>
    public string? TabLabelOrNull(string tag, AppLanguage? language = null)
    {
        var lang = language ?? Loc.Current;
        var key = NullIfBlank(tag);
        if (key is null) return null;
        if (CustomTabLabel(key, lang) is { } custom) return custom;
        return DefaultTabLabels.TryGetValue(key, out var fallback) ? Loc.TIn(fallback, lang) : null;
    }
    private static DevSettingsData Normalize(DevSettingsData d)
    {
        if (double.IsNaN(d.EntityIconBorderThickness) || d.EntityIconBorderThickness < 0 || d.EntityIconBorderThickness > 12)
            d.EntityIconBorderThickness = 1;
        if (double.IsNaN(d.ModCardBorderThickness) || d.ModCardBorderThickness < 0 || d.ModCardBorderThickness > 12)
            d.ModCardBorderThickness = 0;
        if (double.IsNaN(d.ModItemBorderThickness) || d.ModItemBorderThickness < 0 || d.ModItemBorderThickness > 12)
            d.ModItemBorderThickness = 1;
        if (d.CheckInIntervalHours < 1 || d.CheckInIntervalHours > 168) d.CheckInIntervalHours = 24;
        if (d.ProfileRefreshMinutes < 5 || d.ProfileRefreshMinutes > 1440) d.ProfileRefreshMinutes = 60;
        if (d.InventoryRefreshHours < 1 || d.InventoryRefreshHours > 168) d.InventoryRefreshHours = 24;
        if (d.BagRefreshMinutes < 5 || d.BagRefreshMinutes > 1440) d.BagRefreshMinutes = 30;
        d.VersionLabel = d.VersionLabel?.Trim() ?? "";
        d.OrfixCheckUrl = d.OrfixCheckUrl?.Trim() ?? "";
        d.OrfixDownloadUrl = d.OrfixDownloadUrl?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(d.ImportantNoticeUrl) || !Uri.TryCreate(d.ImportantNoticeUrl, UriKind.Absolute, out var nu)
            || (nu.Scheme != Uri.UriSchemeHttp && nu.Scheme != Uri.UriSchemeHttps))
            d.ImportantNoticeUrl = ImportantNoticeService.NoticeRawUrl;
        d.EntityIconBorderColor = d.EntityIconBorderColor?.Trim() ?? "";
        d.ModCardBorderColor = d.ModCardBorderColor?.Trim() ?? "";
        d.ModItemBorderColor = d.ModItemBorderColor?.Trim() ?? "";
        d.TabLabels ??= new Dictionary<string, string>();
        d.TabLabelsByLanguage ??= new Dictionary<string, Dictionary<string, string>>();

        // Migrate names saved by older versions (flat map = Vietnamese).
        if (d.TabLabels.Count > 0 && !d.TabLabelsByLanguage.ContainsKey("vi"))
        {
            var legacy = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var pair in d.TabLabels)
            {
                var v = NullIfBlank(pair.Value);
                if (v is not null) legacy[pair.Key] = v;
            }
            if (legacy.Count > 0) d.TabLabelsByLanguage["vi"] = legacy;
        }
        d.TabLabels.Clear();

        foreach (var lang in new List<string>(d.TabLabelsByLanguage.Keys))
        {
            var bucket = d.TabLabelsByLanguage[lang];
            if (bucket is null) { d.TabLabelsByLanguage.Remove(lang); continue; }
            foreach (var key in new List<string>(bucket.Keys))
            {
                var v = NullIfBlank(bucket[key]);
                if (v is null) bucket.Remove(key);
                else bucket[key] = v.Length > 60 ? v.Substring(0, 60) : v;
            }
            if (bucket.Count == 0) d.TabLabelsByLanguage.Remove(lang);
        }
        return d;
    }
}
