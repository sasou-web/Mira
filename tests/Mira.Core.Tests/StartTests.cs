using System.Globalization;
using System.IO;
using System.Net.Http;
using Mira.Core;
using static TestSupport;

/// <summary>
/// Mira for Windows' start on the Home kept from the last time (smoothness lot 5, 2026-12-06): what the account's
/// library cache keeps for it (<see cref="KeptHome"/>), the season thumbnails it carries, the collections grouped, the
/// filters' choices, the refresh put off while the window is out of sight, and the start's timeline.
/// </summary>
internal static class StartTests
{
    private static MediaItem Film(string id, double percent = 0) => new()
    {
        Id = id, Name = id, Type = "Movie", RunTimeTicks = TimeSpan.FromMinutes(100).Ticks, ImageTags = new() { ["Primary"] = "p-" + id },
        UserData = new() { PlayedPercentage = percent, PlaybackPositionTicks = (long)(TimeSpan.FromMinutes(100).Ticks * percent / 100) },
    };
    private static MediaItem Episode(string id, string season, string? thumb) => new() { Id = id, Name = id, Type = "Episode", SeriesId = "show", SeasonId = season, SeasonThumbImageTag = thumb, UserData = new() };

    public static async Task RunAsync(TestRun run)
    {
        var Test = run.Test;
        await Test("Accueil gardé : relu entier au démarrage (lignes, prochains épisodes, bibliothèques, filtres), propre au compte et épargné par le ménage des 30 jours", () =>
        {
            var folder = Path.Combine(run.Root, "kept-home");
            var store = new LibraryStore(folder, "alice");
            var empty = store.ReadHome();
            Assert(empty.Home is null && empty.Resume.Count == 0 && empty.NextUp.Count == 0 && empty.Shelves.Count == 0 && empty.Libraries is null && empty.Choices is null && empty.Grouping is null && empty.Genres.Count == 0,
                "A cache never filled keeps nothing to draw");

            var home = new ItemsResult { Items = [Film("dune"), Film("alien")], TotalRecordCount = 240 };
            List<MediaItem> resume = [Film("arrival", 40), Episode("e2", "s1", "thumb-s1")], nextUp = [Episode("e5", "s2", "thumb-s2")], played = [Film("heat")];
            var shelves = new Dictionary<string, List<MediaItem>> { [HomeLayout.Favorites] = [Film("heat")], ["library:lib-anime"] = [Film("akira")] };
            store.SaveHome(home, resume, nextUp, played, shelves);
            store.SaveLibraries([new("lib-movies", "Films", "movies"), new("lib-anime", "Animes", "tvshows")]);
            var choices = new LibraryChoices(new CatalogFilters { Genres = ["Drame", "Comédie"], Years = [2024, 1999] }, "12.1.0");
            store.SaveChoices(choices);
            var kept = store.ReadHome();
            Assert(kept.Home is { TotalRecordCount: 240 } read && read.Items.Select(x => x.Id).SequenceEqual(["dune", "alien"]), "« Recently added » not kept as drawn");
            Assert(kept.Resume.Select(x => x.Id).SequenceEqual(["arrival", "e2"]) && kept.Resume[0].UserData.PlayedPercentage == 40 && kept.Resume[1].SeasonThumbImageTag == "thumb-s1", "The resume row lost a title, its progress or its season's thumbnail");
            Assert(kept.NextUp.Select(x => x.Id).SequenceEqual(["e5"]) && kept.PlayedLately.Select(x => x.Id).SequenceEqual(["heat"]), "The next episodes or what the account played lately were not kept: « Continue watching » moved when Jellyfin answered");
            Assert(kept.Shelves.Keys.Order().SequenceEqual([HomeLayout.Favorites, "library:lib-anime"]) && kept.Shelves["library:lib-anime"][0].Id == "akira", "The rows above the grid were not kept: they came after and pushed the page");
            Assert(kept.Libraries is [{ Id: "lib-movies", CollectionType: "movies" }, { Name: "Animes" }], "The libraries (their « New in … » rows) were not kept");
            Assert(choices.Same(kept.Choices) && kept.Choices!.ServerVersion == "12.1.0", "The filters' genres, years and server version were not kept");

            // Jellyfin did not say what was played elsewhere this time: the last answer stays.
            store.SaveHome(home, resume, [], null, shelves);
            kept = store.ReadHome();
            Assert(kept.PlayedLately.Select(x => x.Id).SequenceEqual(["heat"]) && kept.NextUp.Count == 0, "An unanswered history erased the one kept, or the next episodes stayed when Jellyfin said none");

            // Spared as "home" and "resume" are: a start after a month away still opens on its Home; a page is forgotten.
            store.Save("Movie::::recent", new ItemsResult { Items = [Film("old")] });
            store.Prune(DateTimeOffset.UtcNow.AddDays(31));
            kept = store.ReadHome();
            Assert(kept.Home is not null && kept.NextUp.Count == 0 && kept.PlayedLately.Count == 1 && kept.Shelves.Count == 2 && kept.Libraries is { Count: 2 } && kept.Choices is not null,
                "The month's prune forgot what the start draws");
            Assert(store.Load<ItemsResult>("Movie::::recent") is null, "A page not seen for a month was not forgotten");
            Assert(KeptHome.Keys.All(LibraryStore.Spared.Contains) && LibraryStore.Spared.Contains("home") && LibraryStore.Spared.Contains("resume") && LibraryStore.Spared.Contains(RecentSearches.Key),
                "A key of the kept Home is not spared by the prune: " + string.Join(", ", KeptHome.Keys.Except(LibraryStore.Spared)));

            // Another account on this PC (its own cache): nothing of Alice's Home.
            var other = new LibraryStore(folder, "bob").ReadHome();
            Assert(other.Home is null && other.Resume.Count == 0 && other.Libraries is null && other.Choices is null, "Another account's cache drew Alice's Home");
            return Task.CompletedTask;
        });
        await Test("Accueil gardé oublié : le cache redevient celui d'avant le 2026-12-06 (« Ajoutés récemment » et la reprise seuls), puis se remplit de nouveau", () =>
        {
            // --server-check opens the account so, Jellyfin stopped: its libraries and genres must then come once it answers.
            var store = new LibraryStore(Path.Combine(run.Root, "kept-forgotten"), "alice");
            List<LibrarySection> libraries = [new("lib-movies", "Films", "movies")];
            var choices = new LibraryChoices(new CatalogFilters { Genres = ["Drame"], Years = [2024] }, "12.1.0");
            store.SaveHome(new ItemsResult { Items = [Film("dune")], TotalRecordCount = 1 }, [Film("arrival", 40)], [Episode("e5", "s2", null)], [Film("heat")], new() { [HomeLayout.Favorites] = [Film("heat")] });
            store.SaveLibraries(libraries); store.SaveChoices(choices); store.SaveGenres("Movie", GenreGroups.FromTitles([["Drame"], ["Comédie"]]));
            store.SaveGrouping(CollectionShelf.Index.None, new Dictionary<string, CollectionShelf.Choice>());
            store.Save("Movie::::recent", new ItemsResult { Items = [Film("old")] });
            store.Forget(KeptHome.Keys); store.Forget([]);
            var kept = store.ReadHome();
            Assert(kept.Home is { Items: [{ Id: "dune" }] } && kept.Resume is [{ Id: "arrival" }], "« Recently added » or the resume row went with the kept Home");
            Assert(kept.NextUp.Count == 0 && kept.PlayedLately.Count == 0 && kept.Shelves.Count == 0 && kept.Libraries is null && kept.Choices is null && kept.Genres.Count == 0 && kept.Grouping is null,
                "Something of the kept Home stayed: the libraries or genres would be offered before Jellyfin answers");
            Assert(store.Load<ItemsResult>("Movie::::recent") is not null, "A page not named was forgotten");
            // Jellyfin answers the same libraries and choices: written again, though this store wrote them just before.
            store.SaveLibraries(libraries); store.SaveChoices(choices);
            kept = store.ReadHome();
            Assert(kept.Libraries is [{ Id: "lib-movies" }] && choices.Same(kept.Choices), "The same libraries and choices said again after being forgotten were not written: the next start offers none");
            return Task.CompletedTask;
        });
        await Test("Accueil gardé : les puces de genres reviennent dans la langue de Mira, les plus fréquentes d'abord, chaque page les siennes", () =>
        {
            var store = new LibraryStore(Path.Combine(run.Root, "kept-genres"), "alice");
            var movies = GenreGroups.FromTitles([["Comédie", "Drame"], ["Comedy"], ["Drame"], ["Comédie"], ["Western"]]);
            Assert(movies[0].Label == "Comédie" && movies[0].Count == 3, "French first: " + string.Join(", ", movies.Select(x => x.Label)));
            store.SaveGenres("Movie", movies);
            store.SaveGenres("Series", GenreGroups.FromTitles([["Animation"], ["Animation"]]));
            store.SaveGenres("Movie", movies);
            var kept = store.ReadHome().Genres;
            Assert(kept.Keys.Order().SequenceEqual(["Movie", "Series"]) && kept["Movie"].Select(x => (x.Label, x.Value, x.Count)).SequenceEqual(movies.Select(x => (x.Label, x.Value, x.Count))),
                "One page's chips replaced the other's, or came back otherwise than kept");
            var french = Lang.Culture;
            try
            {
                Lang.Use("en", CultureInfo.GetCultureInfo("en-US"));
                var english = store.ReadHome().Genres["Movie"];
                Assert(english[0].Label == "Comedy" && english[0].Value.Split('|').Order(StringComparer.Ordinal).SequenceEqual(["Comedy", "Comédie"]) && english.Select(x => x.Label).Contains("Drama"),
                    "Kept in French, shown in English: " + string.Join(", ", english.Select(x => x.Label)));
            }
            finally { Lang.Use("fr", french); }
            return Task.CompletedTask;
        });
        await Test("Collections groupées gardées : relues telles qu'écrites, comparées par ce que la grille en montre, demandées derrière elles", () =>
        {
            CollectionShelf.Shelf Saga(string id, string name, params MediaItem[] titles) => new(new MediaItem { Id = id, Name = name, Type = "BoxSet", ImageTags = new() { ["Primary"] = "p-" + id } }, titles);
            var index = new CollectionShelf.Index([Saga("box-dune", "Dune", Film("dune1"), Film("dune2", 50)), Saga("box-alien", "Alien", Film("alien1"), Film("alien2"), Film("alien3"))]);
            var store = new LibraryStore(Path.Combine(run.Root, "kept-grouping"), "alice");
            store.SaveGrouping(index, new Dictionary<string, CollectionShelf.Choice> { ["box-dune"] = new(true, ["dune2", "dune1"]) });
            store.Prune(DateTimeOffset.UtcNow.AddDays(31));
            var kept = store.ReadHome().Grouping;
            Assert(kept is not null && CollectionShelf.Same(index, kept.Index) && kept.Index.Of("DUNE2")?.Box.Id == "box-dune" && kept.Index.Shelves[0].Box.Id == "box-alien",
                "The grouping kept does not group the page as Jellyfin's answer did");
            Assert(kept!.Choices.TryGetValue("BOX-DUNE", out var choice) && choice.Grouped == true && choice.Order!.SequenceEqual(["dune2", "dune1"]), "The account's choices were not kept");

            // Only what the grid shows counts: a title watched further, a collection renamed or another picture regroups the page.
            Assert(CollectionShelf.Same(index, new CollectionShelf.Index(index.Shelves.Reverse())), "The same collections in another order differ");
            Assert(!CollectionShelf.Same(index, new CollectionShelf.Index([Saga("box-dune", "Dune", Film("dune1"), Film("dune2", 80)), index.Shelves[0]])), "A title watched further changed nothing");
            Assert(!CollectionShelf.Same(index, new CollectionShelf.Index([Saga("box-dune", "Dune, la saga", Film("dune1"), Film("dune2", 50)), index.Shelves[0]])), "A collection renamed changed nothing");
            Assert(!CollectionShelf.Same(index, new CollectionShelf.Index([index.Shelves[0]])) && !CollectionShelf.Same(index, CollectionShelf.Index.None), "A collection no longer grouped changed nothing");

            // Said moments ago: as it is. Kept from the last start, or older than a while: shown, then asked. A change in Mira: waited for.
            var now = DateTimeOffset.UtcNow; var age = TimeSpan.FromMinutes(10);
            Assert(CollectionShelf.Freshness(now.AddMinutes(-1), false, now, age) == CollectionShelf.Known.AsIs, "Said a minute ago, asked again");
            Assert(CollectionShelf.Freshness(null, false, now, age) == CollectionShelf.Known.ShowThenAsk && CollectionShelf.Freshness(now.AddMinutes(-11), false, now, age) == CollectionShelf.Known.ShowThenAsk,
                "Kept from the last start, or older than ten minutes: not shown at once, or not asked again");
            Assert(CollectionShelf.Freshness(now, true, now, age) == CollectionShelf.Known.Wait && CollectionShelf.Freshness(null, true, now, age) == CollectionShelf.Known.Wait,
                "A title watched or a collection grouped in Mira did not wait for Jellyfin's answer");
            return Task.CompletedTask;
        });
        await Test("Choix des filtres gardés : mêmes genres, années et version de Jellyfin, rien n'est redessiné", () =>
        {
            var kept = new LibraryChoices(new CatalogFilters { Genres = ["Drame", "Comédie"], Years = [2024, 1999] }, "12.1.0");
            Assert(kept.Same(new LibraryChoices(new CatalogFilters { Genres = ["Drame", "Comédie"], Years = [2024, 1999] }, "12.1.0")), "Equal choices in new arrays differ");
            Assert(!kept.Same(null) && !kept.Same(kept with { ServerVersion = "12.4.0" }) && !kept.Same(kept with { Filters = new() { Genres = ["Drame"], Years = [2024, 1999] } })
                && !kept.Same(kept with { Filters = new() { Genres = ["Drame", "Comédie"], Years = [2025, 2024, 1999] } }), "A new genre, year or version changed nothing");
            return Task.CompletedTask;
        });
        await Test("Vignettes de saison : celles que l'Accueil gardé porte ne sont pas redemandées à Jellyfin au démarrage", async () =>
        {
            var asked = new List<string>();
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(request =>
            {
                asked.Add(System.Web.HttpUtility.ParseQueryString(request.RequestUri!.Query)["ids"] ?? "");
                return JsonResponse(new ItemsResult { Items = [new() { Id = "s3", Type = "Season", ImageTags = new() { ["Thumb"] = "thumb-s3" } }] });
            }));
            var thumbs = new SeasonThumbs();
            thumbs.Seed([Episode("e2", "s1", "thumb-s1"), Episode("e3", "s3", null), Film("dune")]);
            var row = new List<MediaItem> { Episode("e4", "s1", null), Episode("e5", "s3", null) };
            await thumbs.LoadAsync(client, row, CancellationToken.None);
            Assert(asked.SequenceEqual(["s3"]), "Asked for: " + string.Join(" ; ", asked));
            Assert(row[0].SeasonThumbImageTag == "thumb-s1" && row[1].SeasonThumbImageTag == "thumb-s3", "A season's thumbnail is not on its episodes");
            thumbs.Clear(); asked.Clear();
            await thumbs.LoadAsync(client, [Episode("e4", "s1", null)], CancellationToken.None);
            Assert(asked.SequenceEqual(["s1"]), "Another account kept the seeded thumbnails");
        });
        await Test("Fenêtre cachée : ce que Jellyfin dit changé attend qu'elle se montre, puis une seule actualisation", () =>
        {
            var rule = new HiddenRefresh();
            Assert(rule.Changed(hidden: false) && !rule.Stale, "In sight, a change is not refreshed at once");
            Assert(!rule.Shown(), "Shown again with nothing missed, refreshed anyway");
            Assert(!rule.Changed(hidden: true) && !rule.Changed(hidden: true) && rule.Stale, "Out of sight (tray, minimized), each change refreshed a page nobody sees");
            Assert(rule.Shown() && !rule.Shown(), "Shown again: not refreshed, or refreshed twice");
            rule.Changed(hidden: true); rule.Forget();
            Assert(!rule.Shown(), "Another account refreshed what the previous one missed");
            rule.Changed(hidden: true);
            Assert(rule.Changed(hidden: false) && !rule.Shown(), "A change seen in sight after one missed: refreshed twice");
            return Task.CompletedTask;
        });
        await Test("Bandeau : un titre laissé en route par l'ouverture d'un compte ne le retient pas, une page dessinée pendant un chargement le redessine", () =>
        {
            var loads = new HeroLoads();
            Assert(!loads.Busy && loads.Ask(), "A free banner does not draw its slide");
            // The kept Home's slide loading from a stopped Jellyfin, then the account opened again (the server check's sequence).
            var kept = loads.Begin();
            Assert(loads.Busy && loads.Current(kept), "A slide loading does not hold the banner");
            loads.Leave();
            Assert(!loads.Busy && !loads.Current(kept), "A slide left behind by the account opened again keeps the banner busy: empty and still for the session");
            Assert(loads.Ask(), "The account opened again cannot draw its banner");
            var shown = loads.Begin();
            Assert(!loads.End(kept) && loads.Busy, "The slide left behind, once in, frees the banner under the new one's load or draws again");
            Assert(!loads.End(shown) && !loads.Busy, "A slide in does not free the banner, or draws again with nothing asked");
            // Jellyfin back while a slide loads: the page drawn waits, then draws the slide again (its picture and series).
            var turning = loads.Begin();
            Assert(!loads.Ask() && !loads.Ask(), "A page drawn while a slide loads starts another");
            Assert(loads.End(turning) && !loads.Busy, "A page drawn while a slide loaded is never drawn: its picture missing until the next slide");
            Assert(loads.Ask(), "Drawn again, the banner is still held");
            // A slide chosen while one loads (a bar pressed): the newest wins, and the page drawn meanwhile is drawn after it.
            var first = loads.Begin(); loads.Ask(); var pressed = loads.Begin();
            Assert(!loads.End(first) && loads.Busy, "The slide before the press frees the banner under the pressed one");
            Assert(loads.End(pressed) && !loads.Busy, "The page drawn before the press is lost");
            // Signed out with a page waiting for the slide under way: nothing of it for the next account.
            loads.Begin(); loads.Ask(); loads.Leave();
            var next = loads.Begin();
            Assert(!loads.End(next), "The previous account's page is drawn again over the next one's");
            return Task.CompletedTask;
        });
        await Test("Démarrage : chaque étape comptée une fois depuis le lancement, dans l'ordre où elle vient", () =>
        {
            var start = new DateTimeOffset(2026, 12, 6, 20, 0, 0, TimeSpan.Zero);
            var timeline = new StartupTimeline(start);
            Assert(timeline.ToString() == "start: nothing yet" && timeline.At(StartupTimeline.Loaded) is null, "Nothing timed yet: " + timeline);
            timeline.Mark(StartupTimeline.Constructor, start.AddMilliseconds(412));
            timeline.Mark(StartupTimeline.KeptHome, start.AddMilliseconds(1290));
            timeline.Mark(StartupTimeline.Loaded, start.AddMilliseconds(905.6));
            timeline.Mark(StartupTimeline.KeptHome, start.AddMilliseconds(4000));
            Assert(timeline.At(StartupTimeline.KeptHome) == TimeSpan.FromMilliseconds(1290), "A step counted again: " + timeline);
            Assert(timeline.ToString() == "start: window built 412 ms, shown 906 ms, kept Home drawn 1290 ms", timeline.ToString());
            return Task.CompletedTask;
        });
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(answer(request));
    }
}
