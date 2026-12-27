param([Parameter(Mandatory)][string]$Jellyfin, [Parameter(Mandatory)][string]$Media, [Parameter(Mandatory)][string]$OldRoot, [Parameter(Mandatory)][string]$OldPackages,
    [Parameter(Mandatory)][string]$NewPackages, [Parameter(Mandatory)][string]$FinalPackages, [Parameter(Mandatory)][string]$PublicKeyFile, [Parameter(Mandatory)][string]$TestServer, [Parameter(Mandatory)][string]$Work, [switch]$Portable)
# Throwaway, never on main: a fresh Jellyfin with Mira's published extension, then tools/trial-check.ps1 against it.
$ErrorActionPreference = 'Stop'; $ProgressPreference = 'SilentlyContinue'
$tools = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..')); $root = [IO.Path]::GetFullPath((Join-Path $tools '..'))
$jf = Join-Path $Work 'jellyfin'; foreach ($folder in 'data', 'cache', 'config', 'log') { New-Item -ItemType Directory -Force -Path (Join-Path $jf $folder) | Out-Null }
$ffmpeg = (Get-Command ffmpeg).Source
if ($ffmpeg -like '*\chocolatey\bin\*') { $ffmpeg = (Get-ChildItem -Path (Join-Path (Split-Path (Split-Path $ffmpeg)) 'lib\ffmpeg') -Recurse -Filter 'ffmpeg.exe' | Select-Object -First 1).FullName }
$arguments = @((Join-Path $Jellyfin 'jellyfin.dll'), '--datadir', (Join-Path $jf 'data'), '--cachedir', (Join-Path $jf 'cache'), '--configdir', (Join-Path $jf 'config'), '--logdir', (Join-Path $jf 'log'), '--nowebclient', '--ffmpeg', $ffmpeg) | ForEach-Object { '"' + $_ + '"' }
$server = Start-Process -FilePath (Get-Command dotnet).Source -ArgumentList $arguments -WindowStyle Hidden -PassThru
try {
    & node (Join-Path $tools 'web/setup.mjs') 'http://127.0.0.1:8096' $Media 'mira' 'mira-check' 'https://github.com/sasou-web/mira/releases/download/v0.9.35/jellyfin-manifest.json'
    if ($LASTEXITCODE) { throw 'Jellyfin setup failed' }
    $address = [System.Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces() | Where-Object { $_.OperationalStatus -eq 'Up' } |
        ForEach-Object { $_.GetIPProperties().UnicastAddresses } | ForEach-Object { $_.Address } |
        Where-Object { $_.AddressFamily -eq 'InterNetwork' -and -not [Net.IPAddress]::IsLoopback($_) -and -not $_.ToString().StartsWith('169.254.') } | Select-Object -First 1
    $checks = 'src\Mira.Desktop\bin\Release\net10.0-windows10.0.19041.0\Mira.exe'
    $given = @{ Server = "http://$($address):8096"; OldCheck = Join-Path $OldRoot $checks; NewCheck = Join-Path $root $checks; Media = $Media; OldPackages = $OldPackages; NewPackages = $NewPackages
        FinalPackages = $FinalPackages; PublicKeyFile = $PublicKeyFile; TestServer = $TestServer; Work = Join-Path $Work 'trial'; Portable = $Portable }
    & (Join-Path $tools 'trial-check.ps1') @given
    $code = $LASTEXITCODE
}
finally { if (-not $server.HasExited) { $server.Kill() } }
exit $code
