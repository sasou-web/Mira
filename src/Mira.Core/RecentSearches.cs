namespace Mira.Core;

/// <summary>
/// The last searches of an account on this computer (point 18, mock-up B « The chips », 2026-12-02), as the iPhone keeps
/// them (<c>RecentSearches</c> of <c>Library/SearchView.swift</c>): the newest first, eight at most, the same words in
/// another case one entry (the new writing kept). Kept in the account's library cache (<see cref="LibraryStore"/>, key
/// <see cref="Key"/>), erased with it at sign-out; never sent anywhere, never in a report or a log.
/// </summary>
public static class RecentSearches
{
    /// <summary>The library cache's key.</summary>
    public const string Key = "recent-searches";
    public const int Most = 8;

    /// <summary>A search kept: spaces around it dropped, an empty one ignored, the new writing in place of the old, first.</summary>
    public static List<string> Add(IReadOnlyList<string> list, string search)
    {
        var entry = search.Trim();
        if (entry.Length == 0) return [.. list];
        return [entry, .. list.Where(x => !string.Equals(x, entry, StringComparison.CurrentCultureIgnoreCase)).Take(Most - 1)];
    }

    /// <summary>One search taken out (« Remove »), whatever its case.</summary>
    public static List<string> Remove(IReadOnlyList<string> list, string search) =>
        [.. list.Where(x => !string.Equals(x, search.Trim(), StringComparison.CurrentCultureIgnoreCase))];

    /// <summary>Over the chips, after a clock.</summary>
    public static string Heading => L("Recherches récentes", "Recent searches");
    /// <summary>The last of the row, after a cross: all of them gone.</summary>
    public static string Clear => L("Effacer", "Clear");
    public static string ClearSaid => L("Effacer les recherches récentes", "Clear recent searches");
    /// <summary>A chip's right click: this search alone gone.</summary>
    public static string RemoveLabel => L("Retirer", "Remove");
    /// <summary>A chip as a screen reader says it.</summary>
    public static string Again(string search) => L($"Rechercher de nouveau : {search}", $"Search again: {search}");
}
