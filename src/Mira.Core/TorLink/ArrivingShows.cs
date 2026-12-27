namespace Mira.Core.TorLink;

/// <summary>
/// A download of a series: its season as the series counts them, and what « Play » plays of it. <paramref name="Ranged"/>:
/// its name says which episodes it holds (« S02E01-E12 »), not only the season.
/// </summary>
public sealed record ArrivingPart(RelayDownload Download, DownloadPlay Play, bool Ranged)
{
    /// <summary>The seasons it brings, null for one whose number only counts from the show's beginning.</summary>
    public IReadOnlyList<int?> Seasons => ArrivingShows.Held(Download) is { Count: > 0 } files ? [.. files.Select(x => x.Season ?? Play.Season).Distinct().Order()]
        : Play.Several is (var first, { } last) ? [.. Enumerable.Range(first, last - first + 1).Select(x => (int?)x)] : [Play.Season];

    /// <summary>A few episodes said together (« S02E09-E10 »), not a season: counted, and shown, as episodes.</summary>
    internal bool Few => Play.Ranged && Play.Episodes.Count <= 3;
    /// <summary>A whole season, or enough of one to say how far it is.</summary>
    internal bool Season => Play.Pack && !Few;
}

/// <summary>
/// The downloads of one series, on its one card in the grid; <paramref name="Series"/>: the library's, null when it doesn't
/// have it yet (<paramref name="Name"/> and <paramref name="Year"/> as the downloads say them then).
/// </summary>
public sealed record ArrivingShow(MediaItem? Series, string Name, int? Year, IReadOnlyList<ArrivingPart> Parts)
{
    private bool All(Func<string, bool> status) => Parts.All(x => status(x.Download.Status));
    public bool Paused => All(x => x is "paused" or "stopped");
    public bool Adding => All(x => x == ArrivingShows.Adding);
    private bool Waiting => All(x => x is "queued" or "paused" or "stopped") && !Paused;
    private bool Away => All(x => x == ArrivingShows.Away);
    private bool Checking => ArrivingShows.Checking(Parts.Select(x => x.Download));
    /// <summary>One of its downloads has every season, however many.</summary>
    internal bool Complete => Parts.Any(x => x.Play.Several is (_, null));

    /// <summary>How much of everything that comes is there, each download by its size.</summary>
    public int Percent => ArrivingShows.Share(Parts.Select(x => x.Download));

    /// <summary>The pill on the poster: « 21% », « Paused », « Adding ».</summary>
    public string Pill => Paused ? L("En pause", "Paused") : Adding ? L("Rangement", "Adding") : L($"{Math.Min(Percent, 99)} %", $"{Math.Min(Percent, 99)}%");

    /// <summary>The seasons coming, an episode alone being none.</summary>
    internal IReadOnlyList<int?> Seasons => [.. Parts.Where(x => x.Season).SelectMany(x => x.Seasons).Distinct()];
    internal int Alone => Parts.Where(x => !x.Season).Sum(x => Math.Max(1, x.Play.Episodes.Count));

    /// <summary>Under its name: « 2 seasons arriving », « Season 3 · 15 min left », « S2 E9 · 3 min left », « 2 seasons · paused », « Season 3 · checking ».</summary>
    public string Line
    {
        get
        {
            var (seasons, alone) = (Seasons, Alone);
            // One download of several seasons, or of episodes said together: its own words, and its time left.
            var together = Parts is [{ Play: { Several: not null } or { Ranged: true } }] ? Parts[0].Play : null;
            var one = seasons.Count + alone == 1 || together is not null;
            var what = together is { Ranged: true } ? ArrivingShows.Code(together) : (together?.SeasonWords ?? (Complete ? L("Série complète", "Complete series") : null)) is { } words ? words
                : one && Parts.FirstOrDefault(x => !x.Play.Pack) is { } episode ? ArrivingShows.Code(episode.Play)
                : seasons is [{ } season] && alone == 0 ? ArrivingShows.SeasonName(season)
                : seasons is [null] && alone == 0 ? L($"{Parts[0].Play.Episodes.Count} épisodes", $"{Parts[0].Play.Episodes.Count} episodes")
                : ArrivingShows.Counted(seasons.Count, alone);
            if (Paused) return $"{what} · {L("en pause", "paused")}";
            if (Adding) return $"{what} · {L("rangement", "being added")}";
            if (Waiting) return $"{what} · {L("en attente", "waiting")}";
            if (Away) return $"{what} · {L("Mira déconnecté", "Mira disconnected")}";
            if (Checking) return $"{what} · {L("vérification", "checking")}";
            if (!one) return L($"{what} en route", $"{what} arriving");
            var left = Parts.Select(x => RemoteLines.TimeLeft(x.Download)).Max();
            return left is { } seconds ? $"{what} · {ArrivingShows.Left(seconds)}" : $"{what} · {L("en route", "arriving")}";
        }
    }
}

public enum ArrivingStage { Downloading, Waiting, Paused, Failed, Adding, Away }

/// <summary>
/// An episode still coming, at its number in its season. <paramref name="Play"/> and <paramref name="File"/>: what the server
/// PC is asked for to play it (« episode 38 » of a download that counts from the beginning). <paramref name="Percent"/>: how
/// much of it is there, null when only the whole download's is known (TorLink).
/// </summary>
public sealed record ArrivingEpisode(int Number, RelayDownload Download, DownloadPlay Play, int File, int? Percent)
{
    /// <summary>It can be played now: its download is neither failed nor being placed in the library, and the server PC is there.</summary>
    public bool Playable => Download.Status is not ("failed" or ArrivingShows.Adding or ArrivingShows.Away);
    /// <summary>Whole: it plays at once, though the rest still comes.</summary>
    public bool Ready => Playable && Percent >= 100;
    /// <summary>Some of it is there; or nothing yet, when its download is for it alone: on its way since it was asked for, not one of a season whose turn has not come.</summary>
    public bool Arriving => Download.Status == "downloading" && (Percent is > 0 and < 100 || Percent == 0 && !Play.Pack);
    /// <summary>« Ready », « Arriving », nothing before it began.</summary>
    public string Under => Ready ? L("Prêt", "Ready") : Arriving ? L("En route", "Arriving") : "";
}

/// <summary>
/// A season (or episodes of one) still coming, on its series' page: its pill, the line beside its name and its episodes,
/// those the library already has left out. <paramref name="Total"/>: how many it brings, null when its files are unknown.
/// </summary>
public sealed record ArrivingSeason(int Season, ArrivingStage Stage, int Percent, int? Total, IReadOnlyList<RelayDownload> Downloads, SortedDictionary<int, ArrivingEpisode> Episodes)
{
    public int Ready => Episodes.Values.Count(x => x.Ready);

