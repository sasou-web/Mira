using System.Globalization;
using System.Text.Json.Serialization;

namespace Mira.Core.AnimeLists;

/// <summary>The two sites Mira can keep a list on, by the names the extension and the apps exchange.</summary>
public static class AnimeSites
{
    public const string AniList = "anilist", Mal = "mal";
    public static readonly string[] All = [AniList, Mal];
    public static bool Known(string? site) => site is AniList or Mal;
    public static string Name(string site) => site == Mal ? "MyAnimeList" : "AniList";
    /// <summary>The page of an anime on the site.</summary>
    public static string Page(string site, int id) => (site == Mal ? "https://myanimelist.net/anime/" : "https://anilist.co/anime/") + id.ToString(CultureInfo.InvariantCulture);
    /// <summary>Someone's list on the site.</summary>
    public static string List(string site, string name) => (site == Mal ? "https://myanimelist.net/animelist/" : "https://anilist.co/user/") + Uri.EscapeDataString(name) + (site == Mal ? "" : "/animelist");
}

/// <summary>Where an anime is on a list, in AniList's words for both sites (MyAnimeList: plan_to_watch = Planning, on_hold = Paused).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AnimeStatus>))]
public enum AnimeStatus { Planning, Watching, Completed, Paused, Dropped }

/// <summary>
/// An anime as it is on someone's list. <paramref name="Score"/>: out of 100 whatever the site, 0 for none.
/// <paramref name="Again"/>: being watched again (AniList's REPEATING, MyAnimeList's is_rewatching).
/// <paramref name="Id"/>: the entry's own number on AniList, which deleting asks for.
/// </summary>
public sealed record AnimeEntry(AnimeStatus Status, int Progress, int Score = 0, bool Again = false, bool Private = false,
    DateTimeOffset? Updated = null, DateOnly? Finished = null, int? Id = null)
{
    /// <summary>The same for the person who keeps the list: what Mira compares before it undoes.</summary>
    public bool Same(AnimeEntry? other) => other is not null && Status == other.Status && Progress == other.Progress && Score == other.Score && Again == other.Again;
}

/// <summary>What finishing an episode does to a list, and how a score reads: the rules both sites share, free of any request.</summary>
public static class AnimeRules
{
    /// <summary>
    /// The entry once <paramref name="episode"/> is finished; null when nothing changes. Progress only goes up; the first
    /// episode makes it Watching, the last one Completed; one already Completed is left alone (unless watched again).
    /// </summary>
    public static AnimeEntry? Tick(AnimeEntry? now, int episode, int? episodes)
    {
        if (episode < 1) return null;
        if (episodes is > 0 and var last) episode = Math.Min(episode, last);
        if (now is { Status: AnimeStatus.Completed, Again: false }) return null;
        if (now is not null && now.Progress >= episode) return null;
        var done = episodes is > 0 && episode >= episodes;
        return (now ?? new AnimeEntry(AnimeStatus.Watching, 0)) with { Progress = episode, Status = done ? AnimeStatus.Completed : AnimeStatus.Watching, Again = now?.Again == true && !done };
    }

    /// <summary>An entry someone changed by hand, made consistent: Completed has every episode, and the last episode makes it Completed.</summary>
    public static AnimeEntry Edit(AnimeEntry? now, AnimeStatus? status, int? progress, int? score, int? episodes)
    {
        var next = now ?? new AnimeEntry(AnimeStatus.Planning, 0);
        if (score is { } s) next = next with { Score = Math.Clamp(s, 0, 100) };
        if (progress is { } p)
        {
            p = Math.Max(0, episodes is > 0 and var max ? Math.Min(p, max) : p);
            next = next with { Progress = p };
            // Only when the episodes are what changed: a status chosen with them wins.
            if (status is null)
            {
                if (episodes is > 0 && p >= episodes) next = next with { Status = AnimeStatus.Completed, Again = false };
                else if (p > 0 && next.Status is AnimeStatus.Planning or AnimeStatus.Completed) next = next with { Status = AnimeStatus.Watching };
            }
        }
        if (status is { } chosen)
        {
            next = next with { Status = chosen, Again = next.Again && chosen == AnimeStatus.Watching };
            if (chosen == AnimeStatus.Completed && episodes is > 0 and var all) next = next with { Progress = all };
        }
        return next;
    }

    // ——— Scores: kept out of 100, shown and stepped as the account shows its own ———

    /// <summary>AniList's names of the formats an account may choose; MyAnimeList has <see cref="Ten"/> only.</summary>
    public const string Hundred = "POINT_100", TenDecimal = "POINT_10_DECIMAL", Ten = "POINT_10", Five = "POINT_5", Three = "POINT_3";

    /// <summary>The scores one press of − or + goes through, in this format (0, none, first).</summary>
    public static IReadOnlyList<int> Steps(string? format) => format switch
    {
        Hundred => [0, .. Enumerable.Range(1, 100)],
        TenDecimal => [0, .. Enumerable.Range(1, 20).Select(x => x * 5)],
        Five => [0, 20, 40, 60, 80, 100],
        // AniList keeps its three faces as 35, 60 and 85.
        Three => [0, 35, 60, 85],
        _ => [0, .. Enumerable.Range(1, 10).Select(x => x * 10)],
    };

    /// <summary>The next score up or down from <paramref name="score"/>, which may lie between two steps.</summary>
    public static int Step(int score, bool up, string? format)
    {
        var steps = Steps(format);
        return up ? steps.Where(x => x > score).DefaultIfEmpty(steps[^1]).First() : steps.Where(x => x < score).DefaultIfEmpty(0).Last();
    }

    /// <summary>The score as the account reads it: « 87 », « 8.5 », « 9 », « 4 / 5 »; empty without one.</summary>
    public static string Score(int score, string? format) => score <= 0 ? "" : format switch
    {
        Hundred => score.ToString(Culture),
        TenDecimal => (score / 10d).ToString("0.#", Culture),
        Five => ((int)Math.Ceiling(score / 20d)).ToString(Culture) + " / 5",
        Three => score <= 47 ? "🙁" : score <= 72 ? "😐" : "🙂",
        _ => Whole(score).ToString(Culture),
    };

    /// <summary>A score for MyAnimeList: a whole number out of 10 (0: none).</summary>
    public static int Whole(int score) => score <= 0 ? 0 : Math.Clamp((int)Math.Round(score / 10d, MidpointRounding.AwayFromZero), 1, 10);

    // ——— Words ———

    public static string Name(AnimeStatus status) => status switch
    {
        AnimeStatus.Planning => L("À voir", "Planning"),
        AnimeStatus.Watching => L("En cours", "Watching"),
        AnimeStatus.Completed => L("Terminé", "Completed"),
        AnimeStatus.Paused => L("En pause", "Paused"),
        _ => L("Abandonné", "Dropped"),
    };

    /// <summary>« TV », « Movie »… as the sites class an anime, in Mira's words; the site's own for one it does not list.</summary>
    public static string Format(string? format) => format?.ToUpperInvariant() switch
    {
        null or "" => "",
        "TV" => "TV",
        "TV_SHORT" => L("TV, court", "TV short"),
        "MOVIE" => L("Film", "Movie"),
        "SPECIAL" or "TV_SPECIAL" => L("Spécial", "Special"),
        "OVA" => "OVA",
        "ONA" => "ONA",
        "MUSIC" or "CM" or "PV" => L("Clip", "Music"),
        var other => other,
    };
}
