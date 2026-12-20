using System;
using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using HoYoLauncherModsWinUI.Services;
namespace HoYoLauncherModsWinUI.Services;
public sealed class LauncherUpdateInfo
{
    public bool Success { get; set; } = true;
    public string? Error { get; set; }
    public bool HasUpdate { get; set; }
    public string CurrentVersion { get; set; } = "";
    public string LatestVersion { get; set; } = "";
    public string ReleaseName { get; set; } = "";
    public string ReleaseUrl { get; set; } = "";
    public string AssetName { get; set; } = "";
    public string AssetUrl { get; set; } = "";
    public long AssetSizeBytes { get; set; }
    public string AssetSizeText => AssetSizeBytes > 0 ? $"{AssetSizeBytes / 1024.0 / 1024.0:0.##} MB" : "";
}
public class LauncherUpdateService
{
    public const string RepoOwner = "manh00937-ui";
    public const string RepoName = "HoYo_Launcher_Mods";
    public const string ReleasesPageUrl = $"https://github.com/{RepoOwner}/{RepoName}/releases";
    private const string ReleaseListUrl = $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases?per_page=20";
    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly Regex VersionPattern = new(@"\d+(?:\.\d+)+", RegexOptions.Compiled);
    private readonly AppStateService _state;
    private LauncherUpdateInfo? _pending;
    private bool _showing;
    public LauncherUpdateService(AppStateService state) => _state = state;
    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient(new HttpClientHandler
        {
            AutomaticDecompression = System.Net.DecompressionMethods.All
        })
        {
            Timeout = TimeSpan.FromSeconds(20)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("HoYoLauncherMods-UpdateCheck");
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }
    public static string CurrentVersion => DevSettingsService.Instance.DisplayVersion(BuildVersion);
    public static string BuildVersion
    {
        get
        {
            var asm = Assembly.GetEntryAssembly();
            var attr = asm == null
                ? null
                : Attribute.GetCustomAttribute(asm, typeof(AssemblyInformationalVersionAttribute))
                    as AssemblyInformationalVersionAttribute;
            var v = attr?.InformationalVersion ?? asm?.GetName().Version?.ToString() ?? "0.0.0";
            int plus = v.IndexOf('+');
            return plus > 0 ? v.Substring(0, plus) : v;
        }
    }
    public static string ExtractVersion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var m = VersionPattern.Match(text);
        return m.Success ? m.Value : "";
    }
    public static bool IsNewer(string candidate, string current)
    {
        var a = SplitVersion(candidate);
        var b = SplitVersion(current);
        if (a.Length == 0 || b.Length == 0) return false;
        for (int i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            int x = i < a.Length ? a[i] : 0;
            int y = i < b.Length ? b[i] : 0;
            if (x != y) return x > y;
        }
        return false;
    }
    private static int[] SplitVersion(string v)
    {
        if (string.IsNullOrWhiteSpace(v)) return Array.Empty<int>();
        var parts = v.Split('.');
        var nums = new int[parts.Length];
        for (int i = 0; i < parts.Length; i++)
            nums[i] = int.TryParse(parts[i], out int n) ? n : 0;
        return nums;
    }
    public async Task<LauncherUpdateInfo> CheckAsync()
    {
        var info = new LauncherUpdateInfo { Success = true, CurrentVersion = CurrentVersion };
        try
        {
            var listJson = await GetStringAsync(ReleaseListUrl);
            using var doc = JsonDocument.Parse(listJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
            {
                info.Success = false;
                info.Error = "Chưa có bản phát hành nào trên GitHub.";
                return info;
            }
            var best = default(JsonElement);
            var bestVersion = "";
            bool found = false;
            foreach (var rel in doc.RootElement.EnumerateArray())
            {
                if (rel.TryGetProperty("draft", out var dv) && dv.ValueKind == JsonValueKind.True) continue;
                if (rel.TryGetProperty("prerelease", out var pv) && pv.ValueKind == JsonValueKind.True) continue;
                if (GetString(rel, "tag_name").IndexOf("starluxe", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    GetString(rel, "name").IndexOf("starluxe", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                var version = ExtractVersion(GetString(rel, "tag_name"));
                if (version.Length == 0) version = ExtractVersion(GetString(rel, "name"));
                if (version.Length == 0) continue;
                if (!found || IsNewer(version, bestVersion))
                {
                    best = rel;
                    bestVersion = version;
                    found = true;
                }
            }
            if (!found)
            {
                info.Success = false;
                info.Error = "Chưa có bản phát hành nào đọc được số phiên bản trên GitHub.";
                return info;
            }
            ParseRelease(best, info);
            info.HasUpdate = info.LatestVersion.Length > 0 && IsNewer(info.LatestVersion, info.CurrentVersion);
            return info;
        }
        catch (HttpRequestException)
        {
            info.Success = false;
            info.Error = "Không kết nối được tới GitHub — kiểm tra kết nối mạng rồi thử lại.";
            return info;
        }
        catch (TaskCanceledException)
        {
            info.Success = false;
            info.Error = "Kiểm tra update quá hạn mức thời gian — thử lại sau.";
            return info;
        }
        catch (Exception ex)
        {
            info.Success = false;
            info.Error = "Lỗi khi kiểm tra update: " + ex.Message;
            return info;
        }
    }
    private static async Task<string> GetStringAsync(string url)
    {
        using var resp = await Http.GetAsync(url);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsStringAsync();
    }
    private static void ParseRelease(JsonElement rel, LauncherUpdateInfo info)
    {
        string tag = GetString(rel, "tag_name");
        string name = GetString(rel, "name");
        info.ReleaseName = string.IsNullOrWhiteSpace(name) ? tag : name;
        info.ReleaseUrl = GetString(rel, "html_url");
        info.LatestVersion = ExtractVersion(tag);
        if (info.LatestVersion.Length == 0) info.LatestVersion = ExtractVersion(name);
        if (!rel.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            return;
        string bestName = "", bestUrl = "";
        long bestSize = 0;
        foreach (var a in assets.EnumerateArray())
        {
            string an = GetString(a, "name");
            string url = GetString(a, "browser_download_url");
            if (url.Length == 0 || !an.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;
            if (an.IndexOf("starluxe", StringComparison.OrdinalIgnoreCase) >= 0) continue;
            long size = a.TryGetProperty("size", out var sz) && sz.TryGetInt64(out long s) ? s : 0;
            if (an.IndexOf("hoyo", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                bestName = an; bestUrl = url; bestSize = size;
                break;
            }
            if (bestUrl.Length == 0)
            {
                bestName = an; bestUrl = url; bestSize = size;
            }
        }
        info.AssetName = bestName;
        info.AssetUrl = bestUrl;
        info.AssetSizeBytes = bestSize;
    }
    private static string GetString(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? ""
            : "";
    public bool IsSnoozed()
    {
        long until = _state.Database.Settings.LauncherUpdateSnoozeUntilUtc;
        return until > 0 && DateTimeOffset.UtcNow.ToUnixTimeSeconds() < until;
    }
    public async Task CheckPendingAsync()
    {
        if (_showing || _pending != null || IsSnoozed()) return;
        if (_state.IsSetupMode) return;
        var info = await CheckAsync();
        if (info.Success && info.HasUpdate) _pending = info;
    }
    public async Task TryShowPendingAsync(XamlRoot root)
    {
        if (_showing || _pending == null) return;
        if (IsSnoozed()) { _pending = null; return; }
        var info = _pending;
        _pending = null;
        _showing = true;
        try { await ShowUpdateAvailableAsync(root, info!, allowSnooze: true); }
        finally { _showing = false; }
    }
    private static async Task<ContentDialogResult> ShowSafelyAsync(ContentDialog dialog)
    {
        for (int attempt = 0; attempt < 10; attempt++)
        {
            try { return await dialog.ShowAsync(); }
            catch { await Task.Delay(800); }
        }
        return ContentDialogResult.None;
    }
    public async Task ShowUpdateAvailableAsync(XamlRoot root, LauncherUpdateInfo info, bool allowSnooze)
    {
        const uint Accent = 0xFF5B8DEF;
        static SolidColorBrush B(uint argb) => new(Color.FromArgb(
            (byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(new TextBlock
        {
            Text = Loc.T("🚀 Launcher đã có phiên bản mới trên GitHub."),
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = HoYoLauncherModsWinUI.Services.ThemeService.GetBrush("AppTextPrimaryBrush"),
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 440
        });
        panel.Children.Add(new TextBlock
        {
            Text = Loc.Tf("Phiên bản hiện tại:  {0}", info.CurrentVersion),
            FontSize = 13,
            Foreground = HoYoLauncherModsWinUI.Services.ThemeService.GetBrush("AppTextSecondaryBrush"),
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 440
        });
        panel.Children.Add(new TextBlock
        {
            Text = Loc.Tf("Phiên bản mới:  {0}", info.LatestVersion),
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            Foreground = B(Accent),
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 440
        });
        if (!string.IsNullOrWhiteSpace(info.ReleaseName) && info.ReleaseName != info.LatestVersion)
            panel.Children.Add(new TextBlock
            {
                Text = info.ReleaseName,
                FontSize = 12,
                Foreground = HoYoLauncherModsWinUI.Services.ThemeService.GetBrush("AppTextSecondaryBrush"),
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 440
            });
        if (info.AssetSizeBytes > 0)
            panel.Children.Add(new TextBlock
            {
                Text = Loc.Tf("Gói cập nhật .zip: {0}", info.AssetSizeText),
                FontSize = 12,
                Foreground = HoYoLauncherModsWinUI.Services.ThemeService.GetBrush("AppTextSecondaryBrush"),
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 440
            });
        panel.Children.Add(new TextBlock
        {
            Text = Loc.T("Bấm «⚡ Update Ngay» để launcher đóng hẳn và mở «HoYo Launcher Update» — tại đó ") +
                   "bấm «⬇ Tải Xuống Bản Cập Nhật Mới Nhất» để tải gói .zip mới nhất từ GitHub rồi " +
                   "tự xác minh và cập nhật. Nếu tải lỗi (mất mạng) vẫn kéo thả file .zip thủ công " +
                   "được như trước.",
            FontSize = 11,
            Foreground = HoYoLauncherModsWinUI.Services.ThemeService.GetBrush("AppTextSecondaryBrush"),
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 440,
            Margin = new Thickness(0, 4, 0, 0)
        });
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = Loc.T("🔄 Có Phiên Bản Launcher Mới"),
            Content = panel,
            PrimaryButtonText = "⚡ Update Ngay",
            CloseButtonText = Loc.T("Đóng"),
            DefaultButton = ContentDialogButton.Close
        };
        if (allowSnooze) dialog.SecondaryButtonText = Loc.T("🔕 Đóng 24h");
        ThemeService.StyleDialog(dialog);
        var result = await ShowSafelyAsync(dialog);
        switch (result)
        {
            case ContentDialogResult.Primary:
                await StartUpdaterAndExitAsync(root);
                break;
            case ContentDialogResult.Secondary:
                SnoozeFor24Hours();
                break;
        }
    }
    public async Task RunManualCheckAsync(XamlRoot root)
    {
        var info = await CheckAsync();
        if (!info.Success)
        {
            await ShowMessageAsync(root, Loc.T("Không kiểm tra được Update"),
                (info.Error ?? "Không rõ nguyên nhân.") +
                Loc.Tf("\n\nBạn vẫn có thể tải file .zip bản mới thủ công tại:\n{0}", ReleasesPageUrl));
            return;
        }
        if (info.HasUpdate)
        {
            await ShowUpdateAvailableAsync(root, info, allowSnooze: false);
            return;
        }
        string latest = info.LatestVersion.Length > 0 ? info.LatestVersion : "mới nhất";
        await ShowMessageAsync(root, Loc.T("Không có Update mới"),
            "Không có Update mới — Phiên bản Launcher hiện tại là mới nhất.\n\n" +
            Loc.Tf("Phiên bản hiện tại: {0}\n", info.CurrentVersion) +
            Loc.Tf("Phiên bản mới nhất trên GitHub: {0}", latest));
    }
    public void SnoozeFor24Hours()
    {
        var settings = _state.Database.Settings;
        settings.LauncherUpdateSnoozeUntilUtc =
            DateTimeOffset.UtcNow.AddHours(24).ToUnixTimeSeconds();
        _state.SaveDatabase();
    }
    private static async Task ShowMessageAsync(XamlRoot root, string title, string message)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = title,
            Content = new TextBlock
            {
                Text = message,
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 440
            },
            CloseButtonText = Loc.T("Đóng"),
            DefaultButton = ContentDialogButton.Close
        };
        ThemeService.StyleDialog(dialog);
        await ShowSafelyAsync(dialog);
    }
    public async Task StartUpdaterAndExitAsync(XamlRoot root)
    {
        string? updaterPath = LauncherUpdateStarter.FindUpdaterPath();
        if (updaterPath == null)
        {
            await ShowMessageAsync(root, Loc.T("Không tìm thấy trình cập nhật"),
                "Chưa thấy file «launcher Update.exe» ở thư mục gốc bên ngoài thư mục launcher. " +
                "Hãy đặt file này vào cùng thư mục cha với thư mục «System» rồi thử lại.");
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = updaterPath,
                WorkingDirectory = System.IO.Path.GetDirectoryName(updaterPath)!,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            await ShowMessageAsync(root, Loc.T("Không mở được trình cập nhật"), ex.Message);
            return;
        }
        _state.SessionWindowSize = null;
        Application.Current.Exit();
    }
}