    /// <summary>More than episodes one by one (a followed series'): its pill says how far it is.</summary>
    public bool Pack { get; init; }

    /// <summary>The title of a page's only season: « Season 1 · 28 ».</summary>
    public string Heading => ArrivingShows.SeasonName(Season) + (Total is { } total ? $"  ·  {total}" : "");

    /// <summary><see cref="Words"/> of a season without a pill (the only one of its page): its percent with them.</summary>
    public (string Main, string More) WordsAlone => Stage == ArrivingStage.Downloading && Words is var (main, more) && main != Pill ? (main, more.Length > 0 ? $"{Pill}  ·  {more}" : Pill) : Words;

    /// <summary>At the head of its « ⋮ »: « Season 3 · 53.2 GB ».</summary>
    public string Facts => ArrivingShows.SeasonName(Season) + (TitleStorage.Text(Downloads.Sum(x => x.Size)) is { } size ? $"  ·  {size}" : "");

    /// <summary>What can be done of it (its « ⋮ », the button on its line): the action the server PC is asked, its words and its icon; null while it is placed, or Mira is closed there.</summary>
    public (string Action, string Label, string Icon)? Control => Stage switch
    {
        ArrivingStage.Paused => ("resume", L("Reprendre", "Resume"), "play"),
        ArrivingStage.Failed => ("resume", L("Réessayer", "Try again"), "refresh"),
        ArrivingStage.Adding or ArrivingStage.Away => null,
        _ => ("pause", L("Mettre en pause", "Pause"), "pause"),
    };
    /// <summary>The downloads <see cref="Control"/> is about.</summary>
    public IEnumerable<RelayDownload> Controlled => Downloads.Where(x => Stage is ArrivingStage.Downloading or ArrivingStage.Waiting ? ArrivingShows.StageOf(x) is ArrivingStage.Downloading or ArrivingStage.Waiting : ArrivingShows.StageOf(x) == Stage);

    /// <summary>Beside its name on the pill: « 37% », « waiting », « paused », « failed », « adding ».</summary>
    public string Pill => Stage switch
    {
        ArrivingStage.Waiting => L("en attente", "waiting"),
        ArrivingStage.Paused => L("en pause", "paused"),
        ArrivingStage.Failed => L("échec", "failed"),
        ArrivingStage.Adding => L("rangement", "adding"),
        _ => L($"{Percent} %", $"{Percent}%"),
    };

    /// <summary>
    /// The line of the season: what it is at, then the rest in fainter ink (« 4 of 12 ready », « 15 min left »; « Paused »,
    /// « at 11% »); the second part empty when there is nothing more to say.
    /// </summary>
    public (string Main, string More) Words
    {
        get
        {
            switch (Stage)
            {
                case ArrivingStage.Waiting: return (L("Attend son tour", "Waiting for its turn"), "");
                case ArrivingStage.Paused: return (L("En pause", "Paused"), L($"à {Percent} %", $"at {Percent}%"));
                case ArrivingStage.Failed: return (L("Le téléchargement a échoué", "The download failed"), RemoteLines.Failure(Downloads.Select(x => x.Error).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))));
                case ArrivingStage.Adding: return (L("Rangement dans ta bibliothèque…", "Adding to your library…"), "");
                case ArrivingStage.Away: return (L("Mira est déconnecté sur le PC serveur", "Mira is disconnected on the server PC"), Pill);
            }
            var active = Downloads.Where(x => ArrivingShows.StageOf(x) == ArrivingStage.Downloading).ToList();
            var left = active.Select(RemoteLines.TimeLeft).Max();
            var checking = ArrivingShows.Checking(active);
            var rest = left is { } seconds ? checking ? L($"vérification, {ArrivingShows.Left(seconds)}", $"checking, {ArrivingShows.Left(seconds)}") : ArrivingShows.Left(seconds)
                : active.Any(RemoteLines.Checking) ? L("vérification…", "checking…")
                : active.All(x => x.Peers <= 0) ? L("recherche de pairs…", "looking for peers…") : L("en attente de données", "waiting for data");
            if (Total is { } total and > 1) return (L($"{Ready} sur {total} {(Ready > 1 ? "prêts" : "prêt")}", $"{Ready} of {total} ready"), rest);
            if (checking) return (RemoteLines.CheckingText, left is { } still ? ArrivingShows.Left(still) : "");
            return left is null ? (Pill, rest) : (rest, "");
        }
    }
}

/// <summary>
/// Seasons still downloading shown in their series (maquette A « Dans les pastilles », ogsas, 2026-12-24), never a poster per
/// download: which series of the library a download is of, its one card in the grid, and its seasons on its page, each
/// episode at its place. Windows and Mac.
/// </summary>
public static class ArrivingShows
{
    /// <summary>The status Mira gives a download that finished and that Jellyfin doesn't list yet (<see cref="ArrivingMemory"/>).</summary>
    public const string Adding = "adding";

    /// <summary>The status of all of them while Mira is closed on the server PC: nothing moves, nothing can be asked.</summary>
    public const string Away = "away";

    internal static string Left(double seconds) => L($"reste {RemoteLines.Remaining(seconds)}", $"{RemoteLines.Remaining(seconds)} left");

    /// <summary>« Season 2 », « Specials » as Jellyfin's own (<see cref="EpisodePages"/>).</summary>
    internal static string SeasonName(int season) => season == 0 ? L("Épisodes spéciaux", "Specials") : L($"Saison {season}", $"Season {season}");

    /// <summary>« S2 E9 », « S2 E9–10 », or « Episode 38 » numbered from the show's beginning.</summary>
    internal static string Code(DownloadPlay play) => play.Ranged ? L($"S{play.Season} É{play.Range}", $"S{play.Season} E{play.Range}") : play.Season is { } season ? L($"S{season} É{play.Episode}", $"S{season} E{play.Episode}") : L($"Épisode {play.Episode}", $"Episode {play.Episode}");

    /// <summary>« 2 seasons », « 3 episodes », « 1 season, 2 episodes ».</summary>
    internal static string Counted(int seasons, int episodes) => string.Join(", ", new[]
    {
        seasons > 0 ? Count(seasons, "saison", "saisons", "season", "seasons") : "", episodes > 0 ? Count(episodes, "épisode", "épisodes", "episode", "episodes") : "",
    }.Where(x => x.Length > 0));

    /// <summary>All of them came, and what is left is the server PC checking them (<see cref="RemoteLines.Checking"/>): their share is the one checked.</summary>
    internal static bool Checking(IEnumerable<RelayDownload> downloads) => downloads.Any(RemoteLines.Checking) && downloads.All(x => x.Progress >= 100);

