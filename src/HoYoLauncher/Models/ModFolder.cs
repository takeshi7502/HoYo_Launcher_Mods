using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace HoYoLauncherModsWinUI.Models;

public class ModFolder
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("color")]
    public string Color { get; set; } = "#5B8DEF";

    [JsonPropertyName("mods")]
    public List<ModFolderEntry> Mods { get; set; } = new();
}

public class ModFolderEntry
{

    [JsonPropertyName("category")]
    public string Category { get; set; } = "";

    [JsonPropertyName("entity")]
    public string Entity { get; set; } = "";

    [JsonPropertyName("modName")]
    public string ModName { get; set; } = "";
}
