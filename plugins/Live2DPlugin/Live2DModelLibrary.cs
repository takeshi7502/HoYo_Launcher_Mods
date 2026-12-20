using System.IO.Compression;
using System.Text.Json;
using SharpCompress.Archives;

namespace Live2DPlugin;

/// <summary>Quản lý thư viện model trong chính thư mục plugin.</summary>
public sealed class Live2DModelLibrary
{
    private readonly string _root;
    private readonly Action<string> _log;

    public Live2DModelLibrary(string root, Action<string> log)
    {
        _root = root;
        _log = log;
        Directory.CreateDirectory(_root);
    }

    public string LibraryRoot => _root;
    public string CatalogPath => Path.Combine(_root, "catalog.json");

    public List<Live2DBotModel> GetModels() => Live2DBotModel.ReadCatalog(CatalogPath);

    public Live2DBotModel? FindById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        return GetModels().FirstOrDefault(m =>
            string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    public Live2DBotModel? GetActive(Live2DBotSettings settings) =>
        FindById(settings.ActiveModelId) ?? GetModels().FirstOrDefault();

    public void SaveCatalog(List<Live2DBotModel> models)
    {
        try { Live2DBotModel.WriteCatalog(CatalogPath, models); }
        catch (Exception ex) { _log($"Live2D/Catalog: {ex}"); }
    }

    public Live2DBotModel ImportArchive(string archivePath, Action<string>? progress = null)
    {
        if (string.IsNullOrWhiteSpace(archivePath) || !File.Exists(archivePath))
            throw new FileNotFoundException("Không tìm thấy file model.", archivePath);

        var ext = Path.GetExtension(archivePath);
        var supported = new[] { ".zip", ".7z", ".rar", ".tar", ".gz" };
        if (!supported.Contains(ext, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException("Chọn file .zip / .7z / .rar chứa model Live2D Cubism 3.");

        progress?.Invoke("Đang giải nén...");
        var container = Path.Combine(Path.GetTempPath(), "Live2DPlugin_" + Guid.NewGuid().ToString("N"));
        try
        {
            var contentRoot = ExtractArchive(archivePath, container);
            var modelJson = FindModelJson(contentRoot)
                ?? throw new InvalidOperationException(
                    "Trong file nén không có *.model3.json. Đây không phải model Live2D Cubism 3.");
            ValidateModel(modelJson);

            progress?.Invoke("Đang chép vào thư viện plugin...");
            var name = Path.GetFileNameWithoutExtension(archivePath);
            var destination = UniqueDirectory(Path.Combine(_root, name));
            CopyDirectory(contentRoot, destination);

            var relative = Path.GetRelativePath(contentRoot, modelJson);
            var copiedModelJson = Path.Combine(destination, relative);
            var model = new Live2DBotModel
            {
                Name = name,
                FolderPath = destination,
                ModelJsonPath = copiedModelJson,
                IconPath = FindIcon(destination, copiedModelJson) ?? ""
            };

            var models = GetModels();
            models.Add(model);
            SaveCatalog(models);
            progress?.Invoke("Hoàn tất.");
            return model;
        }
        finally
        {
            try { if (Directory.Exists(container)) Directory.Delete(container, recursive: true); }
            catch { }
        }
    }

    private static string ExtractArchive(string archivePath, string container)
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
            using var archive = ArchiveFactory.Open(archivePath);
            foreach (var entry in archive.Entries)
            {
                if (entry.IsDirectory) continue;
                var dest = SafeEntryPath(container, entry.Key ?? "");
                if (dest is null) continue;
                dest = MakeUnique(dest, used);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                using var output = File.Create(dest);
                entry.WriteTo(output);
                count++;
            }
        }

        if (count == 0) throw new InvalidOperationException("File nén không có dữ liệu để giải nén.");

        var dirs = Directory.GetDirectories(container);
        if (dirs.Length == 1 && Directory.GetFiles(container).Length == 0) return dirs[0];
        return container;
    }

    /// <summary>Chặn zip-slip: không cho entry thoát khỏi thư mục đích.</summary>
    private static string? SafeEntryPath(string root, string entryName)
    {
        if (string.IsNullOrWhiteSpace(entryName)) return null;
        var normalized = entryName.Replace('\\', '/');
        var parts = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return null;
        var safe = parts.Where(p => p != "." && p != ".." &&
                                    p.IndexOfAny(new[] { ':', '\0' }) < 0).ToArray();
        if (safe.Length == 0) return null;
        var path = Path.Combine(new[] { root }.Concat(safe).ToArray());
        var full = Path.GetFullPath(path);
        return full.StartsWith(Path.GetFullPath(root) + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase) ? full : null;
    }

    private static string MakeUnique(string path, HashSet<string> used)
    {
        if (used.Add(path)) return path;
        for (var i = 2; ; i++)
        {
            var candidate = $"{path} ({i})";
            if (used.Add(candidate)) return candidate;
        }
    }

    private static string? FindModelJson(string root) =>
        Directory.EnumerateFiles(root, "*.model3.json", SearchOption.AllDirectories)
            .OrderBy(p => p.Count(c => c == Path.DirectorySeparatorChar))
            .ThenBy(p => p, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();

    private static void ValidateModel(string modelJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(modelJson));
            if (!doc.RootElement.TryGetProperty("FileReferences", out var refs))
                throw new InvalidOperationException("File .model3.json thiếu phần FileReferences.");
            if (!refs.TryGetProperty("Moc", out var moc) || moc.ValueKind != JsonValueKind.String)
                throw new InvalidOperationException("File .model3.json không trỏ tới file .moc3.");

            var folder = Path.GetDirectoryName(modelJson)!;
            if (!File.Exists(Path.Combine(folder, moc.GetString()!)))
                throw new InvalidOperationException("Không tìm thấy file moc3 mà model trỏ tới.");

            if (refs.TryGetProperty("Textures", out var textures) &&
                textures.ValueKind == JsonValueKind.Array)
            {
                var anyTexture = textures.EnumerateArray()
                    .Where(t => t.ValueKind == JsonValueKind.String)
                    .Select(t => Path.Combine(folder, t.GetString()!))
                    .Any(File.Exists);
                if (!anyTexture)
                    throw new InvalidOperationException("Không tìm thấy texture nào của model.");
            }
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException("File .model3.json không hợp lệ.", ex);
        }
    }

    private static string? FindIcon(string folder, string modelJson)
    {
        var modelName = Path.GetFileNameWithoutExtension(modelJson);
        return Directory.EnumerateFiles(folder, "*.png", SearchOption.AllDirectories)
            .Where(p => !p.Contains("texture", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(p => string.Equals(Path.GetFileNameWithoutExtension(p), modelName,
                StringComparison.OrdinalIgnoreCase))
            .ThenBy(p => p.Count(c => c == Path.DirectorySeparatorChar))
            .FirstOrDefault();
    }

    private static string UniqueDirectory(string desired)
    {
        if (!Directory.Exists(desired)) return desired;
        for (var i = 2; ; i++)
        {
            var candidate = $"{desired} ({i})";
            if (!Directory.Exists(candidate)) return candidate;
        }
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var dir in Directory.EnumerateDirectories(source))
            CopyDirectory(dir, Path.Combine(destination, Path.GetFileName(dir)));
        foreach (var file in Directory.EnumerateFiles(source))
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), overwrite: true);
    }
}