    /// <summary>How much of several downloads is there, by their sizes; each alike when one's is unknown. One being checked beside another still coming has all come.</summary>
    internal static int Share(IEnumerable<RelayDownload> downloads)
    {
        var checking = Checking(downloads);
        var all = downloads.Select(x => (x.Size, Progress: checking ? RemoteLines.Share(x) : Math.Clamp(x.Progress, 0, 100))).ToList();
        if (all.Count == 0) return 0;
        return all.All(x => x.Size > 0) ? (int)(all.Sum(x => (double)x.Size * x.Progress) / all.Sum(x => (double)x.Size)) : all.Sum(x => x.Progress) / all.Count;
    }

    internal static ArrivingStage StageOf(RelayDownload download) => download.Status switch
    {
        "queued" => ArrivingStage.Waiting,
        "paused" or "stopped" => ArrivingStage.Paused,
        "failed" => ArrivingStage.Failed,
        Adding => ArrivingStage.Adding,
        Away => ArrivingStage.Away,
        _ => ArrivingStage.Downloading,
    };

    // ───────── which series

    private static readonly System.Text.RegularExpressions.Regex Year = new(@"\s*\((?:19|20)\d\d\)\s*$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// A series' names as <see cref="ReleaseRanking.TitleKey"/> has them, worked out once per copy of it: every download is
    /// looked for among all the series every 20 s, on the window's thread (0.1 to 0.4 s for 1,000 series and 20 downloads before).
    /// </summary>
    private static string[] Keys(MediaItem series) => NameKeys.GetValue(series, static x =>
        [.. new[] { x.Name, x.OriginalTitle }.Select(name => ReleaseRanking.TitleKey(Year.Replace(name ?? "", ""))).Where(key => key.Length > 0).Distinct()]);
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<MediaItem, string[]> NameKeys = [];

    /// <summary>The id of the series a download was asked from (« Get season 2 » of its page), null when it wasn't.</summary>
    public static string? Asked(RelayStatus status, string download) => status.Missing?.FirstOrDefault(x => x.InfoHash == download && x.SeriesId.Length > 0)?.SeriesId;

    /// <summary>
    /// The series of the library a download is of: the one it was asked from (<paramref name="asked"/>), else the only one of
    /// its name, of the same year when both are known (where Mira files it), else the one TMDB says it is
    /// (<paramref name="tmdb"/>: its number there, <see cref="DownloadPosters.Known"/>). Null when unsure (two series of that
    /// name, or none): it then has a card of its own, never the page of the wrong show.
    /// </summary>
    public static MediaItem? SeriesOf(RelayDownload download, IEnumerable<MediaItem> library, int? tmdb, string? asked)
    {
        var series = library as IReadOnlyCollection<MediaItem> ?? library.ToList();
        if (asked is not null && series.FirstOrDefault(x => x.Id == asked) is { } from) return from;
        if (DownloadPlays.Of(download) is not { Series: true } play) return null;
        var id = tmdb?.ToString(System.Globalization.CultureInfo.InvariantCulture);
        static string? Tmdb(MediaItem item) => item.ProviderIds?.FirstOrDefault(x => x.Key.Equals("Tmdb", StringComparison.OrdinalIgnoreCase)).Value is { Length: > 0 } value ? value : null;
        Predicate<string> named = ReleaseRanking.Keys(ReleaseRanking.Parse(download.Name)).Contains;
        var found = series.Where(x => Array.Exists(Keys(x), named) && !(play.Year is { } year && x.ProductionYear is { } its && Math.Abs(year - its) > 1)).Take(2).ToList();
        if (found is [var same]) return same;
        return id is not null && series.Where(x => Tmdb(x) == id).Take(2).ToList() is [var one] ? one : null;
    }

    /// <summary>The downloads of episodes among these, each with what it brings; <paramref name="series"/>: theirs, when the library has it (« Jujutsu Kaisen III - 05 » is its S03E05).</summary>
    public static List<ArrivingPart> Parts(IEnumerable<RelayDownload> downloads, MediaItem? series = null)
    {
        var parts = new List<ArrivingPart>();
        foreach (var download in downloads)
        {
            if (download.Status is "completed" or "seeding" || DownloadPlays.Of(download) is not { Series: true } play) continue;
            var release = ReleaseRanking.Parse(download.Name);
            if (series is not null && release.Season is null && ReleaseRanking.Of(release, Keys(series).ToHashSet()) is { Season: { } sequel }) play = play with { Season = sequel };
            parts.Add(new(download, play, release.LastEpisode is not null));
        }
        return parts;
    }

    // ───────── the grid

    /// <summary>One per series, in the downloads' order; a failed download has no card (Downloads says it, and the series' page).</summary>
    public static List<ArrivingShow> Group(IEnumerable<RelayDownload> downloads, Func<RelayDownload, MediaItem?> seriesOf)
    {
        var order = new List<string>();
        var groups = new Dictionary<string, (MediaItem? Series, List<ArrivingPart> Parts)>(StringComparer.Ordinal);
        // The key of one the library doesn't have: another download of it already there, when only one of them says its year.
        string Unseen(ArrivingPart part) => order.FirstOrDefault(x => groups[x] is { Series: null } its && its.Parts.All(y => SameUnseen(y, part))) ?? "name:" + part.Download.Id;
        foreach (var download in downloads)
        {
            if (download.Status == "failed") continue;
            var series = seriesOf(download);
            if (Parts([download], series) is not [var part]) continue;
            var key = series is not null ? "id:" + series.Id : Unseen(part);
            if (!groups.TryGetValue(key, out var group)) { groups[key] = group = (series, []); order.Add(key); }
            group.Parts.Add(part);
        }
        return [.. order.Select(x => groups[x]).Select(x => new ArrivingShow(x.Series, x.Series?.Name ?? x.Parts[0].Play.Title, x.Series?.ProductionYear ?? x.Parts.Select(y => y.Play.Year).FirstOrDefault(y => y is not null), x.Parts))];
    }

    /// <summary>What holds together the downloads of a series the library doesn't have: its name, and its year when both say it.</summary>
    internal static bool SameUnseen(ArrivingPart one, ArrivingPart other) => ReleaseRanking.TitleKey(one.Play.Title) == ReleaseRanking.TitleKey(other.Play.Title)
        && (one.Play.Year is not { } year || other.Play.Year is not { } its || year == its);

    /// <summary>The card of a series still coming: the library's title, or one of its own (« arriving-… ») when it doesn't have it.</summary>
    /// <param name="found">What TMDB said of one the library doesn't have: its name, its year, its summary and its rating.</param>
    public static MediaItem Card(ArrivingShow show, FoundTitle? found = null) => show.Series is { } series ? series with { Coming = show }
        : new MediaItem { Id = "arriving-" + show.Parts[0].Download.Id, Name = found?.Name ?? show.Name, Type = "Series", ProductionYear = found?.Year ?? show.Year, Overview = found?.Overview, CommunityRating = (float?)found?.Rating, Coming = show };

    /// <summary>
    /// The grid's titles with those series: in « Recently added », first; in another order, the library's at their place
    /// (when their page comes) and those it doesn't have yet before them all. Never the same series twice.
    /// </summary>
    public static List<MediaItem> Place(IReadOnlyList<MediaItem> items, IReadOnlyList<ArrivingShow> shows, bool recent)
    {
        if (shows.Count == 0) return [.. items];
        var known = shows.Where(x => x.Series is not null).ToDictionary(x => x.Series!.Id);
        if (recent)
        {
            var listed = items.Where(x => known.ContainsKey(x.Id)).GroupBy(x => x.Id).ToDictionary(x => x.Key, x => x.First());
            // The grid's own copy of a title says more than the list of series (its progress, its pictures).
            return [.. shows.Select(x => x.Series is { } series && listed.TryGetValue(series.Id, out var item) ? item with { Coming = x } : Named(x)), .. items.Where(x => !known.ContainsKey(x.Id))];
        }
        return [.. shows.Where(x => x.Series is null).Select(Named), .. items.Select(x => known.TryGetValue(x.Id, out var show) ? x with { Coming = show } : x)];
    }

    /// <summary>Its card, with what TMDB said of it already.</summary>
    private static MediaItem Named(ArrivingShow show) => Card(show, show.Series is null ? DownloadPosters.Known(show.Parts[0].Play) : null);

    /// <summary>After « 21 titles »: « · 2 seasons arriving »; empty when nothing comes.</summary>
    public static string CountLine(IReadOnlyList<ArrivingShow> shows)
    {
        // A complete series doesn't say how many seasons it has.
        if (shows.Any(x => x.Complete)) return $" · {Count(shows.Count, "série en route", "séries en route", "show arriving", "shows arriving")}";
        var (seasons, episodes) = (shows.Sum(x => x.Seasons.Count), shows.Sum(x => x.Alone));
        return seasons + episodes == 0 ? "" : L($" · {Counted(seasons, episodes)} en route", $" · {Counted(seasons, episodes)} arriving");
    }

    // ───────── each episode, by the files of qBittorrent

    /// <summary>The episodes a download holds, by its files, with how much of each is there or without (TorLink); none when nothing lists them.</summary>
    internal static IReadOnlyList<(int? Season, int Episode, int? Percent)> Held(RelayDownload download) =>
        download.Episodes is { Count: > 0 } files ? [.. files.Select(x => (x.Season, x.Episode, (int?)x.Progress))] : [.. (download.Holds ?? []).Select(x => (x.Season, x.Episode, (int?)null))];

    /// <summary>
    /// What each episode of a torrent has, from its files: its videos, without samples, creditless openings and bonus, nor
    /// those left out of the download (priority 0), except those only set aside while another one is watched
    /// (<paramref name="held"/>: their indexes). 99 at most until a file is whole. None that says its episode by itself
    /// (« 01.mkv », « S05.mp4 »), or a torrent whose <paramref name="name"/> says nothing of a series
    /// (<paramref name="series"/> false): as they will be placed, nothing for films.
    /// </summary>
    public static List<RelayEpisode> Files(IReadOnlyList<TorrentLayout> files, IReadOnlyCollection<int> held, string name = "", bool series = true)
    {
        var episodes = new SortedDictionary<(int Season, int Episode), RelayEpisode>();
        void Add(int? season, int first, int last, double share)
        {
            var progress = share >= 1 ? 100 : (int)Math.Clamp(Math.Floor(share * 100), 0, 99);
            for (var n = first; n <= last; n++) episodes[(season ?? -1, n)] = new(season, n, progress);
        }
        // Two files of one episode: the bigger one, as it is placed (MediaPlanner).
        var videos = files.OrderBy(x => x.Size).Where(file =>
            (file.Priority != 0 || file.Progress > 0 || held.Contains(file.Index))
            && ReleaseName.IsVideo(file.Path) && !ReleaseName.IsSample(file.Path) && !ReleaseName.InExtrasFolder(file.Path) && ReleaseName.CreditlessLabel(FileName(file), bare: false) is null).ToList();
        foreach (var file in series ? videos : [])
        {
            var release = ReleaseRanking.Parse(Path.GetFileNameWithoutExtension(FileName(file)));
            if (release.Half is not null || release.Episode is not ({ } first and > 0)) continue;
            Add(ReleaseRanking.SeasonOf(release, file.Path), first, release.LastEpisode is { } to && to > first && to - first < 10 ? to : first, file.Progress);
        }
        if (episodes.Count > 0 || videos.Count == 0) return [.. episodes.Values];
        foreach (var episode in MagnetLinks.Read(name, [.. videos.Select(x => new LinkFile(x.Index, x.Path.Replace('\\', '/'), x.Size))]).Episodes)
            if (episode.Number > 0 && videos.FirstOrDefault(x => x.Index == episode.Files[0]) is { } file) Add(episode.Season, episode.Number, episode.Last ?? episode.Number, file.Progress);
        return [.. episodes.Values];
        static string FileName(TorrentLayout file) => Path.GetFileName(file.Path.Replace('\\', '/'));
    }

    // ───────── the series' page

    /// <summary>
    /// The seasons still coming, by number: each episode where TheTVDB has it, without those the library already holds (a
    /// better version of one is on its way: nothing new for the page). <paramref name="held"/>: the library's episodes;
    /// <paramref name="virtuals"/>: TheTVDB's others.
    /// </summary>
    public static SortedDictionary<int, ArrivingSeason> Seasons(IEnumerable<ArrivingPart> parts, IReadOnlyList<MediaItem> held, IReadOnlyList<MediaItem> virtuals)
    {
        var numbers = held.Concat(virtuals).Where(x => x.ParentIndexNumber >= 1 && x.IndexNumber >= 1)
            .GroupBy(x => x.ParentIndexNumber!.Value).OrderBy(x => x.Key).ToDictionary(x => x.Key, x => (First: x.Min(e => e.IndexNumber!.Value), Last: x.Max(e => Math.Max(e.IndexNumber!.Value, e.IndexNumberEnd ?? 0))));
        var owned = held.Where(x => x.IndexNumber is not null).SelectMany(x => Enumerable.Range(x.IndexNumber!.Value, Math.Clamp((x.IndexNumberEnd ?? x.IndexNumber.Value) - x.IndexNumber.Value, 0, 50) + 1).Select(n => (x.ParentIndexNumber ?? 1, n))).ToHashSet();
        var dated = virtuals.Select(x => x.ParentIndexNumber).OfType<int>().ToHashSet();
        var today = DateOnly.FromDateTime(DateTime.Now);
        var found = new SortedDictionary<int, List<(ArrivingEpisode Episode, ArrivingPart Part, bool Known)>>();
        foreach (var part in parts)
        {
            var play = part.Play;
            var files = Held(part.Download);
            List<(int? Season, int Number, int? Percent)> brings;
            if (files.Count > 0) brings = [.. files.Select(x => (x.Season ?? play.Season, x.Episode, x.Percent))];
            else if (play.Episode is { } single) brings = [(play.Season, single, RemoteLines.Share(part.Download))];
            else if (part.Ranged || play.Season is null) brings = [.. play.Episodes.Select(x => (play.Season, x, (int?)null))];
            else brings = [.. Whole(play, held, virtuals, today).Select(x => ((int?)x.Season, x.Number, (int?)null))];
            var shifts = brings.Where(x => x.Season is not null).GroupBy(x => x.Season!.Value).ToDictionary(x => x.Key, x => Shift(x.Key, x.Min(y => y.Number), x.Max(y => y.Number), numbers, dated.Contains(x.Key)));
            foreach (var (season, number, percent) in brings)
            {
                var place = season is { } its ? (Season: its, Number: number - shifts[its]) : Counted(number, numbers);
                if (owned.Contains(place)) continue;
                if (!found.TryGetValue(place.Season, out var list)) found[place.Season] = list = [];
                // What the server PC is asked: the season and the number the file has.
                list.Add((new(place.Number, part.Download, play with { Season = season, Several = null, Ranged = false }, number, percent), part, files.Count > 0 || play.Episode is not null));
            }
        }
        var seasons = new SortedDictionary<int, ArrivingSeason>();
        foreach (var (season, all) in found)
        {
            // Another download of the season goes on: the failed one is only in Downloads.
            var going = all.Any(x => x.Part.Download.Status != "failed") ? all.Where(x => x.Part.Download.Status != "failed").ToList() : all;
            var episodes = new SortedDictionary<int, ArrivingEpisode>();
            foreach (var (episode, _, _) in going)
                if (!episodes.TryGetValue(episode.Number, out var other) || (episode.Playable, episode.Percent ?? -1).CompareTo((other.Playable, other.Percent ?? -1)) > 0) episodes[episode.Number] = episode;
            var downloads = going.Select(x => x.Part.Download).DistinctBy(x => x.Id).ToList();
            var stages = downloads.Select(StageOf).ToList();
            var stage = new[] { ArrivingStage.Downloading, ArrivingStage.Adding, ArrivingStage.Waiting, ArrivingStage.Paused, ArrivingStage.Away }.Where(stages.Contains).DefaultIfEmpty(ArrivingStage.Failed).First();
            // A download of several seasons: this one's own share, by its episodes.
            var shared = going.Any(x => found.Any(y => y.Key != season && y.Value.Any(z => z.Part.Download.Id == x.Part.Download.Id)));
            var percent = shared && going.All(x => x.Episode.Percent is not null) ? (int)episodes.Values.Average(x => x.Percent ?? 0) : Share(downloads);
            seasons[season] = new(season, stage, stage == ArrivingStage.Adding ? 100 : Math.Min(percent, 99), going.All(x => x.Known) ? episodes.Count : null, downloads, episodes) { Pack = going.Any(x => x.Part.Season) };
        }
        return seasons;
    }

    /// <summary>What a page shows of them as tiles, whatever their progress: the same, its tiles stay and only their words change.</summary>
    public static string Outline(IReadOnlyDictionary<int, ArrivingSeason> seasons) => string.Join('|', seasons.Values.Select(x => $"{x.Season}:{x.Pack}:{string.Join(',', x.Episodes.Keys)}"));

    /// <summary>What « Watch » plays of a series the library has nothing of: its first episode still coming that can be played.</summary>
    public static ArrivingEpisode? First(IReadOnlyDictionary<int, ArrivingSeason> seasons) => seasons.Values.Where(x => x.Season > 0).SelectMany(x => x.Episodes.Values).FirstOrDefault(x => x.Playable);

    /// <summary>« S01 E01 », as « Watch » says it.</summary>
    public static string WatchCode(int season, ArrivingEpisode episode) => $"S{season:00} E{episode.Number:00}";

    /// <summary>The numbers of a season's episodes TheTVDB says are out and the library doesn't have.</summary>
    private static List<int> Aired(IEnumerable<MediaItem> virtuals, int season, DateOnly today) =>
        [.. virtuals.Where(x => x.ParentIndexNumber == season && x.IndexNumber >= 1 && EpisodeCalendar.AirDay(x) <= today).Select(x => x.IndexNumber!.Value).Distinct().Order()];

    /// <summary>
    /// The episodes of whole seasons whose files are unknown (TorLink): those TheTVDB says are out and the library doesn't have.
    /// A season neither of them knows gets <see cref="DownloadPlays.Guessed"/>, never one the library has: it would only gain
    /// episodes that don't exist.
    /// </summary>
    private static IEnumerable<(int Season, int Number)> Whole(DownloadPlay play, IReadOnlyList<MediaItem> held, IReadOnlyList<MediaItem> virtuals, DateOnly today)
    {
        var has = held.Select(x => x.ParentIndexNumber ?? 1).ToHashSet();
        IEnumerable<int> seasons = play.Several switch
        {
            (var first, { } last) => Enumerable.Range(first, last - first + 1),
            (_, null) when has.Count > 0 || virtuals.Any(x => x.ParentIndexNumber > 0) => virtuals.Select(x => x.ParentIndexNumber).OfType<int>().Where(x => x > 0).Distinct().Order(),
            _ => [play.Season ?? 1],
        };
        foreach (var season in seasons)
        {
            var aired = Aired(virtuals, season, today);
            foreach (var number in aired.Count > 0 ? aired : has.Contains(season) ? [] : play.Episodes) yield return (season, number);
        }
    }

    /// <summary>
    /// How much to take from the numbers of a download that says a season but counts from the show's beginning (« S02E38 » of a
    /// series whose first season has 24: S02E14); 0 when they are its season's own, as soon as one of them
    /// (<paramref name="first"/>) can only be. A season TheTVDB says nothing of (<paramref name="dated"/> false) may be longer
    /// than those before it: its next episode is its own, and one the library has nothing of is counted on only from a number
    /// few seasons reach.
    /// </summary>
    private static int Shift(int season, int first, int last, Dictionary<int, (int First, int Last)> known, bool dated)
    {
        var before = 0;
        foreach (var (its, range) in known) if (its < season) before = range.First > before ? range.Last : before + range.Last;
        var end = known.TryGetValue(season, out var own) ? own.Last : 0;
        if (before == 0 || first <= before) return 0;
        return (dated ? last > end : end > 0 ? first > end + 1 && first - before > end : first > ReleaseRanking.LongSeason) ? before : 0;
    }

    /// <summary>Where an episode counted from the show's beginning is in the series: « - 38 » of one whose first season has 24 is S02E14.</summary>
    private static (int Season, int Number) Counted(int number, Dictionary<int, (int First, int Last)> known)
    {
        var before = 0;
        (int Season, int Number)? place = null;
        foreach (var (its, range) in known)
        {
            // A season TheTVDB numbers on from the one before it: the number is its own.
            var offset = before > 0 && range.First > before ? 0 : before;
            if (number <= offset) break;
            place = (its, number - offset);
            if (number - offset <= range.Last) break;
            before = offset + range.Last;
        }
        return place ?? (1, number);
    }

    /// <summary>
    /// The lines of a season's page (<see cref="EpisodeShelf.Lines"/>) with its episodes still coming, each one of its own at
    /// its place: missing ones cut around it, and, for an episode TheTVDB doesn't know, a line made from its number.
    /// </summary>
    public static List<ShelfLine> Lines(ArrivingSeason arriving, IReadOnlyList<MediaItem> shown, IReadOnlyList<MediaItem> virtuals, int season, DateOnly today, bool showMissing,
        bool firstPage = true, bool lastPage = true, IReadOnlyList<MediaItem>? seasonEpisodes = null)
    {
        var lines = new List<ShelfLine>();
        var placed = new HashSet<int>();
        foreach (var line in EpisodeShelf.Lines(shown, virtuals, season, firstPage, lastPage, today, showMissing: true, seasonEpisodes))
        {
            if (line.Kind == ShelfKind.Episode) { lines.Add(line); continue; }
            foreach (var episode in line.Episodes)
            {
                if (episode.IndexNumber is { } n && arriving.Episodes.ContainsKey(n)) { lines.Add(new(ShelfKind.Arriving, [episode])); placed.Add(n); }
                else if (line.Kind == ShelfKind.Missing && !showMissing) continue;
                else if (line.Kind != ShelfKind.Coming && lines.Count > 0 && lines[^1].Kind == line.Kind) lines[^1] = lines[^1] with { Episodes = [.. lines[^1].Episodes, episode] };
                else lines.Add(new(line.Kind, [episode]));
            }
        }
        // Those TheTVDB gives no day of, or doesn't know: between the numbers of this page only.
        var numbers = shown.Select(x => x.IndexNumber).OfType<int>().ToList();
        var whole = (seasonEpisodes ?? shown).Where(x => EpisodePages.Season(x) == season).Select(x => x.IndexNumber).OfType<int>().ToHashSet();
        var next = numbers.Count == 0 ? int.MaxValue : whole.Where(x => x > numbers.Max()).DefaultIfEmpty(int.MaxValue).Min();
        foreach (var number in arriving.Episodes.Keys.Where(x => !placed.Contains(x) && !whole.Contains(x)))
        {
            if (numbers.Count > 0 && (!firstPage && number < numbers.Min() || !lastPage && number > next)) continue;
            var item = virtuals.FirstOrDefault(x => x.ParentIndexNumber == season && x.IndexNumber == number)
                ?? new MediaItem { Id = $"arriving-{season}-{number}", Type = "Episode", LocationType = "Virtual", ParentIndexNumber = season, IndexNumber = number };
            var at = lines.FindIndex(x => x.First.IndexNumber > number);
            lines.Insert(at < 0 ? lines.Count : at, new(ShelfKind.Arriving, [item]));
        }
        return lines;
    }

    /// <summary>
    /// The seasons' pills with those still coming that the library has none of: at their place, under their name alone (no
    /// « not in library »: they are on their way), whatever « Show missing episodes » says. <paramref name="pages"/>:
    /// <see cref="EpisodeShelf.Pages"/>'s.
    /// </summary>
    public static List<EpisodePage> Pages(IReadOnlyList<EpisodePage> pages, IReadOnlyList<MediaItem> held, IReadOnlyList<MediaItem> virtuals, IReadOnlyDictionary<int, ArrivingSeason> arriving)
    {
        var has = held.Select(EpisodePages.Season).ToHashSet();
        var coming = arriving.Keys.Where(x => !has.Contains(x)).ToList();
        if (coming.Count == 0) return [.. pages];
        var absent = pages.Where(x => x.Absent).Select(x => x.Season).Concat(coming).ToHashSet();
        // The names decided with theirs, as those of every season of the row (EpisodePages.Labels).
        var theirs = virtuals.Where(x => x.ParentIndexNumber is { } s && absent.Contains(s)).Concat(coming.Select(x => new MediaItem { Type = "Episode", ParentIndexNumber = x })).ToList();
        var labels = EpisodePages.Labels(held, theirs);
        List<EpisodePage> all = [.. EpisodePages.From(held, theirs), .. pages.Where(x => x.Absent && !coming.Contains(x.Season)), .. coming.Select(x => new EpisodePage(x, 0, 0, labels.GetValueOrDefault(x) ?? SeasonName(x), Absent: true))];
        return [.. all.Where(x => x.Season == 0), .. all.Where(x => x.Season != 0).OrderBy(x => x.Season).ThenBy(x => x.Skip)];
    }
}

/// <summary>
/// The downloads as the relay lists them, and those that just finished: gone from the list, not in Jellyfin yet
/// (<see cref="ArrivingShows.Adding"/>), so a season never goes away between its last percent and its episodes. One left
/// before its end was cancelled: it goes, unless the server PC then says it places it, or placed it. While Mira is closed on
/// that PC, its last list stays as it was: <see cref="ArrivingShows.Away"/>.
/// </summary>
public sealed class ArrivingMemory
{
    /// <summary>How long a finished one is said « being added », at most: Jellyfin lists it in a minute or two.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(15);
    /// <summary>One gone at this percent is taken for finished; below, only the server PC says so.</summary>
    private const int Done = 99;
    /// <summary>How long a cancelled one may stay listed: Mira on the server PC looks every few seconds.</summary>
    private static readonly TimeSpan Going = TimeSpan.FromMinutes(2);
    private readonly Dictionary<string, DateTimeOffset> _cancelled = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (RelayDownload Last, DateTimeOffset? Gone)> _seen = new(StringComparer.Ordinal);

