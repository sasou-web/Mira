using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using Mira.Core;
using Mira.Core.AnimeLists;
using Mira.Jellyfin;
using static TestSupport;

/// <summary>
/// « Anime lists »: what finishing an episode does to a list, the table of the seasons, « My list » arranged, and the
/// extension's keeper (sign-in, ticks, queue, undo, links) against a stand-in AniList and a stand-in MyAnimeList.
/// </summary>
internal static class AnimeListsTests
{
    // The table's real shape (2026-12-21), a few of its lines: a season cut in two anime, a film of two halves, a season TMDB numbers otherwise.
    private const string Table = """
        {"$meta":{"schema_version":"3.0.3","generated_on":"2026-12-21T08:28:59Z"},
         "anidb:1:R":{"anilist:290":{"1-13":"1-13"}},
         "anilist:154587":{"mal:52991":{"1-28":"1-28"},"tvdb_show:424536:s1":{"1-28":"1-28"}},
         "anilist:900001":{"mal:800001":{"1-12":"1-12"}},
         "anilist:900002":{"mal:800002":{"1-4":"1-4"}},
         "anilist:900003":{"mal:800003":{"1":"1"}},
         "imdb_movie:tt0119698":{"anilist:164":{"1":"1"},"mal:164":{"1":"1"}},
         "tmdb_movie:128":{"anilist:164":{"1":"1"},"mal:164":{"1":"1"}},
         "tmdb_movie:777":{"anilist:900004":{"1":"1-2|-2"}},
         "tmdb_show:209867:s1":{"anilist:154587":{"1-28":"1-28"},"mal:52991":{"1-28":"1-28"}},
         "tmdb_show:5000:s1":{"anilist:900009":{"1-12":"1-12"}},
         "tmdb_movie:778":{"anilist:900031":{"1":"1|0"},"anilist:900032":{"1":"1"},"mal:800031":{"1":"1|0"},"mal:800032":{"1":"1"}},
         "tmdb_movie:779":{"anilist:900031":{"1":"1|0"}},
         "tvdb_movie:791":{"anilist:164":{"1":"1"}},
         "tvdb_show:5001:s1":{"anilist:900008":{"1-12":"1-12"}},
         "tvdb_show:424536:s1":{"anilist:154587":{"1-28":"1-28"},"mal:52991":{"1-28":"1-28"}},
         "tvdb_show:70000:s4":{"anilist:900001":{"1-12":"1-12"},"anilist:900002":{"13-16":"1-4"},"mal:800001":{"1-12":"1-12"}},
         "tvdb_show:70000:s5":{"anilist:900003":{"1-2":"1|2"}},
         "tvdb_show:70000:s6":{"anilist:900005":{"1-":"25-"},"anilist:900006":{"3":"1"}},
         "tvdb_show:70001:s1":{"anilist:900024":{"1-12":"1-12"}}}
        """;

    private static AnimeMap Map()
    {
        var small = new StringWriter { NewLine = "\n" };
        AnimeMap.Reduce(Encoding.UTF8.GetBytes(Table), small);
        return AnimeMap.Read(new StringReader(small.ToString()));
    }

    private static AnimeTitle Title(int id, string name = "Anime", int? episodes = 12, bool released = true, string site = AnimeSites.AniList) => new(site, id, name, null, "TV", 2023, episodes, null, 8.1, 24, released);

    public static async Task RunAsync(TestRun run)
    {
        var Test = run.Test;
        await Rules(Test);
        await Seasons(Test);
        await Shelf(Test);
        await Back(Test);
        await Keeper(run);
    }

    private static async Task Rules(Func<string, Func<Task>, Task> Test)
    {
        await Test("Listes d’anime : finir un épisode ne fait que monter la progression", () =>
        {
            Assert(AnimeRules.Tick(null, 1, 28) is { Status: AnimeStatus.Watching, Progress: 1 }, "First episode: Watching");
            Assert(AnimeRules.Tick(new(AnimeStatus.Planning, 0), 3, 28) is { Status: AnimeStatus.Watching, Progress: 3 }, "From Planning");
            Assert(AnimeRules.Tick(new(AnimeStatus.Watching, 10, 80), 9, 28) is null && AnimeRules.Tick(new(AnimeStatus.Watching, 10), 10, 28) is null, "Never down");
            Assert(AnimeRules.Tick(new(AnimeStatus.Paused, 10, 80), 11, 28) is { Status: AnimeStatus.Watching, Progress: 11, Score: 80 }, "Taken up again, its score kept");
            Assert(AnimeRules.Tick(new(AnimeStatus.Watching, 27), 28, 28) is { Status: AnimeStatus.Completed, Progress: 28 }, "Last one: Completed");
            Assert(AnimeRules.Tick(new(AnimeStatus.Watching, 27), 40, 28) is { Status: AnimeStatus.Completed, Progress: 28 }, "Never past the end");
            Assert(AnimeRules.Tick(new(AnimeStatus.Completed, 28, 90), 3, 28) is null, "Completed is left alone");
            Assert(AnimeRules.Tick(new(AnimeStatus.Watching, 2, 90, Again: true), 28, 28) is { Status: AnimeStatus.Completed, Again: false }, "Watched again, finished again");
            Assert(AnimeRules.Tick(new(AnimeStatus.Watching, 3), 4, null) is { Status: AnimeStatus.Watching, Progress: 4 }, "Length unknown: never Completed by itself");
            Assert(AnimeRules.Tick(null, 0, 1) is null, "Half of a film ticks nothing");
            return Task.CompletedTask;
        });

        await Test("Listes d’anime : statut, épisodes et note changés à la main restent cohérents", () =>
        {
            var now = new AnimeEntry(AnimeStatus.Watching, 17, 90);
            Assert(AnimeRules.Edit(now, AnimeStatus.Completed, null, null, 28) is { Progress: 28, Score: 90, Status: AnimeStatus.Completed }, "Completed has every episode");
            Assert(AnimeRules.Edit(now, null, 28, null, 28) is { Status: AnimeStatus.Completed }, "Every episode is Completed");
            Assert(AnimeRules.Edit(new(AnimeStatus.Completed, 28), null, 20, null, 28) is { Status: AnimeStatus.Watching, Progress: 20 }, "One less: Watching");
            Assert(AnimeRules.Edit(null, null, null, null, 28) is { Status: AnimeStatus.Planning, Progress: 0 }, "« Add »: Planning");
            Assert(AnimeRules.Edit(now, null, 99, 250, 28) is { Progress: 28, Score: 100 } && AnimeRules.Edit(now, null, -4, null, 28).Progress == 0, "Held within bounds");
            Assert(AnimeRules.Edit(now, AnimeStatus.Paused, null, null, 28) is { Status: AnimeStatus.Paused, Progress: 17 }, "Paused keeps the episode");
            return Task.CompletedTask;
        });

        await Test("Listes d’anime : la note dans le format du compte, entière sur 10 pour MyAnimeList", () =>
        {
            string S(int score, string format) => AnimeRules.Score(score, format);
            Assert(S(87, AnimeRules.Hundred) == "87" && S(85, AnimeRules.TenDecimal) == 8.5.ToString("0.#", Lang.Culture) && S(90, AnimeRules.Ten) == "9" && S(80, AnimeRules.Five) == "4 / 5" && S(0, AnimeRules.Ten) == "", "Read");
            Assert(AnimeRules.Step(90, true, AnimeRules.Ten) == 100 && AnimeRules.Step(87, true, AnimeRules.Ten) == 90 && AnimeRules.Step(87, false, AnimeRules.Ten) == 80 && AnimeRules.Step(10, false, AnimeRules.Ten) == 0 && AnimeRules.Step(100, true, AnimeRules.Hundred) == 100, "Stepped");
            Assert(AnimeRules.Whole(85) == 9 && AnimeRules.Whole(84) == 8 && AnimeRules.Whole(3) == 1 && AnimeRules.Whole(0) == 0, "Whole out of 10");
            return Task.CompletedTask;
        });
    }

