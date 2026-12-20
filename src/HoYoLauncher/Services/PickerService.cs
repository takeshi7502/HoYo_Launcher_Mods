using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Windows.Storage.Pickers;
using WinRT.Interop;
using HoYoLauncherModsWinUI.Services;
namespace HoYoLauncherModsWinUI.Services;
public class PickerService
{
    private static void InitPicker(object picker, Window ownerWindow)
    {
        var hwnd = WindowNative.GetWindowHandle(ownerWindow);
        InitializeWithWindow.Initialize(picker, hwnd);
    }
    private static bool UseNativeDialogByDefault => ElevationService.IsRunningAsAdmin();
    private static void LogError(string source, Exception ex)
        => DiagnosticsLog.Append($"PickerService/{source}", ex);
    private static T? RunFallback<T>(string what, Func<T?> nativePicker, Exception winrtError)
        where T : class
    {
        DiagnosticsLog.Append($"PickerService/{what}/fallback",
            Loc.Tf("WinRT picker thất bại ({0}: {1}) → dùng hộp thoại Win32 dự phòng.", winrtError.GetType().Name, winrtError.Message));
        try
        {
            return nativePicker();
        }
        catch (Exception nativeError)
        {
            DiagnosticsLog.Append($"PickerService/{what}/fallback-failed", nativeError);
            throw new InvalidOperationException(
                Loc.Tf("Không mở được hộp thoại chọn {0}: {1} ", what, winrtError.Message) +
                Loc.Tf("(hộp thoại dự phòng cũng lỗi: {0})", nativeError.Message), winrtError);
        }
    }
    public async Task<string?> PickFolderAsync(Window ownerWindow)
    {
        var hwnd = WindowNative.GetWindowHandle(ownerWindow);
        if (UseNativeDialogByDefault)
            return NativeFilePicker.PickFolder(hwnd, Loc.T("Chọn thư mục"));
        try
        {
            var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.ComputerFolder };
            InitPicker(picker, ownerWindow);
            var folder = await picker.PickSingleFolderAsync();
            return folder?.Path;
        }
        catch (Exception ex)
        {
            LogError("PickFolderAsync", ex);
            return RunFallback<string>(Loc.T("thư mục"),
                () => NativeFilePicker.PickFolder(hwnd, "Chọn thư mục"), ex);
        }
    }
    public async Task<string?> PickImageAsync(Window ownerWindow)
    {
        return await PickMediaAsync(ownerWindow, includeVideo: false);
    }

    /// <summary>
    /// Chọn ảnh (và tuỳ chọn video) từ máy. Video dùng cho nền launcher.
    /// Thẻ khởi chạy chỉ nhận ảnh — gọi với includeVideo: false.
    /// </summary>
    public async Task<string?> PickMediaAsync(Window ownerWindow, bool includeVideo)
    {
        var hwnd = WindowNative.GetWindowHandle(ownerWindow);
        var imageExts = new[] { ".png", ".jpg", ".jpeg", ".webp", ".bmp" };
        var exts = includeVideo
            ? imageExts.Concat(VideoMediaService.VideoExtensions).ToArray()
            : imageExts;
        var what = includeVideo ? Loc.T("Chọn ảnh hoặc video") : Loc.T("Chọn ảnh");
        if (UseNativeDialogByDefault)
            return NativeFilePicker.PickFile(hwnd, exts, what);
        try
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
            foreach (var ext in exts) picker.FileTypeFilter.Add(ext);
            InitPicker(picker, ownerWindow);
            var file = await picker.PickSingleFileAsync();
            return file?.Path;
        }
        catch (Exception ex)
        {
            LogError("PickMediaAsync", ex);
            return RunFallback<string>(what,
                () => NativeFilePicker.PickFile(hwnd, exts, what), ex);
        }
    }

    public async Task<List<string>> PickImagesAsync(Window ownerWindow)
    {
        var hwnd = WindowNative.GetWindowHandle(ownerWindow);
        var imageExts = new[] { ".png", ".jpg", ".jpeg", ".webp", ".bmp" };
        if (UseNativeDialogByDefault)
            return NativeFilePicker.PickFiles(hwnd, imageExts, Loc.T("Chọn ảnh"));
        try
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
            foreach (var ext in imageExts) picker.FileTypeFilter.Add(ext);
            InitPicker(picker, ownerWindow);
            var files = await picker.PickMultipleFilesAsync();
            var result = new List<string>();
            foreach (var f in files) result.Add(f.Path);
            return result;
        }
        catch (Exception ex)
        {
            LogError("PickImagesAsync", ex);
            return RunFallback<List<string>>(Loc.T("nhiều ảnh"),
                () => NativeFilePicker.PickFiles(hwnd, imageExts, "Chọn ảnh"), ex) ?? new List<string>();
        }
    }
    public async Task<string?> PickExeAsync(Window ownerWindow)
    {
        var hwnd = WindowNative.GetWindowHandle(ownerWindow);
        if (UseNativeDialogByDefault)
            return NativeFilePicker.PickFile(hwnd, new[] { ".exe" }, Loc.T("Chọn file .exe"));
        try
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.ComputerFolder };
            picker.FileTypeFilter.Add(".exe");
            InitPicker(picker, ownerWindow);
            var file = await picker.PickSingleFileAsync();
            return file?.Path;
        }
        catch (Exception ex)
        {
            LogError("PickExeAsync", ex);
            return RunFallback<string>(".exe",
                () => NativeFilePicker.PickFile(hwnd, new[] { ".exe" }, "Chọn file .exe"), ex);
        }
    }
    public async Task<string?> PickFileAsync(Window ownerWindow, params string[] extensions)
    {
        var hwnd = WindowNative.GetWindowHandle(ownerWindow);
        if (UseNativeDialogByDefault)
            return NativeFilePicker.PickFile(hwnd, extensions, Loc.T("Chọn file"));
        try
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.ComputerFolder };
            foreach (var ext in extensions) picker.FileTypeFilter.Add(ext);
            InitPicker(picker, ownerWindow);
            var file = await picker.PickSingleFileAsync();
            return file?.Path;
        }
        catch (Exception ex)
        {
            LogError("PickFileAsync", ex);
            return RunFallback<string>("file",
                () => NativeFilePicker.PickFile(hwnd, extensions, "Chọn file"), ex);
        }
    }
    public async Task<List<string>> PickFilesAsync(Window ownerWindow, params string[] extensions)
    {
        var hwnd = WindowNative.GetWindowHandle(ownerWindow);
        if (UseNativeDialogByDefault)
            return NativeFilePicker.PickFiles(hwnd, extensions, Loc.T("Chọn file"));
        try
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.ComputerFolder };
            foreach (var ext in extensions) picker.FileTypeFilter.Add(ext);
            InitPicker(picker, ownerWindow);
            var files = await picker.PickMultipleFilesAsync();
            var result = new List<string>();
            foreach (var f in files) result.Add(f.Path);
            return result;
        }
        catch (Exception ex)
        {
            LogError("PickFilesAsync", ex);
            var one = await PickFileAsync(ownerWindow, extensions);
            return string.IsNullOrEmpty(one) ? new List<string>() : new List<string> { one };
        }
    }
}
