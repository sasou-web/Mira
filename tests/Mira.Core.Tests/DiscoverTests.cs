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
            foreach (var c in fixture["paths"]!.AsArray())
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

        await Test("Découvrir : la page faite d’une bibliothèque contre une extension simulée ; extension trop ancienne ; TMDB injoignable", async () =>
        {
            var credits = fixture["credits"]!.ToJsonString();
            var collection = fixture["collection"]!.ToJsonString();
            var calls = new List<string>();
            var failTmdb = false; var old = false;
            var handler = new Handler(request =>
            {
                var path = request.RequestUri!.PathAndQuery;
                lock (calls) calls.Add(path);
                if (path.StartsWith("/Mira/discover/api", StringComparison.Ordinal) && failTmdb) return new HttpResponseMessage(HttpStatusCode.GatewayTimeout);
                if (path == "/Mira/discover") return old ? new HttpResponseMessage(HttpStatusCode.NotFound) : JsonResponse(new { version = 1 });
                if (path.StartsWith("/Items?", StringComparison.Ordinal))
                    return JsonText("""{"Items":[{"Id":"totoro","Name":"Totoro","Type":"Movie","Genres":["Animation"],"ProviderIds":{"Tmdb":"8392"},"People":[{"Name":"Hayao Miyazaki","Id":"hm","Type":"Director"}]},{"Id":"mononoke","Name":"Mononoke","Type":"Movie","Genres":["Animation"],"ProviderIds":{"Tmdb":"128"},"People":[{"Name":"Hayao Miyazaki","Id":"hm","Type":"Director"}]},{"Id":"into","Name":"Into","Type":"Movie","Genres":["Animation"],"ProviderIds":{"Tmdb":"324857","TmdbCollection":"86311"},"People":[]}]}""");
                if (path.StartsWith("/Persons/Hayao%20Miyazaki", StringComparison.Ordinal)) return JsonText("""{"Id":"hm","Name":"Hayao Miyazaki","Type":"Person","ProviderIds":{"Tmdb":"608"}}""");
                if (path.Contains("person%2F608%2Fmovie_credits", StringComparison.Ordinal)) return JsonText(credits);
                if (path.Contains("collection%2F86311", StringComparison.Ordinal)) return JsonText(collection);
                if (path.Contains("discover%2Fmovie", StringComparison.Ordinal)) return JsonText("""{"results":[{"id":508883,"title":"The Boy and the Heron","poster_path":"/bh.jpg","release_date":"2023-07-14","popularity":50},{"id":4935,"title":"Howl's Moving Castle","poster_path":"/h.jpg","release_date":"2004-09-09","popularity":80}]}""");
                if (path.Contains("movie%2Fupcoming", StringComparison.Ordinal)) return JsonText("""{"results":[{"id":5000,"title":"Out last week","poster_path":"/o.jpg","release_date":"2026-11-27"},{"id":5001,"title":"Next month","poster_path":"/n.jpg","release_date":"2027-01-10"}]}""");
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            });
            var was = Lang.Code;
            Lang.Use(Lang.English);
            try
            {
                using var client = new JellyfinClient(new Connection("http://jellyfin.test/", "u", "Alex", "t", "device-1"), handler);
                var page = await DiscoverLoader.LoadAsync(client, today, CancellationToken.None);
                Assert(page.Rows.Select(x => x.Reason).SequenceEqual([DiscoverReason.Person, DiscoverReason.Collection, DiscoverReason.Genre, DiscoverReason.Coming]), string.Join(",", page.Rows.Select(x => x.Key)));
                Assert(page.Rows[0] is { Title: "More from Hayao Miyazaki", Why: "You have 2 of their films" } && page.Rows[0].Titles.Select(x => x.Id).SequenceEqual([129, 508883, 79]), string.Join(",", page.Rows[0].Titles.Select(x => x.Id)));
                // The Boy and the Heron is in Miyazaki's row already: the genre's keeps only Howl.
                Assert(page.Rows[2].Titles.Select(x => x.Id).SequenceEqual([4935]) && page.Rows[3].Titles.Select(x => x.Id).SequenceEqual([5001]), "Genre et sorties");
                Assert(page.Hero is { Id: 129 } && page.HeroWhy == "More from Hayao Miyazaki", "Le film en tête : le premier avec un fond, sa rangée au-dessus de son nom");
                Assert(calls.All(x => !x.Contains("api_key", StringComparison.OrdinalIgnoreCase)) && calls.Count(x => x.Contains("language=en-US", StringComparison.Ordinal)) == 4, string.Join("\n", calls));
                failTmdb = true;
                var unreachable = await Throws<DiscoverException>(() => DiscoverLoader.LoadAsync(client, today, CancellationToken.None));
                Assert(unreachable.Problem == DiscoverProblem.Unreachable, "Injoignable");
                old = true;
                Assert((await Throws<DiscoverException>(() => DiscoverLoader.LoadAsync(client, today, CancellationToken.None))).Problem == DiscoverProblem.OldExtension, "Extension trop ancienne");
            }
            finally { Lang.Use(was); }
        });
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