    private static async Task Seasons(Func<string, Func<Task>, Task> Test)
    {
        await Test("Listes d’anime : une saison reliée épisode par épisode, jamais dans le doute", () =>
        {
            var map = Map();
            AnimeEpisode? At(string source, int episode, string site = AnimeSites.AniList) => map.Episode(site, [source], episode);
            Assert(map.Made == DateTimeOffset.Parse("2026-12-21T08:28:59Z", CultureInfo.InvariantCulture), "Day of the table");
            Assert(At(AnimeMap.Tvdb(424536, 1), 17) == new AnimeEpisode(154587, 17) && At(AnimeMap.Tvdb(424536, 1), 17, AnimeSites.Mal) == new AnimeEpisode(52991, 17), "Both sites");
            Assert(At(AnimeMap.Tvdb(424536, 1), 29) is null && At(AnimeMap.Tvdb(424536, 2), 1) is null, "Past its end, or not there");
            Assert(At(AnimeMap.Tvdb(70000, 4), 12) == new AnimeEpisode(900001, 12) && At(AnimeMap.Tvdb(70000, 4), 13) == new AnimeEpisode(900002, 1), "A season cut in two");
            Assert(At(AnimeMap.Tvdb(70000, 5), 1) == new AnimeEpisode(900003, 0) && At(AnimeMap.Tvdb(70000, 5), 2) == new AnimeEpisode(900003, 1), "Two halves of a film: seen with the second");
            Assert(At(AnimeMap.TmdbFilm(777), 1) == new AnimeEpisode(900004, 2), "A film made of two");
            Assert(At(AnimeMap.TmdbFilm(778), 1) == new AnimeEpisode(900032, 1) && At(AnimeMap.TmdbFilm(778), 1, AnimeSites.Mal) == new AnimeEpisode(800032, 1) && At(AnimeMap.TmdbFilm(779), 1) is null, "A link of no length (« |0 ») counts for nothing: The End of Evangelion is no doubt with Death & Rebirth");
            Assert(At(AnimeMap.Tvdb(70000, 6), 2) == new AnimeEpisode(900005, 26) && At(AnimeMap.Tvdb(70000, 6), 3) is null, "Open range; two anime for one episode is a doubt");
            Assert(map.Episode(AnimeSites.AniList, [AnimeMap.Tvdb(5001, 1), AnimeMap.Tmdb(5000, 1)], 1) is null, "TheTVDB and TMDB disagree: a doubt");
            Assert(map.Episode(AnimeSites.AniList, [AnimeMap.Tvdb(1, 1), AnimeMap.Tmdb(209867, 1)], 2) == new AnimeEpisode(154587, 2), "One of the two is enough");
            Assert(map.Film(AnimeSites.Mal, [AnimeMap.TmdbFilm(128), AnimeMap.ImdbFilm("tt0119698")]) == new AnimeEpisode(164, 1), "Film");
            Assert(map.Knows(424536, null) && map.Knows(null, 209867) && !map.Knows(12, 34), "An anime or not");
            Assert(map.Other(AnimeSites.AniList, 154587) == 52991 && map.Other(AnimeSites.Mal, 800002) == 900002 && map.Other(AnimeSites.Mal, 4) is null, "From one site to the other");
            Assert(map.Back(AnimeSites.AniList, AnimeMap.Tvdb(70000, 4), 900002, 2) == 14 && map.Sources(AnimeSites.AniList, 900002).SequenceEqual([AnimeMap.Tvdb(70000, 4)]), "Back to the library's episode");
            Assert(AnimeMap.Split("tvdb_show:424536:s1") == ("tvdb_show", "424536", 1) && AnimeMap.Split("tmdb_movie:128") == ("tmdb_movie", "128", null), "Source read back");
            return Task.CompletedTask;
        });

        await Test("Listes d’anime : la clé d’une saison dit son ordre d’épisodes, l’ordre des tomes n’est jamais deviné", () =>
        {
            Assert(AnimeKey.Of(102261, 46195, "x", "alternate", 5) == "tvdb:102261:alternate:s5" && AnimeKey.Of(424536, null, "x", "aired", 1) == "tvdb:424536:s1" && AnimeKey.Of(null, null, "abc", null, 2) == "item:abc:s2", "Named by its ids");
            Assert(AnimeKey.Aired(null) && AnimeKey.Aired("") && AnimeKey.Aired("aired") && !AnimeKey.Aired("alternate") && !AnimeKey.Aired("dvd") && !AnimeKey.Aired("absolute"), "Only the aired order");
            Assert(AnimeKey.Season("tvdb:102261:alternate:s5") == 5 && AnimeKey.Series("tvdb:102261:alternate:s5") == "tvdb:102261:alternate" && AnimeKey.Season(AnimeKey.Film(128, "x")) is null, "Read back");
            return Task.CompletedTask;
        });
    }

