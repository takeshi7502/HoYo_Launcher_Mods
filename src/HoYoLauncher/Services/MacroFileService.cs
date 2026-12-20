using System.IO;
using System.Text.Json;
using HoYoLauncherModsWinUI.Models;
namespace HoYoLauncherModsWinUI.Services;
public class MacroFileService
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
    public static string GetMacrosRoot(string dataPath)
    {
        var root = Path.Combine(dataPath, "Macros");
        Directory.CreateDirectory(root);
        return root;
    }
    public static string GetMacroFolder(string dataPath, string macroId) =>
        Path.Combine(GetMacrosRoot(dataPath), macroId);
    public static void SaveMacroFile(string dataPath, MacroDefinition macro)
    {
        try
        {
            var folder = GetMacroFolder(dataPath, macro.Id);
            Directory.CreateDirectory(folder);
            var json = JsonSerializer.Serialize(macro, JsonOpts);
            File.WriteAllText(Path.Combine(folder, "macro.json"), json);
        }
        catch
        {
        }
    }
    public static MacroDefinition? LoadMacroFile(string macroFolder)
    {
        try
        {
            var path = Path.Combine(macroFolder, "macro.json");
            if (!File.Exists(path)) return null;
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<MacroDefinition>(json, JsonOpts);
        }
        catch
        {
            return null;
        }
    }
    public static string GetProMacrosRoot(string dataPath)
    {
        var root = Path.Combine(GetMacrosRoot(dataPath), "Pro");
        Directory.CreateDirectory(root);
        return root;
    }
    public static string GetProMacroFolder(string dataPath, string macroId) =>
        Path.Combine(GetProMacrosRoot(dataPath), macroId);
    public static void SaveMacroProFile(string dataPath, MacroProDefinition macro)
    {
        try
        {
            var folder = GetProMacroFolder(dataPath, macro.Id);
            Directory.CreateDirectory(folder);
            var json = JsonSerializer.Serialize(macro, JsonOpts);
            File.WriteAllText(Path.Combine(folder, "macro.json"), json);
        }
        catch
        {
        }
    }
    public static MacroProDefinition? LoadMacroProFile(string macroFolder)
    {
        try
        {
            var path = Path.Combine(macroFolder, "macro.json");
            if (!File.Exists(path)) return null;
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<MacroProDefinition>(json, JsonOpts);
        }
        catch
        {
            return null;
        }
    }
}
