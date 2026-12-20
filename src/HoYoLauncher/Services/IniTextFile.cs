using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace HoYoLauncherModsWinUI.Services;

public sealed class IniTextFile
{
    public string Text { get; private init; } = "";
    public Encoding BodyEncoding { get; private init; } = new UTF8Encoding(false);
    public byte[] Preamble { get; private init; } = Array.Empty<byte>();
    public string NewLine { get; private init; } = "\n";
    public bool EndsWithNewLine { get; private init; }

    public static IniTextFile Load(string path) => FromBytes(File.ReadAllBytes(path));

    public static IniTextFile FromBytes(byte[] bytes)
    {
        var preamble = Array.Empty<byte>();
        Encoding enc;
        int offset;
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            preamble = new byte[] { 0xEF, 0xBB, 0xBF };
            enc = new UTF8Encoding(false, true);
            offset = 3;
        }
        else if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            preamble = new byte[] { 0xFF, 0xFE };
            enc = new UnicodeEncoding(false, false, true);
            offset = 2;
        }
        else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            preamble = new byte[] { 0xFE, 0xFF };
            enc = new UnicodeEncoding(true, false, true);
            offset = 2;
        }
        else
        {
            enc = new UTF8Encoding(false, true);
            offset = 0;
        }
        string text;
        try
        {
            text = enc.GetString(bytes, offset, bytes.Length - offset);
        }
        catch (DecoderFallbackException)
        {
            enc = Encoding.Latin1;
            preamble = Array.Empty<byte>();
            offset = 0;
            text = enc.GetString(bytes, 0, bytes.Length);
        }
        return new IniTextFile
        {
            Text = text,
            BodyEncoding = enc,
            Preamble = preamble,
            NewLine = text.Contains("\r\n") ? "\r\n" : "\n",
            EndsWithNewLine = text.Length > 0 && text.EndsWith("\n")
        };
    }

    public byte[] ToBytes(string content)
    {
        var body = BodyEncoding.GetBytes(content);
        if (Preamble.Length == 0) return body;
        var result = new byte[Preamble.Length + body.Length];
        Buffer.BlockCopy(Preamble, 0, result, 0, Preamble.Length);
        Buffer.BlockCopy(body, 0, result, Preamble.Length, body.Length);
        return result;
    }

    public List<string> SplitLines()
    {
        var normalized = Text.Replace("\r\n", "\n");
        var lines = normalized.Split('\n').ToList();
        if (EndsWithNewLine && lines.Count > 0) lines.RemoveAt(lines.Count - 1);
        return lines;
    }

    public string JoinLines(IEnumerable<string> lines) =>
        string.Join(NewLine, lines) + (EndsWithNewLine ? NewLine : "");
}
