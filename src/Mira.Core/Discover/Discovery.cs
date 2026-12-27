using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Mira.Core.Discover;

/// <summary>
/// A film the library does not have, as TMDB describes it (through Mira's extension: <see cref="TmdbPaths"/>).
/// <paramref name="Poster"/> and <paramref name="Backdrop"/>: TMDB's file names (« /abc.jpg »), to ask at a width
/// (<see cref="TmdbPaths.Picture"/>). <paramref name="Popularity"/>: TMDB's, to order; <paramref name="Votes"/>: how many
/// rated it (a title nobody rated is left out of « More from »).
/// </summary>
/// <paramref name="Show"/>: a series (TMDB's « tv »), whose ids are counted apart from the films'.
public sealed record DiscoverTitle(int Id, string Name, string? OriginalName, DateOnly? Release, string? Overview, string? Poster, string? Backdrop,
    double Rating, int Votes, double Popularity, IReadOnlyList<int> Genres, string? Language, bool Show = false)
{
    public int? Year => Release?.Year;
    /// <summary>One number for a film or a series: TMDB numbers them apart (film 129 and series 129 are two titles), a series counts negative.</summary>
    public int Key => Show ? -Id : Id;
    /// <summary>Japanese animation, film or series: the « Anime » tab.</summary>
    public bool Anime => Language == "ja" && Genres.Contains(16);
    /// <summary>Not out yet (or with no date): « Remind me », never « Get ».</summary>
    public bool Coming(DateOnly today) => Release is not { } date || date > today;
}

/// <summary>What a film's page adds: its length, its genres by name, who directed it, its trailer on YouTube, its IMDb id.</summary>
/// A series': the length of an episode, who created it (in <paramref name="Directors"/>), its number of seasons.
public sealed record DiscoverDetail(DiscoverTitle Title, int? Runtime, IReadOnlyList<string> GenreNames, IReadOnlyList<string> Directors, string? Trailer, string? Imdb,
    string? Tagline, string? Certification)
{
    public int? Seasons { get; init; }
}

/// <summary>
/// Why a row is there: films of a person the library has several of, the rest of a saga, a genre it likes, what comes out,
/// what TMDB recommends after a title watched, this week's trends, a mood.
/// </summary>
public enum DiscoverReason { Person, Collection, Genre, Coming, Because, Trending, Mood }

/// <summary>
/// A row of the page: its title, the line that says why (« You have 6 of their films »), its films; a person's row names
/// them (<see cref="Person"/>: « in focus »), a row of what comes out says why for each (<see cref="Notes"/>, by <see cref="DiscoverTitle.Key"/>).
/// </summary>
public sealed record DiscoverRow(DiscoverReason Reason, string Key, string Title, string Why, IReadOnlyList<DiscoverTitle> Titles)
{
    public DiscoverPerson? Person { get; init; }
    public IReadOnlyDictionary<int, string>? Notes { get; init; }
}

/// <summary>A person the library has several films of (director, or an actor in the first billing): Jellyfin's id, TMDB's, how many.</summary>
/// <see cref="Photo"/>: the tag of their picture on Jellyfin, when it has one (« in focus » shows it).
public sealed record DiscoverPerson(string Name, string? JellyfinId, int? TmdbId, int Owned, bool Director)
{
    public string? Photo { get; init; }
}

/// <summary>A saga TMDB knows, from the « TmdbCollection » id Jellyfin keeps on its films; how many the library has.</summary>
public sealed record DiscoverSaga(int TmdbId, int Owned, string? Name);

/// <summary>
/// « Discover » (maquette A « La vitrine », chosen by ogsas on 2026-12-04): what to ask TMDB from what the library has,
/// how to read its answers, which films to show and in which rows. Films only: a series is never offered (a whole series
/// is not one download, and its seasons come from « Get season » on its own page).
/// </summary>
public static class Discovery
{
    /// <summary>Films per row, at most; rows of people, at most; a person counts from this many films in the library.</summary>
    public const int RowSize = 20, MaxPeople = 4, PersonFrom = 2;
    /// <summary>A person's film rated by fewer than this many is left out (shorts, music videos, early films nobody saw).</summary>
    public const int MinVotes = 50;

    /// <summary>The fields Discover reads from the library's films.</summary>
    public const string Fields = "ProviderIds,People,Genres";

