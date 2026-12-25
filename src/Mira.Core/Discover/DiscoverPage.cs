using System.Globalization;
using System.Net;
using System.Text.Json;

namespace Mira.Core.Discover;

/// <summary>
/// What was read for the page, every tab at once (<see cref="Magazine.Issue"/> makes each): the titles this week's pick is
/// chosen among, the sagas to complete, this week's trends, the rows (the first person's is « in focus »), what comes out,
/// the moods; how many films and series the library has, the TMDB ids it has (never « Get »). <see cref="Hero"/>,
/// <see cref="HeroWhy"/> and <see cref="Rows"/>: the page as one list of rows, the Mac's until it shows « La une ».
/// </summary>
public sealed record DiscoverPage(DiscoverTitle? Hero, string? HeroWhy, IReadOnlyList<DiscoverRow> Rows, IReadOnlySet<int> Owned)
{
    public IReadOnlyList<DiscoverPick> Picks { get; init; } = [];
    public IReadOnlyList<DiscoverSagaCard> Sagas { get; init; } = [];
    public IReadOnlyList<DiscoverTitle> Trending { get; init; } = [];
    public IReadOnlyList<DiscoverPick> Coming { get; init; } = [];
    public IReadOnlyList<DiscoverMood> Moods { get; init; } = [];
    public int Films { get; init; }
    public int Shows { get; init; }
    /// <summary>The genre of most of the library's films (« Surprise me » says so when it draws one), named in Mira's language.</summary>
    public (string Name, int Id)? Genre { get; init; }
}

/// <summary>Why the page cannot show: the server's extension has no Discover, or TMDB (or the server) did not answer.</summary>
public enum DiscoverProblem { OldExtension, Unreachable }

public sealed class DiscoverException(DiscoverProblem problem, Exception? inner = null) : IOException(problem.ToString(), inner)
{
    public DiscoverProblem Problem { get; } = problem;
}

/// <summary>
/// Makes Discover's page (Windows and Mac; the iPhone has its own port): reads the library's films, then asks TMDB, through
/// the server, the films of its people and sagas, its genre's popular ones and what comes out. A row that fails is left out;
/// a page with no row because nothing answered is an error (<see cref="DiscoverException"/>).
/// </summary>
public static class DiscoverLoader
{
    /// <summary>Sagas asked, at most (the ones the library has most of): the card of one to complete and the row of their missing parts.</summary>
    public const int MaxSagas = 6;