    private static async Task Shelf(Func<string, Func<Task>, Task> Test)
    {
        await Test("Listes d’anime : « Ma liste » : prêts à voir, à récupérer, la suite, terminés, chacun à sa place", () =>
        {
            var day = DateTimeOffset.Parse("2026-12-20T12:00:00Z", CultureInfo.InvariantCulture);
            var sequel = Title(6, "Suite");
            List<AnimeListed> list =
            [
                new(Title(1, "En cours"), new(AnimeStatus.Watching, 3, Updated: day)),
                new(Title(2, "En cours, plus récent"), new(AnimeStatus.Watching, 5, Updated: day.AddHours(1))),
                new(Title(3, "À voir, là"), new(AnimeStatus.Planning, 0, Updated: day.AddHours(5))),
                new(Title(4, "À voir, absent"), new(AnimeStatus.Planning, 0, Updated: day)),
                new(Title(5, "Pas sorti", released: false), new(AnimeStatus.Planning, 0, Updated: day)),
                new(Title(7, "Fini") with { Next = [sequel, Title(8, "Écarté"), Title(1), Title(9, "Pas sorti", released: false)] }, new(AnimeStatus.Completed, 12, Updated: day, Finished: new DateOnly(2026, 11, 2))),
                new(Title(10, "Fini hier"), new(AnimeStatus.Completed, 12, Updated: day.AddDays(-30), Finished: new DateOnly(2026, 12, 19))),
                new(Title(11, "En cours, épisode absent"), new(AnimeStatus.Watching, 12, Updated: day.AddHours(9))),
            ];
            var page = MyList.Arrange(AnimeSites.AniList, "Alex", AnimeRules.Ten, list,
                x => new(x.Title, x.Entry, x.Title.Id is 1 or 2 or 3 or 11 ? "item" + x.Title.Id : null, x.Title.Id is 1 or 2 or 3 ? "play" + x.Title.Id : null), new HashSet<int> { 8 }, day, AnimeProblem.None);
            Assert(page.Ready.Select(x => x.Title.Id).SequenceEqual([2, 1, 3]), "Ready: Watching first, the last touched first: " + string.Join(",", page.Ready.Select(x => x.Title.Id)));
            Assert(page.ToGet.Select(x => x.Title.Id).SequenceEqual([4]), "To get: planned, out, not here");
            Assert(page.Next.Select(x => x.Title.Id).SequenceEqual([6]), "Next: neither on the list, nor set aside, nor unreleased");
            Assert(page.Finished.Select(x => x.Title.Id).SequenceEqual([10, 7]) && page is { Watching: 3, Planning: 3, Completed: 2, Empty: false }, "Finished: the last one first");
            return Task.CompletedTask;
        });

        await Test("Listes d’anime : deux listes : combien d’anime diffèrent de l’une à l’autre", () =>
        {
            List<AnimeListed> one = [new(Title(1) with { Other = 101 }, new(AnimeStatus.Watching, 3)), new(Title(2) with { Other = 102 }, new(AnimeStatus.Completed, 12)), new(Title(3), new(AnimeStatus.Planning, 0)), new(Title(4), new(AnimeStatus.Planning, 0))];
            List<AnimeListed> two = [new(Title(101), new(AnimeStatus.Watching, 4)), new(Title(102), new(AnimeStatus.Completed, 12)), new(Title(150), new(AnimeStatus.Planning, 0))];
            Assert(MyList.Differ(one, two, id => id == 3 ? 103 : null) == 3, "One episode apart, one on each side only; what MyAnimeList does not have is not a difference");
            return Task.CompletedTask;
        });

        await Test("Listes d’anime : « Ma liste » : les lignes de la fiche et des affiches, en anglais", () =>
        {
            Lang.Use("en");
            try
            {
                var site = new AnimeOnSite(AnimeSites.AniList, Title(1, episodes: 28), new(AnimeStatus.Watching, 17, 90), AnimeRules.Ten);
                Assert(MyList.Line(site) == "Watching · 17 of 28 · ★ 9" && MyList.Line(site with { Entry = null }) == "Not on your list", MyList.Line(site));
                Assert(MyList.ReadyLine(new(site.Title, site.Entry)) == "Episode 18 next" && MyList.ReadyLine(new(Title(1, episodes: 10), new(AnimeStatus.Planning, 0))) == "Not started · 10 episodes", "Under a poster");
                Assert(MyList.ReadyLine(new(new(AnimeSites.AniList, 1, "Film", null, "MOVIE", 2016, 1, null, null, 107, true), new(AnimeStatus.Planning, 0))) == "Not started · 1 hr 47 min", "Film");
                AnimeSent Sent(int from, int to) => new("1", default, "tick", "Frieren", from, to, ["anilist"], AnimeStatus.Watching);
                Assert(AnimeWire.Said(Sent(17, 17)) == "episode 17 ticked" && AnimeWire.Said(Sent(8, 9)) == "episodes 8 and 9 ticked" && AnimeWire.Said(Sent(8, 11)) == "episodes 8 to 11 ticked", "Sent lately");
            }
            finally { Lang.Use("fr"); }
            return Task.CompletedTask;
        });
    }

    private static async Task Back(Func<string, Func<Task>, Task> Test)
    {
        await Test("Listes d’anime : le retour du navigateur lu, rien d’autre accepté", () =>
        {
            Assert(AnimeReturn.Read("mira://anilist#access_token=abc.def-_1&token_type=Bearer&expires_in=31536000") is { Site: "anilist", Token: "abc.def-_1", Seconds: 31536000, Refused: false }, "AniList");
            Assert(AnimeReturn.Read("mira://anilist/#access_token=abc") is { Token: "abc" }, "A browser that adds a slash");
            Assert(AnimeReturn.Read("mira://mal?code=def5020&state=A1") is { Site: "mal", Code: "def5020", State: "A1", Token: null }, "MyAnimeList");
            Assert(AnimeReturn.Read("mira://mal?error=access_denied&state=A1") is { Refused: true, Code: null }, "Refused there");
            Assert(AnimeReturn.Read("mira://party/abc") is null && AnimeReturn.Read("https://anilist.co/#access_token=x") is null && AnimeReturn.Read("mira://anilist") is null && AnimeReturn.Read(null) is null, "Anything else");
            return Task.CompletedTask;
        });
    }

    // ——— The extension's keeper ———

    private const string User = "0123456789abcdef0123456789abcdef", Second = "abcdef0123456789abcdef0123456789";

