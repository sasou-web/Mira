using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Mira.Core;
using Mira.Core.Updates;
using Mira.Desktop.Services;
using static TestSupport;

/// <summary>The library: resume, details, series, filters, facets, caches and banner colour. Free of WPF: also run outside Windows.</summary>
internal static class LibraryTests
{
    public static async Task RunAsync(TestRun run)
    {
        var Test = run.Test;
        var testRoot = run.Root;
        LibraryStore Store(string name) => new(testRoot, name);
        await Test("Titres : le code qu’un outil de téléchargement met devant le nom du fichier n’est jamais dit (« À reprendre », Discord, fiche)", () =>
        {
            const string code = "0c76ce5c44cd079b008af19790bb4cc3";
            Assert(TitleNames.Clean(code + "_The Nightmare Before Christmas") == "The Nightmare Before Christmas", TitleNames.Clean(code + "_The Nightmare Before Christmas"));
            Assert(TitleNames.Clean("da39a3ee5e6b4b0d3255bfef95601890afd80709__Alien") == "Alien", "Empreinte de 40 chiffres aussi.");
            string[] kept = ["L’Étrange Noël de monsieur Jack", "1917", code, code + "_", code + "_ ", "0c76ce5c44cd079b008af19790bb4cc_Trop court", "0c76ce5c44cd079b008af19790bb4cc3a_Trop long", "Deadbeef_Film", "2001 : l’odyssée de l’espace"];
            Assert(kept.All(x => TitleNames.Clean(x) == x), "Gardés : " + string.Join(", ", kept.Where(x => TitleNames.Clean(x) != x)));
            var item = JsonSerializer.Deserialize<MediaItem>($$"""{"Name":"{{code}}_Pilot","SeriesName":"{{code}}_The Show","Type":"Episode"}""", Json.Options)!;
            Assert(item.Name == "Pilot" && item.SeriesName == "The Show" && item.DisplayTitle == "The Show", item.Name + " / " + item.SeriesName);
            Assert(new MediaItem { Name = code + "_Alien" }.Name == "Alien" && (new MediaItem { Name = "Alien" } with { Name = code + "_Aliens" }).Name == "Aliens", "Aussi en code.");
            return Task.CompletedTask;
        });
        await Test("Bibliothèques : films, séries et mixtes listées ; musique, photos, vidéos perso, livres, TV en direct jamais (pages vides)", () =>
        {
            // CollectionType as Jellyfin 12.1 gives it in UserViews: none for a mixed library.
            string?[] shown = [null, "movies", "tvshows", "mixed"], hidden = ["music", "homevideos", "photos", "books", "livetv", "musicvideos", "boxsets", "playlists"];
            Assert(shown.All(LibrarySection.Browsed) && !hidden.Any(LibrarySection.Browsed), "Listées : " + string.Join(", ", shown.Concat(hidden).Where(LibrarySection.Browsed)));
            Assert(LibrarySection.Holds("movies", series: false) && !LibrarySection.Holds("movies", series: true) && LibrarySection.Holds("tvshows", true) && !LibrarySection.Holds("tvshows", false)
                && LibrarySection.Holds(null, false) && LibrarySection.Holds("mixed", true) && !LibrarySection.Holds("music", false), "Page des films, page des séries : leur type, ou mixte.");
            Assert(HomeLayout.Rows(null, [new("m", "Musique", "music"), new("f", "Films", "movies")]).Count(x => x.LibraryId is not null) == 1, "Pas de rangée « Nouveau dans Musique ».");
            return Task.CompletedTask;
        });
        await Test("Genres : français et anglais de Jellyfin réunis, les plus fréquents d’abord, filtre par chacun de leurs noms", () =>
        {
            var groups = GenreGroups.FromTitles([["Comédie", "Drame"], ["Comedy"], ["Drama", "Science-Fiction"], ["Sci-Fi"], ["Comedy", "Animation"], ["Action & Adventure"], ["Action"]]);
            Assert(groups[0] is { Label: "Comédie", Value: "Comedy|Comédie", Count: 3 } && groups[1] is { Label: "Drame", Count: 2 } && groups[2] is { Label: "Science-Fiction", Value: "Sci-Fi|Science-Fiction", Count: 2 }, "Groupes : " + string.Join(", ", groups));
            Assert(groups.Count(x => x.Label.StartsWith("Action")) == 2, "« Action » et « Action & Aventure » restent deux genres.");
            Assert(GenreGroups.Has(["Comedy"], "Comedy|Comédie") && !GenreGroups.Has(["Drama"], "Comedy|Comédie"), "Filtre d’un groupe.");
            Assert(GenreGroups.Of("Horreur", ["Horror", "Drama"]) is { Value: "Horreur|Horror", Label: "Horreur" } && GenreGroups.Of("Isekai", []) is { Value: "Isekai", Label: "Isekai" }, "Genre d’une fiche.");
            Assert(GenreGroups.FromNames(["Western", "Action", "Action"]).Select(x => x.Label).SequenceEqual(["Action", "Western"]), "Liste des filtres, par nom.");
            // The names other sources give a same genre make one chip (TheTVDB « Children », AniList « Sports »…).
            var synonyms = GenreGroups.FromTitles([["Children"], ["Kids"], ["Sport"], ["Sports"], ["Reality"], ["Reality-TV"], ["Horreur"], ["Épouvante-horreur"]]);
            Assert(synonyms.Count == 4 && synonyms.All(x => x.Count == 2) && synonyms.Single(x => x.Label == "Enfants").Value.Split('|').Order().SequenceEqual(["Children", "Kids"]),
                "Genre synonyms: " + string.Join(", ", synonyms.Select(x => $"{x.Label}={x.Value}({x.Count})")));
            return Task.CompletedTask;
        });
        await Test("Fiches : Retour d’un titre similaire à la fiche d’avant, à sa place ; un titre déjà ouvert n’est pas empilé deux fois", () =>
        {
            MediaItem Title(string id) => new() { Id = id, Name = id, Type = "Movie" };
            var trail = new TitleTrail();
            trail.Leave(Title("a"), 820, Title("b")); trail.Leave(Title("b"), 0, Title("c"));
            Assert(trail.Back() is { Item.Id: "b", Offset: 0 } && trail.Back() is { Item.Id: "a", Offset: 820 } && trail.Back() is null, "A → B → C, puis Retour : B, A, puis fermée.");
            trail.Leave(Title("a"), 100, Title("b")); trail.Leave(Title("b"), 0, Title("c")); trail.Leave(Title("c"), 0, Title("a"));
            Assert(trail.Count == 0, "A → B → C → A : retour à A, rien à empiler.");
            trail.Leave(Title("a"), 0, Title("b")); trail.Leave(Title("b"), 0, Title("c")); trail.Leave(Title("c"), 0, Title("b"));
            Assert(trail.Count == 1 && trail.Pages[0].Item.Id == "a", "A → B → C → B : la pile revient à [A].");
            trail.Leave(Title("a"), 0, Title("a"));
            Assert(trail.Count == 1, "La même fiche rouverte (actualisée) n’empile rien.");
            trail.Leave(Title("b"), -5, Title("c"));
            Assert(trail.Pages[^1].Offset == 0, "Défilement négatif ramené à 0.");
            trail.Forget("a");
            Assert(trail.Count == 1 && trail.Pages[0].Item.Id == "b", "Titre mis à la Corbeille : retiré de la pile.");
            trail.Clear();
            for (var i = 0; i < TitleTrail.Limit + 5; i++) trail.Leave(Title($"t{i}"), i, Title($"t{i + 1}"));
            Assert(trail.Count == TitleTrail.Limit && trail.Pages[0].Item.Id == "t5", "Au-delà de la limite, les plus anciennes partent.");
            var kept = trail.Pages.ToList(); trail.Clear(); trail.Replace(kept);
            Assert(trail.Count == TitleTrail.Limit && trail.Back() is { Item.Id: "t34" }, "Pile gardée pendant les titres d’une personne, rendue au retour.");
            return Task.CompletedTask;
        });
        await Test("Another account: Home asks for its movies and shows, whatever page the last one was on", () =>
        {
            foreach (var left in new Catalog[]
            {
                new() { View = "library", AllCollections = true }, new() { View = "library", Person = ("p", "Hayao Miyazaki", true) }, new() { View = "library", Studio = ("s", "Studio Ghibli") },
                new() { View = "search", Saga = ("b", "Saga") }, new() { View = "library", ParentId = "anime", Favorites = true }
            })
            {
                left.Shelves = new() { [HomeLayout.Favorites] = [new() { Id = "theirs" }] };
                left.Clear(); left.View = "home";
                Assert(left is { Person: null, Studio: null, Saga: null, ParentId: null, AllCollections: false, Favorites: false } && left.Asked("") == "Movie,Series" && left.IsHome("") && left.Shelves.Count == 0, "Nothing of the page left: " + left.Asked("") + " " + left.GridTitle(""));
            }
            return Task.CompletedTask;
        });
        await Test("A row of Home Jellyfin did not answer for stays as it was; one it refuses goes", () =>
        {
            List<MediaItem> before = [new() { Id = "a" }];
            foreach (var why in new Exception[] { new TaskCanceledException(), new HttpRequestException("no route"), new HttpRequestException("busy", null, HttpStatusCode.ServiceUnavailable), new HttpRequestException("error", null, HttpStatusCode.InternalServerError) })
                Assert(ReferenceEquals(Catalog.RowAfter(why, before), before), "Kept: " + why.Message);
            foreach (var status in new[] { HttpStatusCode.Forbidden, HttpStatusCode.NotFound })
                Assert(Catalog.RowAfter(new HttpRequestException("refused", null, status), before) is null, "Gone: " + status);
            Assert(Catalog.RowAfter(new TaskCanceledException(), null) is null, "Never shown: nothing to keep.");
            return Task.CompletedTask;
        });
        await Test("Pages gardées : Films → Accueil → Films revient où il était ; un second clic ne recharge rien ; pas les titres d’une personne", () =>
        {
            var memory = new PageMemory(); var catalog = new Catalog { View = "Movie" };
            PageMemory.State Left(double offset) => new("Comedy|Comédie", "Comédie", "2020", "", "recent", "", true, true, "", [new() { Id = "a" }, new() { Id = "b" }], 120, offset);
            var films = PageMemory.KeyOf(catalog);
            memory.Keep(films, Left(1840), loading: false);
            Assert(memory.Recall(films) is { Offset: 1840, TotalCount: 120, Favorites: true, Genre: "Comedy|Comédie" } kept && kept.Items.Count == 2, "Films repris tel quel.");
            Assert(memory.Recall("home") is null, "Accueil jamais quitté : rien.");
            Assert(PageMemory.Shows(catalog, "Movie", null) && memory.Recall(films) is not null, "Second clic sur Films à l’écran : la même page, rien d’oublié ni rechargé.");
            Assert(!PageMemory.Shows(catalog, "Series", null) && !PageMemory.Shows(catalog, "home", null), "Séries ou Accueil depuis Films : une autre page.");
            memory.Keep("home", Left(300), loading: true);
            Assert(memory.Recall("home") is null, "Page encore en chargement : pas gardée.");
            catalog.View = "library"; catalog.ParentId = "anime";
            Assert(PageMemory.KeyOf(catalog) == "library:anime", "Une bibliothèque du rail.");
            Assert(PageMemory.Shows(catalog, "library", "anime") && !PageMemory.Shows(catalog, "library", null), "Animes à l’écran : Animes est la même page, Toute la bibliothèque une autre.");
            catalog.Person = ("p", "Hayao Miyazaki", true);
            Assert(PageMemory.KeyOf(catalog) is null && !PageMemory.Shows(catalog, "library", "anime"), "Titres d’une personne : pas une page du rail.");
            catalog.Person = null; catalog.ParentId = null; catalog.AllCollections = true;
            Assert(PageMemory.KeyOf(catalog) is null && !PageMemory.Shows(catalog, "library", null), "Every collection (Home's « See all »): Your library, clicked in the rail, is another page.");
            catalog.AllCollections = false; catalog.View = "offline";
            Assert(PageMemory.KeyOf(catalog) is null && PageMemory.Shows(catalog, "offline", null), "Sur ce PC : lu à l’instant, jamais rechargé par un second clic.");
            var items = new List<MediaItem> { new() { Id = "x" } };
            memory.Keep("Series", Left(10) with { Items = items }, loading: false); items.Clear();
            Assert(memory.Recall("Series")?.Items.Count == 1, "Titres copiés, pas partagés avec la page.");
            var found = new List<MediaItem> { new() { Id = "keanu", Name = "Keanu Reeves", Type = "Person" } };
            memory.Keep("Movie", Left(0) with { Search = "Keanu", Items = [], TotalCount = 0, People = found }, loading: false); found.Clear();
            var back = new Catalog { View = "Movie" }; back.Recall(memory.Recall("Movie")!);
            Assert(back.People.Count == 1 && back.Studios.Count == 0 && back.FoundBeside("Keanu"), "Retour d’une personne trouvée par la recherche : la rangée Personnes revient avec la page, jamais « Aucun résultat ».");
            memory.Clear();
            Assert(memory.Recall("Series") is null, "Autre compte : tout oublié.");
            return Task.CompletedTask;
        });
        await Test("Catalogue : titres de la page, pages ajoutées sans doublon, vu et favori partout, page vide et démo", () =>
        {
            MediaItem Film(string id, bool favorite = false, long position = 0) => new() { Id = id, Name = id, Type = "Movie", RunTimeTicks = 1000, UserData = new() { IsFavorite = favorite, PlaybackPositionTicks = position } };
            var catalog = new Catalog();
            Assert(catalog.IsHome("") && !catalog.IsHome("x") && catalog.Types == "Movie,Series" && catalog.PageTitle == "Explorer", "Accueil par défaut.");
            catalog.Receive(new ItemsResult { Items = [Film("a"), Film("b")], TotalRecordCount = 3 }, more: false);
            catalog.Receive(new ItemsResult { Items = [Film("b"), Film("c")], TotalRecordCount = 3 }, more: true);
            Assert(string.Join(",", catalog.Items.Select(x => x.Id)) == "a,b,c" && Catalog.CountText(catalog.TotalCount) == "3 titres" && Catalog.CountText(1) == "1 titre", "Afficher plus : sans doublon.");
            catalog.View = "Movie"; catalog.Favorites = true; catalog.ParentId = "lib";
            Assert(catalog.Types == "Movie" && catalog.PageTitle == "Films" && catalog.GridTitle("") == "Tes favoris" && catalog.GridTitle("Alien") == "Résultats pour « Alien »", "Titres d’une page filtrée.");
            Assert(catalog.Key("x", new CatalogQuery()) == "Movie:favorites:lib:x:" + new CatalogQuery().CacheKey, "Clé du cache.");
            catalog.Person = ("p", "Ridley Scott", true);
            Assert(catalog.GridTitle("") == "Réalisés par Ridley Scott" && Catalog.PersonText("Sigourney Weaver", false) == "Avec Sigourney Weaver", "Titres d’une personne.");

            var resumed = Film("b", position: 500); catalog.Resume = [resumed];
            var similar = Film("b");
            Assert(catalog.MarkFavorite(Film("b"), false, [similar]) && catalog.Items.All(x => x.Id != "b") && catalog.TotalCount == 2 && !resumed.UserData.IsFavorite, "Favori retiré : hors de la liste des favoris.");
            catalog.Favorites = false;
            Assert(!catalog.MarkFavorite(Film("a"), true, []) && catalog.Items[0].UserData.IsFavorite, "Favori ajouté partout, la liste reste.");
            var kept = Film("k"); kept.UserData.IsFavorite = true; catalog.Shelves[HomeLayout.Favorites] = [kept];
            var show = new MediaItem { Id = "s", Name = "The Show", Type = "Series" };
            catalog.MarkFavorite(show, true, []);
            Assert(string.Join(",", catalog.Shelves[HomeLayout.Favorites].Select(x => x.Id)) == "s,k", "« Tes favoris » : la série ajoutée devant, sans recharger.");
            catalog.MarkFavorite(show, false, []);
            Assert(string.Join(",", catalog.Shelves[HomeLayout.Favorites].Select(x => x.Id)) == "k", "« Tes favoris » : retirée de la rangée.");
            catalog.MarkFavorite(new MediaItem { Id = "e", Type = "Episode", SeriesId = "s" }, true, []);
            Assert(catalog.Shelves[HomeLayout.Favorites].Count == 1, "Un épisode n’entre pas dans « Tes favoris » (Jellyfin ne l’y mettrait pas).");
            catalog.MarkFavorite(new MediaItem { Id = "c", Type = "BoxSet" }, true, []);
            Assert(catalog.Shelves[HomeLayout.Favorites][0].Id == "c", "Une collection mise en favori entre dans « Tes favoris ».");
            catalog.Shelves.Clear();
            catalog.MarkPlayed(Film("b"), true, [], [similar]);
            Assert(resumed.UserData.Played && resumed.UserData.PlaybackPositionTicks == 0 && similar.UserData.Played, "Vu : reprise remise à zéro dans chaque liste.");

            var playing = Film("d", position: 300);
            catalog.Remember(playing);
            Assert(catalog.Resume[0] == playing && catalog.RecentPlayback[0] == playing && catalog.ContinueRow().Any(x => x.Id == "d"), "Lecture : en tête de « Continuer à regarder ».");
            Assert(catalog.HeroCandidates(catalog.ContinueRow()) is [var added, var playingNow, ..] && added.Id != "d" && playingNow.Id == "d", "Bandeau : un ajout, puis le titre en lecture.");
            var hour = TimeSpan.FromHours(1).Ticks;
            var episode = new MediaItem { Id = "e", Name = "Le retour", Type = "Episode", SeriesId = "s", ParentIndexNumber = 2, IndexNumber = 4, RunTimeTicks = hour, UserData = new() { PlaybackPositionTicks = hour / 2 } };
            var film = new MediaItem { Id = "f", Name = "Film", Type = "Movie", ProductionYear = 2023, RunTimeTicks = 2 * hour + hour / 3, UserData = new() { PlaybackPositionTicks = hour - hour / 4 } };
            var pages = new Catalog { View = "Movie", Resume = [episode, film] };
            Assert(pages.PickUp("", new CatalogQuery()) == film && Catalog.PickUpLabel(film) == "À REPRENDRE" && Catalog.PickUpLine(film) == "2023  ·  2 h 20  ·  1 h 35 restantes", "Films : le film commencé en tête.");
            pages.View = "Series";
            Assert(pages.PickUp("", new CatalogQuery()) == episode && Catalog.PickUpLine(episode) == "S02 E04  ·  Le retour  ·  30 min restantes", "Séries : l’épisode à reprendre en tête.");
            Assert(pages.PickUp("x", new CatalogQuery()) is null && pages.PickUp("", new CatalogQuery(Genre: "Drame")) is null && new Catalog { Resume = [film] }.PickUp("", new CatalogQuery()) is null, "Ni recherche, ni filtre, ni Accueil.");

            var empty = catalog.Empty("", new CatalogQuery(), demo: false);
            Assert(empty.Icon == "sliders" && empty.Reset && !empty.Guide, "Bibliothèque choisie : un filtre.");
            catalog.View = "home"; catalog.ParentId = null; catalog.Person = null; catalog.Clear();
            empty = catalog.Empty("", new CatalogQuery(), demo: false);
            Assert(empty.Icon == "folder" && empty.Guide && !empty.Reset && catalog.Items.Count == 0 && catalog.RecentPlayback.Count == 0, "Bibliothèque vide : le guide.");
            // The shows' page with nothing in it: an episode left alone in Shows is on no page, so the folders are what to say.
            var shows = new Catalog { View = "Series" }.Empty("", new CatalogQuery(), demo: false);
            Assert(shows is { Title: "Aucune série pour l’instant", Guide: true, Reset: false } && shows.Hint.Contains("son propre dossier"), "Page des séries vide : " + shows);
            Assert(new Catalog { View = "Series" }.Empty("", new CatalogQuery(Genre: "Drame"), demo: false) is { Guide: false, Reset: true } && new Catalog { View = "Series", Favorites = true }.Empty("", new CatalogQuery(), demo: false) is { Icon: "heart", Guide: false }, "Filtres et favoris : autre chose à dire.");
            Assert(!catalog.Empty("", new CatalogQuery(), demo: true).Guide && catalog.Empty("zz", new CatalogQuery(), false).Title == "Aucun résultat pour « zz »", "Démo et recherche.");
            catalog.Silent = true;
            Assert(catalog.Empty("zz", new CatalogQuery(), false) is { Icon: "server", Guide: false } && catalog.Empty("", new CatalogQuery(), false).Title == "Jellyfin n’a pas donné cette liste", "Sans réponse : ni « aucun résultat » ni « bibliothèque vide ».");
            catalog.Receive(new ItemsResult(), false);
            Assert(!catalog.Silent, "Une liste reçue efface « sans réponse ».");

            catalog.View = "Movie";
            catalog.ShowDemo([Film("b2", position: 500) with { Name = "Bravo" }, Film("a2") with { Name = "Alpha" }, new MediaItem { Id = "s", Name = "Série", Type = "Series" }], "", new CatalogQuery(Sort: "title"));
            Assert(string.Join(",", catalog.Items.Select(x => x.Name)) == "Alpha,Bravo" && catalog.TotalCount == 2 && catalog.Resume.Count == 1, "Démo : films triés par titre.");
            return Task.CompletedTask;
        });
        await Test("Recherche : les personnes dès 2 lettres, avec leur photo, ni dans les titres d’une personne ni « Sur ce PC »", async () =>
        {
            var catalog = new Catalog { View = "search" };
            Assert(!catalog.SearchesPeople("k") && catalog.SearchesPeople("ke"), "Deux lettres.");
            catalog.View = "Movie"; Assert(catalog.SearchesPeople("Keanu"), "Une recherche dans Films cherche aussi les personnes.");
            catalog.View = "offline"; Assert(!catalog.SearchesPeople("Keanu"), "« Sur ce PC » ne demande rien à Jellyfin.");
            catalog.View = "library"; catalog.Person = ("p1", "Keanu Reeves", null);
            Assert(!catalog.SearchesPeople("Keanu") && catalog.GridTitle("") == "Keanu Reeves", "Titres d’une personne trouvée par une recherche : son nom seul.");
            catalog.People = [new() { Id = "p1", Name = "Keanu Reeves" }]; catalog.Clear();
            Assert(catalog.People.Count == 0, "Un autre compte : plus de personnes.");
            Assert(Catalog.Initials("Keanu Reeves") == "KR" && Catalog.Initials("hayao  miyazaki jr") == "HM" && Catalog.Initials(" ") == "?", "Initiales.");
            Uri? requested = null;
            using var client = new JellyfinClient(new("http://localhost/jellyfin/", "user-1", "Alice", "secret", "device"), new Handler(request =>
            {
                requested = request.RequestUri;
                return Task.FromResult(JsonResponse(new { Items = new object[] { new { Id = "p1", Name = "Keanu Reeves", Type = "Person", ImageTags = new { Primary = "t" } } }, TotalRecordCount = 1 }));
            }));
            var people = await client.PersonsAsync("Keanu & co");
            Assert(people.Single() is { Id: "p1", Name: "Keanu Reeves" } person && person.ImageTags["Primary"] == "t", "Personne lue.");
            Assert(requested!.PathAndQuery == "/jellyfin/Persons?userId=user-1&searchTerm=Keanu%20%26%20co&limit=12&enableImageTypes=Primary", "Requête : " + requested);
        });
        await Test("Recherche : épisodes et sagas, une saga dans l’ordre de sortie, sans recherche dans ses titres", async () =>
        {
            var catalog = new Catalog { View = "search", ParentId = "lib" };
            catalog.Episodes = [new() { Id = "e1", Type = "Episode" }];
            Assert(catalog.FoundBeside("Courte") && !catalog.FoundBeside("C"), "Un épisode trouvé, dès deux lettres.");
            Assert(catalog.Sort("recent") == "recent" && catalog.Parent == "lib", "Sans saga : le tri et la bibliothèque choisis.");
            catalog.Saga = ("b1", "Harry Potter - Saga");
            Assert(!catalog.SearchesPeople("Harry") && !catalog.FoundBeside("Harry"), "Dans une saga, ni personnes, ni épisodes, ni sagas.");
            Assert(catalog.Parent == "b1" && catalog.Sort("recent") == "saga" && catalog.Sort("") == "saga" && catalog.Sort("title") == "title", "Saga : ses titres, dans l’ordre de sortie sauf autre tri.");
            Assert(catalog.GridTitle("") == "Harry Potter - Saga" && catalog.Key("", new CatalogQuery()).Contains(":b1:"), "Saga : son nom, sa clé de cache.");
            Assert(catalog.Empty("", new CatalogQuery(Sort: "saga"), demo: false).Title == "Aucun titre dans cette collection", "Collection vide.");
            catalog.Saga = null; catalog.ParentId = null;
            Assert(catalog.PageTitle == "Rechercher" && catalog.AwaitsSearch("") && !catalog.AwaitsSearch("a") && catalog.Empty("", new CatalogQuery(), false) is { Title: "Que veux-tu regarder ?", Reset: false, Guide: false }, "Page Rechercher : une invitation avant la première lettre.");
            catalog.ShowDemo([new MediaItem { Id = "m", Name = "Alien", Type = "Movie" }], "", new CatalogQuery());
            Assert(catalog.Items.Count == 0 && catalog.TotalCount == 0, "Démo : rien avant la première lettre.");
            catalog.View = "Movie"; Assert(!catalog.AwaitsSearch(""), "Films : tous les films.");
            Assert(catalog.FilterCount(new CatalogQuery()) == 0 && Catalog.FiltersLabel(0) == "Filtrer", "Aucun filtre.");
            catalog.ParentId = "lib";
            Assert(catalog.FilterCount(new CatalogQuery(Genre: "Drame", Year: 2021, Played: false, Sort: "title")) == 4 && Catalog.FiltersLabel(4) == "Filtres · 4", "Genre, année, progression et bibliothèque comptés ; le tri non.");
            catalog.Saga = ("b1", "Saga"); Assert(catalog.FilterCount(new CatalogQuery()) == 0, "La bibliothèque d’une saga n’est pas un filtre.");
            catalog.Saga = null; catalog.ParentId = null;
            Assert(new CatalogQuery(Sort: "saga").Parameters.EndsWith("&sortBy=ProductionYear,PremiereDate,SortName&sortOrder=Ascending"), "Ordre de sortie.");
            catalog.Clear(); Assert(catalog.Episodes.Count == 0 && catalog.Sagas.Count == 0, "Un autre compte : plus rien de trouvé.");
            var requested = new List<string>();
            using var client = new JellyfinClient(new("http://localhost/jellyfin/", "user-1", "Alice", "secret", "device"), new Handler(request =>
            {
                requested.Add(request.RequestUri!.PathAndQuery);
                return Task.FromResult(JsonResponse(new { Items = new object[] { new { Id = "x", Name = "X", Type = "Episode" } }, TotalRecordCount = 1 }));
            }));
            Assert((await client.SearchOthersAsync("Episode", "Courte & co")).Single().Id == "x", "Épisode lu.");
            await client.SearchOthersAsync("BoxSet", "Harry");
            Assert(requested[0] == "/jellyfin/Items?userId=user-1&recursive=true&includeItemTypes=Episode&searchTerm=Courte%20%26%20co&limit=12&fields=Overview,Genres,ChildCount,RecursiveItemCount&enableImages=true&isMissing=false"
                && requested[1].Contains("includeItemTypes=BoxSet&searchTerm=Harry&limit=12") && !requested[1].Contains("isMissing"), "Requêtes : " + string.Join(" ; ", requested));
        });
        await Test("Bandeau : un ajout récent d’abord, puis tour à tour une reprise et un ajout, jamais deux fois le même", () =>
        {
            MediaItem Movie(string id, bool backdrop = true) => new() { Id = id, Type = "Movie", BackdropImageTags = backdrop ? ["b"] : [] };
            List<MediaItem> row = [new() { Id = "e1", Type = "Episode", SeriesId = "s" }, Movie("r1"), Movie("r2"), Movie("r3")];
            string Ids(IEnumerable<MediaItem> x) => string.Join(",", x.Select(i => i.Id));
            var many = Enumerable.Range(0, 8).Select(i => Movie("f" + i)).ToList();
            Assert(Ids(Catalog.Banner(row, many)) == "f0,e1,f1,r1,f2", "Un ajout d’abord, puis tour à tour : " + Ids(Catalog.Banner(row, many)));
            Assert(Ids(Catalog.Banner(row, [Movie("f0")])) == "f0,e1,r1,r2,r3" && Ids(Catalog.Banner(row, [Movie("f0"), Movie("f1")])) == "f0,e1,f1,r1,r2", "Peu d’ajouts : la suite de la rangée.");
            Assert(Ids(Catalog.Banner(row.Take(1), many)) == "f0,e1,f1,f2,f3", "Une seule reprise : la suite des ajouts.");
            Assert(Ids(Catalog.Banner(row, [new() { Id = "s", Type = "Series" }, Movie("r2"), Movie("f0")])) == "f0,e1,r1,r2,r3", "Un ajout déjà dans la rangée lui est laissé : " + Ids(Catalog.Banner(row, [new() { Id = "s", Type = "Series" }, Movie("r2"), Movie("f0")])));
            Assert(Ids(Catalog.Banner(row, [Movie("f0", backdrop: false), Movie("f1")], x => x.BackdropImageTags.Length > 0)) == "f1,e1,r1,r2,r3", "Mac : un ajout sans image de fond écarté.");
            Assert(Ids(Catalog.Banner(row, [])) == "e1,r1,r2,r3", "Sans ajout : la rangée.");
            Assert(Ids(Catalog.Banner([], many)) == "f0,f1,f2,f3,f4" && Catalog.Banner([], []).Count == 0, "Sans rangée : les ajouts.");
            return Task.CompletedTask;
        });
        await Test("Tri « Dernière lecture » : seulement sur une page de films ou de séries, une page mixte revient au tri par défaut", () =>
        {
            Assert(CatalogQuery.Offered("played", "Movie") && CatalogQuery.Offered("played", "Series") && !CatalogQuery.Offered("played", "Movie,Series"), "Dernière lecture.");
            Assert(new[] { "recent", "title", "year", "rating", "runtime", "saga" }.All(x => CatalogQuery.Offered(x, "Movie,Series")), "Les autres tris partout.");
            var catalog = new Catalog { View = "library" };
            Assert(catalog.Sort("played") == "recent" && catalog.Sort("rating") == "rating", "Ta bibliothèque : " + catalog.Sort("played"));
            catalog.View = "Series";
            Assert(catalog.Sort("played") == "played", "Séries : gardé.");
            catalog.View = "library"; catalog.Saga = ("s", "Saga");
            Assert(catalog.Sort("played") == "saga", "Une saga : son ordre de sortie.");
            return Task.CompletedTask;
        });
        await Test("Continuer à regarder : le favori d’une carte d’épisode va à sa série, l’entrée le dit", () =>
        {
            var episode = new MediaItem { Id = "e", Type = "Episode", SeriesId = "s", SeriesName = "The Show" };
            Assert(ContinueWatching.FavoriteGoesToSeries(episode), "Épisode d’une série : la série.");
            Assert(!ContinueWatching.FavoriteGoesToSeries(new MediaItem { Id = "m", Type = "Movie" }) && !ContinueWatching.FavoriteGoesToSeries(new MediaItem { Id = "x", Type = "Episode" })
                && !ContinueWatching.FavoriteGoesToSeries(new MediaItem { Id = "s", Type = "Series" }), "Film, série, épisode sans série : lui-même.");
            Assert(ContinueWatching.FavoriteLabel(true, false) == "Ajouter la série aux favoris" && ContinueWatching.FavoriteLabel(true, true) == "Retirer la série des favoris"
                && ContinueWatching.FavoriteLabel(false, false) == "Ajouter aux favoris" && ContinueWatching.FavoriteLabel(false, true) == "Retirer des favoris", "Libellés.");
            return Task.CompletedTask;
        });
        await Test("Reprise : la date Jellyfin est conservée et les titres sont classés par dernière lecture", () =>
        {
            var recent = DateTimeOffset.UtcNow;
            MediaItem Episode(string id, string series, DateTimeOffset at, long position = 300) => new() { Id = id, Type = "Episode", SeriesId = series, RunTimeTicks = 1000, UserData = new() { PlaybackPositionTicks = position, LastPlayedDate = at } };
            var old = Episode("old", "old-series", recent.AddDays(-2));
            var latest = Episode("latest", "new-series", recent);
            var parsed = JsonSerializer.Deserialize<MediaItem>(JsonSerializer.Serialize(latest, Json.Options), Json.Options)!;
            Assert(parsed.UserData.LastPlayedDate == recent, "LastPlayedDate was discarded");
            var list = ContinueWatching.Order([old, latest], [], []);
            Assert(list[0].Id == "latest", "The most recent resume is not first");
            var next = Episode("next", "new-series", default, 0);
            var earlierSameSeries = Episode("earlier", "new-series", recent.AddDays(-1));
            list = ContinueWatching.Order([earlierSameSeries, latest, old], [next], []);
            Assert(list.Count == 2 && list[0].Id == "latest", "NextUp or an older episode displaced the actual resume");
            latest.UserData.Played = true; latest.UserData.PlaybackPositionTicks = 0;
            list = ContinueWatching.Order([old], [next], [latest]);
            Assert(list[0].Id == "next", "A just-finished series must keep its next episode at the front");
            var again = Episode("again", "again-series", recent.AddHours(-1)); again.UserData.Played = true;
            list = ContinueWatching.Order([old, again], [], []);
            Assert(list.Count == 2 && list[0].Id == "again", "Watched again and left halfway (still watched on Jellyfin 12): in « Continuer à regarder »");
            return Task.CompletedTask;
        });
        await Test("Continuer à regarder : jamais un bonus (génériques d’un dossier Extras, bande-annonce)", () =>
        {
            var night = new DateTimeOffset(2026, 11, 19, 4, 0, 0, TimeSpan.Zero);
            MediaItem Video(string id, string type, string? extra, DateTimeOffset at) => new() { Id = id, Type = type, ExtraType = extra, RunTimeTicks = 1000, UserData = new() { PlaybackPositionTicks = 300, LastPlayedDate = at } };
            // Seen on Jellyfin 12.4 (Monogatari): an opening of the series' Extras folder left halfway, in UserItems/Resume.
            var opening = Video("ncop", "Video", "Unknown", night); var trailer = Video("trailer", "Trailer", "Trailer", night.AddMinutes(10));
            var featurette = Video("featurette", "Movie", "Featurette", night.AddMinutes(20)); var film = Video("film", "Movie", null, night.AddDays(-1));
            var row = ContinueWatching.Order([opening, trailer, featurette, film], [], [opening, trailer, featurette, film]);
            Assert(row.Select(x => x.Id).SequenceEqual(["film"]), "Bonus in the row: " + string.Join(", ", row.Select(x => x.Id)));
            Assert(ContinueWatching.History([opening, film]).Single().Id == "film", "A bonus in the recent list");
            var catalog = new Catalog(); catalog.Remember(opening);
            Assert(catalog.Resume.Count == 0 && catalog.RecentPlayback.Count == 0 && catalog.ContinueRow().Count == 0, "The bonus playing put first in the row");
            catalog.Remember(film);
            Assert(catalog.ContinueRow().Single().Id == "film", "A film playing: first in the row");
            return Task.CompletedTask;
        });
        await Test("Continuer à regarder : un épisode laissé en cours puis dépassé cède la place au suivant", () =>
        {
            var night = new DateTimeOffset(2026, 11, 11, 20, 0, 0, TimeSpan.Zero);
            MediaItem Episode(string id, int number, DateTimeOffset? at, long position = 0, bool played = false) => new() { Id = id, Type = "Episode", SeriesId = "s", ParentIndexNumber = 1, IndexNumber = number, RunTimeTicks = 1000, UserData = new() { PlaybackPositionTicks = position, Played = played, LastPlayedDate = at } };
            // Checked on Jellyfin 12.1: S01E02 left at 30 %, then S01E03 and S01E04 watched (on the iPhone, say): E02 stays
            // in UserItems/Resume, Shows/NextUp says E05.
            var left = Episode("e2", 2, night.AddDays(-1), position: 300);
            var film = new MediaItem { Id = "film", Type = "Movie", RunTimeTicks = 1000, UserData = new() { PlaybackPositionTicks = 300, LastPlayedDate = night.AddDays(-20) } };
            var history = new[] { Episode("e4", 4, night.AddMinutes(30), played: true), Episode("e3", 3, night, played: true), left, film };
            var row = ContinueWatching.Order([left, film], [Episode("e5", 5, null)], history).Select(x => x.Id).ToList();
            Assert(row.SequenceEqual(["e5", "film"]), "Left behind by its series: " + string.Join(", ", row));
            // Gone back to it after the later ones, nothing played after it, or nothing after it to watch: it stays.
            var back = Episode("e2", 2, night.AddHours(2), position: 300);
            Assert(ContinueWatching.Order([back], [Episode("e5", 5, null)], history.Prepend(back)).Single().Id == "e2", "Gone back to it after the later episodes: its resume point was dropped");
            Assert(ContinueWatching.Order([left], [Episode("e5", 5, null)], [left]).Single().Id == "e2", "Nothing played after it: its resume point was dropped");
            Assert(ContinueWatching.Order([left], [], history).Single().Id == "e2", "Nothing after it to watch: its resume point was dropped");
            return Task.CompletedTask;
        });
        await Test("Continuer à regarder : ce qui a été lu sur les autres appareils vient de Jellyfin", async () =>
        {
            string? requested = null;
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(request =>
            {
                requested = request.RequestUri!.PathAndQuery;
                return Task.FromResult(JsonResponse(new
                {
                    Items = new object[]
                    {
                        new { Id = "x1", Type = "Episode", SeriesId = "x", ParentIndexNumber = 1, IndexNumber = 1, UserData = new { Played = true, LastPlayedDate = "2026-11-11T21:00:00.0000000Z" } },
                        new { Id = "never", Type = "Movie", UserData = new { Played = false } },
                    },
                    TotalRecordCount = 2,
                }));
            }));
            var history = await client.HistoryAsync();
            Assert(requested == "/Items?userId=user-1&recursive=true&includeItemTypes=Movie,Episode&sortBy=DatePlayed&sortOrder=Descending&limit=40&enableImages=false&enableUserData=true&enableTotalRecordCount=false", "Request: " + requested);
            Assert(history.Select(x => x.Id).SequenceEqual(["x1"]) && history[0].SeriesId == "x" && history[0].IndexNumber == 1, "Plays read, titles never played left out: " + string.Join(", ", history.Select(x => x.Id)));
            // The next episode of a series watched on the iPhone last night comes before a film resumed here weeks ago.
            var film = new MediaItem { Id = "film", Type = "Movie", RunTimeTicks = 1000, UserData = new() { PlaybackPositionTicks = 300, LastPlayedDate = new DateTimeOffset(2026, 10, 22, 20, 0, 0, TimeSpan.Zero) } };
            var next = new MediaItem { Id = "x2", Type = "Episode", SeriesId = "x", ParentIndexNumber = 1, IndexNumber = 2, RunTimeTicks = 1000 };
            Assert(ContinueWatching.Order([film], [next], ContinueWatching.History(history)).Select(x => x.Id).SequenceEqual(["x2", "film"]), "A series watched elsewhere stayed behind an old film");
        });
        await Test("Reprise : ordre persistant et réponse serveur retardée après une lecture locale", () =>
        {
            var store = Store("recent-playback"); var now = DateTimeOffset.UtcNow;
            var current = new MediaItem { Id = "local", RunTimeTicks = 1000, UserData = new() { LastPlayedDate = now, PlaybackPositionTicks = 220 } };
            var earlier = current with { UserData = current.UserData with { LastPlayedDate = now.AddMinutes(-1), PlaybackPositionTicks = 100 } };
            store.RememberPlayback(current); store.RememberPlayback(earlier);
            var reopened = Store("recent-playback"); var history = reopened.RecentPlayback();
            Assert(history.Single().UserData.PlaybackPositionTicks == 220, "An old write overwrote recent activity");
            Assert(reopened.Load<List<MediaItem>>("resume")!.Single().Id == "local", "Local resume was not cached across restarts");
            Assert(reopened.MergeResume([], history).Single().Id == "local", "Late server response dropped the most recent playback");
            var newerRemote = current with { UserData = current.UserData with { LastPlayedDate = now.AddSeconds(10), PlaybackPositionTicks = 500 } };
            Assert(reopened.MergeResume([newerRemote], history).Single().UserData.PlaybackPositionTicks == 500, "Local history replaced a newer remote playback");
            reopened.ForgetProgress("local"); Assert(reopened.RecentPlayback().Count == 0 && reopened.Load<List<MediaItem>>("resume")!.Count == 0, "Manual watched/unwatched reset left a stale local resume");
            var again = new MediaItem { Id = "again", RunTimeTicks = 1000, UserData = new() { LastPlayedDate = now, PlaybackPositionTicks = 300, Played = true } };
            reopened.RememberPlayback(again);
            Assert(reopened.Load<List<MediaItem>>("resume")!.Single().Id == "again" && reopened.MergeResume([], reopened.RecentPlayback()).Single().Id == "again",
                "A title watched again, stopped halfway (still watched on Jellyfin 12), is resumed here as well");
            return Task.CompletedTask;
        });
        await Test("Reprise : une ancienne lecture absente du serveur ne revient que si sa synchronisation attend", () =>
        {
            var store = Store("recent-pending");
            var old = new MediaItem { Id = "item-1", RunTimeTicks = 1000, UserData = new() { LastPlayedDate = DateTimeOffset.UtcNow.AddDays(-1), PlaybackPositionTicks = 200 } };
            store.RememberPlayback(old); Assert(store.MergeResume([], store.RecentPlayback()).Count == 0, "An expired local entry was resurrected");
            store.Enqueue("stop", Report(200)); Assert(store.MergeResume([], store.RecentPlayback()).Count == 1, "An offline pending resume disappeared");
            store.Acknowledge(store.Peek()!.Id); Assert(store.MergeResume([], store.RecentPlayback()).Count == 0, "Acknowledged old history overrode the server");
            return Task.CompletedTask;
        });
        await Test("Filtres : 4K, HD, langues, sous-titres, note et vus ou non dans la requête de Jellyfin, ensemble, comme l’iPhone (tests/fixtures/filters.json)", () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "filters.json")));
            var root = fixture.RootElement;
            string[] names = ["is4K", "isHd", "audioLanguages", "subtitleLanguages", "hasSubtitles", "minCommunityRating", "isPlayed"];
            static Dictionary<string, string> Read(string parameters) => parameters.Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Split('=', 2)).ToDictionary(x => x[0], x => Uri.UnescapeDataString(x[1]));
            foreach (var row in root.GetProperty("queries").EnumerateArray())
            {
                var choices = row.GetProperty("choices");
                string? Text(string name) => choices.TryGetProperty(name, out var value) ? value.GetString() : null;
                var query = new CatalogQuery(Quality: Text("quality"), Audio: Text("audio"), Subtitles: Text("subtitles"), MinRating: choices.TryGetProperty("rating", out var rating) ? rating.GetInt32() : null,
                    Played: choices.TryGetProperty("played", out var played) ? played.GetBoolean() : null);
                var asked = Read(query.Parameters).Where(x => names.Contains(x.Key)).ToDictionary();
                var wanted = row.GetProperty("parameters").EnumerateObject().ToDictionary(x => x.Name, x => x.Value.GetString()!);
                Assert(asked.Count == wanted.Count && wanted.All(x => asked.GetValueOrDefault(x.Key) == x.Value), $"{choices}: {query.Parameters}");
                Assert(query.CacheKey != new CatalogQuery().CacheKey || wanted.Count == 0 || choices.EnumerateObject().Any(x => x.Value.ToString() == "xx"), "Clé du cache : " + choices);
            }
            foreach (var row in root.GetProperty("sort").EnumerateArray())
            {
                var types = row.GetProperty("types").GetString()!;
                var sort = Read(new CatalogQuery(Sort: row.GetProperty("sort").GetString()!).For(types));
                foreach (var name in new[] { "sortBy", "sortOrder" }) Assert(sort.GetValueOrDefault(name) == row.GetProperty(name).GetString(), $"Tri : {row} → {name}={sort.GetValueOrDefault(name)}");
            }
            foreach (var row in root.GetProperty("languages").EnumerateArray())
            {
                Assert(LibraryFilters.LanguagesSupported(row[0].GetString()) == row[1].GetBoolean(), "Langues offertes avec Jellyfin " + row[0]);
                // The files of a series are its episodes': before 12, Jellyfin looks at none of them (0 series in 4K, all of them in SD).
                Assert(LibraryFilters.FilesSupported(row[0].GetString(), "Movie") && LibraryFilters.FilesSupported(row[0].GetString(), "Series") == row[1].GetBoolean()
                    && LibraryFilters.FilesSupported(row[0].GetString(), "Movie,Series") == row[1].GetBoolean(), "Image et sous-titres offerts avec Jellyfin " + row[0]);
            }
            var offered = root.GetProperty("offered");
            Assert(LibraryFilters.Audio().Skip(1).Select(x => x.Key).SequenceEqual(offered.GetProperty("audio").EnumerateArray().Select(x => x.GetString())), "Langues de l’audio.");
            Assert(LibraryFilters.Ratings().Skip(1).Select(x => int.Parse(x.Key)).SequenceEqual(offered.GetProperty("ratings").EnumerateArray().Select(x => x.GetInt32())), "Notes.");
            Assert(LibraryFilters.Subtitles(false).Count == 3 && LibraryFilters.Subtitles(true).Count == 3 + LibraryFilters.Languages.Count && LibraryFilters.Audio()[1].Label == "Français", "Sous-titres : langues seulement quand Jellyfin sait les filtrer.");
            var catalog = new Catalog { View = "Movie" };
            var all = new CatalogQuery(Quality: "4k", Audio: "fr", Subtitles: "any", MinRating: 7, Played: false);
            Assert(catalog.FilterCount(all) == 5 && catalog.Empty("", new CatalogQuery(Audio: "fr"), demo: false) is { Title: "Aucun titre ne correspond à ces filtres", Reset: true }, "Comptés dans « Filtres · 5 » ; une liste vide propose « Réinitialiser ».");
            Assert(catalog.PickUp("", new CatalogQuery(MinRating: 8)) is null, "Filtré : pas de titre à reprendre en tête.");
            catalog.ShowDemo([new MediaItem { Id = "a", Name = "Long", Type = "Movie", RunTimeTicks = 2, CommunityRating = 8.1f }, new MediaItem { Id = "b", Name = "Court", Type = "Movie", RunTimeTicks = 1, CommunityRating = 6 }], "", new CatalogQuery(Sort: "runtime"));
            Assert(catalog.Items.Select(x => x.Id).SequenceEqual(["b", "a"]), "Démo : plus courts d’abord.");
            catalog.ShowDemo([new MediaItem { Id = "a", Name = "Long", Type = "Movie", CommunityRating = 8.1f }, new MediaItem { Id = "b", Name = "Court", Type = "Movie", CommunityRating = 6 }], "", new CatalogQuery(MinRating: 7));
            Assert(catalog.Items.Select(x => x.Id).SequenceEqual(["a"]), "Démo : note.");
            return Task.CompletedTask;
        });
        await Test("Ton bilan : temps, films, épisodes, séries finies, genres et séries préférés, comme Mira web (tests/fixtures/report.json)", () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "report.json")));
            var root = fixture.RootElement;
            var played = root.GetProperty("played").Deserialize<List<MediaItem>>(Json.Options)!;
            var series = root.GetProperty("series").Deserialize<List<MediaItem>>(Json.Options)!;
            var report = WatchReport.Build(played, series, DateTimeOffset.Parse(root.GetProperty("from").GetString()!, System.Globalization.CultureInfo.InvariantCulture));
            var expected = root.GetProperty("expected");
            Assert(report.Minutes == expected.GetProperty("minutes").GetInt32() && report.Films == expected.GetProperty("films").GetInt32() && report.Episodes == expected.GetProperty("episodes").GetInt32(),
                $"{report.Minutes} min, {report.Films} films, {report.Episodes} épisodes");
            static string Names(JsonElement list) => string.Join(" | ", list.EnumerateArray().Select(x => x.GetString()));
            Assert(string.Join(" | ", report.Finished) == Names(expected.GetProperty("finished")), "Finished: " + string.Join(" | ", report.Finished));
            Assert(string.Join(" | ", report.Genres) == Names(expected.GetProperty("genres")), "Genres: " + string.Join(" | ", report.Genres));
            var most = string.Join(" | ", report.Series.Select(x => $"{x.Name} {x.Episodes} {x.Minutes}"));
            Assert(most == string.Join(" | ", expected.GetProperty("series").EnumerateArray().Select(x => $"{x.GetProperty("name").GetString()} {x.GetProperty("episodes").GetInt32()} {x.GetProperty("minutes").GetInt32()}")), "Series: " + most);
            foreach (var row in root.GetProperty("times").EnumerateArray())
                Assert(WatchReport.Time(row[0].GetInt32()) == row[1].GetString(), $"{row[0]}: {WatchReport.Time(row[0].GetInt32())}");
            Assert(WatchReport.Count(1, "film", "films") == "1 film" && WatchReport.Count(0, "film", "films") == "0 films", "Count");
            var now = new DateTimeOffset(2026, 10, 14, 18, 30, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 10, 14, 18, 30, 0)));
            var month = WatchReport.Start(now, year: false).ToLocalTime(); var year = WatchReport.Start(now, year: true).ToLocalTime();
            Assert(month.DateTime == new DateTime(2026, 10, 1) && year.DateTime == new DateTime(2026, 1, 1), $"{month} {year}");
            Assert(WatchReport.Build([], [], now).Empty, "Nothing watched");
            return Task.CompletedTask;
        });
        await Test("Tri gardé d’un lancement à l’autre, page par page, le tri par défaut jamais écrit (tests/fixtures/sorts.json)", () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "sorts.json")));
            foreach (var row in fixture.RootElement.GetProperty("pages").EnumerateArray())
                Assert(SavedSorts.Page(row[0].GetString()!, row[1].GetString()) == row[2].GetString(), $"Page of {row[0]} {row[1]}");
            foreach (var row in fixture.RootElement.GetProperty("reads").EnumerateArray())
                Assert(SavedSorts.Of(row[0].GetString(), row[1].GetString(), row[2].GetString()!) == row[3].GetString(), $"« {row[0]} » {row[1]}: {SavedSorts.Of(row[0].GetString(), row[1].GetString(), row[2].GetString()!)}");
            foreach (var row in fixture.RootElement.GetProperty("writes").EnumerateArray())
                Assert(SavedSorts.With(row[0].GetString(), row[1].GetString(), row[2].GetString()!) == row[3].GetString(), $"« {row[0]} » {row[1]} {row[2]}: {SavedSorts.With(row[0].GetString(), row[1].GetString(), row[2].GetString()!)}");
            return Task.CompletedTask;
        });
        await Test("Dates d’une fiche : années d’une série et son état, jour où un film a été vu (tests/fixtures/title-dates.json)", () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "title-dates.json")));
            static string? Text(JsonElement x) => x.ValueKind == JsonValueKind.Null ? null : x.GetString();
            static DateTimeOffset? At(JsonElement x) => x.ValueKind == JsonValueKind.Null ? null : DateTimeOffset.Parse(x.GetString()!, System.Globalization.CultureInfo.InvariantCulture);
            var was = Lang.Code;
            try
            {
                // The fixture's dates are American and French: the system's own regional format (« 3 November » on a
                // British PC, as Lang.Use means it) is the case after the loop.
                foreach (var (language, column) in new[] { (Lang.English, 4), (Lang.French, 5) })
                {
                    Lang.Use(language, System.Globalization.CultureInfo.GetCultureInfo(language == Lang.English ? "en-US" : "fr-FR"));
                    foreach (var row in fixture.RootElement.GetProperty("years").EnumerateArray())
                    {
                        var got = string.Join(" · ", TitleDates.Years(Text(row[0]), row[1].ValueKind == JsonValueKind.Null ? null : row[1].GetInt32(), Text(row[2]), At(row[3])));
                        Assert(got == row[column].GetString(), $"{language} {row}: « {got} »");
                    }
                    foreach (var row in fixture.RootElement.GetProperty("watched").EnumerateArray())
                    {
                        var got = TitleDates.WatchedOn(Text(row[0]), row[1].GetBoolean(), At(row[2]), At(row[3])!.Value.DateTime);
                        Assert(got == Text(row[column]), $"{language} {row}: « {got} »");
                    }
                }
                Lang.Use(Lang.English, System.Globalization.CultureInfo.GetCultureInfo("en-GB"));
                var british = TitleDates.WatchedOn("Movie", true, new DateTimeOffset(2026, 11, 3, 12, 0, 0, TimeSpan.Zero), new DateTime(2026, 12, 9, 12, 0, 0));
                Assert(british == "Watched on 3 November", $"English with a British regional format: « {british} »");
            }
            finally { Lang.Use(was); }
            return Task.CompletedTask;
        });
        await Test("Accueil à ta main : rangées dans l’ordre choisi, masquées, nouvelles bibliothèques à la suite, comme Mira web (tests/fixtures/home.json)", () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "home.json")));
            var libraries = fixture.RootElement.GetProperty("libraries").EnumerateArray()
                .Select(x => new LibrarySection(x.GetProperty("Id").GetString()!, x.GetProperty("Name").GetString()!, x.GetProperty("CollectionType").GetString())).ToList();
            static string Line(IEnumerable<HomeLayout.Row> rows) => string.Join(" ", rows.Select(x => (x.Shown ? "" : "-") + x.Key));
            foreach (var row in fixture.RootElement.GetProperty("rows").EnumerateArray())
            {
                var expected = string.Join(" ", row[1].EnumerateArray().Select(x => x.GetString()));
                var actual = Line(HomeLayout.Rows(row[0].GetString(), libraries));
                Assert(actual == expected, $"« {row[0]} »: {actual}");
            }
            var all = HomeLayout.Rows("", libraries);
            foreach (var row in fixture.RootElement.GetProperty("titles").EnumerateArray())
                Assert(all.FirstOrDefault(x => x.Key == row[0].GetString())?.Title == row[1].GetString(), $"Title of {row[0]}");
            Assert(all.First(x => x.Key == "library:a1").LibraryId == "a1", "Library id");
            foreach (var row in fixture.RootElement.GetProperty("moves").EnumerateArray())
            {
                var moved = HomeLayout.Move(row[0].GetString(), libraries, row[1].GetString()!, row[2].GetInt32());
                Assert(moved == row[3].GetString(), $"« {row[0]} » {row[1]} {row[2]}: {moved}");
            }
            foreach (var row in fixture.RootElement.GetProperty("shows").EnumerateArray())
            {
                var shown = HomeLayout.Show(row[0].GetString(), libraries, row[1].GetString()!, row[2].GetBoolean());
                Assert(shown == row[3].GetString(), $"« {row[0]} » {row[1]} {row[2]}: {shown}");
            }
            foreach (var row in fixture.RootElement.GetProperty("seeAll").EnumerateArray())
                Assert(HomeLayout.SeeAll(row[0].GetString()!, row[1].GetInt32(), row[2].GetInt32()) == row[3].GetBoolean(), $"See all of {row[0]} with {row[1]} of {row[2]}");
            // Libraries not read yet (Jellyfin silent at the start): a row ticked keeps every « New in … » of the settings.
            const string saved = "continue,latest,favorites,library:L1,collections,-library:L2";
            var ticked = HomeLayout.KeepUnread(HomeLayout.Show(saved, [], "favorites", false), saved, []);
            Assert(ticked.Contains("library:L1") && ticked.Contains("-library:L2") && ticked.Contains("-favorites"), "Library rows dropped: " + ticked);
            Assert(HomeLayout.KeepUnread("continue", saved, libraries) == "continue", "Known libraries: the value is as given");
            return Task.CompletedTask;
        });
        await Test("Collections à la main : noms refusés (vide, trop long, nom ou dossier déjà pris), dossier, droits, comme Mira web (tests/fixtures/collections.json)", () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "collections.json")));
            var collections = fixture.RootElement.GetProperty("collections").EnumerateArray().Select(x => new MediaItem
            {
                Id = x.GetProperty("Id").GetString()!, Name = x.GetProperty("Name").GetString()!, Type = "BoxSet",
                Path = x.TryGetProperty("Path", out var path) ? path.GetString() : null,
            }).ToList();
            foreach (var row in fixture.RootElement.GetProperty("names").EnumerateArray())
            {
                var refusal = TitleCollections.NameProblem(row[0].GetString(), collections, row[1].GetString());
                var problem = refusal?.Problem switch { null => null, TitleCollections.Problem.TooLong => "long", var p => p.ToString()!.ToLowerInvariant() };
                Assert(problem == row[2].GetString() && refusal?.Taken == row[3].GetString(), $"« {row[0]} »: {problem} {refusal?.Taken}");
            }
            foreach (var row in fixture.RootElement.GetProperty("folders").EnumerateArray())
                Assert(TitleCollections.Folder(row[0].GetString()) == row[1].GetString(), $"Folder of {row[0]}: {TitleCollections.Folder(row[0].GetString())}");
            foreach (var row in fixture.RootElement.GetProperty("rights").EnumerateArray())
                Assert(TitleCollections.Rights.From(row[0]) == new TitleCollections.Rights(row[1].GetBoolean(), row[2].GetBoolean()), $"Rights of {row[0]}");
            Assert(TitleCollections.Rights.From(default) == TitleCollections.Rights.None, "No policy, no rights");
            Assert(TitleCollections.Holds(new() { Type = "Movie" }) && TitleCollections.Holds(new() { Type = "Series" }) && !TitleCollections.Holds(new() { Type = "Episode" }) && !TitleCollections.Holds(new() { Type = "BoxSet" }), "What a collection takes");
            Assert(string.Join("|", TitleCollections.Sorted([new() { Name = "soirées" }, new() { Name = "Ghibli" }, new() { Name = "À montrer" }]).Select(x => x.Name)) == "À montrer|Ghibli|soirées", "Order of the menu");
            Assert(new TitleCollections.Refusal(TitleCollections.Problem.Taken, "Soirées").Text == "Ce nom est déjà pris par la collection « Soirées ».", "Text of a name taken");
            return Task.CompletedTask;
        });
        await Test("Collections à la main sur Jellyfin : un nom pris jamais envoyé, une collection vide possible, renommée entière, seule une collection supprimée", async () =>
        {
            var asked = new List<string>();
            var holding = HttpStatusCode.OK;
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(async request =>
            {
                var path = request.RequestUri!.PathAndQuery;
                asked.Add($"{request.Method} {path}{(request.Content is null ? "" : " " + await request.Content.ReadAsStringAsync())}");
                if (path.StartsWith("/Items?", StringComparison.Ordinal) && path.Contains("includeItemTypes=BoxSet"))
                    return JsonResponse(new { Items = new object[] { new { Id = "c1", Name = "Soirées", Type = "BoxSet", Path = "/config/data/collections/Soirées [boxset]" }, new { Id = "c2", Name = "Dimanche", Type = "BoxSet", Path = "/config/data/collections/Ancien nom [boxset]" } }, TotalRecordCount = 2 });
                if (path.StartsWith("/Collections?", StringComparison.Ordinal)) return JsonResponse(new { Id = "c9" });
                if (path.StartsWith("/Items/c1/Collections", StringComparison.Ordinal)) return holding == HttpStatusCode.OK ? JsonResponse(new { Items = new object[] { new { Id = "c1", Type = "BoxSet" }, new { Id = "f1", Type = "Folder" } } }) : new HttpResponseMessage(holding);
                if (path.StartsWith("/Items/c2?", StringComparison.Ordinal)) return JsonResponse(new { Id = "c2", Name = "Dimanche", Type = "BoxSet", Overview = "Pour le dimanche", LockedFields = new[] { "Name" } });
                if (path.StartsWith("/Items/film?", StringComparison.Ordinal)) return JsonResponse(new { Id = "film", Name = "Alien", Type = "Movie" });
                if (path == "/Users/Me") return JsonResponse(new { Policy = new { IsAdministrator = false, EnableCollectionManagement = true } });
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }));
            foreach (var taken in new[] { " soirées", "ancien nom" })
            {
                try { await client.CreateCollectionAsync(taken, ["film"]); throw new Exception("A name taken was sent: " + taken); }
                catch (UserInputException ex) { Assert(ex.Message.StartsWith("Ce nom est déjà pris", StringComparison.Ordinal), ex.Message); }
            }
            Assert(!asked.Any(x => x.StartsWith("POST /Collections", StringComparison.Ordinal)), "Sent: " + string.Join(" | ", asked));
            Assert(await client.CreateCollectionAsync(" À montrer ", ["film", "série 2"]) == "c9" && asked[^1] == "POST /Collections?name=%C3%80%20montrer&ids=film,s%C3%A9rie%202", asked[^1]);
            Assert(await client.CreateCollectionAsync("Vide", []) == "c9" && asked[^1] == "POST /Collections?name=Vide", asked[^1]);
            await client.SetInCollectionAsync("c1", ["film"], inside: true);
            Assert(asked[^1] == "POST /Collections/c1/Items?ids=film", asked[^1]);
            await client.SetInCollectionAsync("c1", ["film"], inside: false);
            Assert(asked[^1] == "DELETE /Collections/c1/Items?ids=film", asked[^1]);
            Assert((await client.CollectionsOfAsync("c1"))!.SetEquals(["c1"]), "Collections holding a title");
            holding = HttpStatusCode.NotFound;
            Assert(await client.CollectionsOfAsync("c1") is null, "Jellyfin 10.x: cannot say");
            Assert(await client.CollectionRightsAsync() == new TitleCollections.Rights(true, false), "Rights from Users/Me");

            // Renamed: its old folder stays taken by it, its other details sent back as they were.
            try { await client.RenameCollectionAsync("c2", "Soirées"); throw new Exception("Renamed to a name taken"); } catch (UserInputException) { }
            await client.RenameCollectionAsync("c2", "Ancien nom");
            Assert(asked[^1].StartsWith("POST /Items/c2 ", StringComparison.Ordinal) && asked[^1].Contains("\"Name\":\"Ancien nom\"") && asked[^1].Contains("\"Overview\":\"Pour le dimanche\"") && asked[^1].Contains("\"LockedFields\":[\"Name\"]"), asked[^1]);
            // Jellyfin deletes a film's files by the same route: only a collection goes.
            asked.Clear();
            try { await client.DeleteCollectionAsync("film"); throw new Exception("A film was deleted"); }
            catch (UserInputException ex) { Assert(ex.Message == "Ce n’est pas une collection : Mira n’y touche pas." && !asked.Any(x => x.StartsWith("DELETE", StringComparison.Ordinal)), string.Join(" | ", asked)); }
            await client.DeleteCollectionAsync("c2");
            Assert(asked[^1] == "DELETE /Items/c2", asked[^1]);
        });
        await Test("Collections à la main : un nom pris est refusé même après la 500e collection, et le menu les liste toutes", async () =>
        {
            // Jellyfin 12.1 gives a page of what it is asked (507 collections there: 500, then 7); a collection created under
            // the name of one past the first page took its place, which lost its titles.
            var collections = Enumerable.Range(0, 506).Select(i => (Id: $"c{i}", Name: $"Collection {i:000}"))
                .Append((Id: "late", Name: "Zzz Soirées")).ToList();
            var asked = new List<string>();
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(request =>
            {
                var path = request.RequestUri!.PathAndQuery; asked.Add($"{request.Method} {path}");
                if (path.StartsWith("/Items?", StringComparison.Ordinal) && path.Contains("includeItemTypes=BoxSet"))
                {
                    var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
                    var start = int.Parse(query["startIndex"] ?? "0", System.Globalization.CultureInfo.InvariantCulture); var limit = int.Parse(query["limit"] ?? "100000", System.Globalization.CultureInfo.InvariantCulture);
                    var page = collections.Skip(start).Take(limit).Select(x => new { x.Id, x.Name, Type = "BoxSet", Path = $"/config/data/collections/{x.Name} [boxset]" });
                    return Task.FromResult(JsonResponse(new { Items = page, TotalRecordCount = collections.Count }));
                }
                if (path.StartsWith("/Collections?", StringComparison.Ordinal)) return Task.FromResult(JsonResponse(new { Id = "made" }));
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
            }));
            try { await client.CreateCollectionAsync("zzz soirées", ["film"]); throw new Exception("The name of the 507th collection was sent: " + string.Join(" | ", asked)); }
            catch (UserInputException ex) { Assert(ex.Message == "Ce nom est déjà pris par la collection « Zzz Soirées ».", ex.Message); }
            Assert(!asked.Any(x => x.StartsWith("POST /Collections", StringComparison.Ordinal)), "Sent: " + string.Join(" | ", asked));
            try { await client.RenameCollectionAsync("c3", "Zzz Soirées"); throw new Exception("Renamed to the name of the 507th collection"); } catch (UserInputException) { }
            var all = await client.CollectionsAsync();
            Assert(all.Count == 507 && all[^1].Id == "late", $"Listed: {all.Count}");
            asked.Clear();
            Assert((await client.CollectionsAsync(30)).Count == 30 && asked.Count == 1 && asked[0].Contains("limit=30"), "Home's row: " + string.Join(" | ", asked));
            Assert(await client.CreateCollectionAsync("Nouvelle", []) == "made", "A free name");
        });
        await Test("Au hasard : deux titres tirés par Jellyfin avec les filtres de la grille, jamais une collection ni deux fois de suite le même, jamais dans le cache", async () =>
        {
            MediaItem T(string id, string type = "Movie") => new() { Id = id, Name = id, Type = type };
            Assert(RandomTitle.Pick([T("a"), T("b")], "a")?.Id == "b" && RandomTitle.Pick([T("a"), T("b")], "b")?.Id == "a" && RandomTitle.Pick([T("a"), T("b")], null)?.Id == "a", "Not the last one opened");
            Assert(RandomTitle.Pick([T("a")], "a")?.Id == "a" && RandomTitle.Pick([], "a") is null, "A page of one title opens it again; an empty draw opens nothing");
            Assert(RandomTitle.Pick([T("box", "BoxSet"), T("a")], null)?.Id == "a" && RandomTitle.Pick([T("box", "BoxSet")], null) is null, "Never a collection");
            Assert(RandomTitle.Types("Movie,Series,BoxSet") == "Movie,Series" && RandomTitle.Types("BoxSet") == "Movie,Series" && RandomTitle.Types("Series") == "Series", "Types without collections");
            var query = new CatalogQuery { Genre = "Animation", Sort = "rating", PersonId = "p 1" };
            var url = RandomTitle.Request("user-1", "Movie,Series,BoxSet", "lib-1", true, query);
            Assert(url.Contains("includeItemTypes=Movie,Series&") && url.Contains("&limit=2&") && url.Contains("&genres=Animation") && url.Contains("&personIds=p%201") && url.Contains("&parentId=lib-1")
                && url.Contains("&isFavorite=true") && url.Contains("&collapseBoxSetItems=false") && url.EndsWith("&sortBy=Random") && url.Split("sortBy=").Length == 2 && !url.Contains("sortOrder"), url);
            Assert(!query.For("Movie").Contains("Random") && !query.CacheKey.Contains("Random", StringComparison.OrdinalIgnoreCase) && new CatalogQuery { Sort = "random" }.For("Movie").Contains("sortBy=DateCreated"), "Never a sort of « Sort by » nor in the page cache");
            Assert(query.For("Movie") == query.Narrowing("Movie") + query.Sorting("Movie"), "The grid's request unchanged");
            string? sent = null;
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(request =>
            {
                sent = request.RequestUri!.PathAndQuery;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"Items\":[{\"Id\":\"x\",\"Name\":\"X\",\"Type\":\"Movie\"},{\"Id\":\"y\",\"Name\":\"Y\",\"Type\":\"Series\"}],\"TotalRecordCount\":9}", System.Text.Encoding.UTF8, "application/json") });
            }));
            var drawn = await client.RandomAsync("Movie", null, false, null);
            Assert(drawn.Select(x => x.Id).SequenceEqual(["x", "y"]) && sent!.StartsWith("/Items?userId=user-1&recursive=true&includeItemTypes=Movie&limit=2") && sent.EndsWith("&collapseBoxSetItems=false&sortBy=Random"), sent ?? "");
            Assert(RandomTitle.Label == "Au hasard", "French");
        });
        await Test("Recherches récentes : la plus récente d'abord, sans doublon de casse, huit au plus, gardées dans le cache du compte au-delà de 30 jours", () =>
        {
            var list = RecentSearches.Add([], "  Dune ");
            Assert(list.SequenceEqual(["Dune"]), "Spaces around dropped");
            Assert(RecentSearches.Add(list, "   ").SequenceEqual(["Dune"]) && RecentSearches.Add(list, "").SequenceEqual(["Dune"]), "An empty search is not kept");
            list = RecentSearches.Add(RecentSearches.Add(list, "miyazaki"), "arcane");
            Assert(list.SequenceEqual(["arcane", "miyazaki", "Dune"]), "Newest first: " + string.Join(",", list));
            list = RecentSearches.Add(list, "DUNE");
            Assert(list.SequenceEqual(["DUNE", "arcane", "miyazaki"]), "The same words in another case: one entry, the new writing first: " + string.Join(",", list));
            var many = Enumerable.Range(1, 12).Aggregate(new List<string>(), (x, i) => RecentSearches.Add(x, $"search {i}"));
            Assert(many.Count == 8 && many[0] == "search 12" && many[7] == "search 5", "Eight at most: " + string.Join(",", many));
            Assert(RecentSearches.Remove(list, "Arcane").SequenceEqual(["DUNE", "miyazaki"]) && RecentSearches.Remove(list, "none").Count == 3, "Remove one, whatever its case");
            Assert(RecentSearches.Again("Dune") == "Rechercher de nouveau : Dune" && RecentSearches.Heading == "Recherches récentes" && RecentSearches.Clear == "Effacer" && RecentSearches.RemoveLabel == "Retirer", "French");
            var french = Lang.Culture;
            try { Lang.Use("en", System.Globalization.CultureInfo.GetCultureInfo("en-US")); Assert(RecentSearches.Again("Dune") == "Search again: Dune" && RecentSearches.ClearSaid == "Clear recent searches" && RecentSearches.Heading == "Recent searches", "English"); }
            finally { Lang.Use("fr", french); }
            var store = Store("recent-searches");
            Assert(store.RecentSearches().Count == 0, "None at first");
            store.SaveRecentSearches(many);
            store.Prune(DateTimeOffset.UtcNow.AddDays(31));
            Assert(store.RecentSearches().SequenceEqual(many), "Forgotten with the cached pages");
            return Task.CompletedTask;
        });
        await Test("Continuer à regarder : un titre retiré disparaît jusqu’à sa prochaine lecture, et sa reprise est remise à zéro", async () =>
        {
            var removed = DateTimeOffset.UtcNow.AddHours(-1);
            MediaItem Film(string id, DateTimeOffset? played) => new() { Id = id, Name = id, Type = "Movie", UserData = new() { PlaybackPositionTicks = 600_000_000, LastPlayedDate = played } };
            MediaItem Next(string id, string series) => new() { Id = id, Name = id, Type = "Episode", SeriesId = series, SeriesName = "Show", UserData = new() };
            var row = new List<MediaItem> { Film("dropped", removed.AddDays(-2)), Next("e4", "show"), Film("kept", removed.AddDays(-1)) };
            var hidden = new Dictionary<string, DateTimeOffset> { ["dropped"] = removed, ["show"] = removed };
            Assert(ContinueWatching.WithoutHidden(row, hidden, []).Select(x => x.Id).SequenceEqual(["kept"]), "A removed film, or the next episode of a removed series, stayed in the row");
            Assert(ContinueWatching.WithoutHidden(row, new Dictionary<string, DateTimeOffset>(), []).Count == 3, "Nothing removed, everything shown");
            var playedAgain = new List<MediaItem> { new() { Id = "e3", Type = "Episode", SeriesId = "show", UserData = new() { LastPlayedDate = removed.AddMinutes(5) } } };
            Assert(ContinueWatching.WithoutHidden(row, hidden, playedAgain).Select(x => x.Id).SequenceEqual(["e4", "kept"]), "A series played again since did not come back");
            Assert(ContinueWatching.WithoutHidden([Film("dropped", removed.AddMinutes(1))], hidden, []).Count == 1, "A film resumed elsewhere since did not come back");

            // Kept per account, beyond the 30 days after which cached pages are forgotten; « Annuler » puts it back.
            var store = Store("resume-hidden");
            store.HideFromResume("dropped", removed); store.HideFromResume("show", removed);
            store.Prune(DateTimeOffset.UtcNow.AddDays(31));
            Assert(store.HiddenFromResume() is { Count: 2 } kept && kept["show"] == removed, "The removed titles were forgotten with the cache");
            store.HideFromResume("show", null);
            Assert(store.HiddenFromResume().Keys.SequenceEqual(["dropped"]), "« Annuler » did not put the series back");

            // On Jellyfin: only the resume point changes (its other user data are kept, checked on 12.1).
            string? sent = null;
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(async request =>
            {
                sent = request.Method + " " + request.RequestUri!.PathAndQuery + " " + await request.Content!.ReadAsStringAsync();
                return new HttpResponseMessage(HttpStatusCode.OK);
            }));
            await client.SetPlaybackPositionAsync("film 1", -5);
            Assert(sent == "POST /UserItems/film%201/UserData?userId=user-1 {\"PlaybackPositionTicks\":0}", "Request: " + sent);
        });
        await Test("Fiche : l’image du fichier (« 4K · HDR10 ») comme Mira web, et l’heure de fin (tests/fixtures/quality.json)", () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "quality.json")));
            static int? Number(JsonElement value) => value.ValueKind == JsonValueKind.Null ? null : value.GetInt32();
            static string? Text(JsonElement value) => value.ValueKind == JsonValueKind.Null ? null : value.GetString();
            foreach (var row in fixture.RootElement.GetProperty("videos").EnumerateArray())
            {
                var video = new MediaStream { Type = "Video", Width = Number(row[0]), Height = Number(row[1]), VideoRangeType = Text(row[2]), VideoRange = Text(row[3]) };
                var label = MediaQuality.Label(new MediaSource { MediaStreams = [new() { Type = "Audio", Index = 1 }, video] })?.Replace("  ·  ", " · ") ?? "";
                Assert(label == Text(row[4]), $"{row[0]} × {row[1]} {row[2]} : « {label} » au lieu de « {Text(row[4])} »");
            }
            // As Jellyfin sends a film alone (Items/{id}); a card without its files keeps them out of the caches.
            var film = JsonSerializer.Deserialize<MediaItem>("""
                {"Id":"f","Type":"Movie","RunTimeTicks":49200000000,"MediaSources":[{"Id":"s","MediaStreams":[{"Type":"Audio","Index":1},
                 {"Type":"Video","Index":0,"Width":3840,"Height":1600,"VideoRange":"HDR","VideoRangeType":"DOVIWithHDR10"}]}]}
                """, Json.Options)!;
            Assert(MediaQuality.Label(film) == "4K  ·  Dolby Vision" && MediaQuality.Label(new MediaItem()) is null, "Film: " + MediaQuality.Label(film));
            Assert(!JsonSerializer.Serialize(new MediaItem(), Json.Options).Contains("MediaSources"), "A card without files wrote MediaSources");

            var now = new DateTime(2026, 10, 13, 22, 50, 30);
            var resumed = film with { UserData = new() { PlaybackPositionTicks = TimeSpan.FromMinutes(60).Ticks } };
            Assert(MediaQuality.EndsAt(film, now, resume: false) == "Fin à 0 h 12" && MediaQuality.EndsAt(resumed, now, resume: true) == "Fin à 23 h 12"
                && MediaQuality.EndsAt(resumed, now, resume: false) == "Fin à 0 h 12", "End: " + MediaQuality.EndsAt(resumed, now, resume: true));
            Assert(MediaQuality.EndsAt(new MediaItem(), now, false) is null && MediaQuality.EndsAt(null, now, false) is null
                && MediaQuality.EndsAt(film with { UserData = new() { PlaybackPositionTicks = film.RunTimeTicks!.Value } }, now, true) is null, "An end without a length, or past it");
            // 82 min long, begun at 60: what is left, beside Reprendre.
            Assert(MediaQuality.Left(resumed) == "22 min restantes" && MediaQuality.Left(film) is null
                && MediaQuality.Left(film with { UserData = new() { PlaybackPositionTicks = TimeSpan.FromMinutes(5).Ticks } }) == "1 h 17 restantes", "Left: " + MediaQuality.Left(resumed));
            // To the nearest minute (an episode of 24:23 is « 24 min », 24:07 left at 1:44 of 25:51 « 24 min »), never 0.
            var short24 = film with { RunTimeTicks = TimeSpan.Parse("00:24:23").Ticks, UserData = new() };
            Assert(short24.DurationLabel == "24 min" && (short24 with { RunTimeTicks = TimeSpan.Parse("00:24:40").Ticks }).DurationLabel == "25 min"
                && MediaItem.FormatDuration(TimeSpan.Parse("01:59:40")) == "2 h 00" && MediaItem.FormatDuration(TimeSpan.FromSeconds(10)) == "1 min"
                && MediaQuality.Left(TimeSpan.Parse("00:24:07")) == "24 min restantes" && MediaQuality.Left(TimeSpan.FromSeconds(20)) == "1 min restante" && MediaQuality.Left(TimeSpan.Zero) is null,
                $"Rounded: {short24.DurationLabel}, {MediaQuality.Left(TimeSpan.Parse("00:24:07"))}");
            // On the hour, English says « 2 hr left », never « 2 hr 0 min left » (French keeps « 2 h 00 restantes »).
            var wasLanguage = Lang.Code; Lang.Use(Lang.English);
            try
            {
                Assert(MediaQuality.Left(TimeSpan.FromMinutes(120)) == "2 hr left" && MediaQuality.Left(TimeSpan.FromMinutes(61)) == "1 hr 1 min left"
                    && Together.AtText(3600) == "at 1 hr" && Mira.Core.TorLink.RemoteLines.Remaining(7200) == "2 hr", "On the hour: " + MediaQuality.Left(TimeSpan.FromMinutes(120)));
            }
            finally { Lang.Use(wasLanguage); }
            Assert(MediaQuality.Left(TimeSpan.FromMinutes(120)) == "2 h 00 restantes", "On the hour, French: " + MediaQuality.Left(TimeSpan.FromMinutes(120)));
            // A few seconds watched start over (« Regarder »); a minute in, or 5 % of a short title, it resumes.
            Assert(!(short24 with { UserData = new() { PlaybackPositionTicks = TimeSpan.FromSeconds(3).Ticks } }).Resumable
                && (short24 with { UserData = new() { PlaybackPositionTicks = TimeSpan.FromSeconds(61).Ticks } }).Resumable
                && (short24 with { RunTimeTicks = TimeSpan.FromSeconds(18).Ticks, UserData = new() { PlaybackPositionTicks = TimeSpan.FromSeconds(7).Ticks } }).Resumable
                && MediaQuality.Left(short24 with { UserData = new() { PlaybackPositionTicks = TimeSpan.FromSeconds(3).Ticks } }) is null, "Resume floor");
            // The player's time (maquette B, 2026-11-14): what is left after a minus sign, the end at this speed, the line above the time.
            Assert(PlayerTime.Position(13 * 60 + 42, 40 * 60 + 12, false) == "13:42" && PlayerTime.Position(13 * 60 + 42, 40 * 60 + 12, true) == "\u221226:30"
                && PlayerTime.Position(10, 0, true) == "0:10", "Time: " + PlayerTime.Position(13 * 60 + 42, 40 * 60 + 12, true));
            var evening = new DateTime(2026, 11, 14, 22, 14, 48);
            // The nights the clocks change in Paris: 1:30 and an hour and a half later is 4:00 in March, 2:00 in October.
            var paris = TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris"); var length = TimeSpan.FromMinutes(90);
            Assert(PlayerTime.Later(new DateTime(2026, 3, 29, 1, 30, 0), length, paris).TimeOfDay == TimeSpan.FromHours(4) && PlayerTime.Later(new DateTime(2026, 10, 25, 1, 30, 0), length, paris).TimeOfDay == TimeSpan.FromHours(2)
                && PlayerTime.Later(new DateTime(2026, 12, 31, 23, 30, 0), length, paris) == new DateTime(2027, 1, 1, 1, 0, 0) && PlayerTime.Later(new DateTime(2026, 12, 26, 1, 30, 0), length).TimeOfDay == TimeSpan.FromHours(3), "The night the clocks change");
            Assert(PlayerTime.EndsAt(13 * 60 + 42, 40 * 60 + 12, 1, evening) == "Fin à 22 h 41" && PlayerTime.EndsAt(0, 3600, 2, evening) == "Fin à 22 h 44"
                && PlayerTime.EndsAt(0, 0, 1, evening) is null && PlayerTime.EndsAt(0, double.NaN, 1, evening) is null, "Ends: " + PlayerTime.EndsAt(13 * 60 + 42, 40 * 60 + 12, 1, evening));
            Assert(PlayerTime.Line("Partie A", "Fin à 22 h 41") == "Partie A · Fin à 22 h 41" && PlayerTime.Line(null, "Fin à 22 h 41") == "Fin à 22 h 41" && PlayerTime.Line("", null) == "", "Line");
            return Task.CompletedTask;
        });
        await Test("Fiche : la rangée « Bonus » lit les vidéos des dossiers Extras, nommées comme sur Mira web (tests/fixtures/extras.json)", async () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "extras.json")));
            foreach (var row in fixture.RootElement.GetProperty("kinds").EnumerateArray())
            {
                var type = row[0].ValueKind == JsonValueKind.Null ? null : row[0].GetString();
                Assert((PlayerText.ExtraKind(type) ?? "") == row[1].GetString(), $"{type} : « {PlayerText.ExtraKind(type)} »");
            }
            // As Jellyfin 12.1 answers: a plain list, not { Items }, each video with its kind and its own picture.
            string? asked = null;
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(request =>
            {
                asked = request.RequestUri!.PathAndQuery;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""
                    [{"Id":"e1","Name":"Tournage","Type":"Video","ExtraType":"BehindTheScenes","RunTimeTicks":50080000,"ImageTags":{"Primary":"t"}},
                     {"Id":"e2","Name":"Bêtisier","Type":"Video","ExtraType":"Unknown","RunTimeTicks":50080000}]
                    """, System.Text.Encoding.UTF8, "application/json") });
            }));
            var extras = await client.ExtrasAsync("film 1");
            Assert(asked == "/Items/film%201/SpecialFeatures?userId=user-1", "Request: " + asked);
            Assert(extras.Select(x => (x.Id, x.ExtraType)).SequenceEqual([("e1", "BehindTheScenes"), ("e2", "Unknown")]) && Artwork.Landscape(extras[0]) == new ImageRef("e1", "Primary", "t"), "Extras: " + string.Join(", ", extras.Select(x => x.Id)));
            var film = JsonSerializer.Deserialize<MediaItem>("""{"Id":"f","Type":"Movie","SpecialFeatureCount":2}""", Json.Options)!;
            Assert(film.SpecialFeatureCount == 2 && new MediaItem().SpecialFeatureCount is null, "SpecialFeatureCount");
        });
        await Test("Distribution doublée : un personnage, une carte, sa voix d’origine, comme l’iPhone (tests/fixtures/cast.json)", () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "cast.json")));
            var director = new PersonInfo { Id = "d1", Name = "Réa Lisatrice", Type = "Director" };
            foreach (var x in fixture.RootElement.GetProperty("cases").EnumerateArray())
            {
                var name = x.GetProperty("name").GetString();
                var voices = x.GetProperty("people").EnumerateArray().Select(p => new PersonInfo { Id = "id " + p[0], Name = p[0].GetString()!, Role = p[1].GetString(), Type = "Actor" }).ToList();
                var originals = x.GetProperty("originals").EnumerateArray().Select(n => "id " + n).ToHashSet();
                var title = new MediaItem { Id = "t", Name = "T", Type = "Series", People = DubbedCast.Of([.. voices, director], originals) };
                Assert(title.Cast.SequenceEqual(x.GetProperty("cast").EnumerateArray().Select(n => n.GetString()!)), $"{name}: {string.Join(", ", title.Cast)}");
                Assert(title.Directors.Length == 1 && ReferenceEquals(DubbedCast.Of(title.People), title.People), $"{name}: the crew stays, and nothing is left to sort out");
            }
            return Task.CompletedTask;
        });
        await Test("Distribution doublée : les voix d’origine demandées à Jellyfin une fois, la fiche ouverte même sans réponse", async () =>
        {
            var asked = new List<string>(); var refuse = true;
            object Voice(string name, string role) => new { Id = "id-" + name, Name = name, Role = role, Type = "Actor" };
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(request =>
            {
                var path = request.RequestUri!.PathAndQuery;
                if (path.StartsWith("/Items?", StringComparison.Ordinal))
                {
                    asked.Add(path);
                    return Task.FromResult(refuse ? new HttpResponseMessage(HttpStatusCode.InternalServerError) : JsonResponse(new
                    {
                        Items = new object[] { new { Id = "id-Steven", Name = "Steven", Type = "Person", ProviderIds = new { AniList = "1" } }, new { Id = "id-Kazuya", Name = "Kazuya", Type = "Person", ProviderIds = new { AniList = "2", AniDB = "3" } } },
                        TotalRecordCount = 2,
                    }));
                }
                return Task.FromResult(path.Contains("/film", StringComparison.Ordinal)
                    ? JsonResponse(new { Id = "film", Name = "Film", Type = "Movie", People = new[] { Voice("Ana", "Self"), Voice("Ben", "Self") } })
                    : JsonResponse(new { Id = "serie", Name = "Série", Type = "Series", People = new[] { Voice("Steven", "Mugen"), Voice("Kazuya", "Mugen"), Voice("Kirk", "Jin"), Voice("Ginpei", "Jin"), Voice("Ayako", "Fuu"), Voice("Kari", "Fuu"), Voice("Seul", "Narrateur") } }));
            }));
            Assert((await client.ItemAsync("film")).Cast.SequenceEqual(["Ana", "Ben"]) && asked.Count == 0, "Any other title: nothing asked, nothing changed");
            Assert((await client.ItemAsync("serie")).Cast.SequenceEqual(["Steven", "Kirk", "Ayako", "Seul"]) && asked.Count == 1, "Refused: the page opens with the first voices");
            refuse = false;
            Assert((await client.ItemAsync("serie")).Cast.SequenceEqual(["Kazuya", "Kirk", "Ayako", "Seul"]) && asked.Count == 2, "Asked again, the original voice");
            Assert(asked[1] == "/Items?userId=user-1&ids=id-Steven,id-Kazuya,id-Kirk,id-Ginpei,id-Ayako,id-Kari&fields=ProviderIds&enableImages=false&enableUserData=false&enableTotalRecordCount=false", "Asked: " + asked[1]);
            Assert((await client.ItemAsync("serie")).Cast[0] == "Kazuya" && asked.Count == 2, "Read again: known");
        });
        await Test("Fiche : un acteur ou un réalisateur mène à ses titres de la bibliothèque, avec les autres filtres", async () =>
        {
            var item = new MediaItem
            {
                Id = "film", Name = "Aube Claire", Type = "Movie",
                People =
                [
                    new() { Id = "p1", Name = " Jeanne Essai ", Type = "Actor" }, new() { Id = "p1b", Name = "jeanne essai", Type = "Actor" },
                    new() { Name = "Sans Fiche", Type = "Actor" }, new() { Id = "d1", Name = "Réa Lisatrice", Type = "Director" }, new() { Id = "w1", Name = "Scé Nariste", Type = "Writer" }
                ]
            };
            Assert(item.CastPeople.Select(x => (x.Id, x.Name)).SequenceEqual([("p1", "Jeanne Essai"), ((string?)null, "Sans Fiche")]) && item.Cast.SequenceEqual(["Jeanne Essai", "Sans Fiche"]), "Cast: names trimmed, one per name, ids kept");
            Assert(item.DirectorPeople.Single() is { Id: "d1", Name: "Réa Lisatrice" }, "Director");
            var crowd = item with { People = [.. Enumerable.Range(1, 15).Select(i => new PersonInfo { Id = $"a{i}", Name = $"Acteur {i}", Type = "Actor" })] };
            Assert(crowd.CastPeople.Length == 12 && crowd.CastPeople[^1].Id == "a12", "Cast: twelve, in Jellyfin's order, as the iPhone");
            var query = new CatalogQuery(Year: 2002, Sort: "title", PersonId: "p 1");
            Assert(query.Parameters.Contains("&personIds=p%201") && query.Parameters.Contains("&years=2002") && query.CacheKey != (query with { PersonId = null }).CacheKey, "Person filter: " + query.Parameters);
            Assert(!new CatalogQuery().Parameters.Contains("personIds"), "No person, no filter");
            Uri? requested = null;
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(request => { requested = request.RequestUri; return Task.FromResult(JsonResponse(new { Items = Array.Empty<object>(), TotalRecordCount = 0 })); }));
            await client.BrowseAsync(filters: new CatalogQuery(PersonId: "d1"));
            Assert(requested!.Query.Contains("personIds=d1") && requested.Query.Contains("includeItemTypes=Movie,Series"), "Request: " + requested);
            // Checked on Jellyfin 12.1 with actors and a director read from .nfo files: the people come with their id, and
            // personIds returns exactly their films, also with a year and a sort.
        });
        await Test("Série : tous ses épisodes, même au-delà de 500, sans ceux que Jellyfin liste comme manquants", async () =>
        {
            // Jellyfin 12.1 with a 523-episode series cut the list at S01E500 when asked for 500: no season 2 on the title page,
            // and no next episode after the 500th.
            Uri? requested = null;
            var episodes = Enumerable.Range(1, 523).Select(i => new { Id = $"e{i}", Name = $"Épisode {i}", Type = "Episode", SeriesId = "long", ParentIndexNumber = i <= 520 ? 1 : 2, IndexNumber = i <= 520 ? i : i - 520 }).ToArray();
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(request => { requested = request.RequestUri; return Task.FromResult(JsonResponse(new { Items = episodes, TotalRecordCount = episodes.Length })); }));
            var result = await client.EpisodesAsync("long");
            Assert(!requested!.Query.Contains("limit=") && requested.Query.Contains("isMissing=false"), "Every episode, none missing: " + requested);
            Assert(result.Items.Count == 523 && result.Items[^1] is { ParentIndexNumber: 2, IndexNumber: 3 }, "The last season arrives");
        });
        await Test("Série : une saison de plus de 100 épisodes se choisit par tranches de 100", () =>
        {
            MediaItem Episode(int season, int number) => new() { Id = $"s{season}e{number}", Name = $"Épisode {number}", Type = "Episode", ParentIndexNumber = season, IndexNumber = number };
            var episodes = new[] { Episode(0, 1) }.Concat(Enumerable.Range(1, 520).Select(i => Episode(1, i))).Concat(Enumerable.Range(1, 3).Select(i => Episode(2, i))).ToList();
            var pages = EpisodePages.From(episodes);
            Assert(pages.Select(x => x.Label).SequenceEqual(["Épisodes spéciaux", "Saison 1 · 1–100", "Saison 1 · 101–200", "Saison 1 · 201–300", "Saison 1 · 301–400", "Saison 1 · 401–500", "Saison 1 · 501–520", "Saison 2"]),
                "Pages: " + string.Join(" | ", pages.Select(x => x.Label)));
            Assert(EpisodePages.Episodes(episodes, pages[6]).Select(x => x.IndexNumber).SequenceEqual(Enumerable.Range(501, 20).Select(x => (int?)x)), "The last slice holds 501 to 520");
            Assert(EpisodePages.Holding(pages, episodes, episodes.Single(x => x.Id == "s1e250")) == pages[3] && EpisodePages.Holding(pages, episodes, episodes[^1]) == pages[^1], "The page of an episode");
            Assert(EpisodePages.Holding(pages, episodes, Episode(1, 999)) is null && EpisodePages.Holding(pages, episodes, null) is null, "An episode not in the list has no page");
            // Next and previous stay among their kind: no S01E01 after the last special, no special before S01E01.
            var withSpecials = new[] { Episode(0, 1), Episode(0, 2), Episode(1, 1), Episode(1, 2), Episode(2, 1) };
            Assert(EpisodePages.After(withSpecials, "s0e1")?.Id == "s0e2" && EpisodePages.After(withSpecials, "s0e2") is null && EpisodePages.Before(withSpecials, "s1e1") is null
                && EpisodePages.After(withSpecials, "s1e2")?.Id == "s2e1" && EpisodePages.Before(withSpecials, "s2e1")?.Id == "s1e2" && EpisodePages.After(withSpecials, "s2e1") is null
                && EpisodePages.After(withSpecials, "gone") is null, "Next and previous around the specials");
            // Numbered from where the season starts, as anime often are, and without numbers.
            var numbered = Enumerable.Range(1, 150).Select(i => Episode(3, 400 + i)).ToList();
            Assert(EpisodePages.From(numbered).Select(x => x.Label).SequenceEqual(["Saison 3 · 401–500", "Saison 3 · 501–550"]), "Labels use the episode numbers");
            var unnumbered = Enumerable.Range(1, 101).Select(i => new MediaItem { Id = $"u{i}", Name = "?", Type = "Episode" }).ToList();
            Assert(EpisodePages.From(unnumbered).Select(x => x.Label).SequenceEqual(["Saison 1 · 1–100", "Saison 1 · 101"]), "Without numbers, their position");
            Assert(EpisodePages.From(Enumerable.Range(1, 100).Select(i => Episode(1, i)).ToList()).Single().Label == "Saison 1", "100 episodes stay one page");
            // Each season by its own name, as on the iPhone (« Le fondu », Dell 2026-11-19: Monogatari's pills said « Season 1 » to « Season 14 »).
            MediaItem In(int season, int number, string? named) => Episode(season, number) with { SeasonName = named };
            var monogatari = new[] { In(0, 1, "Specials"), In(1, 1, "Bakemonogatari"), In(2, 1, " Nisemonogatari "), In(3, 1, "Nekomonogatari (Black)") };
            var named = EpisodePages.From(monogatari).Select(x => x.Label).ToList();
            Assert(named.SequenceEqual(["Épisodes spéciaux", "Bakemonogatari", "Nisemonogatari", "Nekomonogatari (Black)"]), "Every season named: its name: " + string.Join(" | ", named));
            // Some named, others not (Haikyu!! on the Dell, 2026-12-10): numbers everywhere, never numbers and titles mixed.
            var mixed = new[] { In(0, 1, "Specials"), In(1, 1, "Bakemonogatari"), In(2, 1, " Nisemonogatari "), In(3, 1, "Season 3"), In(4, 1, "Saison 04"), In(5, 1, null), In(6, 1, "Season 2"), In(7, 1, "Staffel 7") };
            named = EpisodePages.From(mixed).Select(x => x.Label).ToList();
            Assert(named.SequenceEqual(["Épisodes spéciaux", "Saison 1", "Saison 2", "Saison 3", "Saison 4", "Saison 5", "Saison 6", "Saison 7"]), "Some named, others not: Mira's labels: " + string.Join(" | ", named));
            // TheTVDB's absent seasons decide with the others (Dell, 2026-12-10): one without a name numbers the row
            // (Bleach), named ones keep it (Monogatari's 15 to 18).
            named = EpisodePages.From(monogatari, absent: [In(4, 1, "Season 4")]).Select(x => x.Label).ToList();
            Assert(named.SequenceEqual(["Épisodes spéciaux", "Saison 1", "Saison 2", "Saison 3"]), "Beside an absent season without a name: Mira's labels: " + string.Join(" | ", named));
            named = EpisodePages.From(monogatari, absent: [In(4, 1, "Orokamonogatari")]).Select(x => x.Label).ToList();
            Assert(named.SequenceEqual(["Épisodes spéciaux", "Bakemonogatari", "Nisemonogatari", "Nekomonogatari (Black)"]), "Beside a named absent season: names: " + string.Join(" | ", named));
            Assert(EpisodeTiles.Pill(new EpisodePage(4, 0, 0, "Season 3 · part 2 · not in library", Absent: true)) == ("Season 3 · part 2", "not in library"), "A name holding « · », then its note");
            // A virtual episode keeps « Season 17 » when its season was named afterwards (Monogatari on the Dell): the season item's name.
            var stale = new[] { In(17, 1, "Season 17") with { SeasonId = "s17" }, In(18, 1, "Season 18") with { SeasonId = "s18" } };
            var renamed = EpisodePages.NamedBySeason(stale, [new MediaItem { Id = "S17", Type = "Season", Name = "Nademonogatari" }, new MediaItem { Id = "s18", Type = "Episode", Name = "Not a season" }]);
            Assert(renamed.Select(x => x.SeasonName).SequenceEqual(["Nademonogatari", "Season 18"]), "Season names from the season items: " + string.Join(" | ", renamed.Select(x => x.SeasonName)));
            var long1 = Enumerable.Range(1, 120).Select(i => In(1, i, "One Piece")).ToList();
            Assert(EpisodePages.From(long1).Select(x => x.Label).SequenceEqual(["One Piece · 1–100", "One Piece · 101–120"]), "A long named season in slices");
            return Task.CompletedTask;
        });
        await Test("Pastilles des saisons : le nom de Jellyfin, sauf ce qui ne dit que la saison, comme l’iPhone (tests/fixtures/season-names.json)", () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "season-names.json")));
            foreach (var row in fixture.RootElement.GetProperty("cases").EnumerateArray())
            {
                var (what, season, name) = (row[0].GetString(), row[1].GetInt32(), row[2].GetString());
                var series = row.GetArrayLength() > 5 ? row[5].GetString() : null;
                var (french, english) = (EpisodePages.Named(season, name, french: true, series), EpisodePages.Named(season, name, french: false, series));
                Assert(french == row[3].GetString() && english == row[4].GetString(), $"{what}: « {french} », « {english} »");
            }
            foreach (var row in fixture.RootElement.GetProperty("series").EnumerateArray())
            {
                var (what, series) = (row[0].GetString(), row[1].GetString());
                var seasons = row[2].EnumerateArray().Select(x => (x[0].GetInt32(), x[1].GetString())).ToList();
                var absent = row.GetArrayLength() > 5 ? row[5].EnumerateArray().Select(x => (x[0].GetInt32(), x[1].GetString())).ToList() : [];
                foreach (var (french, column) in new[] { (true, 3), (false, 4) })
                {
                    var labels = EpisodePages.Labels(seasons.Concat(absent), series, french);
                    var got = seasons.Select(x => labels[x.Item1]).ToList();
                    var want = row[column].EnumerateArray().Select(x => x.GetString()).ToList();
                    Assert(got.SequenceEqual(want), $"{what} ({(french ? "fr" : "en")}): {string.Join(" | ", got)}");
                }
            }
            return Task.CompletedTask;
        });
        await Test("Série : une saison marquée vue d’un coup, la saison à reprendre, comme l’iPhone (tests/fixtures/seasons.json)", () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "seasons.json")));
            foreach (var row in fixture.RootElement.GetProperty("cases").EnumerateArray())
            {
                var name = row[0].GetString();
                var episodes = row[1].EnumerateArray().Select(x => new MediaItem
                {
                    Id = x[0].GetString()!, SeasonId = x[1].GetString(), ParentIndexNumber = x[2].ValueKind == JsonValueKind.Null ? null : x[2].GetInt32(), Type = "Episode",
                    UserData = new() { Played = x[3].GetBoolean() }
                }).ToList();
                foreach (var season in row[2].EnumerateArray())
                {
                    var (ids, played) = EpisodePages.SeasonMark(episodes, season[0].GetInt32());
                    Assert(ids.SequenceEqual(season[1].EnumerateArray().Select(x => x.GetString())) && played == season[2].GetBoolean(), $"{name}: season {season[0]}: {string.Join(",", ids)} {played}");
                }
                var pages = EpisodePages.From(episodes);
                foreach (var next in row[3].EnumerateArray())
                {
                    var shown = pages.First(x => x.Season == next[0].GetInt32());
                    // The ▶ is on that season's pill; the iPhone says it only when another is shown.
                    var found = EpisodePages.Holding(pages, episodes, episodes.FirstOrDefault(x => x.Id == next[1].GetString())) is { } holding && holding.Season != shown.Season ? holding : null;
                    Assert(found?.Season == (next[2].ValueKind == JsonValueKind.Null ? null : next[2].GetInt32()), $"{name}: shown {next[0]}, next {next[1]}: {found?.Label}");
                }
            }
            return Task.CompletedTask;
        });
        await Test("Série : Lecture sans « à suivre » de Jellyfin, une reprise, le premier non vu, l’épisode après celui revu en dernier, sinon S01E01 avant les épisodes spéciaux (tests/fixtures/series-start.json)", () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "series-start.json")));
            var cases = fixture.RootElement.GetProperty("cases").EnumerateArray().ToList();
            Assert(cases.Count > 5, "Cases read");
            foreach (var row in cases)
            {
                var name = row[0].GetString();
                var episodes = row[1].EnumerateArray().Select(x => new MediaItem
                {
                    Id = x[0].GetString()!, ParentIndexNumber = x[1].ValueKind == JsonValueKind.Null ? null : x[1].GetInt32(), Type = "Episode", RunTimeTicks = 100,
                    UserData = new()
                    {
                        Played = x[2].GetBoolean(), PlaybackPositionTicks = x[3].GetInt64(),
                        LastPlayedDate = x.GetArrayLength() > 4 && x[4].ValueKind == JsonValueKind.Number ? new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddMinutes(x[4].GetInt32()) : null
                    }
                }).ToList();
                string? Wanted(JsonElement value) => value.ValueKind == JsonValueKind.Null ? null : value.GetString();
                Assert(EpisodePages.Unfinished(episodes)?.Id == Wanted(row[2]), $"{name}: unfinished {EpisodePages.Unfinished(episodes)?.Id}");
                Assert(EpisodePages.Start(episodes)?.Id == Wanted(row[3]), $"{name}: start {EpisodePages.Start(episodes)?.Id}");
            }
            return Task.CompletedTask;
        });
        await Test("Série : Lecture ouvre S01E01, jamais l’OVA ou le générique sans numéro que Jellyfin met devant (tests/fixtures/series-start.json, « unnumbered »)", async () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "series-start.json")));
            var cases = fixture.RootElement.GetProperty("unnumbered").EnumerateArray().ToList();
            Assert(cases.Count > 5, "Cases read");
            foreach (var row in cases)
            {
                var name = row[0].GetString();
                var episodes = row[1].EnumerateArray().Select(x => new MediaItem
                {
                    Id = x[0].GetString()!, Type = "Episode", ParentIndexNumber = x[1].GetInt32(), IndexNumber = x[2].ValueKind == JsonValueKind.Null ? null : x[2].GetInt32(), RunTimeTicks = 100,
                    UserData = new() { Played = x[3].GetBoolean(), PlaybackPositionTicks = x[4].GetInt64() }
                }).ToList();
                var asked = new List<string>();
                using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(request =>
                {
                    asked.Add(request.RequestUri!.AbsolutePath);
                    return Task.FromResult(JsonResponse(new { Items = request.RequestUri.AbsolutePath == "/Shows/NextUp" ? episodes.Where(x => x.Id == row[2].GetString()) : episodes, TotalRecordCount = 1 }));
                }));
                var next = await client.NextEpisodeAsync("series-1") ?? EpisodePages.Start(episodes);
                Assert(next?.Id == row[3].GetString(), $"{name}: {next?.Id}");
                // The episodes asked for only when what Jellyfin says has no number.
                Assert(asked.Count == (row[2].GetString() is { } said && episodes.First(x => x.Id == said) is { IndexNumber: null, Resumable: false } ? 2 : 1), $"{name}: asked {string.Join(", ", asked)}");
            }
            Assert(new MediaItem { Type = "Episode", ParentIndexNumber = 2, IndexNumber = 4 }.EpisodeCode == "S02 E04" && new MediaItem { Type = "Episode", IndexNumber = 4 }.EpisodeCode == "S01 E04" && new MediaItem { Type = "Episode", ParentIndexNumber = 1 }.EpisodeCode == "", "No number made up for an episode without one");
            Assert(new MediaItem { Type = "Episode", Name = "OVA", ParentIndexNumber = 1 }.Subtitle == "OVA" && new MediaItem { Type = "Episode", Name = "Pilot", IndexNumber = 4 }.Subtitle == "S01 · E04  —  Pilot", "Nor in its line");
        });
        await Test("Résumé : le HTML de Jellyfin (« <br> » d’AniList) lu en texte, comme Mira web et l’iPhone (tests/fixtures/overview.json)", () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "overview.json")));
            foreach (var row in fixture.RootElement.GetProperty("cases").EnumerateArray())
            {
                var name = row[0].GetString();
                var text = row[1].GetString();
                Assert(OverviewText.Plain(text) == row[2].GetString(), $"{name}: «{OverviewText.Plain(text)}»");
                Assert(OverviewText.Plain(text, flat: true) == row[3].GetString(), $"{name} (flat): «{OverviewText.Plain(text, flat: true)}»");
            }
            Assert(OverviewText.Plain(null) == "", "null");
            return Task.CompletedTask;
        });
        await Test("Studios : liens de la fiche, recherche (« Ghibli »), « Du même studio » sans le titre ni sa saga", async () =>
        {
            var item = JsonSerializer.Deserialize<MediaItem>("""{"Id":"f1","Name":"Aube","Type":"Movie","Studios":[{"Name":"Studio Test","Id":"st1"},{"Name":"Vide","Id":"st2"}]}""", Json.Options)!;
            Assert(item.Studios.Select(x => (x.Id, x.Name)).SequenceEqual([("st1", "Studio Test"), ("st2", "Vide")]), "Studios read from the single-item answer");
            var query = new CatalogQuery(Sort: "year", StudioId: "st 1");
            Assert(query.Parameters.Contains("&studioIds=st%201") && query.CacheKey != (query with { StudioId = null }).CacheKey && !new CatalogQuery().Parameters.Contains("studioIds"), "Studio filter: " + query.Parameters);
            // Jellyfin finds nothing by the number of a studio it has no page for yet: asked by its name too, it makes it.
            var named = query with { StudioName = "Toei & Co, Arts" };
            Assert(named.Parameters.Contains("&studioIds=st%201&studios=Toei%20%26%20Co%2C%20Arts") && !query.Parameters.Contains("studios=") && named.CacheKey == query.CacheKey, "Studio asked by its name: " + named.Parameters);
            // « | » parts two names for Jellyfin, and no name at all would give the whole library.
            Assert(!(query with { StudioName = "A|B" }).Parameters.Contains("studios=") && !(query with { StudioName = " " }).Parameters.Contains("studios=") && !new CatalogQuery(StudioName: "Toei").Parameters.Contains("studios="), "A name Jellyfin cannot take is left out");
            var catalog = new Catalog { View = "search" };
            catalog.Studios = [new() { Id = "st1", Name = "Studio Test", Type = "Studio" }];
            Assert(catalog.FoundBeside("Studio") && catalog.SearchesPeople("Studio"), "A studio found by a search shows without titles.");
            catalog.View = "library"; catalog.Studio = ("st1", "Studio Test");
            Assert(!catalog.SearchesPeople("Studio") && catalog.GridTitle("") == "Studio Test", "A studio's titles: its name, no search beside.");
            Assert(catalog.Empty("", new CatalogQuery(StudioId: "st1"), demo: false).Reset, "A studio's empty list offers « Réinitialiser ».");
            catalog.Clear(); Assert(catalog.Studios.Count == 0, "Another account: no studio found.");
            var requested = new List<string>();
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(request =>
            {
                var path = request.RequestUri!.PathAndQuery;
                lock (requested) requested.Add(path);
                object[] items = path.StartsWith("/Studios") ? [new { Id = "st1", Name = "Studio Test", Type = "Studio" }]
                    : path.Contains("studioIds=st1") ? [new { Id = "f1", Name = "Aube", Type = "Movie" }, new { Id = "f2", Name = "Lueur", Type = "Movie" }, new { Id = "f3", Name = "Chapitres", Type = "Movie" }]
                    : [new { Id = "f9", Name = "Autre", Type = "Movie" }];
                return Task.FromResult(JsonResponse(new { Items = items, TotalRecordCount = items.Length }));
            }));
            Assert((await client.StudiosAsync("Ghibli & co")).Single().Name == "Studio Test" && requested[0] == "/Studios?userId=user-1&searchTerm=Ghibli%20%26%20co&limit=12&enableImages=false", "Search: " + requested[0]);
            requested.Clear();
            var found = await client.StudioTitlesAsync(item, new HashSet<string> { "f2" });
            var asked = requested.FirstOrDefault(x => x.Contains("studioIds=st1")) ?? "";
            Assert(found is { Studio.Id: "st1" } titles && titles.Items.Select(x => x.Id).SequenceEqual(["f3"]), "The first studio with other titles, without the title and its saga's");
            Assert(requested.Count == 2 && asked.Contains("sortBy=ProductionYear,SortName&sortOrder=Descending") && asked.Contains("limit=21") && asked.Contains("&studios=Studio%20Test"), "Requests: " + string.Join(" ; ", requested));
            Assert(await client.StudioTitlesAsync(item, new HashSet<string> { "f2", "f3" }) is { Studio.Id: "st2" } && await client.StudioTitlesAsync(new MediaItem { Id = "x" }, new HashSet<string>()) is null, "The next studio, or none");
            // Mira for Mac asks them beside the title's collection: asked at once, its titles left out once it is known.
            requested.Clear();
            var saga = new TaskCompletionSource<IReadOnlySet<string>>();
            var later = client.StudioTitlesAsync(item, saga.Task);
            await Task.Delay(50);
            Assert(!later.IsCompleted && requested.Count == 2, "Asked before the collection is known: " + string.Join(" ; ", requested));
            saga.SetResult(new HashSet<string> { "f2" });
            Assert(await later is { Studio.Id: "st1" } kept && kept.Items.Select(x => x.Id).SequenceEqual(["f3"]), "The collection known later is left out all the same");
        });
        await Test("Actualiser : Jellyfin analyse les dossiers, avancement suivi jusqu’à la fin, refus d’un compte non administrateur", async () =>
        {
            // The scan task as Jellyfin lists it: Idle with the end of the last scan, then Running with its progress.
            object ScanTask(string state, double? progress, string ended) => new[] { new { Key = "RefreshLibrary", State = state, CurrentProgressPercentage = progress, LastExecutionResult = new { EndTimeUtc = ended } } };
            async Task<(bool Scanned, List<double?> Seen, List<string> Calls)> Run(Queue<object> states, bool admin = true, int startLimitMs = 2000)
            {
                var seen = new List<double?>(); var calls = new List<string>(); object last = states.Peek();
                using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(request =>
                {
                    calls.Add(request.Method + " " + request.RequestUri!.PathAndQuery);
                    if (!admin) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden));
                    if (request.Method == HttpMethod.Post) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
                    if (states.Count > 0) last = states.Dequeue();
                    return Task.FromResult(JsonResponse(last));
                }));
                var scanned = await client.ScanAndWaitAsync(new SyncProgress<double?>(seen.Add), TimeSpan.FromMilliseconds(5), TimeSpan.FromMilliseconds(startLimitMs));
                return (scanned, seen, calls);
            }
            var followed = await Run(new([ScanTask("Idle", null, "2026-10-01T10:00:00Z"), ScanTask("Running", 40, "2026-10-01T10:00:00Z"), ScanTask("Running", 80, "2026-10-01T10:00:00Z"), ScanTask("Idle", null, "2026-10-02T09:00:00Z")]));
            Assert(followed.Scanned && followed.Seen.SequenceEqual([null, .4, .8]) && followed.Calls.Count(x => x == "POST /Library/Refresh") == 1, "Followed scan: " + string.Join(", ", followed.Seen) + " · " + string.Join(", ", followed.Calls));
            var quick = await Run(new([ScanTask("Idle", null, "2026-10-01T10:00:00Z"), ScanTask("Idle", null, "2026-10-02T09:00:00Z")]));
            Assert(quick.Scanned && quick.Seen.SequenceEqual([(double?)null]), "A scan over before the first look was not seen ending");
            var refused = await Run(new([ScanTask("Idle", null, "2026-10-01T10:00:00Z")]), admin: false);
            Assert(!refused.Scanned && refused.Seen.Count == 0, "A non-administrator was told the folders were scanned");
            var stuck = await Run(new([ScanTask("Idle", null, "2026-10-01T10:00:00Z")]), startLimitMs: 60);
            Assert(stuck.Scanned && stuck.Calls.Count < 200, "A scan that never starts is waited for: " + stuck.Calls.Count + " requests");
        });
        await Test("Filtres : recherche, genre, année et pagination envoyés ensemble à Jellyfin", async () =>
        {
            Uri? requestUri = null;
            using var client = new JellyfinClient(new("http://localhost/jellyfin/", "user-1", "Alice", "secret", "device"), new Handler(request =>
            { requestUri = request.RequestUri; return Task.FromResult(JsonResponse(new { Items = Array.Empty<object>(), TotalRecordCount = 0 })); }));
            await client.BrowseAsync("Series", "library-1", "été", 60, true, filters: new CatalogQuery("Action & aventure", 2024, false, "title"));
            var query = requestUri!.Query;
            Assert(query.Contains("genres=Action%20%26%20aventure"), "Genre not encoded");
            foreach (var part in new[] { "years=2024", "isPlayed=false", "sortBy=SortName", "sortOrder=Ascending", "startIndex=60", "parentId=library-1", "isFavorite=true", "includeItemTypes=Series", "RecursiveItemCount" }) Assert(query.Contains(part), "Missing query component: " + part);
            Assert(new CatalogQuery(Played: false).CacheKey != new CatalogQuery(Played: true).CacheKey, "Watched filters share a cache key");
            Assert(new CatalogQuery().Parameters.Contains("DateCreated"), "Default sort changed");
        });
        await Test("Grande bibliothèque : une actualisation garde toutes les pages chargées, même au-delà de 600 titres", async () =>
        {
            // 1 000 films; the grid has 700 of them loaded when Windows or the Mac refreshes it quietly (every 5 min, back
            // from the player or a title page): it asks for 700 and got 600, the grid shrank under the reader.
            var films = Enumerable.Range(0, 1000).Select(i => $"film-{i:0000}").ToList();
            var asked = new List<(int Start, int Limit)>();
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(request =>
            {
                var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri!.Query);
                var start = int.Parse(query["startIndex"] ?? "0", System.Globalization.CultureInfo.InvariantCulture); var limit = int.Parse(query["limit"] ?? "100000", System.Globalization.CultureInfo.InvariantCulture);
                asked.Add((start, limit));
                var total = query["isFavorite"] == "true" ? 650 : films.Count;
                return Task.FromResult(JsonResponse(new { Items = films.Take(total).Skip(start).Take(limit).Select(id => new { Id = id, Name = id, Type = "Movie" }), TotalRecordCount = total }));
            }));
            var kept = await client.BrowseAsync("Movie", limit: 700);
            Assert(kept.Items.Select(x => x.Id).SequenceEqual(films.Take(700)) && kept.TotalRecordCount == 1000, $"Kept {kept.Items.Count}");
            Assert(asked.SequenceEqual([(0, 600), (600, 100)]), "Asked: " + string.Join(" ", asked));
            asked.Clear();
            var all = await client.BrowseAsync("Movie", favorites: true, limit: 2000);
            Assert(all.Items.Count == 650 && all.Items.Select(x => x.Id).Distinct().Count() == 650 && asked.Count == 2, $"Favorites: {all.Items.Count} in {asked.Count} requests");
            // A next page, or a page of Home, is still one request of what is asked.
            asked.Clear();
            var page = await client.BrowseAsync("Movie", start: 640, limit: JellyfinClient.PageSize);
            Assert(page.Items.Count == 60 && page.Items[0].Id == "film-0640" && asked.SequenceEqual([(640, 60)]), "Next page: " + string.Join(" ", asked));
        });
        await Test("Home: the seasons of a series featured are counted without its specials", async () =>
        {
            var asked = "";
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(request =>
            {
                asked = request.RequestUri!.PathAndQuery;
                return Task.FromResult(JsonResponse(new { Items = new object[] { new { Id = "s0", Name = "Specials", Type = "Season", IndexNumber = 0 }, new { Id = "s1", Name = "Season 1", Type = "Season", IndexNumber = 1 }, new { Id = "s2", Name = "Season Unknown", Type = "Season" } } }));
            }));
            Assert(await client.SeasonCountAsync("show 1") == 1, "The specials, and the files at the root, taken for seasons");
            Assert(asked.StartsWith("/Shows/show%201/Seasons?userId=user-1&isMissing=false", StringComparison.Ordinal), asked);
        });
        await Test("Accueil et « Titres à corriger » : chaque film, même sur un serveur qui les regroupe en collections", async () =>
        {
            // Jellyfin 12.1 with « Group movies into collections » on lists a collection in place of its films, under its
            // own date added: the newest film, added to an old collection, was never among Home's latest titles nor checked
            // by « Titres à corriger ». Only collapseBoxSetItems=false lists every film; Films and Séries follow the server.
            var films = Enumerable.Range(0, 1000).Select(i => new { Id = $"film-{i:0000}", Name = $"Film {i}", Type = "Movie" }).ToList();
            var grouped = new[] { new { Id = "saga", Name = "Saga", Type = "BoxSet" } }.Concat(films.Skip(1)).ToList();
            var asked = new List<string>();
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(request =>
            {
                var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri!.Query); asked.Add(request.RequestUri.Query);
                var start = int.Parse(query["startIndex"] ?? "0", System.Globalization.CultureInfo.InvariantCulture); var limit = int.Parse(query["limit"] ?? "100000", System.Globalization.CultureInfo.InvariantCulture);
                var listed = query["collapseBoxSetItems"] == "false" ? films : grouped;
                return Task.FromResult(JsonResponse(new { Items = listed.Skip(start).Take(limit), TotalRecordCount = listed.Count }));
            }));
            var home = await client.BrowseAsync(everyTitle: true);
            Assert(home.Items[0].Id == "film-0000" && home.Items.All(x => x.Type == "Movie"), "Home's latest: " + string.Join(", ", home.Items.Take(3).Select(x => x.Id)));
            var library = await client.BrowseAsync("Movie");
            Assert(library.Items[0].Type == "BoxSet", "Films no longer follows the server's grouping");
            var check = await client.TitlesToCheckAsync();
            Assert(check.Count == 1000 && check.Any(x => x.Id == "film-0000"), $"Titles to check: {check.Count}");
            // Every page of Home's grid, past the first 600 too.
            asked.Clear();
            var long_ = await client.BrowseAsync(limit: 700, everyTitle: true);
            Assert(long_.Items.Count == 700 && asked.Count == 2 && asked.All(x => x.Contains("collapseBoxSetItems=false")), "Pages: " + string.Join(" ", asked));
        });
        await Test("Séries : épisodes à voir sur l’affiche d’une série commencée, rien avant ni une fois toute vue", () =>
        {
            MediaItem Item(string json) => JsonSerializer.Deserialize<MediaItem>(json, Json.Options)!;
            var started = Item("""{"Id":"s1","Type":"Series","UserData":{"PlayedPercentage":33.3,"UnplayedItemCount":2,"Played":false}}""");
            Assert(started.EpisodesToWatch == 2 && started.EpisodesToWatchBadge == "2" && started.EpisodesToWatchText == "2 épisodes à voir", "Episodes left: " + started.EpisodesToWatchText);
            var one = Item("""{"Id":"s2","Type":"Series","UserData":{"PlayedPercentage":95,"UnplayedItemCount":1}}""");
            var long_ = Item("""{"Id":"s3","Type":"Series","UserData":{"PlayedPercentage":1,"UnplayedItemCount":1040}}""");
            Assert(one.EpisodesToWatchText == "1 épisode à voir" && long_.EpisodesToWatchBadge == "99+", "Singular or long series: " + one.EpisodesToWatchText + " " + long_.EpisodesToWatchBadge);
            var unseen = Item("""{"Id":"s4","Type":"Series","UserData":{"PlayedPercentage":0,"UnplayedItemCount":12}}""");
            var older = Item("""{"Id":"s5","Type":"Series","UserData":{"UnplayedItemCount":12}}""");
            var done = Item("""{"Id":"s6","Type":"Series","UserData":{"PlayedPercentage":100,"UnplayedItemCount":0,"Played":true}}""");
            var film = Item("""{"Id":"m1","Type":"Movie","UserData":{"PlayedPercentage":40,"UnplayedItemCount":1}}""");
            Assert(new[] { unseen, older, done, film }.All(x => x.EpisodesToWatch is null && x.EpisodesToWatchBadge is null), "A badge on a series never started, one fully watched, or a film");
            return Task.CompletedTask;
        });
        await Test("Fiche : distribution, réalisation, titres similaires et tri par dernière lecture", async () =>
        {
            var film = JsonSerializer.Deserialize<MediaItem>("""
                {"Id":"f","Name":"Film","People":[{"Name":"Ana","Role":"Mia","Type":"Actor"},{"Name":"Ben","Type":"Director"},{"Name":" ana ","Type":"Actor"},
                {"Name":"Chloé","Type":"Writer"},{"Name":"Dan","Type":"actor"},{"Name":"","Type":"Actor"}]}
                """, Json.Options)!;
            Assert(film.Cast.SequenceEqual(["Ana", "Dan"]) && film.Directors.SequenceEqual(["Ben"]), $"Credits: {string.Join(", ", film.Cast)} / {string.Join(", ", film.Directors)}");
            // Pages cached before people were read still load.
            Assert(JsonSerializer.Deserialize<ItemsResult>("""{"Items":[{"Id":"old","Name":"Ancien"}]}""", Json.Options)!.Items[0].Cast.Length == 0, "Old cached page");
            Assert(new CatalogQuery(Sort: "played").Parameters.Contains("sortBy=DatePlayed,SortName&sortOrder=Descending"), "Last played sort");
            Uri? asked = null;
            using var client = new JellyfinClient(new("http://localhost/jellyfin/", "user-1", "Alice", "secret", "device"), new Handler(request =>
            { asked = request.RequestUri; return Task.FromResult(JsonResponse(new { Items = new[] { new { Id = "g", Name = "Autre" } }, TotalRecordCount = 1 })); }));
            var similar = await client.SimilarAsync("film 1");
            Assert(similar.Items.Single().Id == "g" && asked!.AbsolutePath == "/jellyfin/Items/film%201/Similar" && asked.Query.Contains("userId=user-1") && asked.Query.Contains("limit=12"), "Similar request: " + asked);
        });
        await Test("Facettes : genres récursifs et années de toute la bibliothèque", async () =>
        {
            var paths = new List<string>();
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(request =>
            {
                paths.Add(request.RequestUri!.PathAndQuery);
                return Task.FromResult(request.RequestUri.AbsolutePath.EndsWith("Filters2")
                    ? JsonResponse(new { Genres = new[] { new { Name = "Animation", Id = "genre-1" } } })
                    : JsonResponse(new { Items = new[] { new { Name = "2004" }, new { Name = "2026" }, new { Name = "inconnue" } } }));
            }));
            var facets = await client.FiltersAsync();
            Assert(facets.Genres.SequenceEqual(new[] { "Animation" }), "Genre names were lost");
            Assert(facets.Years.SequenceEqual(new[] { 2004, 2026 }), "Years were not parsed correctly");
            Assert(paths.Count == 2 && paths.All(x => x.Contains("recursive=true") && x.Contains("userId=user-1")), "Facets are not recursive and user scoped");
        });
        await Test("Cache de bibliothèque illisible : mis de côté et recréé, le compte s’ouvre", () =>
        {
            var folder = Path.Combine(testRoot, "damaged-store");
            var first = new LibraryStore(folder, "abîmé"); first.Save("home", new ItemsResult { TotalRecordCount = 1 });
            Assert(first.DamagedCopy is null, "An intact database was set aside");
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            var database = Directory.GetFiles(folder, "library-*.db").Single();
            foreach (var journal in new[] { database + "-wal", database + "-shm" }) if (File.Exists(journal)) File.Delete(journal);
            File.WriteAllText(database, "Pas une base SQLite : un fichier coupé par une panne de courant, qui ne commence pas par l’en-tête attendu.");
            var store = new LibraryStore(folder, "abîmé");
            store.Save("home", new ItemsResult { TotalRecordCount = 2 }); store.Enqueue("start", Report());
            Assert(store.Load<ItemsResult>("home") is { TotalRecordCount: 2 } && store.PendingCount == 1, "The recreated database does not work");
            Assert(store.DamagedCopy is { } copy && File.Exists(copy) && File.ReadAllText(copy).StartsWith("Pas une base"), "The damaged file was not kept aside");
            return Task.CompletedTask;
        });
        await Test("Cache de bibliothèque aux pages abîmées, en-tête intact : mis de côté et recréé, le compte s’ouvre", () =>
        {
            var folder = Path.Combine(testRoot, "damaged-pages");
            var first = new LibraryStore(folder, "pages"); first.Enqueue("start", Report());
            first.Save("home", new ItemsResult { Items = Enumerable.Range(0, 200).Select(i => new MediaItem { Id = $"film-{i}", Name = $"Film {i}", Overview = new string('x', 200) }).ToList(), TotalRecordCount = 200 });
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            var database = Directory.GetFiles(folder, "library-*.db").Single();
            foreach (var journal in new[] { database + "-wal", database + "-shm" }) if (File.Exists(journal)) File.Delete(journal);
            // Page 1 (the 100-byte header and the list of tables) intact: SQLite opens the file, and the damage only shows in
            // a query that reads another page, as Prune did at every opening.
            var bytes = File.ReadAllBytes(database); var page = bytes[16] << 8 | bytes[17]; if (page == 1) page = 65536;
            Assert(bytes.Length >= 4 * page, $"Unexpected database: {bytes.Length} bytes, pages of {page}");
            Array.Fill(bytes, (byte)0x5A, page, bytes.Length - page); File.WriteAllBytes(database, bytes);
            var store = new LibraryStore(folder, "pages");
            Assert(store.DamagedCopy is { } copy && File.Exists(copy) && File.ReadAllBytes(copy).AsSpan(page).IndexOfAnyExcept((byte)0x5A) < 0, "The damaged file was not kept aside");
            Assert(store.Load<ItemsResult>("home") is null && store.PendingCount == 0, "The recreated database is not empty");
            store.Save("home", new ItemsResult { TotalRecordCount = 3 }); store.Enqueue("start", Report());
            Assert(store.Load<ItemsResult>("home") is { TotalRecordCount: 3 } && store.PendingCount == 1, "The recreated database does not work");
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Assert(new LibraryStore(folder, "pages").DamagedCopy is null, "The recreated database was set aside again");
            return Task.CompletedTask;
        });
        await Test("Préchargement : une seule requête partagée, données invalidées à l’actualisation", async () =>
        {
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); var count = 0;
            using var client = new JellyfinClient(new("http://localhost/", "u", "Alice", "token", "device"), new Handler(async _ =>
            { Interlocked.Increment(ref count); await gate.Task; return JsonResponse(new MediaItem { Id = "series-1", Name = "Une série" }); }));
            var cache = new MetadataCache(client); var hover = cache.ItemAsync("series-1"); var detail = cache.ItemAsync("series-1");
            Assert(ReferenceEquals(hover, detail) && count == 1, "Hover and detail issue duplicate requests");
            gate.SetResult(); await Task.WhenAll(hover, detail); await cache.ItemAsync("series-1"); Assert(count == 1, "Warm detail refetches metadata");
            cache.Clear(); await cache.ItemAsync("series-1"); Assert(count == 2, "Invalidation retained stale metadata");
        });
        await Test("Préchargement : une erreur temporaire ne bloque pas la prochaine ouverture", async () =>
        {
            var count = 0;
            using var client = new JellyfinClient(new("http://localhost/", "u", "Alice", "token", "device"), new Handler(_ =>
            { count++; return Task.FromResult(count == 1 ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : JsonResponse(new MediaItem { Id = "x", Name = "Rétabli" })); }));
            var cache = new MetadataCache(client);
            try { await cache.ItemAsync("x"); throw new Exception("Expected temporary HTTP failure"); } catch (HttpRequestException) { }
            Assert((await cache.ItemAsync("x")).Name == "Rétabli" && count == 2, "Faulted prefetch remains cached");
        });
        await Test("Place prise : chaque version et chaque partie d’un film, une série par ses épisodes, comme l’iPhone (tests/fixtures/storage.json)", () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "storage.json")));
            static long? Number(JsonElement x) => x.ValueKind == JsonValueKind.Null ? null : x.GetInt64();
            var was = Lang.Code;
            foreach (var row in fixture.RootElement.GetProperty("text").EnumerateArray())
            {
                string? said, english;
                try { Lang.Use(Lang.French); said = TitleStorage.Text(row[0].GetInt64()); Lang.Use(Lang.English); english = TitleStorage.Text(row[0].GetInt64()); }
                finally { Lang.Use(was); }
                Assert(said == row[1].GetString() && english == row[2].GetString(), $"{row}: {said} | {english}");
            }
            foreach (var row in fixture.RootElement.GetProperty("files").EnumerateArray())
            {
                var sources = row[0].EnumerateArray().Select(x => new MediaSource { Size = Number(x[0]), Path = x[1].GetString(), Id = x[2].GetString()! }).ToList();
                Assert(TitleStorage.Of(sources) == Number(row[1]), $"{row}: {TitleStorage.Of(sources)}");
            }
            foreach (var row in fixture.RootElement.GetProperty("series").EnumerateArray())
            {
                var episodes = row[0].EnumerateArray().Select(x => new MediaItem { Id = x[0].GetString()!, Type = "Episode", ParentIndexNumber = x[1].GetInt32(), MediaSources = Number(x[2]) is { } size ? [new MediaSource { Id = x[0].GetString()!, Size = size }] : [] }).ToList();
                var sizes = TitleStorage.Sizes(episodes); var season = row[1].GetInt32();
                Assert(TitleStorage.Sum(episodes, sizes) == Number(row[2]) && TitleStorage.Sum(episodes.Where(x => x.ParentIndexNumber == season), sizes) == Number(row[3]), $"{row}");
            }
            // A film in two parts: the second's files counted too.
            var film = new MediaItem { Id = "f", Type = "Movie", PartCount = 2, MediaSources = [new MediaSource { Id = "f", Path = "/m/F - cd1.mkv", Size = 1000 }] };
            Assert(TitleStorage.Of(film, [new MediaItem { Id = "p", MediaSources = [new MediaSource { Id = "p", Path = "/m/F - cd2.mkv", Size = 500 }] }]) == 1500 && TitleStorage.Of(film) == 1000, "Parts");
            // Under a tile and over the grid: its size last, said only once known.
            var episode = new MediaItem { Id = "e", Type = "Episode", RunTimeTicks = TimeSpan.FromMinutes(24).Ticks, ParentIndexNumber = 1 };
            Assert(EpisodeTiles.Meta(episode, new DateOnly(2026, 11, 14)) == "24 min" && EpisodeTiles.Meta(episode, new DateOnly(2026, 11, 14), 1288490189) == "24 min · 1,2 Go", EpisodeTiles.Meta(episode, new DateOnly(2026, 11, 14), 1288490189));
            var page = new EpisodePage(1, 0, 1, "Saison 1");
            var known = new Dictionary<string, long> { ["e"] = 1288490189 };
            Assert(EpisodeTiles.SeasonFacts([episode], page, null) == "Saison 1 · 1 épisode" && EpisodeTiles.SeasonFacts([episode], page, known) == "Saison 1 · 1 épisode · 1,2 Go"
                && EpisodeTiles.SeasonFacts([episode], page, new Dictionary<string, long>()) == "Saison 1 · 1 épisode", EpisodeTiles.SeasonFacts([episode], page, known));
            Assert(EpisodeTiles.SeasonSize([episode], page, known) == "1,2 Go" && EpisodeTiles.SeasonSize([episode], page, null) is null, "The season's files, once known");
            return Task.CompletedTask;
        });
        await Test("Place prise : demandée une fois à Jellyfin, gardée, redemandée quand un épisode arrive ; les parties d’un film demandées", async () =>
        {
            var asked = new List<string>();
            using var client = new JellyfinClient(new("http://localhost/", "u", "Alice", "token", "device"), new Handler(request =>
            {
                var path = request.RequestUri!.PathAndQuery; lock (asked) asked.Add(path);
                if (path.StartsWith("/Shows/s/Episodes", StringComparison.Ordinal))
                    return Task.FromResult(JsonResponse(new ItemsResult { Items = [new MediaItem { Id = "e1", MediaSources = [new MediaSource { Id = "e1", Size = 100 }] }, new MediaItem { Id = "e2", MediaSources = [new MediaSource { Id = "e2", Size = 200 }] }] }));
                if (path.StartsWith("/Videos/f/AdditionalParts", StringComparison.Ordinal))
                    return Task.FromResult(JsonResponse(new ItemsResult { Items = [new MediaItem { Id = "p", MediaSources = [new MediaSource { Id = "p", Size = 50 }] }] }));
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }));
            var sizes = new TitleSizes(client);
            Assert(sizes.KnownEpisodes("s", 2) is null, "Known before asked");
            var first = await sizes.EpisodesAsync("s", 2); var again = await sizes.EpisodesAsync("s", 2);
            Assert(first.Count == 2 && first["e2"] == 200 && ReferenceEquals(first, again) && asked.Count == 1 && sizes.KnownEpisodes("s", 2) is not null, "Asked once: " + string.Join(" ", asked));
            Assert(asked[0].Contains("fields=MediaSources", StringComparison.Ordinal) && asked[0].Contains("isMissing=false", StringComparison.Ordinal) && asked[0].Contains("enableImages=false", StringComparison.Ordinal), asked[0]);
            await sizes.EpisodesAsync("s", 3); Assert(asked.Count == 2, "An episode more: asked again");
            var film = new MediaItem { Id = "f", Type = "Movie", PartCount = 2, MediaSources = [new MediaSource { Id = "f", Size = 1000 }] };
            Assert(await sizes.FilmAsync(film) == 1050 && asked.Count == 3 && sizes.KnownFilm("f") == 1050, "Parts asked");
            Assert(await sizes.FilmAsync(new MediaItem { Id = "g", Type = "Movie", MediaSources = [new MediaSource { Id = "g", Size = 7 }] }) == 7 && asked.Count == 3, "A film in one file: nothing asked");
        });
        await Test("Cache disque : au-delà du budget, les images les moins récemment vues partent", () =>
        {
            var folder = Path.Combine(testRoot, "disk-cache"); Directory.CreateDirectory(Path.Combine(folder, "compte-2"));
            string Make(string name, int size, double daysAgo)
            { var path = Path.Combine(folder, name); File.WriteAllBytes(path, new byte[size]); File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-daysAgo)); return path; }
            var oldest = Make("a.img", 400, 30); var old = Make(Path.Combine("compte-2", "b.img"), 400, 20); var recent = Make("c.img", 400, 2); var fresh = Make("d.img", 400, 0);
            var interrupted = Make("e.img.tmp", 100, 1); var writing = Make("f.img.tmp", 100, 0); var other = Make("notes.txt", 5000, 40);
            Assert(DiskCache.Trim(folder, 2000, 1000) == (1, 100) && !File.Exists(interrupted) && File.Exists(writing), "Trimmed under budget, or temporary files mishandled");
            var touched = File.GetLastWriteTimeUtc(fresh); DiskCache.Touch(fresh);
            Assert(File.GetLastWriteTimeUtc(fresh) == touched, "A file used today was written again");
            DiskCache.Touch(oldest);
            Assert(DiskCache.Trim(folder, 1500, 800) == (2, 800), "Wrong amount trimmed");
            Assert(File.Exists(oldest) && File.Exists(fresh) && !File.Exists(old) && !File.Exists(recent) && File.Exists(other), "Least recently used files not chosen, or another file touched");
            Assert(DiskCache.Trim(Path.Combine(testRoot, "absent"), 1, 0) == (0, 0), "Missing folder");
            return Task.CompletedTask;
        });
        await Test("Cache de bibliothèque : pages anciennes oubliées ; accueil, reprise, historique et envois en attente gardés", () =>
        {
            var store = Store("prune");
            store.Save("home", new ItemsResult()); store.Save("Movie::|2024||recent", new ItemsResult { TotalRecordCount = 3 });
            store.RememberPlayback(new MediaItem { Id = "vu", RunTimeTicks = 1000, UserData = new() { LastPlayedDate = DateTimeOffset.UtcNow, PlaybackPositionTicks = 500 } });
            store.Enqueue("stop", Report(400) with { ItemId = "livré" }); store.Acknowledge(store.Peek()!.Id);
            store.Enqueue("progress", Report(300));
            Assert(Store("prune").Load<ItemsResult>("Movie::|2024||recent") is { TotalRecordCount: 3 }, "A recent page expired on opening");
            store.Prune(DateTimeOffset.UtcNow.AddMinutes(1));
            Assert(store.Load<ItemsResult>("Movie::|2024||recent") is null, "Old filtered page kept");
            Assert(store.Load<ItemsResult>("home") is not null && store.Load<List<MediaItem>>("resume") is { Count: 1 } && store.RecentPlayback().Count == 1, "Home, resume row or history pruned");
            var items = new[] { new MediaItem { Id = "item-1" }, new MediaItem { Id = "livré" } }; store.ApplyLocalProgress(items);
            Assert(items[0].UserData.PlaybackPositionTicks == 300 && items[1].UserData.PlaybackPositionTicks == 0 && store.PendingCount == 1, "Pending position lost, or delivered one kept");
            return Task.CompletedTask;
        });
        await Test("Aperçu flou : BlurHash de Jellyfin décodé comme Mira web, affiche de la série pour un épisode, texte illisible refusé", () =>
        {
            static string Rgb(byte[]? bgra) => bgra is null ? "null" : string.Join(",", Enumerable.Range(0, bgra.Length / 4).SelectMany(i => new[] { bgra[i * 4 + 2], bgra[i * 4 + 1], bgra[i * 4] }));
            // Pixels given by blurhash.js of Mira web for the same hashes and sizes (±1 for rounding).
            (string Hash, int W, int H, int[] Rgb)[] cases =
            [
                ("LEHV6nWB2yk8pyo0adR*.7kCMdnj", 4, 3, [135, 164, 177, 161, 173, 177, 181, 180, 171, 160, 172, 174, 124, 154, 169, 148, 148, 154, 164, 145, 134, 146, 152, 155, 124, 144, 154, 144, 134, 132, 163, 130, 104, 148, 140, 134]),
                ("L6PZfSi_.AyE_3t7t7R**0o#DgR4", 3, 4, [229, 228, 226, 227, 226, 223, 226, 226, 223, 228, 226, 226, 222, 216, 210, 223, 221, 217, 226, 222, 223, 215, 203, 193, 219, 214, 208, 221, 218, 218, 215, 209, 202, 219, 216, 211]),
                ("00Kb0K", 2, 2, [178, 98, 157, 178, 98, 157, 178, 98, 157, 178, 98, 157]),
            ];
            foreach (var (hash, w, h, expected) in cases)
            {
                var got = BlurHash.Decode(hash, w, h);
                Assert(got is not null && got.Length == w * h * 4 && Enumerable.Range(0, w * h).All(i => got[i * 4 + 3] == 255), hash + " : taille ou alpha.");
                var rgb = Rgb(got).Split(',').Select(int.Parse).ToArray();
                Assert(rgb.Zip(expected).All(x => Math.Abs(x.First - x.Second) <= 1), hash + " : " + Rgb(got));
            }
            Assert(BlurHash.Decode("", 4, 3) is null && BlurHash.Decode("LEHV6nWB2yk8pyo0adR*.7kCMdn", 4, 3) is null && BlurHash.Decode("LEHV6nWB2yk8pyo0adR*.7kCMdn\"", 4, 3) is null && BlurHash.Decode("00Kb0K", 0, 3) is null, "Texte illisible ou taille nulle.");
            Assert(BlurHash.Size(1 / 1.48) == (22, 32) && BlurHash.Size(16 / 9d) == (32, 18) && BlurHash.Size(double.NaN) == (32, 32), "Tailles décodées.");
            var episode = JsonSerializer.Deserialize<MediaItem>("""{"Id":"e","Type":"Episode","SeriesId":"s","SeriesPrimaryImageTag":"sp","ImageTags":{"Primary":"own"},"ImageBlurHashes":{"Primary":{"own":"00Kb0K","sp":"LEHV6nWB2yk8pyo0adR*.7kCMdnj"}}}""", Json.Options)!;
            Assert(Artwork.Poster(episode) == new ImageRef("s", "Primary", "sp") && BlurHash.Of(episode, Artwork.Poster(episode)) == "LEHV6nWB2yk8pyo0adR*.7kCMdnj", "Épisode : affiche et aperçu de sa série.");
            var film = new MediaItem { Id = "f", ImageTags = new() { ["Primary"] = "p" } };
            Assert(Artwork.Poster(film) == new ImageRef("f", "Primary", "p") && BlurHash.Of(film, Artwork.Poster(film)) is null && BlurHash.Of(episode, new ImageRef("e", "Backdrop", "x")) is null, "Sans aperçu : rien.");
            return Task.CompletedTask;
        });
        await Test("Continuer à regarder : un épisode montre sa saison ou lui-même, pas l’image d’une autre saison", async () =>
        {
            // A series whose seasons look nothing alike: its backdrop shows one season, the episode belongs to another.
            MediaItem Episode(string? seasonThumb = null, string? backdropParent = "series", Dictionary<string, string>? own = null) => new()
            {
                Id = "episode", Type = "Episode", SeriesId = "series", SeasonId = "season-7", ImageTags = own ?? [],
                ParentBackdropItemId = backdropParent, ParentBackdropImageTags = backdropParent is null ? [] : ["backdrop-tag"], SeasonThumbImageTag = seasonThumb,
            };
            var choices = new[]
            {
                Artwork.Landscape(Episode(own: new() { ["Thumb"] = "own-thumb", ["Primary"] = "still" })),
                Artwork.Landscape(Episode(seasonThumb: "season-thumb", own: new() { ["Primary"] = "still" })),
                Artwork.Landscape(Episode(backdropParent: "season-7", own: new() { ["Primary"] = "still" })),
                Artwork.Landscape(Episode(own: new() { ["Primary"] = "still" })),
                Artwork.Landscape(Episode()),
                Artwork.Landscape(new MediaItem { Id = "movie", Type = "Movie", BackdropImageTags = ["movie-backdrop"], ImageTags = new() { ["Primary"] = "poster" } }),
            };
            Assert(choices.SequenceEqual([
                new ImageRef("episode", "Thumb", "own-thumb"), new ImageRef("season-7", "Thumb", "season-thumb"), new ImageRef("season-7", "Backdrop", "backdrop-tag"),
                new ImageRef("episode", "Primary", "still"), new ImageRef("series", "Backdrop", "backdrop-tag"), new ImageRef("movie", "Backdrop", "movie-backdrop")]),
                "Choices: " + string.Join(" | ", choices.Select(x => $"{x.ItemId}/{x.Type}/{x.Tag}")));
            // The home banner keeps the series' backdrop: it presents the series, with its logo.
            Assert(Artwork.Backdrop(Episode(own: new() { ["Primary"] = "still" })) == new ImageRef("series", "Backdrop", "backdrop-tag"), "Banner of an episode");
            Assert(Artwork.Seasons([Episode(), Episode(), new MediaItem { Type = "Movie", SeasonId = "x" }, new MediaItem { Type = "Episode" }]).SequenceEqual(["season-7"]), "Seasons asked for");
            // One request for every season; a season without a thumbnail answers null.
            string? url = null;
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "token", "device"), new Handler(request =>
            {
                url = request.RequestUri!.PathAndQuery;
                return Task.FromResult(JsonResponse(new { Items = new object[] { new { Id = "season-7", ImageTags = new { Thumb = "t7" } }, new { Id = "season-2", ImageTags = new { } } }, TotalRecordCount = 2 }));
            }));
            var thumbs = await client.SeasonThumbsAsync(["season-7", "season-2", "season-9"]);
            Assert(url is not null && url.StartsWith("/Items?userId=user-1&ids=season-7,season-2,season-9&") && url.Contains("enableImageTypes=Thumb"), "Request: " + url);
            Assert(thumbs.Count == 3 && thumbs["season-7"] == "t7" && thumbs["season-2"] is null && thumbs["season-9"] is null, "Thumbnails by season");
            url = null; Assert((await client.SeasonThumbsAsync([])).Count == 0 && url is null, "A request without any season");
        });
        await Test("Continuer à regarder : la vignette d’une saison demandée une fois, une panne n’empêche rien, seule l’annulation de Mira remonte", async () =>
        {
            MediaItem Episode(string season) => new() { Id = "e-" + season, Type = "Episode", SeriesId = "series", SeasonId = season };
            var asked = new List<string>(); var failing = false;
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "token", "device"), new Handler(request =>
            {
                asked.Add(System.Web.HttpUtility.ParseQueryString(request.RequestUri!.Query)["ids"] ?? "");
                if (failing) throw new HttpRequestException("coupure");
                return Task.FromResult(JsonResponse(new { Items = new object[] { new { Id = "s1", ImageTags = new { Thumb = "t1" } } }, TotalRecordCount = 1 }));
            }));
            var thumbs = new SeasonThumbs();
            var first = new[] { Episode("s1"), Episode("s2") };
            await thumbs.LoadAsync(client, first, CancellationToken.None);
            Assert(asked.SequenceEqual(["s1,s2"]) && first[0].SeasonThumbImageTag == "t1" && first[1].SeasonThumbImageTag is null, "First load: " + string.Join(" | ", asked));
            // Known seasons are not asked again; a new one is, alone. Jellyfin out of reach: the cards stay as they were.
            failing = true; var later = new[] { Episode("s1"), Episode("s3") };
            await thumbs.LoadAsync(client, later, CancellationToken.None);
            Assert(asked.SequenceEqual(["s1,s2", "s3"]) && later[0].SeasonThumbImageTag == "t1", "Second load: " + string.Join(" | ", asked));
            // A copy for a worker thread, applied there.
            var copy = new[] { Episode("s1") }; thumbs.Apply(copy, thumbs.Snapshot());
            Assert(copy[0].SeasonThumbImageTag == "t1" && thumbs.Snapshot().Count == 2, "Snapshot");
            // Mira's own cancellation (another account, a newer refresh) goes on up.
            using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
            try { await thumbs.LoadAsync(client, [Episode("s4")], cancelled.Token); throw new Exception("Cancellation swallowed"); }
            catch (OperationCanceledException) { }
            thumbs.Clear(); Assert(thumbs.Snapshot().Count == 0, "Not cleared");
        });
        await Test("Images : largeur décodée = taille affichée × échelle de l’écran, au palier supérieur", () =>
        {
            Assert(Artwork.Pixels(185, 1, 1280) == 200 && Artwork.Pixels(230, 1, 1280) == 240, "Posters at 100 %");
            Assert(Artwork.Pixels(185, 1.5, 1280) == 280 && Artwork.Pixels(230, 1.5, 1280) == 360, "Posters at 150 %");
            Assert(Artwork.Pixels(290, 2, 1280) == 640 && Artwork.Pixels(160, 1.25, 1280) == 200, "Wide cards and episodes");
            Assert(Artwork.Pixels(1920, 1, 2560) == 1920 && Artwork.Pixels(1366, 1, 2560) == 1600 && Artwork.Pixels(3840, 1, 2560) == 2560, "Backdrops by screen width, 2560 at most");
            Assert(Artwork.Pixels(double.NaN, 1, 900) == 900 && Artwork.Pixels(0, 1, 900) == 900 && Artwork.Pixels(200, double.NaN, 1280) == 200 && Artwork.Pixels(200, 0, 1280) == 200, "Unknown size or scale");
            // Cards a few units apart share one file on disk and one request to Jellyfin.
            Assert(Artwork.Pixels(181, 1, 1280) == Artwork.Pixels(199, 1, 1280), "Steps");
            return Task.CompletedTask;
        });
        await Test("Images en mémoire : une requête par image, les moins récentes libérées au-delà du budget, tout libéré à la réduction", async () =>
        {
            var memory = new ImageMemory<byte[]>(300, 200, x => x.Length);
            var fetches = 0;
            Task<byte[]?> Fetch(int size) { Interlocked.Increment(ref fetches); return Task.FromResult<byte[]?>(new byte[size]); }
            var first = memory.Get("a", () => Fetch(100));
            Assert(ReferenceEquals(memory.Get("a", () => Fetch(100)), first) && fetches == 1, "Two requests for one image");
            await memory.Get("b", () => Fetch(100)); await memory.Get("c", () => Fetch(100));
            await WaitUntil(() => memory.Settled == 3);
            Assert(memory.Bytes == 300 && memory.Count == 3, "Within the budget: " + memory.Bytes);
            // « a » used again: « b » then « c » are the oldest, and leave down to the target.
            _ = memory.Get("a", () => Fetch(100)); await memory.Get("d", () => Fetch(100));
            await WaitUntil(() => memory.Settled == 4);
            Assert(memory.Bytes == 200 && memory.Count == 2 && ReferenceEquals(memory.Get("a", () => Fetch(100)), first), "Least recently used not let go first: " + memory.Bytes);
            // A failed image is asked again next time.
            Assert(await memory.Get("e", () => Task.FromResult<byte[]?>(null)) is null && await memory.Get("f", () => Task.FromException<byte[]?>(new IOException())).ContinueWith(x => x.IsFaulted), "Failures");
            await WaitUntil(() => memory.Settled == 6);
            Assert(memory.Count == 2, "A failed image stayed: " + memory.Count);
            // Minimized: everything goes; a request on its way still answers, without being counted.
            var gate = new TaskCompletionSource<byte[]?>(); var pending = memory.Get("g", () => gate.Task);
            memory.Clear(); Assert(memory.Bytes == 0 && memory.Count == 0, "Not emptied");
            gate.SetResult(new byte[50]); Assert(await pending is { Length: 50 }, "The request on its way was lost");
            await WaitUntil(() => memory.Settled == 7);
            Assert(memory.Bytes == 0, "A request made before emptying was counted: " + memory.Bytes);
            var again = memory.Get("a", () => Fetch(100)); Assert(!ReferenceEquals(again, first) && fetches == 5, "An image let go was not asked again");
            // A smaller budget lets go of what is past it at once, the oldest first; a larger one keeps everything.
            await memory.Get("b", () => Fetch(100)); await WaitUntil(() => memory.Settled == 9);
            memory.Resize(1000, 800); Assert(memory.Bytes == 200, "A larger budget let something go: " + memory.Bytes);
            memory.Resize(150, 100); Assert(memory.Bytes == 100 && memory.Count == 1 && memory.Get("b", () => Fetch(100)).IsCompletedSuccessfully && fetches == 6, "A smaller budget: " + memory.Bytes);
            // In proportion of the screen: 1080p's for a smaller one, three times it at most.
            (long, long) For(double pixels) { memory.FitScreen(pixels); return (memory.Limit >> 20, memory.Target >> 20); }
            Assert(For(1920 * 1080) == (128, 96) && For(1366 * 768) == (128, 96) && For(0) == (128, 96) && For(double.NaN) == (128, 96), "1080p and smaller: " + For(1366 * 768));
            Assert(For(2560 * 1440) == (227, 170) && For(3840 * 2160) == (384, 288) && For(7680 * 4320) == (384, 288), "1440p and 4K: " + For(2560 * 1440) + ", " + For(3840 * 2160));
        });
        await Test("Affiches de la grille : image lâchée à deux fenêtres de l’écran, demandée de nouveau à un écran de la liste, jamais lâchée sitôt demandée (CardReach)", () =>
        {
            // A 4K window at 175 %.
            const double W = 2194, H = 1170;
            CardReach.Box At(double top, double left = 110) => new(left, top, 192, 380);
            // Its picture: made near the window, let go far from it, left as it is between the two.
            Assert(CardReach.Pictured(At(0), W, H) == true && CardReach.Pictured(At(-H - 379), W, H) == true && CardReach.Pictured(At(2 * H), W, H) == true, "Near");
            Assert(CardReach.Pictured(At(2.5 * H), W, H) is null && CardReach.Pictured(At(-1.5 * H - 380), W, H) is null, "Between the two edges");
            Assert(CardReach.Pictured(At(3 * H + 1), W, H) == false && CardReach.Pictured(At(-2 * H - 381), W, H) == false, "Far");
            // Its decoded image: let go two windows away, not before, above, below and across.
            Assert(!CardReach.Releases(At(3 * H), W, H) && CardReach.Releases(At(3 * H + .5), W, H), "Below");
            Assert(!CardReach.Releases(At(-2 * H - 380), W, H) && CardReach.Releases(At(-2 * H - 380.5), W, H), "Above");
            Assert(!CardReach.Releases(At(0, 3 * W), W, H) && CardReach.Releases(At(0, 3 * W + 1), W, H), "Across");
            Assert(!new CardReach.Box(0, 0, -1, 10).Meets(CardReach.Far(W, H)), "A box of no size");
            // Asked for on screen and within a screen of the list; past the margin below, every next card too.
            Assert(CardReach.Wanted(0, 380, 1100, 1100) && CardReach.Wanted(2200, 380, 1100, 1100) && !CardReach.Wanted(2200.5, 380, 1100, 1100) && CardReach.Beyond(2200.5, 1100, 1100), "Below the list");
            Assert(CardReach.Wanted(-1480, 380, 1100, 1100) && !CardReach.Wanted(-1480.5, 380, 1100, 1100) && !CardReach.Beyond(-5000, 1100, 1100), "Above the list");
            // Never let go as soon as asked for: whatever the list's place in the window, a card it asks for lies within two windows.
            foreach (var listTop in new[] { 0d, 60, 300 })
                foreach (var viewport in new[] { H - listTop, H / 2 })
                    for (var top = -viewport - 380; top <= 2 * viewport; top += 7)
                        if (CardReach.Wanted(top, 380, viewport, viewport)) Assert(!CardReach.Releases(At(listTop + top), W, H), $"Asked for at {top} (list at {listTop}, {viewport} tall), then let go");
            return Task.CompletedTask;
        });
        await Test("Grande bibliothèque : seules les rangées autour de l’écran ont leurs cartes, la grille à sa hauteur entière (GridWindow)", () =>
        {
            // 5,000 posters, 10 a row, 392 apart, in a list 1170 tall (4K at 175 %), a screen of margin each way.
            const int N = 5000, C = 10; const double P = 392, V = 1170;
            // At the top: the screen and the one below it, whole rows; nothing above.
            Assert(GridWindow.Range(N, C, P, 0, V, V) == (0, 60), $"At the top: {GridWindow.Range(N, C, P, 0, V, V)}");
            // The grid 300 below the list's top (a page's title above it): its first rows, fewer of them.
            Assert(GridWindow.Range(N, C, P, -300, V, V) == (0, 60) && GridWindow.Range(N, C, P, -1200, V, V) == (0, 30), "A grid lower on screen");
            foreach (var top in new[] { 0d, 1, 391, 392, 1000, 2200.5, 40_000, 190_000, 195_600 })
            {
                var (first, end) = GridWindow.Range(N, C, P, top, V, V);
                Assert(first % C == 0 && (end % C == 0 || end == N) && first <= end, $"Whole rows at {top}");
                // Every row that reaches into the screen or its margins is there, and none that does not.
                Assert(first / C * P <= Math.Max(0, top - V) && (first == 0 || (first / C + 1) * P > top - V), $"The first row at {top}: {first}");
                Assert(end == N || end / C * P >= top + V + V && (end / C - 1) * P < top + V + V, $"The last row at {top}: {end}");
                // Never the whole library, wherever the list is: three screens of rows at most, and a row more.
                Assert(end - first <= (int)Math.Ceiling(3 * V / P + 1) * C, $"Rows kept at {top}: {end - first}");
            }
            // Past its end, or the grid far above the screen: none; a grid far below: none either.
            Assert(GridWindow.Range(N, C, P, 1e9, V, V) is var past && past.First == past.End, "Past the end");
            // A list cut short far down, its last row not full (11 cards, 5 a row; 19 then 12, 10 a row): never a first card past the end.
            foreach (var (total, columns) in new[] { (11, 5), (19, 10), (12, 10), (1, 10) })
            {
                var (first, end) = GridWindow.Range(total, columns, 300, 1500, 600, 600);
                Assert(first <= end && end <= total, $"Past the end of {total} cards, {columns} a row: {first}, {end}");
            }
            Assert(GridWindow.Range(N, C, P, -10_000, V, V) == (0, 0), "A grid far below the screen");
            Assert(GridWindow.Range(25, C, P, 0, V, V) == (0, 25), "A short grid: all of it");
            Assert(GridWindow.Range(N, C, P, 0, V, 0) == (0, 30), "No margin: the screen's rows");
            // Its shape unknown (not laid out): the first cards, enough for a screen.
            Assert(GridWindow.Range(N, 0, P, 0, V, V) == (0, GridWindow.Guess) && GridWindow.Range(N, C, 0, 0, V, V) == (0, GridWindow.Guess)
                && GridWindow.Range(N, C, P, double.NaN, V, V) == (0, GridWindow.Guess) && GridWindow.Range(N, C, P, 0, 0, V) == (0, GridWindow.Guess)
                && GridWindow.Range(10, 0, P, 0, V, V) == (0, 10), "Its shape unknown");
            Assert(GridWindow.Range(0, C, P, 0, V, V) == (0, 0), "None");
            // Its whole height: every row, the last one even when short.
            Assert(GridWindow.Height(N, C, P) == 500 * P && GridWindow.Height(N + 1, C, P) == 501 * P && GridWindow.Height(0, C, P) == 0 && GridWindow.Height(N, 0, P) == 0 && GridWindow.Height(N, C, double.NaN) == 0, "Height");
            return Task.CompletedTask;
        });
        await Test("Cache de bibliothèque : une page identique n’est pas réécrite, une page changée l’est", () =>
        {
            var folder = Path.Combine(testRoot, "unchanged-pages");
            var store = new LibraryStore(folder, "pages");
            string Updated()
            {
                var path = Directory.GetFiles(folder, "library-*.db").Single();
                using var db = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = path }.ToString()); db.Open();
                using var cmd = db.CreateCommand(); cmd.CommandText = "SELECT updated FROM cache WHERE key='home'"; return (string)cmd.ExecuteScalar()!;
            }
            var page = new ItemsResult { Items = [new MediaItem { Id = "a", Name = "Film", ImageTags = new() { ["Primary"] = "t" } }], TotalRecordCount = 1 };
            store.Save("home", page); var first = Updated();
            Thread.Sleep(20); store.Save("home", page);
            Assert(Updated() == first, "An identical page was written again");
            page.Items[0] = page.Items[0] with { Name = "Film renommé" }; store.Save("home", page);
            Assert(Updated() != first && store.Load<ItemsResult>("home")!.Items[0].Name == "Film renommé", "A changed page was not written");
            // Another opening of the same cache knows a page once it has read it.
            var second = Updated(); var reopened = new LibraryStore(folder, "pages");
            var loaded = reopened.Load<ItemsResult>("home")!; Thread.Sleep(20); reopened.Save("home", loaded);
            Assert(Updated() == second, "A page read then saved unchanged was written again");
            return Task.CompletedTask;
        });
        await Test("Couleur du bandeau : teintes différentes pour des images rouges et bleues", () =>
        {
            byte[] Pixels(byte b, byte g, byte r) => Enumerable.Range(0, 64).SelectMany(_ => new[] { b, g, r, (byte)255 }).ToArray();
            var red = ArtworkPalette.Extract(Pixels(30, 40, 180)); var blue = ArtworkPalette.Extract(Pixels(180, 60, 30));
            Assert(red.R > red.B && blue.B > blue.R && red != blue, "Artwork colors share a fixed accent");
            Assert(Math.Min(red.R, Math.Min(red.G, red.B)) >= 175 && Math.Min(blue.R, Math.Min(blue.G, blue.B)) >= 175, "Tint loses legibility on the dark header");
            return Task.CompletedTask;
        });
        await Test("Couleur du bandeau : transparence et images neutres gardent un accent blanc", () =>
        {
            foreach (var pixels in new[] { Array.Empty<byte>(), new byte[] { 0, 0, 0, 255, 255, 0, 0, 0 }, new byte[] { 110, 110, 110, 255, 250, 250, 250, 255 } })
                Assert(ArtworkPalette.Extract(pixels) == new RgbColor(245, 245, 245), "Neutral artwork introduces an arbitrary accent");
            return Task.CompletedTask;
        });
        await Test("Jellyfin : dossiers des bibliothèques et signalement des médias, sans déconnexion en cas de refus", async () =>
        {
            var requests = new List<(string Method, string Path, string Body)>(); var refuse = false;
            using var client = new JellyfinClient(new("http://localhost/jellyfin/", "user-1", "Alice", "secret", "device"), new Handler(async request =>
            {
                var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync();
                lock (requests) requests.Add((request.Method.Method, request.RequestUri!.PathAndQuery, body));
                if (refuse) return new HttpResponseMessage(HttpStatusCode.Forbidden);
                if (request.RequestUri.AbsolutePath.EndsWith("/Library/VirtualFolders")) return JsonResponse(new object[]
                {
                    new { Name = "Movies", CollectionType = "movies", Locations = new[] { @"C:\Media\FILMS" } }, new { Name = "Anime", CollectionType = "tvshows", Locations = new[] { @"C:\Media\ANIME" } },
                    new { Name = "Shows", CollectionType = "tvshows", Locations = new[] { @"C:\Media\SERIES" } }, new { Name = "Music", CollectionType = "music", Locations = new[] { @"C:\Media\MUSIC" } }
                });
                if (request.RequestUri.AbsolutePath.EndsWith("/Items")) return JsonResponse(new
                {
                    Items = new object[]
                    {
                        new { Id = "movie-1", Type = "Movie", Path = @"C:\Media\FILMS\Big Buck Bunny (2008)\Big Buck Bunny (2008).mkv" },
                        new { Id = "episode-1", Type = "Episode", SeriesId = "series-9", Path = @"C:\Media\SERIES\Show\Season 01\Show - S01E02.mkv" }
                    },
                    TotalRecordCount = 2
                });
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }));
            var folders = await client.VirtualFoldersAsync();
            Assert(MediaLibraries.FromJellyfin(folders) == new MediaLibraries(@"C:\Media\FILMS", @"C:\Media\SERIES", @"C:\Media\ANIME"), "Libraries not matched to films, series and anime");
            Assert(MediaLibraries.FromJellyfin(folders, anime: @"D:\Anime").Anime == @"D:\Anime" && MediaLibraries.FromJellyfin(null).IsEmpty, "Manual folder or missing server data");
            var twice = new VirtualFolder[] { new("Films", "movies", [@"E:\FILMS", @"D:\FILMS"]) };
            Assert(MediaLibraries.FromJellyfin(twice).Movies == @"E:\FILMS" && MediaLibraries.FromJellyfin(twice, reachable: x => x.StartsWith('D')).Movies == @"D:\FILMS"
                && MediaLibraries.FromJellyfin(twice, reachable: _ => false).Movies == @"E:\FILMS", "A dead drive's folder skipped for the next one");
            Assert(await client.ReportMediaChangedAsync([@"C:\Media\FILMS\Big Buck Bunny (2008)"]), "Media report failed");
            var report = requests.Last();
            Assert(report.Method == "POST" && report.Path == "/jellyfin/Library/Media/Updated" && report.Body.Contains("\"Updates\"") && report.Body.Contains("\"UpdateType\":\"Created\"") && report.Body.Contains("Big Buck Bunny (2008)"), "Media report request changed: " + report.Body);
            var before = requests.Count;
            var indexed = await client.FindIndexedAsync([@"c:\media\films\big buck bunny (2008)\big buck bunny (2008).mkv", @"C:\Media\SERIES\Show\Season 01\Show - S01E02.mkv", @"C:\Elsewhere.mkv"]);
            Assert(indexed.Count == 2 && indexed[@"C:\MEDIA\FILMS\Big Buck Bunny (2008)\Big Buck Bunny (2008).mkv"] == "movie-1" && indexed[@"C:\Media\SERIES\Show\Season 01\Show - S01E02.mkv"] == "series-9"
                && !indexed.ContainsKey(@"C:\Elsewhere.mkv") && requests.Count == before + 1, "Indexed file lookup, in a single request");
            Assert((await client.FindIndexedAsync([])).Count == 0 && requests.Count == before + 1, "An empty lookup reached the server");
            Assert(requests.Any(x => x.Path.Contains("fields=Path") && x.Path.Contains("includeItemTypes=Movie,Episode")), "Indexed lookup query changed");
            VirtualFolder Tv(string name, string folder) => new(name, "tvshows", [folder]);
            Assert(MediaLibraries.FromJellyfin([Tv("Dessins animés", @"D:\Cartoons"), Tv("Séries", @"D:\TV")]).Anime is null
                && MediaLibraries.FromJellyfin([Tv("Animation", @"D:\Animation"), Tv("Animaux", @"D:\Nature")]).Anime is null
                && MediaLibraries.FromJellyfin([Tv("Séries", @"D:\TV"), Tv("Japon", @"D:\Médias\Animés")]) is { Anime: @"D:\Médias\Animés", Series: @"D:\TV" }, "Anime library matched on a partial word");
            refuse = true;
            Assert(await client.VirtualFoldersAsync() is null && !await client.ReportMediaChangedAsync([@"C:\Media\FILMS\x"]), "A refused optional call must not end the session");
        });
        await Test("Sagas : l’option de Jellyfin cochée dans chaque bibliothèque de films, ses autres réglages renvoyés tels quels", async () =>
        {
            // As Jellyfin 12.1 lists its libraries (Library/VirtualFolders), options cut down; the second film library already has it.
            var folders = System.Text.Json.Nodes.JsonNode.Parse("""
                [{"Name":"Films","CollectionType":"movies","ItemId":"f1","Locations":["C:\\Films"],"LibraryOptions":{"Enabled":true,"EnableRealtimeMonitor":true,
                  "AutomaticallyAddToCollection":false,"PathInfos":[{"Path":"C:\\Films"}],"TypeOptions":[{"Type":"Movie","MetadataFetchers":["TheMovieDb"]}],"PreferredMetadataLanguage":"fr"}},
                 {"Name":"Séries","CollectionType":"tvshows","ItemId":"s1","LibraryOptions":{"AutomaticallyAddToCollection":false}},
                 {"Name":"Films 4K","CollectionType":"movies","ItemId":"f2","LibraryOptions":{"AutomaticallyAddToCollection":true}},
                 {"Name":"Collections","CollectionType":"boxsets","ItemId":"b1","LibraryOptions":{}}]
                """)!.AsArray();
            var posted = new List<System.Text.Json.Nodes.JsonNode>(); var refuse = false;
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(async request =>
            {
                if (refuse) return new HttpResponseMessage(HttpStatusCode.Forbidden);
                var path = request.RequestUri!.PathAndQuery;
                if (path == "/Library/VirtualFolders") return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(folders.ToJsonString(), Encoding.UTF8, "application/json") };
                if (path == "/Library/VirtualFolders/LibraryOptions" && request.Method == HttpMethod.Post)
                {
                    var body = System.Text.Json.Nodes.JsonNode.Parse(await request.Content!.ReadAsStringAsync())!;
                    posted.Add(body);
                    folders.First(x => (string?)x!["ItemId"] == (string?)body["Id"])!["LibraryOptions"] = body["LibraryOptions"]!.DeepClone();
                    return new HttpResponseMessage(HttpStatusCode.NoContent);
                }
                if (path == "/Items?userId=user-1&includeItemTypes=BoxSet&recursive=true&limit=0") return JsonResponse(new { Items = Array.Empty<object>(), TotalRecordCount = 3 });
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }));
            var original = folders[0]!["LibraryOptions"]!.DeepClone();
            Assert(await client.SagasAsync() == false, "Off in Films");
            Assert(await client.EnableSagasAsync() && posted.Count == 1 && (string?)posted[0]["Id"] == "f1", "Posted: " + string.Join(" ", posted.Select(x => x.ToJsonString())));
            var expected = original.DeepClone(); expected["AutomaticallyAddToCollection"] = true;
            Assert(System.Text.Json.Nodes.JsonNode.DeepEquals(posted[0]["LibraryOptions"], expected), "Other options changed: " + posted[0]["LibraryOptions"]!.ToJsonString());
            Assert(await client.SagasAsync() == true && await client.EnableSagasAsync() && posted.Count == 1 && await client.SagaCountAsync() == 3, "On everywhere: nothing more to send");
            // A Jellyfin older than the option, no film library, an account that is not an administrator: Mira cannot tell.
            folders[0]!["LibraryOptions"]!.AsObject().Remove("AutomaticallyAddToCollection");
            Assert(await client.SagasAsync() is null && await client.EnableSagasAsync() && posted.Count == 1, "Without the option");
            folders.RemoveAt(2); folders.RemoveAt(0);
            Assert(await client.SagasAsync() is null, "Without a film library");
            refuse = true;
            Assert(await client.SagasAsync() is null && !await client.EnableSagasAsync(), "Refused");
        });
        await Test("Aperçus de la barre : l’option trickplay cochée dans les films et les séries, puis la tâche de Jellyfin lancée", async () =>
        {
            var folders = System.Text.Json.Nodes.JsonNode.Parse("""
                [{"Name":"Films","CollectionType":"movies","ItemId":"f1","LibraryOptions":{"EnableTrickplayImageExtraction":false,"AutomaticallyAddToCollection":true,"PathInfos":[{"Path":"C:\\Films"}]}},
                 {"Name":"Séries","CollectionType":"tvshows","ItemId":"s1","LibraryOptions":{"EnableTrickplayImageExtraction":true}},
                 {"Name":"Musique","CollectionType":"music","ItemId":"m1","LibraryOptions":{"EnableTrickplayImageExtraction":false}}]
                """)!.AsArray();
            var posted = new List<System.Text.Json.Nodes.JsonNode>(); var started = new List<string>(); var state = "Idle";
            // Jellyfin 12.1's defaults, cut down: the enum as a name.
            var configuration = System.Text.Json.Nodes.JsonNode.Parse("""{"ServerName":"vm","TrickplayOptions":{"EnableHwAcceleration":false,"EnableKeyFrameOnlyExtraction":false,"ScanBehavior":"NonBlocking","ProcessPriority":"BelowNormal","Interval":10000,"WidthResolutions":[320],"ProcessThreads":1}}""")!.AsObject();
            var saves = 0;
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(async request =>
            {
                var path = request.RequestUri!.PathAndQuery;
                if (path == "/Library/VirtualFolders") return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(folders.ToJsonString(), Encoding.UTF8, "application/json") };
                if (path == "/Library/VirtualFolders/LibraryOptions" && request.Method == HttpMethod.Post)
                {
                    var body = System.Text.Json.Nodes.JsonNode.Parse(await request.Content!.ReadAsStringAsync())!;
                    posted.Add(body);
                    folders.First(x => (string?)x!["ItemId"] == (string?)body["Id"])!["LibraryOptions"] = body["LibraryOptions"]!.DeepClone();
                    return new HttpResponseMessage(HttpStatusCode.NoContent);
                }
                if (path == "/System/Configuration" && request.Method == HttpMethod.Get) return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(configuration.ToJsonString(), Encoding.UTF8, "application/json") };
                if (path == "/System/Configuration" && request.Method == HttpMethod.Post) { configuration = System.Text.Json.Nodes.JsonNode.Parse(await request.Content!.ReadAsStringAsync())!.AsObject(); saves++; return new HttpResponseMessage(HttpStatusCode.NoContent); }
                // As Jellyfin 12.1 lists its tasks, cut down.
                if (path == "/ScheduledTasks?isHidden=false") return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($$"""[{"Name":"Scan Media Library","Key":"RefreshLibrary","Id":"a1","State":"Idle"},{"Name":"Generate Trickplay Images","Key":"RefreshTrickplayImages","Id":"t1","State":"{{state}}"{{(state == "Running" ? ",\"CurrentProgressPercentage\":42.5" : "")}}}]""") };
                if (path.StartsWith("/ScheduledTasks/Running/", StringComparison.Ordinal) && request.Method == HttpMethod.Post) { started.Add(path); state = "Running"; return new HttpResponseMessage(HttpStatusCode.NoContent); }
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }));
            Assert(await client.TrickplayEnabledAsync() == false && await client.TrickplayProgressAsync() is null, "Off in Films, the task idle");
            Assert(await client.EnableTrickplayAsync() && posted.Count == 1 && (string?)posted[0]["Id"] == "f1" && (bool?)posted[0]["LibraryOptions"]!["EnableTrickplayImageExtraction"] == true
                && (bool?)posted[0]["LibraryOptions"]!["AutomaticallyAddToCollection"] == true && started.SequenceEqual(["/ScheduledTasks/Running/t1"]), "Films only, then the task: " + string.Join(" ", started));
            Assert(await client.TrickplayEnabledAsync() == true && await client.TrickplayProgressAsync() == .425, "On, the task running");
            Assert(await client.EnableTrickplayAsync() && posted.Count == 1 && started.Count == 1, "Running: not started twice");
            // The light way: key frames only, idle priority, the rest kept; sent once, whatever Jellyfin writes the enum as.
            var light = configuration["TrickplayOptions"]!;
            Assert(saves == 1 && (bool?)light["EnableKeyFrameOnlyExtraction"] == true && (string?)light["ProcessPriority"] == "Idle" && (int?)light["ProcessThreads"] == 1
                && (int?)light["Interval"] == 10000 && (string?)configuration["ServerName"] == "vm", "Light: " + light.ToJsonString());
            var numbered = System.Text.Json.Nodes.JsonNode.Parse("""{"TrickplayOptions":{"ProcessPriority":16384,"ProcessThreads":4}}""")!.AsObject();
            Assert(JellyfinClient.LightTrickplay(numbered) && (int?)numbered["TrickplayOptions"]!["ProcessPriority"] == 64 && (int?)numbered["TrickplayOptions"]!["ProcessThreads"] == 1
                && !JellyfinClient.LightTrickplay(numbered) && !JellyfinClient.LightTrickplay(new System.Text.Json.Nodes.JsonObject()), "As a number, then nothing left; before 10.9, nothing");
            // Turned on by Mira itself: the task left to its night.
            folders[0]!["LibraryOptions"]!["EnableTrickplayImageExtraction"] = false; state = "Idle";
            Assert(await client.EnableTrickplayAsync(now: false) && posted.Count == 2 && started.Count == 1, "Not started now");
        });
        await Test("Analyses de Jellyfin sur son PC : 2 à la fois au lieu d’une par cœur, un nombre choisi gardé, le reste de la configuration intact", async () =>
        {
            var configuration = System.Text.Json.Nodes.JsonNode.Parse("""{"ServerName":"vm","LibraryScanFanoutConcurrency":0,"LibraryMetadataRefreshConcurrency":0,"ParallelImageEncodingLimit":0}""")!.AsObject();
            var saves = 0; var refused = false;
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(async request =>
            {
                if (request.RequestUri!.PathAndQuery != "/System/Configuration") return new HttpResponseMessage(HttpStatusCode.NotFound);
                if (refused) return new HttpResponseMessage(HttpStatusCode.Forbidden);
                if (request.Method == HttpMethod.Post) { configuration = System.Text.Json.Nodes.JsonNode.Parse(await request.Content!.ReadAsStringAsync())!.AsObject(); saves++; return new HttpResponseMessage(HttpStatusCode.NoContent); }
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(configuration.ToJsonString(), Encoding.UTF8, "application/json") };
            }));
            Assert(await client.LightenScansAsync() && saves == 1 && (int?)configuration["LibraryScanFanoutConcurrency"] == 2 && (int?)configuration["LibraryMetadataRefreshConcurrency"] == 2
                && (int?)configuration["ParallelImageEncodingLimit"] == 0 && (string?)configuration["ServerName"] == "vm", "Auto made 2: " + configuration.ToJsonString());
            Assert(await client.LightenScansAsync() && saves == 1, "Nothing left: not sent again");
            var chosen = System.Text.Json.Nodes.JsonNode.Parse("""{"LibraryScanFanoutConcurrency":8,"LibraryMetadataRefreshConcurrency":-1}""")!.AsObject();
            Assert(JellyfinClient.LightScans(chosen) && (int?)chosen["LibraryScanFanoutConcurrency"] == 8 && (int?)chosen["LibraryMetadataRefreshConcurrency"] == 2
                && !JellyfinClient.LightScans(new System.Text.Json.Nodes.JsonObject()), "A chosen number kept; before 10.9, nothing");
            refused = true;
            Assert(!await client.LightenScansAsync(), "Not an administrator: false, tried again later");
        });
        await Test("Nouveaux épisodes : séries suivies seulement, une notice par série, marque = date de Jellyfin", async () =>
        {
            // As Jellyfin 12.1 answers (cut down): Courte Web is started (a third watched), Courte HLS never, Courte Anime
            // is a favourite; one more episode of Courte Web came after the mark, and two of the other ones.
            var episodes = """
                {"Items":[
                 {"Id":"a1","Name":"Courte Anime S01E01","Type":"Episode","SeriesId":"anime","SeriesName":"Courte Anime","DateCreated":"2026-10-14T14:07:20.2982336Z","ParentIndexNumber":1,"IndexNumber":1,"UserData":{"Played":false}},
                 {"Id":"h2","Name":"Courte HLS S01E02","Type":"Episode","SeriesId":"hls","SeriesName":"Courte HLS","DateCreated":"2026-10-14T14:07:17.7782335Z","ParentIndexNumber":1,"IndexNumber":2,"UserData":{"Played":false}},
                 {"Id":"w4","Name":"Le retour","Type":"Episode","SeriesId":"web","SeriesName":"Courte Web","DateCreated":"2026-10-14T14:07:17.1Z","ParentIndexNumber":1,"IndexNumber":4,"UserData":{"Played":false}},
                 {"Id":"w3","Name":"Le départ","Type":"Episode","SeriesId":"web","SeriesName":"Courte Web","DateCreated":"2026-10-14T14:07:16.6582334Z","ParentIndexNumber":1,"IndexNumber":3,"UserData":{"Played":false}},
                 {"Id":"w2","Name":"Courte Web S01E02","Type":"Episode","SeriesId":"web","SeriesName":"Courte Web","DateCreated":"2026-10-14T14:07:15.6582334Z","ParentIndexNumber":1,"IndexNumber":2,"UserData":{"PlayedPercentage":50.2,"Played":false}}],"TotalRecordCount":5}
                """;
            var series = """
                {"Items":[
                 {"Id":"anime","Name":"Courte Anime","Type":"Series","RecursiveItemCount":1,"UserData":{"PlayedPercentage":0,"UnplayedItemCount":1,"IsFavorite":true,"Played":false}},
                 {"Id":"hls","Name":"Courte HLS","Type":"Series","RecursiveItemCount":2,"UserData":{"PlayedPercentage":0,"UnplayedItemCount":2,"IsFavorite":false,"Played":false}},
                 {"Id":"web","Name":"Courte Web","Type":"Series","RecursiveItemCount":3,"UserData":{"PlayedPercentage":33.33333333333333,"UnplayedItemCount":2,"IsFavorite":false,"Played":false}}],"TotalRecordCount":3}
                """;
            var asked = new List<string>();
            // Courte Anime has a backdrop, the others none; as Jellyfin 12.1, the episodes tell the series' backdrop
            // (ParentBackdropItemId) only when backdrops are asked, and a thumbnail or a logo with them (all when none is named).
            static bool Inherits(string path)
            {
                var asked = System.Text.RegularExpressions.Regex.Match(path, "enableImageTypes=([^&]*)");
                var types = asked.Success ? asked.Groups[1].Value.Split(',') : ["Backdrop", "Thumb"];
                return types.Contains("Backdrop") && (types.Contains("Thumb") || types.Contains("Logo"));
            }
            string Episodes(string path) => episodes.Replace("\"SeriesId\":\"anime\",", "\"SeriesId\":\"anime\",\"ImageTags\":{\"Primary\":\"still\"}," +
                (Inherits(path) ? "\"ParentBackdropItemId\":\"anime\",\"ParentBackdropImageTags\":[\"art\"]," : ""), StringComparison.Ordinal);
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device-1"), new Handler(request =>
            {
                var path = request.RequestUri!.PathAndQuery; asked.Add(path);
                var body = path.Contains("includeItemTypes=Episode", StringComparison.Ordinal) ? Episodes(path) : path.Contains("ids=", StringComparison.Ordinal) ? series : null;
                return Task.FromResult(body is null ? new HttpResponseMessage(HttpStatusCode.NotFound) : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
            }));
            var (recent, shows, _) = await client.RecentEpisodesAsync();
            // Watched ones too: the next look must know every episode there (NewEpisodes.Known).
            Assert(asked.Count == 2 && !asked[0].Contains("isPlayed", StringComparison.Ordinal) && asked[0].Contains("sortBy=DateCreated&sortOrder=Descending", StringComparison.Ordinal) && asked[0].Contains("fields=DateCreated", StringComparison.Ordinal)
                && asked[1].Contains("ids=anime,hls,web", StringComparison.Ordinal) && asked[1].Contains("fields=RecursiveItemCount", StringComparison.Ordinal), string.Join(" | ", asked));
            Assert(NewEpisodes.Newest(recent, null) == DateTimeOffset.Parse("2026-10-14T14:07:20.2982336Z", System.Globalization.CultureInfo.InvariantCulture), "Newest");
            var seen = DateTimeOffset.Parse("2026-10-14T14:07:16Z", System.Globalization.CultureInfo.InvariantCulture);
            var (notices, more) = NewEpisodes.Pick(recent, shows, seen);
            Assert(notices.Count == 2 && more is null, string.Join(" | ", notices.Select(x => x.Title)));
            Assert(notices[0] is { SeriesId: "anime", Title: "Courte Anime", Text: "Nouvel épisode : S1 É1 · Courte Anime S01E01", Count: 1 }, notices[0].ToString());
            Assert(notices[1] is { SeriesId: "web", Text: "2 nouveaux épisodes : S1 É3 à É4", Count: 2 } && notices[1].Episode.Id == "w3", notices[1].ToString());
            // « Cacher les spoilers »: the series' backdrop on the notice, never the new episode's still; nothing without one.
            try
            {
                Spoilers.On = true;
                Assert(NewEpisodes.Picture(notices[0].Episode) == new ImageRef("anime", "Backdrop", "art") && NewEpisodes.Picture(notices[1].Episode) is null,
                    $"Spoilers hidden: {NewEpisodes.Picture(notices[0].Episode)} | {NewEpisodes.Picture(notices[1].Episode)}");
            }
            finally { Spoilers.On = false; }
            Assert(NewEpisodes.Picture(notices[0].Episode) == new ImageRef("a1", "Primary", "still") && NewEpisodes.Picture(notices[1].Episode) is null, "Shown: the episode's still");
            Assert(NewEpisodes.Pick(recent, shows, NewEpisodes.Newest(recent, seen)!.Value).Notices.Count == 0, "Nothing past the mark");
            Assert(NewEpisodes.Text([recent[3] with { ParentIndexNumber = 1, IndexNumber = 9 }, recent[1] with { ParentIndexNumber = 2, IndexNumber = 1 }]) == "2 nouveaux épisodes, dès S1 É9", "Across seasons");
            var many = Enumerable.Range(0, 5).Select(i => new MediaItem { Id = "e" + i, Type = "Episode", SeriesId = "s" + i, Name = "x", DateCreated = seen.AddMinutes(i + 1) }).ToList();
            var followed = many.ToDictionary(x => x.SeriesId!, x => new MediaItem { Id = x.SeriesId!, Type = "Series", Name = "Série " + x.SeriesId, UserData = new() { IsFavorite = true } });
            var picked = NewEpisodes.Pick(many, followed, seen);
            Assert(picked.Notices.Select(x => x.SeriesId).SequenceEqual(["s4", "s3", "s2"]) && picked.More == "Et 2 autres séries que tu suis ont de nouveaux épisodes.", $"{string.Join(",", picked.Notices.Select(x => x.SeriesId))} {picked.More}");
        });
        await Test("Nouveaux épisodes : lus jusqu'à une semaine avant la marque, une saison entière d'une autre série ne cache plus l'épisode suivi", async () =>
        {
            // As Jellyfin 12.1 answered: an episode of a followed series came after the mark, then 260 of series nobody
            // follows (two episodes each), copied at once; 300 older ones (over a week) were already there. Only the 50
            // newest were read, the mark went past the followed one: never told.
            var mark = DateTimeOffset.Parse("2026-11-11T21:45:20.9827509Z", System.Globalization.CultureInfo.InvariantCulture);
            List<MediaItem> Library(int lot)
            {
                var items = Enumerable.Range(0, lot).Select(i => new MediaItem { Id = $"l{i}", Type = "Episode", SeriesId = $"lot{i / 2}", Name = "x", ParentIndexNumber = 1, IndexNumber = i % 2 + 1, DateCreated = mark.AddSeconds(lot + 140 - i) }).ToList();
                items.Add(new MediaItem { Id = "f1", Type = "Episode", SeriesId = "suivie", SeriesName = "Deux Temps", Name = "Le retour", ParentIndexNumber = 2, IndexNumber = 3, DateCreated = mark.AddSeconds(60) });
                items.AddRange(Enumerable.Range(0, 300).Select(i => new MediaItem { Id = $"o{i}", Type = "Episode", SeriesId = $"old{i % 40}", Name = "x", DateCreated = mark.AddDays(-8).AddMinutes(-1 - i) }));
                return items;
            }
            var library = Library(260);
            var pages = new List<(int Start, int Limit)>(); var lookups = new List<string[]>(); var played = new List<string?>();
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device-1"), new Handler(request =>
            {
                var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri!.Query);
                if (query["includeItemTypes"] == "Episode")
                {
                    var (start, limit) = (int.Parse(query["startIndex"]!, System.Globalization.CultureInfo.InvariantCulture), int.Parse(query["limit"]!, System.Globalization.CultureInfo.InvariantCulture));
                    pages.Add((start, limit)); played.Add(query["isPlayed"]);
                    return Task.FromResult(JsonResponse(new { Items = library.Skip(start).Take(limit), TotalRecordCount = library.Count }));
                }
                var ids = query["ids"]!.Split(','); lookups.Add(ids);
                return Task.FromResult(JsonResponse(new { Items = ids.Select(id => new { Id = id, Name = id == "suivie" ? "Deux Temps" : "Série " + id, Type = "Series", UserData = new { IsFavorite = id == "suivie", PlayedPercentage = 0 } }), TotalRecordCount = ids.Length }));
            }));
            var (episodes, series, whole) = await client.RecentEpisodesAsync(mark);
            // Down to a week before the mark, watched episodes too (the next look must know them).
            Assert(pages.SequenceEqual([(0, 50), (50, 200), (250, 200)]) && episodes.Count == 450 && whole && played.All(x => x is null), string.Join(" ", pages) + " " + episodes.Count);
            // 171 series, a hundred a request: an address under Jellyfin's 8 KB (414 past about 245 ids, on 12.1).
            Assert(lookups.Count == 2 && lookups.All(x => x.Length <= 100) && lookups.SelectMany(x => x).Distinct().Count() == 171 && series.Count == 171, string.Join(" ", lookups.Select(x => x.Length)));
            var (notices, more) = NewEpisodes.Pick(episodes, series, mark);
            Assert(notices.Count == 1 && more is null && notices[0] is { SeriesId: "suivie", Title: "Deux Temps", Text: "Nouvel épisode : S2 É3 · Le retour" }, string.Join(" | ", notices));
            var newest = NewEpisodes.Newest(episodes, mark);
            Assert(newest == mark.AddSeconds(400), "Newest");
            // What the next look knows: the 261 of the last week, not the 189 older ones listed.
            var known = NewEpisodes.Known(episodes, newest!.Value);
            Assert(known.Count == 261 && known.Contains("f1") && !known.Contains("o0"), "Known " + known.Count);
            // The first look (no mark yet) goes down to a week before the newest episode too.
            pages.Clear();
            var (first, _, firstWhole) = await client.RecentEpisodesAsync();
            Assert(pages.SequenceEqual([(0, 50), (50, 200), (250, 200)]) && first.Count == 450 && firstWhole, string.Join(" ", pages));
            // Mira closed for months: 2,000 at most, and not whole (the next look keeps to the mark alone).
            library = Library(3000); pages.Clear();
            var (most, _, mostWhole) = await client.RecentEpisodesAsync(mark);
            Assert(most.Count == JellyfinClient.MostRecentEpisodes && !mostWhole && pages.Count == 11 && pages.All(x => x.Limit <= 200), $"{most.Count} in {pages.Count}");
        });
        await Test("Nouveaux épisodes : un épisode arrivé après la marque mais daté d'avant (fichier déplacé, téléchargement commencé plus tôt) est annoncé", () =>
        {
            // Jellyfin 12.1 dates an episode by its file (UseFileCreationTimeForDateAdded): checked in the container, an
            // episode moved in after the last look, its file dated half an hour before the episode that look saw, went
            // unannounced. On Windows the date is the file's creation: kept by a move on the same disk or a hard link,
            // where TorLink and qBittorrent put their downloads.
            var mark = DateTimeOffset.Parse("2026-11-12T02:57:19.8359336Z", System.Globalization.CultureInfo.InvariantCulture);
            MediaItem Episode(string id, int number, DateTimeOffset date, bool played = false) =>
                new() { Id = id, Type = "Episode", SeriesId = "suivie", SeriesName = "Courte Fin", Name = $"Courte Fin S01E0{number}", ParentIndexNumber = 1, IndexNumber = number, DateCreated = date, UserData = new() { Played = played } };
            var series = new Dictionary<string, MediaItem> { ["suivie"] = new() { Id = "suivie", Type = "Series", Name = "Courte Fin", UserData = new() { IsFavorite = true } } };
            // The last look: E01 watched, E02 and E03 there.
            var before = new List<MediaItem> { Episode("e3", 3, mark), Episode("e2", 2, mark.AddDays(-2)), Episode("e1", 1, mark.AddDays(-3), played: true) };
            var known = NewEpisodes.Known(before, mark);
            Assert(known.Count == 3, "Known: watched ones too");
            // Since: E04, its file half an hour older than E03; E05, ten days older (past a week: not news).
            var now = before.Concat([Episode("e4", 4, mark.AddMinutes(-30)), Episode("e5", 5, mark.AddDays(-10))]).OrderByDescending(x => x.DateCreated).ToList();
            var (notices, _) = NewEpisodes.Pick(now, series, mark, known);
            Assert(notices.Count == 1 && notices[0] is { Text: "Nouvel épisode : S1 É4 · Courte Fin S01E04", Count: 1 }, string.Join(" | ", notices));
            // Without the list of the last look (an older Mira, or a look stopped at 2,000), only the mark counts.
            Assert(NewEpisodes.Pick(now, series, mark).Notices.Count == 0, "Mark alone");
            // E01 marked unwatched again since: it was there, never news.
            var unwatched = now.Select(x => x.Id == "e1" ? Episode("e1", 1, mark.AddDays(-3)) : x).ToList();
            Assert(NewEpisodes.Pick(unwatched, series, mark, known).Notices.Single().Count == 1, "Marked unwatched");
            Assert(NewEpisodes.Same(known, [.. known.AsEnumerable().Reverse()]) && !NewEpisodes.Same(known, null) && NewEpisodes.Same(null, null) && !NewEpisodes.Same(known, ["e3"]), "Same");
            Assert(NewEpisodes.Floor(DateTimeOffset.MinValue) == DateTimeOffset.MinValue && NewEpisodes.Known(before, DateTimeOffset.MinValue).Count == 3, "MinValue");
            return Task.CompletedTask;
        });
        await Test("Nouveaux épisodes : chaque compte garde sa marque, un profil retrouvé entend parler de ce qui est arrivé entre-temps", () =>
        {
            var monday = DateTimeOffset.Parse("2026-12-21T20:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
            var series = new Dictionary<string, MediaItem> { ["suivie"] = new() { Id = "suivie", Type = "Series", Name = "Courte Fin", UserData = new() { IsFavorite = true } } };
            var episodes = new List<MediaItem>();
            void Arrives(int number, DateTimeOffset date) => episodes.Insert(0, new() { Id = "e" + number, Type = "Episode", SeriesId = "suivie", SeriesName = "Courte Fin", Name = "Suite", ParentIndexNumber = 1, IndexNumber = number, DateCreated = date });
            var settings = new PlayerSettings(); const string server = "http://192.168.1.42:8096/";
            string alex = NewEpisodes.Account(new(server, "alex", "Alex", "secret", "device")), sam = NewEpisodes.Account(new(server, "sam", "Sam", "secret", "device"));
            string Look(string account)
            {
                var (notices, more, moved) = NewEpisodes.Look(settings, account, episodes, series, whole: true);
                // As Mira opened again: the settings read back from their file.
                if (moved) settings = JsonSerializer.Deserialize<PlayerSettings>(JsonSerializer.Serialize(settings, Json.Options), Json.Options)!;
                return string.Join(" | ", notices.Select(x => x.Text).Append(more).OfType<string>());
            }
            Arrives(1, monday);
            Assert(Look(alex) == "" && NewEpisodes.MarkOf(settings, alex)?.Until == monday && NewEpisodes.MarkOf(settings, sam) is null, "A first look only sets the mark");
            // Sam's profile, first opened: a mark of its own. An episode arrives while it is open.
            Assert(Look(sam) == "", "Sam's first look"); Arrives(2, monday.AddDays(1));
            Assert(Look(sam) == "Nouvel épisode : S1 É2 · Suite", "Told to Sam");
            Assert(Look(alex) == "Nouvel épisode : S1 É2 · Suite", "Back on Alex's profile: told as well");
            Assert(Look(alex) == "" && Look(sam) == "", "Never twice");
            // Settings of Mira before 1.0: one mark, for the account it names; the others start as they did.
            var known = NewEpisodes.Known(episodes, monday.AddDays(1));
            settings = new() { EpisodesSeenFor = alex, EpisodesSeenUntil = monday.AddDays(1), EpisodesKnown = known }; Arrives(3, monday.AddDays(2));
            Assert(Look(sam) == "" && NewEpisodes.MarkOf(settings, alex) is { Known.Count: 2 }, "Sam's first look leaves the old mark");
            Assert(Look(alex) == "Nouvel épisode : S1 É3 · Suite" && settings is { EpisodesSeenFor: "", EpisodesSeenUntil: null, EpisodesKnown: null, EpisodeMarks.Count: 2 }, "The old mark taken over");
            // Sam's data erased from this computer; the notices switched on again.
            Assert(NewEpisodes.ForgetMark(settings, sam) && !NewEpisodes.ForgetMark(settings, sam) && NewEpisodes.MarkOf(settings, alex) is not null, "Sam's alone");
            NewEpisodes.ForgetMarks(settings); Arrives(4, monday.AddDays(3));
            Assert(Look(alex) == "", "What came while they were off is not news");
            return Task.CompletedTask;
        });
        await Test("Épisodes manquants et prochaines sorties : comme Mira web (tests/fixtures/calendar.json)", () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "calendar.json")));
            var root = fixture.RootElement;
            static DateOnly Day(string text) => DateOnly.ParseExact(text, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            static string Code(MediaItem x) => $"S{x.ParentIndexNumber}E{x.IndexNumber}";
            static List<string> Strings(JsonElement x) => x.EnumerateArray().Select(e => e.GetString()!).ToList();
            static MediaItem Episode(string code)
            {
                var parts = code[1..].Split('E');
                return new MediaItem { Type = "Episode", LocationType = "Virtual", ParentIndexNumber = int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture), IndexNumber = int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture), PremiereDate = DateTimeOffset.Parse("2026-10-01T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture) };
            }
            var today = Day(root.GetProperty("today").GetString()!);
            var episodes = root.GetProperty("episodes").Deserialize<List<MediaItem>>(Json.Options)!;
            var (missing, coming) = EpisodeCalendar.Read(episodes, today);
            Assert(missing.Select(Code).SequenceEqual(Strings(root.GetProperty("missing"))), "Missing: " + string.Join(",", missing.Select(Code)));
            Assert(coming.Select(Code).SequenceEqual(Strings(root.GetProperty("coming"))), "Coming: " + string.Join(",", coming.Select(Code)));
            var texts = root.GetProperty("texts");
            Assert(EpisodeCalendar.MissingText(missing) == texts.GetProperty("missing").GetString(), EpisodeCalendar.MissingText(missing));
            Assert(EpisodeCalendar.NextText(coming, today) == texts.GetProperty("next").GetString(), EpisodeCalendar.NextText(coming, today));
            foreach (var row in root.GetProperty("ranges").EnumerateArray())
            {
                var list = Strings(row[0]).Select(Episode).ToList();
                Assert(EpisodeCalendar.MissingText(list) == row[1].GetString(), $"{EpisodeCalendar.MissingText(list)} ≠ {row[1].GetString()}");
            }
            foreach (var row in root.GetProperty("days").EnumerateArray())
                Assert(EpisodeCalendar.DayText(Day(row[0].GetString()!), today) == row[1].GetString(), $"{row[0].GetString()}: {EpisodeCalendar.DayText(Day(row[0].GetString()!), today)}");
            static MediaItem On(string code, string at) => Episode(code) with { PremiereDate = DateTimeOffset.Parse(at, System.Globalization.CultureInfo.InvariantCulture) };
            foreach (var row in root.GetProperty("airs").EnumerateArray())
            {
                var (at, said) = (row[0].GetString()!, Day(row[1].GetString()!));
                var virtual1 = JsonSerializer.Deserialize<MediaItem>($$"""{"Id":"a","Type":"Episode","LocationType":"Virtual","ParentIndexNumber":1,"IndexNumber":1,"PremiereDate":"{{at}}"}""", Json.Options)!;
                Assert(EpisodeCalendar.AirDay(virtual1) == said, $"{at} airs on {EpisodeCalendar.AirDay(virtual1):yyyy-MM-dd}, not on {said:yyyy-MM-dd}");
                Assert(EpisodeCalendar.Dated([virtual1])[0].Day == new DateTimeOffset(said, TimeOnly.MinValue, TimeSpan.Zero), $"{at}: the day a followed series is searched");
            }
            Assert(AbsoluteNumbers.InParts(On("S13E1", "2015-10-02T22:00:00Z"), [On("S13E20", "2015-10-03T00:00:00Z"), On("S13E21", "2015-10-02T22:00:00Z")]),
                "One day, whether an .nfo or TheTVDB said it");
            var days = EpisodeCalendar.ByDay(coming).Select(x => (x.Day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), string.Join(",", x.Episodes.Select(Code)))).ToList();
            var expected = root.GetProperty("byDay").EnumerateArray().Select(x => (x[0].GetString()!, string.Join(",", Strings(x[1])))).ToList();
            Assert(days.SequenceEqual(expected), "By day: " + string.Join(" | ", days));
            Assert(EpisodeCalendar.DayTitle(today, today) == "Aujourd’hui" && EpisodeCalendar.NextText([], today) == "", "Title of a day, no next episode");
            return Task.CompletedTask;
        });
        await Test("Épisodes manquants et à venir à leur place : lignes, saisons absentes, textes (tests/fixtures/calendar.json)", () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "calendar.json")));
            var root = fixture.RootElement; var shelf = root.GetProperty("shelf");
            var today = DateOnly.ParseExact(root.GetProperty("today").GetString()!, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            var all = root.GetProperty("episodes").Deserialize<List<MediaItem>>(Json.Options)!.Concat(shelf.GetProperty("more").Deserialize<List<MediaItem>>(Json.Options)!).ToList();
            var library = all.Where(x => x.LocationType != "Virtual").ToList(); var virtuals = all.Where(x => x.LocationType == "Virtual").ToList();
            static List<string> Strings(JsonElement x) => x.EnumerateArray().Select(e => e.GetString()!).ToList();
            MediaItem Find(string code) => all.First(x => $"S{x.ParentIndexNumber}E{x.IndexNumber}" == code);
            foreach (var row in shelf.GetProperty("lines").EnumerateArray())
            {
                var shown = Strings(row[4]).Select(Find).ToList();
                var lines = EpisodeShelf.Lines(shown, virtuals, row[0].GetInt32(), row[2].GetBoolean(), row[3].GetBoolean(), today, row[1].GetBoolean())
                    .Select(x => $"{x.Kind.ToString().ToLowerInvariant()} {EpisodeShelf.Code(x.Episodes)}").ToList();
                Assert(lines.SequenceEqual(Strings(row[5])), $"Season {row[0].GetInt32()}: " + string.Join(", ", lines));
            }
            foreach (var row in shelf.GetProperty("pages").EnumerateArray())
            {
                var pages = EpisodeShelf.Pages(EpisodePages.From(library), library, virtuals, today, row[0].GetBoolean());
                Assert(pages.Select(x => x.Label).SequenceEqual(Strings(row[1])), "Pages: " + string.Join(", ", pages.Select(x => x.Label)));
                Assert(pages.All(x => x.Absent == (x.Take == 0)), "An absent season is an empty page");
            }
            foreach (var row in shelf.GetProperty("texts").EnumerateArray())
            {
                var run = Strings(row[1]).Select(Find).ToList();
                var text = row[0].GetString() switch
                {
                    "missing" => EpisodeShelf.MissingText(run, today),
                    "later" => EpisodeShelf.LaterText(run, today),
                    "season" => EpisodeShelf.SeasonText(run, today),
                    _ => $"{EpisodeShelf.Entry(run[0], today).Name} | {EpisodeShelf.Entry(run[0], today).When}",
                };
                Assert(text == row[2].GetString(), $"{text} ≠ {row[2].GetString()}");
            }
            // A season out at once: « du 27 mai 2022 » alone read as cut short.
            MediaItem Out(int n, int year, int month, int day) => new() { Type = "Episode", ParentIndexNumber = 4, IndexNumber = n, LocationType = "Virtual", PremiereDate = new DateTimeOffset(year, month, day, 0, 0, 0, TimeSpan.Zero) };
            MediaItem[] atOnce = [.. Enumerable.Range(1, 8).Select(n => Out(n, 2022, 5, 27))], coming = [Out(2, 2037, 1, 15), Out(3, 2037, 1, 15)];
            Assert(EpisodeShelf.SeasonText(atOnce, today).StartsWith("8 épisodes, sortis le 27 mai 2022. ", StringComparison.Ordinal) && EpisodeShelf.MissingText(atOnce, today).EndsWith(" · sortis le 27 mai 2022", StringComparison.Ordinal)
                && EpisodeShelf.LaterText(coming, today) == "É2–3 · à venir · le 15 janv. 2037", EpisodeShelf.SeasonText(atOnce, today) + " / " + EpisodeShelf.LaterText(coming, today));
            var spoken = Lang.Code; Lang.Use(Lang.English);
            try { Assert(EpisodeShelf.Aired(atOnce, today) == "aired May 27, 2022" && EpisodeShelf.When(coming, today) == "Jan 15, 2037", EpisodeShelf.Aired(atOnce, today)); }
            finally { Lang.Use(spoken); }
            // An episode missing between two slices of a long season (E101 between « 1–100 » and « 102–201 ») shows at the
            // end of the first, once.
            MediaItem Held(int n) => new() { Id = $"h{n}", Type = "Episode", ParentIndexNumber = 1, IndexNumber = n };
            var longSeason = Enumerable.Range(1, 100).Concat(Enumerable.Range(102, 100)).Select(Held).ToList();
            MediaItem[] gap = [new() { Id = "v101", Type = "Episode", ParentIndexNumber = 1, IndexNumber = 101, LocationType = "Virtual", PremiereDate = new DateTimeOffset(today.AddDays(-30).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero) }];
            var firstSlice = EpisodeShelf.Lines(longSeason.Take(100).ToList(), gap, 1, true, false, today, true, longSeason);
            var lastSlice = EpisodeShelf.Lines(longSeason.Skip(100).ToList(), gap, 1, false, true, today, true, longSeason);
            Assert(firstSlice[^1] is { Kind: ShelfKind.Missing } && firstSlice[^1].First.Id == "v101" && lastSlice.All(x => x.Kind == ShelfKind.Episode),
                "A missing episode between two slices: " + string.Join(", ", firstSlice.TakeLast(2).Select(x => $"{x.Kind} {x.First.Id}")));
            Assert(EpisodeShelf.Show(1, false) == "Voir" && EpisodeShelf.Show(25, false) == "Voir les 25" && EpisodeShelf.Show(25, true) == "Masquer", "The buttons");
            Assert(EpisodeShelf.Name(Find("S4E1")) == "Épisode 1", "A coming episode without a name");
            return Task.CompletedTask;
        });
        await Test("Épisodes numérotés depuis le début de la série : pas manquants, renommés à leur numéro de saison (tests/fixtures/absolute.json)", () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "absolute.json")));
            static int Int(string x) => int.Parse(x, System.Globalization.CultureInfo.InvariantCulture);
            // « S2E26-37 »: S2E26 to S2E37, each its own episode.
            static List<MediaItem> Optional(JsonElement row, string key, string kind) => row.TryGetProperty(key, out var list) ? Expand(list, kind) : [];
            static List<MediaItem> Expand(JsonElement list, string kind) => list.EnumerateArray().SelectMany(x =>
            {
                var code = x.GetString()!; var season = Int(code[1..code.IndexOf('E')]); var span = code[(code.IndexOf('E') + 1)..].Split('-');
                return Enumerable.Range(Int(span[0]), (span.Length > 1 ? Int(span[1]) : Int(span[0])) - Int(span[0]) + 1)
                    .Select(n => new MediaItem
                    {
                        Id = $"{kind}-{season}-{n}", Type = "Episode", LocationType = kind is "v" or "c" or "u" ? "Virtual" : "FileSystem", ParentIndexNumber = season, IndexNumber = n, Name = kind == "n" ? "A title" : "",
                        PremiereDate = kind == "c" ? new DateTimeOffset(2999, 1, 1, 0, 0, 0, TimeSpan.Zero) : kind == "v" ? new DateTimeOffset(2013, 1, 1, 0, 0, 0, TimeSpan.Zero) : null
                    });
            }).ToList();
            static string Codes(IEnumerable<MediaItem> items) => string.Join(",", items.OrderBy(x => x.ParentIndexNumber).ThenBy(x => x.IndexNumber).Select(x => $"S{x.ParentIndexNumber}E{x.IndexNumber}"));
            foreach (var row in fixture.RootElement.GetProperty("cases").EnumerateArray())
            {
                var name = row.GetProperty("name").GetString();
                // « heldNamed »: with a title of their own, as TheTVDB gives it; « heldDouble »: one file for two episodes (« S1E3-4 »).
                var doubles = row.TryGetProperty("heldDouble", out var pairs) ? pairs.EnumerateArray().Select(x =>
                {
                    var code = x.GetString()!; var span = code[(code.IndexOf('E') + 1)..].Split('-');
                    return new MediaItem { Id = "d-" + code, Type = "Episode", LocationType = "FileSystem", ParentIndexNumber = Int(code[1..code.IndexOf('E')]), IndexNumber = Int(span[0]), IndexNumberEnd = Int(span[^1]) };
                }).ToList() : [];
                var held = Expand(row.GetProperty("held"), "h").Concat(Optional(row, "heldNamed", "n")).Concat(doubles).ToList(); var virtuals = Expand(row.GetProperty("virtual"), "v").Concat(Optional(row, "virtualComing", "c")).Concat(Optional(row, "virtualUndated", "u")).ToList();
                // « aired »: the day each listed episode aired.
                if (row.TryGetProperty("aired", out var aired))
                {
                    MediaItem On(MediaItem x) => aired.TryGetProperty($"S{x.ParentIndexNumber}E{x.IndexNumber}", out var day) ? x with { PremiereDate = DateTimeOffset.Parse(day.GetString()! + "T22:00:00Z", System.Globalization.CultureInfo.InvariantCulture) } : x;
                    held = held.Select(On).ToList(); virtuals = virtuals.Select(On).ToList();
                }
                var seasonal = Codes(AbsoluteNumbers.Seasonal(held, virtuals)); var unheld = Codes(AbsoluteNumbers.Unheld(virtuals, held));
                Assert(seasonal == Codes(Expand(row.GetProperty("seasonal"), "x")), $"{name}: seasonal {seasonal}");
                Assert(unheld == Codes(Expand(row.GetProperty("unheld"), "x")), $"{name}: unheld {unheld}");
            }
            foreach (var row in fixture.RootElement.GetProperty("renames").EnumerateArray())
            {
                var name = row.GetProperty("name").GetString();
                var held = row.GetProperty("held").EnumerateArray().Select(x =>
                {
                    var code = x[0].GetString()!; var season = Int(code[1..code.IndexOf('E')]); var span = code[(code.IndexOf('E') + 1)..].Split('-');
                    return new MediaItem { Id = code, Type = "Episode", ParentIndexNumber = season, IndexNumber = Int(span[0]), IndexNumberEnd = span.Length > 1 ? Int(span[1]) : null, Path = x[1].GetString(), Name = x.GetArrayLength() > 2 ? x[2].GetString()! : "" };
                }).ToList();
                var exists = row.GetProperty("exists").EnumerateArray().Select(x => x.GetString()!).ToHashSet();
                var renames = AbsoluteNumbers.Renames(row.GetProperty("placed").EnumerateArray().Select(x => x.GetString()!), held, Expand(row.GetProperty("virtual"), "v").Concat(Optional(row, "virtualUndated", "u")), exists.Contains);
                var expected = row.GetProperty("renames").EnumerateArray().Select(x => (x[0].GetString()!, x[1].GetString()!)).ToList();
                Assert(renames.SequenceEqual(expected), $"{name}: " + string.Join(" | ", renames));
            }
            // What Jellyfin wrote beside under the old names: the picture follows (dropped when the new one is there), the NFO goes.
            const string dir = @"C:\Media\Anime\Show\Season 04\";
            var beside = AbsoluteNumbers.Beside([(dir + "Show - S04E60.mkv", dir + "Show - S04E01.mkv"), (dir + "Show - S04E60.fr.srt", dir + "Show - S04E01.fr.srt"), (dir + "Show - S04E61.mkv", dir + "Show - S04E02.mkv")],
                new HashSet<string> { dir + "Show - S04E60.nfo", dir + "Show - S04E60-thumb.jpg", dir + "Show - S04E61-thumb.jpg", dir + "Show - S04E02-thumb.jpg" }.Contains);
            Assert(beside.Moves.SequenceEqual([(dir + "Show - S04E60-thumb.jpg", dir + "Show - S04E01-thumb.jpg")]), "Beside moves: " + string.Join(" | ", beside.Moves));
            Assert(beside.Deletes.SequenceEqual([dir + "Show - S04E60.nfo", dir + "Show - S04E61-thumb.jpg"]), "Beside deletes: " + string.Join(" | ", beside.Deletes));
            // The series holding a file now: the deepest folder, either separator, never a mere name prefix.
            (string, string)[] folders = [("a", @"M:\ANIME\Shingeki no Kyojin"), ("b", @"M:\ANIME\Shingeki no Kyojin (2013)"), ("c", "/media/anime")];
            Assert(AbsoluteNumbers.SeriesOf(@"M:\ANIME\Shingeki no Kyojin\Season 02\Shingeki no Kyojin - S02E26.mkv", folders) == "a", "SeriesOf a");
            Assert(AbsoluteNumbers.SeriesOf(@"M:/ANIME/Shingeki no Kyojin (2013)/Season 02/x.mkv", folders) == "b", "SeriesOf b");
            Assert(AbsoluteNumbers.SeriesOf(@"M:\ANIME\Other\x.mkv", folders) is null, "SeriesOf none");
            return Task.CompletedTask;
        });
        await Test("Épisodes en grille : colonnes, largeur, pastilles des saisons, cases des manquants, tuile gardée tant que sa clé ne change pas", () =>
        {
            Assert(EpisodeTiles.Columns(1180) == 4 && EpisodeTiles.Columns(800) == 3 && EpisodeTiles.Columns(600) == 2 && EpisodeTiles.Columns(200) == 1 && EpisodeTiles.Columns(9000) == EpisodeTiles.MaxColumns, "Columns");
            var width = EpisodeTiles.Width(1180);
            Assert(width == Math.Floor((1180 - 3 * EpisodeTiles.Gap) / 4) && width >= EpisodeTiles.MinWidth, $"Width {width}");
            Assert(EpisodeTiles.Width(0) >= 1, "Never a tile without width");
            EpisodePage Page(string label) => new(1, 0, 10, label, false);
            var fourteen = new[] { new EpisodePage(0, 0, 2, "Épisodes spéciaux") }.Concat(Enumerable.Range(1, 13).Select(n => new EpisodePage(n, 0, 2, $"Saison {n}"))).ToList();
            Assert(!EpisodeTiles.Pills([]) && !EpisodeTiles.Pills([Page("Saison 1")]) && EpisodeTiles.Pills([Page("Saison 1"), Page("Saison 2")]) && EpisodeTiles.Pills(fourteen), "Pills from 2 pages, however many");
            Assert(!EpisodeTiles.Compact(fourteen[..10]) && EpisodeTiles.Compact(fourteen[..11]) && EpisodeTiles.Compact(fourteen), "Cut to their numbers past 10 pages");
            Assert(EpisodeTiles.Short(fourteen[0], fourteen) == "SP" && EpisodeTiles.Short(fourteen[12], fourteen) == "12", "SP and the number");
            List<EpisodePage> sliced = [new(1, 0, 100, "Saison 1 · 1–100"), new(1, 100, 100, "Saison 1 · 101–200"), new(2, 0, 12, "Saison 2"), new(3, 0, 0, "Saison 3 · absente", true)];
            Assert(EpisodeTiles.Short(sliced[1], sliced) == "101–200" && EpisodeTiles.Short(sliced[2], sliced) == "2" && EpisodeTiles.Short(sliced[3], sliced) == "3", "One season cut in slices: its episodes; a season absent: its number");
            List<EpisodePage> twice = [.. sliced[..2], new(2, 0, 100, "Saison 2 · 1–100"), new(2, 100, 50, "Saison 2 · 101–150")];
            Assert(EpisodeTiles.Short(twice[3], twice) == "2 · 101–150", "Two seasons cut: the season before its episodes");
            MediaItem Seen(int season, int number, bool played) => new() { Id = $"{season}-{number}", Type = "Episode", ParentIndexNumber = season, IndexNumber = number, UserData = new() { Played = played } };
            List<MediaItem> watched = [Seen(1, 1, true), Seen(1, 2, true), Seen(2, 1, true), Seen(2, 2, false), Seen(3, 1, false)];
            var (one, two, three) = (new EpisodePage(1, 0, 2, "Saison 1"), new EpisodePage(2, 0, 2, "Saison 2"), new EpisodePage(3, 0, 1, "Saison 3"));
            Assert(EpisodeTiles.Watched(one, watched) && !EpisodeTiles.Watched(two, watched) && !EpisodeTiles.Watched(sliced[3], watched), "A season watched to its end");
            Assert(EpisodeTiles.Tip(one, watched) == ("Saison 1", "Vue") && EpisodeTiles.Tip(two, watched) == ("Saison 2", "1 vu sur 2") && EpisodeTiles.Tip(three, watched) == ("Saison 3", "1 épisode") && EpisodeTiles.Tip(sliced[3], watched) == ("Saison 3", "absente"), "The bubble: name and where you are");
            Assert(EpisodePages.SeasonCount(watched, 2) == (1, 2) && EpisodePages.SeasonCount(watched, 4) == (0, 0), "A season's counter counts its episodes");
            Assert(EpisodeTiles.Counter(2, 6) == "2 vus sur 6" && EpisodeTiles.Counter(0, 6) == "6 épisodes" && EpisodeTiles.Counter(0, 1) == "1 épisode" && EpisodeTiles.Counter(1, 6) == "1 vu sur 6" && EpisodeTiles.Counter(6, 6) == "Les 6 vus" && EpisodeTiles.Counter(1, 1) == "Vu", "The counter in French");
            var french = Lang.Culture;
            try { Lang.Use("en", System.Globalization.CultureInfo.GetCultureInfo("en-US")); Assert(EpisodeTiles.Counter(0, 24) == "24 episodes" && EpisodeTiles.Counter(0, 1) == "1 episode" && EpisodeTiles.Counter(2, 6) == "2 of 6 watched" && EpisodeTiles.Counter(6, 6) == "All 6 watched" && EpisodeTiles.Counter(1, 1) == "Watched", "The counter in English"); }
            finally { Lang.Use("fr", french); }
            Assert(EpisodeTiles.Heading(0, 12) == "Épisodes" && EpisodeTiles.Heading(3, 12) == "Épisodes  ·  12", "A single season's title: its number once the counter no longer says it");
            Assert(EpisodeTiles.PillSaid("Saison 3", true) == "Saison 3, à suivre" && EpisodeTiles.PillSaid("Saison 3", false) == "Saison 3", "The season to go on with, read aloud");
            // The counter keeps its widest words for the season: a click on it moves nothing beside it.
            var widest = EpisodeTiles.CounterWidth(24, (x, _) => x.Length);
            Assert(widest == "10 vus sur 24".Length && Enumerable.Range(0, 25).All(x => EpisodeTiles.Counter(x, 24).Length <= widest) && EpisodeTiles.CounterWidth(1, (x, _) => x.Length) == "1 épisode".Length, $"The counter's room: {widest}");
            // The line over the episodes: the seasons give way first (they scroll), then the list's words, never the counter.
            Assert(SeasonLine.Share(1191, 500, 180, 188) == (771, 180), "Room for all: what is left goes to the seasons");
            Assert(SeasonLine.Share(804, 700, 180, 188) == (384, 180), "960 px: the seasons scroll");
            Assert(SeasonLine.Share(804, 700, 260, 188) == (360, 204), "Then the list is cut, the seasons at their least");
            Assert(SeasonLine.Share(804, 150, 260, 188) == (304, 260), "A title alone needs less: the list stays whole");
            Assert(SeasonLine.Share(560, 700, 260, 188) == (200, 120), "Couch mode in a small window: the list keeps its status, the seasons the rest");
            Assert(SeasonLine.Share(804, 700, 0, 188) == (590, 0) && SeasonLine.Share(804, 700, 0, 0) == (804, 0) && SeasonLine.Share(100, 700, 260, 188) == (0, 120), "No list, nothing on the right, no room at all");
            Assert(EpisodeTiles.Pill(Page("Saison 2")) == ("Saison 2", null) && EpisodeTiles.Pill(Page("Saison 1 · absente")) == ("Saison 1", "absente"), "A pill and its note");
            Assert(EpisodeTiles.Number(new MediaItem { IndexNumber = 3 }) == "03" && EpisodeTiles.Number(new MediaItem { IndexNumber = 121 }) == "121" && EpisodeTiles.Number(new MediaItem()) == "", "Numbers");
            var today = new DateOnly(2026, 11, 12);
            MediaItem Virtual(int number, int days) => new() { Type = "Episode", LocationType = "Virtual", ParentIndexNumber = 1, IndexNumber = number, PremiereDate = new DateTimeOffset(today.AddDays(days).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero) };
            var missing = EpisodeTiles.GapLines(new ShelfLine(ShelfKind.Missing, [Virtual(3, -9), Virtual(4, -2)]), today);
            var later = EpisodeTiles.GapLines(new ShelfLine(ShelfKind.Later, [Virtual(6, 17), Virtual(7, 24)]), today);
            Assert(missing.First == "Pas dans ta bibliothèque" && char.IsUpper(missing.Second[0]) && later.First == "À venir" && char.IsUpper(later.Second[0]), $"{missing} {later}");
            var alone = Virtual(4, -300) with { Name = "Kizumonogatari -Koyomi Vamp-" };
            Assert(EpisodeShelf.Heading([alone]) == "É4 · Kizumonogatari -Koyomi Vamp-" && !EpisodeShelf.Opens([alone]), "A single missing episode: its name on the tile, nothing to open (the same episode twice otherwise)");
            Assert(EpisodeShelf.Heading([Virtual(3, -9), Virtual(4, -2)]) == "É3–4" && EpisodeShelf.Opens([Virtual(3, -9), Virtual(4, -2)]) && EpisodeShelf.Heading([Virtual(5, -2)]) == "É5", "A run opens; an unnamed episode keeps its code");
            Assert(EpisodeTiles.UpNext == "À SUIVRE", "Up next");
            Assert(EpisodeTiles.Tags(false, false).Count == 0, "No tag on an episode neither up next nor found");
            Assert(EpisodeTiles.Tags(true, false).SequenceEqual([TileTag.UpNext]), "Up next alone");
            Assert(EpisodeTiles.Tags(false, true).SequenceEqual([TileTag.Found]), "Found alone");
            Assert(EpisodeTiles.Tags(true, true).SequenceEqual([TileTag.UpNext, TileTag.Found]), "Both, up next first");
            Assert(EpisodeTiles.Text(TileTag.Found) == "TA RECHERCHE" && EpisodeTiles.FoundSaid == ", trouvé par ta recherche", "Found in French");
            // A tile kept when its page is drawn again: the same episode read again from Jellyfin keeps its key; what the
            // tile draws once changes it; its size and its copy on this PC (written again on the kept tile) do not.
            MediaItem Episode(long position = 0, bool played = false) => new()
            {
                Id = "e3", Type = "Episode", Name = "Le nom", IndexNumber = 3, ParentIndexNumber = 1, RunTimeTicks = TimeSpan.FromMinutes(24).Ticks, Overview = "Un résumé.",
                ImageTags = new() { ["Primary"] = "t1" }, UserData = new UserData { Played = played, PlaybackPositionTicks = position }
            };
            var key = EpisodeTiles.Key(Episode(), false, false, false);
            Assert(EpisodeTiles.Key(Episode(), false, false, false) == key, "The same episode read again: the same key");
            Assert(EpisodeTiles.Key(Episode() with { MediaSources = [new MediaSource { Id = "e3", Size = 1288490189 }] }, false, false, false) == key, "Its size known: the same key (its line is written again)");
            var begun = Episode(TimeSpan.FromMinutes(8).Ticks);
            Assert(EpisodeTiles.Progress(begun) == begun.Progress && EpisodeTiles.Progress(Episode(played: true)) == 1 && EpisodeTiles.Progress(Episode()) == 0, "Bar: where it stopped, whole once watched, none before");
            string[] others =
            [
                EpisodeTiles.Key(Episode(played: true), false, false, false), EpisodeTiles.Key(begun, false, false, false), EpisodeTiles.Key(Episode(TimeSpan.FromMinutes(9).Ticks), false, false, false),
                EpisodeTiles.Key(Episode(), true, false, false), EpisodeTiles.Key(Episode(), false, true, false), EpisodeTiles.Key(Episode(), false, false, true),
                EpisodeTiles.Key(Episode() with { Name = "Un autre nom" }, false, false, false), EpisodeTiles.Key(Episode() with { IndexNumber = 4 }, false, false, false),
                EpisodeTiles.Key(Episode() with { Overview = "Un autre résumé." }, false, false, false), EpisodeTiles.Key(Episode() with { ImageTags = new() { ["Primary"] = "t2" } }, false, false, false),
                EpisodeTiles.Key(Episode() with { Id = "e4" }, false, false, false)
            ];
            Assert(others.All(x => x != key) && others.Distinct().Count() == others.Length, "Watched, begun, further, up next, found, hidden, renamed, renumbered, another summary, another still, another episode: each its own key");
            try { Lang.Use("en", System.Globalization.CultureInfo.GetCultureInfo("en-US")); Assert(EpisodeTiles.Text(TileTag.Found) == "YOUR SEARCH" && EpisodeTiles.Text(TileTag.UpNext) == "UP NEXT" && EpisodeTiles.FoundSaid == ", found by your search", "Found in English"); }
            finally { Lang.Use("fr", french); }
            return Task.CompletedTask;
        });
        await Test("Pastilles des saisons : la pastille choisie s'ouvre en douceur, le numéro puis le nom, la rangée se replie (Windows et Mac)", () =>
        {
            Assert(PillRow.Enter(0) == 0 && Math.Abs(PillRow.Enter(1) - 1) < 1e-12 && PillRow.Enter(.3) > .7 && PillRow.Enter(2) == PillRow.Enter(1), "Exponential ease out, held at its ends");
            Assert(PillRow.Number(0) == 1 && PillRow.Number(.4) == 0 && PillRow.Name(.3) == 0 && PillRow.Name(1) == 1, "Number out over the first 40 %, name in from 30 %");
            for (var open = 0d; open <= 1; open += .05) Assert(PillRow.Number(open) == 0 || PillRow.Name(open) < .15, $"Never both readable at {open}");
            Assert(PillRow.Width(36, 100, 0) == 36 && PillRow.Width(36, 100, .5) == 68 && PillRow.Width(36, 100, 3) == 100, "From round to whole");
            var places = PillRow.Layout([100, 36, 36, 36], 36, 7, 8, 200);
            Assert(places[0] == (0, 0) && places[1] == (107, 0) && places[2] == (150, 0) && places[3] == (0, 44), $"Wraps past the room: {string.Join(" ", places)}");
            Assert(PillRow.Layout([300, 36], 36, 7, 8, 200) is [(0, 0), (0, 44)], "A pill wider than the room alone on its line");
            Assert(PillRow.Drawn(0, 100, 0, 100) == (0, 100) && PillRow.Drawn(0, 100, 300, 400) == (0, 100), "Over its pill or far from it: as it is");
            Assert(PillRow.Drawn(8, 104, 0, 100) == (0, 104), $"Rebounding over its pill: the whole pill, the outward part kept ({PillRow.Drawn(8, 104, 0, 100)})");
            var half = PillRow.Drawn(35, 135, 0, 100); var less = PillRow.Drawn(55, 155, 0, 100);
            Assert(half.Left > 0 && half.Left < 35 && half.Right == 135 && less == (55, 155), $"Two thirds over it: grows part of the way; under half: as it is ({half}, {less})");
            var opener = new PillRow.Opener(); opener.Put(0);
            Assert(opener.At(5) == 0 && !opener.Moving(5), "Put: still");
            opener.Go(1, 10);
            Assert(opener.Moving(10.1) && opener.At(10.1) is > .5 and < 1 && opener.At(10 + PillRow.Opening) == 1 && !opener.Moving(10.3), "Opens in 260 ms");
            opener.Go(0, 10.1); var from = opener.At(10.1);
            Assert(from > .5 && opener.At(10.1 + PillRow.Opening) == 0, $"Told again mid-way: from where it stands ({from})");
            return Task.CompletedTask;
        });
        await Test("Pastilles des saisons sur une ligne qui s'estompe : la saison choisie ramenée hors des fondus (Windows et Mac)", () =>
        {
            // A line of 700 that scrolls by up to 1,300, fades of 110.
            Assert(PillRow.Reveal(120, 260, 0, 700, 1300, 110) == 0, "Already clear: as it is");
            Assert(PillRow.Reveal(0, 140, 0, 700, 1300, 110) == 0, "At the start, no fade at the left: as it is");
            Assert(PillRow.Reveal(560, 700, 0, 700, 1300, 110) == 110, $"Under the right fade: just clear of it ({PillRow.Reveal(560, 700, 0, 700, 1300, 110)})");
            Assert(PillRow.Reveal(400, 520, 500, 700, 1300, 110) == 290, $"Gone left: clear of the left fade ({PillRow.Reveal(400, 520, 500, 700, 1300, 110)})");
            Assert(PillRow.Reveal(1850, 2000, 0, 700, 1300, 110) == 1300, "The last one: the line at its end, no fade there");
            Assert(PillRow.Reveal(1000, 1700, 0, 700, 1300, 110) == 890, "Wider than the room: by its start");
            Assert(PillRow.Reveal(500, 600, 0, 700, 0, 110) == 0, "A short series fits: never moves");
            return Task.CompletedTask;
        });
        await Test("Épisodes manquants et à venir : tous lus, même au-delà de 5 000 épisodes virtuels", async () =>
        {
            // As Jellyfin 12.1 sorts them (by air day, those without one first): 5,050 old missing episodes of a long series
            // filled the first 5,000, and the episodes coming of the others were never read.
            var today = new DateOnly(2026, 11, 11);
            string? Day(int? days) => days is { } d ? today.AddDays(d).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) + "T00:00:00.0000000Z" : null;
            var others = new List<(string Series, int Season, int Episode, int? Days)> { ("deux", 3, 1, null), ("deux", 1, 3, -9), ("deux", 2, 2, -2), ("deux", 2, 3, 2), ("deux", 2, 4, 9), ("anime", 1, 2, 0), ("anime", 1, 3, 7) };
            var virtuals = Enumerable.Range(0, 5050).Select(i => (Series: "long", Season: 2 + i / 101, Episode: 1 + i % 101, Days: (int?)(-4000 + i / 3))).Concat(others)
                .OrderBy(x => x.Days is null ? 0 : 1).ThenBy(x => x.Days).ThenBy(x => x.Series, StringComparer.Ordinal).ThenBy(x => x.Season).ThenBy(x => x.Episode)
                .Select(x => new { Id = $"{x.Series}-{x.Season}-{x.Episode}", Name = "x", Type = "Episode", LocationType = "Virtual", SeriesId = x.Series, ParentIndexNumber = x.Season, IndexNumber = x.Episode, PremiereDate = Day(x.Days) }).ToList();
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(request =>
            {
                var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri!.Query);
                var start = int.Parse(query["startIndex"] ?? "0", System.Globalization.CultureInfo.InvariantCulture); var limit = int.Parse(query["limit"] ?? "100000", System.Globalization.CultureInfo.InvariantCulture);
                return Task.FromResult(JsonResponse(new { Items = virtuals.Skip(start).Take(limit), TotalRecordCount = virtuals.Count }));
            }));
            var episodes = await client.VirtualEpisodesAsync();
            Assert(episodes.Count == 5057 && episodes.Select(x => x.Id).Distinct().Count() == 5057, $"Read: {episodes.Count}");
            var (missing, coming) = EpisodeCalendar.Read(episodes.Where(x => x.SeriesId == "deux"), today);
            Assert(missing.Select(EpisodeCalendar.Code).SequenceEqual(["S1 · É3", "S2 · É2"]) && coming.Select(EpisodeCalendar.Code).SequenceEqual(["S2 · É3", "S2 · É4"]), $"Missing {missing.Count}, coming {coming.Count}");
            Assert(EpisodeCalendar.Read(episodes.Where(x => x.SeriesId == "anime"), today).Coming.Count == 2, "The anime's coming episodes");
            Assert(EpisodeCalendar.Airing(episodes.Where(x => x.SeriesId == "deux"), new DateTimeOffset(2026, 11, 11, 12, 0, 0, TimeSpan.Zero)).Count == 4, "What « Suivre une série » sends of its air days");
        });
        await Test("TheTVDB : installée depuis le dépôt de Jellyfin, première source des noms des séries, ses images et les films coupés, épisodes manquants gardés", async () =>
        {
            // As Jellyfin 12.1 lists them: a server with Series in its settings, no Person; a series library listing its fetchers, one not.
            var configuration = System.Text.Json.Nodes.JsonNode.Parse("""
                {"ServerName":"x","MetadataOptions":[{"ItemType":"Series","DisabledMetadataFetchers":["Missing Episode Fetcher"],"DisabledImageFetchers":[]},
                 {"ItemType":"MusicVideo","DisabledMetadataFetchers":["The Open Movie Database"],"DisabledImageFetchers":[]}]}
                """)!.AsObject();
            var folders = System.Text.Json.Nodes.JsonNode.Parse("""
                [{"Name":"Séries","CollectionType":"tvshows","ItemId":"s1","LibraryOptions":{"TypeOptions":[{"Type":"Series","MetadataFetchers":["TheMovieDb"]},{"Type":"Episode","MetadataFetchers":["TheMovieDb"]}]}},
                 {"Name":"Animes","CollectionType":"tvshows","ItemId":"s2","LibraryOptions":{"TypeOptions":[]}},
                 {"Name":"Films","CollectionType":"movies","ItemId":"f1","LibraryOptions":{"TypeOptions":[{"Type":"Movie","MetadataFetchers":["TheMovieDb"]}]}}]
                """)!.AsArray();
            var repositories = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { ["Name"] = "Mira", ["Url"] = "https://github.com/sasou-web/Mira/releases/download/v0.8.5/jellyfin-manifest.json", ["Enabled"] = true });
            var plugins = new System.Text.Json.Nodes.JsonArray();
            var calls = new List<string>();
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(async request =>
            {
                var path = request.RequestUri!.PathAndQuery;
                calls.Add($"{request.Method} {path}");
                var body = request.Content is null ? null : System.Text.Json.Nodes.JsonNode.Parse(await request.Content.ReadAsStringAsync());
                if (path == "/Plugins") return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(plugins.ToJsonString(), Encoding.UTF8, "application/json") };
                if (path == "/Repositories" && request.Method == HttpMethod.Get) return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(repositories.ToJsonString(), Encoding.UTF8, "application/json") };
                if (path == "/Repositories") { repositories = body!.AsArray(); return new HttpResponseMessage(HttpStatusCode.NoContent); }
                if (path == "/System/Configuration" && request.Method == HttpMethod.Get) return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(configuration.ToJsonString(), Encoding.UTF8, "application/json") };
                if (path == "/System/Configuration") { configuration = body!.AsObject(); return new HttpResponseMessage(HttpStatusCode.NoContent); }
                if (path == "/Library/VirtualFolders") return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(folders.ToJsonString(), Encoding.UTF8, "application/json") };
                if (path == "/Library/VirtualFolders/LibraryOptions")
                {
                    folders.First(x => (string?)x!["ItemId"] == (string?)body!["Id"])!["LibraryOptions"] = body!["LibraryOptions"]!.DeepClone();
                    return new HttpResponseMessage(HttpStatusCode.NoContent);
                }
                if (path.StartsWith("/Packages/Installed/TheTVDB?", StringComparison.Ordinal))
                {
                    plugins.Add(new System.Text.Json.Nodes.JsonObject { ["Name"] = "TheTVDB", ["Version"] = "21.0.0.0", ["Id"] = "a677c0dafac54cde941a7134223f14c8", ["Status"] = "Restart" });
                    return new HttpResponseMessage(HttpStatusCode.NoContent);
                }
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }));
            Assert(await client.TvdbStateAsync() == TvdbExtension.State.Absent, "Absent");
            Assert(await client.InstallTvdbAsync(), "Installed");
            Assert(repositories.Count == 2 && (string?)repositories[1]!["Url"] == TvdbExtension.Repository, "Jellyfin's repository added, Mira's kept: " + repositories.ToJsonString());
            Assert(calls.Any(x => x == $"POST /Packages/Installed/TheTVDB?assemblyGuid={TvdbExtension.PluginId}&repositoryUrl={Uri.EscapeDataString(TvdbExtension.Repository)}"), "Install: " + string.Join(" | ", calls));
            Assert(await client.TvdbStateAsync() == TvdbExtension.State.Restart, "Waiting for a restart");
            static List<string> Names(System.Text.Json.Nodes.JsonNode? list) => list!.AsArray().Select(x => (string)x!).ToList();
            var options = configuration["MetadataOptions"]!.AsArray();
            foreach (var type in TvdbExtension.ItemTypes)
            {
                var entry = options.First(x => (string?)x!["ItemType"] == type)!;
                var named = TvdbExtension.SeriesTypes.Contains(type);
                Assert(Names(entry["DisabledMetadataFetchers"]).Contains("TheTVDB") != named && (!named || Names(entry["MetadataFetcherOrder"])[0] == "TheTVDB")
                    && Names(entry["DisabledImageFetchers"]).Contains("TheTVDB") && !Names(entry["DisabledMetadataFetchers"]).Contains("Missing Episode Fetcher"), $"{type}: {entry.ToJsonString()}");
            }
            Assert(configuration["ServerName"]!.GetValue<string>() == "x" && Names(options.First(x => (string?)x!["ItemType"] == "MusicVideo")!["DisabledMetadataFetchers"]).SequenceEqual(["The Open Movie Database"]), "Other settings kept");
            var series = folders[0]!["LibraryOptions"]!["TypeOptions"]!.AsArray();
            Assert(Names(series[0]!["MetadataFetchers"]).SequenceEqual(["TheTVDB", "TheMovieDb", "Missing Episode Fetcher"]) && Names(series[0]!["MetadataFetcherOrder"])[0] == "TheTVDB"
                && Names(series[1]!["MetadataFetchers"]).SequenceEqual(["TheTVDB", "TheMovieDb"]), "Series library: " + series.ToJsonString());
            Assert(folders[1]!["LibraryOptions"]!["TypeOptions"]!.AsArray().Count == 0 && Names(folders[2]!["LibraryOptions"]!["TypeOptions"]![0]!["MetadataFetchers"]).SequenceEqual(["TheMovieDb"]), "Other libraries untouched");
            // Again: nothing more to install, nothing to send.
            calls.Clear();
            Assert(await client.InstallTvdbAsync() && !calls.Any(x => x.StartsWith("POST", StringComparison.Ordinal)), "Again: " + string.Join(" | ", calls));
            plugins[0]!["Status"] = "Active";
            Assert(await client.TvdbStateAsync() == TvdbExtension.State.Active, "Active");
            Assert(TvdbExtension.Read(System.Text.Json.Nodes.JsonNode.Parse("""[{"Id":"a677c0da-fac5-4cde-941a-7134223f14c8","Status":"Disabled"}]""")!.AsArray()) == TvdbExtension.State.Off, "Disabled in Jellyfin");
            Assert(TvdbExtension.Privacy.Contains("TheTVDB", StringComparison.Ordinal), "Privacy");
        });
        await Test("Intro Skipper : catalogue de la bonne génération de Jellyfin ajouté (un des siens gardé), installée, analyse lancée", async () =>
        {
            Assert(IntroSkipperExtension.RepositoryFor("10.9.11") == IntroSkipperExtension.RepositoryBase + "10.9/manifest.json" && IntroSkipperExtension.RepositoryFor("10.11.11") == IntroSkipperExtension.RepositoryBase + "10.11/manifest.json"
                && IntroSkipperExtension.RepositoryFor("12.4.0") == IntroSkipperExtension.RepositoryBase + "12.0/manifest.json" && IntroSkipperExtension.RepositoryFor("12.1.0-beta2") == IntroSkipperExtension.RepositoryBase + "12.0/manifest.json"
                && IntroSkipperExtension.RepositoryFor("10.8.13") is null && IntroSkipperExtension.RepositoryFor(null) is null, "Catalog per Jellyfin version");
            Assert(IntroSkipperExtension.IsRepository("https://intro-skipper.org/manifest.json") && IntroSkipperExtension.IsRepository("https://raw.githubusercontent.com/intro-skipper/manifest/main/12.0/manifest.json")
                && IntroSkipperExtension.IsRepository("https://cdn.jsdelivr.net/gh/intro-skipper/manifest@main/12.0/manifest.json") && !IntroSkipperExtension.IsRepository("https://repo.jellyfin.org/files/plugin/manifest.json"), "Its catalogs recognized");
            var repositories = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { ["Name"] = "Jellyfin Stable", ["Url"] = TvdbExtension.Repository, ["Enabled"] = true });
            var plugins = new System.Text.Json.Nodes.JsonArray();
            var calls = new List<string>();
            var running = false;
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(async request =>
            {
                var path = request.RequestUri!.PathAndQuery;
                calls.Add($"{request.Method} {path}");
                var body = request.Content is null ? null : System.Text.Json.Nodes.JsonNode.Parse(await request.Content.ReadAsStringAsync());
                if (path == "/Plugins") return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(plugins.ToJsonString(), Encoding.UTF8, "application/json") };
                if (path == "/System/Info/Public") return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"Version":"12.4.0","Id":"x"}""", Encoding.UTF8, "application/json") };
                if (path == "/Repositories" && request.Method == HttpMethod.Get) return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(repositories.ToJsonString(), Encoding.UTF8, "application/json") };
                if (path == "/Repositories") { repositories = body!.AsArray(); return new HttpResponseMessage(HttpStatusCode.NoContent); }
                if (path.StartsWith("/Packages/Installed/Intro%20Skipper?", StringComparison.Ordinal))
                {
                    plugins.Add(new System.Text.Json.Nodes.JsonObject { ["Name"] = "Intro Skipper", ["Version"] = "12.0.8.0", ["Id"] = "c83d86bba1e04c35a113e2101cf4ee6b", ["Status"] = "Restart" });
                    return new HttpResponseMessage(HttpStatusCode.NoContent);
                }
                if (path == "/ScheduledTasks?isHidden=false")
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($$"""[{"Id":"t1","Key":"{{IntroSkipperExtension.AnalysisTask}}","State":"{{(running ? "Running" : "Idle")}}","CurrentProgressPercentage":{{(running ? "34" : "null")}}}]""", Encoding.UTF8, "application/json") };
                if (path == "/ScheduledTasks/Running/t1") { running = true; return new HttpResponseMessage(HttpStatusCode.NoContent); }
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }));
            Assert(await client.IntroSkipperStateAsync() == TvdbExtension.State.Absent, "Absent");
            Assert(await client.InstallIntroSkipperAsync(), "Installed");
            Assert(repositories.Count == 2 && (string?)repositories[1]!["Url"] == IntroSkipperExtension.RepositoryBase + "12.0/manifest.json" && (string?)repositories[0]!["Url"] == TvdbExtension.Repository, "Its 12.x catalog added, the others kept: " + repositories.ToJsonString());
            Assert(await client.IntroSkipperStateAsync() == TvdbExtension.State.Restart, "Waiting for a restart");
            calls.Clear();
            Assert(await client.InstallIntroSkipperAsync() && !calls.Any(x => x.StartsWith("POST", StringComparison.Ordinal)), "Again: nothing sent: " + string.Join(" | ", calls));
            plugins.Clear(); repositories[1]!["Url"] = "https://intro-skipper.org/manifest.json";
            Assert(await client.InstallIntroSkipperAsync() && repositories.Count == 2, "A catalog of its own already there: no second one");
            Assert(await client.IntroAnalysisProgressAsync() is null && await client.AnalyzeIntrosAsync() && await client.IntroAnalysisProgressAsync() is { } share && Math.Abs(share - 0.34) < 1e-9, "Analysis started, then its progress");
            Assert(IntroSkipperExtension.Read(System.Text.Json.Nodes.JsonNode.Parse("""[{"Id":"c83d86bb-a1e0-4c35-a113-e2101cf4ee6b","Status":"Active"}]""")!.AsArray()) == TvdbExtension.State.Active, "Active");
            Assert(IntroSkipperExtension.Privacy.Contains("GitHub", StringComparison.Ordinal), "Privacy");
        });
        await Test("TheTVDB, Intro Skipper : après « Activer », Jellyfin attendu jusqu’à ce qu’il réponde vraiment (son ping passe avant)", async () =>
        {
            // As 10.10 to 12.4 restart: nothing, then a ping « Healthy » while the rest says 503, then the plugin loaded.
            var restarted = DateTime.MaxValue; var asked = 0; var never = false;
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(request =>
            {
                var since = DateTime.UtcNow - restarted; var path = request.RequestUri!.AbsolutePath;
                if (path == "/System/Restart") { restarted = DateTime.UtcNow; return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent)); }
                if (path != "/Plugins") return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
                if (restarted < DateTime.MaxValue) asked++;
                if (since > TimeSpan.Zero && since < TimeSpan.FromSeconds(3)) throw new HttpRequestException("Connection refused");
                if (since > TimeSpan.Zero && since < TimeSpan.FromSeconds(5)) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
                var status = never || since < TimeSpan.Zero ? "Restart" : "Active";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($$"""[{"Id":"a677c0da-fac5-4cde-941a-7134223f14c8","Status":"{{status}}"},{"Id":"c83d86bb-a1e0-4c35-a113-e2101cf4ee6b","Status":"{{status}}"}]""", Encoding.UTF8, "application/json") });
            }));
            Assert(await client.TvdbStateAsync() == TvdbExtension.State.Restart, "Waiting for a restart");
            Assert(await client.RestartToLoadAsync(client.TvdbStateAsync, TimeSpan.FromSeconds(20)) && asked >= 3, $"Loaded, asked {asked} times through its 503s");
            Assert(await client.IntroSkipperStateAsync() == TvdbExtension.State.Active, "Intro Skipper read the same way");
            never = true;
            Assert(!await client.RestartToLoadAsync(client.IntroSkipperStateAsync, TimeSpan.FromSeconds(7)), "Never loaded: said so once the time is up");
        });
        await Test("TheTVDB : saisons nommées par l’extension chargée, un réglage déjà fait ou absent gardé", () =>
        {
            var settings = System.Text.Json.Nodes.JsonNode.Parse("""{"ImportSeasonName":false,"SubscriberPIN":""}""")!.AsObject();
            Assert(TvdbExtension.NameSeasons(settings) && (bool?)settings["ImportSeasonName"] == true && !TvdbExtension.NameSeasons(settings)
                && !TvdbExtension.NameSeasons(new System.Text.Json.Nodes.JsonObject()), settings.ToJsonString());
            var library = System.Text.Json.Nodes.JsonNode.Parse("""{"TypeOptions":[{"Type":"Episode","MetadataFetchers":["AniList","TheMovieDb","TheTVDB"],"MetadataFetcherOrder":["AniList","TheTVDB","TheMovieDb"]}]}""")!.AsObject();
            Assert(TvdbExtension.ForSeriesLibrary(library) && !TvdbExtension.ForSeriesLibrary(library)
                && library["TypeOptions"]![0]!["MetadataFetcherOrder"]!.AsArray().Select(x => (string)x!).SequenceEqual(["TheTVDB", "AniList", "TheMovieDb"]), "Moved first once: " + library.ToJsonString());
            return Task.CompletedTask;
        });
        await Test("Ordre TheTVDB : l’intégrale Monogatari dans l’ordre des romans, la diffusion gardée quand elle colle, rien de flou", () =>
        {
            static List<(int, int)> Seasons(params int[] counts) => counts.SelectMany((n, i) => Enumerable.Range(1, n).Select(e => (i + 1, e))).ToList();
            // matheousse's v3 (14 folders) against TheTVDB 102261 as the server PC's plugin read it on 2026-11-18.
            var files = Seasons(15, 3, 11, 4, 5, 4, 5, 4, 4, 6, 4, 12, 20, 6);
            var orders = new Dictionary<string, IReadOnlyCollection<(int Season, int Episode)>>
            {
                [""] = Seasons(15, 11, 26, 13, 7, 12, 5),
                ["dvd"] = Seasons(15, 11, 4, 6, 5, 4, 5, 4, 3, 4, 6),
                ["absolute"] = Seasons(83),
                ["alternate"] = [.. Seasons(16, 4, 11, 4, 6, 5, 5, 5, 4, 6, 4, 12, 21, 6, 1, 4, 5, 6), (0, 1), (0, 2)],
            };
            Assert(TvdbOrder.Best(files, orders) == "alternate", "Book Order");
            Assert(TvdbOrder.Best(Seasons(15, 11), orders) is null, "Fits the aired order: kept");
            Assert(TvdbOrder.Best(Seasons(83), orders) == "absolute" && TvdbOrder.Best([.. Seasons(83), (0, 3)], orders) == "absolute", "Numbered 1 to 83, a special aside");
            Assert(TvdbOrder.Best(Seasons(15, 11, 30), orders) is null, "In no order well enough: nothing");
            Assert(TvdbOrder.Best(files, new Dictionary<string, IReadOnlyCollection<(int Season, int Episode)>> { ["alternate"] = orders["alternate"] }) is null && TvdbOrder.Best([], orders) is null, "Aired order unknown, or no file: nothing");
            Assert(TvdbOrder.SeasonType("") == "official" && TvdbOrder.SeasonType("alternate") == "alternate", "TheTVDB's names");
            // Sixteen episodes numbered from the series' start (1085 to 1100), then the week's new one, which TheTVDB hasn't
            // numbered in that order yet: the order Mira chose stays, never the aired one for a week and back.
            static List<(int, int)> Run(int season, int from, int to) => Enumerable.Range(from, to - from + 1).Select(e => (season, e)).ToList();
            var piece = new Dictionary<string, IReadOnlyCollection<(int Season, int Episode)>> { [""] = [.. Run(1, 1, 61), .. Run(22, 1, 12)], ["absolute"] = Run(1, 1, 1100) };
            Assert(TvdbOrder.Best(Run(1, 1085, 1100), piece) == "absolute" && TvdbOrder.Best(Run(1, 1085, 1101), piece, "absolute") == "absolute", "A new episode not numbered yet");
            Assert(TvdbOrder.Best(Run(1, 1085, 1101), piece) is null, "Never chosen on that alone");
            // One the aired order has and the other lacks counts against it, and doesn't move the series by itself.
            Assert(TvdbOrder.Best([.. Run(1, 1085, 1100), (22, 12)], piece, "absolute") == "absolute", "One episode in sixteen");
            Assert(TvdbOrder.Best(Run(1, 1, 61), piece, "absolute") is null && TvdbOrder.Best([.. Run(1, 1099, 1100), .. Run(22, 1, 12)], piece, "absolute") is null
                && TvdbOrder.Best(Run(1, 1100, 1110), piece, "absolute") is null, "It fits no more: left");
            Assert(TvdbOrder.Best(files, orders, "alternate") == "alternate" && TvdbOrder.Best(files, orders, "dvd") == "alternate" && TvdbOrder.Best(files, orders, "regional") == "alternate", "The one that fits much better, or TheTVDB has no such order");
            return Task.CompletedTask;
        });
        await Test("Nouveaux épisodes : séries suivies, marque, lignes et « Et 2 autres séries », comme Mira web (tests/fixtures/new-episodes.json)", () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "new-episodes.json")));
            var root = fixture.RootElement;
            static DateTimeOffset Date(JsonElement x) => DateTimeOffset.Parse(x.GetString()!, System.Globalization.CultureInfo.InvariantCulture);
            var episodes = root.GetProperty("episodes").Deserialize<List<MediaItem>>(Json.Options)!;
            var series = root.GetProperty("series").Deserialize<List<MediaItem>>(Json.Options)!.ToDictionary(x => x.Id);
            Assert(NewEpisodes.Newest(episodes, null) == Date(root.GetProperty("newest")), "Newest: " + NewEpisodes.Newest(episodes, null));
            Assert(series.Values.Select(NewEpisodes.Follows).SequenceEqual([true, false, true]), "Follows");
            foreach (var row in root.GetProperty("cases").EnumerateArray())
            {
                // The episodes the last look listed, when the case gives them.
                var known = row.TryGetProperty("known", out var listed) ? listed.EnumerateArray().Select(x => x.GetString()!).ToList() : null;
                var (notices, more) = NewEpisodes.Pick(episodes, series, Date(row.GetProperty("seen")), known);
                var got = string.Join(" | ", notices.Select(x => $"{x.SeriesId} {x.Title} {x.Text} {x.Episode.Id} {x.Count}"));
                var wanted = string.Join(" | ", row.GetProperty("notices").EnumerateArray().Select(x =>
                    $"{x.GetProperty("seriesId").GetString()} {x.GetProperty("title").GetString()} {x.GetProperty("text").GetString()} {x.GetProperty("episode").GetString()} {x.GetProperty("count").GetInt32()}"));
                Assert(got == wanted && more == row.GetProperty("more").GetString(), $"{row.GetProperty("seen")}: {got} ; {more}");
            }
            foreach (var row in root.GetProperty("texts").EnumerateArray())
            {
                var text = NewEpisodes.Text(row.GetProperty("episodes").Deserialize<List<MediaItem>>(Json.Options)!);
                Assert(text == row.GetProperty("text").GetString(), text);
            }
            var seen = DateTimeOffset.Parse("2026-10-14T12:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
            (List<NewEpisodes.Notice> Notices, string? More) Make(int count)
            {
                var many = Enumerable.Range(0, count).Select(i => new MediaItem { Id = "e" + i, Type = "Episode", SeriesId = "s" + i, Name = "x", DateCreated = seen.AddMinutes(i + 1) }).ToList();
                return NewEpisodes.Pick(many, many.ToDictionary(x => x.SeriesId!, x => new MediaItem { Id = x.SeriesId!, Type = "Series", Name = "Série " + x.SeriesId, UserData = new() { IsFavorite = true } }), seen);
            }
            var five = Make(root.GetProperty("many").GetProperty("series").GetInt32());
            Assert(five.Notices.Select(x => x.SeriesId).SequenceEqual(root.GetProperty("many").GetProperty("notices").EnumerateArray().Select(x => x.GetString()))
                && five.More == root.GetProperty("many").GetProperty("more").GetString(), $"{string.Join(",", five.Notices.Select(x => x.SeriesId))} {five.More}");
            Assert(Make(4).More == root.GetProperty("four").GetProperty("more").GetString() && Make(3).More is null, "Four, three");
            return Task.CompletedTask;
        });
        await Test("En ce moment sur Jellyfin : qui regarde quoi, tel quel ou converti, sur quel matériel et pourquoi ; « Arrêter »", async () =>
        {
            // As Jellyfin 12.1 lists its sessions (Mira web converting a WebM, cut down), plus a friend on Tailscale playing
            // the file as it is, this PC, and a session that plays nothing.
            var sessions = """
                [{"Id":"s-phone","UserName":"mira","Client":"Mira","DeviceName":"iPhone","DeviceId":"phone-1","RemoteEndPoint":"192.168.1.20","SupportsRemoteControl":true,
                  "PlayState":{"PositionTicks":30058340,"IsPaused":false,"PlayMethod":"Transcode"},
                  "TranscodingInfo":{"AudioCodec":"opus","VideoCodec":"vp9","IsVideoDirect":false,"IsAudioDirect":false,"Bitrate":1552384,"HardwareAccelerationType":"none","TranscodeReasons":["ContainerNotSupported","VideoCodecNotSupported","AudioCodecNotSupported"]},
                  "NowPlayingItem":{"Name":"Signes Test (2022)","Type":"Movie","RunTimeTicks":450230000}},
                 {"Id":"s-friend","UserName":"Léa","Client":"Jellyfin Web","DeviceName":"Firefox","DeviceId":"friend","RemoteEndPoint":"100.101.5.7","SupportsRemoteControl":false,
                  "PlayState":{"PositionTicks":37230000000,"IsPaused":true,"PlayMethod":"DirectPlay"},
                  "NowPlayingItem":{"Name":"Le départ","Type":"Episode","SeriesName":"Courte HLS","ParentIndexNumber":1,"IndexNumber":2,"RunTimeTicks":48000000000}},
                 {"Id":"s-pc","UserName":"mira","Client":"Mira","DeviceName":"Windows","DeviceId":"device-1","RemoteEndPoint":"127.0.0.1","SupportsRemoteControl":true,
                  "PlayState":{"PositionTicks":0,"PlayMethod":"Transcode"},
                  "TranscodingInfo":{"AudioCodec":"aac","VideoCodec":"h264","IsVideoDirect":true,"IsAudioDirect":false,"HardwareAccelerationType":"nvenc","TranscodeReasons":["AudioCodecNotSupported","Bogus"]},
                  "NowPlayingItem":{"Name":"Aube Test (2021)","Type":"Movie","RunTimeTicks":400230000}},
                 {"Id":"s-idle","UserName":"mira","Client":"Mira","DeviceName":"iPad","DeviceId":"ipad"}]
                """;
            string? stopped = null; var refuse = false;
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device-1"), new Handler(request =>
            {
                var path = request.RequestUri!.PathAndQuery;
                if (path == "/Sessions?activeWithinSeconds=960") return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(sessions, Encoding.UTF8, "application/json") });
                if (path.StartsWith("/Sessions/", StringComparison.Ordinal) && path.EndsWith("/Playing/Stop", StringComparison.Ordinal) && request.Method == HttpMethod.Post)
                { if (refuse) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden)); stopped = path; return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent)); }
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }));
            var viewers = await client.ViewersAsync();
            Assert(viewers.Count == 3 && viewers.Select(x => x.SessionId).SequenceEqual(["s-phone", "s-friend", "s-pc"]), "Playing only: " + string.Join(",", viewers.Select(x => x.SessionId)));
            var (phone, friend, pc) = (viewers[0], viewers[1], viewers[2]);
            Assert(Viewers.Who(phone) == "mira · iPhone · réseau de la maison" && Viewers.Who(friend) == "Léa · Firefox · Tailscale" && Viewers.Who(pc) == "ce PC", $"{Viewers.Who(phone)} | {Viewers.Who(friend)} | {Viewers.Who(pc)}");
            Assert(Viewers.What(phone) == "Signes Test (2022) — 0:03 / 0:45" && Viewers.What(friend) == "Courte HLS · S1 É2 · Le départ — 1:02:03 / 1:20:00, en pause", $"{Viewers.What(phone)} | {Viewers.What(friend)}");
            Assert(Viewers.How(phone) == ("Conversion : image en VP9, son en Opus, par le processeur · 1,6 Mb/s", "Pourquoi : format du fichier, codec vidéo, codec audio"), Viewers.How(phone).ToString());
            Assert(Viewers.How(friend) == ("Lecture directe : le fichier tel quel", null) && Viewers.How(pc) == ("Conversion : image copiée, son en AAC", "Pourquoi : codec audio, Bogus"), $"{Viewers.How(friend)} | {Viewers.How(pc)}");
            Assert(Viewers.How(phone with { Conversion = phone.Conversion! with { Hardware = "qsv" } }).How.EndsWith("par la carte graphique (Intel) · 1,6 Mb/s", StringComparison.Ordinal), "On the card");
            Assert(phone.CanStop && !friend.CanStop && await client.StopViewerAsync("s-phone") && stopped == "/Sessions/s-phone/Playing/Stop", "Stop: " + stopped);
            refuse = true;
            Assert(!await client.StopViewerAsync("s-friend"), "Refused");
        });
        await Test("En ce moment sur Jellyfin : écrit comme Mira web (tests/fixtures/viewers.json)", () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "viewers.json")));
            var root = fixture.RootElement;
            var viewers = Viewers.Parse(root.GetProperty("sessions"), root.GetProperty("ownDevice").GetString()!);
            var expected = root.GetProperty("viewers").EnumerateArray().ToList();
            Assert(viewers.Select(x => x.SessionId).SequenceEqual(expected.Select(x => x.GetProperty("id").GetString())), "Sessions: " + string.Join(",", viewers.Select(x => x.SessionId)));
            static string? Text(JsonElement value) => value.ValueKind == JsonValueKind.Null ? null : value.GetString();
            foreach (var (viewer, e) in viewers.Zip(expected))
            {
                var (how, why) = Viewers.How(viewer);
                Assert(Viewers.Who(viewer) == Text(e.GetProperty("who")), $"{viewer.SessionId}: « {Viewers.Who(viewer)} »");
                Assert(Viewers.What(viewer) == Text(e.GetProperty("what")), $"{viewer.SessionId}: « {Viewers.What(viewer)} »");
                Assert(how == Text(e.GetProperty("how")) && why == Text(e.GetProperty("why")), $"{viewer.SessionId}: « {how} », « {why} »");
                Assert(viewer.CanStop == e.GetProperty("canStop").GetBoolean(), $"{viewer.SessionId}: CanStop");
            }
            foreach (var row in root.GetProperty("places").EnumerateArray())
                Assert(Viewers.Place(Text(row[0])) == Text(row[1]), $"Place of {row[0]}: « {Viewers.Place(Text(row[0]))} »");
            foreach (var row in root.GetProperty("clocks").EnumerateArray())
                Assert(Viewers.Clock(row[0].GetDouble()) == row[1].GetString(), $"Clock of {row[0]}: {Viewers.Clock(row[0].GetDouble())}");
            return Task.CompletedTask;
        });
        await Test("Lecture impossible : les rapports de Mira web lus dans les journaux de Jellyfin, comme Mira web les écrit (tests/fixtures/failure.json)", async () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "failure.json")));
            var root = fixture.RootElement;
            foreach (var row in root.GetProperty("reasons").EnumerateArray())
                Assert(Viewers.Reason(row[0].GetString()!) == row[1].GetString(), $"{row[0]}: {Viewers.Reason(row[0].GetString()!)}");
            foreach (var row in root.GetProperty("files").EnumerateArray())
                Assert(PlaybackFailures.IsMira(row[0].GetString()) == row[1].GetBoolean(), "File: " + row[0].GetString());
            var report = root.GetProperty("report");
            var document = JsonSerializer.Serialize(report.GetProperty("document"), new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
            var failure = PlaybackFailures.Parse(document) ?? throw new Exception("Not read: " + document);
            Assert(PlaybackFailures.Heading(failure) == report.GetProperty("heading").GetString(), PlaybackFailures.Heading(failure));
            var at = failure.At.ToOffset(TimeSpan.Parse(report.GetProperty("offset").GetString()!.TrimStart('+'), System.Globalization.CultureInfo.InvariantCulture));
            var copy = PlaybackFailures.Text(failure, at);
            Assert(copy == report.GetProperty("copy").GetString() + "\nDétail technique :\n" + document + "\n", copy);
            static DateTimeOffset Time(JsonElement e) => DateTimeOffset.Parse(e.GetString()!, System.Globalization.CultureInfo.InvariantCulture);
            foreach (var row in root.GetProperty("when").EnumerateArray())
            {
                var when = PlaybackFailures.When(Time(row[0]), Time(row[1]));
                Assert(when == row[2].GetString(), $"{row[0]}: {when}");
            }
            Assert(PlaybackFailures.Parse("""{"mira":"autre","at":"2026-10-15T19:03:00Z"}""") is null && PlaybackFailures.Parse("pas du JSON") is null
                && PlaybackFailures.Parse("""{"mira":"lecture-impossible"}""") is null && PlaybackFailures.Parse("[1]") is null, "Not a report");
            // From Jellyfin (12.1's System/Logs): Mira's reports only, the latest first, one deleted meanwhile or too large
            // skipped; none for an account that may not read the logs.
            var refuse = false; var read = new List<string>();
            var logs = """
                [{"DateCreated":"2026-10-15T12:46:41Z","DateModified":"2026-10-15T12:46:41Z","Size":2100,"Name":"upload_Mira_0.7.8_20261015124641_a1.log"},
                 {"DateCreated":"2026-10-15T00:00:00Z","DateModified":"2026-10-15T12:59:00Z","Size":90000,"Name":"log_20261015.log"},
                 {"DateCreated":"2026-10-15T12:56:46Z","DateModified":"2026-10-15T12:56:46Z","Size":2100,"Name":"upload_Mira_0.7.8_20261015125646_b2.log"},
                 {"DateCreated":"2026-10-15T12:50:00Z","DateModified":"2026-10-15T12:50:00Z","Size":2100,"Name":"upload_Mira_0.7.8_20261015125000_gone.log"},
                 {"DateCreated":"2026-10-15T12:40:00Z","DateModified":"2026-10-15T12:40:00Z","Size":900000,"Name":"upload_Mira_0.7.8_20261015124000_big.log"},
                 {"DateCreated":"2026-10-15T12:30:00Z","DateModified":"2026-10-15T12:30:00Z","Size":40,"Name":"upload_Mira_0.7.8_20261015123000_c3.log"}]
                """;
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device-1"), new Handler(request =>
            {
                var path = request.RequestUri!.PathAndQuery;
                if (refuse) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden));
                if (path == "/System/Logs") return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(logs, Encoding.UTF8, "application/json") });
                if (!path.StartsWith("/System/Logs/Log?name=", StringComparison.Ordinal)) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
                var name = Uri.UnescapeDataString(path["/System/Logs/Log?name=".Length..]); read.Add(name);
                if (name.Contains("gone", StringComparison.Ordinal)) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
                var text = name.Contains("_b2", StringComparison.Ordinal) ? document.Replace("Le départ", "Le retour", StringComparison.Ordinal)
                    : name.Contains("_a1", StringComparison.Ordinal) ? document : """{"autre":true}""";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8, "text/plain") });
            }));
            var found = await client.PlaybackFailuresAsync() ?? throw new Exception("No reports");
            Assert(string.Join(" | ", found.Select(x => x.Title)) == "Courte Web · S1 · É2 · Le retour | Courte Web · S1 · É2 · Le départ", string.Join(" | ", found.Select(x => x.Title)));
            Assert(string.Join(",", read) == "upload_Mira_0.7.8_20261015125646_b2.log,upload_Mira_0.7.8_20261015125000_gone.log,upload_Mira_0.7.8_20261015124641_a1.log,upload_Mira_0.7.8_20261015123000_c3.log", "Read: " + string.Join(",", read));
            refuse = true;
            Assert(await client.PlaybackFailuresAsync() is null, "Not an administrator");
        });
        await Test("Carte graphique : NVIDIA, puis Intel, puis AMD ; un adaptateur sans fabricant connu n’en propose aucune", () =>
        {
            var cards = GpuEncoding.Candidates(["Microsoft Basic Display Adapter", "AMD Radeon RX 6600", "Intel(R) UHD Graphics 770", null, " ", "NVIDIA GeForce RTX 3060", "NVIDIA GeForce GT 710", "Parsec Virtual Display Adapter"]);
            Assert(string.Join(" | ", cards.Select(x => $"{x.Kind}={x.Name}")) == "nvenc=NVIDIA GeForce RTX 3060 | qsv=Intel(R) UHD Graphics 770 | amf=AMD Radeon RX 6600", string.Join(" | ", cards));
            Assert(GpuEncoding.Candidates(["Advanced Micro Devices, Inc. Radeon"]).Single().Kind == "amf" && GpuEncoding.Candidates(["Microsoft Remote Display Adapter"]).Count == 0, "Makers");
            Assert(GpuEncoding.Maker("qsv") == "Intel" && GpuEncoding.Maker("vaapi") == "vaapi", "Maker");
            return Task.CompletedTask;
        });
        await Test("Carte graphique : chaque carte essayée sur une conversion, la première qui marche gardée, sinon le réglage de Jellyfin remis", async () =>
        {
            // As Jellyfin 12.1 gives its encoding settings (System/Configuration/encoding), cut down.
            var encoding = System.Text.Json.Nodes.JsonNode.Parse("""{"HardwareAccelerationType":"none","EnableHardwareEncoding":false,"HardwareDecodingCodecs":["h264","vc1"],"H264Crf":23}""")!.AsObject();
            var original = encoding.DeepClone();
            var working = new HashSet<string>(); var tried = new List<string>(); var stopped = 0; var titles = true; var refuse = false;
            string? streamed = null;
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device-1"), new Handler(async request =>
            {
                var path = request.RequestUri!.PathAndQuery;
                if (path == "/System/Configuration/encoding")
                {
                    if (refuse) return new HttpResponseMessage(HttpStatusCode.Forbidden);
                    if (request.Method == HttpMethod.Get) return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(encoding.ToJsonString(), Encoding.UTF8, "application/json") };
                    encoding = System.Text.Json.Nodes.JsonNode.Parse(await request.Content!.ReadAsStringAsync())!.AsObject();
                    return new HttpResponseMessage(HttpStatusCode.NoContent);
                }
                if (path.StartsWith("/Items?userId=user-1&recursive=true&includeItemTypes=Movie,Episode", StringComparison.Ordinal))
                    return JsonResponse(new { Items = titles ? new object[] { new { Id = "vp9", MediaStreams = new[] { new { Type = "Video", Codec = "vp9" } } }, new { Id = "h264", MediaStreams = new[] { new { Type = "Audio", Codec = "aac" }, new { Type = "Video", Codec = "h264" } } } } : [] });
                if (path.StartsWith("/Videos/", StringComparison.Ordinal) && request.Method == HttpMethod.Get)
                {
                    streamed = path; var kind = (string)encoding["HardwareAccelerationType"]!; tried.Add(kind);
                    if (!working.Contains(kind)) return new HttpResponseMessage(HttpStatusCode.InternalServerError);
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[300 * 1024]) };
                }
                if (path.StartsWith("/Videos/ActiveEncodings?deviceId=device-1&playSessionId=", StringComparison.Ordinal) && request.Method == HttpMethod.Delete) { stopped++; return new HttpResponseMessage(HttpStatusCode.NoContent); }
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }));
            var cards = GpuEncoding.Candidates(["Intel(R) UHD Graphics", "NVIDIA GeForce GTX 1050"]);
            Assert(await client.HardwareAccelerationAsync() == "none", "Read");
            working.Add("qsv");
            var (outcome, card) = await GpuEncoding.EnableAsync(client, cards, TimeSpan.FromSeconds(5));
            Assert(outcome == GpuOutcome.Done && card?.Kind == "qsv" && string.Join(",", tried) == "nvenc,qsv" && stopped == 2, $"{outcome} {card} {string.Join(",", tried)} {stopped}");
            Assert(streamed!.StartsWith("/Videos/h264/stream.ts?static=false&videoCodec=h264&", StringComparison.Ordinal) && streamed.Contains("allowVideoStreamCopy=false") && streamed.Contains("deviceId=device-1"), "H.264 title, converted: " + streamed);
            var expected = original.DeepClone(); expected["HardwareAccelerationType"] = "qsv"; expected["EnableHardwareEncoding"] = true;
            Assert(System.Text.Json.Nodes.JsonNode.DeepEquals(encoding, expected), "Other settings changed: " + encoding.ToJsonString());
            // No card converts: Jellyfin is put back as it was, its other settings untouched.
            Assert(await client.SetHardwareAccelerationAsync("none") && (string?)encoding["HardwareAccelerationType"] == "none", "Back to the processor");
            working.Clear(); tried.Clear(); encoding["EnableHardwareEncoding"] = false;
            Assert(await GpuEncoding.EnableAsync(client, cards, TimeSpan.FromSeconds(5)) is (GpuOutcome.Failed, null) && tried.Count == 2, "Failed: " + string.Join(",", tried));
            Assert(System.Text.Json.Nodes.JsonNode.DeepEquals(encoding["HardwareAccelerationType"], "none"), "Put back: " + encoding.ToJsonString());
            titles = false;
            Assert(await GpuEncoding.EnableAsync(client, cards, TimeSpan.FromSeconds(5)) is (GpuOutcome.NothingToTry, null) && (string?)encoding["HardwareAccelerationType"] == "none", "Nothing to try");
            refuse = true;
            Assert(await GpuEncoding.EnableAsync(client, cards, TimeSpan.FromSeconds(5)) is (GpuOutcome.Refused, null) && await client.HardwareAccelerationAsync() is null, "Refused");
        });
        await Test("Carte graphique revérifiée : essayée après une mise à jour de Jellyfin ou d’un pilote, jamais pendant une lecture, processeur après deux échecs", async () =>
        {
            const string nvidia = "NVIDIA GeForce RTX 3060 32.0.15.6094", intel = "Intel(R) UHD Graphics 770 31.0.101.4502";
            var before = GpuRecheck.Fingerprint("12.1.0", [nvidia, intel, " ", nvidia]) ?? "";
            Assert(before == $"12.1.0 | {intel} | {nvidia}" && GpuRecheck.Fingerprint("12.1.0", [intel, nvidia]) == before, "Fingerprint: " + before);
            Assert(GpuRecheck.Fingerprint(null, [nvidia]) is null && GpuRecheck.Fingerprint(" ", [nvidia]) is null && GpuRecheck.Fingerprint("12.1.0", []) is null, "Unknown: nothing judged");
            var newDriver = GpuRecheck.Fingerprint("12.1.0", ["NVIDIA GeForce RTX 3060 32.0.15.7000", intel]); var newJellyfin = GpuRecheck.Fingerprint("12.2.0", [nvidia, intel]);
            Assert(newDriver != before && newJellyfin != before, "A driver or Jellyfin changed");
            var steps = new[]
            {
                GpuRecheck.Decide("nvenc", before, before, false), GpuRecheck.Decide("nvenc", newDriver, before, false), GpuRecheck.Decide("nvenc", newJellyfin, before, true),
                GpuRecheck.Decide("none", newDriver, before, false), GpuRecheck.Decide(null, newDriver, before, false), GpuRecheck.Decide("qsv", null, before, false),
                GpuRecheck.Decide("amf", before, "", false),
            };
            Assert(steps.SequenceEqual([GpuRecheck.Step.Nothing, GpuRecheck.Step.Try, GpuRecheck.Step.Wait, GpuRecheck.Step.Nothing, GpuRecheck.Step.Nothing, GpuRecheck.Step.Nothing, GpuRecheck.Step.Try]),
                "Steps: " + string.Join(", ", steps));
            // A first failure is tried again at the next look; the second puts Jellyfin back on the processor. Nothing to
            // convert judges nothing: the card stays.
            Assert(GpuRecheck.After(false, 0) == (GpuRecheck.Verdict.TryAgain, 1) && GpuRecheck.After(false, 1) == (GpuRecheck.Verdict.Processor, 0)
                && GpuRecheck.After(true, 1) == (GpuRecheck.Verdict.Kept, 0) && GpuRecheck.After(null, 1) == (GpuRecheck.Verdict.Kept, 0), "After a try");
            var notice = GpuRecheck.Notice("nvenc");
            Assert(notice.Contains("(NVIDIA)", StringComparison.Ordinal) && notice.Contains("processeur", StringComparison.Ordinal) && notice.Contains("Convertir avec la carte graphique", StringComparison.Ordinal), notice);
            Assert(GpuRecheck.FirstLook < GpuRecheck.Retry && GpuRecheck.FailuresBeforeProcessor == 2, "Timing");
            // On the processor: tried by Mira itself once per Jellyfin and drivers, never while watching, never once the person went back.
            Assert(GpuRecheck.TriesFirst(false, 1, before, "", false) && !GpuRecheck.TriesFirst(false, 1, before, before, false) && GpuRecheck.TriesFirst(false, 1, newDriver, before, false)
                && !GpuRecheck.TriesFirst(false, 1, before, "", true) && !GpuRecheck.TriesFirst(true, 1, before, "", false) && !GpuRecheck.TriesFirst(false, 0, before, "", false)
                && !GpuRecheck.TriesFirst(false, 1, null, "", false) && GpuRecheck.TurnedOn("Intel(R) UHD Graphics").Contains("Intel(R) UHD Graphics", StringComparison.Ordinal), "Tried by itself");
            // Jellyfin's version, as 12.1 gives it, camelCase while it starts.
            var info = """{"LocalAddress":"http://127.0.0.1:8096","ServerName":"vm","Version":"12.1.0","Id":"5c63"}""";
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device-1"), new Handler(request =>
                Task.FromResult(request.RequestUri!.PathAndQuery == "/System/Info/Public" ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(info, Encoding.UTF8, "application/json") } : new HttpResponseMessage(HttpStatusCode.NotFound))));
            Assert(await client.ServerVersionAsync() == "12.1.0", "Version");
            info = """{"serverName":"vm","version":"12.1.1"}""";
            Assert(await client.ServerVersionAsync() == "12.1.1", "camelCase");
            info = """{"ServerName":"vm"}""";
            Assert(await client.ServerVersionAsync() is null, "Unsaid");
        });
        await Test("Sur ce PC : un titre gardé dont le fichier ou le disque n’est plus là le dit, au lieu d’accuser Jellyfin", () =>
        {
            var root = Path.Combine(testRoot, "offline-gone"); var connection = new Connection("http://nas:8096/", "user-1", "Alice", "token", "device-1");
            var source = new MediaSource { Id = "src", Container = "mkv", Size = 3 }; var film = new MediaItem { Id = "film", Name = "Dune", Type = "Movie", MediaSources = [source] };
            var copy = OfflineCopies.Plan(root, connection, film, source, DateTimeOffset.UnixEpoch);
            Assert(OfflineCopies.Missing(copy) is null, "Still to come: nothing is missing");
            File.WriteAllBytes(copy.VideoPath, [1, 2, 3]); copy = copy with { Complete = true };
            Assert(OfflineCopies.Missing(copy) is null, "There");
            File.Delete(copy.VideoPath);
            Assert(OfflineCopies.Missing(copy) is { } gone && gone.Contains("n’est plus là") && !gone.Contains("disque"), "Its file deleted: " + OfflineCopies.Missing(copy));
            Directory.Delete(copy.Folder, true);
            Assert(OfflineCopies.Missing(copy) is { } unplugged && unplugged.Contains("rebranche"), "Its folder out of sight, a drive unplugged: " + OfflineCopies.Missing(copy));
            return Task.CompletedTask;
        });
        await Test("Sur ce PC : un film gardé, repris là où il s’est coupé, avec ses sous-titres ; par compte, dans l’ordre, épisode suivant sans Jellyfin", async () =>
        {
            var root = Path.Combine(testRoot, "offline"); var other = Path.Combine(testRoot, "offline-usb");
            var connection = new Connection("http://nas:8096/", "user-1", "Alice", "token", "device-1");
            var video = Enumerable.Range(0, 300_000).Select(x => (byte)(x % 251)).ToArray();
            var ranges = new List<string>(); var cut = true; var ignoreRange = false; var refuse = false; var account = HttpStatusCode.OK; var slowSubtitle = false; var served = video; var downFromStart = false;
            using var client = new JellyfinClient(connection, new Handler(request =>
            {
                var path = request.RequestUri!.PathAndQuery;
                if (path == "/Users/Me" && refuse) return Task.FromResult(new HttpResponseMessage(account) { Content = new StringContent("{}", Encoding.UTF8, "application/json") });
                if (path == "/Items/film/Download")
                {
                    if (refuse) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden));
                    var from = ignoreRange ? 0 : request.Headers.Range?.Ranges.Single().From ?? 0; ranges.Add(request.Headers.Range?.ToString() ?? "");
                    if (downFromStart && from == 0) return Task.FromException<HttpResponseMessage>(new HttpRequestException("Connection lost"));
                    // The first answer stops halfway: the connection was cut.
                    var body = served[(int)from..(cut ? 150_000 : served.Length)];
                    var response = new HttpResponseMessage(from > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
                    response.Content.Headers.ContentLength = served.Length - from;
                    if (from > 0) response.Content.Headers.ContentRange = new System.Net.Http.Headers.ContentRangeHeaderValue(from, served.Length - 1, served.Length);
                    return Task.FromResult(response);
                }
                // The title as Jellyfin describes it now: its file replaced by a better version, with an English subtitle beside it.
                if (path == "/Items/film?userId=user-1")
                {
                    var json = $$"""{"Id":"film","Name":"Dune","Type":"Movie","MediaSources":[{"Id":"src","Container":"mkv","Size":{{served.Length}},"MediaStreams":[{"Index":4,"Type":"Subtitle","Codec":"subrip","IsExternal":true,"Language":"eng","DisplayTitle":"English"}]}]}""";
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
                }
                if (path == "/Videos/film/src/Subtitles/4/0/Stream.srt") return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("1\n00:00:01,000 --> 00:00:02,000\nHello\n") });
                // Jellyfin not answering within the client's 12 s: HttpClient's TaskCanceledException.
                if (path == "/Videos/film/src/Subtitles/2/0/Stream.srt" && slowSubtitle) return Task.FromException<HttpResponseMessage>(new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout of 12 seconds elapsing."));
                if (path == "/Videos/film/src/Subtitles/2/0/Stream.srt") return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("1\n00:00:01,000 --> 00:00:02,000\nBonjour\n") });
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }));
            var source = new MediaSource { Id = "src", Container = "mkv", Path = @"D:\Films\Dune (2021)\Dune.MKV", Size = video.Length, MediaStreams = [new() { Index = 2, Type = "Subtitle", Codec = "subrip", IsExternal = true, Language = "fre", DisplayTitle = "Français" }, new() { Index = 3, Type = "Subtitle", Codec = "ass", IsExternal = false }] };
            var film = new MediaItem { Id = "film", Name = "Dune", Type = "Movie", MediaSources = [source] };
            var copy = OfflineCopies.Plan(root, connection, film, source, DateTimeOffset.UnixEpoch);
            Assert(copy.File == "video.mkv" && copy.Item.MediaSources is null && OfflineCopies.List([root], connection).Single() is { Complete: false, Size: 300_000 }, "Planned, listed before it comes");
            var seen = new List<long>();
            try { await OfflineCopies.FetchAsync(client, copy, new SyncProgress<(long Done, long Total)>(x => seen.Add(x.Done)), CancellationToken.None); Assert(false, "Cut, not complete"); }
            catch (HttpRequestException ex) { Assert(ex.StatusCode is null && new FileInfo(copy.PartPath).Length == 150_000 && !File.Exists(copy.VideoPath), "Part kept: " + ex.Message); }
            cut = false;
            copy = await OfflineCopies.FetchAsync(client, OfflineCopies.Read(copy.Folder)!, null, CancellationToken.None);
            Assert(ranges.SequenceEqual(["", "bytes=150000-"]) && File.ReadAllBytes(copy.VideoPath).SequenceEqual(video) && !File.Exists(copy.PartPath), "Resumed: " + string.Join(" | ", ranges));
            Assert(copy.Complete && copy.Subtitles.Single() is { File: "subtitle-2.srt", Language: "fre", Title: "Français" } && File.ReadAllText(Path.Combine(copy.Folder, "subtitle-2.srt")).Contains("Bonjour"), "External subtitle only");
            Assert(OfflineCopies.Read(copy.Folder) is { Complete: true } read && read.BytesOnDisk > 300_000 && (await OfflineCopies.FetchAsync(client, read, null, CancellationToken.None)) == read with { } && ranges.Count == 2, "Complete: not fetched again");
            // The video came whole, then Mira closed or Jellyfin went before its subtitles: the video is never fetched again,
            // and a subtitle too slow to come leaves the copy watchable without it.
            var unfinished = OfflineCopies.Read(copy.Folder)! with { Complete = false, Subtitles = [] };
            OfflineCopies.Save(unfinished); File.Delete(Path.Combine(copy.Folder, "subtitle-2.srt"));
            slowSubtitle = true; seen.Clear();
            var finished = await OfflineCopies.FetchAsync(client, unfinished, new SyncProgress<(long Done, long Total)>(x => seen.Add(x.Done)), CancellationToken.None);
            Assert(ranges.Count == 2 && finished is { Complete: true, Subtitles.Count: 0 } && OfflineCopies.Read(copy.Folder) is { Complete: true } && File.ReadAllBytes(finished.VideoPath).SequenceEqual(video) && seen.SequenceEqual([300_000L]),
                "Video whole: not fetched again, slow subtitle left out: " + string.Join(" | ", ranges) + " ; " + string.Join(",", seen));
            slowSubtitle = false;
            // All received, and the last step failed (an antivirus held the file, Mira closed right then): named, never fetched again.
            ranges.Clear();
            File.Move(finished.VideoPath, finished.PartPath); OfflineCopies.Save(finished with { Complete = false });
            finished = await OfflineCopies.FetchAsync(client, OfflineCopies.Read(copy.Folder)!, null, CancellationToken.None);
            Assert(ranges.Count == 0 && finished.Complete && File.ReadAllBytes(finished.VideoPath).SequenceEqual(video) && !File.Exists(finished.PartPath), "All received: only its name was missing: " + string.Join(" | ", ranges));
            // A server that ignores the range: from the start again, never a file with its beginning twice.
            ignoreRange = true; ranges.Clear();
            var again = OfflineCopies.Plan(root, connection, film with { Id = "film" }, source, DateTimeOffset.UnixEpoch);
            File.Delete(again.VideoPath); File.WriteAllBytes(again.PartPath, new byte[1000]);
            again = await OfflineCopies.FetchAsync(client, again, null, CancellationToken.None);
            Assert(ranges.SequenceEqual(["bytes=1000-"]) && File.ReadAllBytes(again.VideoPath).SequenceEqual(video), "Range ignored: from the start");
            // Jellyfin's file changed since the part began (a better version put in its place: another size, other tracks):
            // from the start, its tracks read again, never the end of the new file after the start of the old one.
            ignoreRange = false; ranges.Clear();
            var changed = OfflineCopies.Plan(root, connection, film, source, DateTimeOffset.UnixEpoch);
            File.Delete(changed.VideoPath); File.WriteAllBytes(changed.PartPath, video[..120_000]);
            served = [.. Enumerable.Range(0, 320_000).Select(x => (byte)(x % 241))];
            changed = await OfflineCopies.FetchAsync(client, changed, null, CancellationToken.None);
            Assert(ranges.SequenceEqual(["bytes=120000-", ""]) && File.ReadAllBytes(changed.VideoPath).SequenceEqual(served) && changed is { Complete: true, Size: 320_000 }
                && changed.Subtitles.Single() is { File: "subtitle-4.srt", Language: "eng" } && OfflineCopies.Read(changed.Folder)?.Source?.MediaStreams.Single().Index == 4,
                "File changed on Jellyfin: from the start, its tracks read again: " + string.Join(" | ", ranges));
            // Changed again, and the connection lost between the answer that shows it and the new start (GPT-G01): the old
            // part goes at once, never resumed as the start of the new file.
            var twice = OfflineCopies.Plan(root, connection, film, source, DateTimeOffset.UnixEpoch);
            File.Delete(twice.VideoPath); File.WriteAllBytes(twice.PartPath, video[..120_000]);
            downFromStart = true;
            try { await OfflineCopies.FetchAsync(client, twice, null, CancellationToken.None); Assert(false, "Cut"); }
            catch (HttpRequestException) { }
            Assert(!File.Exists(twice.PartPath) && OfflineCopies.Read(twice.Folder) is { Size: 320_000, Complete: false }, "The old part stayed");
            downFromStart = false;
            twice = await OfflineCopies.FetchAsync(client, OfflineCopies.Read(twice.Folder)!, null, CancellationToken.None);
            Assert(File.ReadAllBytes(twice.VideoPath).SequenceEqual(served), "Mixed copy");
            // A whole video cut from outside is fetched again; one not there (a drive unplugged) is left as it is (GPT-G06).
            File.WriteAllBytes(twice.VideoPath, new byte[10]);
            Assert(OfflineCopies.Read(twice.Folder) is { Complete: false }, "Cut from outside: still complete");
            File.Move(twice.VideoPath, twice.VideoPath + ".away");
            Assert(OfflineCopies.Read(twice.Folder) is { Complete: true }, "Not there: left as it is");
            File.Delete(twice.VideoPath + ".away"); File.WriteAllBytes(twice.VideoPath, served);
            served = video;
            refuse = true;
            var refused = OfflineCopies.Plan(other, connection, film, source, DateTimeOffset.UnixEpoch);
            try { await OfflineCopies.FetchAsync(client, refused, null, CancellationToken.None); Assert(false, "Refused"); }
            catch (OfflineRefusedException ex) { Assert(ex.Message.Contains("autorise le téléchargement"), ex.Message); }
            // Refused because Jellyfin does not let the account in at all: its allowed hours, its session over, or Jellyfin
            // starting. Not its right to download: the copies waiting are not given up (they were deleted from the disk).
            foreach (var (status, said) in new[] { (HttpStatusCode.Forbidden, "JellyfinRefusedException"), (HttpStatusCode.Unauthorized, "JellyfinRefusedException"), (HttpStatusCode.ServiceUnavailable, "HttpRequestException") })
            {
                account = status;
                try { await OfflineCopies.FetchAsync(client, refused, null, CancellationToken.None); Assert(false, "Refused, " + status); }
                catch (Exception ex) when (ex is JellyfinRefusedException or HttpRequestException) { Assert(ex.GetType().Name == said && (ex as JellyfinRefusedException)?.Status is null or HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized && ExpectedErrors.Are(ex), status + ": " + ex.GetType().Name); }
            }

            // Another account sees none of them; a folder that is not one of a copy is left out.
            var bob = connection with { UserId = "user-2" };
            Assert(OfflineCopies.List([root, other], bob).Count == 0 && OfflineCopies.AccountFolder(root, connection) != OfflineCopies.AccountFolder(root, bob), "Per account");
            Directory.CreateDirectory(Path.Combine(OfflineCopies.AccountFolder(root, connection), "junk"));
            File.WriteAllText(Path.Combine(OfflineCopies.AccountFolder(root, connection), "junk", OfflineCopies.Manifest), "{ not json");
            var listed = OfflineCopies.List([root, other, root], connection);
            Assert(listed.Count == 1 && listed[0].Complete && listed[0].Folder.StartsWith(root), "One per title, the complete one: " + listed.Count);
            // A manifest naming a file outside its folder is not a copy.
            File.WriteAllText(Path.Combine(copy.Folder, OfflineCopies.Manifest), File.ReadAllText(Path.Combine(copy.Folder, OfflineCopies.Manifest)).Replace("\"video.mkv\"", "\"..\\\\x.mkv\""));
            Assert(OfflineCopies.Read(copy.Folder) is null, "Name outside its folder");

            MediaItem Episode(string id, int season, int number) => new() { Id = id, Type = "Episode", SeriesId = "s", SeriesName = "Série", ParentIndexNumber = season, IndexNumber = number };
            OfflineCopy Kept(MediaItem item, int day, bool complete = true) => new() { Item = item, Complete = complete, Added = DateTimeOffset.UnixEpoch.AddDays(day) };
            var copies = new[] { Kept(Episode("e3", 1, 3), 1), Kept(Episode("e1", 1, 1), 2), Kept(Episode("s2e1", 2, 1), 3, complete: false), Kept(new MediaItem { Id = "m", Type = "Movie" }, 1) };
            Assert(OfflineCopies.NextEpisode(copies, Episode("e1", 1, 1))?.Item.Id == "e3" && OfflineCopies.NextEpisode(copies, Episode("e3", 1, 3)) is null && OfflineCopies.NextEpisode(copies, new MediaItem { Id = "m" }) is null, "Next kept episode, complete only");
            Assert(string.Join(",", OfflineCopies.Ordered(copies).Select(x => x.Item.Id)) == "e1,e3,s2e1,m", "Series together, in order, newest first: " + string.Join(",", OfflineCopies.Ordered(copies).Select(x => x.Item.Id)));
            Assert(OfflineCopies.SizeText(850L << 20) == "850 Mo" && OfflineCopies.SizeText((long)(4.2 * (1L << 30))) == "4,2 Go" && OfflineCopies.SizeText(12L << 30) == "12 Go", "Sizes");
            Assert(OfflineCopies.Extension(new MediaSource { Container = "mov,mp4,m4a" }) == "mov" && OfflineCopies.Extension(new MediaSource { Path = "/x/a.WEBM" }) == "webm" && OfflineCopies.Extension(new MediaSource { Path = "/x/a.b/c", Container = "../x" }) == "mkv", "Extension");
            Assert(OfflineCopies.SubtitleExtension("ass") == "ass" && OfflineCopies.SubtitleExtension("PGSSUB") == "srt" && OfflineCopies.SubtitleExtension("webvtt") == "vtt", "Subtitle formats");
            // Its video open in a program that does not let it go (Windows only: elsewhere an open file can be deleted): the copy
            // stays whole and still reads, to be removed later. Its manifest went without it, and its gigabytes stayed (B4-5).
            if (OperatingSystem.IsWindows())
            {
                var held = OfflineCopies.Plan(other, connection, film with { Id = "held" }, source, DateTimeOffset.UnixEpoch);
                File.WriteAllBytes(held.VideoPath, new byte[10]); File.WriteAllText(Path.Combine(held.Folder, "subtitle-2.srt"), "x");
                using (File.Open(held.VideoPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    Assert(!OfflineCopies.Delete(held) && OfflineCopies.Read(held.Folder) is not null && File.Exists(Path.Combine(held.Folder, "subtitle-2.srt")), "Held: no longer listed, or part of it gone");
                    Assert(!OfflineCopies.Erase([root, other], connection) && OfflineCopies.List([root, other], connection).Single().Item.Id == "held", "Erased with the account, but for the one held");
                }
                Assert(OfflineCopies.Delete(held) && !Directory.Exists(held.Folder), "Let go: removed");
            }
            Assert(OfflineCopies.Erase([root, other], connection) && OfflineCopies.List([root, other], connection).Count == 0 && !Directory.Exists(OfflineCopies.AccountFolder(root, connection)), "Erased with the account");
        });
        await Test("Sur ce PC : « vu » et favori changés dans Mira restent sur la copie, page relue ou Mira relancée (B1-7)", () =>
        {
            var root = Path.Combine(testRoot, "offline-marks"); var connection = new Connection("http://nas:8096/", "user-1", "Alice", "token", "device-1");
            static MediaSource File(string id) => new() { Id = id, Container = "mkv", Size = 100 };
            MediaItem Episode(int number) => new() { Id = "e" + number, Name = "Episode " + number, Type = "Episode", SeriesId = "show", ParentIndexNumber = 1, IndexNumber = number, UserData = new() { PlaybackPositionTicks = number * 1000 } };
            var film = OfflineCopies.Plan(root, connection, new MediaItem { Id = "film", Name = "Dune", Type = "Movie", PartCount = 2, UserData = new() { PlaybackPositionTicks = 5000 } }, File("src"), DateTimeOffset.UnixEpoch,
                [(new MediaItem { Id = "film-2", Name = "Dune", Type = "Video", UserData = new() { PlaybackPositionTicks = 700 } }, File("src-2"))]);
            foreach (var number in new[] { 1, 2 }) OfflineCopies.Plan(root, connection, Episode(number), File("f" + number), DateTimeOffset.UnixEpoch);
            var copies = OfflineCopies.List([root], connection); Assert(copies.Count == 3, "Three titles kept: " + copies.Count);
            string State(IEnumerable<OfflineCopy> list) => string.Join(" ", list.OrderBy(x => x.Item.Id).SelectMany(x => x.Parts.Prepend(x)).Select(x => $"{x.Item.Id}:{(x.Item.UserData.Played ? "seen" : "new")}@{x.Item.UserData.PlaybackPositionTicks}{(x.Item.UserData.IsFavorite ? "*" : "")}"));

            OfflineCopies.Mark(copies, "film", played: true); OfflineCopies.Mark(copies, "e2", favorite: true);
            const string first = "e1:new@1000 e2:new@2000* film:seen@0 film-2:seen@0";
            Assert(State(copies) == first, "The page open now: " + State(copies));
            Assert(State(OfflineCopies.List([root], connection)) == first, "Read again: " + State(OfflineCopies.List([root], connection)));
            // A whole series marked: every episode kept, its heart only on itself.
            OfflineCopies.Mark(copies, "show", played: true, favorite: true); OfflineCopies.Mark(copies, "film", played: false); OfflineCopies.Mark(copies, "other", played: true);
            const string second = "e1:seen@0 e2:seen@0* film:new@0 film-2:new@0";
            Assert(State(copies) == second && State(OfflineCopies.List([root], connection)) == second, $"The series: {State(copies)} | {State(OfflineCopies.List([root], connection))}");
            // The rest of the manifest is the disk's: a copy finished since the list was read stays finished.
            var folder = copies.Single(x => x.Item.Id == "e1").Folder;
            System.IO.File.WriteAllBytes(Path.Combine(folder, "video.mkv"), new byte[100]); OfflineCopies.Save(OfflineCopies.Read(folder)! with { Complete = true });
            OfflineCopies.Mark(copies, "e1", played: false);
            Assert(OfflineCopies.Read(folder) is { Complete: true, Item.UserData.Played: false }, "Finished meanwhile: not fetched again");
            // The one on its way writes its manifest when it ends: with the mark made meanwhile.
            var coming = OfflineCopies.Read(copies.Single(x => x.Item.Id == "film").Folder)!; var ending = coming with { Complete = true };
            OfflineCopies.Mark([coming], "film", favorite: true); OfflineCopies.Save(ending);
            Assert(OfflineCopies.Read(coming.Folder) is { Item.UserData.IsFavorite: true }, "Marked while it was coming");
            // Its folder gone (a drive unplugged): the page still follows, nothing thrown.
            Directory.Delete(film.Folder, recursive: true); OfflineCopies.Mark(copies, "film", played: true);
            Assert(copies.Single(x => x.Item.Id == "film").Item.UserData.Played && !Directory.Exists(film.Folder), "Drive unplugged");
            return Task.CompletedTask;
        });
        await Test("Place libre : celle du disque du dossier lui-même, disque monté dans un dossier compris (« /Volumes/Disque », lecteur monté dans C:\\…), jamais celle de la racine du chemin", () =>
        {
            var notYet = Path.Combine(testRoot, "free-space", "pas", "encore");
            Assert(Volumes.FreeSpace(notYet) is > 0 && OfflineCopies.FreeSpace(notYet) is > 0, "A folder not made yet: its nearest folder's disk");
            Assert(Volumes.FreeSpace("") is null, "No path: not told");
            // Every other disk mounted here (Linux: /mnt, /boot, /dev/shm… in folders of « / » ; Windows: D:\), asked by a folder
            // below it that does not exist: its own free space, never that of the disk the path root is on.
            var system = Path.GetPathRoot(testRoot)!; var systemFree = new DriveInfo(system).AvailableFreeSpace; var seen = 0;
            foreach (var drive in DriveInfo.GetDrives())
            {
                string mount; long free;
                try
                {
                    mount = drive.RootDirectory.FullName;
                    if (!drive.IsReady || drive.TotalSize == 0 || !Directory.Exists(mount) || Volumes.Same(mount, system)) continue;
                    free = drive.AvailableFreeSpace;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
                // Only a disk told apart from the path root's: a few hundred megabytes of difference.
                if (Math.Abs(free - systemFree) < 256L << 20) continue;
                var below = Path.Combine(mount, "mira-pas-ici", "plus-bas");
                Assert(Volumes.FreeSpace(below) is { } told && Math.Abs(told - free) < 64L << 20, $"{mount}: {Volumes.FreeSpace(below)} told, {free} free on it ({systemFree} on {system})");
                Assert(OfflineCopies.FreeSpace(below) is { } kept && Math.Abs(kept - free) < 64L << 20, $"{mount}: the offline copies ask the same");
                seen++;
            }
            if (seen == 0) Console.WriteLine("      No other disk with its own free space here: only the path root's checked");
            return Task.CompletedTask;
        });
        await Test("Sur ce PC : un film en deux versions gardé avec les pistes et les sous-titres du fichier que Jellyfin envoie (Jellyfin 10.9 range les versions par largeur)", async () =>
        {
            var root = Path.Combine(testRoot, "offline-versions");
            var connection = new Connection("http://nas:8096/", "user-1", "Alice", "token", "device-1");
            var cinema = Enumerable.Range(0, 2000).Select(x => (byte)(x % 239)).ToArray(); var served = cinema;
            using var client = new JellyfinClient(connection, new Handler(request =>
            {
                var path = request.RequestUri!.PathAndQuery;
                // Items/{id}/Download sends the title's own file (« Deux Montages (2014) - Cinema.mkv », 1080p), never another version.
                if (path == "/Items/film/Download")
                {
                    var from = request.Headers.Range?.Ranges.Single().From ?? 0;
                    var response = new HttpResponseMessage(from > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK) { Content = new ByteArrayContent(served[(int)from..]) };
                    response.Content.Headers.ContentLength = served.Length - from;
                    if (from > 0) response.Content.Headers.ContentRange = new System.Net.Http.Headers.ContentRangeHeaderValue(from, served.Length - 1, served.Length);
                    return Task.FromResult(response);
                }
                // As Jellyfin 10.9.11 lists them: the widest version first (« … - Version longue.mkv », 2160p, two audio tracks),
                // the title's own after it (10.10 and later list the title's own first).
                if (path == "/Items/film?userId=user-1")
                {
                    var json = $$"""
                        {"Id":"film","Name":"Deux Montages","Type":"Movie","MediaSources":[
                          {"Id":"long","Container":"mkv","Size":9000,"MediaStreams":[{"Index":0,"Type":"Video","Width":3840},{"Index":1,"Type":"Audio","Language":"fre"},{"Index":2,"Type":"Audio","Language":"eng"},{"Index":3,"Type":"Subtitle","Codec":"subrip","IsExternal":true,"Language":"eng"}]},
                          {"Id":"film","Container":"mkv","Size":{{served.Length}},"MediaStreams":[{"Index":0,"Type":"Video","Width":1920},{"Index":1,"Type":"Audio","Language":"eng"},{"Index":2,"Type":"Subtitle","Codec":"subrip","IsExternal":true,"Language":"eng"}]}]}
                        """;
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
                }
                if (path == "/Videos/film/film/Subtitles/2/0/Stream.srt") return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("1\n00:00:01,000 --> 00:00:02,000\nCinema cut\n") });
                if (path == "/Videos/film/long/Subtitles/3/0/Stream.srt") return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("1\n00:00:01,000 --> 00:00:02,000\nExtended cut\n") });
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }));
            var film = await client.ItemAsync("film");
            Assert(film.MediaSources![0].Id == "long" && film.OwnSource?.Id == "film" && (film with { Id = "FILM" }).OwnSource?.Id == "film", "The title's own file, wherever Jellyfin lists it");
            Assert((film with { MediaSources = [film.MediaSources[0]] }).OwnSource?.Id == "long" && (film with { MediaSources = null }).OwnSource is null, "Else the first, else none");
            var copy = await OfflineCopies.FetchAsync(client, OfflineCopies.Plan(root, connection, film, film.OwnSource!, DateTimeOffset.UnixEpoch), null, CancellationToken.None);
            Assert(File.ReadAllBytes(copy.VideoPath).SequenceEqual(cinema) && copy is { Complete: true, Size: 2000, Source.Id: "film" } && copy.Source.MediaStreams.Count(x => x.Type == "Audio") == 1
                && copy.Subtitles.Single() is { File: "subtitle-2.srt" } && File.ReadAllText(Path.Combine(copy.Folder, "subtitle-2.srt")).Contains("Cinema cut"), "Kept: the file Jellyfin sends, described as itself");
            // The title's own file replaced on Jellyfin while its copy was on its way: read again, as itself again.
            var changed = OfflineCopies.Plan(root, connection, film, film.OwnSource!, DateTimeOffset.UnixEpoch);
            File.Delete(changed.VideoPath); File.Delete(Path.Combine(changed.Folder, "subtitle-2.srt")); File.WriteAllBytes(changed.PartPath, cinema[..1000]);
            served = [.. Enumerable.Range(0, 2500).Select(x => (byte)(x % 233))];
            changed = await OfflineCopies.FetchAsync(client, changed, null, CancellationToken.None);
            Assert(File.ReadAllBytes(changed.VideoPath).SequenceEqual(served) && changed is { Complete: true, Size: 2500, Source.Id: "film" } && changed.Subtitles.Single() is { File: "subtitle-2.srt" }
                && File.ReadAllText(Path.Combine(changed.Folder, "subtitle-2.srt")).Contains("Cinema cut"), "Read again: the title's own file still");
        });
        await Test("Dossiers des bibliothèques : un fichier caché les garde non vides pour Jellyfin, scan demandé seulement pour un dossier déjà vidé", () =>
        {
            var folders = Path.Combine(testRoot, "library-marker"); var empty = Path.Combine(folders, "Séries"); var full = Path.Combine(folders, "Films");
            Directory.CreateDirectory(empty); Directory.CreateDirectory(Path.Combine(full, "Alien (1979)"));
            Assert(!LibraryMarker.Ensure(Path.Combine(folders, "Animes")) && !Directory.Exists(Path.Combine(folders, "Animes")), "Absent folder (unplugged drive, another computer's path): nothing written");
            Assert(LibraryMarker.Ensure(empty) && File.Exists(Path.Combine(empty, LibraryMarker.FileName)), "Emptied folder: marked, and a scan asked");
            Assert(!LibraryMarker.Ensure(empty), "Already marked: nothing more");
            Assert(!LibraryMarker.Ensure(full) && File.ReadAllText(Path.Combine(full, LibraryMarker.FileName)).Contains("Jellyfin"), "Folder with titles: marked, no scan");
            if (OperatingSystem.IsWindows()) Assert(File.GetAttributes(Path.Combine(full, LibraryMarker.FileName)).HasFlag(FileAttributes.Hidden), "Hidden");
            var created = MediaFolders.Under(Path.Combine(folders, "Jellyfin")); created.Create();
            Assert(new[] { created.Movies, created.Series, created.Anime }.All(x => File.Exists(Path.Combine(x, LibraryMarker.FileName))), "Folders made by the setup are marked");
            return Task.CompletedTask;
        });
        await Test("Titre mis à la Corbeille puis rangé de nouveau : de retour dans Mira dès que son fichier est là, sans attendre un quart d’heure", async () =>
        {
            // Seen on the Dell with a real download (2026-12-27): the film deleted, its link pasted again, placed under the same
            // name, so with the same id for Jellyfin; Movies stayed empty for 15 minutes, « Refresh » included.
            var root = Path.Combine(testRoot, "returned"); var film = Path.Combine(root, "Films", "Paper Lanterns (2019)", "Paper Lanterns (2019).mkv"); var show = Path.Combine(root, "Séries", "Harbour");
            void Write(string file) { Directory.CreateDirectory(Path.GetDirectoryName(file)!); File.WriteAllText(file, "x"); }
            var catalog = new Catalog(); List<MediaItem> listed = [new() { Id = "film" }, new() { Id = "show" }, new() { Id = "e1", SeriesId = "other" }];
            string Shown() => string.Join(",", catalog.WithoutTrashed(listed).Select(x => x.Id));
            Assert(!await catalog.ReturnedAsync(), "Nothing sent to the Recycle Bin: nothing to look for");
            catalog.Forget("film", file: film); catalog.Forget("show", file: show); catalog.Forget("e1");
            Assert(!await catalog.ReturnedAsync() && Shown() == "", "Their files still away: kept out of what Jellyfin sends");
            // Jellyfin may write its .nfo and images beside a title it has not taken out yet: no video, not back.
            Write(Path.Combine(show, "tvshow.nfo")); Write(Path.ChangeExtension(film, ".nfo"));
            Assert(!await catalog.ReturnedAsync() && Shown() == "", "Its .nfo written again is not the title");
            Write(film);
            Assert(await catalog.ReturnedAsync() && Shown() == "film", "The film's file is there again: shown at once, the others not");
            Write(Path.Combine(show, "Season 01", "Harbour S01E01.mkv"));
            Assert(await catalog.ReturnedAsync() && Shown() == "film,show" && !await catalog.ReturnedAsync(), "The series with an episode again, said once");
            File.Delete(film); catalog.Forget("film", file: film);
            Assert(!await catalog.ReturnedAsync() && Shown() == "show", "Deleted again: out again");
        });
        await Test("Fichiers d’un titre : un dossier de série, le dossier d’un film seul, sinon son fichier, ses autres parties et versions avec lui ; jamais une bibliothèque ni hors d’elles", () =>
        {
            var root = Path.Combine(testRoot, "title-files"); var films = Path.Combine(root, "Films"); var series = Path.Combine(root, "Séries");
            string Touch(params string[] parts) { var file = Path.Combine([root, .. parts]); Directory.CreateDirectory(Path.GetDirectoryName(file)!); File.WriteAllText(file, "x"); return file; }
            var alien = Touch("Films", "Alien (1979)", "Alien (1979).mkv"); Touch("Films", "Alien (1979)", "Alien (1979).fr.srt"); Touch("Films", "Alien (1979)", "Extras", "Making of.mkv");
            var flat = Touch("Films", "Heat (1995).mkv"); Touch("Films", "Ronin (1998).mkv");
            var saga = Touch("Films", "Matrix", "The Matrix (1999).mkv"); Touch("Films", "Matrix", "The Matrix Reloaded (2003).mkv");
            var nested = Touch("Films", "Collection", "Seul.mkv"); Touch("Films", "Collection", "Autre (2001)", "Autre (2001).mkv");
            Touch("Séries", "Regular Show (2010)", "Season 01", "Regular Show S01E01.mkv");
            MediaItem Film(string? path) => new() { Id = "f", Name = "f", Type = "Movie", Path = path };
            // What goes, joined: one path for a folder or a file, several for a film in several files.
            string? Removed(MediaItem item, IEnumerable<string> libraries, params string[] parts) => TitleFiles.ToRemove(item, libraries, parts) is { } found ? string.Join(" | ", found) : null;
            var libraries = new[] { films + Path.DirectorySeparatorChar, series, "" };
            Assert(Removed(Film(alien), libraries) == Path.Combine(films, "Alien (1979)"), "Own folder, bonus videos with it");
            Assert(Removed(Film(flat), libraries) == flat, "Film right in the library folder: its file alone");
            Touch("Films", "Disc (2000)", "VIDEO_TS", "VTS_01_1.VOB");
            Assert(Removed(Film(Path.Combine(films, "Disc (2000)")), libraries) == Path.Combine(films, "Disc (2000)"), "Film kept as a disc's folder: that folder");
            Assert(Removed(Film(saga), libraries) == saga && Removed(Film(nested), libraries) == nested, "Other films beside or below: the file alone");
            var show = new MediaItem { Id = "s", Name = "Regular Show", Type = "Series", Path = Path.Combine(series, "Regular Show (2010)") };
            Assert(Removed(show, libraries) == show.Path && TitleFiles.Location(show) == show.Path, "Series: its folder");
            Assert(Removed(show with { Path = series }, libraries) is null && Removed(show with { Path = root }, libraries) is null, "Never a library folder or above");
            Assert(Removed(Film(Touch("Ailleurs", "x.mkv")), libraries) is null && Removed(Film(alien), [Path.Combine(root, "Fil")]) is null, "Outside the libraries (a name that only starts like one)");
            Assert(Removed(Film(Path.Combine(films, "Gone.mkv")), libraries) is null && Removed(show with { Path = Path.Combine(series, "Gone") }, libraries) is null, "No longer there");
            Assert(TitleFiles.Location(Film("Films/x.mkv")) is null && TitleFiles.Location(Film(null)) is null && TitleFiles.Location(new MediaItem { Type = "Season", Path = alien }) is null
                && TitleFiles.Location(new MediaItem { Type = "Episode", Path = alien }) == alien, "Complete paths of films, series and episodes only");
            // A film in several files (« cd1 », « cd2 »: one title for Jellyfin, which gives the first): all of it, or Jellyfin lists
            // what is left as the film again (checked on 12.1).
            var cd1 = Touch("Films", "Pile (2019)", "Pile (2019) - cd1.mkv"); var cd2 = Touch("Films", "Pile (2019)", "Pile (2019) - cd2.mkv");
            Assert(Removed(Film(cd1), libraries, cd2) == Path.Combine(films, "Pile (2019)"), "Its own folder, every part in it");
            Assert(Removed(Film(cd1), libraries) == cd1, "Without its parts known: the first file alone (as before)");
            var first = Touch("Films", "Matrix", "Animatrix (2003) - part1.mkv"); var second = Touch("Films", "Matrix", "Animatrix (2003) - part2.mkv");
            Assert(Removed(Film(first), libraries, second, second, "", "relative.mkv", Path.Combine(films, "Matrix", "Gone - part3.mkv")) == $"{first} | {second}", "Beside other films: its files, each once, no part that is not there");
            Assert(Removed(Film(first), libraries, Touch("Ailleurs", "Animatrix (2003) - part2.mkv")) is null, "A part outside the libraries: nothing, never the film without it");
            Assert(Removed(show, libraries, cd2) == show.Path, "A series' folder whatever the parts");
            // A film in several versions (« - 1080p », « - 720p »: one title, its MediaSources, the first as its Path) goes the same way,
            // its own Path among them; a version that is an address (a .strm's) is no file here.
            var high = Touch("Films", "Version (2016)", "Version (2016) - 1080p.mkv"); var low = Touch("Films", "Version (2016)", "Version (2016) - 720p.mkv");
            Assert(Removed(Film(high), libraries, high, low, "https://example.org/version.mkv") == Path.Combine(films, "Version (2016)"), "Every version: its own folder");
            Assert(TitleFiles.Size(Path.Combine(films, "Alien (1979)")) == 3 && TitleFiles.Size(flat) == 1 && TitleFiles.Size(Path.Combine(root, "none")) == 0, "Sizes");

            var catalog = new Catalog { Items = [new() { Id = "s" }, new() { Id = "m" }], TotalCount = 2, Resume = [new() { Id = "e", SeriesId = "s" }], NextUp = [new() { Id = "e2", SeriesId = "s" }], Shelves = new() { ["new"] = [new() { Id = "s" }, new() { Id = "m" }] } };
            catalog.Forget("s");
            Assert(catalog.Items.Single().Id == "m" && catalog.TotalCount == 1 && catalog.Resume.Count == 0 && catalog.NextUp.Count == 0 && catalog.Shelves["new"].Single().Id == "m", "Forgotten everywhere, its episodes with it");
            // Jellyfin still lists it until its scan: its answers meanwhile do not bring it back, for a while only.
            catalog.Receive(new ItemsResult { Items = [new() { Id = "s" }, new() { Id = "e3", SeriesId = "s" }, new() { Id = "m" }], TotalRecordCount = 3 }, false);
            catalog.Resume = [new() { Id = "e", SeriesId = "s" }];
            Assert(catalog.Items.Single().Id == "m" && catalog.TotalCount == 1 && catalog.ContinueRow().Count == 0, "Sent to the Recycle Bin: not back with Jellyfin's next answer");
            Assert(catalog.WithoutTrashed([new() { Id = "s" }], DateTimeOffset.UtcNow + Catalog.TrashedFor + TimeSpan.FromMinutes(1)).Count == 1, "Back after a while (a title restored from the Recycle Bin)");
            // Episodes of a season sent from Mira: out of the series' page Jellyfin sends meanwhile, the others kept.
            catalog.Forget("s1e1"); catalog.Forget("s1e2");
            Assert(catalog.WithoutTrashed([new() { Id = "s1e1", SeriesId = "j" }, new() { Id = "s1e2", SeriesId = "j" }, new() { Id = "s6e1", SeriesId = "j" }]).Single().Id == "s6e1", "A season sent to the Recycle Bin: not back on the series' page");
            // From a collection's page: its card no longer counts the film, nor does Jellyfin's next answer bring it back there.
            CollectionShelf.Index Sagas() => new([new(new MediaItem { Id = "dune", Name = "Dune", Type = "BoxSet" }, [.. new[] { "d1", "d2", "d3" }.Select(x => new MediaItem { Id = x, Type = "Movie" })])]);
            catalog.Grouping = Sagas(); catalog.Forget("d2");
            Assert(catalog.Grouping.Shelves.Single().Titles.Count == 2 && catalog.Grouping.Of("d2") is null, "Sent to the Recycle Bin from its collection: still counted in it");
            catalog.Grouping = Sagas();
            Assert(catalog.Grouping.Shelves.Single().Titles.Count == 2 && catalog.Grouping.Of("d1") is not null, "Back in its collection with Jellyfin's next answer");
            // 61 titles, a page of 60, one of them sent to the Recycle Bin, then the first page asked again (Jellyfin still lists it):
            // the 61st is still to come, never out of reach (GPT-C02).
            List<MediaItem> Titles(int from, int count) => [.. Enumerable.Range(from, count).Select(i => new MediaItem { Id = $"t{i}" })];
            var paged = new Catalog(); paged.Receive(new ItemsResult { Items = Titles(1, 60), TotalRecordCount = 61 }, false);
            paged.Forget("t5");
            paged.Receive(new ItemsResult { Items = Titles(1, 60), TotalRecordCount = 61 }, false);
            Assert(paged.Items.Count == 59 && paged.TotalCount == 60 && paged.HasMore, $"The last title still reachable: {paged.Items.Count} shown, {paged.TotalCount} counted, more {paged.HasMore}");
            paged.Receive(new ItemsResult { Items = Titles(61, 1), TotalRecordCount = 61 }, true);
            Assert(paged.Items.Count == 60 && !paged.HasMore, "Then the end of the list");
            return Task.CompletedTask;
        });
        await Test("Corbeille : un épisode et ses fichiers du même nom, une saison et son dossier, un film et ses sous-titres, jamais le dossier d’une série pour moins qu’elle (tests/fixtures/recycle.json)", () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "recycle.json")));
            var index = 0;
            foreach (var test in fixture.RootElement.GetProperty("cases").EnumerateArray())
            {
                var root = Path.Combine(testRoot, "recycle", (index++).ToString(System.Globalization.CultureInfo.InvariantCulture));
                string Full(string relative) => Path.Combine([root, .. relative.Split('/')]);
                foreach (var file in test.GetProperty("files").EnumerateArray().Select(x => Full(x.GetString()!)))
                { Directory.CreateDirectory(Path.GetDirectoryName(file)!); File.WriteAllText(file, "x"); }
                string? Optional(string name) => test.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? Full(value.GetString()!) : null;
                var libraries = test.TryGetProperty("libraries", out var given) ? given.EnumerateArray().Select(x => Full(x.GetString()!)).ToArray() : [Full("Films"), Full("Séries")];
                var series = Optional("series");
                IReadOnlyList<string>? found;
                if (test.TryGetProperty("item", out var item))
                {
                    var title = new MediaItem
                    {
                        Id = "t", Name = "t", Type = item.GetProperty("Type").GetString()!, Path = Full(item.GetProperty("Path").GetString()!),
                        ParentIndexNumber = item.TryGetProperty("ParentIndexNumber", out var number) ? number.GetInt32() : null
                    };
                    var others = test.TryGetProperty("others", out var list) ? list.EnumerateArray().Select(x => Full(x.GetString()!)).ToList() : null;
                    found = TitleFiles.ToRemove(title, libraries, others, series);
                }
                else
                {
                    var episodes = test.GetProperty("episodes").EnumerateArray().Select(x => Full(x.GetString()!)).ToList();
                    found = TitleFiles.SeasonToRemove(test.GetProperty("season").GetInt32(), episodes, libraries, series!, Optional("seasonFolder"));
                }
                var goes = test.GetProperty("goes");
                var expected = goes.ValueKind == JsonValueKind.Null ? null : goes.EnumerateArray().Select(x => Full(x.GetString()!)).ToList();
                // The first is what the card names (the folder, the video); the rest in any order.
                Assert(expected is null ? found is null
                    : found is not null && found.Count == expected.Count && found[0] == expected[0] && found.Order(StringComparer.Ordinal).SequenceEqual(expected.Order(StringComparer.Ordinal)),
                    $"{test.GetProperty("name").GetString()}: {(found is null ? "null" : string.Join(" | ", found.Select(x => Path.GetRelativePath(root, x))))}");
            }
            // What the card counts: videos, subtitles with their languages, the rest by kind.
            var described = Path.Combine(testRoot, "recycle", "0", "Séries", "Show", "Season 01");
            var contents = TitleFiles.Describe([Path.Combine(described, "Show S01E01.mkv"), Path.Combine(described, "Show S01E01.en.srt"), Path.Combine(described, "Show S01E01.fr.forced.ass"), Path.Combine(described, "Show S01E01.nfo"), Path.Combine(described, "Show S01E01-thumb.jpg")]);
            Assert(contents is { Videos: 1, Subtitles: 2, Others: 2, Size: 5, Folders: 0 } && contents.Languages.SequenceEqual(["Anglais", "Français"]) && contents.OtherKinds.SequenceEqual([".nfo", "-thumb.jpg"]),
                $"Counted: {contents.Videos} video, {contents.Subtitles} subtitles ({string.Join(", ", contents.Languages)}), {string.Join(", ", contents.OtherKinds)}");
            // A film kept as an .iso, a DVD: videos on the card, not « info files and images ».
            var old = Path.Combine(testRoot, "recycle-old", "Old"); Directory.CreateDirectory(old);
            foreach (var name in new[] { "Ronin.iso", "Heat.ogm", "Heat.nfo" }) File.WriteAllText(Path.Combine(old, name), "x");
            Assert(TitleFiles.Describe([old]) is { Videos: 2, Others: 1 } counted && counted.OtherKinds.SequenceEqual([".nfo"]), "Old formats counted as images: " + string.Join(", ", TitleFiles.Describe([old]).OtherKinds));
            Assert(TitleFiles.SubtitleLanguage("Film.srt") is null && TitleFiles.SubtitleLanguage("Film.eng.sdh.srt") == "Anglais" && TitleFiles.SubtitleLanguage("Film.x.srt") is null, "A subtitle's language from its name, its flags aside");
            return Task.CompletedTask;
        });
        await Test("Titres à corriger et « Identifier… » : non reconnus, doublons, recherche par nom ou lien, comme Mira web (tests/fixtures/identify.json)", async () =>
        {
            var repository = Repository() ?? throw new Exception("Repository not found from " + AppContext.BaseDirectory);
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(repository, "tests", "fixtures", "identify.json")));
            var root = fixture.RootElement;
            static int? Int(JsonElement x) => x.ValueKind == JsonValueKind.Number ? x.GetInt32() : null;
            static string? Text(JsonElement x) => x.ValueKind == JsonValueKind.String ? x.GetString() : null;
            static Dictionary<string, string> Ids(JsonElement x) => x.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);
            var titles = root.GetProperty("titles").EnumerateArray().Select(x => new MediaItem
            {
                Type = x[0].GetString()!, Id = x[1].GetString()!, Name = x[2].GetString()!, ProductionYear = Int(x[3]), ProviderIds = Ids(x[4]),
                ImageTags = x[5].GetBoolean() ? new() { ["Primary"] = "tag" } : [], Overview = Text(x[6]),
            }).ToList();
            var found = TitleIdentity.Check(titles).Select(x => $"{x.Item.Id} | {TitleIdentity.Text(x)}").ToList();
            var expected = root.GetProperty("problems").EnumerateArray().Select(x => $"{x[0].GetString()} | {x[1].GetString()}").ToList();
            Assert(found.SequenceEqual(expected), "List: " + string.Join(" ; ", found));
            foreach (var x in root.GetProperty("notes").EnumerateArray())
            {
                var problems = x[0].EnumerateArray().Select(p => new TitleIdentity.Entry(new MediaItem { Id = "x", Name = "x" }, [Enum.Parse<TitleIdentity.Problem>(p.GetString()!)], null)).ToList();
                var lines = TitleIdentity.Note(problems);
                Assert(lines.SequenceEqual(x[1].EnumerateArray().Select(l => l.GetString()!)), $"Note {x[0]}: {string.Join(" / ", lines)}");
            }
            // The line over the list: all unrecognized said once, never « 5 not recognized, of 5 to check ».
            static TitleIdentity.Entry Of(TitleIdentity.Problem problem) => new(new MediaItem { Id = "x", Name = "x" }, [problem], null);
            foreach (var (entries, said) in new (TitleIdentity.Entry[], string)[]
            {
                ([Of(TitleIdentity.Problem.Unidentified)], "1 titre que Jellyfin n’a pas reconnu."),
                ([Of(TitleIdentity.Problem.Unidentified), Of(TitleIdentity.Problem.Unidentified)], "2 titres que Jellyfin n’a pas reconnus."),
                ([Of(TitleIdentity.Problem.Unidentified), Of(TitleIdentity.Problem.NoPoster), Of(TitleIdentity.Problem.NoYear)], "3 titres à revoir, dont 1 que Jellyfin n’a pas reconnu."),
                ([Of(TitleIdentity.Problem.NoPoster)], "1 titre à revoir."),
            })
                Assert(TitleIdentity.Summary(entries) == said, $"Summary: {TitleIdentity.Summary(entries)}");
            foreach (var x in root.GetProperty("queries").EnumerateArray())
            {
                var query = TitleIdentity.Search(x[0].GetString(), x[1].GetString());
                Assert(query.Name == x[2].GetString() && query.Year == Int(x[3]) && query.ProviderIds.OrderBy(p => p.Key).SequenceEqual(Ids(x[4]).OrderBy(p => p.Key)), $"Search « {x[0].GetString()} »: {query.Name} {query.Year} {string.Join(",", query.ProviderIds)}");
            }
            foreach (var x in root.GetProperty("prefill").EnumerateArray())
                Assert(TitleIdentity.Prefill(new MediaItem { Name = x[0].GetString()!, ProductionYear = Int(x[1]) }) == (x[2].GetString()!, Int(x[3])), $"Prefill « {x[0].GetString()} »: {TitleIdentity.Prefill(new MediaItem { Name = x[0].GetString()!, ProductionYear = Int(x[1]) })}");
            foreach (var x in root.GetProperty("matches").EnumerateArray())
            {
                var match = RemoteMatch.From((System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(x[0].GetRawText())!);
                Assert(match.Name == x[1].GetString() && TitleIdentity.Line(match) == x[2].GetString(), $"Match {x[0]}: {match.Name} {TitleIdentity.Line(match)}");
            }
            Assert(TitleIdentity.ImagePath("https://image.tmdb.org/t/p/w500/a b.jpg") == "Mira/identify/image?url=https%3A%2F%2Fimage.tmdb.org%2Ft%2Fp%2Fw500%2Fa%20b.jpg", "Poster through the extension");
            // The extension fetches only the posters of the metadata sources' image servers, over HTTPS.
            Assert(Mira.Jellyfin.IdentifyImages.Allowed("https://image.tmdb.org/t/p/original/a.jpg") is not null && Mira.Jellyfin.IdentifyImages.Allowed("https://artworks.thetvdb.com/banners/x.jpg") is not null, "Posters of TMDb and TVDb");
            Assert(new[] { "http://image.tmdb.org/a.jpg", "https://image.tmdb.org:8443/a.jpg", "https://u:p@image.tmdb.org/a.jpg", "https://image.tmdb.org.example.com/a.jpg", "https://127.0.0.1/a.jpg", "file:///etc/passwd", "/Users/Public", "", null }
                .All(x => Mira.Jellyfin.IdentifyImages.Allowed(x) is null), "Nothing else");
            Assert(Mira.Jellyfin.IdentifyImages.Smaller(new Uri("https://image.tmdb.org/t/p/original/a.jpg")).AbsoluteUri == "https://image.tmdb.org/t/p/w342/a.jpg"
                && Mira.Jellyfin.IdentifyImages.Smaller(new Uri("https://artworks.thetvdb.com/t/p/original/a.jpg")).AbsoluteUri == "https://artworks.thetvdb.com/t/p/original/a.jpg", "TMDb's original poster asked smaller");

            // Jellyfin's RemoteSearch, then the proposal sent back as it came; a refresh that fills what is missing.
            var sent = new List<string>(); var extension = true;
            using var client = new JellyfinClient(new("http://localhost/", "user-1", "Alice", "secret", "device"), new Handler(async request =>
            {
                sent.Add($"{request.Method} {request.RequestUri!.PathAndQuery} {(request.Content is null ? "" : await request.Content.ReadAsStringAsync())}");
                if (!extension && request.RequestUri.AbsolutePath.StartsWith("/Mira/", StringComparison.Ordinal)) return new HttpResponseMessage(HttpStatusCode.NotFound);
                if (request.RequestUri.AbsolutePath.EndsWith("/Series", StringComparison.Ordinal))
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""[{"Name":"Frieren","ProductionYear":2023,"ProviderIds":{"Tvdb":"424536"},"SearchProviderName":"TheTVDB","Extra":1},{"Name":""}]""") };
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }));
            var show = new MediaItem { Id = "s9", Type = "Series", Name = "Sousou no Frieren" };
            var matches = await client.FindMatchesAsync(show, TitleIdentity.Search("Frieren", "2023"));
            Assert(matches.Count == 1 && matches[0].Year == 2023 && sent[0] == """POST /Items/RemoteSearch/Series {"SearchInfo":{"Name":"Frieren","ProviderIds":{},"Year":2023},"ItemId":"s9","IncludeDisabledProviders":true}""", "Search: " + sent[0]);
            Assert(await client.ApplyMatchAsync("s9", matches[0]) && sent[1] == """POST /Items/RemoteSearch/Apply/s9?replaceAllImages=true {"Name":"Frieren","ProductionYear":2023,"ProviderIds":{"Tvdb":"424536"},"SearchProviderName":"TheTVDB","Extra":1}""", "Apply: " + sent[1]);
            // Through the extension, which never reads all of a title's extras again at once; Jellyfin's own without it.
            await client.RefreshMetadataAsync("s9");
            Assert(sent.Count == 3 && sent[2] == "POST /Mira/refresh/s9?images=true ", "Refresh: " + sent[2]);
            extension = false;
            await client.RefreshMetadataAsync("s9");
            await client.FillMissingMetadataAsync("s9");
            Assert(sent.Skip(3).SequenceEqual(["POST /Mira/refresh/s9?images=true ", "POST /Items/s9/Refresh?metadataRefreshMode=FullRefresh&imageRefreshMode=FullRefresh&replaceAllMetadata=false&replaceAllImages=false ",
                "POST /Mira/refresh/s9?images=false ", "POST /Items/s9/Refresh?metadataRefreshMode=FullRefresh&imageRefreshMode=Default&replaceAllMetadata=false&replaceAllImages=false "]), "Refresh without the extension: " + string.Join(" | ", sent.Skip(3)));
            extension = true;
            Assert(await client.MatchImageAsync("https://image.tmdb.org/x.jpg") is null, "No poster without an image answer");
        });
        await Test("Titres à corriger : une bibliothèque de 20 000 titres jugée en un instant, chaque doublon avec le premier de la liste", () =>
        {
            // Read each time Réglages → Jellyfin opens: every pair was compared, 25 s for 6 000 titles, minutes beyond.
            var titles = Enumerable.Range(0, 20_000).Select(i => new MediaItem
            {
                Id = $"t{i}", Type = i % 4 == 0 ? "Series" : "Movie", Name = $"Title {i}", ProductionYear = 1950 + i % 70,
                // A saga's id is shared by many films and never makes two of them the same.
                ProviderIds = new() { ["Tmdb"] = $"{100_000 + i}", ["Imdb"] = $"tt{1_000_000 + i}", ["TmdbCollection"] = $"{i % 50}" },
                ImageTags = new() { ["Primary"] = "tag" }, Overview = "Something",
            }).ToList();
            MediaItem At(int i, Func<MediaItem, MediaItem> change) => titles[i] = change(titles[i]);
            At(15_001, x => x with { ProviderIds = new() { ["tmdb"] = " 100001 " } });                       // the same id as t1, whatever its case and spaces
            At(15_005, x => x with { ProviderIds = new() { ["Imdb"] = "tt1000005" } });
            At(18_005, x => x with { ProviderIds = new() { ["Imdb"] = "tt1000005" } });                      // a third copy: the first of the list
            At(16_002, x => x with { Name = "Title 2 (1952)", ProductionYear = null, ProviderIds = [] });  // named after its folder, the year of t2
            At(16_004, x => x with { ProviderIds = new() { ["Tmdb"] = "100004" }, Type = "Movie" });         // t4 is a series: another kind
            At(17_003, x => x with { Name = "TITLE 3", ProviderIds = [] });                                  // the same name, another year: not the same
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var entries = TitleIdentity.Check(titles);
            var took = clock.Elapsed;
            var twins = entries.Where(x => x.Twin is not null).ToDictionary(x => x.Item.Id, x => x.Twin!.Id);
            Assert(twins["t1"] == "t15001" && twins["t15001"] == "t1", "One id in common, whatever its case: each other's twin");
            Assert(twins["t5"] == "t15005" && twins["t15005"] == "t5" && twins["t18005"] == "t5", "Three copies: the first of the list");
            Assert(twins["t2"] == "t16002" && twins["t16002"] == "t2", "The same name and year, one named after its folder");
            Assert(twins.Count == 7, "No other: " + string.Join(", ", twins.Keys.Where(x => x is not ("t1" or "t15001" or "t5" or "t15005" or "t18005" or "t2" or "t16002"))));
            Assert(took < TimeSpan.FromSeconds(10), $"Judged in {took.TotalSeconds:F1} s");
            return Task.CompletedTask;
        });
    }
}
