using System;
using System.Collections.Generic;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace HoYoLauncherModsWinUI.Services;

/// <summary>
/// Áp cỡ chữ 115% và độ đậm +1 bậc cho TOÀN BỘ launcher — CỐ ĐỊNH TRONG MÃ.
///
/// Tính năng chỉnh cỡ chữ / độ đậm trong Cài đặt đã bị gỡ bỏ theo yêu cầu: hai
/// hằng <see cref="Scale"/> và <see cref="WeightOffset"/> là nguồn DUY NHẤT, không
/// còn đọc devsettings.json, không còn slider, không còn nút "Đặt lại mặc định".
///
/// Vì sao vẫn phải đi bằng code thay vì khai báo XAML: trong app có hơn 200 chỗ
/// đặt <c>FontSize</c> cứng (12, 12.5, 13, 14…) và mỗi control có style riêng
/// trong <c>LiquidGlass.xaml</c>. Sửa tay từng chỗ thì vừa nhiều vừa dễ sót. Ở
/// đây ta duyệt cây visual của từng cửa sổ, nhân <c>FontSize</c> với hệ số rồi
/// cộng thêm độ đậm.
///
/// Năm điểm then chốt — mỗi điểm là một lỗi đã mắc phải và phải tránh:
///
/// 1. <b>KHÔNG nghe SizeChanged.</b> Đổi FontSize làm layout đổi → SizeChanged phát
///    sinh → gọi Apply() lại → đổi FontSize… → app treo (đã xảy ra thật).
///    Sự kiện này không dùng để scale lại.
///
/// 2. <b>KHÔNG hook Loaded đệ quy.</b> Mỗi phần tử tự hook Loaded và trong handler
///    gọi Apply() → càng nhiều phần tử càng nhiều handler → app treo (đã xảy ra).
///
/// 3. <b>Duyệt cây KHÔNG lặp lại.</b> Con của Panel/ContentControl/Border đã nằm
///    trong cây visual → duyệt cả hai nguồn là mỗi nhánh bị đi 2 lần, cây sâu vài
///    tầng thì số lần duyệt bị nhân lên theo cấp số (2ⁿ). Phải có tập "đã thăm".
///
/// 4. <b>Hai pha: chụp gốc rồi mới scale.</b> Nếu scale luôn theo thứ tự duyệt, phần
///    tử kế thừa cỡ chữ từ cha đã bị scale sẽ bị nhân lần nữa (13 → 14.3 → 15.7).
///
/// 5. <b>Cỡ chữ GỐC phải lấy từ nguồn KHÔNG BAO GIỜ bị scale</b> — tức giá trị đặt
///    trực tiếp trong XAML, hoặc giá trị trong Style, hoặc mặc định của control.
///    Lấy "giá trị hiện tại" là sai khi phần tử sinh ra SAU lần scale đầu (giá trị
///    đó đã là giá trị đã nhân) → nhân dồn vô hạn.
/// </summary>
public static class FontScaleService
{
    /// <summary>
    /// Đánh dấu một cây UI NGOÀI launcher (tab của plugin) — tuyệt đối không
    /// áp cỡ chữ 115% / độ đậm +100 của launcher lên UI bên thứ ba: plugin tự
    /// thiết kế ở cỡ 100%, bị ép to làm nhãn trong thẻ thống kê bị cắt chữ.
    /// </summary>
    private static readonly DependencyProperty SkipFontScaleProperty =
        DependencyProperty.RegisterAttached(
            "SkipFontScale",
            typeof(bool),
            typeof(FontScaleService),
            new PropertyMetadata(false));

    /// <summary>Cỡ chữ GỐC của phần tử (trước khi scale). NaN = chưa ghi nhận.</summary>
    private static readonly DependencyProperty BaseFontSizeProperty =
        DependencyProperty.RegisterAttached(
            "BaseFontSize",
            typeof(double),
            typeof(FontScaleService),
            new PropertyMetadata(double.NaN));

