using System;
using System.Collections.Generic;
using System.IO;
namespace HoYoLauncherModsWinUI.Services;
public class SetupScanService
{
    public enum FamilyScanStatus
    {
        Found,
        ProjectAtDriveRoot,
        NoFamilyMarkers,
    }
    private const int MaxAncestorLevels = 15;
    private const int MaxSearchDepth = 4;
    private const int MaxSearchNodes = 4000;
    private const int MaxGameSearchDepth = 6;
    private const int MaxGameSearchNodes = 40000;
    private static readonly HashSet<string> SkipDirNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "$Recycle.Bin", "System Volume Information", "Windows", "ProgramData",
        "Config.Msi", "PerfLogs", "Recovery", "MSOCache",
        "Program Files", "Program Files (x86)", "AppData",
        "bin", "obj", ".git", ".vs", "node_modules"
    };
    private static readonly HashSet<string> GameSkipDirNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "$Recycle.Bin", "System Volume Information", "Windows", "ProgramData",
        "Config.Msi", "PerfLogs", "Recovery", "MSOCache", "MSOCacheOld",
        "$WinREAgent", "Documents and Settings", "OneDriveTemp",
        "bin", "obj", ".git", ".vs", "node_modules", "WindowsApps", "Package Cache"
    };
    public record FamilyScanResult(string? FamilyFolder, string? DataModsPath, string? ThreeDMigotoFolder,
        FamilyScanStatus Status = FamilyScanStatus.NoFamilyMarkers);
    public string? FindFamilyFolder() => FindFamilyFolder(AppContext.BaseDirectory);
    public string? FindFamilyFolder(string startDirectory) => DiscoverFamilyFolder(startDirectory).Folder;
    public (string? Folder, FamilyScanStatus Status) DiscoverFamilyFolder() =>
        DiscoverFamilyFolder(AppContext.BaseDirectory);
    public (string? Folder, FamilyScanStatus Status) DiscoverFamilyFolder(string startDirectory)
    {
        var dir = startDirectory;
        for (var level = 0; level <= MaxAncestorLevels; level++)
        {
            if (HasFamilyMarker(dir))
            {
                if (IsDriveRoot(dir)) return (null, FamilyScanStatus.ProjectAtDriveRoot);
                return (dir, FamilyScanStatus.Found);
            }
            string? parent;
            try { parent = Directory.GetParent(dir)?.FullName; }
            catch { return (null, FamilyScanStatus.NoFamilyMarkers); }
            if (parent == null) break;
            if (HasFamilyMarker(parent))
            {
                if (IsDriveRoot(parent)) return (null, FamilyScanStatus.ProjectAtDriveRoot);
                return (parent, FamilyScanStatus.Found);
            }
            dir = parent;
        }
        return (null, FamilyScanStatus.NoFamilyMarkers);
    }
    public static bool IsDriveRoot(string path)
    {
        try
        {
            var trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var root = Path.GetPathRoot(path);
            if (string.IsNullOrEmpty(root)) return false;
            var rootTrimmed = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return string.Equals(trimmed, rootTrimmed, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }
    public FamilyScanResult FindFamilyScan() => FindFamilyScan(AppContext.BaseDirectory);
    public FamilyScanResult FindFamilyScan(string startDirectory)
    {
        var (family, status) = DiscoverFamilyFolder(startDirectory);
        if (family == null)
            return new FamilyScanResult(null, null, null, status);
        if (!Directory.Exists(family))
            return new FamilyScanResult(null, null, null, FamilyScanStatus.NoFamilyMarkers);
        var dataMods = FindNearestSubfolder(family,
            static path => string.Equals(Path.GetFileName(path), "Data Mods", StringComparison.OrdinalIgnoreCase));
        var migoto = FindNearestSubfolder(family, Is3DMigotoFolder);
        return new FamilyScanResult(family, dataMods, migoto, FamilyScanStatus.Found);
    }
    public static IReadOnlyList<string> GetGameScanRoots(string? familyFolder)
    {
        var roots = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string? dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return;
            try
            {
                if (!Directory.Exists(dir)) return;
                var full = Path.GetFullPath(dir);
                if (seen.Add(full)) roots.Add(full);
            }
            catch {   }
        }
        foreach (var wf in new[]
        {
            Environment.SpecialFolder.ProgramFiles,
            Environment.SpecialFolder.ProgramFilesX86,
            Environment.SpecialFolder.CommonApplicationData,
            Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolder.ApplicationData,
        })
        {
            try { Add(Environment.GetFolderPath(wf)); } catch { }
        }
        try
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (!d.IsReady) continue;
                    if (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable) continue;
                    Add(d.RootDirectory.FullName);
                }
                catch { }
            }
        }
        catch { }
        if (!string.IsNullOrEmpty(familyFolder))
        {
            try { Add(Directory.GetParent(familyFolder)?.FullName); } catch { }
        }
        try { Add(Path.GetPathRoot(AppContext.BaseDirectory)); } catch { }
        return roots;
    }
    public string? FindNearestGameExe(IEnumerable<string> scopeRoots)
    {
        string? best = null;
        var bestDepth = int.MaxValue;
        var visited = 0;
        var queue = new Queue<(string Path, int Depth)>();
        foreach (var root in scopeRoots)
        {
            if (string.IsNullOrWhiteSpace(root)) continue;
            try { if (Directory.Exists(root)) queue.Enqueue((root, 0)); } catch { }
        }
        while (queue.Count > 0 && visited < MaxGameSearchNodes)
        {
            var (cur, depth) = queue.Dequeue();
            visited++;
            if (best != null && depth > bestDepth) continue;
            try
            {
                foreach (var f in Directory.EnumerateFiles(cur, "GenshinImpact.exe"))
                {
                    if (best == null || depth < bestDepth || (depth == bestDepth && cur.Length < best.Length))
                    {
                        best = f;
                        bestDepth = depth;
                    }
                    break;
                }
            }
            catch {   }
            if (depth >= MaxGameSearchDepth) continue;
            foreach (var sub in EnumerateSafeDirs(cur, GameSkipDirNames))
                queue.Enqueue((sub, depth + 1));
        }
        return best;
    }
    private static bool Is3DMigotoFolder(string path)
    {
        if (!Path.GetFileName(path).StartsWith("3dmigoto", StringComparison.OrdinalIgnoreCase)) return false;
        return DeriveLoaderExe(path) != null || ContainsFile(path, "d3d11.dll");
    }
    private static bool ContainsFile(string dir, string fileName)
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(dir, fileName))
                return true;
        }
        catch { }
        return false;
    }
    public static string? DeriveLoaderExe(string migotoFolder)
    {
        try
        {
            string? fallback = null;
            foreach (var f in Directory.EnumerateFiles(migotoFolder, "*.exe"))
            {
                var name = Path.GetFileName(f);
                if (string.Equals(name, "3DMigoto Loader.exe", StringComparison.OrdinalIgnoreCase)) return f;
                if (string.Equals(name, "Loader.exe", StringComparison.OrdinalIgnoreCase)) fallback ??= f;
                else if (fallback == null && name.Contains("loader", StringComparison.OrdinalIgnoreCase)) fallback = f;
            }
            return fallback;
        }
        catch { return null; }
    }
    public static (string MigotoFolder, string? LoaderExe, string ModsPath) ResolveMigotoFolder(string pickedFolder)
    {
        var picked = pickedFolder.TrimEnd('\\', '/');
        var name = Path.GetFileName(picked);
        if (string.Equals(name, "Mods", StringComparison.OrdinalIgnoreCase))
        {
            var parent = Path.GetDirectoryName(picked);
            return (string.IsNullOrEmpty(parent) ? picked : parent,
                    string.IsNullOrEmpty(parent) ? null : DeriveLoaderExe(parent),
                    picked);
        }
        return (picked, DeriveLoaderExe(picked), Path.Combine(picked, "Mods"));
    }
    private static string? FindNearestSubfolder(string root, Func<string, bool> match)
        => FindNearestSubfolder(root, match, SkipDirNames);
    private static string? FindNearestSubfolder(string root, Func<string, bool> match,
        HashSet<string> skipDirNames)
    {
        string? best = null;
        var bestDepth = int.MaxValue;
        var visited = 0;
        var queue = new Queue<(string Path, int Depth)>();
        queue.Enqueue((root, 0));
        while (queue.Count > 0 && visited < MaxSearchNodes)
        {
            var (cur, depth) = queue.Dequeue();
            visited++;
            if (match(cur) && depth <= bestDepth)
            {
                if (depth < bestDepth || best == null ||
                    cur.Length < best.Length ||
                    (cur.Length == best.Length && string.CompareOrdinal(cur, best) < 0))
                {
                    best = cur;
                    bestDepth = depth;
                }
            }
            if (depth >= MaxSearchDepth) continue;
            foreach (var sub in EnumerateSafeDirs(cur, skipDirNames))
                queue.Enqueue((sub, depth + 1));
        }
        return best;
    }
    private static IEnumerable<string> EnumerateSafeDirs(string dir, HashSet<string> skipDirNames)
    {
        IEnumerable<string> subs;
        try { subs = Directory.EnumerateDirectories(dir); }
        catch { yield break; }
        foreach (var s in subs)
        {
            var name = Path.GetFileName(s);
            if (name.StartsWith(".")) continue;
            if (skipDirNames.Contains(name)) continue;
            DirectoryInfo di;
            try { di = new DirectoryInfo(s); }
            catch { continue; }
            var attr = di.Attributes;
            if ((attr & FileAttributes.Hidden) != 0) continue;
            if ((attr & FileAttributes.System) != 0) continue;
            if ((attr & FileAttributes.ReparsePoint) != 0) continue;
            yield return s;
        }
    }
    private static bool HasFamilyMarker(string dir)
    {
        try
        {
            foreach (var e in Directory.EnumerateFileSystemEntries(dir))
            {
                var name = Path.GetFileName(e);
                if (name.StartsWith("3dmigoto", StringComparison.OrdinalIgnoreCase) && Directory.Exists(e)) return true;
                if (string.Equals(name, "Data Mods", StringComparison.OrdinalIgnoreCase) && Directory.Exists(e)) return true;
                if ((string.Equals(name, "System.bat", StringComparison.OrdinalIgnoreCase)
                  || string.Equals(name, "HoYoLauncher.bat", StringComparison.OrdinalIgnoreCase))
                  && File.Exists(e)) return true;
            }
        }
        catch { }
        return false;
    }
}