    /// <summary>
    /// The page read and arranged away from the interface's thread, which holds every page still while it works: the whole
    /// library is gone through (its people, sagas, genres), 134 ms of it on a tab chosen meanwhile (CI, 2026-12-25).
    /// </summary>
    public static Task<DiscoverPage> LoadAsync(JellyfinClient client, DateOnly today, CancellationToken ct) => Task.Run(() => ReadAsync(client, today, ct), ct);
    private static async Task<DiscoverPage> ReadAsync(JellyfinClient client, DateOnly today, CancellationToken ct)
    {
        if (!await client.DiscoverAvailableAsync(ct)) throw new DiscoverException(DiscoverProblem.OldExtension);
        var items = await client.DiscoverFilmsAsync(ct);
        var films = items.Where(x => x.Type == "Movie").ToList();
        var series = items.Where(x => x.Type == "Series").ToList();
        var owned = Discovery.Owned(items);
        var language = Discovery.Language;
        var region = language[^2..];
        var failures = new List<Exception>();

        // A row whose answer fails is left out, its answer too slow as well (the client's 12 s passed while TMDB or the
        // extension's queue was slow: a TaskCanceledException though nobody cancelled); only the page's own cancellation
        // (another page, a closed connection) stops everything.
        bool Lost(Exception ex) => ex is HttpRequestException or JsonException or IOException or OperationCanceledException && !ct.IsCancellationRequested;
        async Task<JsonElement?> Ask(string path, Dictionary<string, string> query)
        {
            query["language"] = language;
            try { return await client.TmdbAsync(path, query, ct); }
            catch (Exception ex) when (Lost(ex)) { lock (failures) failures.Add(ex); return null; }
        }
        static string Number(int n) => n.ToString(CultureInfo.InvariantCulture);

        // The people: their TMDB id from Jellyfin's record of them, then their films.
        var people = Discovery.People(films);
        var personAnswers = people.Select(async person =>
        {
            int? id = null;
            try
            {
                if (await client.PersonAsync(person.Name, ct) is { } found)
                {
                    id = Discovery.PersonTmdb(found);
                    person = person with { JellyfinId = found.Id is { Length: > 0 } known ? known : person.JellyfinId, Photo = found.ImageTags.GetValueOrDefault("Primary") };
                }
            }
            catch (Exception ex) when (Lost(ex)) { lock (failures) failures.Add(ex); }
            if (id is not { } tmdb) return (Person: person, Answer: (JsonElement?)null);
            // A name Jellyfin keeps in Japanese (« 梅津泰臣 »): TMDB's, in Latin letters, for « Director in focus ».
            if (!Discovery.Latin(person.Name)) person = person with { Name = Discovery.PersonName(person.Name, await Ask($"/3/person/{tmdb}", [])) };
            return (Person: person, Answer: await Ask($"/3/person/{tmdb}/movie_credits", []));
        }).ToList();
        var sagas = Discovery.Sagas(films).Take(MaxSagas).Select(async saga => (Saga: saga, Answer: await Ask($"/3/collection/{saga.TmdbId}", []))).ToList();
        var seeds = Magazine.Seeds(items).Select(async seed => (Seed: seed, Answer: await Ask($"/3/{(seed.Item.Type == "Series" ? "tv" : "movie")}/{seed.TmdbId}/recommendations", []))).ToList();
        var genre = Discovery.TopGenre(films);
        var popular = genre is { } g ? Ask("/3/discover/movie", new() { ["with_genres"] = Number(g.Id), ["sort_by"] = "popularity.desc", ["vote_count.gte"] = "200" }) : Task.FromResult<JsonElement?>(null);
        var hasAnime = Magazine.HasAnime(items);
        // Animation among the series of a library with anime: the anime row says it better.
        var showGenre = Magazine.TopShowGenre(series) is { } top && !(hasAnime && top.Id == 16) ? top : ((string Name, int Id)?)null;
        var shows = showGenre is { } sg ? Ask("/3/discover/tv", new() { ["with_genres"] = Number(sg.Id), ["sort_by"] = "popularity.desc", ["vote_count.gte"] = "200" }) : Task.FromResult<JsonElement?>(null);
        var anime = hasAnime
            ? Ask("/3/discover/tv", new() { ["with_genres"] = "16", ["with_original_language"] = "ja", ["sort_by"] = "popularity.desc", ["vote_count.gte"] = "200" }) : Task.FromResult<JsonElement?>(null);
        var coming = Ask("/3/movie/upcoming", new() { ["region"] = region });
        // This week's trends, films and series, two pages: enough left once the library's are out.
        var trending = new[] { Ask("/3/trending/all/week", []), Ask("/3/trending/all/week", new() { ["page"] = "2" }) };
        var moods = Magazine.Moods.Select(async mood =>
        {
            var query = new Dictionary<string, string>(mood.Query) { ["sort_by"] = "popularity.desc" };
            return (mood.Key, mood.Name, Answer: await Ask("/3/discover/movie", query));
        }).ToList();
        var personRows = await Task.WhenAll(personAnswers);
        var sagaRows = await Task.WhenAll(sagas);
        var seedRows = await Task.WhenAll(seeds);
        var moodRows = await Task.WhenAll(moods);
        await Task.WhenAll([popular, shows, anime, coming, .. trending]);

        var shown = new HashSet<int>();
        var rows = new List<DiscoverRow>();
        var picks = new List<DiscoverPick>();
        DiscoverRow? Add(DiscoverReason reason, string key, string title, string why, IEnumerable<DiscoverTitle> titles, int least = Magazine.MinRow)
        {
            // A title kept by a row too thin to show stays free for the next one.
            var free = new HashSet<int>(shown);
            var kept = Discovery.Keep(titles, owned, free, reason, today);
            if (kept.Count < least) return null;
            shown.UnionWith(free);
            var row = new DiscoverRow(reason, key, title, why, kept);
            rows.Add(row);
            return row;
        }
        var personBuilt = personRows.Where(x => x.Answer is not null).Select(x => (x.Person, Titles: Discovery.Credits(x.Answer!.Value, x.Person.Director))).ToList();
        // The person in focus first (a director when one has films left), what was watched, the sagas, the other people, the genres.
        var focusFirst = personBuilt.OrderByDescending(x => x.Person.Director && x.Titles.Count(t => !owned.Contains(t.Key)) >= Magazine.MinRow).ToList();
        foreach (var (person, titles) in focusFirst.Take(1))
            if (Add(DiscoverReason.Person, "person:" + person.Name, Discovery.PersonRow(person.Name), Discovery.PersonWhy(person.Owned, person.Director), titles) is { } row)
            {
                rows[^1] = row with { Person = person };
                picks.AddRange(row.Titles.Select(t => new DiscoverPick(t, Magazine.By(person))));
            }
        foreach (var (seed, answer) in seedRows.Where(x => x.Answer is not null))
        {
            var show = seed.Item.Type == "Series";
            if (Add(DiscoverReason.Because, (show ? "because-tv:" : "because:") + seed.TmdbId, Magazine.Because(seed.Item.Name), "", Discovery.Titles(answer!.Value, show: show)) is { } row)
                picks.AddRange(row.Titles.Take(6).Select(t => new DiscoverPick(t, Magazine.Because(seed.Item.Name))));
        }
        // The sagas: one card for the first with a part out to get, every missing part in one row (never a row of one poster).
        var sagaCards = new List<DiscoverSagaCard>();
        var missing = new List<DiscoverTitle>();
        var comingPicks = new List<DiscoverPick>();
        foreach (var (saga, answer) in sagaRows.Where(x => x.Answer is not null))
        {
            var name = Discovery.SagaName(answer!.Value) ?? "";
            var parts = Discovery.Titles(answer.Value, "parts");
            var lacking = parts.Where(x => !owned.Contains(x.Key) && x.Poster is not null).OrderBy(x => x.Release ?? DateOnly.MaxValue).ToList();
            var outParts = parts.Count(x => owned.Contains(x.Key) || !x.Coming(today));
            if (lacking.FirstOrDefault(x => !x.Coming(today)) is { } next)
                sagaCards.Add(new DiscoverSagaCard(saga.TmdbId, name, saga.Owned, Math.Max(outParts, saga.Owned + 1), next, Text(answer.Value, "backdrop_path") ?? next.Backdrop));
            missing.AddRange(lacking.Where(x => !x.Coming(today)));
            picks.AddRange(lacking.Where(x => !x.Coming(today)).Select(t => new DiscoverPick(t, Magazine.PartOf(name))));
            comingPicks.AddRange(lacking.Where(x => x.Coming(today)).Select(t => new DiscoverPick(t, Magazine.NextIn(name))));
        }
        var sagaCount = sagaRows.Count(x => x.Answer is not null && Discovery.Titles(x.Answer.Value, "parts").Any(t => !owned.Contains(t.Key) && !t.Coming(today)));
        Add(DiscoverReason.Collection, "sagas", Magazine.SagasRow, Magazine.SagasWhy(sagaCount), missing);
        foreach (var (person, titles) in focusFirst.Skip(1))
            if (Add(DiscoverReason.Person, "person:" + person.Name, Discovery.PersonRow(person.Name), Discovery.PersonWhy(person.Owned, person.Director), titles) is { } row)
            {
                rows[^1] = row with { Person = person };
                picks.AddRange(row.Titles.Take(4).Select(t => new DiscoverPick(t, Magazine.By(person))));
            }
        foreach (var (person, titles) in personBuilt)
            comingPicks.AddRange(titles.Where(t => t.Coming(today) && !owned.Contains(t.Key)).Select(t => new DiscoverPick(t, Magazine.By(person))));
        if (genre is { } named && await popular is { } genreAnswer) Add(DiscoverReason.Genre, "genre:" + named.Id, Discovery.GenreRow(named.Name), Discovery.GenreWhy, Discovery.Titles(genreAnswer));
        if (showGenre is { } showNamed && await shows is { } showsAnswer)
            Add(DiscoverReason.Genre, "genre-tv:" + showNamed.Id, Magazine.ShowsRow(showNamed.Name), Magazine.ShowsWhy, Discovery.Titles(showsAnswer, show: true));
        if (await anime is { } animeAnswer) Add(DiscoverReason.Genre, "anime", Magazine.AnimeRow, Magazine.AnimeWhy, Discovery.Titles(animeAnswer, show: true));

        // What comes out: the library's people and sagas first, then the country's cinemas; a picture across, so a backdrop.
        if (await coming is { } comingAnswer) comingPicks.AddRange(Discovery.Titles(comingAnswer).Select(t => new DiscoverPick(t, Magazine.InCinemas)));
        var comingKept = comingPicks.Where(x => x.Title.Coming(today) && !owned.Contains(x.Title.Key) && x.Title.Backdrop is not null && x.Title.Release is not null)
            .DistinctBy(x => x.Title.Key).Select((x, i) => (Pick: x, Personal: x.Why != Magazine.InCinemas, i))
            .OrderByDescending(x => x.Personal).ThenBy(x => x.Pick.Title.Release).ThenBy(x => x.i).Take(Magazine.MaxComing).Select(x => x.Pick).ToList();
        if (comingKept.Count >= Magazine.MinComing)
            rows.Add(new DiscoverRow(DiscoverReason.Coming, "coming", Magazine.ComingRow, Magazine.ComingWhy, comingKept.Select(x => x.Title).ToList())
            { Notes = comingKept.ToDictionary(x => x.Title.Key, x => x.Why) });

        var trends = new List<DiscoverTitle>();
        foreach (var answer in trending) if (await answer is { } week) trends.AddRange(Discovery.Titles(week));
        trends = trends.Where(x => !owned.Contains(x.Key) && x.Poster is not null && !x.Coming(today)).DistinctBy(x => x.Key).ToList();
        var moodsKept = moodRows.Where(x => x.Answer is not null)
            .Select(x => new DiscoverMood(x.Key, x.Name, Discovery.Titles(x.Answer!.Value).Where(t => !owned.Contains(t.Key) && t.Poster is not null && !t.Coming(today)).Take(Discovery.RowSize).ToList()))
            .Where(x => x.Titles.Count > 0).ToList();

        if (rows.Count == 0 && trends.Count == 0 && failures.Count > 0) throw new DiscoverException(DiscoverProblem.Unreachable, failures[0]);
        var page = new DiscoverPage(null, null, rows, owned)
        {
            Picks = picks, Sagas = sagaCards, Trending = trends, Coming = comingKept, Moods = moodsKept, Films = films.Count, Shows = series.Count, Genre = genre,
        };
        var pick = Magazine.Issue(page, DiscoverKind.All, today).Pick;
        return page with { Hero = pick?.Title ?? rows.SelectMany(x => x.Titles).FirstOrDefault(x => x.Backdrop is not null && !x.Coming(today)), HeroWhy = pick?.Why };
    }

