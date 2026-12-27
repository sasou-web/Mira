param([Parameter(Mandatory)][string]$New)
# Throwaway: the new installer used by hand, with the real Mira (the published 0.9.35, then a test build numbered 1.0.0), on
# a clean Windows of GitHub only. Nothing here is silent for a person: real clicks, real windows, no argument to Mira.
$ErrorActionPreference = 'Continue'
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'Only on a throwaway Windows of GitHub Actions.' }
. $PSScriptRoot/desk.ps1
$global:Shots = Join-Path $env:RUNNER_TEMP 'shots'; $global:Step = 0; New-Item -ItemType Directory -Force $global:Shots | Out-Null
$App = "$env:LOCALAPPDATA\Programs\Mira"; $Exe = "$App\Mira.exe"; $Data = "$App\data"
$Key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{7D5E2C41-9B8A-4F63-A1E7-3C5B9D2F8A64}_is1'
$NewSetup = "$New\Mira-1.0.0-win-x64-setup.exe"; $OldSetup = "$env:RUNNER_TEMP\Mira-0.9.35-win-x64-setup.exe"
$ProgressPreference = 'SilentlyContinue'
Invoke-WebRequest -Uri 'https://github.com/sasou-web/Mira/releases/download/v0.9.35/Mira-0.9.35-win-x64-setup.exe' -OutFile $OldSetup
$script:bad = 0
function Check([bool]$ok, [string]$what) { if ($ok) { "PASS $what" } else { $script:bad++; "FAIL $what"; Picture "fail$($script:bad)" } }
function Until([scriptblock]$that, [int]$seconds) { $end = (Get-Date).AddSeconds($seconds); while ((Get-Date) -lt $end) { if (& $that) { return $true }; Start-Sleep -Milliseconds 120 }; [bool](& $that) }
function Picture([string]$name) {
    $global:Step++; Shot $name 900; $file = Get-ChildItem $global:Shots "$global:Step-*.jpg" | Select-Object -First 1
    "PICTURE $($file.Name) " + [Convert]::ToBase64String([IO.File]::ReadAllBytes($file.FullName))
}
function Wizard { foreach ($t in Tops) { if ($t.Current.ClassName -eq 'TWizardForm') { return $t } } }
# A button of the installer itself, or of its question, by a real click: never the title bar's, nor Mira's own.
function Tap([string]$name, [int]$wait = 10) {
    $found = $null
    $null = Until { foreach ($t in Tops) { if ($t.Current.ClassName -in 'TWizardForm', 'TTaskDialogForm', '#32770') { foreach ($e in $t.FindAll('Descendants', [System.Windows.Automation.Automation]::ControlViewCondition)) { try { $c = $e.Current; if ($c.ClassName -match '^(TNew|TBitmap|Button)' -and -not $c.IsOffscreen -and $c.IsEnabled -and $c.Name.Replace('&', '') -eq $name) { $script:hit = $e; return $true } } catch { } } } }; $false } $wait
    $found = $script:hit; $script:hit = $null; if (-not $found) { "NOT ON SCREEN: $name"; return }
    $r = $found.Current.BoundingRectangle; [Desk]::Click([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2), $false, $false); Start-Sleep -Milliseconds 300; "clicked: $name"
}
# A button of the installer, pressable or not.
function Button([string]$name) { $w = Wizard; if ($w) { foreach ($e in $w.FindAll('Descendants', [System.Windows.Automation.Automation]::ControlViewCondition)) { try { $c = $e.Current; if ($c.ClassName -eq 'TNewButton' -and $c.Name.Replace('&', '') -eq $name) { return $e } } catch { } } } }
Add-Type -TypeDefinition @'
using System; using System.Runtime.InteropServices;
public static class Slow {
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr window, int message, IntPtr first, IntPtr second);
  [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr CreateJobObject(IntPtr a, string name);
  [DllImport("kernel32.dll", SetLastError = true)] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
  [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetInformationJobObject(IntPtr job, int kind, uint[] info, int size);
  static IntPtr job;
  // The installer given a small share of the processor: its copy lasts as long as on a slow PC.
  public static bool Down(IntPtr process, uint hundredths) { job = CreateJobObject(IntPtr.Zero, null); return Rate(hundredths) && AssignProcessToJobObject(job, process); }
  public static bool Rate(uint hundredths) { return SetInformationJobObject(job, 15, new uint[] { 5, hundredths }, 8); }
}
'@
function SlowDown([uint32]$share = 200) { $all = @(Setups | Where-Object { (Wizard) -and $_.Id -eq (Wizard).Current.ProcessId }); foreach ($p in $all) { "slowed: $($p.ProcessName) $([Slow]::Down($p.Handle, $share))" } }
function Dialogs { $own = @(Setups).Id; foreach ($t in Tops) { $c = $t.Current; if ($c.ClassName -ne 'TWizardForm' -and $c.ProcessId -in $own) { "$($c.ClassName) '$($c.Name)' $($c.BoundingRectangle)" } } }
function Changed([hashtable]$before) { $n = 0; foreach ($pair in (Files).GetEnumerator()) { $was = $before[$pair.Key]; if (-not $was -or $was.LastWriteTimeUtc -ne $pair.Value.LastWriteTimeUtc) { $n++ } }; $n }
# The installer in front, or no key at all: Alt+F4 elsewhere would close this Windows' own console.
function InFront { $w = Wizard; if (-not $w) { return $false }; $h = [IntPtr]$w.Current.NativeWindowHandle; [Desk]::SetForegroundWindow($h) | Out-Null; Start-Sleep -Milliseconds 150; [Desk]::GetForegroundWindow() -eq $h }
# Every way a person has to stop an update while it copies: its Cancel, Escape, the window's cross, Alt+F4.
function TryToStop([hashtable]$before) {
    $cancel = Button 'Cancel'; Check ([bool]$cancel) 'Cancel is on the page'; Check ($cancel -and -not $cancel.Current.IsEnabled) 'Cancel is greyed'; Picture 'stop'
    foreach ($way in 'Escape', 'Alt+F4', 'cross', 'Cancel', 'close message') {
        $w = Wizard; $n = Changed $before; if (-not $w -or (Button 'Open Mira')) { "$way : too late, the copy is over"; continue }; $front = InFront
        $f = $w.Current.BoundingRectangle; $r = $cancel.Current.BoundingRectangle
        if ($way -eq 'Cancel') { [Desk]::Click([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2), $false, $false) }
        elseif ($way -eq 'cross') { [Desk]::Click([int]($f.Right - 22), [int]($f.Top + 14), $false, $false) }
        elseif ($way -eq 'close message') { [Slow]::PostMessage([IntPtr]$w.Current.NativeWindowHandle, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null }
        elseif (-not $front) { "$way : not tried, the installer is not in front"; continue }
        elseif ($way -eq 'Escape') { Press '{ESC}' } else { Press '%{F4}' }
        Start-Sleep -Milliseconds 300; $asked = @(Dialogs); $after = Changed $before
        "$way : in front $front, files changed $n then $after, installer there $([bool](Wizard)), other windows of it: $($asked -join '; ')"
        # Ended by itself meanwhile (a whole copy): said, not a failure.
        if (-not (Wizard) -and (Version) -eq '1.0.0.0' -and $after -ge 85) { "$way : the copy ended by itself meanwhile"; continue }
        Check ((Wizard) -and $asked.Count -eq 0) "$way does not stop it"
    }
    $script:kept = Changed $before; "slowed no more: $([Slow]::Rate(10000)), $($script:kept) files changed"
}
function Mira { @(Get-Process Mira -ErrorAction SilentlyContinue | Where-Object { try { $_.Path -eq $Exe } catch { $false } }) }
function Shown { [bool](Mira | Where-Object { $_.Refresh(); $_.MainWindowHandle -ne [IntPtr]::Zero }) }
function Setups { @(Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.ProcessName -like 'Mira-*setup*' }) }
function Version { if (Test-Path $Exe) { [Diagnostics.FileVersionInfo]::GetVersionInfo($Exe).FileVersion } }
function Leave { foreach ($m in Mira) { $null = $m.CloseMainWindow() }; if (-not (Until { -not (Mira) } 25)) { Mira | Stop-Process -Force -ErrorAction SilentlyContinue; 'Mira did not leave by its cross (put away by the clock, perhaps): stopped' } }
function Files { $all = @{}; Get-ChildItem $App -Recurse -File -Force | Where-Object { $_.FullName -notlike "$Data\*" -and $_.Name -notlike 'unins*' } | ForEach-Object { $all[$_.FullName.Substring($App.Length + 1)] = $_ }; $all }
function Hashes { $all = @{}; foreach ($pair in (Files).GetEnumerator()) { $all[$pair.Key] = (Get-FileHash $pair.Value.FullName).Hash }; $all }
function Remove-All {
    Setups | Stop-Process -Force -ErrorAction SilentlyContinue; Mira | Stop-Process -Force -ErrorAction SilentlyContinue; Start-Sleep 1
    if (Test-Path "$App\unins000.exe") { Start-Process "$App\unins000.exe" -ArgumentList '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART'; Until { -not (Test-Path "$App\unins000.exe") } 60 | Out-Null; Start-Sleep 2 }
    Remove-Item $App -Recurse -Force -ErrorAction SilentlyContinue; Remove-Item $Key -Recurse -ErrorAction SilentlyContinue; Remove-Item ([Environment]::GetFolderPath('Desktop') + '\Mira.lnk') -ErrorAction SilentlyContinue
}
function Old {
    Remove-All
    $run = Start-Process $OldSetup -ArgumentList '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /MERGETASKS="!mpvengine"' -PassThru -Wait
    New-Item -ItemType Directory $Data -Force | Out-Null; [IO.File]::WriteAllText("$Data\settings.json", '{"Volume":37,"AutoNext":false,"SubtitleLanguage":"eng"}')
    "$([IO.Path]::GetFileName($OldSetup)) installed: code $($run.ExitCode), version $(Version)"
}
function Kept { try { $s = Get-Content "$Data\settings.json" -Raw | ConvertFrom-Json; $s.Volume -eq 37 -and $s.AutoNext -eq $false } catch { $false } }
function Errors { if (Test-Path "$Data\errors.log") { '--- errors.log'; Get-Content "$Data\errors.log" -Tail 12 } }
# What is in the folder, against the two whole versions.
function Mixed([hashtable]$old, [hashtable]$new) {
    $here = Hashes; $o = $n = $same = $other = $left = 0; $gone = @(); $names = @()
    foreach ($name in @($old.Keys + $new.Keys | Select-Object -Unique)) {
        $h = $here[$name]
        if ($old[$name] -eq $new[$name]) { if ($h -eq $old[$name]) { $same++ } else { $other++; $names += $name } }
        elseif ($null -eq $h) { if ($old[$name]) { $gone += $name } }
        elseif (-not $new[$name] -and $h -eq $old[$name]) { $left++ } # a file the new version no longer has: Setup leaves it
        elseif ($h -eq $old[$name]) { $o++ } elseif ($h -eq $new[$name]) { $n++ } else { $other++; $names += $name }
    }
    $script:mix = [pscustomobject]@{ Old = $o; New = $n; Same = $same; Damaged = $other; Gone = $gone.Count }
    "folder: $o files of the old one ($left more it alone has), $n of 1.0.0, $same the same in both, $other damaged ($($names -join ', ')), $($gone.Count) of the old one missing ($(($gone | Select-Object -First 8) -join ', '))"
}
# Mira started as from the Start menu: does it open, does it stay?
function Starts([string]$what) {
    $m = Start-Process $Exe -WorkingDirectory $App -PassThru; $null = $m.Handle
    $shown = Until { Shown } 40; Start-Sleep 6; $m.Refresh()
    "$what : window $shown, still there $(-not $m.HasExited)$(if ($m.HasExited) { ", code $($m.ExitCode)" }), version $(Version)"
    $script:opened = $shown -and -not $m.HasExited; Picture 'start'; Errors; Leave
}
# Copying has begun: some files are no longer the ones that were there.
function Halfway([hashtable]$before, [int]$count) {
    Until { $changed = 0; foreach ($pair in (Files).GetEnumerator()) { $was = $before[$pair.Key]; if (-not $was -or $was.LastWriteTimeUtc -ne $pair.Value.LastWriteTimeUtc) { $changed++ } }; $script:changed = $changed; $changed -ge $count } 60
}

$Zip = "$env:RUNNER_TEMP\whole"; Expand-Archive "$New\Mira-1.0.0-win-x64.zip" $Zip; $NewHashes = @{}
Get-ChildItem "$Zip\Mira" -Recurse -File | ForEach-Object { $NewHashes[$_.FullName.Substring("$Zip\Mira".Length + 1)] = (Get-FileHash $_.FullName).Hash }
"1.0.0 is $($NewHashes.Count) files"

'===== 1. A new PC: the shortcut asked, the engine left ticked, Install, Open Mira'
Start-Process $NewSetup; Check (Until { Wizard } 30) 'the installer opens'; Start-Sleep 1; Picture 'first'
Tap 'Create a desktop shortcut'; Tap 'Install'
Check (Until { Find-On 'Open Mira' '' 'Mira' } 240) 'installed, engine included'; Picture 'done'
Check (-not (Mira)) 'Mira waits for the button'
Tap 'Open Mira'; Check (Until { Shown } 40) 'Open Mira opens it'; Start-Sleep 8; Picture 'mira'
Check ((Version) -eq '1.0.0.0') "version $(Version)"; Check (Until { -not (Wizard) -and -not (Setups) } 20) 'the installer has left'
Check (Test-Path ([Environment]::GetFolderPath('Desktop') + '\Mira.lnk')) 'the shortcut is on the Desktop'
Check ([bool](Get-ChildItem "$Data\mpv" -Recurse -Filter '*mpv*.dll' -ErrorAction SilentlyContinue)) 'the video engine is there'
Leave; Mixed $NewHashes $NewHashes; Check ($mix.Damaged -eq 0 -and $mix.Gone -eq 0) 'every file is right'; Errors

'===== 2. 0.9.35 open, the new installer by hand: Update, Close and continue, Open Mira'
Old; $OldHashes = Hashes; "0.9.35 is $($OldHashes.Count) files"
Start-Process $Exe -WorkingDirectory $App; Check (Until { Shown } 40) '0.9.35 is open'; Start-Sleep 8
Start-Process $NewSetup; Check (Until { Wizard } 30) 'the installer opens'; Start-Sleep 1; Picture 'update'
Tap 'Update'; Check (Until { Find-On 'Close and continue' '' 'Mira' } 40) 'it says Mira is open'; Picture 'open'
Tap 'Close and continue'; Check (Until { Find-On 'Open Mira' '' 'Mira' } 120) 'updated'; Picture 'updated'
Check (-not (Mira)) 'the old one was closed'
Tap 'Open Mira'; Check (Until { Shown } 40) 'the new one opens'; Start-Sleep 8; Picture 'mira'
Check ((Version) -eq '1.0.0.0') "version $(Version)"; Check (Kept) 'settings kept'; Leave
Mixed $OldHashes $NewHashes; Check ($mix.Damaged -eq 0 -and $mix.Old -eq 0) 'every file is right'; Errors

'===== 3. 1.0.0 put away by the clock, the installer again: Update, then Close'
Start-Process $Exe -ArgumentList '--at-sign-in' -WorkingDirectory $App; Check (Until { Mira } 20) 'Mira runs by the clock'; Start-Sleep 10; "window shown: $(Shown)"
Start-Process $NewSetup; Check (Until { Wizard } 30) 'the installer opens'; Start-Sleep 1
Tap 'Update'; Check (Until { Find-On 'Close and continue' '' 'Mira' } 40) 'it says Mira is open'; Picture 'clock'
Tap 'Close and continue'; Check (Until { Find-On 'Open Mira' '' 'Mira' } 120) 'updated'; Picture 'clockdone'
Tap 'Close'; Check (Until { -not (Wizard) -and -not (Setups) } 20) 'the installer has left'; Start-Sleep 3
Check (-not (Mira)) 'Mira stays closed, as asked'; Starts '1.0.0 afterwards'; Check $opened 'it opens'; Check (Kept) 'settings kept'

'===== 4. 0.9.35 closed, an update by hand: everything tried to stop it while it copies'
Old; $before = Files
Start-Process $NewSetup; Check (Until { Wizard } 30) 'the installer opens'; Start-Sleep 1; SlowDown; Tap 'Update'
$half = Halfway $before 25; "changed before: $changed"; TryToStop $before
Check $half 'tried while it copied'; Check (Until { Find-On 'Open Mira' '' 'Mira' } 120) 'the update goes to its end'; Picture 'updated'
Tap 'Open Mira'; Check (Until { Shown } 40) 'Mira opens'; Start-Sleep 5; Check ((Version) -eq '1.0.0.0') "version $(Version)"; Leave
Mixed $OldHashes $NewHashes; Check ($mix.Damaged -eq 0 -and $mix.Old -eq 0) 'every file is right'; Check (Kept) 'settings kept'; Errors

'===== 5. The update Mira starts by itself with Restart: the same'
Old; $before = Files
Start-Process $NewSetup -ArgumentList '/SILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/CLOSEAPPLICATIONS', '/SP-', "/LOG=$env:RUNNER_TEMP\five.log", '/RELAUNCH=1', '/FROM=0.9.35', "/MIRA=$Exe"
Check (Until { Wizard } 30) 'the bar is there'; SlowDown
$half = Halfway $before 25; "changed before: $changed"; TryToStop $before; Check $half 'tried while it copied'
Check (Until { -not (Wizard) -and -not (Setups) } 90) 'the installer has left by itself'; Check (Until { Shown } 40) 'Mira reopened'; Start-Sleep 6; Picture 'after'
Check ((Version) -eq '1.0.0.0') "version $(Version)"; Leave; Mixed $OldHashes $NewHashes; Check ($mix.Damaged -eq 0 -and $mix.Old -eq 0) 'every file is right'; Check (Kept) 'settings kept'; Errors
Get-Content "$env:RUNNER_TEMP\five.log" -Tail 8

'===== 8. A first installation, cancelled while it copies, then done again'
Remove-All
Start-Process $NewSetup; Check (Until { Wizard } 30) 'the installer opens'; Start-Sleep 1; SlowDown; Tap 'Install'
$half = Until { (Test-Path $App) -and @(Get-ChildItem $App -Recurse -File -ErrorAction SilentlyContinue).Count -ge 25 } 60; Check $half 'copying'
$cancel = Button 'Cancel'; Check ($cancel -and $cancel.Current.IsEnabled) 'Cancel can be pressed'; Tap 'Cancel' 3; Start-Sleep 1; Picture 'question'; Dialogs; Tap 'Yes' 5; "slowed no more: $([Slow]::Rate(10000))"
Check (Until { -not (Wizard) -and -not (Setups) } 60) 'the installer has left'; Start-Sleep 2
$left = @(Get-ChildItem $App -Recurse -Force -File -ErrorAction SilentlyContinue); Check ($left.Count -eq 0 -and -not (Test-Path $Key)) "nothing left: $($left.Count) files, folder there $(Test-Path $App)"
Start-Process $NewSetup; Check (Until { Wizard } 30) 'the installer opens again'; Start-Sleep 1; Tap 'Install'
Check (Until { Find-On 'Open Mira' '' 'Mira' } 240) 'installed'; Tap 'Open Mira'; Check (Until { Shown } 40) 'Mira opens'; Start-Sleep 5; Leave; Mixed $NewHashes $NewHashes; Check ($mix.Damaged -eq 0 -and $mix.Gone -eq 0) 'every file is right'; Errors

'===== 6. The PC stops half way (the installer ended by force), then the installer again'
Old; $before = Files
Start-Process $NewSetup -ArgumentList '/SILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/CLOSEAPPLICATIONS', '/SP-'
$half = Halfway $before 25; Setups | Stop-Process -Force -ErrorAction SilentlyContinue; Start-Sleep 2; Check $half 'stopped while it copied'; Mixed $OldHashes $NewHashes
Starts 'after a stop half way'; "opened: $opened (a measure, not a check)"
Start-Process $NewSetup; Check (Until { Wizard } 30) 'the installer opens again'; Start-Sleep 1; Picture 'again'
Tap 'Update' 5
if (Until { Find-On 'Close and continue' '' 'Mira' } 5) { Tap 'Close and continue' }
Check (Until { Find-On 'Open Mira' '' 'Mira' } 240) 'installed'; Tap 'Open Mira'; Check (Until { Shown } 40) 'Mira opens'; Start-Sleep 5; Leave
Mixed $OldHashes $NewHashes; Check ($mix.Damaged -eq 0 -and $mix.Old -eq 0) 'every file is right'; Check (Kept) 'settings kept'; Errors

Remove-All; "left after the uninstall: $((Get-ChildItem $App -Force -ErrorAction SilentlyContinue).Name -join ', ')"
"END $script:bad failed"; if ($script:bad) { exit 1 }
