using System;
using System.IO;
using System.Text.Json;
using HoYoLauncherModsWinUI.Models;
namespace HoYoLauncherModsWinUI.Services;
public class BootstrapService
{
    private static readonly string RootDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HoYoLauncherModsWinUI");
    private static readonly string LegacyFile = Path.Combine(RootDir, "settings.json");
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
    private string _activeFile = LegacyFile;
    public string? ActiveFile => _activeFile;
    public static string ScopedFileFor(string scopeFolder) =>
        Path.Combine(RootDir, "installs", FamilyPathService.StableKey(scopeFolder) + ".json");
    public AppBootstrap Load() => Load(null, AppContext.BaseDirectory);
    public AppBootstrap Load(string? familyFolder, string? fallbackScope = null)
    {
        var scope = !string.IsNullOrWhiteSpace(familyFolder)
            ? familyFolder!
            : (string.IsNullOrWhiteSpace(fallbackScope) ? AppContext.BaseDirectory : fallbackScope!);
        var scopedFile = ScopedFileFor(scope);
        _activeFile = scopedFile;
        var own = TryRead(scopedFile);
        if (own != null) return own;
        var legacy = TryRead(LegacyFile);
        if (legacy != null && FamilyPathService.IsInsideFolder(legacy.DataFile, scope))
        {
            try { Save(legacy); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
            return legacy;
        }
        return new AppBootstrap { DataFile = "", Opacity = 1.0 };
    }
    private static AppBootstrap? TryRead(string file)
    {
        try
        {
            if (!File.Exists(file)) return null;
            return JsonSerializer.Deserialize<AppBootstrap>(File.ReadAllText(file));
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            return null;
        }
    }
    public void Save(AppBootstrap b)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_activeFile)!);
        File.WriteAllText(_activeFile, JsonSerializer.Serialize(b, JsonOpts));
    }
}
