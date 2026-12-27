param([Parameter(Mandatory)][string]$Setup)
# Mira's real installer, then its real uninstaller, on a throwaway Windows (GitHub's: ci.yml, after the packages): it writes
# in Program Files and uninstalls whatever Mira is there, so it runs nowhere else. Installed silently each time, Mira
# started hidden as Windows does at sign-in, uninstalled as a person does, each message read and answered:
#   1. Tailscale closes the public link, the data is deleted: Mira has left (it ran on from deleted files before), nothing
#      of it starts at sign-in, /Mira alone is off the Internet, the qBittorrent of its own profile ended, not another one;
#   2. Tailscale refuses, the data is kept: the last message says the link is still open, with the command.
# Tailscale and qBittorrent are one small stand-in program that writes down what it is asked.
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'Only on a throwaway Windows of GitHub Actions: this uninstalls Mira.' }
$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{7D5E2C41-9B8A-4F63-A1E7-3C5B9D2F8A64}_is1'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$tailscale = Join-Path $env:ProgramFiles 'Tailscale'; $qbittorrent = Join-Path $env:ProgramFiles 'qBittorrent'; $disks = Join-Path $env:ProgramFiles 'Mira\Disk health'
foreach ($taken in @($uninstallKey, $tailscale, $qbittorrent, $disks)) { if (Test-Path $taken) { throw "Already here: $taken" } }
$failed = [Collections.Generic.List[string]]::new()
function Check([bool]$ok, [string]$what) { if ($ok) { "PASS $what" } else { $failed.Add($what); "FAIL $what" } }
function Wait-For([scriptblock]$condition, [int]$seconds) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) { if (& $condition) { return $true }; Start-Sleep -Milliseconds 250 }
    return [bool](& $condition)
}
function Running([string]$exe) { @(Get-Process -ErrorAction SilentlyContinue | Where-Object { try { $_.Path -eq $exe } catch { $false } }) }

$source = @'
using System; using System.IO; using System.Threading;
static class StandIn {
    static int Main(string[] a) {
        if (a.Length > 0 && a[0].StartsWith("--profile=")) { Thread.Sleep(Timeout.Infinite); return 0; }
        var here = AppDomain.CurrentDomain.BaseDirectory; var asked = string.Join(" ", a); var open = Path.Combine(here, "open");
        File.AppendAllText(Path.Combine(here, "asked.txt"), asked + "\n");
        if (asked == "status --json") Console.Write("{\"Version\":\"1.106.7\",\"BackendState\":\"Running\",\"Self\":{\"DNSName\":\"maison-pc.tail1234.ts.net.\"}}");
        else if (asked == "funnel status --json") Console.Write(File.Exists(open) ? "{\"TCP\":{\"443\":{\"HTTPS\":true}},\"Web\":{\"maison-pc.tail1234.ts.net:443\":{\"Handlers\":{\"/Mira\":{\"Proxy\":\"http://127.0.0.1:8096/Mira\"}}}},\"AllowFunnel\":{\"maison-pc.tail1234.ts.net:443\":true}}" : "{}");
        else if (asked.EndsWith(" off")) { if (File.Exists(Path.Combine(here, "refuse"))) return 1; File.Delete(open); }
        else Console.Write("{}");
        return 0;
    }
}
'@
$work = Join-Path $env:RUNNER_TEMP 'uninstall-check'; New-Item -ItemType Directory -Path $work, $tailscale, $qbittorrent, $disks -Force | Out-Null
Set-Content -LiteralPath (Join-Path $work 'StandIn.cs') -Value $source -Encoding ascii
# Windows PowerShell's Add-Type writes an .exe, PowerShell 7's does not.
powershell.exe -NoProfile -Command "Add-Type -Path '$work\StandIn.cs' -OutputAssembly '$work\StandIn.exe' -OutputType ConsoleApplication"
Copy-Item -LiteralPath (Join-Path $work 'StandIn.exe') -Destination (Join-Path $tailscale 'tailscale.exe')
Copy-Item -LiteralPath (Join-Path $work 'StandIn.exe') -Destination (Join-Path $qbittorrent 'qbittorrent.exe')
$asked = Join-Path $tailscale 'asked.txt'; $open = Join-Path $tailscale 'open'