    public List<RelayDownload> Read(RelayStatus status, DateTimeOffset now)
    {
        var all = new List<RelayDownload>();
        var listed = new HashSet<string>(StringComparer.Ordinal);
        var away = status.Agent is { Online: false };
        foreach (var control in status.Controls.Where(x => x.Action == "delete")) Forget(control.Target, now);
        foreach (var id in _cancelled.Where(x => now - x.Value > Going).Select(x => x.Key).ToList()) _cancelled.Remove(id);
        foreach (var download in status.Downloads)
        {
            if (download.Status is "completed" or "seeding") continue;
            listed.Add(download.Id);
            if (!_cancelled.ContainsKey(download.Id)) _seen[download.Id] = (download, null);
            all.Add(away && download.Status != "failed" ? download with { Status = ArrivingShows.Away, Progress = RemoteLines.Share(download), Speed = 0, Eta = null } : download);
        }
        // Gone as it was asked: the same one, asked for again, is a download like any other.
        foreach (var id in _cancelled.Keys.Where(x => !listed.Contains(x)).ToList()) _cancelled.Remove(id);
        foreach (var (id, (last, gone)) in _seen.Where(x => !listed.Contains(x.Key)).ToList())
        {
            // Being placed: from one disk to another, a big season takes longer than any patience.
            var sorting = status.Sorting?.Contains(id) == true && last.Status != "failed";
            var since = gone is { } left && !sorting ? left : now;
            _seen[id] = (sorting ? last with { Progress = 100 } : last, sorting ? null : since);
            var placed = status.Placed.FirstOrDefault(x => x.Id == id);
            var finished = status.Downloads.Any(x => x.Id == id) || placed is not null || sorting || last.Progress >= Done;
            if (now - since > Patience || placed is { Ok: false } or { ItemId: not null }) { _seen.Remove(id); continue; }
            if (finished && last.Status != "failed") all.Add(last with { Status = ArrivingShows.Adding, Progress = 100, Speed = 0, Eta = null, Error = null });
        }
        return all;
    }

