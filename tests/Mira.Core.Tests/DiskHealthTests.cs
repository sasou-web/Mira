using System.Text.Json.Nodes;
using Mira.Core;
using static TestSupport;

/// <summary>Disk health (DiskHealth): the task's report read, each disk judged, the history, the elevated script.</summary>
internal static class DiskHealthTests
{
    public static async Task RunAsync(TestRun run)
    {
        var Test = run.Test;
        await Test("Santé des disques : rapport de smartctl lu, disque en forme, qui s’use, qui lâche, qui ne dit rien", () =>
        {
            static string Ata(bool passed, long reallocated, long pending, int temperature) => new JsonObject
            {
                ["model_name"] = "WDC WD60EMAZ", ["serial_number"] = "WD-ABC", ["smart_status"] = new JsonObject { ["passed"] = passed },
                ["ata_smart_attributes"] = new JsonObject
                {
                    ["table"] = new JsonArray(
                    new JsonObject { ["id"] = 5, ["raw"] = new JsonObject { ["value"] = reallocated } },
                    new JsonObject { ["id"] = 197, ["raw"] = new JsonObject { ["value"] = pending } },
                    new JsonObject { ["id"] = 198, ["raw"] = new JsonObject { ["value"] = 0 } })
                },
                ["temperature"] = new JsonObject { ["current"] = temperature }, ["power_on_time"] = new JsonObject { ["hours"] = 11820 },
            }.ToJsonString();
            var nvme = new JsonObject
            {
                ["model_name"] = "Samsung SSD 990 EVO 1TB", ["serial_number"] = "S7", ["smart_status"] = new JsonObject { ["passed"] = true },
                ["nvme_smart_health_information_log"] = new JsonObject { ["critical_warning"] = 0, ["percentage_used"] = 3, ["media_errors"] = 0 }, ["temperature"] = new JsonObject { ["current"] = 36 },
            }.ToJsonString();
            var report = new JsonObject
            {
                ["saved"] = "2026-12-05T02:00:00.0000000+01:00",
                ["disks"] = new JsonArray(
                    new JsonObject { ["number"] = 0, ["friendly"] = "Samsung", ["bus"] = "NVMe", ["size"] = 1_000_204_886_016, ["paths"] = new JsonArray(@"C:\", @"\\?\Volume{1}\"), ["smart"] = nvme },
                    new JsonObject { ["number"] = 1, ["friendly"] = "WD Elements 25A3", ["bus"] = "USB", ["size"] = 6_001_175_126_016, ["paths"] = @"C:\Users\Alex\Videos\MEDIAS\", ["smart"] = Ata(true, 8, 3, 41) },
                    new JsonObject { ["number"] = 2, ["friendly"] = "Seagate Expansion", ["bus"] = "USB", ["size"] = 4_000_787_030_016, ["paths"] = new JsonArray(@"E:\"), ["smart"] = "" }),
            }.ToJsonString();
            var (saved, disks) = DiskHealth.Parse(report);
            Assert(saved is not null && disks.Count == 3, "Three disks");
            Assert(disks[0] is { Name: "Samsung SSD 990 EVO 1TB", Bus: "NVMe", Used: 3, MediaErrors: 0, Temperature: 36 } && disks[0].Paths.SequenceEqual([@"C:\"]), "NVMe, volume ids left out");
            Assert(disks[1] is { Reallocated: 8, Pending: 3, Uncorrectable: 0, PowerOnHours: 11820, Serial: "WD-ABC" } && disks[1].Paths.Single() == @"C:\Users\Alex\Videos\MEDIAS\", "ATA counters, a single path");
            Assert(disks[2] is { Passed: null, Reallocated: null, Name: "Seagate Expansion" }, "USB enclosure: nothing said");
            var now = saved!.Value;
            Assert(DiskHealth.Judge(disks[0], [], now) == DiskState.Healthy && DiskHealth.Judge(disks[2], [], now) == DiskState.Silent, "Healthy, silent");
            Assert(DiskHealth.Judge(disks[1], [], now) == DiskState.Wearing, "Damaged sectors: wearing");
            Assert(DiskHealth.Judge(disks[1], [new("WD-ABC", now.AddDays(-8), 3)], now) == DiskState.Failing, "Rising within a week: failing");
            Assert(DiskHealth.Judge(disks[1], [new("WD-ABC", now.AddDays(-8), 11)], now) == DiskState.Wearing, "Holding still");
            Assert(DiskHealth.Judge(disks[1] with { Passed = false, Reallocated = 0, Pending = 0 }, [], now) == DiskState.Failing && DiskHealth.Judge(disks[0] with { Warning = 4 }, [], now) == DiskState.Failing, "Its own FAILED, NVMe critical warning");
            Assert(DiskHealth.Judge(disks[0] with { Temperature = 70 }, [], now) == DiskState.Healthy, "Hot alone isn't an alert");

            var history = DiskHealth.Remember([new("WD-ABC", now.AddDays(-70), 1)], disks, now);
            Assert(history.Count == 2 && history.Any(x => x.Serial == "S7") && DiskHealth.Remember(history, disks, now.AddHours(1)).Count == 2, "One sample a day, 60 days: " + history.Count);
            Assert(DiskHealth.Holding(disks, @"C:\Users\Alex\Videos\MEDIAS\FILMS\Dune.mkv")?.Number == 1 && DiskHealth.Holding(disks, @"C:\Users\Alex\Videos\Other.mkv")?.Number == 0
                && DiskHealth.Holding(disks, @"F:\x") is null, "Disk of a path: the deepest mount");
            Assert(DiskHealth.Title(disks[2]) == "Seagate Expansion 4 To" && DiskHealth.Title(disks[0]) == "Samsung SSD 990 EVO 1TB", "Titles: " + DiskHealth.Title(disks[2]));
            Assert(DiskHealth.Banner(disks[1], DiskState.Wearing, 812).Text.Contains("11 secteurs abîmés", StringComparison.Ordinal) && DiskHealth.Figures(disks[1]).Contains("Reallocated sectors (5): 8", StringComparison.Ordinal), "Banner, figures");
            Assert(DiskHealth.Parse("{").Disks.Count == 0 && DiskHealth.Parse("{\"disks\":{\"number\":3,\"smart\":\"not json\"}}").Disks is [{ Number: 3, Passed: null }], "Broken report, broken smartctl output");
            return Task.CompletedTask;
        });

        await Test("Santé des disques : le script élevé vérifie l’installateur, ne garde que smartctl, fait la tâche ou l’enlève", () =>
        {
            var on = DiskHealth.SetupScript(@"C:\Users\Alex\AppData\Local\Mira\smartmontools-7.5.win32-setup.exe");
            Assert(on.Contains(DiskHealth.Sha256.ToUpperInvariant(), StringComparison.Ordinal) && on.Contains("/S /SO x64,smartctl,drivedb /D=", StringComparison.Ordinal)
                && on.Contains("/RU SYSTEM", StringComparison.Ordinal) && on.Contains("[IO.FileShare]::Read", StringComparison.Ordinal), "Checked, components, task");
            Assert(!on.Contains("Alex", StringComparison.Ordinal) && !on.Contains("Disk health", StringComparison.Ordinal), "Text only as base64");
            var off = DiskHealth.SetupScript(null);
            Assert(off.Contains("$installer = $null", StringComparison.Ordinal) && off.Contains("/Delete /TN", StringComparison.Ordinal), "Turned off");
            var refused = false;
            try { DiskHealth.SetupScript(@"setup.exe"); } catch (ArgumentException) { refused = true; }
            Assert(refused, "A relative path refused");
            Assert(DiskHealth.Reader.Contains("/dev/pd", StringComparison.Ordinal) && DiskHealth.Reader.Contains(DiskHealth.ReportName, StringComparison.Ordinal), "Reader");
            return Task.CompletedTask;
        });
    }
}
