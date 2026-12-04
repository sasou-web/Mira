using Mira.Core;
using Mira.Core.TorLink;
using Mira.Jellyfin;
using static TestSupport;

/// <summary>
/// « Watch now »: which pieces of a file have arrived (and only those bytes), when the film can start without catching up
/// with the download, which releases are tried, which file of a torrent plays, and the words of each state.
/// </summary>
internal static class WatchNowTests
{
    private const long Mb = 1L << 20;

    public static async Task RunAsync(TestRun run)
    {
        var Test = run.Test;

        await Test("Regarder maintenant : seuls les morceaux arrivés se lisent, même quand le fichier ne commence pas au début d'un morceau", () =>
        {
            // Pieces of 4 MB; the file starts 1 MB into piece 2 and is 10 MB long: pieces 2, 3, 4 (2 = downloaded).
            int[] states = [0, 0, 2, 2, 0];
            var pieces = LivePieces.Of(states, 4 * Mb, 9 * Mb, 10 * Mb);
            Assert(pieces.FirstPiece == 2 && pieces.Arrived.Length == 3, $"First {pieces.FirstPiece}, {pieces.Arrived.Length} pieces");
            Assert(pieces.Available(0) == 7 * Mb, $"From 0: {pieces.Available(0) / (double)Mb} MB");
            Assert(pieces.Available(6 * Mb) == 1 * Mb, $"From 6 MB: {pieces.Available(6 * Mb)}");
            Assert(pieces.Available(7 * Mb) == 0 && pieces.Available(9 * Mb) == 0, "The last piece hasn't arrived");
            Assert(pieces.Available(-1) == 0 && pieces.Available(10 * Mb) == 0, "Outside the file");
            Assert(!pieces.Whole && pieces.Bytes == 7 * Mb && !pieces.Tail(1 * Mb), "Not whole, no tail");
            var back = LivePieces.FromBits(4 * Mb, 9 * Mb, 10 * Mb, pieces.Bits())!;
            Assert(back.Arrived.SequenceEqual(pieces.Arrived), "Bits back and forth");
            Assert(LivePieces.FromBits(4 * Mb, 9 * Mb, 10 * Mb, "not base64!") is null && LivePieces.FromBits(4 * Mb, 9 * Mb, 100 * Mb, pieces.Bits()) is null, "Bad bits refused");
            var whole = LivePieces.Of([2, 2, 2, 2, 2], 4 * Mb, 9 * Mb, 10 * Mb);
            Assert(whole.Whole && whole.Available(0) == 10 * Mb && whole.Tail(4 * Mb), "Whole file");
            return Task.CompletedTask;
        });

        await Test("Regarder maintenant : départ quand le début et la fin sont là et que le débit tient le film", () =>
        {
            // A 40-minute episode of 1.6 GB (≈ 5.6 Mb/s, 0.67 MB/s), pieces of 2 MB.
            const long size = 1600 * Mb; var runtime = TimeSpan.FromMinutes(40);
            var count = (int)(size / (2 * Mb));
            int[] States(long start, bool tail) => Enumerable.Range(0, count).Select(i => (long)i * 2 * Mb < start || tail && i >= count - 2 ? 2 : 0).ToArray();
            var fastEarly = WatchNow.Judge(LivePieces.Of(States(10 * Mb, tail: true), 2 * Mb, 0, size), speed: 9 * Mb, runtime);
            Assert(fastEarly.Phase == LivePhase.Loading && fastEarly.Percent < 100 && fastEarly.Eta is not null, $"Start missing: {fastEarly}");
            var fastReady = WatchNow.Judge(LivePieces.Of(States(24 * Mb, tail: true), 2 * Mb, 0, size), speed: 9 * Mb, runtime);
            Assert(fastReady.Phase == LivePhase.Ready, $"30 s and the end: {fastReady}");
            var noTail = WatchNow.Judge(LivePieces.Of(States(24 * Mb, tail: false), 2 * Mb, 0, size), speed: 9 * Mb, runtime);
            Assert(noTail.Phase == LivePhase.Loading, $"Without the end of the file: {noTail}");
            // At half the film's bitrate: about 58 % of the file in hand before starting, said as slow.
            var slow = WatchNow.Judge(LivePieces.Of(States(24 * Mb, tail: true), 2 * Mb, 0, size), speed: 0.33 * Mb, runtime);
            Assert(slow.Phase == LivePhase.Slow && slow.Eta > TimeSpan.FromMinutes(20), $"Slow: {slow}");
            var later = WatchNow.Judge(LivePieces.Of(States(1000 * Mb, tail: true), 2 * Mb, 0, size), speed: 0.33 * Mb, runtime);
            Assert(later.Phase == LivePhase.Ready, $"Enough in hand at that speed: {later}");
            var stopped = WatchNow.Judge(LivePieces.Of(States(0, tail: false), 2 * Mb, 0, size), speed: 0, runtime);
            Assert(stopped.Phase == LivePhase.Loading && stopped.Eta is null && stopped.Percent == 0, $"Nothing yet: {stopped}");
            return Task.CompletedTask;
        });

        await Test("Regarder maintenant : les versions essayées, jamais filmées en salle, mortes, trop peu partagées ou trop lourdes", () =>
        {
            RelayHit Hit(string name, long size, int seeders, string source = "knaben") => new(name, name, size, seeders, 0, source, null, "tv");
            var hits = new[]
            {
                Hit("Arcane.S02E04.MULTi.1080p.WEB-DL.H264-NOTAG", 1600 * Mb, 42),
                Hit("Arcane.S02E04.1080p.WEB-DL.x265-GRP", 900 * Mb, 3),
                Hit("Arcane.S02E04.720p.WEB-DL.x264-OTHER", 700 * Mb, 61),
                Hit("Arcane.S02E04.2160p.REMUX.HEVC-BIG", 30_000 * Mb, 90),
                Hit("Arcane.S02E04.CAM.x264", 400 * Mb, 80),
                Hit("Arcane.S02.MULTi.1080p.WEB-DL.H264-PACK", 15_000 * Mb, 100),
            };
            var group = ReleaseRanking.Group(hits).Single(g => !g.Pack);
            var tried = WatchNow.Candidates(group);
            Assert(tried.Count == 2 && tried[0].Hit.Name.Contains("NOTAG") && tried[1].Hit.Name.Contains("OTHER"), "Tried: " + string.Join(", ", tried.Select(x => x.Hit.Name)));
            var pack = ReleaseRanking.Group(hits).Single(g => g.Pack);
            Assert(WatchNow.Candidates(pack).Count == 0, "A pack only for a chosen episode");
            Assert(WatchNow.Candidates(pack, episode: 4).Count == 1, "The pack for E4");
            return Task.CompletedTask;
        });

        await Test("Regarder maintenant : le fichier lu dans un torrent, l'épisode d'un pack, jamais l'échantillon", () =>
        {
            var pack = Enumerable.Range(1, 9).Select(n => new LinkFile(n - 1, $"Arcane.S02/Arcane.S02E{n:00}.1080p.mkv", 1600 * Mb))
                .Append(new LinkFile(9, "Arcane.S02/Arcane.S02E04.fr.srt", 40_000)).ToList();
            Assert(WatchNow.FileOf(pack, 2, 4) == 3, "E04");
            Assert(WatchNow.FileOf(pack, 2, 12) is null, "An episode the pack hasn't");
            var film = new List<LinkFile> { new(0, "Film.2001/Sample/sample.mkv", 30 * Mb), new(1, "Film.2001/Film.2001.1080p.mkv", 8000 * Mb), new(2, "Film.2001/Film.2001-sample.mkv", 40 * Mb), new(3, "Film.2001/readme.txt", 10) };
            Assert(WatchNow.FileOf(film, null, null) == 1, "The film, not the samples");
            Assert(WatchNow.FileOf([new(0, "notes.txt", 10)], null, null) is null, "No video");
            return Task.CompletedTask;
        });

        await Test("Regarder maintenant : les mots de chaque état", () =>
        {
            Lang.Use("en");
            try
            {
                var state = new LiveState("a", LivePhase.Loading, 64, 20, 9_856_000, 42, 1600 * Mb, 20 * Mb, "Arcane", "1080p", 1, 2, null);
                var (title, detail) = WatchNow.Words(state);
                Assert(title == "Loading the start" && detail == "42 sharing · 9.4 MB/s · starts in about 20 s", $"{title} / {detail}");
                (title, detail) = WatchNow.Words(state with { Phase = LivePhase.Slow, Eta = 700 });
                Assert(title == "Slower than the film" && detail.StartsWith("ready to watch in about 12 min", StringComparison.Ordinal), detail);
                (title, detail) = WatchNow.Words(state with { Phase = LivePhase.Failed, Failure = LiveFailure.Nobody, Sources = 3 });
                Assert(title == "Nobody is sharing it right now" && detail == "Mira tried 3 versions.", detail);
                Assert(WatchNow.About(TimeSpan.FromMinutes(70)) == "about 1 hr 10 min", WatchNow.About(TimeSpan.FromMinutes(70)));
                Assert(WatchNow.NotHereYet(TimeSpan.FromMinutes(4)).Detail == "about 4 min · it arrives in order", "Not here yet");
            }
            finally { Lang.Use("fr"); }
            return Task.CompletedTask;
        });
        await Test("Regarder maintenant : le relais de l'extension, de la demande au fichier servi, chacun le sien", () =>
        {
            var now = DateTimeOffset.Parse("2026-12-04T21:00:00Z");
            var relay = new TorLinkRelay(() => now);
            const string me = "0123456789abcdef0123456789abcdef", other = "fedcba9876543210fedcba9876543210";
            // A search done by the agent, its results kept with their magnets.
            relay.Exchange("pc-1", new AgentReport("SALON-PC", true, null, [], [], null, null, null, QBittorrent: true));
            var (searchId, _) = relay.Search("Arcane", "tv");
            var work = relay.Exchange("pc-1", new AgentReport("SALON-PC", true, null, [], [], null, null, null, QBittorrent: true));
            var hash1 = new string('a', 40); var hash2 = new string('b', 40);
            AgentHit Hit(string hash, string name) => new(hash, name, 1600 * Mb, 42, 3, "knaben", $"magnet:?xt=urn:btih:{hash}&dn={name}", null);
            relay.Exchange("pc-1", new AgentReport("SALON-PC", true, null, [], [], [new(work.Searches[0].Id, "done", [Hit(hash1, "Arcane.S02E04.1080p"), Hit(hash2, "Arcane.S02E04.720p")], null)], null, null, QBittorrent: true));
            // No agent on the live exchange yet: said at once, nothing waits for nothing.
            var (none, error) = relay.LiveStart(me, searchId, [hash1, hash2], 2, 4, null, null);
            Assert(none is null && error!.Contains("Mira ouvert sur le PC de Jellyfin"), "Without the agent: " + error);
            relay.LiveExchange("pc-1", new LiveAgentReport([]));
            Assert(relay.LiveStart(me, "nope", [hash1], null, null, null, null).Error!.Contains("plus là"), "Unknown search");
            Assert(relay.LiveStart(me, searchId, [hash1, hash1], null, null, null, null).Error == "Demande inconnue.", "Twice the same hit");
            var (id, _) = relay.LiveStart(me, searchId, [hash1, hash2], 2, 4, null, null);
            Assert(id is { Length: 32 }, "Asked");
            Assert(relay.LiveStart(me, searchId, [hash1, hash2], 2, 4, null, null).Id == id, "Asked twice = the same");
            Assert(relay.LiveStateOf(id!, other, administrator: false) is null && relay.LiveStateOf(id!, me, false) is { Phase: LivePhase.Waiting }, "Only its own account");
            Assert(relay.LiveFile(id!, me, false) is null, "No file before the agent says where");
            var taken = relay.LiveExchange("pc-1", new LiveAgentReport([]));
            Assert(taken.Starts is [{ Releases.Count: 2, Season: 2, Episode: 4 }] && taken.Starts[0].Releases[0].Magnet.Contains(hash1) && taken.Read.Contains(id!), "Handed with its magnets");
            Assert(relay.LiveExchange("pc-1", new LiveAgentReport([])).Starts.Count == 0, "Once");
            Assert(relay.LiveExchange("pc-2", new LiveAgentReport([])).Starts.Count == 0, "Another PC while the first is there: nothing");
            // The agent reports: half the file arrived.
            var pieces = LivePieces.Of([2, 2, 0, 0], 4 * Mb, 0, 16 * Mb);
            var state = new LiveState(id!, LivePhase.Loading, 40, 20, 9 * Mb, 42, 16 * Mb, 8 * Mb, "Arcane.S02E04.1080p", "1080p", 1, 2, null);
            relay.LiveExchange("pc-1", new LiveAgentReport([new(state, "/data/Arcane.S02E04.1080p.mkv", 4 * Mb, 0, pieces.Bits())]));
            Assert(relay.LiveFile(id!, me, false) is { } file && file.Path.EndsWith(".mkv") && file.Pieces.Available(0) == 8 * Mb, "Served from its pieces");
            Assert(relay.LiveFile(id!, other, false) is null && relay.LiveFile(id!, other, true) is not null, "An administrator reads any");
            relay.LiveExchange("pc-1", new LiveAgentReport([new(state, "relative/path.mkv", 4 * Mb, 0, pieces.Bits())]));
            Assert(relay.LiveFile(id!, me, false)!.Value.Path.StartsWith("/data/"), "A path that isn't whole is ignored");
            // Orders reach the agent once.
            Assert(relay.LiveOrder(id!, me, false, "next") == true && relay.LiveOrder(id!, me, false, "rm -rf") == false && relay.LiveOrder(id!, other, false, "stop") is null, "Orders");
            Assert(relay.LiveExchange("pc-1", new LiveAgentReport([])).Controls is [{ Action: "next" }], "Order handed");
            Assert(relay.LiveExchange("pc-1", new LiveAgentReport([])).Controls.Count == 0, "Once");
            // The agent silent: not served, and said.
            now += TorLinkRelay.LiveSilent;
            Assert(relay.LiveFile(id!, me, false) is null && relay.LiveStateOf(id!, me, false) is { Phase: LivePhase.Failed, Failure: LiveFailure.Agent }, "Silent agent");
            return Task.CompletedTask;
        });

        await Test("Regarder maintenant : les plages demandées par le lecteur", () =>
        {
            Assert(LiveRange.Parse(null, 100) == new LiveRange(0, 99, false), "Whole");
            Assert(LiveRange.Parse("bytes=10-", 100) == new LiveRange(10, 99, true), "From 10");
            Assert(LiveRange.Parse("bytes=10-19", 100) == new LiveRange(10, 19, true), "10 to 19");
            Assert(LiveRange.Parse("bytes=90-500", 100) == new LiveRange(90, 99, true), "Cut at the end");
            Assert(LiveRange.Parse("bytes=-30", 100) == new LiveRange(70, 99, true), "Last 30");
            Assert(LiveRange.Parse("bytes=100-", 100) is null && LiveRange.Parse("bytes=5-2", 100) is null && LiveRange.Parse("bytes=0-1,5-6", 100) is null && LiveRange.Parse("items=0-1", 100) is null, "Refused");
            Assert(LiveRange.ContentType("/x/a.MKV") == "video/x-matroska" && LiveRange.ContentType("a.mp4") == "video/mp4", "Types");
            return Task.CompletedTask;
        });
    }
}
