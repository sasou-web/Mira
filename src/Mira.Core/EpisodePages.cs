namespace Mira.Core;

/// <summary>
/// An entry of the season list on a series page: a season, or a slice of a long one; <paramref name="Absent"/>: a season
/// the library has none of, known from TheTVDB (<see cref="EpisodeShelf.Pages"/>).
/// </summary>
public sealed record EpisodePage(int Season, int Skip, int Take, string Label, bool Absent = false);

/// <summary>
/// The season list of a series page. A season of more than <see cref="Size"/> episodes (a long anime numbered from 1 to
/// 1,100) is cut into slices, « Saison 1 · 1–100 », so a page never builds a thousand rows and thumbnails at once.
/// </summary>
public static class EpisodePages
{
    public const int Size = 100;

    /// <summary>
    /// The episode after <paramref name="id"/> in <paramref name="episodes"/> (Jellyfin's order: specials first), among
    /// its own kind: the last special is not followed by S01E01, nor is S01E01 preceded by a special.
    /// </summary>
    public static MediaItem? After(IReadOnlyList<MediaItem> episodes, string id) => Beside(episodes, id, 1);

    /// <summary>The episode before <paramref name="id"/>, among its own kind (see <see cref="After"/>).</summary>
    public static MediaItem? Before(IReadOnlyList<MediaItem> episodes, string id) => Beside(episodes, id, -1);

    private static MediaItem? Beside(IReadOnlyList<MediaItem> episodes, string id, int step)
    {
        var index = -1;
        for (var i = 0; i < episodes.Count; i++) if (episodes[i].Id == id) { index = i; break; }
        if (index < 0) return null;
        var special = episodes[index].ParentIndexNumber == 0;
        for (var i = index + step; i >= 0 && i < episodes.Count; i += step)
            if (episodes[i].ParentIndexNumber == 0 == special) return episodes[i];
        return null;
    }

    /// <summary>
    /// The pages in season order; <paramref name="episodes"/> in Jellyfin's order (season, then number); <paramref name="absent"/>:
    /// TheTVDB's episodes of the seasons the row also shows, which the library has none of (<see cref="EpisodeShelf.Pages"/>).
    /// </summary>
    public static List<EpisodePage> From(IReadOnlyList<MediaItem> episodes, IEnumerable<MediaItem>? absent = null)
    {
        var pages = new List<EpisodePage>();
        var seasons = episodes.GroupBy(Season).OrderBy(x => x.Key).ToList();
        var labels = Labels(episodes, absent);
        foreach (var season in seasons)
        {
            var list = season.ToList(); var name = season.Key == 0 ? L("Épisodes spéciaux", "Specials") : labels[season.Key];
            if (list.Count <= Size) { pages.Add(new(season.Key, 0, list.Count, name)); continue; }
            for (var skip = 0; skip < list.Count; skip += Size)
            {
                var take = Math.Min(Size, list.Count - skip);
                var (first, last) = (Number(list[skip], skip), Number(list[skip + take - 1], skip + take - 1));
                pages.Add(new(season.Key, skip, take, first == last ? $"{name} · {first}" : $"{name} · {first}–{last}"));
            }
        }
        return pages;
    }

