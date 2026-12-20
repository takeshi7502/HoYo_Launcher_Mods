using System.IO;
namespace HoYoLauncherModsWinUI.Services;
public static class LauncherUpdateStarter
{
    public const string UpdaterExeName = "launcher Update.exe";
    public static string? FindUpdaterPath()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir != null)
        {
            string candidate = Path.Combine(dir.FullName, UpdaterExeName);
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        return null;
    }
}
