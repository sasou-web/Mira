namespace Mira.Core;

/// <summary>
/// A series page's episodes as a grid of pictures (ogsas, 2026-11-12, mock-up B of
/// /mnt/project-files/fiche-film/liste-episodes/): four stills a row at the usual width, the seasons as pills, the one
/// to watch framed in white, a watched one with a check on its picture; those the library lacks (<see cref="EpisodeShelf"/>)
/// are hollow tiles at their place. Windows and Mac lay it out from these rules; the iPhone has its own two columns.
/// </summary>
public static class EpisodeTiles
{
    /// <summary>Between two tiles, across and down.</summary>
    public const double Gap = 20, RowGap = 28;
    /// <summary>A tile is never narrower: past it, one column less. Three fit the smallest window of the Mac (772 of tiles), whose first row is then whole as a series opens (<see cref="SeriesFront"/>).</summary>
    public const double MinWidth = 244;
    public const int MaxColumns = 6;
    /// <summary>
    /// More pages than this (Monogatari Series: 13 seasons and its specials): « Les numéros » (ogsas, 2026-11-18, mock-up C of
    /// /mnt/project-files/selecteur-saisons/), each pill cut to its number, the one shown keeping its whole name, so that
    /// every season stays in sight and a click shows it: no list that opens, nothing that scrolls.
    /// </summary>
    public const int MaxPills = 10;

    /// <summary>How many tiles a row holds in <paramref name="width"/>.</summary>
    public static int Columns(double width) => Math.Clamp((int)((width + Gap) / (MinWidth + Gap)), 1, MaxColumns);

    /// <summary>The width of a tile in <paramref name="width"/>, whole pixels so the rows line up.</summary>
    public static double Width(double width) { var columns = Columns(width); return Math.Max(1, Math.Floor((width - Gap * (columns - 1)) / columns)); }

    /// <summary>
    /// Pills for the seasons from two pages. A single page (a one-season anime) has none: « Épisodes · 24 » says it all
    /// (ogsas, 0.9.7: a list holding only « Saison 1 »).
    /// </summary>
    public static bool Pills(IReadOnlyList<EpisodePage> pages) => pages.Count >= 2;

    /// <summary>Past <see cref="MaxPills"/> pages, the pills not shown are cut to <see cref="Short"/>.</summary>
    public static bool Compact(IReadOnlyList<EpisodePage> pages) => pages.Count > MaxPills;

    /// <summary>
    /// A cut pill: « 12 », « SP » for the specials; a slice of a long season its episodes, « 101–200 », with its season
    /// before them when several seasons are cut (« 2 · 101–200 »).
    /// </summary>
    public static string Short(EpisodePage page, IReadOnlyList<EpisodePage> pages)
    {
        var number = page.Season == 0 ? "SP" : page.Season.ToString(Culture);
        if (page.Absent || pages.Count(x => x.Season == page.Season && !x.Absent) < 2 || Pill(page).Note is not { } range) return number;
        return pages.Where(x => !x.Absent).GroupBy(x => x.Season).Count(x => x.Count() > 1) > 1 ? $"{number} · {range}" : range;
    }

    /// <summary>Every episode of the page watched: its cut pill is quieter.</summary>
    public static bool Watched(EpisodePage page, IReadOnlyList<MediaItem> episodes) =>
        !page.Absent && EpisodePages.Episodes(episodes, page) is { Count: > 0 } shown && shown.All(x => x.UserData.Played);

    /// <summary>
    /// The bubble over a cut pill: its whole name, then where you are, « 6 épisodes », « 2 vus sur 6 », « 1 vu sur 6 », « Vue »; for a season
    /// the library lacks, « absente » or « à venir ».
    /// </summary>
    public static (string Name, string Note) Tip(EpisodePage page, IReadOnlyList<MediaItem> episodes)
    {
        if (page.Absent) { var (name, note) = Pill(page); return (name, note ?? ""); }
        var shown = EpisodePages.Episodes(episodes, page); var seen = shown.Count(x => x.UserData.Played);
        var where = seen == 0 ? Count(shown.Count, "épisode", "épisodes", "episode", "episodes")
            : seen == shown.Count ? (page.Season == 0 ? L("Vus", "Watched") : L("Vue", "Watched"))
            : L($"{Count(seen, "vu", "vus", "", "")} sur {shown.Count.ToString(Culture)}", $"{seen.ToString(Culture)} of {shown.Count.ToString(Culture)} watched");
        return (page.Label, where);
    }

