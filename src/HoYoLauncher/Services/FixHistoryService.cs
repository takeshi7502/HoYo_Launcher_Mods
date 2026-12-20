using System;
using HoYoLauncherModsWinUI.Services;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HoYoLauncherModsWinUI.Models;
namespace HoYoLauncherModsWinUI.Services;
public class FixHistoryService
{
    private const int MaxHistoryEntries = 15;
    public static string GetBackupsRoot()
    {
        var root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "HoYoLauncherModsWinUI", "FixBackups");
        Directory.CreateDirectory(root);
        return root;
    }
    public static List<string> ResolveScopeJunctionDirs(string modsPath, FixScopeOption? scope)
    {
        if (string.IsNullOrWhiteSpace(modsPath) || !Directory.Exists(modsPath))
            return new List<string>();
        List<string> dirs;
        try { dirs = Directory.EnumerateDirectories(modsPath).ToList(); }
        catch { return new List<string>(); }
        if (scope == null || scope.IsAll) return DedupeByRealPath(dirs);
        var prefix = scope.JunctionPrefix;
        return DedupeByRealPath(dirs.Where(d => Path.GetFileName(d).StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList());
    }
    private static List<string> DedupeByRealPath(List<string> dirs)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (var dir in dirs)
        {
            var real = ResolveRealFolder(dir);
            if (!seen.Add(real)) continue;
            result.Add(dir);
        }
        return result;
    }
    private static string ResolveRealFolder(string dir)
    {
        try
        {
            var attrs = File.GetAttributes(dir);
            if (attrs.HasFlag(FileAttributes.ReparsePoint))
            {
                var target = Directory.ResolveLinkTarget(dir, returnFinalTarget: true)?.FullName;
                if (!string.IsNullOrEmpty(target)) return target;
            }
        }
        catch {   }
        return dir;
    }
    private static void CopyIniFilesForBackup(string srcDir, string dstDir)
    {
        Directory.CreateDirectory(dstDir);
        foreach (var file in Directory.EnumerateFiles(srcDir, "*", SearchOption.AllDirectories))
        {
            if (!string.Equals(Path.GetExtension(file), ".ini", StringComparison.OrdinalIgnoreCase)) continue;
            var dst = Path.Combine(dstDir, Path.GetRelativePath(srcDir, file));
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            File.Copy(file, dst, overwrite: true);
        }
    }
    private List<FixHistoryTarget> SnapshotScope(string modsPath, FixScopeOption scope, string snapshotDir)
    {
        var targets = new List<FixHistoryTarget>();
        foreach (var jDir in ResolveScopeJunctionDirs(modsPath, scope))
        {
            var real = ResolveRealFolder(jDir);
            if (!Directory.Exists(real)) continue;
            var folderKey = Path.GetFileName(jDir);
            var backupFolder = Path.Combine(snapshotDir, folderKey);
            try
            {
                CopyIniFilesForBackup(real, backupFolder);
                targets.Add(new FixHistoryTarget { RealFolder = real, BackupFolder = backupFolder, ModLabel = folderKey });
            }
            catch
            {
            }
        }
        return targets;
    }
    public FixHistoryEntry BeginSnapshot(string modsPath, FixScopeOption scope)
    {
        var timestamp = DateTimeOffset.UtcNow;
        var snapshotDir = Path.Combine(GetBackupsRoot(), $"{timestamp.ToUnixTimeSeconds()}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(snapshotDir);
        return new FixHistoryEntry
        {
            TimestampUtc = timestamp.ToUnixTimeSeconds(),
            ScopeLabel = scope.DisplayName,
            Targets = SnapshotScope(modsPath, scope, snapshotDir)
        };
    }
    public FixHistoryEntry BeginSnapshotForMod(string realFolder, string modLabel)
    {
        var timestamp = DateTimeOffset.UtcNow;
        var snapshotDir = Path.Combine(GetBackupsRoot(), $"{timestamp.ToUnixTimeSeconds()}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(snapshotDir);
        var targets = new List<FixHistoryTarget>();
        if (Directory.Exists(realFolder))
        {
            var backupFolder = Path.Combine(snapshotDir, Path.GetFileName(realFolder.TrimEnd(
                Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)));
            try
            {
                CopyIniFilesForBackup(realFolder, backupFolder);
                targets.Add(new FixHistoryTarget { RealFolder = realFolder, BackupFolder = backupFolder, ModLabel = modLabel });
            }
            catch
            {
            }
        }
        return new FixHistoryEntry
        {
            TimestampUtc = timestamp.ToUnixTimeSeconds(),
            ScopeLabel = Loc.Tf("🧩 {0} (mod riêng lẻ)", modLabel),
            Targets = targets
        };
    }
    public record RestoreResult(bool Success, List<string> Errors, List<string> Warnings);
    public static void RecordPostFixHashes(FixHistoryEntry entry, List<string> fixedFiles)
    {
        foreach (var target in entry.Targets)
        {
            foreach (var file in fixedFiles)
            {
                string rel;
                try { rel = Path.GetRelativePath(target.RealFolder, file); }
                catch { continue; }
                if (rel.StartsWith("..", StringComparison.Ordinal)) continue;
                try
                {
                    using var stream = File.OpenRead(file);
                    target.PostFixHashes[rel] = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
                }
                catch { }
            }
        }
    }
    public RestoreResult Restore(FixHistoryEntry entry)
    {
        var errors = new List<string>();
        var warnings = new List<string>();
        if (entry.Targets.Count == 0)
            errors.Add("Lần sửa này không có bản sao lưu nào (có thể do lỗi khi sao lưu lúc sửa).");
        foreach (var target in entry.Targets)
        {
            try
            {
                if (!Directory.Exists(target.BackupFolder))
                {
                    errors.Add(Loc.Tf("Thiếu bản sao lưu cho \"{0}\" (có thể đã bị dọn).", target.ModLabel));
                    continue;
                }
                if (!Directory.Exists(target.RealFolder))
                {
                    errors.Add(Loc.Tf("Thư mục mod \"{0}\" không còn tồn tại — không thể khôi phục.", target.ModLabel));
                    continue;
                }
                foreach (var backupFile in Directory.EnumerateFiles(target.BackupFolder, "*", SearchOption.AllDirectories))
                {
                    var rel = Path.GetRelativePath(target.BackupFolder, backupFile);
                    var dst = Path.Combine(target.RealFolder, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                    if (target.PostFixHashes.TryGetValue(rel, out var expected) && File.Exists(dst))
                    {
                        var current = HashOfFile(dst);
                        if (!string.Equals(current, expected, StringComparison.OrdinalIgnoreCase))
                            warnings.Add(Loc.Tf("\"{0}\" đã bị sửa thêm sau lần sửa này — hoàn tác sẽ ghi đè thay đổi đó",
                                Path.GetFileName(dst)));
                    }
                    File.Copy(backupFile, dst, overwrite: true);
                }
            }
            catch (Exception ex)
            {
                errors.Add($"\"{target.ModLabel}\": {ex.Message}");
            }
        }
        return new RestoreResult(errors.Count == 0, errors, warnings);
    }
    private static string HashOfFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
    }
    public static List<string> CollectChangedFiles(FixHistoryEntry entry)
    {
        var result = new List<string>();
        foreach (var target in entry.Targets)
        {
            if (target.PostFixHashes.Count == 0) continue;
            foreach (var kv in target.PostFixHashes)
            {
                var dst = Path.Combine(target.RealFolder, kv.Key);
                if (!File.Exists(dst)) continue;
                try
                {
                    var current = HashOfFile(dst);
                    if (!string.Equals(current, kv.Value, StringComparison.OrdinalIgnoreCase))
                        result.Add(Path.GetFileName(dst));
                }
                catch { }
            }
        }
        return result;
    }
    public static void DeleteBackup(FixHistoryEntry entry)
    {
        foreach (var target in entry.Targets)
        {
            try { if (Directory.Exists(target.BackupFolder)) Directory.Delete(target.BackupFolder, recursive: true); }
            catch {   }
        }
    }
    public static void AddAndTrim(List<FixHistoryEntry> history, FixHistoryEntry entry)
    {
        history.Insert(0, entry);
        while (history.Count > MaxHistoryEntries)
        {
            var oldest = history[^1];
            DeleteBackup(oldest);
            history.RemoveAt(history.Count - 1);
        }
    }
}
