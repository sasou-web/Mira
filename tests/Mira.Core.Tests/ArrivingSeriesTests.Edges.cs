using System.Net.Http;
using Mira.Core;
using Mira.Core.TorLink;
using static TestSupport;

/// <summary>
/// The names and the moments that made a season on its way wrong on its page: specials, ranges, whole series, a short first
/// season, folders by season, a check that lasts, a cancelled download, the server PC gone (bug hunt, 2026-12-24).
/// </summary>
internal static partial class ArrivingSeriesTests
{
    private static SortedDictionary<int, ArrivingSeason> SeasonsOf(IReadOnlyList<MediaItem> held, IReadOnlyList<MediaItem> virtuals, params RelayDownload[] all) => ArrivingShows.Seasons(ArrivingShows.Parts(all), held, virtuals);
    private static List<MediaItem> Held(int season, int first, int last) => [.. Enumerable.Range(first, last - first + 1).Select(n => Episode(season, n, "Held", held: true))];
    private static List<MediaItem> Dated(int season, int first, int last) => [.. Enumerable.Range(first, last - first + 1).Select(n => Episode(season, n, $"Dated {n}"))];
    private static RelayEpisode[] Files(int? season, int first, int last, int progress = 0) => [.. Enumerable.Range(first, last - first + 1).Select(n => new RelayEpisode(season, n, progress))];
    private static string Tiles(SortedDictionary<int, ArrivingSeason> seasons) =>
        string.Join(' ', seasons.Values.Select(x => $"S{x.Season}:" + (x.Episodes.Count == 0 ? "-" : x.Episodes.Keys.First() + (x.Episodes.Count > 1 ? "-" + x.Episodes.Keys.Last() : "")) + $"({x.Episodes.Count})"));

