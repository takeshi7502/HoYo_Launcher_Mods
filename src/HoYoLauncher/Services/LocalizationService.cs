using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HoYoLauncherModsWinUI.Services;

public enum AppLanguage
{
    Vi = 0,
    En = 1,
    Zh = 2,
    Ja = 3,
    Ko = 4
}

public static class Loc
{
    private static readonly string[] Codes = { "vi", "en", "zh", "ja", "ko" };
    private static readonly object Gate = new();
    private static Dictionary<string, string[]> _map = new(StringComparer.Ordinal);
    private static bool _loaded;

    public static AppLanguage Current { get; private set; } = AppLanguage.Vi;

    public static event EventHandler? LanguageChanged;

    public static string CodeOf(AppLanguage language)
    {
        var index = (int)language;
        return index >= 0 && index < Codes.Length ? Codes[index] : Codes[0];
    }

    public static AppLanguage Parse(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return AppLanguage.Vi;
        var value = code.Trim().ToLowerInvariant();
        if (value.StartsWith("zh", StringComparison.Ordinal)) return AppLanguage.Zh;
        if (value.StartsWith("ja", StringComparison.Ordinal)) return AppLanguage.Ja;
        if (value.StartsWith("ko", StringComparison.Ordinal)) return AppLanguage.Ko;
        if (value.StartsWith("en", StringComparison.Ordinal)) return AppLanguage.En;
        if (value.StartsWith("vi", StringComparison.Ordinal)) return AppLanguage.Vi;
        for (var i = 0; i < Codes.Length; i++)
        {
            if (string.Equals(Codes[i], value, StringComparison.Ordinal)) return (AppLanguage)i;
        }
        return AppLanguage.Vi;
    }

    public static string DisplayName(AppLanguage language) => language switch
    {
        AppLanguage.En => "English",
        AppLanguage.Zh => "简体中文",
        AppLanguage.Ja => "日本語",
        AppLanguage.Ko => "한국어",
        _ => "Tiếng Việt"
    };

    public static void Initialize(string? code)
    {
        EnsureLoaded();
        Current = Parse(code);
    }

    public static void SetLanguage(AppLanguage language)
    {
        if (Current == language) return;
        Current = language;
        LanguageChanged?.Invoke(null, EventArgs.Empty);
    }

    public static string T(string source)
    {
        if (string.IsNullOrEmpty(source)) return source;
        var language = Current;
        if (language == AppLanguage.Vi) return source;
        EnsureLoaded();
        var index = (int)language - 1;
        if (index < 0 || index >= 4) return source;
        if (_map.TryGetValue(source, out var values) && index < values.Length)
        {
            var translated = values[index];
            if (!string.IsNullOrEmpty(translated)) return translated;
        }
        return source;
    }

    public static string TIn(string source, AppLanguage language)
    {
        if (string.IsNullOrEmpty(source)) return source;
        if (language == AppLanguage.Vi) return source;
        EnsureLoaded();
        var index = (int)language - 1;
        if (index < 0 || index >= 4) return source;
        if (_map.TryGetValue(source, out var values) && index < values.Length)
        {
            var translated = values[index];
            if (!string.IsNullOrEmpty(translated)) return translated;
        }
        return source;
    }

    private static readonly Dictionary<string, Regex> TemplateRegexCache = new(StringComparer.Ordinal);

    private static Regex TemplateRegex(string template)
    {
        if (TemplateRegexCache.TryGetValue(template, out var cached)) return cached;
        var pattern = new StringBuilder("^");
        var i = 0;
        while (i < template.Length)
        {
            if (template[i] == '{')
            {
                var close = template.IndexOf('}', i + 1);
                if (close > i)
                {
                    pattern.Append("(.+?)");
                    i = close + 1;
                    continue;
                }
            }
            pattern.Append(Regex.Escape(template[i].ToString()));
            i++;
        }
        pattern.Append('$');
        var regex = new Regex(pattern.ToString(), RegexOptions.CultureInvariant);
        TemplateRegexCache[template] = regex;
        return regex;
    }

    /// <summary>
    /// Translates a string that may already have been formatted and persisted
    /// (e.g. "Nhập 0/3 mã vừa rồi."). Exact keys are handled first; then known
    /// templates with placeholders are matched and re-formatted for the current
    /// language. Used for stored result/log text shown in the UI.
    /// </summary>
    public static string TDynamic(string source)
    {
        if (string.IsNullOrEmpty(source)) return source;
        if (Current == AppLanguage.Vi) return source;
        var direct = T(source);
        if (!string.Equals(direct, source, StringComparison.Ordinal)) return direct;
        EnsureLoaded();
        var index = (int)Current - 1;
        if (index < 0 || index >= 4) return source;
        foreach (var pair in _map)
        {
            var key = pair.Key;
            if (key.IndexOf('{') < 0 || index >= pair.Value.Length) continue;
            var translated = pair.Value[index];
            if (string.IsNullOrEmpty(translated)) continue;
            var match = TemplateRegex(key).Match(source);
            if (!match.Success) continue;
            var args = new object[match.Groups.Count - 1];
            for (var g = 1; g < match.Groups.Count; g++) args[g - 1] = match.Groups[g].Value;
            try { return string.Format(CultureInfo.CurrentCulture, translated, args); }
            catch (FormatException) { }
        }
        return source;
    }