    /// <summary>FontWeight GỐC của phần tử (trước khi tăng độ đậm).</summary>
    private static readonly DependencyProperty BaseFontWeightProperty =
        DependencyProperty.RegisterAttached(
            "BaseFontWeight",
            typeof(int),
            typeof(FontScaleService),
            new PropertyMetadata(int.MinValue));

    private static readonly List<FrameworkElement> Windows = new();
    private static readonly List<Frame> WatchedFrames = new();
    private static bool _applying;

    /// <summary>Sự kiện phát ra sau khi cỡ chữ/độ đậm được áp dụng lại.</summary>
    public static event Action? Applied;

    /// <summary>
    /// CỠ CHỮ CỐ ĐỊNH: 115%. Muốn đổi thì sửa đúng hằng này — không còn chỗ chỉnh
    /// trong giao diện và không đọc từ devsettings.json nữa.
    /// </summary>
    public const double Scale = 1.15;

    /// <summary>
    /// ĐỘ ĐẬM CỐ ĐỊNH: đậm hơn thiết kế gốc 1 bậc = +100 trong thang FontWeight.
    /// 0 = giữ nguyên; mỗi ±100 là một bậc. ApplyFontWeight kẹp kết quả 100–900.
    /// </summary>
    public const int WeightOffset = 100;

    /// <summary>Đăng ký một cửa sổ để áp dụng cỡ chữ cho toàn bộ nội dung bên trong.</summary>
    public static void RegisterWindow(FrameworkElement? root)
    {
        if (root is null) return;
        if (!Windows.Contains(root))
        {
            Windows.Add(root);
            // Loaded của cửa sổ: nội dung bên trong đã dựng xong → scale một lần.
            // KHÔNG scale ngay ở đây: lúc constructor chạy cây visual còn chưa đầy đủ,
            // và việc đổi FontSize giữa lúc dựng XAML có thể gây treo.
            root.Loaded += (_, _) => Apply();
        }
    }

    /// <summary>
    /// Đăng ký Frame để mỗi lần điều hướng sang trang mới, trang đó được scale
    /// lại (phần tử mới sinh ra chưa từng đi qua lần scale trước).
    /// </summary>
    public static void RegisterFrame(Frame? frame)
    {
        if (frame is null) return;
        if (WatchedFrames.Contains(frame)) return;
        WatchedFrames.Add(frame);
        frame.Navigated += (_, _) => ScheduleApply();
    }

    /// <summary>Timer dùng chung cho mọi lần hẹn scale (debounce).</summary>
    private static DispatcherQueueTimer? _applyTimer;
    private static DispatcherQueue? _applyTimerQueue;

    /// <summary>
    /// Trang chính đang hiển thị (do <c>MainWindow.AttachPage</c> cập nhật).
    ///
    /// Vì sao cần: với tuỳ chọn "Số tab giữ trong RAM = 16", mọi trang đã mở VẪN
    /// nằm trong <c>ContentFrame.Children</c> dù <c>Visibility=Collapsed</c> — tức
    /// vẫn thuộc cây visual. <see cref="Apply()"/> toàn cục vì thế phải đi qua
    /// 441 → 2.529 → 9.382 phần tử và tốn 84 → 155 → 594 ms SAU MỖI LẦN BẤM TAB
    /// (đo được trong crash.log). Đó là cú giật người dùng cảm nhận, không phải do
    /// 16 tab được nạp lúc khởi động.
    ///
    /// Lượt scale theo điều hướng giờ chỉ duyệt cây trang đang mở; Apply() toàn
    /// cục vẫn chạy ở <c>Loaded</c> của mỗi cửa sổ (RegisterWindow) nên khung cửa
    /// sổ / sidebar vẫn được scale đầy đủ.
    /// </summary>
    private static FrameworkElement? _currentPage;

    /// <summary>Đăng ký trang đang hiển thị để lượt scale định kỳ đi đúng chỗ.</summary>
    public static void SetCurrentPage(FrameworkElement? page) => _currentPage = page;

