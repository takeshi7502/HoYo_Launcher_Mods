using System;
using HoYoLauncherModsWinUI.Services;
using System.IO;
using System.Text.Json;
using HoYoLauncherModsWinUI.Models;
namespace HoYoLauncherModsWinUI.Services;
public class DatabaseService
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    public record LoadResult(LauncherDatabase Database, bool RecoveredFromBackup, bool WasReset, string? Warning);
    public LoadResult Load(string filePath)
    {
        if (TryReadAndParse(filePath, out var main))
            return new LoadResult(Normalize(main!), false, false, null);
        var bakPath = filePath + ".bak";
        if (TryReadAndParse(bakPath, out var bak))
        {
            var recovered = Normalize(bak!);
            try { Save(filePath, recovered); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"repair save failed: {ex}"); }
            return new LoadResult(recovered, true, false,
                Loc.Tf("Không đọc được '{0}' (có thể đã bị hỏng). Đã tự động khôi phục dữ liệu từ bản sao lưu '{1}'.", Path.GetFileName(filePath), Path.GetFileName(bakPath)));
        }
        bool fileExisted = File.Exists(filePath);
        string? warning = fileExisted
            ? Loc.Tf("Không đọc được '{0}' và bản sao lưu cũng không dùng được. Đã mở với dữ liệu trống — dữ liệu cũ (nếu còn) vẫn nằm nguyên trong file, hãy kiểm tra/khôi phục thủ công trước khi thực hiện thay đổi mới.", Path.GetFileName(filePath))
            : null;
        return new LoadResult(new LauncherDatabase(), false, fileExisted, warning);
    }
    private static bool TryReadAndParse(string filePath, out LauncherDatabase? db)
    {
        db = null;
        try
        {
            if (!File.Exists(filePath)) return false;
            var json = File.ReadAllText(filePath);
            db = JsonSerializer.Deserialize<LauncherDatabase>(json);
            return db != null;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            db = null;
            return false;
        }
    }
    private static LauncherDatabase Normalize(LauncherDatabase db)
    {
        db.Settings ??= new LauncherSettings();
        db.Characters ??= new();
        db.Weapons ??= new();
        db.Effects ??= new();
        db.Unsorted ??= new();
        db.Pinned ??= new();
        db.RecentMods ??= new();
        db.ModFolders ??= new();
        db.Trash ??= new();
        HoYoLabAccounts.EnsureMigrated(db.Settings);
        return db;
    }
    public void Backup(string filePath)
    {
        try
        {
            if (File.Exists(filePath))
                File.Copy(filePath, filePath + ".bak", overwrite: true);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"backup failed: {ex}");
        }
    }
    public void Save(string filePath, LauncherDatabase data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
        HoYoLabAccounts.CaptureLegacyToMain(data?.Settings);
        File.WriteAllText(filePath, JsonSerializer.Serialize(data, JsonOpts));
    }
}
