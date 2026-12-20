using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
namespace HoYoLauncherModsWinUI.Services;
public class ModShareService
{
    private static string ShareRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HoYoLauncherModsWinUI", "ShareTemp");
    public ModShareService()
    {
        try
        {
            if (Directory.Exists(ShareRoot))
                foreach (var dir in Directory.EnumerateDirectories(ShareRoot))
                    TryDeleteDir(dir);
        }
        catch {   }
    }
    public record SharePackage(string ZipPath, string PackageDir, string FileName);
    public Task<SharePackage> PackageModAsync(string modName, string modFolder, CancellationToken ct = default)
        => Task.Run(async () =>
        {
            if (string.IsNullOrWhiteSpace(modFolder) || !Directory.Exists(modFolder))
                throw new InvalidOperationException($"Thư mục mod không tồn tại trên đĩa: {modFolder}");
            Directory.CreateDirectory(ShareRoot);
            var packageDir = Path.Combine(ShareRoot, Guid.NewGuid().ToString("N"));
            var zipName = BuildZipFileName(modName);
            var zipPath = Path.Combine(packageDir, zipName);
            try
            {
                var staging = Path.Combine(packageDir, "staging", SafeFolderName(modName));
                Directory.CreateDirectory(staging);
                CopyDirectory(modFolder, staging, ct);
                if (!Directory.EnumerateFileSystemEntries(staging).Any())
                    throw new InvalidOperationException($"Mod \"{modName}\" không có file nào để đóng gói (thư mục rỗng).");
                ct.ThrowIfCancellationRequested();
                ZipFile.CreateFromDirectory(staging, zipPath, CompressionLevel.Optimal, includeBaseDirectory: false);
            }
            catch
            {
                TryDeleteDir(packageDir);
                throw;
            }
            try { Directory.Delete(Path.Combine(packageDir, "staging"), recursive: true); } catch { }
            await Task.Yield();
            return new SharePackage(zipPath, packageDir, zipName);
        }, ct);
    public string RenameZip(string packageDir, string oldPath, string newName)
    {
        var zipName = BuildZipFileName(newName);
        var newPath = Path.Combine(Path.GetDirectoryName(oldPath) ?? packageDir, zipName);
        if (string.Equals(newPath, oldPath, StringComparison.OrdinalIgnoreCase)) return oldPath;
        if (File.Exists(newPath)) File.Delete(newPath);
        File.Move(oldPath, newPath);
        return newPath;
    }
    private static string BuildZipFileName(string modName)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var name = new string((modName ?? "mod").Select(c => invalid.Contains(c) ? '_' : c).ToArray())
            .TrimEnd(' ', '.');
        if (string.IsNullOrWhiteSpace(name)) name = "mod";
        if (name.Length > 100) name = name[..100].TrimEnd(' ', '.');
        return name + ".zip";
    }
    private static string SafeFolderName(string modName)
    {
        var invalid = Path.GetInvalidPathChars().Union(Path.GetInvalidFileNameChars()).ToArray();
        var name = new string((modName ?? "mod").Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(name) ? "mod" : name;
    }
    private static void CopyDirectory(string sourceDir, string targetDir, CancellationToken ct)
    {
        Directory.CreateDirectory(targetDir);
        foreach (var file in Directory.EnumerateFiles(sourceDir))
        {
            ct.ThrowIfCancellationRequested();
            File.Copy(file, Path.Combine(targetDir, Path.GetFileName(file)), overwrite: true);
        }
        foreach (var dir in Directory.EnumerateDirectories(sourceDir))
            CopyDirectory(dir, Path.Combine(targetDir, Path.GetFileName(dir)), ct);
    }
    private static void TryDeleteDir(string? path)
    {
        if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) return;
        try { Directory.Delete(path, recursive: true); }
        catch {   }
    }
}