    /// <summary>
    /// Hẹn giờ rồi mới scale — trang vừa điều hướng chưa layout xong, đổi
    /// FontSize ngay lúc đó có thể làm treo app.
    ///
    /// LỖI ĐÃ SỬA: <c>DispatcherQueue.CreateTimer()</c> KHÔNG tự chạy — bắt buộc
    /// phải gọi <c>Start()</c>. Trước đây hàm này tạo timer CỤC BỘ rồi bỏ đi, nên
    /// Tick không bao giờ phát: mỗi lần mở app chỉ có đúng một lần Apply từ Loaded
    /// của cửa sổ (~441 phần tử khung cửa sổ), còn mọi trang mở sau đó giữ nguyên
    /// cỡ chữ / độ đậm gốc → người dùng thấy như cài đặt bị reset khi thoát app,
    /// dù devsettings.json vẫn còn nguyên giá trị.
    ///
    /// Timer nay được giữ ở field tĩnh để không bị GC trước khi Tick chạy; mỗi
    /// lần gọi dời lại 120 ms nên điều hướng liên tiếp chỉ Apply MỘT lần thay vì
    /// chồng nhiều lượt duyệt cây visual (mỗi lượt có thể tốn ~1 giây).
    /// </summary>
    public static void ScheduleApply()
    {
        var queue = DispatcherQueue.GetForCurrentThread();
        if (queue is null) { Apply(); return; }

        if (_applyTimer is null || !ReferenceEquals(_applyTimerQueue, queue))
        {
            _applyTimer?.Stop();
            _applyTimer = queue.CreateTimer();
            _applyTimerQueue = queue;
            _applyTimer.Interval = TimeSpan.FromMilliseconds(120);
            _applyTimer.IsRepeating = false;
            _applyTimer.Tick += (_, _) =>
            {
                _applyTimer?.Stop();
                // Chỉ duyệt trang đang mở (vài trăm → ~2 nghìn phần tử) thay vì
                // toàn bộ app (hàng chục nghìn phần tử khi cache 16 tab).
                if (_currentPage is { } page) ApplyToTree(page);
                else Apply();
            };
        }

        // QUAN TRỌNG: thiếu Start() thì Tick không bao giờ chạy.
        _applyTimer.Stop();   // huỷ lượt hẹn cũ (debounce)
        _applyTimer.Start();  // đặt lại 120 ms tính từ lần gọi cuối cùng
    }

    /// <summary>
    /// Bật xuống dòng tự động cho chữ khi cỡ chữ tăng làm chữ tràn khung.
    ///
    /// Khi phóng chữ lên, nhiều TextBlock một dòng sẽ tràn ra ngoài ô chứa nó
    /// (nhãn sidebar, tên thẻ, tiêu đề…). WinUI mặc định KHÔNG xuống dòng — chữ bị
    /// cắt hoặc tràn. Bật <c>TextWrapping = Wrap</c> để chữ tự xuống dòng khi hết
    /// chỗ (chỉ có tác dụng khi khung đang giới hạn bề rộng, ví dụ cột Grid "*").
    ///
    /// BỎ QUA ba nhóm nhãn một dòng cố ý thiết kế:
    /// 1. Nhãn có <c>TextTrimming</c> (CharacterEllipsis / WordEllipsis / Clip).
    ///    Đây là lỗi đã làm tên nhân vật trong thẻ DANH SÁCH MOD vỡ chữ: khi cột
    ///    tên bị dãy nút ép hẹp, "Columbina" bị bật Wrap thành Colu / mbi / na rồi
    ///    bị nút "Thêm Hàng Loạt Mod" đè lên. TextTrimming chỉ có nghĩa trên một
    ///    dòng — ép Wrap lên nó là sai thiết kế.
    /// 2. Nhãn nút / tab / mục điều hướng: xuống dòng sẽ làm nút cao lên, vỡ bố cục.
    ///    <see cref="Controls.NavItem"/> tự xử lý riêng (nhãn sidebar được phép
    ///    xuống dòng).
    /// 3. Nhãn đã khai báo Wrap ngay trong XAML (ý đồ riêng, không động vào).
    /// </summary>
    private static void ApplyTextWrapping(FrameworkElement element)
    {
        if (element is not TextBlock text) return;
        // Đã xuống dòng rồi → giữ nguyên.
        if (text.TextWrapping != TextWrapping.NoWrap) return;
        // Nhãn thiết kế một dòng + cắt dấu ba chấm → TUYỆT ĐỐI không ép Wrap.
        // Bảo vệ luôn mọi TextBlock có TextTrimming trong toàn app (LgCaption,
        // tên thẻ mod, tên nhân vật ở sidebar…).
        if (text.TextTrimming != TextTrimming.None) return;
        // Nhãn một dòng cố ý thiết kế (nút, tab, mục điều hướng) → không xuống dòng.
        if (IsInsideSingleLineControl(text)) return;
        text.TextWrapping = TextWrapping.Wrap;
    }

