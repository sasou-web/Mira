using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Mira.Core.Lang;

namespace Mira.Core;

/// <summary>How a disk is doing (<see cref="DiskHealth.Judge"/>).</summary>
public enum DiskState { Healthy, Wearing, Failing, Silent }

/// <summary>A disk of Jellyfin's PC as its last reading saw it: what Windows says of it, and what it says of itself (SMART).</summary>
public sealed record DiskReading
{
    public int Number { get; init; }
    public string Name { get; init; } = "";
    public string Serial { get; init; } = "";
    public string Bus { get; init; } = "";
    public long Size { get; init; }
    /// <summary>Where Windows mounts it: « D:\ », a folder (« C:\Users\Alex\Videos\MEDIAS\ »).</summary>
    public List<string> Paths { get; init; } = [];
    /// <summary>Its own verdict; null when it doesn't say (a USB enclosure that doesn't pass SMART on).</summary>
    public bool? Passed { get; init; }
    public long? Reallocated { get; init; }
    public long? Pending { get; init; }
    public long? Uncorrectable { get; init; }
    public long? MediaErrors { get; init; }
    public int? Warning { get; init; }
    public int? Used { get; init; }
    public int? Temperature { get; init; }
    public long? PowerOnHours { get; init; }
}

/// <summary>A disk's counters on one day, kept 60 days: what rose since.</summary>
public sealed record DiskSample(string Serial, DateTimeOffset At, long Damaged);

/// <summary>
/// Disk health (idea 3 of 2026-11-18, maquette 3 A, ogsas, 2026-12-04, smartmontools accepted): on Jellyfin's PC, once the
/// administrator turned it on (one consent from Windows), a task of Windows reads every disk with smartmontools' smartctl
/// every 30 minutes, as SYSTEM, into <see cref="ReportName"/> in <see cref="Folder"/>; Mira reads that report.
/// smartmontools' installer comes once from its GitHub release (<see cref="Download"/>), its SHA-256 checked by Mira and
/// again by the elevated script, which keeps only smartctl and its drive database.
/// </summary>
public static class DiskHealth
{
    /// <summary>smartmontools pinned: a newer one comes with a version of Mira.</summary>
    public const string Version = "7.5";
    public const string Download = "https://github.com/smartmontools/smartmontools/releases/download/RELEASE_7_5/smartmontools-7.5.win32-setup.exe";
    public const string Sha256 = "896337fcc253220614cf8cdbd5cf2321c5aa326a37a04160a672a281e6104c70";
    /// <summary>In Program Files, where only an administrator writes: the task runs what is there as SYSTEM.</summary>
    public const string FolderName = @"Mira\Disk health";
    public const string ReportName = "disks.json";
    public const string TaskName = @"Mira\Disk health";
    /// <summary>A report older than this: the reading stopped (task removed, PC asleep for long).</summary>
    public static readonly TimeSpan Stale = TimeSpan.FromHours(3);
    public static readonly TimeSpan Rising = TimeSpan.FromDays(7);
    public const int Hot = 55;

    public static string Folder(string programFiles) => Path.Combine(programFiles, FolderName);

