namespace Mira.Core.TorLink;

/// <summary>
/// What « Play » on a download still coming (in Downloads, or its card in the library) plays: a film, the episode it is, or,
/// for a pack, the episode chosen among <see cref="Episodes"/>. <paramref name="Title"/> and <paramref name="Year"/> are read
/// from its name, as the library's card shows them.
/// </summary>
public sealed record DownloadPlay(string Title, int? Year, bool Series, int? Season, int? Episode, IReadOnlyList<int> Episodes, bool Anime)
{
    /// <summary>A pack: one of its episodes is chosen first.</summary>
    public bool Pack => Episodes.Count > 0;

    /// <summary>
    /// More than one season (« S01-S05 »), the last one null when nothing says how many (« Complete Series »); « Play » starts
    /// with <see cref="Season"/>, the first there is.
    /// </summary>
    public (int First, int? Last)? Several { get; init; }

    /// <summary>Its name says which episodes of its season it has: « S02E01-E12 », « S02E09-E10 ».</summary>
    public bool Ranged { get; init; }

    /// <summary>What it brings of the series, in words: « Season 2 », « Seasons 1 to 5 », « Complete series »; null when only its episodes say it.</summary>
    public string? SeasonWords => Several is (var first, { } last) ? L($"Saisons {first} à {last}", $"Seasons {first} to {last}") : Several is not null ? L("Série complète", "Complete series")
        : Season is { } season ? ArrivingShows.SeasonName(season) : null;

    /// <summary>« 9–10 », the episodes of one <see cref="Ranged"/>.</summary>
    internal string Range => Episodes.Count > 1 ? $"{Episodes[0]}–{Episodes[^1]}" : $"{Episodes[0]}";
}

public static class DownloadPlays
{
    /// <summary>The most episodes a pack offers when neither its files nor its name say how many (a long season, a cour of anime).</summary>
    public const int Guessed = 24;

    /// <summary>
    /// Whether a download can be played while it comes: under way, waiting or paused (never failed, never finished, which
    /// is in the library or about to be), and a video by its name (a film, an episode or a pack of them). One that came whole
    /// and whose pieces are still checked (<see cref="RemoteLines.Checking"/>: an hour for a big film on a slow disk) is
    /// neither: what is checked of it plays.
    /// </summary>
    public static bool Playable(RelayDownload download) =>
        download.Status is "downloading" or "queued" or "paused" or "stopped" or "checking" or "metadata"
        && (download.Progress < 100 || RemoteLines.Checking(download)) && Of(download) is not null;

    private static bool SaysSeries(ReleaseInfo release) => release.Pack || release.Episode is not null || release.Season is not null || release.Absolute;

    /// <summary>
    /// Whether the files of a download are worth reading for its episodes: a pack, or a name that says nothing of a series
    /// (<paramref name="series"/> false: a film, or a series only its files tell). Never one episode.
    /// </summary>
    internal static bool MayHoldEpisodes(RelayDownload download, out bool series)
    {
        var play = Of(download with { Episodes = null, Holds = null });
        series = play is { Series: true };
        return play is { Pack: true } or { Series: false };
    }

