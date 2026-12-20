using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HoYoLauncherModsWinUI.Models;
using HoYoLauncherModsWinUI.Services;
using Microsoft.UI.Xaml.Media.Imaging;

namespace HoYoLauncherModsWinUI.ViewModels;

/// <summary>
/// Bộ điều khiển cho cửa sổ hướng dẫn người mới (xem
/// <c>Views/TutorialGuideWindow.xaml</c>): giữ danh sách bước, bước đang xem và
/// trạng thái nút Quay lại / Kế tiếp.
///
/// Toàn bộ chuỗi hiển thị đều đi qua <c>Loc.T()</c> nên đổi ngôn ngữ trong
/// launcher là hướng dẫn đổi theo (xem <c>i18n/strings.json</c>).
/// </summary>
public partial class TutorialGuideViewModel : ObservableObject
{
    private const string AssetFolder = "Tutorial";

    /// <summary>Bước đang xem (0-based).</summary>
    [ObservableProperty] private int currentIndex;

    [ObservableProperty] private string currentTitle = "";
    [ObservableProperty] private string currentSummary = "";
    [ObservableProperty] private BitmapImage? currentImage;
    [ObservableProperty] private bool imageMissing;
    [ObservableProperty] private bool isFirstStep = true;
    [ObservableProperty] private bool isLastStep;
    [ObservableProperty] private string stepCounterText = "";
    [ObservableProperty] private double progressValue;

    /// <summary>
    /// Bắn ra khi người dùng đóng cửa sổ hướng dẫn. Tham số là <c>true</c> khi
    /// họ đi tới bước cuối cùng (đã đọc xong), <c>false</c> khi họ bỏ qua.
    /// </summary>
    public event EventHandler<bool>? RequestClose;

    public TutorialGuideViewModel()
    {
        var steps = BuildSteps();
        foreach (var step in steps) Steps.Add(step);
        ApplyStep(0);
    }

    /// <summary>Danh sách bước của hướng dẫn (dùng để dựng chấm tiến trình).</summary>
    public ObservableCollection<TutorialStep> Steps { get; } = new();

    /// <summary>
    /// Các gạch đầu dòng của bước đang xem. Giữ NGUYÊN một collection (chỉ Clear
    /// rồi Add lại) để <c>ItemsControl</c> không phải dựng lại từ đầu mỗi lần
    /// chuyển bước — nhảy bước mượt hơn hẳn.
    /// </summary>
    public ObservableCollection<string> CurrentDetails { get; } = new();

    /// <summary>Số bước tổng cộng.</summary>
    public int TotalSteps => Steps.Count;

