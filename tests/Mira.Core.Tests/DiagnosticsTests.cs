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
        await Test("Rapport de diagnostic : les dates du calendrier de tous, même sur un ordinateur réglé en Thaïlande, en Iran ou en Arabie saoudite", () =>
        {
            var at = new DateTimeOffset(2026, 12, 24, 21, 5, 0, TimeSpan.Zero); var before = System.Globalization.CultureInfo.CurrentCulture;
            try
            {
                foreach (var region in new[] { "th-TH", "fa-IR", "ar-SA", "en-TH" })
                {
                    System.Globalization.CultureInfo.CurrentCulture = new(region);
                    Assert(DiagnosticReport.FileName(at) == "mira-report-20261224-2105.txt", $"{region}: {DiagnosticReport.FileName(at)}");
                    Assert(new PlaybackTrace(at, "Movie", null, null, null, "file as it is", null).Line == "2026-12-24 21:05 Movie · file as it is", $"{region}: another calendar in the playbacks");
                }
            }
            finally { System.Globalization.CultureInfo.CurrentCulture = before; }
            return Task.CompletedTask;
        });
        await Test("Rapport de diagnostic : rien de privé ne sort, réseau nommé par sa sorte, lignes du groupe (tests/fixtures/diagnostics.json)", () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "diagnostics.json")));
            foreach (var row in fixture.RootElement.GetProperty("redact").EnumerateArray())
            {
                var found = DiagnosticReport.Redact(row[0].GetString()!);
                Assert(found == row[1].GetString(), $"{row[0]} → {found}");
            }
            foreach (var row in fixture.RootElement.GetProperty("group").EnumerateArray())
            {
                static long? Ticks(JsonElement x) => x.ValueKind == JsonValueKind.Null ? null : x.GetInt64();
                static bool? Flag(JsonElement x) => x.ValueKind == JsonValueKind.Null ? null : x.GetBoolean();
                var found = row.TryGetProperty("sent", out var sent) ? GroupJournal.Sent(sent[0].GetString()!, Ticks(sent[1]), Flag(sent[2]))
                    : row.TryGetProperty("heard", out var heard) ? GroupJournal.Heard(new Together.Plan(heard[0].GetString()!, heard[1].GetInt64(), heard[2].GetDouble()))
                    : row.TryGetProperty("update", out var update) ? GroupJournal.Update(update[0].GetString(), update[1], update[2].ValueKind == JsonValueKind.Null ? null : update[2].GetInt32())
                    : row.GetProperty("catchup") is var catchup ? GroupJournal.Catchup(catchup[0].GetDouble(), new Together.Catchup(catchup[1].GetDouble(), catchup[2].GetBoolean(), 0)) : null;
                Assert(found == row.GetProperty("line").GetString(), $"{row} → {found}");
            }
            foreach (var row in fixture.RootElement.GetProperty("network").EnumerateArray())
            {
                var found = DiagnosticReport.NetworkOf(row[0].GetString());
                Assert(found == (row[1].ValueKind == JsonValueKind.Null ? null : row[1].GetString()), $"{row[0]} → {found}");
            }
            return Task.CompletedTask;
        });

        await Test("Rapport de diagnostic : un nom de compte en deux mots part en entier du chemin", () =>
        {
            foreach (var (line, expected) in new[]
            {
                (@"Cannot open file 'C:\Users\Jean Dupont\Videos\x.mkv': Permission denied", @"Cannot open file 'C:\Users\…\Videos\x.mkv': Permission denied"),
                (@"C:\Users\Shaun O'Hara Smith\Videos and C:\Users\Alex", @"C:\Users\…\Videos and C:\Users\…"),
                ("/Users/Jean Dupont/Library/Mira", "/Users/…/Library/Mira"),
                ("'/home/alex' opened, '/mnt/films/x.mkv' not", "'/home/…' opened, '/mnt/films/x.mkv' not"),
            })
                Assert(DiagnosticReport.Redact(line) == expected, $"{line} → {DiagnosticReport.Redact(line)}");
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

        await Test("Rapport de diagnostic : pourquoi mpv a abandonné un fichier, ses derniers messages, sans adresse", () =>
        {
            PlayerJournal.Clear();
            var at = new DateTimeOffset(2026, 12, 5, 13, 14, 0, TimeSpan.Zero);
            var said = Enumerable.Range(0, 8).Select(i => $"[ffmpeg] old {i}").Append("[stream] Failed to open http://100.114.247.13:8096/Videos/0123456789abcdef0123456789abcdef/stream?static=true\n").Append("[ffmpeg] tcp: Connection timed out\r\n");
            var line = PlayerJournal.Failure(-13, "loading failed", said);
            Assert(line.StartsWith("mpv failed: loading failed (-13) · ", StringComparison.Ordinal) && line.EndsWith("[ffmpeg] tcp: Connection timed out", StringComparison.Ordinal), line);
            Assert(!line.Contains("old 3", StringComparison.Ordinal) && line.Contains("old 4", StringComparison.Ordinal), "The newest " + PlayerJournal.Said + " only: " + line);
            Assert(PlayerJournal.Failure(-13, null, []) == "mpv failed: error (-13) · mpv said nothing", "Nothing said");
            PlayerJournal.Add(at, line);
            var report = DiagnosticReport.Build("Mira for Windows", null, null, [], [], [], at, [], null, PlayerJournal.All);
            Assert(report.Contains("Player failures (this run of Mira)", StringComparison.Ordinal) && report.Contains("tcp: Connection timed out", StringComparison.Ordinal), report);
            foreach (var part in new[] { "100.114", "0123456789abcdef" }) Assert(!report.Contains(part, StringComparison.Ordinal), "Leaked: " + part);
            Assert(!DiagnosticReport.Build("Mira for Windows", null, null, [], [], [], at, []).Contains("Player failures", StringComparison.Ordinal), "No failure, no section");
            for (var i = 0; i < PlayerJournal.Kept + 3; i++) PlayerJournal.Add(at, "failure " + i);
            Assert(PlayerJournal.All.Count == PlayerJournal.Kept, "The newest failures kept");
            PlayerJournal.Clear();
            return Task.CompletedTask;
        });

        await Test("Rapport de diagnostic : le journal du groupe « Regarder ensemble », sans nom ni titre, seulement s'il y a eu un groupe", () =>
        {
            GroupJournal.Clear();
            var at = new DateTimeOffset(2026, 12, 4, 21, 0, 0, TimeSpan.Zero);
            using (var joined = JsonDocument.Parse("""{"GroupId":"5f2a9c1e8b7d4a3f6e0c9b8a7d6e5f4a","GroupName":"Groupe de ogsas","Participants":["ogsas","Sam"],"State":"Idle"}"""))
                GroupJournal.Add(at, GroupJournal.Update("GroupJoined", joined.RootElement, 2));
            using (var who = JsonDocument.Parse("\"Sam\"")) GroupJournal.Add(at, GroupJournal.Update("UserJoined", who.RootElement));
            using (var state = JsonDocument.Parse("""{"State":"Waiting","Reason":"Buffer"}""")) GroupJournal.Add(at, GroupJournal.Update("StateUpdate", state.RootElement));
            using (var queue = JsonDocument.Parse("""{"Playlist":[{"ItemId":"a1","PlaylistItemId":"p1"}],"PlayingItemIndex":0,"StartPositionTicks":1200000000,"Reason":"NewPlaylist"}"""))
                GroupJournal.Add(at, GroupJournal.Update("PlayQueue", queue.RootElement));
            GroupJournal.Add(at, GroupJournal.Sent("Buffering", 1200000000, false));
            GroupJournal.Add(at, GroupJournal.Heard(new Together.Plan("play", 412, 120)));
            GroupJournal.Add(at, GroupJournal.Catchup(0.4, new Together.Catchup(0.95, false, 0)));
            GroupJournal.Add(at, GroupJournal.Catchup(-5, new Together.Catchup(1, true, 0)));
            var lines = GroupJournal.All;
            foreach (var part in new[] { "group GroupJoined, 2 in it", "group UserJoined: someone", "group StateUpdate Waiting (Buffer)", "group PlayQueue starts at 120.0 s (NewPlaylist)",
                "sent Buffering at 120.0 s paused", "heard play at 120.0 s in 412 ms", "speed 0.95 (+0.40 s off)", "jumped to the group (-5.00 s off)" })
                Assert(lines.Any(x => x.EndsWith(part, StringComparison.Ordinal)), "Missing: " + part + "\n" + string.Join("\n", lines));
            var report = DiagnosticReport.Build("Mira for Windows", null, null, [], [], [], at, ["ogsas"], lines);
            Assert(report.Contains("Watch together (this run of Mira", StringComparison.Ordinal) && report.Contains("heard play at 120.0 s in 412 ms", StringComparison.Ordinal), report);
            foreach (var part in new[] { "Sam", "ogsas", "Groupe de", "5f2a9c1e" }) Assert(!report.Contains(part, StringComparison.Ordinal), "Leaked: " + part);
            Assert(!DiagnosticReport.Build("Mira for Windows", null, null, [], [], [], at, [], []).Contains("Watch together", StringComparison.Ordinal), "No group, no section");
            for (var i = 0; i < GroupJournal.Kept + 5; i++) GroupJournal.Add(at, "line " + i);
            Assert(GroupJournal.All.Count == GroupJournal.Kept && GroupJournal.All[^1].EndsWith("line " + (GroupJournal.Kept + 4), StringComparison.Ordinal), "The newest lines kept");
            GroupJournal.Clear();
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