    /// <summary>
    /// Phần tử có nằm trong một control nhãn-một-dòng (Button, ToggleButton,
    /// ComboBox, HyperlinkButton…) hay không.
    /// </summary>
    private static bool IsInsideSingleLineControl(FrameworkElement element)
    {
        var current = element;
        for (var i = 0; i < 8 && current is not null; i++)
        {
            // Nhãn sidebar được phép xuống dòng → NavItem tự xử lý.
            if (current is Controls.NavItem) return false;
            if (current is Microsoft.UI.Xaml.Controls.Primitives.ButtonBase) return true;
            if (current is ComboBox) return true;
            if (current is Microsoft.UI.Xaml.Controls.Primitives.SelectorItem) return true;
            if (current is ScrollViewer) break;
            current = VisualTreeHelper.GetParent(current) as FrameworkElement;
        }
        return false;
    }

    /// <summary>
    /// Đánh dấu cây UI của plugin: trả chữ về cỡ gốc rồi loại khỏi mọi lượt
    /// scale sau này (kể cả Apply() toàn cục lúc cửa sổ Loaded).
    /// </summary>
    public static void MarkAsExternal(FrameworkElement element)
    {
        if (element is null) return;
        ResetTree(element);
        element.SetValue(SkipFontScaleProperty, true);
    }

    /// <summary>Trả cỡ chữ / độ đậm của một cây về giá trị gốc trước khi scale.</summary>
    public static void ResetTree(FrameworkElement? root)
    {
        if (root is null) return;
        var elements = new List<FrameworkElement>();
        var visited = new HashSet<FrameworkElement>();
        try { Collect(root, elements, visited, includeSkipped: true); }
        catch { return; }

        foreach (var element in elements)
        {
            try
            {
                var sizeProp = GetFontSizeProperty(element);
                if (sizeProp is not null)
                {
                    var baseSize = (double)element.GetValue(BaseFontSizeProperty);
                    if (!double.IsNaN(baseSize) && baseSize > 0) element.SetValue(sizeProp, baseSize);
                }
                var weightProp = GetFontWeightProperty(element);
                if (weightProp is not null)
                {
                    var baseWeight = (int)element.GetValue(BaseFontWeightProperty);
                    if (baseWeight > 0)
                        element.SetValue(weightProp, new Windows.UI.Text.FontWeight((ushort)baseWeight));
                }
            }
            catch { }
        }
    }