    // ─────────────────────────────────────────────────────────────────────
    //  Nội dung hướng dẫn — mỗi bước là một ảnh chụp màn hình launcher.
    //  Chuỗi ở đây là bản tiếng Việt gốc, Loc.T() sẽ tra bản dịch nếu có.
    // ─────────────────────────────────────────────────────────────────────
    private static List<TutorialStep> BuildSteps() => new()
    {
        new TutorialStep(
            Loc.T("Đăng nhập HoYoLAB"),
            Loc.T("Đăng nhập tài khoản HoYoLAB của bạn tại đây để kích hoạt tính năng điểm danh tự động."),
            new[]
            {
                Loc.T("Thẻ «Điểm danh HoYoLAB» nằm ở tab Khởi chạy."),
                Loc.T("Bấm «🔐 Đổi tài khoản» để đăng nhập, rồi bật công tắc «Tự động mỗi 24 giờ» để launcher tự điểm danh hộ bạn."),
            },
            "step1-hoyolab-login.png"),

        new TutorialStep(
            Loc.T("Thêm mod và bật mod"),
            Loc.T("Thêm mod cho nhân vật rồi bấm vào icon mod — icon sáng xanh là mod đã được bật."),
            new[]
            {
                Loc.T("Nếu danh sách nhân vật chưa xuất hiện hãy nhấn làm mới."),
                Loc.T("Sau đó nhấn «Thêm mod» để thêm mod cho nhân vật tương ứng."),
                Loc.T("Hoặc có thể chọn thêm hàng loạt — thêm một lớn mod không cần lọc theo nhân vật, việc đó launcher lo cho bạn."),
                Loc.T("Sau khi thêm mod, nhấn vào icon mod muốn bật cho nó sáng xanh lên là mod đã được bật."),
                Loc.T("Lưu ý: nếu bạn bật mod trong lúc game chạy thì cần nhấn F10 trong game để áp dụng."),
            },
            "step2-add-mods.jpg"),

        new TutorialStep(
            Loc.T("Sửa mod bị lỗi"),
            Loc.T("Mod lỗi thì sửa riêng từng mod, hoặc quét và sửa cả loạt trong tab Fix Mods."),
            new[]
            {
                Loc.T("Nếu mod bị lỗi hãy quay lại launcher, chuột phải vô mod đó là nhấn fix mod."),
                Loc.T("Nếu số lượng lớn mod bị lỗi đến tab Fix Mods."),
                Loc.T("Tại đây, nhấn «Kiểm tra ORFix», chọn phạm vi quét lỗi, nhấn fix all."),
            },
            "step3-fix-mods.jpg"),

        new TutorialStep(
            Loc.T("Thùng rác — xoá mod"),
            Loc.T("Mod - macro - tài nguyên StarLuxe sau khi xoá sẽ nằm tại đây, bạn có thể xoá bất kì lúc nào."),
            new[]
            {
                Loc.T("XOÁ TẠI ĐÂY LÀ MẤT VĨNH VIỄN."),
                Loc.T("Muốn lấy lại thì bấm «Khôi phục» trước khi dọn thùng rác."),
            },
            "step4-trash.jpg"),

        new TutorialStep(
            Loc.T("Tuỳ chỉnh giao diện"),
            Loc.T("Tại Setting - Giao diện, bạn có thể tuỳ chỉnh độ mờ đục của kính."),
            new[]
            {
                Loc.T("Tắt «Tất toàn bộ hiệu ứng (dành cho máy yếu)» nếu launcher khiến máy nặng."),
                Loc.T("Chọn Sáng / Tối và màu chữ để chữ dễ đọc hơn trên ảnh nền của bạn."),
            },
            "step5-interface.jpg"),

        new TutorialStep(
            Loc.T("Ảnh / video nền & cửa sổ trong suốt"),
            Loc.T("Bật ảnh nền, trỏ tới video nền, hoặc tắt hẳn để launcher trong suốt."),
            new[]
            {
                Loc.T("Bật «Hiển thị nền» rồi bấm «Chọn...» để trỏ tới ảnh hoặc video (.mp4) bạn thích."),
                Loc.T("Tắt «Hiển thị nền» thì launcher trong suốt — nhìn xuyên thấy desktop, thẻ kính, chữ và nút vẫn hiện bình thường."),
                Loc.T("Kéo thanh «Độ mờ của kính» để chỉnh độ trong suốt của lớp kính."),
            },
            "step6-background.jpg"),
    };

    partial void OnCurrentIndexChanged(int value) => ApplyStep(value);

    /// <summary>Nạp lại nội dung của bước <paramref name="index"/> vào các thuộc tính.</summary>
    private void ApplyStep(int index)
    {
        if (Steps.Count == 0) return;
        if (index < 0) index = 0;
        if (index >= Steps.Count) index = Steps.Count - 1;

        var step = Steps[index];
        CurrentTitle = step.Title;
        CurrentSummary = step.Summary;
        CurrentDetails.Clear();
        foreach (var detail in step.Details) CurrentDetails.Add(detail);
        StepCounterText = Loc.Tf("Bước {0} / {1}", index + 1, Steps.Count);
        ProgressValue = Steps.Count == 0 ? 0 : (index + 1) / (double)Steps.Count;
        IsFirstStep = index == 0;
        IsLastStep = index == Steps.Count - 1;
        LoadImage(step.ImageFileName);
    }

    /// <summary>
    /// Nạp ảnh minh hoạ của bước. Ảnh nằm cạnh launcher trong
    /// <c>Assets/Tutorial/</c> (đóng gói kèm bản phát hành).
    /// </summary>
    private void LoadImage(string fileName)
    {
        CurrentImage = null;
        ImageMissing = false;
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Assets", AssetFolder, fileName);
            if (!File.Exists(path))
            {
                ImageMissing = true;
                return;
            }
            var bitmap = new BitmapImage();
            bitmap.UriSource = new Uri(path, UriKind.Absolute);
            CurrentImage = bitmap;
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("TutorialGuide.LoadImage", ex);
            ImageMissing = true;
        }
    }

    [RelayCommand]
    private void Next()
    {
        if (IsLastStep)
        {
            RequestClose?.Invoke(this, true);
            return;
        }
        CurrentIndex = Math.Min(CurrentIndex + 1, Steps.Count - 1);
    }

    [RelayCommand]
    private void Back()
    {
        if (IsFirstStep) return;
        CurrentIndex = Math.Max(CurrentIndex - 1, 0);
    }

    /// <summary>Bỏ qua hướng dẫn (không coi là đã đọc xong).</summary>
    [RelayCommand]
    private void Skip() => RequestClose?.Invoke(this, false);
}
