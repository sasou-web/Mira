namespace Mira.Core;

/// <summary>
/// What Mira for Windows draws at the start before Jellyfin answers, read at once from the account's library cache
/// (<see cref="LibraryStore.ReadHome"/>): Home as the last refresh left it ("home", "resume"), its next episodes, what the
/// account played lately on any device (the order of « Continue watching »), the rows above the grid, the libraries
/// (their « New in … » rows), the filters' choices, the genre chips and the collections grouped. All of it is the
/// account's own (one cache per server and account) and Jellyfin's answer replaces it; drawn whole, the page does not
/// move when that answer brings the same (smoothness lot 5, 2026-12-06).
/// </summary>
public sealed record KeptHome
{
    public const string NextUpKey = "next-up", PlayedLatelyKey = "played-lately", ShelvesKey = "home-shelves", LibrariesKey = "libraries",
        ChoicesKey = "library-choices", GenresKey = "genres", GroupingKey = "collection-shelves";
    /// <summary>Its keys in the cache, spared by <see cref="LibraryStore.Prune"/> as "home" and "resume" are.</summary>
    public static IReadOnlyList<string> Keys { get; } = [NextUpKey, PlayedLatelyKey, ShelvesKey, LibrariesKey, ChoicesKey, GenresKey, GroupingKey];

    /// <summary>« Recently added » as last drawn; null before any refresh reached Jellyfin.</summary>
    public ItemsResult? Home { get; init; }
    public List<MediaItem> Resume { get; init; } = [];
    public List<MediaItem> NextUp { get; init; } = [];
    /// <summary>Jellyfin's own record of what the account played lately, on any device.</summary>
    public List<MediaItem> PlayedLately { get; init; } = [];
    /// <summary>What this PC played, newest first (<see cref="LibraryStore.RecentPlayback"/>).</summary>
    public List<MediaItem> RecentPlayback { get; init; } = [];
    public Dictionary<string, DateTimeOffset> HiddenResume { get; init; } = [];
    /// <summary>The rows beside « Continue watching » by their key (<see cref="HomeLayout"/>): favorites, collections, « library:id ».</summary>
    public Dictionary<string, List<MediaItem>> Shelves { get; init; } = [];
    /// <summary>The account's libraries; null when never read.</summary>
    public List<LibrarySection>? Libraries { get; init; }
    public LibraryChoices? Choices { get; init; }
    /// <summary>The genre chips of Movies and of Shows, by type, labelled in Mira's language of now.</summary>
    public Dictionary<string, IReadOnlyList<GenreGroup>> Genres { get; init; } = [];
    public CollectionShelf.Kept? Grouping { get; init; }
}

/// <summary>The genres and years the filters offer for every title, and the server's version (languages offered from 12 on).</summary>
public sealed record LibraryChoices(CatalogFilters Filters, string? ServerVersion)
{
    /// <summary>The same choices (a record compares its arrays by reference): Jellyfin's answer then changes nothing on screen.</summary>
    public bool Same(LibraryChoices? other) => other is not null && ServerVersion == other.ServerVersion
        && Filters.Genres.SequenceEqual(other.Filters.Genres) && Filters.Years.SequenceEqual(other.Filters.Years);
}
