using System;
using System.Linq;
using Windows.UI;
namespace HoYoLauncherModsWinUI.Services;
public static class ColorHexUtil
{
    public static readonly Color DefaultColor = Color.FromArgb(255, 0x5B, 0x8D, 0xEF);
    public static Color Parse(string? hex, Color? fallback = null)
    {
        var fb = fallback ?? DefaultColor;
        if (string.IsNullOrWhiteSpace(hex)) return fb;
        var h = hex.Trim().TrimStart('#');
        if (h.Length == 3)
            h = string.Concat(h.Select(c => new string(c, 2)));
        try
        {
            if (h.Length == 6)
            {
                var r = Convert.ToByte(h.Substring(0, 2), 16);
                var g = Convert.ToByte(h.Substring(2, 2), 16);
                var b = Convert.ToByte(h.Substring(4, 2), 16);
                return Color.FromArgb(255, r, g, b);
            }
            if (h.Length == 8)
            {
                var a = Convert.ToByte(h.Substring(0, 2), 16);
                var r = Convert.ToByte(h.Substring(2, 2), 16);
                var g = Convert.ToByte(h.Substring(4, 2), 16);
                var b = Convert.ToByte(h.Substring(6, 2), 16);
                return Color.FromArgb(a, r, g, b);
            }
        }
        catch
        {
        }
        return fb;
    }
}
