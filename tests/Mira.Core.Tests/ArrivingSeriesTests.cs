using System.IO;
using System.Net.Http;
using Mira.Core;
using Mira.Core.TorLink;
using static TestSupport;

/// <summary>
/// Seasons still downloading shown in their series (maquette A « Dans les pastilles », ogsas, 2026-12-24): which series a
/// download is of, its card in the grid, the pills, the season's line and the tiles of its page.
/// </summary>
internal static partial class ArrivingSeriesTests
{
    private const long Gb = 1L << 30;
    private static RelayDownload Pack(string id, string name, int progress, long size = 0, string status = "downloading", long? eta = null, params RelayEpisode[] episodes) =>
        new(id, name, status, progress, status == "downloading" ? 5_000_000 : 0, 3, size, size * progress / 100, eta, null, episodes.Length > 0 ? [.. episodes] : null);
    private static MediaItem Series(string id, string name, int? year = null, string? tmdb = null, string? original = null) =>
        new() { Id = id, Name = name, Type = "Series", ProductionYear = year, OriginalTitle = original, ProviderIds = tmdb is null ? null : new() { ["Tmdb"] = tmdb } };
    private static MediaItem Episode(int season, int number, string name = "", bool held = false, string? day = "2023-07-06") => new()
    {
        Id = $"{(held ? "h" : "v")}{season}-{number}", Name = name, Type = "Episode", SeriesId = "jjk", ParentIndexNumber = season, IndexNumber = number, LocationType = held ? "FileSystem" : "Virtual",
        PremiereDate = day is null ? null : DateTimeOffset.Parse(day + "T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture),
    };
    private static readonly DateOnly Today = new(2026, 12, 24);

    public static async Task RunAsync(TestRun run)
    {
        var Test = (Func<string, Func<Task>, Task>)run.Test;

        await Test("Saisons en route : la série d'un téléchargement, par sa demande, son nom ou TMDB, jamais au hasard", () =>
        {
            MediaItem jjk = Series("jjk", "Jujutsu Kaisen", 2020, "95479"), anime = Series("op", "One Piece", 1999, "37854"), live = Series("op2", "ONE PIECE (2023)", 2023, "111110");
            List<MediaItem> library = [jjk, anime, live, Series("frieren", "Frieren: Beyond Journey's End", 2023, "209867", "葬送のフリーレン")];
            string? Of(string name, int? tmdb = null, IReadOnlyList<MediaItem>? of = null, string? asked = null) => ArrivingShows.SeriesOf(Pack("a", name, 5), of ?? library, tmdb, asked)?.Id;
            Assert(Of("Jujutsu.Kaisen.S03.1080p.WEB.x264") == "jjk", "By its name");
            Assert(Of("Jujutsu.Kaisen.S03.1080p.WEB.x264", 95479) == "jjk", "Its name and TMDB's id");
            Assert(Of("Sousou.no.Frieren.S01.1080p.WEB.x264") is null, "Another name, TMDB silent");
            Assert(Of("Sousou.no.Frieren.S01.1080p.WEB.x264", 209867) == "frieren", "Another name, TMDB's id");
            Assert(Of("One.Piece.S01.1080p.WEB.x264") is null, "Two series of that name: not sure");
            Assert(Of("One.Piece.S01.1080p.WEB.x264", 111110) == "op2", "Two series of that name, TMDB says which");
            // The only one of that name, whatever TMDB found first: Mira files the download in its folder.
            Assert(Of("One.Piece.S01.1080p.WEB.x264", 37854, [live]) == "op2", "The only series of that name");
            Assert(Of("One.Piece.2023.S01.1080p.WEB.x264", null, [anime]) is null, "Another year");
            Assert(Of("Whatever.S01.1080p.WEB.x264", null, null, "jjk") == "jjk", "Asked from the series' page");
            Assert(Of("[SubsPlease] Jujutsu Kaisen III - 05 (1080p) [ABCD1234].mkv") == "jjk", "Its third season by its title's end");
            Assert(Of("Dune.2021.2160p.WEB-DL") is null, "A film");
            return Task.CompletedTask;
        });

        await Test("Saisons en route : les noms d'une grande bibliothèque nettoyés une fois par lecture, pas à chaque téléchargement toutes les 20 s (S-C2)", () =>
        {
            List<MediaItem> library = [.. Enumerable.Range(0, 1000).Select(i => Series("s" + i, $"The Long Name of Show {i} ({2000 + i % 25})", 2000 + i % 25, original: $"Another Name {i}"))];
            var downloads = Enumerable.Range(0, 20).Select(i => Pack("d" + i, $"The.Long.Name.of.Show.{i * 50}.S02.1080p.WEB.x264", 40)).ToList();
            List<string?> Pass() => [.. downloads.Select(x => ArrivingShows.SeriesOf(x, library, null, null)?.Id)];
            var first = Pass(); var before = GC.GetAllocatedBytesForCurrentThread();
            var again = Pass(); var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert(first.SequenceEqual(again) && again.SequenceEqual(Enumerable.Range(0, 20).Select(i => "s" + i * 50)), string.Join(',', again));
            Assert(allocated < 4_000_000, $"{allocated / 1024} KB for 20 downloads among 1,000 series read already");
            // A title renamed is another copy of it: its new name counts.
            library[0] = library[0] with { Name = "Renamed" };
            Assert(ArrivingShows.SeriesOf(Pack("r", "Renamed.S02.1080p.WEB.x264", 40), library, null, null)?.Id == "s0" && ArrivingShows.SeriesOf(downloads[0], library, null, null) is null, "Renamed on Jellyfin");
            return Task.CompletedTask;
        });

        await Test("Saisons en route : une carte par série, son pourcentage pesé par la taille et sa ligne", () =>
        {
            Lang.Use("en");
            try
            {
                var jjk = Series("jjk", "Jujutsu Kaisen", 2020, "95479");
                RelayDownload two = Pack("b", "Jujutsu.Kaisen.S02.1080p.BluRay.x265", 11, 83 * Gb, eta: 10_200), three = Pack("c", "Jujutsu.Kaisen.S03.1080p.BluRay.x265", 37, 53 * Gb, eta: 900);
                List<ArrivingShow> Shows(params RelayDownload[] all) => ArrivingShows.Group(all, x => ArrivingShows.SeriesOf(x, [jjk], null, null));
                var one = Shows(two, three);
                Assert(one is [{ Series.Id: "jjk", Name: "Jujutsu Kaisen", Parts.Count: 2 }], $"One card: {one.Count}");
                Assert(one[0].Percent == 21 && one[0].Pill == "21%", $"By size: {one[0].Percent}");
                Assert(one[0].Line == "2 seasons arriving", one[0].Line);
                Assert(Shows(three)[0].Line == "Season 3 · 15 min left", Shows(three)[0].Line);
                Assert(Shows(Pack("d", "Jujutsu.Kaisen.S02E09.1080p.WEB.x264", 64, Gb, eta: 180))[0].Line == "S2 E9 · 3 min left", Shows(Pack("d", "Jujutsu.Kaisen.S02E09.1080p.WEB.x264", 64, Gb, eta: 180))[0].Line);
                var paused = Shows(two with { Status = "paused" }, three with { Status = "stopped" })[0];
                Assert(paused.Line == "2 seasons · paused" && paused.Pill == "Paused", paused.Line + " / " + paused.Pill);
                Assert(Shows(two with { Status = "queued", Progress = 0 })[0].Line == "Season 2 · waiting", "Waiting");
                Assert(Shows(two with { Progress = 0, Size = 0 }, three with { Progress = 50, Size = 0 })[0].Percent == 25, "Sizes unknown: one share each");
                Assert(Shows(two with { Status = "failed" }).Count == 0 && Shows(Pack("f", "Dune.2021.2160p.WEB-DL", 5)).Count == 0, "Neither a failed one nor a film");
                // Not in the library: one card for its two seasons all the same.
                var unknown = ArrivingShows.Group([Pack("g", "Arcane.S01.1080p.WEB.x264", 10, Gb), Pack("h", "Arcane.S02.1080p.WEB.x264", 30, Gb)], _ => null);
                Assert(unknown is [{ Series: null, Name: "Arcane", Parts.Count: 2, Percent: 20 }], "Not in the library: one card");
                Assert(ArrivingShows.CountLine([.. one, .. unknown]) == " · 4 seasons arriving", ArrivingShows.CountLine([.. one, .. unknown]));
                Assert(ArrivingShows.CountLine(Shows(Pack("d", "Jujutsu.Kaisen.S02E09.1080p.WEB.x264", 64))) == " · 1 episode arriving", "One episode");
                Assert(ArrivingShows.CountLine([]) == "", "None");
                Lang.Use("fr");
                Assert(Shows(two, three)[0].Line == "2 saisons en route" && Shows(three)[0].Line == "Saison 3 · reste 15 min" && ArrivingShows.CountLine(one) == " · 2 saisons en route", Shows(three)[0].Line);
            }
            finally { Lang.Use("fr"); }
            return Task.CompletedTask;
        });

        await Test("Saisons en route : la grille, devant dans « Recently added », à sa place dans les autres tris", () =>
        {
            var jjk = Series("jjk", "Jujutsu Kaisen"); MediaItem a = Series("a", "Akira Show"), z = Series("z", "Zeta");
            var shows = ArrivingShows.Group([Pack("b", "Jujutsu.Kaisen.S02.1080p.x265", 11), Pack("g", "Arcane.S01.1080p.x264", 10)], x => ArrivingShows.SeriesOf(x, [jjk], null, null));
            string Ids(IEnumerable<MediaItem> items) => string.Join(' ', items.Select(x => x.Id + (x.Coming is null ? "" : "+")));
            var recent = ArrivingShows.Place([a, jjk, z], shows, recent: true);
            Assert(Ids(recent) == "jjk+ arriving-g+ a z", Ids(recent));
            var sorted = ArrivingShows.Place([a, jjk, z], shows, recent: false);
            Assert(Ids(sorted) == "arriving-g+ a jjk+ z", Ids(sorted));
            Assert(Ids(ArrivingShows.Place([a, z], shows, recent: true)) == "jjk+ arriving-g+ a z", "Its page not read yet: in front all the same");
            Assert(Ids(ArrivingShows.Place([a, z], shows, recent: false)) == "arriving-g+ a z", "Another order: when its page comes");
            Assert(ReferenceEquals(ArrivingShows.Place([a, z], [], recent: true)[0], a), "Nothing coming: the titles as they are");
            Assert(jjk.Coming is null, "Jellyfin's own title untouched");
            return Task.CompletedTask;
        });

        await Test("Saisons en route : les fichiers de qBittorrent, épisode par épisode, sans génériques ni bonus", () =>
        {
            static TorrentLayout File(int index, string path, double progress, int priority = 1) => new(index, path, Gb, -1, -1, priority, progress);
            List<TorrentLayout> files =
            [
                File(0, "Jujutsu.Kaisen.S03/Jujutsu.Kaisen.S03E01.1080p.mkv", 1), File(1, "Jujutsu.Kaisen.S03/Jujutsu.Kaisen.S03E02.1080p.mkv", .999),
                File(2, "Jujutsu.Kaisen.S03/Jujutsu.Kaisen.S03E03-E04.1080p.mkv", .27), File(3, "Jujutsu.Kaisen.S03/NCOP/Jujutsu.Kaisen.S03.NCOP1.mkv", 1), File(4, "Jujutsu.Kaisen.S03/Jujutsu.Kaisen.S03.NCED01.mkv", 1),
                File(5, "Jujutsu.Kaisen.S03/Jujutsu.Kaisen.S03E05.1080p.mkv", 0, priority: 0), File(6, "Jujutsu.Kaisen.S03/Jujutsu.Kaisen.S03E06.1080p.mkv", 0, priority: 0), File(7, "Jujutsu.Kaisen.S03/Jujutsu.Kaisen.S03E01.fr.srt", 1),
            ];
            string Text(List<RelayEpisode> episodes) => string.Join(' ', episodes.Select(x => $"{x.Season}x{x.Episode}={x.Progress}"));
            var read = ArrivingShows.Files(files, held: [6]);
            Assert(Text(read) == "3x1=100 3x2=99 3x3=27 3x4=27 3x6=0", Text(read));
            var absolute = ArrivingShows.Files([File(0, "[SubsPlease] Jujutsu Kaisen - 38 (1080p) [AAAA].mkv", .5)], held: []);
            Assert(Text(absolute) == "x38=50", Text(absolute));
            return Task.CompletedTask;
        });

        await Test("Saisons en route : des fichiers qui n'ont qu'un numéro, et une série dont le nom ne dit rien", async () =>
        {
            // The Dell, 2026-12-27: « pioneer-one », in Movies while it came, « Play » playing its biggest file; under its real name,
            // its page offered 24 episodes for the two it has.
            static TorrentLayout File(int index, string path, long size = Gb) => new(index, path, size, -1, -1, 1, .5);
            string Text(IEnumerable<RelayEpisode> episodes) => string.Join(' ', episodes.Select(x => $"{x.Season}x{x.Episode}={x.Progress}"));
            string[] pioneer = ["pioneer-one/data/season 1/01.mkv", "pioneer-one/data/season 1/01.mp4", "pioneer-one/data/season 1/02.mkv", "pioneer-one/data/season 1/02.mp4"];
            var read = ArrivingShows.Files([.. pioneer.Select((x, i) => File(i, x))], held: []);
            Assert(Text(read) == "1x1=50 1x2=50", "Numbers alone: " + Text(read));
            read = ArrivingShows.Files([.. new[] { 5, 9, 14 }.Select((e, i) => File(i, $"SherlockHolmes1954-55/S{e:00}.mp4"))], held: []);
            Assert(Text(read) == "1x5=50 1x9=50 1x14=50", "S05: " + Text(read));
            Assert(ArrivingShows.Files([File(0, "Alien/01 - Alien (1979).mkv"), File(1, "Alien/02 - Aliens (1986).mkv")], held: []).Count == 0, "Films: no episode");

            var layouts = new Dictionary<string, string[]>
            {
                [new('a', 40)] = pioneer, [new('b', 40)] = ["Dune.2021/Dune.2021.mkv", "Dune.2021/Featurette - 01.mkv"], [new('c', 40)] = ["Alien/01 - Alien (1979).mkv", "Alien/02 - Aliens (1986).mkv"], [new('d', 40)] = [],
            };
            var asked = new List<string>();
            using var qb = new QBittorrentClient(18411, "secret", new Handler(request =>
            {
                if (!request.RequestUri!.AbsolutePath.EndsWith("/files", StringComparison.Ordinal)) return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("Ok.") });
                var hash = request.RequestUri.Query.Split("hash=")[1][..40]; asked.Add(hash[..1]);
                var body = System.Text.Json.JsonSerializer.Serialize(layouts[hash].Select((x, i) => new { index = i, name = x, size = 1_000_000_000L - i, priority = 1, progress = .5 }));
                return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(body) });
            }));
            List<RelayDownload> coming = [Pack(new('a', 40), "pioneer-one", 5, 2000), Pack(new('b', 40), "Dune.2021.2160p.WEB-DL", 5, 2000), Pack(new('c', 40), "Alien", 5, 2000), Pack(new('d', 40), "Some Link", 5, 2000)];
            var reader = new TorrentEpisodes();
            var added = await reader.AddAsync(qb, coming, _ => [], CancellationToken.None);
            Assert(Text(added[0].Episodes ?? []) == "1x1=50 1x2=50" && added.Skip(1).All(x => x.Episodes is null), "Its files say a series: " + string.Join(" | ", added.Select(x => Text(x.Episodes ?? []))));
            Assert(DownloadPlays.Of(added[0]) is { Series: true, Pack: true, Season: 1, Episodes: [1, 2], Several: null } && ArrivingShows.Files([], []).Count == 0, "A series, its episodes chosen among: " + DownloadPlays.Of(added[0]));
            Assert(added.Skip(1).All(x => DownloadPlays.Of(x) is { Series: false }), "Films stay films");
            // It came further: the series is read again; a film never is, nor asked again; one without its files yet, asked again.
            asked.Clear();
            await reader.AddAsync(qb, [.. coming.Select(x => x with { Downloaded = 1500 })], _ => [], CancellationToken.None);
            Assert(string.Concat(asked) == "ad", "Asked again: " + string.Concat(asked));
        });

        await Test("Saisons en route : la saison d'une fiche, ses épisodes prêts, celui qui arrive et ceux qui attendent", () =>
        {
            Lang.Use("en");
            try
            {
                var held = Enumerable.Range(1, 24).Select(n => Episode(1, n, "Held", held: true)).ToList();
                var virtuals = Enumerable.Range(1, 23).Select(n => Episode(2, n, $"Two {n}")).Concat(Enumerable.Range(1, 12).Select(n => Episode(3, n, $"Three {n}", day: "2026-01-09"))).ToList();
                var files = Enumerable.Range(1, 12).Select(n => new RelayEpisode(3, n, n <= 4 ? 100 : n == 5 ? 27 : 0)).ToArray();
                var parts = ArrivingShows.Parts([Pack("b", "Jujutsu.Kaisen.S02.1080p.x265", 11, 83 * Gb, eta: 10_200), Pack("c", "Jujutsu.Kaisen.S03.1080p.x265", 37, 53 * Gb, eta: 900, episodes: files)]);
                var seasons = ArrivingShows.Seasons(parts, held, virtuals);
                Assert(string.Join(',', seasons.Keys) == "2,3", string.Join(',', seasons.Keys));
                var three = seasons[3];
                Assert(three.Stage == ArrivingStage.Downloading && three.Percent == 37 && three.Ready == 4 && three.Total == 12, $"{three.Stage} {three.Percent} {three.Ready}/{three.Total}");
                Assert(three.Words == ("4 of 12 ready", "15 min left") && three.Pill == "37%", three.Words.ToString());
                Assert(three.Episodes[4].Ready && !three.Episodes[5].Ready && three.Episodes[5].Percent == 27 && three.Episodes[5].Under == "Arriving" && three.Episodes[4].Under == "Ready" && three.Episodes[6].Under == "", "Each episode");
                // TorLink only gives the season's total: its episodes from TheTVDB, none said ready.
                var two = seasons[2];
                Assert(two.Total is null && two.Episodes.Count == 23 && two.Episodes[1].Percent is null && two.Words == ("2 hr 50 min left", ""), two.Words.ToString());
                // Its lines on the page: each of its episodes a tile of its own, at its place, with TheTVDB's name.
                var lines = ArrivingShows.Lines(three, [], virtuals, 3, Today, showMissing: false);
                Assert(lines.Count == 12 && lines.All(x => x.Kind == ShelfKind.Arriving) && lines[4].First.Name == "Three 5", $"{lines.Count} tiles");
                return Task.CompletedTask;
            }
            finally { Lang.Use("fr"); }
        });

        await Test("Saisons en route : un épisode seul prend sa place entre ceux de la bibliothèque, les autres manquants restent", () =>
        {
            var held = Enumerable.Range(1, 8).Select(n => Episode(2, n, "Held", held: true)).ToList();
            var virtuals = Enumerable.Range(9, 4).Select(n => Episode(2, n, $"Two {n}")).ToList();
            var season = ArrivingShows.Seasons(ArrivingShows.Parts([Pack("d", "Jujutsu.Kaisen.S02E10.1080p.WEB.x264", 64, Gb)]), held, virtuals)[2];
            Assert(season.Episodes.Keys.SequenceEqual([10]) && season.Episodes[10].Percent == 64, "An episode alone: the download's own share");
            // Asked alone and nothing of it there yet: on its way all the same, never as one that nobody asked for; still not begun in a season's download.
            ArrivingEpisode At(string status, int percent) => ArrivingShows.Seasons(ArrivingShows.Parts([Pack("d", "Jujutsu.Kaisen.S02E10.1080p.WEB.x264", percent, Gb, status: status)]), held, virtuals)[2].Episodes[10];
            Assert(At("downloading", 0) is { Arriving: true, Percent: 0, Under: "En route" } && !At("queued", 0).Arriving && !At("paused", 0).Arriving && At("downloading", 64).Arriving, "An episode alone at 0%: " + At("downloading", 0).Under);
            var lines = ArrivingShows.Lines(season, held, virtuals, 2, Today, showMissing: true);
            Assert(string.Join(' ', lines.Skip(8).Select(x => $"{x.Kind}:{EpisodeShelf.Code(x.Episodes)[1..]}")) == "Missing:9 Arriving:10 Missing:11–12", string.Join(' ', lines.Skip(8).Select(x => $"{x.Kind}:{EpisodeShelf.Code(x.Episodes)}")));
            Assert(ArrivingShows.Lines(season, held, virtuals, 2, Today, showMissing: false).Count == 9, "Missing ones hidden, the arriving one shown");
            // Held already (a better version of it): nothing arrives on the page.
            Assert(ArrivingShows.Seasons(ArrivingShows.Parts([Pack("d", "Jujutsu.Kaisen.S02E08.2160p.WEB.x264", 64, Gb)]), held, virtuals).Count == 0, "An episode the library has");
            return Task.CompletedTask;
        });

        await Test("Saisons en route : numérotés depuis le début de la série, ou inconnus de TheTVDB", () =>
        {
            Lang.Use("en");
            try
            {
                var held = Enumerable.Range(1, 24).Select(n => Episode(1, n, "Held", held: true)).ToList();
                var virtuals = Enumerable.Range(1, 23).Select(n => Episode(2, n, $"Two {n}")).ToList();
                var season = ArrivingShows.Seasons(ArrivingShows.Parts([Pack("e", "[SubsPlease] Jujutsu Kaisen - 38 (1080p) [ABCD1234].mkv", 40)]), held, virtuals);
                Assert(season.Keys.SequenceEqual([2]) && season[2].Episodes[14] is { File: 38, Percent: 40 }, "Episode 38 is S02E14, asked by its file's number");
                // A season TheTVDB says nothing of: its episodes by their number.
                var files = Enumerable.Range(1, 3).Select(n => new RelayEpisode(4, n, 0)).ToArray();
                var four = ArrivingShows.Seasons(ArrivingShows.Parts([Pack("f", "Jujutsu.Kaisen.S04.1080p.x265", 0, episodes: files)]), held, virtuals)[4];
                var lines = ArrivingShows.Lines(four, [], virtuals, 4, Today, showMissing: true);
                Assert(lines.Count == 3 && EpisodeShelf.Name(lines[1].First) == "Episode 2" && lines[1].First.IndexNumber == 2, "Named by their number");
                // Several seasons in one download, each at its own place.
                var both = ArrivingShows.Seasons(ArrivingShows.Parts([Pack("g", "Jujutsu.Kaisen.S02-S03.1080p.x265", 50, episodes: [new(2, 1, 100), new(3, 1, 0)])]), held, virtuals);
                Assert(both.Keys.SequenceEqual([2, 3]) && both[2].Episodes[1].Ready, "Two seasons in one download");
            }
            finally { Lang.Use("fr"); }
            return Task.CompletedTask;
        });

        await Test("Saisons en route : attente, pause, échec et rangement d'une saison, en mots", () =>
        {
            Lang.Use("en");
            try
            {
                ArrivingSeason Season(params RelayDownload[] all) => ArrivingShows.Seasons(ArrivingShows.Parts(all), [], [Episode(2, 1), Episode(2, 2)])[2];
                var pack = Pack("b", "Jujutsu.Kaisen.S02.1080p.x265", 11, 83 * Gb);
                var waiting = Season(pack with { Status = "queued", Progress = 0 });
                Assert(waiting.Stage == ArrivingStage.Waiting && waiting.Words == ("Waiting for its turn", "") && waiting.Pill == "waiting", waiting.Words.ToString());
                var paused = Season(pack with { Status = "paused" });
                Assert(paused.Stage == ArrivingStage.Paused && paused.Words == ("Paused", "at 11%") && paused.Pill == "paused", paused.Words.ToString());
                var failed = Season(pack with { Status = "failed", Error = "ENOSPC" });
                Assert(failed.Stage == ArrivingStage.Failed && failed.Words == ("The download failed", "the server PC’s disk is full") && failed.Pill == "failed", failed.Words.ToString());
                Assert(Season(pack with { Status = "failed" }, pack with { Id = "z" }).Stage == ArrivingStage.Downloading, "Another download of it goes on: not failed");
                var adding = Season(pack with { Status = ArrivingShows.Adding, Progress = 100 });
                Assert(adding.Stage == ArrivingStage.Adding && adding.Words == ("Adding to your library…", "") && adding.Pill == "adding", adding.Words.ToString());
                Assert(Season(pack with { Speed = 0 }).Words == ("11%", "waiting for data") && Season(pack with { Speed = 0, Peers = 0 }).Words == ("11%", "looking for peers…"), Season(pack with { Speed = 0 }).Words.ToString());
            }
            finally { Lang.Use("fr"); }
            return Task.CompletedTask;
        });

        await Test("Saisons en route : la vérification, la même part sur l'affiche, la pastille, la ligne et dans Téléchargements", () =>
        {
            Lang.Use("en");
            try
            {
                var jjk = Series("jjk", "Jujutsu Kaisen", 2020);
                // All of it came: qBittorrent reads it back, and an episode is whole once checked.
                RelayDownload Check(int? done, params int[] episodes) => Pack("c", "Jujutsu.Kaisen.S03.1080p.x265", 100, 53 * Gb, eta: done is null ? null : 900, episodes: [.. episodes.Select((x, i) => new RelayEpisode(3, i + 1, x))]) with { Speed = 0, Checked = done };
                ArrivingShow Show(params RelayDownload[] all) => ArrivingShows.Group(all, x => jjk)[0];
                ArrivingSeason Season(params RelayDownload[] all) => ArrivingShows.Seasons(ArrivingShows.Parts(all), [], [])[3];
                var three = Check(30, 100, 60, 0);
                var (show, season) = (Show(three), Season(three));
                Assert(RemoteBoard.Percent(three) == "30%" && show.Pill == "30%" && show.Percent == 30 && season.Pill == "30%" && season.Percent == 30, $"One share: {show.Pill}, {season.Pill}");
                Assert(show.Line == "Season 3 · checking" && season.Words == ("1 of 3 ready", "checking, 15 min left"), $"{show.Line} / {season.Words}");
                var later = Check(70, 100, 100, 10);
                Assert(Show(later).Pill == "70%" && Season(later).Words.Main == "2 of 3 ready", "They move together");
                // One episode, whose file has no line of its own: not ready before it is checked.
                var single = Pack("d", "Jujutsu.Kaisen.S03E09.1080p.WEB.x264", 100, Gb, eta: 60) with { Speed = 0, Checked = 40 };
                Assert(Season(single).Episodes[9] is { Ready: false, Arriving: true, Percent: 40 } && Season(single).Words == ("Checking…", "1 min left") && Season(single).WordsAlone == ("Checking…", "40%  ·  1 min left"), Season(single).Words.ToString());
                // An older Mira there doesn't say how far the check is.
                Assert(Show(Check(null)).Line == "Season 3 · checking" && Season(Check(null, 100, 60, 0)).Words == ("1 of 3 ready", "checking…"), Show(Check(null)).Line);
                // Another season still comes: the one being checked has all come, and the card is about what comes.
                var two = Pack("b", "Jujutsu.Kaisen.S02.1080p.x265", 50, 53 * Gb);
                Assert(Show(two, three) is { Percent: 75, Line: "2 seasons arriving" } && Show(three, Check(50) with { Id = "e", Name = "Jujutsu.Kaisen.S04.1080p.x265" }) is { Percent: 40, Line: "2 seasons · checking" }, Show(two, three).Line);
                Lang.Use("fr");
                Assert(Show(three).Line == "Saison 3 · vérification" && Season(three).Words == ("1 sur 3 prêt", "vérification, reste 15 min") && Season(single).Words.Main == "Vérification…", Season(three).Words.ToString());
            }
            finally { Lang.Use("fr"); }
            return Task.CompletedTask;
        });

        await Test("Saisons en route : fini, il se range (vu auparavant) ; annulé, il part", () =>
        {
            var at = new DateTimeOffset(2026, 12, 24, 22, 0, 0, TimeSpan.Zero);
            var pack = Pack("b", "Jujutsu.Kaisen.S02.1080p.x265", 99, 83 * Gb);
            RelayStatus Status(List<RelayPlaced>? placed, params RelayDownload[] all) => new(null, [], [], [.. all], placed ?? []);
            var memory = new ArrivingMemory();
            Assert(memory.Read(Status(null, pack), at) is [{ Status: "downloading" }], "Under way");
            Assert(memory.Read(Status(null), at.AddSeconds(20)) is [{ Status: ArrivingShows.Adding, Progress: 100 }], "Gone at its end: being placed");
            Assert(memory.Read(Status([new("b", "Jujutsu Kaisen", "", null, true)]), at.AddMinutes(4)) is [{ Status: ArrivingShows.Adding }], "Placed: until Jellyfin lists it");
            Assert(memory.Read(Status([new("b", "Jujutsu Kaisen", "", null, true)]), at.AddMinutes(20)).Count == 0, "Never for ever");
            var other = new ArrivingMemory();
            other.Read(Status(null, pack with { Progress = 40 }), at);
            Assert(other.Read(Status(null), at.AddSeconds(20)).Count == 0, "Gone halfway: cancelled");
            Assert(other.Read(Status([new("b", "Jujutsu Kaisen", "", null, true)]), at.AddSeconds(40)) is [{ Status: ArrivingShows.Adding }], "Placed after all: a fast one");
            Assert(new ArrivingMemory().Read(Status([new("b", "x", "", null, true)], Pack("c", "Old.S01.1080p", 100, status: "seeding")), at).Count == 0, "Finished before Mira looked: in the library");
            return Task.CompletedTask;
        });

        await Test("Saisons en route : les pastilles, celles de la bibliothèque puis celles en route à leur place", () =>
        {
            Lang.Use("en");
            try
            {
                var held = Enumerable.Range(1, 2).Select(n => Episode(1, n, "Held", held: true)).ToList();
                List<MediaItem> virtuals = [Episode(2, 1)];
                var seasons = ArrivingShows.Seasons(ArrivingShows.Parts([Pack("b", "X.S02.1080p.x265", 11), Pack("c", "X.S04.1080p.x265", 5)]), held, virtuals);
                var pages = ArrivingShows.Pages(EpisodeShelf.Pages(EpisodePages.From(held), held, virtuals, Today, showMissing: true), held, virtuals, seasons);
                Assert(string.Join('|', pages.Select(x => $"{x.Label}{(x.Absent ? "*" : "")}")) == "Season 1|Season 2*|Season 4*", string.Join('|', pages.Select(x => x.Label)));
                var hidden = ArrivingShows.Pages(EpisodeShelf.Pages(EpisodePages.From(held), held, virtuals, Today, showMissing: false), held, virtuals, seasons);
                Assert(hidden.Count == 3, "Missing episodes hidden: those arriving show");
            }
            finally { Lang.Use("fr"); }
            return Task.CompletedTask;
        });

        await Test("Saisons en route : le titre que TMDB donne d'une série pas encore là", () =>
        {
            var show = DownloadPlays.Of(Pack("b", "Frieren.S01.1080p.WEB.x264", 5))!;
            var answer = System.Text.Json.JsonDocument.Parse("""{"results":[{"id":1,"poster_path":null},{"id":209867,"name":"Frieren: Beyond Journey's End","poster_path":"/p.jpg","backdrop_path":"/b.jpg","overview":"An elf mage.","vote_average":8.76,"first_air_date":"2023-09-29"}]}""").RootElement;
            Assert(DownloadPosters.Find(answer, show) is { Id: 209867, Name: "Frieren: Beyond Journey's End", Poster: "/p.jpg", Backdrop: "/b.jpg", Overview: "An elf mage.", Year: 2023 } found && Math.Abs(found.Rating!.Value - 8.76) < .001, "Its page");
            Assert(DownloadPosters.Find(System.Text.Json.JsonDocument.Parse("""{"results":[{"poster_path":"/p.jpg"}]}""").RootElement, show) is { Id: null, Poster: "/p.jpg", Backdrop: null }, "Its poster only");
            return Task.CompletedTask;
        });

        await Test("Saisons en route : l'agent lit les fichiers d'une saison dans qBittorrent, seulement quand elle a avancé", async () =>
        {
            var asked = new List<string>();
            using var qb = new QBittorrentClient(18411, "secret", new Handler(request =>
            {
                asked.Add(request.RequestUri!.PathAndQuery);
                var body = request.RequestUri.AbsolutePath.EndsWith("/files", StringComparison.Ordinal)
                    ? """[{"index":0,"name":"S/Jujutsu.Kaisen.S03E01.mkv","size":1000,"priority":1,"progress":1},{"index":1,"name":"S/Jujutsu.Kaisen.S03E02.mkv","size":1000,"priority":0,"progress":0}]""" : "Ok.";
                return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(body) });
            }));
            var reader = new TorrentEpisodes();
            var (hash, other) = (new string('a', 40), new string('b', 40));
            var season = Pack(hash, "Jujutsu.Kaisen.S03.1080p.x265", 50, 2000);
            int Files() => asked.Count(x => x.Contains("torrents/files"));
            var read = await reader.AddAsync(qb, [season, Pack(other, "Arcane.S02E04.1080p.WEB", 5, 2000)], x => x == hash ? [1] : [], CancellationToken.None);
            Assert(read[0].Episodes is [{ Season: 3, Episode: 1, Progress: 100 }, { Episode: 2, Progress: 0 }] && read[1].Episodes is null && Files() == 1, $"The season only: {Files()}");
            await reader.AddAsync(qb, [season], _ => [1], CancellationToken.None);
            Assert(Files() == 1, "Nothing more came: not asked again");
            var after = await reader.AddAsync(qb, [season with { Downloaded = 1500 }], _ => [], CancellationToken.None);
            Assert(Files() == 2 && after[0].Episodes is [{ Episode: 1 }], "It came further, its second episode left out for good");
        });

        await Test("Saisons en route : les épisodes d'une saison dans TorLink, par la liste de fichiers qu'il garde", () =>
        {
            var folder = Path.Combine(Path.GetTempPath(), "mira-holds-" + Guid.NewGuid().ToString("N"));
            try
            {
                var state = new TorLinkState(folder, folder);
                Directory.CreateDirectory(state.TorrentsDirectory);
                var (hash, other, film) = (new string('a', 40), new string('b', 40), new string('c', 40));
                void Save(string id, params string[] names) => File.WriteAllBytes(Path.Combine(state.TorrentsDirectory, id + ".torrent"), TorrentBytes("Pack", [.. names.Select(x => (new[] { x }, 1000L))]));
                Save(hash, "Show.S02E02.mkv", "Show.S02E01.mkv", "Show.S02E03-E04.mkv", "Show.S02.NCOP.mkv", "Show.S02E01.srt");
                Save(film, "Dune.2021.mkv");
                var nameless = new string('d', 40);
                Save(nameless, "S05.mp4", "S09.mp4");
                var reader = new ListedEpisodes();
                Assert(reader.Add(state, [Pack(nameless, "SherlockHolmes1954-55", 5)])[0].Holds is [{ Season: 1, Episode: 5 }, { Season: 1, Episode: 9 }], "A series only its files say");
                List<RelayDownload> coming = [Pack(hash, "Show.S02.1080p", 5), Pack(other, "Other.S01.1080p", 0), Pack(film, "Dune.2021.2160p.WEB-DL", 5)];
                var read = reader.Add(state, coming);
                Assert(read[0].Holds is [{ Season: 2, Episode: 1 }, { Episode: 2 }, { Episode: 3 }, { Episode: 4 }] && read[0].Episodes is null, "Its episodes, not how much of each is there");
                Assert(read[1].Holds is null && read[2].Holds is null, "Nothing saved yet, and a film: nothing");
                File.Delete(Path.Combine(state.TorrentsDirectory, hash + ".torrent"));
                Save(other, "Other.S01E01.mkv");
                read = reader.Add(state, coming);
                Assert(read[0].Holds is { Count: 4 } && read[1].Holds is [{ Season: 1, Episode: 1 }], "Read once; what wasn't there yet, read again");
                var season = ArrivingShows.Seasons([new(read[0], DownloadPlays.Of(read[0])!, false)], [], [])[2];
                Assert(season.Total == 4 && season.Episodes.Count == 4 && season.Percent == 5 && season.Episodes.Values.All(x => x.Percent is null), $"Its page: {season.Total} episodes, {season.Percent}%");
            }
            finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
            return Task.CompletedTask;
        });

        await Test("Saisons en route : le relais borne ce que l'agent dit de chaque épisode", () =>
        {
            var relay = new Mira.Jellyfin.TorLinkRelay(() => new DateTimeOffset(2026, 12, 24, 22, 0, 0, TimeSpan.Zero));
            var hash = new string('a', 40);
            List<RelayEpisode>? Kept(List<RelayEpisode>? episodes)
            {
                relay.Exchange("pc-1", new AgentReport("PC-SALON", true, null, [Pack(hash, "Jujutsu.Kaisen.S03", 50) with { Episodes = episodes }], null, null, null, null));
                return relay.Status().Downloads[0].Episodes;
            }
            Assert(Kept([new(3, 1, 250), new(-4, 2, -1), new(3, 0, 5), new(3, 200_000, 5)]) is [{ Season: 3, Episode: 1, Progress: 100 }, { Season: null, Episode: 2, Progress: 0 }], "Clamped, impossible numbers left out");
            Assert(Kept(null) is null && Kept([]) is null, "An older agent, or TorLink: nothing");
            Assert(Kept([.. Enumerable.Range(1, 2000).Select(x => new RelayEpisode(1, x, 0))]) is null, "Too many: the whole's progress only, never part of the list");
            List<RelayNumber>? Held(List<RelayNumber>? holds)
            {
                relay.Exchange("pc-1", new AgentReport("PC-SALON", true, null, [Pack(hash, "Jujutsu.Kaisen.S03", 50) with { Holds = holds }], null, null, null, null));
                return relay.Status().Downloads[0].Holds;
            }
            Assert(Held([new(3, 1), new(-4, 2), new(3, 0), new(3, 200_000)]) is [{ Season: 3, Episode: 1 }, { Season: null, Episode: 2 }], "TorLink's: impossible numbers left out");
            Assert(Held(null) is null && Held([]) is null && Held([.. Enumerable.Range(1, 2000).Select(x => new RelayNumber(1, x))]) is null, "None, or too many: nothing");
            var json = System.Text.Json.JsonSerializer.Serialize(Pack(hash, "X.S01", 5, episodes: new RelayEpisode(1, 2, 3)), RemoteProtocol.Json);
            Assert(System.Text.Json.JsonSerializer.Deserialize<RelayDownload>(json, RemoteProtocol.Json)!.Episodes is [{ Season: 1, Episode: 2, Progress: 3 }], json);
            return Task.CompletedTask;
        });

        await Test("Saisons en route : la liste lue du serveur, la série trouvée par son nom sans rien demander à TMDB, sinon par TMDB", async () =>
        {
            var asked = new List<string>();
            using var client = new JellyfinClient(new Connection("http://127.0.0.1:9/", "u", "Alex", "", "d"), new Handler(request =>
            {
                var path = Uri.UnescapeDataString(request.RequestUri!.PathAndQuery); asked.Add(path);
                var body = path.Contains("/3/search/tv") ? """{"results":[{"id":209867,"name":"Frieren: Beyond Journey's End","poster_path":"/p.jpg"}]}"""
                    : path.Contains("ids=") ? """{"Items":[{"Id":"jjk","Name":"Jujutsu Kaisen","Type":"Series","ImageTags":{"Primary":"t"}},{"Id":"frieren","Name":"Frieren: Beyond Journey's End","Type":"Series"}]}"""
                    : """{"Items":[{"Id":"jjk","Name":"Jujutsu Kaisen","Type":"Series"},{"Id":"frieren","Name":"Frieren: Beyond Journey's End","Type":"Series","ProviderIds":{"Tmdb":"209867"}}],"TotalRecordCount":2}""";
                return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") });
            }));
            RelayDownload jjk = Pack("b", "Jujutsu.Kaisen.S02.1080p.x265", 11), frieren = Pack("f", "Sousou.no.Frieren.S01.Arriving.Reader.Test.1080p.x265", 5), film = Pack("m", "Dune.2021.2160p.WEB-DL", 5);
            RelayStatus Status(params RelayDownload[] all) => new(null, [], [], [.. all], []);
            var reader = new ArrivingReader();
            await reader.ReadAsync(client, Status(film), CancellationToken.None);
            Assert(asked.Count == 0 && reader.Shows.Count == 0 && reader.Downloads.Count == 1, "A film only: the series aren't read");
            await reader.ReadAsync(client, Status(jjk, film), CancellationToken.None);
            Assert(reader.Shows is [{ Series: { Id: "jjk", ImageTags.Count: 1 } }] && !await reader.NameAsync(client) && asked.Count == 2 && !asked.Any(x => x.Contains("/3/")), $"By its name, with its poster, TMDB not asked: {string.Join(" ; ", asked)}");
            await reader.ReadAsync(client, Status(jjk with { Progress = 12 }), CancellationToken.None);
            Assert(asked.Count == 2 && reader.Shows[0].Percent == 12, "The same downloads: the series aren't read again");
            await reader.ReadAsync(client, Status(jjk, frieren), CancellationToken.None);
            Assert(reader.Shows is [_, { Series: null }], "Another name: a card of its own first");
            Assert(await reader.NameAsync(client) && reader.Shows is [_, { Series.Id: "frieren" }], "TMDB says which one it is");
            Assert(!await reader.NameAsync(client) && asked.Count(x => x.Contains("/3/search/tv")) == 1, "Asked once");
            Assert(reader.Of("jjk") is [{ Download.Id: "b" }] && reader.Of("x").Count == 0, "Its page's downloads");
            await reader.ReadAsync(client, Status(jjk with { Status = "failed" }), CancellationToken.None);
            Assert(reader.Shows.Count == 0 && reader.Of("jjk").Count == 1, "A failed one: only on its page");
            reader.Expect("b", "downloading");
            Assert(reader.Of("jjk") is [{ Download.Status: "downloading" }] && reader.Shows.Count == 1, "« Try again » pressed: said at once");
            await reader.ReadAsync(client, Status(jjk with { Status = "failed" }), CancellationToken.None);
            Assert(reader.Shows.Count == 1, "The server PC hasn't seen it yet: still said");
            await reader.ReadAsync(client, Status(jjk with { Status = "queued" }), CancellationToken.None);
            await reader.ReadAsync(client, Status(jjk with { Status = "paused" }), CancellationToken.None);
            Assert(reader.Shows is [{ Paused: true }], "It has: what it says from then on");
        });

        await Test("Saisons en route : une série pas encore là, sa fiche et ce que « Regarder » lit", () =>
        {
            Lang.Use("en");
            try
            {
                var files = Enumerable.Range(1, 28).Select(n => new RelayEpisode(1, n, n <= 3 ? 100 : 0)).ToArray();
                var show = ArrivingShows.Group([Pack("f", "Sousou.no.Frieren.S01.1080p.x265", 12, Gb, eta: 1_860, episodes: files)], _ => null)[0];
                var card = ArrivingShows.Card(show, new FoundTitle(209867, "Frieren: Beyond Journey's End", "/p.jpg", "/b.jpg", "An elf mage.", 8.76, 2023));
                Assert(card is { Id: "arriving-f", Name: "Frieren: Beyond Journey's End", ProductionYear: 2023, Overview: "An elf mage.", CommunityRating: > 8.7f, Type: "Series" }, "TMDB's words");
                Assert(ArrivingShows.Card(show) is { Name: "Sousou no Frieren", Overview: null }, ArrivingShows.Card(show).Name);
                var seasons = ArrivingShows.Seasons(show.Parts, [], []);
                Assert(seasons[1].Heading == "Season 1  ·  28" && seasons[1].WordsAlone == ("3 of 28 ready", "12%  ·  31 min left"), $"{seasons[1].Heading} / {seasons[1].WordsAlone}");
                Assert(ArrivingShows.First(seasons) is { Number: 1 } first && ArrivingShows.WatchCode(1, first) == "S01 E01", "Its first episode");
                Assert(ArrivingShows.First(ArrivingShows.Seasons(ArrivingShows.Parts([Pack("f", "X.S01.1080p.x265", 100, status: "failed")]), [], [])) is null, "Nothing to play of a failed one");
                var pages = ArrivingShows.Pages([], [], [], seasons);
                Assert(pages is [{ Season: 1, Absent: true, Label: "Season 1" }], "Its only season");
                Assert(ArrivingShows.Outline(seasons) == ArrivingShows.Outline(ArrivingShows.Seasons(ArrivingShows.Parts([Pack("f", "Sousou.no.Frieren.S01.1080p.x265", 50, Gb, episodes: [.. files.Select(x => x with { Progress = 100 })])]), [], [])), "Further along: the page keeps its tiles");
            }
            finally { Lang.Use("fr"); }
            return Task.CompletedTask;
        });

        await Test("Saisons en route : la fiche d'une série pas encore là devient la vraie dès que Jellyfin l'a", async () =>
        {
            var there = false;
            using var client = new JellyfinClient(new Connection("http://127.0.0.1:9/", "u", "Alex", "", "d"), new Handler(request =>
            {
                var path = Uri.UnescapeDataString(request.RequestUri!.PathAndQuery);
                var body = path.Contains("/3/") ? """{"results":[]}""" : there ? """{"Items":[{"Id":"dan","Name":"Dan Da Dan","Type":"Series"}],"TotalRecordCount":1}""" : """{"Items":[],"TotalRecordCount":0}""";
                return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") });
            }));
            var first = Pack("d1", "Dan.Da.Dan.S01.1080p.x265", 95); var second = Pack("d2", "Dan.Da.Dan.S02.1080p.x265", 3);
            var reader = new ArrivingReader();
            await reader.ReadAsync(client, new(null, [], [], [first], []), CancellationToken.None);
            var card = ArrivingShows.Card(reader.Shows[0]);
            Assert(card.Id == "arriving-d1" && reader.Of(card) is [{ Download.Id: "d1" }] && reader.Now(card) is null, "Not there yet: what comes for it");
            await reader.ReadAsync(client, new(null, [], [], [first with { Status = "failed" }, second], []), CancellationToken.None);
            Assert(reader.Of(card).Count == 2, "Another season of it, and one that failed");
            there = true;
            await reader.ReadAsync(client, new(null, [], [], [second], [new("d1", first.Name, "ready", "e1", true)]), CancellationToken.None);
            Assert(reader.Now(card) is { Id: "dan" } && reader.Of("dan") is [{ Download.Id: "d2" }], "Jellyfin has it: its page, the other season still coming");
        });

        await Test("Saisons en route : ce que « ⋮ » propose selon l'état, et ce qu'il touche", () =>
        {
            Lang.Use("en");
            try
            {
                ArrivingSeason Of(params string[] status) => ArrivingShows.Seasons(ArrivingShows.Parts(status.Select((x, i) => Pack("a" + i, $"Show.S02E0{i + 1}.1080p", 40, status: x))), [], [])[2];
                Assert(Of("downloading").Control is ("pause", "Pause", "pause") && Of("queued").Control is ("pause", _, _), "Going, or waiting: pause");
                Assert(Of("paused").Control is ("resume", "Resume", "play") && Of("failed").Control is ("resume", "Try again", "refresh"), "Paused, failed");
                Assert(Of("adding").Control is null, "Being placed: nothing to stop");
                Assert(Of("downloading", "paused").Controlled.Select(x => x.Id).SequenceEqual(["a0"]), "Only those its action is about");
            }
            finally { Lang.Use("fr"); }
            return Task.CompletedTask;
        });

        await RunEdgesAsync(run);
    }
}
