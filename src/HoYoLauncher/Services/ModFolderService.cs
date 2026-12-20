using System.Collections.Generic;
using HoYoLauncherModsWinUI.Services;
using System.Linq;
using System.Threading.Tasks;
using HoYoLauncherModsWinUI.Models;
namespace HoYoLauncherModsWinUI.Services;
public class ModFolderService
{
    private readonly JunctionService _junction;
    private readonly ShellUtilityService _shell;
    public ModFolderService(JunctionService junction, ShellUtilityService shell)
    {
        _junction = junction;
        _shell = shell;
    }
    public static ModItem? Resolve(LauncherDatabase db, ModFolderEntry entry)
    {
        if (entry.Category == "unsorted")
            return db.Unsorted.FirstOrDefault(m => m.Name == entry.ModName);
        Dictionary<string, EntityGroup> cat;
        try { cat = db.GetCategory(entry.Category); } catch { return null; }
        return cat.TryGetValue(entry.Entity, out var group)
            ? group.Mods.FirstOrDefault(m => m.Name == entry.ModName)
            : null;
    }
    public static bool AddEntry(LauncherDatabase db, ModFolder folder, ModFolderEntry entry)
    {
        var exists = folder.Mods.Any(m =>
            m.Category == entry.Category && m.Entity == entry.Entity && m.ModName == entry.ModName);
        if (exists) return false;
        folder.Mods.Add(entry);
        return true;
    }
    public static void RemoveEntriesFor(LauncherDatabase db, string category, string entity, string modName)
    {
        foreach (var folder in db.ModFolders)
            folder.Mods.RemoveAll(m => m.Category == category && m.Entity == entity && m.ModName == modName);
    }
    public record ApplyResult(int SucceededCount, List<string> Errors);
    public async Task<ApplyResult> EnableGroupAsync(LauncherDatabase db, ModFolder folder)
    {
        var errors = new List<string>();
        int ok = 0;
        var modsPath = db.Settings.ModsPath;
        foreach (var entry in folder.Mods)
        {
            var mod = Resolve(db, entry);
            if (mod == null) { errors.Add(Loc.Tf("{0}: không tìm thấy (có thể đã bị xoá/đổi tên)", entry.ModName)); continue; }
            if (mod.Enabled) { ok++; continue; }
            if (entry.Category == "characters")
                DisableSiblingCharacterMods(db, entry.Entity, entry.ModName, modsPath, errors);
            var r = await _junction.EnableModAsync(mod.Folder, modsPath, mod.Id);
            if (r.Success) { mod.Enabled = true; ok++; }
            else errors.Add($"{mod.Name}: {r.Error}");
        }
        if (ok > 0) _shell.PressF10();
        return new ApplyResult(ok, errors);
    }
    private void DisableSiblingCharacterMods(LauncherDatabase db, string entity, string keepModName, string modsPath, List<string> errors)
    {
        if (!db.Characters.TryGetValue(entity, out var group)) return;
        foreach (var sibling in group.Mods)
        {
            if (sibling.Name == keepModName || !sibling.Enabled) continue;
            var r = _junction.DisableMod(modsPath, sibling.Id);
            if (r.Success) sibling.Enabled = false;
            else errors.Add($"{sibling.Name}: {r.Error}");
        }
    }
    public ApplyResult DisableGroup(LauncherDatabase db, ModFolder folder)
    {
        var errors = new List<string>();
        int ok = 0;
        var modsPath = db.Settings.ModsPath;
        foreach (var entry in folder.Mods)
        {
            var mod = Resolve(db, entry);
            if (mod == null) { errors.Add(Loc.Tf("{0}: không tìm thấy (có thể đã bị xoá/đổi tên)", entry.ModName)); continue; }
            if (!mod.Enabled) { ok++; continue; }
            var r = _junction.DisableMod(modsPath, mod.Id);
            if (r.Success) { mod.Enabled = false; ok++; }
            else errors.Add($"{mod.Name}: {r.Error}");
        }
        if (ok > 0) _shell.PressF10();
        return new ApplyResult(ok, errors);
    }
}
