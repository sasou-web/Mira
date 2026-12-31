using System.Globalization;
using System.Text.RegularExpressions;

namespace Mira.Core.TorLink;

/// <summary>What the agent read of a followed series in Jellyfin: its names, its year and the episodes it has.</summary>
public sealed record FollowedSeries(string Name, string? OriginalTitle, int? Year, IReadOnlyList<FollowEpisode> Owned);

/// <summary>
/// What a check chose: the releases to send, what to say of it, the names of the series learned, the latest episode of the
/// library, and the latest it ever had (<paramref name="Kept"/>: the one the relay keeps, under its season's number).
/// </summary>
public sealed record FollowCheck(List<FollowPick> Picks, FollowNote Note, List<string> Names, FollowEpisode? Latest, FollowEpisode? Kept = null);

/// <summary>
/// The episodes of a followed series: those the library has, under their season's numbers, and what TheTVDB's plugin gives
/// Jellyfin of the others; <paramref name="Listed"/> (all of them), <paramref name="Out"/> and <paramref name="Airing"/> are
/// null when it gives none.
/// </summary>
public sealed record FollowNumbers(List<FollowEpisode> Owned, List<FollowEpisode>? Listed, HashSet<FollowEpisode>? Out, List<FollowAiring>? Airing);

/// <summary>
/// « Suivre une série »: which results of TorLink are the next episodes of a series followed, and which release of each
/// to take. A result counts only under a name of the series (Jellyfin's, its original title, the name searched, the
/// names its releases gave before), the year of the series give or take one; its episode only when it comes right after
/// the latest known (<see cref="Window"/> at most), in the latest season or the first episodes of the next. Never a pack
/// (several episodes in the name, or over 3 times the usual size), a release few share, another language than the one
/// taken before, nor a release refused (cancelled, or failed in TorLink). Then the same group and picture as last time,
/// and the ranking of the Downloads page (<see cref="ReleaseRanking.Score"/>).
/// </summary>
public static partial class SeriesFollowing
{
    /// <summary>How long a release chosen waits for « Annuler » before going to TorLink.</summary>
    public static readonly TimeSpan Hold = TimeSpan.FromMinutes(10);
    public const int MaxPicks = 6, Window = 12, MinSeeders = 2, MaxNames = 6, MaxQueries = 2;
    /// <summary>No episode is that large: a whole season sold as one.</summary>
    public const long MaxSize = 25L << 30;

    /// <summary>The searches of TorLink for a series: anime first in the anime sites, then the series ones.</summary>
    public static IReadOnlyList<string> Categories(string? category) => category == "anime" ? ["anime", "tv"] : ["tv"];

    /// <summary>
    /// What to search: the name chosen for it alone; otherwise the name its releases go by (<paramref name="releaseTitle"/>),
    /// then Jellyfin's, without its year in parentheses.
    /// </summary>
    public static List<string> Queries(string? query, string name, string? releaseTitle)
    {
        if (RemoteDownloads.CleanQuery(query) is { } chosen) return [chosen];
        return new[] { releaseTitle is null || ReleaseName.NamesNothing(releaseTitle) ? null : releaseTitle, Year().Replace(name, "") }.Select(RemoteDownloads.CleanQuery).OfType<string>()
            .DistinctBy(ReleaseRanking.TitleKey).Take(MaxQueries).ToList();
    }

    /// <summary>
    /// The name to search typed in a series' row: null for its own (left as it was, or emptied). Any other spelling is kept
    /// (« L Amie Prodigieuse » for « L'Amie prodigieuse »): it is what TorLink's sites are asked, whatever its title key.
    /// </summary>
    public static string? ChosenQuery(string? typed, string name) =>
        RemoteDownloads.CleanQuery(typed) is { } query && !string.Equals(query, RemoteDownloads.CleanQuery(name), StringComparison.OrdinalIgnoreCase) ? query : null;

    /// <summary>« S01E13 »: an episode as the pages say it, in both languages.</summary>
    public static string Label(FollowEpisode episode) => string.Create(CultureInfo.InvariantCulture, $"S{episode.Season:00}E{episode.Episode:00}");