    /// <summary>What « Play » plays for this download; null when its name says nothing of a title.</summary>
    public static DownloadPlay? Of(RelayDownload download)
    {
        var release = ReleaseRanking.Parse(download.Name);
        if (release.Title.Length == 0) return null;
        var anime = release.Fansub || release.Absolute;
        // A name that says nothing of a series (« pioneer-one »): its files do, once Mira on the PC of Jellyfin lists them.
        if (!SaysSeries(release))
        {
            var seasons = ArrivingShows.Held(download).GroupBy(x => x.Season ?? 1).Where(x => x.Key > 0).OrderBy(x => x.Key).ToList();
            if (seasons.Count == 0) return new(release.Title, release.Year, false, null, null, [], false);
            return new(release.Title, release.Year, true, seasons[0].Key, null, [.. seasons[0].Select(x => x.Episode).Distinct().Order()], false) { Several = seasons.Count > 1 ? (seasons[0].Key, seasons[^1].Key) : null };
        }
        var ranged = release.LastEpisode > release.Episode;
        if (release.Pack || ranged)
        {
            var season = release.Season ?? (release.Absolute ? null : release.Seasons?.First ?? 1);
            (int, int?)? several = release.Season is null && !release.Absolute ? release.Seasons is { } range ? (range.First, range.Last) : (1, null) : null;
            var held = ArrivingShows.Held(download);
            if (several is not null && held.Select(x => x.Season ?? season).Where(x => x > 0).Distinct().Order().ToList() is { Count: > 0 } there)
                (season, several) = (there[0], there.Count > 1 ? (there[0]!.Value, there[^1]) : null);
            // Its files, when Mira on the PC of Jellyfin lists them, say better than its name which episodes are in it.
            var files = held.Where(x => (x.Season ?? season) == season).Select(x => x.Episode).Distinct().Order().ToList();
            DownloadPlay Of(IReadOnlyList<int> episodes) => new(release.Title, release.Year, true, season, null, episodes, anime) { Several = several, Ranged = ranged && season is not null };
            if (files.Count > 0) return Of(files);
            var first = release.Episode is { } from and > 0 ? from : 1;
            var last = release.LastEpisode is { } to && to >= first && to - first < 500 ? to : first + Guessed - 1;
            return Of([.. Enumerable.Range(first, last - first + 1)]);
        }
        return new(release.Title, release.Year, true, release.Season ?? (release.Absolute ? null : 1), release.Episode, [], anime);
    }

    /// <summary>The library's card: the title, then a line under it (« 2021 · arriving · 5 min left », « Season 1 · 4 of 28 here »).</summary>
    public static string Under(RelayDownload download, DownloadPlay play)
    {
        var parts = new List<string>();
        if (play.Ranged) parts.Add($"S{play.Season} · E{play.Range}");
        else if (play.Pack) parts.Add(play.SeasonWords ?? L($"{play.Episodes.Count} épisodes", $"{play.Episodes.Count} episodes"));
        else if (play.Series && play.Episode is { } episode) parts.Add(play.Season is { } s ? $"S{s} · E{episode}" : L($"Épisode {episode}", $"Episode {episode}"));
        else if (play.Year is { } year) parts.Add(year.ToString(Lang.Culture));
        parts.Add(download.Status is "paused" or "stopped" ? L("en pause", "paused") : download.Status == "queued" ? L("en attente", "waiting") : RemoteLines.Checking(download) ? L("vérification", "checking") : L("arrive", "arriving"));
        if (download.Status == "downloading" && RemoteLines.TimeLeft(download) is { } left) parts.Add(L($"reste {RemoteLines.Remaining(left)}", $"{RemoteLines.Remaining(left)} left"));
        return string.Join(" · ", parts);
    }

    /// <summary>The pill on the card: its percent, or « Paused ».</summary>
    public static string Pill(RelayDownload download) =>
        download.Status is "paused" or "stopped" ? L("En pause", "Paused") : RemoteBoard.Percent(RemoteLines.Checking(download) && download.Checked is not null ? download : download with { Progress = Math.Min(download.Progress, 99) });

    /// <summary>What the whole download is, in words: « Frieren · Season 1 » for a pack, whatever episode of it is played.</summary>
    public static string Whole(DownloadPlay play) => play.Title + (play.SeasonWords is { } season ? $" · {season}" : "");

    public static string Play => L("Lire", "Play");
    public static string PlayEpisode(int episode) => L($"Lire É{episode}", $"Play E{episode}");
    public static string ChooseEpisode => L("Quel épisode ?", "Which episode?");
    /// <summary>The curtain's first step for a download handed over: it now comes in order.</summary>
    public static string InOrder => L("Passe dans l’ordre", "Now arriving in order");
}

/// <summary>What TMDB says of a title still coming: its number there, its name, its pictures (files of TMDB), its summary, its rating and its year.</summary>
public sealed record FoundTitle(int? Id, string? Name, string Poster, string? Backdrop, string? Overview, double? Rating, int? Year);

