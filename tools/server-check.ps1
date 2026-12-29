param(
    [string]$Executable = 'src/Mira.Desktop/bin/Release/net10.0-windows10.0.19041.0/Mira.exe',
    [Parameter(Mandatory = $true)][string]$Jellyfin,
    [string]$Media = '.artifacts/media',
    [string]$Output = '.artifacts/server',
    [string]$Work = '.artifacts/server-work',
    [string]$User = 'mira',
    [string]$Password = 'mira-check',
    [string]$Testnet,
    [string]$Extension,
    [int]$TogetherMinutes = 0,
    [ValidateSet('', 'lan', 'tailscale', 'funnel', 'weak')][string]$TogetherNetwork = '',
    [switch]$TogetherOnly,
    [switch]$TogetherGuest,
    [string]$TogetherFilmRate = '600k',
    [string]$MemberExecutable
)
# Mira for Windows against a real Jellyfin (Mira.exe --server-check, see docs/TESTS.md), run by ci.yml on the Windows
# runner: $Jellyfin is a published Jellyfin (the folder of jellyfin.dll, run by dotnet), $Media the test media of
# tools/web/media.sh, to which a 4-minute film at 4 Mb/s is added here (« Coupure Test »: converted under 1.5 Mb/s, long
# enough to be cut halfway). A fresh Jellyfin prepared by tools/web/setup.mjs, libmpv as Mira installs it
# (tools/mpv-engine.ps1), then Mira signed in at this PC's network address; the check stops and starts Jellyfin by the
# two scripts written here. With -Testnet (mira-testnet.exe of src/Mira.Tailscale), then « Tailscale intégré »
# (Mira.exe --tailnet-check, run twice on a profile of its own): Mira's own node on a Tailscale network of this PC only,
# whose « Jellyfin PC » exposes the same Jellyfin. With -Extension (Mira.Jellyfin.dll of src/Mira.Jellyfin), the
# extension is put in that Jellyfin and in a friend's Jellyfin started here too (port 8097, its own account, library
# and data), and the check ends as the guest of that friend's party (MIRA_CHECK_PARTY, MIRA_CHECK_PARTY_SERVER). ffmpeg, Node.js and 7-Zip on the PATH. Windows PowerShell 5.1 and
# PowerShell 7. Then « Watch together » with two Mira (Mira.exe --together-check, then --together-member started by it);
# with -TogetherMinutes, once more as an evening of that many minutes (MIRA_CHECK_TOGETHER_MINUTES).
# The together lab (together-lab.yml): -TogetherNetwork puts a network between the member and Jellyfin
# (tools/together/netem.mjs: delay, jitter, speed, stalls; MIRA_CHECK_MEMBER_SERVER), -TogetherOnly skips the server
# check, and both runs go to the end even when one fails, so that the evening still gives its numbers;
# -TogetherFilmRate is the evening film's video rate (600k: as light as CI's; a real film is 3M to 10M); -TogetherGuest
# (with -Extension) has the member come through the host's party link as its guest, without an account.
# -MemberExecutable is another version's Mira.exe for the member (a friend who has not updated): built from its tag with its
# checks (a release's package has none), as $Executable may be to have the older one hold the group.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$Work = [IO.Path]::GetFullPath($Work); $Output = [IO.Path]::GetFullPath($Output); $Media = [IO.Path]::GetFullPath($Media); $Jellyfin = [IO.Path]::GetFullPath($Jellyfin)
New-Item -ItemType Directory -Force -Path $Work, $Output | Out-Null

$profilePath = Join-Path $Work 'profile'
if (Test-Path -LiteralPath $profilePath) { Remove-Item -LiteralPath $profilePath -Recurse -Force }
& (Join-Path $PSScriptRoot 'mpv-engine.ps1') -Work $Work -ProfileFolder $profilePath

