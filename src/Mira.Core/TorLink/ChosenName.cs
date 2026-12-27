namespace Mira.Core.TorLink;

/// <summary>
/// The name of a film downloaded: its torrent's own, or the one chosen in the search (the « dn » of its link) when the
/// torrent's doesn't say which film it is. TorLink keeps the torrent's: « Big Buck Bunny (2008) » chosen was sorted as
/// « Nishant BBB NhaNc3 », with no poster nor page, and « Tears of Steel » lost its year (real downloads, 2026-12-27).
/// </summary>
public static class ChosenName
{
    private static readonly HashSet<string> Common = ["the", "a", "an", "and", "of", "in", "on", "to", "le", "la", "les", "l", "un", "une", "de", "du", "des", "d", "et", "en", "au", "aux"];

    /// <summary>
    /// <paramref name="torrent"/>, unless <paramref name="chosen"/> gives a film's title and year and the torrent's has no
    /// word in common with it, or no year. Never for a show nor a pack: their numbers are in the torrent's name, and the next episodes come under it too.
    /// </summary>
    /// <param name="held">Whether the library already has a title of this name and year: it stays the one it is, never placed twice.</param>
    public static string Of(string torrent, string? chosen, Func<string, int?, bool>? held = null)
    {
        if (string.IsNullOrWhiteSpace(chosen) || RemoteDownloads.IsInfoHash(chosen.Trim().ToLowerInvariant()) || !Film(torrent)) return torrent;
        var (title, year) = ReleaseName.Movie(torrent); var (better, said) = ReleaseName.Movie(chosen);
        // Without its year, the name of a link (one pasted from anywhere, too) is no surer than the torrent's.
        if (said is null || ReleaseName.Key(better).Length == 0 || !Film(chosen)) return torrent;
        if (Alike(title, better)) return year is null ? chosen : torrent;
        return title.Length > 0 && held?.Invoke(title, year) == true ? torrent : chosen;
    }

    /// <summary>A name with neither a season, nor an episode, nor several films.</summary>
    private static bool Film(string name) => ReleaseRanking.Parse(name) is { Episode: null, Half: null, Season: null, Seasons: null, Pack: false }
        && ReleaseName.Season(name) is null && ReleaseName.Code(name) is null && !ReleaseName.SaysEpisode(name) && !ReleaseName.HasEpisodeSpan(name) && !ReleaseName.IsCompletePack(name) && !MediaPlanner.Collection(name);

    /// <summary>Two titles with a word in common, or the same letters (« Spiderman », « Spider-Man »).</summary>
    private static bool Alike(string a, string b)
    {
        var (one, two) = (Words(a), Words(b));
        return one.Overlaps(two) || ReleaseName.LooseKey(a).Replace(" ", "") is { Length: > 0 } letters && letters == ReleaseName.LooseKey(b).Replace(" ", "");
    }

    /// <summary>The words that tell a title from another: not « the » nor a number, unless it has nothing else (« 1917 »).</summary>
    private static HashSet<string> Words(string title)
    {
        var words = ReleaseName.LooseKey(title).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var telling = words.Where(x => !Common.Contains(x) && !x.All(char.IsDigit)).ToHashSet();
        return telling.Count > 0 ? telling : [.. words];
    }
}
