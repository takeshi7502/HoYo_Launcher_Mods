using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
namespace HoYoLauncherModsWinUI.Models;
public class LauncherDatabase
{
    [JsonPropertyName("settings")]
    public LauncherSettings Settings { get; set; } = new();
    [JsonPropertyName("characters")]
    public Dictionary<string, EntityGroup> Characters { get; set; } = new();
    [JsonPropertyName("weapons")]
    public Dictionary<string, EntityGroup> Weapons { get; set; } = new();
    [JsonPropertyName("effects")]
    public Dictionary<string, EntityGroup> Effects { get; set; } = new();
    [JsonPropertyName("unsorted")]
    public List<ModItem> Unsorted { get; set; } = new();
    [JsonPropertyName("pinned")]
    public PinnedData Pinned { get; set; } = new();
    [JsonPropertyName("rooms")]
    public JsonElement? Rooms { get; set; }
    [JsonPropertyName("modFolders")]
    public List<ModFolder> ModFolders { get; set; } = new();
    [JsonPropertyName("activeRoom")]
    public string? ActiveRoom { get; set; }
    [JsonPropertyName("recentMods")]
    public List<RecentModEntry> RecentMods { get; set; } = new();
    [JsonPropertyName("trash")]
    public List<TrashEntry> Trash { get; set; } = new();
    [JsonPropertyName("fixHistory")]
    public List<FixHistoryEntry> FixHistory { get; set; } = new();
    [JsonPropertyName("macros")]
    public List<MacroDefinition> Macros { get; set; } = new();
    [JsonPropertyName("macroPros")]
    public List<MacroProDefinition> MacroPros { get; set; } = new();
    [JsonPropertyName("macroProRecordToggleKey")]
    public int MacroProRecordToggleKey { get; set; } = 0;
    [JsonPropertyName("enabledPlugins")]
    public List<string> EnabledPluginIds { get; set; } = new();
    public Dictionary<string, EntityGroup> GetCategory(string category) => category switch
    {
        "characters" => Characters,
        "weapons" => Weapons,
        "effects" => Effects,
        _ => throw new ArgumentException($"Không có category '{category}' dạng entity (dùng Unsorted riêng).")
    };
}
public class PinnedData
{
    [JsonPropertyName("characters")]
    public List<string> Characters { get; set; } = new();
    [JsonPropertyName("weapons")]
    public List<string> Weapons { get; set; } = new();
    [JsonPropertyName("effects")]
    public List<string> Effects { get; set; } = new();
    public List<string> GetList(string category) => category switch
    {
        "characters" => Characters,
        "weapons" => Weapons,
        "effects" => Effects,
        _ => throw new ArgumentException($"Không có danh sách ghim cho category '{category}'.")
    };
}
public class RecentModEntry
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }
    [JsonPropertyName("ts")]
    public long Timestamp { get; set; }
}
public class AppBootstrap
{
    [JsonPropertyName("dataFile")]
    public string DataFile { get; set; } = "";
    [JsonPropertyName("opacity")]
    public double Opacity { get; set; } = 1.0;
}
