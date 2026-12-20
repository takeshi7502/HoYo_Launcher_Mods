using System.Text.Json;

namespace GameBananaUpdaterPlugin;

/// <summary>
/// Một mod đã có trong datalauncher.json của launcher.
/// Dùng làm item cho ComboBox nên ToString() là text hiển thị.
/// </summary>
public sealed class LauncherModChoice
{
    public string Name { get; init; } = "";
    public string Folder { get; init; } = "";
    public string Category { get; init; } = "";
    public string Entity { get; init; } = "";
    public bool Enabled { get; init; }

    public override string ToString()
    {
        var where = Category switch
        {
            "characters" => string.IsNullOrWhiteSpace(Entity) ? "Nhân vật" : $"Nhân vật • {Entity}",
            "weapons" => string.IsNullOrWhiteSpace(Entity) ? "Vũ khí" : $"Vũ khí • {Entity}",
            "effects" => string.IsNullOrWhiteSpace(Entity) ? "Hiệu ứng" : $"Hiệu ứng • {Entity}",
            "unsorted" => "Chưa phân loại",
            _ => Category
        };
        return $"{Name}  —  {where}{(Enabled ? "" : "  (đang tắt)")}";
    }
}

/// <summary>
/// Đọc trực tiếp danh sách mod từ datalauncher.json. PluginDataPath là
/// &lt;DataPath&gt;\Plugins\&lt;plugin-id&gt;, chỉ cần đi ngược lên là thấy file DB.
/// </summary>
public static class LauncherModCatalog
{
    public static IReadOnlyList<LauncherModChoice> Load(string pluginDataPath)
    {
        var dataPath = FindDataPath(pluginDataPath);
        if (string.IsNullOrWhiteSpace(dataPath)) return Array.Empty<LauncherModChoice>();
        var dbPath = Path.Combine(dataPath, "datalauncher.json");
        if (!File.Exists(dbPath)) return Array.Empty<LauncherModChoice>();

        using var document = JsonDocument.Parse(File.ReadAllText(dbPath));
        var root = document.RootElement;
        var result = new List<LauncherModChoice>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var category in new[] { "characters", "weapons", "effects" })
        {
            if (!root.TryGetProperty(category, out var cat) || cat.ValueKind != JsonValueKind.Object) continue;
            foreach (var entityProp in cat.EnumerateObject())
            {
                if (!entityProp.Value.TryGetProperty("mods", out var mods) || mods.ValueKind != JsonValueKind.Array) continue;
                foreach (var mod in mods.EnumerateArray())
                    AddIfValid(result, seen, mod, category, entityProp.Name, dataPath);
            }
        }

        if (root.TryGetProperty("unsorted", out var unsorted) && unsorted.ValueKind == JsonValueKind.Array)
            foreach (var mod in unsorted.EnumerateArray())
                AddIfValid(result, seen, mod, "unsorted", "", dataPath);

        return result
            .OrderBy(m => m.Category, StringComparer.OrdinalIgnoreCase)
            .ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static void AddIfValid(List<LauncherModChoice> result, HashSet<string> seen,
        JsonElement mod, string category, string entity, string dataPath)
    {
        if (mod.ValueKind != JsonValueKind.Object) return;
        var name = ReadString(mod, "name");
        var folder = ReadString(mod, "folder");
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(folder)) return;
        if (!Directory.Exists(folder)) return;

        // Launcher thêm Macros/Plugins/Tools vào unsorted khi quét thư mục dữ liệu;
        // đây không phải mod, không nên đưa vào danh sách cập nhật.
        if (IsServiceFolder(folder, dataPath)) return;

        var key = Path.GetFullPath(folder);
        if (!seen.Add(key)) return;

        result.Add(new LauncherModChoice
        {
            Name = name,
            Folder = folder,
            Category = category,
            Entity = entity,
            Enabled = ReadBool(mod, "enabled")
        });
    }

    private static bool IsServiceFolder(string folder, string dataPath)
    {
        var full = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar);
        var root = Path.GetFullPath(dataPath).TrimEnd(Path.DirectorySeparatorChar);
        if (string.Equals(full, root, StringComparison.OrdinalIgnoreCase)) return true;
        var rel = Path.GetRelativePath(root, full);
        if (string.IsNullOrWhiteSpace(rel) || rel == "." || rel.StartsWith("..", StringComparison.Ordinal)) return true;
        var first = rel.Split(Path.DirectorySeparatorChar)[0];
        return first.Equals("Plugins", StringComparison.OrdinalIgnoreCase)
               || first.Equals("Macros", StringComparison.OrdinalIgnoreCase)
               || first.Equals("Tools", StringComparison.OrdinalIgnoreCase)
               || first.Equals("datalauncher", StringComparison.OrdinalIgnoreCase)
               || first.Equals("cache", StringComparison.OrdinalIgnoreCase);
    }

    public static string? FindDataPath(string pluginDataPath)
    {
        var dir = pluginDataPath;
        for (var i = 0; i < 5 && !string.IsNullOrWhiteSpace(dir); i++)
        {
            if (File.Exists(Path.Combine(dir, "datalauncher.json"))) return dir;
            dir = Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar));
        }
        return null;
    }

    private static string ReadString(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static bool ReadBool(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}