# The message boxes read and answered through Windows itself: UI Automation puts them under the hidden window that owns
# them, and in PowerShell 7 knows neither a button nor a text in them.
Add-Type -Namespace Mira -Name Windows -UsingNamespace System.Collections.Generic, System.Text -MemberDefinition @'
private delegate bool Each(IntPtr window, IntPtr state);
[DllImport("user32.dll")] private static extern bool EnumWindows(Each each, IntPtr state);
[DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
[DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(IntPtr window, out int process);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder name, int length);
[DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr window, Each each, IntPtr state);
[DllImport("user32.dll")] private static extern int GetDlgCtrlID(IntPtr control);
[DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, int message, IntPtr first, IntPtr second);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessageTimeout(IntPtr window, int message, IntPtr length, StringBuilder text, int flags, int patience, out IntPtr result);
public static IntPtr[] Of(int[] processes) {
    var found = new List<IntPtr>();
    EnumWindows((window, state) => { int process; GetWindowThreadProcessId(window, out process); if (IsWindowVisible(window) && Array.IndexOf(processes, process) >= 0) found.Add(window); return true; }, IntPtr.Zero);
    return found.ToArray();
}
public static string Class(IntPtr window) { var name = new StringBuilder(256); GetClassName(window, name, name.Capacity); return name.ToString(); }
// WM_GETTEXT: GetWindowText never reads another program's controls.
public static string Text(IntPtr window) { var text = new StringBuilder(4096); IntPtr done; SendMessageTimeout(window, 0x000D, (IntPtr)text.Capacity, text, 2, 2000, out done); return text.ToString(); }
public static IntPtr[] Parts(IntPtr window, string kind) {
    var found = new List<IntPtr>();
    EnumChildWindows(window, (part, state) => { if (kind == null || Class(part) == kind) found.Add(part); return true; }, IntPtr.Zero);
    return found.ToArray();
}
// WM_COMMAND, as the button says it: BM_CLICK may be lost on a box that is not the active one. The low word only: Inno
// Setup's own buttons have their handle for a number, and the high word would say something else than a click.
public static void Press(IntPtr box, IntPtr button) { PostMessage(box, 0x0111, (IntPtr)(GetDlgCtrlID(button) & 0xFFFF), button); }
'@
# The uninstaller as a person goes through it: each message box read, then answered by the first answer whose key is in its
# text (a box is answered once). What it said, in order; it ends when the uninstaller does. With the installer's light and
# dark style, Inno Setup draws the boxes itself (TTaskDialogForm); they are Windows' own (#32770) with a contrast theme.
function Uninstallers { @(Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.ProcessName -like '_iu*' -or $_.ProcessName -like '_unins*' -or $_.ProcessName -like 'unins0*' }) }
# What the uninstaller shows, whole: for a failure only.
function Seen {
    foreach ($one in Uninstallers) {
        "process $($one.Id) $($one.ProcessName) $($one.Path)"
        foreach ($handle in [Mira.Windows]::Of(@($one.Id))) {
            "  window [$([Mira.Windows]::Class($handle))] $([Mira.Windows]::Text($handle))"
            foreach ($part in [Mira.Windows]::Parts($handle, [NullString]::Value)) { "    [$([Mira.Windows]::Class($part))] $([Mira.Windows]::Text($part))" }
        }
    }
}
function Uninstall([string]$exe, [System.Collections.Specialized.OrderedDictionary]$answers) {
    Start-Process -FilePath $exe
    $said = @(); $done = @{}; $deadline = (Get-Date).AddSeconds(150); $gone = 0
    while ($gone -lt 8) {
        if ((Get-Date) -gt $deadline) { Seen | Out-Host; throw "FAIL the uninstaller did not end. It said: $($said -join ' // ')" }
        Start-Sleep -Milliseconds 250
        $ids = @(Uninstallers | ForEach-Object Id)
        if ($ids.Count -eq 0) { $gone++; continue }
        $gone = 0
        foreach ($handle in [Mira.Windows]::Of($ids)) {
            if ([Mira.Windows]::Class($handle) -notin '#32770', 'TTaskDialogForm' -or $done.ContainsKey($handle)) { continue }
            $text = ('Static', 'TNewStaticText' | ForEach-Object { [Mira.Windows]::Parts($handle, $_) } | ForEach-Object { [Mira.Windows]::Text($_) } | Where-Object { $_ }) -join "`n"
            $answer = $answers.Keys | Where-Object { $text.Contains($_) } | Select-Object -First 1
            if (-not $answer) { if ($text) { Seen | Out-Host; throw "FAIL an unexpected message: $text" }; continue }
            $button = 'Button', 'TNewButton' | ForEach-Object { [Mira.Windows]::Parts($handle, $_) } | Where-Object { [Mira.Windows]::Text($_).Replace('&', '') -eq $answers[$answer] } | Select-Object -First 1
            if (-not $button) { continue }
            $done[$handle] = $true; $said += $text
            # The log's console does not know every character: said by their numbers.
            Write-Host "---`n$([regex]::Replace($text, '[^\x00-\x7F]', { '\u{0:X4}' -f [int][char]$args[0].Value }))`n--- $($answers[$answer])"
            [Mira.Windows]::Press($handle, $button)
        }
    }
    return $said
}
function Install {
    $run = Start-Process -FilePath $Setup -ArgumentList '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LANG=english /MERGETASKS="!mpvengine"' -PassThru -Wait
    if ($run.ExitCode -ne 0 -or -not (Test-Path $uninstallKey)) { throw "FAIL installed (exit $($run.ExitCode))" }
    $folder = ([string](Get-ItemProperty $uninstallKey).InstallLocation).TrimEnd('\')
    New-Item -ItemType Directory -Path (Join-Path $folder 'data\qbittorrent') -Force | Out-Null
    Set-Content -LiteralPath (Join-Path $folder 'data\settings.json') -Value '{"SeenVersion":"0.9.0"}' -Encoding ascii
    Set-Content -LiteralPath $open -Value '' ; Set-Content -LiteralPath $asked -Value ''
    return $folder
}

# 1.
$folder = Install; $mira = Join-Path $folder 'Mira.exe'
if (-not (Test-Path $runKey)) { New-Item -Path $runKey -Force | Out-Null }
Set-ItemProperty -Path $runKey -Name 'Mira' -Value "`"$mira`" --at-sign-in"
$own = Start-Process -FilePath (Join-Path $qbittorrent 'qbittorrent.exe') -ArgumentList "`"--profile=$folder\data\qbittorrent`"" -WindowStyle Hidden -PassThru
$other = Start-Process -FilePath (Join-Path $qbittorrent 'qbittorrent.exe') -ArgumentList '--profile=C:\Another' -WindowStyle Hidden -PassThru
Start-Process -FilePath $mira -ArgumentList '--at-sign-in' -WorkingDirectory $folder
Check (Wait-For { (Running $mira).Count -eq 1 } 30) 'Mira runs by the clock'
# Its start: long enough for its window and its pipe to be there, as after a sign-in.
Start-Sleep -Seconds 12
Check ((Running $mira).Count -eq 1) 'still there 12 s later'
$clock = [Diagnostics.Stopwatch]::StartNew()
$said = Uninstall (Join-Path $folder 'unins000.exe') ([ordered]@{ 'completely remove Mira' = 'Yes'; "Also delete Mira's data" = 'Yes'; 'This stays on this PC' = 'OK'; 'successfully removed' = 'OK'; 'still open' = 'Cancel' })
Write-Output "Uninstalled in $([int]$clock.Elapsed.TotalSeconds) s, messages answered at once"
$left = [string]($said | Where-Object { $_.Contains('This stays on this PC') })
Check ((Running $mira).Count -eq 0) 'Mira has left'
Check (-not (Test-Path $uninstallKey) -and (-not (Test-Path -LiteralPath $folder) -or @(Get-ChildItem -LiteralPath $folder -Recurse -Force).Count -eq 0)) 'no file of it stays, its data deleted as asked'
Check ($null -eq (Get-ItemProperty -Path $runKey -ErrorAction SilentlyContinue).Mira) 'nothing of it starts at sign-in'
$calls = @(Get-Content -LiteralPath $asked | Where-Object { $_ -match ' off$|reset' })
Check ($calls.Count -eq 1 -and $calls[0] -eq 'funnel --yes --https=443 --set-path=/Mira off' -and -not (Test-Path -LiteralPath $open)) "the public link closed, /Mira alone: $($calls -join ' | ')"
Check ($own.HasExited -and -not $other.HasExited) 'the qBittorrent of its profile ended with its data, another one goes on'
Check ($left.Contains('Mira\Disk health') -and $left.Contains('Settings > Apps > qBittorrent') -and -not $left.Contains('tailscale')) 'said to stay: the disk health check and qBittorrent, not the link'
$other.Kill()

# 2.
Set-Content -LiteralPath (Join-Path $tailscale 'refuse') -Value ''
$folder = Install
$said = Uninstall (Join-Path $folder 'unins000.exe') ([ordered]@{ 'completely remove Mira' = 'Yes'; "Also delete Mira's data" = 'No'; 'This stays on this PC' = 'OK'; 'successfully removed' = 'OK'; 'still open' = 'Cancel' })
$left = [string]($said | Where-Object { $_.Contains('This stays on this PC') })
Check ($left.Contains('tailscale funnel --https=443 --set-path=/Mira off')) 'Tailscale refused: said, with the command'
Check (-not (Test-Path $uninstallKey) -and (Test-Path -LiteralPath (Join-Path $folder 'data\settings.json'))) 'uninstalled all the same, the data kept as asked'
if ($failed.Count -gt 0) { throw "FAIL $($failed -join ' | ')" }
