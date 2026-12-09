namespace Mira.Core;

/// <summary>
/// The sort chosen on each page of the library, kept from one launch to the next (point 17 of the analysis of
/// 2026-12-02): Movies, Shows, Your library, each library by its id. One line in the device's settings
/// (<see cref="PlayerSettings.Sorts"/>, « Movie=title,library:abc=year »), shared by the profiles of this device as
/// Home's rows are. The default sort is never written: the line stays short and a later change of default applies.
/// Only the sort: a filter kept would hide titles without saying why. Cases: tests/fixtures/sorts.json, shared with the
/// iPhone (Library/SavedSorts.swift).
/// </summary>
public static class SavedSorts
{
    /// <summary>The sort of a page when nothing is kept.</summary>
    public const string Default = "recent";
    /// <summary>The sorts « Sort by » offers, by their key (<see cref="CatalogQuery.Sorting"/>).</summary>
    public static readonly string[] Known = ["recent", "title", "year", "rating", "played", "runtime"];

    /// <summary>
    /// The page a sort is kept for: « Movie », « Series », « library » (Your library, every library) or « library:id »;
    /// null for a page that keeps none (Home, Search, On this PC). A library chosen on Movies or Shows is a filter of
    /// that page: its sort stays the page's.
    /// </summary>
    public static string? Page(string view, string? library) => view switch
    {
        "Movie" or "Series" => view,
        "library" => library is { Length: > 0 } id ? "library:" + id : "library",
        _ => null
    };

    /// <summary>
    /// The sort kept for <paramref name="page"/>, for a list of <paramref name="types"/>; the default when none is kept,
    /// or when the one kept is unknown or no longer offered there (« played » on a mixed page, <see cref="CatalogQuery.Offered"/>).
    /// </summary>
    public static string Of(string? saved, string? page, string types)
    {
        if (page is null) return Default;
        var sort = Read(saved).LastOrDefault(x => x.Key == page).Value;
        return sort is not null && Known.Contains(sort) && CatalogQuery.Offered(sort, types) ? sort : Default;
    }

    /// <summary>The line with <paramref name="sort"/> kept for <paramref name="page"/>: the default (or a sort unknown) takes the page out.</summary>
    public static string With(string? saved, string? page, string sort)
    {
        var sorts = Read(saved);
        if (page is null || page.Contains(',') || page.Contains('=')) return Write(sorts);
        var at = sorts.FindIndex(x => x.Key == page);
        if (sort == Default || !Known.Contains(sort)) { if (at >= 0) sorts.RemoveAt(at); }
        else if (at >= 0) sorts[at] = new(page, sort);
        else sorts.Add(new(page, sort));
        return Write(sorts);
    }

    /// <summary>The pages and their sorts, in the order kept, each page once (its last one); a part without both left out.</summary>
    private static List<KeyValuePair<string, string>> Read(string? saved)
    {
        var sorts = new List<KeyValuePair<string, string>>();
        foreach (var part in (saved ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var at = part.IndexOf('=');
            if (at <= 0 || at == part.Length - 1) continue;
            var (key, value) = (part[..at].Trim(), part[(at + 1)..].Trim());
            var known = sorts.FindIndex(x => x.Key == key);
            if (known >= 0) sorts[known] = new(key, value); else sorts.Add(new(key, value));
        }
        return sorts;
    }
    // In the order kept, a page changed again staying where it was: the line moves little from one choice to the next.
    private static string Write(List<KeyValuePair<string, string>> sorts) => string.Join(",", sorts.Select(x => x.Key + "=" + x.Value));
}
