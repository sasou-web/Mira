namespace Mira.Core.AnimeLists;

// Apart from MyList.cs, which the extension compiles too: it knows nothing of Discover.
public static partial class MyList
{
    /// <summary>
    /// A title the library lacks, as Discover opens, gets and plays its own: TMDB's id when the table knows it (else 0: no
    /// page of its own there, only a search in Downloads), found by its name, then its romaji one.
    /// </summary>
    public static Discover.DiscoverTitle Discovered(AnimeCard card) => new(card.Tmdb ?? 0, card.Title.Name, card.Title.Romaji, card.Title.Year is { } year ? new DateOnly(year, 1, 1) : null, null, null, null,
        card.Title.Rating ?? 0, 0, 0, [16], "ja", card.TmdbShow || card.Tmdb is null && card.Title.Episodes is not 1);
}
