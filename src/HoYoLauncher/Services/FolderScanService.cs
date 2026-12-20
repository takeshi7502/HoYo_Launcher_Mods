using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using HoYoLauncherModsWinUI.Models;
namespace HoYoLauncherModsWinUI.Services;
public class FolderScanService
{
    private static readonly string[] ImageExts = { ".png", ".jpg", ".jpeg", ".webp", ".bmp" };
    private readonly ThumbnailService _thumbs;
    public FolderScanService(ThumbnailService thumbs) => _thumbs = thumbs;
    public sealed class ScanIconOverrides
    {
        public Dictionary<string, string> ModIcons { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> EntityIcons { get; } = new(StringComparer.OrdinalIgnoreCase);
    }
    private static string ResolveIcon(IReadOnlyDictionary<string, string>? overrides, string key, string scanned)
    {
        if (overrides is null) return scanned;
        if (overrides.TryGetValue(key, out var custom) && !string.IsNullOrEmpty(custom) && File.Exists(custom))
            return custom;
        return scanned;
    }
    public static string FindImage(string folder, bool topOnly = false)
    {
        try
        {
            if (topOnly)
            {
                foreach (var f in Directory.EnumerateFiles(folder))
                    if (ImageExts.Contains(Path.GetExtension(f).ToLowerInvariant()))
                        return f;
                return "";
            }
            var stack = new Stack<string>();
            stack.Push(folder);
            while (stack.Count > 0)
            {
                var cur = stack.Pop();
                foreach (var entry in Directory.EnumerateFileSystemEntries(cur))
                {
                    if (Directory.Exists(entry)) stack.Push(entry);
                    else if (ImageExts.Contains(Path.GetExtension(entry).ToLowerInvariant())) return entry;
                }
            }
        }
        catch {  }
        return "";
    }
    public static List<string> FindAllImages(string folder, bool topOnly = false)
    {
        var results = new List<string>();
        try
        {
            if (topOnly)
            {
                foreach (var f in Directory.EnumerateFiles(folder))
                    if (ImageExts.Contains(Path.GetExtension(f).ToLowerInvariant()))
                        results.Add(f);
                return results;
            }
            var stack = new Stack<string>();
            stack.Push(folder);
            while (stack.Count > 0)
            {
                var cur = stack.Pop();
                foreach (var entry in Directory.EnumerateFileSystemEntries(cur))
                {
                    if (Directory.Exists(entry)) stack.Push(entry);
                    else if (ImageExts.Contains(Path.GetExtension(entry).ToLowerInvariant())) results.Add(entry);
                }
            }
        }
        catch {  }
        return results;
    }
    /// <summary>
    /// Dò ảnh VÀ video trong thư mục (dùng cho nền launcher: có thể phát video
    /// xen kẽ với ảnh trong cùng thư mục).
    /// </summary>
    public static List<string> FindAllMedia(string folder, bool topOnly = false)
    {
        var results = new List<string>();
        try
        {
            if (topOnly)
            {
                foreach (var f in Directory.EnumerateFiles(folder))
                    if (IsMediaFile(f))
                        results.Add(f);
                return results;
            }
            var stack = new Stack<string>();
            stack.Push(folder);
            while (stack.Count > 0)
            {
                var cur = stack.Pop();
                foreach (var entry in Directory.EnumerateFileSystemEntries(cur))
                {
                    if (Directory.Exists(entry)) stack.Push(entry);
                    else if (IsMediaFile(entry)) results.Add(entry);
                }
            }
        }
        catch {  }
        return results;
    }

    public static bool IsMediaFile(string path)
    {
        try
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            return ImageExts.Contains(ext) || VideoMediaService.VideoExtensions.Contains(ext);
        }
        catch { return false; }
    }

    public async Task<(Dictionary<string, EntityGroup> Characters,
                        Dictionary<string, EntityGroup> Weapons,
                        Dictionary<string, EntityGroup> Effects,
                        List<ModItem> Unsorted)> ScanAsync(string dataPath, string? modsPath = null,
                                                            ScanIconOverrides? iconOverrides = null)
    {
        var characters = new Dictionary<string, EntityGroup>();
        var weapons = new Dictionary<string, EntityGroup>();
        var effects = new Dictionary<string, EntityGroup>();
        var unsorted = new List<ModItem>();
        var usedThumbs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(dataPath))
        {
            Directory.CreateDirectory(dataPath);
            foreach (var sub in new[] { "Characters", "Weapons", "Effects" })
                Directory.CreateDirectory(Path.Combine(dataPath, sub));
            return (characters, weapons, effects, unsorted);
        }
        var categories = new (string Key, string Folder, Dictionary<string, EntityGroup> Target)[]
        {
            ("characters", "Characters", characters),
            ("weapons", "Weapons", weapons),
            ("effects", "Effects", effects),
        };
        foreach (var cat in categories)
        {
            var catPath = Path.Combine(dataPath, cat.Folder);
            if (!Directory.Exists(catPath)) { Directory.CreateDirectory(catPath); continue; }
            foreach (var charDir in Directory.EnumerateDirectories(catPath))
            {
                var charName = Path.GetFileName(charDir);
                var charIcon = ResolveIcon(iconOverrides?.EntityIcons, $"{cat.Key}|{charName}",
                    FindImage(charDir, topOnly: true));
                var charThumb = await _thumbs.MakeThumbAsync(charIcon, dataPath);
                if (!string.IsNullOrEmpty(charThumb)) usedThumbs.Add(charThumb);
                var mods = new List<ModItem>();
                foreach (var modFolder in Directory.EnumerateDirectories(charDir))
                {
                    var modName = Path.GetFileName(modFolder);
                    var modId = $"{cat.Key}_{charName}_{modName}";
                    var icon = ResolveIcon(iconOverrides?.ModIcons, modId,
                        FindImage(modFolder, topOnly: false));
                    var thumb = await _thumbs.MakeThumbAsync(icon, dataPath);
                    if (!string.IsNullOrEmpty(thumb)) usedThumbs.Add(thumb);
                    mods.Add(new ModItem
                    {
                        Id = modId,
                        Name = modName,
                        Folder = modFolder,
                        Icon = icon,
                        Thumb = thumb,
                        Enabled = !string.IsNullOrEmpty(modsPath) && JunctionService.IsModEnabled(modsPath!, modId, modFolder)
                    });
                }
                cat.Target[charName] = new EntityGroup { Icon = charIcon, Thumb = charThumb, Mods = mods };
            }
        }
        var excluded = new HashSet<string>(new[] { "Characters", "Weapons", "Effects", "datalauncher" },
            StringComparer.OrdinalIgnoreCase);
        foreach (var rootDir in Directory.EnumerateDirectories(dataPath))
        {
            var name = Path.GetFileName(rootDir);
            if (excluded.Contains(name)) continue;
            var id = $"unsorted_{name}";
            var icon = ResolveIcon(iconOverrides?.ModIcons, id, FindImage(rootDir, topOnly: false));
            var thumb = await _thumbs.MakeThumbAsync(icon, dataPath);
            if (!string.IsNullOrEmpty(thumb)) usedThumbs.Add(thumb);
            var enabled = !string.IsNullOrEmpty(modsPath) && JunctionService.IsModEnabled(modsPath!, id, rootDir);
            unsorted.Add(new ModItem { Id = id, Name = name, Folder = rootDir, Icon = icon, Thumb = thumb, Enabled = enabled });
        }
        await Task.Run(() => ThumbnailService.PruneCache(dataPath, usedThumbs));
        return (characters, weapons, effects, unsorted);
    }
}
