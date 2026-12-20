namespace AlyaPet;

/// <summary>Cờ chẩn đoán, chỉ dùng khi tự kiểm thử (không bật trong bản chạy thật).</summary>
public static class PetDebug
{
    /// <summary>Cửa sổ đặc + nền hồng để GDI chụp được, dùng để kiểm tra vẽ OpenGL.</summary>
    public static bool OpaqueTest { get; set; }

    /// <summary>Đường dẫn file raw (w,h,RGBA) để ghi pixel thẳng từ framebuffer.</summary>
    public static string? SnapshotPath { get; set; }

    /// <summary>
    /// Khung thứ mấy thì chụp <see cref="SnapshotPath"/>. Mặc định 30.
    /// </summary>
    public static int SnapshotFrame { get; set; } = 30;

    /// <summary>
    /// File raw thứ hai, chụp ở khung <see cref="SnapshotLateFrame"/>.
    /// Dùng để kiểm chứng nhân vật có chuyển động (đung đưa) hay đứng im:
    /// hai ảnh cách nhau ~2 giây phải khác nhau.
    /// </summary>
    public static string? SnapshotPathLate { get; set; }

    public static int SnapshotLateFrame { get; set; } = 150;

    /// <summary>
    /// Tham so bi ep gia tri co dinh moi khung (id -> value). Dung de kiem tra
    /// model co thuc su rig tham so do hay khong: ep hai gia tri khac nhau ma anh
    /// giong het nhau thi tham so do khong gan vao part nao.
    /// </summary>
    public static readonly System.Collections.Generic.Dictionary<string, float> ForcedParams = new();
}
