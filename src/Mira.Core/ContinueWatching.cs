namespace Mira.Core;

/// <summary>Keep one resumable episode per series, then rank films and series by actual playback activity.</summary>
public static class ContinueWatching
{
    /// <summary>A film stands for itself; an episode for its series.</summary>
    public static string Group(MediaItem item) => item.SeriesId ?? item.Id;
    /// <summary>
    /// Whether a card's « Add to favorites » goes to its series: an episode (a series' card in Continue watching is the
    /// episode it is at) stands for its show, as its « View show » does. The favourites lists only ask Jellyfin for films,
    /// series and collections: an episode made a favourite showed nowhere (2026-12-02).
    /// </summary>
    public static bool FavoriteGoesToSeries(MediaItem item) => item is { Type: "Episode", SeriesId: not null };
    /// <summary>The favourite entry of a card's menu, for the title it acts on (<see cref="FavoriteGoesToSeries"/>).</summary>
    public static string FavoriteLabel(bool series, bool favorite) => (series, favorite) switch
    {
        (true, true) => L("Retirer la série des favoris", "Remove show from favorites"),
        (true, false) => L("Ajouter la série aux favoris", "Add show to favorites"),
        (false, true) => L("Retirer des favoris", "Remove from favorites"),
        _ => L("Ajouter aux favoris", "Add to favorites")
    };
    /// <summary>
    /// Whether a played video counts among what one watches: a film or an episode, never a bonus (a series' openings and
    /// endings of its Extras folder, a trailer, a making-of). Jellyfin keeps a bonus left halfway in UserItems/Resume like
    /// any video (ogsas, 2026-11-19: Monogatari's openings in « Continuer à regarder »), and Mira put the one playing first.
    /// </summary>
    public static bool Counts(MediaItem item) => item.Type is "Movie" or "Episode" && string.IsNullOrEmpty(item.ExtraType);
    public static List<MediaItem> History(IEnumerable<MediaItem> items) => items.Where(Counts)
        .OrderByDescending(x => x.UserData.LastPlayedDate).DistinctBy(x => x.Id).Take(64).ToList();

    /// <summary>
    /// The row without the films and series removed from it (« Retirer de Continuer à regarder »), unless played again
    /// since: then they come back on their own.
    /// </summary>
    public static List<MediaItem> WithoutHidden(IEnumerable<MediaItem> row, IReadOnlyDictionary<string, DateTimeOffset> hidden, IEnumerable<MediaItem> history)
    {
        if (hidden.Count == 0) return row.ToList();
        var activity = history.GroupBy(Group).ToDictionary(x => x.Key, x => x.Max(i => i.UserData.LastPlayedDate) ?? DateTimeOffset.MinValue);
        return row.Where(x => !hidden.TryGetValue(Group(x), out var removed) || x.UserData.LastPlayedDate > removed
            || activity.TryGetValue(Group(x), out var played) && played > removed).ToList();
    }

    /// <param name="history">What was played lately, here and on other devices (Jellyfin's own record, by date played): each film or series stands where its last activity puts it.</param>
    public static List<MediaItem> Order(IEnumerable<MediaItem> resume, IEnumerable<MediaItem> next, IEnumerable<MediaItem> history)
    {
        var played = history.Where(Counts).ToList(); var upNext = next.Where(x => !x.UserData.Played && Counts(x)).ToList();
        var activity = played.GroupBy(Group).ToDictionary(x => x.Key, x => x.Max(i => i.UserData.LastPlayedDate) ?? DateTimeOffset.MinValue);
        // A real resume point wins over NextUp's not-yet-started episode of the same series (a title watched again too:
        // Jellyfin 12 keeps it watched, with its position), unless the series went on past it since. Among several resumed
        // episodes, the most recently watched one wins.
        var candidates = resume.Where(x => x.Resumable && Counts(x) && !LeftBehind(x, upNext, played))
            .OrderByDescending(x => x.UserData.LastPlayedDate).Concat(upNext)
            .DistinctBy(Group);
        return candidates.OrderByDescending(x =>
        {
            var own = x.UserData.LastPlayedDate ?? DateTimeOffset.MinValue;
            return activity.TryGetValue(Group(x), out var family) && family > own ? family : own;
        }).ToList();
    }

    /// <summary>
    /// An episode left halfway that its series went on past: Jellyfin offers one after it (NextUp), and an episode after it
    /// was played since it was left (skipped with the next-episode button, finished on another device). Its series is
    /// where that episode left it, not halfway through the older one (checked on Jellyfin 12.1: S01E02 left at 30 %, then
    /// S01E03 and S01E04 watched, keeps S01E02 in UserItems/Resume while Shows/NextUp says S01E05).
    /// </summary>
    public static bool LeftBehind(MediaItem resumed, IEnumerable<MediaItem> next, IEnumerable<MediaItem> history) =>
        resumed is { Type: "Episode", SeriesId: { } series, UserData.LastPlayedDate: { } left }
        && next.Any(x => x.SeriesId == series && Later(x, resumed))
        && history.Any(x => x.SeriesId == series && x.Id != resumed.Id && Later(x, resumed) && x.UserData.LastPlayedDate > left);
    /// <summary>Whether <paramref name="episode"/> comes after <paramref name="than"/> in its series (season, then number).</summary>
    private static bool Later(MediaItem episode, MediaItem than) =>
        (episode.ParentIndexNumber ?? 0, episode.IndexNumber ?? 0).CompareTo((than.ParentIndexNumber ?? 0, than.IndexNumber ?? 0)) > 0;
}