    /// <summary>
    /// The words of a season's counter, beside its ring: « 24 épisodes », « 24 episodes » while none is watched (« 0 of 24
    /// watched » stood against the list's « Completed » beside it, 2026-12-24), « 2 vus sur 6 », « 2 of 6 watched », then
    /// « Les 6 vus », « All 6 watched »; « Vu », « Watched » for a season of one episode. The iPhone's SeasonCounter still
    /// says « 0 of 24 watched »: the number of episodes is on the line above it there.
    /// </summary>
    public static string Counter(int seen, int total) =>
        total > 0 && seen >= total
            ? total == 1 ? L("Vu", "Watched") : L($"Les {total.ToString(Culture)} vus", $"All {total.ToString(Culture)} watched")
            : seen <= 0 ? Count(total, "épisode", "épisodes", "episode", "episodes")
            : L($"{Count(seen, "vu", "vus", "", "")} sur {total.ToString(Culture)}", $"{seen.ToString(Culture)} of {total.ToString(Culture)} watched");

    /// <summary>
    /// The room the counter keeps for a season of <paramref name="total"/> episodes: its widest words, whatever is watched.
    /// A click on it (« 24 episodes », then « All 24 watched ») then moves nothing beside it. <paramref name="measure"/>: the
    /// words, and how many are watched (their number is in bold while the season is under way).
    /// </summary>
    public static double CounterWidth(int total, Func<string, int, double> measure)
    {
        var width = 0d;
        for (var seen = 0; seen <= total; seen++) width = Math.Max(width, measure(Counter(seen, total), seen));
        return width;
    }

    /// <summary>What a season's pill is called: « Saison 3, à suivre » for the one Lecture goes on with, the ▶ before its name.</summary>
    public static string PillSaid(string label, bool next) => next ? label + L(", à suivre", ", up next") : label;

    /// <summary>
    /// A pill's name and its lighter note: « Saison 2 », « Saison 1 » + « absente », « Saison 1 » + « 1–100 »; the last
    /// « · » only, a name may hold one (« Season 3 · part 2 » + « not in library »).
    /// </summary>
    public static (string Name, string? Note) Pill(EpisodePage page)
    {
        var at = page.Label.LastIndexOf(" · ", StringComparison.Ordinal);
        return at < 0 ? (page.Label, null) : (page.Label[..at], page.Label[(at + 3)..]);
    }

    /// <summary>
    /// Under a tile's title: « 24 min · 25 oct. », « 15 min restantes · 25 oct. » for the one begun, then its files once
    /// known (« · 1,2 Go », <see cref="TitleStorage"/>).
    /// </summary>
    public static string Meta(MediaItem episode, DateOnly today, long? size = null) =>
        string.Join(" · ", new[] { episode.Resumable ? MediaQuality.Left(episode) : episode.DurationLabel, EpisodeCalendar.AirDay(episode) is { } day ? EpisodeShelf.ShortDay(day, today) : null, TitleStorage.Text(size) }.Where(x => !string.IsNullOrEmpty(x)));

    /// <summary>
    /// In place of the pills, for a series of a single season: « Épisodes · 12 »; « Épisodes » alone while none is watched,
    /// the counter at the other end of the line says how many (<see cref="Counter"/>).
    /// </summary>
    public static string Heading(int seen, int total) => seen > 0 ? $"{L("Épisodes", "Episodes")}  ·  {total.ToString(Culture)}" : L("Épisodes", "Episodes");