# The real ffmpeg, not Chocolatey's shim: Jellyfin looks for ffprobe beside it.
$ffmpeg = (Get-Command ffmpeg).Source
if ($ffmpeg -like '*\chocolatey\bin\*') { $ffmpeg = (Get-ChildItem -Path (Join-Path (Split-Path (Split-Path $ffmpeg)) 'lib\ffmpeg') -Recurse -Filter 'ffmpeg.exe' | Select-Object -First 1).FullName }
if (-not (Test-Path -LiteralPath (Join-Path (Split-Path $ffmpeg) 'ffprobe.exe'))) { throw "No ffprobe beside $ffmpeg" }
Write-Output "ffmpeg: $ffmpeg"
$cut = Join-Path $Media 'Films/Coupure Test (2025)'
if (-not (Test-Path -LiteralPath $cut)) {
    New-Item -ItemType Directory -Force -Path $cut | Out-Null
    & $ffmpeg -loglevel error -y -f lavfi -i 'testsrc2=size=1280x720:rate=24:duration=240' -f lavfi -i 'sine=frequency=500:sample_rate=48000:duration=240' `
        -c:v libx264 -preset ultrafast -pix_fmt yuv420p -b:v 4M -minrate 4M -maxrate 4M -bufsize 2M -x264-params nal-hrd=cbr -c:a aac -b:a 128k (Join-Path $cut 'Coupure Test (2025).mkv')
    if ($LASTEXITCODE -ne 0) { throw "ffmpeg could not make « Coupure Test » ($LASTEXITCODE)" }
}

# Jellyfin, started and stopped by two scripts that the check runs too (MIRA_START, MIRA_STOP). Stopped as a PC that
# goes off: the process ends at once, its conversions with it.
$data = Join-Path $Work 'jellyfin'
if (Test-Path -LiteralPath $data) { Remove-Item -LiteralPath $data -Recurse -Force }
foreach ($folder in 'data', 'cache', 'config', 'log') { New-Item -ItemType Directory -Force -Path (Join-Path $data $folder) | Out-Null }
if ($Extension) {
    # As an installed extension is: its folder named after its version (that of the csproj, four parts).
    $version = ([xml](Get-Content -LiteralPath (Join-Path $PSScriptRoot '../src/Mira.Jellyfin/Mira.Jellyfin.csproj') -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
    $plugin = Join-Path $data "data/plugins/Mira_$version.0"
    New-Item -ItemType Directory -Force -Path $plugin | Out-Null
    Copy-Item -LiteralPath ([IO.Path]::GetFullPath($Extension)) -Destination $plugin
    $env:MIRA_CHECK_PARTY = '1'
    Write-Output "Extension $version in $plugin"
}
$dotnet = (Get-Command dotnet).Source
$processFile = Join-Path $Work 'jellyfin.pid'
$arguments = @((Join-Path $Jellyfin 'jellyfin.dll'), '--datadir', (Join-Path $data 'data'), '--cachedir', (Join-Path $data 'cache'), '--configdir', (Join-Path $data 'config'),
    '--logdir', (Join-Path $data 'log'), '--nowebclient', '--ffmpeg', $ffmpeg) | ForEach-Object { "'" + ('"' + $_ + '"').Replace("'", "''") + "'" }
$start = Join-Path $Work 'start-jellyfin.ps1'; $stop = Join-Path $Work 'stop-jellyfin.ps1'
Set-Content -LiteralPath $start -Encoding UTF8 -Value @(
    "`$ErrorActionPreference = 'Stop'",
    "`$process = Start-Process -FilePath '$($dotnet.Replace("'", "''"))' -ArgumentList @($($arguments -join ', ')) -WindowStyle Hidden -PassThru",
    "Set-Content -LiteralPath '$($processFile.Replace("'", "''"))' -Value `$process.Id")
Set-Content -LiteralPath $stop -Encoding UTF8 -Value @(
    "`$id = [int](Get-Content -LiteralPath '$($processFile.Replace("'", "''"))')",
    "Stop-Process -Id `$id -Force -ErrorAction SilentlyContinue",
    "Get-Process -Name ffmpeg -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue",
    "Wait-Process -Id `$id -Timeout 30 -ErrorAction SilentlyContinue")
$powershell = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$env:MIRA_START = "`"$powershell`" -NoProfile -ExecutionPolicy Bypass -File `"$start`""
$env:MIRA_STOP = "`"$powershell`" -NoProfile -ExecutionPolicy Bypass -File `"$stop`""
& $powershell -NoProfile -ExecutionPolicy Bypass -File $start
if ($LASTEXITCODE -ne 0) { throw "Jellyfin did not start ($LASTEXITCODE)" }

# A friend's Jellyfin, with the extension: another server on this PC (port 8097 in its network.xml), as the one of a
# friend whose party Mira joins as a guest while signed in to its own.
$friendProcess = $null; $friendData = Join-Path $Work 'jellyfin-friend'
if ($TogetherGuest -and -not $Extension) { throw '-TogetherGuest needs -Extension: the party link is the extension''s.' }
if ($Extension -and -not $TogetherOnly) {
    if (Test-Path -LiteralPath $friendData) { Remove-Item -LiteralPath $friendData -Recurse -Force }
    foreach ($folder in 'data/plugins', 'cache', 'config', 'log') { New-Item -ItemType Directory -Force -Path (Join-Path $friendData $folder) | Out-Null }
    Copy-Item -LiteralPath $plugin -Destination (Join-Path $friendData 'data/plugins') -Recurse # into plugins/Mira_x.y.z: copied to a missing folder, it would become that folder
    Set-Content -LiteralPath (Join-Path $friendData 'config/network.xml') -Encoding UTF8 -Value @('<?xml version="1.0" encoding="utf-8"?>',
        '<NetworkConfiguration xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema">',
        '  <InternalHttpPort>8097</InternalHttpPort>', '  <PublicHttpPort>8097</PublicHttpPort>', '  <AutoDiscovery>false</AutoDiscovery>', '</NetworkConfiguration>')
    $friendArguments = @((Join-Path $Jellyfin 'jellyfin.dll'), '--datadir', (Join-Path $friendData 'data'), '--cachedir', (Join-Path $friendData 'cache'), '--configdir', (Join-Path $friendData 'config'),
        '--logdir', (Join-Path $friendData 'log'), '--nowebclient', '--ffmpeg', $ffmpeg) | ForEach-Object { '"' + $_ + '"' }
    $friendProcess = Start-Process -FilePath $dotnet -ArgumentList $friendArguments -WindowStyle Hidden -PassThru
}

# One run of Mira.exe on a check: its lines PASS, INFO and FAIL in the log, a failure when one failed or none passed.
# With -Keep, a failure is said and remembered ($script:labFailures) instead, and the next check still runs.
$script:labFailures = @()
function Invoke-MiraCheck([string]$Name, [string[]]$Arguments, [string]$Result, [int]$Minutes, [switch]$Keep) {
    try {
        if (Test-Path -LiteralPath $Result) { Remove-Item -LiteralPath $Result -Force }
        $run = Start-Process -FilePath ([IO.Path]::GetFullPath($Executable)) -PassThru -ArgumentList $Arguments
        if (-not $run.WaitForExit($Minutes * 60000)) { $run.Kill(); throw "The $Name did not finish within $Minutes minutes." }
        if (-not (Test-Path -LiteralPath $Result)) { throw "The $Name wrote no result (exit code $($run.ExitCode))." }
        $lines = Get-Content -LiteralPath $Result
        $lines | Write-Output
        $failed = @($lines | Where-Object { $_ -like 'FAIL*' }).Count
        $passed = @($lines | Where-Object { $_ -like 'PASS*' }).Count
        if ($failed -gt 0 -or $passed -eq 0) { throw "The $Name`: $passed passed, $failed failed." }
        Write-Output "The $Name`: $passed passed."
    }
    catch {
        if (-not $Keep) { throw }
        Write-Output "::error::$($_.Exception.Message)"
        $script:labFailures += $_.Exception.Message
    }
}

$testnetProcess = $null; $netemProcess = $null
try {
    & node (Join-Path $PSScriptRoot 'web/setup.mjs') 'http://127.0.0.1:8096' $Media $User $Password
    if ($LASTEXITCODE -ne 0) { throw 'Jellyfin setup failed.' }

    # This PC's address on its network: Mira streams from Jellyfin there, as from another PC (at 127.0.0.1 it reads the file).
    $address = [System.Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces() | Where-Object { $_.OperationalStatus -eq 'Up' } |
        ForEach-Object { $_.GetIPProperties().UnicastAddresses } | ForEach-Object { $_.Address } |
        Where-Object { $_.AddressFamily -eq 'InterNetwork' -and -not [Net.IPAddress]::IsLoopback($_) -and -not $_.ToString().StartsWith('169.254.') } | Select-Object -First 1
    if (-not $address) { throw 'No network address on this PC.' }
    $server = "http://$($address):8096"
    $ping = Invoke-WebRequest -UseBasicParsing -Uri "$server/System/Ping" -TimeoutSec 10
    Write-Output "Jellyfin at $server ($($ping.StatusCode))"

    $env:MIRA_CHECK_SERVER = $server; $env:MIRA_CHECK_USER = $User; $env:MIRA_CHECK_PASSWORD = $Password
    if ($friendProcess) {
        & node (Join-Path $PSScriptRoot 'web/setup.mjs') 'http://127.0.0.1:8097' $Media 'alex' 'alex-check'
        if ($LASTEXITCODE -ne 0) { throw "The friend's Jellyfin setup failed." }
        $env:MIRA_CHECK_PARTY_SERVER = "http://$($address):8097"; $env:MIRA_CHECK_PARTY_USER = 'alex'; $env:MIRA_CHECK_PARTY_PASSWORD = 'alex-check'
        Write-Output "A friend's Jellyfin at $env:MIRA_CHECK_PARTY_SERVER"
    }
    if (-not $TogetherOnly) { Invoke-MiraCheck 'server check' @('--data', "`"$profilePath`"", '--server-check', "`"$Output`"") (Join-Path $Output 'result.txt') 15 }

    # « Watch together » with two Mira for Windows (Mira.exe --together-check): this account and Sam's, made here, each
    # on its own profile. A series of three 40 s episodes whose chapters name the credits (20-35 s), added only now so
    # that the server check sees the library it always did: the check has Jellyfin scan it.
    # The library folder « Séries », spelled in ASCII: Windows PowerShell 5.1 reads this file as ANSI.
    $together = Join-Path $Media "S$([char]0xE9)ries/Ensemble Test/Season 01"
    if (-not (Test-Path -LiteralPath $together)) {
        New-Item -ItemType Directory -Force -Path $together | Out-Null
        $chapters = Join-Path $Work 'together-chapters.txt'
        $lines = @(';FFMETADATA1')
        foreach ($chapter in @(@(0, 20000, 'Partie A'), @(20000, 35000, 'Ending'), @(35000, 40000, 'Preview'))) {
            $lines += '[CHAPTER]', 'TIMEBASE=1/1000', "START=$($chapter[0])", "END=$($chapter[1])", "title=$($chapter[2])"
        }
        Set-Content -LiteralPath $chapters -Encoding ASCII -Value $lines
        foreach ($episode in 1, 2, 3) {
            & $ffmpeg -loglevel error -y -f lavfi -i 'testsrc2=size=640x360:rate=24:duration=40' -f lavfi -i "sine=frequency=$(300 + $episode * 100):sample_rate=48000:duration=40" -i $chapters `
                -map 0:v -map 1:a -map_chapters 2 -c:v libx264 -preset ultrafast -pix_fmt yuv420p -c:a aac -b:a 96k (Join-Path $together "Ensemble Test S01E0$episode.mkv")
            if ($LASTEXITCODE -ne 0) { throw "ffmpeg could not make « Ensemble Test » episode $episode ($LASTEXITCODE)" }
        }
    }
    # A light 4-minute film for the group (640 × 360, 1 Mb/s): two players decode it on one runner without a graphics card.
    $light = Join-Path $Media 'Films/Ensemble Film (2025)'
    if (-not (Test-Path -LiteralPath $light)) {
        New-Item -ItemType Directory -Force -Path $light | Out-Null
        & $ffmpeg -loglevel error -y -f lavfi -i 'testsrc2=size=640x360:rate=24:duration=240' -f lavfi -i 'sine=frequency=620:sample_rate=48000:duration=240' `
            -c:v libx264 -preset ultrafast -pix_fmt yuv420p -b:v 1M -c:a aac -b:a 96k (Join-Path $light 'Ensemble Film (2025).mkv')
        if ($LASTEXITCODE -ne 0) { throw "ffmpeg could not make « Ensemble Film » ($LASTEXITCODE)" }
    }
    # The evening's film: 32 minutes, two audio tracks (one changed during the evening), as light.
    $evening = Join-Path $Media 'Films/Ensemble Soiree (2025)'
    if ($TogetherMinutes -gt 0 -and -not (Test-Path -LiteralPath $evening)) {
        New-Item -ItemType Directory -Force -Path $evening | Out-Null
        & $ffmpeg -loglevel error -y -f lavfi -i 'testsrc2=size=640x360:rate=24:duration=1920' -f lavfi -i 'sine=frequency=620:sample_rate=48000:duration=1920' -f lavfi -i 'sine=frequency=880:sample_rate=48000:duration=1920' `
            -map 0:v -map 1:a -map 2:a -c:v libx264 -preset ultrafast -pix_fmt yuv420p -b:v $TogetherFilmRate -minrate $TogetherFilmRate -maxrate $TogetherFilmRate -bufsize $TogetherFilmRate -x264-params nal-hrd=cbr -c:a aac -b:a 64k -metadata:s:a:0 language=eng -metadata:s:a:1 language=fra `
            (Join-Path $evening 'Ensemble Soiree (2025).mkv')
        if ($LASTEXITCODE -ne 0) { throw "ffmpeg could not make « Ensemble Soiree » ($LASTEXITCODE)" }
    }
    $authorization = 'MediaBrowser Client="Mira together check", Device="CI", DeviceId="mira-together-check", Version="1.0"'
    $login = Invoke-RestMethod -Method Post -Uri "$server/Users/AuthenticateByName" -Headers @{ Authorization = $authorization } -ContentType 'application/json' -Body (@{ Username = $User; Pw = $Password } | ConvertTo-Json)
    $admin = @{ Authorization = "$authorization, Token=`"$($login.AccessToken)`"" }
    $memberUser = 'Sam'; $memberPassword = 'sam-check'
    if (-not (@(Invoke-RestMethod -Uri "$server/Users" -Headers $admin) | Where-Object { $_.Name -eq $memberUser })) {
        Invoke-RestMethod -Method Post -Uri "$server/Users/New" -Headers $admin -ContentType 'application/json' -Body (@{ Name = $memberUser; Password = $memberPassword } | ConvertTo-Json) | Out-Null
    }
    $togetherOutput = Join-Path $Output 'together'; $hostProfile = Join-Path $Work 'together-host'; $memberProfile = Join-Path $Work 'together-member'
    foreach ($path in $togetherOutput, $hostProfile, $memberProfile) { if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Recurse -Force } }
    New-Item -ItemType Directory -Force -Path $togetherOutput | Out-Null
    foreach ($path in $hostProfile, $memberProfile) { & (Join-Path $PSScriptRoot 'mpv-engine.ps1') -Work $Work -ProfileFolder $path }
    $env:MIRA_CHECK_MEMBER_PROFILE = $memberProfile; $env:MIRA_CHECK_MEMBER_USER = $memberUser; $env:MIRA_CHECK_MEMBER_PASSWORD = $memberPassword
    $lab = [bool]$TogetherNetwork
    if ($MemberExecutable) { $env:MIRA_CHECK_MEMBER_EXE = (Resolve-Path -LiteralPath $MemberExecutable).Path }
    if ($TogetherGuest) { $env:MIRA_CHECK_TOGETHER_GUEST = '1' }
    if ($lab) {
        # The member's network: everything it sends to Jellyfin and gets back goes through it (its stalls in netem.jsonl).
        $netemLog = Join-Path $Output 'netem.jsonl'
        $netemProcess = Start-Process -FilePath (Get-Command node).Source -PassThru -WindowStyle Hidden -RedirectStandardOutput (Join-Path $Work 'netem-out.log') -RedirectStandardError (Join-Path $Work 'netem.log') `
            -ArgumentList @("`"$(Join-Path $PSScriptRoot 'together/netem.mjs')`"", '8196', '127.0.0.1:8096', $TogetherNetwork, "`"$netemLog`"")
        $env:MIRA_CHECK_MEMBER_SERVER = "http://$($address):8196"
        for ($i = 0; ; $i++) {
            try { $ping = Invoke-WebRequest -UseBasicParsing -Uri "$env:MIRA_CHECK_MEMBER_SERVER/System/Ping" -TimeoutSec 20; break }
            catch { if ($netemProcess.HasExited -or $i -ge 40) { throw }; Start-Sleep -Milliseconds 250 }
        }
        Write-Output "The member's network: $TogetherNetwork, Jellyfin at $env:MIRA_CHECK_MEMBER_SERVER ($($ping.StatusCode)); $(Get-Content -LiteralPath (Join-Path $Work 'netem-out.log') -Raw)"
    }
    # Drawn the light way, for the two of them: without a graphics card (GitHub's machines) mpv's usual scaling took every
    # processor, dropped two frames in three, and a slower machine then played below its speed, whatever Mira asked.
    $mpvOptions = $env:MIRA_MPV_OPTIONS
    if (-not $mpvOptions) { $env:MIRA_MPV_OPTIONS = 'profile=fast' }
    try {
        Invoke-MiraCheck 'together check' @('--data', "`"$hostProfile`"", '--together-check', "`"$togetherOutput`"") (Join-Path $togetherOutput 'result.txt') 15 -Keep:$lab
        if ($TogetherMinutes -gt 0) {
            # The same two Mira, signed in already, for an evening: what loops shows only after a while.
            $eveningOutput = Join-Path $Output 'together-evening'
            if (Test-Path -LiteralPath $eveningOutput) { Remove-Item -LiteralPath $eveningOutput -Recurse -Force }
            New-Item -ItemType Directory -Force -Path $eveningOutput | Out-Null
            $env:MIRA_CHECK_TOGETHER_MINUTES = "$TogetherMinutes"
            try { Invoke-MiraCheck 'evening together' @('--data', "`"$hostProfile`"", '--together-check', "`"$eveningOutput`"") (Join-Path $eveningOutput 'result.txt') ($TogetherMinutes + 12) -Keep:$lab }
            finally { Remove-Item Env:MIRA_CHECK_TOGETHER_MINUTES -ErrorAction SilentlyContinue }
        }
    }
    finally { $env:MIRA_MPV_OPTIONS = $mpvOptions }
    if ($lab) {
        # The artifact's zip is out of reach for some readers: the timelines and the network's stalls in the log too.
        foreach ($file in (Join-Path $togetherOutput 'timeline.txt'), (Join-Path $Output 'together-evening/timeline.txt'), (Join-Path $Output 'netem.jsonl')) {
            if (Test-Path -LiteralPath $file) { Write-Output "::group::$file"; Get-Content -LiteralPath $file | Write-Output; Write-Output '::endgroup::' }
        }
    }
    if ($lab -and $script:labFailures.Count -gt 0) { throw "Together lab ($TogetherNetwork): $($script:labFailures -join ' / ')" }
    if ($TogetherOnly) { return }

    if ($Testnet) {
        # The test tailnet: its coordination server, relay and STUN on 127.0.0.1:18090, its « Jellyfin PC » exposing this
        # Jellyfin on port 8096 of its Tailscale addresses; ready once it has written its description.
        $tailnetProfile = Join-Path $Work 'tailnet-profile'; $tailnetOutput = Join-Path $Output 'tailnet'; $info = Join-Path $Work 'testnet.json'
        foreach ($path in $tailnetProfile, $info) { if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Recurse -Force } }
        New-Item -ItemType Directory -Force -Path $tailnetOutput | Out-Null
        & (Join-Path $PSScriptRoot 'mpv-engine.ps1') -Work $Work -ProfileFolder $tailnetProfile
        $testnetProcess = Start-Process -FilePath ([IO.Path]::GetFullPath($Testnet)) -PassThru -WindowStyle Hidden `
            -RedirectStandardOutput (Join-Path $Work 'testnet-out.log') -RedirectStandardError (Join-Path $Work 'testnet.log') `
            -ArgumentList @('-addr', '127.0.0.1:18090', '-forward', '8096=127.0.0.1:8096', '-info', "`"$info`"")
        for ($i = 0; -not (Test-Path -LiteralPath $info); $i++) {
            if ($testnetProcess.HasExited -or $i -ge 240) { throw 'mira-testnet did not start.' }
            Start-Sleep -Milliseconds 250
        }
        Write-Output "Test tailnet: $((Get-Content -LiteralPath $info -Raw).Trim())"
        # Signed in on a fresh profile, then Mira started again on it, then signed out.
        $arguments = @('--data', "`"$tailnetProfile`"", '--tailnet-check', "`"$tailnetOutput`"", '--tailnet-control', 'http://127.0.0.1:18090')
        Invoke-MiraCheck 'tailnet check' $arguments (Join-Path $tailnetOutput 'result.txt') 10
        Invoke-MiraCheck 'tailnet check, Mira started again' $arguments (Join-Path $tailnetOutput 'result-again.txt') 6
    }
}
catch {
    Get-ChildItem -LiteralPath (Join-Path $data 'log') -Filter '*.log' | ForEach-Object { Write-Output "--- $($_.Name)"; Get-Content -LiteralPath $_.FullName -Tail 80 }
    if ($friendProcess) { Get-ChildItem -LiteralPath (Join-Path $friendData 'log') -Filter '*.log' | ForEach-Object { Write-Output "--- friend's $($_.Name)"; Get-Content -LiteralPath $_.FullName -Tail 60 } }
    if ($testnetProcess) {
        # Mira's node (its log on this PC hides login pages), then the test tailnet.
        $node = Join-Path $Work 'tailnet-profile/tailscale/mira-tailscale.log'
        foreach ($log in $node, (Join-Path $Work 'testnet.log')) { if (Test-Path -LiteralPath $log) { Write-Output "--- $(Split-Path -Leaf $log)"; Get-Content -LiteralPath $log -Tail 80 } }
    }
    throw
}
finally {
    if ($netemProcess -and -not $netemProcess.HasExited) { Stop-Process -Id $netemProcess.Id -Force -ErrorAction SilentlyContinue }
    if ($testnetProcess -and -not $testnetProcess.HasExited) { Stop-Process -Id $testnetProcess.Id -Force -ErrorAction SilentlyContinue }
    if ($friendProcess -and -not $friendProcess.HasExited) { Stop-Process -Id $friendProcess.Id -Force -ErrorAction SilentlyContinue }
    & $powershell -NoProfile -ExecutionPolicy Bypass -File $stop
}
