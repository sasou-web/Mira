using System.Globalization;

namespace Mira.Core.Discover;

/// <summary>The tabs of « Discover »: everything, films, series, anime (Japanese animation, films and series).</summary>
public enum DiscoverKind { All, Movies, Shows, Anime }

/// <summary>A title and why it is offered (« By Makoto Shinkai », « Because you watched Totoro », « Next in Spider-Verse »).</summary>
public sealed record DiscoverPick(DiscoverTitle Title, string Why);

/// <summary>
/// A saga the library has part of: how many it has, how many are out, the first part it lacks (the card opens it) and the
/// saga's own backdrop when TMDB has one.
/// </summary>
public sealed record DiscoverSagaCard(int TmdbId, string Name, int Owned, int Out, DiscoverTitle Next, string? Backdrop);

/// <summary>The person « in focus »: the one the library has most films of, those it lacks, and how many of them are out.</summary>
public sealed record DiscoverFocus(DiscoverPerson Person, IReadOnlyList<DiscoverTitle> Titles, int Left);

/// <summary>A mood (« Hidden gems », « Under 100 minutes »): TMDB's films for it, those the library has left out.</summary>
public sealed record DiscoverMood(string Key, string Name, IReadOnlyList<DiscoverTitle> Titles)
{
    /// <summary>The title whose picture the mood's tile shows (<see cref="Magazine.Issue"/>): never a picture already higher on the page.</summary>
    public DiscoverTitle? Cover { get; init; }
}

/// <summary>
/// The page as one tab shows it (ogsas, maquette A « La une », 2026-12-10): this week's pick, a saga to complete and the
/// week's number one beside it, the Top 10 of the week the library lacks, a person in focus, rows (recommendations, sagas,
/// people, genres, series, anime), what comes out, moods.
/// </summary>
public sealed record DiscoverIssue(DiscoverKind Kind, DiscoverPick? Pick, DiscoverSagaCard? Saga, DiscoverPick? Trending, IReadOnlyList<DiscoverTitle> Top,
    DiscoverFocus? Focus, IReadOnlyList<DiscoverRow> Rows, IReadOnlyList<DiscoverPick> Coming, IReadOnlyList<DiscoverMood> Moods)
{
    public bool Empty => Pick is null && Top.Count == 0 && Focus is null && Rows.Count == 0 && Coming.Count == 0 && Moods.Count == 0;
}

/// <summary>The rules that make « La une » from what was read: which title leads the week, what each tab keeps.</summary>
public static class Magazine
{
    /// <summary>A row holds at least this many (never one poster alone); what comes out, two; a mood, six; the Top 10, five.</summary>
    public const int MinRow = 3, MinComing = 2, MinMood = 6, MinTop = 5;
    /// <summary>The pick of the week: rated by this many people at least (a known film, never an obscure one by chance).</summary>
    public const int PickVotes = 200;
    /// <summary>Titles of what comes out, at most; of the Top 10; of the person in focus.</summary>
    public const int MaxComing = 8, TopSize = 10, FocusSize = 8;

    /// <summary>Whether a title belongs to a tab: anime apart from films and series.</summary>
    public static bool Matches(DiscoverTitle title, DiscoverKind kind) => kind switch
    {
        DiscoverKind.Movies => !title.Show && !title.Anime,
        DiscoverKind.Shows => title.Show && !title.Anime,
        DiscoverKind.Anime => title.Anime,
        _ => true,
    };

    /// <summary>The Monday of <paramref name="today"/>'s week: the page is « the week of » it, its pick changes with it.</summary>
    public static DateOnly Week(DateOnly today) => today.AddDays(-(((int)today.DayOfWeek + 6) % 7));