    /// <summary>« S02 », « S01E13-E24 », « E13-E24 »: a pack in words of no language (the page that shows it may not have the agent's).</summary>
    public static string PackLabel(ReleaseInfo release) => (release.Season, release.Episode, release.LastEpisode) switch
    {
        ({ } s, { } from, { } to) => FormattableString.Invariant($"S{s:00}E{from:00}-E{to:00}"),
        ({ } s, _, _) => FormattableString.Invariant($"S{s:00}"),
        (null, { } from, { } to) => FormattableString.Invariant($"E{from:00}-E{to:00}"),
        _ => "",
    };

    /// <summary>The episodes of a series as Jellyfin numbers them, each of a double one (E01-E02) counted; never the specials (season 0).</summary>
    public static List<FollowEpisode> Owned(IEnumerable<MediaItem> episodes) =>
        episodes.Where(x => x.ParentIndexNumber is >= 1 && x.IndexNumber is >= 1)
            .SelectMany(x => Enumerable.Range(x.IndexNumber!.Value, Math.Clamp((x.IndexNumberEnd ?? 0) - x.IndexNumber.Value, 0, 50) + 1).Select(e => new FollowEpisode(x.ParentIndexNumber!.Value, e)))
            .Distinct().ToList();

    /// <summary>
    /// What a check knows of the series' episodes: the library's (<paramref name="held"/>), « S02E26 » numbered from the
    /// series' start read as S02E01 (<see cref="AbsoluteNumbers"/>: the file is renamed within the hour), and TheTVDB's
    /// (<paramref name="virtuals"/>; null: Jellyfin refused them). TheTVDB silent on a series (none at all) says nothing of it.
    /// </summary>
    public static FollowNumbers Numbers(IReadOnlyCollection<MediaItem> held, IReadOnlyCollection<MediaItem>? virtuals, DateTimeOffset now)
    {
        if (virtuals is null) return new(Owned(held), null, null, null);
        if (Owned(virtuals) is not { Count: > 0 } listed) return new(Owned(held), null, null, []);
        var missing = AbsoluteNumbers.Unheld(virtuals, held, now);
        return new(Owned(AbsoluteNumbers.Seasonal(held, virtuals, now)), listed, FollowSchedule.Out(EpisodeCalendar.Dated(missing), now), EpisodeCalendar.Airing(missing, now));
    }

    /// <summary>The latest of these episodes; null without any.</summary>
    public static FollowEpisode? Latest(IEnumerable<FollowEpisode?> episodes) =>
        episodes.OfType<FollowEpisode>().OrderBy(x => x.Season).ThenBy(x => x.Episode).LastOrDefault();

