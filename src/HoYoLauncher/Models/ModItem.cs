using System.Text.Json.Serialization;
namespace HoYoLauncherModsWinUI.Models;
public class ModItem
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";
    [JsonPropertyName("folder")]
    public string Folder { get; set; } = "";
    [JsonPropertyName("icon")]
    public string Icon { get; set; } = "";
    [JsonPropertyName("thumb")]
    public string Thumb { get; set; } = "";
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }
    [JsonPropertyName("pinned")]
    public bool Pinned { get; set; }
    [JsonPropertyName("lastFixHistoryId")]
    public string? LastFixHistoryId { get; set; }
}