    private static async Task Keeper(TestRun run)
    {
        var Test = run.Test;
        var number = 0;
        (AnimeKeeper Keeper, FakeLists Sites, AnimeClock Clock, string File) New(bool mal = true)
        {
            var folder = Path.Combine(run.Root, "anime-lists-" + ++number);
            Directory.CreateDirectory(folder);
            var clock = new AnimeClock(); var sites = new FakeLists(clock);
            var file = Path.Combine(folder, "Mira.lists.json");
            return (Open(file, sites, clock, mal), sites, clock, file);
        }

        static AnimeKeeper Open(string file, FakeLists sites, AnimeClock clock, bool mal = true)
        {
            var client = new HttpClient(sites);
            return new AnimeKeeper(new AnimeStore(file), site => site == AnimeSites.Mal ? new MalApi(client) : new AniListApi(client), Path.Combine(Path.GetDirectoryName(file)!, "cache"), () => clock.Now)
            { Map = Map(), AniListClient = "61054", MalClient = mal ? "client-of-mira" : "" };
        }

        static async Task Connect(AnimeKeeper keeper, string site, string user = User)
        {
            var address = new Uri(keeper.Start(user, site)!);
            var state = System.Web.HttpUtility.ParseQueryString(address.Query)["state"];
            if (site == AnimeSites.Mal) await keeper.FinishAsync(user, site, null, null, "code-1", state, default);
            else await keeper.FinishAsync(user, site, "anilist-key-secret", 31536000, null, null, default);
        }

        static AnimeSeen Frieren(int episode) => new("tvdb:424536:s1", "item", "Frieren", 1, episode, [AnimeMap.Tvdb(424536, 1), AnimeMap.Tmdb(209867, 1)]);

        await Test("Listes d’anime : AniList : connecté, la liste lue, l’épisode fini coché une fois, la clé jamais rendue", async () =>
        {
            var (keeper, sites, _, file) = New();
            sites.AniList[154587] = new("CURRENT", 16, 90);
            Assert(keeper.Start(User, AnimeSites.AniList) == "https://anilist.co/api/v2/oauth/authorize?client_id=61054&response_type=token", "Where the browser goes");
            await Connect(keeper, AnimeSites.AniList);
            var state = keeper.State(User, false);
            Assert(state.Followed is { Site: "anilist", Name: "Alex", Watching: 1, Problem: AnimeProblem.None } && state.Sites[1] is { Connected: false, Offered: true } && !state.Admin, "Connected: " + JsonSerializer.Serialize(state));
            Assert(keeper.Finished(User, Frieren(17)) && !await keeper.FlushAsync(default), "Sent");
            Assert(sites.AniList[154587] == new FakeLists.Entry("CURRENT", 17, 90), "Ticked, its score kept: " + sites.AniList[154587]);
            var writes = sites.Writes;
            keeper.Finished(User, Frieren(17)); await keeper.FlushAsync(default);
            keeper.Finished(User, Frieren(12)); await keeper.FlushAsync(default);
            Assert(sites.Writes == writes, "Finished again, or one before: nothing written");
            state = keeper.State(User, false);
            Assert(state.Sent is [{ From: 17, To: 17, Name: "Frieren", Sites: ["anilist"] }] && state.First?.To == 17, "Journal");
            Assert(keeper.Kept(User, AnimeSites.AniList)!.List.Single().Entry.Progress == 17, "The list kept follows, without reading it again");
            Assert(!JsonSerializer.Serialize(state).Contains("secret", StringComparison.Ordinal) && (!OperatingSystem.IsWindows() || !File.ReadAllText(file).Contains("anilist-key-secret", StringComparison.Ordinal)), "The key stays on the server");
        });

        await Test("Listes d’anime : une connexion que personne n’a demandée est refusée", async () =>
        {
            var (keeper, sites, clock, _) = New();
            await Throws<InvalidOperationException>(() => keeper.FinishAsync(User, AnimeSites.AniList, "someone-else", 1000, null, null, default));
            keeper.Start(User, AnimeSites.AniList); clock.Now += TimeSpan.FromMinutes(11);
            await Throws<InvalidOperationException>(() => keeper.FinishAsync(User, AnimeSites.AniList, "too-late", 1000, null, null, default));
            keeper.Start(User, AnimeSites.Mal);
            await Throws<InvalidOperationException>(() => keeper.FinishAsync(User, AnimeSites.Mal, null, null, "code-1", "another state", default));
            Assert(sites.Asked == 0 && keeper.State(User, false).Connected.Count == 0, "Nothing asked, nothing kept");
        });

        await Test("Listes d’anime : les deux listes : cochées ensemble, annulées ensemble, chacune comme elle était", async () =>
        {
            var (keeper, sites, clock, _) = New();
            sites.AniList[154587] = new("CURRENT", 16, 90);
            sites.Mal[52991] = new("watching", 10, 8);
            await Connect(keeper, AnimeSites.AniList); await Connect(keeper, AnimeSites.Mal);
            Assert(keeper.State(User, false) is { Differ: 1, Choices.Follows: "anilist" }, "Said once that they differ, the first one followed");
            clock.Now += TimeSpan.FromMinutes(6);
            keeper.Finished(User, Frieren(17)); await keeper.FlushAsync(default);
            Assert(keeper.State(User, false).Sites.All(x => x.Synced == clock.Now), "« Synced » is as late as what was sent, not only as the last reading of the whole list");
            Assert(sites.AniList[154587].Progress == 17 && sites.Mal[52991] == new FakeLists.Entry("watching", 17, 8), "Both ticked");
            Assert(keeper.State(User, false).Sent is [{ Sites.Count: 2, To: 17 }] sent, "One line for both");
            Assert(await keeper.UndoAsync(User, keeper.State(User, false).Sent[0].Id, default), "Undone");
            Assert(sites.AniList[154587].Progress == 16 && sites.Mal[52991].Progress == 10 && keeper.State(User, false).Sent[0].Undone, "Each back where it was");
        });

        await Test("Listes d’anime : annuler un titre ajouté l’enlève de la liste ; une liste changée depuis est laissée telle quelle", async () =>
        {
            var (keeper, sites, _, _) = New();
            await Connect(keeper, AnimeSites.AniList);
            keeper.Finished(User, Frieren(1)); await keeper.FlushAsync(default);
            Assert(sites.AniList[154587] == new FakeLists.Entry("CURRENT", 1, 0), "Added by the first episode");
            await keeper.UndoAsync(User, keeper.State(User, false).Sent[0].Id, default);
            Assert(sites.AniList.Count == 0, "Taken off again");
            keeper.Finished(User, Frieren(2)); await keeper.FlushAsync(default);
            sites.AniList[154587] = new("CURRENT", 5, 0);
            Assert(!await keeper.UndoAsync(User, keeper.State(User, false).Sent[0].Id, default) && sites.AniList[154587].Progress == 5, "Changed on the site since: left alone");
        });

        await Test("Listes d’anime : un site en panne ne retient pas l’autre ; ce qui attend part à son retour, même après un redémarrage", async () =>
        {
            var (keeper, sites, clock, file) = New();
            await Connect(keeper, AnimeSites.AniList); await Connect(keeper, AnimeSites.Mal);
            sites.Down.Add(AnimeSites.AniList);
            keeper.Finished(User, Frieren(4));
            Assert(await keeper.FlushAsync(default) && sites.Mal[52991].Progress == 4 && !sites.AniList.ContainsKey(154587), "MyAnimeList has it");
            var state = keeper.State(User, false);
            Assert(state.Sites[0] is { Problem: AnimeProblem.Down, Waiting: 1, Since: not null } && state.Sites[1] is { Problem: AnimeProblem.None, Waiting: 0 }, "Said which one waits");
            var asked = sites.Asked;
            await keeper.FlushAsync(default);
            Assert(sites.Asked == asked, "Not asked again at once");
            keeper.Finished(User, Frieren(5)); await keeper.FlushAsync(default);
            keeper = Open(file, sites, clock);
            sites.Down.Clear(); clock.Now += TimeSpan.FromHours(1.1);
            Assert(!await keeper.FlushAsync(default) && sites.AniList[154587].Progress == 5 && sites.Mal[52991].Progress == 5, "Both there, in one go");
            Assert(keeper.State(User, false).Sites[0] is { Problem: AnimeProblem.None, Waiting: 0 }, "Said no more");
        });

        await Test("Listes d’anime : trop de demandes : le délai demandé par le site est tenu pour tout le serveur", async () =>
        {
            var (keeper, sites, clock, _) = New();
            await Connect(keeper, AnimeSites.AniList); await Connect(keeper, AnimeSites.AniList, Second);
            sites.TooMany = 30;
            keeper.Finished(User, Frieren(1)); keeper.Finished(Second, Frieren(1));
            var asked = sites.Asked;
            await keeper.FlushAsync(default);
            Assert(sites.Asked == asked + 1, "The second account does not ask: " + (sites.Asked - asked));
            sites.TooMany = 0; clock.Now += TimeSpan.FromMinutes(2);
            Assert(!await keeper.FlushAsync(default) && sites.AniList[154587].Progress == 1, "Sent after");
        });

        await Test("Listes d’anime : clé d’AniList finie : on demande de se reconnecter, rien n’est perdu", async () =>
        {
            var (keeper, sites, clock, _) = New();
            await Connect(keeper, AnimeSites.AniList);
            sites.Revoked.Add(AnimeSites.AniList);
            keeper.Finished(User, Frieren(3));
            Assert(await keeper.FlushAsync(default) && keeper.State(User, false).Sites[0] is { Connected: true, Problem: AnimeProblem.SignIn, Waiting: 1 }, "Sign in again");
            sites.Revoked.Clear();
            await Connect(keeper, AnimeSites.AniList);
            Assert(!await keeper.FlushAsync(default) && sites.AniList[154587].Progress == 3 && keeper.State(User, false).Sites[0].Problem == AnimeProblem.None, "What waited is sent");
        });

        await Test("Listes d’anime : clé de MyAnimeList : renouvelée avant la fin, et sur un refus, la nouvelle paire gardée", async () =>
        {
            var (keeper, sites, clock, file) = New();
            await Connect(keeper, AnimeSites.Mal);
            Assert(sites.Renewed == 0, "Just given");
            clock.Now += TimeSpan.FromDays(9);
            await keeper.ListAsync(User, AnimeSites.Mal, true, default);
            Assert(sites.Renewed == 1, "Past a quarter of its month: renewed");
            sites.MalKey = "taken back";
            await keeper.ListAsync(User, AnimeSites.Mal, true, default);
            Assert(sites.Renewed == 2 && keeper.State(User, false).Sites[1].Problem == AnimeProblem.None, "Refused: renewed at once");
            keeper = Open(file, sites, clock);
            await keeper.ListAsync(User, AnimeSites.Mal, true, default);
            Assert(sites.Renewed == 2 && keeper.State(User, false).Sites[1].Problem == AnimeProblem.None, "The new pair is the one kept");
            clock.Now += TimeSpan.FromDays(40); sites.MalRefresh = "gone";
            await keeper.ListAsync(User, AnimeSites.Mal, true, default);
            Assert(keeper.State(User, false).Sites[1].Problem == AnimeProblem.SignIn, "Server off for more than a month: sign in again");
        });

        await Test("Listes d’anime : l’app qui n’attend plus : la clé renouvelée et ce qui est écrit sont gardés quand même", async () =>
        {
            // MyAnimeList's keys change together: a renewal whose answer nobody read would ask to sign in again.
            var (keeper, sites, clock, _) = New();
            await Connect(keeper, AnimeSites.Mal);
            clock.Now += TimeSpan.FromDays(9);
            async Task Leaves(Func<HttpRequestMessage, bool> at, Func<CancellationToken, Task> act)
            {
                using var app = new CancellationTokenSource();
                sites.Seen = request => { if (at(request)) app.Cancel(); };
                try { await act(app.Token); } catch (OperationCanceledException) { }
                sites.Seen = null;
                Assert(app.IsCancellationRequested, "It left in the middle");
            }
            await Leaves(x => x.RequestUri!.Host == "myanimelist.net", ct => keeper.EditAsync(User, null, 52991, "k", AnimeStatus.Planning, null, null, ct));
            await keeper.ListAsync(User, AnimeSites.Mal, true, default);
            Assert(sites.Renewed == 1 && keeper.State(User, false).Sites[1].Problem == AnimeProblem.None, "The new pair is kept");
            await Leaves(x => x.Method != HttpMethod.Get, ct => keeper.EditAsync(User, null, 52991, "k", AnimeStatus.Watching, 5, null, ct));
            Assert(sites.Mal[52991].Progress == 5 && keeper.State(User, false).Sent is [{ To: 5 }, ..], "Written there: said in the journal, with its Undo");
            await Connect(keeper, AnimeSites.AniList);
            await Leaves(x => x.Method != HttpMethod.Get && x.RequestUri!.Host == "api.myanimelist.net" || x.RequestUri!.Host == "graphql.anilist.co" && sites.LastQuery.Contains("Media(", StringComparison.Ordinal), ct => keeper.EditAsync(User, 154587, 52991, "k", AnimeStatus.Watching, 9, null, ct));
            Assert(sites.AniList[154587].Progress == 9 && sites.Mal[52991].Progress == 9, "Both lists, not one of the two");
        });

        await Test("Listes d’anime : MyAnimeList sans identifiant n’est pas proposé ; celui d’un administrateur le remplace ; un refus de l’identifiant se dit", async () =>
        {
            var (keeper, sites, _, _) = New(mal: false);
            Assert(keeper.Start(User, AnimeSites.Mal) is null && !keeper.State(User, false).Sites[1].Offered, "Not offered");
            keeper.SetMalClient("client-of-alex");
            Assert(keeper.Start(User, AnimeSites.Mal)!.Contains("client_id=client-of-alex", StringComparison.Ordinal) && keeper.State(User, true) is { OwnClient: true, Admin: true }, "The administrator's");
            await Connect(keeper, AnimeSites.Mal);
            sites.ClientRefused = true; sites.MalKey = "taken back";
            await keeper.ListAsync(User, AnimeSites.Mal, true, default);
            Assert(keeper.State(User, false).Sites[1].Problem == AnimeProblem.Refused, "Refused");
        });

        await Test("Listes d’anime : saison en doute : rien de coché, demandé une fois, puis cochée une fois reliée", async () =>
        {
            var (keeper, sites, _, _) = New();
            await Connect(keeper, AnimeSites.AniList); await Connect(keeper, AnimeSites.Mal);
            AnimeSeen Books(int season, int episode) => new($"tvdb:102261:alternate:s{season}", "item", "Monogatari", season, episode, []);
            keeper.Finished(User, Books(5, 2)); keeper.Finished(User, Books(5, 3)); await keeper.FlushAsync(default);
            Assert(keeper.State(User, false).Unsure is [{ Episode: 3, Season: 5, Said: false }] && sites.Writes == 0, "Asked, nothing written");
            keeper.SaidTo(User, "tvdb:102261:alternate:s5");
            Assert(keeper.State(User, false).Unsure[0].Said, "Said once");
            await keeper.LinkAsync(User, Books(5, 3), new() { AniList = 900001, Count = 5 }, false, default);
            await keeper.FlushAsync(default);
            Assert(sites.AniList[900001].Progress == 3 && sites.Mal[800001].Progress == 3 && keeper.State(User, false).Unsure.Count == 0, "Linked: ticked on both sites");
            await keeper.LinkAsync(User, Books(6, 1), new() { AniList = 900001, Count = 4 }, false, default);
            keeper.Finished(User, Books(6, 1)); await keeper.FlushAsync(default);
            Assert(sites.AniList[900001].Progress == 6, "The next season goes on in the same anime: " + sites.AniList[900001].Progress);
            await keeper.LinkAsync(User, Books(7, 1), new() { None = true }, false, default);
            keeper.Finished(User, Books(7, 1));
            Assert(keeper.State(User, false).Unsure.Count == 0, "« It’s not in this list »: never asked again");
        });

        await Test("Listes d’anime : saison qui continue le même anime : elle commence après celles d’avant, quel que soit l’ordre où on les relie", async () =>
        {
            static AnimeSeen Season(int season, int episode, int series = 102261) => new($"tvdb:{series}:s{season}", "item", "Monogatari", season, episode, [AnimeMap.Tvdb(series, season)]);
            AnimeChosen Long(int count) => new() { AniList = 900036, Count = count };
            async Task<int> Ticked(AnimeKeeper keeper, FakeLists sites, AnimeSeen seen, int anime = 900036) { keeper.Finished(User, seen); await keeper.FlushAsync(default); return sites.AniList.TryGetValue(anime, out var entry) ? entry.Progress : 0; }

            var (keeper, sites, clock, file) = New(); await Connect(keeper, AnimeSites.AniList);
            await keeper.LinkAsync(User, Season(2, 1), Long(12), false, default);
            await keeper.LinkAsync(User, Season(1, 1), Long(12), false, default);
            Assert(await Ticked(keeper, sites, Season(2, 1)) == 13, "Season 2 linked before season 1: " + sites.AniList[900036].Progress);
            Assert(await Ticked(Open(file, sites, clock), sites, Season(2, 2)) == 14, "The same after a restart: " + sites.AniList[900036].Progress);

            (keeper, sites, _, _) = New(); await Connect(keeper, AnimeSites.AniList);
            await keeper.LinkAsync(User, Season(1, 1), Long(5), false, default);
            await keeper.LinkAsync(User, Season(2, 1), Long(12), false, default);
            Assert(await Ticked(keeper, sites, Season(1, 12)) == 12 && await Ticked(keeper, sites, Season(2, 1)) == 13, "Season 1 had 5 episodes when it was linked: " + sites.AniList[900036].Progress);
            keeper.Store.SetLink(Season(1, 1).Key, new() { AniList = 900001, Count = 12 });
            Assert(keeper.Resolve(AnimeSites.AniList, Season(2, 1)) == new AnimeEpisode(900036, 1), "Season 1 is another anime after all: season 2 starts it");

            (keeper, sites, _, _) = New(); await Connect(keeper, AnimeSites.AniList);
            await keeper.LinkAsync(User, Season(2, 1, 70001), new() { AniList = 900024, Count = 12 }, false, default);
            Assert(await Ticked(keeper, sites, Season(2, 1, 70001), 900024) == 13, "Season 1 known by the table, season 2 alone linked: " + sites.AniList[900024].Progress);
            await keeper.LinkAsync(User, Season(1, 1, 70001), new() { None = true }, false, default);
            Assert(keeper.Resolve(AnimeSites.AniList, Season(2, 1, 70001)) == new AnimeEpisode(900024, 1), "« It’s not in this list »: the table no longer speaks for season 1");

            // The table took season 1 for this anime, too short for both: season 2 is all of it, and its first episode does not complete it.
            (keeper, sites, _, _) = New(); await Connect(keeper, AnimeSites.AniList);
            await keeper.LinkAsync(User, Frieren(1) with { Key = "tvdb:424536:s2", Season = 2, Sources = [AnimeMap.Tvdb(424536, 2)] }, new() { AniList = 154587, Count = 10 }, false, default);
            Assert(await Ticked(keeper, sites, Frieren(1) with { Key = "tvdb:424536:s2", Season = 2, Sources = [AnimeMap.Tvdb(424536, 2)] }, 154587) == 1 && sites.AniList[154587].Status == "CURRENT", "Not completed by its first episode: " + sites.AniList[154587]);
        });

        await Test("Listes d’anime : « Ma liste » : l’épisode suivant dans une saison reliée à la main, avec ce qui y est arrivé depuis", async () =>
        {
            var store = new AnimeStore(null);
            store.SetLink("tvdb:102261:s2", new() { AniList = 900036, Count = 3 });
            store.SetLink("tvdb:102261:s1", new() { AniList = 900036, Count = 5 });
            // 12 episodes in each season now.
            var library = new AnimeLibrary(store, Map(), (path, _) => Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new
            {
                Items = path.StartsWith("Items?", StringComparison.Ordinal)
                    ? new object[] { new { Id = "abc", Name = "Monogatari", Type = "Series", ProviderIds = new { Tvdb = "102261" } } }
                    : [.. Enumerable.Range(1, 12).Select(x => new { Id = "e" + x, ParentIndexNumber = path.Contains("season=2", StringComparison.Ordinal) ? 2 : 1, IndexNumber = x })],
            })));
            await library.ReadAsync(User, default);
            await library.SeasonsAsync(User, AnimeSites.AniList, [900036], default);
            AnimeCard Next(int seen) => library.Place(Title(900036, episodes: 36), new(AnimeStatus.Watching, seen));
            Assert(Next(5) is { Season: 1, Episode: 6, PlayId: "e6" } && Next(12) is { Season: 2, Episode: 1 } && Next(23) is { Season: 2, Episode: 12 } && Next(24) is { PlayId: null }, $"After 5: {Next(5)}; after 12: {Next(12)}; after 23: {Next(23)}");
        });

        await Test("Listes d’anime : mauvais anime relié : ce que Mira y a coché passe sur le bon", async () =>
        {
            var (keeper, sites, _, _) = New();
            await Connect(keeper, AnimeSites.AniList);
            keeper.Finished(User, Frieren(7)); await keeper.FlushAsync(default);
            Assert(keeper.Ticked(User, "tvdb:424536:s1") == 7, "Counted: " + keeper.Ticked(User, "tvdb:424536:s1"));
            await keeper.LinkAsync(User, Frieren(7), new() { AniList = 900001, Count = 28 }, true, default);
            await keeper.FlushAsync(default);
            Assert(!sites.AniList.ContainsKey(154587) && sites.AniList[900001].Progress == 7, "Moved");
        });

        await Test("Listes d’anime : rien n’est coché : cochage éteint, épisodes spéciaux, titre qui n’est pas un anime, table pas encore lue", async () =>
        {
            var (keeper, sites, _, _) = New();
            Assert(!keeper.Finished(User, Frieren(1)), "No list connected");
            await Connect(keeper, AnimeSites.AniList);
            keeper.Choose(User, new(Tick: false));
            Assert(!keeper.Finished(User, Frieren(1)), "Off");
            keeper.Choose(User, new(Tick: true));
            Assert(!keeper.Finished(User, Frieren(1) with { Season = 0 }), "Specials");
            Assert(!keeper.Finished(User, new("tvdb:1:s1", "item", "Dark", 1, 1, [AnimeMap.Tvdb(1, 1)], Anime: false)) && keeper.State(User, false).Unsure.Count == 0, "Not an anime: not even asked");
            var map = keeper.Map; keeper.Map = null;
            Assert(!keeper.Finished(User, Frieren(2)), "Waits for the table");
            keeper.Map = map;
            Assert(keeper.Again() && !await keeper.FlushAsync(default) && sites.AniList[154587].Progress == 2, "Then ticked");
        });

        await Test("Listes d’anime : entrée changée dans Mira : écrite sur chaque liste depuis ce qu’elle a, la note arrondie pour MyAnimeList", async () =>
        {
            var (keeper, sites, _, _) = New();
            sites.AniList[154587] = new("CURRENT", 17, 70); sites.Mal[52991] = new("on_hold", 10, 0);
            await Connect(keeper, AnimeSites.AniList); await Connect(keeper, AnimeSites.Mal);
            Assert((await keeper.EditAsync(User, 154587, null, "k", null, null, 85, default)).Count == 0, "Both answered");
            Assert(sites.AniList[154587] == new FakeLists.Entry("CURRENT", 17, 85) && sites.Mal[52991] == new FakeLists.Entry("on_hold", 10, 9), "Only the score changed on each");
            sites.Down.Add(AnimeSites.Mal);
            Assert((await keeper.EditAsync(User, 154587, null, "k", AnimeStatus.Paused, null, null, default)).SequenceEqual(["mal"]) && sites.AniList[154587].Status == "PAUSED", "One down: said, the other changed");
            sites.Down.Add(AnimeSites.AniList);
            await Throws<AnimeSiteException>(() => keeper.EditAsync(User, 154587, null, "k", AnimeStatus.Dropped, null, null, default));
        });

        await Test("Listes d’anime : se déconnecter oublie la clé, la liste et ce qui attendait ; l’autre liste prend la suite", async () =>
        {
            var (keeper, sites, clock, file) = New();
            await Connect(keeper, AnimeSites.AniList); await Connect(keeper, AnimeSites.Mal);
            sites.Down.Add(AnimeSites.AniList); keeper.Finished(User, Frieren(2)); await keeper.FlushAsync(default);
            keeper.SignOut(User, AnimeSites.AniList);
            var state = keeper.State(User, false);
            Assert(state.Followed?.Site == "mal" && state.Sites[0] is { Connected: false, Waiting: 0 } && keeper.Kept(User, AnimeSites.AniList) is null, "Forgotten");
            Assert(!File.ReadAllText(file).Contains("anilist-key-secret", StringComparison.Ordinal), "The key is gone from the file");
            keeper.Forget(User);
            Assert(Open(file, sites, clock).State(User, false).Connected.Count == 0 && !Directory.EnumerateFiles(Path.Combine(Path.GetDirectoryName(file)!, "cache")).Any(), "Account deleted: nothing left");
        });

        await Test("Listes d’anime : « d’AniList », « de MyAnimeList »", () =>
        {
            foreach (var text in new Func<string, string>[] { AnimeText.Waiting, AnimeText.Attribution })
                Assert(text(AnimeSites.AniList) is var ani && ani.Contains("d’AniList", StringComparison.Ordinal) && !ani.Contains("de AniList", StringComparison.Ordinal) && text(AnimeSites.Mal).Contains("de MyAnimeList", StringComparison.Ordinal), text(AnimeSites.AniList));
            return Task.CompletedTask;
        });
        await Test("Page redessinée : le clavier reste sur le même bouton, ou sur celui qui a pris sa place", () =>
        {
            string?[] page = ["out-anilist", "undo-s1", "undo-s2", "mine"];
            Assert(new KeyboardPlace("undo-s2", 1).In(page) == 2, "The same button, moved");
            // « Undo » pressed on s1, gone with it: the next one, not the top of the page.
            Assert(new KeyboardPlace("undo-s1", 1).In(["out-anilist", "undo-s2", "mine"]) == 1, "The one now at its place");
            Assert(new KeyboardPlace("undo-s9", 7).In(page) == 3, "The last, when the page got shorter");
            // Two titles with the same button, and posters without an id.
            Assert(new KeyboardPlace("get", 4).In(["get", null, null, "get"]) == 3, "The nearest of the same id");
            Assert(new KeyboardPlace(null, 2).In(["get", null, null]) == 2 && new KeyboardPlace("", 1).In(["", "", ""]) == 1, "Without an id, its place");
            // « Disconnect » gone, « Connect » of the same site: there, not on the other site's button.
            Assert(new KeyboardPlace("out-anilist", 1).In(["connect-anilist", "open-mal", "out-mal"]) == 0, "The same site");
            Assert(new KeyboardPlace("get", 0).In([]) == -1, "Nothing to press");
            return Task.CompletedTask;
        });

        await Test("Listes d’anime : ajout en privé sur AniList, seulement quand on l’a choisi", async () =>
        {
            var (keeper, sites, _, _) = New();
            await Connect(keeper, AnimeSites.AniList);
            keeper.Choose(User, new(Private: true));
            keeper.Finished(User, Frieren(1)); await keeper.FlushAsync(default);
            Assert(sites.LastQuery.Contains("private:true", StringComparison.Ordinal), "Private");
        });
    }

    private sealed class AnimeClock { public DateTimeOffset Now = DateTimeOffset.UtcNow; }

    /// <summary>AniList and MyAnimeList as the extension meets them: a list each, keys that end, a site that is down or asks to wait.</summary>
    private sealed class FakeLists(AnimeClock clock) : HttpMessageHandler
    {
        public sealed record Entry(string Status, int Progress, int Score);
        public Dictionary<int, Entry> AniList { get; } = [];
        public Dictionary<int, Entry> Mal { get; } = [];
        public HashSet<string> Down { get; } = [];
        public HashSet<string> Revoked { get; } = [];
        public int Asked, Writes, Renewed, TooMany;
        public string MalKey = "mal-key-0", MalRefresh = "mal-refresh-0", LastQuery = "";
        public bool ClientRefused;
        /// <summary>Each request as it reaches the site.</summary>
        public Action<HttpRequestMessage>? Seen;
        private string? _challenge;

        private static string Name(int id) => id is 154587 or 52991 ? "Frieren" : "Anime " + id;
        private static int Episodes(int id) => id switch { 154587 or 52991 => 28, 900024 => 24, 900036 => 36, _ => 12 };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked++;
            _ = clock.Now;
            var uri = request.RequestUri!;
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            var key = request.Headers.Authorization?.Parameter;
            Seen?.Invoke(request);
            var site = uri.Host == "graphql.anilist.co" ? AnimeSites.AniList : AnimeSites.Mal;
            Assert(uri.Scheme == "https" && uri.Host is "graphql.anilist.co" or "api.myanimelist.net" or "myanimelist.net", "Only the two sites: " + uri.Host);
            if (Down.Contains(site)) return new(HttpStatusCode.ServiceUnavailable);
            if (TooMany > 0) { var wait = new HttpResponseMessage(HttpStatusCode.TooManyRequests); wait.Headers.RetryAfter = new(TimeSpan.FromSeconds(TooMany)); return wait; }
            if (site == AnimeSites.AniList)
            {
                if (key != "anilist-key-secret" || Revoked.Contains(site)) return Json("""{"errors":[{"message":"Invalid token","status":400}],"data":null}""", HttpStatusCode.BadRequest);
                return Graph(body);
            }
            if (uri.Host == "myanimelist.net") return Key(body);
            return key != MalKey ? Json("""{"error":"invalid_token"}""", HttpStatusCode.Unauthorized) : Rest(request.Method, uri, body);
        }

        private static HttpResponseMessage Json(string text, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
        private static HttpResponseMessage Json(object value) => Json(JsonSerializer.Serialize(value));

        private static object Media(int id) => new { id, idMal = (int?)null, format = "TV", status = "FINISHED", episodes = Episodes(id), duration = 24, averageScore = 91, startDate = new { year = 2023 }, title = new { romaji = Name(id), english = Name(id) }, coverImage = new { large = "https://s4.anilist.co/x.jpg" }, relations = new { edges = Array.Empty<object>() } };
        private object? Mine(int id) => AniList.TryGetValue(id, out var e) ? new { id = id * 10, status = e.Status, score = e.Score, progress = e.Progress, @private = false, updatedAt = 1766300000 } : null;

        private HttpResponseMessage Graph(string body)
        {
            using var json = JsonDocument.Parse(body);
            var query = LastQuery = json.RootElement.GetProperty("query").GetString()!;
            Assert(query.Count(x => x == '{') == query.Count(x => x == '}'), "A query whose braces match: " + query);
            var variables = json.RootElement.GetProperty("variables");
            if (query.Contains("Viewer", StringComparison.Ordinal)) return Json(new { data = new { Viewer = new { id = 7, name = "Alex", mediaListOptions = new { scoreFormat = "POINT_10" } } } });
            if (query.Contains("MediaListCollection", StringComparison.Ordinal))
                return Json(new { data = new { MediaListCollection = new { hasNextChunk = false, lists = new[] { new { entries = AniList.Select(x => new { id = x.Key * 10, status = x.Value.Status, score = x.Value.Score, progress = x.Value.Progress, @private = false, updatedAt = 1766300000, media = Media(x.Key) }) } } } } });
            if (query.Contains("DeleteMediaListEntry", StringComparison.Ordinal)) { Writes++; AniList.Remove(variables.GetProperty("id").GetInt32() / 10); return Json("""{"data":{"DeleteMediaListEntry":{"deleted":true}}}"""); }
            var id = variables.GetProperty("id").GetInt32();
            if (query.Contains("SaveMediaListEntry", StringComparison.Ordinal))
            {
                Writes++;
                AniList[id] = new(variables.GetProperty("status").GetString()!, variables.GetProperty("progress").GetInt32(), variables.GetProperty("score").GetInt32());
                return Json(new { data = new { SaveMediaListEntry = Mine(id) } });
            }
            var media = JsonSerializer.SerializeToNode(Media(id))!;
            media["mediaListEntry"] = JsonSerializer.SerializeToNode(Mine(id));
            return Json(new { data = new { Media = media } });
        }

        private HttpResponseMessage Key(string body)
        {
            var form = System.Web.HttpUtility.ParseQueryString(body);
            if (ClientRefused) return Json("""{"error":"invalid_client"}""", HttpStatusCode.Unauthorized);
            if (form["grant_type"] == "authorization_code")
            {
                _challenge = form["code_verifier"];
                Assert(form["code"] == "code-1" && _challenge is { Length: >= 43 and <= 128 } && form["redirect_uri"] == "mira://mal", "Exchange");
            }
            else
            {
                if (form["refresh_token"] != MalRefresh) return Json("""{"error":"invalid_grant"}""", HttpStatusCode.BadRequest);
                Renewed++;
            }
            MalKey = "mal-key-" + (Renewed + 1); MalRefresh = "mal-refresh-" + (Renewed + 1);
            return Json(new { token_type = "Bearer", expires_in = 31 * 86400, access_token = MalKey, refresh_token = MalRefresh });
        }

        private static object Node(int id) => new { id, title = Name(id), num_episodes = Episodes(id), media_type = "tv", status = "finished_airing", mean = 9.1, average_episode_duration = 1440, start_date = "2023-09-29" };
        private object? Status(int id) => Mal.TryGetValue(id, out var e) ? new { status = e.Status, score = e.Score, num_episodes_watched = e.Progress, is_rewatching = false, updated_at = "2026-12-20T10:00:00+00:00" } : null;

        private HttpResponseMessage Rest(HttpMethod method, Uri uri, string body)
        {
            if (uri.AbsolutePath == "/v2/users/@me") return Json(new { id = 9, name = "Alex" });
            if (uri.AbsolutePath.EndsWith("/animelist", StringComparison.Ordinal)) return Json(new { data = Mal.Keys.Select(x => new { node = Node(x), list_status = Status(x) }), paging = new { } });
            var id = int.Parse(uri.AbsolutePath.Split('/')[3], CultureInfo.InvariantCulture);
            if (method == HttpMethod.Delete) { Writes++; Mal.Remove(id); return Json("[]"); }
            if (method == HttpMethod.Patch)
            {
                Writes++;
                var form = System.Web.HttpUtility.ParseQueryString(body);
                Mal[id] = new(form["status"]!, int.Parse(form["num_watched_episodes"]!, CultureInfo.InvariantCulture), int.Parse(form["score"]!, CultureInfo.InvariantCulture));
                return Json(Status(id)!);
            }
            var node = JsonSerializer.SerializeToNode(Node(id))!;
            if (Status(id) is { } mine) node["my_list_status"] = JsonSerializer.SerializeToNode(mine);
            return Json(node);
        }
    }
}
