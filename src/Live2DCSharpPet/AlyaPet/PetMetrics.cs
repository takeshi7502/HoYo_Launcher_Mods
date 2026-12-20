namespace AlyaPet;

/// <summary>
/// Hop bao cua *phan alpha nhin thay* cua nhan vat, do tu framebuffer, tinh theo
/// toa do clip space cua cua so (-1..1).
///
/// <para><b>Vi sao can:</b> cua so luon rong hon nhan vat (model khong lap day het
/// khung), nen dat <c>PositionXPercent = 100</c> chi lam sat le *cua so* - nhan vat
/// van con mot khoang trong ben trong. Muon nhan vat sat le man hinh thi phai dich
/// ca cua so ra ngoai dung bang khoang trong do.</para>
///
/// <para><b>Vi sao khong dich model trong ma tran:</b> <c>ModelMatrix</c> con bi
/// nhan voi projection cua SDK, nen 1 don vi dich trong ma tran khong tuong ung
/// 1 pixel. Do lech pixel thi do truc tiep tu framebuffer (o day) va dich cua so
/// (don vi pixel that) - chinh xac tuyet doi, khong phu thuoc projection.</para>
/// </summary>
public static class PetMetrics
{
    public static bool HasBox { get; private set; }

    /// <summary>Mep trai/phai/tren/duoi cua nhan vat trong clip space (-1..1).</summary>
    public static float X0 { get; private set; } = -1f;
    public static float X1 { get; private set; } = 1f;
    public static float Y0 { get; private set; } = -1f;   // -1 = day cua so
    public static float Y1 { get; private set; } = 1f;

    /// <summary>Gop mau do duoc (lay hop lon nhat qua vai chu ky tho).</summary>
    public static void AddSample(float x0, float x1, float y0, float y1)
    {
        if (!(x1 > x0) || !(y1 > y0)) return;
        if (!HasBox)
        {
            X0 = x0; X1 = x1; Y0 = y0; Y1 = y1; HasBox = true;
            return;
        }
        if (x0 < X0) X0 = x0;
        if (x1 > X1) X1 = x1;
        if (y0 < Y0) Y0 = y0;
        if (y1 > Y1) Y1 = y1;
    }

    /// <summary>Xoa so do (dung khi doi model).</summary>
    public static void Reset()
    {
        HasBox = false; X0 = Y0 = -1f; X1 = Y1 = 1f;
    }
}
