using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
namespace HoYoLauncherModsWinUI.Services;
public enum ProcessIntegrityLevel
{
    Unknown = -1,
    Untrusted = 0x0000,
    Low = 0x1000,
    Medium = 0x2000,
    High = 0x3000,
    System = 0x4000,
    Protected = 0x5000,
}
public static class ElevationService
{
    public static bool IsRunningAsAdmin()
    {
        var level = GetCurrentIntegrityLevel();
        if (level != ProcessIntegrityLevel.Unknown)
            return level >= ProcessIntegrityLevel.High;
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }
    private const int TokenIntegrityLevel = 25;
    private const uint TOKEN_QUERY = 0x0008;
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    [StructLayout(LayoutKind.Sequential)]
    private struct SID_AND_ATTRIBUTES
    {
        public IntPtr Sid;
        public uint Attributes;
    }
    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);
    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTokenInformation(IntPtr tokenHandle, int tokenInformationClass,
        IntPtr tokenInformation, int tokenInformationLength, out int returnLength);
    [DllImport("advapi32.dll")]
    private static extern IntPtr GetSidSubAuthorityCount(IntPtr pSid);
    [DllImport("advapi32.dll")]
    private static extern IntPtr GetSidSubAuthority(IntPtr pSid, uint nSubAuthority);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, int dwProcessId);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);
    public static ProcessIntegrityLevel GetCurrentIntegrityLevel()
    {
        using var current = Process.GetCurrentProcess();
        return GetIntegrityLevelFromHandle(current.Handle);
    }
    public static ProcessIntegrityLevel GetIntegrityLevelByProcessId(int pid)
    {
        var hProcess = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (hProcess == IntPtr.Zero) return ProcessIntegrityLevel.Unknown;
        try { return GetIntegrityLevelFromHandle(hProcess); }
        finally { CloseHandle(hProcess); }
    }
    private static ProcessIntegrityLevel GetIntegrityLevelFromHandle(IntPtr hProcess)
    {
        var hToken = IntPtr.Zero;
        var pTokenInfo = IntPtr.Zero;
        try
        {
            if (!OpenProcessToken(hProcess, TOKEN_QUERY, out hToken))
                return ProcessIntegrityLevel.Unknown;
            GetTokenInformation(hToken, TokenIntegrityLevel, IntPtr.Zero, 0, out var requiredSize);
            if (requiredSize <= 0) return ProcessIntegrityLevel.Unknown;
            pTokenInfo = Marshal.AllocHGlobal(requiredSize);
            if (!GetTokenInformation(hToken, TokenIntegrityLevel, pTokenInfo, requiredSize, out _))
                return ProcessIntegrityLevel.Unknown;
            var label = Marshal.PtrToStructure<SID_AND_ATTRIBUTES>(pTokenInfo);
            var subAuthorityCount = Marshal.ReadByte(GetSidSubAuthorityCount(label.Sid));
            var ridPtr = GetSidSubAuthority(label.Sid, (uint)(subAuthorityCount - 1));
            var rid = (uint)Marshal.ReadInt32(ridPtr);
            return rid switch
            {
                >= 0x5000 => ProcessIntegrityLevel.Protected,
                >= 0x4000 => ProcessIntegrityLevel.System,
                >= 0x3000 => ProcessIntegrityLevel.High,
                >= 0x2000 => ProcessIntegrityLevel.Medium,
                >= 0x1000 => ProcessIntegrityLevel.Low,
                _ => ProcessIntegrityLevel.Untrusted,
            };
        }
        catch
        {
            return ProcessIntegrityLevel.Unknown;
        }
        finally
        {
            if (pTokenInfo != IntPtr.Zero) Marshal.FreeHGlobal(pTokenInfo);
            if (hToken != IntPtr.Zero) CloseHandle(hToken);
        }
    }
    public static bool RestartAsAdmin()
    {
        try
        {
            var exePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
            if (string.IsNullOrEmpty(exePath)) return false;
            var psi = new ProcessStartInfo(exePath)
            {
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = AppContext.BaseDirectory
            };
            Process.Start(psi);
            Environment.Exit(0);
            return true;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
        catch
        {
            return false;
        }
    }
    public static bool RestartAsNormal()
    {
        try
        {
            var exePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
            if (string.IsNullOrEmpty(exePath)) return false;
            var psi = new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{exePath}\"",
                UseShellExecute = true,
                WorkingDirectory = AppContext.BaseDirectory
            };
            Process.Start(psi);
            Environment.Exit(0);
            return true;
        }
        catch
        {
            return false;
        }
    }
    private const uint TOKEN_DUPLICATE = 0x0002;
    private const uint TOKEN_ASSIGN_PRIMARY = 0x0001;
    private const uint MAXIMUM_ALLOWED = 0x02000000;
    private const uint CREATE_UNICODE_ENVIRONMENT = 0x00000400;
    private const int SecurityImpersonation = 2;
    private const int TokenPrimary = 1;
    private const int LOGON_WITH_PROFILE = 1;
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFO
    {
        public int cb;
        public string lpReserved;
        public string lpDesktop;
        public string lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2;
        public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public IntPtr hProcess, hThread;
        public int dwProcessId, dwThreadId;
    }
    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DuplicateTokenEx(IntPtr hExistingToken, uint dwDesiredAccess,
        IntPtr lpTokenAttributes, int impersonationLevel, int tokenType, out IntPtr phNewToken);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcessWithTokenW(IntPtr hToken, int dwLogonFlags,
        string lpApplicationName, string lpCommandLine, uint dwCreationFlags,
        IntPtr lpEnvironment, string lpCurrentDirectory, ref STARTUPINFO lpStartupInfo,
        out PROCESS_INFORMATION lpProcessInformation);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateProcess(IntPtr hProcess, uint uExitCode);
    /// <summary>
    /// Chạy một tiến trình ở mức quyền THƯỜNG (trung bình) từ tiến trình đang elevated.
    /// Dùng token của explorer.exe của chính người dùng hiện tại — cần SeImpersonatePrivilege,
    /// mà tiến trình elevated có sẵn. Trả về false nếu không hạ quyền được.
    /// </summary>
    public static bool StartDeElevated(string exePath, string arguments, string? workingDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(exePath) || !System.IO.File.Exists(exePath)) return false;
        var shellPid = FindShellProcessId();
        if (shellPid <= 0) return false;
        var hProcess = IntPtr.Zero;
        var hToken = IntPtr.Zero;
        var hDup = IntPtr.Zero;
        try
        {
            hProcess = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, shellPid);
            if (hProcess == IntPtr.Zero) return false;
            if (!OpenProcessToken(hProcess, TOKEN_QUERY | TOKEN_DUPLICATE | TOKEN_ASSIGN_PRIMARY, out hToken))
                return false;
            if (!DuplicateTokenEx(hToken, MAXIMUM_ALLOWED, IntPtr.Zero, SecurityImpersonation, TokenPrimary, out hDup))
                return false;
            var si = new STARTUPINFO();
            si.cb = Marshal.SizeOf(typeof(STARTUPINFO));
            si.lpDesktop = "winsta0\\default";
            var cmd = $"\"{exePath}\"" + (string.IsNullOrEmpty(arguments) ? "" : " " + arguments);
            var workDir = string.IsNullOrEmpty(workingDirectory)
                ? System.IO.Path.GetDirectoryName(exePath) ?? ""
                : workingDirectory;
            if (!CreateProcessWithTokenW(hDup, LOGON_WITH_PROFILE, exePath, cmd,
                    CREATE_UNICODE_ENVIRONMENT, IntPtr.Zero, workDir, ref si, out var pi))
                return false;
            try
            {
                CloseHandle(pi.hThread);
                CloseHandle(pi.hProcess);
            }
            catch { }
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (hDup != IntPtr.Zero) CloseHandle(hDup);
            if (hToken != IntPtr.Zero) CloseHandle(hToken);
            if (hProcess != IntPtr.Zero) CloseHandle(hProcess);
        }
    }
    private static int FindShellProcessId()
    {
        try
        {
            foreach (var p in Process.GetProcessesByName("explorer"))
            {
                try
                {
                    if (p.SessionId == Process.GetCurrentProcess().SessionId) return p.Id;
                }
                finally { p.Dispose(); }
            }
        }
        catch { }
        return 0;
    }
}

