using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
namespace HoYoLauncherModsWinUI.Services;
public class GamePathScanService
{
    public record ScanResult(string? GameExe, string? LoaderExe, string? ModsPath, string? DataPath)
    {
        public bool Truncated { get; init; }
    }
    private static readonly HashSet<string> SkipDirNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "$Recycle.Bin", "System Volume Information", "Windows", "ProgramData",
        "Config.Msi", "PerfLogs", "Recovery", "MSOCache", "MSOCacheOld",
        "$WinREAgent", "Documents and Settings", "OneDriveTemp",
        "bin", "obj", ".git", ".vs", "node_modules", "WindowsApps", "Package Cache"
    };
    private const int MaxScanDepth = 8;
    private const int MaxScanNodes = 250_000;
    public static List<string> GetAvailableDriveRoots()
    {
        var list = new List<string>();
        try
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (!d.IsReady) continue;
                    if (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable) continue;
                    list.Add(d.RootDirectory.FullName);
                }
                catch { }
            }
        }
        catch { }
        return list;
    }
    public Task<ScanResult> ScanAsync(string rootPath, IProgress<string>? progress, CancellationToken ct)
    {
        return Task.Run(() =>
        {
            string? gameExe = null, loaderExe = null, modsPath = null, dataPath = null;
            var queue = new Queue<(string Path, int Depth)>();
            queue.Enqueue((rootPath, 0));
            var visited = 0;
            var truncated = false;
            while (queue.Count > 0)
            {
                if (++visited > MaxScanNodes) { truncated = true; break; }
                ct.ThrowIfCancellationRequested();
                var (cur, depth) = queue.Dequeue();
                progress?.Report(cur);
                try
                {
                    if (gameExe == null)
                    {
                        foreach (var f in Directory.EnumerateFiles(cur, "GenshinImpact.exe"))
                        {
                            gameExe = f;
                            break;
                        }
                    }
                    if (loaderExe == null)
                    {
                        foreach (var f in Directory.EnumerateFiles(cur, "3DMigoto Loader.exe"))
                        {
                            loaderExe = f;
                            break;
                        }
                        if (loaderExe == null && cur.Contains("3dmigoto", StringComparison.OrdinalIgnoreCase))
                        {
                            foreach (var f in Directory.EnumerateFiles(cur, "Loader.exe"))
                            {
                                loaderExe = f;
                                break;
                            }
                        }
                    }
                }
                catch {   }
                if (gameExe != null && loaderExe != null && modsPath != null && dataPath != null) break;
                if (depth >= MaxScanDepth)
                {
                    truncated = true;
                    continue;
                }
                IEnumerable<string> subDirs;
                try { subDirs = Directory.EnumerateDirectories(cur); }
                catch { continue; }
                foreach (var d in subDirs)
                {
                    ct.ThrowIfCancellationRequested();
                    var dirName = Path.GetFileName(d);
                    if (SkipDirNames.Contains(dirName)) continue;
                    DirectoryInfo di;
                    try { di = new DirectoryInfo(d); }
                    catch { continue; }
                    if ((di.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    if ((di.Attributes & FileAttributes.System) != 0) continue;
                    if (modsPath == null && string.Equals(dirName, "Mods", StringComparison.OrdinalIgnoreCase) &&
                        cur.Contains("3dmigoto", StringComparison.OrdinalIgnoreCase))
                    {
                        modsPath = d;
                    }
                    else if (dataPath == null && string.Equals(dirName, "Data Mods", StringComparison.OrdinalIgnoreCase))
                    {
                        dataPath = d;
                    }
                    queue.Enqueue((d, depth + 1));
                }
            }
            return new ScanResult(gameExe, loaderExe, modsPath, dataPath) { Truncated = truncated };
        }, ct);
    }
}