namespace Mira.Core;

/// <summary>
/// The rail's pages as they were left (Windows): Films → Accueil → Films comes back where the reader was, with the
/// filters, the search, the titles already loaded and the scroll, then refreshed quietly. A list reached from a title
/// page (a person, a studio, a collection) is not a page of the rail, and is not kept. Forgotten with the account.
/// </summary>
public sealed class PageMemory
{
    /// <summary>
    /// The choices of « Filtrer » by their tags, what was typed in Recherche, the titles and where the list was scrolled to;
    /// a search's people, studios, episodes and sagas too: without them, back from a person found by it, a search with
    /// no title read « Aucun résultat » until Jellyfin answered again.
    /// </summary>
    public sealed record State(string Genre, string GenreLabel, string Year, string Watched, string Sort, string Library, bool Favorites, bool FiltersOpen, string Search,
        List<MediaItem> Items, int TotalCount, double Offset, string Quality = "", string Rating = "", string Audio = "", string Subtitles = "", int Fetched = 0, int Absorbed = 0,
        List<MediaItem>? People = null, List<MediaItem>? Studios = null, List<MediaItem>? Episodes = null, List<MediaItem>? Sagas = null);

    private readonly Dictionary<string, State> _pages = [];

    /// <summary>
    /// The rail page the catalogue shows (« Movie », « library:&lt;id&gt; »…), or null for one the rail does not lead to:
    /// a person's, a studio's or a collection's titles, every collection (Home's « See all »), and « Sur ce PC » (its own list, read from this PC at once).
    /// </summary>
    public static string? KeyOf(Catalog catalog) =>
        catalog.Person is not null || catalog.Studio is not null || catalog.Saga is not null || catalog.AllCollections || catalog.View == "offline" ? null
        : catalog.View == "library" ? "library:" + catalog.ParentId : catalog.View;

    /// <summary>Kept as left; a page still loading (nothing to come back to) is not.</summary>
    public void Keep(string? key, State state, bool loading)
    {
        if (key is null || loading) return;
        _pages[key] = state with { Items = [.. state.Items], People = [.. state.People ?? []], Studios = [.. state.Studios ?? []], Episodes = [.. state.Episodes ?? []], Sagas = [.. state.Sagas ?? []] };
    }

    /// <summary>The page as it was left.</summary>
    public State? Recall(string? key) => key is not null && _pages.TryGetValue(key, out var state) ? state : null;

    /// <summary>
    /// Whether the catalogue already shows the rail page <paramref name="view"/> (one library for « library », with
    /// <paramref name="parentId"/>): its button clicked again, or its Ctrl+1 to 5, reloads nothing and replays no
    /// arrival; the list only glides back to the top. A person's, a studio's or a collection's titles, and every collection, are another page.
    /// </summary>
    public static bool Shows(Catalog catalog, string view, string? parentId) =>
        catalog.Person is null && catalog.Studio is null && catalog.Saga is null && !catalog.AllCollections && catalog.View == view && (view != "library" || catalog.ParentId == parentId);

    public void Clear() => _pages.Clear();
}
