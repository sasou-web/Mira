using System.IO;
using System.Text.Json;
using Mira.Core;
using Mira.Core.TorLink;
using Mira.Jellyfin;
using static TestSupport;

/// <summary>
/// « Suivre une série »: which results are the next episodes of a series (SeriesFollowing), where they go once
/// downloaded (MediaPlanner, TorLinkImporter), and the series the relay keeps and hands to the agent (TorLinkRelay).
/// </summary>
internal static class SeriesFollowingTests
{
    private const string SeriesId = "0123456789abcdef0123456789abcdef";
    private const long Gib = 1L << 30;
    private static string Hash(int n) => n.ToString("x40");
    private static string Magnet(int n) => $"magnet:?xt=urn:btih:{Hash(n)}";
    private static (string, AgentHit) Hit(int n, string name, double gib = 1.4, int seeders = 50, string source = "nyaa", string category = "anime") =>
        (category, new AgentHit(Hash(n), name, (long)(gib * Gib), seeders, 1, source, Magnet(n), null));
    private static List<FollowEpisode> Episodes(int season, int from, int to) => Enumerable.Range(from, to - from + 1).Select(e => new FollowEpisode(season, e)).ToList();
    private static WorkFollow Work(List<string>? names = null, FollowEpisode? latest = null, List<FollowEpisode>? taken = null, List<string>? refused = null, string? query = null) =>
        new("f1", SeriesId, "Frieren", query, null, names, latest, taken, refused, null);

