using System.Text.Json;
using System.Text.Json.Serialization;

namespace Live2DPlugin;

/// <summary>Một nhân vật Cubism đã được nhập vào thư viện của plugin.</summary>
public sealed class Live2DBotModel
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    [JsonPropertyName("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("folderPath")]
    public string FolderPath { get; set; } = "";

    [JsonPropertyName("modelJsonPath")]
    public string ModelJsonPath { get; set; } = "";

    [JsonPropertyName("iconPath")]
    public string IconPath { get; set; } = "";

    [JsonPropertyName("addedUtc")]
    public long AddedUtc { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    [JsonIgnore]
    public bool IsValid =>
        !string.IsNullOrWhiteSpace(FolderPath) && Directory.Exists(FolderPath) &&
        !string.IsNullOrWhiteSpace(ModelJsonPath) && File.Exists(ModelJsonPath);

    public static List<Live2DBotModel> ReadCatalog(string path)
    {
        try
        {
            if (!File.Exists(path)) return new List<Live2DBotModel>();
            var list = JsonSerializer.Deserialize<List<Live2DBotModel>>(
                File.ReadAllText(path), JsonOptions) ?? new List<Live2DBotModel>();
            return list.Where(m => m.IsValid).ToList();
        }
        catch
        {
            return new List<Live2DBotModel>();
        }
    }

    public static void WriteCatalog(string path, List<Live2DBotModel> models)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(path, JsonSerializer.Serialize(models, JsonOptions));
    }
}

/// <summary>Cấu hình hiển thị của overlay. Lưu riêng trong thư mục plugin.</summary>
public sealed class Live2DBotSettings
{
    [JsonPropertyName("activeModelId")]
    public string ActiveModelId { get; set; } = "";

    [JsonPropertyName("scalePercent")]
    public double ScalePercent { get; set; } = 45;

    [JsonPropertyName("positionXPercent")]
    public double PositionXPercent { get; set; } = 72;

    [JsonPropertyName("positionYPercent")]
    public double PositionYPercent { get; set; } = 22;

    [JsonPropertyName("swayEnabled")]
    public bool SwayEnabled { get; set; } = true;

    [JsonPropertyName("mouseFollowEnabled")]
    public bool MouseFollowEnabled { get; set; } = true;

    [JsonPropertyName("keyReactionEnabled")]
    public bool KeyReactionEnabled { get; set; } = true;

    [JsonPropertyName("clickThrough")]
    public bool ClickThrough { get; set; } = true;

    [JsonPropertyName("performanceMode")]
    public bool PerformanceMode { get; set; }

    [JsonPropertyName("autoStartOnLaunch")]
    public bool AutoStartOnLaunch { get; set; }

    public Live2DBotSettings Clone() => new()
    {
        ActiveModelId = ActiveModelId,
        ScalePercent = ScalePercent,
        PositionXPercent = PositionXPercent,
        PositionYPercent = PositionYPercent,
        SwayEnabled = SwayEnabled,
        MouseFollowEnabled = MouseFollowEnabled,
        KeyReactionEnabled = KeyReactionEnabled,
        ClickThrough = ClickThrough,
        PerformanceMode = PerformanceMode,
        AutoStartOnLaunch = AutoStartOnLaunch
    };
}

/// <summary>Đọc/ghi settings.json của plugin, không đụng vào datalauncher.json.</summary>
public static class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static Live2DBotSettings Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return new Live2DBotSettings();
            return JsonSerializer.Deserialize<Live2DBotSettings>(File.ReadAllText(path), JsonOptions)
                   ?? new Live2DBotSettings();
        }
        catch
        {
            return new Live2DBotSettings();
        }
    }

    public static void Save(string path, Live2DBotSettings settings)
    {
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, JsonSerializer.Serialize(settings, JsonOptions));
        }
        catch
        {
            // Không để lỗi ghi file làm crash launcher.
        }
    }
}
