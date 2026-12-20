using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Web.WebView2.Core;
namespace HoYoLauncherModsWinUI.Services;
public static class HoYoLabCookieSync
{
    private const string CookieDomain = ".hoyolab.com";
    public static async Task<bool> SyncAsync(CoreWebView2? core, string? cookieString)
    {
        if (core is null) return false;
        var pairs = ParseCookiePairs(cookieString);
        if (pairs.Count == 0) return false;
        var written = 0;
        foreach (var (name, value) in pairs)
        {
            try
            {
                var cookie = core.CookieManager.CreateCookie(name, value, CookieDomain, "/");
                cookie.IsSecure = true;
                cookie.SameSite = CoreWebView2CookieSameSiteKind.None;
                cookie.Expires = DateTimeOffset.UtcNow.AddDays(30).ToUnixTimeSeconds();
                core.CookieManager.AddOrUpdateCookie(cookie);
                written++;
            }
            catch
            {
            }
        }
        return written > 0;
    }
    public static string? GetLauncherCookie()
    {
        try
        {
            return App.Services.GetRequiredService<AppStateService>()
                .Database.Settings?.HoYoLabCheckIn?.Cookie;
        }
        catch
        {
            return null;
        }
    }
    public static bool HasLoginTokens(IReadOnlyDictionary<string, string> cookies) =>
        (cookies.ContainsKey("ltoken_v2") && cookies.ContainsKey("ltuid_v2"))
        || (cookies.ContainsKey("ltoken") && cookies.ContainsKey("ltuid"))
        || cookies.ContainsKey("cookie_token_v2");
    public static Dictionary<string, string> ParseCookiePairs(string? raw)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(raw)) return result;
        foreach (var part in raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0) continue;
            var name = part[..eq].Trim();
            var value = part[(eq + 1)..].Trim();
            if (name.Length > 0 && value.Length > 0) result[name] = value;
        }
        return result;
    }
}