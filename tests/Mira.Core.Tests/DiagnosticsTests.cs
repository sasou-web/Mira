using System.IO;
using System.Text.Json;
using Mira.Core;
using static TestSupport;
using Mira.Tests.Trail;

/// <summary>Réglages → « Exporter un rapport » (DiagnosticReport, RecentPlaybacks).</summary>
internal static class DiagnosticsTests
{
    public static async Task RunAsync(TestRun run)
    {
        var Test = run.Test;
        await Test("Rapport de diagnostic : rien de privé ne sort, réseau nommé par sa sorte (tests/fixtures/diagnostics.json)", () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "diagnostics.json")));
            foreach (var row in fixture.RootElement.GetProperty("redact").EnumerateArray())
            {
                var found = DiagnosticReport.Redact(row[0].GetString()!);
                Assert(found == row[1].GetString(), $"{row[0]} → {found}");
            }
            foreach (var row in fixture.RootElement.GetProperty("network").EnumerateArray())
            {
                var found = DiagnosticReport.NetworkOf(row[0].GetString());
                Assert(found == (row[1].ValueKind == JsonValueKind.Null ? null : row[1].GetString()), $"{row[0]} → {found}");
            }
            return Task.CompletedTask;
        });

        await Test("Rapport de diagnostic : versions, faits de l'app, dernières lectures sans nom ni chemin, fin du journal", () =>
        {
            RecentPlaybacks.Clear();
            var source = new MediaSource
            {
                Id = "s", Container = "mkv", Path = @"C:\Users\ogsas\Videos\MEDIAS\FILMS\Arcane S01E01.mkv",
                MediaStreams = [new() { Type = "Video", Codec = "hevc", Height = 2160, VideoRangeType = "DOVIWithHDR10" }, new() { Type = "Audio", Codec = "eac3", Channels = 6 }],
            };
            var item = new MediaItem { Id = "i", Name = "Arcane", Type = "Episode", SeriesName = "Arcane" };
            for (var i = 0; i < RecentPlaybacks.Kept + 2; i++)
                RecentPlaybacks.Add(PlaybackTrace.Of(item, source, "http://100.88.12.34:8096", new DateTimeOffset(2026, 11, 6, 20, i, 0, TimeSpan.Zero), i == 0 ? "first" : "file as it is"));
            RecentPlaybacks.Add(PlaybackTrace.Of(item, null, "http://192.168.1.42:8096", new DateTimeOffset(2026, 11, 6, 21, 0, 0, TimeSpan.Zero), "not opened", "HttpRequestException"));
            Assert(RecentPlaybacks.All.Count == RecentPlaybacks.Kept && RecentPlaybacks.All.All(x => x.How != "first"), "Ten kept, the oldest dropped");

            var profile = Path.Combine(run.Root, "diagnostics");
            Directory.CreateDirectory(profile);
            File.WriteAllLines(Path.Combine(profile, "errors.log.old"), Enumerable.Range(0, 150).Select(i => $"old {i}"));
            File.WriteAllLines(Path.Combine(profile, "errors.log"), Enumerable.Range(0, 100).Select(i => $"new {i}"));
            var errors = DiagnosticReport.ReadErrors(profile);
            Assert(errors.Count == DiagnosticReport.ErrorLines && errors[0] == "old 50" && errors[^1] == "new 99", $"Newest lines: {errors[0]} … {errors[^1]}");
            Assert(DiagnosticReport.ReadErrors(Path.Combine(profile, "none")).Count == 0, "No log");

            var report = DiagnosticReport.Build("Mira for Windows", "http://100.88.12.34:8096", "12.1.0",
                [("Quality", "auto"), ("Device", "Mira on BUREAU-PC of ogsas"), ("Built-in Tailscale", null), ("Note", "see https://example.org/x?api_key=1")],
                RecentPlaybacks.All, errors, new DateTimeOffset(2026, 11, 6, 21, 5, 0, TimeSpan.Zero), ["ogsas", "bureau-pc", null, "x"]);
            foreach (var part in new[] { "Mira for Windows", "Jellyfin: 12.1.0", "Reached by: Tailscale", "Quality: auto", "Built-in Tailscale: -", "Device: Mira on [name] of [name]", "Note: see [address]",
                "Episode · mkv · hevc 2160p DOVIWithHDR10 · eac3 6ch · file as it is · Tailscale", "Episode · not opened · home network · failed: HttpRequestException", "new 99" })
                Assert(report.Contains(part, StringComparison.Ordinal), "Missing: " + part + "\n" + report);
            foreach (var part in new[] { "Arcane", "100.88", "192.168", "ogsas", "BUREAU", @"\Users\o", "api_key=1" })
                Assert(!report.Contains(part, StringComparison.Ordinal), "Leaked: " + part);
            Assert(DiagnosticReport.FileName(new DateTimeOffset(2026, 11, 6, 21, 5, 0, TimeSpan.Zero)) == "mira-report-20261106-2105.txt", "File name");
            RecentPlaybacks.Clear();
            return Task.CompletedTask;
        });

        await Test("errors.log : le chemin dans le code de Mira sur la même ligne, sans message ni fichier", async () =>
        {
            Exception caught;
            try { await ErrorTrail.FailAsync(@"C:\Users\ogsas\Videos\secret.mkv"); throw new Exception("not thrown"); }
            catch (InvalidOperationException ex) { caught = ex; }
            var line = ErrorLog.Line(caught);
            Assert(line.StartsWith("InvalidOperationException ", StringComparison.Ordinal), line);
            Assert(line.Contains("ErrorTrail.ThrowDeep < ErrorTrail.FailAsync", StringComparison.Ordinal), "Mira's way, async methods by their name: " + line);
            Assert(!line.Contains("secret", StringComparison.Ordinal) && !line.Contains("ogsas", StringComparison.Ordinal) && !line.Contains(".cs", StringComparison.Ordinal) && !line.Contains('\n'), "Nothing private, one line: " + line);

            var wrapped = new AggregateException(new TypeInitializationException("Mira.X", caught));
            var outer = ErrorLog.Line(wrapped);
            Assert(outer.StartsWith("AggregateException", StringComparison.Ordinal) && outer.Contains(" · inner TypeInitializationException", StringComparison.Ordinal)
                && outer.Contains(" · inner InvalidOperationException", StringComparison.Ordinal), "Inner errors followed: " + outer);

            try { ErrorTrail.Lambda(); } catch (FormatException ex) { Assert(ErrorLog.Line(ex).Contains("ErrorTrail.Lambda (lambda) < ErrorTrail.Lambda", StringComparison.Ordinal), "A lambda named by its method: " + ErrorLog.Line(ex)); }

            var profile = Path.Combine(run.Root, "errors-trail");
            ErrorLog.AppendFatal(profile, caught);
            var written = File.ReadAllLines(Path.Combine(profile, "errors.log"));
            Assert(written.Length == 1 && written[0].Contains(" Fatal: InvalidOperationException", StringComparison.Ordinal), string.Join("\n", written));
            Assert(ErrorLog.TakeTrouble(profile) == ErrorLog.Trouble.Closed && ErrorLog.TakeTrouble(profile) == ErrorLog.Trouble.None, "An end remembered once for the next start");
        });

        await Test("Fenêtre figée : écrite dans errors.log avec l'appel à mpv qui la tient, retenue pour le démarrage suivant", async () =>
        {
            var profile = Path.Combine(run.Root, "freeze");
            var queue = new System.Collections.Concurrent.ConcurrentQueue<Action>();
            string? call = null;
            async Task Answer(int ms)
            {
                var until = DateTime.UtcNow.AddMilliseconds(ms);
                while (DateTime.UtcNow < until) { while (queue.TryDequeue(out var action)) action(); await Task.Delay(10); }
            }
            using (new InterfaceWatchdog(profile, queue.Enqueue, () => call, () => "playing", TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(400), TimeSpan.FromMilliseconds(900)))
            {
                await Answer(300);
                // A short pause (under the threshold): nothing.
                await Task.Delay(200); await Answer(300);
                Assert(!File.Exists(Path.Combine(profile, "errors.log")), "A short pause is no freeze");
                call = "get track-list";
                await Task.Delay(1300);
                call = null;
                await Answer(400);
            }
            var lines = File.ReadAllLines(Path.Combine(profile, "errors.log"));
            Assert(lines.Length == 2 && lines[0].Contains("Freeze: the window still not answering after", StringComparison.Ordinal)
                && lines[1].Contains("Freeze: the window did not answer for", StringComparison.Ordinal) && lines.All(x => x.EndsWith(", playing, in mpv get track-list", StringComparison.Ordinal)), string.Join("\n", lines));
            Assert(ErrorLog.TakeTrouble(profile) == ErrorLog.Trouble.Froze, "A long freeze remembered");
            ErrorLog.Remember(profile, ErrorLog.Trouble.Closed); ErrorLog.Remember(profile, ErrorLog.Trouble.Froze);
            Assert(ErrorLog.TakeTrouble(profile) == ErrorLog.Trouble.Closed, "An end wins over a freeze");
        });
    }
}

namespace Mira.Tests.Trail
{
    /// <summary>Failures in Mira's code (ErrorLog keeps only the namespaces of Mira): two methods deep, the outer one async; a lambda.</summary>
    internal static class ErrorTrail
    {
        public static async Task FailAsync(string path) { await Task.Yield(); ThrowDeep(path); }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void ThrowDeep(string path) => throw new InvalidOperationException("Can't open " + path);
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void Lambda() { Action fail = () => throw new FormatException(); fail(); }
    }
}
