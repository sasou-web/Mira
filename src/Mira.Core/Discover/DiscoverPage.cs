using System.Globalization;
using System.Net;
using System.Text.Json;

namespace Mira.Core.Discover;

/// <summary>What the page shows: the film at its top, its rows, the TMDB ids the library has (never « Get »).</summary>
public sealed record DiscoverPage(DiscoverTitle? Hero, string? HeroWhy, IReadOnlyList<DiscoverRow> Rows, IReadOnlySet<int> Owned);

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
    /// <summary>Rows of sagas, at most (the ones the library has most of).</summary>
    public const int MaxSagas = 3;

    public static async Task<DiscoverPage> LoadAsync(JellyfinClient client, DateOnly today, CancellationToken ct)
    {
        if (!await client.DiscoverAvailableAsync(ct)) throw new DiscoverException(DiscoverProblem.OldExtension);
        var films = await client.DiscoverFilmsAsync(ct);
        var owned = Discovery.Owned(films);
        var language = Discovery.Language;
        var region = language[^2..];
        var failures = new List<Exception>();

        async Task<JsonElement?> Ask(string path, Dictionary<string, string> query)
        {
            query["language"] = language;
            try { return await client.TmdbAsync(path, query, ct); }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException && !ct.IsCancellationRequested) { lock (failures) failures.Add(ex); return null; }
        }

        // The people: their TMDB id from Jellyfin's record of them, then their films.
        var people = Discovery.People(films);
        var personAnswers = people.Select(async person =>
        {
            int? id = null;
            try { id = (await client.PersonAsync(person.Name, ct)) is { } found ? Discovery.PersonTmdb(found) : null; }
            catch (Exception ex) when (ex is HttpRequestException or JsonException && !ct.IsCancellationRequested) { lock (failures) failures.Add(ex); }
            return (Person: person, Answer: id is { } tmdb ? await Ask($"/3/person/{tmdb}/movie_credits", []) : null);
        }).ToList();
        var sagas = Discovery.Sagas(films).Take(MaxSagas).Select(async saga => (Saga: saga, Answer: await Ask($"/3/collection/{saga.TmdbId}", []))).ToList();
        var genre = Discovery.TopGenre(films);
        var popular = genre is { } g ? Ask("/3/discover/movie", new() { ["with_genres"] = g.Id.ToString(CultureInfo.InvariantCulture), ["sort_by"] = "popularity.desc", ["vote_count.gte"] = "200" }) : Task.FromResult<JsonElement?>(null);
        var coming = Ask("/3/movie/upcoming", new() { ["region"] = region });
        var personRows = await Task.WhenAll(personAnswers);
        var sagaRows = await Task.WhenAll(sagas);
        await Task.WhenAll(popular, coming);

        var shown = new HashSet<int>();
        var rows = new List<DiscoverRow>();
        void Add(DiscoverReason reason, string key, string title, string why, IEnumerable<DiscoverTitle> titles)
        {
            var kept = Discovery.Keep(titles, owned, shown, reason, today);
            if (kept.Count > 0) rows.Add(new DiscoverRow(reason, key, title, why, kept));
        }
        var personBuilt = personRows.Where(x => x.Answer is not null).Select(x => (x.Person, Titles: Discovery.Credits(x.Answer!.Value, x.Person.Director))).ToList();
        // A person first, then the sagas (a missing part is the surest wish), the other people, the genre, what comes.
        foreach (var (person, titles) in personBuilt.Take(1)) Add(DiscoverReason.Person, "person:" + person.Name, Discovery.PersonRow(person.Name), Discovery.PersonWhy(person.Owned, person.Director), titles);
        foreach (var (saga, answer) in sagaRows.Where(x => x.Answer is not null))
            Add(DiscoverReason.Collection, "saga:" + saga.TmdbId, Discovery.SagaRow(Discovery.SagaName(answer!.Value) ?? ""), Discovery.SagaWhy(saga.Owned), Discovery.Titles(answer.Value, "parts"));
        foreach (var (person, titles) in personBuilt.Skip(1)) Add(DiscoverReason.Person, "person:" + person.Name, Discovery.PersonRow(person.Name), Discovery.PersonWhy(person.Owned, person.Director), titles);
        if (genre is { } named && await popular is { } genreAnswer) Add(DiscoverReason.Genre, "genre:" + named.Id, Discovery.GenreRow(named.Name), Discovery.GenreWhy, Discovery.Titles(genreAnswer));
        if (await coming is { } comingAnswer) Add(DiscoverReason.Coming, "coming", Discovery.ComingRow, Discovery.ComingWhy, Discovery.Titles(comingAnswer));

        if (rows.Count == 0 && failures.Count > 0) throw new DiscoverException(DiscoverProblem.Unreachable, failures[0]);
        var hero = Discovery.Hero(rows, today);
        // Said above its name: the row it leads (« More from Hayao Miyazaki », « Complete: … »).
        var heroWhy = hero is null ? null : rows.First(r => r.Titles.Contains(hero)).Title;
        return new DiscoverPage(hero, heroWhy, rows, owned);
    }

    /// <summary>A film's page: its length, genres, trailer; null when TMDB does not know it.</summary>
    public static async Task<DiscoverDetail?> DetailAsync(JellyfinClient client, int id, CancellationToken ct)
    {
        var language = Discovery.Language;
        var answer = await client.TmdbAsync($"/3/movie/{id}", new Dictionary<string, string> { ["language"] = language, ["append_to_response"] = "videos,release_dates" }, ct);
        return answer is { } found ? Discovery.Detail(found, language[^2..]) : null;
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
