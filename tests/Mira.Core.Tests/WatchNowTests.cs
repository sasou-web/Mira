using System.IO;
using System.Net.Http;
using Mira.Core;
using Mira.Core.TorLink;
using Mira.Jellyfin;
using static TestSupport;

/// <summary>
/// « Watch now »: which pieces of a file have arrived (and only those bytes), when the film can start without catching up
/// with the download, which releases are tried, which file of a torrent plays, and the words of each state.
/// </summary>
internal static partial class WatchNowTests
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

        await Test("Regarder maintenant : une petite vidéo part dès que qBittorrent a pris sa fin, le peu qu'en tient son dernier morceau", () =>
        {
            // What qBittorrent fetches first at each end is counted in pieces (1 % of the file, at least one), and the last one
            // holds only what is left of the file: one piece more was waited for, which comes with the rest, in order (Dell,
            // 2026-12-27: a film of 10 minutes stayed at 99 % for 4 min 34 s, until nearly all of it was there).
            var runtime = TimeSpan.FromMinutes(10);
            LivePieces File(long size, long piece, long offset, long start, int last)
            {
                var (first, count) = ((int)(offset / piece), (int)((offset + size - 1) / piece) + 1);
                return LivePieces.Of(Enumerable.Range(0, count).Select(i => (long)(i - first) * piece < start || i >= count - last ? 2 : 0).ToArray(), piece, offset, size);
            }
            foreach (var (size, piece, offset, last) in new[] { (276 * Mb + 34_567, Mb / 4, 0L, 12), (276 * Mb + 34_567, 4 * Mb, 0L, 1), (350 * Mb - 1, 2 * Mb, 5 * Mb + 3, 2), (700 * Mb + 1, 8 * Mb, 0L, 1), (90 * Mb + 5, 16 * Mb, 0L, 1) })
            {
                var ready = WatchNow.Judge(File(size, piece, offset, 40 * Mb, last), speed: 2 * Mb, runtime);
                Assert(ready.Phase == LivePhase.Ready, $"{size / Mb} MB in pieces of {piece / (double)Mb} MB: {ready}");
                var pieces = File(size, piece, offset, 40 * Mb, last - 1);
                Assert(WatchNow.Judge(pieces, speed: 2 * Mb, runtime) is { Phase: LivePhase.Loading } && WatchNow.EndForgotten(pieces), $"{size / Mb} MB, a piece of its end missing");
            }
            // A big one: its last 4 MB, never the whole 1 % (qBittorrent takes 40 MB there).
            Assert(WatchNow.Ended(File(4000 * Mb + 7, 2 * Mb, 0, 40 * Mb, 3)) && !WatchNow.Ended(File(4000 * Mb + 7, 2 * Mb, 0, 40 * Mb, 2)), "At most 4 MB");
            // A download slower than the film: what it lacks until its end, and 20 s more. A slow sharer keeps the next pieces that
            // long (libtorrent asks someone else after 20 s) while the rest arrives past them.
            var short10 = 600 * Mb;
            LivePhase At(long start) => WatchNow.Judge(File(short10, Mb, 0, start, 6), speed: 0.8 * Mb, runtime).Phase;
            Assert(At(210 * Mb) != LivePhase.Ready && At(215 * Mb) == LivePhase.Ready, $"1 MB/s of film at 0.8: {At(210 * Mb)}, {At(215 * Mb)}");
            // Its end comes with the rest: said as such, never « about 5 s » for minutes.
            var rest = WatchNow.Judge(File(276 * Mb + 34_567, Mb / 4, 0, 40 * Mb, 0), speed: Mb, runtime);
            Assert(rest is { Phase: LivePhase.Loading, Percent: 99 } && rest.Eta is { TotalSeconds: > 230 and < 240 }, $"The rest at 1 MB/s: {rest}");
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
            var group = ReleaseRanking.Group(hits, french: true).Single(g => !g.Pack);
            var tried = WatchNow.Candidates(group);
            Assert(tried.Count == 2 && tried[0].Hit.Name.Contains("NOTAG") && tried[1].Hit.Name.Contains("OTHER"), "Tried: " + string.Join(", ", tried.Select(x => x.Hit.Name)));
            var pack = ReleaseRanking.Group(hits, french: true).Single(g => g.Pack);
            Assert(WatchNow.Candidates(pack).Count == 0, "A pack only for a chosen episode");
            Assert(WatchNow.Candidates(pack, episode: 4).Count == 1, "The pack for E4");
            // The year once: under the title, not also in it (Dell, 2026-12-09).
            Assert(WatchNow.TitleOf("Night of the Living Dead (1968)", 1968) == "Night of the Living Dead" && WatchNow.TitleOf("Night of the Living Dead (1968)", 1990) == "Night of the Living Dead (1968)"
                && WatchNow.TitleOf("1917", 2019) == "1917" && WatchNow.TitleOf("(2019)", 2019) == "(2019)" && WatchNow.TitleOf("Arcane", null) == "Arcane", "TitleOf");
            return Task.CompletedTask;
        });

        await Test("Regarder maintenant : le fichier lu dans un torrent, l'épisode d'un pack, jamais l'échantillon", () =>
        {
            var pack = Enumerable.Range(1, 9).Select(n => new LinkFile(n - 1, $"Arcane.S02/Arcane.S02E{n:00}.1080p.mkv", 1600 * Mb))
                .Append(new LinkFile(9, "Arcane.S02/Arcane.S02E04.fr.srt", 40_000)).ToList();
            Assert(WatchNow.FileOf(pack, 2, 4) == 3, "E04");
            Assert(WatchNow.FileOf(pack, 2, 12) is null, "An episode the pack hasn't");
            // Files with only a number, or two episodes in one: read as they are placed (A1-5: « No video to play in this link »).
            static List<LinkFile> Named(params string[] paths) => [.. paths.Select((p, i) => new LinkFile(i, p, 900 * Mb))];
            foreach (var (files, name) in new (List<LinkFile>, string?)[]
            {
                (Named("Show Season 2/01 - One.mkv", "Show Season 2/02 - Two.mkv", "Show Season 2/03 - Three.mkv"), null),
                (Named("Show Season 2\\01 - One.mkv", "Show Season 2\\02 - Two.mkv", "Show Season 2\\03 - Three.mkv"), "Show Season 2"),
                (Named("Show Season 2/Episode 1.mkv", "Show Season 2/Episode 2.mkv", "Show Season 2/Episode 3.mkv"), null),
                (Named("Show.S02.1080p/E01.mkv", "Show.S02.1080p/E02.mkv"), "Show.S02.1080p"),
                (Named("Show S02/show.201.mkv", "Show S02/show.202.mkv", "Show S02/show.203.mkv"), null),
                (Named("Show.S02/Show.S02E03.mkv", "Show.S02/Show.S02E01E02.mkv"), null),
                (Named("Complete/Season 1/01 - A.mkv", "Complete/Season 2/02 - B.mkv", "Complete/Season 1/02 - C.mkv"), "Show Complete Series")
            })
            {
                Assert(WatchNow.FileOf(files, 2, 2, name) == 1, $"« {files[1].Path} », E02: {WatchNow.FileOf(files, 2, 2, name)}");
                Assert(WatchNow.FileOf(files, 2, 9, name) is null && WatchNow.FileOf(files, 3, 2, name) is null, $"« {files[1].Path} »: neither E09 nor season 3");
            }
            var film = new List<LinkFile> { new(0, "Film.2001/Sample/sample.mkv", 30 * Mb), new(1, "Film.2001/Film.2001.1080p.mkv", 8000 * Mb), new(2, "Film.2001/Film.2001-sample.mkv", 40 * Mb), new(3, "Film.2001/readme.txt", 10) };
            Assert(WatchNow.FileOf(film, null, null) == 1, "The film, not the samples");
            Assert(WatchNow.FileOf([new(0, "notes.txt", 10)], null, null) is null, "No video");
            return Task.CompletedTask;
        });

        await Test("Lire un téléchargement en cours : un film, un épisode ou un pack, jamais un fini ni un raté", () =>
        {
            Lang.Use("en");
            try
            {
                var film = new RelayDownload("a", "Jujutsu.Kaisen.0.2021.1080p.BluRay.REMUX.AVC.DTS-HD.MA.5.1", "downloading", 18, 81_000_000, 13, Eta: 300);
                Assert(DownloadPlays.Playable(film), "Under way: playable");
                Assert(DownloadPlays.Of(film) is { Series: false, Pack: false, Year: 2021 }, "A film, its year");
                Assert(DownloadPlays.Under(film, DownloadPlays.Of(film)!) == "2021 · arriving · 5 min left", DownloadPlays.Under(film, DownloadPlays.Of(film)!));
                Assert(DownloadPlays.Pill(film with { Progress = 100 }) != "100%", "Never 100% on a card still coming");
                Assert(DownloadPlays.Pill(film with { Status = "paused" }) == "Paused", "Paused");
                Assert(!DownloadPlays.Playable(film with { Progress = 100 }), "Finished: in the library");
                Assert(!DownloadPlays.Playable(film with { Status = "error" }), "Failed");
                Assert(DownloadPlays.Of(new RelayDownload("b", "Arcane.S02E04.1080p.WEB.x264", "queued", 0, 0, 0)) is { Series: true, Pack: false, Season: 2, Episode: 4 }, "One episode");
                var pack = DownloadPlays.Of(new RelayDownload("c", "Arcane.S02.1080p.WEB.x264", "downloading", 3, 0, 0));
                Assert(pack is { Pack: true, Season: 2 } && pack.Episodes[0] == 1 && pack.Episodes.Count == DownloadPlays.Guessed, "A season pack: which episode first");
                var third = new RelayDownload("d", "Paper.Lanterns.S03.1080p.WEB.x264", "downloading", 37, 0, 0, Episodes: [.. Enumerable.Range(1, 12).Reverse().Select(x => new RelayEpisode(3, x, 0))]);
                Assert(DownloadPlays.Of(third)!.Episodes.SequenceEqual(Enumerable.Range(1, 12)), "Its files say how many: 12, never 24");
                Assert(DownloadPlays.Of(third with { Episodes = [new(null, 4, 0), new(null, 2, 10)] })!.Episodes.SequenceEqual([2, 4]), "Files without a season are of the pack's own");
                Assert(DownloadPlays.Of(third with { Episodes = [new(3, 1, 0), new(3, 2, 0), new(0, 1, 0)] })!.Episodes.SequenceEqual([1, 2]), "A special isn't an episode of the season");
                Assert(DownloadPlays.Of(third with { Episodes = [new(1, 1, 0)] })!.Episodes.Count == DownloadPlays.Guessed, "Files of another season say nothing of this one");
                Assert(DownloadPlays.Of(third with { Episodes = null, Holds = [new(3, 2), new(null, 1), new(0, 1)] })!.Episodes.SequenceEqual([1, 2]), "TorLink: its file list says how many too");
            }
            finally { Lang.Use("fr"); }
            return Task.CompletedTask;
        });

        await Test("Lire un téléchargement en cours : son affiche, celle de TMDB de son année, sinon la première qui en a une", () =>
        {
            var film = DownloadPlays.Of(new RelayDownload("a", "Dune.2021.2160p.WEB-DL", "downloading", 5, 0, 0))!;
            var answer = System.Text.Json.JsonDocument.Parse("""{"results":[{"poster_path":null,"release_date":"2021-09-15"},{"poster_path":"/old.jpg","release_date":"1984-12-14"},{"poster_path":"/new.jpg","release_date":"2021-09-15"}]}""").RootElement;
            Assert(DownloadPosters.Poster(answer, film) == "/new.jpg", "Its year's");
            Assert(DownloadPosters.Poster(answer, film with { Year = 1999 }) == "/old.jpg", "Else the first with a poster");
            var show = DownloadPlays.Of(new RelayDownload("b", "Arcane.S02E04.1080p.WEB", "downloading", 5, 0, 0))!;
            Assert(DownloadPosters.Poster(System.Text.Json.JsonDocument.Parse("""{"results":[{"poster_path":"/arcane.jpg","first_air_date":"2021-11-06"}]}""").RootElement, show) == "/arcane.jpg", "A show");
            Assert(DownloadPosters.Poster(System.Text.Json.JsonDocument.Parse("""{"results":[{"poster_path":"x.jpg"}]}""").RootElement, film) is null && DownloadPosters.Poster(System.Text.Json.JsonDocument.Parse("[]").RootElement, film) is null, "Nothing else");
            return Task.CompletedTask;
        });

        await Test("Lire un téléchargement en cours : cas communs avec l'iPhone (tests/fixtures/arriving.json)", () =>
        {
            var repository = Repository() ?? throw new InvalidOperationException("Repository not found from " + AppContext.BaseDirectory);
            using var fixture = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "arriving.json")));
            var x = fixture.RootElement;
            static int? Number(System.Text.Json.JsonElement from, string name) => from.TryGetProperty(name, out var value) ? value.GetInt32() : null;
            try
            {
                foreach (var (language, at) in new[] { ("en", 0), ("fr", 1) })
                {
                    Lang.Use(language);
                    foreach (var one in x.GetProperty("downloads").EnumerateArray())
                    {
                        var name = one.GetProperty("name").GetString()!;
                        var download = new RelayDownload("a", name, one.GetProperty("status").GetString()!, (int)Math.Round(one.GetProperty("progress").GetDouble(), MidpointRounding.AwayFromZero), 0, 0,
                            Episodes: one.TryGetProperty("files", out var files) ? [.. files.EnumerateArray().Select(f => new RelayEpisode(f[0].GetInt32(), f[1].GetInt32(), 0))] : null);
                        Assert(DownloadPlays.Playable(download) == one.GetProperty("playable").GetBoolean(), $"Playable: {name}, {download.Status}");
                        if (!one.TryGetProperty("play", out var expected)) continue;
                        var play = DownloadPlays.Of(download)!;
                        var episodes = expected.TryGetProperty("episodes", out var range) ? Enumerable.Range(range[0].GetInt32(), range[1].GetInt32() - range[0].GetInt32() + 1).ToList() : [];
                        Assert(play.Title == expected.GetProperty("title").GetString() && play.Year == Number(expected, "year") && play.Series == expected.GetProperty("series").GetBoolean()
                            && play.Season == Number(expected, "season") && play.Episode == Number(expected, "episode") && play.Episodes.SequenceEqual(episodes)
                            && play.Several == (expected.TryGetProperty("several", out var seasons) ? (seasons[0].GetInt32(), (int?)seasons[1].GetInt32()) : ((int, int?)?)null)
                            && play.Anime == expected.TryGetProperty("anime", out _), $"{name}: {play}");
                        foreach (var (said, wanted) in new[] { (DownloadPlays.Pill(download), "pill"), (DownloadPlays.Under(download, play), "under"), (DownloadPlays.Whole(play), "whole") })
                            Assert(said == one.GetProperty(wanted)[at].GetString(), $"{name}: {wanted}, {said}");
                    }

                    foreach (var one in x.GetProperty("states").EnumerateArray())
                        Assert(WatchNow.Words(System.Text.Json.JsonSerializer.Deserialize<LiveState>(one.GetProperty("state"), RemoteProtocol.Json)!).Title == one.GetProperty("title")[at].GetString(), one.ToString());
                    foreach (var one in x.GetProperty("waits").EnumerateArray())
                        Assert(WatchNow.About(TimeSpan.FromSeconds(one[0].GetInt32())) == one[at + 1].GetString(), one.ToString());
                }

                foreach (var one in x.GetProperty("posters").EnumerateArray())
                    Assert(DownloadPosters.Poster(one.GetProperty("answer"), DownloadPlays.Of(new RelayDownload("a", one.GetProperty("download").GetString()!, "downloading", 5, 0, 0))!) == one.GetProperty("file").GetString(), one.ToString());
            }
            finally { Lang.Use("fr"); }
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
                // The picture waits: said when what comes next hasn't arrived, not when it has (the connection to Jellyfin is slow).
                var playing = state with { Phase = LivePhase.Ready, Size = 1000 * Mb, Edge = 500 * Mb };
                Assert(WatchNow.Waiting(playing, 298, 600) == "Not here yet · It arrives in order" && WatchNow.Waiting(playing with { Phase = LivePhase.Stalled }, 299.5, 600) is not null, "At the edge: " + WatchNow.Waiting(playing, 298, 600));
                Assert(WatchNow.Waiting(playing, 200, 600) is null && WatchNow.Waiting(playing with { Phase = LivePhase.Done }, 298, 600) is null && WatchNow.Waiting(null, 298, 600) is null && WatchNow.Waiting(playing, 0, 0) is null, "It has arrived, or it isn't a title on its way");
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
            // A whole path of the PC that runs Jellyfin (Windows on the runner of the Windows tests).
            var whole = OperatingSystem.IsWindows() ? @"D:\data\Arcane.S02E04.1080p.mkv" : "/data/Arcane.S02E04.1080p.mkv";
            relay.LiveExchange("pc-1", new LiveAgentReport([new(state, whole, 4 * Mb, 0, pieces.Bits())]));
            Assert(relay.LiveFile(id!, me, false) is { } file && file.Path.EndsWith(".mkv") && file.Pieces.Available(0) == 8 * Mb, "Served from its pieces");
            Assert(relay.LiveFile(id!, other, false) is null && relay.LiveFile(id!, other, true) is not null, "An administrator reads any");
            relay.LiveExchange("pc-1", new LiveAgentReport([new(state, "relative/path.mkv", 4 * Mb, 0, pieces.Bits())]));
            Assert(relay.LiveFile(id!, me, false)!.Value.Path == whole, "A path that isn't whole is ignored");
            // Orders reach the agent once.
            Assert(relay.LiveOrder(id!, me, false, "next") == true && relay.LiveOrder(id!, me, false, "rm -rf") == false && relay.LiveOrder(id!, other, false, "stop") is null, "Orders");
            Assert(relay.LiveExchange("pc-1", new LiveAgentReport([])).Controls is [{ Action: "next" }], "Order handed");
            Assert(relay.LiveExchange("pc-1", new LiveAgentReport([])).Controls.Count == 0, "Once");
            // The agent silent: not served, and said.
            now += TorLinkRelay.LiveSilent;
            Assert(relay.LiveFile(id!, me, false) is null && relay.LiveStateOf(id!, me, false) is { Phase: LivePhase.Failed, Failure: LiveFailure.Agent }, "Silent agent");
            // All there, watched for hours or paused for the night: still served in the morning, gone two days after its last look.
            void Report() => relay.LiveExchange("pc-1", new LiveAgentReport([new(state with { Phase = LivePhase.Done, Percent = 100, Arrived = 16 * Mb }, whole, 4 * Mb, 0, LivePieces.Of([2, 2, 2, 2], 4 * Mb, 0, 16 * Mb).Bits())]));
            for (var hour = 0; hour < 8; hour++) { now += TimeSpan.FromHours(1); Report(); Assert(relay.LiveStateOf(id!, me, false) is { Phase: LivePhase.Done } && relay.LiveFile(id!, me, false) is not null, $"Watched, {hour + 1} h after Play"); }
            now += TimeSpan.FromHours(14); Report();
            Assert(relay.LiveStateOf(id!, me, false) is { Phase: LivePhase.Done } && relay.LiveFile(id!, me, false) is not null && !relay.LiveOver(id!), "The next day");
            now += TimeSpan.FromHours(49); Report();
            Assert(relay.LiveStateOf(id!, me, false) is null, "Two days without a look: forgotten");
            return Task.CompletedTask;
        });
        await Test("Lire un téléchargement en cours : tout reçu, ses morceaux vérifiés encore, il reste là et se lit", () =>
        {
            Lang.Use("en");
            try
            {
                // A film of 53 GB, all received, whose pieces a slow disk still checks for an hour: neither in the library nor gone.
                var film = new RelayDownload("a", "Jujutsu.Kaisen.0.2021.2160p.BluRay.REMUX.HEVC", "downloading", 100, 0, 0, Size: 53L << 30, Downloaded: 53L << 30, Eta: 3900, Checked: 30);
                Assert(DownloadPlays.Playable(film), "Being checked: still there, and playable");
                Assert(DownloadPlays.Pill(film) == "30%", DownloadPlays.Pill(film));
                Assert(DownloadPlays.Under(film, DownloadPlays.Of(film)!) == "2021 · checking · 1 hr 5 min left", DownloadPlays.Under(film, DownloadPlays.Of(film)!));
                Assert(DownloadPlays.Playable(film with { Checked = null, Eta = null }) && DownloadPlays.Pill(film with { Checked = null, Eta = null }) == "99%", "An agent that does not say how far");
                Assert(!DownloadPlays.Playable(film with { Status = "completed" }) && !DownloadPlays.Playable(film with { Speed = 5 }), "Done, or still receiving at 100%: as before");
            }
            finally { Lang.Use("fr"); }
            return Task.CompletedTask;
        });

        await Test("Regarder maintenant : le relais, ce qui est lâché, l'autre épisode d'un pack, une remise perdue, la bibliothèque visée", () =>
        {
            var now = DateTimeOffset.Parse("2026-12-18T21:00:00Z");
            var relay = new TorLinkRelay(() => now);
            const string me = "0123456789abcdef0123456789abcdef";
            relay.Exchange("pc-1", new AgentReport("SALON-PC", true, null, [], [], null, null, null, QBittorrent: true));
            var (searchId, _) = relay.Search("Frieren", "anime");
            var work = relay.Exchange("pc-1", new AgentReport("SALON-PC", true, null, [], [], null, null, null, QBittorrent: true));
            var pack = new string('c', 40);
            AgentHit Hit(string hash, string name) => new(hash, name, 16_000 * Mb, 42, 3, "nyaa", $"magnet:?xt=urn:btih:{hash}&dn={name}", null);
            relay.Exchange("pc-1", new AgentReport("SALON-PC", true, null, [], [], [new(work.Searches[0].Id, "done", [Hit(pack, "[Group] Frieren S01 1080p")], null)], null, null, QBittorrent: true));
            relay.LiveExchange("pc-1", new LiveAgentReport([]));
            // Two episodes of the same pack: two « Watch now », each its own episode (GPT-L03).
            var (e4, _) = relay.LiveStart(me, searchId, [pack], 1, 4, null, null);
            var (e5, _) = relay.LiveStart(me, searchId, [pack], 1, 5, null, null);
            Assert(e4 is not null && e5 is not null && e4 != e5, "E4 and E5 of one pack: two");
            var taken = relay.LiveExchange("pc-1", new LiveAgentReport([]));
            Assert(taken.Starts.Select(x => x.Episode).Order().SequenceEqual([4, 5]) && taken.Starts.All(x => x.Kind == "anime"), "Each its episode, found among anime: " + string.Join(", ", taken.Starts.Select(x => $"{x.Episode} {x.Kind}")));
            // Closed on the way (« keep »): handed to the agent, then no longer a « Watch now » (GPT-L02).
            Assert(relay.LiveOrder(e4!, me, false, "keep") == true, "Keep");
            Assert(relay.LiveExchange("pc-1", new LiveAgentReport([])).Controls is [{ Action: "keep" }], "Keep handed");
            var (again, error) = relay.LiveStart(me, searchId, [pack], 1, 4, null, null);
            Assert(again is not null && again != e4 && error is null, "Asked again after « keep »: a new one, not the old id");
            // Let go, it takes no place: four more can be asked (MaxLive counts those under way only).
            relay.LiveOrder(e5!, me, false, "keep"); relay.LiveOrder(again!, me, false, "keep");
            relay.LiveExchange("pc-1", new LiveAgentReport([]));
            var room = Enumerable.Range(6, TorLinkRelay.MaxLive).Select(e => relay.LiveStart(me, searchId, [pack], 1, e, null, null)).ToList();
            Assert(room.All(x => x.Id is not null), "Room after « keep »: " + string.Join(" | ", room.Select(x => x.Error)));
            // Handed out, but the answer lost on the way: handed out again once the agent stays silent about it.
            var handed = relay.LiveExchange("pc-1", new LiveAgentReport([])).Starts.Select(x => x.Id).ToList();
            Assert(handed.Count == TorLinkRelay.MaxLive, "Handed: " + handed.Count);
            now += TorLinkRelay.LiveSilent;
            var redo = relay.LiveExchange("pc-1", new LiveAgentReport([]));
            Assert(redo.Starts.Select(x => x.Id).Order().SequenceEqual(handed.Order()), "Lost on the way: handed again");
            Assert(relay.LiveExchange("pc-1", new LiveAgentReport([])).Starts.Count == 0, "Then once");
            // Releases found on the PC of Jellyfin itself: the library its app said, once there is room.
            LiveRelease Film() => new($"magnet:?xt=urn:btih:{new string('d', 40)}&dn=Film", "Film.2024.1080p", 1, 9, "yts");
            Assert(relay.LiveStartReleases(me, true, [Film()], null, null, null, null, "movies").Id is null, "Four under way: the fifth refused");
            relay.LiveOrder(room[0].Id!, me, false, "keep");
            relay.LiveExchange("pc-1", new LiveAgentReport([]));
            Assert(relay.LiveStartReleases(me, true, [Film()], null, null, null, null, "movies").Id is not null
                && relay.LiveExchange("pc-1", new LiveAgentReport([])).Starts is [{ Kind: "movies" }], "Found here among films");
            return Task.CompletedTask;
        });

        await Test("Regarder maintenant : la version choisie pour un titre, le bon film ou le bon épisode, rien d'autre", () =>
        {
            RelayHit Hit(string name, int seeders = 40, long size = 1600 * Mb) => new(name, name, size, seeders, 0, "knaben", null);
            var film = new WatchNowTarget("Dune: Part Two", 2024, Series: false, OriginalTitle: "Dune: Part Two", RuntimeTicks: TimeSpan.FromMinutes(166).Ticks);
            var hits = new[]
            {
                Hit("Dune.Part.Two.2024.MULTi.1080p.WEB-DL.H264-NOTAG", size: 9000 * Mb), Hit("Dune.Part.Two.2024.2160p.REMUX-BIG", size: 70_000 * Mb),
                Hit("Dune.1984.1080p.BluRay.x264-OLD", size: 9000 * Mb), Hit("Dune.Part.Two.2024.CAM.x264", size: 1400 * Mb), Hit("Dune.Part.Two.2024.720p.WEB-DL-DEAD", seeders: 0),
                Hit("Dune.Prophecy.S01E01.1080p.WEB-DL-SHOW"),
            };
            var chosen = WatchNow.Choose(film, hits, french: true);
            Assert(chosen is [{ Hit.Name: "Dune.Part.Two.2024.MULTi.1080p.WEB-DL.H264-NOTAG" }], "The film: " + string.Join(", ", chosen.Select(x => x.Hit.Name)));
            var episode = new WatchNowTarget("Arcane", 2021, Series: true, Season: 2, Episode: 4);
            var shows = new[]
            {
                Hit("Arcane.S02E04.MULTi.1080p.WEB-DL-A"), Hit("Arcane.S02E05.1080p.WEB-DL-B"), Hit("Arcane.S01E04.1080p.WEB-DL-C"), Hit("Arcane.S02E03-E04.1080p.WEB-DL-D"),
                Hit("Arcane.S02.MULTi.1080p.WEB-DL-PACK", 90, 15_000 * Mb), Hit("Arcane.S01.1080p.WEB-DL-PACK1", 90, 15_000 * Mb), Hit("Arcane.S02E01-E03.1080p-PART", 90, 5000 * Mb),
            };
            chosen = WatchNow.Choose(episode, shows, french: true);
            Assert(chosen.Select(x => x.Hit.Name).SequenceEqual(["Arcane.S02E04.MULTi.1080p.WEB-DL-A", "Arcane.S02.MULTi.1080p.WEB-DL-PACK"]) && chosen[1].Release.Pack,
                "E4 alone, then the season's pack: " + string.Join(", ", chosen.Select(x => x.Hit.Name)));
            Assert(WatchNow.Choose(episode with { Episode = null }, shows, french: true).Count == 0 && WatchNow.Choose(film, [], french: true).Count == 0, "No episode asked, or nothing found");
            // Tracks in another language: the original version, a French dub only when nothing else is shared.
            var dubbed = new[] { Hit("Dune.Part.Two.2024.TRUEFRENCH.1080p.WEB-DL.H264-FW", 400, 9000 * Mb), Hit("Dune.Part.Two.2024.720p.WEB-DL.H264-GRP", 60, 4000 * Mb) };
            Assert(WatchNow.Choose(film, dubbed, french: false)[0].Hit.Name.Contains("720p", StringComparison.Ordinal) && WatchNow.Choose(film, dubbed, french: true)[0].Hit.Name.Contains("TRUEFRENCH", StringComparison.Ordinal),
                "In English: " + string.Join(", ", WatchNow.Choose(film, dubbed, french: false).Select(x => x.Hit.Name)));
            // An anime's packs seldom say their season: the first one's.
            var first = new WatchNowTarget("Sousou no Frieren", 2023, Series: true, Season: 1, Episode: 5, Anime: true);
            var batches = new[]
            {
                Hit("[SubsPlease] Sousou no Frieren (01-28) (1080p) [Batch]", 90, 38_000 * Mb), Hit("[Anime Time] Sousou no Frieren [720p][Batch]", 90, 9000 * Mb),
                Hit("[Judas] Sousou no Frieren (13-28) [1080p] (Batch)", 90, 16_000 * Mb), Hit("Sousou no Frieren Complete Series 1080p WEB-DL", 90, 60_000 * Mb),
            };
            chosen = WatchNow.Choose(first, batches, french: true);
            Assert(chosen.Select(x => x.Hit.Name).SequenceEqual([batches[0].Name, batches[1].Name]), "The packs of season 1: " + string.Join(", ", chosen.Select(x => x.Hit.Name)));
            Assert(WatchNow.Choose(first with { Season = 2 }, batches, french: true).Count == 0, "Never season 2's");
            return Task.CompletedTask;
        });

        await Test("Regarder maintenant : l'agent du PC de Jellyfin, d'une version muette à la suivante, le fichier d'un pack, les morceaux, l'arrêt", async () =>
        {
            var now = DateTimeOffset.Parse("2026-12-04T21:00:00Z");
            var qb = new FakeQBittorrent();
            using var client = new QBittorrentClient(18411, "secret", qb);
            var sent = new List<LiveAgentReport>();
            var work = new Queue<LiveAgentWork>();
            const string id = "0123456789abcdef0123456789abcdef";
            string dead = new('a', 40), pack = new('b', 40);
            LiveWork Asked() => new(id, [new($"magnet:?xt=urn:btih:{dead}&dn=Dead", "Arcane.S02E04.1080p.WEB-DL-DEAD", 1600 * Mb, 40, "knaben"),
                new($"magnet:?xt=urn:btih:{pack}&dn=Pack", "Arcane.S02.1080p.WEB-DL-PACK", 6400 * Mb, 90, "knaben")], 2, 4, TimeSpan.FromMinutes(40).Ticks, null);
            LiveAgentWork Nothing(params LiveControl[] controls) => new([], [.. controls], [id], 1);
            var agent = new LiveAgent(_ => Task.FromResult<QBittorrentClient?>(client), (report, _) => { sent.Add(report); return Task.FromResult<LiveAgentWork?>(work.Count > 0 ? work.Dequeue() : Nothing()); },
                () => "/data/downloads", () => now, _ => 100_000 * Mb);
            LiveReport Last() => agent.Reports.Single();

            work.Enqueue(new([Asked()], [], [id], 1));
            Assert(await agent.StepAsync(CancellationToken.None) == 1 && agent.Busy, "Taken");
            Assert(qb.Added.SequenceEqual([dead]) && qb.Torrents[dead].Sequential && qb.Torrents[dead].Category == QBittorrentSettings.Category, "First release added in order, in Mira's category");
            Assert(Last().State is { Phase: LivePhase.Connecting, Source: 1, Sources: 2 } && Last().Bits is null, "Connecting: " + Last().State);

            // Nobody answers for 45 s: the next release, the first removed with its files.
            now += WatchNow.Connect;
            await agent.StepAsync(CancellationToken.None);
            Assert(qb.Deleted.SequenceEqual([dead]) && qb.Added.SequenceEqual([dead, pack]), "Switched: " + string.Join(", ", qb.Deleted));

            // The pack's metadata: E04 played, the other videos never downloaded, the subtitles kept.
            const long piece = 4 * Mb;
            qb.Torrents[pack].Files = [("Arcane.S02/Arcane.S02E03.mkv", 1600 * Mb), ("Arcane.S02/Arcane.S02E04.mkv", 1600 * Mb), ("Arcane.S02/Arcane.S02E04.srt", 40_000), ("Arcane.S02/Arcane.S02E05.mkv", 1600 * Mb)];
            qb.Torrents[pack].PieceSize = piece;
            await agent.StepAsync(CancellationToken.None);
            Assert(qb.Torrents[pack].Skipped.Order().SequenceEqual([0, 3]), "Skipped: " + string.Join(", ", qb.Torrents[pack].Skipped));
            var report = Last();
            Assert(report.Path == Path.GetFullPath(Path.Combine("/data/downloads", "Arcane.S02", "Arcane.S02E04.mkv")) && report.FileOffset == 1600 * Mb && report.PieceSize == piece, $"Where: {report.Path} {report.FileOffset}");
            Assert(report.State is { Phase: LivePhase.Loading, Source: 2, Next: null, Size: 1600 * Mb }, "Loading: " + report.State);

            // Pieces arrive in order (the end first): the start and enough, then ready.
            var first = (int)(1600 * Mb / piece); var count = 400;
            qb.Arrive(pack, first, 40); qb.Arrive(pack, first + count - 2, 2); qb.Torrents[pack].Speed = 20 * Mb;
            now += TimeSpan.FromSeconds(1);
            await agent.StepAsync(CancellationToken.None);
            report = Last();
            Assert(report.State.Phase == LivePhase.Ready && LivePieces.FromBits(piece, report.FileOffset, 1600 * Mb, report.Bits)!.Available(0) == 160 * Mb, "Ready: " + report.State);

            // Nothing more for a minute once watching: said, not switched on its own.
            now += WatchNow.Stall;
            await agent.StepAsync(CancellationToken.None);
            Assert(Last().State.Phase == LivePhase.Stalled && qb.Deleted.Count == 1, "Stalled: " + Last().State);
            qb.Arrive(pack, first + 40, 10);
            now += TimeSpan.FromSeconds(1);
            await agent.StepAsync(CancellationToken.None);
            Assert(Last().State.Phase == LivePhase.Ready, "Back: " + Last().State);

            // Stop and delete: only this download's files.
            work.Enqueue(Nothing(new LiveControl(id, "stop")));
            await agent.StepAsync(CancellationToken.None);
            Assert(sent.Count > 0, "Reported");
            Assert(qb.Deleted.SequenceEqual([dead, pack]) && Last().State is { Phase: LivePhase.Failed, Failure: LiveFailure.Cancelled } && Last().Path is null && !agent.Busy, "Stopped: " + Last().State);
        });

        await Test("Regarder maintenant : un petit MP4 dont l'index dépasse son dernier morceau n'est pas ouvert avant de l'avoir", async () =>
        {
            var folder = Directory.CreateTempSubdirectory("mira-index-").FullName;
            try
            {
                var now = DateTimeOffset.Parse("2026-12-27T13:00:00Z");
                var qb = new FakeQBittorrent { Folder = folder };
                using var client = new QBittorrentClient(18411, "secret", qb);
                const string id = "0123456789abcdef0123456789abcdef"; const long piece = 4 * Mb;
                var hash = new string('c', 40);
                var starts = new Queue<LiveWork>([new(id, [new($"magnet:?xt=urn:btih:{hash}&dn=Short", "Short.Film.2008.1080p.WEB-DL-X", 200 * Mb, 40, "knaben")], null, null, TimeSpan.FromMinutes(10).Ticks, null)]);
                var agent = new LiveAgent(_ => Task.FromResult<QBittorrentClient?>(client), (_, _) => Task.FromResult<LiveAgentWork?>(new([.. starts.TryDequeue(out var one) ? new[] { one } : []], [], [id], 1)),
                    () => folder, () => now, _ => 100_000 * Mb);
                await agent.StepAsync(CancellationToken.None);
                // 200 MB and 100 KB: the last piece holds 100 KB, the index (« moov ») is the last 900 KB.
                const long size = 200 * Mb + 100 * 1024, index = size - 900 * 1024;
                using (var film = File.Create(Path.Combine(folder, "Short.Film.mp4")))
                {
                    void Box(long at, string type, long length)
                    {
                        var head = new byte[8];
                        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(head, (uint)length);
                        System.Text.Encoding.ASCII.GetBytes(type, head.AsSpan(4));
                        film.Position = at;
                        film.Write(head);
                    }
                    film.SetLength(size);
                    Box(0, "ftyp", 24); Box(24, "mdat", index - 24); Box(index, "moov", size - index);
                }
                qb.Torrents[hash].Files = [("Short.Film.mp4", size)];
                (qb.Torrents[hash].PieceSize, qb.Torrents[hash].Speed) = (piece, 2 * Mb);
                async Task<LivePhase> Next(int from, int count) { qb.Arrive(hash, from, count); now += TimeSpan.FromSeconds(1); await agent.StepAsync(CancellationToken.None); return agent.Reports.Single().State.Phase; }
                Assert(await Next(0, 10) == LivePhase.Loading && await Next(50, 1) == LivePhase.Loading, "Its last piece is there, not its index: " + agent.Reports.Single().State);
                Assert(await Next(49, 1) == LivePhase.Ready, "The index whole: " + agent.Reports.Single().State);
            }
            finally { Directory.Delete(folder, recursive: true); }
        });

        await Test("Regarder maintenant : un film court sur une connexion à peine plus lente que lui attend d'avoir assez d'avance", async () =>
        {
            // Dell, 2026-12-27, « Tears of Steel » (12 min) at 700 KB/s: its length unknown, it was taken for a film of 110 minutes,
            // started with 16 MB, and its picture froze for 10 then 20 s.
            var folder = Directory.CreateTempSubdirectory("mira-length-").FullName;
            try
            {
                var now = DateTimeOffset.Parse("2026-12-27T14:00:00Z");
                var qb = new FakeQBittorrent { Folder = folder };
                using var client = new QBittorrentClient(18411, "secret", qb);
                const string id = "0123456789abcdef0123456789abcdef"; const long piece = 4 * Mb, size = 560 * Mb;
                var hash = new string('c', 40);
                var starts = new Queue<LiveWork>([new(id, [new($"magnet:?xt=urn:btih:{hash}&dn=Short", "Short.Film.2012.1080p.WEB-DL-X", size, 40, "knaben")], null, null, null, null)]);
                var agent = new LiveAgent(_ => Task.FromResult<QBittorrentClient?>(client), (_, _) => Task.FromResult<LiveAgentWork?>(new([.. starts.TryDequeue(out var one) ? new[] { one } : []], [], [id], 1)),
                    () => folder, () => now, _ => 100_000 * Mb);
                await agent.StepAsync(CancellationToken.None);
                // Its index in front, which says 12 min 14 s.
                using (var film = File.Create(Path.Combine(folder, "Short.Film.mp4")))
                {
                    static byte[] Box(string type, long length, params byte[] body)
                    {
                        var box = new byte[8 + body.Length];
                        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(box, (uint)length);
                        System.Text.Encoding.ASCII.GetBytes(type, box.AsSpan(4));
                        body.CopyTo(box, 8);
                        return box;
                    }
                    var clock = new byte[100];
                    System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(clock.AsSpan(12), 1000);
                    System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(clock.AsSpan(16), 734_000);
                    film.SetLength(size);
                    film.Write([.. Box("ftyp", 16, new byte[8]), .. Box("moov", 8 + 108, Box("mvhd", 108, clock)), .. Box("mdat", size - 16 - 116)]);
                }
                qb.Torrents[hash].Files = [("Short.Film.mp4", size)];
                (qb.Torrents[hash].PieceSize, qb.Torrents[hash].Speed) = (piece, 700 * 1024);
                async Task<LiveState> Next(int from, int count, int seconds) { qb.Arrive(hash, from, count); now += TimeSpan.FromSeconds(seconds); await agent.StepAsync(CancellationToken.None); return agent.Reports.Single().State; }
                await Next(0, 6, 40); await Next((int)(size / piece) - 2, 2, 10);
                var early = await Next(6, 2, 10);
                Assert(early.Phase is LivePhase.Slow or LivePhase.Loading, "32 MB of a film of 12 min that needs 780 KB/s: " + early);
                var later = await Next(8, 50, 330);
                Assert(later.Phase == LivePhase.Ready, "232 MB: " + later);
            }
            finally { Directory.Delete(folder, recursive: true); }
        });

        await Test("Regarder maintenant : le pourcentage avant l'image n'avance que vers elle, même quand le débit tombe", async () =>
        {
            // Seen on a real PC, 2026-12-27: 6 %, 45 %, 9 %. The slower it comes, the more it takes before the film can start.
            var now = DateTimeOffset.Parse("2026-12-27T21:00:00Z"); var qb = new FakeQBittorrent(); using var client = new QBittorrentClient(18411, "secret", qb);
            const string id = "fedcba9876543210fedcba9876543211"; var hash = new string('d', 40); const long piece = 4 * Mb;
            qb.Torrents[hash] = new FakeTorrent { Files = [("Film.2001.mkv", 1600 * Mb)], PieceSize = piece, Speed = 20 * Mb };
            var starts = new Queue<LiveWork>([new(id, [new($"magnet:?xt=urn:btih:{hash}&dn=Film", "Film.2001.1080p.WEB-DL-X", 1600 * Mb, 40, "knaben")], null, null, TimeSpan.FromMinutes(40).Ticks, null)]);
            var agent = new LiveAgent(_ => Task.FromResult<QBittorrentClient?>(client), (_, _) => Task.FromResult<LiveAgentWork?>(new([.. starts.TryDequeue(out var one) ? new[] { one } : []], [], [id], 1)), () => "/data", () => now, _ => 100_000 * Mb);
            var said = new List<int>(); var judged = new List<int>();
            async Task Step(int pieces, long speed)
            {
                qb.Arrive(hash, 0, pieces); qb.Torrents[hash].Speed = speed; now += TimeSpan.FromSeconds(1); await agent.StepAsync(CancellationToken.None);
                var report = agent.Reports.Single(); Assert(report.State.Phase is LivePhase.Loading or LivePhase.Slow, "Before the picture: " + report.State);
                said.Add(report.State.Percent); judged.Add(WatchNow.Judge(LivePieces.FromBits(report.PieceSize, report.FileOffset, 1600 * Mb, report.Bits)!, speed, TimeSpan.FromMinutes(40)).Percent);
            }
            await Step(1, 20 * Mb); await Step(2, 20 * Mb); await Step(2, Mb / 5); await Step(3, Mb / 5);
            Assert(judged[2] < judged[1], "The slower speed asks for more: " + string.Join(", ", judged));
            Assert(said.Order().SequenceEqual(said) && said[^1] > 0, "It went back: " + string.Join(", ", said));
        });
        await Test("Regarder maintenant : l'agent laisse un téléchargement déjà là, fini = Done, oublié = téléchargement ordinaire", async () =>
        {
            var now = DateTimeOffset.Parse("2026-12-04T21:00:00Z");
            var qb = new FakeQBittorrent();
            using var client = new QBittorrentClient(18411, "secret", qb);
            const string id = "fedcba9876543210fedcba9876543210";
            var hash = new string('c', 40);
            qb.Torrents[hash] = new FakeTorrent { Files = [("Film.2001.mkv", 64 * Mb)], PieceSize = 4 * Mb };
            var read = true; var orders = new List<LiveControl>();
            var sent = new List<LiveAgentReport>();
            var asked = false; var again = new List<string>();
            var agent = new LiveAgent(_ => Task.FromResult<QBittorrentClient?>(client), (report, _) =>
            {
                sent.Add(report);
                LiveWork[] starts = asked ? [] : [new(id, [new($"magnet:?xt=urn:btih:{hash}&dn=Film", "Film.2001.1080p.WEB-DL-X", 64 * Mb, 40, "knaben")], null, null, null, null)];
                asked = true;
                return Task.FromResult<LiveAgentWork?>(new([.. starts], [], read ? [id] : [], 1));
            }, () => "/data", () => now, _ => 100_000 * Mb, asked: again.Add);
            await agent.StepAsync(CancellationToken.None);
            Assert(qb.Added.Count == 0 && qb.Torrents[hash].Sequential, "Already on the PC: put in order, not added again");
            // Deleted from the library since, and asked for again: whoever sorts it is told. Never for an episode: its whole pack would come back.
            Assert(again.SequenceEqual([hash]), "Not told it is asked for again: " + string.Join(", ", again));
            const string idEpisode = "00000000000000000000000000000005";
            var episode = new LiveAgent(_ => Task.FromResult<QBittorrentClient?>(client), (_, _) => Task.FromResult<LiveAgentWork?>(new(
                [new(idEpisode, [new($"magnet:?xt=urn:btih:{hash}&dn=S", "Series.S01.1080p-X", 64 * Mb, 40, "knaben")], 1, 2, null, null)], [], [idEpisode], 1)), () => "/data", () => now, _ => 100_000 * Mb, asked: again.Add);
            await episode.StepAsync(CancellationToken.None);
            Assert(again.Count == 1, "Told of an episode");
            qb.Arrive(hash, 0, 16);
            await agent.StepAsync(CancellationToken.None);
            Assert(agent.Reports.Single().State.Phase == LivePhase.Done && !agent.Busy, "Whole: " + agent.Reports.Single().State);
            // Already half here: only what is still to come needs room (GPT-L07).
            var half = new string('f', 40);
            qb.Torrents[half] = new FakeTorrent { Files = [("Half.2001.mkv", 64 * Mb)], PieceSize = 4 * Mb };
            qb.Arrive(half, 0, 8);
            const string idHalf = "00000000000000000000000000000004";
            var roomy = new LiveAgent(_ => Task.FromResult<QBittorrentClient?>(client), (_, _) => Task.FromResult<LiveAgentWork?>(new(
                [new(idHalf, [new($"magnet:?xt=urn:btih:{half}&dn=H", "Half.2001.1080p-X", 64 * Mb, 40, "knaben")], null, null, null, null)], [], [idHalf], 1)), () => "/data", () => now, _ => 40 * Mb);
            await roomy.StepAsync(CancellationToken.None);
            Assert(roomy.Reports.Single().State is { Phase: not LivePhase.Failed }, "32 MB to come, 40 MB free: " + roomy.Reports.Single().State);
            // Stop on one that was there before: never deleted.
            var hash2 = new string('d', 40);
            qb.Torrents[hash2] = new FakeTorrent { Files = [("Other.mkv", 64 * Mb)], PieceSize = 4 * Mb };
            const string id2 = "00000000000000000000000000000002";
            var second = new LiveAgent(_ => Task.FromResult<QBittorrentClient?>(client), (_, _) => Task.FromResult<LiveAgentWork?>(new(
                [new(id2, [new($"magnet:?xt=urn:btih:{hash2}&dn=O", "Other.2001.1080p-X", 64 * Mb, 40, "knaben")], null, null, null, null)], [new(id2, "stop")], [id2], 1)), () => "/data", () => now, _ => null);
            await second.StepAsync(CancellationToken.None);
            Assert(qb.Torrents.ContainsKey(hash2) && qb.Deleted.Count == 0 && !qb.Torrents[hash2].Sequential, "Not ours: left, back to a plain download");
            // Forgotten: in order no more, still downloading.
            var hash3 = new string('e', 40);
            const string id3 = "00000000000000000000000000000003";
            var third = new LiveAgent(_ => Task.FromResult<QBittorrentClient?>(client), (_, _) => Task.FromResult<LiveAgentWork?>(new(
                [new(id3, [new($"magnet:?xt=urn:btih:{hash3}&dn=T", "Third.2001.1080p-X", 64 * Mb, 40, "knaben")], null, null, null, null)], [], read ? [id3] : [], 1)), () => "/data", () => now, _ => null);
            await third.StepAsync(CancellationToken.None);
            Assert(third.Busy && qb.Torrents[hash3].Sequential, "Started");
            read = false; now += TimeSpan.FromMinutes(1);
            await third.StepAsync(CancellationToken.None);
            Assert(!third.Busy && qb.Torrents.ContainsKey(hash3) && !qb.Torrents[hash3].Sequential, "Forgotten: a plain download");
        });

        await Test("Lire un téléchargement en cours : le relais, seulement un téléchargement que l'agent a, avec le lien demandé", () =>
        {
            var now = DateTimeOffset.Parse("2026-12-19T19:00:00Z");
            var relay = new TorLinkRelay(() => now);
            const string me = "0123456789abcdef0123456789abcdef";
            var hash = new string('a', 40); var other = new string('b', 40);
            RelayDownload Row(string id, string name) => new(id, name, "downloading", 18, 81 * Mb, 13, 28_000 * Mb, 5_000 * Mb);
            // A download asked through the relay: its magnet with its trackers.
            relay.Exchange("pc-1", new AgentReport("MAISON-PC", true, null, [], [], null, null, null, QBittorrent: true));
            relay.Request($"magnet:?xt=urn:btih:{hash}&dn=Jujutsu&tr=udp%3A%2F%2Ftracker.example%3A1337", null, null, "Jujutsu Kaisen 0 (2021) 1080p Remux", 28_000 * Mb);
            relay.Exchange("pc-1", new AgentReport("MAISON-PC", true, null, [Row(hash, "Jujutsu Kaisen 0 (2021) 1080p Remux"), Row(other, "Frieren S01 1080p")], [], null, null, null, QBittorrent: true));
            // An agent of 0.9.30 takes « Watch now » but not this: said, nothing asked.
            relay.LiveExchange("pc-1", new LiveAgentReport([]));
            Assert(relay.Status().Agent is { Live: true, Handover: false }, "Old agent: no handover");
            Assert(relay.LiveStartDownload(me, hash, null, null, null).Error!.Contains("Mets à jour"), "Old agent refused");
            relay.LiveExchange("pc-1", new LiveAgentReport([], Handover: true));
            Assert(relay.Status().Agent is { Live: true, Handover: true }, "Handover said");
            Assert(relay.LiveStartDownload(me, new string('c', 40), null, null, null).Error!.Contains("plus en cours"), "Not a download under way");
            Assert(relay.LiveStartDownload(me, "nope", null, null, null).Error == "Demande inconnue.", "Not a hash");
            var (id, _) = relay.LiveStartDownload(me, hash, null, null, null);
            Assert(id is { Length: 32 } && relay.LiveStartDownload(me, hash, null, null, null).Id == id, "Asked, twice = the same");
            var (pack, _) = relay.LiveStartDownload(me, other, 1, 5, null);
            var taken = relay.LiveExchange("pc-1", new LiveAgentReport([], Handover: true)).Starts;
            Assert(taken.Count == 2 && taken[0] is { Download: var d, Releases: [{ Magnet: var m }] } && d == hash && m.Contains("&tr=") && m.Contains(hash), "Its magnet with trackers: " + taken[0]);
            Assert(taken[1] is { Season: 1, Episode: 5, Releases: [{ Magnet: var bare, Name: "Frieren S01 1080p" }] } && bare.StartsWith($"magnet:?xt=urn:btih:{other}&dn=", StringComparison.Ordinal) && taken[1].Id == pack, "The hash alone: " + taken[1]);
            return Task.CompletedTask;
        });

        await Test("Lire un téléchargement en cours : TorLink attend, qBittorrent le prend en ordre, TorLink efface une fois lu ou reprend sinon", async () =>
        {
            var now = DateTimeOffset.Parse("2026-12-19T19:00:00Z");
            var qb = new FakeQBittorrent();
            using var client = new QBittorrentClient(18411, "secret", qb);
            const long piece = 4 * Mb;
            var torlink = new List<string>();
            var full = new string('a', 40);
            Func<string, CancellationToken, Task<LiveHandover?>> handover = (hash, _) => { torlink.Add("pause " + hash[..1]); return Task.FromResult<LiveHandover?>(new(true, $"magnet:?xt=urn:btih:{hash}&dn=J&tr=udp%3A%2F%2Ft.example%3A1")); };
            Func<string, bool, CancellationToken, Task> back = (hash, keep, _) => { torlink.Add((keep ? "delete " : "resume ") + hash[..1]); return Task.CompletedTask; };
            LiveAgent Agent(Queue<LiveAgentWork> work, string id) => new(_ => Task.FromResult<QBittorrentClient?>(client),
                (report, _) => { Assert(report.Handover, "Says it can"); return Task.FromResult<LiveAgentWork?>(work.Count > 0 ? work.Dequeue() : new([], [], [id], 1)); },
                () => "/data/downloads", () => now, _ => 100_000 * Mb, handover: handover, handedBack: back);
            LiveWork Asked(string id, string hash) => new(id, [new($"magnet:?xt=urn:btih:{hash}&dn=J", "Jujutsu.Kaisen.0.2021.1080p.Remux", 64 * Mb, 0, "")], null, null, null, null, Download: hash);

            // Played: TorLink's copy goes, qBittorrent's goes on to the library.
            const string id = "0123456789abcdef0123456789abcdef";
            var agent = Agent(new([new([Asked(id, full)], [], [id], 1)]), id);
            await agent.StepAsync(CancellationToken.None);
            Assert(torlink.SequenceEqual(["pause a"]) && qb.Added.SequenceEqual([full]) && qb.Torrents[full].Sequential && agent.Handing, "TorLink paused, qBittorrent in order: " + string.Join(", ", torlink));
            qb.Torrents[full].Files = [("Jujutsu.Kaisen.0.2021.1080p.Remux.mkv", 64 * Mb)];
            qb.Torrents[full].PieceSize = piece; qb.Torrents[full].Speed = 40 * Mb;
            await agent.StepAsync(CancellationToken.None);
            Assert(torlink.Count == 1, "Not played yet: TorLink keeps its copy");
            qb.Arrive(full, 0, 6); qb.Arrive(full, 14, 2);
            now += TimeSpan.FromSeconds(1);
            await agent.StepAsync(CancellationToken.None);
            Assert(agent.Reports.Single().State.Phase == LivePhase.Ready && torlink.SequenceEqual(["pause a", "delete a"]) && !agent.Handing, "Played: TorLink's copy deleted: " + string.Join(", ", torlink));
            await agent.StepAsync(CancellationToken.None);
            Assert(torlink.Count == 2, "Once");

            // Cancelled before it played: qBittorrent's copy deleted, TorLink takes it up again.
            torlink.Clear();
            var second = new string('b', 40);
            const string id2 = "00000000000000000000000000000002";
            var stopped = Agent(new([new([Asked(id2, second)], [], [id2], 1), new([], [new(id2, "stop")], [id2], 1)]), id2);
            await stopped.StepAsync(CancellationToken.None);
            await stopped.StepAsync(CancellationToken.None);
            Assert(qb.Deleted.Contains(second) && torlink.SequenceEqual(["pause b", "resume b"]) && !stopped.Handing, "Cancelled: " + string.Join(", ", torlink));

            // Nobody answers in qBittorrent: TorLink takes it up again.
            torlink.Clear();
            var silent = new string('c', 40);
            const string id3 = "00000000000000000000000000000003";
            var nobody = Agent(new([new([Asked(id3, silent)], [], [id3], 1)]), id3);
            await nobody.StepAsync(CancellationToken.None);
            now += WatchNow.Connect;
            await nobody.StepAsync(CancellationToken.None);
            Assert(qb.Deleted.Contains(silent) && torlink.SequenceEqual(["pause c", "resume c"]), "Nobody: " + string.Join(", ", torlink));

            // Let go (« Just download it ») before it played: back to TorLink too, never two copies.
            torlink.Clear();
            var kept = new string('d', 40);
            const string id4 = "00000000000000000000000000000004";
            var letGo = Agent(new([new([Asked(id4, kept)], [], [id4], 1), new([], [new(id4, "keep")], [id4], 1)]), id4);
            await letGo.StepAsync(CancellationToken.None);
            await letGo.StepAsync(CancellationToken.None);
            Assert(qb.Deleted.Contains(kept) && torlink.SequenceEqual(["pause d", "resume d"]) && !letGo.Busy, "Let go before playing: " + string.Join(", ", torlink));

            // TorLink unreachable when it's time to say: asked again at the next step.
            torlink.Clear();
            var flaky = new string('e', 40);
            const string id5 = "00000000000000000000000000000005";
            var fails = 2;
            var queue = new Queue<LiveAgentWork>([new([Asked(id5, flaky)], [], [id5], 1), new([], [new(id5, "stop")], [id5], 1)]);
            var retried = new LiveAgent(_ => Task.FromResult<QBittorrentClient?>(client), (_, _) => Task.FromResult<LiveAgentWork?>(queue.Count > 0 ? queue.Dequeue() : new([], [], [], 1)),
                () => "/data/downloads", () => now, _ => 100_000 * Mb, handover: handover,
                handedBack: (hash, keep, ct) => fails-- > 0 ? throw new IOException("TorLink isn’t running.") : back(hash, keep, ct));
            await retried.StepAsync(CancellationToken.None);
            await retried.StepAsync(CancellationToken.None);
            Assert(torlink.SequenceEqual(["pause e"]) && retried.Handing, "Not said yet");
            await retried.StepAsync(CancellationToken.None);
            Assert(torlink.SequenceEqual(["pause e", "resume e"]) && !retried.Handing, "Said at the next step: " + string.Join(", ", torlink));

            // The magnet TorLink had, with its trackers, when the relay's had none.
            Assert(qb.Magnets[full].Contains("&tr="), "Fuller magnet: " + qb.Magnets[full]);
        });

        await Test("Lire un téléchargement en cours : qBittorrent pas encore listé juste après l'ajout = attendu, ni annulé ni repris par TorLink", async () =>
        {
            var now = DateTimeOffset.Parse("2026-12-21T13:20:00Z");
            var qb = new FakeQBittorrent();
            using var client = new QBittorrentClient(18411, "secret", qb);
            var torlink = new List<string>();
            Func<string, CancellationToken, Task<LiveHandover?>> handover = (hash, _) => { torlink.Add("pause " + hash[..1]); return Task.FromResult<LiveHandover?>(new(true, null)); };
            Func<string, bool, CancellationToken, Task> back = (hash, keep, _) => { torlink.Add((keep ? "delete " : "resume ") + hash[..1]); return Task.CompletedTask; };
            LiveWork Asked(string id, string hash) => new(id, [new($"magnet:?xt=urn:btih:{hash}&dn=S", "Sintel.2010.1080p.WEB-DL", 64 * Mb, 0, "")], null, null, null, null, Download: hash);
            // The add answered, the list still without it for a moment.
            qb.Late = true;
            var late = new string('a', 40);
            const string id = "0123456789abcdef0123456789abcdef";
            LiveAgent Agent(string id, string hash)
            {
                var asked = false;
                return new(_ => Task.FromResult<QBittorrentClient?>(client), (_, _) =>
                {
                    LiveWork[] starts = asked ? [] : [Asked(id, hash)];
                    asked = true;
                    return Task.FromResult<LiveAgentWork?>(new([.. starts], [], [id], 1));
                }, () => "/data/downloads", () => now, _ => 100_000 * Mb, handover: handover, handedBack: back);
            }
            var agent = Agent(id, late);
            await agent.StepAsync(CancellationToken.None);
            now += TimeSpan.FromSeconds(3);
            await agent.StepAsync(CancellationToken.None);
            Assert(agent.Reports.Single().State.Phase == LivePhase.Connecting && torlink.SequenceEqual(["pause a"]) && agent.Handing && qb.Deleted.Count == 0,
                "Not listed yet: still waiting, TorLink still paused: " + agent.Reports.Single().State + " / " + string.Join(", ", torlink));
            qb.Torrents[late].Hidden = false;
            qb.Torrents[late].Files = [("Sintel.2010.1080p.WEB-DL.mkv", 64 * Mb)];
            qb.Torrents[late].PieceSize = 4 * Mb; qb.Torrents[late].Speed = 40 * Mb;
            await agent.StepAsync(CancellationToken.None);
            qb.Arrive(late, 0, 6); qb.Arrive(late, 14, 2);
            now += TimeSpan.FromSeconds(1);
            await agent.StepAsync(CancellationToken.None);
            Assert(agent.Reports.Single().State.Phase == LivePhase.Ready && torlink.SequenceEqual(["pause a", "delete a"]), "Listed then played: " + string.Join(", ", torlink));

            // Never listed: the next release (none here), TorLink takes it up again and qBittorrent keeps nothing.
            torlink.Clear();
            var never = new string('b', 40);
            var hidden = Agent("00000000000000000000000000000002", never);
            await hidden.StepAsync(CancellationToken.None);
            now += TimeSpan.FromSeconds(10);
            await hidden.StepAsync(CancellationToken.None);
            Assert(torlink.SequenceEqual(["pause b"]) && hidden.Busy, "Ten seconds: still waiting");
            now += WatchNow.Connect;
            await hidden.StepAsync(CancellationToken.None);
            Assert(hidden.Reports.Single().State is { Phase: LivePhase.Failed, Failure: LiveFailure.Nobody } && torlink.SequenceEqual(["pause b", "resume b"]) && qb.Deleted.Contains(never),
                "Never listed: TorLink again, qBittorrent's copy removed: " + hidden.Reports.Single().State + " / " + string.Join(", ", torlink));

            // Listed, then removed by hand: said, not closed in silence.
            var removed = new string('c', 40);
            const string id3 = "00000000000000000000000000000003";
            qb.Late = false;
            var gone = Agent(id3, removed);
            await gone.StepAsync(CancellationToken.None);
            qb.Torrents.Remove(removed);
            await gone.StepAsync(CancellationToken.None);
            Assert(gone.Reports.Single().State is { Phase: LivePhase.Failed, Failure: LiveFailure.Refused, Error: { Length: > 0 } }, "Removed: said: " + gone.Reports.Single().State);
        });

        await Test("Lire un téléchargement en cours : un téléchargement qBittorrent en pause est relancé, remis en pause si on renonce avant de le lire", async () =>
        {
            var now = DateTimeOffset.Parse("2026-12-21T13:10:00Z");
            var qb = new FakeQBittorrent();
            using var client = new QBittorrentClient(18411, "secret", qb);
            var paused = new string('a', 40);
            qb.Torrents[paused] = new FakeTorrent { Files = [("Tears.of.Steel.2012.1080p.mkv", 64 * Mb)], PieceSize = 4 * Mb, Speed = 40 * Mb, State = "stoppedDL" };
            const string id = "0123456789abcdef0123456789abcdef";
            LiveWork Asked() => new(id, [new($"magnet:?xt=urn:btih:{paused}&dn=T", "Tears.of.Steel.2012.1080p", 64 * Mb, 0, "")], null, null, null, null, Download: paused);
            var work = new Queue<LiveAgentWork>([new([Asked()], [], [id], 1)]);
            var agent = new LiveAgent(_ => Task.FromResult<QBittorrentClient?>(client), (_, _) => Task.FromResult<LiveAgentWork?>(work.Count > 0 ? work.Dequeue() : new([], [], [id], 1)),
                () => "/data/downloads", () => now, _ => 100_000 * Mb, handover: (_, _) => Task.FromResult<LiveHandover?>(new(false, null)), handedBack: (_, _, _) => Task.CompletedTask);
            await agent.StepAsync(CancellationToken.None);
            Assert(qb.Torrents[paused] is { State: "downloading", Sequential: true } && qb.Added.Count == 0, "Started and in order: " + qb.Torrents[paused].State);
            work.Enqueue(new([], [new(id, "stop")], [id], 1));
            await agent.StepAsync(CancellationToken.None);
            Assert(qb.Torrents[paused] is { State: "stoppedDL", Sequential: false } && qb.Deleted.Count == 0, "Cancelled before playing: paused again, never deleted: " + qb.Torrents[paused].State);

            // Played: it downloads on, even closed.
            const string id2 = "00000000000000000000000000000002";
            LiveWork Again() => new(id2, [new($"magnet:?xt=urn:btih:{paused}&dn=T", "Tears.of.Steel.2012.1080p", 64 * Mb, 0, "")], null, null, null, null, Download: paused);
            var queue = new Queue<LiveAgentWork>([new([Again()], [], [id2], 1)]);
            var watched = new LiveAgent(_ => Task.FromResult<QBittorrentClient?>(client), (_, _) => Task.FromResult<LiveAgentWork?>(queue.Count > 0 ? queue.Dequeue() : new([], [], [id2], 1)),
                () => "/data/downloads", () => now, _ => 100_000 * Mb);
            await watched.StepAsync(CancellationToken.None);
            qb.Arrive(paused, 0, 6); qb.Arrive(paused, 14, 2);
            now += TimeSpan.FromSeconds(1);
            await watched.StepAsync(CancellationToken.None);
            Assert(watched.Reports.Single().State.Phase == LivePhase.Ready, "Played: " + watched.Reports.Single().State);
            queue.Enqueue(new([], [new(id2, "stop")], [id2], 1));
            await watched.StepAsync(CancellationToken.None);
            Assert(qb.Torrents[paused].State == "downloading", "Played then closed: downloads on");
        });

        await PacksAsync(run);

        if (Environment.GetEnvironmentVariable("MIRA_QBITTORRENT") is { Length: > 0 } program)
            await Test("Regarder maintenant : de bout en bout, deux vrais qBittorrent (l'un partage, bridé), l'agent, le relais, les octets servis", () => RealAsync(program));
        if (Environment.GetEnvironmentVariable("MIRA_QBITTORRENT") is { Length: > 0 } real)
            await Test("Lire un téléchargement en cours : de bout en bout, deux vrais qBittorrent, l'épisode choisi d'une saison d'abord, puis toute la saison, rangée en entier", () => RealPackAsync(real));

        await Test("Regarder maintenant : sur le PC de Jellyfin, ses propres résultats, seulement pour un administrateur", () =>
        {
            var relay = new TorLinkRelay(() => DateTimeOffset.Parse("2026-12-04T21:00:00Z"));
            const string me = "0123456789abcdef0123456789abcdef";
            LiveRelease Release(char c) => new($"magnet:?xt=urn:btih:{new string(c, 40)}&dn=Film", "Film.2001.1080p-X", 1600 * Mb, 40, "knaben");
            Assert(relay.LiveStartReleases(me, true, [Release('a')], null, null, null, null).Error!.Contains("Mira ouvert"), "No agent");
            relay.LiveExchange("pc-1", new LiveAgentReport([]));
            Assert(relay.LiveStartReleases(me, false, [Release('a')], null, null, null, null).Error == "Demande inconnue.", "Not an administrator");
            Assert(relay.LiveStartReleases(me, true, [Release('a') with { Magnet = "https://example.com" }], null, null, null, null).Error == "Demande inconnue.", "Not a magnet");
            Assert(relay.LiveStartReleases(me, true, [Release('a'), Release('a')], null, null, null, null).Error == "Demande inconnue.", "Twice the same");
            Assert(relay.LiveStartReleases(me, true, [Release('a'), Release('b'), Release('c'), Release('d')], null, null, null, null).Error == "Demande inconnue.", "Over three");
            var (id, _) = relay.LiveStartReleases(me, true, [Release('a'), Release('b')], null, null, null, null);
            Assert(id is { Length: 32 } && relay.LiveExchange("pc-1", new LiveAgentReport([])).Starts is [{ Releases.Count: 2 }], "Handed to the agent");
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

        await Test("Regarder maintenant : ce qui n’était pas encore arrivé est relu une fois là, jamais les zéros lus d’avance", async () =>
        {
            var path = Path.Combine(Directory.CreateTempSubdirectory("mira-arriving-").FullName, "film.mkv");
            var film = new byte[300_000];
            Random.Shared.NextBytes(film);
            using var writing = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete, 1);
            writing.SetLength(film.Length);
            writing.Write(film, 0, 100_000);
            writing.Flush(true);
            var got = new byte[film.Length];
            await using (var reading = LiveRange.Open(path))
            {
                // The start has arrived, and it alone is read; the rest comes, then is read from where the first read ended.
                await reading.ReadExactlyAsync(got.AsMemory(0, 100_000));
                writing.Write(film, 100_000, 200_000);
                writing.Flush(true);
                reading.Position = 100_000;
                await reading.ReadExactlyAsync(got.AsMemory(100_000, 200_000));
            }

            var wrong = Enumerable.Range(0, film.Length).FirstOrDefault(i => film[i] != got[i], -1);
            writing.Dispose();
            Directory.Delete(Path.GetDirectoryName(path)!, true);
            Assert(wrong < 0, $"The film read differs from byte {wrong} on");
        });
    }

    /// <summary>
    /// A qbittorrent-nox under its own profile and ports, signed in: one shares the film (its upload held at 6 MB/s), the
    /// other is the PC of Jellyfin's, driven by <see cref="LiveAgent"/> through the extension's relay, in the same process.
    /// </summary>
    private static async Task RealAsync(string program)
    {
        var root = Directory.CreateTempSubdirectory("mira-watchnow-").FullName;
        using var clients = new RealClients(program, root);
        var output = clients.Output;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(150));
            var ct = timeout.Token;
            var seeder = await clients.StartAsync("seeder", ct);
            var pc = await clients.StartAsync("pc", ct);
            await seeder.Client.SetPreferencesAsync(new Dictionary<string, object> { ["up_limit"] = 6 << 20 }, ct);

            // A « film » of 48 MB and a bit in pieces of 256 KB, shared from a folder (a public .torrent: its metadata goes to the
            // other): its last piece isn't full, like any film's, and that is all qBittorrent takes of its end before the rest.
            const int piece = 256 << 10;
            var content = System.Security.Cryptography.RandomNumberGenerator.GetBytes((48 << 20) + 12_345);
            var shared = Directory.CreateDirectory(Path.Combine(root, "seeder", "shared")).FullName;
            File.WriteAllBytes(Path.Combine(shared, "Night.Train.2021.1080p.WEB-DL-X.mkv"), content);
            var info = new Dictionary<string, object>
            {
                ["name"] = "Night.Train.2021.1080p.WEB-DL-X.mkv", ["length"] = (long)content.Length, ["piece length"] = (long)piece,
                ["pieces"] = content.Chunk(piece).SelectMany(System.Security.Cryptography.SHA1.HashData).ToArray()
            };
            var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA1.HashData(Ben(info)));
            Assert(await seeder.Client.AddAsync(null, Ben(new Dictionary<string, object> { ["announce"] = "http://127.0.0.1:9/announce", ["info"] = info }), shared, ct), "Shared");
            while ((await seeder.Client.TorrentAsync(hash, ct)) is not { } s || !QBittorrentDownloads.Finished(s)) await Task.Delay(200, ct);

            // The relay of the extension, its search done by the agent's side, then « Watch now » asked by an app.
            var relay = new TorLinkRelay(() => DateTimeOffset.UtcNow);
            relay.Exchange("pc-1", new AgentReport("SALON-PC", true, null, [], [], null, null, null, QBittorrent: true));
            var (searchId, _) = relay.Search("Night Train", "movies");
            var work = relay.Exchange("pc-1", new AgentReport("SALON-PC", true, null, [], [], null, null, null, QBittorrent: true));
            relay.Exchange("pc-1", new AgentReport("SALON-PC", true, null, [], [], [new(work.Searches[0].Id, "done",
                [new AgentHit(hash, "Night.Train.2021.1080p.WEB-DL-X", content.Length, 12, 0, "knaben", $"magnet:?xt=urn:btih:{hash}&dn=Night.Train", null)], null)], null, null, QBittorrent: true));
            relay.LiveExchange("pc-1", new LiveAgentReport([]));
            const string me = "0123456789abcdef0123456789abcdef";
            var (id, error) = relay.LiveStart(me, searchId, [hash], null, null, TimeSpan.FromMinutes(2).Ticks, null);
            Assert(id is not null, "Asked: " + error);

            var agent = new LiveAgent(_ => Task.FromResult<QBittorrentClient?>(pc.Client), (report, _) => Task.FromResult<LiveAgentWork?>(relay.LiveExchange("pc-1", report)), () => pc.Downloads);
            var phases = new List<LivePhase>();
            var peered = false; long served = 0, readyWith = 0;
            while (true)
            {
                await agent.StepAsync(ct);
                if (!peered && await pc.Client.TorrentAsync(hash, ct) is not null) { await pc.Client.AddPeersAsync(hash, [$"127.0.0.1:{seeder.Peers}"], ct); peered = true; }
                var state = relay.LiveStateOf(id!, me, administrator: false)!;
                if (phases.Count == 0 || phases[^1] != state.Phase) phases.Add(state.Phase);
                if (state.Phase == LivePhase.Ready && readyWith == 0) readyWith = relay.LiveFile(id!, me, false)!.Value.Pieces.Bytes;
                Assert(state.Phase is not (LivePhase.Failed or LivePhase.Stalled), $"{state} — {output}");
                // What the extension serves: only bytes that arrived, and they are the film's.
                if (relay.LiveFile(id!, me, false) is { } file)
                {
                    var available = file.Pieces.Available(0);
                    if (available > 0)
                    {
                        var buffer = new byte[available];
                        using (var stream = new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) stream.ReadExactly(buffer);
                        Assert(buffer.AsSpan().SequenceEqual(content.AsSpan(0, (int)available)), $"Bytes 0–{available} are the film's");
                        served = Math.Max(served, available);
                    }
                }
                if (state.Phase == LivePhase.Done) break;
                await Task.Delay(500, ct);
            }
            Assert(phases.Contains(LivePhase.Ready) && phases.IndexOf(LivePhase.Ready) < phases.IndexOf(LivePhase.Done), "Ready before done: " + string.Join(" → ", phases));
            Assert(readyWith < 36L << 20, $"Ready with its first 16 MB and its end: {readyWith >> 20} MB had come");
            Assert(served == content.Length, $"All served: {served}");
            var torrent = (await pc.Client.TorrentAsync(hash, ct))!;
            Assert(torrent.Category == QBittorrentSettings.Category && torrent.Sequential == true, $"In Mira's category, sorted like any download: {torrent}");
            Assert(!agent.Busy, "Nothing left to watch");
        }
        finally
        {
            clients.Dispose();
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    /// <summary>Real qbittorrent-nox, each under its own profile and ports in <paramref name="root"/>, signed in; ended with the test.</summary>
    private sealed class RealClients(string program, string root) : IDisposable
    {
        private readonly List<System.Diagnostics.Process> _processes = [];
        public System.Text.StringBuilder Output { get; } = new();

        public async Task<(QBittorrentClient Client, string Downloads, int Peers)> StartAsync(string name, CancellationToken ct)
        {
            var downloads = Directory.CreateDirectory(Path.Combine(root, name, "downloads")).FullName;
            var config = Directory.CreateDirectory(Path.Combine(root, name, "profile", "qBittorrent", "config")).FullName;
            int port = FreePort(), peers = FreePort();
            var password = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
            File.WriteAllText(Path.Combine(config, QBittorrentSettings.FileName), QBittorrentSettings.Ini(null, port, QBittorrentSettings.PasswordHash(password)));
            var start = new System.Diagnostics.ProcessStartInfo(program) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true };
            start.ArgumentList.Add("--profile=" + Path.Combine(root, name, "profile"));
            var process = System.Diagnostics.Process.Start(start) ?? throw new Exception("qBittorrent did not start");
            process.OutputDataReceived += (_, e) => { lock (Output) Output.AppendLine(e.Data); };
            process.ErrorDataReceived += (_, e) => { lock (Output) Output.AppendLine(e.Data); };
            process.BeginOutputReadLine(); process.BeginErrorReadLine();
            _processes.Add(process);
            var client = new QBittorrentClient(port, password);
            while (await client.VersionAsync(ct) is null)
            {
                if (process.HasExited) throw new Exception("qBittorrent quit: " + Output);
                await Task.Delay(200, ct);
            }
            var preferences = new Dictionary<string, object>(QBittorrentSettings.Preferences(downloads, peers))
            {
                // Two qBittorrent on one PC: no search for peers elsewhere, limits applied between them.
                ["dht"] = false, ["pex"] = false, ["lsd"] = false, ["limit_lan_peers"] = true, ["limit_utp_rate"] = true,
            };
            await client.SetPreferencesAsync(preferences, ct);
            // A port something else took meanwhile: qBittorrent says nothing, and nobody ever finds it. Another one.
            while (!await ListensAsync(peers, ct)) { peers = FreePort(); await client.SetPreferencesAsync(new Dictionary<string, object> { ["listen_port"] = peers }, ct); }
            return (client, downloads, peers);
        }

        private static async Task<bool> ListensAsync(int port, CancellationToken ct)
        {
            for (var i = 0; i < 25; i++)
            {
                using var probe = new System.Net.Sockets.TcpClient();
                try { await probe.ConnectAsync(System.Net.IPAddress.Loopback, port, ct); return true; }
                catch (System.Net.Sockets.SocketException) { await Task.Delay(200, ct); }
            }
            return false;
        }

        public void Dispose()
        {
            foreach (var process in _processes) { try { process.Kill(entireProcessTree: true); process.WaitForExit(5000); } catch (InvalidOperationException) { } }
            _processes.Clear();
        }
    }

    private static readonly HashSet<int> Ports = [];

    /// <summary>A port free now, never given twice: several qBittorrent start at once.</summary>
    private static int FreePort()
    {
        while (true)
        {
            using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            listener.Start();
            var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
            lock (Ports) if (Ports.Add(port)) return port;
        }
    }

    private sealed class FakeTorrent
    {
        public (string Path, long Size)[] Files { get; set; } = [];
        public long PieceSize { get; set; }
        public HashSet<int> Done { get; } = [];
        public List<int> Skipped { get; } = [];
        /// <summary>The priorities set that aren't 0 (<see cref="Skipped"/>) nor 1, by file.</summary>
        public Dictionary<int, int> Priorities { get; } = [];
        /// <summary>Its progress and its state follow what arrived of the files wanted, as qBittorrent counts them; otherwise half way, always.</summary>
        public bool Counted { get; set; }
        /// <summary>What it still says of its progress for a moment after its files changed (qBittorrent counts again a second later).</summary>
        public double? Stale { get; set; }
        public bool Sequential { get; set; }
        public bool FirstLast { get; set; }
        /// <summary>Its first and last pieces really come first: lost each time a file's priority changes, whatever <see cref="FirstLast"/> says.</summary>
        public bool Ends { get; set; }
        /// <summary>Its pieces really come in order: lost when a file left out is wanted again (libtorrent 2.1), whatever <see cref="Sequential"/> says.</summary>
        public bool InOrder { get; set; } = true;
        public long Speed { get; set; }
        public string Category { get; set; } = "";
        public string State { get; set; } = "downloading";
        /// <summary>Taken but not listed yet (qBittorrent lists a link a moment after its adding).</summary>
        public bool Hidden { get; set; }
        public int Count => PieceSize <= 0 ? 0 : (int)((Files.Sum(x => x.Size) + PieceSize - 1) / PieceSize);

        /// <summary>The part of a file that arrived (its pieces, the ones shared with its neighbours too).</summary>
        public double Arrived(int file)
        {
            var start = Files.Take(file).Sum(x => x.Size);
            int first = (int)(start / PieceSize), last = (int)((start + Files[file].Size - 1) / PieceSize);
            return Enumerable.Range(first, last - first + 1).Count(Done.Contains) / (double)(last - first + 1);
        }
        private IEnumerable<int> Wanted => Enumerable.Range(0, Files.Length).Where(x => !Skipped.Contains(x));
        public double Progress => !Counted ? 0.5 : Stale ?? (Files.Length == 0 || !Wanted.Any() ? 0 : Wanted.Sum(x => Arrived(x) * Files[x].Size) / Wanted.Sum(x => Files[x].Size));
        public string Says => !Counted || Progress < 1 ? State : State is "stoppedDL" or "pausedDL" ? "stoppedUP" : "stalledUP";
    }

    /// <summary>qBittorrent's Web API as « Watch now » uses it, with torrents whose metadata and pieces the test gives.</summary>
    private sealed class FakeQBittorrent : HttpMessageHandler
    {
        public Dictionary<string, FakeTorrent> Torrents { get; } = [];
        public List<string> Added { get; } = [];
        public List<string> Deleted { get; } = [];
        public Dictionary<string, string> Magnets { get; } = [];
        /// <summary>Each new one taken but not listed until the test shows it (<see cref="FakeTorrent.Hidden"/>).</summary>
        public bool Late { get; set; }
        /// <summary>How long it takes to answer.</summary>
        public TimeSpan Delay { get; set; }
        /// <summary>Where it downloads, with the « .parts » file of the ones put aside.</summary>
        public string Folder { get; set; } = "/data/downloads";
        /// <summary>Its drive is busy: the files' priorities are written late, over what was asked since.</summary>
        public bool Slow { get; set; }

        public void Arrive(string hash, int from, int count) { for (var i = from; i < from + count; i++) Torrents[hash].Done.Add(i); }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Delay > TimeSpan.Zero) await Task.Delay(Delay, cancellationToken);
            var path = request.RequestUri!.AbsolutePath.Replace("/api/v2/", "");
            var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
            var form = new Dictionary<string, string>();
            if (request.Content is MultipartFormDataContent multipart)
                foreach (var part in multipart) form[part.Headers.ContentDisposition!.Name!.Trim('"')] = await part.ReadAsStringAsync(cancellationToken);
            else if (request.Content is not null)
            {
                var fields = System.Web.HttpUtility.ParseQueryString(await request.Content.ReadAsStringAsync(cancellationToken));
                foreach (var key in fields.AllKeys) if (key is not null) form[key] = fields[key]!;
            }
            string Json(object value) => System.Text.Json.JsonSerializer.Serialize(value);
            FakeTorrent? Of(string? hash) => hash is not null && Torrents.TryGetValue(hash, out var t) ? t : null;
            var body = path switch
            {
                "auth/login" or "torrents/createCategory" => "Ok.",
                "torrents/add" => Add(form),
                "torrents/info" => Json(Torrents.Where(x => !x.Value.Hidden && (query["hashes"] is null || x.Key == query["hashes"])).Select(x => new Dictionary<string, object?>
                {
                    ["hash"] = x.Key, ["name"] = x.Key, ["state"] = x.Value.Says, ["progress"] = x.Value.Progress, ["completed"] = (long)(x.Value.Done.Count * x.Value.PieceSize), ["dlspeed"] = x.Value.Speed, ["num_seeds"] = 3, ["num_leechs"] = 1,
                    ["size"] = x.Value.Files.Sum(f => f.Size), ["save_path"] = Folder, ["category"] = x.Value.Category, ["seq_dl"] = x.Value.Sequential, ["f_l_piece_prio"] = x.Value.FirstLast,
                })),
                "torrents/files" => Of(query["hash"]) is { } t ? Json(t.Files.Select((f, i) =>
                {
                    var start = t.Files.Take(i).Sum(x => x.Size);
                    return new Dictionary<string, object>
                    {
                        ["index"] = i, ["name"] = f.Path, ["size"] = f.Size, ["priority"] = t.Skipped.Contains(i) ? 0 : t.Priorities.GetValueOrDefault(i, 1), ["progress"] = t.PieceSize > 0 ? t.Arrived(i) : 0,
                        ["piece_range"] = new[] { (int)(start / t.PieceSize), (int)((start + f.Size - 1) / t.PieceSize) }
                    };
                })) : null,
                "torrents/properties" => Of(query["hash"]) is { } p ? Json(new { piece_size = p.PieceSize }) : null,
                "torrents/pieceStates" => Of(query["hash"]) is { } s ? Json(s.Done.Count == 0 ? [] : Enumerable.Range(0, s.Count).Select(i => s.Done.Contains(i) ? 2 : 0)) : null,
                "torrents/filePrio" => Do(form["hash"], t => Prioritize(form["hash"], t, form["id"].Split('|').Select(int.Parse).ToList(), int.Parse(form["priority"]))),
                "torrents/toggleSequentialDownload" => Do(form["hashes"], t => t.InOrder = t.Sequential = !t.Sequential),
                "torrents/toggleFirstLastPiecePrio" => Do(form["hashes"], t => { t.FirstLast = !t.FirstLast; t.Ends = t.FirstLast && !Slow; }),
                "torrents/delete" => Delete(form["hashes"], form["deleteFiles"]),
                "torrents/start" => Do(form["hashes"], t => t.State = "downloading"),
                "torrents/stop" => Do(form["hashes"], t => t.State = "stoppedDL"),
                _ => throw new Exception("Not expected: " + path),
            };
            return body is null ? new HttpResponseMessage(System.Net.HttpStatusCode.NotFound) : new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(body) };
        }

        private string Add(Dictionary<string, string> form)
        {
            var hash = RemoteDownloads.InfoHash(form["urls"])!;
            if (Torrents.ContainsKey(hash)) return "Fails.";
            Added.Add(hash);
            Magnets[hash] = form["urls"];
            Torrents[hash] = new FakeTorrent { Sequential = form.GetValueOrDefault("sequentialDownload") == "true", FirstLast = form.GetValueOrDefault("firstLastPiecePrio") == "true", Category = form["category"], Hidden = Late };
            return "Ok.";
        }

        private void Prioritize(string hash, FakeTorrent torrent, List<int> files, int priority)
        {
            // As the real one: a half come piece at the end of its « .parts » file, and it stops on an error for good.
            var parts = new FileInfo(Path.Combine(Folder, $".{hash}.parts"));
            if (priority > 0 && torrent.Skipped.Any(files.Contains) && parts.Exists && (parts.Length - 1024) % torrent.PieceSize != 0) torrent.State = "error";
            if (torrent.Skipped.RemoveAll(files.Contains) > 0 && priority > 0) torrent.InOrder = false;
            torrent.Ends = false;
            foreach (var file in files)
                if (priority == 0) torrent.Skipped.Add(file); else torrent.Priorities[file] = priority;
        }

        private string? Do(string hash, Action<FakeTorrent> action) { if (!Torrents.TryGetValue(hash, out var t)) return null; action(t); return ""; }

        private string Delete(string hash, string files)
        {
            if (files != "true") throw new Exception("Deleted without its files");
            Torrents.Remove(hash); Deleted.Add(hash); return "";
        }
    }
}