    /// <summary>
    /// This week's pick among <paramref name="picks"/> (titles of the library's people, sagas and recommendations): out, with
    /// a backdrop and a summary, known (<see cref="PickVotes"/>); scored by TMDB's rating weighed by how many rated it, a title
    /// several reasons point to counting more. Among the best (within 85 % of the first, five at most), one per week: the page
    /// changes on Monday, never between two visits of the same week.
    /// </summary>
    public static DiscoverPick? Pick(IEnumerable<DiscoverPick> picks, DiscoverKind kind, DateOnly today)
    {
        var scored = picks.Where(x => Matches(x.Title, kind) && !x.Title.Coming(today) && x.Title.Backdrop is not null && x.Title.Overview is { Length: > 0 } && x.Title.Votes >= PickVotes)
            .GroupBy(x => x.Title.Key)
            .Select(g => (Pick: g.First(), Score: g.First().Title.Rating * Math.Log10(g.First().Title.Votes) * (1 + 0.1 * (g.Count() - 1))))
            .OrderByDescending(x => x.Score).ThenBy(x => x.Pick.Title.Key).ToList();
        if (scored.Count == 0) return null;
        var pool = scored.TakeWhile(x => x.Score >= scored[0].Score * 0.85).Take(5).ToList();
        var week = ISOWeek.GetWeekOfYear(today.ToDateTime(TimeOnly.MinValue)) + ISOWeek.GetYear(today.ToDateTime(TimeOnly.MinValue)) * 53;
        return pool[week % pool.Count].Pick;
    }

