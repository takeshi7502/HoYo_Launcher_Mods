using System;
using HoYoLauncherModsWinUI.Services;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using HoYoLauncherModsWinUI.Models.Plugins;
namespace HoYoLauncherModsWinUI.Services.Plugins;
public class PluginService
{
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };
    private readonly AppStateService _state;
    private readonly ToastService _toast;
    private readonly ModFileService _modFiles;
    private readonly ThumbnailService _thumbnails;
    private readonly Dictionary<string, (PluginLoadContext Ctx, ILauncherPlugin Instance)> _loaded = new();
    private readonly List<PluginTabInfo> _tabs = new();
    public List<PluginInfo> Plugins { get; private set; } = new();
    public IReadOnlyList<PluginTabInfo> Tabs => _tabs.ToList();
    public event EventHandler? TabsChanged;
    internal void RegisterTab(string pluginId, string title, object page)
    {
        _tabs.RemoveAll(t => t.PluginId == pluginId && t.Title == title);
        _tabs.Add(new PluginTabInfo { PluginId = pluginId, Title = title, Page = page });
        TabsChanged?.Invoke(this, EventArgs.Empty);
    }
    private bool RemoveTabsOf(string pluginId) => _tabs.RemoveAll(t => t.PluginId == pluginId) > 0;
    public string PluginsRoot => Path.Combine(
        string.IsNullOrWhiteSpace(_state.Database.Settings.DataPath)
            ? AppContext.BaseDirectory
            : _state.Database.Settings.DataPath,
        "Plugins");
    public PluginService(AppStateService state, ToastService toast, ModFileService modFiles, ThumbnailService thumbnails)
    {
        _state = state;
        _toast = toast;
        _modFiles = modFiles;
        _thumbnails = thumbnails;
    }
    public List<PluginInfo> ScanInstalled()
    {
        var result = new List<PluginInfo>();
        Directory.CreateDirectory(PluginsRoot);
        foreach (var dir in Directory.GetDirectories(PluginsRoot))
        {
            var manifestPath = Path.Combine(dir, "plugin.json");
            if (!File.Exists(manifestPath)) continue;
            try
            {
                var manifest = JsonSerializer.Deserialize<PluginManifest>(File.ReadAllText(manifestPath), JsonOpts);
                if (manifest is null || string.IsNullOrWhiteSpace(manifest.Id))
                {
                    result.Add(ErrorEntry(dir, "plugin.json thiếu trường \"id\"."));
                    continue;
                }
                result.Add(new PluginInfo
                {
                    Manifest = manifest,
                    FolderPath = dir,
                    Enabled = _state.Database.EnabledPluginIds.Contains(manifest.Id),
                    IsLoaded = _loaded.ContainsKey(manifest.Id)
                });
            }
            catch (Exception ex)
            {
                result.Add(ErrorEntry(dir, Loc.Tf("plugin.json lỗi: {0}", ex.Message)));
            }
        }
        Plugins = result;
        return Plugins;
    }
    private static PluginInfo ErrorEntry(string dir, string error) => new()
    {
        Manifest = new PluginManifest { Id = Path.GetFileName(dir), Name = Path.GetFileName(dir) },
        FolderPath = dir,
        LoadError = error
    };
    public async Task<PluginInfo> ImportFromZipAsync(string zipPath)
    {
        Directory.CreateDirectory(PluginsRoot);
        var tempDir = Path.Combine(Path.GetTempPath(), "GML_PluginImport_" + Guid.NewGuid().ToString("N"));
        try
        {
            ZipFile.ExtractToDirectory(zipPath, tempDir);
            var manifestPath = File.Exists(Path.Combine(tempDir, "plugin.json"))
                ? Path.Combine(tempDir, "plugin.json")
                : Directory.GetFiles(tempDir, "plugin.json", SearchOption.AllDirectories).FirstOrDefault();
            if (manifestPath is null)
                throw new InvalidOperationException("File .zip không chứa plugin.json — không phải plugin hợp lệ.");
            var sourceDir = Path.GetDirectoryName(manifestPath)!;
            var manifest = JsonSerializer.Deserialize<PluginManifest>(await File.ReadAllTextAsync(manifestPath), JsonOpts)
                ?? throw new InvalidOperationException("plugin.json không đọc được.");
            if (string.IsNullOrWhiteSpace(manifest.Id))
                throw new InvalidOperationException("plugin.json thiếu trường \"id\".");
            if (manifest.HasCode && !File.Exists(Path.Combine(sourceDir, manifest.EntryAssembly!)))
                throw new InvalidOperationException(
                    Loc.Tf("plugin.json khai báo entryAssembly \"{0}\" nhưng không tìm thấy file này trong .zip.", manifest.EntryAssembly));
            var destDir = Path.Combine(PluginsRoot, manifest.Id);
            if (Directory.Exists(destDir))
            {
                await SetEnabledAsync(manifest.Id, false);
                Directory.Delete(destDir, true);
            }
            CopyDirectory(sourceDir, destDir);
            ScanInstalled();
            return Plugins.First(p => p.Manifest.Id == manifest.Id);
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch {   }
        }
    }
    private static void CopyDirectory(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (var file in Directory.GetFiles(src))
            File.Copy(file, Path.Combine(dst, Path.GetFileName(file)), overwrite: true);
        foreach (var dir in Directory.GetDirectories(src))
            CopyDirectory(dir, Path.Combine(dst, Path.GetFileName(dir)));
    }
    public async Task SetEnabledAsync(string pluginId, bool enabled)
    {
        var info = Plugins.FirstOrDefault(p => p.Manifest.Id == pluginId);
        if (info is null || info.LoadError is not null) return;
        if (enabled == info.Enabled) return;
        if (enabled)
        {
            if (!_state.Database.EnabledPluginIds.Contains(pluginId))
                _state.Database.EnabledPluginIds.Add(pluginId);
            await LoadAsync(info);
        }
        else
        {
            _state.Database.EnabledPluginIds.Remove(pluginId);
            await UnloadAsync(pluginId);
        }
        info.Enabled = enabled;
        _state.SaveDatabase();
    }
    public async Task LoadAllEnabledAsync()
    {
        ScanInstalled();
        foreach (var info in Plugins.Where(p => p.Enabled && p.LoadError is null))
            await LoadAsync(info);
    }
    private Task LoadAsync(PluginInfo info)
    {
        if (!info.Manifest.HasCode) { info.IsLoaded = true; return Task.CompletedTask; }
        if (_loaded.ContainsKey(info.Manifest.Id)) { info.IsLoaded = true; return Task.CompletedTask; }
        try
        {
            var dllPath = Path.Combine(info.FolderPath, info.Manifest.EntryAssembly!);
            var ctx = new PluginLoadContext(dllPath);
            using var dllBytes = new MemoryStream(File.ReadAllBytes(dllPath));
            var asm = ctx.LoadFromStream(dllBytes);
            var type = asm.GetType(info.Manifest.EntryType!)
                ?? throw new InvalidOperationException($"Không tìm thấy type \"{info.Manifest.EntryType}\" trong {info.Manifest.EntryAssembly}.");
            if (Activator.CreateInstance(type) is not ILauncherPlugin instance)
                throw new InvalidOperationException($"Type \"{info.Manifest.EntryType}\" không implement ILauncherPlugin.");
            instance.OnLoad(new PluginHost(info, _toast, this, _state, _modFiles, _thumbnails));
            _loaded[info.Manifest.Id] = (ctx, instance);
            info.IsLoaded = true;
            info.LoadError = null;
        }
        catch (Exception ex)
        {
            info.IsLoaded = false;
            info.LoadError = ex.Message;
            RecentErrorLog.Add("Plugin", Loc.Tf("Không thể nạp plugin \"{0}\": {1}", info.Manifest.Name, ex.Message));
            _toast.Show(Loc.Tf("Không thể nạp plugin \"{0}\": {1}", info.Manifest.Name, ex.Message), isError: true);
            if (RemoveTabsOf(info.Manifest.Id)) TabsChanged?.Invoke(this, EventArgs.Empty);
        }
        return Task.CompletedTask;
    }
    public void NotifyPreLaunch()
    {
        foreach (var (pluginId, entry) in _loaded)
        {
            if (entry.Instance is not IGamePreLaunchListener listener) continue;
            try
            {
                listener.OnPreLaunch();
            }
            catch (Exception ex)
            {
                var name = Plugins.FirstOrDefault(p => p.Manifest.Id == pluginId)?.Manifest.Name ?? pluginId;
                System.Diagnostics.Debug.WriteLine($"Plugin \"{name}\" lỗi trong OnPreLaunch: {ex}");
                RecentErrorLog.Add("Plugin", Loc.Tf("\"{0}\" lỗi trước khi vào game: {1}", name, ex.Message));
                _toast.Show(Loc.Tf("Plugin \"{0}\" gặp lỗi trước khi vào game: {1}", name, ex.Message), isError: true);
            }
        }
    }
    public void NotifyGameLaunched()
    {
        foreach (var (pluginId, entry) in _loaded)
        {
            if (entry.Instance is not IGameLaunchListener listener) continue;
            try
            {
                listener.OnGameLaunched();
            }
            catch (Exception ex)
            {
                var name = Plugins.FirstOrDefault(p => p.Manifest.Id == pluginId)?.Manifest.Name ?? pluginId;
                System.Diagnostics.Debug.WriteLine($"Plugin \"{name}\" lỗi trong OnGameLaunched: {ex}");
                RecentErrorLog.Add("Plugin", Loc.Tf("\"{0}\" lỗi khi xử lý sự kiện vào game: {1}", name, ex.Message));
                _toast.Show(Loc.Tf("Plugin \"{0}\" gặp lỗi khi xử lý sự kiện vào game: {1}", name, ex.Message), isError: true);
            }
        }
    }
    private async Task UnloadAsync(string pluginId)
    {
        if (!_loaded.TryGetValue(pluginId, out var entry)) return;
        try { entry.Instance.OnUnload(); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Plugin OnUnload lỗi: {ex}"); }
        if (RemoveTabsOf(pluginId)) TabsChanged?.Invoke(this, EventArgs.Empty);
        _loaded.Remove(pluginId);
        entry.Ctx.Unload();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        await Task.Delay(50);
        var info = Plugins.FirstOrDefault(p => p.Manifest.Id == pluginId);
        if (info is not null) info.IsLoaded = false;
    }
    public async Task DeleteAsync(string pluginId)
    {
        await SetEnabledAsync(pluginId, false);
        var info = Plugins.FirstOrDefault(p => p.Manifest.Id == pluginId);
        if (info is null) return;
        try
        {
            Directory.Delete(info.FolderPath, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var delayMs = 300;
            for (var attempt = 1; ; attempt++)
            {
                await Task.Delay(delayMs);
                try
                {
                    Directory.Delete(info.FolderPath, true);
                    break;
                }
                catch (Exception retryEx) when ((retryEx is IOException or UnauthorizedAccessException) && attempt < 3)
                {
                    delayMs *= 2;
                }
            }
        }
        ScanInstalled();
    }
}