    /// <summary>
    /// Scale NGAY LẬP TỨC, ĐỒNG BỘ, chỉ một subtree (dùng cho trang vừa tạo).
    ///
    /// <see cref="ScheduleApply()"/> cố ý chờ 120 ms (trước đây còn duyệt TOÀN BỘ
    /// app, hàng chục nghìn phần tử, có khi ~1 giây). Khoảng chờ đó khiến trang mới
    /// lộ đúng một khung hình ở cỡ chữ gốc rồi mới "nhảy" lên cỡ chữ đã cài. Hàm
    /// này chỉ đi qua cây của riêng trang đó — rẻ hơn nhiều — để gọi thẳng trong
    /// <c>Loaded</c> trước khi trang được vẽ ra. Nay <see cref="ScheduleApply()"/>
    /// cũng dùng chính hàm này (qua <c>_currentPage</c>) nên chi phí không còn tăng
    /// theo số tab đã cache.
    ///
    /// Dùng chung BaseFontSize / BaseFontWeight với <see cref="Apply()"/>: phần tử
    /// đã có gốc thì lượt Apply toàn cục sau đó thấy giá trị đúng và bỏ qua, không
    /// nhân dồn. Vẫn chia 2 pha (chụp gốc rồi scale) như Apply().
    /// </summary>
    public static void ApplyToTree(FrameworkElement? root)
    {
        if (root is null) return;
        var elements = new List<FrameworkElement>();
        var visited = new HashSet<FrameworkElement>();
        try { Collect(root, elements, visited); }
        catch { return; }
        if (elements.Count == 0) return;

        var scale = Scale;
        var weight = WeightOffset;

        foreach (var element in elements)
        {
            try { CaptureBaseSize(element); CaptureBaseWeight(element); }
            catch { }
        }
        foreach (var element in elements)
        {
            try
            {
                if (GetFontSizeProperty(element) is null) continue;
                if (double.IsNaN((double)element.GetValue(BaseFontSizeProperty))) continue;
                ApplyFontSize(element, scale);
                ApplyFontWeight(element, weight);
                ApplyTextWrapping(element);
            }
            catch { }
        }
    }

