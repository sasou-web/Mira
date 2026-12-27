using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Mira.Core;
using Mira.Core.Discover;
using static TestSupport;

/// <summary>« Discover »: the addresses the extension lets through to TMDB, how its answers are read, which films each row keeps.</summary>
internal static class DiscoverTests
{
    private static MediaItem Film(string id, int? tmdb, int? saga = null, string[]? genres = null, params (string Name, string Type)[] people) => new()
    {
        Id = id, Name = id, Type = "Movie", Genres = genres ?? [],
        ProviderIds = new Dictionary<string, string>(StringComparer.Ordinal) { }
            .Concat(tmdb is { } t ? [new("Tmdb", t.ToString(CultureInfo.InvariantCulture))] : Array.Empty<KeyValuePair<string, string>>())
            .Concat(saga is { } s ? [new("TmdbCollection", s.ToString(CultureInfo.InvariantCulture))] : Array.Empty<KeyValuePair<string, string>>())
            .ToDictionary(x => x.Key, x => x.Value),
        People = people.Select(p => new PersonInfo { Name = p.Name, Id = "p-" + p.Name, Type = p.Type }).ToList(),
    };

    public static async Task RunAsync(TestRun run)
    {
        var Test = run.Test;
        var fixture = Fixture();
        var today = DateOnly.ParseExact(fixture["today"]!.GetValue<string>(), "yyyy-MM-dd", CultureInfo.InvariantCulture);

        await Test("Découvrir : l’extension ne laisse passer vers TMDB qu’une liste fermée d’adresses et de paramètres, jamais la clé d’un autre", () =>
        {
            foreach (var c in fixture["paths"]!.AsArray().Concat(fixture["pathsMore"]!.AsArray()))
            {
                var query = c!["query"]!.AsObject().Select(x => new KeyValuePair<string, string>(x.Key, x.Value!.GetValue<string>()));
                var sent = TmdbPaths.Api(c["path"]!.GetValue<string>(), query);
                Assert(sent == c["sent"]?.GetValue<string>(), $"{c["path"]} → {sent ?? "refusé"}");
            }
            foreach (var c in fixture["images"]!.AsArray())
                Assert((TmdbPaths.Image(c!["path"]!.GetValue<string>()) is not null) == c["ok"]!.GetValue<bool>(), c["path"]!.GetValue<string>());
            Assert(TmdbPaths.Picture("/abc.jpg", "w342") == "/t/p/w342/abc.jpg" && TmdbPaths.Picture("/abc.jpg", "original") is null && TmdbPaths.Picture(null, "w342") is null, "Image à une largeur");
            return Task.CompletedTask;
        });

        await Test("Découvrir : les films d’une personne (réalisés, jamais produits), sans ce que la bibliothèque a, sans film inconnu ni sans affiche ; ceux à venir après", () =>
        {
            var credits = JsonSerializer.Deserialize<JsonElement>(fixture["credits"]!.ToJsonString());
            var titles = Discovery.Credits(credits, director: true);
            var kept = Discovery.Keep(titles, new HashSet<int> { 128 }, new HashSet<int>(), DiscoverReason.Person, today);
            Assert(kept.Select(x => x.Id).SequenceEqual(fixture["creditsKept"]!.AsArray().Select(x => x!.GetValue<int>())), string.Join(",", kept.Select(x => x.Id)));
            var spirited = kept[0];
            Assert(spirited is { Name: "Spirited Away", OriginalName: "千と千尋の神隠し", Year: 2001, Poster: "/sa.jpg", Backdrop: "/sab.jpg" } && spirited.Genres.SequenceEqual([16, 10751, 14]), spirited.ToString());
            Assert(Discovery.Credits(credits, director: false).Select(x => x.Id).SequenceEqual([]), "Acteur : seulement les premiers rôles (order < 6)");
            return Task.CompletedTask;
        });

        await Test("Découvrir : une saga dans son ordre, sans ce qu’on a ; un film déjà dans une rangée n’est pas répété", () =>
        {
            var collection = JsonSerializer.Deserialize<JsonElement>(fixture["collection"]!.ToJsonString());
            Assert(Discovery.SagaName(collection) == "Spider-Verse Collection", "Nom de la saga");
            var owned = fixture["collectionOwned"]!.AsArray().Select(x => x!.GetValue<int>()).ToHashSet();
            var shown = new HashSet<int>();
            var kept = Discovery.Keep(Discovery.Titles(collection, "parts"), owned, shown, DiscoverReason.Collection, today);
            Assert(kept.Select(x => x.Id).SequenceEqual(fixture["collectionKept"]!.AsArray().Select(x => x!.GetValue<int>())), string.Join(",", kept.Select(x => x.Id)));
            Assert(kept[^1].Coming(today) && Discovery.Line(kept[^1], today) == Discovery.Coming(kept[^1]), "Sans date : à venir");
            Assert(Discovery.Keep(Discovery.Titles(collection, "parts"), owned, shown, DiscoverReason.Collection, today).Count == 0, "Déjà montrés");
            return Task.CompletedTask;
        });

        await Test("Découvrir : la page d’un film (durée, genres, bande-annonce officielle sur YouTube, IMDb, classement du pays)", () =>
        {
            var detail = Discovery.Detail(JsonSerializer.Deserialize<JsonElement>(fixture["detail"]!.ToJsonString()), "US")!;
            var expect = fixture["detailExpect"]!;
            Assert(detail.Runtime == expect["runtime"]!.GetValue<int>() && detail.Trailer == expect["trailer"]!.GetValue<string>() && detail.Imdb == expect["imdb"]!.GetValue<string>()
                && detail.Certification == expect["certificationUS"]!.GetValue<string>() && detail.GenreNames.SequenceEqual(expect["genres"]!.AsArray().Select(x => x!.GetValue<string>())), detail.ToString());
            Assert(Discovery.Detail(JsonSerializer.Deserialize<JsonElement>(fixture["detail"]!.ToJsonString()), "FR")!.Certification == "U", "FR");
            Assert(Discovery.Title(JsonSerializer.Deserialize<JsonElement>("""{"id":1,"title":"Show","media_type":"tv"}""")) is null
                && Discovery.Title(JsonSerializer.Deserialize<JsonElement>("""{"id":"1","title":"x"}""")) is null
                && Discovery.Title(JsonSerializer.Deserialize<JsonElement>("""{"id":2,"title":"   "}""")) is null
                && Discovery.Title(JsonSerializer.Deserialize<JsonElement>("[]")) is null, "Ni série, ni id illisible, ni sans titre");
            return Task.CompletedTask;
        });

        await Test("Découvrir : les genres de Jellyfin en anglais et en français, numérotés comme TMDB", () =>
        {
            foreach (var g in fixture["genres"]!.AsArray())
                Assert(Discovery.GenreId(g!["name"]!.GetValue<string>()) == g["id"]?.GetValue<int>(), g["name"]!.GetValue<string>());
            return Task.CompletedTask;
        });

        await Test("Découvrir : les personnes dont la bibliothèque a au moins deux films, réalisateurs et têtes d’affiche ; les sagas ; le genre le plus vu", () =>
        {
            MediaItem[] films =
            [
                Film("totoro", 8392, null, ["Animation", "Family"], ("Hayao Miyazaki", "Director"), ("Hayao Miyazaki", "Writer"), ("Chika Sakamoto", "Actor")),
                Film("kiki", 16859, null, ["Animation"], ("Hayao Miyazaki", "Director"), ("Kirsten Dunst", "Actor")),
                Film("mononoke", 128, null, ["Animation"], ("Hayao Miyazaki", "Director"), ("Kirsten Dunst", "Actor"), ("Billy Crudup", "Actor")),
                Film("into", 324857, 86311, ["Animation", "Action"], ("Bob Persichetti", "Director"), ("Shameik Moore", "Actor")),
                Film("across", 569094, 86311, ["Animation"], ("Joaquim Dos Santos", "Director"), ("Shameik Moore", "Actor")),
                Film("unknown", null, null, ["Drame"], ("Someone", "Director")),
                Film("extra", 1, null, [], ("A", "Actor"), ("B", "Actor"), ("C", "Actor"), ("Kirsten Dunst", "Actor")),
            ];
            var people = Discovery.People(films);
            Assert(people.Select(x => (x.Name, x.Owned, x.Director)).SequenceEqual([("Hayao Miyazaki", 3, true), ("Kirsten Dunst", 2, false), ("Shameik Moore", 2, false)]),
                string.Join(" | ", people));
            Assert(Discovery.Sagas(films) is [{ TmdbId: 86311, Owned: 2 }], "Spider-Verse");
            Assert(Discovery.TopGenre(films) is { Id: 16 }, "Animation");
            Assert(Discovery.Owned(films).SetEquals([8392, 16859, 128, 324857, 569094, 1]), "TMDB ids");
            return Task.CompletedTask;
        });

        await Test("Découvrir : « Obtenir » cherche le titre original en lettres latines et l’année, la bande-annonce s’ouvre sur YouTube, la ligne des faits", () =>
        {
            DiscoverTitle Title(string name, string? original, string? date, double rating = 8.5, int votes = 900) =>
                new(1, name, original, date is null ? null : DateOnly.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture), null, null, null, rating, votes, 10, [], null);
            Assert(Discovery.Query(Title("Le Voyage de Chihiro", "千と千尋の神隠し", "2001-07-20")) == "Le Voyage de Chihiro 2001", Discovery.Query(Title("Le Voyage de Chihiro", "千と千尋の神隠し", "2001-07-20")));
            Assert(Discovery.Query(Title("Les Évadés", "The Shawshank Redemption", "1994-09-23")) == "The Shawshank Redemption 1994", Discovery.Query(Title("Les Évadés", "The Shawshank Redemption", "1994-09-23")));
            Assert(Discovery.Query(Title("Dune : Deuxième partie", "Dune: Part Two", null)) == "Dune Part Two", Discovery.Query(Title("Dune : Deuxième partie", "Dune: Part Two", null)));
            var chihiro = Title("Le Voyage de Chihiro", "千と千尋の神隠し", "2001-07-20") with { Genres = [16, 14], Language = "ja" };
            var watch = Discovery.WatchTarget(chihiro, new DiscoverDetail(chihiro, 125, [], [], null, null, null, null));
            Assert(watch == new Mira.Core.TorLink.WatchNowTarget("Le Voyage de Chihiro", 2001, false, OriginalTitle: "千と千尋の神隠し", RuntimeTicks: 125 * TimeSpan.TicksPerMinute, Anime: true), watch.ToString());
            Assert(Discovery.WatchTarget(Title("Les Évadés", "The Shawshank Redemption", "1994-09-23"), null) is { Anime: false, RuntimeTicks: null, Series: false, Year: 1994 }, "watch now: a film, no length known");
            Assert(Discovery.TrailerLink("ByXuk9QqQkk")?.AbsoluteUri == "https://www.youtube.com/watch?v=ByXuk9QqQkk", "trailer");
            Assert(Discovery.TrailerLink("x\"><script>") is null && Discovery.TrailerLink(null) is null && Discovery.TrailerLink("a/b/../c") is null, "never another address");
            Assert(TmdbPaths.Size(150) == "w185" && TmdbPaths.Size(185) == "w185" && TmdbPaths.Size(300) == "w342" && TmdbPaths.Size(1920) == "w1280" && TmdbPaths.Size(1) == "w92", "sizes");
            var was = Lang.Code; Lang.Use(Lang.English);
            try
            {
                var film = Title("Spirited Away", "千と千尋の神隠し", "2001-07-20");
                var detail = new DiscoverDetail(film, 125, ["Animation", "Family", "Fantasy"], ["Hayao Miyazaki"], "ByXuk9QqQkk", "tt0245429", null, "PG");
                Assert(Discovery.Facts(film, detail, today) == "2001  ·  2 hr 5 min  ·  Animation, Family  ·  PG  ·  ★ 8.5", Discovery.Facts(film, detail, today));
                Assert(Discovery.Facts(film with { Votes = 3 }, null, today) == "2001", "a score few rated is left out: " + Discovery.Facts(film with { Votes = 3 }, null, today));
                Assert(Discovery.DirectedBy(detail) == "Directed by Hayao Miyazaki" && Discovery.DirectedBy(null) is null, "directed by");
                var coming = Title("Next", null, today.AddDays(30).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                Assert(coming.Coming(today) && Discovery.Facts(coming, null, today).StartsWith("Out ", StringComparison.Ordinal), Discovery.Facts(coming, null, today));
            }
            finally { Lang.Use(was); }
            return Task.CompletedTask;
        });

        await Test("Découvrir : une série telle que TMDB la donne (nom, première diffusion, anime), sa page (épisode, saisons, créateurs, classement du pays)", () =>
        {
            var answer = JsonSerializer.Deserialize<JsonElement>(fixture["show"]!.ToJsonString());
            var show = Discovery.Title(answer, true)!;
            Assert(show is { Show: true, Name: "Frieren: Beyond Journey's End", OriginalName: "葬送のフリーレン", Year: 2023, Key: -209867, Anime: true }, show.ToString());
            Assert(Discovery.Title(JsonSerializer.Deserialize<JsonElement>("""{"id":7,"name":"A show","media_type":"tv"}"""))?.Show == true
                && Discovery.Title(JsonSerializer.Deserialize<JsonElement>("""{"id":7,"name":"Someone","media_type":"person"}""")) is null, "media_type");
            var was = Lang.Code; Lang.Use(Lang.English);
            try
            {
                var detail = Discovery.Detail(answer, "FR", show: true)!;
                Assert(detail is { Runtime: 24, Seasons: 2, Certification: "12", Trailer: "qgQRSAxAU4o" } && Discovery.DirectedBy(detail) == "Created by Kanehito Yamada", detail.ToString());
                Assert(Discovery.Facts(show, detail, today) == "2023  ·  2 seasons  ·  Animation, Sci-Fi & Fantasy  ·  12  ·  ★ 8.8", Discovery.Facts(show, detail, today));
                Assert(Discovery.Query(show) == "Frieren Beyond Journey's End", Discovery.Query(show));
            }
            finally { Lang.Use(was); }
            Assert(Discovery.Owned([Film("f", 129), new MediaItem { Id = "s", Name = "s", Type = "Series", ProviderIds = new Dictionary<string, string> { ["Tmdb"] = "129" } }]).SetEquals([129, -129]),
                "Le film 129 et la série 129 sont deux titres");
            return Task.CompletedTask;
        });

        await Test("Découvrir : le choix de la semaine (connu, sorti, avec un fond et un résumé), le même toute la semaine, un autre le lundi suivant", () =>
        {
            DiscoverTitle T(int id, double rating, int votes, string? backdrop = "/b.jpg", string? release = "2020-01-01", bool show = false) =>
                new(id, "t" + id, null, release is null ? null : DateOnly.ParseExact(release, "yyyy-MM-dd", CultureInfo.InvariantCulture), "Summary", "/p.jpg", backdrop, rating, votes, 10, [], "en", show);
            var picks = new List<DiscoverPick>
            {
                new(T(1, 8.0, 5000), "a"), new(T(2, 7.9, 4800), "b"), new(T(3, 6.0, 4000), "c"), new(T(4, 9.9, 50), "obscure"),
                new(T(5, 9.0, 9000, backdrop: null), "no picture"), new(T(6, 9.0, 9000, release: "2030-01-01"), "to come"), new(T(7, 4.0, 300, show: true), "a show"),
            };
            var monday = new DateOnly(2026, 12, 7);
            var week = Enumerable.Range(0, 7).Select(d => Magazine.Pick(picks, DiscoverKind.All, monday.AddDays(d))!.Title.Id).Distinct().ToList();
            Assert(week.Count == 1 && week[0] is 1 or 2, "Une semaine, un choix : " + string.Join(",", week));
            var next = Magazine.Pick(picks, DiscoverKind.All, monday.AddDays(7))!.Title.Id;
            Assert(next is 1 or 2 && next != week[0], "Le lundi suivant, l’autre des deux meilleurs : " + next);
            Assert(Magazine.Pick(picks, DiscoverKind.Shows, monday)?.Title.Id == 7 && Magazine.Pick(picks, DiscoverKind.Anime, monday) is null, "Par onglet");
            Assert(Magazine.Week(new DateOnly(2026, 12, 13)) == monday && Magazine.Week(monday) == monday, "La semaine commence le lundi");
            return Task.CompletedTask;
        });

        await Test("Découvrir : « Surprends-moi » tire les mieux notés plus souvent, jamais deux fois de suite le même, garde les 4 derniers ; « Moins de 2 h » ; les refus gardés sur Jellyfin", () =>
        {
            SurpriseDraw D(int id, double rating, int votes, bool show = false, int[]? genres = null) =>
                new(new(id, "t" + id, null, new DateOnly(2020, 1, 1), "Summary", "/p.jpg", "/b.jpg", rating, votes, 10, genres ?? [], "en", show), "why");
            var pool = new List<SurpriseDraw> { D(1, 8.5, 20000), D(2, 8.0, 15000), D(3, 2.0, 15), D(4, 7.0, 3000, show: true) };
            var random = new Random(7);
            var counts = new Dictionary<int, int>();
            var recent = new List<int>();
            for (var i = 0; i < 400; i++)
            {
                var drawn = Surprise.Draw(pool, recent, random)!;
                Assert(recent.Count == 0 || drawn.Title.Key != recent[^1], "Jamais deux fois de suite");
                counts[drawn.Title.Id] = counts.GetValueOrDefault(drawn.Title.Id) + 1;
                recent = [drawn.Title.Key];
            }
            Assert(counts[1] > counts[3] && counts[2] > counts[3], "Les mieux notés plus souvent : " + string.Join(",", counts));
            Assert(Surprise.Draw(pool, [1, 2, 3], random)!.Title.Id == 4, "Pas un titre déjà tiré tant qu’il en reste un autre");
            Assert(Surprise.Draw(pool, [1, 2, 3, -4], random)!.Title.Key != -4 && Surprise.Draw([], [], random) is null, "Tout tiré : on recommence, sans répéter le dernier");
            Assert(Surprise.Draw([pool[0]], [1], random)?.Title.Id is null, "Un seul titre, déjà montré : rien d’autre");
            var earlier = new List<SurpriseDraw>();
            foreach (var x in pool.Append(pool[0]).Append(pool[1])) earlier = [.. Surprise.Remember(earlier, x)];
            Assert(earlier.Select(x => x.Title.Key).SequenceEqual([3, -4, 1, 2]), "Les 4 derniers, chacun une fois : " + string.Join(",", earlier.Select(x => x.Title.Key)));
            DiscoverDetail Detail(SurpriseDraw draw, int? minutes) => new(draw.Title, minutes, [], [], null, null, null, null);
            Assert(Surprise.Fits(Detail(pool[0], 150), SurpriseLength.Any) && !Surprise.Fits(Detail(pool[0], 150), SurpriseLength.Short) && Surprise.Fits(Detail(pool[0], 120), SurpriseLength.Short)
                && !Surprise.Fits(Detail(pool[3], 30), SurpriseLength.Short) && Surprise.Fits(Detail(pool[3], 300), SurpriseLength.Any) && Surprise.Fits(Detail(pool[0], null), SurpriseLength.Short),
                "Moins de 2 h : des films seulement, jamais une série (Dell, 2026-12-11)");
            var text = Surprise.Refuse([5, -6], 7);
            Assert(Surprise.Read(JsonValue.Create(text)).SequenceEqual([5, -6, 7]) && Surprise.Read(JsonValue.Create(Surprise.Forgive([5, -6, 7], -6))).SequenceEqual([5, 7]), text);
            Assert(Surprise.Read(JsonValue.Create(Surprise.Refuse([.. Enumerable.Range(1, Surprise.MaxRefused)], 9999))) is { Count: Surprise.MaxRefused } kept && kept[0] == 2 && kept[^1] == 9999, "Les plus récents gardés");
            Assert(Surprise.Read(JsonValue.Create("{oops")).Count == 0 && Surprise.Read(null).Count == 0 && Surprise.Read(JsonNode.Parse("[1,\"x\",0,2]")).SequenceEqual([1, 2]), "Illisible = rien");
            var page = new DiscoverPage(null, null, [], new HashSet<int>()) { Genre = ("Animation", 16) };
            Assert(Surprise.Why(page, D(8, 7, 900, genres: [16, 10751]).Title, "By X") == "Animation, comme la plupart de ce que tu regardes" && Surprise.Why(page, pool[0].Title, "By X") == "By X", "La raison");
            var picked = page with { Picks = pool.Select(x => new DiscoverPick(x.Title, x.Why)).ToList() };
            Assert(Surprise.Pool(picked, DiscoverKind.All, new HashSet<int>(), today).Any(x => x.Title.Show)
                && Surprise.Pool(picked, DiscoverKind.All, new HashSet<int>(), today, SurpriseLength.Short).Select(x => x.Title.Key).SequenceEqual([1, 2, 3]), "Moins de 2 h : la série sort du tirage");
            return Task.CompletedTask;
        });

        await Test("Découvrir : genres et noms dans la langue de Mira, « 2 hr » sans « 0 min » (Dell, 2026-12-11)", () =>
        {
            MediaItem[] drama = [new() { Type = "Movie", Genres = ["Drame"] }, new() { Type = "Movie", Genres = ["Drame", "Crime"] }];
            Assert(Discovery.TopGenre(drama) is ("Drame", 18) && Discovery.GenreName(10765, "x") == "Science-Fiction & Fantastique" && Discovery.GenreName(4242, "Kids") == "Kids", "Français");
            var was = Lang.Code; Lang.Use(Lang.English);
            try
            {
                Assert(Discovery.TopGenre(drama) is ("Drama", 18) && Discovery.GenreRow(Discovery.TopGenre(drama)!.Value.Name) == "Popular in Drama", "Jellyfin’s « Drame » in Mira in English: " + Discovery.TopGenre(drama));
                Assert(Magazine.TopShowGenre([new MediaItem { Type = "Series", Genres = ["Science-Fiction"] }]) is ("Sci-Fi & Fantasy", 10765), "Series’ genre by its TMDB number");
                // Series' own genres, by TMDB's names in either language: counted, and brought to one number before the count.
                MediaItem Shows(params string[] genres) => new() { Type = "Series", Genres = [.. genres] };
                (string, int)? Top(int many, string[] most, int few, params string[] others) => Magazine.TopShowGenre([.. Enumerable.Repeat(Shows(most), many), .. Enumerable.Repeat(Shows(others), few)]);
                Assert(Top(8, ["Sci-Fi & Fantasy", "Action & Adventure"], 3, "Comedy") is ("Action & Adventure", 10759) && Top(8, ["Sci-Fi & Fantasy"], 3, "Comedy") is ("Sci-Fi & Fantasy", 10765)
                    && Top(8, ["Science-Fiction & Fantastique"], 2, "Drame") is ("Sci-Fi & Fantasy", 10765) && Top(3, ["Kids"], 1, "Comedy") is ("Kids", 10762) && Top(8, ["Sci-Fi & Fantasy", "Drama"], 1, "Drama") is ("Drama", 18), "A genre only series have: " + Top(8, ["Sci-Fi & Fantasy", "Action & Adventure"], 3, "Comedy"));
                Assert(Magazine.TopShowGenre([Shows("Science Fiction", "Fantasy"), Shows("Sci-Fi"), Shows("Comedy"), Shows("Comedy")]) is ("Comedy", 35), "Counted once per series");
                Assert(MediaItem.FormatDuration(TimeSpan.FromMinutes(120)) == "2 hr" && MediaItem.FormatDuration(TimeSpan.FromMinutes(125)) == "2 hr 5 min" && MediaItem.FormatDuration(TimeSpan.FromMinutes(59)) == "59 min",
                    MediaItem.FormatDuration(TimeSpan.FromMinutes(120)));
            }
            finally { Lang.Use(was); }
            Assert(Discovery.Latin("Pedro Almodóvar") && Discovery.Latin("Bong Joon-ho") && Discovery.Latin("Nguyễn") && !Discovery.Latin("梅津泰臣") && !Discovery.Latin("Хабенский"), "Latin letters");
            JsonElement Person(string json) => JsonSerializer.Deserialize<JsonElement>(json);
            Assert(Discovery.PersonName("Hayao Miyazaki", null) == "Hayao Miyazaki" && Discovery.PersonName("梅津泰臣", null) == "梅津泰臣", "Kept when nothing better");
            Assert(Discovery.PersonName("梅津泰臣", Person("""{"name":"Yasuomi Umetsu","also_known_as":["梅津泰臣"]}""")) == "Yasuomi Umetsu", "TMDB’s name");
            Assert(Discovery.PersonName("梅津泰臣", Person("""{"name":"梅津泰臣","also_known_as":["うめつ やすおみ"," Yasuomi Umetsu "]}""")) == "Yasuomi Umetsu", "One of its other names");
            Assert(Discovery.PersonName("梅津泰臣", Person("""{"name":"梅津泰臣","also_known_as":[]}""")) == "梅津泰臣", "None in Latin letters");
            return Task.CompletedTask;
        });

        await Test("Découvrir : ce que « Parce que tu as regardé » prend (vus ou aimés, le dernier vu d’abord), les ambiances, l’anime de la bibliothèque", () =>
        {
            MediaItem Seen(string id, string type, int tmdb, int daysAgo = -1, bool favorite = false, bool played = true) => new()
            {
                Id = id, Name = id, Type = type, ProviderIds = new Dictionary<string, string> { ["Tmdb"] = tmdb.ToString(CultureInfo.InvariantCulture) },
                UserData = new UserData { Played = played, IsFavorite = favorite, LastPlayedDate = daysAgo < 0 ? null : DateTimeOffset.UnixEpoch.AddYears(56).AddDays(-daysAgo) },
            };
            var seeds = Magazine.Seeds([Seen("old", "Movie", 1, 30), Seen("liked", "Movie", 2, favorite: true, played: false), Seen("last", "Movie", 3, 1), Seen("unseen", "Movie", 4, played: false),
                Seen("frieren", "Series", 5, 2), Seen("arcane", "Series", 6, 9)]);
            Assert(seeds.Select(x => x.Item.Id).SequenceEqual(["last", "old", "frieren"]), string.Join(",", seeds.Select(x => x.Item.Id)));
            Assert(Magazine.Moods.Count == 5 && Magazine.Moods.All(m => TmdbPaths.Api("/3/discover/movie", m.Query.Append(new("sort_by", "popularity.desc")).Append(new("language", "en-US"))) is not null), "Ambiances : des requêtes permises");
            Assert(Magazine.HasAnime([new MediaItem { Type = "Series", Genres = ["Animation"] }]) && Magazine.HasAnime([new MediaItem { Type = "Movie", Genres = ["Anime"] }])
                && !Magazine.HasAnime([new MediaItem { Type = "Movie", Genres = ["Animation"] }]), "Anime");
            Assert(Magazine.TopShowGenre([new MediaItem { Type = "Series", Genres = ["Science-Fiction"] }]) is { Id: 10765 }, "Genres des séries");
            return Task.CompletedTask;
        });

        await Test("Découvrir : un titre une seule fois par page, le Top 10 et les sagas entiers", () =>
        {
            foreach (var c in fixture["issue"]!.AsArray())
            {
                List<int> Ids(JsonNode? list) => list!.AsArray().Select(x => x!.GetValue<int>()).ToList();
                var coming = Ids(c!["coming"]);
                DiscoverTitle Of(int id) => new(id, $"Film {id}", null, coming.Contains(id) ? today.AddDays(id) : new DateOnly(2020, 1, 1), "Summary", "/p.jpg", "/b.jpg", 7.5, 1000, 10, [], "en");
                var person = new DiscoverPerson("Alex", null, 1, 3, true);
                var rows = c["rows"]!.AsArray().Select((row, i) => new DiscoverRow(Enum.Parse<DiscoverReason>(row!["reason"]!.GetValue<string>(), ignoreCase: true), $"row {i}", $"Row {i}", "", Ids(row["titles"]).Select(Of).ToList())
                { Person = row["reason"]!.GetValue<string>() == "person" ? person : null }).ToList();
                var page = new DiscoverPage(null, null, rows, new HashSet<int>())
                {
                    Picks = [new(Of(c["pick"]!.GetValue<int>()), "why")], Trending = Ids(c["trending"]).Select(Of).ToList(), Coming = coming.Select(x => new DiscoverPick(Of(x), "why")).ToList(),
                    Sagas = c["saga"]?.GetValue<int>() is { } next ? [new DiscoverSagaCard(7, "Saga", 1, 2, Of(next), "/s.jpg")] : [],
                };
                var issue = Magazine.Issue(page, DiscoverKind.All, today); var expect = c["expect"]!;
                static string Said(IEnumerable<IEnumerable<int>> lists) => string.Join(" | ", lists.Select(x => string.Join(",", x)));
                IEnumerable<IEnumerable<int>> shown = [[issue.Trending!.Title.Id], issue.Top.Select(x => x.Id), issue.Focus!.Titles.Select(x => x.Id), [issue.Focus.Left], issue.Coming.Select(x => x.Title.Id), .. issue.Rows.Select(x => x.Titles.Select(t => t.Id))];
                IEnumerable<IEnumerable<int>> meant = [[expect["number1"]!.GetValue<int>()], Ids(expect["top"]), Ids(expect["focus"]), [expect["left"]!.GetValue<int>()], Ids(expect["coming"]), .. expect["rows"]!.AsArray().Select(Ids)];
                Assert(Said(shown) == Said(meant), $"{c["what"]}\n  shown: {Said(shown)}\n  meant: {Said(meant)}");
            }
            return Task.CompletedTask;
        });
        await Test("Découvrir : « La une » faite d’une bibliothèque contre une extension simulée ; chaque onglet ; extension trop ancienne ; TMDB injoignable", async () =>
        {
            var credits = fixture["credits"]!.ToJsonString();
            var collection = fixture["collection"]!.ToJsonString();
            var calls = new List<string>();
            var failTmdb = false; var old = false; var slow = false;
            string Films(int from, int count, string extra = "") => string.Join(",", Enumerable.Range(from, count).Select(i =>
                $$"""{"id":{{i}},"title":"Film {{i}}","poster_path":"/p{{i}}.jpg","backdrop_path":"/b{{i}}.jpg","overview":"About {{i}}","release_date":"2019-03-0{{i % 9 + 1}}","vote_count":{{300 + i}},"vote_average":7.1,"popularity":{{(1000 - i).ToString(System.Globalization.CultureInfo.InvariantCulture)}}{{extra}}}"""));
            string Shows(int from, int count, string language = "en") => string.Join(",", Enumerable.Range(from, count).Select(i =>
                $$"""{"id":{{i}},"name":"Show {{i}}","poster_path":"/s{{i}}.jpg","backdrop_path":"/sb{{i}}.jpg","first_air_date":"2021-05-01","vote_count":500,"vote_average":8,"original_language":"{{language}}","genre_ids":[16]}"""));
            const string movie = ",\"media_type\":\"movie\"";
            var handler = new Handler(request =>
            {
                var path = request.RequestUri!.PathAndQuery;
                lock (calls) calls.Add(path);
                if (path.StartsWith("/Mira/discover/api", StringComparison.Ordinal) && failTmdb) return new HttpResponseMessage(HttpStatusCode.GatewayTimeout);
                // The client's 12 s passed (HttpClient's timeout: a TaskCanceledException nobody asked for) on one row and on a person.
                if (slow && (path.Contains("movie%2Fupcoming", StringComparison.Ordinal) || path.StartsWith("/Persons/", StringComparison.Ordinal)))
                    throw new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout of 12 seconds elapsing.", new TimeoutException());
                if (path == "/Mira/discover") return old ? new HttpResponseMessage(HttpStatusCode.NotFound) : JsonResponse(new { version = 1 });
                if (path.StartsWith("/Items?", StringComparison.Ordinal))
                    return JsonText("""{"Items":[{"Id":"totoro","Name":"Totoro","Type":"Movie","Genres":["Animation"],"ProviderIds":{"Tmdb":"8392"},"People":[{"Name":"Hayao Miyazaki","Id":"hm","Type":"Director"}],"UserData":{"Played":true,"LastPlayedDate":"2026-12-01T20:00:00Z"}},{"Id":"mononoke","Name":"Mononoke","Type":"Movie","Genres":["Animation"],"ProviderIds":{"Tmdb":"128"},"People":[{"Name":"Hayao Miyazaki","Id":"hm","Type":"Director"}]},{"Id":"into","Name":"Into","Type":"Movie","Genres":["Animation"],"ProviderIds":{"Tmdb":"324857","TmdbCollection":"86311"},"People":[]},{"Id":"frieren","Name":"Frieren","Type":"Series","Genres":["Animation"],"ProviderIds":{"Tmdb":"209867"},"UserData":{"PlayedPercentage":40}}]}""");
                if (path.StartsWith("/Persons/Hayao%20Miyazaki", StringComparison.Ordinal)) return JsonText("""{"Id":"hm","Name":"Hayao Miyazaki","Type":"Person","ProviderIds":{"Tmdb":"608"}}""");
                if (path.Contains("person%2F608%2Fmovie_credits", StringComparison.Ordinal)) return JsonText(credits);
                if (path.Contains("collection%2F86311", StringComparison.Ordinal)) return JsonText(collection);
                if (path.Contains("movie%2F8392%2Frecommendations", StringComparison.Ordinal)) return JsonText($$"""{"results":[{{Films(600, 5)}}]}""");
                if (path.Contains("tv%2F209867%2Frecommendations", StringComparison.Ordinal)) return JsonText($$"""{"results":[{{Shows(700, 4, "ja")}}]}""");
                if (path.Contains("trending%2Fall%2Fweek", StringComparison.Ordinal))
                    return JsonText(path.Contains("page=2", StringComparison.Ordinal) ? """{"results":[{"id":9,"name":"Someone","media_type":"person"}]}""" : $$"""{"results":[{{Films(800, 6, movie)}},{"id":8392,"title":"Totoro","media_type":"movie","poster_path":"/t.jpg"}]}""");
                if (path.Contains("discover%2Ftv", StringComparison.Ordinal)) return JsonText($$"""{"results":[{{Shows(900, 3, "ja")}}]}""");
                if (path.Contains("discover%2Fmovie", StringComparison.Ordinal) && path.Contains("with_genres=16", StringComparison.Ordinal))
                    return JsonText("""{"results":[{"id":508883,"title":"The Boy and the Heron","poster_path":"/bh.jpg","release_date":"2023-07-14","popularity":50},{"id":4935,"title":"Howl's Moving Castle","poster_path":"/h.jpg","release_date":"2004-09-09","popularity":80}]}""");
                if (path.Contains("discover%2Fmovie", StringComparison.Ordinal)) return JsonText($$"""{"results":[{{Films(1000, 7)}}]}""");
                if (path.Contains("movie%2Fupcoming", StringComparison.Ordinal))
                    return JsonText("""{"results":[{"id":5000,"title":"Out last week","poster_path":"/o.jpg","backdrop_path":"/ob.jpg","release_date":"2026-11-27"},{"id":5001,"title":"Next month","poster_path":"/n.jpg","backdrop_path":"/nb.jpg","release_date":"2027-01-10"},{"id":5002,"title":"No picture","poster_path":"/n.jpg","release_date":"2027-01-11"},{"id":5003,"title":"Next week","poster_path":"/w.jpg","backdrop_path":"/wb.jpg","release_date":"2026-12-11"}]}""");
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            });
            var was = Lang.Code;
            Lang.Use(Lang.English);
            try
            {
                using var client = new JellyfinClient(new Connection("http://jellyfin.test/", "u", "Alex", "t", "device-1"), handler);
                var page = await DiscoverLoader.LoadAsync(client, today, CancellationToken.None);
                Assert(page is { Films: 3, Shows: 1 }, "3 films, 1 série");
                Assert(page.Rows.Select(x => x.Key).SequenceEqual(["person:Hayao Miyazaki", "because:8392", "because-tv:209867", "anime", "coming"]), string.Join(",", page.Rows.Select(x => x.Key)));
                Assert(page.Rows[0] is { Title: "More from Hayao Miyazaki", Why: "You have 2 of their films", Person.Name: "Hayao Miyazaki" } && page.Rows[0].Titles.Select(x => x.Id).SequenceEqual([129, 508883, 79]),
                    string.Join(",", page.Rows[0].Titles.Select(x => x.Id)));
                // The saga lacks two parts, one out: its card, never a row of one poster; the genre's row keeps only Howl: left out too.
                Assert(page.Sagas is [{ TmdbId: 86311, Owned: 1, Out: 2, Next.Id: 569094 }], string.Join(",", page.Sagas));
                Assert(page.Rows[1] is { Title: "Because you watched Totoro" } && page.Rows[2].Titles.All(x => x.Show) && page.Rows[3].Titles.Select(x => x.Id).SequenceEqual([900, 901, 902]), "Recommandations et anime");
                // What comes out: across, so a backdrop and a date are needed (Miyazaki's next one and the saga's have neither), the nearest first.
                Assert(page.Coming.Select(x => (x.Title.Id, x.Why)).SequenceEqual([(5003, "In cinemas"), (5001, "In cinemas")]) && page.Rows[4].Notes?[5003] == "In cinemas",
                    "Bientôt : " + string.Join(",", page.Coming.Select(x => (x.Title.Id, x.Why))));
                Assert(page.Trending.Select(x => x.Id).SequenceEqual(Enumerable.Range(800, 6)), "Tendances sans ce qu’on a ni les personnes : " + string.Join(",", page.Trending.Select(x => x.Id)));
                Assert(page.Moods.Count == 5 && page.Moods.All(m => m.Titles.Count == 7), "Ambiances");
                var all = Magazine.Issue(page, DiscoverKind.All, today);
                Assert(all.Focus is { Person.Name: "Hayao Miyazaki", Left: 2 } && all.Rows.All(x => x.Reason != DiscoverReason.Person) && all.Top.Count == 6 && all.Moods.Count == 5, "Tout");
                Assert(all.Pick is { } pick && page.Hero?.Id == pick.Title.Id && pick.Title.Votes >= Magazine.PickVotes && pick.Title.Backdrop is not null, "Le choix de la semaine : " + all.Pick);
                Assert(all.Trending is { } number1 && number1.Title.Id != all.Pick!.Title.Id, "N° 1 à côté, jamais le choix lui-même");
                var anime = Magazine.Issue(page, DiscoverKind.Anime, today);
                Assert(anime.Rows.Select(x => x.Key).SequenceEqual(["because-tv:209867", "anime"]) && anime.Top.Count == 0 && anime.Moods.Count == 0 && anime.Focus is null && anime.Saga is null, "Anime : " + string.Join(",", anime.Rows.Select(x => x.Key)));
                Assert(Magazine.Issue(page, DiscoverKind.Shows, today).Empty, "Séries : rien de non-anime ici");
                var surprise = Surprise.Pool(page, DiscoverKind.All, new HashSet<int>(), today);
                Assert(surprise.Count > 10 && surprise.DistinctBy(x => x.Title.Key).Count() == surprise.Count && surprise.All(x => !page.Owned.Contains(x.Title.Key) && !x.Title.Coming(today) && x.Title.Backdrop is not null),
                    "Surprends-moi : chaque titre une fois, sorti, absent de la bibliothèque");
                Assert(surprise.First(x => x.Title.Id == 600).Why == "Because you watched Totoro" && surprise.First(x => x.Title.Id == 800).Why == "Most watched this week", "La raison de la page");
                var refusedOne = Surprise.Pool(page, DiscoverKind.All, new HashSet<int> { 600 }, today);
                Assert(refusedOne.Count == surprise.Count - 1 && refusedOne.All(x => x.Title.Id != 600), "« Pas mon genre » sort le titre du tirage");
                Assert(Surprise.Pool(page, DiscoverKind.Anime, new HashSet<int>(), today).All(x => x.Title.Anime), "Par onglet");
                var shortPool = Surprise.Pool(page, DiscoverKind.All, new HashSet<int>(), today, SurpriseLength.Short);
                Assert(shortPool.Count > 0 && shortPool.All(x => !x.Title.Show), "Moins de 2 h : aucune série dans le tirage " + shortPool.Count + "/" + surprise.Count(x => x.Title.Show));
                var reel = Surprise.Reel(shortPool, page, SurpriseLength.Short);
                var shortMood = page.Moods.First(x => x.Key == "short").Titles.Select(x => x.Key).ToHashSet();
                Assert(reel.Count > 0 && reel.All(x => shortMood.Contains(x.Title.Key)) && Surprise.Reel(surprise, page, SurpriseLength.Any) == surprise, "Le défilé de « Moins de 2 h » : des films courts connus");
                // « Shows » with « Under 2 hr »: always empty, and said so (never « come back next week », GPT-C07).
                Assert(Surprise.Pool(page, DiscoverKind.Shows, new HashSet<int>(), today, SurpriseLength.Short).Count == 0
                    && Surprise.Nothing(DiscoverKind.Shows, SurpriseLength.Short).Title == "No series under 2 hr" && !Surprise.Nothing(DiscoverKind.Shows, SurpriseLength.Short).Text.Contains("next week", StringComparison.Ordinal)
                    && Surprise.Nothing(DiscoverKind.Movies, SurpriseLength.Short).Title == "Nothing left to draw", "Shows under 2 hr: " + Surprise.Nothing(DiscoverKind.Shows, SurpriseLength.Short));
                Assert(all.Moods.All(m => m.Cover is { } cover && m.Titles.Contains(cover)) && all.Moods.All(m => m.Cover!.Backdrop != all.Pick!.Title.Backdrop && m.Cover.Backdrop != all.Trending?.Title.Backdrop),
                    "Ambiances : jamais l’image du choix de la semaine ni du n° 1 : " + string.Join(",", all.Moods.Select(m => m.Cover?.Id)));
                Assert(calls.All(x => !x.Contains("api_key", StringComparison.OrdinalIgnoreCase)) && calls.Where(x => x.Contains("discover/api", StringComparison.Ordinal)).All(x => x.Contains("language=en-US", StringComparison.Ordinal)),
                    string.Join("\n", calls));
                Assert(calls.Count(x => x.StartsWith("/Items?", StringComparison.Ordinal)) == 1 && calls.First(x => x.StartsWith("/Items?", StringComparison.Ordinal)).EndsWith("startIndex=0&limit=50", StringComparison.Ordinal),
                    "The library by pages of 50, one page here");
                // One row too slow leaves only that row out (GPT-C03): the page stays.
                slow = true;
                var slowPage = await DiscoverLoader.LoadAsync(client, today, CancellationToken.None);
                Assert(slowPage.Coming.Count == 0 && slowPage.Trending.Count == 6 && slowPage.Rows.All(x => x.Reason != DiscoverReason.Person), "A slow row is left out: " + string.Join(",", slowPage.Rows.Select(x => x.Key)));
                using (var gone = new CancellationTokenSource())
                {
                    gone.Cancel();
                    await Throws<OperationCanceledException>(() => DiscoverLoader.LoadAsync(client, today, gone.Token));
                }
                slow = false;
                failTmdb = true;
                var unreachable = await Throws<DiscoverException>(() => DiscoverLoader.LoadAsync(client, today, CancellationToken.None));
                Assert(unreachable.Problem == DiscoverProblem.Unreachable, "Injoignable");
                old = true;
                Assert((await Throws<DiscoverException>(() => DiscoverLoader.LoadAsync(client, today, CancellationToken.None))).Problem == DiscoverProblem.OldExtension, "Extension trop ancienne");
            }
            finally { Lang.Use(was); }
        });
        await Test("Choix gardés sur Jellyfin : deux « Pas mon genre » et un regroupement croisés gardent tous les trois", CrossedChoicesAsync);
        await Test("Découvrir lit la bibliothèque par pages de 50, et s'arrête si Jellyfin ignore startIndex", PagedLibraryAsync);
    }