    /// <summary>The report the task writes: when, and each disk with Windows' words and smartctl's JSON.</summary>
    public static (DateTimeOffset? Saved, List<DiskReading> Disks) Parse(string report)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(report); }
        catch (JsonException) { return (null, []); }
        var saved = DateTimeOffset.TryParse((string?)root?["saved"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? at : (DateTimeOffset?)null;
        var disks = new List<DiskReading>();
        // ConvertTo-Json of PowerShell 5.1 writes a single disk as an object, not a list.
        var list = root?["disks"] switch { JsonArray array => array.ToList(), JsonObject one => [one], _ => [] };
        foreach (var disk in list.OfType<JsonObject>())
        {
            JsonNode? smart = null;
            try { smart = (string?)disk["smart"] is { Length: > 0 } text ? JsonNode.Parse(text) : null; }
            catch (JsonException) { }
            var paths = disk["paths"] switch { JsonArray array => array.Select(x => (string?)x).OfType<string>().ToList(), JsonValue one when (string?)one is { } path => [path], _ => [] };
            long? Attribute(int id) => (smart?["ata_smart_attributes"]?["table"] as JsonArray)?.OfType<JsonObject>()
                .FirstOrDefault(x => (int?)x["id"] == id)?["raw"]?["value"] is JsonValue raw && raw.TryGetValue<long>(out var value) ? value : null;
            var nvme = smart?["nvme_smart_health_information_log"];
            disks.Add(new DiskReading
            {
                Number = (int?)disk["number"] ?? 0,
                Name = (string?)smart?["model_name"] is { Length: > 0 } model ? model : (string?)disk["friendly"] ?? "",
                Serial = (string?)smart?["serial_number"] ?? (string?)disk["serial"] ?? "",
                Bus = (string?)disk["bus"] ?? "",
                Size = (long?)disk["size"] ?? (long?)smart?["user_capacity"]?["bytes"] ?? 0,
                Paths = paths.Where(x => x.Length > 0 && !x.StartsWith(@"\\?\", StringComparison.Ordinal)).ToList(),
                Passed = (bool?)smart?["smart_status"]?["passed"],
                Reallocated = Attribute(5), Pending = Attribute(197), Uncorrectable = Attribute(198),
                MediaErrors = (long?)nvme?["media_errors"], Warning = (int?)nvme?["critical_warning"], Used = (int?)nvme?["percentage_used"],
                Temperature = (int?)smart?["temperature"]?["current"],
                PowerOnHours = (long?)smart?["power_on_time"]?["hours"],
            });
        }
        return (saved, disks);
    }

    /// <summary>Damaged sectors, all kinds counted: replaced, waiting, unreadable, an SSD's media errors.</summary>
    public static long Damaged(DiskReading disk) => (disk.Reallocated ?? 0) + (disk.Pending ?? 0) + (disk.Uncorrectable ?? 0) + (disk.MediaErrors ?? 0);

    /// <summary>
    /// Silent: it doesn't say (no verdict, no counter). Failing: its own verdict is FAILED, an SSD's critical warning, or
    /// damaged sectors that rose within a week. Wearing: damaged sectors that hold still, or an SSD 90 % worn. Healthy
    /// otherwise; a temperature alone is never an alert.
    /// </summary>
    public static DiskState Judge(DiskReading disk, IEnumerable<DiskSample> history, DateTimeOffset now)
    {
        if (disk.Passed is null && disk.Reallocated is null && disk.Pending is null && disk.MediaErrors is null) return DiskState.Silent;
        var damaged = Damaged(disk);
        var weekAgo = history.Where(x => x.Serial == disk.Serial && x.Serial.Length > 0 && now - x.At >= Rising).OrderByDescending(x => x.At).FirstOrDefault()
            ?? history.Where(x => x.Serial == disk.Serial && x.Serial.Length > 0).OrderBy(x => x.At).FirstOrDefault();
        if (disk.Passed == false || disk.Warning is > 0 || weekAgo is not null && damaged > weekAgo.Damaged) return DiskState.Failing;
        if (damaged > 0 || disk.Used is >= 90) return DiskState.Wearing;
        return DiskState.Healthy;
    }

    /// <summary>The history with today's counters: one sample a day per disk, the last 60 days.</summary>
    public static List<DiskSample> Remember(IEnumerable<DiskSample> history, IEnumerable<DiskReading> disks, DateTimeOffset now)
    {
        var kept = history.Where(x => now - x.At <= TimeSpan.FromDays(60)).ToList();
        foreach (var disk in disks.Where(x => x.Serial.Length > 0 && (x.Reallocated is not null || x.MediaErrors is not null || x.Pending is not null)))
            if (!kept.Any(x => x.Serial == disk.Serial && x.At.Date == now.Date)) kept.Add(new(disk.Serial, now, Damaged(disk)));
        return kept;
    }

    /// <summary>The disk that holds <paramref name="path"/>: the deepest of its mount paths.</summary>
    public static DiskReading? Holding(IEnumerable<DiskReading> disks, string path) => disks
        .SelectMany(d => d.Paths.Select(p => (Disk: d, Path: p.TrimEnd('\\') + "\\")))
        .Where(x => (path.TrimEnd('\\') + "\\").StartsWith(x.Path, StringComparison.OrdinalIgnoreCase))
        .OrderByDescending(x => x.Path.Length).Select(x => x.Disk).FirstOrDefault();

    /// <summary>« WD Elements 6 TB »: its name, with its size when the name lacks one.</summary>
    public static string Title(DiskReading disk)
    {
        var name = disk.Name.Length > 0 ? disk.Name : L($"Disque {disk.Number}", $"Disk {disk.Number}");
        return disk.Size > 0 && !name.Any(char.IsDigit) ? $"{name} {Capacity(disk.Size)}" : name;
    }

    /// <summary>« 6 To », the way a disk is sold (powers of ten).</summary>
    public static string Capacity(long bytes) => bytes >= 1_000_000_000_000
        ? Math.Round(bytes / 1e12, bytes >= 10_000_000_000_000 ? 0 : 1).ToString(Culture) + L(" To", " TB")
        : Math.Round(bytes / 1e9).ToString(Culture) + L(" Go", " GB");

    /// <summary>The pill of a disk's line.</summary>
    public static string Pill(DiskReading disk, DiskState state) => state switch
    {
        DiskState.Healthy => L("En forme", "Healthy") + (disk.Temperature is { } t ? $" · {t} °C" : ""),
        DiskState.Wearing => L("S’use", "Wearing out"),
        DiskState.Failing => L("Lâche", "Failing"),
        _ => L("Ne dit rien", "Doesn’t say"),
    };

    /// <summary>What it means, under a disk that isn't healthy.</summary>
    public static string Meaning(DiskReading disk, DiskState state) => state switch
    {
        DiskState.Failing when disk.Passed == false => L("Le disque lui-même annonce sa panne. Copie ce que tu ne pourrais pas retrouver, maintenant.", "The disk itself reports it is failing. Copy what you couldn’t find again, now."),
        DiskState.Failing => L("Ses secteurs abîmés augmentent depuis une semaine. Copie ce que tu ne pourrais pas retrouver, et prévois un nouveau disque.", "Its damaged sectors have been rising this week. Copy what you couldn’t find again, and plan a new disk."),
        DiskState.Wearing => L("Ce disque a commencé à remplacer des secteurs abîmés. Il peut tenir des mois ou lâcher demain.", "This disk has started replacing damaged sectors. It can go on for months or stop tomorrow."),
        DiskState.Silent => L("Son boîtier USB ne transmet pas son état : Mira ne peut rien en dire, ce n’est pas une alerte.", "Its USB enclosure doesn’t pass its state on: Mira can’t tell, and that isn’t an alert."),
        _ => "",
    };

    /// <summary>Its counters, for « Copy these figures ».</summary>
    public static string Figures(DiskReading disk)
    {
        var lines = new List<string> { $"{Title(disk)} · {disk.Serial} · {disk.Bus}" };
        void Add(string name, object? value) { if (value is not null) lines.Add($"{name}: {value}"); }
        Add("SMART", disk.Passed is { } passed ? passed ? "PASSED" : "FAILED" : null);
        Add("Reallocated sectors (5)", disk.Reallocated); Add("Pending sectors (197)", disk.Pending); Add("Uncorrectable (198)", disk.Uncorrectable);
        Add("Media errors", disk.MediaErrors); Add("Critical warning", disk.Warning); Add("Percentage used", disk.Used);
        Add("Temperature °C", disk.Temperature); Add("Power-on hours", disk.PowerOnHours);
        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>The Home banner's title and line, for the worst disk.</summary>
    public static (string Title, string Text) Banner(DiskReading disk, DiskState state, int titles) => (
        state == DiskState.Failing ? L($"{Title(disk)} commence à lâcher", $"{Title(disk)} is starting to fail") : L($"{Title(disk)} s’use", $"{Title(disk)} is wearing out"),
        (Damaged(disk) > 0 ? L($"Il a {Count(Damaged(disk), "secteur abîmé", "secteurs abîmés", "damaged sector", "damaged sectors")}. ", $"It has {Count(Damaged(disk), "damaged sector", "damaged sectors", "damaged sector", "damaged sectors")}. ") : "")
        + (titles > 0 ? L($"{Count(titles, "de tes titres est dessus", "de tes titres sont dessus", "of your titles is on it", "of your titles are on it")} : copie ce que tu ne pourrais pas retrouver, et prévois un nouveau disque.",
            $"{Count(titles, "of your titles is on it", "of your titles are on it", "of your titles is on it", "of your titles are on it")}: copy what you couldn’t find again, and plan a new disk.")
            : L("Copie ce que tu ne pourrais pas retrouver, et prévois un nouveau disque.", "Copy what you couldn’t find again, and plan a new disk.")));

    /// <summary>
    /// The script the task runs as SYSTEM every 30 minutes: each disk Windows knows (its number, name, bus, size, mount
    /// paths) and smartctl's JSON of it (<c>/dev/pdN</c>), written to <see cref="ReportName"/> beside it through a
    /// temporary file. Windows PowerShell 5.1.
    /// </summary>
    public const string Reader = """
        $ErrorActionPreference = 'Continue'
        $here = Split-Path -Parent $MyInvocation.MyCommand.Path
        $smartctl = Join-Path $here 'bin\smartctl.exe'
        $disks = @()
        foreach ($disk in @(Get-Disk)) {
          $paths = @(Get-Partition -DiskNumber $disk.Number -ErrorAction SilentlyContinue | ForEach-Object { $_.AccessPaths } | Where-Object { $_ })
          $smart = ''
          try { $smart = (& $smartctl -j -a ('/dev/pd' + $disk.Number) 2>$null) -join "`n" } catch { }
          $disks += [pscustomobject]@{ number = [int]$disk.Number; friendly = [string]$disk.FriendlyName; serial = [string]$disk.SerialNumber; bus = [string]$disk.BusType; size = [long]$disk.Size; paths = $paths; smart = $smart }
        }
        $report = [pscustomobject]@{ saved = (Get-Date).ToString('o'); disks = $disks } | ConvertTo-Json -Depth 4
        $file = Join-Path $here 'disks.json'
        [IO.File]::WriteAllText($file + '.tmp', $report, (New-Object Text.UTF8Encoding $false))
        Move-Item -LiteralPath ($file + '.tmp') -Destination $file -Force
        """;

    /// <summary>The elevated script's exit codes: done, installer not the one checked, installer failed, task not made.</summary>
    public const int Done = 0, SetupMismatch = 3, SetupFailed = 6, TaskFailed = 7;

    /// <summary>
    /// The script run once with administrator rights (one consent from Windows). <paramref name="installer"/> null:
    /// turned off, the task and the folder removed. Otherwise the installer checked again from a handle that lets nobody
    /// write to it, run silently with only smartctl and its drive database (no service, no uninstaller, no PATH) into the
    /// folder in Program Files, <see cref="Reader"/> written beside it, the task made (SYSTEM, every 30 min) and run
    /// once. Its text as base64, decoded by the script: nothing of it is ever read as code.
    /// </summary>
    public static string SetupScript(string? installer)
    {
        if (installer is not null && (!System.Text.RegularExpressions.Regex.IsMatch(installer, @"^[A-Za-z]:\\") || !installer.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))) throw new ArgumentException("Unexpected installer.", nameof(installer));
        static string Text(string value) => "'" + Convert.ToBase64String(Encoding.UTF8.GetBytes(value)) + "'";
        return $$"""
            $ErrorActionPreference = 'Stop'
            $PSModuleAutoLoadingPreference = 'None'
            function T([string]$b) { [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($b)) }
            $dir = [IO.Path]::Combine([Environment]::GetFolderPath('ProgramFiles'), (T {{Text(FolderName)}}))
            $task = T {{Text(TaskName)}}
            $schtasks = [IO.Path]::Combine([Environment]::SystemDirectory, 'schtasks.exe')
            function Run([string]$file, [string]$arguments) {
              $info = [Diagnostics.ProcessStartInfo]::new($file, $arguments)
              $info.UseShellExecute = $false
              $info.CreateNoWindow = $true
              $process = [Diagnostics.Process]::Start($info)
              if (-not $process.WaitForExit(120000)) { try { $process.Kill() } catch { }; return -1 }
              return $process.ExitCode
            }
            $installer = {{(installer is null ? "$null" : $"T {Text(installer)}")}}
            if ($installer -eq $null) {
              [void](Run $schtasks ('/Delete /TN "' + $task + '" /F'))
              if ([IO.Directory]::Exists($dir)) { [IO.Directory]::Delete($dir, $true) }
              exit {{Done}}
            }
            $file = $null
            try {
              $file = [IO.File]::Open($installer, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Read)
              $sha = [Security.Cryptography.SHA256]::Create()
              $hash = [BitConverter]::ToString($sha.ComputeHash($file)).Replace('-', '')
              if ($hash -ne '{{Sha256.ToUpperInvariant()}}') { $file.Dispose(); exit {{SetupMismatch}} }
              $code = Run $installer ('/S /SO x64,smartctl,drivedb /D=' + $dir)
              $file.Dispose()
              if ($code -ne 0) { exit {{SetupFailed}} }
            } catch { if ($file -ne $null) { $file.Dispose() }; exit {{SetupFailed}} }
            if (-not [IO.File]::Exists([IO.Path]::Combine($dir, 'bin\smartctl.exe'))) { exit {{SetupFailed}} }
            $reader = [IO.Path]::Combine($dir, 'read.ps1')
            [IO.File]::WriteAllText($reader, (T {{Text(Reader)}}), (New-Object Text.UTF8Encoding $true))
            $powershell = [IO.Path]::Combine([Environment]::SystemDirectory, 'WindowsPowerShell\v1.0\powershell.exe')
            $action = '\"' + $powershell + '\" -NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -File \"' + $reader + '\"'
            if ((Run $schtasks ('/Create /TN "' + $task + '" /TR "' + $action + '" /SC MINUTE /MO 30 /RU SYSTEM /RL HIGHEST /F')) -ne 0) { exit {{TaskFailed}} }
            [void](Run $schtasks ('/Run /TN "' + $task + '"'))
            exit {{Done}}
            """;
    }
}
