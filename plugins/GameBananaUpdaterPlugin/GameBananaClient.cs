using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GameBananaUpdaterPlugin;

public sealed record GameBananaFile(
    string Id,
    string FileName,
    string Version,
    string DownloadUrl,
    string Md5,
    long DateAdded);

public sealed record GameBananaInfo(string Name, List<GameBananaFile> Files)
{
    public GameBananaFile? Latest => Files.MaxBy(f => f.DateAdded);
}

public static class GameBananaClient
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        // Một số mod GameBanana nặng ~100MB và tốc độ cache có thể rất chậm.
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("HoYoLauncherMods-GameBananaUpdater/1.0");
        return client;
    }

    public static bool TryParseModId(string url, out string modId, out string? fileId)
    {
        modId = "";
        fileId = null;
        if (string.IsNullOrWhiteSpace(url)) return false;

        var mod = Regex.Match(url, @"gamebanana\.com/mods/(?:download/)?(\d+)", RegexOptions.IgnoreCase);
        if (!mod.Success) return false;
        modId = mod.Groups[1].Value;

        var file = Regex.Match(url, @"FileInfo_(\d+)", RegexOptions.IgnoreCase);
        if (file.Success) fileId = file.Groups[1].Value;
        return true;
    }

    public static async Task<GameBananaInfo> GetInfoAsync(string url)
    {
        if (!TryParseModId(url, out var modId, out _))
            throw new InvalidOperationException("Link GameBanana không hợp lệ. Ví dụ: https://gamebanana.com/mods/download/434773#FileInfo_1876199");

        var api = "https://api.gamebanana.com/Core/Item/Data"
                  + $"?itemtype=Mod&itemid={modId}"
                  + "&fields=name%2Cmdate%2Cudate%2CFiles().aFiles()%2CUrl().sDownloadUrl()"
                  + "&return_keys=1&format=json_min";

        using var response = await Http.GetAsync(api);
        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;

        var name = root.TryGetProperty("name", out var nameEl) ? nameEl.GetString() ?? "" : "";
        var files = new List<GameBananaFile>();

        if (root.TryGetProperty("Files().aFiles()", out var filesEl) &&
            filesEl.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in filesEl.EnumerateObject())
            {
                var value = property.Value;
                if (value.ValueKind != JsonValueKind.Object) continue;

                // Bỏ các file cũ đã bị tác giả/archive — chỉ lấy file còn active.
                if (value.TryGetProperty("_bIsArchived", out var archived) &&
                    archived.ValueKind == JsonValueKind.True) continue;

                var id = GetString(value, "_idRow", property.Name);
                var fileName = GetString(value, "_sFile", $"file_{id}.zip");
                var version = GetString(value, "_sVersion", "");
                if (string.IsNullOrWhiteSpace(version)) version = fileName;
                var download = GetString(value, "_sDownloadUrl", $"https://gamebanana.com/dl/{id}");
                var md5 = GetString(value, "_sMd5Checksum", "");
                var date = value.TryGetProperty("_tsDateAdded", out var dateEl) && dateEl.TryGetInt64(out var ts)
                    ? ts : 0;
                files.Add(new GameBananaFile(id, fileName, version, download, md5, date));
            }
        }

        if (files.Count == 0)
            throw new InvalidOperationException("GameBanana không trả về file nào còn hoạt động cho mod này.");

        return new GameBananaInfo(name, files);
    }

    public static async Task<string> DownloadAsync(GameBananaFile file, string tempDir)
    {
        Directory.CreateDirectory(tempDir);
        var safeName = Path.GetFileName(file.FileName.Replace('/', '_').Replace('\\', '_'));
        if (string.IsNullOrWhiteSpace(safeName)) safeName = $"gb_{file.Id}.zip";
        var target = Path.Combine(tempDir, safeName);

        using var response = await Http.GetAsync(file.DownloadUrl, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();
        await using (var source = await response.Content.ReadAsStreamAsync())
        await using (var output = File.Create(target))
            await source.CopyToAsync(output);

        if (!string.IsNullOrWhiteSpace(file.Md5))
        {
            var actual = Md5OfFile(target);
            if (!string.Equals(actual, file.Md5, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"File tải về không khớp MD5 ({actual} ≠ {file.Md5}).");
        }
        return target;
    }

    private static string Md5OfFile(string path)
    {
        using var md5 = MD5.Create();
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(md5.ComputeHash(stream)).ToLowerInvariant();
    }

    private static string GetString(JsonElement element, string name, string fallback)
    {
        if (!element.TryGetProperty(name, out var value)) return fallback;
        if (value.ValueKind == JsonValueKind.String) return value.GetString() ?? fallback;
        if (value.ValueKind == JsonValueKind.Number) return value.GetRawText();
        return fallback;
    }
}