    /// <summary>
    /// The page for one tab: each block keeps what belongs to it, a block too thin to stand is left out. A title shows once
    /// (the pick came back in its director's row, on ogsas's PC, 2026-12-24): the rows skip what the page has above them, and
    /// leave to « Coming soon » what it shows. The Top 10 stays whole (a ranking), the sagas' row too (it says what is missing),
    /// and a row that would be too thin without them keeps its own.
    /// </summary>
    public static DiscoverIssue Issue(DiscoverPage page, DiscoverKind kind, DateOnly today)
    {
        var pick = Pick(page.Picks, kind, today);
        if (pick is null && kind == DiscoverKind.All && page.Trending.FirstOrDefault(x => x.Backdrop is not null && x.Overview is { Length: > 0 } && !x.Coming(today)) is { } first)
            pick = new DiscoverPick(first, TrendingWhy);
        var saga = page.Sagas.FirstOrDefault(x => Matches(x.Next, kind));
        var top = page.Trending.Where(x => Matches(x, kind) && !x.Coming(today)).Take(TopSize).ToList();
        if (top.Count < MinTop) top = [];
        var number1 = page.Trending.FirstOrDefault(x => Matches(x, kind) && x.Key != pick?.Title.Key && x.Backdrop is not null && !x.Coming(today));
        var trending = number1 is null ? null : new DiscoverPick(number1, TrendingSide);
        var coming = page.Coming.Where(x => Matches(x.Title, kind)).Take(MaxComing).ToList();
        if (coming.Count < MinComing) coming = [];
        var placed = top.Concat(coming.Select(x => x.Title)).Select(x => x.Key).ToHashSet();
        foreach (var title in new[] { pick?.Title, saga?.Next, trending?.Title }) if (title is not null) placed.Add(title.Key);
        DiscoverFocus? focus = null;
        var rows = new List<DiscoverRow>();
        foreach (var row in page.Rows)
        {
            if (row.Reason == DiscoverReason.Coming) continue;
            var titles = row.Titles.Where(x => Matches(x, kind)).ToList();
            if (titles.Count < MinRow) continue;
            var left = row.Reason == DiscoverReason.Collection ? titles : titles.Where(x => !placed.Contains(x.Key)).ToList();
            if (left.Count < MinRow) left = titles;
            // The first person with enough films left becomes the page's « in focus », the others stay rows.
            if (focus is null && row is { Reason: DiscoverReason.Person, Person: { } person })
                focus = new DiscoverFocus(person, left.Take(FocusSize).ToList(), titles.Count(x => !x.Coming(today)));
            else rows.Add(row with { Titles = left });
        }
        var moods = kind is DiscoverKind.All or DiscoverKind.Movies ? page.Moods.Where(x => x.Titles.Count >= MinMood).ToList() : [];
        // Each mood's picture: one the page above does not already show (the pick, the saga, the week's number one, what
        // comes out) nor another mood (Dell, 2026-12-11: « Mind-bending » showed the pick's picture again).
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var picture in new[] { pick?.Title.Backdrop, saga?.Backdrop, saga?.Next.Backdrop, trending?.Title.Backdrop }.Concat(coming.Select(x => x.Title.Backdrop)))
            if (picture is not null) used.Add(picture);
        moods = moods.Select(mood =>
        {
            var cover = mood.Titles.FirstOrDefault(x => x.Backdrop is { } b && !used.Contains(b)) ?? mood.Titles.FirstOrDefault(x => x.Backdrop is not null) ?? mood.Titles[0];
            if (cover.Backdrop is { } taken) used.Add(taken);
            return mood with { Cover = cover };
        }).ToList();
        return new DiscoverIssue(kind, pick, saga, trending, top, focus, rows, coming, moods);
    }

    // ——— What a library starts from ———

    /// <summary>
    /// The titles « Because you watched » starts from: films watched or liked, the last watched first (<paramref name="films"/>
    /// of them), and series begun or liked (<paramref name="shows"/>); only their TMDB id ever leaves the server.
    /// </summary>
    public static List<(MediaItem Item, int TmdbId)> Seeds(IEnumerable<MediaItem> items, int films = 2, int shows = 1)
    {
        IEnumerable<(MediaItem Item, int TmdbId)> Of(IEnumerable<MediaItem> list, int count) => list
            .Where(x => x.UserData.Played || x.UserData.IsFavorite || x.UserData.PlayedPercentage > 0)
            .Select(x => (Item: x, Id: Discovery.TmdbId(x))).Where(x => x.Id is not null)
            .OrderByDescending(x => x.Item.UserData.LastPlayedDate ?? DateTimeOffset.MinValue).ThenByDescending(x => x.Item.UserData.IsFavorite).ThenBy(x => x.Item.Name, StringComparer.OrdinalIgnoreCase)
            .Take(count).Select(x => (x.Item, x.Id!.Value));
        var all = items.ToList();
        return [.. Of(all.Where(x => x.Type == "Movie"), films), .. Of(all.Where(x => x.Type == "Series"), shows)];
    }

    // TMDB numbers series' genres apart where they differ from films' (« Action & Adventure », « Sci-Fi & Fantasy »).
    private static readonly Dictionary<int, int> ShowGenres = new() { [28] = 10759, [12] = 10759, [878] = 10765, [14] = 10765, [10752] = 10768 };
    // The genres only series have, by the names TMDB and TheTVDB give them, without case nor accents (GenreGroups.Key).
    private static readonly Dictionary<string, int> ShowNames = new(StringComparer.Ordinal)
    {
        ["actionadventure"] = 10759, ["actionaventure"] = 10759, ["scififantasy"] = 10765, ["sciencefictionfantasy"] = 10765, ["sciencefictionfantastique"] = 10765, ["sciencefiction"] = 10765,
        ["warpolitics"] = 10768, ["guerrepolitique"] = 10768, ["kids"] = 10762, ["enfants"] = 10762, ["news"] = 10763, ["actualites"] = 10763,
        ["reality"] = 10764, ["telerealite"] = 10764, ["soap"] = 10766, ["feuilleton"] = 10766, ["talk"] = 10767, ["talkshow"] = 10767,
    };
    /// <summary>TMDB's number, among series' genres, of one named by Jellyfin (« Sci-Fi & Fantasy », « Science Fiction », « Fantasy »: the same one); null when unknown.</summary>
    public static int? ShowGenreId(string name) =>
        ShowNames.TryGetValue(GenreGroups.Key(name), out var id) ? id : Discovery.GenreId(name) is { } film ? ShowGenres.GetValueOrDefault(film, film) : null;
    /// <summary>
    /// The genre of most of the library's series, as TMDB numbers series' genres; null when none is known. Each genre brought
    /// to that number first, then counted once per series: eight « Sci-Fi & Fantasy » lost to three comedies.
    /// </summary>
    public static (string Name, int Id)? TopShowGenre(IEnumerable<MediaItem> series) =>
        series.SelectMany(x => x.Genres.Select(name => (Name: name, Id: ShowGenreId(name))).Where(g => g.Id is not null).DistinctBy(g => g.Id))
            .GroupBy(g => g.Id!.Value).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Select(g => ((string, int)?)(Discovery.GenreName(g.Key, g.First().Name), g.Key)).FirstOrDefault();

    /// <summary>Whether the library has anime: a series or a film Jellyfin files under « Anime », or animated series.</summary>
    public static bool HasAnime(IEnumerable<MediaItem> items) =>
        items.Any(x => x.Genres.Any(g => string.Equals(g.Trim(), "Anime", StringComparison.OrdinalIgnoreCase))
            || (x.Type == "Series" && x.Genres.Any(g => Discovery.GenreId(g) == 16)));

    /// <summary>
    /// The moods (films only): TMDB's discover with fixed parameters, the most popular first. None says anything of the
    /// library: the same for everyone, only what it has is left out.
    /// </summary>
    public static IReadOnlyList<(string Key, string Name, Dictionary<string, string> Query)> Moods =>
    [
        ("tense", L("À couper le souffle", "Edge of your seat"), new() { ["with_genres"] = "53", ["vote_count.gte"] = "800" }),
        ("smile", L("Pour sourire", "Feel-good"), new() { ["with_genres"] = "35", ["without_genres"] = "27,18,53", ["vote_count.gte"] = "800" }),
        ("twist", L("Qui retournent la tête", "Mind-bending"), new() { ["with_genres"] = "878|9648", ["vote_count.gte"] = "800" }),
        ("short", L("Moins de 100 minutes", "Under 100 minutes"), new() { ["with_runtime.gte"] = "60", ["with_runtime.lte"] = "100", ["vote_count.gte"] = "1500" }),
        ("gems", L("Pépites méconnues", "Hidden gems"), new() { ["vote_average.gte"] = "7.5", ["vote_count.gte"] = "300", ["vote_count.lte"] = "3000" }),
    ];

    // ——— Texts ———
    public static string Title => L("Découvrir", "Discover");
    public static string WeekOf(DateOnly today) => L($"Semaine du {Lang.Day(Week(today).ToDateTime(TimeOnly.MinValue))}", $"Week of {Lang.Day(Week(today).ToDateTime(TimeOnly.MinValue))}");
    public static string PickedFrom(int films, int shows) => shows > 0
        ? L($"choisis parmi tes {Count(films, "film", "films", "film", "films")} et {Count(shows, "série", "séries", "show", "shows")}", $"picked from your {Count(films, "film", "films", "film", "films")} and {Count(shows, "série", "séries", "show", "shows")}")
        : L($"choisis parmi tes {Count(films, "film", "films", "film", "films")}", $"picked from your {Count(films, "film", "films", "film", "films")}");
    public static string Kind(DiscoverKind kind) => kind switch
    {
        DiscoverKind.Movies => L("Films", "Movies"),
        DiscoverKind.Shows => L("Séries", "Shows"),
        DiscoverKind.Anime => L("Anime", "Anime"),
        _ => L("Tout", "All"),
    };
    public static string PickKicker => L("LE CHOIX DE LA SEMAINE", "THIS WEEK’S PICK");
    public static string By(DiscoverPerson person) => person.Director ? L(Elision.De(person.Name, start: true), $"By {person.Name}") : L($"Avec {person.Name}", $"With {person.Name}");
    public static string Because(string name) => L($"Parce que tu as regardé {name}", $"Because you watched {name}");
    public static string PartOf(string saga) => L($"Dans la saga {saga}", $"Part of {saga}");
    public static string NextIn(string saga) => L($"La suite {Elision.De(saga)}", $"Next in {saga}");
    public static string InCinemas => L("Au cinéma", "In cinemas");
    public static string TrendingWhy => L("Le plus regardé cette semaine", "Most watched this week");
    public static string SagaKicker => L("UNE SAGA À COMPLÉTER", "A SAGA TO COMPLETE");
    public static string SagaLine(DiscoverSagaCard saga) => L($"Tu en as {saga.Owned} sur {saga.Out}. ", $"You have {saga.Owned} of {saga.Out}. ")
        + L($"{saga.Next.Name} t’attend.", $"{saga.Next.Name} is waiting.");
    public static string TrendingKicker => L("TOUT LE MONDE LE REGARDE", "EVERYONE IS WATCHING");
    public static string TrendingSide => L("N° 1 cette semaine parmi ce que tu n’as pas", "No. 1 this week among titles you don’t have");
    public static string TopRow => L("Le Top 10 que tu n’as pas", "Top 10 you don’t have");
    public static string TopWhy => L("Cette semaine, partout", "This week, everywhere");
    public static string FocusKicker(DiscoverPerson person) => person.Director ? L("RÉALISATEUR À L’HONNEUR", "DIRECTOR IN FOCUS") : L("À L’HONNEUR", "IN FOCUS");
    public static string FocusLine(DiscoverFocus focus) =>
        // Two films at least: a person counts from Discovery.PersonFrom.
        L($"Tu as {focus.Person.Owned} de ses films.", $"You have {focus.Person.Owned} of their films.")
        + (focus.Left > 0 ? " " + L($"{Count(focus.Left, "autre à voir", "autres à voir", "more to see", "more to see")}.", $"{focus.Left} more to see.") : "");
    public static string SagasRow => L("Tes sagas à compléter", "Complete your sagas");
    public static string SagasWhy(int count) => L($"Ce qui manque à {Count(count, "saga", "sagas", "saga", "sagas")}", $"Missing from {Count(count, "saga", "sagas", "saga", "sagas")}");
    public static string ComingRow => L("Bientôt", "Coming soon");
    public static string ComingWhy => L("Des personnes et des sagas de ta bibliothèque", "From people and sagas of your library");
    public static string MoodRow => L("Une envie ?", "Pick a mood");
    public static string MoodCount(DiscoverMood mood) => Count(mood.Titles.Count, "titre", "titres", "title", "titles");
    public static string ShowsRow(string genre) => L($"Séries populaires : {genre}", $"Popular {genre} shows");
    public static string ShowsWhy => L("Le genre de la plupart de tes séries", "The genre of most of your shows");
    public static string AnimeRow => L("Anime populaires", "Popular anime");
    public static string AnimeWhy => L("Séries du Japon que tu n’as pas", "Series from Japan you don’t have");
    /// <summary>The date on a card of what comes out (« DEC 18 », « 18 DÉC. »), « SOON » without one.</summary>
    public static string Badge(DiscoverTitle title) => title.Release is { } date
        ? date.ToDateTime(TimeOnly.MinValue).ToString(Lang.IsFrench ? "d MMM" : "MMM d", Lang.Culture).ToUpper(Lang.Culture)
        : L("BIENTÔT", "SOON");
    /// <summary>The line under a poster: the year and TMDB's score (« 2024 · ★ 8.3 »), when it comes out for one to come.</summary>
    public static string CardLine(DiscoverTitle title, DateOnly today) =>
        title.Coming(today) || title.Votes < Discovery.MinVotes || title.Rating <= 0 ? Discovery.Line(title, today)
        : $"{Discovery.Line(title, today)}  ·  ★ {title.Rating.ToString("0.0", Lang.Culture)}".TrimStart(' ', '·');
}