    /// <summary>
    /// A season's own name, as Jellyfin gives it with its episodes (« Bakemonogatari », named by TheTVDB or a season.nfo),
    /// the names of the pills (maquette A « Le fondu », ogsas 2026-11-19); null when it says nothing but the season
    /// (« Season 2 », « Saison 02 », « L'attaque des Titans saison 2 »: Mira's own label then, in the app's language). A
    /// name ending with its own season and a part: Mira's label too, the season holds every part Jellyfin put in it
    /// (Attack on Titan on the Dell: « Saison 3 Partie 1 » over 22 episodes, 2026-11-20); another season's part, or
    /// « Saison finale », in Mira's words: « Saison 3 · partie 2 », « Final Season ». The iPhone's SeasonNames, cases of tests/fixtures/season-names.json.
    /// </summary>
    public static string? Named(int season, IEnumerable<string?> names, string? series = null) => Named(season, names.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)), IsFrench, series);

    private const string Word = @"(?:season|saison|staffel|temporada|stagione|seizoen)";
    private static readonly System.Text.RegularExpressions.Regex Ending = new(@"(?:^|[\s\-–—:·,(])" + Word + @"\s*0*(\d+)\s*\)?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    private static readonly System.Text.RegularExpressions.Regex Part = new(@"(?:^|[\s\-–—:·,(])" + Word + @"\s*0*(\d+)\s*[\-–—:·,]?\s*(?:part|partie|teil|parte|cour)\s*0*(\d+)\s*\)?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    private static readonly System.Text.RegularExpressions.Regex Final = new(@"(?:^|[\s\-–—:·,(])(?:" + Word + @"\s+finale?|(?:the\s+)?final\s+season|la\s+saison\s+finale|finale)\s*\)?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    private static readonly System.Text.RegularExpressions.Regex Year = new(@"\s*\((?:19|20)\d\d\)$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    private static readonly System.Text.RegularExpressions.Regex Bare = new(@"^\p{L}+(?:\s\p{L}+)?\s*0*(\d+)$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// The pill of each numbered season of a series, from the names Jellyfin gives them (<see cref="Named(int, string?, bool, string?)"/>),
    /// decided for the whole series: a season's own name (« Bakemonogatari ») only when every season has one. A series
    /// where some seasons have a name and others none (Haikyu!! on the Dell, 2026-12-10: TMDb names seasons 3 and 4,
    /// « Karasuno High School vs Shiratorizawa Academy », « TO THE TOP », not 1 and 2) reads « Season 1 » to « Season 4 »:
    /// a row of pills never mixes numbers and titles. Mira's own words (« Final Season », « Season 3 · part 2 ») stay,
    /// they read as numbers do. <paramref name="seasons"/>: every season of the row, the library's and TheTVDB's absent
    /// ones with the name Jellyfin gives their episodes (Monogatari's seasons 15 to 18, JoJo's 1 to 5 on the Dell: named,
    /// so the row keeps its names; Bleach's 1 to 16: « Season N », so its 17th too). The iPhone's SeasonNames.labels,
    /// cases « series » of tests/fixtures/season-names.json.
    /// </summary>
    public static Dictionary<int, string> Labels(IEnumerable<(int Season, string? Name)> seasons, string? series, bool french)
    {
        var own = seasons.GroupBy(x => x.Season).Select(x => (Season: x.Key, Own: Own(x.Key, x.Select(y => y.Name).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)), french, series))).ToList();
        var mixed = own.Any(x => x.Own.Free) && own.Any(x => x.Own.Label is null);
        return own.ToDictionary(x => x.Season, x => (mixed && x.Own.Free ? null : x.Own.Label) ?? Numbered(x.Season, french));
    }

    /// <summary>The numbered seasons' labels of <paramref name="episodes"/> and of TheTVDB's <paramref name="absent"/> ones, in the app's language.</summary>
    public static Dictionary<int, string> Labels(IEnumerable<MediaItem> episodes, IEnumerable<MediaItem>? absent = null)
    {
        var all = episodes.Concat(absent ?? []).Where(x => Season(x) > 0).ToList();
        return Labels(all.GroupBy(Season).Select(x => (x.Key, x.Select(e => e.SeasonName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)))), all.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x.SeriesName))?.SeriesName, IsFrench);
    }

    /// <summary>
    /// <paramref name="episodes"/> with the name of their season item (by <see cref="MediaItem.SeasonId"/>, a « Season »
    /// with a name), else as they are: Jellyfin leaves a virtual episode's season name as it was made (« Season 17 »)
    /// when the season was named afterwards (Monogatari, JoJo on the Dell, 2026-12-10).
    /// </summary>
    public static List<MediaItem> NamedBySeason(IEnumerable<MediaItem> episodes, IEnumerable<MediaItem> seasons)
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var season in seasons) if (season.Type == "Season" && !string.IsNullOrWhiteSpace(season.Id) && !string.IsNullOrWhiteSpace(season.Name)) names[season.Id] = season.Name;
        return episodes.Select(x => x.SeasonId is { } id && names.TryGetValue(id, out var name) ? x with { SeasonName = name } : x).ToList();
    }

    /// <summary>Mira's own « Saison N », « Season N ».</summary>
    public static string Numbered(int season, bool french) => french ? $"Saison {season}" : $"Season {season}";

    /// <summary><see cref="Named(int, IEnumerable{string?})"/> for one name, in French or English (for the shared cases).</summary>
    public static string? Named(int season, string? name, bool french, string? series = null) => Own(season, name, french, series).Label;

    /// <summary>The season's name (<see cref="Named(int, string?, bool, string?)"/>); <c>Free</c>: Jellyfin's own words, not Mira's.</summary>
    private static (string? Label, bool Free) Own(int season, string? name, bool french, string? series)
    {
        name = name?.Trim();
        if (string.IsNullOrEmpty(name)) return (null, false);
        // A title and its year (« Les Carnets de l'apothicaire (2025) », « The Apothecary Diaries (2026) » on the Dell,
        // 2026-11-20: AniDB's entry for each season, in whatever language it gave) or the series' own name says nothing
        // of the season: Mira's « Saison N ».
        if (Year.IsMatch(name) || series is not null && Same(name, series)) return (null, false);
        // The series' name before or after the season's (« JoJo's Bizarre Adventure: Stardust Crusaders », « Steel Ball
        // Run: JoJo’s Bizarre Adventure », « Bleach: Thousand-Year Blood War » on the Dell, 2026-12-10): the season's alone.
        name = WithoutSeries(name, series);
        var number = season.ToString(System.Globalization.CultureInfo.InvariantCulture);
        // « Saison 3 Partie 1 » on Jellyfin's season 3 names where it came from (a folder, the provider), not what it holds:
        // the season is all of Jellyfin's season 3, both parts on the Dell (2026-11-20), so Mira's « Saison 3 ». Another
        // season's part (season 4 named « Season 3 Part 2 ») is that part, in Mira's words.
        if (Part.Match(name) is { Success: true } part)
            return (part.Groups[1].Value == number ? null : french ? $"Saison {part.Groups[1].Value} · partie {part.Groups[2].Value}" : $"Season {part.Groups[1].Value} · part {part.Groups[2].Value}", false);
        if (Final.IsMatch(name)) return (french ? "Saison finale" : "Final Season", false);
        if (Ending.Match(name) is { Success: true } ending && ending.Groups[1].Value == number) return (null, false);
        return Bare.Match(name) is { Success: true } bare && bare.Groups[1].Value == number ? (null, false) : (name, true);
    }

    /// <summary>The same words, whatever their case and apostrophes (’ or ').</summary>
    private static bool Same(string a, string b) => string.Equals(a.Trim().Replace('’', '\''), b.Trim().Replace('’', '\''), StringComparison.OrdinalIgnoreCase);

    /// <summary><paramref name="name"/> without the series' name and its colon or dash before or after it; itself when it has neither.</summary>
    private static string WithoutSeries(string name, string? series)
    {
        series = series?.Trim().Replace('’', '\'');
        if (string.IsNullOrEmpty(series)) return name;
        var flat = name.Replace('’', '\'');
        var separator = new System.Text.RegularExpressions.Regex(@"^\s*[:\-–—]\s*");
        if (flat.StartsWith(series, StringComparison.OrdinalIgnoreCase) && separator.Match(name[series.Length..]) is { Success: true } after && name.Length > series.Length + after.Length)
            return name[(series.Length + after.Length)..].Trim();
        if (flat.EndsWith(series, StringComparison.OrdinalIgnoreCase) && new System.Text.RegularExpressions.Regex(@"\s*[:\-–—]\s*$").Match(name[..^series.Length]) is { Success: true } before && before.Index > 0)
            return name[..before.Index].Trim();
        return name;
    }

    /// <summary>The episodes a page shows.</summary>
    public static List<MediaItem> Episodes(IReadOnlyList<MediaItem> episodes, EpisodePage page) =>
        episodes.Where(x => Season(x) == page.Season).Skip(page.Skip).Take(page.Take).ToList();

    /// <summary>The page holding <paramref name="episode"/>, or null when it is not in the list.</summary>
    public static EpisodePage? Holding(IReadOnlyList<EpisodePage> pages, IReadOnlyList<MediaItem> episodes, MediaItem? episode)
    {
        if (episode is null) return null;
        var position = episodes.Where(x => Season(x) == Season(episode)).ToList().FindIndex(x => x.Id == episode.Id);
        return position < 0 ? null : pages.FirstOrDefault(x => x.Season == Season(episode) && position >= x.Skip && position < x.Skip + x.Take);
    }

    /// <summary>
    /// What « Marquer la saison comme vue » marks: the season as Jellyfin holds it (one call, every episode with it),
    /// else each episode (episodes without a season of Jellyfin's, or split between two). Played: all its episodes are
    /// watched, and the counter offers « non vue ». As seasons.js of Mira web (tests/fixtures/seasons.json).
    /// </summary>
    public static (List<string> Ids, bool Played) SeasonMark(IReadOnlyList<MediaItem> episodes, int season)
    {
        var list = episodes.Where(x => Season(x) == season).ToList();
        var held = list.Select(x => x.SeasonId).Distinct().ToList();
        List<string> ids = held is [{ Length: > 0 } one] ? [one] : list.Select(x => x.Id).ToList();
        return (ids, list.Count > 0 && list.All(x => x.UserData.Played));
    }

    /// <summary>
    /// The counter over a season's episodes, which is also its « Mark season as watched » (maquette B, ogsas 2026-11-18):
    /// how many of the whole season are watched (every slice of a long one), of how many. Shown on every season, one
    /// alone too: the count says where you are even when the series' own button marks the same.
    /// </summary>
    public static (int Seen, int Total) SeasonCount(IReadOnlyList<MediaItem> episodes, int season)
    {
        var list = episodes.Where(x => Season(x) == season).ToList();
        return (list.Count(x => x.UserData.Played), list.Count);
    }

    /// <summary>
    /// The episode Lecture opens on a series, from the one Jellyfin's next up says: an OVA or a creditless opening in the
    /// season's folder has no number and Jellyfin lists it first, so « Watch » on a series never begun played it. Unless it
    /// was left halfway, it waits for the numbered episodes. With none of those left, it is <see cref="Following"/>: of
    /// episodes without a number (a show by date, a documentary in named parts), Jellyfin says the last one whatever was
    /// watched (checked on 12.4). Cases « unnumbered » of tests/fixtures/series-start.json.
    /// </summary>
    public static MediaItem Next(MediaItem next, IReadOnlyList<MediaItem> episodes) => !Unnumbered(next) ? next
        : (episodes.Any(x => Season(x) != 0 && x.IndexNumber is not null && !x.UserData.Played) ? Unfinished(episodes) : Following(episodes)) ?? next;
    /// <summary>
    /// One left halfway, else the first episode not watched after the furthest one watched, as Jellyfin goes on with numbered ones (a daily show
    /// taken up at today's does not go back years); else the first not watched. The specials left out.
    /// </summary>
    private static MediaItem? Following(IReadOnlyList<MediaItem> episodes)
    {
        var ordered = Numbered(episodes).Where(x => Season(x) != 0).ToList();
        return ordered.FirstOrDefault(x => x.Resumable) ?? ordered.Skip(ordered.FindLastIndex(x => x.UserData.Played) + 1).FirstOrDefault() ?? ordered.FirstOrDefault(x => !x.UserData.Played);
    }
    /// <summary>Whether <see cref="Next"/> needs the series' episodes to say: the one Jellyfin gives has no number and was not begun.</summary>
    public static bool Unnumbered(MediaItem next) => next.IndexNumber is null && !next.Resumable;

    /// <summary>
    /// The episode Lecture opens on a series when Jellyfin's next up says none (a series watched to its end, or watched
    /// out of order; Shows/NextUp also leaves the specials out): <see cref="Unfinished"/>, else <see cref="Again"/>, else
    /// the first, to watch it again. The numbered seasons come before the specials, which Jellyfin lists first (season 0),
    /// and their episodes before those without a number: « Revoir » starts at S01E01, not at a making-of (checked on 12.1). The iPhone's SeriesStart, cases of
    /// tests/fixtures/series-start.json.
    /// </summary>
    public static MediaItem? Start(IReadOnlyList<MediaItem> episodes) => Unfinished(episodes) ?? Again(episodes) ?? Numbered(episodes).FirstOrDefault();

    /// <summary>
    /// A series watched to its end and being watched again: the episode after the one watched last, so that S01E03 follows
    /// S01E02 watched again yesterday (Shows/NextUp, without enableRewatching, answers none once every episode is watched,
    /// checked on 12.1). Null when that one is a special, or the last episode (a series watched to its end, or marked
    /// watched at once: Jellyfin dates each episode in turn, in their order), or shares its date with another.
    /// </summary>
    public static MediaItem? Again(IReadOnlyList<MediaItem> episodes)
    {
        var dated = episodes.Where(x => x.UserData.LastPlayedDate is not null).OrderByDescending(x => x.UserData.LastPlayedDate).Take(2).ToList();
        if (dated.Count == 0 || dated.Count == 2 && dated[0].UserData.LastPlayedDate == dated[1].UserData.LastPlayedDate) return null;
        var ordered = episodes.Where(x => Season(x) != 0).ToList();
        var at = ordered.FindIndex(x => x.Id == dated[0].Id);
        return at >= 0 && at + 1 < ordered.Count ? ordered[at + 1] : null;
    }

    /// <summary>An episode left halfway, else the first not watched, the numbered seasons before the specials; null when all are watched.</summary>
    public static MediaItem? Unfinished(IReadOnlyList<MediaItem> episodes)
    {
        var ordered = Numbered(episodes);
        return ordered.FirstOrDefault(x => x.Resumable) ?? ordered.FirstOrDefault(x => !x.UserData.Played);
    }

    /// <summary>The episodes of the numbered seasons, those without a number after the others, then the specials, each in Jellyfin's order.</summary>
    private static List<MediaItem> Numbered(IReadOnlyList<MediaItem> episodes) =>
        [.. episodes.Where(x => Season(x) != 0 && x.IndexNumber is not null), .. episodes.Where(x => Season(x) != 0 && x.IndexNumber is null), .. episodes.Where(x => Season(x) == 0)];

    /// <summary>The season of an episode; one without a number is in the first.</summary>
    public static int Season(MediaItem episode) => episode.ParentIndexNumber ?? 1;
    /// <summary>How many seasons these episodes make, the specials left out.</summary>
    public static int Seasons(IEnumerable<MediaItem> episodes) => episodes.Select(Season).Where(x => x > 0).Distinct().Count();
    private static int Number(MediaItem episode, int position) => episode.IndexNumber ?? position + 1;
}