    /// <summary>One cancelled: gone from the list, it isn't being added, however far it was.</summary>
    public void Forget(string download, DateTimeOffset now) { _seen.Remove(download); _cancelled[download] = now; }

    /// <summary>Another account or server: nothing seen yet.</summary>
    public void Clear() { _seen.Clear(); _cancelled.Clear(); }
}

/// <summary>
/// What each episode of the seasons in qBittorrent has, for the page of their series: the agent on Jellyfin's PC reads a
/// torrent's files again only when more of it came, when an episode is set aside for another, or while qBittorrent checks what
/// it received (an episode is whole once checked, and nothing more comes by then), never at each visit.
/// </summary>
public sealed class TorrentEpisodes
{
    private readonly Dictionary<string, (string State, List<RelayEpisode>? Episodes, bool Film)> _read = new(StringComparer.Ordinal);

    /// <param name="held">The files set aside while another episode is watched (<see cref="LiveAgent.Held"/>), by their indexes.</param>
    public async Task<List<RelayDownload>> AddAsync(QBittorrentClient client, IReadOnlyList<RelayDownload> downloads, Func<string, IReadOnlyCollection<int>> held, CancellationToken ct)
    {
        var all = new List<RelayDownload>();
        foreach (var download in downloads)
        {
            if (!DownloadPlays.MayHoldEpisodes(download, out var series)) { all.Add(download); continue; }
            var aside = held(download.Id);
            var state = $"{download.Downloaded}|{download.Size}|{string.Join(',', aside.Order())}";
            if (!_read.TryGetValue(download.Id, out var known) || !known.Film && (known.State != state || RemoteLines.Checking(download)))
            {
                try
                {
                    var files = await client.LayoutAsync(download.Id, ct);
                    var episodes = ArrivingShows.Files(files, aside, download.Name, series);
                    // No files yet (a magnet link without its metadata): asked again next time. A film's never say more.
                    known = (episodes.Count == 0 ? "" : state, episodes.Count is 0 or > RelayEpisode.Most ? null : episodes, !series && files.Count > 0 && episodes.Count == 0);
                    _read[download.Id] = known;
                }
                // Too slow to answer, or busy: what was known of it stays.
                catch (Exception ex) when (ex is HttpRequestException or QBittorrentException || ex is OperationCanceledException && !ct.IsCancellationRequested) { }
            }
            all.Add(download with { Episodes = known.Episodes });
        }
        foreach (var gone in _read.Keys.Except(downloads.Select(x => x.Id)).ToList()) _read.Remove(gone);
        return all;
    }
}

/// <summary>
/// The episodes of the seasons in TorLink, by the file list it saves as a download starts (its .torrent): TorLink says how
/// far the whole is, never each of its files. Read once per download, on Jellyfin's PC.
/// </summary>
public sealed class ListedEpisodes
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, List<RelayNumber>> _read = new(StringComparer.Ordinal);

