using System.Text.Json.Serialization;
namespace HoYoLauncherModsWinUI.Models;
public class TrashEntry
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";
    [JsonPropertyName("modName")]
    public string ModName { get; set; } = "";
    [JsonPropertyName("category")]
    public string Category { get; set; } = "";
    [JsonPropertyName("entity")]
    public string Entity { get; set; } = "";
    [JsonPropertyName("originalFolder")]
    public string OriginalFolder { get; set; } = "";
    [JsonPropertyName("trashFolder")]
    public string TrashFolder { get; set; } = "";
    [JsonPropertyName("icon")]
    public string Icon { get; set; } = "";
    [JsonPropertyName("deletedAt")]
    public long DeletedAt { get; set; }
}
