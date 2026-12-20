using System;
using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using HoYoLauncherModsWinUI.ViewModels;
using Windows.Graphics;
using HoYoLauncherModsWinUI.Services;
namespace HoYoLauncherModsWinUI.Views;
public sealed partial class ModDiagnosticWindow : Window
{
    private readonly ModDiagnosticViewModel _vm;
    public ModDiagnosticWindow(ModDiagnosticViewModel vm)
    {
        InitializeComponent();
        ThemeService.RegisterStandaloneWindow(RootGrid);
        _vm = vm;
        RootGrid.DataContext = vm;
        AppWindow?.Resize(new SizeInt32 { Width = 980, Height = 860 });
        CenterOverOwner();
        if (AppWindow != null)
        {
            AppWindow.Title = Loc.T("Tra cứu & đề xuất lỗi mod");
            if (!string.IsNullOrEmpty(System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico")))
                try { AppWindow.SetIcon(System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico")); }
                catch {   }
        }
        Closed += (_, _) => _vm.ReportChanged -= OnReportChanged;
        HookEvents();
        if (AppWindow != null)
            AppWindow.Changed += (_, args) => { if (args.DidSizeChange) ApplyRootHeight(); };
        Activated += (_, _) => ApplyRootHeight();
    }
    private void ApplyRootHeight()
    {
        double h = ContentHeight();
        if (double.IsNaN(h) || double.IsInfinity(h) || h < 240) return;
        RootGrid.MaxHeight = h;
    }
    private double ContentHeight()
    {
        try
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            uint dpi = GetDpiForWindow(hwnd);
            double scale = dpi == 0 ? 1.0 : dpi / 96.0;
            if (GetClientRect(hwnd, out var r))
                return Math.Max(240, (r.Bottom - r.Top) / scale);
            return double.NaN;
        }
        catch { return double.NaN; }
    }
    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }
    private void CenterOverOwner()
    {
        if (AppWindow?.Presenter is not OverlappedPresenter presenter) return;
        var area = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(AppWindow.Id, Microsoft.UI.Windowing.DisplayAreaFallback.Nearest);
        if (area is null) return;
        var size = AppWindow.Size;
        var left = area.WorkArea.X + Math.Max(0, (area.WorkArea.Width - size.Width) / 2);
        var top = area.WorkArea.Y + Math.Max(0, (area.WorkArea.Height - size.Height) / 2);
        AppWindow.Move(new PointInt32 { X = left, Y = top });
        _ = presenter;
    }
    public void HookEvents() => _vm.ReportChanged += OnReportChanged;
    private void OnReportChanged(object? sender, EventArgs e)
    {
        var dispatcher = RootGrid.DispatcherQueue;
        if (dispatcher is not null && !dispatcher.HasThreadAccess)
            dispatcher.TryEnqueue(() => Hooked?.Invoke());
        else
            Hooked?.Invoke();
    }
    public event Action? Hooked;
    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}
