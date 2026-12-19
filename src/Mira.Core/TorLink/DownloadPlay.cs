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

    public static string Play => L("Lire", "Play");
    public static string PlayEpisode(int episode) => L($"Lire É{episode}", $"Play E{episode}");
    public static string ChooseEpisode => L("Quel épisode ?", "Which episode?");
    /// <summary>The curtain's first step for a download handed over: it now comes in order.</summary>
    public static string InOrder => L("Passe dans l’ordre", "Now arriving in order");
}