    public List<RelayDownload> Add(TorLinkState state, IReadOnlyList<RelayDownload> downloads)
    {
        lock (_gate)
        {
            foreach (var gone in _read.Keys.Except(downloads.Select(x => x.Id)).ToList()) _read.Remove(gone);
            return [.. downloads.Select(x => DownloadPlays.MayHoldEpisodes(x, out var series) && Read(state, x, series) is { Count: > 0 and <= RelayEpisode.Most } holds ? x with { Holds = holds } : x)];
        }
    }

    private List<RelayNumber>? Read(TorLinkState state, RelayDownload download, bool series)
    {
        if (_read.TryGetValue(download.Id, out var known)) return known;
        // Not saved yet (a magnet link whose files nobody told it): read again next time.
        if (state.ReadTorrent(download.Id) is not { } torrent) return null;
        return _read[download.Id] = [.. ArrivingShows.Files([.. torrent.Files.Select((x, i) => new TorrentLayout(i, x.RelativePath, x.Length, 0, 0, 1))], [], download.Name, series).Select(x => new RelayNumber(x.Season, x.Episode))];
    }
}

/// <summary>
/// The series still coming, for the grid and for their pages: the relay's list, and each download's series in the library.
/// Every series' name is read from Jellyfin once per change of the downloads, then the cards of those concerned; TMDB is asked
/// (by the extension, as for the poster of a download: <see cref="DownloadPosters"/>) only about one no name matches.
/// </summary>
public sealed class ArrivingReader
{
    private static readonly TimeSpan Again = TimeSpan.FromMinutes(5), Soon = TimeSpan.FromSeconds(10);
    private readonly ArrivingMemory _memory = new();
    private JellyfinClient? _client;
    private RelayStatus? _status;
    private List<MediaItem> _library = [];
    private Dictionary<string, MediaItem> _cards = [];
    private string _read = "";
    private DateTime _readAt;

