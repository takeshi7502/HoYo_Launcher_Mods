using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using HoYoLauncherModsWinUI.Models;
namespace HoYoLauncherModsWinUI.Services;
public class AppStateService
{
    private readonly BootstrapService _bootstrapSvc;
    private readonly DatabaseService _dbSvc;
    private readonly FolderScanService _scanSvc;
    private readonly FamilyPathService _family;
    public AppBootstrap Bootstrap { get; private set; } = new();
    public LauncherDatabase Database { get; private set; } = new();
    public string DataFilePath { get; private set; } = "";
    public bool IsSetupMode { get; private set; }
    public string? ScannedDataModsPath { get; private set; }
    public string? ScannedFamilyFolder { get; private set; }
    public SetupScanService.FamilyScanStatus ScannedFamilyStatus { get; private set; } =
        SetupScanService.FamilyScanStatus.NoFamilyMarkers;
    public string? AutoReconnectedDataFile { get; private set; }
    public string? LastLoadWarning { get; private set; }
    public event EventHandler? DatabaseChanged;
    public List<string> AlbumImagesCache { get; set; } = new();
    public int AlbumIndexCache { get; set; }
    public List<string> AlbumPlayOrder { get; set; } = new();
    public bool AlbumRandomOrderCache { get; set; }
    public List<string> BackgroundImagesCache { get; set; } = new();
    public int BackgroundIndexCache { get; set; }
    public List<string> BackgroundPlayOrder { get; set; } = new();
    public bool BackgroundRandomOrderCache { get; set; }
    public Windows.Graphics.SizeInt32? SessionWindowSize { get; set; }
    public AppStateService(BootstrapService bootstrapSvc, DatabaseService dbSvc, FolderScanService scanSvc,
        FamilyPathService family)
    {
        _bootstrapSvc = bootstrapSvc;
        _dbSvc = dbSvc;
        _scanSvc = scanSvc;
        _family = family;
    }
    public async Task InitializeAsync()
    {
        Bootstrap = _bootstrapSvc.Load(_family.FamilyFolder);
        DataFilePath = string.IsNullOrEmpty(Bootstrap.DataFile) ? "" : Bootstrap.DataFile;
        await Task.Run(() =>
        {
            var usable = !string.IsNullOrEmpty(DataFilePath)
                         && FamilyPathService.IsInsideFolder(DataFilePath, _family.FamilyFolder);
            if (usable)
            {
                LoadAndBackup();
                SyncEnabledFromDisk();
            }
            else
            {
                Database = new LauncherDatabase();
                LastLoadWarning = null;
            }
            DetectFirstRunSetup(usable);
        });
        if (!string.IsNullOrEmpty(LastLoadWarning))
            RecentErrorLog.Add("File dữ liệu", LastLoadWarning);
        DatabaseChanged?.Invoke(this, EventArgs.Empty);
    }
    private void DetectFirstRunSetup(bool dataFileUsable)
    {
        var scan = _family.Scan();
        ScannedFamilyFolder = scan.FamilyFolder;
        ScannedFamilyStatus = scan.Status;
        ScannedDataModsPath = scan.DataModsPath;
        if (dataFileUsable && System.IO.File.Exists(DataFilePath)) return;
        if (!string.IsNullOrEmpty(scan.DataModsPath))
        {
            var candidate = System.IO.Path.Combine(scan.DataModsPath, "datalauncher.json");
            if (System.IO.File.Exists(candidate))
            {
                DataFilePath = candidate;
                Bootstrap.DataFile = candidate;
                SaveBootstrap();
                LoadAndBackup();
                SyncEnabledFromDisk();
                AutoReconnectedDataFile = candidate;
                return;
            }
        }
        DataFilePath = "";
        IsSetupMode = true;
    }
    public void AdoptDataFile(string dataFile)
    {
        var rejectReason = _family.ValidateProjectPath(dataFile);
        if (rejectReason != null) throw new InvalidOperationException(rejectReason);
        DataFilePath = dataFile;
        Bootstrap.DataFile = dataFile;
        SaveBootstrap();
    }
    public void CompleteSetup() => IsSetupMode = false;
    private void LoadAndBackup()
    {
        var result = _dbSvc.Load(DataFilePath);
        Database = result.Database;
        LastLoadWarning = result.Warning;
        if (!result.RecoveredFromBackup && !result.WasReset)
            _dbSvc.Backup(DataFilePath);
    }
    public int SyncEnabledFromDisk()
    {
        var modsPath = Database.Settings.ModsPath;
        if (string.IsNullOrEmpty(modsPath) || !System.IO.Directory.Exists(modsPath)) return 0;
        int changed = 0;
        foreach (var cat in new[] { Database.Characters, Database.Weapons, Database.Effects })
        {
            foreach (var group in cat.Values)
            {
                foreach (var mod in group.Mods)
                {
                    var real = JunctionService.IsModEnabled(modsPath, mod.Id, mod.Folder);
                    if (mod.Enabled != real) { mod.Enabled = real; changed++; }
                }
            }
        }
        foreach (var mod in Database.Unsorted)
        {
            var real = JunctionService.IsModEnabled(modsPath, mod.Id, mod.Folder);
            if (mod.Enabled != real) { mod.Enabled = real; changed++; }
        }
        if (changed > 0) SaveDatabase();
        return changed;
    }
    public bool RecheckDataFile()
    {
        if (IsSetupMode) return true;
        if (!string.IsNullOrEmpty(DataFilePath) && System.IO.File.Exists(DataFilePath)) return false;
        var scan = _family.Scan();
        ScannedFamilyFolder = scan.FamilyFolder;
        ScannedFamilyStatus = scan.Status;
        ScannedDataModsPath = scan.DataModsPath;
        if (!string.IsNullOrEmpty(scan.DataModsPath))
        {
            var candidate = System.IO.Path.Combine(scan.DataModsPath, "datalauncher.json");
            if (System.IO.File.Exists(candidate))
            {
                DataFilePath = candidate;
                Bootstrap.DataFile = candidate;
                SaveBootstrap();
                LoadAndBackup();
                SyncEnabledFromDisk();
                AutoReconnectedDataFile = candidate;
                DatabaseChanged?.Invoke(this, EventArgs.Empty);
                return false;
            }
        }
        DataFilePath = "";
        IsSetupMode = true;
        RecentErrorLog.Add("File dữ liệu",
            "Không tìm thấy datalauncher.json trong thư mục Data Mods — chuyển sang trang thiết lập người mới.");
        return true;
    }
    public void SaveDatabase()
    {
        if (string.IsNullOrEmpty(DataFilePath)) return;
        _dbSvc.Save(DataFilePath, Database);
    }
    public void SaveBootstrap()
    {
        _bootstrapSvc.Save(Bootstrap);
    }
    public async Task SwitchDataFile(string newDataFile)
    {
        var rejectReason = _family.ValidateProjectPath(newDataFile);
        if (rejectReason != null) throw new InvalidOperationException(rejectReason);
        DataFilePath = newDataFile;
        Bootstrap.DataFile = newDataFile;
        SaveBootstrap();
        await Task.Run(() =>
        {
            LoadAndBackup();
            SyncEnabledFromDisk();
        });
        if (!string.IsNullOrEmpty(LastLoadWarning))
            RecentErrorLog.Add("File dữ liệu", LastLoadWarning);
        DatabaseChanged?.Invoke(this, EventArgs.Empty);
    }
    public async Task RefreshFromDiskAsync()
    {
        var oldCharacters = Database.Characters;
        var oldWeapons = Database.Weapons;
        var oldEffects = Database.Effects;
        var oldUnsorted = Database.Unsorted;
        var icons = BuildIconOverrides(oldCharacters, oldWeapons, oldEffects, oldUnsorted);
        var (characters, weapons, effects, unsorted) = await _scanSvc.ScanAsync(
            Database.Settings.DataPath, Database.Settings.ModsPath, icons);
        CarryOverPinnedFlags(oldCharacters, characters);
        CarryOverPinnedFlags(oldWeapons, weapons);
        CarryOverPinnedFlags(oldEffects, effects);
        CarryOverModState(oldUnsorted, unsorted);
        Database.Characters = characters;
        Database.Weapons = weapons;
        Database.Effects = effects;
        Database.Unsorted = unsorted;
        SaveDatabase();
        DatabaseChanged?.Invoke(this, EventArgs.Empty);
    }
    private static FolderScanService.ScanIconOverrides BuildIconOverrides(
        Dictionary<string, EntityGroup> oldCharacters,
        Dictionary<string, EntityGroup> oldWeapons,
        Dictionary<string, EntityGroup> oldEffects,
        List<ModItem> oldUnsorted)
    {
        var result = new FolderScanService.ScanIconOverrides();
        void Walk(string category, Dictionary<string, EntityGroup> oldGroups)
        {
            foreach (var (name, group) in oldGroups)
            {
                if (!string.IsNullOrEmpty(group.Icon) && File.Exists(group.Icon))
                    result.EntityIcons[$"{category}|{name}"] = group.Icon;
                foreach (var mod in group.Mods)
                    if (!string.IsNullOrEmpty(mod.Icon) && File.Exists(mod.Icon))
                        result.ModIcons[mod.Id] = mod.Icon;
            }
        }
        Walk("characters", oldCharacters);
        Walk("weapons", oldWeapons);
        Walk("effects", oldEffects);
        foreach (var mod in oldUnsorted)
            if (!string.IsNullOrEmpty(mod.Icon) && File.Exists(mod.Icon))
                result.ModIcons[mod.Id] = mod.Icon;
        return result;
    }
    private static void CarryOverModState(List<ModItem> oldMods, List<ModItem> newMods)
    {
        foreach (var newMod in newMods)
        {
            var oldMod = oldMods.FirstOrDefault(m => m.Name == newMod.Name);
            if (oldMod is null) continue;
            if (oldMod.Pinned) newMod.Pinned = true;
            if (!string.IsNullOrEmpty(oldMod.LastFixHistoryId)) newMod.LastFixHistoryId = oldMod.LastFixHistoryId;
        }
    }
    private static void CarryOverPinnedFlags(Dictionary<string, EntityGroup> oldGroups, Dictionary<string, EntityGroup> newGroups)
    {
        foreach (var (name, newGroup) in newGroups)
        {
            if (!oldGroups.TryGetValue(name, out var oldGroup)) continue;
            CarryOverModState(oldGroup.Mods, newGroup.Mods);
        }
    }
    public void NotifyChanged() => DatabaseChanged?.Invoke(this, EventArgs.Empty);
    public void AddRecentModEntry(string name, bool enabled)
    {
        Database.RecentMods.RemoveAll(r => r.Name == name);
        Database.RecentMods.Insert(0, new RecentModEntry
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = name,
            Enabled = enabled,
            Timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        });
        const int maxEntries = 20;
        if (Database.RecentMods.Count > maxEntries)
            Database.RecentMods.RemoveRange(maxEntries, Database.RecentMods.Count - maxEntries);
    }
}
