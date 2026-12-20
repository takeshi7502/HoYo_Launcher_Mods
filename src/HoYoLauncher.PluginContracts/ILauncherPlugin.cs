using System.Collections.Generic;
using System.Threading.Tasks;
namespace HoYoLauncherModsWinUI.Models.Plugins;
public interface ILauncherPlugin
{
    void OnLoad(IPluginHost host);
    void OnUnload();
}
public interface IGameLaunchListener
{
    void OnGameLaunched();
}
public interface IGamePreLaunchListener
{
    void OnPreLaunch();
}
public sealed class PluginModRef
{
    public string Category { get; init; } = "";
    public string Entity { get; init; } = "";
    public string ModName { get; init; } = "";
}
public sealed class PluginAddModRequest
{
    public string SourceFolder { get; init; } = "";
    public string Category { get; init; } = "";
    public string? Entity { get; init; }
    public string? IconPath { get; init; }
}
public sealed class PluginAddModResult
{
    public bool Success { get; init; }
    public string? Error { get; init; }
    public string? ModName { get; init; }
}
public interface IPluginHost
{
    string PluginDataPath { get; }
    string GameExePath { get; }
    void ShowToast(string message);
    void Log(string message);
    void RegisterTab(string title, object page);
    IReadOnlyList<string> GetEntities(string category);
    IReadOnlyList<PluginModRef> GetEnabledMods(IEnumerable<string> categories);
    bool CreateModFolder(string name, IReadOnlyList<PluginModRef> mods, string? color = null);
    Task<PluginAddModResult> AddModAsync(PluginAddModRequest request);
}
