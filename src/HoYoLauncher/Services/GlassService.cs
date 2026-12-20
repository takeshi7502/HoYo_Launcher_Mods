using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace HoYoLauncherModsWinUI.Services;
public static class GlassService
{
    private static readonly string[] Themes = { "Dark", "Light" };
    private static readonly string[] TintKeys = { "LgCardAcrylic", "LgPaneAcrylic" };
    public static void Apply(double percent)
    {
        var factor = Math.Clamp(percent, 0, 200) / 100.0;
        foreach (var theme in Themes)
            foreach (var key in TintKeys)
                ScaleTint(theme, key, factor);
        if (Math.Abs(GlassState.GlassFactor - factor) > 0.0001)
        {
            GlassState.GlassFactor = factor;
            GlassState.NotifyChanged();
        }
    }
    private static void ScaleTint(string themeKey, string brushKey, double factor)
    {
        if (Application.Current?.Resources is not { } resources) return;
        var opacity = Math.Clamp(factor, 0, 1);
        foreach (var brush in FindBrushes<Brush>(resources, brushKey, themeKey))
        {
            if (Math.Abs(brush.Opacity - opacity) <= 0.0001) continue;
            brush.Opacity = opacity;
        }
    }
    private static IEnumerable<T> FindBrushes<T>(ResourceDictionary dict, string key, string themeKey) where T : Brush
    {
        if (dict.ThemeDictionaries.TryGetValue(themeKey, out var themed) &&
            themed is ResourceDictionary themeDict &&
            themeDict.TryGetValue(key, out var value) &&
            value is T themedBrush)
        {
            yield return themedBrush;
        }
        foreach (var merged in dict.MergedDictionaries)
            foreach (var brush in FindBrushes<T>(merged, key, themeKey))
                yield return brush;
    }
}
