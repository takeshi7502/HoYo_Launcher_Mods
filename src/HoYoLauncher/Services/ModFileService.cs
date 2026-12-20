using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using HoYoLauncherModsWinUI.Models;
using HoYoLauncherModsWinUI.Services;
namespace HoYoLauncherModsWinUI.Services;
public class ModFileService
{
    private static readonly Regex NumberedSuffixRegex = new(
        @"^(.*?)\s+\((\d+)\)$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public record AddModResult(bool Success, string? Error = null, string? Folder = null, string? Name = null, List<string>? Icons = null);
    public record CreateEntityResult(bool Success, string? Error = null, string? Folder = null, string? Icon = null);
    public static void CopyFolder(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (var dir in Directory.EnumerateDirectories(src))
            CopyFolder(dir, Path.Combine(dst, Path.GetFileName(dir)));
        foreach (var file in Directory.EnumerateFiles(src))
            File.Copy(file, Path.Combine(dst, Path.GetFileName(file)), overwrite: false);
    }
    /// <summary>
    /// Copy mod vào thư mục nhân vật. Mặc định (thêm lẻ) tên mod = tên thư mục
    /// nguồn. <paramref name="preferredName"/> dùng riêng cho "Thêm hàng loạt":
    /// tên lấy từ FILE NÉN, vì nhiều file nén khác nhau cùng chứa thư mục
    /// "Mods"/"DISABLED" → trùng tên thư mục đích.
    ///
    /// Dù thêm lẻ, hàng loạt hay qua plugin: nếu tên đã tồn tại trong database
    /// hoặc đã có thư mục cùng tên trên đĩa, launcher tự thêm hậu tố
    /// " (2)", " (3)"… để không bao giờ báo lỗi "Mod đã tồn tại" và không ghi đè
    /// mod cũ. <paramref name="usedNames"/> là các tên đã biết trong database;
    /// truyền vào để tránh trùng cả khi hai mod cùng tên nằm ở 2 nhân vật khác nhau.
    /// </summary>
    public AddModResult AddMod(string srcFolder, string dataPath, string category,
        string? charName, string? preferredName = null, IEnumerable<string>? usedNames = null)
    {
        try
        {
            var catFolder = category == "unsorted" ? dataPath : Path.Combine(dataPath, Capitalize(category));
            var targetParent = string.IsNullOrEmpty(charName) ? catFolder : Path.Combine(catFolder, charName);
            Directory.CreateDirectory(targetParent);
            var isBulk = !string.IsNullOrWhiteSpace(preferredName);
            var fallbackName = Path.GetFileName(srcFolder.TrimEnd(Path.DirectorySeparatorChar));
            var baseName = SafeModName(isBulk ? preferredName! : fallbackName, fallbackName);
            var modName = ResolveUniqueModName(
                baseName,
                usedNames,
                candidate => Directory.Exists(Path.Combine(targetParent, candidate)));
            var target = Path.Combine(targetParent, modName);
            if (Directory.Exists(target))
                return new AddModResult(false, Loc.T("Mod đã tồn tại"));
            CopyFolder(srcFolder, target);
            var icons = FolderScanService.FindAllImages(target);
            return new AddModResult(true, Folder: target, Name: modName, Icons: icons);
        }
        catch (Exception ex)
        {
            return new AddModResult(false, ex.Message);
        }
    }

    /// <summary>
    /// Tên mod/thumbnail key duy nhất. Nếu <paramref name="desired"/> đã bị dùng
    /// (trong database hoặc trên đĩa) thì thêm " (2)", " (3)"… Nếu desired vốn
    /// đã có đuôi "(n)" thì tăng n thay vì tạo chuỗi "Foo (2) (2)".
    /// So sánh không phân biệt hoa thường để tránh 2 mod "Foo" và "foo".
    /// </summary>
    public static string ResolveUniqueModName(string desired,
        IEnumerable<string>? usedNames = null, Func<string, bool>? folderExists = null)
    {
        var baseName = SafeModName(desired, "Mod");
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (usedNames is not null)
        {
            foreach (var name in usedNames)
                if (!string.IsNullOrWhiteSpace(name)) used.Add(name.Trim());
        }
        bool IsTaken(string name) => used.Contains(name) || (folderExists?.Invoke(name) ?? false);

        if (!IsTaken(baseName)) return baseName;

        var match = NumberedSuffixRegex.Match(baseName);
        var root = match.Success ? match.Groups[1].Value.Trim() : baseName;
        var start = 2;
        if (match.Success && int.TryParse(match.Groups[2].Value, out var last) && last >= 2)
            start = last + 1;
        if (string.IsNullOrWhiteSpace(root))
        {
            root = baseName;
            start = 2;
        }
        for (var suffix = start; suffix <= 9999; suffix++)
        {
            var candidate = $"{root} ({suffix})";
            if (!IsTaken(candidate)) return candidate;
        }
        return $"{root} ({Guid.NewGuid():N})";
    }

    /// <summary>Gom mọi tên mod hiện có trong database để kiểm tra trùng toàn cục.</summary>
    public static HashSet<string> CollectUsedModNames(LauncherDatabase db)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void AddAll(IEnumerable<ModItem> mods)
        {
            foreach (var mod in mods)
                if (!string.IsNullOrWhiteSpace(mod.Name)) names.Add(mod.Name.Trim());
        }
        foreach (var group in db.Characters.Values) AddAll(group.Mods);
        foreach (var group in db.Weapons.Values) AddAll(group.Mods);
        foreach (var group in db.Effects.Values) AddAll(group.Mods);
        AddAll(db.Unsorted);
        return names;
    }

