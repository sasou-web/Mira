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
}

public static class DownloadPlays
{
    /// <summary>The most episodes a pack offers when its name doesn't say how many (a long season, a cour of anime).</summary>
    public const int Guessed = 24;

    /// <summary>
    /// Whether a download can be played while it comes: under way, waiting or paused (never failed, never finished, which
    /// is in the library or about to be), and a video by its name (a film, an episode or a pack of them).
    /// </summary>
    public static bool Playable(RelayDownload download) =>
        download.Status is "downloading" or "queued" or "paused" or "stopped" or "checking" or "metadata"
        && download.Progress < 100 && Of(download) is not null;

    /// <summary>What « Play » plays for this download; null when its name says nothing of a title.</summary>
    public static DownloadPlay? Of(RelayDownload download)
    {
        var release = ReleaseRanking.Parse(download.Name);
        if (release.Title.Length == 0) return null;
        var anime = release.Fansub || release.Absolute;
        var series = release.Pack || release.Episode is not null || release.Season is not null || release.Absolute;
        if (!series) return new(release.Title, release.Year, false, null, null, [], false);
        if (release.Pack)
        {
            var first = release.Episode is { } from and > 0 ? from : 1;
            var last = release.LastEpisode is { } to && to >= first && to - first < 500 ? to : first + Guessed - 1;
            return new(release.Title, release.Year, true, release.Season ?? (release.Absolute ? null : 1), null, Enumerable.Range(first, last - first + 1).ToList(), anime);
        }
        return new(release.Title, release.Year, true, release.Season ?? (release.Absolute ? null : 1), release.Episode, [], anime);
    }

    /// <summary>The library's card: the title, then a line under it (« 2021 · arriving · 5 min left », « Season 1 · 4 of 28 here »).</summary>
    public static string Under(RelayDownload download, DownloadPlay play)
    {
        var parts = new List<string>();
        if (play.Pack) parts.Add(play.Season is { } season ? L($"Saison {season}", $"Season {season}") : L($"{play.Episodes.Count} épisodes", $"{play.Episodes.Count} episodes"));
        else if (play.Series && play.Episode is { } episode) parts.Add(play.Season is { } s ? $"S{s} · E{episode}" : L($"Épisode {episode}", $"Episode {episode}"));
        else if (play.Year is { } year) parts.Add(year.ToString(Lang.Culture));
        parts.Add(download.Status is "paused" or "stopped" ? L("en pause", "paused") : download.Status == "queued" ? L("en attente", "waiting") : L("arrive", "arriving"));
        if (download.Status == "downloading" && RemoteLines.TimeLeft(download) is { } left) parts.Add(L($"reste {RemoteLines.Remaining(left)}", $"{RemoteLines.Remaining(left)} left"));
        return string.Join(" · ", parts);
    }

    /// <summary>The pill on the card: its percent, or « Paused ».</summary>
    public static string Pill(RelayDownload download) =>
        download.Status is "paused" or "stopped" ? L("En pause", "Paused") : RemoteBoard.Percent(download with { Progress = Math.Min(download.Progress, 99) });

    /// <summary>What the whole download is, in words: « Frieren · Season 1 » for a pack, whatever episode of it is played.</summary>
    public static string Whole(DownloadPlay play) => play.Title + (play.Season is { } season ? L($" · Saison {season}", $" · Season {season}") : "");

    public static string Play => L("Lire", "Play");
    public static string PlayEpisode(int episode) => L($"Lire É{episode}", $"Play E{episode}");
    public static string ChooseEpisode => L("Quel épisode ?", "Which episode?");
    /// <summary>The curtain's first step for a download handed over: it now comes in order.</summary>
    public static string InOrder => L("Passe dans l’ordre", "Now arriving in order");
}

/// <summary>
/// The poster of a download still coming, before Jellyfin has the title (ogsas said yes on 2026-12-20): its name and year
/// searched on TMDB by Mira's extension (<see cref="Discover.TmdbPaths"/>, « /3/search/movie|tv »), never by this device;
/// the first result with a poster, the one of its year first. Kept for this run (a miss for ten minutes, then asked again).
/// </summary>
public static class DownloadPosters
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime At, Task<string?> File)> Found = new(StringComparer.Ordinal);
    private static readonly TimeSpan Retry = TimeSpan.FromMinutes(10);

    /// <summary>The poster's file on TMDB (« /abc.jpg », for <see cref="Discover.TmdbPaths.Picture"/>), null when none is found.</summary>
    public static Task<string?> FileAsync(JellyfinClient client, DownloadPlay play)
    {
        var key = $"{(play.Series ? "tv" : "movie")}|{play.Title.ToLowerInvariant()}|{play.Year}|{Discover.Discovery.Language}";
        if (Found.TryGetValue(key, out var known) && (!known.File.IsCompleted || known.File.Result is not null || DateTime.UtcNow - known.At < Retry)) return known.File;
        var file = FindAsync(client, play);
        Found[key] = (DateTime.UtcNow, file);
        return file;
    }

    private static async Task<string?> FindAsync(JellyfinClient client, DownloadPlay play)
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
            return answer is { } json ? Poster(json, play) : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or IOException or OperationCanceledException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The poster TMDB's answer gives for this title: of its year first, else the first one with a poster.</summary>
    public static string? Poster(System.Text.Json.JsonElement answer, DownloadPlay play)
    {
        if (answer.ValueKind != System.Text.Json.JsonValueKind.Object || !answer.TryGetProperty("results", out var results) || results.ValueKind != System.Text.Json.JsonValueKind.Array) return null;
        string? first = null;
        foreach (var result in results.EnumerateArray())
        {
            if (result.ValueKind != System.Text.Json.JsonValueKind.Object || !result.TryGetProperty("poster_path", out var poster) || poster.ValueKind != System.Text.Json.JsonValueKind.String || poster.GetString() is not { Length: > 1 } file || file[0] != '/') continue;
            first ??= file;
            if (play.Year is not { } year) return file;
            var date = result.TryGetProperty(play.Series ? "first_air_date" : "release_date", out var day) && day.ValueKind == System.Text.Json.JsonValueKind.String ? day.GetString() : null;
            if (date is { Length: >= 4 } && date[..4] == year.ToString(System.Globalization.CultureInfo.InvariantCulture)) return file;
        }
        return first;
    }
}
