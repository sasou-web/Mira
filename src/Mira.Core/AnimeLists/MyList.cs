namespace Mira.Core.AnimeLists;

/// <summary>
/// « My list » in Discover (mock-up C, chosen by ogsas on 2026-12-22): the list arranged by what to do with each title.
/// Free of any request; the extension finds the library's part and the apps draw the result.
/// </summary>
public static class MyList
{
    public const int Row = 60;

    /// <summary>
    /// <list type="bullet">
    /// <item>Ready to watch: on the list (Watching, then Planning) with something to play in the library; the last touched first.</item>
    /// <item>To get: Planning, not in the library, already out.</item>
    /// <item>Next: what follows an anime watched or being watched, on no status of the list, not set aside by « Not interested ».</item>
    /// <item>Finished lately: Completed, the last finished first.</item>
    /// </list>
    /// </summary>
    public static AnimePage Arrange(string site, string name, string? format, IReadOnlyList<AnimeListed> list, Func<AnimeListed, AnimeCard> place, ISet<int> aside, DateTimeOffset? synced, AnimeProblem problem,
        Func<AnimeTitle, AnimeCard>? placeNext = null)
    {
        static DateTimeOffset When(AnimeListed x) => x.Entry.Updated ?? DateTimeOffset.MinValue;
        var watching = list.Where(x => x.Entry.Status == AnimeStatus.Watching).OrderByDescending(When).ToList();
        var planning = list.Where(x => x.Entry.Status == AnimeStatus.Planning).OrderByDescending(When).ToList();
        var completed = list.Where(x => x.Entry.Status == AnimeStatus.Completed)
            .OrderByDescending(x => x.Entry.Finished?.ToDateTime(TimeOnly.MinValue) ?? When(x).UtcDateTime.Date).ThenByDescending(When).ToList();
        var cards = watching.Concat(planning).Select(place).ToList();
        var on = list.Select(x => x.Title.Id).ToHashSet();
        var next = watching.Concat(completed).SelectMany(x => x.Title.Next).Where(x => !on.Contains(x.Id) && !aside.Contains(x.Id) && x.Out)
            .DistinctBy(x => x.Id).Take(Row).Select(x => placeNext?.Invoke(x) ?? new AnimeCard(x, null)).ToList();
        return new AnimePage(site, name, format,
            [.. cards.Where(x => x.PlayId is not null).Take(Row)],
            [.. cards.Where(x => x.ItemId is null && x.Entry!.Status == AnimeStatus.Planning && x.Title.Out).Take(Row)],
            next, [.. completed.Take(Row).Select(place)], watching.Count, planning.Count, completed.Count, synced, problem);
    }

    /// <summary>How many anime two lists disagree on: on one only, or not at the same status or episode.</summary>
    public static int Differ(IReadOnlyList<AnimeListed> anilist, IReadOnlyList<AnimeListed> mal, Func<int, int?> toMal)
    {
        var there = mal.ToDictionary(x => x.Title.Id);
        var count = 0;
        var met = new HashSet<int>();
        foreach (var x in anilist)
        {
            var id = x.Title.Other ?? toMal(x.Title.Id);
            if (id is { } m && there.TryGetValue(m, out var other)) { met.Add(m); if (other.Entry.Status != x.Entry.Status || other.Entry.Progress != x.Entry.Progress) count++; }
            else if (id is not null) count++;
        }
        return count + there.Keys.Count(x => !met.Contains(x));
    }

    // ——— Texts ———
    public static string Tab => L("Ma liste", "My list");
    public static string ReadyTitle => L("Prêts à voir", "Ready to watch");
    public static string ReadyWhy => L("Sur ta liste et dans ta bibliothèque", "On your list and in your library");
    public static string ToGetTitle => L("À récupérer", "To get");
    public static string ToGetWhy(AnimePage page) => L($"{page.ToGet.Count} de tes {page.Planning} anime à voir {(page.ToGet.Count <= 1 ? "n’est" : "ne sont")} pas dans ta bibliothèque",
        $"{page.ToGet.Count} of your {page.Planning} planned anime {(page.ToGet.Count == 1 ? "is" : "are")} not in your library");
    public static string NextTitle => L("La suite de ce que tu as vu", "What comes next");
    public static string NextWhy => L("Pas encore sur ta liste", "Not on your list yet");
    public static string FinishedTitle => L("Terminés dernièrement", "Finished lately");
    public static string FinishedWhy(AnimePage page) => Count(page.Completed, "terminé", "terminés", "completed", "completed");

    /// <summary>Under a poster of « Ready to watch »: « Episode 18 next », « Not started · 10 episodes ».</summary>
    public static string ReadyLine(AnimeCard card)
    {
        if (card.Entry is { Progress: > 0 } entry) return card.Title.Episodes == 1 ? card.Title.Facts : L($"Épisode {entry.Progress + 1} à suivre", $"Episode {entry.Progress + 1} next");
        var length = card.Title.Episodes is > 1 and var n ? Count(n, "épisode", "épisodes", "episode", "episodes") : card.Title.Minutes is > 0 and var minutes ? AnimeTitle.Length(minutes) : "";
        return L("Pas commencé", "Not started") + (length.Length > 0 ? " · " + length : "");
    }

    /// <summary>« 17 of 28 », « 17 » when the length is not known yet.</summary>
    public static string Progress(int progress, int? episodes) => episodes is > 0 ? L($"{progress} sur {episodes}", $"{progress} of {episodes}") : progress.ToString(Culture);

    /// <summary>The line « My list » of a title's page: « Watching · 17 of 28 · ★ 9 ».</summary>
    public static string Line(AnimeOnSite site)
    {
        if (site.Entry is not { } entry) return L("Pas sur ta liste", "Not on your list");
        var parts = new List<string> { AnimeRules.Name(entry.Status) };
        if (site.Title.Episodes is not 1 && (entry.Progress > 0 || entry.Status == AnimeStatus.Watching)) parts.Add(Progress(entry.Progress, site.Title.Episodes));
        if (AnimeRules.Score(entry.Score, site.Format) is { Length: > 0 } score) parts.Add("★ " + score);
        return string.Join(" · ", parts);
    }

    /// <summary>
    /// A title the library lacks, as Discover opens, gets and plays its own: TMDB's id when the table knows it (else 0: no
    /// page of its own there, only a search in Downloads), found by its name, then its romaji one.
    /// </summary>
    public static Discover.DiscoverTitle Discovered(AnimeCard card) => new(card.Tmdb ?? 0, card.Title.Name, card.Title.Romaji, card.Title.Year is { } year ? new DateOnly(year, 1, 1) : null, null, null, null,
        card.Title.Rating ?? 0, 0, 0, [16], "ja", card.TmdbShow || card.Tmdb is null && card.Title.Episodes is not 1);

    /// <summary>The card a season of the library is marked with: how much of it was watched, from 0 to 1; 0 when its length is not known.</summary>
    public static double Share(AnimeCard card) => card.Title.Episodes is > 0 and var all && card.Entry is { Progress: > 0 } entry ? Math.Min(1, entry.Progress / (double)all) : 0;
}
