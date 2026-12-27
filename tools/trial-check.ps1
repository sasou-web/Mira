param([Parameter(Mandatory)][string]$Server, [string]$User = 'mira', [string]$Password = 'mira-check',
    [Parameter(Mandatory)][string]$OldCheck, [Parameter(Mandatory)][string]$NewCheck, [Parameter(Mandatory)][string]$Media,
    [Parameter(Mandatory)][string]$OldPackages, [Parameter(Mandatory)][string]$NewPackages, [string]$Old = '0.9.35', [string]$New = '0.9.36',
    [string]$FinalPackages = '', [string]$PublicKeyFile = '', [string]$TestServer = '', [string]$Final = '1.0.0', [Parameter(Mandatory)][string]$Work, [switch]$Portable, [int]$Port = 18098)
# Throwaway check (never on main): a trial Mira put over the published one with what a person has (a real sign-in to a real
# Jellyfin, two accounts, settings, a film kept on the PC, a place in a film, downloads sorted), then the published one put back,
# with the same data and with the copy made before, then the trial updated by itself to a test 1.0.0.
# $OldCheck and $NewCheck are Mira.exe built with their checks (Checks/MainWindow.TrialCheck.cs in both): they make the data and say
# what they find of it. Everything a person runs is the PACKAGED Mira: Jellyfin's own list of devices says which version came.
# With -Portable, the single-file Mira replaced by hand, for a PC where Mira is installed. Windows PowerShell 5.1 and PowerShell 7.
$ErrorActionPreference = 'Stop'; $ProgressPreference = 'SilentlyContinue'
$Work = [IO.Path]::GetFullPath($Work); New-Item -ItemType Directory -Force -Path $Work | Out-Null
$script:failed = 0; $clock = [Diagnostics.Stopwatch]::StartNew()
function Say([string]$text) { Write-Host ('[{0,6:F1}] {1}' -f $clock.Elapsed.TotalSeconds, $text) }
function End-Miras { $ours = @(Get-Process -Name 'Mira' -ErrorAction SilentlyContinue | Where-Object { try { $_.Path -like "$place*" } catch { $false } }); if ($ours.Count) { $ours | Stop-Process -Force -ErrorAction SilentlyContinue; Start-Sleep -Seconds 2 } }
function Scene([string]$name, [scriptblock]$body) { try { & $body; Say "PASS $name" } catch { $script:failed++; Say "FAIL $name : $($_.Exception.Message)"; End-Miras } }
function Wait-For([scriptblock]$condition, [int]$seconds) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) { if (& $condition) { return $true }; Start-Sleep -Milliseconds 500 }
    return [bool](& $condition)
}
$plain = 'MediaBrowser Client="Mira trial check", Device="CI", DeviceId="mira-trial-check", Version="1.0"'
$login = Invoke-RestMethod -Method Post -Uri "$Server/Users/AuthenticateByName" -Headers @{ Authorization = $plain } -ContentType 'application/json' -Body (@{ Username = $User; Pw = $Password } | ConvertTo-Json)
$admin = @{ Authorization = "$plain, Token=`"$($login.AccessToken)`"" }
function Ask([string]$path) { $answer = Invoke-RestMethod -Uri "$Server/$path" -Headers $admin; return $answer }
if (-not (@(Ask 'Users') | ForEach-Object { $_ } | Where-Object { $_.Name -eq 'Sam' })) {
    Invoke-RestMethod -Method Post -Uri "$Server/Users/New" -Headers $admin -ContentType 'application/json' -Body (@{ Name = 'Sam'; Password = 'sam-check' } | ConvertTo-Json) | Out-Null
}
function Extension-Now { $plugin = @(Ask 'Plugins') | ForEach-Object { $_ } | Where-Object { $_.Name -eq 'Mira' }; return ($plugin | ForEach-Object { "$($_.Version) $($_.Status)" }) -join ', ' }
function Repositories-Now { return (@(Ask 'Repositories') | ForEach-Object { $_ } | ForEach-Object { "$($_.Name)=$($_.Url)" }) -join '; ' }
$extension = Extension-Now; $repositories = Repositories-Now
Say "Jellyfin $((Ask 'System/Info').Version) at $Server; extension: $extension; repositories: $repositories"
# On a PC where Mira downloads: downloads of its own, never this PC's, which a trial Mira would read and could sort.
$env:TORLINK_STATE_DIR = Join-Path $Work 'torlink'

$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{7D5E2C41-9B8A-4F63-A1E7-3C5B9D2F8A64}_is1'
if (-not $Portable -and (Test-Path $uninstallKey)) { throw 'Mira is installed on this PC: only -Portable here.' }
$place = Join-Path $Work 'installed'; $data = Join-Path $place 'data'; $exe = Join-Path $place 'Mira.exe'; $copy = Join-Path $Work 'copy-of-data'; $seen = Join-Path $Work 'seen'
foreach ($folder in $place, $copy, $seen) { if (Test-Path -LiteralPath $folder) { Remove-Item -LiteralPath $folder -Recurse -Force } }
New-Item -ItemType Directory -Force -Path $place, $seen | Out-Null
function Version-Of([string]$file) { if (Test-Path -LiteralPath $file) { [Diagnostics.FileVersionInfo]::GetVersionInfo($file).FileVersion } }
function Put([string]$packages, [string]$version) {
    if ($Portable) { Copy-Item -LiteralPath (Join-Path $packages "Mira-$version-win-x64-portable.exe") -Destination $exe -Force }
    else {
        $run = Start-Process -FilePath (Join-Path $packages "Mira-$version-win-x64-setup.exe") -ArgumentList "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /MERGETASKS=`"!mpvengine`" /DIR=`"$place`" /LOG=`"$Work\setup-$version.log`"" -PassThru; $null = $run.Handle
        if (-not $run.WaitForExit(180000)) { $run.Kill(); throw "setup $version still running after 3 min" }
        if ($run.ExitCode -ne 0) { throw "setup $version ended with $($run.ExitCode)" }
    }
    if ((Version-Of $exe) -ne "$version.0") { throw "$version expected in place, found $(Version-Of $exe)" }
}
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type @'
using System; using System.Runtime.InteropServices; using System.Text;
public static class TrialWindows {
    delegate bool Seen(IntPtr window, IntPtr state);
    [DllImport("user32.dll")] static extern bool EnumWindows(Seen seen, IntPtr state);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder text, int length);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, uint message, IntPtr wide, IntPtr low);
    // WM_CLOSE to the window of this process called "Mira", on the desktop this script runs on.
    public static bool Close(int process) {
        bool sent = false;
        EnumWindows((window, state) => {
            uint owner; GetWindowThreadProcessId(window, out owner); if (owner != (uint)process) return true;
            StringBuilder text = new StringBuilder(64); GetWindowText(window, text, 64); if (text.ToString() != "Mira") return true;
            sent = PostMessage(window, 0x10, IntPtr.Zero, IntPtr.Zero); return false;
        }, IntPtr.Zero);
        return sent;
    }
}
'@
# What the window says, as a screen reader hears it.
function Words([int]$processId) {
    $automation = [System.Windows.Automation.AutomationElement]; $words = @()
    $windows = $automation::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, (New-Object System.Windows.Automation.PropertyCondition($automation::ProcessIdProperty, $processId)))
    $text = New-Object System.Windows.Automation.PropertyCondition($automation::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)
    foreach ($window in $windows) { foreach ($element in $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, $text)) { try { if (-not $element.Current.IsOffscreen -and $element.Current.Name) { $words += $element.Current.Name } } catch { } } }
    return $words | Select-Object -Unique
}
# The packaged Mira opened on the data as a person's: signed in by itself, seen by Jellyfin at this version; what its window says.
# Installed: no argument at all, its data beside it, GitHub's own feed, the upkeep of the extension ("--offscreen" would leave the
# upkeep out, "--data" the feed). With -Portable, "--data" alone: nothing of it is registered on this PC. The windows show: run
# this script on a hidden desktop where someone could see them.
function Open-Mira([string]$version, [int]$stay, [string]$feed = '') {
    $since = [DateTime]::UtcNow; $device = (Get-Content -LiteralPath (Join-Path $data 'device-id') -Raw).Trim()
    $start = @{ FilePath = $exe; WorkingDirectory = $place; PassThru = $true }; if ($Portable -or $feed) { $start.ArgumentList = "--data `"$data`"$feed" }
    $process = Start-Process @start; $null = $process.Handle; $script:opened = $process
    $came = Wait-For { $script:opened.Refresh(); if ($script:opened.HasExited) {
            # Started as an administrator, Mira hands over to a start with the person's own rights.
            Start-Sleep -Seconds 4
            $other = Get-Process -Name 'Mira' -ErrorAction SilentlyContinue | Where-Object { try { $_.Path -like "$place*" } catch { $false } } | Select-Object -First 1
            if (-not $other) { throw "Mira $version ended by itself (code $($script:opened.ExitCode))" }; $null = $other.Handle; $script:opened = $other }
        @(Ask 'Sessions') | ForEach-Object { $_ } | Where-Object { $_.DeviceId -eq $device -and $_.ApplicationVersion -eq $version -and $_.UserName -eq $User -and ([DateTime]$_.LastActivityDate).ToUniversalTime() -gt $since } } 90
    $process = $script:opened
    if (-not $came) { throw "Jellyfin did not see Mira $version signed in as $User within 90 s; the window says: $((Words $process.Id) -join ' | ')" }
    Start-Sleep -Seconds $stay; $process.Refresh(); if ($process.HasExited) { throw "Mira $version ended by itself (code $($process.ExitCode))" }
    $words = Words $process.Id; Say "      Mira $version says: $(($words | Select-Object -First 60) -join ' | ')"
    return $process
}
# The window called "Mira" first: on a hidden desktop, CloseMainWindow can name another window of the process.
function Close-Mira($process) {
    $process.Refresh(); if (-not $process.HasExited -and -not [TrialWindows]::Close($process.Id)) { $null = $process.CloseMainWindow() }
    if (-not $process.WaitForExit(60000)) { $process.Kill(); throw 'Mira did not close in 60 s' }
    if ($process.ExitCode -ne 0) { throw "Mira closed with $($process.ExitCode)" }
}
function Look([string]$check, [string]$name, [string]$mode = 'look', [string]$on = $data, [switch]$Play) {
    $env:MIRA_TRIAL = $mode; $env:MIRA_TRIAL_NAME = $name; $env:MIRA_TRIAL_PLAY = $(if ($Play) { '1' } else { '' })
    $env:MIRA_CHECK_SERVER = $Server; $env:MIRA_CHECK_USER = $User; $env:MIRA_CHECK_PASSWORD = $Password; $env:DOTNET_DISABLE_GUI_ERRORS = '1'
    $run = Start-Process -FilePath $check -ArgumentList "--data `"$on`" --server-check `"$seen`"" -PassThru; $null = $run.Handle
    if (-not $run.WaitForExit(420000)) { $run.Kill(); throw "$name still running after 7 min" }
    $file = Join-Path $seen "$name.txt"; if (-not (Test-Path -LiteralPath $file)) { throw "$name wrote nothing (code $($run.ExitCode))" }
    $lines = @(Get-Content -LiteralPath $file -Encoding UTF8)
    if ($lines[-1] -ne 'DONE') { throw "$name : $($lines | Where-Object { $_ -like 'FAIL*' } | Select-Object -First 1) $($lines | Select-Object -Last 3)" }
    return $lines
}
# Settings a version writes for itself: what it last said or did, not a choice of the person's.
$own = '^setting (MiraWebUpdated|MiraWebServed|LastVersion|.*Seen.*|.*Told.*|Window.*|LastAnnounced.*|NewEpisodes.*|.*Since|ChoicesOf):'
function Compare-Seen([string[]]$before, [string[]]$after, [string]$what) {
    if (@($before).Count -lt 20) { throw "$what : nothing to compare" }
    $lost = @($before | Where-Object { $_ -ne 'DONE' -and $_ -notlike 'made:*' -and $_ -notin $after }); $extra = @($after | Where-Object { $_ -ne 'DONE' -and $_ -notlike 'made:*' -and $_ -notlike 'PLAYED*' -and $_ -notin $before })
    foreach ($line in $lost) { Say "      - $line" }; foreach ($line in $extra) { Say "      + $line" }
    $wrong = @($lost | Where-Object { $_ -notmatch $own }) + @($extra | Where-Object { $_ -like 'SET ASIDE*' }); if ($wrong.Count) { throw "$what : $($wrong.Count) thing(s) lost or changed: $($wrong -join ' / ')" }
    Say "      $what : $(@($before).Count) things compared, $($lost.Count) differ"
}
function Log-Has([string]$pattern) { $log = Join-Path $data 'updates\update.log'; return (Test-Path -LiteralPath $log) -and ((Get-Content -LiteralPath $log -Encoding UTF8 -Raw) -match $pattern) }
function Server-Unchanged {
    $now = Extension-Now; if ($now -ne $extension) { throw "the extension changed: $extension, now $now" }
    $now = Repositories-Now; if ($now -ne $repositories) { throw "Jellyfin's repositories changed: $repositories, now $now" }
}
function Troubles { $log = Join-Path $data 'errors.log'; if (Test-Path -LiteralPath $log) { Say '      errors.log:'; Get-Content -LiteralPath $log -Encoding UTF8 -Tail 25 | ForEach-Object { Write-Host "        $_" } } else { Say '      no errors.log' } }

