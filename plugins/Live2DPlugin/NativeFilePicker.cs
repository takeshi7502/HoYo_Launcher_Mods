using System.Diagnostics;
using System.Runtime.InteropServices;
using Windows.Storage.Pickers;

namespace Live2DPlugin;

/// <summary>
/// WinUI 3 cần HWND để mở FileOpenPicker. Plugin không có reference tới cửa sổ
/// chính của launcher nên lấy handle của process/foreground window.
/// </summary>
[ComImport]
[Guid("3E68D4BD-7135-4D10-8018-9FB6D9F33FA1")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IInitializeWithWindow
{
    void Initialize(IntPtr hwnd);
}

internal static class NativeFilePicker
{
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    public static async Task<string?> PickModelArchiveAsync()
    {
        try
        {
            var picker = new FileOpenPicker
            {
                SuggestedStartLocation = PickerLocationId.Downloads,
                ViewMode = PickerViewMode.List
            };
            foreach (var ext in new[] { ".zip", ".7z", ".rar" })
                picker.FileTypeFilter.Add(ext);

            var hwnd = Process.GetCurrentProcess().MainWindowHandle;
            if (hwnd == IntPtr.Zero) hwnd = GetForegroundWindow();
            if (hwnd != IntPtr.Zero)
                ((IInitializeWithWindow)(object)picker).Initialize(hwnd);

            var file = await picker.PickSingleFileAsync();
            return file?.Path;
        }
        catch
        {
            return null;
        }
    }
}