    private static async Task RunEdgesAsync(TestRun run)
    {
        var Test = (Func<string, Func<Task>, Task>)run.Test;
        Task English(string name, Action check) => Test(name, () => { Lang.Use("en"); try { check(); } finally { Lang.Use("fr"); } return Task.CompletedTask; });

        await English("Saisons en route : un épisode spécial d'une série qui n'en a aucun", () =>
        {
            var held = Held(1, 1, 3);
            var seasons = SeasonsOf(held, [], Pack("s", "Show.S00E05.Christmas.Special.1080p", 20));
            var pages = ArrivingShows.Pages(EpisodeShelf.Pages(EpisodePages.From(held), held, [], Today, showMissing: true), held, [], seasons);
            Assert(string.Join('|', pages.Select(x => $"{x.Label}{(x.Absent ? "*" : "")}")) == "Specials*|Season 1", string.Join('|', pages.Select(x => x.Label)));
            List<MediaItem> known = [Episode(0, 5)];
            Assert(ArrivingShows.Pages(EpisodeShelf.Pages(EpisodePages.From(held), held, known, Today, showMissing: true), held, known, SeasonsOf(held, known, Pack("s", "Show.S00E05.1080p", 20))).Count == 2, "Known of TheTVDB");
            Assert(seasons[0].Heading.StartsWith("Specials", StringComparison.Ordinal) && seasons[0].Facts.StartsWith("Specials", StringComparison.Ordinal), seasons[0].Heading);
        });

        await English("Saisons en route : sans TheTVDB, une saison plus longue que les précédentes garde ses numéros", () =>
        {
            var one = Held(1, 1, 7);
            Assert(Tiles(SeasonsOf(one, [], Pack("a", "Show.S02.1080p", 40, episodes: Files(2, 1, 13)))) == "S2:1-13(13)", Tiles(SeasonsOf(one, [], Pack("a", "Show.S02.1080p", 40, episodes: Files(2, 1, 13)))));
            Assert(Tiles(SeasonsOf(Held(1, 1, 3), [], Pack("a", "Show.S02.1080p", 40, episodes: Files(2, 1, 10)))) == "S2:1-10(10)", "A first season with holes");
            Assert(Tiles(SeasonsOf([.. one, .. Held(2, 1, 8)], [], Pack("a", "Show.S02E09.1080p", 40))) == "S2:9(1)", Tiles(SeasonsOf([.. one, .. Held(2, 1, 8)], [], Pack("a", "Show.S02E09.1080p", 40))));
            Assert(Tiles(SeasonsOf(one, [], Pack("a", "Show.S02E09.1080p", 40))) == "S2:9(1)", "The second season's ninth, nothing of it held");
            Assert(Tiles(SeasonsOf(one, [], Pack("a", "Show.S02.1080p", 40))) == "S2:1-24(24)", "TorLink: numbers as they are");
            // Counted from the show's beginning though the name says season 2: only where nothing else fits.
            Assert(Tiles(SeasonsOf(Held(1, 1, 24), [], Pack("a", "Show.S02E38.1080p", 40))) == "S2:14(1)", "Season unknown, far past the first");
            Assert(Tiles(SeasonsOf([.. Held(1, 1, 24), .. Held(2, 1, 13)], [], Pack("a", "Show.S02E38.1080p", 40))) == "S2:14(1)", "The next one of the season held");
            Assert(Tiles(SeasonsOf(Held(1, 1, 24), Dated(2, 1, 23), Pack("a", "Show.S02.1080p", 40, episodes: Files(2, 25, 47)))) == "S2:1-23(23)", "A whole season numbered on");
            Assert(Tiles(SeasonsOf(one, Dated(2, 1, 13), Pack("a", "Show.S02E09.1080p", 40))) == "S2:9(1)", "TheTVDB knows it");
        });

        await English("Saisons en route : une plage d'épisodes n'est jamais un seul épisode", () =>
        {
            Assert(DownloadPlays.Of(Pack("a", "Show.S02E01-E12.1080p.WEB-DL-GRP", 5)) is { Pack: true, Season: 2, Episode: null, Episodes: [1, .., 12] }, "S02E01-E12");
            Assert(DownloadPlays.Of(Pack("a", "[Judas] Show (Season 4) - S04E29-31", 5)) is { Pack: true, Season: 4, Episodes: [29, 30, 31] }, "S04E29-31");
            Assert(DownloadPlays.Under(Pack("a", "Show.S02E01-E12.1080p", 5), DownloadPlays.Of(Pack("a", "Show.S02E01-E12.1080p", 5))!) == "S2 · E1–12 · arriving", DownloadPlays.Under(Pack("a", "Show.S02E01-E12.1080p", 5), DownloadPlays.Of(Pack("a", "Show.S02E01-E12.1080p", 5))!));
            Assert(Tiles(SeasonsOf(Held(2, 1, 8), Dated(2, 9, 12), Pack("a", "Show.S02E09-E10.1080p", 40))) == "S2:9-10(2)", "A double episode");
            Assert(!SeasonsOf(Held(2, 1, 8), Dated(2, 9, 12), Pack("a", "Show.S02E09-E10.1080p", 40))[2].Pack && SeasonsOf([], [], Pack("a", "Show.S02E01-E12.1080p", 40))[2].Pack, "Two episodes don't put their percent on the season's pill, half a season does");
            Assert(Tiles(SeasonsOf([], [], Pack("a", "Show.S02E01-E12.1080p", 40, episodes: Files(2, 1, 12)))) == "S2:1-12(12)", "Its files");
            string Line(string name) => ArrivingShows.Group([Pack("a", name, 40, Gb, eta: 1020)], _ => null)[0].Line;
            Assert(Line("Show.S02E01-E12.1080p") == "S2 E1–12 · 17 min left" && Line("Show.S02E09-E10.1080p") == "S2 E9–10 · 17 min left", Line("Show.S02E01-E12.1080p"));
        });

        await English("Saisons en route : plusieurs saisons en un téléchargement, dites telles quelles", () =>
        {
            string Line(RelayDownload download) => ArrivingShows.Group([download], _ => null)[0].Line;
            string Under(RelayDownload download) => DownloadPlays.Under(download, DownloadPlays.Of(download)!);
            RelayDownload five = Pack("a", "Show.S01-S05.1080p.BluRay", 40, Gb, eta: 1200), whole = Pack("b", "Show.Complete.Series.1080p.BluRay", 40, Gb, eta: 1200);
            Assert(Line(five) == "Seasons 1 to 5 · 20 min left" && Line(whole) == "Complete series · 20 min left", Line(five) + " / " + Line(whole));
            Assert(Under(five) == "Seasons 1 to 5 · arriving · 20 min left" && Under(whole) == "Complete series · arriving · 20 min left", Under(five) + " / " + Under(whole));
            Assert(DownloadPlays.Whole(DownloadPlays.Of(five)!) == "Show · Seasons 1 to 5", DownloadPlays.Whole(DownloadPlays.Of(five)!));
            Assert(ArrivingShows.CountLine(ArrivingShows.Group([five], _ => null)) == " · 5 seasons arriving" && ArrivingShows.CountLine(ArrivingShows.Group([whole], _ => null)) == " · 1 show arriving", ArrivingShows.CountLine(ArrivingShows.Group([whole], _ => null)));
            // Its files say which, and « Which episode? » starts with the first season there is.
            var files = five with { Name = "Show.Integrale.1080p", Episodes = [.. Files(2, 1, 10), .. Files(3, 1, 12)] };
            Assert(DownloadPlays.Of(files) is { Season: 2, Episodes.Count: 10 } && Under(files).StartsWith("Seasons 2 to 3", StringComparison.Ordinal), Under(files));
            Assert(Under(whole with { Episodes = [.. Files(1, 1, 10)] }).StartsWith("Season 1 ", StringComparison.Ordinal), "One season after all");
            Assert(DownloadPlays.Of(Pack("a", "Show.S02-S03.1080p", 5)) is { Season: 2 }, "Its first season");
            // The page: the seasons TheTVDB knows and the library hasn't, nothing invented in those it has.
            List<MediaItem> held = [.. Held(1, 1, 12), .. Held(2, 1, 10)], dated = [.. Dated(3, 1, 8), .. Dated(4, 1, 9), .. Dated(5, 1, 7), .. Dated(6, 1, 7)];
            Assert(Tiles(SeasonsOf(held, dated, five)) == "S3:1-8(8) S4:1-9(9) S5:1-7(7)", Tiles(SeasonsOf(held, dated, five)));
            Assert(Tiles(SeasonsOf(held, dated, whole)) == "S3:1-8(8) S4:1-9(9) S5:1-7(7) S6:1-7(7)", Tiles(SeasonsOf(held, dated, whole)));
            Assert(Tiles(SeasonsOf(held, [], whole)) == "", "Nothing known: nothing invented");
            Assert(SeasonsOf([], [], whole).Keys.SequenceEqual([1]), "Not in the library: it starts at its first season");
        });

        await English("Saisons en route : la saison dite par le dossier, sur la fiche et pour la lecture", () =>
        {
            static TorrentLayout File(int index, string path) => new(index, path, Gb, -1, -1, 1, 0);
            string[] paths = ["Show/Season 1/[Grp] Show - 03.mkv", "Show/Season 2/[Grp] Show - 03.mkv", "Show/S2/[Grp] Show - 04 - Title.mkv", "Show/Specials/[Grp] Show - 01.mkv", "Show/Show S3 [BD]/[Grp] Show - 01.mkv"];
            var read = ArrivingShows.Files([.. paths.Select((x, i) => File(i, x))], held: []);
            Assert(string.Join(' ', read.Select(x => $"{x.Season}x{x.Episode}")) == "0x1 1x3 2x3 2x4 3x1", string.Join(' ', read.Select(x => $"{x.Season}x{x.Episode}")));
            // The torrent's own folder says no more than its name: files numbered on through its seasons stay so.
            Assert(ArrivingShows.Files([File(0, "Show S1+S2 [BD]/[Grp] Show - 30.mkv")], held: []) is [{ Season: null, Episode: 30 }], "Its own folder");
            var files = paths.Select((x, i) => new LinkFile(i, x, Gb)).ToList();
            Assert(WatchNow.FileOf(files, 2, 3) == 1 && WatchNow.FileOf(files, 1, 3) == 0 && WatchNow.FileOf(files, 0, 1) == 3, $"The season's own file: {WatchNow.FileOf(files, 2, 3)}");
            Assert(WatchNow.FileOf(files, 4, 3) is null, "Never another season's");
            // One folder for the whole show, numbered from its beginning: that number alone says which.
            List<LinkFile> through = [new(0, "Show/Season 1/[Grp] Show - 37.mkv", Gb), new(1, "Show/Season 1/[Grp] Show - 38.mkv", Gb)];
            Assert(WatchNow.FileOf(through, 2, 38) == 1, "Numbered on in one folder");
            List<LinkFile> twos = [new(0, "Show.S02/Show.S02E03-E04.mkv", Gb), new(1, "Show.S02/Show.S02E05.mkv", Gb)];
            Assert(WatchNow.FileOf(twos, 2, 4) == 0 && WatchNow.FileOf(twos, 2, 5) == 1, "The second of a double episode");
        });

        await English("Saisons en route : une saison déjà entière reprise par TorLink n'invente aucun épisode", () =>
        {
            Assert(SeasonsOf([.. Held(1, 1, 24), .. Held(2, 1, 12)], [], Pack("a", "Show.S02.2160p", 40)).Count == 0, Tiles(SeasonsOf([.. Held(1, 1, 24), .. Held(2, 1, 12)], [], Pack("a", "Show.S02.2160p", 40))));
            Assert(Tiles(SeasonsOf(Held(2, 1, 8), Dated(2, 9, 12), Pack("a", "Show.S02.2160p", 40))) == "S2:9-12(4)", "Only those it lacks");
        });

        await Test("Saisons en route : pendant la vérification, les fichiers sont relus à chaque fois", async () =>
        {
            var progress = "0.5"; var asked = 0; Exception? fails = null;
            using var qb = new QBittorrentClient(18411, "secret", new Handler(request =>
            {
                if (!request.RequestUri!.AbsolutePath.EndsWith("/files", StringComparison.Ordinal)) return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("Ok.") });
                asked++;
                if (fails is not null) throw fails;
                return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent($$"""[{"index":0,"name":"S/Show.S02E01.mkv","size":1000,"priority":1,"progress":{{progress}}}]""") });
            }));
            var reader = new TorrentEpisodes();
            var received = Pack(new string('a', 40), "Show.S02.1080p", 100, 2000) with { Speed = 0 };
            Assert((await reader.AddAsync(qb, [received], _ => [], CancellationToken.None))[0].Episodes is [{ Progress: 50 }], "Everything received, half of it checked");
            progress = "1";
            Assert((await reader.AddAsync(qb, [received], _ => [], CancellationToken.None))[0].Episodes is [{ Progress: 100 }] && asked == 2, "Nothing more came, its episode is whole now");
            // qBittorrent too slow to answer: what was known stays, the other downloads too.
            foreach (var slow in new Exception[] { new TaskCanceledException("15 s"), new QBittorrentException("no") })
            {
                fails = slow;
                Assert((await reader.AddAsync(qb, [received, Pack(new string('b', 40), "Other.S01.1080p", 5, 2000)], _ => [], CancellationToken.None)) is [{ Episodes: [{ Progress: 100 }] }, { Episodes: null }], slow.GetType().Name);
            }
            using var stopped = new CancellationTokenSource(); stopped.Cancel(); fails = new TaskCanceledException("closed");
            var thrown = false;
            try { await reader.AddAsync(qb, [received], _ => [], stopped.Token); } catch (OperationCanceledException) { thrown = true; }
            Assert(thrown, "Mira closes: it stops there");
        });

        await English("Saisons en route : annulé presque à la fin, il part ; en rangement, il reste", () =>
        {
            var at = new DateTimeOffset(2026, 12, 24, 22, 0, 0, TimeSpan.Zero);
            var hash = new string('b', 40);
            RelayStatus Status(params RelayDownload[] all) => new(null, [], [], [.. all], []);
            var pack = Pack(hash, "Show.S02.1080p", 97, 83 * Gb);
            var memory = new ArrivingMemory(); memory.Read(Status(pack), at);
            Assert(memory.Read(Status(), at.AddSeconds(20)).Count == 0, "Cancelled at 97%");
            memory = new(); memory.Read(Status(pack with { Progress = 100 }), at);
            Assert(memory.Read(Status(pack with { Progress = 100 }) with { Controls = [new("c", hash, "delete", "waiting")] }, at.AddSeconds(3)).Count == 1 && memory.Read(Status(), at.AddSeconds(20)).Count == 0, "Cancelled from another device while it was checked");
            memory = new(); memory.Read(Status(pack with { Progress = 100 }), at); memory.Forget(hash, at);
            Assert(memory.Read(Status(pack with { Progress = 100 }), at.AddSeconds(3)).Count == 1 && memory.Read(Status(), at.AddSeconds(6)).Count == 0, "Cancelled here, the server PC doing it a moment later");
            Assert(memory.Read(Status(pack with { Progress = 81 }), at.AddSeconds(40)).Count == 1 && memory.Read(Status() with { Sorting = [hash] }, at.AddSeconds(50)) is [{ Status: ArrivingShows.Adding }], "Cancelled, asked for again at once, finished: being added");
            memory = new(); memory.Read(Status(pack), at);
            Assert(memory.Read(Status() with { Sorting = [hash] }, at.AddSeconds(20)) is [{ Status: ArrivingShows.Adding }] && memory.Read(Status() with { Sorting = [hash] }, at.AddMinutes(40)) is [{ Status: ArrivingShows.Adding }], "The server PC places it, however long the copy");
            Assert(memory.Read(Status(), at.AddMinutes(41)) is [{ Status: ArrivingShows.Adding }] && memory.Read(Status(), at.AddMinutes(57)).Count == 0, "Placed: a while for Jellyfin to list it, never for ever");
            // Another version of it comes: its episodes play, whatever the one being placed says.
            var both = SeasonsOf([], [], pack with { Status = ArrivingShows.Adding, Progress = 100, Episodes = [.. Files(2, 1, 3, 100)] }, Pack("z", "Show.S02.2160p", 2, episodes: Files(2, 1, 3)))[2];
            Assert(both.Episodes.Values.All(x => x.Playable), "The one that can be played");
        });

        await English("Saisons en route : finie d'un coup, la saison reste là en attendant d'être rangée", () =>
        {
            var at = new DateTimeOffset(2026, 12, 25, 7, 0, 0, TimeSpan.Zero);
            var hash = new string('c', 40);
            QBittorrentTorrent Torrent(string state, double progress, TimeSpan ago) => new(hash, "Show.S02.1080p", state, progress, 0, 0, 83 * Gb, 0, 0, "D:\\Mira", null, "Mira", (at - ago).ToUnixTimeSeconds(), 0);
            // What the server PC says of it 6 s after its end: not a download any more, and Mira hasn't looked at it yet.
            var finished = QBittorrentDownloads.JustFinished([Torrent("stoppedUP", 1, TimeSpan.FromSeconds(6))], at);
            RelayStatus Status(params RelayDownload[] all) => new(null, [], [], [.. all], []);
            var memory = new ArrivingMemory(); memory.Read(Status(Pack(hash, "Show.S02.1080p", 62, 83 * Gb)), at.AddSeconds(-9));
            Assert(memory.Read(Status() with { Sorting = TorLinkRemote.Sorting([], finished) }, at) is [{ Status: ArrivingShows.Adding, Progress: 100 }], "Last seen at 62%, then finished: being added, never gone");
            // Its place taken in Mira's list: said once, then as that list says it.
            TorLinkImportEntry Entry(TorLinkImportState state) => new() { Id = hash, Name = "Show.S02.1080p", State = state };
            Assert(TorLinkRemote.Sorting([Entry(TorLinkImportState.Importing)], finished) is [var one] && one == hash, "Said once");
            Assert(TorLinkRemote.Sorting([Entry(TorLinkImportState.Imported)], finished).Count == 0 && TorLinkRemote.Sorting([Entry(TorLinkImportState.Failed)], finished).Count == 0, "Placed or failed: no longer being added");
            Assert(QBittorrentDownloads.JustFinished([Torrent("stoppedUP", 1, TimeSpan.FromMinutes(3))], at).Count == 0, "One Mira can't place: never for ever");
            Assert(QBittorrentDownloads.JustFinished([Torrent("downloading", 1, TimeSpan.FromSeconds(6)), Torrent("stoppedDL", 0.4, TimeSpan.FromSeconds(6)), Torrent("stoppedUP", 1, TimeSpan.Zero) with { CompletedOn = -1 }], at).Count == 0, "Being checked, paused, or without a time");
        });

        await English("Saisons en route : Mira fermée sur le PC serveur, rien n'avance et la fiche le dit", () =>
        {
            var at = new DateTimeOffset(2026, 12, 24, 22, 0, 0, TimeSpan.Zero);
            var pack = Pack("b", "Show.S02.1080p", 37, 83 * Gb, eta: 900);
            RelayStatus Status(bool online, params RelayDownload[] all) => new(new RelayAgent("MAISON-PC", online, at, true, null), [], [], [.. all], []);
            var memory = new ArrivingMemory();
            Assert(memory.Read(Status(true, pack), at) is [{ Status: "downloading", Eta: 900 }], "There");
            var away = memory.Read(Status(false, pack), at.AddMinutes(2));
            Assert(away is [{ Status: ArrivingShows.Away, Speed: 0, Eta: null, Progress: 37 }], "Closed");
            var season = SeasonsOf([], [], [.. away])[2];
            Assert(season.Stage == ArrivingStage.Away && season.Pill == "37%" && season.Words == ("Mira is disconnected on the server PC", "37%") && season.Control is null && !season.Episodes[1].Playable, season.Words.ToString());
            Assert(ArrivingShows.Group(away, _ => null)[0] is { Line: "Season 2 · Mira disconnected", Pill: "37%" }, ArrivingShows.Group(away, _ => null)[0].Line);
            Assert(memory.Read(Status(false, pack with { Status = "failed" }), at) is [{ Status: "failed" }], "A failed one stays failed");
            Assert(ArrivingShows.Group(memory.Read(Status(false, pack with { Progress = 100, Speed = 0, Checked = 30 }), at), _ => null)[0] is { Pill: "30%" }, "Closed during its check: as far as it was");
            Assert(memory.Read(Status(true, pack), at.AddMinutes(3)) is [{ Status: "downloading" }], "Back");
        });

        await English("Saisons en route : une série pas encore là, avec ou sans son année, une seule carte", () =>
        {
            Assert(ArrivingShows.Group([Pack("a", "Arcane.2021.S01.1080p", 5), Pack("b", "Arcane.S02.1080p", 5)], _ => null) is [{ Parts.Count: 2, Year: 2021 }], "One says its year");
            Assert(ArrivingShows.Group([Pack("b", "Arcane.S02.1080p", 5), Pack("a", "Arcane.2021.S01.1080p", 5)], _ => null) is [{ Parts.Count: 2, Year: 2021 }], "The other first");
            Assert(ArrivingShows.Group([Pack("a", "One.Piece.1999.S01.1080p", 5), Pack("b", "One.Piece.2023.S01.1080p", 5)], _ => null).Count == 2, "Two years: two shows");
        });

        await Test("Saisons en route : le relais dit ce que le PC serveur range", () =>
        {
            var relay = new Mira.Jellyfin.TorLinkRelay(() => new DateTimeOffset(2026, 12, 24, 22, 0, 0, TimeSpan.Zero));
            var hash = new string('a', 40);
            relay.Exchange("pc-1", new AgentReport("PC-SALON", true, null, [], null, null, null, null, Sorting: [hash]));
            Assert(relay.Status().Sorting is [var sorted] && sorted == hash, "The one it places");
            return Task.CompletedTask;
        });
    }
}