try {
    $script:before = @()
    Scene "$Old makes what a person has (a sign-in, two accounts, settings, a kept film, a place in a film, downloads sorted)" {
        & (Join-Path $PSScriptRoot 'mpv-engine.ps1') -Work $Work -ProfileFolder $data
        $film = Get-ChildItem -LiteralPath $Media -Recurse -File | Where-Object { $_.Extension -in '.mkv', '.webm' } | Select-Object -First 1
        $file = $film.FullName.Replace('\', '\\'); $root = (Split-Path $film.DirectoryName).Replace('\', '\\'); $folder = $film.DirectoryName.Replace('\', '\\')
        $entries = foreach ($one in @(@('a', 'Imported', $true), @('b', 'Conflict', $false), @('c', 'Ignored', $false))) {
            "{`"Id`":`"$($one[0] * 40)`",`"Name`":`"Trial.$($one[0]).2020.1080p.WEB-DL.x264-NOTAG`",`"CompletedAt`":`"2026-12-20T10:00:00+00:00`",`"State`":`"$($one[1])`",`"Kind`":`"Movie`",`"Title`":`"Trial $($one[0])`",`"LibraryRoot`":`"$root`",`"Folders`":[`"$folder`"],`"Files`":[{`"RelativePath`":`"film.mkv`",`"Destination`":`"$file`",`"Role`":`"video`",`"Found`":false}],`"Method`":`"Move`",`"MovedOut`":$($one[2].ToString().ToLower()),`"Attempts`":1,`"Notified`":true,`"UpdatedAt`":`"2026-12-20T10:01:00+00:00`"}"
        }
        [IO.File]::WriteAllText((Join-Path $data 'torlink-imports.json'), "{`"Baseline`":`"2026-12-01T00:00:00+00:00`",`"Entries`":[$($entries -join ',')],`"Expected`":[],`"Replacements`":[],`"Hints`":[]}")
        [void](Look $OldCheck '1-made' 'make')
    }
    if ($script:failed) { throw 'nothing to compare' }
    Scene "the packaged $Old opens on it, signed in" { Put $OldPackages $Old; $mira = Open-Mira $Old 40; Close-Mira $mira; $script:before = Look $OldCheck '2-before'; $script:before | ForEach-Object { Write-Host "        $_" } }
    Copy-Item -LiteralPath $data -Destination $copy -Recurse
    Scene "$New over ${Old}: signed in by itself, no message, the newest version for it, the server untouched" {
        Put $NewPackages $New; $mira = Open-Mira $New 100
        if ($Portable) { Say "      (its updates are not looked at here: --data)" }
        else {
            Say "      update.log: $(@(Get-Content -LiteralPath (Join-Path $data 'updates\update.log') -Encoding UTF8 -Tail 6 -ErrorAction SilentlyContinue) -join ' / ')"
            if (-not (Log-Has "jour \($([regex]::Escape($New))\)")) { throw "Mira $New did not find itself up to date" }
        }
        if (Log-Has "pr.te : $([regex]::Escape($Old))") { throw "Mira $New prepared $Old as an update" }
        Close-Mira $mira; Server-Unchanged; Troubles
    }
    if (Test-Path -LiteralPath (Join-Path $OldPackages 'mira-update.json')) {
        Scene "$New is not taken back to $Old by a feed that offers the published ${Old}, signed with Mira's own key" {
            $feed = Start-Process -FilePath $TestServer -ArgumentList "--update-server `"$OldPackages`" $Port $Old" -WindowStyle Hidden -PassThru
            try {
                Start-Sleep -Seconds 2; $log = Join-Path $data 'updates\update.log'; $lines = @(Get-Content -LiteralPath $log -Encoding UTF8 -ErrorAction SilentlyContinue).Count
                $mira = Open-Mira $New 20 " --update-feed http://127.0.0.1:$Port/releases"; Close-Mira $mira
                $said = @(Get-Content -LiteralPath $log -Encoding UTF8 -ErrorAction SilentlyContinue | Select-Object -Skip $lines); Say "      update.log: $($said -join ' / ')"
                if (-not ($said -match "jour \($([regex]::Escape($New))\)") -or $said -match "pr.te :") { throw "$New did not refuse $Old" }
            } finally { if (-not $feed.HasExited) { $feed.Kill() } }
        }
    }
    Scene "$New finds everything $Old had" { Compare-Seen $script:before (Look $NewCheck '3-trial') "$Old then $New" }
    Scene "$Old put back with the same data: signed in, everything there" {
        Put $OldPackages $Old; $mira = Open-Mira $Old 40; Close-Mira $mira; Server-Unchanged; Compare-Seen $script:before (Look $OldCheck '4-back') "$Old again, same data"; Troubles
    }
    Scene "$Old put back with the copy made before $New" {
        Remove-Item -LiteralPath $data -Recurse -Force; Copy-Item -LiteralPath $copy -Destination $data -Recurse
        $mira = Open-Mira $Old 20; Close-Mira $mira; Compare-Seen $script:before (Look $OldCheck '5-copy') "$Old again, the copy"
    }
    if ($FinalPackages) {
        Scene "$New updates itself to $Final when it closes, everything still there, the kept film plays" {
            Put $NewPackages $New; $public = (Get-Content -LiteralPath $PublicKeyFile -Raw).Trim()
            $kind = $(if ($Portable) { 'portable' } else { 'setup' }); $feed = Start-Process -FilePath $TestServer -ArgumentList "--update-server `"$FinalPackages`" $Port $Final" -WindowStyle Hidden -PassThru
            try {
                Start-Sleep -Seconds 2; $asked = " --update-feed http://127.0.0.1:$Port/releases --update-key $public"
                $mira = Open-Mira $New 5 $asked
                if (-not (Wait-For { Log-Has "pr.te : $([regex]::Escape($Final)) \(Mira-$([regex]::Escape($Final))-win-x64-$kind" } 120)) { throw "$Final not found, downloaded and verified" }
                Close-Mira $mira
                if (-not (Wait-For { (Version-Of $exe) -eq "$Final.0" -and @(Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.ProcessName -like 'Mira-*-win-x64-setup*' }).Count -eq 0 } 180)) { throw "$Final in place after closing (found $(Version-Of $exe))" }
                Start-Sleep -Seconds 3; $mira = Open-Mira $Final 30 $asked; Close-Mira $mira; Server-Unchanged
                $last = Look $NewCheck '6-final' -Play; Compare-Seen $script:before $last "$Final"; if (-not ($last -contains 'PLAYED from this PC: True')) { throw 'the kept film did not play from this PC' }
                Troubles
            } finally { if (-not $feed.HasExited) { $feed.Kill() } }
        }
    }
}
catch { $script:failed++; Say "FAIL $($_.Exception.Message)"; Troubles }
finally {
    End-Miras
    if (-not $Portable -and (Test-Path -LiteralPath (Join-Path $place 'unins000.exe'))) { Start-Process -FilePath (Join-Path $place 'unins000.exe') -ArgumentList '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' | Out-Null; [void](Wait-For { -not (Test-Path $uninstallKey) } 90) }
    # Jellyfin's own word on what went wrong for these Miras.
    try { @(Ask 'System/Logs') | ForEach-Object { $_ } | Sort-Object DateModified -Descending | Select-Object -First 1 | ForEach-Object { $log = Invoke-RestMethod -Uri "$Server/System/Logs/Log?name=$([uri]::EscapeDataString($_.Name))" -Headers $admin; $wrong = @($log -split "`n" | Where-Object { $_ -match '\[ERR\]' }); Say "Jellyfin's log: $($wrong.Count) errors"; $wrong | Group-Object { $_ -replace '^\S+ \S+ ', '' } | Sort-Object Count -Descending | Select-Object -First 12 | ForEach-Object { Write-Host "        $($_.Count) x $($_.Name)" } } } catch { Say "Jellyfin's log not read: $($_.Exception.Message)" }
}
Say "END $script:failed failed"
if ($script:failed) { exit 1 }
exit 0
