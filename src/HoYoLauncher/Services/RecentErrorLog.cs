using System;
using System.Collections.Generic;
using System.Linq;
namespace HoYoLauncherModsWinUI.Services;
public static class RecentErrorLog
{
    public const int MaxEntries = 50;
    public const int MaxMessageLength = 240;
    public sealed class Entry
    {
        public DateTime Time { get; init; }
        public string Source { get; init; } = "";
        public string Message { get; init; } = "";
    }
    private static readonly object Gate = new();
    private static readonly List<Entry> Items = new();
    public static event Action? Changed;
    public static void Add(string source, string message)
    {
        var clean = Clean(message);
        if (clean.Length == 0) return;
        var sourceClean = string.IsNullOrWhiteSpace(source) ? "Launcher" : source.Trim();
        var now = DateTime.Now;
        Action? changed = null;
        lock (Gate)
        {
            if (Items.Count > 0 &&
                string.Equals(Items[0].Source, sourceClean, StringComparison.Ordinal) &&
                string.Equals(Items[0].Message, clean, StringComparison.Ordinal))
            {
                Items[0] = new Entry { Time = now, Source = sourceClean, Message = clean };
            }
            else
            {
                Items.Insert(0, new Entry { Time = now, Source = sourceClean, Message = clean });
                if (Items.Count > MaxEntries) Items.RemoveRange(MaxEntries, Items.Count - MaxEntries);
            }
            changed = Changed;
        }
        changed?.Invoke();
    }
    public static IReadOnlyList<Entry> Snapshot()
    {
        lock (Gate) return Items.ToList();
    }
    private static string Clean(string? message)
    {
        if (string.IsNullOrWhiteSpace(message)) return "";
        var firstLine = message.Trim().Split('\n')[0].Trim().TrimEnd('\r');
        if (firstLine.Length > MaxMessageLength)
            firstLine = firstLine[..(MaxMessageLength - 1)] + "…";
        return firstLine;
    }
}