/// <summary>
/// The poster of a download still coming, before Jellyfin has the title (ogsas said yes on 2026-12-20): its name and year
/// searched on TMDB by Mira's extension (<see cref="Discover.TmdbPaths"/>, « /3/search/movie|tv »), never by this device;
/// the first result with a poster, the one of its year first. The same answer says which series of the library it is
/// (<see cref="ArrivingShows.SeriesOf"/>) and what the page of a series not there yet shows: nothing more is asked.
/// Kept for this run (a miss for ten minutes, then asked again).
/// </summary>
public static class DownloadPosters
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime At, Task<FoundTitle?> Title)> Found = new(StringComparer.Ordinal);
    private static readonly TimeSpan Retry = TimeSpan.FromMinutes(10);

    private static string Key(DownloadPlay play) => $"{(play.Series ? "tv" : "movie")}|{play.Title.ToLowerInvariant()}|{play.Year}|{Discover.Discovery.Language}";

    /// <summary>The poster's file on TMDB (« /abc.jpg », for <see cref="Discover.TmdbPaths.Picture"/>), null when none is found.</summary>
    public static async Task<string?> FileAsync(JellyfinClient client, DownloadPlay play) => (await TitleAsync(client, play).ConfigureAwait(false))?.Poster;

    /// <summary>The title on TMDB, null when none is found.</summary>
    public static Task<FoundTitle?> TitleAsync(JellyfinClient client, DownloadPlay play)
    {
        var key = Key(play);
        if (Found.TryGetValue(key, out var known) && (!known.Title.IsCompleted || known.Title.Result is not null || DateTime.UtcNow - known.At < Retry)) return known.Title;
        var title = FindAsync(client, play);
        Found[key] = (DateTime.UtcNow, title);
        return title;
    }

    /// <summary>What TMDB said of it already, without asking: null while it is asked, or found nothing.</summary>
    public static FoundTitle? Known(DownloadPlay play) => Found.TryGetValue(Key(play), out var known) && known.Title.IsCompletedSuccessfully ? known.Title.Result : null;

    private static async Task<FoundTitle?> FindAsync(JellyfinClient client, DownloadPlay play)
    {
        var title = play.Title.Trim();
        if (title.Length == 0) return null;
        if (title.Length > 100) title = title[..100];
        var query = new Dictionary<string, string> { ["query"] = title, ["language"] = Discover.Discovery.Language };
        if (play.Year is { } year and >= 1870 and <= 2100) query[play.Series ? "first_air_date_year" : "year"] = year.ToString(System.Globalization.CultureInfo.InvariantCulture);
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var answer = await client.TmdbAsync(play.Series ? "/3/search/tv" : "/3/search/movie", query, limit.Token).ConfigureAwait(false);
            return answer is { } json ? Find(json, play) : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or IOException or OperationCanceledException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The poster TMDB's answer gives for this title.</summary>
    public static string? Poster(System.Text.Json.JsonElement answer, DownloadPlay play) => Find(answer, play)?.Poster;

    /// <summary>The title TMDB's answer gives: of its year first, else the first one with a poster.</summary>
    public static FoundTitle? Find(System.Text.Json.JsonElement answer, DownloadPlay play)
    {
        if (answer.ValueKind != System.Text.Json.JsonValueKind.Object || !answer.TryGetProperty("results", out var results) || results.ValueKind != System.Text.Json.JsonValueKind.Array) return null;
        FoundTitle? first = null;
        foreach (var result in results.EnumerateArray())
        {
            if (result.ValueKind != System.Text.Json.JsonValueKind.Object || Picture(result, "poster_path") is not { } poster) continue;
            var found = new FoundTitle(result.TryGetProperty("id", out var id) && id.ValueKind == System.Text.Json.JsonValueKind.Number && id.TryGetInt32(out var number) ? number : null,
                Text(result, play.Series ? "name" : "title"), poster, Picture(result, "backdrop_path"), Text(result, "overview"),
                result.TryGetProperty("vote_average", out var vote) && vote.ValueKind == System.Text.Json.JsonValueKind.Number && vote.GetDouble() is > 0 and var rating ? rating : null,
                Text(result, play.Series ? "first_air_date" : "release_date") is { Length: >= 4 } date && int.TryParse(date[..4], System.Globalization.CultureInfo.InvariantCulture, out var year) ? year : null);
            first ??= found;
            if (play.Year is not { } wanted || found.Year == wanted) return found;
        }
        return first;
    }

    private static string? Text(System.Text.Json.JsonElement result, string name) =>
        result.TryGetProperty(name, out var value) && value.ValueKind == System.Text.Json.JsonValueKind.String && value.GetString() is { } text && !string.IsNullOrWhiteSpace(text) ? text : null;

    private static string? Picture(System.Text.Json.JsonElement result, string name) => Text(result, name) is { Length: > 1 } file && file[0] == '/' ? file : null;
}
