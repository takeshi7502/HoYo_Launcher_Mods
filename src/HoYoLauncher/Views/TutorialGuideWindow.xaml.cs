using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using HoYoLauncherModsWinUI.Services;
using HoYoLauncherModsWinUI.ViewModels;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Windows.Graphics;
using Windows.System;

namespace HoYoLauncherModsWinUI.Views;

/// <summary>
/// Cửa sổ hướng dẫn cho người mới: chiếu lần lượt các ảnh chụp màn hình
/// launcher, kèm nút «Quay lại» / «Kế tiếp».
///
/// Mở tự động ngay sau khi người dùng mới hoàn tất thiết lập lần đầu, và mở
/// lại được bất cứ lúc nào từ mục «Hướng dẫn» trên thanh bên.
/// </summary>
public sealed partial class TutorialGuideWindow : Window
{
    /// <summary>ViewModel điều khiển nội dung các bước.</summary>
    public TutorialGuideViewModel Vm { get; }

    private bool _completed;

    public TutorialGuideWindow()
    {
        // Tạo ViewModel TRƯỚC InitializeComponent: x:Bind đọc giá trị ngay khi
        // cây XAML dựng xong, nếu Vm còn null thì binding không bao giờ chạy.
        Vm = new TutorialGuideViewModel();
        InitializeComponent();

        ThemeService.RegisterStandaloneWindow(RootGrid);
        FontScaleService.RegisterWindow(RootGrid);

        Title = Loc.T("Hướng dẫn cho người mới");
        SetupWindowChrome();

        Vm.PropertyChanged += OnViewModelPropertyChanged;
        Closed += (_, _) => Vm.PropertyChanged -= OnViewModelPropertyChanged;

        Vm.RequestClose += OnRequestClose;

        RootGrid.IsTabStop = true;
        RootGrid.KeyDown += OnRootKeyDown;
        RootGrid.Loaded += (_, _) =>
        {
            RefreshChrome();
            RootGrid.Focus(FocusState.Programmatic);
        };
    }

    /// <summary>
    /// <c>true</c> khi người dùng đi hết các bước (đã đọc xong hướng dẫn),
    /// <c>false</c> khi họ bỏ qua hoặc đóng cửa sổ.
    /// </summary>
    public bool Completed => _completed;

    /// <summary>
    /// Mở cửa sổ hướng dẫn (đặt làm cửa sổ con của <paramref name="owner"/> để
    /// nó luôn nằm trên launcher) và trả về cửa sổ đã tạo.
    /// </summary>
    public static TutorialGuideWindow Show(Window? owner)
    {
        var win = new TutorialGuideWindow();
        win.AttachTo(owner);
        win.Activate();
        return win;
    }

    private void AttachTo(Window? owner)
    {
        try
        {
            if (owner is not null)
            {
                var ownerHwnd = WinRT.Interop.WindowNative.GetWindowHandle(owner);
                var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
                if (ownerHwnd != IntPtr.Zero && hwnd != IntPtr.Zero)
                    SetOwnerWindow(hwnd, ownerHwnd);
            }
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("TutorialGuideWindow.AttachTo", ex);
        }
        CenterOver(owner);
    }

    // ── Win32: đặt cửa sổ cha + canh giữa theo màn hình của cửa sổ cha ──
    // Windows App SDK 1.5 chưa có AppWindow.SetOwner nên dùng thẳng
    // SetWindowLongPtr(GWLP_HWNDPARENT) — đây cũng là cách mà Explorer dùng.

    private const int GWLP_HWNDPARENT = -8;
    private const uint MONITOR_DEFAULTTONEAREST = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    private static void SetOwnerWindow(IntPtr hwnd, IntPtr owner)
    {
        if (IntPtr.Size == 8) SetWindowLongPtr64(hwnd, GWLP_HWNDPARENT, owner);
        else SetWindowLong32(hwnd, GWLP_HWNDPARENT, owner.ToInt32());
    }