    // TMDB's genres of films, by the names Jellyfin gives them (English and French, as TMDB names them in each language).
    private static readonly Dictionary<string, int> GenreIds = new(StringComparer.Ordinal)
    {
        ["action"] = 28, ["adventure"] = 12, ["aventure"] = 12, ["animation"] = 16, ["comedy"] = 35, ["comedie"] = 35, ["crime"] = 80,
        ["documentary"] = 99, ["documentaire"] = 99, ["drama"] = 18, ["drame"] = 18, ["family"] = 10751, ["familial"] = 10751,
        ["fantasy"] = 14, ["fantastique"] = 14, ["history"] = 36, ["histoire"] = 36, ["horror"] = 27, ["horreur"] = 27, ["music"] = 10402,
        ["musique"] = 10402, ["mystery"] = 9648, ["mystere"] = 9648, ["romance"] = 10749, ["science fiction"] = 878, ["science-fiction"] = 878,
        ["thriller"] = 53, ["war"] = 10752, ["guerre"] = 10752, ["western"] = 37,
    };

    /// <summary>TMDB's language for the account's: its texts and titles in French or English.</summary>
    public static string Language => Lang.IsFrench ? "fr-FR" : "en-US";

    /// <summary>A film's TMDB id as Jellyfin keeps it, null when it has none.</summary>
    public static int? TmdbId(MediaItem item, string key = "Tmdb") =>
        item.ProviderIds?.FirstOrDefault(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase)).Value is { } id
        && int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;

    /// <summary>The titles the library has (<see cref="DiscoverTitle.Key"/>: a series negative): never offered.</summary>
    public static HashSet<int> Owned(IEnumerable<MediaItem> items) =>
        items.Select(x => TmdbId(x) is { } id ? x.Type == "Series" ? -id : id : (int?)null).OfType<int>().ToHashSet();

    /// <summary>
    /// The people the library has at least <see cref="PersonFrom"/> films of, the most first (<see cref="MaxPeople"/>):
    /// directors, then actors billed among a film's first three. A person on a film twice (director and actor) counts once.
    /// </summary>
    public static List<DiscoverPerson> People(IEnumerable<MediaItem> films)
    {
        var count = new Dictionary<string, (string Name, string? Id, HashSet<string> Films, bool Director)>(StringComparer.OrdinalIgnoreCase);
        foreach (var film in films)
        {
            var credited = film.People.Where(x => string.Equals(x.Type, "Director", StringComparison.OrdinalIgnoreCase)).Select(x => (Person: x, Director: true))
                .Concat(film.People.Where(x => string.Equals(x.Type, "Actor", StringComparison.OrdinalIgnoreCase)).Take(3).Select(x => (Person: x, Director: false)));
            foreach (var (person, director) in credited)
            {
                if (string.IsNullOrWhiteSpace(person.Name)) continue;
                var key = person.Id is { Length: > 0 } id ? id : person.Name;
                if (!count.TryGetValue(key, out var seen)) count[key] = seen = (person.Name, person.Id, [], director);
                seen.Films.Add(film.Id);
                if (director && !seen.Director) count[key] = seen with { Director = true };
            }
        }
        return count.Values.Where(x => x.Films.Count >= PersonFrom)
            .OrderByDescending(x => x.Films.Count).ThenByDescending(x => x.Director).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .Take(MaxPeople).Select(x => new DiscoverPerson(x.Name, x.Id, null, x.Films.Count, x.Director)).ToList();
    }

    /// <summary>The sagas the library has films of (Jellyfin's « TmdbCollection »), the most first.</summary>
    public static List<DiscoverSaga> Sagas(IEnumerable<MediaItem> films) =>
        films.Select(x => TmdbId(x, "TmdbCollection")).OfType<int>().GroupBy(x => x)
            .Select(g => new DiscoverSaga(g.Key, g.Count(), null)).OrderByDescending(x => x.Owned).ThenBy(x => x.TmdbId).ToList();

    /// <summary>
    /// The genre of most of the library's films, as TMDB numbers it, named in Mira's language (<see cref="GenreName"/>: never
    /// Jellyfin's « Drame » in Mira in English); null when none is known.
    /// </summary>
    public static (string Name, int Id)? TopGenre(IEnumerable<MediaItem> films) =>
        films.SelectMany(x => x.Genres.Distinct(StringComparer.OrdinalIgnoreCase)).Select(x => (Name: x, Id: GenreId(x))).Where(x => x.Id is not null)
            .GroupBy(x => x.Id).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Select(g => ((string, int)?)(GenreName(g.Key!.Value, g.First().Name), g.Key!.Value)).FirstOrDefault();

    /// <summary>
    /// A TMDB genre's name in Mira's language, as TMDB names it in English and in French (films' and series' genres);
    /// <paramref name="fallback"/> for one it does not list.
    /// </summary>
    public static string GenreName(int id, string fallback) => id switch
    {
        28 => L("Action", "Action"),
        12 => L("Aventure", "Adventure"),
        16 => L("Animation", "Animation"),
        35 => L("Comédie", "Comedy"),
        80 => L("Crime", "Crime"),
        99 => L("Documentaire", "Documentary"),
        18 => L("Drame", "Drama"),
        10751 => L("Familial", "Family"),
        14 => L("Fantastique", "Fantasy"),
        36 => L("Histoire", "History"),
        27 => L("Horreur", "Horror"),
        10402 => L("Musique", "Music"),
        9648 => L("Mystère", "Mystery"),
        10749 => L("Romance", "Romance"),
        878 => L("Science-Fiction", "Science Fiction"),
        10770 => L("Téléfilm", "TV Movie"),
        53 => L("Thriller", "Thriller"),
        10752 => L("Guerre", "War"),
        37 => L("Western", "Western"),
        10759 => L("Action & Aventure", "Action & Adventure"),
        10765 => L("Science-Fiction & Fantastique", "Sci-Fi & Fantasy"),
        10768 => L("Guerre & Politique", "War & Politics"),
        10762 => L("Enfants", "Kids"),
        10763 => L("Actualités", "News"),
        10764 => L("Téléréalité", "Reality"),
        10766 => L("Feuilleton", "Soap"),
        10767 => L("Talk-show", "Talk"),
        _ => fallback,
    };

    /// <summary>
    /// A person's name in letters Mira's languages read: Jellyfin's when it has them, else TMDB's (person/{id}: its name or one
    /// of « also_known_as »), else Jellyfin's after all (Dell, 2026-12-11: « Director in focus » read « 梅津泰臣 » in Mira in English).
    /// </summary>
    public static string PersonName(string name, JsonElement? answer)
    {
        if (Latin(name) || answer is not { ValueKind: JsonValueKind.Object } found) return name;
        if (Text(found, "name") is { } tmdb && Latin(tmdb)) return tmdb;
        if (found.TryGetProperty("also_known_as", out var others) && others.ValueKind == JsonValueKind.Array)
            foreach (var other in others.EnumerateArray())
                if (other.ValueKind == JsonValueKind.String && other.GetString() is { } text && text.Trim().Length > 0 && Latin(text)) return text.Trim();
        return name;
    }

    /// <summary>Whether every letter of <paramref name="text"/> is a Latin one (accents included), so English or French readers can read it.</summary>
    public static bool Latin(string text) =>
        text.Any(char.IsLetter) && text.Where(char.IsLetter).All(c => c <= '\u024F' || c is >= '\u1E00' and <= '\u1EFF');

    /// <summary>TMDB's number of a genre named by Jellyfin (« Science Fiction », « Comédie »); null when unknown.</summary>
    public static int? GenreId(string name) => GenreIds.TryGetValue(Plain(name), out var id) ? id : null;

    private static string Plain(string text)
    {
        var plain = new StringBuilder();
        foreach (var c in text.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) plain.Append(c);
        return plain.ToString();
    }

    // ——— Reading TMDB's answers ———

    /// <summary>
    /// A film or a series of a list, of a saga's parts or of a person's credits; null when it is not one Mira can show (no
    /// title, adult, a person). <paramref name="show"/>: what an answer without « media_type » holds (a series' recommendations).
    /// </summary>
    public static DiscoverTitle? Title(JsonElement x) => Title(x, false);
    public static DiscoverTitle? Title(JsonElement x, bool? show)
    {
        if (x.ValueKind != JsonValueKind.Object || Int(x, "id") is not { } id || id <= 0) return null;
        if (x.TryGetProperty("adult", out var adult) && adult.ValueKind == JsonValueKind.True) return null;
        if (x.TryGetProperty("media_type", out var type) && type.ValueKind == JsonValueKind.String) show = type.GetString() switch { "movie" => false, "tv" => true, _ => null };
        if (show is not { } series) return null;
        if (Text(x, series ? "name" : "title") is not { } name) return null;
        var genres = x.TryGetProperty("genre_ids", out var ids) && ids.ValueKind == JsonValueKind.Array
            ? ids.EnumerateArray().Where(g => g.ValueKind == JsonValueKind.Number && g.TryGetInt32(out _)).Select(g => g.GetInt32()).ToList()
            : x.TryGetProperty("genres", out var named) && named.ValueKind == JsonValueKind.Array
                ? named.EnumerateArray().Select(g => g.ValueKind == JsonValueKind.Object ? Int(g, "id") : null).OfType<int>().ToList() : [];
        return new DiscoverTitle(id, name, Text(x, series ? "original_name" : "original_title") is { } original && original != name ? original : null,
            Date(x, series ? "first_air_date" : "release_date"), Text(x, "overview"),
            Text(x, "poster_path"), Text(x, "backdrop_path"), Number(x, "vote_average") ?? 0, Int(x, "vote_count") ?? 0, Number(x, "popularity") ?? 0, genres,
            Text(x, "original_language"), series);
    }

    /// <summary>The films of a list (« results »), of a saga (« parts ») or of a person (« cast » and « crew », once each).</summary>
    public static List<DiscoverTitle> Titles(JsonElement answer, string list = "results", bool show = false)
    {
        if (answer.ValueKind != JsonValueKind.Object || !answer.TryGetProperty(list, out var items) || items.ValueKind != JsonValueKind.Array) return [];
        return items.EnumerateArray().Select(x => Title(x, show)).OfType<DiscoverTitle>().DistinctBy(x => x.Key).ToList();
    }

    /// <summary>A person's films (TMDB's movie_credits): those they directed, and those they played in among the first billed.</summary>
    public static List<DiscoverTitle> Credits(JsonElement answer, bool director)
    {
        var films = new List<DiscoverTitle>();
        if (answer.ValueKind != JsonValueKind.Object) return films;
        if (director && answer.TryGetProperty("crew", out var crew) && crew.ValueKind == JsonValueKind.Array)
            films.AddRange(crew.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object && Text(x, "job") == "Director").Select(Title).OfType<DiscoverTitle>());
        if (answer.TryGetProperty("cast", out var cast) && cast.ValueKind == JsonValueKind.Array)
            films.AddRange(cast.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object && (director ? false : Int(x, "order") is < 6)).Select(Title).OfType<DiscoverTitle>());
        return films.DistinctBy(x => x.Id).ToList();
    }

    /// <summary>A film's page (movie/{id} with « videos,release_dates »): its trailer on YouTube, its rating in the country asked.</summary>
    public static DiscoverDetail? Detail(JsonElement answer, string region, bool show = false)
    {
        if (Title(answer, show) is not { } title) return null;
        var genres = answer.TryGetProperty("genres", out var g) && g.ValueKind == JsonValueKind.Array
            ? g.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.Object ? Text(x, "name") : null).OfType<string>().ToList() : [];
        string? trailer = null;
        if (answer.TryGetProperty("videos", out var videos) && videos.ValueKind == JsonValueKind.Object && videos.TryGetProperty("results", out var list) && list.ValueKind == JsonValueKind.Array)
            trailer = list.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object && Text(x, "site") == "YouTube" && Text(x, "type") == "Trailer" && YouTubeKey(Text(x, "key")))
                .OrderByDescending(x => x.TryGetProperty("official", out var o) && o.ValueKind == JsonValueKind.True).Select(x => Text(x, "key")).FirstOrDefault();
        string? rating = null;
        if (answer.TryGetProperty("release_dates", out var dates) && dates.ValueKind == JsonValueKind.Object && dates.TryGetProperty("results", out var countries) && countries.ValueKind == JsonValueKind.Array)
            rating = countries.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object && Text(x, "iso_3166_1") == region && x.TryGetProperty("release_dates", out var r) && r.ValueKind == JsonValueKind.Array)
                .SelectMany(x => x.GetProperty("release_dates").EnumerateArray()).Select(x => x.ValueKind == JsonValueKind.Object ? Text(x, "certification") : null).FirstOrDefault(x => x is { Length: > 0 and <= 8 });
        // A series: its rating among « content_ratings », its length that of an episode, who made it in place of who directed it.
        if (show && answer.TryGetProperty("content_ratings", out var ratings) && ratings.ValueKind == JsonValueKind.Object && ratings.TryGetProperty("results", out var rated) && rated.ValueKind == JsonValueKind.Array)
            rating = rated.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object && Text(x, "iso_3166_1") == region).Select(x => Text(x, "rating")).FirstOrDefault(x => x is { Length: > 0 and <= 8 });
        var runtime = Int(answer, "runtime") is > 0 and var minutes ? minutes
            : answer.TryGetProperty("episode_run_time", out var runs) && runs.ValueKind == JsonValueKind.Array
                ? runs.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Number && x.TryGetInt32(out var m) && m > 0).Select(x => (int?)x.GetInt32()).FirstOrDefault() : null;
        var makers = show && answer.TryGetProperty("created_by", out var created) && created.ValueKind == JsonValueKind.Array
            ? created.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.Object ? Text(x, "name") : null).OfType<string>().Take(2).ToList() : [];
        var seasons = show ? Int(answer, "number_of_seasons") : null;
        var imdb = Text(answer, "imdb_id") is { } i && i.StartsWith("tt", StringComparison.Ordinal) && i.Length <= 12 && i[2..].All(char.IsAsciiDigit) ? i : null;
        return new DiscoverDetail(title, runtime, genres, makers, trailer, imdb, Text(answer, "tagline"), rating) { Seasons = seasons is > 0 ? seasons : null };
    }

    /// <summary>A saga's name (collection/{id}).</summary>
    public static string? SagaName(JsonElement answer) => answer.ValueKind == JsonValueKind.Object ? Text(answer, "name") : null;

    /// <summary>A person's TMDB id from Jellyfin's record of them.</summary>
    public static int? PersonTmdb(MediaItem person) => TmdbId(person);

    private static bool YouTubeKey(string? key) => key is { Length: >= 6 and <= 20 } && key.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
    private static string? Text(JsonElement x, string name) => x.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { } s && s.Trim().Length > 0 ? s.Trim() : null;
    private static int? Int(JsonElement x, string name) => x.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : null;
    private static double? Number(JsonElement x, string name) => x.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var n) && double.IsFinite(n) ? n : null;
    private static DateOnly? Date(JsonElement x, string name) =>
        Text(x, name) is { } s && DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    // ——— The rows ———

    /// <summary>
    /// A row's films: those the library does not have, each once on the page (<paramref name="shown"/>, filled as rows are
    /// made), out ones before those to come for a person's or a genre's, the saga in its own order (by date), at most
    /// <see cref="RowSize"/>. A person's: rated by <see cref="MinVotes"/> people or more, the most known first.
    /// </summary>
    public static List<DiscoverTitle> Keep(IEnumerable<DiscoverTitle> titles, ISet<int> owned, ISet<int> shown, DiscoverReason reason, DateOnly today)
    {
        var left = titles.Where(x => !owned.Contains(x.Key) && !shown.Contains(x.Key) && x.Poster is not null);
        left = reason switch
        {
            DiscoverReason.Collection => left.OrderBy(x => x.Release ?? DateOnly.MaxValue).ThenBy(x => x.Id),
            DiscoverReason.Person => left.Where(x => x.Votes >= MinVotes || x.Coming(today)).OrderBy(x => x.Coming(today)).ThenByDescending(x => x.Votes).ThenBy(x => x.Id),
            DiscoverReason.Coming => left.Where(x => x.Coming(today)).OrderBy(x => x.Release ?? DateOnly.MaxValue).ThenBy(x => x.Id),
            // TMDB's own order: its recommendations and its trends, best first.
            DiscoverReason.Because or DiscoverReason.Trending => left.Where(x => !x.Coming(today)),
            _ => left.Where(x => !x.Coming(today)).OrderByDescending(x => x.Popularity).ThenBy(x => x.Id),
        };
        var kept = left.Take(RowSize).ToList();
        foreach (var x in kept) shown.Add(x.Key);
        return kept;
    }

    /// <summary>The film at the top of the page: the first of the first row that is out and has a backdrop; null when none.</summary>
    public static DiscoverTitle? Hero(IEnumerable<DiscoverRow> rows, DateOnly today) =>
        rows.SelectMany(x => x.Titles).FirstOrDefault(x => x.Backdrop is not null && !x.Coming(today));

    // ——— Texts ———
    public static string PersonRow(string name) => L($"Plus {Elision.De(name)}", $"More from {name}");
    public static string PersonWhy(int owned, bool director) => director
        ? L($"Tu as {owned} de ses films", $"You have {owned} of their films")
        : L($"Dans {owned} de tes films", $"In {owned} of your films");
    public static string SagaRow(string name) => L($"Pour compléter : {name}", $"Complete: {name}");
    public static string SagaWhy(int owned) => L($"Tu en as {owned}", $"You have {owned}");
    public static string GenreRow(string genre) => L($"Populaire en {genre}", $"Popular in {genre}");
    public static string GenreWhy => L("Le genre que tu regardes le plus", "Your most watched genre");
    public static string ComingRow => L("Bientôt au cinéma", "Coming soon");
    public static string ComingWhy => L("Les prochains mois", "The next few months");
    public static string NotOwned => L("PAS DANS TA BIBLIOTHÈQUE", "NOT IN YOUR LIBRARY");
    public static string Attribution => L("Titres et affiches de TMDB, demandés par ton serveur Jellyfin. Ce produit utilise l’API de TMDB sans être approuvé ni certifié par TMDB.",
        "Titles and posters from TMDB, fetched by your Jellyfin server. This product uses the TMDB API but is not endorsed or certified by TMDB.");
    public static string Coming(DiscoverTitle title) => title.Release is { } date ? L($"Sortie le {Lang.Date(date.ToDateTime(TimeOnly.MinValue))}", $"Out {Lang.Date(date.ToDateTime(TimeOnly.MinValue))}") : L("Date à venir", "Date to come");
    /// <summary>
    /// The search « Get » runs in Downloads: the film's original title when it is in Latin letters (as releases are named),
    /// else its name, then its year, as « Find a better version » asks (<see cref="TorLink.TitleUpgrade.Query"/>).
    /// </summary>
    public static string Query(DiscoverTitle title) =>
        // A series by its name only: its releases are named by season, never by the year it began.
        TorLink.TitleUpgrade.Query(new MediaItem { Type = "Movie", Name = title.Name, OriginalTitle = title.OriginalName, ProductionYear = title.Show ? null : title.Year });
    /// <summary>
    /// « Watch now » of a film Discover shows (<see cref="TorLink.WatchNow"/>): its name, year and original title, its length
    /// when known (to judge the releases), an anime when it is Japanese animation (searched among anime, as Downloads does).
    /// </summary>
    public static TorLink.WatchNowTarget WatchTarget(DiscoverTitle title, DiscoverDetail? detail) =>
        new(title.Name, title.Year, false, OriginalTitle: title.OriginalName, RuntimeTicks: detail?.Runtime is > 0 and var minutes ? minutes * TimeSpan.TicksPerMinute : null,
            Anime: title.Genres.Contains(16) && title.Language == "ja");
    /// <summary>The trailer's page on YouTube, opened in the browser at the click: never played in Mira.</summary>
    public static Uri? TrailerLink(string? key) => YouTubeKey(key) ? new Uri("https://www.youtube.com/watch?v=" + key) : null;
    /// <summary>
    /// The line under a film's name: its year (or when it comes out), its length, two genres, its rating in the country and
    /// TMDB's score, each only when known.
    /// </summary>
    public static string Facts(DiscoverTitle title, DiscoverDetail? detail, DateOnly today)
    {
        var parts = new List<string> { Line(title, today) };
        if (detail?.Seasons is > 0 and var seasons) parts.Add(Count(seasons, "saison", "saisons", "season", "seasons"));
        else if (detail?.Runtime is > 0 and var minutes) parts.Add(MediaItem.FormatDuration(TimeSpan.FromMinutes(minutes)));
        if (detail is { GenreNames.Count: > 0 }) parts.Add(string.Join(", ", detail.GenreNames.Take(2)));
        if (detail?.Certification is { Length: > 0 } rating) parts.Add(rating);
        if (title.Votes >= MinVotes && title.Rating > 0) parts.Add("★ " + title.Rating.ToString("0.0", Lang.Culture));
        return string.Join("  ·  ", parts.Where(x => x.Length > 0));
    }
    /// <summary>« Directed by … » under the summary of a film's page, when TMDB says who.</summary>
    public static string? DirectedBy(DiscoverDetail? detail) => detail is not { Directors.Count: > 0 } d ? null
        : d.Title.Show ? L($"Créée par {string.Join(", ", d.Directors.Take(2))}", $"Created by {string.Join(", ", d.Directors.Take(2))}")
        : L($"Réalisé par {string.Join(", ", d.Directors.Take(2))}", $"Directed by {string.Join(", ", d.Directors.Take(2))}");

    public static string Line(DiscoverTitle title, DateOnly today) => title.Coming(today) ? Coming(title) : title.Year?.ToString(CultureInfo.InvariantCulture) ?? "";
}