    /// <summary>120 titles in pages of 50 (three asks, each title once); a server that ignores startIndex ends the read.</summary>
    public static async Task PagedLibraryAsync()
    {
        foreach (var ignores in new[] { false, true })
        {
            var asks = new List<string>();
            var handler = new Handler(request =>
            {
                var query = request.RequestUri!.Query;
                lock (asks) asks.Add(query);
                var start = ignores ? 0 : int.Parse(System.Text.RegularExpressions.Regex.Match(query, "startIndex=(\\d+)").Groups[1].Value, CultureInfo.InvariantCulture);
                var items = Enumerable.Range(start, Math.Max(0, Math.Min(50, 120 - start))).Select(i => $$"""{"Id":"t{{i}}","Name":"Title {{i}}","Type":"Movie"}""");
                return JsonText("{\"Items\":[" + string.Join(",", items) + "]}");
            });
            using var client = new JellyfinClient(new Connection("http://jellyfin.test/", "u", "Alex", "t", "device-1"), handler);
            var all = await client.DiscoverFilmsAsync();
            Assert(ignores ? all.Count == 50 && asks.Count == 2 : all.Count == 120 && asks.Count == 3 && all.Select(x => x.Id).Distinct().Count() == 120 && asks[2].Contains("startIndex=100&limit=50", StringComparison.Ordinal),
                $"{(ignores ? "startIndex ignored" : "three pages")}: {all.Count} titles, {asks.Count} asks");
        }
    }

