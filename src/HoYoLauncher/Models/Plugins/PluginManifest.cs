using System.Text.Json.Serialization;
namespace HoYoLauncherModsWinUI.Models.Plugins;
public class PluginManifest
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";
    [JsonPropertyName("version")]
    public string Version { get; set; } = "1.0.0";
    [JsonPropertyName("author")]
    public string Author { get; set; } = "";
    [JsonPropertyName("description")]
    public string Description { get; set; } = "";
    [JsonPropertyName("entryAssembly")]
    public string? EntryAssembly { get; set; }
    [JsonPropertyName("entryType")]
    public string? EntryType { get; set; }
    [JsonPropertyName("minLauncherVersion")]
    public string? MinLauncherVersion { get; set; }
    [JsonIgnore]
    public bool HasCode => !string.IsNullOrWhiteSpace(EntryAssembly) && !string.IsNullOrWhiteSpace(EntryType);
}
public class PluginInfo
{
    public PluginManifest Manifest { get; set; } = new();
    public string FolderPath { get; set; } = "";
    public bool Enabled { get; set; }
    public bool IsLoaded { get; set; }
    public string? LoadError { get; set; }
}
public sealed class PluginTabInfo
{
    public required string PluginId { get; init; }
    public required string Title { get; init; }
    public required object Page { get; init; }
    public string NavTag => $"plugin:{PluginId}:{Title}";
}
