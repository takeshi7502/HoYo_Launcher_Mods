using System;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using HoYoLauncherModsWinUI.Services;
namespace HoYoLauncherModsWinUI.Services;
public class ImportantNoticeService
{
    public const string NoticeFileName = "THÔNG BÁO";
    public static readonly string NoticeRawUrl =
        "https://raw.githubusercontent.com/" + LauncherUpdateService.RepoOwner + "/" +
        LauncherUpdateService.RepoName + "/main/" + Uri.EscapeDataString(NoticeFileName);
    private static readonly HttpClient Http = CreateHttpClient();
    private readonly AppStateService _state;
    public static string CurrentNoticeUrl
    {
        get
        {
            try
            {
                var url = DevSettingsService.Instance.Data.ImportantNoticeUrl?.Trim();
                if (!string.IsNullOrWhiteSpace(url)
                    && Uri.TryCreate(url, UriKind.Absolute, out var uri)
                    && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
                    return url;
            }
            catch {   }
            return NoticeRawUrl;
        }
    }
    private string? _pending;
    private bool _showing;
    public ImportantNoticeService(AppStateService state) => _state = state;
    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient(new HttpClientHandler
        {
            AutomaticDecompression = System.Net.DecompressionMethods.All
        })
        {
            Timeout = TimeSpan.FromSeconds(20)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("HoYoLauncherMods-NoticeCheck");
        return client;
    }
    private static string ComputeContentHash(string content) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content.Trim())));
    public bool IsDismissed(string content)
    {
        var stored = _state.Database.Settings.ImportantNoticeDismissedHash;
        return !string.IsNullOrEmpty(stored) && ComputeContentHash(content) == stored;
    }
    public void DismissUntilNewerContent(string content)
    {
        _state.Database.Settings.ImportantNoticeDismissedHash = ComputeContentHash(content);
        _state.SaveDatabase();
    }
    public bool HasPending => _pending != null;
    public async Task<string?> FetchAsync() => await FetchUrlAsync(CurrentNoticeUrl);
    public static async Task<string?> FetchUrlAsync(string url)
    {
        try
        {
            var requestUrl = url + "?t=" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            using var resp = await Http.GetAsync(requestUrl);
            resp.EnsureSuccessStatusCode();
            var bytes = await resp.Content.ReadAsByteArrayAsync();
            var text = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF').Trim();
            return text.Length == 0 ? null : text;
        }
        catch
        {
            return null;
        }
    }
    public async Task CheckPendingAsync()
    {
        if (_showing || _pending != null) return;
        if (_state.IsSetupMode) return;
        var text = await FetchAsync();
        if (text == null || IsDismissed(text)) return;
        _pending = text;
    }
    public async Task TryShowPendingAsync(XamlRoot root)
    {
        if (_showing || _pending == null) return;
        var text = _pending;
        _pending = null;
        _showing = true;
        try { await ShowNoticeDialogAsync(root, text!); }
        finally { _showing = false; }
    }
    private async Task ShowNoticeDialogAsync(XamlRoot root, string content)
    {
        var textBlock = new TextBlock
        {
            Text = content,
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap,
            Foreground = ThemeService.GetBrush("AppTextPrimaryBrush"),
            MaxWidth = 460
        };
        var scroller = new ScrollViewer
        {
            Content = textBlock,
            MaxHeight = 380,
            Margin = new Thickness(0, 4, 0, 0)
        };
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = Loc.T("📢 THÔNG BÁO QUAN TRỌNG"),
            Content = scroller,
            PrimaryButtonText = Loc.T("Đóng"),
            SecondaryButtonText = Loc.T("Đóng đến khi có thông báo mới nhất"),
            DefaultButton = ContentDialogButton.Primary
        };
        ThemeService.StyleDialog(dialog);
        dialog.Resources["ContentDialogMinWidth"] = 560.0;
        dialog.Resources["ContentDialogMaxWidth"] = 720.0;
        var result = await ShowSafelyAsync(dialog);
        if (result == ContentDialogResult.Secondary) DismissUntilNewerContent(content);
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
}
