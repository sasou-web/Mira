namespace Mira.Core;

/// <summary>
/// « Random » (point 19, mock-up A, 2026-12-02): a button beside « Favorites » that opens the page of a title drawn among
/// those of the page (Movies, Shows, a library, a person's or a studio's titles), nothing played. Jellyfin draws two
/// (<c>sortBy=Random</c>, checked on 12.1 with a genre and Favorites), and the one not opened last time is taken, so the
/// same page never opens twice in a row when the page has more than one. Never a collection's card, never a sort of
/// « Sort by », never in the page cache: one more request to the person's own Jellyfin.
/// </summary>
public static class RandomTitle
{
    /// <summary>Titles asked for each draw.</summary>
    public const int Drawn = 2;

    public static string Label => L("Au hasard", "Random");
    public static string Tip => L("Ouvre un titre tiré au hasard parmi ceux de cette page", "Opens a random title from this page");

    /// <summary>The grid's types without collections: a title, never a collection's card.</summary>
    public static string Types(string types)
    {
        var kept = types.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(x => x != "BoxSet").ToList();
        return kept.Count == 0 ? "Movie,Series" : string.Join(",", kept);
    }

    /// <summary>The request: the grid's own narrowing (<see cref="CatalogQuery.Narrowing"/>), Jellyfin's random order, two titles, every title on its own.</summary>
    public static string Request(string userId, string types, string? parentId, bool favorites, CatalogQuery? filters)
    {
        var kinds = Types(types);
        return $"Items?userId={userId}&recursive=true&includeItemTypes={kinds}&limit={Drawn}&fields=Overview,Genres,ChildCount,RecursiveItemCount&enableImages=true" +
            (filters ?? new CatalogQuery()).Narrowing(kinds) +
            (parentId is null ? "" : $"&parentId={Uri.EscapeDataString(parentId)}") +
            (favorites ? "&isFavorite=true" : "") + "&collapseBoxSetItems=false&sortBy=Random";
    }

    /// <summary>The title to open: the first drawn that is not the last one opened (else the only one), never a collection.</summary>
    public static MediaItem? Pick(IReadOnlyList<MediaItem> drawn, string? last)
    {
        var titles = drawn.Where(x => x.Type != "BoxSet").ToList();
        return titles.FirstOrDefault(x => !string.Equals(x.Id, last, StringComparison.OrdinalIgnoreCase)) ?? titles.FirstOrDefault();
    }
}
