using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
namespace HoYoLauncherModsWinUI.Services;
public static class NativeFilePicker
{
    private const int HrCancelled = unchecked((int)0x800704C7);
    private const uint FosNoChangeDir = 0x00000008;
    private const uint FosPickFolders = 0x00000020;
    private const uint FosForceFileSystem = 0x00000040;
    private const uint FosPathMustExist = 0x00000800;
    private const uint FosDontAddToRecent = 0x02000000;
    private const int SigdnFilePath = unchecked((int)0x80058000);
    private const uint OfnExplorer = 0x00080000;
    private const uint OfnNoChangeDir = 0x00000008;
    private const uint OfnAllowMultiSelect = 0x00000200;
    private const uint OfnPathMustExist = 0x00000800;
    private const uint OfnFileMustExist = 0x00001000;
    private const uint OfnHideReadOnly = 0x00000004;
    private const uint OfnDontAddToRecent = 0x02000000;
    private const uint BifReturnOnlyFsDirs = 0x00000001;
    private const uint BifNewDialogStyle = 0x00000040;
    private const uint BifNoNewFolderButton = 0x00000200;
    public static string? PickFolder(IntPtr owner, string title, string? startFolder = null)
    {
        try
        {
            return PickFolderViaFileDialog(owner, title, startFolder);
        }
        catch (Exception ex)
        {
            DiagnosticsLog.Append("NativeFilePicker/PickFolder(IFileOpenDialog)", ex);
        }
        return PickFolderViaBrowseForFolder(owner, title, startFolder);
    }
    private static string? PickFolderViaFileDialog(IntPtr owner, string title, string? startFolder)
    {
        IFileOpenDialog? dialog = null;
        try
        {
            dialog = (IFileOpenDialog)new FileOpenDialogCoClass();
            dialog.SetOptions(FosPickFolders | FosForceFileSystem | FosPathMustExist |
                              FosNoChangeDir | FosDontAddToRecent);
            if (!string.IsNullOrWhiteSpace(title)) dialog.SetTitle(title);
            TrySetStartFolder(dialog, startFolder);
            var hr = dialog.Show(owner);
            if (hr == HrCancelled) return null;
            if (hr < 0) Marshal.ThrowExceptionForHR(hr);
            dialog.GetResult(out var item);
            if (item == null) return null;
            try
            {
                item.GetDisplayName(SigdnFilePath, out var name);
                return string.IsNullOrWhiteSpace(name) ? null : name;
            }
            finally
            {
                Marshal.ReleaseComObject(item);
            }
        }
        finally
        {
            if (dialog != null) Marshal.FinalReleaseComObject(dialog);
        }
    }
    private static void TrySetStartFolder(IFileOpenDialog dialog, string? startFolder)
    {
        if (string.IsNullOrWhiteSpace(startFolder) || !Directory.Exists(startFolder)) return;
        try
        {
            var shellItem = CreateShellItemFromPath(startFolder);
            if (shellItem != null) dialog.SetFolder(shellItem);
        }
        catch {   }
    }
    private static string? PickFolderViaBrowseForFolder(IntPtr owner, string title, string? startFolder)
    {
        var displayPtr = Marshal.AllocHGlobal(520);
        var startPtr = string.IsNullOrWhiteSpace(startFolder)
            ? IntPtr.Zero : Marshal.StringToHGlobalUni(startFolder);
        try
        {
            var bi = new BrowseInfo
            {
                hwndOwner = owner,
                pszDisplayName = displayPtr,
                lpszTitle = title ?? "",
                ulFlags = BifReturnOnlyFsDirs | BifNewDialogStyle | BifNoNewFolderButton,
                lParam = startPtr,
                lpfn = BrowseCallbackProc
            };
            var pidl = SHBrowseForFolder(ref bi);
            if (pidl == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(1024);
                return SHGetPathFromIDList(pidl, sb) ? sb.ToString() : null;
            }
            finally
            {
                CoTaskMemFree(pidl);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(displayPtr);
            if (startPtr != IntPtr.Zero) Marshal.FreeHGlobal(startPtr);
        }
    }
    private const uint BffmInitialized = 1;
    private const uint BffmSetSelectionW = 0x400 + 103;
    private static readonly BrowseCallbackProcDelegate BrowseCallbackProc = BrowseCallback;
    private static IntPtr BrowseCallback(IntPtr hwnd, uint msg, IntPtr lParam, IntPtr lpData)
    {
        if (msg == BffmInitialized && lpData != IntPtr.Zero)
            SendMessage(hwnd, BffmSetSelectionW, IntPtr.Zero, lpData);
        return IntPtr.Zero;
    }
    public static string? PickFile(IntPtr owner, IReadOnlyList<string> extensions, string title,
        string? startFolder = null)
    {
        var files = RunFileNamesDialog(owner, extensions, title, startFolder, multiSelect: false);
        return files.Count > 0 ? files[0] : null;
    }
    public static List<string> PickFiles(IntPtr owner, IReadOnlyList<string> extensions, string title,
        string? startFolder = null)
        => RunFileNamesDialog(owner, extensions, title, startFolder, multiSelect: true);
    private static List<string> RunFileNamesDialog(IntPtr owner, IReadOnlyList<string> extensions,
        string title, string? startFolder, bool multiSelect)
    {
        const int capacity = 65536;
        var buffer = new char[capacity];
        var filterPtr = Marshal.StringToHGlobalUni(BuildFilter(extensions));
        var titlePtr = Marshal.StringToHGlobalUni(title ?? "");
        var initialDirPtr = string.IsNullOrWhiteSpace(startFolder)
            ? IntPtr.Zero : Marshal.StringToHGlobalUni(startFolder);
        var handle = GCHandle.Alloc(buffer, GCHandleType.Pinned);
        try
        {
            var ofn = new OpenFileName
            {
                lStructSize = Marshal.SizeOf<OpenFileName>(),
                hwndOwner = owner,
                lpstrFilter = filterPtr,
                nFilterIndex = 1,
                lpstrFile = handle.AddrOfPinnedObject(),
                nMaxFile = capacity,
                lpstrTitle = titlePtr,
                lpstrInitialDir = initialDirPtr,
                Flags = OfnExplorer | OfnHideReadOnly | OfnNoChangeDir | OfnPathMustExist |
                        OfnFileMustExist | OfnDontAddToRecent |
                        (multiSelect ? OfnAllowMultiSelect : 0)
            };
            if (!GetOpenFileNameW(ref ofn))
            {
                var code = CommDlgExtendedError();
                if (code != 0)
                    throw new InvalidOperationException($"GetOpenFileNameW thất bại (CommDlgExtendedError={code}).");
                return new List<string>();
            }
            return NormalizeFileSelection(ReadWideBuffer(buffer));
        }
        finally
        {
            handle.Free();
            Marshal.FreeHGlobal(filterPtr);
            Marshal.FreeHGlobal(titlePtr);
            if (initialDirPtr != IntPtr.Zero) Marshal.FreeHGlobal(initialDirPtr);
        }
    }
    private static List<string> NormalizeFileSelection(List<string> parts)
    {
        var result = new List<string>();
        if (parts.Count == 0) return result;
        if (parts.Count == 1)
        {
            result.Add(parts[0]);
            return result;
        }
        var dir = parts[0];
        for (var i = 1; i < parts.Count; i++)
            result.Add(Path.IsPathRooted(parts[i]) ? parts[i] : Path.Combine(dir, parts[i]));
        return result;
    }
    private static List<string> ReadWideBuffer(char[] buffer)
    {
        var parts = new List<string>();
        var current = new StringBuilder();
        foreach (var ch in buffer)
        {
            if (ch != '\0')
            {
                current.Append(ch);
                continue;
            }
            if (current.Length == 0) break;
            parts.Add(current.ToString());
            current.Clear();
        }
        if (current.Length > 0) parts.Add(current.ToString());
        return parts;
    }
    private static string BuildFilter(IReadOnlyList<string> extensions)
    {
        var sb = new StringBuilder();
        if (extensions is { Count: > 0 })
        {
            var patterns = string.Join(";", extensions);
            var label = extensions.Count == 1 ? $"File {extensions[0]} (*{extensions[0]})" : "File đã chọn";
            sb.Append(label).Append('\0').Append(patterns).Append('\0');
        }
        sb.Append("Tất cả các file (*.*)").Append('\0').Append("*.*").Append('\0');
        return sb.ToString();
    }
    private static IShellItem? CreateShellItemFromPath(string path)
    {
        var iid = typeof(IShellItem).GUID;
        var hr = SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out IShellItem item);
        return hr < 0 ? null : item;
    }
    [ComImport]
    [Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
    private class FileOpenDialogCoClass { }
    [ComImport]
    [Guid("d57c7288-d4ad-4768-be02-9d969532d960")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOpenDialog
    {
        [PreserveSig]
        int Show(IntPtr hwndOwner);
        void SetFileTypes(uint cFileTypes, IntPtr rgFilterSpec);
        void SetFileTypeIndex(uint iFileType);
        void GetFileTypeIndex(out uint piFileType);
        void Advise(IntPtr pfde, out uint pdwCookie);
        void Unadvise(uint dwCookie);
        void SetOptions(uint fos);
        void GetOptions(out uint fos);
        void SetDefaultFolder(IShellItem psi);
        void SetFolder(IShellItem psi);
        void GetFolder(out IShellItem ppsi);
        void GetCurrentSelection(out IShellItem ppsi);
        void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetFileName([MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName);
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
        void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string pszText);
        void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
        void GetResult(out IShellItem ppsi);
    }
    [ComImport]
    [Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
        void GetParent(out IShellItem ppsi);
        void GetDisplayName(int sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);
        void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
        void Compare(IShellItem psi, uint hint, out int piOrder);
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct BrowseInfo
    {
        public IntPtr hwndOwner;
        public IntPtr pidlRoot;
        public IntPtr pszDisplayName;
        [MarshalAs(UnmanagedType.LPWStr)] public string lpszTitle;
        public uint ulFlags;
        public BrowseCallbackProcDelegate lpfn;
        public IntPtr lParam;
        public int iImage;
    }
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate IntPtr BrowseCallbackProcDelegate(IntPtr hwnd, uint msg, IntPtr lParam, IntPtr lpData);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct OpenFileName
    {
        public int lStructSize;
        public IntPtr hwndOwner;
        public IntPtr hInstance;
        public IntPtr lpstrFilter;
        public IntPtr lpstrCustomFilter;
        public int nMaxCustFilter;
        public int nFilterIndex;
        public IntPtr lpstrFile;
        public int nMaxFile;
        public IntPtr lpstrFileTitle;
        public int nMaxFileTitle;
        public IntPtr lpstrInitialDir;
        public IntPtr lpstrTitle;
        public uint Flags;
        public ushort nFileOffset;
        public ushort nFileExtension;
        public IntPtr lpstrDefExt;
        public IntPtr lCustData;
        public IntPtr lpfnHook;
        public IntPtr lpTemplateName;
        public IntPtr pvReserved;
        public uint dwReserved;
        public uint FlagsEx;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(string pszPath, IntPtr pbc,
        ref Guid riid, out IShellItem ppv);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHBrowseForFolder(ref BrowseInfo lpbi);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SHGetPathFromIDList(IntPtr pidl, StringBuilder pszPath);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("ole32.dll")]
    private static extern void CoTaskMemFree(IntPtr pv);
    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetOpenFileNameW(ref OpenFileName ofn);
    [DllImport("comdlg32.dll")]
    private static extern int CommDlgExtendedError();
}
