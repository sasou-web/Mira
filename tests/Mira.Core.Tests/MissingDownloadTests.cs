using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using Mira.Core;
using Mira.Core.TorLink;
using Mira.Jellyfin;
using static TestSupport;

/// <summary>
/// « Télécharger les manquants » of a series' page: which results to put forward (MissingDownloads, cases shared with the
/// iPhone in tests/fixtures/missing.json), the relay that keeps them until placed, the agent's place, and the progress shown.
/// </summary>
internal static class MissingDownloadTests
{
    private const string SeriesId = "0123456789abcdef0123456789abcdef";
    private static string Hash(int n) => n.ToString("x40");
    private static string Magnet(int n) => $"magnet:?xt=urn:btih:{Hash(n)}";

    /// <summary>Whether a case wants its tracks in French (said only when it does not).</summary>
    private static bool French(JsonNode c) => (bool?)c["french"] ?? true;

    public static async Task RunAsync(TestRun run)
    {
        var Test = run.Test;
        var testRoot = run.Root;
        var fixture = Fixture();
        foreach (var node in fixture["choose"]!.AsArray())
        {
            var c = node!;
            await Test("Télécharger les manquants : " + (string)c["name"]!, () =>
            {
                var s = c["series"]!;
                var series = new MissingSeries((string)s["name"]!, (string?)s["originalTitle"], (int?)s["year"], (int)s["before"]!, (string?)s["query"], s["also"]?.AsArray().Select(x => (string)x!).ToList());
                var a = c["ask"]!;
                var ask = new MissingAsk((int)a["season"]!, a["episodes"]!.AsArray().Select(x => (int)x!).ToList(), (bool)a["wholeSeason"]!);
                var hits = c["hits"]!.AsArray().Select((x, i) => ("s-" + (string)x![4]!, new RelayHit(Hash(i + 1), (string)x[0]!, (long)((double)x[1]! * (1L << 30)), (int)x[2]!, 0, (string)x[3]!, null, (string)x[4]!))).ToList();
                var picks = MissingDownloads.Choose(ask, series, hits, French(c));
                var packs = c["packs"]!.AsArray().Select(x => (string)x!).ToList();
                Assert(picks.Packs.Select(x => x.Entry.Hit.Name).SequenceEqual(packs), "Packs: " + string.Join(" | ", picks.Packs.Select(x => x.Entry.Hit.Name)));
                var episodes = c["episodes"]!.AsObject().ToDictionary(x => int.Parse(x.Key, System.Globalization.CultureInfo.InvariantCulture), x => (string)x.Value!);
                Assert(picks.Episodes.ToDictionary(x => x.Episode, x => x.Best.Entry.Hit.Name).OrderBy(x => x.Key).SequenceEqual(episodes.OrderBy(x => x.Key)),
                    "Episodes: " + string.Join(" | ", picks.Episodes.Select(x => $"{x.Episode}={x.Best.Entry.Hit.Name}")));
                Assert(picks.NotFound.SequenceEqual(c["notFound"]!.AsArray().Select(x => (int)x!)), "Not found: " + string.Join(", ", picks.NotFound));
                Assert(picks.Episodes.All(x => x.Others.All(o => o != x.Best) && x.Best.Search.StartsWith("s-", StringComparison.Ordinal)), "The others never the best; each with its search");
                return Task.CompletedTask;
            });
        }
        await Test("Télécharger les manquants : ce qui est cherché, les suites d'épisodes, les textes", () =>
        {
            foreach (var q in fixture["queries"]!.AsArray())
            {
                var s = q!["series"]!;
                var series = new MissingSeries((string)s["name"]!, (string?)s["originalTitle"], (int?)s["year"], (int)s["before"]!, (string?)s["query"]);
                var queries = MissingDownloads.Queries(series, (int)q["season"]!);
                Assert(queries.SequenceEqual(q["queries"]!.AsArray().Select(x => (string)x!)), "Queries: " + string.Join(" | ", queries));
            }
            foreach (var r in fixture["runs"]!.AsArray())
            {
                var runs = MissingDownloads.Runs(r![0]!.AsArray().Select(x => (int)x!));
                Assert(runs.SequenceEqual(r[1]!.AsArray().Select(x => ((int)x![0]!, (int)x[1]!))), "Runs: " + string.Join(", ", runs));
            }
            Assert(MissingDownloads.GetEpisodes(6, 9) == "Télécharger É6–9" && MissingDownloads.GetSeason(2) == "Télécharger la saison 2" && MissingDownloads.NotFound([9, 11, 12]) == "Rien trouvé pour É9, É11–12.", "Texts");
            Assert(MissingDownloads.Categories(true).SequenceEqual(["anime", "tv"]) && MissingDownloads.Categories(false).SequenceEqual(["tv"]), "Categories");
            Assert(MissingDownloads.Inside(@"C:\Users\Alex\Videos\MEDIAS\ANIME\Frieren", @"C:\Users\Alex\Videos\MEDIAS\ANIME\") && !MissingDownloads.Inside("/media/animes", "/media/anime")
                && !MissingDownloads.Inside("/media/anime", "/media/anime"), "A Windows server's paths read anywhere");
            Assert(MissingDownloads.Before([new MediaItem { Id = "a", ParentIndexNumber = 1, IndexNumber = 12 }, new MediaItem { Id = "b", ParentIndexNumber = 2, IndexNumber = 9 }], 3) == 21, "The episodes before a season");
            return Task.CompletedTask;
        });

        foreach (var node in fixture["packChoices"]!.AsArray())
        {
            var c = node!;
            await Test("Télécharger les manquants, trois choix de pack : " + (string)c["name"]!, () =>
            {
                var s = c["series"]!;
                var series = new MissingSeries((string)s["name"]!, (string?)s["originalTitle"], (int?)s["year"], (int)s["before"]!, (string?)s["query"]);
                var a = c["ask"]!;
                var ask = new MissingAsk((int)a["season"]!, a["episodes"]!.AsArray().Select(x => (int)x!).ToList(), (bool)a["wholeSeason"]!);
                var hits = c["hits"]!.AsArray().Select((x, i) => ("s-" + (string)x![4]!, new RelayHit(Hash(i + 1), (string)x[0]!, (long)((double)x[1]! * (1L << 30)), (int)x[2]!, 0, (string)x[3]!, null, (string)x[4]!))).ToList();
                var choices = MissingDownloads.PackChoices(MissingDownloads.Choose(ask, series, hits, French(c)).Packs, ask.Episodes.Count);
                var got = choices.Select(x => $"{x.Kind.ToString().ToLowerInvariant()} {x.Option.Entry.Hit.Name} {MissingDownloads.Doubtful(x.Option, ask.Episodes.Count).ToString().ToLowerInvariant()}").ToList();
                var wanted = c["choices"]!.AsArray().Select(x => $"{(string)x![0]!} {(string)x[1]!} {((bool)x[2]!).ToString().ToLowerInvariant()}").ToList();
                Assert(got.SequenceEqual(wanted), "Choices: " + string.Join(" | ", got));
                return Task.CompletedTask;
            });
        }
        await Test("Télécharger les manquants : trois choix de pack, ce qu'il couvre, quand chercher encore", () =>
        {
            RelayHit Hit(string name, double gib) => new(Hash(1), name, (long)(gib * (1L << 30)), 10, 0, "nyaa", null, "anime");
            MissingOption Pack(string name, double gib) { var hit = Hit(name, gib); var release = ReleaseRanking.Parse(name); return new("s", new RankedRelease(hit, release, 0, ReleaseRanking.Score(hit, release, french: true, "anime"))); }
            var one = Pack("JoJo.S02.1080p.WEB-DL.AV1-TRIX", 19);
            Assert(MissingDownloads.PackChoices([one], 48) is [{ Kind: MissingPackKind.Quality }], "One pack, one choice");
            Assert(MissingDownloads.PackChoices([one, Pack("JoJo.S02.1080p.WEB-DL.x265-BIG", 15)], 48).Count == 1, "Nothing at most 60 % of its size: one choice");
            Assert(MissingDownloads.Covers(Pack("JoJo.S02E01-E48.1080p.WEB-DL.AV1-TRIX", 19.2), 48) == "É1–48 · ≈ 410 Mo par épisode", MissingDownloads.Covers(Pack("JoJo.S02E01-E48.1080p.WEB-DL.AV1-TRIX", 19.2), 48));
            Assert(MissingDownloads.Covers(one, 48) == "Épisodes non dits dans le nom · ≈ 405 Mo chacun s’il a les 48", MissingDownloads.Covers(one, 48));
            Assert(MissingDownloads.Covers(Pack("JoJo.S02.1080p.WEB-DL.AV1-TRIX", 3), 48) == "Peut-être pas les 48 épisodes : ≈ 64 Mo chacun s’il les a", MissingDownloads.Covers(Pack("JoJo.S02.1080p.WEB-DL.AV1-TRIX", 3), 48));
            Assert(MissingDownloads.PackKindName(MissingPackKind.Balanced) == "Meilleur compromis", "Names");
            Assert(!MissingDownloads.SearchedEnough(new([one], [], [1, 2])) && MissingDownloads.SearchedEnough(new([one, one, one], [], [1, 2])) && MissingDownloads.SearchedEnough(new([], [], [])),
                "One or two packs: the wider search runs too");
            return Task.CompletedTask;
        });

        await Test("Télécharger les manquants : le menu reste dans la fenêtre (dessous, dessus, plus étroit, plus court)", () =>
        {
            // ogsas's case (2026-11-14): « Get season 2 » at the right of a 1640 × 520 page, the menu 466 wide went past the window.
            var button = new MenuFit.Box(1393, 170, 165, 46);
            var size = MenuFit.Size(1640, 520, button, 440);
            Assert(size.Width == 440 && size.MaxHeight == 520 - 12 - 216 - 8, "Room below: " + size);
            var place = MenuFit.At(1640, 520, button, 440, 250);
            Assert(place == new MenuFit.Place(1558 - 440, 224, false), "Right-aligned with its button, below it: " + place);
            // Too tall for below, fits above: above the button.
            place = MenuFit.At(1640, 520, button, 440, 300);
            Assert(!place.Above && place.Y == 520 - 12 - 300, "Below has 284, above 150: the larger side, moved up to stay inside: " + place);
            var low = new MenuFit.Box(40, 600, 165, 46);
            place = MenuFit.At(1640, 700, low, 440, 300);
            Assert(place == new MenuFit.Place(40, 600 - 8 - 300, true), "Above a button near the bottom, left-aligned: " + place);
            // A narrow window: the menu narrower, inside its margins.
            size = MenuFit.Size(400, 700, new MenuFit.Box(300, 100, 80, 40), 440);
            Assert(size.Width == 400 - 24, "Narrower: " + size);
            place = MenuFit.At(400, 700, new MenuFit.Box(300, 100, 80, 40), size.Width, 200);
            Assert(place.X == 12 && place.Y == 148, "Inside the margins: " + place);
            // A short window: never shorter than Shortest where there is room for it, and placed inside.
            size = MenuFit.Size(1000, 200, new MenuFit.Box(10, 80, 100, 40), 440);
            Assert(size.MaxHeight == 160, "Shortest: " + size);
            place = MenuFit.At(1000, 200, new MenuFit.Box(10, 80, 100, 40), 440, 160);
            Assert(place.Y == 200 - 12 - 160 && place.X == 12, "Moved inside: " + place);
            // A list in the middle of a menu gives way, so that the buttons under it stay in sight; never under a row and a half.
            Assert(MenuFit.List(600, 200, 252) == 252, "Room for the whole list");
            Assert(MenuFit.List(350, 200, 252) == 150, "The list takes what is left");
            Assert(MenuFit.List(160, 200, 252) == 112, "The shortest list");
            Assert(MenuFit.WithList(600, 232, 240) == 352, "No room beside its button: over it, whole");
            Assert(MenuFit.WithList(600, 400, 240) == 400 && MenuFit.WithList(300, 232, 240) == 276, "Room enough; never past the window");
            return Task.CompletedTask;
        });

        await Test("Télécharger les manquants : le relais range la demande dans la série, la garde jusqu'au rangement, la refuse à un Mira trop ancien", () =>
        {
            var now = DateTimeOffset.Parse("2026-11-13T12:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
            var relay = new TorLinkRelay(() => now);
            AgentReport Report(bool seasons = true, List<AgentSearchOutcome>? searches = null, List<AgentOutcome>? requests = null, List<RelayDownload>? downloads = null, List<RelayPlaced>? placed = null,
                List<string>? sorting = null) =>
                new("PC-SALON", true, null, downloads, placed, searches, requests, [], Seasons: seasons, Sorting: sorting);
            relay.Exchange("pc-1", Report(seasons: false));
            var (search, _) = relay.Search("Arcane S02", "tv");
            relay.Exchange("pc-1", Report(seasons: false));
            List<AgentHit> hits = [new(Hash(1), "Arcane.S02E06.1080p.WEB-DL-FLUX", 2L << 30, 120, 1, "1337x", Magnet(1), null), new(Hash(2), "Arcane.S02.1080p.WEB-DL-FLUX", 20L << 30, 300, 1, "1337x", Magnet(2), null)];
            relay.Exchange("pc-1", Report(seasons: false, searches: [new(search!, "done", hits, null)]));
            var one = new MissingPlace(SeriesId, 2, [6]);
            Assert(relay.Request(null, search, Hash(1), null, null, missing: one).Error == "Mira sur le PC serveur ne sait pas encore ranger un épisode manquant : mets-le à jour.", "An older Mira would place it by its name");
            relay.Exchange("pc-1", Report());
            Assert(relay.Status().Agent is { Seasons: true }, "The agent says it can");
            Assert(relay.Request(null, search, Hash(1), null, null, missing: new MissingPlace("not-an-id", 2, [6])).Error == "Demande inconnue." && relay.Request(null, search, Hash(1), null, null, missing: new MissingPlace(SeriesId, 0, [6])).Error == "Demande inconnue."
                && relay.Request(Magnet(1), null, null, null, null, missing: one).Error == "Demande inconnue.", "Only a result of a search, for a series and a season");
            var (episode, _) = relay.Request(null, search, Hash(1), null, null, missing: one);
            var (season, _) = relay.Request(null, search, Hash(2), null, null, missing: new MissingPlace("01234567-89ab-cdef-0123-456789ABCDEF", 2, []));
            Assert(relay.Status().Missing is [{ Episodes: [6], State: "waiting", Name: "Arcane.S02E06.1080p.WEB-DL-FLUX" }, { SeriesId: SeriesId, Episodes: [], Size: 20L << 30 }], "Listed with its series, the season's id cleaned");
            var work = relay.Exchange("pc-1", Report());
            Assert(work.Requests.Select(x => x.Place).SequenceEqual([new FollowPlace("", 2, 6, SeriesId), new FollowPlace("", 2, 0, SeriesId)]), "The agent gets the series and the episode, 0 for a whole season");
            relay.Exchange("pc-1", Report(requests: [new(episode!, "sent", null), new(season!, "failed", "TorLink n’a pas répondu.")]));
            relay.Exchange("pc-1", Report(downloads: [new(Hash(1), "Arcane", "downloading", 40, 1 << 20, 3, 2L << 30, 800L << 20, 600)]));
            var status = relay.Status();
            Assert(status.Requests.All(x => x.Id != episode) && status.Missing is [{ Id: var kept, State: "sent" }, { State: "failed", Error: "TorLink n’a pas répondu." }] && kept == episode, "Kept beyond the request");

            // What the tile shows: the season's pill counts both, the failed one only once none is under way.
            var progress = MissingDownloads.Progress(status, SeriesId, 2, [6]);
            Assert(progress is { Stage: MissingStage.Downloading, Percent: 40 } && progress.Line == "40 % · encore 10 min", $"Downloading: {progress}");
            Assert(MissingDownloads.Progress(status, SeriesId, 2, [7]) is { Stage: MissingStage.Failed, Line: "TorLink n’a pas répondu." }, "Only the season's pack covers E7: failed");
            Assert(MissingDownloads.Progress(status, SeriesId, 1, [6]) is null && MissingDownloads.Progress(status, "ffffffffffffffffffffffffffffffff", 2, [6]) is null, "Another season, another series");

            relay.Exchange("pc-1", Report(downloads: [new(Hash(1), "Arcane", "seeding", 100, 0, 3, 2L << 30, 2L << 30)]));
            Assert(MissingDownloads.Progress(relay.Status(), SeriesId, 2, [6]) is { Stage: MissingStage.Adding, Title: "Rangement dans ta bibliothèque…" }, "Finished: being placed");
            // TorLink moves it to its history, Mira waits for its files, then places it: never the button again meanwhile.
            relay.Exchange("pc-1", Report());
            Assert(relay.Status().Missing!.Single(x => x.Id == episode) is { Finished: true, Listed: true } && MissingDownloads.Progress(relay.Status(), SeriesId, 2, [6]) is { Stage: MissingStage.Adding }, "Gone from TorLink once finished: still being placed");
            now = now.AddMinutes(5);
            relay.Exchange("pc-1", Report(sorting: [Hash(1)]));
            Assert(MissingDownloads.Progress(relay.Status(), SeriesId, 2, [6]) is { Stage: MissingStage.Adding }, "Mira places it");
            relay.Exchange("pc-1", Report(downloads: [new(Hash(1), "Arcane", "seeding", 100, 0, 3, 2L << 30, 2L << 30)], placed: [new(Hash(1), "Arcane · S02E06", "Rangé", null, true)]));
            var placedAt = now;
            var filed = MissingDownloads.Progress(relay.Status(), SeriesId, 2, [6], now.AddMinutes(1));
            Assert(filed is { Stage: MissingStage.Placed, Title: "Rangement dans ta bibliothèque…", Rescan: false } && filed.Line == "Rangé. Jellyfin l’ajoute à la série…", $"Placed: Jellyfin adds it ({filed})");
            Assert(MissingDownloads.Progress(relay.Status(), SeriesId, 2, [6], now.AddMinutes(4)) is { Stage: MissingStage.Placed, Rescan: true, Line: "Jellyfin ne l’a pas encore ajouté à la série." }, "Placed long ago and still missing: a scan offered");
            Assert(MissingDownloads.Pill(filed!) == "", "The pill can't tell whether Jellyfin has it already");
            now = now.AddMinutes(20);
            relay.Exchange("pc-1", Report(downloads: [new(Hash(1), "Arcane", "seeding", 100, 0, 3, 2L << 30, 2L << 30)]));
            Assert(relay.Status().Missing is [{ PlacedAt: var at }] && at == placedAt && MissingDownloads.Progress(relay.Status(), SeriesId, 2, [6]) is { Stage: MissingStage.Placed },
                "Placed, kept while Jellyfin may not list it yet, even once the agent no longer lists it");
            now = now.AddDays(1);
            relay.Exchange("pc-1", Report());
            Assert(relay.Status().Missing is [], "Forgotten a day after placed, and after failed");

            Assert(MissingDownloads.Arrived([new MediaItem { Id = "a" }], [new MediaItem { Id = "A" }, new MediaItem { Id = "b" }]) && !MissingDownloads.Arrived([new MediaItem { Id = "a" }, new MediaItem { Id = "b" }], [new MediaItem { Id = "a" }]),
                "A new episode in Jellyfin: the page shows it");
            Assert(MissingDownloads.LookAgain(TimeSpan.FromMinutes(1)) == TimeSpan.FromSeconds(10) && MissingDownloads.LookAgain(TimeSpan.FromMinutes(6)) == TimeSpan.FromMinutes(1), "Often at first, then once a minute");

            // Cancelled in TorLink after it listed it: forgotten, the button comes back.
            var (again, _) = relay.Search("Arcane S02", "tv");
            relay.Exchange("pc-1", Report());
            relay.Exchange("pc-1", Report(searches: [new(again!, "done", [new(Hash(3), "Arcane.S02E07.1080p.WEB-DL-FLUX", 2L << 30, 120, 1, "1337x", Magnet(3), null)], null)]));
            var (seven, _) = relay.Request(null, again, Hash(3), null, null, missing: new MissingPlace(SeriesId, 2, [7]));
            relay.Exchange("pc-1", Report());
            relay.Exchange("pc-1", Report(requests: [new(seven!, "sent", null)], downloads: [new(Hash(3), "Arcane", "downloading", 5, 0, 0)]));
            Assert(relay.Status().Missing is [{ State: "sent" }], "Under way");
            relay.Exchange("pc-1", Report());
            Assert(relay.Status().Missing is [{ Listed: true, Finished: false }], "Gone from TorLink's list before it finished: a minute's grace");
            now = now.AddMinutes(2);
            relay.Exchange("pc-1", Report());
            Assert(relay.Status().Missing is [], "Gone from TorLink's list: forgotten");

            // « Already in the library », then that episode deleted: the agent lists it no more, the button comes back at once.
            var (more, _) = relay.Search("Arcane S02", "tv");
            relay.Exchange("pc-1", Report());
            relay.Exchange("pc-1", Report(searches: [new(more!, "done", [new(Hash(4), "Arcane.S02E08.1080p.WEB-DL-FLUX", 2L << 30, 120, 1, "1337x", Magnet(4), null)], null)]));
            var (eight, _) = relay.Request(null, more, Hash(4), null, null, missing: new MissingPlace(SeriesId, 2, [8]));
            relay.Exchange("pc-1", Report());
            relay.Exchange("pc-1", Report(requests: [new(eight!, "sent", null)], placed: [new(Hash(4), "Arcane · S02E08", "déjà dans la bibliothèque", null, false)]));
            Assert(MissingDownloads.Progress(relay.Status(), SeriesId, 2, [8]) is { Stage: MissingStage.Failed }, "Already in the library: said");
            relay.Exchange("pc-1", Report(sorting: [Hash(4)]));
            Assert(MissingDownloads.Progress(relay.Status(), SeriesId, 2, [8]) is { Stage: MissingStage.Adding }, "Placed again: under way");
            relay.Exchange("pc-1", Report());
            Assert(relay.Status().Missing is [], "Deleted since: forgotten, never « Adding to your library »");
            return Task.CompletedTask;
        });

        await Test("Télécharger les manquants : tout est reçu, les morceaux encore vérifiés : la fiche le dit, sans repartir de zéro sous « Téléchargement »", () =>
        {
            RelayMissing Asked(string id, int episode) => new(id, SeriesId, 2, [episode], "Arcane", 2L << 30, id, "sent", null, DateTimeOffset.UnixEpoch);
            RelayDownload Down(string id, int progress, long speed, long? eta = null, int? share = null) => new(id, "Arcane", "downloading", progress, speed, 3, 2L << 30, 1L << 30, eta, Checked: share);
            MissingProgress? Said(params RelayDownload[] downloads) =>
                MissingDownloads.Progress(new RelayStatus(null, [], [], [.. downloads], [], Missing: [Asked("aa", 6), Asked("bb", 7)]), SeriesId, 2, null);

            var both = Said(Down("aa", 100, 0, 3900, 30), Down("bb", 100, 0, 600, 60));
            Assert(both is { Stage: MissingStage.Downloading, Percent: 45, Checking: true, Title: "Vérification sur le PC de Jellyfin" } && both.Line == "45 % · encore 1 h 05", $"Both being checked: {both}");
            Assert(MissingDownloads.Pill(both!) == "vérifié à 45 %", "The pill says which percent: " + MissingDownloads.Pill(both!));
            // One still coming: what came of both, the time of the one that comes.
            var one = Said(Down("aa", 100, 0, 3900, 4), Down("bb", 50, 1 << 20, 600));
            Assert(one is { Stage: MissingStage.Downloading, Percent: 75, Checking: false, Title: "Téléchargement sur le PC de Jellyfin" } && one.Line == "75 % · encore 10 min", $"One still coming: {one}");
            Assert(MissingDownloads.Pill(one!) == "75 %", "The pill of a download: " + MissingDownloads.Pill(one!));
            // An older Mira on Jellyfin's PC doesn't say how far.
            var older = Said(Down("aa", 100, 0), Down("bb", 100, 0));
            Assert(older is { Percent: 100, Checking: true, Title: "Vérification sur le PC de Jellyfin", Line: "100 %" } && MissingDownloads.Pill(older) == "vérification", $"Share unknown: {older}");
            return Task.CompletedTask;
        });

        await Test("Télécharger les manquants : un pack de saison rangé dans la série, chaque fichier sous son numéro", async () =>
        {
            var dir = Path.Combine(testRoot, "missing-downloads"); var state = new TorLinkState(Path.Combine(dir, "config"), Path.Combine(dir, "data"));
            var downloads = Path.Combine(dir, "downloads"); var shows = Path.Combine(dir, "SERIES"); var series = Path.Combine(shows, "Arcane (2021)", "Season 01");
            foreach (var folder in new[] { state.ConfigDirectory, state.DataDirectory, downloads, series }) Directory.CreateDirectory(folder);
            File.WriteAllText(state.ConfigFile, JsonSerializer.Serialize(new { downloadDir = downloads }));
            var importer = new TorLinkImporter(Path.Combine(dir, "profile"));
            var at = importer.Baseline.AddSeconds(5).ToUnixTimeMilliseconds();
            const string Pack = "Arcane.League.of.Legends.S02.1080p.NF.WEB-DL.DDP5.1.H.264-FLUX";
            File.WriteAllText(state.HistoryFile, JsonSerializer.Serialize(new[] { new { id = Hash(5), name = Pack, source = "1337x", sizeBytes = 30, dir = downloads, completedAt = at } }));
            var folder2 = Path.Combine(downloads, Pack); Directory.CreateDirectory(folder2);
            foreach (var e in new[] { 1, 2, 3 }) File.WriteAllBytes(Path.Combine(folder2, $"Arcane.League.of.Legends.S02E0{e}.1080p.NF.WEB-DL.DDP5.1.H.264-FLUX.mkv"), new byte[10]);
            importer.Expect(Hash(5), new ImportTarget(shows, "Arcane (2021)", MediaKind.Series, 2, 0));
            await importer.ProcessAsync(state, new MediaLibraries(null, null, null), ImportMode.KeepSeeding, automatic: false);
            var placed = Directory.EnumerateFiles(shows, "*", SearchOption.AllDirectories).Select(x => Path.GetRelativePath(shows, x).Replace('\\', '/')).Order().ToList();
            Assert(importer.Find(Hash(5)) is { State: TorLinkImportState.Imported } && placed.SequenceEqual(["Arcane (2021)/Season 02/Arcane (2021) - S02E01.mkv", "Arcane (2021)/Season 02/Arcane (2021) - S02E02.mkv", "Arcane (2021)/Season 02/Arcane (2021) - S02E03.mkv"]),
                "Placed: " + string.Join(", ", placed));
        });
    }

    private static JsonNode Fixture()
    {
        var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
        return JsonNode.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "missing.json")))!;
    }
}