    /// <summary>
    /// What Mira placed before in the series' folder: the titles of its releases, what else they gave in parentheses
    /// (another name, or a word that names nothing), the latest title (to search) and what that release was (to take the
    /// next one alike). Nothing when Mira never placed anything there.
    /// </summary>
    public static (List<string> Names, List<string> Others, string? Title, FollowRelease? Prefer) FromJournal(IEnumerable<TorLinkImportEntry> entries, string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return ([], [], null, null);
        var prefix = Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar;
        var placed = entries.Where(x => x.Kind is MediaKind.Series or MediaKind.Anime && x.Files.Any(f => f.Role == "video" && !f.Found
            && Path.GetFullPath(f.Destination).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))).OrderByDescending(x => x.CompletedAt).ToList();
        if (placed.Count == 0) return ([], [], null, null);
        var releases = placed.Select(x => ReleaseRanking.Parse(x.Name)).ToList();
        static List<string> Distinct(IEnumerable<string?> names) => names.OfType<string>().Where(x => ReleaseRanking.TitleKey(x).Length > 0).DistinctBy(ReleaseRanking.TitleKey).Take(MaxNames).ToList();
        var names = Distinct(releases.Select(x => x.Title)); var latest = releases[0];
        return (names, Distinct(releases.Select(x => x.Alternate)).ExceptBy(names.Select(ReleaseRanking.TitleKey), ReleaseRanking.TitleKey).ToList(), latest.Title, new FollowRelease(latest.Group, latest.Languages.ToList(), latest.Resolution));
    }

    /// <summary>
    /// The names under which a season's releases are numbered from 1 without saying which season they are (« Kimetsu no Yaiba -
    /// Yuukaku-hen - 03 », S03E03): what Mira placed in that season, in the series' folder, under the number of its name. Never a
    /// name an earlier season's releases have too: « Sousou no Frieren - 03 » is season 1's; nor what they give in
    /// parentheses, which the first season's may give too.
    /// </summary>
    public static HashSet<(string Title, int Season)> Restarts(IEnumerable<TorLinkImportEntry> entries, string? folder)
    {
        var placed = new HashSet<(string Title, int Season)>(); var from = new HashSet<(string Title, int Season)>();
        if (string.IsNullOrWhiteSpace(folder)) return from;
        var prefix = Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar;
        foreach (var entry in entries.Where(x => x.Kind is MediaKind.Series or MediaKind.Anime))
        {
            if (ReleaseRanking.Parse(entry.Name) is not { Season: null, Episode: { } number, Pack: false } release) continue;
            foreach (var file in entry.Files.Where(x => x.Role == "video" && !x.Found && Path.GetFullPath(x.Destination).StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
            {
                if (ReleaseName.Episode(Path.GetFileNameWithoutExtension(file.Destination), allowAbsolute: false) is not { Season: >= 1 } at) continue;
                if (ReleaseRanking.TitleKey(release.Title) is not { Length: > 0 } key) continue;
                placed.Add((key, at.Season));
                if (at.Season > 1 && at.Episode == number) from.Add((key, at.Season));
            }
        }
        from.RemoveWhere(x => placed.Any(y => y.Title == x.Title && y.Season < x.Season));
        return from;
    }

    /// <summary>
    /// The releases to take among the results of a check (<paramref name="hits"/>, with the search that found each), what
    /// to say of it, the names learned and the latest episode the library has. <paramref name="names"/>: other names of the
    /// series known on the PC of Jellyfin (<see cref="FromJournal"/>); <paramref name="prefer"/>: the release taken last;
    /// <paramref name="expected"/>: the episodes TheTVDB says are out (<see cref="FollowSchedule.Out"/>), when known;
    /// <paramref name="spoken"/>: the languages listened in, a dub alone in any other never taken by itself;
    /// <paramref name="listed"/>: the episodes TheTVDB lists that the library lacks, out or not (how long each season is, the
    /// ones not held included); <paramref name="restarts"/>: the names numbered from 1 in a later season (<see cref="Restarts"/>);
    /// <paramref name="others"/>: what the releases placed before gave in parentheses (<see cref="FromJournal"/>).
    /// </summary>
    public static FollowCheck Choose(WorkFollow follow, FollowedSeries series, IEnumerable<string> names, IReadOnlyList<(string Category, AgentHit Hit)> hits, FollowRelease? prefer, bool french,
        IReadOnlySet<FollowEpisode>? expected = null, IReadOnlyCollection<string>? spoken = null, IReadOnlyCollection<FollowEpisode>? listed = null,
        IReadOnlySet<(string Title, int Season)>? restarts = null, IEnumerable<string>? others = null)
    {
        var library = Latest(series.Owned);
        // How long each season is: the library's episodes and TheTVDB's. What was taken or kept before counts only for a season
        // neither knows, or without TheTVDB: « S02E24 », taken when season 3 wasn't listed yet, never makes season 2 longer.
        var remembered = (follow.Taken ?? []).Append(follow.Latest).OfType<FollowEpisode>().ToList();
        var ends = new Dictionary<int, int>();
        void Reach(IEnumerable<FollowEpisode> episodes) { foreach (var x in episodes) ends[x.Season] = Math.Max(ends.GetValueOrDefault(x.Season), x.Episode); }
        Reach(series.Owned); Reach(listed ?? []);
        Reach(listed is null ? remembered : remembered.Where(x => !ends.ContainsKey(x.Season)).ToList());
        int Before(int season) => ends.Where(x => x.Key >= 1 && x.Key < season).Sum(x => x.Value);
        bool Here(FollowEpisode x) => series.Owned.Contains(x) || expected?.Contains(x) == true;
        // A number past the end of its season: the next one's when that episode is out or here.
        FollowEpisode? Onward(FollowEpisode x) =>
            listed is not null && ends.TryGetValue(x.Season, out var end) && x.Episode > end && new FollowEpisode(x.Season + 1, x.Episode - end) is var next && Here(next) ? next : null;
        var taken = (follow.Taken ?? []).Select(x => Onward(x) ?? x).ToHashSet();
        // The latest kept, read while its file still had its number from the series' start (« S02E37 » for S02E09, renamed since).
        var kept = follow.Latest is not { } l ? null
            : listed is not null && l.Episode > ends.GetValueOrDefault(l.Season) && l.Episode - Before(l.Season) is >= 1 and var own && own < l.Episode && own <= ends.GetValueOrDefault(l.Season) ? new FollowEpisode(l.Season, own)
            : Onward(l) ?? l;
        kept = Latest([library, kept]);
        var newest = Latest([.. taken, kept]);
        var (lastSeason, lastEpisode) = newest is { } last ? (last.Season, last.Episode) : (1, 0);
        // A name said to start again at 1 with this season isn't when it is the series' own, nor when its releases go on past
        // the season's end: « Sousou no Frieren - 28 » is numbered from the series' start.
        var again = (restarts ?? new HashSet<(string Title, int Season)>()).Where(x => x.Season == lastSeason).Select(x => x.Title).ToHashSet();
        if (again.Count > 0)
        {
            again.ExceptWith(new[] { series.Name, Year().Replace(series.Name, ""), series.OriginalTitle }.Select(ReleaseRanking.TitleKey));
            var longest = listed is null ? lastEpisode + Window : Math.Max(lastEpisode, ends.GetValueOrDefault(lastSeason));
            foreach (var (_, found) in hits)
                if (ReleaseRanking.Parse(found.Name) is { Season: null, Episode: { } number } release && (release.LastEpisode ?? number) > longest)
                    again.Remove(ReleaseRanking.TitleKey(release.Title));
        }
        var refused = (follow.Refused ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // A word learned before that names nothing (« READNFO » of « (READNFO, VOSTFR, …) ») is forgotten.
        var learned = (follow.Names ?? []).Where(x => !ReleaseName.NamesNothing(x)).ToList();
        // What parentheses gave may be a word that names nothing (« (Fixed) », « (Multiple Subtitle) »: no list has them all): it finds
        // the releases it is the title of, but two releases with the same words in parentheses are not of one series for that
        // (« Dandadan - S03E01 (Fixed) », taken for Jujutsu Kaisen's, 2026-12-31). Sure: the series' own names, the titles of what
        // Mira placed, and a name that one of the releases found has as its title.
        var releases = hits.Select(x => ReleaseRanking.Parse(x.Hit.Name)).ToList();
        var titled = releases.Select(x => ReleaseRanking.TitleKey(x.Title)).ToHashSet();
        var sure = new[] { series.Name, Year().Replace(series.Name, ""), series.OriginalTitle, follow.Query }.Concat(names)
            .Select(ReleaseRanking.TitleKey).Where(x => x.Length > 0).ToHashSet();
        var keys = sure.ToHashSet();
        void Add(string key) { keys.Add(key); if (titled.Contains(key)) sure.Add(key); }
        foreach (var key in (others ?? []).Concat(learned).Select(ReleaseRanking.TitleKey).Where(x => x.Length > 0)) Add(key);
        ReleaseInfo? Ours(ReleaseInfo release) =>
            ReleaseRanking.Of(release.Alternate is { } other && !sure.Contains(ReleaseRanking.TitleKey(other)) ? release with { Alternate = null } : release, keys) is { } found ? found with { Alternate = release.Alternate } : null;

        var matched = false;
        var candidates = new List<(FollowEpisode Episode, RankedRelease Entry, AgentHit Found)>();
        // What was found and not taken, in the order of the episodes (a pack at its first one).
        var held = new List<(FollowEpisode Order, string Label, string Reason)>();
        var seen = new HashSet<string>();
        foreach (var ((category, found), parsed) in hits.Zip(releases))
        {
            if (RemoteDownloads.InfoHash(found.Magnet) is not { } hash || !seen.Add(hash)) continue;
            var hit = new RelayHit(found.Id, found.Name, found.Size, found.Seeders, found.Leechers, found.Source, found.Added, category);
            // « Overlord IV - 05 » of « Overlord »: its S04E05.
            if (Ours(parsed) is not { } release || release.Year is { } year && series.Year is { } born && Math.Abs(year - born) > 1) continue;
            matched = true;
            // Never « Season 02 », which a pack may give in parentheses.
            foreach (var name in new[] { release.Title, release.Alternate }.OfType<string>())
                if (learned.Count < MaxNames && ReleaseRanking.TitleKey(name) is { Length: > 0 } key && !keys.Contains(key) && ReleaseRanking.Parse(name) is { Season: null, Episode: null, Pack: false })
                { learned.Add(name); Add(key); }
            // Several episodes in one: worth saying when they go past the latest, never taken.
            if (release.Episode is not { } number || release.Pack || release.LastEpisode > number)
            {
                var end = release.LastEpisode ?? release.Episode;
                var after = release.Season is { } packSeason ? packSeason > lastSeason || packSeason == lastSeason && end > lastEpisode : end > lastEpisode;
                if ((release.Pack || end is not null) && after) held.Add((new(release.Season ?? lastSeason, release.Episode ?? 0), PackLabel(release), "pack"));
                continue;
            }
            // Numbered in its season, or from the first episode of the series (« Show - 31 » for S02E03).
            var season = release.Season ?? lastSeason;
            var before = Before(season);
            List<FollowEpisode> readings = [new(season, number), new(season, number - before)];
            if (release.Season is null && lastSeason > 1)
            {
                // A name that starts again at 1 with this season (« Kimetsu no Yaiba - Yuukaku-hen - 03 »): its own number, no other.
                if (again.Contains(ReleaseRanking.TitleKey(release.Title))) readings.RemoveAt(1);
                // Without a season, a number of the earlier seasons is one of their episodes (« Sousou no Frieren - 03 » is S01E03,
                // never the S02E03 to come); past them, one that falls on an episode the library has (« - 13 » after twelve
                // episodes in season 1 and five in season 2: S02E01) is an old release of it, never a new one further on. With
                // an earlier season nobody knows the length of, no number can be read.
                else if (number - before <= lastEpisode || Enumerable.Range(1, lastSeason - 1).Any(x => !ends.ContainsKey(x))) continue;
            }
            // Past the end of the season: the first ones of the next, once TheTVDB says they are out (« Jujutsu Kaisen - 48 »,
            // seasons of 24 and 23 episodes: S03E01, never S02E24).
            var onward = release.Season is null && listed is not null && ends.TryGetValue(lastSeason, out var length)
                && new FollowEpisode(lastSeason + 1, number - before - length) is var first && expected?.Contains(first) == true ? first : null;
            var mapped = readings.Distinct().Where(x => x.Season == lastSeason && x.Episode > lastEpisode && x.Episode <= lastEpisode + Window)
                .Concat(release.Season == lastSeason + 1 ? readings.Distinct().Where(x => x.Episode is >= 1 and <= Window) : onward is { Episode: <= Window } ? [onward] : []).ToList();
            // Several readings possible (« Show - 9 » after S02E03, five episodes in season 1: S02E09 or S02E04): the one TheTVDB says is out.
            if (mapped.Count > 1 && expected is not null && mapped.Where(expected.Contains).ToList() is [var aired]) mapped = [aired];
            if (mapped is not [var episode] || taken.Contains(episode) || refused.Contains(hash) || release.Source == "cam") continue;
            candidates.Add((episode, new RankedRelease(hit, release, candidates.Count, ReleaseRanking.Score(hit, release, french, category, spoken)), found));
        }

        // Over three times the usual size of an episode: a season in one file, or a mistake.
        var sizes = candidates.Select(x => x.Entry.Hit.Size).Where(x => x > 0).Order().ToList();
        var limit = sizes.Count >= 3 ? Math.Min(MaxSize, sizes[sizes.Count / 2] * 3) : MaxSize;
        var picks = new List<FollowPick>();
        foreach (var byEpisode in candidates.GroupBy(x => x.Episode).OrderBy(x => x.Key.Season).ThenBy(x => x.Key.Episode))
        {
            var fit = new List<(RankedRelease Entry, AgentHit Found)>();
            foreach (var (_, entry, found) in byEpisode)
            {
                var reason = entry.Hit.Size > limit ? "size"
                    : ReleaseRanking.ReportsHealth(entry.Hit.Source) && entry.Hit.Seeders < MinSeeders ? "health"
                    : !SameLanguage(entry.Release.Languages, prefer?.Languages) || ReleaseRanking.Foreign(entry.Release, spoken) && prefer?.Languages?.Intersect(entry.Release.Languages).Any() != true ? "language" : null;
                if (reason is null) fit.Add((entry, found)); else held.Add((byEpisode.Key, Label(byEpisode.Key), reason));
            }
            var best = fit.OrderByDescending(x => prefer?.Group is { } group && string.Equals(x.Entry.Release.Group, group, StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(x => prefer?.Resolution is { } resolution && x.Entry.Release.Resolution == resolution)
                .ThenByDescending(x => x.Entry.Score).ThenByDescending(x => x.Entry.Hit.Seeders).ThenBy(x => x.Entry.Order).FirstOrDefault();
            if (best.Found is not { } chosen || picks.Count >= MaxPicks) continue;
            var r = best.Entry.Release;
            picks.Add(new(byEpisode.Key.Season, byEpisode.Key.Episode, chosen.Name, chosen.Magnet, chosen.Size, chosen.Seeders, chosen.Source, r.Group, r.Languages.ToList(), r.Resolution));
        }

        // The same words in another series' parentheses: they name nothing, and are forgotten.
        var words = releases.Where(x => x.Alternate is not null && Ours(x) is null).Select(x => ReleaseRanking.TitleKey(x.Alternate)).Where(x => !sure.Contains(x)).ToHashSet();
        learned.RemoveAll(x => words.Contains(ReleaseRanking.TitleKey(x)));

        var still = held.OrderBy(x => x.Order.Season).ThenBy(x => x.Order.Episode).ToList();
        var note = picks.Count > 0 ? new FollowNote("found", string.Join(", ", picks.Select(x => Label(new(x.Season, x.Episode)))))
            : still.Count > 0 ? new FollowNote("held", still[0].Label, still[0].Reason)
            : matched ? new FollowNote("nothing", newest is null ? null : Label(newest))
            : new FollowNote("unknown");
        return new(picks, note, learned, library, kept);
    }

    /// <summary>
    /// A release in the language taken before: MULTI stays MULTI, a French one French or MULTI, VOSTFR VOSTFR or MULTI,
    /// the original version never a French dub alone. Anything goes for the first one.
    /// </summary>
    public static bool SameLanguage(IReadOnlyList<string> languages, IReadOnlyList<string>? before)
    {
        if (before is null) return true;
        static bool French(IEnumerable<string> x) => x.Any(l => l is "VF" or "VFF" or "VFQ");
        var multi = languages.Contains("MULTI");
        if (before.Contains("MULTI")) return multi;
        if (French(before)) return multi || French(languages);
        if (before.Contains("VOSTFR")) return multi || languages.Contains("VOSTFR");
        return multi || !French(languages);
    }

    [GeneratedRegex(@"\s*\((?:19|20)\d\d\)\s*$")] private static partial Regex Year();
}