    /// <summary>Every download, those just finished included (<see cref="ArrivingShows.Adding"/>).</summary>
    public IReadOnlyList<RelayDownload> Downloads { get; private set; } = [];
    /// <summary>One per series, the failed ones left out.</summary>
    public IReadOnlyList<ArrivingShow> Shows { get; private set; } = [];

    private MediaItem? SeriesOf(RelayDownload download) => _status is not { } status ? null
        : ArrivingShows.SeriesOf(download, _library, DownloadPlays.Of(download) is { Series: true } play ? DownloadPosters.Known(play)?.Id : null, ArrivingShows.Asked(status, download.Id));

    /// <summary>What comes for this series of the library, on its page: a failed download too.</summary>
    public List<ArrivingPart> Of(string series) => _library.FirstOrDefault(x => x.Id == series) is { } known ? ArrivingShows.Parts(Downloads.Where(x => SeriesOf(x)?.Id == series), known) : [];

    /// <summary>What comes for the series of a page: the library's, or one of its own (<see cref="ArrivingShows.Card"/>).</summary>
    public List<ArrivingPart> Of(MediaItem page)
    {
        if (page.Coming is not { Series: null } show) return Of(page.Id);
        return [.. ArrivingShows.Parts(Downloads.Where(x => SeriesOf(x) is null)).Where(x => show.Parts.All(y => ArrivingShows.SameUnseen(y, x)))];
    }

