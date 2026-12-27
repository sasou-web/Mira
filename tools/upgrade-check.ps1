param([Parameter(Mandatory)][string]$New, [Parameter(Mandatory)][string]$NewPackages, [Parameter(Mandatory)][string]$PublicKeyFile,
    [Parameter(Mandatory)][string]$From, [string]$Server = '', [string]$Root = '', [int]$Port = 18097, [switch]$InstallerOnly)
# Throwaway check (never part of a release): Mira as it was PUBLISHED, version by version (-From "0.5.2,0.9.35"), updated to a test
# build numbered -New, on a clean Windows where Mira is not installed. tools/update-check.ps1 only plays "this source, +1".
# For each published version: the zip folder and the portable file updated by Mira itself, the installer updated by Mira when it
# closes, the older version put back over the new one with the same data, the new setup run by hand over an open Mira, the uninstall.
# The feed is a loopback server and the manifest is signed with a throwaway key: nothing here can reach an installed Mira.
$ErrorActionPreference = 'Stop'
$workspace = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
if (-not $Root) { $Root = Join-Path $workspace '.artifacts\upgrade-check' }
if (-not $Server) { $Server = Join-Path $workspace 'tests\Mira.Tests\bin\Release\net10.0-windows10.0.19041.0\Mira.Tests.exe' }
New-Item -ItemType Directory -Path $Root -Force | Out-Null
$public = (Get-Content -LiteralPath $PublicKeyFile -Raw).Trim()
$script:failed = 0; $clock = [Diagnostics.Stopwatch]::StartNew()
function Say([string]$text) { Write-Host ('[{0,6:F1}] {1}' -f $clock.Elapsed.TotalSeconds, $text) }
function Pass([string]$text) { Say "PASS $text" }
function Fail([string]$text) { throw $text }
function Scene([string]$name, [scriptblock]$body) {
    try { & $body; Pass $name } catch { $script:failed++; Say "FAIL $name : $($_.Exception.Message)" }
}
function Wait-For([scriptblock]$condition, [int]$seconds) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) { if (& $condition) { return $true }; Start-Sleep -Milliseconds 250 }
    return [bool](& $condition)
}
function Log-Has([string]$data, [string]$pattern) {
    $log = Join-Path $data 'updates\update.log'
    return (Test-Path -LiteralPath $log) -and ((Get-Content -LiteralPath $log -Encoding UTF8 -Raw) -match $pattern)
}
function Show-Logs([string]$data) {
    foreach ($name in 'updates\update.log', 'errors.log', 'updates\setup.log') {
        $log = Join-Path $data $name
        if (Test-Path -LiteralPath $log) { Say "--- $name"; Get-Content -LiteralPath $log -Encoding UTF8 -Tail 14 | ForEach-Object { Write-Host "        $_" } }
    }
}
function Version-Of([string]$exe) { if (Test-Path -LiteralPath $exe) { [Diagnostics.FileVersionInfo]::GetVersionInfo($exe).FileVersion } }
function Start-Mira([string]$exe, [string]$data, [switch]$NoFeed) {
    $arguments = "--data `"$data`" --demo --offscreen"
    if (-not $NoFeed) { $arguments += " --update-feed http://127.0.0.1:$Port/releases --update-key $public" }
    # The handle read at once: without it, Windows PowerShell gives no exit code.
    $started = Start-Process -FilePath $exe -ArgumentList $arguments -WorkingDirectory (Split-Path -Parent $exe) -PassThru; $null = $started.Handle; return $started
}
function Close-Mira($process) {
    $process.Refresh()
    if (-not $process.HasExited) { Wait-For { $process.Refresh(); $process.MainWindowHandle -ne [IntPtr]::Zero } 20 | Out-Null; $null = $process.CloseMainWindow() }
    if (-not $process.WaitForExit(40000)) { $process.Kill(); Fail 'Mira did not close in 40 s' }
}
function Running([string]$exe) { @(Get-Process -ErrorAction SilentlyContinue | Where-Object { try { $_.Path -eq $exe } catch { $false } }) }
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$restartLabels = @(('Red' + [char]0xE9 + 'marrer'), 'Restart')
function Invoke-Restart([int]$processId, [int]$seconds) {
    $automation = [System.Windows.Automation.AutomationElement]
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) {
        $windows = $automation::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, (New-Object System.Windows.Automation.PropertyCondition($automation::ProcessIdProperty, $processId)))
        foreach ($window in $windows) { foreach ($name in $restartLabels) {
            $condition = New-Object System.Windows.Automation.AndCondition(
                (New-Object System.Windows.Automation.PropertyCondition($automation::NameProperty, $name)),
                (New-Object System.Windows.Automation.PropertyCondition($automation::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)))
            $button = $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
            if ($button) { $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); return $true }
        } }
        Start-Sleep -Milliseconds 200
    }
    return $false
}
# What a person had: a marker beside, and settings that differ from the defaults.
function New-Data([string]$data) {
    New-Item -ItemType Directory -Path $data -Force | Out-Null
    Set-Content -LiteralPath (Join-Path $data 'marker.txt') -Value 'kept' -Encoding ascii
    [IO.File]::WriteAllText((Join-Path $data 'settings.json'), '{"Volume":37,"AutoNext":false,"SubtitleLanguage":"eng"}')
}
function Check-Data([string]$data) {
    if ((Get-Content -LiteralPath (Join-Path $data 'marker.txt') -Raw).Trim() -ne 'kept') { Fail 'data folder kept' }
    $settings = Get-Content -LiteralPath (Join-Path $data 'settings.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($settings.Volume -ne 37 -or $settings.AutoNext -ne $false) { Fail "settings kept (volume $($settings.Volume), next episode $($settings.AutoNext))" }
    $bad = @(Get-ChildItem -LiteralPath $data -Recurse -Filter '*.bad*' -ErrorAction SilentlyContinue)
    if ($bad.Count) { Fail "files set aside as damaged: $($bad.Name -join ', ')" }
}
$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{7D5E2C41-9B8A-4F63-A1E7-3C5B9D2F8A64}_is1'
$installed = Join-Path $Root 'installed'; $exe = Join-Path $installed 'Mira.exe'
if (Test-Path $uninstallKey) { throw 'Mira is installed on this PC: this check is for a clean Windows only.' }
function Uninstall-Test {
    Start-Process -FilePath (Join-Path $installed 'unins000.exe') -ArgumentList '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' | Out-Null
    return (Wait-For { -not (Test-Path -LiteralPath $exe) -and -not (Test-Path $uninstallKey) -and -not (Test-Path -LiteralPath (Join-Path $installed 'unins000.exe')) } 90)
}
function Setup-Running { @(Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.ProcessName -like 'Mira-*-win-x64-setup*' }).Count -gt 0 }
function Install([string]$setup, [string]$version) {
    $run = Start-Process -FilePath $setup -ArgumentList "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /MERGETASKS=`"!mpvengine`" /DIR=`"$installed`" /LOG=`"$Root\install-$version.log`"" -PassThru; $null = $run.Handle
    if (-not $run.WaitForExit(180000)) { $run.Kill(); Fail "setup $version still running after 3 min" }
    if ($run.ExitCode -ne 0) { Fail "setup $version ended with $($run.ExitCode)" }
    if ((Version-Of $exe) -ne "$version.0") { Fail "$version in place after its setup (found $(Version-Of $exe))" }
}
function Fetch([string]$old, [string]$name) {
    $folder = Join-Path $Root "published\$old"; New-Item -ItemType Directory -Path $folder -Force | Out-Null
    $file = Join-Path $folder $name
    if (-not (Test-Path -LiteralPath $file)) {
        $ProgressPreference = 'SilentlyContinue'
        Invoke-WebRequest -UseBasicParsing -Uri "https://github.com/sasou-web/Mira/releases/download/v$old/$name" -OutFile $file
        Invoke-WebRequest -UseBasicParsing -Uri "https://github.com/sasou-web/Mira/releases/download/v$old/$name.sha256" -OutFile "$file.sha256"
        $said = ((Get-Content -LiteralPath "$file.sha256" -Raw).Trim() -split '\s+')[0]
        if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $said) { Remove-Item -LiteralPath $file; Fail "$name does not match its SHA-256" }
    }
    return $file
}
$ready = { param($file) "pr.te : $([regex]::Escape($New)) \($([regex]::Escape($file))\)" }
$inPlace = "version $([regex]::Escape($New)) en place"; $upToDate = "jour \($([regex]::Escape($New))\)"

foreach ($old in ($From -split '[,\s]+' | Where-Object { $_ })) {
    Say "===== $old -> $New"
    $feed = Start-Process -FilePath $Server -ArgumentList "--update-server `"$NewPackages`" $Port $New" -WindowStyle Hidden -PassThru
    Start-Sleep -Seconds 2
    try {
        if (-not $InstallerOnly) {
            $script:data = ''
            Scene "$old zip folder: updated when Mira closes, settings kept, the new one starts and closes" {
                $folder = Join-Path $Root "folder-$old"; $zip = Fetch $old "Mira-$old-win-x64.zip"; Expand-Archive -LiteralPath $zip -DestinationPath $folder -Force
                $app = Join-Path $folder 'Mira\Mira.exe'; $script:data = Join-Path $folder 'Mira\data'; New-Data $script:data
                $mira = Start-Mira $app $script:data
                if (-not (Wait-For { Log-Has $script:data (& $ready "Mira-$New-win-x64.zip") } 120)) { Fail 'the new zip found, downloaded and verified' }
                Close-Mira $mira
                if (-not (Wait-For { (Version-Of $app) -eq "$New.0" -and (Log-Has $script:data 'install.e depuis') } 90)) { Fail 'new files in place' }
                Check-Data $script:data
                $mira = Start-Mira $app $script:data
                if (-not (Wait-For { Log-Has $script:data $upToDate } 60)) { Fail 'the new one finds itself up to date' }
                Close-Mira $mira; Check-Data $script:data
            }
            if ($script:failed) { Show-Logs $script:data }
            $before = $script:failed
            Scene "$old portable file: replaced and reopened by the restart button, settings kept" {
                $folder = Join-Path $Root "portable-$old"; New-Item -ItemType Directory -Path $folder -Force | Out-Null
                $app = Join-Path $folder "Mira-$old-win-x64-portable.exe"; $script:data = Join-Path $folder 'data'; Copy-Item -LiteralPath (Fetch $old "Mira-$old-win-x64-portable.exe") -Destination $app; New-Data $script:data
                $mira = Start-Mira $app $script:data
                if (-not (Wait-For { Log-Has $script:data (& $ready "Mira-$New-win-x64-portable.exe") } 120)) { Fail 'the new file found, downloaded and verified' }
                if (-not (Invoke-Restart $mira.Id 10)) { Fail 'the notice offers a restart' }
                if (-not $mira.WaitForExit(40000)) { Fail 'Mira closes for the restart' }
                if (-not (Wait-For { (Version-Of $app) -eq "$New.0" } 90)) { Fail 'file replaced' }
                if (-not (Wait-For { (Running $app).Count -gt 0 -and (Log-Has $script:data $inPlace) } 60)) { Fail 'Mira reopens in the new version' }
                Start-Sleep -Seconds 3; foreach ($process in Running $app) { Close-Mira $process }
                Check-Data $script:data
            }
            if ($script:failed -gt $before) { Show-Logs $script:data }
        }
        $before = $script:failed; $data = Join-Path $installed 'data'
        Scene "$old installed: setup installs it, Mira updates itself when it closes, settings kept, the new one starts and closes" {
            Install (Fetch $old "Mira-$old-win-x64-setup.exe") $old; New-Data $data
            $mira = Start-Mira $exe $data
            if (-not (Wait-For { Log-Has $data (& $ready "Mira-$New-win-x64-setup.exe") } 120)) { Fail 'the new setup found, downloaded and verified' }
            Close-Mira $mira
            if (-not (Wait-For { (Version-Of $exe) -eq "$New.0" -and -not (Setup-Running) } 180)) { Fail "updated when Mira closed (found $(Version-Of $exe))" }
            Check-Data $data
            $mira = Start-Mira $exe $data
            if (-not (Wait-For { (Log-Has $data $inPlace) -and (Log-Has $data $upToDate) } 60)) { Fail 'the new one records the installation and finds itself up to date' }
            Close-Mira $mira; Check-Data $data
            $said = (Get-ItemProperty $uninstallKey).DisplayVersion; if ($said -ne $New) { Fail "Windows says version $said" }
        }
        Scene "$old put back over $New with the same data: it starts and closes, settings kept" {
            Install (Fetch $old "Mira-$old-win-x64-setup.exe") $old
            $mira = Start-Mira $exe $data -NoFeed; Start-Sleep -Seconds 12; $mira.Refresh()
            if ($mira.HasExited) { Fail "Mira $old ended by itself (code $($mira.ExitCode))" }
            Close-Mira $mira; Check-Data $data
        }
        Scene "$New setup run by hand over an open Mira ${old}: installed, settings kept" {
            $mira = Start-Mira $exe $data -NoFeed; Start-Sleep -Seconds 8
            Install (Join-Path $NewPackages "Mira-$New-win-x64-setup.exe") $New
            if (-not (Wait-For { $mira.Refresh(); $mira.HasExited } 20)) { Fail 'the open Mira was closed' }
            $mira = Start-Mira $exe $data -NoFeed; Start-Sleep -Seconds 10; $mira.Refresh()
            if ($mira.HasExited) { Fail "Mira $New ended by itself (code $($mira.ExitCode))" }
            Close-Mira $mira; Check-Data $data
        }
        if ($script:failed -gt $before) { Show-Logs $data }
        elseif (Test-Path -LiteralPath (Join-Path $data 'errors.log')) { Say '--- errors.log'; Get-Content -LiteralPath (Join-Path $data 'errors.log') -Encoding UTF8 -Tail 20 | ForEach-Object { Write-Host "        $_" } }
        Scene "$New uninstalled: nothing left but the data" {
            if (-not (Uninstall-Test)) { Fail 'silent uninstall within 90 s' }
            $left = @(Get-ChildItem -LiteralPath $installed -Force -ErrorAction SilentlyContinue | Where-Object { $_.Name -ne 'data' }); if ($left.Count) { Fail "left in the folder: $($left.Name -join ', ')" }
            $link = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\Mira.lnk'; if (Test-Path -LiteralPath $link) { Fail 'the Start menu shortcut is still there' }
            $run = Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -ErrorAction SilentlyContinue; if ($run -and ($run.PSObject.Properties.Name -like 'Mira*')) { Fail 'still started at sign-in' }
            if ((Get-Process -Name 'Mira', 'mira-tailscale' -ErrorAction SilentlyContinue)) { Fail 'a process of Mira is still running' }
        }
    } finally {
        if (-not $feed.HasExited) { $feed.Kill() }
        Get-Process -Name 'Mira', 'Mira-*' -ErrorAction SilentlyContinue | Where-Object { try { $_.Path -like "$Root*" } catch { $false } } | Stop-Process -Force -ErrorAction SilentlyContinue
        if (Test-Path -LiteralPath (Join-Path $installed 'unins000.exe')) { [void](Uninstall-Test) }
        Start-Sleep -Seconds 1; if (Test-Path -LiteralPath $installed) { Remove-Item -LiteralPath $installed -Recurse -Force -ErrorAction SilentlyContinue }
    }
}
Say "END $script:failed failed"
if ($script:failed) { exit 1 }

# Replayed on main ec3c76da.
