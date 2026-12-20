using System;
using HoYoLauncherModsWinUI.Services;
using System.IO;
using System.Security.Cryptography;
using System.Text;
namespace HoYoLauncherModsWinUI.Services;
public class FamilyPathService
{
    private readonly SetupScanService _scan;
    private readonly string? _startDirectory;
    private SetupScanService.FamilyScanResult? _scanResult;
    public FamilyPathService(SetupScanService scan) : this(scan, null) { }
    public FamilyPathService(SetupScanService scan, string? startDirectory)
    {
        _scan = scan;
        _startDirectory = startDirectory;
    }
    public SetupScanService.FamilyScanResult Scan() =>
        _scanResult ??= _startDirectory == null
            ? _scan.FindFamilyScan()
            : _scan.FindFamilyScan(_startDirectory);
    public string? FamilyFolder => Scan().FamilyFolder;
    public SetupScanService.FamilyScanStatus Status => Scan().Status;
    public bool HasFamilyFolder => FamilyFolder != null;
    public string? ValidateProjectPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var family = FamilyFolder;
        if (family == null)
        {
            return Status == SetupScanService.FamilyScanStatus.ProjectAtDriveRoot
                ? "Toàn bộ file dự án đang đặt NGAY TRONG GỐC Ổ ĐĨA — không được chấp nhận. Hãy gom " +
                  "3DMigoto, Data Mods, System... vào chung 1 thư mục mẹ rồi chọn lại."
                : "Không tìm thấy thư mục mẹ của launcher (thư mục chứa 3DMigoto / Data Mods / " +
                  "System.bat...) nên đường dẫn dự án chưa được chấp nhận.";
        }
        string full;
        try { full = Path.GetFullPath(path.Trim()); }
        catch { return Loc.Tf("Đường dẫn không hợp lệ: {0}", path); }
        return IsInsideFolder(full, family)
            ? null
            : Loc.Tf("Đường dẫn phải nằm TRONG thư mục mẹ \"{0}\" — đường dẫn ngoài thư mục mẹ ", family) +
              Loc.Tf("không được chấp nhận: {0}", full);
    }
    public bool IsProjectPathAllowed(string? path) => ValidateProjectPath(path) == null;
    public static bool IsInsideFolder(string? path, string? folder)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(folder)) return false;
        string p, f;
        try
        {
            p = Normalize(path);
            f = Normalize(folder);
        }
        catch { return false; }
        if (string.Equals(p, f, StringComparison.OrdinalIgnoreCase)) return true;
        var prefix = f.EndsWith(Path.DirectorySeparatorChar) ? f : f + Path.DirectorySeparatorChar;
        return p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }
    private static string Normalize(string path) =>
        Path.GetFullPath(path.Trim()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    public static string StableKey(string folder)
    {
        string canonical;
        try
        {
            canonical = Normalize(folder).ToLowerInvariant();
        }
        catch
        {
            canonical = (folder ?? "").Trim().ToLowerInvariant();
        }
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        var sb = new StringBuilder(bytes.Length * 2);
        foreach (var b in bytes) sb.Append(b.ToString("x2"));
        return sb.ToString();
    }
    public string DescribeScope()
    {
        var family = FamilyFolder;
        if (family != null) return Loc.Tf("Thư mục mẹ: {0}", family);
        return Status == SetupScanService.FamilyScanStatus.ProjectAtDriveRoot
            ? "⚠️ Dự án đang đặt NGAY TRONG GỐC Ổ ĐĨA — mọi file dự án phải nằm trong 1 thư mục mẹ."
            : "⚠️ Không tìm thấy thư mục mẹ của launcher — đường dẫn dự án chưa được chấp nhận.";
    }
}
