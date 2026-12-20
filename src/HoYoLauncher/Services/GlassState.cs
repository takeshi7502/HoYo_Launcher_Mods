using System;

namespace HoYoLauncherModsWinUI.Services;

public static class GlassState
{
    public static double GlassFactor { get; set; } = 1.0;
    public static event Action? Changed;
    public static void NotifyChanged() => Changed?.Invoke();
}
