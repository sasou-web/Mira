namespace Mira.Core;

/// <summary>
/// « Accueil à ta main »: which rows the home page shows, in which order. Saved as one line (« continue,favorites,-latest,
/// library:id »): the order, a « - » before a row put away. Rows not in it yet (a new library) come after, in their usual
/// place: the built-in rows shown, a library's own row put away. The same as Mira web's home-rows.js: tests/fixtures/home.json.
/// </summary>
public static class HomeLayout
{
    public const string Continue = "continue", Latest = "latest", Favorites = "favorites", Collections = "collections", LibraryPrefix = "library:";
    /// <summary>A row of the home page: <see cref="LibraryId"/> for « Nouveau dans … », a library's latest titles.</summary>
    public sealed record Row(string Key, string Title, bool Shown, string? LibraryId = null);

    /// <summary>The libraries that get a row of their own: films, series and mixed ones, not Jellyfin's collections.</summary>
    public static bool Offered(LibrarySection library) => LibrarySection.Browsed(library.CollectionType);
    public static List<Row> Rows(string? saved, IEnumerable<LibrarySection> libraries)
    {
        var all = new List<Row> { new(Continue, L("Continuer à regarder", "Continue watching"), true), new(Latest, L("Ajouts récents", "Recently added"), true), new(Favorites, L("Tes favoris", "Your favorites"), true),
            new(Collections, L("Collections", "Collections"), true) };
        all.AddRange(libraries.Where(Offered).Select(x => new Row(LibraryPrefix + x.Id, L("Nouveau dans ", "New in ") + x.Name, false, x.Id)));
        var rows = new List<Row>();
        foreach (var part in (saved ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var hidden = part.StartsWith('-'); var key = hidden ? part[1..] : part;
            // A library gone from Jellyfin, a row of a later version: left out, not kept as an empty place.
            if (all.FirstOrDefault(x => x.Key == key) is { } row && rows.All(x => x.Key != key)) rows.Add(row with { Shown = !hidden });
        }
        rows.AddRange(all.Where(x => rows.All(r => r.Key != x.Key)));
        return rows;
    }
    /// <summary>
    /// « Tout voir » / « See all » beside a row's title (point 16 of the analysis of 2026-12-02): a row of
    /// <paramref name="shown"/> titles is asked one more, so that Jellyfin counts nothing; the link shows when that one
    /// came (the row does not show everything). « Collections » always has it (its page is the only one that lists them
    /// all); Continue watching and Recently added never (the first is whole, the second goes on as the page scrolls).
    /// Cases: tests/fixtures/home.json (« seeAll »), shared with the iPhone.
    /// </summary>
    public static bool SeeAll(string key, int received, int shown) => key switch
    {
        Collections => true,
        Continue or Latest => false,
        _ => received > shown
    };
    /// <summary>What a row shows, for the settings.</summary>
    public static string Detail(Row row) => row.Key switch
    {
        Continue => L("Tes titres en cours et les épisodes qui suivent.", "What you’re watching and the episodes that come next."),
        Latest => L("Les derniers films et séries arrivés sur Jellyfin.", "The latest movies and shows added to Jellyfin."),
        Favorites => L("Les titres que tu as mis en favori.", "The titles you’ve added to your favorites."),
        Collections => L("Tes collections et les sagas rangées par Jellyfin.", "Your collections, and the ones Jellyfin makes for movie series."),
        _ => L("Les derniers titres de cette bibliothèque.", "The latest titles in this library.")
    };
    /// <summary>
    /// <paramref name="value"/> with the libraries' rows of <paramref name="saved"/> kept while Mira knows no library (Jellyfin
    /// silent at the start, libraries not read yet): a row moved or ticked then dropped every « New in … » from the settings.
    /// </summary>
    public static string KeepUnread(string value, string? saved, IEnumerable<LibrarySection> libraries)
    {
        if (libraries.Any(Offered)) return value;
        var kept = (saved ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(x => x.TrimStart('-').StartsWith(LibraryPrefix, StringComparison.Ordinal));
        return string.Join(",", value.Split(',', StringSplitOptions.RemoveEmptyEntries).Concat(kept));
    }
    public static string Save(IEnumerable<Row> rows) => string.Join(",", rows.Select(x => (x.Shown ? "" : "-") + x.Key));
    /// <summary>The row <paramref name="key"/> moved up (−1) or down (+1); as it was at either end.</summary>
    public static string Move(string? saved, IEnumerable<LibrarySection> libraries, string key, int step)
    {
        var rows = Rows(saved, libraries); var index = rows.FindIndex(x => x.Key == key); var target = index + Math.Sign(step);
        if (index < 0 || target < 0 || target >= rows.Count) return Save(rows);
        (rows[index], rows[target]) = (rows[target], rows[index]);
        return Save(rows);
    }
    public static string Show(string? saved, IEnumerable<LibrarySection> libraries, string key, bool shown) =>
        Save(Rows(saved, libraries).Select(x => x.Key == key ? x with { Shown = shown } : x));
}
