using System.IO.Compression;
using SharpCompress.Archives;

namespace GameBananaUpdaterPlugin;

public static class ModFolderUpdater
{
    public static string Backup(string targetFolder, string backupsRoot)
    {
        if (!Directory.Exists(targetFolder))
            throw new InvalidOperationException("Thư mục mod cần cập nhật không tồn tại.");

        var name = Path.GetFileName(targetFolder.TrimEnd(Path.DirectorySeparatorChar));
        var backupDir = Path.Combine(backupsRoot, name, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss"));
        Directory.CreateDirectory(backupDir);
        CopyTree(targetFolder, backupDir);
        return backupDir;
    }

    public static string ExtractArchive(string archivePath, string container)
    {
        Directory.CreateDirectory(container);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var count = 0;

        if (string.Equals(Path.GetExtension(archivePath), ".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var stream = File.OpenRead(archivePath);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
            foreach (var entry in archive.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name)) continue;
                var dest = SafeEntryPath(container, entry.FullName);
                if (dest is null) continue;
                dest = MakeUnique(dest, used);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                entry.ExtractToFile(dest, overwrite: true);
                count++;
            }
        }
        else
        {
            // GameBanana rất hay dùng .7z/.rar. Dùng chung SharpCompress như launcher.
            using var archive = ArchiveFactory.Open(archivePath);
            foreach (var entry in archive.Entries)
            {
                if (entry.IsDirectory) continue;
                var dest = SafeEntryPath(container, entry.Key);
                if (dest is null) continue;
                dest = MakeUnique(dest, used);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                using var output = File.Create(dest);
                entry.WriteTo(output);
                count++;
            }
        }

        if (count == 0) throw new InvalidOperationException("File tải về không có dữ liệu để giải nén.");
        return PrepareContentRoot(container);
    }

    public static void ReplaceContents(string targetFolder, string contentRoot)
    {
        if (!Directory.Exists(targetFolder))
            throw new InvalidOperationException("Thư mục mod cần cập nhật không tồn tại.");
        if (!Directory.Exists(contentRoot))
            throw new InvalidOperationException("Không tìm thấy nội dung giải nén để ghi vào mod.");

        foreach (var dir in Directory.GetDirectories(targetFolder)) Directory.Delete(dir, recursive: true);
        foreach (var file in Directory.GetFiles(targetFolder)) File.Delete(file);
        CopyTree(contentRoot, targetFolder);
    }

    private static string PrepareContentRoot(string container)
    {
        var dirs = Directory.GetDirectories(container);
        var files = Directory.GetFiles(container);
        if (dirs.Length == 1 && files.Length == 0) return dirs[0];

        // Nhiều zip GameBanana bọc trong Mods/DISABLED/3DMigoto → gộp một tầng
        // để thư mục mod nhận được đúng ini/ib/dds thay vì một thư mục con lạ.
        var merged = Path.Combine(container, "__content__");
        for (var i = 2; Directory.Exists(merged); i++)
            merged = Path.Combine(container, $"__content__ ({i})");
        Directory.CreateDirectory(merged);

        foreach (var dir in dirs)
        {
            foreach (var child in Directory.GetFileSystemEntries(dir))
            {
                var name = Path.GetFileName(child);
                var dest = Path.Combine(merged, name);
                if (Directory.Exists(dest)) dest += "_" + Guid.NewGuid().ToString("N")[..6];
                if (Directory.Exists(child)) Directory.Move(child, dest);
                else File.Move(child, dest);
            }
        }
        foreach (var file in files)
            File.Move(file, Path.Combine(merged, Path.GetFileName(file)));
        return merged;
    }

    private static string? SafeEntryPath(string root, string? entryName)
    {
        if (string.IsNullOrWhiteSpace(entryName)) return null;
        var normalized = entryName.Replace('/', Path.DirectorySeparatorChar)
                                  .Replace('\\', Path.DirectorySeparatorChar);
        var full = Path.GetFullPath(Path.Combine(root, normalized));
        var prefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? full : null;
    }

    private static string MakeUnique(string path, HashSet<string> used)
    {
        if (used.Add(path)) return path;
        var dir = Path.GetDirectoryName(path)!;
        var stem = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        for (var i = 2; ; i++)
        {
            var candidate = Path.Combine(dir, $"{stem} ({i}){ext}");
            if (used.Add(candidate)) return candidate;
        }
    }

    private static void CopyTree(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var dir in Directory.GetDirectories(source))
            CopyTree(dir, Path.Combine(destination, Path.GetFileName(dir)));
        foreach (var file in Directory.GetFiles(source))
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), overwrite: true);
    }
}