    /// <summary>Canh cửa sổ hướng dẫn giữa vùng làm việc của màn hình đang mở launcher.</summary>
    private void CenterOver(Window? owner)
    {
        try
        {
            var size = AppWindow.Size;
            int x, y;

            var ownerHwnd = owner is null ? IntPtr.Zero : WinRT.Interop.WindowNative.GetWindowHandle(owner);
            if (ownerHwnd != IntPtr.Zero)
            {
                var monitor = MonitorFromWindow(ownerHwnd, MONITOR_DEFAULTTONEAREST);
                var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                if (monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info))
                {
                    var work = info.rcWork;
                    x = work.Left + Math.Max(0, (work.Right - work.Left - size.Width) / 2);
                    y = work.Top + Math.Max(0, (work.Bottom - work.Top - size.Height) / 2);
                    AppWindow.Move(new PointInt32(x, y));
                    return;
                }
            }

            var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
            x = area.X + Math.Max(0, (area.Width - size.Width) / 2);
            y = area.Y + Math.Max(0, (area.Height - size.Height) / 2);
            AppWindow.Move(new PointInt32(x, y));
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("TutorialGuideWindow.CenterOver", ex);
        }
    }

    private void SetupWindowChrome()
    {
        try
        {
            var iconPath = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
            if (System.IO.File.Exists(iconPath)) AppWindow.SetIcon(iconPath);
            AppWindow.Resize(new SizeInt32 { Width = 1160, Height = 740 });
            DiagnosticsLog.Append("TutorialGuideWindow",
                $"resize plain -> {AppWindow.Size.Width}x{AppWindow.Size.Height} (dpi={GetWindowDpi()})");
            if (AppWindow.Presenter is OverlappedPresenter presenter)
            {
                presenter.IsResizable = true;
                presenter.IsMaximizable = true;
                presenter.IsMinimizable = true;
            }
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("TutorialGuideWindow.SetupWindowChrome", ex);
        }
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    private uint GetWindowDpi()
    {
        try
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            return hwnd == IntPtr.Zero ? 96u : GetDpiForWindow(hwnd);
        }
        catch { return 96u; }
    }

    // ─────────────────────────────────────────────────────────────────────
    //  Cập nhật giao diện theo trạng thái bước hiện tại
    // ─────────────────────────────────────────────────────────────────────
    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(TutorialGuideViewModel.IsFirstStep):
            case nameof(TutorialGuideViewModel.IsLastStep):
            case nameof(TutorialGuideViewModel.ImageMissing):
                RefreshChrome();
                break;
        }
    }

    private void RefreshChrome()
    {
        try
        {
            BackButton.IsEnabled = !Vm.IsFirstStep;
            NextButton.Content = Vm.IsLastStep ? Loc.T("Hoàn tất") : Loc.T("Kế tiếp →");
            ImageFallbackPanel.Visibility = Vm.ImageMissing ? Visibility.Visible : Visibility.Collapsed;
            StepImage.Visibility = Vm.ImageMissing ? Visibility.Collapsed : Visibility.Visible;
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("TutorialGuideWindow.RefreshChrome", ex);
        }
    }

    private void OnRequestClose(object? sender, bool completed)
    {
        _completed = completed;
        try { Close(); }
        catch (Exception ex) { DiagnosticsLog.Append("TutorialGuideWindow.Close", ex); }
    }

    // ─────────────────────────────────────────────────────────────────────
    //  Nút + phím tắt
    // ─────────────────────────────────────────────────────────────────────
    private void BackButton_Click(object sender, RoutedEventArgs e) => Vm.BackCommand.Execute(null);

    private void NextButton_Click(object sender, RoutedEventArgs e) => Vm.NextCommand.Execute(null);

    private void SkipButton_Click(object sender, RoutedEventArgs e) => Vm.SkipCommand.Execute(null);

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>
    /// ← / → chuyển bước, Esc đóng. Phím mũi tên phải chuyển bước (kể cả khi
    /// đang focus nút) nên bắt ở mức cửa sổ chứ không dựa vào focus.
    /// </summary>
    private void OnRootKeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Left:
                Vm.BackCommand.Execute(null);
                e.Handled = true;
                break;
            case VirtualKey.Right:
                Vm.NextCommand.Execute(null);
                e.Handled = true;
                break;
            case VirtualKey.Escape:
                Close();
                e.Handled = true;
                break;
        }
    }
}
