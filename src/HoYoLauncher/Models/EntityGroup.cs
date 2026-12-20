using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace HoYoLauncherModsWinUI.Models;

public class EntityGroup
{
    [JsonPropertyName("icon")]
    public string Icon { get; set; } = "";

    [JsonPropertyName("thumb")]
    public string Thumb { get; set; } = "";

    [JsonPropertyName("mods")]
    public List<ModItem> Mods { get; set; } = new();
}
