using System.Text.Json.Serialization;
namespace HoYoLauncherModsWinUI.Models;
public class FolderBackupSettings
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = false;
    [JsonPropertyName("folder")]
    public string FolderPath { get; set; } = "";
    [JsonPropertyName("lastBackupUtc")]
    public long LastBackupUtc { get; set; } = 0;
    [JsonPropertyName("lastBackupHash")]
    public string LastBackupHash { get; set; } = "";
    [JsonPropertyName("lastResult")]
    public string LastResult { get; set; } = "";
    [JsonPropertyName("lastSuccess")]
    public bool LastSuccess { get; set; } = false;
    [JsonIgnore]
    public bool HasFolder =>
        !string.IsNullOrWhiteSpace(FolderPath);
    public FolderBackupSettings Clone() => new()
    {
        Enabled = Enabled,
        FolderPath = FolderPath,
        LastBackupUtc = LastBackupUtc,
        LastBackupHash = LastBackupHash,
        LastResult = LastResult,
        LastSuccess = LastSuccess
    };
}