    private static string? Text(JsonElement x, string name) =>
        x.ValueKind == JsonValueKind.Object && x.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 1 } s ? s : null;

    /// <summary>A film's or a series' page: its length (an episode's), genres, trailer; null when TMDB does not know it.</summary>
    public static async Task<DiscoverDetail?> DetailAsync(JellyfinClient client, int id, CancellationToken ct, bool show = false)
    {
        var language = Discovery.Language;
        var answer = await client.TmdbAsync(show ? $"/3/tv/{id}" : $"/3/movie/{id}",
            new Dictionary<string, string> { ["language"] = language, ["append_to_response"] = show ? "videos,content_ratings" : "videos,release_dates" }, ct);
        return answer is { } found ? Discovery.Detail(found, language[^2..], show) : null;
    }

    /// <summary>The page's words for a problem.</summary>
    public static (string Title, string Text) Words(DiscoverProblem problem) => problem switch
    {
        DiscoverProblem.OldExtension => (L("Découvrir demande l’extension Mira 0.9.20", "Discover needs Mira’s extension 0.9.20"),
            L("Ton serveur Jellyfin a une version plus ancienne. Mets-la à jour puis redémarre Jellyfin, et Découvrir se remplit.", "Your Jellyfin server has an older one. Update it and restart Jellyfin, and Discover fills itself.")),
        _ => (L("Découvrir ne joint pas TMDB pour l’instant", "Discover can’t reach TMDB right now"),
            L("Ton serveur Jellyfin demande ces titres à TMDB, qui n’a pas répondu. Ta bibliothèque n’est pas touchée.", "Your Jellyfin server asks TMDB for these titles, and TMDB didn’t answer. Your library isn’t affected.")),
    };

    /// <summary>The words when the library has nothing to start from (no film TMDB knows) and nothing came out either.</summary>
    public static (string Title, string Text) Empty => (L("Rien à proposer pour l’instant", "Nothing to suggest yet"),
        L("Découvrir part des films de ta bibliothèque : réalisateurs, acteurs, sagas. Ajoute quelques films et reviens.", "Discover starts from your library’s films: directors, actors, sagas. Add a few films and come back."));
}