    /// <summary>Làm sạch tên lấy từ file nén để dùng làm tên thư mục hợp lệ.</summary>
    private static string SafeModName(string name, string fallback)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        name = name.Trim().TrimEnd('.', ' ');
        return string.IsNullOrWhiteSpace(name) ? fallback : name;
    }
    public CreateEntityResult CreateCharacter(string dataPath, string category, string charName, string? iconPath)
    {
        try
        {
            var folder = Path.Combine(dataPath, Capitalize(category), charName);
            Directory.CreateDirectory(folder);
            if (!string.IsNullOrEmpty(iconPath) && File.Exists(iconPath))
            {
                var ext = Path.GetExtension(iconPath);
                var target = Path.Combine(folder, "avatar" + ext);
                File.Copy(iconPath, target, overwrite: true);
                return new CreateEntityResult(true, Folder: folder, Icon: target);
            }
            return new CreateEntityResult(true, Folder: folder, Icon: "");
        }
        catch (Exception ex)
        {
            return new CreateEntityResult(false, ex.Message);
        }
    }
    public record DeleteModResult(bool Success, string? Error = null);
    public DeleteModResult DeleteMod(string modFolder)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(modFolder))
                return new DeleteModResult(false, Loc.T("Không xác định được thư mục mod."));
            if (Directory.Exists(modFolder))
                Directory.Delete(modFolder, recursive: true);
            return new DeleteModResult(true);
        }
        catch (Exception ex)
        {
            return new DeleteModResult(false, ex.Message);
        }
    }
    public record MoveToTrashResult(bool Success, string? Error = null, string? TrashFolder = null);
    public static string GetTrashRoot()
    {
        var root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "HoYoLauncherModsWinUI", "Trash");
        Directory.CreateDirectory(root);
        return root;
    }
    public MoveToTrashResult MoveModToTrash(string modFolder)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(modFolder) || !Directory.Exists(modFolder))
                return new MoveToTrashResult(false, Loc.T("Không tìm thấy thư mục mod trên ổ đĩa."));
            var trashRoot = GetTrashRoot();
            var modName = Path.GetFileName(modFolder.TrimEnd(Path.DirectorySeparatorChar));
            var baseTarget = Path.Combine(trashRoot, $"{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}_{modName}");
            var target = baseTarget;
            var suffix = 1;
            while (Directory.Exists(target))
                target = $"{baseTarget}_{suffix++}";
            try
            {
                Directory.Move(modFolder, target);
            }
            catch (IOException)
            {
                CopyFolder(modFolder, target);
                Directory.Delete(modFolder, recursive: true);
            }
            return new MoveToTrashResult(true, TrashFolder: target);
        }
        catch (Exception ex)
        {
            return new MoveToTrashResult(false, ex.Message);
        }
    }
    public record RestoreResult(bool Success, string? Error = null, string? RestoredFolder = null);
    public RestoreResult RestoreFromTrash(string trashFolder, string originalFolder)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(trashFolder) || !Directory.Exists(trashFolder))
                return new RestoreResult(false, Loc.T("Không tìm thấy thư mục trong thùng rác."));
            if (string.IsNullOrWhiteSpace(originalFolder))
                return new RestoreResult(false, Loc.T("Không xác định được vị trí ban đầu của mod."));
            var parent = Path.GetDirectoryName(originalFolder.TrimEnd(Path.DirectorySeparatorChar));
            if (string.IsNullOrEmpty(parent))
                return new RestoreResult(false, Loc.T("Đường dẫn khôi phục không hợp lệ."));
            Directory.CreateDirectory(parent);
            var target = originalFolder;
            var suffix = 1;
            while (Directory.Exists(target))
            {
                target = $"{originalFolder}_restored{suffix}";
                suffix++;
            }
            try
            {
                Directory.Move(trashFolder, target);
            }
            catch (IOException)
            {
                CopyFolder(trashFolder, target);
                Directory.Delete(trashFolder, recursive: true);
            }
            return new RestoreResult(true, RestoredFolder: target);
        }
        catch (Exception ex)
        {
            return new RestoreResult(false, ex.Message);
        }
    }
    public DeleteModResult DeletePermanently(string trashFolder)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(trashFolder))
                return new DeleteModResult(false, Loc.T("Không xác định được thư mục trong thùng rác."));
            if (Directory.Exists(trashFolder))
                Directory.Delete(trashFolder, recursive: true);
            return new DeleteModResult(true);
        }
        catch (Exception ex)
        {
            return new DeleteModResult(false, ex.Message);
        }
    }
    public static string Capitalize(string category) => category switch
    {
        "characters" => "Characters",
        "weapons" => "Weapons",
        "effects" => "Effects",
        _ => category
    };
}
