param(
    [string]$Executable = 'src/Mira.Desktop/bin/Release/net10.0-windows10.0.19041.0/Mira.exe',
    [string]$Output = '.artifacts/start',
    [int]$TimeoutSeconds = 300
)
# Mira for Windows opening an account whose Jellyfin is in trouble (--start-check,
# src/Mira.Desktop/Checks/MainWindow.StartCheck.cs): slow, its Mira extension silent, refusing, out of reach, never
# answering. The window must show within a few seconds and its thread never be held. A profile of its own in
# $Output\profile (removed first, never the user's), report.txt and summary.md in $Output. The window stays off screen.
# Windows PowerShell 5.1 and PowerShell 7.
$ErrorActionPreference = 'Stop'
$Output = [IO.Path]::GetFullPath($Output)
$data = Join-Path $Output 'profile'
if (Test-Path -LiteralPath $data) { Remove-Item -LiteralPath $data -Recurse -Force }
New-Item -ItemType Directory -Force -Path $data | Out-Null
foreach ($name in @('report.txt', 'summary.md')) { Remove-Item -LiteralPath (Join-Path $Output $name) -ErrorAction SilentlyContinue }

$arguments = @('--data', "`"$data`"", '--start-check', "`"$Output`"")
$run = Start-Process -FilePath ([IO.Path]::GetFullPath($Executable)) -ArgumentList $arguments -PassThru
# Windows PowerShell gives the exit code only to a process whose handle was read while it ran.
$null = $run.Handle
if (-not $run.WaitForExit($TimeoutSeconds * 1000)) { $run.Kill(); throw "The start check did not finish within $TimeoutSeconds s." }
$report = Join-Path $Output 'report.txt'
if (-not (Test-Path -LiteralPath $report)) { throw "The start check wrote no report (exit code $($run.ExitCode))." }
Get-Content -LiteralPath $report -Encoding UTF8
if ($env:GITHUB_STEP_SUMMARY) {
    Add-Content -LiteralPath $env:GITHUB_STEP_SUMMARY -Encoding UTF8 -Value '### Opening an account in trouble'
    Get-Content -LiteralPath (Join-Path $Output 'summary.md') -Encoding UTF8 | Add-Content -LiteralPath $env:GITHUB_STEP_SUMMARY -Encoding UTF8
}
if ($run.ExitCode -ne 0) { throw "The start check failed (exit code $($run.ExitCode))." }