    /// <summary>
    /// Áp dụng lại cỡ chữ + độ đậm cho toàn bộ app.
    ///
    /// VIỆC NÀY ĐƯỢC CHIA NHỎ theo lô, KHÔNG làm một lần. Lý do: cây visual của
    /// launcher có hàng chục nghìn phần tử; đặt FontSize cho tất cả trong một lượt
    /// chặn UI thread hơn nửa giây → các nút bấm không phản hồi (đã xảy ra).
    /// Chia lô mỗi lượt ~150 phần tử thì UI vẫn mượt.
    /// </summary>
    public static void Apply()
    {
        if (_applying) return;
        _applying = true;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var scale = Scale;
            var weight = WeightOffset;

            // Gom toàn bộ phần tử của mọi cửa sổ, mỗi phần tử chỉ một lần.
            var elements = new List<FrameworkElement>();
            var visited = new HashSet<FrameworkElement>();
            foreach (var root in Windows)
            {
                try
                {
                    Collect(root, elements, visited);
                }
                catch
                {
                    // Bỏ qua lỗi từng cửa sổ — một cửa sổ hỏng không được làm hỏng app.
                }
            }

            // Chặn trên cùng: một cây visual bất thường không được làm treo app.
            if (elements.Count > 60000) return;

            // Pha 1 — chụp cỡ chữ GỐC (trạng thái trước khi scale).
            foreach (var element in elements)
            {
                CaptureBaseSize(element);
                CaptureBaseWeight(element);
            }

            // Pha 2 — áp dụng cỡ chữ mới lên giá trị gốc đã chụp.
            // LÀM ĐỒNG BỘ (không chia lô qua timer/hàng đợi): dispatcher có thể không
            // chạy lô nào (đã xảy ra — log có "Áp dụng cỡ chữ ..." nhưng không có
            // "Xong scale ..." → chữ không hề to lên). Duyệt ~1.400 phần tử mất
            // ~20 ms nên làm thẳng vẫn nhanh, và chắc chắn có tác dụng.
            var changed = 0;
            var skipped = 0;
            var noProp = 0;
            var noBase = 0;
            foreach (var element in elements)
            {
                try
                {
                    if (GetFontSizeProperty(element) is null) { noProp++; continue; }
                    if (double.IsNaN((double)element.GetValue(BaseFontSizeProperty))) { noBase++; continue; }
                    if (ApplyFontSize(element, scale)) changed++;
                    ApplyFontWeight(element, weight);
                    ApplyTextWrapping(element);
                }
                catch
                {
                    // Bỏ qua lỗi từng phần tử.
                }
            }
            skipped = elements.Count - changed - noProp - noBase;
            watch.Stop();
            var weightText = weight > 0 ? "+" + weight : weight.ToString();
            DiagnosticsLog.Append("FontScale",
                Loc.Tf("Áp dụng cỡ chữ {0}% / độ đậm {1} cho {2} phần tử "
                    + "(đã đổi {3}, không có FontSize {4}, chưa có gốc {5}, giữ nguyên {6}) trong {7} ms.",
                    Math.Round(scale * 100), weightText, elements.Count, changed, noProp, noBase, skipped,
                    Math.Round(watch.Elapsed.TotalMilliseconds)));
        }
        finally
        {
            _applying = false;
        }
        // KHÔNG bật thêm timer quét định kỳ ở đây: timer gọi Apply() → Apply() lại
        // kích hoạt timer → vòng lặp. Việc scale lại chỉ do RegisterWindow /
        // ScheduleApply / ApplyToTree (mở cửa sổ, điều hướng tab) kích hoạt.
        Applied?.Invoke();
    }


    /// <summary>
    /// Thu thập mọi phần tử trong cây visual. Dùng tập "đã thăm" để mỗi phần tử
    /// chỉ vào một lần — con của Panel/ContentControl/Border đã nằm trong cây
    /// visual, duyệt thêm nguồn đó sẽ nhân số lần duyệt theo cấp số.
    /// </summary>
    private static void Collect(FrameworkElement element, List<FrameworkElement> collected,
        HashSet<FrameworkElement> visited, bool includeSkipped = false)
    {
        if (element is null) return;
        if (!includeSkipped && element.GetValue(SkipFontScaleProperty) is true) return;
        if (!visited.Add(element)) return;
        collected.Add(element);

        var count = VisualTreeHelper.GetChildrenCount(element);
        for (var i = 0; i < count; i++)
        {
            try
            {
                if (VisualTreeHelper.GetChild(element, i) is FrameworkElement child)
                    Collect(child, collected, visited, includeSkipped);
            }
            catch
            {
                // Phần tử đã bị tháo trong lúc duyệt.
            }
        }

        // Nội dung sinh động chưa nằm trong cây visual (item của GridView/ListView
        // mới materialize, ItemsRepeater…) — phải duyệt riêng.
        foreach (var dynamicChild in EnumerateDynamicChildren(element))
            Collect(dynamicChild, collected, visited, includeSkipped);
    }

    /// <summary>
    /// Liệt kê các phần tử con sinh động — những phần tử KHÔNG nằm trong cây
    /// visual (nội dung của Panel, con của ContentControl/Border, item đã
    /// materialize trong ItemsRepeater).
    /// </summary>
    private static IEnumerable<FrameworkElement> EnumerateDynamicChildren(FrameworkElement element)
    {
        if (element is Panel panel)
        {
            foreach (var child in panel.Children)
                if (child is FrameworkElement panelChild) yield return panelChild;
        }
        else if (element is Microsoft.UI.Xaml.Controls.Border border)
        {
            if (border.Child is FrameworkElement borderChild) yield return borderChild;
        }
        else if (element is ContentControl contentControl)
        {
            if (contentControl.Content is FrameworkElement contentChild) yield return contentChild;
        }
    }

    /// <summary>
    /// Ghi lại cỡ chữ GỐC của phần tử — lấy từ nguồn KHÔNG BAO GIỜ bị scale:
    /// giá trị đặt trực tiếp trong XAML, rồi giá trị trong Style, rồi mặc định.
    /// Phần tử kế thừa cỡ chữ từ cha thì KHÔNG lấy (cha đã scale, con sẽ tự kế thừa
    /// giá trị đã scale — lấy vào làm gốc thì nhân dồn).
    /// </summary>
    private static void CaptureBaseSize(FrameworkElement element)
    {
        var stored = (double)element.GetValue(BaseFontSizeProperty);
        if (!double.IsNaN(stored)) return;
        var prop = GetFontSizeProperty(element);
        if (prop is null) return;

        // 1. Giá trị đặt trực tiếp trong XAML — luôn nguyên bản.
        var local = element.ReadLocalValue(prop);
        if (local != DependencyProperty.UnsetValue && local is double localValue && localValue > 0)
        {
            element.SetValue(BaseFontSizeProperty, localValue);
            return;
        }

        // 2. Giá trị trong Style — cũng luôn nguyên bản (ta chỉ gán vào control,
        //    không sửa Style).
        if (element.Style is Style style)
        {
            foreach (var setter in style.Setters)
            {
                if (setter is Setter s && s.Property == prop && s.Value is double styleValue && styleValue > 0)
                {
                    element.SetValue(BaseFontSizeProperty, styleValue);
                    return;
                }
            }
        }

        // 3. Không có cỡ chữ riêng (đang dùng MẶC ĐỊNH của control, ví dụ
        //    TextBlock không đặt FontSize → 14) → vẫn phải scale, nếu không gần
        //    300 TextBlock trong app sẽ giữ nguyên cỡ chữ và trông như "không
        //    có tác dụng".
        //
        //    Lấy giá trị hiện tại làm gốc — ĐÚNG vì ở pha 1, MỌI phần tử được
        //    chụp TRƯỚC khi có phần tử nào bị đổi, nên giá trị này luôn là giá
        //    trị ban đầu (chưa nhân) → không nhân dồn qua các lần scale.
        var current = (double)element.GetValue(prop);
        if (!double.IsNaN(current) && current > 0)
            element.SetValue(BaseFontSizeProperty, current);
    }

    /// <summary>Ghi lại FontWeight GỐC của phần tử (cùng nguyên tắc với cỡ chữ).</summary>
    private static void CaptureBaseWeight(FrameworkElement element)
    {
        var stored = (int)element.GetValue(BaseFontWeightProperty);
        if (stored != int.MinValue) return;
        var prop = GetFontWeightProperty(element);
        if (prop is null) return;

        var local = element.ReadLocalValue(prop);
        if (local != DependencyProperty.UnsetValue && local is Windows.UI.Text.FontWeight localWeight)
        {
            element.SetValue(BaseFontWeightProperty, (int)localWeight.Weight);
            return;
        }
        if (element.Style is Style style)
        {
            foreach (var setter in style.Setters)
            {
                if (setter is Setter s && s.Property == prop
                    && s.Value is Windows.UI.Text.FontWeight styleWeight)
                {
                    element.SetValue(BaseFontWeightProperty, (int)styleWeight.Weight);
                    return;
                }
            }
        }
        // 3. Còn lại (đang dùng mặc định, ví d. Normal = 400) → vẫn phải scale,
        //    nếu không phần lớn chữ trong app sẽ giữ nguyên độ đậm.
        //    Lấy giá trị hiện tại làm gốc — ĐÚNG vì ở pha 1, MỌI phần tử được chụp
        //    TRƯỚC khi có phần tử nào bị đổi → giá trị luôn là giá trị ban đầu.
        var current = WeightOf(element, prop);
        if (current > 0) element.SetValue(BaseFontWeightProperty, current);
    }

    /// <summary>
    /// Đọc trọng số FontWeight (100–900) của một phần tử. Giá trị trả về là struct
    /// <c>FontWeight</c> — ép thẳng sang <c>int</c> sẽ ném lỗi.
    /// </summary>
    private static int WeightOf(FrameworkElement element, DependencyProperty prop)
    {
        var value = element.GetValue(prop);
        return value is Windows.UI.Text.FontWeight fw ? (int)fw.Weight : 0;
    }

    /// <summary>
    /// Thuộc tính FontWeight đúng của phần tử.
    ///
    /// RẤT QUAN TRỌNG: phải dùng DP của ĐÚNG loại phần tử. Gọi
    /// <c>GetValue(Control.FontWeightProperty)</c> trên một <c>TextBlock</c> sẽ ném
    /// COMException 0x8000FFFF — lỗi WinRT KHÔNG bắt được bằng try/catch C# → app
    /// treo. Đây chính là lỗi đã làm nút Settings không phản hồi.
    ///
    /// Lưu ý: <c>FontIcon</c> kế thừa từ <c>Control</c> nên dùng chung DP của Control.
    /// </summary>
    private static DependencyProperty? GetFontWeightProperty(FrameworkElement element) => element switch
    {
        TextBlock => TextBlock.FontWeightProperty,
        Control => Control.FontWeightProperty,
        _ => null
    };

    /// <summary>
    /// Nhân cỡ chữ của phần tử. Trả về true nếu giá trị ĐÃ đổi.
    /// </summary>
    private static bool ApplyFontSize(FrameworkElement element, double scale)
    {
        var prop = GetFontSizeProperty(element);
        if (prop is null) return false;
        var baseSize = (double)element.GetValue(BaseFontSizeProperty);
        if (double.IsNaN(baseSize) || baseSize <= 0) return false;
        var current = (double)element.GetValue(prop);
        var scaled = baseSize * scale;
        if (Math.Abs(current - scaled) < 0.01) return false;
        element.SetValue(prop, scaled);
        return true;
    }

    private static void ApplyFontWeight(FrameworkElement element, int weight)
    {
        if (weight == 0) return;
        var prop = GetFontWeightProperty(element);
        if (prop is null) return;
        var baseWeight = (int)element.GetValue(BaseFontWeightProperty);
        if (baseWeight == int.MinValue) return;
        var current = WeightOf(element, prop);
        var next = baseWeight + weight;
        if (next < 100) next = 100;
        if (next > 900) next = 900;
        if (current == next) return;
        element.SetValue(prop, new Windows.UI.Text.FontWeight { Weight = (ushort)next });
    }

    /// <summary>
    /// Thuộc tính FontSize đúng của phần tử (TextBlock / FontIcon / Control) —
    /// cả ba đều dùng chung một DP "FontSize" nhưng phải gọi đúng hàm set.
    /// </summary>
    private static DependencyProperty? GetFontSizeProperty(FrameworkElement element) => element switch
    {
        TextBlock => TextBlock.FontSizeProperty,
        FontIcon => FontIcon.FontSizeProperty,
        Control => Control.FontSizeProperty,
        _ => null
    };

    /// <summary>
    /// Kiểm tra (chỉ chạy lúc dev): xác nhận mọi DP dùng đúng với từng loại phần
    /// tử. Gọi GetValue với DP không thuộc loại đó sẽ ném COMException 0x8000FFFF —
    /// lỗi WinRT KHÔNG bắt được bằng try/catch C#, làm app treo.
    /// </summary>
    public static string SelfCheck()
    {
        var report = new System.Text.StringBuilder();
        var probes = new (string Name, FrameworkElement Element)[]
        {
            ("TextBlock", new TextBlock { FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.Normal }),
            ("FontIcon", new FontIcon { Glyph = "", FontSize = 12 }),
            ("Button", new Button { Content = "x" }),
        };
        foreach (var (name, el) in probes)
        {
            try
            {
                var sizeProp = GetFontSizeProperty(el);
                var weightProp = GetFontWeightProperty(el);
                var size = sizeProp is null ? "n/a" : $"{el.GetValue(sizeProp)}";
                var weight = weightProp is null ? "n/a" : $"{el.GetValue(weightProp)}";
                report.Append($"{name}: size={size} weight={weight}; ");
            }
            catch (Exception ex)
            {
                report.Append($"{name}: LỖI {ex.GetType().Name} {ex.Message}; ");
            }
        }
        return report.ToString();
    }

}
