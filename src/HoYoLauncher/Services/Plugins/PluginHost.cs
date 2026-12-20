using System;
using HoYoLauncherModsWinUI.Services;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using HoYoLauncherModsWinUI.Models;
using HoYoLauncherModsWinUI.Models.Plugins;
using Microsoft.UI.Xaml;
namespace HoYoLauncherModsWinUI.Services.Plugins;
internal sealed class PluginHost : IPluginHost
{
    private readonly ToastService _toast;
    private readonly PluginService _plugins;
    private readonly AppStateService _state;
    private readonly ModFileService _modFiles;
    private readonly ThumbnailService _thumbnails;
    private readonly string _pluginId;
    private readonly string _pluginName;
    public string PluginDataPath { get; }
    public string GameExePath => _state.Database.Settings.GameExe ?? "";
    public PluginHost(PluginInfo info, ToastService toast, PluginService plugins,
        AppStateService state, ModFileService modFiles, ThumbnailService thumbnails)
    {
        PluginDataPath = info.FolderPath;
        _toast = toast;
        _plugins = plugins;
        _state = state;
        _modFiles = modFiles;
        _thumbnails = thumbnails;
        _pluginId = info.Manifest.Id;
        _pluginName = info.Manifest.Name;
    }
    public void ShowToast(string message) => _toast.Show(message);
    public void Log(string message) => System.Diagnostics.Debug.WriteLine($"[Plugin] {message}");
    public void RegisterTab(string title, object page)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            Log("RegisterTab bị bỏ qua: title rỗng.");
            return;
        }
        if (page is not UIElement)
        {
            var actualType = page?.GetType().FullName ?? "null";
            Log(Loc.Tf("RegisterTab(\"{0}\") bị bỏ qua: page phải là Microsoft.UI.Xaml.UIElement ", title) +
                Loc.Tf("(Page/UserControl/Grid...), nhận được \"{0}\".", actualType));
            _toast.Show(Loc.Tf("Plugin \"{0}\" đăng ký tab \"{1}\" thất bại: nội dung UI không hợp lệ.", _pluginName, title), isError: true);
            return;
        }
        _plugins.RegisterTab(_pluginId, title, page);
    }
    public IReadOnlyList<string> GetEntities(string category)
    {
        try { return _state.Database.GetCategory(category).Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList(); }
        catch (Exception ex)
        {
            Log(Loc.Tf("GetEntities(\"{0}\") thất bại: {1}", category, ex.Message));
            return Array.Empty<string>();
        }
    }
    public IReadOnlyList<PluginModRef> GetEnabledMods(IEnumerable<string> categories)
    {
        var result = new List<PluginModRef>();
        foreach (var cat in categories.Distinct())
        {
            if (cat == "unsorted")
            {
                foreach (var mod in _state.Database.Unsorted)
                    if (mod.Enabled) result.Add(new PluginModRef { Category = "unsorted", Entity = "", ModName = mod.Name });
                continue;
            }
            Dictionary<string, EntityGroup> group;
            try { group = _state.Database.GetCategory(cat); }
            catch (Exception ex) { Log(Loc.Tf("GetEnabledMods bỏ qua category \"{0}\": {1}", cat, ex.Message)); continue; }
            foreach (var (entityName, entityGroup) in group)
                foreach (var mod in entityGroup.Mods)
                    if (mod.Enabled)
                        result.Add(new PluginModRef { Category = cat, Entity = entityName, ModName = mod.Name });
        }
        return result;
    }
    public bool CreateModFolder(string name, IReadOnlyList<PluginModRef> mods, string? color = null)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            Log("CreateModFolder bị bỏ qua: tên thư mục mod rỗng.");
            return false;
        }
        var folder = new ModFolder
        {
            Name = name.Trim(),
            Color = string.IsNullOrWhiteSpace(color) ? "#5B8DEF" : color
        };
        foreach (var m in mods)
            ModFolderService.AddEntry(_state.Database, folder,
                new ModFolderEntry { Category = m.Category, Entity = m.Entity, ModName = m.ModName });
        _state.Database.ModFolders.Add(folder);
        _state.SaveDatabase();
        _state.NotifyChanged();
        _toast.Show(Loc.Tf("✅ Plugin \"{0}\" đã tạo thư mục mod \"{1}\" ({2} mod).", _pluginName, folder.Name, folder.Mods.Count));
        return true;
    }
    public async Task<PluginAddModResult> AddModAsync(PluginAddModRequest request)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(request.SourceFolder) || !Directory.Exists(request.SourceFolder))
                return new PluginAddModResult { Success = false, Error = "Không tìm thấy thư mục nguồn trên đĩa." };
            var category = request.Category;
            var isUnsorted = category == "unsorted";
            var entity = isUnsorted ? null : request.Entity?.Trim();
            if (!isUnsorted && string.IsNullOrWhiteSpace(entity))
                return new PluginAddModResult { Success = false, Error = "Chưa chọn nhân vật/vũ khí/hiệu ứng đích." };
            var addResult = _modFiles.AddMod(request.SourceFolder, _state.Database.Settings.DataPath,
                category, entity, usedNames: ModFileService.CollectUsedModNames(_state.Database));
            if (!addResult.Success)
                return new PluginAddModResult { Success = false, Error = addResult.Error };
            var icon = !string.IsNullOrWhiteSpace(request.IconPath) && File.Exists(request.IconPath)
                ? request.IconPath!
                : (addResult.Icons is { Count: > 0 } ? addResult.Icons[0] : "");
            var thumb = await _thumbnails.MakeThumbAsync(icon, _state.Database.Settings.DataPath);
            var modName = addResult.Name ?? Path.GetFileName(request.SourceFolder.TrimEnd(Path.DirectorySeparatorChar));
            var newMod = new ModItem
            {
                Id = isUnsorted ? $"unsorted_{modName}" : $"{category}_{entity}_{modName}",
                Name = modName,
                Folder = addResult.Folder ?? "",
                Icon = icon,
                Thumb = thumb,
                Enabled = false
            };
            if (isUnsorted)
            {
                _state.Database.Unsorted.Add(newMod);
            }
            else
            {
                var catDict = _state.Database.GetCategory(category);
                if (!catDict.TryGetValue(entity!, out var entityGroup))
                {
                    entityGroup = new EntityGroup();
                    catDict[entity!] = entityGroup;
                }
                entityGroup.Mods.Add(newMod);
            }
            _state.SaveDatabase();
            _state.NotifyChanged();
            return new PluginAddModResult { Success = true, ModName = modName };
        }
        catch (Exception ex)
        {
            return new PluginAddModResult { Success = false, Error = ex.Message };
        }
    }
}
