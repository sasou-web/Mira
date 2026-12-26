using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Mira.Core;

namespace Mira.Desktop.Services;

/// <summary>What Mira's uninstaller runs first (<see cref="Leaving"/>): no window, no profile loaded, the answer is the exit code.</summary>
internal static class BeforeUninstall
{
    /// <summary>A closing Mira sends its last progress and stops TorLink first; one that hangs is ended after this.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(45);

    public static int Run()
    {
        try
        {
            var profile = Path.Combine(AppContext.BaseDirectory, "data");
            if (!CloseMira(UpdateLock.Key(profile))) return Leaving.StillOpen;
            if (!Leaving.ClosesLink(TailscaleCli.Funnel().Serves, File.Exists(Path.Combine(profile, "settings.json")), Open(ours: false).Count > 0)) return Leaving.Ready;
            return TailscaleCli.CloseFunnel() ? Leaving.Ready : Leaving.LinkOpen;
        }
        // Never what keeps someone from uninstalling.
        catch (Exception) { return Leaving.Ready; }
    }

    /// <summary>Every Mira running from this copy's file leaves: asked first, ended when it does not answer. False when one is still there.</summary>
    private static bool CloseMira(string key)
    {
        var clock = Stopwatch.StartNew();
        while (Open(ours: true).Count > 0)
        {
            if (clock.Elapsed > Patience)
            {
                foreach (var id in Open(ours: true)) End(id);
                Thread.Sleep(500);
                return Open(ours: true).Count == 0;
            }
            // Asked again every two seconds: one that is starting does not listen yet.
            InstanceActivation.AskToLeave(key);
            for (var waited = 0; waited < 10 && Open(ours: true).Count > 0; waited++) Thread.Sleep(200);
        }
        return true;
    }

    private static void End(int id)
    {
        try { using var process = Process.GetProcessById(id); process.Kill(); process.WaitForExit(5000); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception) { }
    }

    /// <summary>The Miras running now, this process left out: those of this file, or the others (a portable one, another folder).</summary>
    private static List<int> Open(bool ours)
    {
        var found = new List<int>(); var mine = ImageOf(Environment.ProcessId);
        foreach (var process in Process.GetProcesses())
            using (process)
            {
                // Mira.exe, Mira-x.y.z-win-x64-portable.exe; not its Tailscale node nor a setup.
                var name = process.ProcessName;
                if (process.Id == Environment.ProcessId || !name.StartsWith("Mira", StringComparison.OrdinalIgnoreCase)
                    || name.StartsWith("mira-tailscale", StringComparison.OrdinalIgnoreCase) || name.Contains("-setup", StringComparison.OrdinalIgnoreCase)) continue;
                if (ImageOf(process.Id) is { } image && string.Equals(image, mine, StringComparison.OrdinalIgnoreCase) == ours) found.Add(process.Id);
            }
        return found;
    }

    /// <summary>The file a process runs from; null when it has ended, or belongs to another account.</summary>
    private static string? ImageOf(int id)
    {
        var process = OpenProcess(QueryLimitedInformation, false, id);
        if (process == IntPtr.Zero) return null;
        try
        {
            var path = new StringBuilder(32_768); var length = path.Capacity;
            return QueryFullProcessImageName(process, 0, path, ref length) ? path.ToString(0, length) : null;
        }
        finally { CloseHandle(process); }
    }

    private const int QueryLimitedInformation = 0x1000;
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(int access, bool inherit, int id);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder path, ref int length);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
}
