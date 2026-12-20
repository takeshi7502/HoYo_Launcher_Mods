using System.IO;
using System.IO.Compression;

namespace AutoSkipStoryV2Plugin;

/// <summary>
/// PNG tối giản không cần thư viện ngoài: ghi grayscale (template) và RGBA (ảnh lỗi),
/// đọc lại grayscale 8-bit do chính plugin ghi ra. Dùng ZLibStream có sẵn trong .NET 8.
/// </summary>
internal static class PngIO
{
    private static readonly uint[] CrcTable = BuildCrcTable();

    public static void SaveGray(string path, byte[] gray, int width, int height) =>
        Save(path, gray, width, height, colorType: 0);

    public static void SaveBgra(string path, byte[] bgra, int width, int height)
    {
        var rgba = new byte[width * height * 4];
        for (var i = 0; i < width * height; i++)
        {
            var s = i * 4;
            rgba[s] = bgra[s + 2];      // R
            rgba[s + 1] = bgra[s + 1];  // G
            rgba[s + 2] = bgra[s];      // B
            rgba[s + 3] = 255;          // A
        }
        Save(path, rgba, width, height, colorType: 6);
    }

    /// <summary>Đọc PNG grayscale 8-bit do plugin ghi. Trả null nếu định dạng khác.</summary>
    public static byte[]? LoadGray(string path, out int width, out int height)
    {
        width = height = 0;
        try
        {
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length < 33) return null;
            var sig = new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 };
            for (var i = 0; i < sig.Length; i++) if (bytes[i] != sig[i]) return null;

            var pos = 8;
            byte[]? idat = null;
            while (pos + 12 <= bytes.Length)
            {
                var length = ReadInt(bytes, pos);
                var type = System.Text.Encoding.ASCII.GetString(bytes, pos + 4, 4);
                if (type == "IHDR")
                {
                    width = ReadInt(bytes, pos + 8);
                    height = ReadInt(bytes, pos + 12);
                    if (bytes[pos + 16] != 8 || bytes[pos + 17] != 0) return null;
                }
                else if (type == "IDAT")
                {
                    var part = new byte[length];
                    Array.Copy(bytes, pos + 8, part, 0, length);
                    idat = idat is null ? part : Concat(idat, part);
                }
                else if (type == "IEND") break;
                pos += 12 + length;
            }
            if (idat is null || width <= 0 || height <= 0) return null;

            using var ms = new MemoryStream(idat);
            using var z = new ZLibStream(ms, CompressionMode.Decompress);
            var raw = new byte[(width + 1) * height]; // mỗi hàng có 1 byte filter
            var read = 0;
            while (read < raw.Length)
            {
                var n = z.Read(raw, read, raw.Length - read);
                if (n == 0) break;
                read += n;
            }
            if (read != raw.Length) return null;

            // Plugin luôn ghi filter 0 (None) cho mỗi hàng.
            var result = new byte[width * height];
            for (var y = 0; y < height; y++)
                Array.Copy(raw, y * (width + 1) + 1, result, y * width, width);
            return result;
        }
        catch (Exception)
        {
            width = height = 0;
            return null;
        }
    }

    private static void Save(string path, byte[] pixels, int width, int height, byte colorType)
    {
        var channels = colorType == 0 ? 1 : 4;
        var stride = width * channels;
        var raw = new byte[(stride + 1) * height];
        for (var y = 0; y < height; y++)
        {
            raw[y * (stride + 1)] = 0; // None filter
            Array.Copy(pixels, y * stride, raw, y * (stride + 1) + 1, stride);
        }

        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        using var fs = File.Create(path);
        fs.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var ihdr = new byte[13];
        WriteInt(ihdr, 0, width);
        WriteInt(ihdr, 4, height);
        ihdr[8] = 8;
        ihdr[9] = colorType;
        WriteChunk(fs, "IHDR", ihdr);

        using (var zms = new MemoryStream())
        {
            using (var z = new ZLibStream(zms, CompressionLevel.Optimal, leaveOpen: true))
                z.Write(raw);
            WriteChunk(fs, "IDAT", zms.ToArray());
        }
        WriteChunk(fs, "IEND", Array.Empty<byte>());
    }

    private static void WriteChunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4];
        WriteInt(len, 0, data.Length);
        s.Write(len);
        var tag = System.Text.Encoding.ASCII.GetBytes(type);
        s.Write(tag);
        s.Write(data);
        var crcData = new byte[tag.Length + data.Length];
        Array.Copy(tag, 0, crcData, 0, tag.Length);
        Array.Copy(data, 0, crcData, tag.Length, data.Length);
        var crc = Crc32(crcData, 0, crcData.Length);
        var crcBytes = new byte[4];
        WriteInt(crcBytes, 0, unchecked((int)crc));
        s.Write(crcBytes);
    }

    private static uint Crc32(byte[] data, int offset, int length)
    {
        var crc = 0xFFFFFFFFu;
        for (var i = offset; i < offset + length; i++)
            crc = CrcTable[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
        return crc ^ 0xFFFFFFFFu;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            var c = i;
            for (var k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[i] = c;
        }
        return table;
    }

    private static int ReadInt(byte[] b, int offset) =>
        (b[offset] << 24) | (b[offset + 1] << 16) | (b[offset + 2] << 8) | b[offset + 3];

    private static void WriteInt(byte[] b, int offset, int value)
    {
        b[offset] = (byte)(value >> 24);
        b[offset + 1] = (byte)(value >> 16);
        b[offset + 2] = (byte)(value >> 8);
        b[offset + 3] = (byte)value;
    }

    private static byte[] Concat(byte[] a, byte[] b)
    {
        var result = new byte[a.Length + b.Length];
        Array.Copy(a, result, a.Length);
        Array.Copy(b, 0, result, a.Length, b.Length);
        return result;
    }
}