    /// <summary>Two « Not my kind » at once, and a collection's choice: each keeps what the others wrote (C1-3).</summary>
    public static async Task CrossedChoicesAsync()
    {
        var stored = """{"Id":"mira","CustomPrefs":{"mira.choices":"{}"}}""";
        var reads = 0;
        var handler = new AsyncHandler(async request =>
        {
            if (request.Method == HttpMethod.Post) { var sent = await request.Content!.ReadAsStringAsync(); lock (handlerGate) stored = sent; return new HttpResponseMessage(HttpStatusCode.NoContent); }
            string answer; lock (handlerGate) answer = stored;
            // The first read answers late, as far from home: the second change used to start meanwhile from the same document.
            if (Interlocked.Increment(ref reads) == 1) await Task.Delay(300);
            return JsonText(answer);
        });
        using var client = new JellyfinClient(new Connection("http://jellyfin.test/", "u", "Alex", "t", "device-1"), handler);
        await Task.WhenAll(client.SetNotMyKindAsync(101, true), client.SetNotMyKindAsync(202, true), client.SetShelfChoiceAsync("box", x => x with { Grouped = false }));
        var kept = await client.NotMyKindAsync();
        var shelves = await client.ShelfChoicesAsync();
        Assert(kept.Contains(101) && kept.Contains(202) && shelves.ContainsKey("box") && stored.Contains("mira.choices", StringComparison.Ordinal),
            "Crossed changes: " + stored);
    }
    private static readonly object handlerGate = new();

    private sealed class AsyncHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => answer(request);
    }

    private static HttpResponseMessage JsonText(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(answer(request));
    }

    private static JsonNode Fixture()
    {
        var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
        return JsonNode.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "discover.json")))!;
    }
}