    /// <summary>The library's series a page of its own was about, once Jellyfin lists it: the page becomes its.</summary>
    public MediaItem? Now(MediaItem page) => page.Coming is { Series: null } show && show.Parts.Select(x => SeriesOf(x.Download)).FirstOrDefault(x => x is not null) is { } series ? _cards.GetValueOrDefault(series.Id, series) : null;

    /// <summary>What was just asked of a download, until the server PC says it did it: Mira on it looks every few seconds.</summary>
    private readonly Dictionary<string, (string Status, DateTime At)> _expected = new(StringComparer.Ordinal);
    private static readonly TimeSpan Believed = TimeSpan.FromSeconds(20);
    private static bool Same(string said, string expected) => expected == "paused" ? said is "paused" or "stopped" : said is "downloading" or "queued" or "completed" or "seeding" or ArrivingShows.Adding;

    /// <summary>« Pause », « Resume » or « Try again » was pressed and taken: <paramref name="status"/> (« paused », « downloading ») is said at once.</summary>
    public void Expect(string download, string status)
    {
        _expected[download] = (status, DateTime.UtcNow);
        Downloads = Believe(Downloads);
        Shows = Grouped();
    }

    /// <summary>One was cancelled from here: once gone, it isn't said « being added ».</summary>
    public void Forget(string download) => _memory.Forget(download, DateTimeOffset.UtcNow);

    private List<RelayDownload> Believe(IReadOnlyList<RelayDownload> downloads)
    {
        foreach (var (id, (_, at)) in _expected.ToList())
            if (DateTime.UtcNow - at > Believed) _expected.Remove(id);
        return [.. downloads.Select(x => _expected.TryGetValue(x.Id, out var asked) && !Same(x.Status, asked.Status) ? x with { Status = asked.Status, Speed = 0, Eta = null, Error = null } : x)];
    }

    /// <summary>The relay's answer, and what Jellyfin has to say of it.</summary>
    public async Task ReadAsync(JellyfinClient client, RelayStatus status, CancellationToken ct)
    {
        if (!ReferenceEquals(client, _client)) { _client = client; Clear(); }
        _status = status;
        var said = _memory.Read(status, DateTimeOffset.UtcNow);
        foreach (var download in said) if (_expected.TryGetValue(download.Id, out var asked) && Same(download.Status, asked.Status)) _expected.Remove(download.Id);
        Downloads = Believe(said);
        var series = Downloads.Where(x => DownloadPlays.Of(x) is { Series: true }).ToList();
        var ids = string.Join(',', series.Select(x => $"{x.Id}{(x.Status == ArrivingShows.Adding ? "+" : "")}"));
        // The last one placed: read once more too, for the page of a series that just came into the library.
        if (ids != _read || series.Any(x => SeriesOf(x) is null && DateTime.UtcNow - _readAt > (x.Status == ArrivingShows.Adding ? Soon : Again)))
        {
            _library = (await client.SeriesNamesAsync(ct).ConfigureAwait(true)).Items;
            (_read, _readAt) = (ids, DateTime.UtcNow); _cards = [];
        }
        await GroupAsync(client, ct).ConfigureAwait(true);
    }

    private async Task GroupAsync(JellyfinClient client, CancellationToken ct)
    {
        var missing = Downloads.Select(SeriesOf).OfType<MediaItem>().Select(x => x.Id).Distinct().Where(x => !_cards.ContainsKey(x)).ToList();
        if (missing.Count > 0) foreach (var card in (await client.SeriesCardsAsync(missing, ct).ConfigureAwait(true)).Items) _cards[card.Id] = card;
        Shows = Grouped();
    }
    private List<ArrivingShow> Grouped() => ArrivingShows.Group(Downloads, x => SeriesOf(x) is { } series ? _cards.GetValueOrDefault(series.Id, series) : null);

    /// <summary>TMDB asked which series the others are, once each; true when one is now the library's (<see cref="Shows"/> changed).</summary>
    public async Task<bool> NameAsync(JellyfinClient client, CancellationToken ct = default)
    {
        var unknown = Shows.Where(x => x.Series is null).ToList();
        if (unknown.Count == 0) return false;
        await Task.WhenAll(unknown.Select(x => DownloadPosters.TitleAsync(client, x.Parts[0].Play))).ConfigureAwait(true);
        if (!ReferenceEquals(client, _client) || !unknown.Any(x => SeriesOf(x.Parts[0].Download) is not null)) return false;
        await GroupAsync(client, ct).ConfigureAwait(true);
        return true;
    }

    /// <summary>Another account or server, or one that no longer sees the downloads.</summary>
    public void Clear() { _memory.Clear(); _expected.Clear(); _status = null; _library = []; _cards = []; _read = ""; Downloads = []; Shows = []; }
}
