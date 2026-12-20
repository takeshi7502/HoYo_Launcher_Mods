using System.Text.Json;
using System.Text.Json.Serialization;

namespace GameBananaUpdaterPlugin;

public sealed class UpdaterSettings
{
    [JsonPropertyName("autoCheck")]
    public bool AutoCheck { get; set; } = true;

    [JsonPropertyName("lastAutoCheckUtc")]
    public long LastAutoCheckUtc { get; set; }

    [JsonPropertyName("entries")]
    public List<TrackedMod> Entries { get; set; } = new();
}

public sealed class TrackedMod
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("url")]
    public string Url { get; set; } = "";

    [JsonPropertyName("targetFolder")]
    public string TargetFolder { get; set; } = "";

    [JsonPropertyName("autoUpdate")]
    public bool AutoUpdate { get; set; } = true;

    [JsonPropertyName("trackedFileId")]
    public string? TrackedFileId { get; set; }

    [JsonPropertyName("trackedVersion")]
    public string? TrackedVersion { get; set; }

    [JsonPropertyName("latestFileId")]
    public string? LatestFileId { get; set; }

    [JsonPropertyName("latestVersion")]
    public string? LatestVersion { get; set; }

    [JsonPropertyName("status")]
    public string Status { get; set; } = "Chưa kiểm tra";

    [JsonPropertyName("lastCheckUtc")]
    public long LastCheckUtc { get; set; }

    [JsonPropertyName("lastUpdateUtc")]
    public long LastUpdateUtc { get; set; }
}

public static class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    /// <summary>
    /// Nếu chưa có settings.json, dùng settings.default.json đi kèm gói phát hành
    /// làm cấu hình chung. Đường dẫn mod trong bản mẫu được resolve theo DataPath
    /// của launcher nên không gắn với máy của người đóng gói.
    /// </summary>
    public static UpdaterSettings Load(string settingsPath, string? dataPath = null,
        string? defaultSettingsPath = null)
    {
        try
        {
            if (File.Exists(settingsPath))
            {
                var data = JsonSerializer.Deserialize<UpdaterSettings>(File.ReadAllText(settingsPath), Options);
                return data ?? new UpdaterSettings();
            }

            if (!string.IsNullOrWhiteSpace(defaultSettingsPath) &&
                File.Exists(defaultSettingsPath) &&
                !string.IsNullOrWhiteSpace(dataPath))
            {
                var defaults = JsonSerializer.Deserialize<UpdaterSettings>(
                    File.ReadAllText(defaultSettingsPath), Options) ?? new UpdaterSettings();

                foreach (var entry in defaults.Entries)
                    entry.TargetFolder = ResolveTargetFolder(entry.TargetFolder, dataPath!);

                // Bản mẫu không mang trạng thái của máy đóng gói: để plugin tự
                // ghi nhận bản hiện tại ở lần check đầu tiên cho mỗi người dùng.
                defaults.LastAutoCheckUtc = 0;
                foreach (var entry in defaults.Entries)
                {
                    entry.Status = "Chưa kiểm tra";
                    entry.LastCheckUtc = 0;
                    entry.LastUpdateUtc = 0;
                }

                Save(settingsPath, defaults);
                return defaults;
            }
        }
        catch
        {
            // Lỗi đọc cấu hình không được làm crash launcher.
        }
        return new UpdaterSettings();
    }

    private static string ResolveTargetFolder(string raw, string dataPath)
    {
        raw = raw.Trim();
        if (raw.Length == 0) return "";

        var relative = raw.StartsWith("%DATA%", StringComparison.OrdinalIgnoreCase)
            ? raw.Substring(6).TrimStart('\\', '/')
            : raw;

        string full;
        if (Path.IsPathRooted(relative))
        {
            full = Path.GetFullPath(relative);
        }
        else
        {
            full = Path.GetFullPath(Path.Combine(dataPath, relative));
            var root = Path.GetFullPath(dataPath).TrimEnd(Path.DirectorySeparatorChar)
                       + Path.DirectorySeparatorChar;
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return "";
        }
        return full;
    }

    public static void Save(string settingsPath, UpdaterSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(settingsPath)!);
            File.WriteAllText(settingsPath, JsonSerializer.Serialize(settings, Options));
        }
        catch
        {
            // Plugin không được làm crash launcher vì lỗi ghi file cấu hình.
        }
    }
}
