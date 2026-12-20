using System.IO;
using HoYoLauncherModsWinUI.Services;
using System.Linq;
using System.Threading.Tasks;
using HoYoLauncherModsWinUI.Models;
namespace HoYoLauncherModsWinUI.Services;
public class ModIndividualFixService
{
    private readonly AppStateService _state;
    private readonly FixModsScanService _scanner;
    private readonly FixHistoryService _history;
    private readonly GimiDeepFixService _deepFix;
    public ModIndividualFixService(AppStateService state, FixModsScanService scanner, FixHistoryService history,
        GimiDeepFixService deepFix)
    {
        _state = state;
        _scanner = scanner;
        _history = history;
        _deepFix = deepFix;
    }
    public record FixOutcome(bool Success, bool HadIssues, int IssueCount, string Message);
    public async Task<FixOutcome> FixModAsync(ModItem mod)
    {
        if (string.IsNullOrWhiteSpace(mod.Folder) || !Directory.Exists(mod.Folder))
            return new FixOutcome(false, false, 0, Loc.Tf("Không tìm thấy thư mục mod \"{0}\".", mod.Name));
        var settings = _state.Database.Settings;
        // Bấm "Sửa lỗi mod" = người dùng đồng ý thêm ORFix/NNFix cho mod này.
        var options = new ModFixOptions
        {
            MirrorToCommandLists = settings.FixMirrorToCommandLists,
            KeepRunsInPlace = settings.FixKeepRunsInPlace,
            RenamePsT69 = settings.FixRenamePsT69,
            RenamePsT69Slot = settings.FixRenamePsT69Slot,
            ApplyFaceFix = settings.FixApplyFaceFix,
            AddTexFxTransparencyRun = settings.FixAddTexFxRun,
            AddMissingOrFix = true
        };
        var scan = await Task.Run(() => _scanner.ScanMods(settings.ModsPath, new[] { mod.Folder }, null, options));
        if (scan.Issues.Count == 0)
            return new FixOutcome(true, false, 0, Loc.Tf("✅ \"{0}\" không có sai lệch ini nào cần sửa.", mod.Name));
        var entry = await Task.Run(() => _history.BeginSnapshotForMod(mod.Folder, mod.Name));
        entry.IssueCount = scan.Issues.Count;
        var applyResult = await Task.Run(() => _scanner.ApplyFixes(null, options));
        var fixedFiles = applyResult.FixedFiles;
        FixHistoryService.RecordPostFixHashes(entry, fixedFiles);
        entry.ResultMessage = Loc.Tf("Đã sửa {0} file .ini của mod \"{1}\" ({2} sai lệch).", fixedFiles.Count, mod.Name, scan.Issues.Count);
        if (applyResult.Errors.Count > 0)
            entry.ResultMessage += " " + Loc.Tf("Lỗi: {0}", string.Join("; ", applyResult.Errors.Take(3)));
        if (entry.Targets.Count > 0)
        {
            FixHistoryService.AddAndTrim(_state.Database.FixHistory, entry);
            mod.LastFixHistoryId = entry.Id;
            _state.SaveDatabase();
            return new FixOutcome(true, true, scan.Issues.Count,
                Loc.Tf("🛠️ Đã sửa {0} file ini của \"{1}\" ({2} sai lệch) — có thể khôi phục lại nếu cần.", fixedFiles.Count, mod.Name, scan.Issues.Count));
        }
        return new FixOutcome(true, true, scan.Issues.Count,
            Loc.Tf("⚠️ Đã sửa {0} file ini của \"{1}\" nhưng không sao lưu được để khôi phục sau này.", fixedFiles.Count, mod.Name));
    }
    /// <summary>
    /// Fix Chuyên Sâu: chuyển ps-t = Resource... sang Resource\GIMI\* = ref ...
    /// kèm run = CommandList\GIMI\SetTextures; không chạy ORFix/NNFix.
    /// </summary>
    public async Task<FixOutcome> FixModDeepAsync(ModItem mod)
    {
        if (string.IsNullOrWhiteSpace(mod.Folder) || !Directory.Exists(mod.Folder))
            return new FixOutcome(false, false, 0, Loc.Tf("Không tìm thấy thư mục mod \"{0}\".", mod.Name));
        var plan = await Task.Run(() => _deepFix.PlanFolders(new[] { mod.Folder }));
        if (plan.Files.Count == 0)
            return new FixOutcome(true, false, 0,
                Loc.Tf("✅ \"{0}\" không cần chuyển đổi: đã dùng GIMI hoặc không có ps-t texture nào.", mod.Name));
        var entry = await Task.Run(() => _history.BeginSnapshotForMod(mod.Folder, mod.Name));
        entry.IssueCount = plan.Files.Count;
        var result = await Task.Run(() => _deepFix.Apply(plan));
        FixHistoryService.RecordPostFixHashes(entry, result.FixedFiles);
        entry.ResultMessage = Loc.Tf("Đã chuyển {0} file .ini của \"{1}\" sang cấu trúc GIMI (SetTextures).",
            result.FixedFiles.Count, mod.Name);
        if (result.Errors.Count > 0)
            entry.ResultMessage += " " + Loc.Tf("Lỗi: {0}", string.Join("; ", result.Errors.Take(3)));
        if (entry.Targets.Count > 0 && result.FixedFiles.Count > 0)
        {
            FixHistoryService.AddAndTrim(_state.Database.FixHistory, entry);
            mod.LastFixHistoryId = entry.Id;
            _state.SaveDatabase();
        }
        else
            FixHistoryService.DeleteBackup(entry);
        var message = entry.ResultMessage;
        return new FixOutcome(result.Errors.Count == 0, result.FixedFiles.Count > 0, result.FixedFiles.Count, message);
    }
    public record RestoreOutcome(bool Success, string Message);
    public async Task<RestoreOutcome> RestoreOriginalAsync(ModItem mod)
    {
        var entry = string.IsNullOrEmpty(mod.LastFixHistoryId)
            ? null
            : _state.Database.FixHistory.FirstOrDefault(e => e.Id == mod.LastFixHistoryId && !e.IsUndone);
        if (entry == null)
        {
            mod.LastFixHistoryId = null;
            return new RestoreOutcome(false,
                Loc.Tf("\"{0}\" chưa có bản sao lưu nào để khôi phục (chưa từng bấm \"Sửa lỗi mod\", hoặc bản sao lưu đã bị dùng/dọn khỏi lịch sử).", mod.Name));
        }
        var result = await Task.Run(() => _history.Restore(entry));
        if (!result.Success)
            return new RestoreOutcome(false, Loc.Tf("Khôi phục chưa trọn vẹn: {0}", string.Join("; ", result.Errors)));
        entry.IsUndone = true;
        FixHistoryService.DeleteBackup(entry);
        mod.LastFixHistoryId = null;
        _state.SaveDatabase();
        await _state.RefreshFromDiskAsync();
        return new RestoreOutcome(true, Loc.Tf("↩️ Đã khôi phục định dạng gốc cho \"{0}\".", mod.Name));
    }
}
