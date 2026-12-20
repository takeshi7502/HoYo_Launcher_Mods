using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using HoYoLauncherModsWinUI.Services;
namespace HoYoLauncherModsWinUI;
public static class Program
{
    private const string InstanceKeyPrefix = "HoYoLauncherMods_SingleInstance";
    private const int SW_HIDE = 0;

    /// <summary>
    /// Cửa sổ của instance chính được dùng khi bản chạy nền (--tray) cần bảo nó
    /// ẩn vào khay hệ thống.
    /// </summary>
    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("Microsoft.ui.xaml.dll")]
    private static extern void XamlCheckProcessRequirements();
    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
    private static string BuildInstanceKey()
    {
        try
        {
            var family = new SetupScanService().FindFamilyFolder();
            var scope = string.IsNullOrEmpty(family) ? AppContext.BaseDirectory : family!;
            return $"{InstanceKeyPrefix}_{FamilyPathService.StableKey(scope)}";
        }
        catch
        {
            return InstanceKeyPrefix;
        }
    }
    [STAThread]
    private static void Main(string[] args)
    {
        XamlCheckProcessRequirements();
        WinRT.ComWrappersSupport.InitializeComWrappers();

        var activatedArgs = AppInstance.GetCurrent().GetActivatedEventArgs();
        var keyInstance = AppInstance.FindOrRegisterForKey(BuildInstanceKey());

        if (!keyInstance.IsCurrent)
        {
            // Đã có instance chính đang chạy.
            if (StartupService.LaunchedInTrayMode)
            {
                // Bản chạy nền (--tray, do Task Scheduler khởi động cùng Windows):
                // chỉ bảo instance chính ẩn vào khay rồi thoát. TUYỆT ĐỐI không
                // redirect, vì redirect sẽ khiến instance chính gọi ShowFromTray()
                // và nhảy cửa sổ trắng lúc vừa bật máy.
                HideExistingInstanceWindow();
                return;
            }
            RedirectActivationTo(activatedArgs, keyInstance);
            return;
        }

        keyInstance.Activated += OnRedirectedActivated;
        Application.Start(p =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            System.Threading.SynchronizationContext.SetSynchronizationContext(context);
            _ = new App();
        });
    }
    private static void RedirectActivationTo(AppActivationArguments args, AppInstance keyInstance)
    {
        using var redirectedEvent = new System.Threading.ManualResetEvent(false);
        Task.Run(async () =>
        {
            try { await keyInstance.RedirectActivationToAsync(args); }
            finally { redirectedEvent.Set(); }
        });
        redirectedEvent.WaitOne(TimeSpan.FromSeconds(2));
    }
    private static void OnRedirectedActivated(object? sender, AppActivationArguments args)
    {
        var window = App.MainWindow as MainWindow;
        window?.DispatcherQueue.TryEnqueue(() =>
        {
            // Instance chính chạy nền (--tray) + có launcher thứ hai chạy song song
            // lúc Windows vừa bật máy => đây là cuộc đua khởi động, KHÔNG phải
            // người dùng bấm. Bỏ qua để không nhảy cửa sổ trắng lúc bật máy.
            if (window.IsHiddenToTray && StartupService.LaunchedInTrayMode && IsAutostartRace())
            {
                DiagnosticsLog.Append("Program.Redirect", "Bỏ qua hiện cửa sổ: cuộc đua khởi động Windows.");
                return;
            }
            window.ShowFromTray();
        });
    }

    /// <summary>
    /// True nếu tiến trình chính vừa khởi động (không quá 60 giây) - dùng để phân
    /// biệt "Windows vừa bật, có launcher thứ hai chạy song song" với "người dùng
    /// thật sự bấm mở app".
    /// </summary>
    private static bool IsAutostartRace()
    {
        try
        {
            using var p = Process.GetCurrentProcess();
            var age = DateTime.UtcNow - p.StartTime.ToUniversalTime();
            return age >= TimeSpan.Zero && age < TimeSpan.FromSeconds(60);
        }
        catch { return false; }
    }

    /// <summary>
    /// Bảo cửa sổ của instance chính ẩn vào khay hệ thống (dùng khi một bản
    /// chạy nền --tray phát hiện app đã mở). Dò cửa sổ theo PID của các tiến
    /// trình HoYoLauncher khác, thử lại nhiều lần vì instance chính có thể chưa
    /// kịp tạo cửa sổ.
    /// </summary>
    private static void HideExistingInstanceWindow()
    {
        var myPid = (uint)Environment.ProcessId;
        for (var attempt = 0; attempt < 60; attempt++)
        {
            try
            {
                var otherPids = new HashSet<uint>();
                foreach (var p in Process.GetProcessesByName("HoYoLauncher"))
                {
                    using (p)
                    {
                        if (p.Id != Environment.ProcessId) otherPids.Add((uint)p.Id);
                    }
                }
                var hidden = false;
                EnumWindows((h, _) =>
                {
                    try
                    {
                        GetWindowThreadProcessId(h, out var pid);
                        if (pid == myPid || !otherPids.Contains(pid)) return true;
                        ShowWindow(h, SW_HIDE);
                        hidden = true;
                    }
                    catch { }
                    return true;
                }, IntPtr.Zero);
                if (hidden)
                {
                    DiagnosticsLog.Append("Program.HideExisting", "Đã bảo instance chính ẩn vào khay hệ thống.");
                    return;
                }
            }
            catch { }
            Thread.Sleep(500);
        }
    }
}
