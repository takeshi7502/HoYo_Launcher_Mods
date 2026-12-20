using System;
using System.IO;
using System.Text;

namespace AlyaPet;

/// <summary>
/// Ghi nhat ky cho pet.
///
/// <para>KHONG duoc dung <c>Console.WriteLine</c> lam callback cho Cubism Core:
/// khi pet chay duoi launcher (WinUI) thi stdout co the khong hop le,
/// <c>Console.WriteLine</c> nem <see cref="UnauthorizedAccessException"/>,
/// exception do lan nguoc qua ranh giong native (reverse P/Invoke) va lam
/// <c>csmReviveMocInPlace</c> treo vinh vien (hang ket).</para>
///
/// <para>Do vay moi noi bat buoc deu di qua file <c>AlyaPet.log</c> canh file exe,
/// moi ham ghi deu boc try/catch de khong bao gio nem exception ra ngoai.</para>
/// </summary>
public static class PetLog
{
    static readonly object _gate = new();
    static StreamWriter? _writer;
    static string? _path;

    /// <summary>Bat ghi log vao file canh file exe (goi 1 lan luc khoi dong).</summary>
    public static void Init(string? path = null)
    {
        lock (_gate)
        {
            try
            {
                _path = path ?? Path.Combine(AppContext.BaseDirectory, "AlyaPet.log");
                var dir = Path.GetDirectoryName(_path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                // FileShare.ReadWrite: launcher / cong cu chan doan doc cung duoc.
                var stream = new FileStream(_path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
                _writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
            }
            catch
            {
                _writer = null;
            }
        }
    }

    /// <summary>Ghi 1 dong. Khong bao gio nem exception.</summary>
    public static void Write(string message)
    {
        lock (_gate)
        {
            try
            {
                if (_writer is not null)
                {
                    _writer.WriteLine(message);
                    return;
                }
            }
            catch
            {
                // Bo qua: ghi log khong duoc lam pet chet.
            }
        }

        // Console chi la fallback. WinExe khong co console -> bo qua loi.
        try { Console.WriteLine(message); }
        catch { }
    }

    /// <summary>Ghi 1 dong co dau thoi gian.</summary>
    public static void Info(string message)
        => Write($"[{DateTime.Now:HH:mm:ss.fff}] {message}");

    /// <summary>Duong dan file log hien tai (null neu khong ghi duoc).</summary>
    public static string? LogPath => _path;
}