    /// <summary>
    /// The season at the head of its « ⋮ »: « Saison 2 · 24 épisodes · 26 Go », the whole season (also on a slice of a long
    /// one), and the room its files take once known.
    /// </summary>
    public static string SeasonFacts(IReadOnlyList<MediaItem> episodes, EpisodePage page, IReadOnlyDictionary<string, long>? sizes)
    {
        var season = episodes.Where(x => EpisodePages.Season(x) == page.Season).ToList();
        return string.Join(" · ", new[] { Pill(page).Name, Count(season.Count, "épisode", "épisodes", "episode", "episodes"), SeasonSize(episodes, page, sizes) }.Where(x => !string.IsNullOrEmpty(x)));
    }
    /// <summary>« 26 Go », the whole season's files; null while not known.</summary>
    public static string? SeasonSize(IReadOnlyList<MediaItem> episodes, EpisodePage page, IReadOnlyDictionary<string, long>? sizes) =>
        sizes is null ? null : TitleStorage.Text(TitleStorage.Sum(episodes.Where(x => EpisodePages.Season(x) == page.Season), sizes));

    /// <summary>A tile's title: « 03  Le nom », the number lighter.</summary>
    public static string Number(MediaItem episode) => episode.IndexNumber is { } number ? $"{number:00}" : "";

    /// <summary>The bar on a tile's picture: whole for one watched, where it stopped for one begun, none otherwise.</summary>
    public static double Progress(MediaItem episode) => episode.UserData.Played ? 1 : episode.Resumable ? episode.Progress : 0;

    /// <summary>
    /// What a tile draws once, when it is made (smoothness lot 6, 2026-12-06): its picture, bar, check, tags, title and
    /// summary. A page drawn again (TheTVDB's episodes, the bonus pill, the download buttons, the episodes read again after
    /// a playback: two to four times while a series' page opens) keeps every tile whose key has not changed, as it is.
    /// The line under its title (its length, its day, its size once known) and its copy on this PC are written again on a
    /// kept tile, as they are while it shows: not part of it. <paramref name="hidden"/>: « Cacher les spoilers » hides it.
    /// </summary>
    public static string Key(MediaItem episode, bool next, bool wanted, bool hidden)
    {
        var still = Spoilers.Still(episode);
        return string.Join('\u001f', episode.Id, Number(episode), episode.Name, episode.UserData.Played ? "1" : "0", Progress(episode).ToString("R", System.Globalization.CultureInfo.InvariantCulture),
            next ? "1" : "0", wanted ? "1" : "0", hidden ? "1" : "0", still.Type, still.Tag, episode.Overview ?? "");
    }

    /// <summary>The tag on the picture of the episode Lecture plays.</summary>
    public static string UpNext => L("À SUIVRE", "UP NEXT");

    /// <summary>The tag on the picture of the episode a search found, its series' page opened from that result (point 10, mock-up B, 2026-12-02).</summary>
    public static string Found => L("TA RECHERCHE", "YOUR SEARCH");

    /// <summary>Said after a found tile's name by a screen reader.</summary>
    public static string FoundSaid => L(", trouvé par ta recherche", ", found by your search");

    /// <summary>
    /// The tags on a tile's picture, left to right, 6 px apart: « UP NEXT » first, then « YOUR SEARCH » with its
    /// magnifier; none on the others. The white play disc, the bar and the check do not change.
    /// </summary>
    public static IReadOnlyList<TileTag> Tags(bool upNext, bool found) => (upNext, found) switch
    {
        (true, true) => [TileTag.UpNext, TileTag.Found],
        (true, false) => [TileTag.UpNext],
        (false, true) => [TileTag.Found],
        _ => []
    };

    /// <summary>A tag's words.</summary>
    public static string Text(TileTag tag) => tag == TileTag.Found ? Found : UpNext;

    /// <summary>
    /// The two lines of a hollow tile standing for a run the library lacks: « Pas dans ta bibliothèque » + « Sortis du 3 nov.
    /// au 10 nov. », « À venir » + « Du 29 nov. au 27 déc. ».
    /// </summary>
    public static (string First, string Second) GapLines(ShelfLine line, DateOnly today) => line.Kind == ShelfKind.Later
        ? (L("À venir", "Coming"), Capital(EpisodeShelf.When(line.Episodes, today)))
        : (L("Pas dans ta bibliothèque", "Not in your library"), Capital(EpisodeShelf.Aired(line.Episodes, today)));

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpper(text[0], Lang.Culture) + text[1..];
}

/// <summary>A tag on an episode tile's picture (<see cref="EpisodeTiles.Tags"/>).</summary>
public enum TileTag { UpNext, Found }
