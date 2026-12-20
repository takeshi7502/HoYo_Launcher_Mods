using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using HoYoLauncherModsWinUI.Models;

namespace HoYoLauncherModsWinUI.Services;

/// <summary>
/// Quản lý thư viện nhân vật Live2D của tab «AI Live 2D Bot».
/// File zip được giải nén vào thư mục cố định của launcher; danh mục được lưu
/// trong catalog.json để không làm phình datalauncher.json.
/// </summary>
public sealed class Live2DBotService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly AppStateService _state;
    private readonly ArchiveExtractService _archive;

    public string LibraryRoot { get; }

    public Live2DBotService(AppStateService state, ArchiveExtractService archive)
    {
        _state = state;
        _archive = archive;
        LibraryRoot = Path.Combine(AppContext.BaseDirectory, "Live2DBots");
        Directory.CreateDirectory(LibraryRoot);
    }

    private string CatalogPath => Path.Combine(LibraryRoot, "catalog.json");

    public List<Live2DBotModel> GetModels()
    {
        try
        {
            if (!File.Exists(CatalogPath)) return new List<Live2DBotModel>();
            var list = JsonSerializer.Deserialize<List<Live2DBotModel>>(
                File.ReadAllText(CatalogPath), JsonOptions) ?? new List<Live2DBotModel>();
            return list.Where(m => m.IsValid).ToList();
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("Live2DBotService/GetModels", ex);
            return new List<Live2DBotModel>();
        }
    }

    public Live2DBotModel? FindById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        return GetModels().FirstOrDefault(m =>
            string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    public Live2DBotModel? GetActiveModel()
    {
        var active = FindById(_state.Database.Settings.Live2DBot.ActiveModelId);
        if (active is not null) return active;
        return GetModels().FirstOrDefault();
    }

    public void SetActiveModel(Live2DBotModel model)
    {
        _state.Database.Settings.Live2DBot.ActiveModelId = model.Id;
        _state.SaveDatabase();
    }

    /// <summary>
    /// Nhập một file zip chứa model Cubism (.model3.json + .moc3 + texture).
    /// Trả về model đã được chép vào thư viện của launcher.
    /// </summary>
    public Live2DBotModel ImportZip(string zipPath, Action<string>? progress = null)
    {
        if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
            throw new FileNotFoundException("Không tìm thấy file zip.", zipPath);

        if (!ArchiveExtractService.IsArchive(zipPath))
            throw new InvalidOperationException("Vui lòng chọn file .zip/.7z/.rar chứa model Live2D.");

        progress?.Invoke("Đang giải nén...");
        var extracted = _archive.Extract(zipPath);
        try
        {
            var modelJson = FindModelJson(extracted.ContentRoot)
                ?? throw new InvalidOperationException(
                    "Trong file nén không có file *.model3.json. Đây không phải model Live2D Cubism 3.");

            ValidateModel(modelJson);

            progress?.Invoke("Đang chép vào thư viện...");
            var name = ArchiveExtractService.ArchiveBaseName(zipPath);
            var destination = UniqueDirectory(Path.Combine(LibraryRoot, name));
            CopyDirectory(extracted.ContentRoot, destination);

            var relative = Path.GetRelativePath(extracted.ContentRoot, modelJson);
            var copiedModelJson = Path.Combine(destination, relative);
            var icon = FindIcon(destination, copiedModelJson);

            var model = new Live2DBotModel
            {
                Name = name,
                FolderPath = destination,
                ModelJsonPath = copiedModelJson,
                IconPath = icon ?? ""
            };

            var models = GetModels();
            models.Add(model);
            SaveCatalog(models);

            if (string.IsNullOrWhiteSpace(_state.Database.Settings.Live2DBot.ActiveModelId))
                SetActiveModel(model);

            progress?.Invoke("Hoàn tất.");
            return model;
        }
        finally
        {
            ArchiveExtractService.DeleteContainer(extracted.TempContainer);
        }
    }

    public void RefreshCatalog()
    {
        var models = GetModels().Where(m => m.IsValid).ToList();
        SaveCatalog(models);
    }

    private static string? FindModelJson(string root)
    {
        return Directory.EnumerateFiles(root, "*.model3.json", SearchOption.AllDirectories)
            .OrderBy(p => p.Count(c => c == Path.DirectorySeparatorChar))
            .ThenBy(p => p, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
    }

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
            var mocPath = Path.Combine(folder, moc.GetString()!);
            if (!File.Exists(mocPath))
                throw new InvalidOperationException($"Không tìm thấy file moc3: {mocPath}");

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
        var candidates = Directory.EnumerateFiles(folder, "*.png", SearchOption.AllDirectories)
            .Where(p => !p.Contains("texture", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(p =>
                string.Equals(Path.GetFileNameWithoutExtension(p), modelName,
                    StringComparison.OrdinalIgnoreCase))
            .ThenBy(p => p.Count(c => c == Path.DirectorySeparatorChar))
            .ToList();
        return candidates.FirstOrDefault();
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
        {
            var target = Path.Combine(destination, Path.GetFileName(dir));
            CopyDirectory(dir, target);
        }
        foreach (var file in Directory.EnumerateFiles(source))
        {
            var target = Path.Combine(destination, Path.GetFileName(file));
            File.Copy(file, target, overwrite: true);
        }
    }

    private void SaveCatalog(List<Live2DBotModel> models)
    {
        try
        {
            File.WriteAllText(CatalogPath, JsonSerializer.Serialize(models, JsonOptions));
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("Live2DBotService/SaveCatalog", ex);
        }
    }
}