    public static async Task RunAsync(TestRun run)
    {
        var Test = run.Test;
        var testRoot = run.Root;
        await Test("Suivre une série : l'épisode suivant, sous un nom de la série, dans la bonne saison, jamais un pack", () =>
        {
            // Frieren: 28 episodes, then a second season that fansubs number from the first episode of the series.
            var frieren = new FollowedSeries("Frieren: Beyond Journey's End", "葬送のフリーレン", 2023, [.. Episodes(1, 1, 28), .. Episodes(2, 1, 2)]);
            var hits = new List<(string, AgentHit)>
            {
                Hit(1, "[SubsPlease] Sousou no Frieren - 31 (1080p) [A1B2C3D4].mkv", seeders: 0, source: "subsplease"),
                Hit(2, "[Erai-raws] Sousou no Frieren - 31 [1080p][Multiple Subtitle].mkv"),
                Hit(3, "[SubsPlease] Sousou no Frieren - 32 (1080p) [A1B2C3D5].mkv", seeders: 0, source: "subsplease"),
                Hit(4, "[SubsPlease] Sousou no Frieren - 02 (1080p) [A1B2C3D6].mkv", seeders: 0, source: "subsplease"),
                Hit(5, "[Judas] Sousou no Frieren (Season 02) [1080p][HEVC x265 10bit][Multi-Subs] (Batch)", 12),
                Hit(6, "Sousou no Frieren S02E03 1080p WEB-DL MULTI x264-GRP", 1.5, category: "tv"),
                Hit(7, "[SubsPlease] Some Other Show - 05 (1080p) [A1B2C3D7].mkv"),
                Hit(8, "[SubsPlease] Sousou no Frieren - 33 (1080p) [A1B2C3D8].mkv", 30, source: "subsplease"),
                Hit(1, "[SubsPlease] Sousou no Frieren - 31 (1080p) [A1B2C3D4].mkv", seeders: 0, source: "subsplease", category: "tv"),
            };
            var check = SeriesFollowing.Choose(Work(["Sousou no Frieren"]), frieren, [], hits, new FollowRelease("SubsPlease", [], 1080), french: true);
            Assert(check.Picks.Select(x => (x.Season, x.Episode, x.Magnet)).SequenceEqual([(2, 3, Magnet(1)), (2, 4, Magnet(3))]), "Picks: " + string.Join(", ", check.Picks.Select(x => $"S{x.Season}E{x.Episode} {x.Name}")));
            Assert(check.Note == new FollowNote("found", "S02E03, S02E04") && check.Latest == new FollowEpisode(2, 2) && check.Names.SequenceEqual(["Sousou no Frieren"]), $"Note {check.Note}, latest {check.Latest}, names {string.Join(" / ", check.Names)}");
            Assert(check.Picks[0] is { Group: "SubsPlease", Resolution: 1080, Source: "subsplease" } && check.Picks[0].Languages!.Count == 0, "What the release was, for the next one");
            // Without the group taken before: the ranking, then those sharing it most.
            var any = SeriesFollowing.Choose(Work(["Sousou no Frieren"]), frieren, [], hits, null, french: true);
            Assert(any.Picks[0].Magnet == Magnet(6), "Best release without a previous one: " + any.Picks[0].Name);
            // A name Jellyfin does not know: nothing, until the name searched or a release gives it.
            Assert(SeriesFollowing.Choose(Work(), frieren, [], hits, null, french: true) is { Picks.Count: 0, Note.Kind: "unknown" }, "Unknown name");
            var learned = SeriesFollowing.Choose(Work(), frieren, [], [Hit(9, "[Judas] Frieren: Beyond Journey's End (Sousou no Frieren) - S02E03 [1080p][HEVC x265 10bit][Multi-Subs]")], null, french: true);
            Assert(learned.Picks.Count == 1 && learned.Names.SequenceEqual(["Sousou no Frieren"]), "The other name of a release is learned: " + string.Join(", ", learned.Names));
            Assert(SeriesFollowing.Choose(Work(), frieren, ["Sousou no Frieren"], hits, null, french: true).Picks.Count == 2 && SeriesFollowing.Choose(Work(query: "Sousou no Frieren"), frieren, [], hits, null, french: true).Picks.Count == 2, "Names known on the PC, or searched");
            // A tag before the other name (« (READNFO, VOSTFR, …) » of Tsundere-Raws) is never learned, nor searched; one learned before is forgotten.
            var returner = new FollowedSeries("A Returner's Magic Should Be Special", null, 2023, Episodes(2, 1, 5));
            var tagged = SeriesFollowing.Choose(Work(["READNFO"]), returner, [], [Hit(17, "A Returners Magic Should Be Special S02E06 REPACK SUBFRENCH 1080p CR WEB-DL AAC2.0 x264-Tsundere-Raws (READNFO, VOSTFR, Kikansha no Mahou wa Tokubetsu desu 2nd Season, Gwihwanja ui Mabeop eun Teukbyeol haeya Hamnida)")], null, french: true);
            Assert(tagged.Picks.Count == 1 && tagged.Names.SequenceEqual(["Kikansha no Mahou wa Tokubetsu desu"]) && SeriesFollowing.Queries(null, "Show", "READNFO").SequenceEqual(["Show"]),
                "Learned: " + string.Join(", ", tagged.Names));

            // Both numbers possible: « - 9 » after S02E03 with five episodes in season 1 is S02E09 or S02E04; TheTVDB says which is out.
            var short1 = new FollowedSeries("Frieren: Beyond Journey's End", null, 2023, [.. Episodes(1, 1, 5), .. Episodes(2, 1, 3)]);
            var nine = new List<(string, AgentHit)> { Hit(1, "[SubsPlease] Sousou no Frieren - 09 (1080p) [A1B2C3D4].mkv", seeders: 0, source: "subsplease") };
            Assert(SeriesFollowing.Choose(Work(["Sousou no Frieren"]), short1, [], nine, null, french: true).Picks.Count == 0, "Two readings, nothing known: left alone");
            Assert(SeriesFollowing.Choose(Work(["Sousou no Frieren"]), short1, [], nine, null, french: true, expected: new HashSet<FollowEpisode> { new(2, 4) }).Picks.Single() is { Season: 2, Episode: 4 }, "TheTVDB says S02E04 is out");

            // Taken and refused releases, episodes taken since, the latest of the library never going back.
            var after = SeriesFollowing.Choose(Work(["Sousou no Frieren"], taken: [new(2, 3)], refused: [Hash(3)]), frieren, [], hits, null, french: true);
            Assert(after.Picks.Count == 0 && after.Note == new FollowNote("held", "S02E05", "size"), $"Taken and refused: {after.Note}");
            var deleted = new FollowedSeries(frieren.Name, null, 2023, Episodes(2, 1, 2));
            Assert(SeriesFollowing.Choose(Work(["Sousou no Frieren"], latest: new(2, 4)), deleted, [], [Hit(10, "[SubsPlease] Sousou no Frieren - 03 (1080p) [AB].mkv")], null, french: true) is { Picks.Count: 0, Note: { Kind: "nothing", Episode: "S02E04" }, Latest: { Season: 2, Episode: 2 } },
                "An episode watched and deleted is not new");

            // In its season, or the first ones of the next; never a jump, an ambiguous number, a pack, a year far off.
            var show = new FollowedSeries("The Bear", null, 2022, Episodes(1, 1, 12));
            var bear = SeriesFollowing.Choose(Work(), show, [], [
                Hit(11, "The.Bear.S01E13.1080p.WEB.h264-ETHEL", category: "tv"), Hit(12, "The.Bear.S02E01.1080p.WEB.h264-ETHEL", category: "tv"),
                Hit(13, "The.Bear.S03E01.1080p.WEB.h264-ETHEL", category: "tv"), Hit(14, "The.Bear.S01E30.1080p.WEB.h264-ETHEL", category: "tv"),
                Hit(15, "The.Bear.S02.COMPLETE.1080p.WEB.h264-ETHEL", 9, category: "tv"), Hit(16, "The.Bear.S01E13-E14.1080p.WEB.h264-ETHEL", 3, category: "tv"),
                Hit(17, "The.Bear.1985.S02E02.1080p.WEB.h264-ETHEL", category: "tv"), Hit(18, "The.Bear.S02E02.1080p.CAM.h264-ETHEL", category: "tv")], null, french: true);
            Assert(bear.Picks.Select(x => (x.Season, x.Episode)).SequenceEqual([(1, 13), (2, 1)]), "The Bear: " + string.Join(", ", bear.Picks.Select(x => x.Name)));
            var packs = SeriesFollowing.Choose(Work(), show, [], [Hit(15, "The.Bear.S02.COMPLETE.1080p.WEB.h264-ETHEL", 9, category: "tv"), Hit(16, "The.Bear.S01E13-E14.1080p.WEB.h264-ETHEL", 3, category: "tv")], null, french: true);
            Assert(packs.Picks.Count == 0 && packs.Note == new FollowNote("held", "S01E13-E14", "pack"), $"Packs only: {packs.Note}");
            var split = new FollowedSeries("Show", null, null, [.. Episodes(1, 1, 5), .. Episodes(2, 1, 2)]);
            Assert(SeriesFollowing.Choose(Work(), split, [], [Hit(19, "[Group] Show - 08 (1080p).mkv")], null, french: true).Picks.Count == 0, "S02E08 or S02E03: not chosen");
            Assert(SeriesFollowing.Choose(Work(), split, [], [Hit(19, "[Group] Show - 16 (1080p).mkv")], null, french: true).Picks.Single() is { Season: 2, Episode: 11 }, "Only S02E11 fits");
            // Twelve episodes in season 1, and a fansub that numbers season 2 on from 13: the results also list the
            // episodes the library has (« - 13 » is S02E01), never taken again as S02E13 (nor every later one with them).
            var cour = new FollowedSeries("Show", null, null, [.. Episodes(1, 1, 12), .. Episodes(2, 1, 5)]);
            var weekly = Enumerable.Range(13, 6).Select(e => Hit(60 + e, $"[SubsPlease] Show - {e} (1080p) [ABCD00{e}].mkv", seeders: 0, source: "subsplease")).ToList();
            var next = SeriesFollowing.Choose(Work(), cour, [], weekly, null, french: true);
            Assert(next.Picks.Select(x => (x.Season, x.Episode, x.Magnet)).SequenceEqual([(2, 6, Magnet(78))]), "Season 2 numbered on: " + string.Join(", ", next.Picks.Select(x => $"S{x.Season}E{x.Episode} {x.Name}")));
            Assert(SeriesFollowing.Choose(Work(taken: [new(2, 6)]), cour, [], [.. weekly, Hit(79, "[SubsPlease] Show - 19 (1080p) [ABCD0019].mkv", seeders: 0, source: "subsplease")], null, french: true).Picks.Single() is { Season: 2, Episode: 7 },
                "The one taken before, then the next");
            // « Show Season 2 - 13 »: season 2 said in words, its episode 13 (never episode 1 numbered on), and its first one.
            var second = new FollowedSeries("Show", null, null, [.. Episodes(1, 1, 12), .. Episodes(2, 1, 12)]);
            Assert(SeriesFollowing.Choose(Work(), second, [], [Hit(80, "[Erai-raws] Show Season 2 - 13 [1080p].mkv")], null, french: true).Picks.Single() is { Season: 2, Episode: 13 }, "Season 2 in words, episode 13");
            Assert(SeriesFollowing.Choose(Work(), new FollowedSeries("Show", null, null, Episodes(1, 1, 12)), [], [Hit(81, "[Erai-raws] Show Season 2 - 01 [1080p].mkv")], null, french: true).Picks.Single() is { Season: 2, Episode: 1 },
                "Season 2 in words, its first episode");
            Assert(SeriesFollowing.Choose(Work(), show, [], Enumerable.Range(13, 9).Select(e => Hit(20 + e, $"The.Bear.S01E{e}.1080p.WEB.h264-ETHEL", category: "tv")).ToList(), null, french: true).Picks.Count == SeriesFollowing.MaxPicks, "A few at a time");

            // The same language as before, the sources, the size.
            var dub = new[] { Hit(43, "The.Bear.S01E13.FRENCH.1080p.WEB.h264-FW", seeders: 400, category: "tv"), Hit(44, "The.Bear.S01E13.720p.WEB.h264-ETHEL", category: "tv") };
            Assert(SeriesFollowing.Choose(Work(), show, [], dub, null, french: false).Picks.Single().Name == dub[1].Item2.Name && SeriesFollowing.Choose(Work(), show, [], dub, null, french: true).Picks.Single().Name == dub[0].Item2.Name, "A French dub last for tracks in another language");
            // A dub alone in a language not listened in is never taken by itself, the first time included; the person's own is.
            var hindi = new[] { Hit(45, "The.Bear.S01E13.1080p.BluRay.Hindi.Dubbed.x264", seeders: 40, category: "tv") }; var both = new[] { hindi[0], Hit(46, "The.Bear.S01E13.1080p.WEB.h264-ETHEL", category: "tv") };
            Assert(SeriesFollowing.Choose(Work(), show, [], hindi, null, french: false) is { Picks.Count: 0, Note: { Kind: "held", Reason: "language" } } && SeriesFollowing.Choose(Work(), show, [], both, null, french: false).Picks.Single().Name == both[1].Item2.Name
                && SeriesFollowing.Choose(Work(), show, [], hindi, null, french: false, spoken: ["hi", "en"]).Picks.Count == 1 && SeriesFollowing.Choose(Work(), show, [], hindi, new FollowRelease(null, ["HINDI"], null), french: false).Picks.Count == 1, "A Hindi dub alone");
            var french = SeriesFollowing.Choose(Work(), show, [], [Hit(40, "The.Bear.S01E13.FRENCH.1080p.WEB.h264-FW", category: "tv")], new FollowRelease(null, ["VOSTFR"], null), french: true);
            Assert(french.Picks.Count == 0 && french.Note == new FollowNote("held", "S01E13", "language"), $"Language: {french.Note}");
            Assert(SeriesFollowing.Choose(Work(), show, [], [Hit(41, "The.Bear.S01E13.1080p.WEB.h264-ETHEL", seeders: 1, category: "tv")], null, french: true).Note == new FollowNote("held", "S01E13", "health"), "Too few sources");
            Assert(SeriesFollowing.Choose(Work(), show, [], [Hit(42, "The.Bear.S01E13.2160p.REMUX-X", 30, category: "tv")], null, french: true).Note == new FollowNote("held", "S01E13", "size"), "Over 25 GB");
            string[] vo = [], multi = ["MULTI"], vf = ["VFF"], st = ["VOSTFR"];
            Assert(SeriesFollowing.SameLanguage(vf, null) && SeriesFollowing.SameLanguage(multi, vo) && !SeriesFollowing.SameLanguage(vf, vo) && SeriesFollowing.SameLanguage(st, vo)
                && !SeriesFollowing.SameLanguage(vf, multi) && SeriesFollowing.SameLanguage(["VF"], vf) && !SeriesFollowing.SameLanguage(vo, st) && SeriesFollowing.SameLanguage(multi, st), "Languages");

            // What is searched, what the library has.
            Assert(SeriesFollowing.Queries(null, "Doctor Who (2005)", "Doctor Who").SequenceEqual(["Doctor Who"]) && SeriesFollowing.Queries(" -Frieren ", "x", "y").SequenceEqual(["Frieren"])
                && SeriesFollowing.Queries(null, "Frieren: Beyond Journey's End", "Sousou No Frieren").SequenceEqual(["Sousou No Frieren", "Frieren: Beyond Journey's End"]), "Queries");
            Assert(SeriesFollowing.Categories("anime").SequenceEqual(["anime", "tv"]) && SeriesFollowing.Categories("tv").SequenceEqual(["tv"]), "Categories");
            var owned = SeriesFollowing.Owned([new MediaItem { ParentIndexNumber = 1, IndexNumber = 1, IndexNumberEnd = 2 }, new MediaItem { ParentIndexNumber = 0, IndexNumber = 1 }, new MediaItem { ParentIndexNumber = 1, IndexNumber = 3 }, new MediaItem { ParentIndexNumber = 1 }]);
            Assert(owned.SequenceEqual(Episodes(1, 1, 3)) && SeriesFollowing.Latest(owned) == new FollowEpisode(1, 3) && SeriesFollowing.Label(new(1, 3)) == "S01E03", "Owned episodes, double ones counted, never specials");
            return Task.CompletedTask;
        });

        await Test("Suivre une série : un nom à article élidé (« L'Amie prodigieuse ») se reconnaît dans les noms de ses sorties (« L.Amie.Prodigieuse.S04E01 ») ; un nom cherché tapé autrement reste cherché", () =>
        {
            var friend = new FollowedSeries("L'Amie prodigieuse", "L'amica geniale", 2018, Episodes(3, 1, 8));
            var check = SeriesFollowing.Choose(Work(), friend, [], [Hit(30, "L.Amie.Prodigieuse.S04E01.FRENCH.1080p.WEB.H264-GRP", source: "1337x", category: "tv")], null, french: true);
            Assert(check.Picks.Select(x => (x.Season, x.Episode)).SequenceEqual([(4, 1)]) && check.Note == new FollowNote("found", "S04E01"), $"Picks {check.Picks.Count}, note {check.Note}");
            Assert(SeriesFollowing.ChosenQuery("L Amie Prodigieuse", "L'Amie prodigieuse") == "L Amie Prodigieuse" && SeriesFollowing.ChosenQuery("  l'amie   PRODIGIEUSE ", "L'Amie prodigieuse") is null
                && SeriesFollowing.ChosenQuery(" ", "L'Amie prodigieuse") is null, "A search name typed another way is kept, the series' own is not");
            return Task.CompletedTask;
        });
        await Test("Suivre une série : une sortie sans saison compte depuis le début de la série, jamais un épisode déjà là ni une saison décalée", () =>
        {
            string Said(FollowCheck x) => string.Join(", ", x.Picks.Select(p => $"{SeriesFollowing.Label(new(p.Season, p.Episode))} <- {p.Name}")) + $" ({x.Note})";
            (string, AgentHit) Sub(string title, int number) => Hit(1000 + number, $"[SubsPlease] {title} - {number:00} (1080p) [ABCD{number:0000}].mkv", seeders: 0, source: "subsplease");
            static List<(int, int)> Numbers(FollowCheck x) => [.. x.Picks.Select(p => (p.Season, p.Episode))];

            // Season 1's own releases come with the results: « - 03 » is S01E03, never the S02E03 to come next week.
            var frieren = new FollowedSeries("Frieren: Beyond Journey's End", null, 2023, [.. Episodes(1, 1, 28), .. Episodes(2, 1, 2)]);
            var first = Enumerable.Range(1, 30).Select(n => Sub("Sousou no Frieren", n)).ToList();
            foreach (var expected in new HashSet<FollowEpisode>?[] { null, [], [new(2, 3)] })
                Assert(SeriesFollowing.Choose(Work(["Sousou no Frieren"]), frieren, [], first, null, french: false, expected) is { Picks.Count: 0, Note: { Kind: "nothing", Episode: "S02E02" } } none, "Season 1's releases taken for season 2");
            Assert(Numbers(SeriesFollowing.Choose(Work(["Sousou no Frieren"]), frieren, [], [.. first, Sub("Sousou no Frieren", 31)], null, french: false)).SequenceEqual([(2, 3)]), "The next one, numbered on");

            // Seasons of 24 and 23 episodes: « - 48 » is S03E01 once TheTVDB says it is out, never S02E24, and « - 49 » the one after.
            List<FollowEpisode> two = [.. Episodes(1, 1, 24), .. Episodes(2, 1, 23)], third = Episodes(3, 1, 12);
            var jujutsu = new FollowedSeries("Jujutsu Kaisen", null, 2020, two);
            var hits = new List<(string, AgentHit)> { Sub("Jujutsu Kaisen", 47), Sub("Jujutsu Kaisen", 48) };
            var opening = SeriesFollowing.Choose(Work(latest: new(2, 23)), jujutsu, [], hits, null, french: false, new HashSet<FollowEpisode> { new(3, 1) }, listed: third);
            Assert(Numbers(opening).SequenceEqual([(3, 1)]), "First of season 3: " + Said(opening));
            Assert(Numbers(SeriesFollowing.Choose(Work(latest: new(2, 23)), jujutsu, [], hits, null, french: false, new HashSet<FollowEpisode>(), listed: third)).SequenceEqual([(2, 24)]),
                "Season 3 only announced: season 2 has one more episode than TheTVDB says");
            // Taken as S02E24 before TheTVDB listed season 3, since renamed: the weeks after aren't shifted by it.
            hits.Add(Sub("Jujutsu Kaisen", 49)); hits.Add(Sub("Jujutsu Kaisen", 50));
            var after = SeriesFollowing.Choose(Work(latest: new(3, 1), taken: [new(2, 24)]), jujutsu with { Owned = [.. two, new(3, 1)] }, [], hits, null, french: false, new HashSet<FollowEpisode> { new(3, 2), new(3, 3) }, listed: Episodes(3, 2, 12));
            Assert(Numbers(after).SequenceEqual([(3, 2), (3, 3)]) && after.Picks[0].Name.Contains("- 49"), "Season 3 numbered on: " + Said(after));
            Assert(SeriesFollowing.Choose(Work(latest: new(2, 23), taken: [new(2, 24)]), jujutsu, [], [Sub("Jujutsu Kaisen", 48)], null, french: false, new HashSet<FollowEpisode> { new(3, 1) }, listed: third).Picks.Count == 0,
                "Still on its way, never taken twice");

            // Season 1 not in the library: its length comes from TheTVDB, « - 13 » to « - 17 » are here (S02E01 to S02E05).
            var alone = new FollowedSeries("Show", null, null, Episodes(2, 1, 5)); var weekly = Enumerable.Range(13, 6).Select(n => Sub("Show", n)).ToList();
            var next = SeriesFollowing.Choose(Work(), alone, [], weekly, null, french: false, new HashSet<FollowEpisode> { new(1, 12), new(2, 6) }, listed: [.. Episodes(1, 1, 12), .. Episodes(2, 6, 12)]);
            Assert(Numbers(next).SequenceEqual([(2, 6)]) && next.Picks[0].Name.Contains("- 18"), "Season 1 not here: " + Said(next));
            Assert(SeriesFollowing.Choose(Work(), alone, [], weekly, null, french: false).Picks.Count == 0 && Numbers(SeriesFollowing.Choose(Work(), alone, [], [Hit(1, "[SubsPlease] Show S2 - 06 (1080p) [ABCD0006].mkv")], null, french: false)).SequenceEqual([(2, 6)]),
                "Without TheTVDB, only a release that says its season");

            // The latest kept while the files still had their numbers from the start (S02E33), renamed since (S02E08): read again.
            var titan = new FollowedSeries("Shingeki no Kyojin", null, 2013, [.. Episodes(1, 1, 25), .. Episodes(2, 1, 8)]);
            var read = SeriesFollowing.Choose(Work(latest: new(2, 33)), titan, [], [Sub("Shingeki no Kyojin", 34)], null, french: false, new HashSet<FollowEpisode> { new(2, 9) }, listed: Episodes(2, 9, 12));
            Assert(Numbers(read).SequenceEqual([(2, 9)]) && read.Kept == new FollowEpisode(2, 8), $"Kept {read.Kept}: " + Said(read));
            // Watched and deleted: TheTVDB lists them again, they are not new. Its last one not listed yet stays the latest.
            Assert(SeriesFollowing.Choose(Work(latest: new(2, 12)), titan, [], [Sub("Shingeki no Kyojin", 34)], null, french: false, new HashSet<FollowEpisode> { new(2, 9) }, listed: Episodes(2, 9, 12)) is { Picks.Count: 0, Kept: { Season: 2, Episode: 12 } }
                && SeriesFollowing.Choose(Work(latest: new(2, 12)), titan, [], [], null, french: false, new HashSet<FollowEpisode>(), listed: [.. Episodes(2, 9, 11), new(3, 1)]).Kept == new FollowEpisode(2, 12)
                && SeriesFollowing.Choose(Work(latest: new(2, 33)), titan, [], [], null, french: false).Kept == new FollowEpisode(2, 33), "Never back otherwise");
            return Task.CompletedTask;
        });

        await Test("Suivre une série : un nom qui repart de 1 à sa saison se lit dans ce que Mira a rangé ; les épisodes et leurs saisons, avec TheTVDB", () =>
        {
            var folder = Path.Combine(testRoot, "follow-restarts", "Demon Slayer");
            TorLinkImportEntry Placed(int n, string name, string file) => new() { Id = Hash(n), Name = name, Kind = MediaKind.Anime, State = TorLinkImportState.Imported, Files = [new(name + ".mkv", Path.Combine(folder, file), "video")] };
            const string Arc = "Kimetsu no Yaiba - Yuukaku-hen";
            List<TorLinkImportEntry> entries = [Placed(1, "[SubsPlease] Kimetsu no Yaiba - 05 (1080p)", "Season 01/Demon Slayer - S01E05.mkv"), Placed(2, $"[SubsPlease] {Arc} - 02 (1080p)", "Season 03/Demon Slayer - S03E02.mkv"),
                // Placed wrong by an older Mira: a name season 1's releases have too.
                Placed(3, "[SubsPlease] Kimetsu no Yaiba - 03 (1080p)", "Season 03/Demon Slayer - S03E03.mkv")];
            var restarts = SeriesFollowing.Restarts(entries, folder);
            Assert(restarts.SetEquals([(ReleaseRanking.TitleKey(Arc), 3)]) && SeriesFollowing.Restarts(entries, null).Count == 0, "Starts again: " + string.Join(", ", restarts));
            var slayer = new FollowedSeries("Demon Slayer", null, 2019, [.. Episodes(1, 1, 26), .. Episodes(2, 1, 7), .. Episodes(3, 1, 2)]);
            List<(string, AgentHit)> hits = [Hit(11, $"[SubsPlease] {Arc} - 03 (1080p) [ABCD0003].mkv"), Hit(12, "[SubsPlease] Kimetsu no Yaiba - 04 (1080p) [ABCD0004].mkv")];
            FollowCheck Check(List<(string, AgentHit)> found, HashSet<(string Title, int Season)>? names) => SeriesFollowing.Choose(Work([Arc, "Kimetsu no Yaiba"]), slayer, [], found, null, french: false, restarts: names);
            Assert(Check(hits, restarts).Picks.Single() is { Season: 3, Episode: 3 } && Check(hits, null).Picks.Count == 0, "Its own number, only for the name that starts again");
            // A name whose releases go on past the season is numbered from the series' start, whatever was placed before.
            Assert(Check([.. hits, Hit(13, $"[SubsPlease] {Arc} - 26 (1080p) [ABCD0026].mkv")], restarts).Picks.Count == 0, "Numbered from the start after all");

            // What a check reads in Jellyfin: numbers from the start read in their season, TheTVDB's own, those out.
            var now = DateTimeOffset.Parse("2026-10-29T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
            MediaItem Held(int season, int episode, bool described = true) => new() { Id = $"h{season}-{episode}", Type = "Episode", Name = described ? "A title" : $"Show - S{season:00}E{episode:00}", ParentIndexNumber = season, IndexNumber = episode };
            MediaItem Virtual(int season, int episode, int? days) => new() { Id = $"v{season}-{episode}", Type = "Episode", LocationType = "Virtual", Name = "A title", ParentIndexNumber = season, IndexNumber = episode, PremiereDate = days is { } d ? now.AddDays(d) : null };
            List<MediaItem> held = [.. Enumerable.Range(1, 12).Select(e => Held(1, e)), Held(2, 13, false), Held(2, 14, false)];
            var numbers = SeriesFollowing.Numbers(held, [Virtual(2, 1, -14), Virtual(2, 2, -7), Virtual(2, 3, 0), Virtual(2, 4, 7), Virtual(3, 1, null)], now);
            Assert(numbers.Owned.SequenceEqual([.. Episodes(1, 1, 12), .. Episodes(2, 1, 2)]) && numbers.Listed!.SequenceEqual([.. Episodes(2, 1, 4), new(3, 1)]) && numbers.Out!.SetEquals([new FollowEpisode(2, 3)])
                && numbers.Airing!.Select(x => (x.Season, x.Episode)).SequenceEqual([(2, 3), (2, 4)]), $"Read: {string.Join(", ", numbers.Owned)} / {string.Join(", ", numbers.Out!)}");
            Assert(SeriesFollowing.Numbers(held, null, now) is { Listed: null, Out: null, Airing: null, Owned.Count: 14 } && SeriesFollowing.Numbers(held, [], now) is { Listed: null, Out: null, Airing.Count: 0 }, "Without TheTVDB, or silent on it");
            return Task.CompletedTask;
        });

        await Test("Suivre une série : un mot entre parenthèses (« (Fixed) ») ne fait jamais prendre l'épisode d'une autre série", () =>
        {
            // Seen on real searches (2026-12-31): « Fixed », « Digital » and « Multiple Subtitle » kept as names of Jujutsu Kaisen, then
            // « Dandadan S03E01 (Fixed) » taken for its S03E01. No list of words ends it: « Zebra Cut » is on none.
            var jujutsu = new FollowedSeries("Jujutsu Kaisen", "呪術廻戦", 2020, [.. Episodes(1, 1, 24), .. Episodes(2, 1, 23)]);
            var ours = Hit(1, "[Group] Jujutsu Kaisen - S02E23 [1080p] (Zebra Cut).mkv"); var theirs = Hit(2, "[Group] Dandadan - S03E01 [1080p] (Zebra Cut).mkv");
            var next = Hit(3, "[Other] Jujutsu Kaisen - S03E01 [1080p].mkv");
            Assert(SeriesFollowing.Choose(Work(), jujutsu, [], [ours, theirs], null, french: true).Picks.Count == 0, "Learned, then met in the same search");
            Assert(SeriesFollowing.Choose(Work(["Zebra Cut", "Fixed"]), jujutsu, [], [theirs, Hit(4, "[Group] Dandadan - S03E02 [1080p] (Fixed).mkv")], null, french: true) is { Picks.Count: 0, Names: var left } && !left.Contains("Zebra Cut") && !left.Contains("Fixed"),
                "Kept by an earlier check: forgotten once another series has it");
            Assert(SeriesFollowing.Choose(Work(["Zebra Cut"]), jujutsu, [], [theirs, next], null, french: true).Picks.Single() is { Season: 3, Episode: 1, Magnet: var magnet } && magnet == Magnet(3), "Its own episode, still");
            Assert(SeriesFollowing.Choose(Work(), jujutsu, ["Jujutsu Kaisen"], [theirs, next], null, french: true, others: ["Zebra Cut"]).Picks.Single().Magnet == Magnet(3), "Given by what Mira placed before");

            // A real other name still does its work: searched and found as a title, then met in parentheses too.
            var frieren = new FollowedSeries("Frieren: Beyond Journey's End", null, 2023, [.. Episodes(1, 1, 28), .. Episodes(2, 1, 2)]);
            var romaji = Hit(5, "[Other] Sousou no Frieren - S02E03 [1080p].mkv"); var japanese = Hit(6, "[Third] Souso no Furiren (Sousou no Frieren) - S02E04 [1080p].mkv");
            Assert(SeriesFollowing.Choose(Work(["Sousou no Frieren"]), frieren, [], [romaji, japanese], null, french: true) is { Picks: [{ Episode: 3 }, { Episode: 4 }], Names: var kept } && kept.Contains("Sousou no Frieren"), "A name releases have as their title");
            Assert(SeriesFollowing.Choose(Work(), frieren, [], [romaji], null, french: true, others: ["Sousou no Frieren"]).Picks.Count == 1, "The other name of a release placed before, a title here");

            // Numbered from 1 with its season: never what the parentheses say.
            var anime = Path.Combine(testRoot, "follow-words"); var folder = Path.Combine(anime, "Kimetsu no Yaiba");
            TorLinkImportEntry Placed(string name, string file) => new() { Id = "a", Name = name, Kind = MediaKind.Anime, LibraryRoot = anime, State = TorLinkImportState.Imported, Files = [new TorLinkImportedFile(name, Path.Combine(folder, file), "video")] };
            List<TorLinkImportEntry> journal = [Placed("[Group] Kimetsu no Yaiba - Yuukaku-hen - 03 [1080p] (Zebra Cut).mkv", Path.Combine("Season 03", "Kimetsu no Yaiba - S03E03.mkv"))];
            Assert(SeriesFollowing.Restarts(journal, folder).SetEquals([(ReleaseRanking.TitleKey("Kimetsu no Yaiba - Yuukaku-hen"), 3)]), "Restarts: " + string.Join(", ", SeriesFollowing.Restarts(journal, folder)));
            Assert(SeriesFollowing.FromJournal(journal, folder) is { Names: ["Kimetsu no Yaiba - Yuukaku-hen"], Others: ["Zebra Cut"] }, "From the journal: the titles, then what was in parentheses");
            return Task.CompletedTask;
        });
        await Test("Suivre une série : l'épisode rangé dans le dossier de sa série, sous son numéro, rangement automatique coupé", async () =>
        {
            var dir = Path.Combine(testRoot, "series-following"); var state = new TorLinkState(Path.Combine(dir, "config"), Path.Combine(dir, "data"));
            var downloads = Path.Combine(dir, "downloads"); var anime = Path.Combine(dir, "ANIME"); var show = Path.Combine(anime, "Frieren", "Saison 2");
            foreach (var folder in new[] { state.ConfigDirectory, state.DataDirectory, downloads, show }) Directory.CreateDirectory(folder);
            File.WriteAllText(state.ConfigFile, JsonSerializer.Serialize(new { downloadDir = downloads }));
            var importer = new TorLinkImporter(Path.Combine(dir, "profile"));
            var at = importer.Baseline.AddSeconds(5).ToUnixTimeMilliseconds();
            object Item(string id, string name) => new { id, name, source = "nyaa", sizeBytes = 10, dir = downloads, completedAt = at };
            File.WriteAllText(state.HistoryFile, JsonSerializer.Serialize(new[] { Item(Hash(1), "[SubsPlease] Sousou no Frieren - 31 (1080p) [A1B2C3D4].mkv"), Item(Hash(2), "Some.Film.2020.mkv"), Item(Hash(3), "[Erai-raws] Sousou no Frieren - 32 [1080p]") }));
            File.WriteAllBytes(Path.Combine(downloads, "[SubsPlease] Sousou no Frieren - 31 (1080p) [A1B2C3D4].mkv"), new byte[10]);
            File.WriteAllBytes(Path.Combine(downloads, "Some.Film.2020.mkv"), new byte[10]);
            var pack = Path.Combine(downloads, "[Erai-raws] Sousou no Frieren - 32 [1080p]"); Directory.CreateDirectory(pack);
            File.WriteAllBytes(Path.Combine(pack, "[Erai-raws] Sousou no Frieren - 32 [1080p].mkv"), new byte[10]);
            File.WriteAllBytes(Path.Combine(pack, "[Erai-raws] Sousou no Frieren - 32 [1080p].fr.srt"), new byte[4]);
            File.WriteAllBytes(Path.Combine(pack, "NCOP.mkv"), new byte[2]);
            importer.Expect(Hash(1).ToUpperInvariant(), new ImportTarget(anime, "Frieren", MediaKind.Anime, 2, 3));
            importer.Expect(Hash(3), new ImportTarget(anime, "Frieren", MediaKind.Anime, 2, 4));
            await importer.ProcessAsync(state, new MediaLibraries(null, null, null), ImportMode.KeepSeeding, automatic: false);
            Assert(importer.Find(Hash(2)) is null, "Automatic placement off: a download not expected stays");
            Assert(importer.Find(Hash(1)) is { State: TorLinkImportState.Imported, Kind: MediaKind.Anime } && File.Exists(Path.Combine(show, "Frieren - S02E03.mkv")),
                "Expected episode placed under its number, in the season folder there: " + string.Join(", ", Directory.EnumerateFiles(anime, "*", SearchOption.AllDirectories)));
            Assert(File.Exists(Path.Combine(show, "Frieren - S02E04.mkv")) && File.Exists(Path.Combine(show, "Frieren - S02E04.fr.srt")) && Directory.EnumerateFiles(Path.Combine(anime, "Frieren", "Extras")).Count() == 1,
                "A folder: its episode, its subtitles, its extras: " + string.Join(", ", Directory.EnumerateFiles(anime, "*", SearchOption.AllDirectories)));
            Assert(new TorLinkImporter(Path.Combine(dir, "profile")).Expected(Hash(1)) == new ImportTarget(anime, "Frieren", MediaKind.Anime, 2, 3), "Expected downloads kept with the journal");
            var (names, _, title, prefer) = SeriesFollowing.FromJournal(importer.Entries, Path.Combine(anime, "Frieren"));
            Assert(names.SequenceEqual(["Sousou no Frieren"]) && title == "Sousou no Frieren" && prefer is { Group: "Erai-raws", Resolution: 1080 } && SeriesFollowing.FromJournal(importer.Entries, Path.Combine(anime, "Other")).Title is null,
                $"From the journal: {string.Join(", ", names)} / {title} / {prefer}");
            Assert(MediaLibraries.IsAnime(new VirtualFolder("Animés", "tvshows", [anime], null)) && !MediaLibraries.IsAnime(new VirtualFolder("Dessins animés", "tvshows", [Path.Combine(dir, "Cartoons")], null)), "Anime libraries");
        });

        await Test("Suivre une série : chercher le jour de la sortie, toutes les 2 h ce jour-là, sinon une fois par jour (FollowSchedule)", () =>
        {
            var at = DateTimeOffset.Parse("2026-10-29T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
            FollowAiring Air(int episode, string day) => new(1, episode, DateTimeOffset.Parse(day + "T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
            var latest = new FollowEpisode(1, 4);
            Assert(FollowSchedule.Next(at, latest, null) == at + TimeSpan.FromHours(6) && FollowSchedule.Next(at, latest, []) == at + TimeSpan.FromHours(6), "No dates: every 6 h");
            Assert(FollowSchedule.Next(at, latest, [Air(5, "2026-10-29")]) == at + TimeSpan.FromHours(2), "Out today: every 2 h");
            Assert(FollowSchedule.Next(at, latest, [Air(5, "2026-10-30")]) == DateTimeOffset.Parse("2026-10-29T12:00:00Z", System.Globalization.CultureInfo.InvariantCulture), "Tomorrow in its country, maybe tonight here: from half a day before");
            Assert(FollowSchedule.Next(at, latest, [Air(5, "2026-10-31")]) == at + TimeSpan.FromDays(1) && FollowSchedule.Next(at + TimeSpan.FromDays(1), latest, [Air(5, "2026-10-31")]) == DateTimeOffset.Parse("2026-10-30T12:00:00Z", System.Globalization.CultureInfo.InvariantCulture), "Saturday: once a day, then from Friday noon UTC");
            Assert(FollowSchedule.Next(at, latest, [Air(5, "2026-11-12")]) == at + TimeSpan.FromDays(1), "Weeks away: once a day");
            Assert(FollowSchedule.Next(at, latest, [Air(5, "2026-10-20"), Air(6, "2026-11-12")]) == at + TimeSpan.FromHours(6), "Behind: every 6 h");
            Assert(FollowSchedule.Next(at, new(1, 5), [Air(5, "2026-10-29"), Air(6, "2026-11-05")]) == DateTimeOffset.Parse("2026-10-30T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture), "Already here or taken: the next one, within a day");
            Assert(FollowSchedule.Coming(latest, [Air(5, "2026-10-20"), Air(6, "2026-10-28"), Air(7, "2026-11-04")], at) == Air(6, "2026-10-28"), "Said: the first whose window isn't over");
            Assert(FollowSchedule.Out([Air(5, "2026-10-29"), Air(6, "2026-10-30"), Air(7, "2026-11-04")], at).SetEquals([new FollowEpisode(1, 5)]) && FollowSchedule.Out([Air(6, "2026-10-30")], at + TimeSpan.FromHours(2)).Count == 1, "Out by now, from half a day ahead");
            var episodes = new List<MediaItem>
            {
                new() { Type = "Episode", LocationType = "Virtual", ParentIndexNumber = 1, IndexNumber = 6, PremiereDate = DateTimeOffset.Parse("2026-11-05T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture) },
                new() { Type = "Episode", LocationType = "Virtual", ParentIndexNumber = 0, IndexNumber = 1, PremiereDate = at },
                new() { Type = "Episode", LocationType = "Virtual", ParentIndexNumber = 1, IndexNumber = 7 },
                new() { Type = "Episode", LocationType = "FileSystem", ParentIndexNumber = 1, IndexNumber = 4, PremiereDate = at },
                new() { Type = "Episode", LocationType = "Virtual", ParentIndexNumber = 1, IndexNumber = 5, PremiereDate = DateTimeOffset.Parse("2026-10-29T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture) },
            };
            Assert(EpisodeCalendar.Airing(episodes, at).SequenceEqual([Air(5, "2026-10-29"), Air(6, "2026-11-05")]), "Sent by the agent: virtual, numbered, dated, by date");
            return Task.CompletedTask;
        });
        await Test("Suivre une série : le relais garde les séries, les donne à l'agent et retient ses choix 10 min", () =>
        {
            var now = DateTimeOffset.Parse("2026-10-27T12:00:00Z");
            var file = Path.Combine(testRoot, "relay-follows", "Mira.follows.json");
            var relay = new TorLinkRelay(() => now, file);
            AgentReport Report(List<AgentFollowOutcome>? follows, List<AgentOutcome>? requests = null, List<RelayDownload>? downloads = null, bool accepting = true) =>
                new("PC-SALON", accepting, null, downloads, null, null, requests, null, follows);
            Assert(relay.Follow("nope", "Frieren", null) == (null, "Série inconnue.") && relay.Follow(SeriesId, " ", null).Error is not null, "Unknown series");
            var (id, _) = relay.Follow(SeriesId.ToUpperInvariant(), "Frieren", " Sousou no Frieren ");
            Assert(id is not null && relay.Follow(SeriesId, "Frieren: Beyond Journey's End", null).Id == id, "Followed once, its name changed");
            Assert(relay.Status().Follows!.Single() is { Name: "Frieren: Beyond Journey's End", Query: null, Next: null, Checking: false, Taken.Count: 0, Picks.Count: 0 }, "Followed, checked soon");

            // An agent of 0.8.4 checks nothing; one that cannot download now neither.
            Assert(relay.Exchange("device-1", Report(null)).Follows is null && relay.Exchange("device-1", Report([], accepting: false)).Follows is null, "Not for an older agent or a busy TorLink");
            var work = relay.Exchange("device-1", Report([]));
            Assert(work.Follows!.Single() is { SeriesId: SeriesId, Name: "Frieren: Beyond Journey's End", Folder: null, Prefer: null } && relay.Follows().Single().Checking, "Handed to the agent");
            Assert(relay.Exchange("device-1", Report([])).Follows!.Count == 0, "Not twice while it checks");
            Assert(relay.Status().Agent!.Follows, "The agent checks series");

            // Its choices wait for « Annuler »; the requests list never shows them.
            var folder = @"C:\Users\ogsas\Videos\MEDIAS\ANIME\Frieren";
            FollowPick Pick(int n, int episode) => new(2, episode, $"[SubsPlease] Sousou no Frieren - {28 + episode} (1080p)", Magnet(n), 2 * Gib, 0, "subsplease", "SubsPlease", [], 1080);
            relay.Exchange("device-1", Report([new(id!, "done", new FollowNote("found", "S02E03, S02E04"), folder, "anime", ["Sousou no Frieren"], new(2, 2), [Pick(1, 3), Pick(2, 4), Pick(3, 3)])]));
            var follow = relay.Follows().Single();
            Assert(follow is { Checking: false, Latest: "S02E02", Note.Kind: "found" } && follow.Next == now + FollowSchedule.Every && follow.Picks.Select(x => (x.Episode, x.State)).SequenceEqual([("S02E03", "waiting"), ("S02E04", "waiting")])
                && follow.Picks[0].SendAt == now + SeriesFollowing.Hold && relay.Status().Requests.Count == 0, "Held picks, one per episode");
            Assert(relay.Exchange("device-1", Report([])).Requests.Count == 0, "Not sent before 10 min");
            Assert(relay.Cancel(follow.Picks[1].Id) == true && relay.Follows().Single().Picks.Count == 1, "Cancelled");
            now += TimeSpan.FromMinutes(11);
            var sent = relay.Exchange("device-1", Report([])).Requests.Single();
            Assert(sent.Place == new FollowPlace(folder, 2, 3) && sent.Magnet == Magnet(1), "Sent after 10 min, with where it goes");
            Assert(relay.Cancel(sent.Id) == false, "Too late to cancel");
            relay.Exchange("device-1", Report([], [new(sent.Id, "sent", null)]));
            Assert(relay.Follows().Single() is { Latest: "S02E03", Picks.Count: 0, Taken: [{ Episode: "S02E03" }] }, "Taken");

            // Kept on disk, checked again after a restart, with what was taken and refused.
            var reopened = new TorLinkRelay(() => now, file);
            var again = reopened.Exchange("device-2", Report([])).Follows!.Single();
            Assert(again is { Folder: not null, Latest: { Season: 2, Episode: 2 }, Prefer: { Group: "SubsPlease", Resolution: 1080 } } && again.Taken!.SequenceEqual([new FollowEpisode(2, 3)]) && again.Refused!.SequenceEqual([Hash(2)]) && again.Names!.SequenceEqual(["Sousou no Frieren"]),
                $"After a restart: {JsonSerializer.Serialize(again)}");
            // Given up by TorLink: refused, looked for again.
            reopened.Exchange("device-2", Report([new(id!, "done", new FollowNote("nothing", "S02E03"), folder, "anime", null, new(2, 2), null)], downloads: [new(Hash(1), "x", "failed", 3, 0, 0)]));
            Assert(reopened.Follows().Single() is { Taken.Count: 0, Latest: "S02E02", Next: not null }, "A failed download is no longer taken");

            // Every 6 hours, half an hour after a failure, again when the agent vanished.
            now += TimeSpan.FromHours(1);
            Assert(reopened.Exchange("device-2", Report([])).Follows!.Count == 0, "Not before 6 hours");
            Assert(reopened.CheckNow(id!) && reopened.Exchange("device-2", Report([])).Follows!.Count == 1, "Chercher maintenant");
            reopened.Exchange("device-2", Report([new(id!, "failed", new FollowNote("failed", Detail: "TorLink n’est pas prêt."), null, null, null, null, null)]));
            Assert(reopened.Follows().Single().Note is { Kind: "failed", Detail: "TorLink n’est pas prêt." } && reopened.Exchange("device-2", Report([])).Follows!.Count == 0, "Failed: not at once");
            now += TorLinkRelay.Retry;
            Assert(reopened.Exchange("device-2", Report([])).Follows!.Count == 1, "Failed: again in 30 min");
            now += TorLinkRelay.FollowClaim;
            Assert(reopened.Exchange("device-3", Report([])).Follows!.Count == 1, "Never reported: handed again");
            // TheTVDB's dates (the agent's Airing): S02E03 out yesterday is behind, S02E04 comes in two days.
            reopened.CheckNow(id!); reopened.Exchange("device-3", Report([]));
            reopened.Exchange("device-3", Report([new(id!, "done", new FollowNote("nothing", "S02E02"), folder, "anime", null, new(2, 2), null,
                [new(2, 3, now.UtcDateTime.Date.AddDays(-1)), new(2, 4, now.UtcDateTime.Date.AddDays(2)), new(0, 1, now), new(2, 5, now.AddYears(30))])]));
            var dated = reopened.Follows().Single();
            Assert(dated is { Airs.Episode: "S02E03" } && dated.Next == now + TimeSpan.FromHours(2), $"In the window of S02E03: every 2 h ({dated.Next}, {dated.Airs})");
            // The latest never goes back by the library alone (S02E01: the others watched and deleted), only when the agent read its number again.
            void Checked(FollowEpisode latest, FollowEpisode? kept) { reopened.CheckNow(id!); reopened.Exchange("device-3", Report([])); reopened.Exchange("device-3", Report([new(id!, "done", new FollowNote("nothing"), folder, "anime", null, latest, null, null, kept)])); }
            Checked(new(2, 37), null); Checked(new(2, 1), null);
            Assert(reopened.Follows().Single().Latest == "S02E37", "Never back");
            Checked(new(2, 9), new(2, 9));
            Assert(reopened.Follows().Single().Latest == "S02E09", "Its number read again: S02E37 was S02E09");
            Assert(!reopened.Unfollow("autre") && reopened.Unfollow(id!) && reopened.Follows().Count == 0 && new TorLinkRelay(() => now, file).Follows().Count == 0, "Unfollowed");
            for (var i = 0; i < TorLinkRelay.MaxFollows; i++) reopened.Follow(i.ToString("x32"), $"Série {i}", null);
            Assert(reopened.Follow(SeriesId, "Une de trop", null).Error is not null, "At most 40");
            File.WriteAllText(file, "{");
            Assert(new TorLinkRelay(() => now, file).Follows().Count == 0 && Directory.EnumerateFiles(Path.GetDirectoryName(file)!, "*.bad-*").Any(), "Unreadable: put aside");
            return Task.CompletedTask;
        });
    }
}
