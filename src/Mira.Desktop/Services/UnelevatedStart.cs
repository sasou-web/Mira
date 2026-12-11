using System.ComponentModel;
using System.Runtime.InteropServices;
using Mira.Core;
using Principal = System.Security.Principal;

namespace Mira.Desktop.Services;

/// <summary>
/// Windows' half of <see cref="Unelevated"/>: reads this process's elevation, then starts Mira again with the rights of the
/// shell (Explorer) of the same account, as Explorer itself would have: its token is duplicated and given to
/// <c>CreateProcessWithTokenW</c>, which an elevated administrator may call. Nothing is started when the shell is missing,
/// elevated too, or someone else's (elevated with another account's password): Mira then goes on as it was started.
/// </summary>
internal static class UnelevatedStart
{
    public static Unelevated.Token Elevation()
    {
        if (!OpenProcessToken(GetCurrentProcess(), TokenQuery, out var token)) return Unelevated.Token.Default;
        try { return GetTokenInformation(token, TokenElevationType, out var type, sizeof(int), out _) ? (Unelevated.Token)type : Unelevated.Token.Default; }
        finally { CloseHandle(token); }
    }

    /// <summary>Starts <paramref name="executable"/> unelevated; null once started, else why it could not be.</summary>
    public static string? Start(string executable, IEnumerable<string> args, string directory)
    {
        var shell = GetShellWindow();
        if (shell == IntPtr.Zero) return "no shell";
        GetWindowThreadProcessId(shell, out var pid);
        var process = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (process == IntPtr.Zero) return Error("shell process");
        IntPtr token = IntPtr.Zero, primary = IntPtr.Zero;
        try
        {
            if (!OpenProcessToken(process, TokenQuery | TokenDuplicate, out token)) return Error("shell token");
            if (!GetTokenInformation(token, TokenElevation, out var elevated, sizeof(int), out _)) return Error("shell elevation");
            if (elevated != 0) return "shell elevated";
            using (var mine = Principal.WindowsIdentity.GetCurrent())
            using (var theirs = new Principal.WindowsIdentity(token))
                if (mine.User is null || mine.User != theirs.User) return "shell of another account";
            if (!DuplicateTokenEx(token, TokenAssignPrimary | TokenDuplicate | TokenQuery | TokenAdjustDefault | TokenAdjustSessionId,
                IntPtr.Zero, SecurityImpersonation, TokenPrimary, out primary)) return Error("duplicate");
            var line = (Unelevated.CommandLine(executable, args) + '\0').ToCharArray();
            var startup = new StartupInfo { cb = Marshal.SizeOf<StartupInfo>() };
            if (!CreateProcessWithTokenW(primary, 0, executable, line, 0, IntPtr.Zero, directory, ref startup, out var started)) return Error("start");
            CloseHandle(started.hThread); CloseHandle(started.hProcess);
            return null;
        }
        finally
        {
            if (primary != IntPtr.Zero) CloseHandle(primary);
            if (token != IntPtr.Zero) CloseHandle(token);
            CloseHandle(process);
        }
    }

    private static string Error(string step) => step + ": " + new Win32Exception(Marshal.GetLastWin32Error()).Message;

    private const uint TokenAssignPrimary = 0x1, TokenDuplicate = 0x2, TokenQuery = 0x8, TokenAdjustDefault = 0x80, TokenAdjustSessionId = 0x100;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const int TokenElevationType = 18, TokenElevation = 20, SecurityImpersonation = 2, TokenPrimary = 1;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int cb; public string? lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

    [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);
    [DllImport("kernel32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTokenInformation(IntPtr token, int infoClass, out int info, int length, out int returned);
    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DuplicateTokenEx(IntPtr token, uint access, IntPtr attributes, int impersonation, int type, out IntPtr duplicate);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcessWithTokenW(IntPtr token, uint logonFlags, string applicationName, [In, Out] char[] commandLine,
        uint creationFlags, IntPtr environment, string currentDirectory, ref StartupInfo startupInfo, out ProcessInformation processInformation);
}
