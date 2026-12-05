using System.Text;
using Mira.Core;
using static TestSupport;

/// <summary>Files checked over time (FileChecks): what is due, damaged, cut short or gone, and the book read back.</summary>
internal static class FileChecksTests
{
    public static async Task RunAsync(TestRun run)
    {
        var Test = run.Test;
        await Test("Fichiers vérifiés : abîmé, tronqué, disparu, changé exprès ; relus tous les trois mois, ceux à remplacer chaque nuit", () =>
        {
            var night = DateTimeOffset.Parse("2026-12-05T02:00:00+01:00");
            var dune = new CheckTarget("m1", "Dune (2021)", @"E:\FILMS\Dune.mkv", "4K");
            var good = new CheckedFile { Path = dune.Path, Size = 100, Written = 5, Hash = "aa", Checked = night.AddDays(-91) };
            var hashed = 0;
            string Hash(string value) { hashed++; return value; }

            Assert(FileChecks.Judge(null, dune.Path, true, 100, 5, () => Hash("aa"), night) is ({ Hash: "aa" }, null), "First reading: its fingerprint");
            Assert(FileChecks.Judge(good, dune.Path, true, 100, 5, () => Hash("aa"), night) is ({ Checked: var c }, null) && c == night, "Same: read again");
            Assert(FileChecks.Judge(good, dune.Path, true, 100, 5, () => Hash("bb"), night) is ({ Hash: "aa" }, FileTrouble.Damaged), "Other fingerprint, same date and size: damaged, the good one kept");
            hashed = 0;
            Assert(FileChecks.Judge(good, dune.Path, true, 60, 5, () => Hash("cc"), night) is (_, FileTrouble.CutShort) && hashed == 0, "Smaller, same date: cut short, without reading it");
            Assert(FileChecks.Judge(good, dune.Path, true, 120, 9, () => Hash("dd"), night) is ({ Hash: "dd", Size: 120 }, null), "New date: changed on purpose, new fingerprint");
            Assert(FileChecks.Judge(good, dune.Path, false, 0, 0, () => Hash("x"), night) is ({ Hash: "aa" }, FileTrouble.Gone) && FileChecks.Judge(null, dune.Path, false, 0, 0, () => "x", night) is (null, null), "Gone");

            var arcane = new CheckTarget("e1", "Arcane · S01E01", @"E:\SERIES\Arcane\1.mkv", "1080p");
            var fresh = new CheckTarget("e2", "Arcane · S01E02", @"E:\SERIES\Arcane\2.mkv", null);
            var book = new FileCheckBook { Files = [good, new() { Path = arcane.Path, Size = 1, Written = 1, Hash = "x", Checked = night.AddDays(-10) }] };
            var due = FileChecks.Due(book, [arcane, dune, fresh, dune], night);
            Assert(due.Count == 2 && due[0] == fresh && due[1] == dune, "Never read first, then the oldest, not twice: " + string.Join(", ", due.Select(x => x.Title)));

            var (record, trouble) = FileChecks.Judge(good, dune.Path, true, 100, 5, () => "bb", night);
            book = FileChecks.Note(book, dune, good, record, trouble, 100, night);
            Assert(book.Problems is [{ Kind: FileTrouble.Damaged, ItemId: "m1", Title: "Dune (2021)", Quality: "4K" }] && book.Files.Single(x => x.Path == dune.Path).Hash == "aa", "Problem noted, the good fingerprint kept");
            var later = night.AddDays(1);
            Assert(FileChecks.Due(book, [dune], later).Count == 1, "A file to replace: read each night");
            book = FileChecks.Note(book, dune, good, good with { Checked = later }, FileTrouble.Damaged, 100, later);
            Assert(book.Problems.Single().Since == night, "Its first date kept");
            var replaced = FileChecks.Judge(book.Files.Single(x => x.Path == dune.Path), dune.Path, true, 130, 50, () => "ee", later.AddDays(1));
            book = FileChecks.Note(book, dune, good, replaced.Record, replaced.Trouble, 130, later.AddDays(1));
            Assert(book.Problems.Count == 0, "Replaced by a better version: off the list");
            Assert(FileChecks.Line(new FileProblem { Kind = FileTrouble.CutShort, Size = 11L << 30, Was = 18L << 30, Since = night, LastGood = night }).Contains("11 Go", StringComparison.Ordinal), "Cut short line");

            book = FileChecks.Note(book, arcane, null, null, FileTrouble.Gone, 0, night);
            Assert(FileChecks.Keep(book, arcane.Path) is { Problems.Count: 0 } kept && kept.Files.All(x => x.Path != arcane.Path), "It's fine, keep it");
            Assert(FileChecks.Prune(book, [dune]) is { Problems.Count: 0 } pruned && pruned.Files.All(x => x.Path == dune.Path), "Titles no longer in the library forgotten");

            var text = FileChecks.Write(book);
            Assert(FileChecks.Read(text) is { } back && back.Problems.SequenceEqual(book.Problems) && back.Files.SequenceEqual(book.Files) && text.Contains("\"Gone\"", StringComparison.Ordinal), "Read back");
            Assert(FileChecks.Read("{") is null && FileChecks.Read("{\"version\":2}") is null, "Broken or newer");

            Assert(FileChecks.Night(new DateTime(2026, 12, 5, 1, 0, 0)) && FileChecks.Night(new DateTime(2026, 12, 5, 6, 59, 0)) && !FileChecks.Night(new DateTime(2026, 12, 5, 7, 0, 0)) && !FileChecks.Night(new DateTime(2026, 12, 5, 0, 59, 0)), "Night");
            using var stream = new System.IO.MemoryStream(Encoding.UTF8.GetBytes("abc"));
            Assert(FileChecks.Fingerprint(stream) == "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", "SHA-256");
            Assert(FileChecks.Summary(new FileCheckBook { PassStarted = night, PassTotal = 3912, PassDone = 1284 }, reading: true).StartsWith("Vérification des fichiers · 1", StringComparison.Ordinal)
                && FileChecks.Summary(new FileCheckBook { PassStarted = night, PassTotal = 3912, PassDone = 1284 }, reading: false).EndsWith("reprend cette nuit", StringComparison.Ordinal), "Summary while reading");
            Assert(FileChecks.Summary(new FileCheckBook { PassEnded = night, Same = 3 }, false).Contains("3 fichiers relus", StringComparison.Ordinal), "Summary after a pass: " + FileChecks.Summary(new FileCheckBook { PassEnded = night, Same = 3 }, false));
            return Task.CompletedTask;
        });
    }
}