    public static string Tf(string source, params object?[] args)
    {
        var template = T(source);
        if (args.Length == 0) return template;
        try { return string.Format(CultureInfo.CurrentCulture, template, args); }
        catch (FormatException) { return template; }
    }

    /// <summary>
    /// Every known key resolved for the given language (falls back to the Vietnamese
    /// source when a translation is missing). Used to build the XAML ResourceDictionary
    /// so that {StaticResource 'key'} can never fail to resolve.
    /// </summary>
    public static IEnumerable<KeyValuePair<string, string>> AllStrings(AppLanguage language)
    {
        EnsureLoaded();
        var index = (int)language - 1;
        var translate = language != AppLanguage.Vi && index >= 0 && index < 4;
        foreach (var pair in _map)
        {
            var text = pair.Key;
            if (translate && index < pair.Value.Length)
            {
                var translated = pair.Value[index];
                if (!string.IsNullOrEmpty(translated)) text = translated;
            }
            yield return new KeyValuePair<string, string>(pair.Key, text);
        }
    }

    public static bool HasKey(string source)
    {
        EnsureLoaded();
        return !string.IsNullOrEmpty(source) && _map.ContainsKey(source);
    }

    public static int KeyCount
    {
        get { EnsureLoaded(); return _map.Count; }
    }

    private static void EnsureLoaded()
    {
        if (_loaded) return;
        lock (Gate)
        {
            if (_loaded) return;
            _loaded = true;
            var text = ReadFromDisk() ?? ReadEmbedded();
            if (string.IsNullOrEmpty(text)) return;
            try
            {
                using var document = JsonDocument.Parse(text, new JsonDocumentOptions
                {
                    AllowTrailingCommas = true,
                    CommentHandling = JsonCommentHandling.Skip
                });
                if (!document.RootElement.TryGetProperty("map", out var map) ||
                    map.ValueKind != JsonValueKind.Object)
                {
                    return;
                }
                var parsed = new Dictionary<string, string[]>(StringComparer.Ordinal);
                foreach (var entry in map.EnumerateObject())
                {
                    if (entry.Value.ValueKind != JsonValueKind.Array) continue;
                    var values = new string[4];
                    var index = 0;
                    foreach (var item in entry.Value.EnumerateArray())
                    {
                        if (index >= 4) break;
                        values[index++] = item.ValueKind == JsonValueKind.String
                            ? item.GetString() ?? ""
                            : "";
                    }
                    parsed[entry.Name] = values;
                }
                _map = parsed;
            }
            catch (JsonException ex)
            {
                DiagnosticsLog.Append("Loc.Load", ex);
            }
        }
    }

    private static string? ReadFromDisk()
    {
        foreach (var path in CandidatePaths())
        {
            try
            {
                if (File.Exists(path)) return File.ReadAllText(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                DiagnosticsLog.Append("Loc.ReadFromDisk", ex);
            }
        }
        return null;
    }

    private static List<string> CandidatePaths()
    {
        var baseDirectory = AppContext.BaseDirectory;
        var paths = new List<string>
        {
            Path.Combine(baseDirectory, "i18n", "strings.json"),
            Path.Combine(baseDirectory, "Resources", "i18n", "strings.json")
        };
        try
        {
            var probe = new DirectoryInfo(baseDirectory);
            for (var depth = 0; depth < 6 && probe is not null; depth++)
            {
                var srcCandidate = Path.Combine(probe.FullName, "src", "HoYoLauncher", "i18n", "strings.json");
                if (File.Exists(srcCandidate) && !paths.Contains(srcCandidate)) paths.Add(srcCandidate);
                var candidate = Path.Combine(probe.FullName, "System", "Resources", "i18n", "strings.json");
                if (File.Exists(candidate) && !paths.Contains(candidate)) paths.Add(candidate);
                probe = probe.Parent;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            DiagnosticsLog.Append("Loc.CandidatePaths", ex);
        }
        return paths;
    }

    private static string? ReadEmbedded()
    {
        try
        {
            var assembly = Assembly.GetExecutingAssembly();
            foreach (var name in assembly.GetManifestResourceNames())
            {
                if (!name.EndsWith("i18n.strings.json", StringComparison.OrdinalIgnoreCase)) continue;
                using var stream = assembly.GetManifestResourceStream(name);
                if (stream is null) continue;
                using var reader = new StreamReader(stream);
                return reader.ReadToEnd();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            DiagnosticsLog.Append("Loc.ReadEmbedded", ex);
        }
        return null;
    }
}
